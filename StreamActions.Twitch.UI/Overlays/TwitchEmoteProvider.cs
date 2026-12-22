/*
 * This file is part of StreamActions.
 * Copyright © 2019-2026 StreamActions Team (streamactions.github.io)
 *
 * StreamActions is free software: you can redistribute it and/or modify
 * it under the terms of the GNU Affero General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 *
 * StreamActions is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU Affero General Public License for more details.
 *
 * You should have received a copy of the GNU Affero General Public License
 * along with StreamActions.  If not, see <https://www.gnu.org/licenses/>.
 */

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Abstractions.Overlays;
using StreamActions.Twitch.Api.Chat;
using StreamActions.Twitch.Api.Common;
using StreamActions.Twitch.UI.Abstractions;
using System.Collections.ObjectModel;

namespace StreamActions.Twitch.UI.Overlays;

/// <summary>
/// <see cref="IEmoteProvider"/> implementation resolving Twitch global and channel emotes via Helix
/// <see cref="Emote.GetGlobalEmotes"/> and <see cref="Emote.GetChannelEmotes"/>.
/// </summary>
public sealed partial class TwitchEmoteProvider : IEmoteProvider
{
    /// <summary>
    /// Default Twitch CDN template used when Helix omits <see cref="EmoteResponse.Template"/>.
    /// </summary>
    private const string _defaultTemplate =
        "https://static-cdn.jtvnw.net/emoticons/v2/{{id}}/{{format}}/{{theme_mode}}/{{scale}}";

    /// <summary>
    /// Optional DI scope factory used to resolve scoped <see cref="ITwitchWorkspaceSessionProvider"/> instances.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Optional direct <see cref="ITwitchWorkspaceSessionProvider"/> override for unit testing.
    /// </summary>
    private readonly ITwitchWorkspaceSessionProvider? _sessionProvider;

    /// <summary>
    /// Delegate invoking <see cref="Emote.GetGlobalEmotes"/>.
    /// </summary>
    private readonly Func<TwitchSession, Task<EmoteResponse?>> _getGlobalEmotesAsync;

    /// <summary>
    /// Delegate invoking <see cref="Emote.GetChannelEmotes"/>.
    /// </summary>
    private readonly Func<TwitchSession, string, Task<EmoteResponse?>> _getChannelEmotesAsync;

    /// <summary>
    /// Logger for non-fatal Helix emote resolution diagnostics.
    /// </summary>
    private readonly ILogger<TwitchEmoteProvider> _logger;

    /// <summary>
    /// Most recently observed workspace identifier from <see cref="GetChannelEmotesAsync"/> for global emote session lookup.
    /// </summary>
    private Guid _lastWorkspaceId;

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchEmoteProvider"/> class for dependency injection.
    /// </summary>
    /// <param name="scopeFactory">Optional DI scope factory resolving <see cref="ITwitchWorkspaceSessionProvider"/>.</param>
    /// <param name="logger">Optional logger instance.</param>
    [ActivatorUtilitiesConstructor]
    public TwitchEmoteProvider(
        IServiceScopeFactory? scopeFactory = null,
        ILogger<TwitchEmoteProvider>? logger = null)
        : this(
            scopeFactory,
            sessionProvider: null,
            getGlobalEmotesAsync: null,
            getChannelEmotesAsync: null,
            logger)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchEmoteProvider"/> class with test seams.
    /// </summary>
    /// <param name="sessionProvider">Optional session provider override.</param>
    /// <param name="getGlobalEmotesAsync">Optional global emote fetcher delegate.</param>
    /// <param name="getChannelEmotesAsync">Optional channel emote fetcher delegate.</param>
    /// <param name="logger">Optional logger instance.</param>
    internal TwitchEmoteProvider(
        ITwitchWorkspaceSessionProvider? sessionProvider,
        Func<TwitchSession, Task<EmoteResponse?>>? getGlobalEmotesAsync = null,
        Func<TwitchSession, string, Task<EmoteResponse?>>? getChannelEmotesAsync = null,
        ILogger<TwitchEmoteProvider>? logger = null)
        : this(
            scopeFactory: null,
            sessionProvider,
            getGlobalEmotesAsync,
            getChannelEmotesAsync,
            logger)
    {
    }

    /// <summary>
    /// Core constructor shared by DI and test entry points.
    /// </summary>
    private TwitchEmoteProvider(
        IServiceScopeFactory? scopeFactory,
        ITwitchWorkspaceSessionProvider? sessionProvider,
        Func<TwitchSession, Task<EmoteResponse?>>? getGlobalEmotesAsync,
        Func<TwitchSession, string, Task<EmoteResponse?>>? getChannelEmotesAsync,
        ILogger<TwitchEmoteProvider>? logger)
    {
        this._scopeFactory = scopeFactory;
        this._sessionProvider = sessionProvider;
        this._getGlobalEmotesAsync = getGlobalEmotesAsync ?? Emote.GetGlobalEmotes;
        this._getChannelEmotesAsync = getChannelEmotesAsync ?? Emote.GetChannelEmotes;
        this._logger = logger ?? NullLogger<TwitchEmoteProvider>.Instance;
    }

    /// <inheritdoc/>
    public string PlatformId => "twitch";

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<EmoteDescriptor>> GetChannelEmotesAsync(
        Guid workspaceId,
        string channelId,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty || string.IsNullOrWhiteSpace(channelId))
        {
            return [];
        }

        this._lastWorkspaceId = workspaceId;

        TwitchWorkspaceSessionLease? lease = await this.AcquireLeaseAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return [];
        }

        await using (lease.ConfigureAwait(false))
        {
            try
            {
                string broadcasterId = string.IsNullOrWhiteSpace(channelId)
                    ? (lease.BroadcasterId ?? string.Empty)
                    : channelId.Trim();
                if (string.IsNullOrWhiteSpace(broadcasterId))
                {
                    return [];
                }

                EmoteResponse? response = await this._getChannelEmotesAsync(lease.TwitchSession, broadcasterId).ConfigureAwait(false);
                return MapEmoteResponse(response, isGlobal: false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogEmoteFetchFailure(this._logger, workspaceId, channelId, ex);
                return [];
            }
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<EmoteDescriptor>> GetGlobalEmotesAsync(
        CancellationToken cancellationToken = default)
    {
        Guid workspaceId = this._lastWorkspaceId;
        if (workspaceId == Guid.Empty)
        {
            return [];
        }

        TwitchWorkspaceSessionLease? lease = await this.AcquireLeaseAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return [];
        }

        await using (lease.ConfigureAwait(false))
        {
            try
            {
                EmoteResponse? response = await this._getGlobalEmotesAsync(lease.TwitchSession).ConfigureAwait(false);
                return MapEmoteResponse(response, isGlobal: true);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogEmoteFetchFailure(this._logger, workspaceId, "global", ex);
                return [];
            }
        }
    }

    /// <summary>
    /// Acquires a <see cref="TwitchWorkspaceSessionLease"/> from the explicit override or DI scope factory.
    /// </summary>
    private async ValueTask<TwitchWorkspaceSessionLease?> AcquireLeaseAsync(
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        if (this._sessionProvider is not null)
        {
            return await this._sessionProvider.GetSessionAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        }

        if (this._scopeFactory is null)
        {
            return null;
        }

        AsyncServiceScope scope = this._scopeFactory.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            ITwitchWorkspaceSessionProvider? provider = scope.ServiceProvider.GetService<ITwitchWorkspaceSessionProvider>();
            return provider is null
                ? null
                : await provider.GetSessionAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Maps a Helix <see cref="EmoteResponse"/> to normalized <see cref="EmoteDescriptor"/> records.
    /// </summary>
    private static ReadOnlyCollection<EmoteDescriptor> MapEmoteResponse(EmoteResponse? response, bool isGlobal)
    {
        if (response?.Data is not { Count: > 0 })
        {
            return Array.AsReadOnly(Array.Empty<EmoteDescriptor>());
        }

        string template = string.IsNullOrWhiteSpace(response.Template)
            ? _defaultTemplate
            : response.Template;

        List<EmoteDescriptor> results = new(response.Data.Count);
        foreach (Emote emote in response.Data)
        {
            if (string.IsNullOrWhiteSpace(emote.Id) || string.IsNullOrWhiteSpace(emote.Name))
            {
                continue;
            }

            bool hasAnimated = emote.Format?.Contains(Emote.Formats.Animated) == true;
            string scale = ResolveScaleToken(emote.Scale);
            string theme = emote.ThemeMode?.Contains(Emote.ThemeModes.Dark) == true ? "dark" : "light";

            Uri? staticUri = emote.Images?.Url4X
                ?? emote.Images?.Url2X
                ?? emote.Images?.Url1X
                ?? BuildTemplateUri(template, emote.Id.Trim(), "static", theme, scale);

            Uri? animatedUri = hasAnimated
                ? BuildTemplateUri(template, emote.Id.Trim(), "animated", theme, scale)
                : null;

            Uri? primaryUri = animatedUri ?? staticUri;
            if (primaryUri is null)
            {
                continue;
            }

            results.Add(new EmoteDescriptor(
                EmoteId: emote.Id.Trim(),
                Code: emote.Name.Trim(),
                PlatformId: "twitch",
                ImageUrl: primaryUri,
                IsAnimated: hasAnimated && animatedUri is not null,
                SetId: emote.EmoteSetId,
                IsGlobal: isGlobal,
                StaticImageUrl: staticUri ?? primaryUri));
        }

        return results.AsReadOnly();
    }

    /// <summary>
    /// Resolves the highest available Helix scale token (<c>3.0</c>, <c>2.0</c>, or <c>1.0</c>).
    /// </summary>
    private static string ResolveScaleToken(IReadOnlyList<Emote.Scales>? scales) =>
        scales is null || scales.Count == 0
            ? "3.0"
            : scales.Contains(Emote.Scales.Large) ? "3.0" : scales.Contains(Emote.Scales.Medium) ? "2.0" : "1.0";

    /// <summary>
    /// Substitutes Helix emote template placeholders into an absolute <see cref="Uri"/>.
    /// </summary>
    private static Uri? BuildTemplateUri(
        string template,
        string emoteId,
        string format,
        string themeMode,
        string scale)
    {
        string url = template
            .Replace("{{id}}", Uri.EscapeDataString(emoteId), StringComparison.Ordinal)
            .Replace("{{format}}", format, StringComparison.Ordinal)
            .Replace("{{theme_mode}}", themeMode, StringComparison.Ordinal)
            .Replace("{{scale}}", scale, StringComparison.Ordinal);

        return Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) ? uri : null;
    }

    /// <summary>
    /// Logs a non-fatal Twitch Helix emote fetch failure.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Debug, Message = "Failed to fetch Twitch emotes for workspace {WorkspaceId} target '{Target}'.")]
    private static partial void LogEmoteFetchFailure(ILogger logger, Guid workspaceId, string target, Exception exception);
}
