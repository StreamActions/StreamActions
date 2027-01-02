/*
 * This file is part of StreamActions.
 * Copyright © 2019-2027 StreamActions Team (streamactions.github.io)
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
using StreamActions.Abstractions.Storage;
using StreamActions.Discord.Models;
using StreamActions.Discord.Rest;
using StreamActions.Discord.UI.Abstractions;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;

namespace StreamActions.Discord.UI.Services;

/// <summary>
/// Manages go-live stream announcement cards in Discord, persisting <c>(ChannelId, MessageId)</c> trackers in
/// <see cref="IWorkspaceKeyValueStore"/> (<c>table = "discord_live_message_trackers"</c>), editing embeds on
/// <c>channel.update</c>, and deleting or converting to an Offline/VOD summary card on <c>stream.offline</c>.
/// </summary>
public sealed partial class DiscordLiveAnnouncementService : IDisposable
{
    #region Public Constants

    /// <summary>
    /// Key-value store table name persisting live announcement message trackers.
    /// </summary>
    public const string TrackerTable = "discord_live_message_trackers";

    /// <summary>
    /// Key-value store section name for active live announcement message trackers.
    /// </summary>
    public const string TrackerSection = "active";

    #endregion Public Constants

    #region Private Constants

    /// <summary>
    /// Key-value table storing Discord settings.
    /// </summary>
    private const string _settingsTable = "discord_settings";

    /// <summary>
    /// Key-value section storing live announcement configuration.
    /// </summary>
    private const string _liveSection = "live_announcements";

    /// <summary>
    /// Key-value variable storing serialized <see cref="DiscordLiveAnnouncementConfig"/>.
    /// </summary>
    private const string _configVariable = "config";

    /// <summary>
    /// Embed color for live stream announcements (Twitch purple / blurple).
    /// </summary>
    private const int _liveColor = 0x9146FF;

    /// <summary>
    /// Embed color for offline/VOD summary cards.
    /// </summary>
    private const int _offlineColor = 0x4F545C;

    /// <summary>
    /// Cached JSON serializer options.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    #endregion Private Constants

    #region Private Records

    /// <summary>
    /// Persisted message tracker entry stored in <see cref="TrackerTable"/>.
    /// </summary>
    /// <param name="ChannelId">Discord channel snowflake ID.</param>
    /// <param name="MessageId">Discord message snowflake ID.</param>
    /// <param name="PlatformId">Streaming platform identifier.</param>
    /// <param name="StreamChannelLogin">Streaming channel login or handle.</param>
    /// <param name="Title">Last known stream title.</param>
    /// <param name="CategoryName">Last known game or category.</param>
    /// <param name="StartedAtUtc">UTC timestamp when the stream went live.</param>
    internal sealed record LiveMessageTracker(
        string ChannelId,
        string MessageId,
        string PlatformId,
        string StreamChannelLogin,
        string? Title,
        string? CategoryName,
        DateTimeOffset StartedAtUtc);

    #endregion Private Records

    #region Private Fields

    /// <summary>
    /// Workspace key-value store persisting configs and message trackers.
    /// </summary>
    private readonly IWorkspaceKeyValueStore _kvStore;

    /// <summary>
    /// Optional service scope factory for resolving workspace sessions.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Optional direct session provider override for unit testing.
    /// </summary>
    private readonly IDiscordWorkspaceSessionProvider? _sessionProvider;

    /// <summary>
    /// Time provider driving timestamps and duration calculations.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger for live announcement diagnostics.
    /// </summary>
    private readonly ILogger<DiscordLiveAnnouncementService> _logger;

    /// <summary>
    /// Event bus subscription token for <see cref="StreamLifecycleChangedEvent"/>.
    /// </summary>
    private IDisposable? _lifecycleSubscription;

    /// <summary>
    /// Event bus subscription token for <see cref="NormalizedPlatformEvent"/>.
    /// </summary>
    private IDisposable? _normalizedSubscription;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordLiveAnnouncementService"/> class for dependency injection.
    /// </summary>
    /// <param name="kvStore">The workspace key-value store.</param>
    /// <param name="scopeFactory">The DI scope factory.</param>
    /// <param name="eventBus">Optional <see cref="IEventBus"/> to subscribe to stream lifecycle events.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="logger">Optional logger.</param>
    [ActivatorUtilitiesConstructor]
    public DiscordLiveAnnouncementService(
        IWorkspaceKeyValueStore kvStore,
        IServiceScopeFactory scopeFactory,
        IEventBus? eventBus = null,
        TimeProvider? timeProvider = null,
        ILogger<DiscordLiveAnnouncementService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(kvStore);
        ArgumentNullException.ThrowIfNull(scopeFactory);

        this._kvStore = kvStore;
        this._scopeFactory = scopeFactory;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<DiscordLiveAnnouncementService>.Instance;

        if (eventBus is not null)
        {
            this.SubscribeToEventBus(eventBus);
        }
    }

    #endregion Public Constructors

    #region Internal Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordLiveAnnouncementService"/> class with explicit test doubles.
    /// </summary>
    /// <param name="kvStore">The workspace key-value store.</param>
    /// <param name="sessionProvider">The Discord workspace session provider.</param>
    /// <param name="eventBus">Optional <see cref="IEventBus"/> to subscribe to stream lifecycle events.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="logger">Optional logger.</param>
    internal DiscordLiveAnnouncementService(
        IWorkspaceKeyValueStore kvStore,
        IDiscordWorkspaceSessionProvider sessionProvider,
        IEventBus? eventBus = null,
        TimeProvider? timeProvider = null,
        ILogger<DiscordLiveAnnouncementService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(kvStore);
        ArgumentNullException.ThrowIfNull(sessionProvider);

        this._kvStore = kvStore;
        this._sessionProvider = sessionProvider;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<DiscordLiveAnnouncementService>.Instance;

        if (eventBus is not null)
        {
            this.SubscribeToEventBus(eventBus);
        }
    }

    #endregion Internal Constructors

    #region Public Methods

    /// <summary>
    /// Loads the <see cref="DiscordLiveAnnouncementConfig"/> for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="DiscordLiveAnnouncementConfig"/>.</returns>
    public async ValueTask<DiscordLiveAnnouncementConfig> GetConfigAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        string? json = await this._kvStore
            .GetStringAsync(workspaceId, _settingsTable, _liveSection, _configVariable, ct: cancellationToken)
            .ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(json)
            ? new DiscordLiveAnnouncementConfig()
            : JsonSerializer.Deserialize<DiscordLiveAnnouncementConfig>(json, _jsonOptions) ?? new DiscordLiveAnnouncementConfig();
    }

    /// <summary>
    /// Saves <paramref name="config"/> for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="config">The live announcement configuration.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    public ValueTask SaveConfigAsync(
        Guid workspaceId,
        DiscordLiveAnnouncementConfig config,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        return this._kvStore.SetAsync(workspaceId, _settingsTable, _liveSection, _configVariable, JsonSerializer.Serialize(config, _jsonOptions), cancellationToken);
    }

    /// <summary>
    /// Handles a <see cref="StreamLifecycleChangedEvent"/> (online, metadata update, or offline).
    /// </summary>
    /// <param name="lifecycleEvent">The stream lifecycle event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    public async ValueTask HandleStreamLifecycleChangedAsync(
        StreamLifecycleChangedEvent lifecycleEvent,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(lifecycleEvent);

        if (string.Equals(lifecycleEvent.PlatformId, "discord", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        string trackerKey = BuildTrackerKey(lifecycleEvent.PlatformId, lifecycleEvent.ChannelId);
        if (lifecycleEvent.IsOnline)
        {
            LiveMessageTracker? existing = await this.LoadTrackerAsync(lifecycleEvent.WorkspaceId, trackerKey, cancellationToken).ConfigureAwait(false);
            if (existing is not null)
            {
                await this
                    .UpdateLiveAnnouncementAsync(
                        lifecycleEvent.WorkspaceId,
                        trackerKey,
                        existing,
                        lifecycleEvent.Title,
                        lifecycleEvent.CategoryName,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                await this
                    .PostLiveAnnouncementAsync(
                        lifecycleEvent.WorkspaceId,
                        trackerKey,
                        lifecycleEvent.PlatformId,
                        lifecycleEvent.ChannelId,
                        lifecycleEvent.Title,
                        lifecycleEvent.CategoryName,
                        lifecycleEvent.OccurredAtUtc == default ? this._timeProvider.GetUtcNow() : lifecycleEvent.OccurredAtUtc,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        else
        {
            await this
                .FinalizeLiveAnnouncementAsync(
                    lifecycleEvent.WorkspaceId,
                    trackerKey,
                    lifecycleEvent.Title,
                    lifecycleEvent.CategoryName,
                    lifecycleEvent.OccurredAtUtc == default ? this._timeProvider.GetUtcNow() : lifecycleEvent.OccurredAtUtc,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Handles a <see cref="NormalizedPlatformEvent"/> for <c>stream.online</c>, <c>channel.update</c>, or <c>stream.offline</c>.
    /// </summary>
    /// <param name="platformEvent">The normalized platform event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    public async ValueTask HandleNormalizedEventAsync(
        NormalizedPlatformEvent platformEvent,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(platformEvent);

        if (string.Equals(platformEvent.PlatformId, "discord", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        string? title = GetMetadata(platformEvent.Metadata, "title");
        string? category = GetMetadata(platformEvent.Metadata, "category") ?? GetMetadata(platformEvent.Metadata, "game");
        string trackerKey = BuildTrackerKey(platformEvent.PlatformId, platformEvent.ChannelId);
        DateTimeOffset occurredAt = platformEvent.OccurredAtUtc == default
            ? this._timeProvider.GetUtcNow()
            : platformEvent.OccurredAtUtc;

        if (string.Equals(platformEvent.EventType, "stream.online", StringComparison.OrdinalIgnoreCase))
        {
            await this
                .PostLiveAnnouncementAsync(
                    platformEvent.WorkspaceId,
                    trackerKey,
                    platformEvent.PlatformId,
                    platformEvent.ChannelLogin,
                    title,
                    category,
                    occurredAt,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        else if (string.Equals(platformEvent.EventType, "channel.update", StringComparison.OrdinalIgnoreCase))
        {
            LiveMessageTracker? existing = await this.LoadTrackerAsync(platformEvent.WorkspaceId, trackerKey, cancellationToken).ConfigureAwait(false);
            if (existing is not null)
            {
                await this
                    .UpdateLiveAnnouncementAsync(
                        platformEvent.WorkspaceId,
                        trackerKey,
                        existing,
                        title,
                        category,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        else if (string.Equals(platformEvent.EventType, "stream.offline", StringComparison.OrdinalIgnoreCase))
        {
            await this
                .FinalizeLiveAnnouncementAsync(
                    platformEvent.WorkspaceId,
                    trackerKey,
                    title,
                    category,
                    occurredAt,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        this._lifecycleSubscription?.Dispose();
        this._normalizedSubscription?.Dispose();
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Subscribes to <see cref="StreamLifecycleChangedEvent"/> and <see cref="NormalizedPlatformEvent"/> on <paramref name="eventBus"/>.
    /// </summary>
    private void SubscribeToEventBus(IEventBus eventBus)
    {
        this._lifecycleSubscription = eventBus.Subscribe<StreamLifecycleChangedEvent>(
            (evt, ct) => this.HandleStreamLifecycleChangedAsync(evt, ct));

        this._normalizedSubscription = eventBus.Subscribe<NormalizedPlatformEvent>(
            (evt, ct) => this.HandleNormalizedEventAsync(evt, ct));
    }

    /// <summary>
    /// Posts a new go-live announcement embed and persists its <c>(ChannelId, MessageId)</c> tracker.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Announcement delivery failures are logged without disrupting event bus publishing.")]
    private async ValueTask PostLiveAnnouncementAsync(
        Guid workspaceId,
        string trackerKey,
        string platformId,
        string channelLogin,
        string? title,
        string? categoryName,
        DateTimeOffset startedAtUtc,
        CancellationToken cancellationToken)
    {
        DiscordLiveAnnouncementConfig config = await this.GetConfigAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (!config.Enabled
            || string.IsNullOrWhiteSpace(config.AnnouncementChannelId)
            || !DiscordSnowflake.IsValid(config.AnnouncementChannelId))
        {
            return;
        }

        DiscordWorkspaceSessionLease? lease = await this.AcquireLeaseAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return;
        }

        await using (lease.ConfigureAwait(false))
        {
            try
            {
                DiscordEmbed embed = BuildLiveEmbed(platformId, channelLogin, title, categoryName, startedAtUtc);
                DiscordMessage posted = await lease.RestClient
                    .SendMessageAsync(
                        config.AnnouncementChannelId.Trim(),
                        new DiscordCreateMessageRequest
                        {
                            Content = string.IsNullOrWhiteSpace(config.MessageTemplate) ? null : config.MessageTemplate,
                            Embeds = [embed],
                        },
                        lease.WorkspaceRateLimitKey,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (!string.IsNullOrWhiteSpace(posted.Id))
                {
                    LiveMessageTracker tracker = new(
                        ChannelId: config.AnnouncementChannelId.Trim(),
                        MessageId: posted.Id,
                        PlatformId: platformId,
                        StreamChannelLogin: channelLogin,
                        Title: title,
                        CategoryName: categoryName,
                        StartedAtUtc: startedAtUtc);

                    await this.SaveTrackerAsync(workspaceId, trackerKey, tracker, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                LogLiveAnnouncementFailed(this._logger, workspaceId, ex);
            }
        }
    }

    /// <summary>
    /// Updates an existing go-live announcement embed on title or category change.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Announcement edit failures are logged without disrupting event bus publishing.")]
    private async ValueTask UpdateLiveAnnouncementAsync(
        Guid workspaceId,
        string trackerKey,
        LiveMessageTracker tracker,
        string? newTitle,
        string? newCategoryName,
        CancellationToken cancellationToken)
    {
        string effectiveTitle = string.IsNullOrWhiteSpace(newTitle) ? (tracker.Title ?? "Live Stream") : newTitle;
        string? effectiveCategory = string.IsNullOrWhiteSpace(newCategoryName) ? tracker.CategoryName : newCategoryName;

        DiscordWorkspaceSessionLease? lease = await this.AcquireLeaseAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return;
        }

        await using (lease.ConfigureAwait(false))
        {
            try
            {
                DiscordEmbed updatedEmbed = BuildLiveEmbed(
                    tracker.PlatformId,
                    tracker.StreamChannelLogin,
                    effectiveTitle,
                    effectiveCategory,
                    tracker.StartedAtUtc);

                _ = await lease.RestClient
                    .EditMessageAsync(
                        tracker.ChannelId,
                        tracker.MessageId,
                        new DiscordEditMessageRequest { Embeds = [updatedEmbed] },
                        lease.WorkspaceRateLimitKey,
                        cancellationToken)
                    .ConfigureAwait(false);

                LiveMessageTracker updatedTracker = tracker with
                {
                    Title = effectiveTitle,
                    CategoryName = effectiveCategory,
                };
                await this.SaveTrackerAsync(workspaceId, trackerKey, updatedTracker, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                LogLiveAnnouncementFailed(this._logger, workspaceId, ex);
            }
        }
    }

    /// <summary>
    /// Deletes or updates the live announcement card into an Offline/VOD summary card when the stream ends.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Offline announcement cleanup failures are logged without disrupting event bus publishing.")]
    private async ValueTask FinalizeLiveAnnouncementAsync(
        Guid workspaceId,
        string trackerKey,
        string? finalTitle,
        string? finalCategory,
        DateTimeOffset endedAtUtc,
        CancellationToken cancellationToken)
    {
        LiveMessageTracker? tracker = await this.LoadTrackerAsync(workspaceId, trackerKey, cancellationToken).ConfigureAwait(false);
        if (tracker is null)
        {
            return;
        }

        DiscordLiveAnnouncementConfig config = await this.GetConfigAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        DiscordWorkspaceSessionLease? lease = await this.AcquireLeaseAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return;
        }

        await using (lease.ConfigureAwait(false))
        {
            try
            {
                if (config.DeleteOnOffline)
                {
                    await lease.RestClient
                        .DeleteMessageAsync(
                            tracker.ChannelId,
                            tracker.MessageId,
                            "Stream went offline",
                            lease.WorkspaceRateLimitKey,
                            cancellationToken)
                        .ConfigureAwait(false);
                }
                else
                {
                    TimeSpan duration = endedAtUtc >= tracker.StartedAtUtc
                        ? endedAtUtc - tracker.StartedAtUtc
                        : TimeSpan.Zero;

                    DiscordEmbed offlineEmbed = new()
                    {
                        Title = $"{tracker.StreamChannelLogin} is now Offline (VOD Summary)",
                        Description = finalTitle ?? tracker.Title ?? "Stream ended",
                        Color = _offlineColor,
                        Timestamp = endedAtUtc,
                        Fields =
                        [
                            new() { Name = "Platform", Value = tracker.PlatformId, Inline = true },
                            new() { Name = "Category", Value = finalCategory ?? tracker.CategoryName ?? "—", Inline = true },
                            new() { Name = "Duration", Value = string.Create(CultureInfo.InvariantCulture, $"{(int)duration.TotalHours}h {duration.Minutes}m"), Inline = true },
                        ],
                    };

                    _ = await lease.RestClient
                        .EditMessageAsync(
                            tracker.ChannelId,
                            tracker.MessageId,
                            new DiscordEditMessageRequest { Content = string.Empty, Embeds = [offlineEmbed] },
                            lease.WorkspaceRateLimitKey,
                            cancellationToken)
                        .ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                LogLiveAnnouncementFailed(this._logger, workspaceId, ex);
            }
            finally
            {
                _ = await this._kvStore.DeleteAsync(workspaceId, TrackerTable, TrackerSection, trackerKey, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Builds the live stream Discord embed card.
    /// </summary>
    private static DiscordEmbed BuildLiveEmbed(
        string platformId,
        string channelLogin,
        string? title,
        string? categoryName,
        DateTimeOffset startedAtUtc) => new()
        {
            Title = $"{channelLogin} is LIVE on {platformId}!",
            Description = string.IsNullOrWhiteSpace(title) ? "Live stream started" : title,
            Color = _liveColor,
            Timestamp = startedAtUtc,
            Fields =
            [
                new() { Name = "Platform", Value = platformId, Inline = true },
                new() { Name = "Category", Value = string.IsNullOrWhiteSpace(categoryName) ? "Just Chatting" : categoryName, Inline = true },
            ],
        };

    /// <summary>
    /// Loads a persisted <see cref="LiveMessageTracker"/> from <see cref="IWorkspaceKeyValueStore"/>.
    /// </summary>
    private async ValueTask<LiveMessageTracker?> LoadTrackerAsync(
        Guid workspaceId,
        string trackerKey,
        CancellationToken cancellationToken)
    {
        string? json = await this._kvStore
            .GetStringAsync(workspaceId, TrackerTable, TrackerSection, trackerKey, ct: cancellationToken)
            .ConfigureAwait(false);

        return string.IsNullOrWhiteSpace(json)
            ? null
            : JsonSerializer.Deserialize<LiveMessageTracker>(json, _jsonOptions);
    }

    /// <summary>
    /// Saves a <see cref="LiveMessageTracker"/> to <see cref="IWorkspaceKeyValueStore"/>.
    /// </summary>
    private ValueTask SaveTrackerAsync(
        Guid workspaceId,
        string trackerKey,
        LiveMessageTracker tracker,
        CancellationToken cancellationToken) =>
        this._kvStore.SetAsync(workspaceId, TrackerTable, TrackerSection, trackerKey, JsonSerializer.Serialize(tracker, _jsonOptions), cancellationToken);

    /// <summary>
    /// Builds the normalized tracker key for a platform and channel.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Tracker keys normalize platform identifiers to lowercase.")]
    private static string BuildTrackerKey(string platformId, string channelId) =>
        $"{platformId.Trim().ToLower(CultureInfo.InvariantCulture)}:{channelId.Trim()}";

    /// <summary>
    /// Reads an optional metadata string safely.
    /// </summary>
    private static string? GetMetadata(IReadOnlyDictionary<string, string>? metadata, string key) =>
        metadata is not null && metadata.TryGetValue(key, out string? value) && !string.IsNullOrWhiteSpace(value)
            ? value.Trim()
            : null;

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
    /// Logs a warning when posting, editing, or deleting a Discord live announcement fails.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed updating Discord live stream announcement for workspace {WorkspaceId}.")]
    private static partial void LogLiveAnnouncementFailed(ILogger logger, Guid workspaceId, Exception exception);

    #endregion Logging
}
