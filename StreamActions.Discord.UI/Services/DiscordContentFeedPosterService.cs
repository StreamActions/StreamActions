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
using StreamActions.Abstractions.Platforms;
using StreamActions.Abstractions.Storage;
using StreamActions.Discord.Models;
using StreamActions.Discord.Rest;
using StreamActions.Discord.UI.Abstractions;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;

namespace StreamActions.Discord.UI.Services;

/// <summary>
/// Polls registered <see cref="IPlatformContentFeedProvider"/> instances (<c>twitch</c> clips and
/// <c>youtube</c> videos/Shorts), deduplicates posted items in <see cref="IWorkspaceKeyValueStore"/>,
/// and posts newly published items to configured Discord channels.
/// </summary>
public sealed partial class DiscordContentFeedPosterService
{
    #region Public Constants

    /// <summary>
    /// Key-value table storing deduplicated posted content item IDs.
    /// </summary>
    public const string PostedTable = "discord_content_feed_posted";

    #endregion Public Constants

    #region Private Constants

    /// <summary>
    /// Key-value table storing Discord settings.
    /// </summary>
    private const string _settingsTable = "discord_settings";

    /// <summary>
    /// Key-value section storing content feed poster configuration.
    /// </summary>
    private const string _feedSection = "content_feed";

    /// <summary>
    /// Key-value variable storing serialized <see cref="DiscordContentFeedConfig"/>.
    /// </summary>
    private const string _configVariable = "config";

    /// <summary>
    /// Cached JSON serializer options.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    #endregion Private Constants

    #region Private Fields

    /// <summary>
    /// Workspace key-value store persisting configuration and posted content deduplication records.
    /// </summary>
    private readonly IWorkspaceKeyValueStore _kvStore;

    /// <summary>
    /// Registered content feed providers across streaming platforms.
    /// </summary>
    private readonly IReadOnlyList<IPlatformContentFeedProvider> _feedProviders;

    /// <summary>
    /// Optional service scope factory for resolving workspace sessions.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Optional direct session provider override for unit testing.
    /// </summary>
    private readonly IDiscordWorkspaceSessionProvider? _sessionProvider;

    /// <summary>
    /// Time provider recording posted timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger for content feed polling diagnostics.
    /// </summary>
    private readonly ILogger<DiscordContentFeedPosterService> _logger;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordContentFeedPosterService"/> class for dependency injection.
    /// </summary>
    /// <param name="kvStore">The workspace key-value store.</param>
    /// <param name="feedProviders">Registered <see cref="IPlatformContentFeedProvider"/> instances.</param>
    /// <param name="scopeFactory">The DI scope factory.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="logger">Optional logger.</param>
    [ActivatorUtilitiesConstructor]
    public DiscordContentFeedPosterService(
        IWorkspaceKeyValueStore kvStore,
        IEnumerable<IPlatformContentFeedProvider> feedProviders,
        IServiceScopeFactory scopeFactory,
        TimeProvider? timeProvider = null,
        ILogger<DiscordContentFeedPosterService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(kvStore);
        ArgumentNullException.ThrowIfNull(feedProviders);
        ArgumentNullException.ThrowIfNull(scopeFactory);

        this._kvStore = kvStore;
        this._feedProviders = [.. feedProviders];
        this._scopeFactory = scopeFactory;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<DiscordContentFeedPosterService>.Instance;
    }

    #endregion Public Constructors

    #region Internal Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordContentFeedPosterService"/> class with explicit test doubles.
    /// </summary>
    /// <param name="kvStore">The workspace key-value store.</param>
    /// <param name="feedProviders">Registered <see cref="IPlatformContentFeedProvider"/> instances.</param>
    /// <param name="sessionProvider">The Discord workspace session provider.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="logger">Optional logger.</param>
    internal DiscordContentFeedPosterService(
        IWorkspaceKeyValueStore kvStore,
        IEnumerable<IPlatformContentFeedProvider> feedProviders,
        IDiscordWorkspaceSessionProvider sessionProvider,
        TimeProvider? timeProvider = null,
        ILogger<DiscordContentFeedPosterService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(kvStore);
        ArgumentNullException.ThrowIfNull(feedProviders);
        ArgumentNullException.ThrowIfNull(sessionProvider);

        this._kvStore = kvStore;
        this._feedProviders = [.. feedProviders];
        this._sessionProvider = sessionProvider;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<DiscordContentFeedPosterService>.Instance;
    }

    #endregion Internal Constructors

    #region Public Methods

    /// <summary>
    /// Loads the <see cref="DiscordContentFeedConfig"/> for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="DiscordContentFeedConfig"/>.</returns>
    public async ValueTask<DiscordContentFeedConfig> GetConfigAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        string? json = await this._kvStore
            .GetStringAsync(workspaceId, _settingsTable, _feedSection, _configVariable, ct: cancellationToken)
            .ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(json)
            ? new DiscordContentFeedConfig()
            : JsonSerializer.Deserialize<DiscordContentFeedConfig>(json, _jsonOptions) ?? new DiscordContentFeedConfig();
    }

    /// <summary>
    /// Saves <paramref name="config"/> for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="config">The content feed configuration.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    public ValueTask SaveConfigAsync(
        Guid workspaceId,
        DiscordContentFeedConfig config,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        return this._kvStore.SetAsync(workspaceId, _settingsTable, _feedSection, _configVariable, JsonSerializer.Serialize(config, _jsonOptions), cancellationToken);
    }

    /// <summary>
    /// Polls configured content feed providers for <paramref name="workspaceId"/>, deduplicates previously posted
    /// items, and posts any new items to their designated Discord channels.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The total number of new content items posted.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Feed polling failures on one provider must not prevent polling other providers.")]
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Lowercase platform identifiers are used as store sections.")]
    public async ValueTask<int> PollAndPostAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        DiscordContentFeedConfig config = await this.GetConfigAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (!config.Enabled || this._feedProviders.Count == 0)
        {
            return 0;
        }

        DiscordWorkspaceSessionLease? lease = await this.AcquireLeaseAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return 0;
        }

        await using (lease.ConfigureAwait(false))
        {
            int postedCount = 0;
            int maxResults = Math.Clamp(config.MaxItemsPerPoll, 1, 25);

            foreach (IPlatformContentFeedProvider provider in this._feedProviders)
            {
                string? targetChannelId = ResolveChannelForPlatform(config, provider.PlatformId);
                if (string.IsNullOrWhiteSpace(targetChannelId) || !DiscordSnowflake.IsValid(targetChannelId))
                {
                    continue;
                }

                try
                {
                    IReadOnlyList<PlatformContentFeedItem> items = await provider
                        .GetLatestItemsAsync(workspaceId, maxResults, cancellationToken)
                        .ConfigureAwait(false);

                    foreach (PlatformContentFeedItem item in items)
                    {
                        if (string.IsNullOrWhiteSpace(item.ContentId))
                        {
                            continue;
                        }

                        string section = provider.PlatformId.Trim().ToLower(CultureInfo.InvariantCulture);
                        string? alreadyPosted = await this._kvStore
                            .GetStringAsync(workspaceId, PostedTable, section, item.ContentId.Trim(), ct: cancellationToken)
                            .ConfigureAwait(false);

                        if (!string.IsNullOrWhiteSpace(alreadyPosted))
                        {
                            continue;
                        }

                        DiscordEmbed embed = new()
                        {
                            Title = item.Title,
                            Url = item.Url,
                            Color = string.Equals(section, "twitch", StringComparison.Ordinal) ? 0x9146FF : 0xFF0000,
                            Timestamp = item.PublishedAtUtc ?? this._timeProvider.GetUtcNow(),
                            Author = !string.IsNullOrWhiteSpace(item.AuthorName)
                                ? new DiscordEmbedAuthor { Name = item.AuthorName }
                                : null,
                            Image = item.ThumbnailUrl is not null
                                ? new DiscordEmbedMedia { Url = item.ThumbnailUrl }
                                : null,
                            Footer = new DiscordEmbedFooter
                            {
                                Text = $"{item.PlatformId} • {item.ContentType ?? "content"}",
                            },
                        };

                        _ = await lease.RestClient
                            .SendMessageAsync(
                                targetChannelId.Trim(),
                                new DiscordCreateMessageRequest
                                {
                                    Content = item.Url.AbsoluteUri,
                                    Embeds = [embed],
                                },
                                lease.WorkspaceRateLimitKey,
                                cancellationToken)
                            .ConfigureAwait(false);

                        await this._kvStore
                            .SetAsync(
                                workspaceId,
                                PostedTable,
                                section,
                                item.ContentId.Trim(),
                                this._timeProvider.GetUtcNow().ToString("O", CultureInfo.InvariantCulture),
                                cancellationToken)
                            .ConfigureAwait(false);

                        postedCount++;
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    LogFeedPollFailed(this._logger, workspaceId, provider.PlatformId, ex);
                }
            }

            return postedCount;
        }
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Resolves the target Discord channel ID configured for <paramref name="platformId"/>.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Normalized lowercase platform ID keys match store sections.")]
    private static string? ResolveChannelForPlatform(DiscordContentFeedConfig config, string platformId) =>
        platformId.Trim().ToLower(CultureInfo.InvariantCulture) switch
        {
            "twitch" => config.TwitchClipsChannelId,
            "youtube" => config.YouTubeVideosChannelId,
            _ => null,
        };

    /// <summary>
    /// Acquires a <see cref="DiscordWorkspaceSessionLease"/> for <paramref name="workspaceId"/>.
    /// </summary>
    private async ValueTask<DiscordWorkspaceSessionLease?> AcquireLeaseAsync(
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
            IDiscordWorkspaceSessionProvider? provider = scope.ServiceProvider.GetService<IDiscordWorkspaceSessionProvider>();
            return provider is not null
                ? await provider.GetSessionAsync(workspaceId, cancellationToken).ConfigureAwait(false)
                : null;
        }
    }

    #endregion Private Methods

    #region Logging

    /// <summary>
    /// Logs a warning when polling or posting a platform content feed fails.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed polling Discord content feed for platform '{PlatformId}' in workspace {WorkspaceId}.")]
    private static partial void LogFeedPollFailed(ILogger logger, Guid workspaceId, string platformId, Exception exception);

    #endregion Logging
}
