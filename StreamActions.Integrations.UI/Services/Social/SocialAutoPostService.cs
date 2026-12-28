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
using StreamActions.Abstractions.Events;
using StreamActions.Abstractions.Security;
using StreamActions.Abstractions.Storage;
using StreamActions.Integrations.Social;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;

namespace StreamActions.Integrations.UI.Services.Social;

/// <summary>
/// Handles automated stream go-live, game/category-change, and periodic while-live social media posts,
/// template rendering, dry-run per-platform length previews, bounded link card thumbnail validation,
/// parallel fan-out dispatch, and persisted own-post recording.
/// </summary>
public interface ISocialAutoPostService
{
    /// <summary>
    /// Renders an auto-post template substituting <c>{title}</c>, <c>{game}</c>, <c>{uptime}</c>, <c>{stream_url}</c>, and <c>{nl}</c>.
    /// </summary>
    /// <param name="postTemplate">The source template string.</param>
    /// <param name="title">Optional stream title.</param>
    /// <param name="game">Optional game or category name.</param>
    /// <param name="uptime">Optional live stream uptime.</param>
    /// <param name="streamUrl">Optional stream URI.</param>
    /// <returns>The rendered post text.</returns>
    string RenderTemplate(
        string postTemplate,
        string? title,
        string? game,
        TimeSpan? uptime,
        Uri? streamUrl);

    /// <summary>
    /// Produces a dry-run per-platform preview including grapheme, character, and UTF-8 byte counts plus truncation or rejection outcomes.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="postTemplate">Optional template override; defaults to the configured go-live template.</param>
    /// <param name="title">Optional stream title.</param>
    /// <param name="game">Optional game or category name.</param>
    /// <param name="uptime">Optional live stream uptime.</param>
    /// <param name="streamUrl">Optional stream URI.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of <see cref="SocialAutoPostPreviewItem"/> entries.</returns>
    ValueTask<IReadOnlyList<SocialAutoPostPreviewItem>> PreviewAutoPostAsync(
        Guid workspaceId,
        string? postTemplate,
        string? title,
        string? game,
        TimeSpan? uptime,
        Uri? streamUrl,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Validates and fetches a <see cref="SocialLinkCard"/> thumbnail through <see cref="ISafeExternalHttpClient"/>
    /// enforcing a strict 1 MiB response ceiling.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="thumbnailUri">The target thumbnail URI.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="SocialLinkCardFetchResult"/> describing success or rejection.</returns>
    ValueTask<SocialLinkCardFetchResult> FetchThumbnailBytesAsync(
        Guid workspaceId,
        Uri thumbnailUri,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Processes a <see cref="NormalizedPlatformEvent"/> for stream online, channel update, or stream offline transitions.
    /// </summary>
    /// <param name="platformEvent">The incoming normalized platform event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous handling operation.</returns>
    ValueTask HandlePlatformEventAsync(
        NormalizedPlatformEvent platformEvent,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Records the stream going live, resets the periodic while-live timer anchor, and dispatches go-live auto-posts when outside cooldown.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="title">Optional stream title.</param>
    /// <param name="game">Optional game or category name.</param>
    /// <param name="streamUrl">Optional stream URI.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="SocialAutoPostDispatchResult"/> summarizing dispatch outcomes.</returns>
    ValueTask<SocialAutoPostDispatchResult> HandleStreamOnlineAsync(
        Guid workspaceId,
        string? title,
        string? game,
        Uri? streamUrl,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates stream metadata and dispatches game/category-change auto-posts when <paramref name="game"/> is non-empty and outside cooldown.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="title">Optional updated stream title.</param>
    /// <param name="game">Updated game or category name.</param>
    /// <param name="streamUrl">Optional stream URI.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="SocialAutoPostDispatchResult"/> summarizing dispatch outcomes.</returns>
    ValueTask<SocialAutoPostDispatchResult> HandleChannelUpdateAsync(
        Guid workspaceId,
        string? title,
        string? game,
        Uri? streamUrl,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks the stream offline and resets periodic while-live state so the next stream waits a full interval.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous persistence operation.</returns>
    ValueTask HandleStreamOfflineAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Evaluates whether a periodic while-live auto-post interval (<c>&gt;= 180</c> minutes) has elapsed and dispatches when due.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="SocialAutoPostDispatchResult"/> summarizing dispatch outcomes.</returns>
    ValueTask<SocialAutoPostDispatchResult> ProcessPeriodicTickAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Default implementation of <see cref="ISocialAutoPostService"/>.
/// </summary>
public sealed partial class SocialAutoPostService : ISocialAutoPostService, IDisposable
{
    /// <summary>
    /// Shared web-default JSON serializer options.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Tier-B workspace key-value store persisting cooldown timestamps and live session metadata.
    /// </summary>
    private readonly IWorkspaceKeyValueStore _keyValueStore;

    /// <summary>
    /// Workspace social configuration store.
    /// </summary>
    private readonly ISocialWorkspaceConfigStore _configStore;

    /// <summary>
    /// Workspace social platform resolver.
    /// </summary>
    private readonly ISocialWorkspacePlatformResolver _platformResolver;

    /// <summary>
    /// Social poller service receiving persisted own-post IDs for self-announcement suppression.
    /// </summary>
    private readonly ISocialPollerService _pollerService;

    /// <summary>
    /// Optional root service provider used to lazily resolve <see cref="ISafeExternalHttpClient"/>.
    /// </summary>
    private readonly IServiceProvider? _serviceProvider;

    /// <summary>
    /// Optional explicit safe external HTTP client override for unit tests.
    /// </summary>
    private readonly ISafeExternalHttpClient? _safeHttpClientOverride;

    /// <summary>
    /// Clock used for cooldown enforcement, periodic intervals, and uptime calculation.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger instance for auto-post diagnostics.
    /// </summary>
    private readonly ILogger<SocialAutoPostService> _logger;

    /// <summary>
    /// Per-workspace semaphores preventing overlapping state transitions or double auto-posts.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _workspaceGates = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="SocialAutoPostService"/> class for dependency injection.
    /// </summary>
    /// <param name="keyValueStore">Workspace key-value store.</param>
    /// <param name="configStore">Workspace social configuration store.</param>
    /// <param name="platformResolver">Workspace social platform resolver.</param>
    /// <param name="pollerService">Social poller service.</param>
    /// <param name="serviceProvider">Root service provider for lazy optional service resolution.</param>
    /// <param name="timeProvider">Optional clock instance; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger instance.</param>
    [ActivatorUtilitiesConstructor]
    public SocialAutoPostService(
        IWorkspaceKeyValueStore keyValueStore,
        ISocialWorkspaceConfigStore configStore,
        ISocialWorkspacePlatformResolver platformResolver,
        ISocialPollerService pollerService,
        IServiceProvider serviceProvider,
        TimeProvider? timeProvider = null,
        ILogger<SocialAutoPostService>? logger = null)
        : this(
            keyValueStore,
            configStore,
            platformResolver,
            pollerService,
            serviceProvider,
            safeHttpClientOverride: null,
            timeProvider,
            logger) => ArgumentNullException.ThrowIfNull(serviceProvider);

    /// <summary>
    /// Initializes a new instance of the <see cref="SocialAutoPostService"/> class with explicit test dependencies.
    /// </summary>
    /// <param name="keyValueStore">Workspace key-value store.</param>
    /// <param name="configStore">Workspace social configuration store.</param>
    /// <param name="platformResolver">Workspace social platform resolver.</param>
    /// <param name="pollerService">Social poller service.</param>
    /// <param name="safeHttpClient">Optional explicit SSRF-hardened HTTP client.</param>
    /// <param name="timeProvider">Optional clock instance.</param>
    /// <param name="logger">Optional logger instance.</param>
    internal SocialAutoPostService(
        IWorkspaceKeyValueStore keyValueStore,
        ISocialWorkspaceConfigStore configStore,
        ISocialWorkspacePlatformResolver platformResolver,
        ISocialPollerService pollerService,
        ISafeExternalHttpClient? safeHttpClient = null,
        TimeProvider? timeProvider = null,
        ILogger<SocialAutoPostService>? logger = null)
        : this(
            keyValueStore,
            configStore,
            platformResolver,
            pollerService,
            serviceProvider: null,
            safeHttpClient,
            timeProvider,
            logger)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SocialAutoPostService"/> class.
    /// </summary>
    /// <param name="keyValueStore">Workspace key-value store.</param>
    /// <param name="configStore">Workspace social configuration store.</param>
    /// <param name="platformResolver">Workspace social platform resolver.</param>
    /// <param name="pollerService">Social poller service.</param>
    /// <param name="serviceProvider">Optional root service provider.</param>
    /// <param name="safeHttpClientOverride">Optional explicit SSRF-hardened HTTP client.</param>
    /// <param name="timeProvider">Optional clock instance.</param>
    /// <param name="logger">Optional logger instance.</param>
    private SocialAutoPostService(
        IWorkspaceKeyValueStore keyValueStore,
        ISocialWorkspaceConfigStore configStore,
        ISocialWorkspacePlatformResolver platformResolver,
        ISocialPollerService pollerService,
        IServiceProvider? serviceProvider,
        ISafeExternalHttpClient? safeHttpClientOverride,
        TimeProvider? timeProvider,
        ILogger<SocialAutoPostService>? logger)
    {
        ArgumentNullException.ThrowIfNull(keyValueStore);
        ArgumentNullException.ThrowIfNull(configStore);
        ArgumentNullException.ThrowIfNull(platformResolver);
        ArgumentNullException.ThrowIfNull(pollerService);

        this._keyValueStore = keyValueStore;
        this._configStore = configStore;
        this._platformResolver = platformResolver;
        this._pollerService = pollerService;
        this._serviceProvider = serviceProvider;
        this._safeHttpClientOverride = safeHttpClientOverride;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<SocialAutoPostService>.Instance;
    }

    /// <inheritdoc/>
    public string RenderTemplate(
        string postTemplate,
        string? title,
        string? game,
        TimeSpan? uptime,
        Uri? streamUrl)
    {
        if (string.IsNullOrWhiteSpace(postTemplate))
        {
            return string.Empty;
        }

        string formattedUptime = FormatUptime(uptime);
        return postTemplate
            .Replace("{title}", title?.Trim() ?? string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("{game}", game?.Trim() ?? string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("{uptime}", formattedUptime, StringComparison.OrdinalIgnoreCase)
            .Replace("{stream_url}", streamUrl?.ToString() ?? string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("{nl}", "\n", StringComparison.OrdinalIgnoreCase)
            .Trim();
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<SocialAutoPostPreviewItem>> PreviewAutoPostAsync(
        Guid workspaceId,
        string? postTemplate,
        string? title,
        string? game,
        TimeSpan? uptime,
        Uri? streamUrl,
        CancellationToken cancellationToken = default)
    {
        SocialWorkspaceConfig config = await this._configStore.GetConfigAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        SocialAutoPostSettings autoPost = (config.AutoPost ?? new SocialAutoPostSettings()).Normalize();
        string effectiveTemplate = string.IsNullOrWhiteSpace(postTemplate)
            ? autoPost.GoLiveTemplate ?? SocialWorkspaceDefaults.DefaultGoLiveTemplate
            : postTemplate;
        string rendered = this.RenderTemplate(effectiveTemplate, title, game, uptime, streamUrl ?? autoPost.StreamUrl);

        List<SocialAutoPostPreviewItem> previews = [];
        foreach (string platformId in SocialWorkspaceDefaults.SupportedPlatformIds)
        {
            SocialPlatformSettings settings = config.GetPlatform(platformId);
            previews.Add(SocialPostTextFormatter.Evaluate(
                platformId,
                SocialPostTextFormatter.GetDisplayName(platformId),
                rendered,
                settings));
        }

        return previews;
    }

    /// <inheritdoc/>
    public async ValueTask<SocialLinkCardFetchResult> FetchThumbnailBytesAsync(
        Guid workspaceId,
        Uri thumbnailUri,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(thumbnailUri);
        if (!string.Equals(thumbnailUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(thumbnailUri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
        {
            return new SocialLinkCardFetchResult(false, [], ErrorMessage: "Thumbnail URI must use HTTP or HTTPS.");
        }

        ISafeExternalHttpClient? httpClient = this.ResolveSafeHttpClient();
        if (httpClient is null)
        {
            return new SocialLinkCardFetchResult(false, [], ErrorMessage: "Safe external HTTP client is unavailable.");
        }

        try
        {
            SafeExternalHttpBytesResponse response = await httpClient
                .SendBytesAsync(
                    new SafeExternalHttpRequest(thumbnailUri.ToString(), HttpMethod.Get, WorkspaceId: workspaceId),
                    SocialWorkspaceDefaults.MaxThumbnailBytes,
                    cancellationToken)
                .ConfigureAwait(false);

            return !response.IsSuccessStatusCode
                ? new SocialLinkCardFetchResult(
                    false,
                    [],
                    response.ContentType,
                    response.ErrorMessage ?? $"HTTP {response.StatusCode}")
                : response.Content.LongLength > SocialWorkspaceDefaults.MaxThumbnailBytes
                ? new SocialLinkCardFetchResult(
                    false,
                    [],
                    response.ContentType,
                    $"Thumbnail exceeded the {SocialWorkspaceDefaults.MaxThumbnailBytes}-byte cap.")
                : new SocialLinkCardFetchResult(true, response.Content, response.ContentType);
        }
        catch (SafeExternalHttpException ex)
        {
            return new SocialLinkCardFetchResult(false, [], ErrorMessage: ex.Message);
        }
    }

    /// <inheritdoc/>
    public async ValueTask HandlePlatformEventAsync(
        NormalizedPlatformEvent platformEvent,
        CancellationToken cancellationToken = default)
    {
        if (platformEvent is null || platformEvent.WorkspaceId == Guid.Empty)
        {
            return;
        }

        string eventType = platformEvent.EventType?.Trim().ToUpperInvariant() ?? string.Empty;
        string? title = TryGetMetadata(platformEvent.Metadata, "title");
        string? game = TryGetMetadata(platformEvent.Metadata, "categoryName")
            ?? TryGetMetadata(platformEvent.Metadata, "gameCategory")
            ?? TryGetMetadata(platformEvent.Metadata, "game")
            ?? TryGetMetadata(platformEvent.Metadata, "category");
        Uri? streamUrl = TryParseHttpUri(
            TryGetMetadata(platformEvent.Metadata, "streamUrl")
            ?? TryGetMetadata(platformEvent.Metadata, "stream_url"));

        switch (eventType)
        {
            case "STREAM.ONLINE":
            case "CORE.STREAM.ONLINE":
                _ = await this.HandleStreamOnlineAsync(platformEvent.WorkspaceId, title, game, streamUrl, cancellationToken).ConfigureAwait(false);
                break;

            case "CHANNEL.UPDATE":
            case "CHANNELUPDATE":
            case "CORE.STREAM.CHANNEL_UPDATE":
                _ = await this.HandleChannelUpdateAsync(platformEvent.WorkspaceId, title, game, streamUrl, cancellationToken).ConfigureAwait(false);
                break;

            case "STREAM.OFFLINE":
            case "CORE.STREAM.OFFLINE":
                await this.HandleStreamOfflineAsync(platformEvent.WorkspaceId, cancellationToken).ConfigureAwait(false);
                break;

            default:
                break;
        }
    }

    /// <inheritdoc/>
    public async ValueTask<SocialAutoPostDispatchResult> HandleStreamOnlineAsync(
        Guid workspaceId,
        string? title,
        string? game,
        Uri? streamUrl,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            return new SocialAutoPostDispatchResult("go_live", 0, 0, "Workspace ID is empty.");
        }

        SemaphoreSlim gate = this.GetWorkspaceGate(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            DateTimeOffset now = this._timeProvider.GetUtcNow().ToUniversalTime();
            SocialWorkspaceConfig config = await this._configStore.GetConfigAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            SocialAutoPostSettings autoPost = (config.AutoPost ?? new SocialAutoPostSettings()).Normalize();
            SocialAutoPostState state = await this.LoadStateAsync(workspaceId, cancellationToken).ConfigureAwait(false);

            Uri? effectiveStreamUrl = streamUrl ?? autoPost.StreamUrl ?? state.CurrentStreamUrl;
            state = state with
            {
                IsLive = true,
                StreamStartedAtUtc = now,
                CurrentTitle = title ?? state.CurrentTitle,
                CurrentGame = game ?? state.CurrentGame,
                CurrentStreamUrl = effectiveStreamUrl,
                LastPeriodicPostedAtUtc = now,
            };

            if (autoPost.GoLiveEnabled != true)
            {
                await this.SaveStateAsync(workspaceId, state, cancellationToken).ConfigureAwait(false);
                return new SocialAutoPostDispatchResult("go_live", 0, 0, "Go-live auto-post is disabled.");
            }

            TimeSpan cooldown = autoPost.GetEffectiveGoLiveCooldown();
            if (state.LastGoLivePostedAtUtc.HasValue && (now - state.LastGoLivePostedAtUtc.Value.ToUniversalTime()) < cooldown)
            {
                await this.SaveStateAsync(workspaceId, state, cancellationToken).ConfigureAwait(false);
                return new SocialAutoPostDispatchResult("go_live", 0, 0, "Go-live cooldown is active.");
            }

            string rendered = this.RenderTemplate(
                autoPost.GoLiveTemplate ?? SocialWorkspaceDefaults.DefaultGoLiveTemplate,
                state.CurrentTitle,
                state.CurrentGame,
                TimeSpan.Zero,
                effectiveStreamUrl);

            SocialAutoPostDispatchResult result = await this
                .DispatchToEnabledPlatformsAsync(workspaceId, "go_live", config, autoPost, rendered, state.CurrentTitle, state.CurrentGame, effectiveStreamUrl, cancellationToken)
                .ConfigureAwait(false);

            if (result.SucceededCount > 0)
            {
                state = state with { LastGoLivePostedAtUtc = now };
            }

            await this.SaveStateAsync(workspaceId, state, cancellationToken).ConfigureAwait(false);
            return result;
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<SocialAutoPostDispatchResult> HandleChannelUpdateAsync(
        Guid workspaceId,
        string? title,
        string? game,
        Uri? streamUrl,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            return new SocialAutoPostDispatchResult("game_change", 0, 0, "Workspace ID is empty.");
        }

        SemaphoreSlim gate = this.GetWorkspaceGate(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            DateTimeOffset now = this._timeProvider.GetUtcNow().ToUniversalTime();
            SocialWorkspaceConfig config = await this._configStore.GetConfigAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            SocialAutoPostSettings autoPost = (config.AutoPost ?? new SocialAutoPostSettings()).Normalize();
            SocialAutoPostState state = await this.LoadStateAsync(workspaceId, cancellationToken).ConfigureAwait(false);

            Uri? effectiveStreamUrl = streamUrl ?? autoPost.StreamUrl ?? state.CurrentStreamUrl;
            state = state with
            {
                CurrentTitle = title ?? state.CurrentTitle,
                CurrentGame = string.IsNullOrWhiteSpace(game) ? state.CurrentGame : game.Trim(),
                CurrentStreamUrl = effectiveStreamUrl,
            };

            if (string.IsNullOrWhiteSpace(game))
            {
                await this.SaveStateAsync(workspaceId, state, cancellationToken).ConfigureAwait(false);
                return new SocialAutoPostDispatchResult("game_change", 0, 0, "Game/category is empty.");
            }

            if (autoPost.GameChangeEnabled != true)
            {
                await this.SaveStateAsync(workspaceId, state, cancellationToken).ConfigureAwait(false);
                return new SocialAutoPostDispatchResult("game_change", 0, 0, "Game-change auto-post is disabled.");
            }

            TimeSpan cooldown = autoPost.GetEffectiveGameChangeCooldown();
            if (state.LastGameChangePostedAtUtc.HasValue && (now - state.LastGameChangePostedAtUtc.Value.ToUniversalTime()) < cooldown)
            {
                await this.SaveStateAsync(workspaceId, state, cancellationToken).ConfigureAwait(false);
                return new SocialAutoPostDispatchResult("game_change", 0, 0, "Game-change cooldown is active.");
            }

            TimeSpan? uptime = state.IsLive == true && state.StreamStartedAtUtc.HasValue
                ? now - state.StreamStartedAtUtc.Value.ToUniversalTime()
                : null;
            string rendered = this.RenderTemplate(
                autoPost.GameChangeTemplate ?? SocialWorkspaceDefaults.DefaultGameChangeTemplate,
                state.CurrentTitle,
                game.Trim(),
                uptime,
                effectiveStreamUrl);

            SocialAutoPostDispatchResult result = await this
                .DispatchToEnabledPlatformsAsync(workspaceId, "game_change", config, autoPost, rendered, state.CurrentTitle, game.Trim(), effectiveStreamUrl, cancellationToken)
                .ConfigureAwait(false);

            if (result.SucceededCount > 0)
            {
                state = state with { LastGameChangePostedAtUtc = now };
            }

            await this.SaveStateAsync(workspaceId, state, cancellationToken).ConfigureAwait(false);
            return result;
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask HandleStreamOfflineAsync(Guid workspaceId, CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            return;
        }

        SemaphoreSlim gate = this.GetWorkspaceGate(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            SocialAutoPostState state = await this.LoadStateAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            state = state with
            {
                IsLive = false,
                StreamStartedAtUtc = null,
                LastPeriodicPostedAtUtc = null,
            };
            await this.SaveStateAsync(workspaceId, state, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<SocialAutoPostDispatchResult> ProcessPeriodicTickAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            return new SocialAutoPostDispatchResult("periodic", 0, 0, "Workspace ID is empty.");
        }

        SemaphoreSlim gate = this.GetWorkspaceGate(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            DateTimeOffset now = this._timeProvider.GetUtcNow().ToUniversalTime();
            SocialAutoPostState state = await this.LoadStateAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            if (state.IsLive != true)
            {
                if (state.LastPeriodicPostedAtUtc.HasValue)
                {
                    await this.SaveStateAsync(workspaceId, state with { LastPeriodicPostedAtUtc = null }, cancellationToken).ConfigureAwait(false);
                }

                return new SocialAutoPostDispatchResult("periodic", 0, 0, "Stream is offline.");
            }

            SocialWorkspaceConfig config = await this._configStore.GetConfigAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            SocialAutoPostSettings autoPost = (config.AutoPost ?? new SocialAutoPostSettings()).Normalize();
            if (autoPost.PeriodicWhileLiveEnabled != true)
            {
                return new SocialAutoPostDispatchResult("periodic", 0, 0, "Periodic while-live auto-post is disabled.");
            }

            TimeSpan interval = autoPost.GetEffectivePeriodicInterval();
            if (!state.LastPeriodicPostedAtUtc.HasValue)
            {
                DateTimeOffset anchor = state.StreamStartedAtUtc?.ToUniversalTime() ?? now;
                state = state with { LastPeriodicPostedAtUtc = anchor };
                await this.SaveStateAsync(workspaceId, state, cancellationToken).ConfigureAwait(false);
                if ((now - anchor) < interval)
                {
                    return new SocialAutoPostDispatchResult("periodic", 0, 0, "Periodic interval has not elapsed.");
                }
            }
            else if ((now - state.LastPeriodicPostedAtUtc.Value.ToUniversalTime()) < interval)
            {
                return new SocialAutoPostDispatchResult("periodic", 0, 0, "Periodic interval has not elapsed.");
            }

            TimeSpan uptime = state.StreamStartedAtUtc.HasValue
                ? now - state.StreamStartedAtUtc.Value.ToUniversalTime()
                : TimeSpan.Zero;
            Uri? effectiveStreamUrl = autoPost.StreamUrl ?? state.CurrentStreamUrl;
            string rendered = this.RenderTemplate(
                autoPost.PeriodicTemplate ?? SocialWorkspaceDefaults.DefaultPeriodicTemplate,
                state.CurrentTitle,
                state.CurrentGame,
                uptime,
                effectiveStreamUrl);

            SocialAutoPostDispatchResult result = await this
                .DispatchToEnabledPlatformsAsync(workspaceId, "periodic", config, autoPost, rendered, state.CurrentTitle, state.CurrentGame, effectiveStreamUrl, cancellationToken)
                .ConfigureAwait(false);

            if (result.SucceededCount > 0)
            {
                state = state with { LastPeriodicPostedAtUtc = now };
                await this.SaveStateAsync(workspaceId, state, cancellationToken).ConfigureAwait(false);
            }

            return result;
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (SemaphoreSlim gate in this._workspaceGates.Values)
        {
            gate.Dispose();
        }

        this._workspaceGates.Clear();
    }

    /// <summary>
    /// Fans out publishing to all enabled configured social platforms in parallel and records created post IDs.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="trigger">The auto-post trigger label.</param>
    /// <param name="config">The workspace social configuration.</param>
    /// <param name="autoPost">Normalized auto-post settings.</param>
    /// <param name="renderedText">The rendered post body.</param>
    /// <param name="title">Optional stream title.</param>
    /// <param name="game">Optional game/category name.</param>
    /// <param name="streamUrl">Optional stream URI.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The aggregated dispatch outcome.</returns>
    private async ValueTask<SocialAutoPostDispatchResult> DispatchToEnabledPlatformsAsync(
        Guid workspaceId,
        string trigger,
        SocialWorkspaceConfig config,
        SocialAutoPostSettings autoPost,
        string renderedText,
        string? title,
        string? game,
        Uri? streamUrl,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<ISocialPlatform> platforms = await this._platformResolver
            .ResolveConfiguredPlatformsAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);
        if (platforms.Count == 0)
        {
            return new SocialAutoPostDispatchResult(trigger, 0, 0, "No social platforms are enabled and configured.", []);
        }

        SocialLinkCard? linkCard = await this.BuildLinkCardAsync(workspaceId, autoPost, title, game, streamUrl, cancellationToken).ConfigureAwait(false);

        List<Task<SocialAutoPostPlatformResult>> tasks = new(platforms.Count);
        foreach (ISocialPlatform platform in platforms)
        {
            SocialPlatformSettings platformSettings = config.GetPlatform(platform.Id);
            if (platformSettings.Enabled != true)
            {
                continue;
            }

            tasks.Add(this.PublishSinglePlatformAsync(workspaceId, platform, platformSettings, renderedText, linkCard, cancellationToken));
        }

        if (tasks.Count == 0)
        {
            return new SocialAutoPostDispatchResult(trigger, 0, 0, "No social platforms are enabled for auto-posting.", []);
        }

        SocialAutoPostPlatformResult[] outcomes = await Task.WhenAll(tasks).ConfigureAwait(false);
        int succeeded = 0;
        int failed = 0;
        foreach (SocialAutoPostPlatformResult outcome in outcomes)
        {
            if (outcome.Succeeded)
            {
                succeeded++;
            }
            else if (!outcome.Skipped)
            {
                failed++;
            }
        }

        return new SocialAutoPostDispatchResult(trigger, succeeded, failed, PlatformResults: outcomes);
    }

    /// <summary>
    /// Evaluates overflow rules, publishes to one platform, and records the returned post identifier into own-post memory.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platform">The target social platform adapter.</param>
    /// <param name="settings">Per-platform settings.</param>
    /// <param name="renderedText">The rendered post body.</param>
    /// <param name="linkCard">Optional validated link card.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The single-platform outcome.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Parallel fan-out must isolate one platform failure so remaining platforms still publish.")]
    private async Task<SocialAutoPostPlatformResult> PublishSinglePlatformAsync(
        Guid workspaceId,
        ISocialPlatform platform,
        SocialPlatformSettings settings,
        string renderedText,
        SocialLinkCard? linkCard,
        CancellationToken cancellationToken)
    {
        SocialAutoPostPreviewItem preview = SocialPostTextFormatter.Evaluate(
            platform.Id,
            platform.DisplayName,
            renderedText,
            settings);
        if (preview.WasRejected)
        {
            return new SocialAutoPostPlatformResult(platform.Id, Succeeded: false, Skipped: true, ErrorMessage: preview.RejectionReason);
        }

        try
        {
            SocialPostResult postResult = await platform
                .CreatePostAsync(preview.FinalText, linkCard, cancellationToken)
                .ConfigureAwait(false);
            if (!postResult.Succeeded)
            {
                return new SocialAutoPostPlatformResult(
                    platform.Id,
                    Succeeded: false,
                    ErrorMessage: postResult.ErrorMessage ?? "Publishing failed.");
            }

            if (!string.IsNullOrWhiteSpace(postResult.PostId))
            {
                await this._pollerService
                    .RegisterOwnPostAsync(workspaceId, platform.Id, postResult.PostId, cancellationToken)
                    .ConfigureAwait(false);
            }

            return new SocialAutoPostPlatformResult(
                platform.Id,
                Succeeded: true,
                PostId: postResult.PostId,
                PostUrl: postResult.PostUrl);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogPlatformPublishFailed(this._logger, workspaceId, platform.Id, ex);
            return new SocialAutoPostPlatformResult(platform.Id, Succeeded: false, ErrorMessage: ex.Message);
        }
    }

    /// <summary>
    /// Builds a <see cref="SocialLinkCard"/> when enabled, validating any thumbnail fetch against the 1 MiB ceiling.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="autoPost">Normalized auto-post settings.</param>
    /// <param name="title">Optional stream title.</param>
    /// <param name="game">Optional game/category name.</param>
    /// <param name="streamUrl">Optional stream URI.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The constructed <see cref="SocialLinkCard"/>, or <see langword="null"/> when disabled or missing a URI.</returns>
    private async ValueTask<SocialLinkCard?> BuildLinkCardAsync(
        Guid workspaceId,
        SocialAutoPostSettings autoPost,
        string? title,
        string? game,
        Uri? streamUrl,
        CancellationToken cancellationToken)
    {
        if (autoPost.IncludeLinkCard != true || streamUrl is null)
        {
            return null;
        }

        Uri? validatedThumbnailUrl = null;
        if (autoPost.LinkCardThumbnailUrl is not null)
        {
            SocialLinkCardFetchResult thumbnailResult = await this
                .FetchThumbnailBytesAsync(workspaceId, autoPost.LinkCardThumbnailUrl, cancellationToken)
                .ConfigureAwait(false);
            if (thumbnailResult.Succeeded)
            {
                validatedThumbnailUrl = autoPost.LinkCardThumbnailUrl;
            }
            else
            {
                LogThumbnailRejected(this._logger, workspaceId, autoPost.LinkCardThumbnailUrl, thumbnailResult.ErrorMessage ?? "rejected");
            }
        }

        return new SocialLinkCard
        {
            Url = streamUrl,
            Title = string.IsNullOrWhiteSpace(autoPost.LinkCardTitle) ? title : autoPost.LinkCardTitle.Trim(),
            Description = string.IsNullOrWhiteSpace(autoPost.LinkCardDescription) ? game : autoPost.LinkCardDescription.Trim(),
            ThumbnailUrl = validatedThumbnailUrl,
        };
    }

    /// <summary>
    /// Gets or creates the per-workspace async gate.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <returns>The workspace <see cref="SemaphoreSlim"/> instance.</returns>
    private SemaphoreSlim GetWorkspaceGate(Guid workspaceId) =>
        this._workspaceGates.GetOrAdd(workspaceId, static _ => new SemaphoreSlim(1, 1));

    /// <summary>
    /// Resolves <see cref="ISafeExternalHttpClient"/> from test override or root service provider.
    /// </summary>
    /// <returns>The safe external HTTP client, or <see langword="null"/> when unavailable.</returns>
    private ISafeExternalHttpClient? ResolveSafeHttpClient() =>
        this._safeHttpClientOverride ?? this._serviceProvider?.GetService<ISafeExternalHttpClient>();

    /// <summary>
    /// Loads persisted <see cref="SocialAutoPostState"/> from Tier-B storage.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted or empty <see cref="SocialAutoPostState"/>.</returns>
    private async ValueTask<SocialAutoPostState> LoadStateAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        string? raw = await this._keyValueStore
            .GetStringAsync(
                workspaceId,
                SocialWorkspaceDefaults.SettingsTableName,
                SocialWorkspaceDefaults.SocialSectionName,
                SocialWorkspaceDefaults.AutoPostStateVariableName,
                null,
                cancellationToken)
            .ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(raw))
        {
            return new SocialAutoPostState();
        }

        try
        {
            return JsonSerializer.Deserialize<SocialAutoPostState>(raw, _jsonOptions) ?? new SocialAutoPostState();
        }
        catch (JsonException)
        {
            return new SocialAutoPostState();
        }
    }

    /// <summary>
    /// Persists <see cref="SocialAutoPostState"/> into Tier-B storage.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="state">The state record to store.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the write operation.</returns>
    private ValueTask SaveStateAsync(Guid workspaceId, SocialAutoPostState state, CancellationToken cancellationToken) =>
        this._keyValueStore.SetAsync(
            workspaceId,
            SocialWorkspaceDefaults.SettingsTableName,
            SocialWorkspaceDefaults.SocialSectionName,
            SocialWorkspaceDefaults.AutoPostStateVariableName,
            JsonSerializer.Serialize(state, _jsonOptions),
            cancellationToken);

    /// <summary>
    /// Formats a stream uptime duration as a concise string (for example, <c>1h 23m</c> or <c>45m</c>).
    /// </summary>
    /// <param name="uptime">Optional stream uptime duration.</param>
    /// <returns>The formatted uptime string, or <see cref="string.Empty"/> when unavailable.</returns>
    private static string FormatUptime(TimeSpan? uptime)
    {
        if (!uptime.HasValue || uptime.Value < TimeSpan.Zero)
        {
            return string.Empty;
        }

        TimeSpan value = uptime.Value;
        int totalHours = (int)value.TotalHours;
        return totalHours > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{totalHours}h {value.Minutes}m")
            : string.Create(CultureInfo.InvariantCulture, $"{value.Minutes}m");
    }

    /// <summary>
    /// Looks up a trimmed metadata value case-insensitively.
    /// </summary>
    /// <param name="metadata">Optional metadata dictionary.</param>
    /// <param name="key">Target metadata key.</param>
    /// <returns>The trimmed value, or <see langword="null"/> when missing or blank.</returns>
    private static string? TryGetMetadata(IReadOnlyDictionary<string, string>? metadata, string key)
    {
        if (metadata is null)
        {
            return null;
        }

        if (metadata.TryGetValue(key, out string? exact) && !string.IsNullOrWhiteSpace(exact))
        {
            return exact.Trim();
        }

        foreach (KeyValuePair<string, string> pair in metadata)
        {
            if (string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(pair.Value))
            {
                return pair.Value.Trim();
            }
        }

        return null;
    }

    /// <summary>
    /// Parses an absolute HTTP or HTTPS URI string.
    /// </summary>
    /// <param name="rawUrl">Optional raw URI string.</param>
    /// <returns>The parsed <see cref="Uri"/>, or <see langword="null"/>.</returns>
    private static Uri? TryParseHttpUri(string? rawUrl) =>
        Uri.TryCreate(rawUrl, UriKind.Absolute, out Uri? uri)
        && (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
            ? uri
            : null;

    /// <summary>
    /// Logs a warning when publishing an auto-post to a social platform fails with an exception.
    /// </summary>
    /// <param name="logger">The target logger.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="exception">The raised exception.</param>
    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Warning,
        Message = "Social auto-post failed for workspace {WorkspaceId} ({PlatformId}).")]
    private static partial void LogPlatformPublishFailed(
        ILogger logger,
        Guid workspaceId,
        string platformId,
        Exception exception);

    /// <summary>
    /// Logs a warning when a link card thumbnail fails validation or exceeds the 1 MiB limit.
    /// </summary>
    /// <param name="logger">The target logger.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="thumbnailUri">The rejected thumbnail URI.</param>
    /// <param name="reason">The rejection reason.</param>
    [LoggerMessage(
        EventId = 2,
        Level = LogLevel.Warning,
        Message = "Omitting social link card thumbnail for workspace {WorkspaceId} ({ThumbnailUri}): {Reason}")]
    private static partial void LogThumbnailRejected(
        ILogger logger,
        Guid workspaceId,
        Uri thumbnailUri,
        string reason);
}
