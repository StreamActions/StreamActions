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

using StreamActions.Core.Platforms;

namespace StreamActions.Core.Events;

/// <summary>
/// Thread-safe singleton tracking live stream sessions, first-chat walk-ons, and viewer lurk durations while implementing <see cref="IStreamStatusProvider"/>.
/// </summary>
public sealed class StreamSessionTracker : IStreamSessionTracker, IDisposable
{
    /// <summary>
    /// Time provider used for stream start timestamps and lurk duration calculation.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Optional fallback <see cref="DefaultStreamStatusProvider"/> kept synchronized on stream lifecycle updates.
    /// </summary>
    private readonly DefaultStreamStatusProvider? _defaultStreamStatusProvider;

    /// <summary>
    /// Synchronization lock protecting session states, spoken viewer sets, and lurk tracking dictionaries.
    /// </summary>
    private readonly Lock _syncLock = new();

    /// <summary>
    /// Per-(workspace, platform) stream session records.
    /// </summary>
    private readonly Dictionary<SessionKey, MutableSessionRecord> _sessions = [];

    /// <summary>
    /// Optional event bus subscription for <see cref="StreamLifecycleChangedEvent"/>.
    /// </summary>
    private readonly IDisposable? _lifecycleSubscription;

    /// <summary>
    /// Optional event bus subscription for <see cref="NormalizedPlatformEvent"/> channel metadata updates.
    /// </summary>
    private readonly IDisposable? _normalizedEventSubscription;

    /// <summary>
    /// Disposal flag (<c>0</c> active, <c>1</c> disposed).
    /// </summary>
    private int _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="StreamSessionTracker"/> class.
    /// </summary>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="eventBus">Optional event bus for automatic <c>stream.online</c>, <c>stream.offline</c>, and <c>channel.update</c> updates.</param>
    /// <param name="defaultStreamStatusProvider">Optional <see cref="DefaultStreamStatusProvider"/> synchronized alongside internal state.</param>
    public StreamSessionTracker(
        TimeProvider? timeProvider = null,
        IEventBus? eventBus = null,
        DefaultStreamStatusProvider? defaultStreamStatusProvider = null)
    {
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._defaultStreamStatusProvider = defaultStreamStatusProvider;

        if (eventBus is not null)
        {
            this._lifecycleSubscription = eventBus.Subscribe<StreamLifecycleChangedEvent>(this.OnStreamLifecycleChangedAsync);
            this._normalizedEventSubscription = eventBus.Subscribe<NormalizedPlatformEvent>(this.OnNormalizedPlatformEventAsync);
        }
    }

    /// <inheritdoc/>
    public void OnStreamOnline(
        Guid workspaceId,
        string platformId,
        string? streamId = null,
        string? currentGame = null,
        string? currentTitle = null,
        string? currentCategoryId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);

        string normalizedPlatform = platformId.Trim();
        string? normalizedStreamId = NormalizeOptional(streamId);
        string? normalizedGame = NormalizeOptional(currentGame);
        string? normalizedTitle = NormalizeOptional(currentTitle);
        string? normalizedCategoryId = NormalizeOptional(currentCategoryId);
        DateTimeOffset now = this._timeProvider.GetUtcNow();

        lock (this._syncLock)
        {
            SessionKey key = new(workspaceId, normalizedPlatform);
            MutableSessionRecord session = this.GetOrCreateSessionLocked(key);
            session.IsOnline = true;
            session.CurrentStreamId = normalizedStreamId;
            session.CurrentGame = normalizedGame;
            session.CurrentTitle = normalizedTitle;
            session.CurrentCategoryId = normalizedCategoryId;
            session.StartedAtUtc = now;
            session.SpokenUserIds.Clear();
            session.LurkingViewers.Clear();
        }

        this._defaultStreamStatusProvider?.SetPlatformStatus(workspaceId, normalizedPlatform, isLive: true, normalizedGame);
    }

    /// <inheritdoc/>
    public void OnStreamOffline(Guid workspaceId, string platformId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);

        string normalizedPlatform = platformId.Trim();
        string? preservedGame;

        lock (this._syncLock)
        {
            SessionKey key = new(workspaceId, normalizedPlatform);
            MutableSessionRecord session = this.GetOrCreateSessionLocked(key);
            session.IsOnline = false;
            session.CurrentStreamId = null;
            session.StartedAtUtc = null;
            session.SpokenUserIds.Clear();
            session.LurkingViewers.Clear();
            preservedGame = session.CurrentGame;
        }

        this._defaultStreamStatusProvider?.SetPlatformStatus(workspaceId, normalizedPlatform, isLive: false, preservedGame);
    }

    /// <inheritdoc/>
    public void OnChannelUpdate(
        Guid workspaceId,
        string platformId,
        string? currentGame = null,
        string? currentTitle = null,
        string? currentCategoryId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);

        string normalizedPlatform = platformId.Trim();
        string? normalizedGame = NormalizeOptional(currentGame);
        string? normalizedTitle = NormalizeOptional(currentTitle);
        string? normalizedCategoryId = NormalizeOptional(currentCategoryId);
        bool isLive;
        string? effectiveGame;

        lock (this._syncLock)
        {
            SessionKey key = new(workspaceId, normalizedPlatform);
            MutableSessionRecord session = this.GetOrCreateSessionLocked(key);
            if (currentGame is not null)
            {
                session.CurrentGame = normalizedGame;
            }

            if (currentTitle is not null)
            {
                session.CurrentTitle = normalizedTitle;
            }

            if (currentCategoryId is not null)
            {
                session.CurrentCategoryId = normalizedCategoryId;
            }

            isLive = session.IsOnline;
            effectiveGame = session.CurrentGame;
        }

        this._defaultStreamStatusProvider?.SetPlatformStatus(workspaceId, normalizedPlatform, isLive, effectiveGame);
    }

    /// <inheritdoc/>
    public StreamSessionState? GetSessionState(Guid workspaceId, string? platformId = null)
    {
        lock (this._syncLock)
        {
            if (!string.IsNullOrWhiteSpace(platformId))
            {
                SessionKey key = new(workspaceId, platformId.Trim());
                return this._sessions.TryGetValue(key, out MutableSessionRecord? found)
                    ? found.ToSnapshot(workspaceId, key.PlatformId)
                    : null;
            }

            MutableSessionRecord? firstAny = null;
            string? firstPlatform = null;

            foreach (KeyValuePair<SessionKey, MutableSessionRecord> entry in this._sessions)
            {
                if (entry.Key.WorkspaceId != workspaceId)
                {
                    continue;
                }

                if (entry.Value.IsOnline)
                {
                    return entry.Value.ToSnapshot(workspaceId, entry.Key.PlatformId);
                }

                if (firstAny is null)
                {
                    firstAny = entry.Value;
                    firstPlatform = entry.Key.PlatformId;
                }
            }

            return firstAny is not null && firstPlatform is not null
                ? firstAny.ToSnapshot(workspaceId, firstPlatform)
                : null;
        }
    }

    /// <inheritdoc/>
    public bool TryRecordFirstChatOfStream(Guid workspaceId, string platformId, string platformUserId)
    {
        if (string.IsNullOrWhiteSpace(platformId) || string.IsNullOrWhiteSpace(platformUserId))
        {
            return false;
        }

        SessionKey key = new(workspaceId, platformId.Trim());
        string normalizedUserId = platformUserId.Trim();

        lock (this._syncLock)
        {
            return this._sessions.TryGetValue(key, out MutableSessionRecord? session) && session.IsOnline && session.SpokenUserIds.Add(normalizedUserId);
        }
    }

    /// <inheritdoc/>
    public void SetLurking(Guid workspaceId, string platformId, string platformUserId, string? username = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(platformUserId);

        SessionKey key = new(workspaceId, platformId.Trim());
        string normalizedUserId = platformUserId.Trim();
        string? normalizedUsername = NormalizeOptional(username);
        DateTimeOffset now = this._timeProvider.GetUtcNow();

        lock (this._syncLock)
        {
            MutableSessionRecord session = this.GetOrCreateSessionLocked(key);
            session.LurkingViewers[normalizedUserId] = session.LurkingViewers.TryGetValue(normalizedUserId, out LurkingViewerState existing)
                ? new LurkingViewerState(
                    existing.StartedAtUtc,
                    normalizedUsername ?? existing.Username)
                : new LurkingViewerState(now, normalizedUsername);
        }
    }

    /// <inheritdoc/>
    public bool TryEndLurk(Guid workspaceId, string platformId, string platformUserId, out TimeSpan lurkDuration)
    {
        if (string.IsNullOrWhiteSpace(platformId) || string.IsNullOrWhiteSpace(platformUserId))
        {
            lurkDuration = TimeSpan.Zero;
            return false;
        }

        SessionKey key = new(workspaceId, platformId.Trim());
        string normalizedUserId = platformUserId.Trim();
        DateTimeOffset now = this._timeProvider.GetUtcNow();

        lock (this._syncLock)
        {
            if (!this._sessions.TryGetValue(key, out MutableSessionRecord? session)
                || !session.LurkingViewers.Remove(normalizedUserId, out LurkingViewerState state))
            {
                lurkDuration = TimeSpan.Zero;
                return false;
            }

            TimeSpan elapsed = now - state.StartedAtUtc;
            lurkDuration = elapsed > TimeSpan.Zero ? elapsed : TimeSpan.Zero;
            return true;
        }
    }

    /// <inheritdoc/>
    public bool IsLurking(Guid workspaceId, string platformId, string platformUserId)
    {
        if (string.IsNullOrWhiteSpace(platformId) || string.IsNullOrWhiteSpace(platformUserId))
        {
            return false;
        }

        SessionKey key = new(workspaceId, platformId.Trim());
        string normalizedUserId = platformUserId.Trim();

        lock (this._syncLock)
        {
            return this._sessions.TryGetValue(key, out MutableSessionRecord? session)
                && session.LurkingViewers.ContainsKey(normalizedUserId);
        }
    }

    /// <inheritdoc/>
    public bool IsLurkingByIdOrUsername(Guid workspaceId, string platformId, string userIdOrUsername)
    {
        if (string.IsNullOrWhiteSpace(platformId) || string.IsNullOrWhiteSpace(userIdOrUsername))
        {
            return false;
        }

        SessionKey key = new(workspaceId, platformId.Trim());
        string candidate = userIdOrUsername.Trim().TrimStart('@');

        lock (this._syncLock)
        {
            if (!this._sessions.TryGetValue(key, out MutableSessionRecord? session))
            {
                return false;
            }

            if (session.LurkingViewers.ContainsKey(candidate))
            {
                return true;
            }

            foreach (LurkingViewerState state in session.LurkingViewers.Values)
            {
                if (!string.IsNullOrWhiteSpace(state.Username)
                    && string.Equals(state.Username.TrimStart('@'), candidate, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <inheritdoc/>
    public IReadOnlyList<string> GetLurkingUserIds(Guid workspaceId, string? platformId = null)
    {
        lock (this._syncLock)
        {
            if (!string.IsNullOrWhiteSpace(platformId))
            {
                SessionKey key = new(workspaceId, platformId.Trim());
                return this._sessions.TryGetValue(key, out MutableSessionRecord? session)
                    ? [.. session.LurkingViewers.Keys]
                    : [];
            }

            HashSet<string> userIds = new(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<SessionKey, MutableSessionRecord> entry in this._sessions)
            {
                if (entry.Key.WorkspaceId != workspaceId)
                {
                    continue;
                }

                foreach (string userId in entry.Value.LurkingViewers.Keys)
                {
                    _ = userIds.Add(userId);
                }
            }

            return [.. userIds];
        }
    }

    /// <inheritdoc/>
    public ValueTask<bool> IsStreamLiveAsync(
        Guid workspaceId,
        string? platformId = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (this._syncLock)
        {
            if (!string.IsNullOrWhiteSpace(platformId))
            {
                SessionKey key = new(workspaceId, platformId.Trim());
                if (this._sessions.TryGetValue(key, out MutableSessionRecord? session))
                {
                    return ValueTask.FromResult(session.IsOnline);
                }
            }
            else
            {
                foreach (KeyValuePair<SessionKey, MutableSessionRecord> entry in this._sessions)
                {
                    if (entry.Key.WorkspaceId == workspaceId && entry.Value.IsOnline)
                    {
                        return ValueTask.FromResult(true);
                    }
                }
            }
        }

        return this._defaultStreamStatusProvider is not null
            ? this._defaultStreamStatusProvider.IsStreamLiveAsync(workspaceId, platformId, cancellationToken)
            : ValueTask.FromResult(false);
    }

    /// <inheritdoc/>
    public ValueTask<string?> GetCurrentGameCategoryAsync(
        Guid workspaceId,
        string? platformId = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (this._syncLock)
        {
            if (!string.IsNullOrWhiteSpace(platformId))
            {
                SessionKey key = new(workspaceId, platformId.Trim());
                if (this._sessions.TryGetValue(key, out MutableSessionRecord? session)
                    && session.CurrentGame is not null)
                {
                    return ValueTask.FromResult<string?>(session.CurrentGame);
                }
            }
            else
            {
                foreach (KeyValuePair<SessionKey, MutableSessionRecord> entry in this._sessions)
                {
                    if (entry.Key.WorkspaceId == workspaceId && entry.Value.IsOnline && entry.Value.CurrentGame is not null)
                    {
                        return ValueTask.FromResult<string?>(entry.Value.CurrentGame);
                    }
                }

                foreach (KeyValuePair<SessionKey, MutableSessionRecord> entry in this._sessions)
                {
                    if (entry.Key.WorkspaceId == workspaceId && entry.Value.CurrentGame is not null)
                    {
                        return ValueTask.FromResult<string?>(entry.Value.CurrentGame);
                    }
                }
            }
        }

        return this._defaultStreamStatusProvider is not null
            ? this._defaultStreamStatusProvider.GetCurrentGameCategoryAsync(workspaceId, platformId, cancellationToken)
            : ValueTask.FromResult<string?>(null);
    }

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<string>> GetActiveStreamPlatformIdsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        List<string> active = [];
        lock (this._syncLock)
        {
            foreach (KeyValuePair<SessionKey, MutableSessionRecord> entry in this._sessions)
            {
                if (entry.Key.WorkspaceId == workspaceId && entry.Value.IsOnline)
                {
                    active.Add(entry.Key.PlatformId);
                }
            }
        }

        return active.Count > 0 || this._defaultStreamStatusProvider is null
            ? ValueTask.FromResult<IReadOnlyList<string>>(active.AsReadOnly())
            : this._defaultStreamStatusProvider.GetActiveStreamPlatformIdsAsync(workspaceId, cancellationToken);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        this._lifecycleSubscription?.Dispose();
        this._normalizedEventSubscription?.Dispose();
    }

    /// <summary>
    /// Updates session state when <see cref="StreamLifecycleChangedEvent"/> is published on <see cref="IEventBus"/>.
    /// </summary>
    /// <param name="evt">The lifecycle transition event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A completed <see cref="ValueTask"/>.</returns>
    private ValueTask OnStreamLifecycleChangedAsync(StreamLifecycleChangedEvent evt, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (evt.IsOnline)
        {
            this.OnStreamOnline(evt.WorkspaceId, evt.PlatformId, evt.StreamId, evt.CategoryName, evt.Title, evt.CategoryId);
        }
        else
        {
            this.OnStreamOffline(evt.WorkspaceId, evt.PlatformId);
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Updates channel metadata when <see cref="NormalizedPlatformEvent"/> represents <c>channel.update</c>.
    /// </summary>
    /// <param name="evt">The normalized platform event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A completed <see cref="ValueTask"/>.</returns>
    private ValueTask OnNormalizedPlatformEventAsync(NormalizedPlatformEvent evt, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (string.Equals(evt.EventType, "channel.update", StringComparison.OrdinalIgnoreCase)
            || string.Equals(evt.EventType, "core.stream.channel_update", StringComparison.OrdinalIgnoreCase))
        {
            string? game = GetMetadata(evt.Metadata, "categoryName") ?? GetMetadata(evt.Metadata, "gameCategory");
            string? title = GetMetadata(evt.Metadata, "title");
            string? categoryId = GetMetadata(evt.Metadata, "categoryId");
            this.OnChannelUpdate(evt.WorkspaceId, evt.PlatformId, game, title, categoryId);
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Retrieves or creates the mutable session record for <paramref name="key"/> while holding <see cref="_syncLock"/>.
    /// </summary>
    /// <param name="key">The workspace-platform session key.</param>
    /// <returns>The mutable session record.</returns>
    private MutableSessionRecord GetOrCreateSessionLocked(SessionKey key)
    {
        if (!this._sessions.TryGetValue(key, out MutableSessionRecord? record))
        {
            record = new MutableSessionRecord();
            this._sessions[key] = record;
        }

        return record;
    }

    /// <summary>
    /// Trims an optional string and returns <see langword="null"/> if whitespace.
    /// </summary>
    /// <param name="value">The raw string value.</param>
    /// <returns>The trimmed string, or <see langword="null"/>.</returns>
    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>
    /// Extracts an optional metadata value by key.
    /// </summary>
    /// <param name="metadata">The metadata dictionary.</param>
    /// <param name="key">The metadata key.</param>
    /// <returns>The metadata value, or <see langword="null"/>.</returns>
    private static string? GetMetadata(IReadOnlyDictionary<string, string>? metadata, string key) =>
        metadata is not null && metadata.TryGetValue(key, out string? value) ? value : null;

    /// <summary>
    /// Case-insensitive key identifying a workspace platform stream session.
    /// </summary>
    /// <param name="WorkspaceId">The workspace identifier.</param>
    /// <param name="PlatformId">The platform identifier.</param>
    private readonly record struct SessionKey(Guid WorkspaceId, string PlatformId) : IEquatable<SessionKey>
    {
        /// <inheritdoc/>
        public bool Equals(SessionKey other) =>
            this.WorkspaceId == other.WorkspaceId
            && string.Equals(this.PlatformId, other.PlatformId, StringComparison.OrdinalIgnoreCase);

        /// <inheritdoc/>
        public override int GetHashCode() =>
            HashCode.Combine(this.WorkspaceId, StringComparer.OrdinalIgnoreCase.GetHashCode(this.PlatformId));
    }

    /// <summary>
    /// Captures the UTC start timestamp and optional username for a lurking viewer.
    /// </summary>
    /// <param name="StartedAtUtc">The UTC timestamp when lurk started.</param>
    /// <param name="Username">Optional viewer username.</param>
    private readonly record struct LurkingViewerState(DateTimeOffset StartedAtUtc, string? Username);

    /// <summary>
    /// Mutable per-(workspace, platform) stream session state protected by <see cref="_syncLock"/>.
    /// </summary>
    private sealed class MutableSessionRecord
    {
        /// <summary>Gets or sets a value indicating whether the stream is online.</summary>
        public bool IsOnline { get; set; }

        /// <summary>Gets or sets the active stream identifier.</summary>
        public string? CurrentStreamId { get; set; }

        /// <summary>Gets or sets the current game or category.</summary>
        public string? CurrentGame { get; set; }

        /// <summary>Gets or sets the current stream title.</summary>
        public string? CurrentTitle { get; set; }

        /// <summary>Gets or sets the current game or category identifier.</summary>
        public string? CurrentCategoryId { get; set; }

        /// <summary>Gets or sets the UTC start timestamp of the current live session.</summary>
        public DateTimeOffset? StartedAtUtc { get; set; }

        /// <summary>Gets the set of user identifiers that have spoken during the current live session.</summary>
        public HashSet<string> SpokenUserIds { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Gets the active lurking viewers keyed by platform user identifier.</summary>
        public Dictionary<string, LurkingViewerState> LurkingViewers { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Creates an immutable <see cref="StreamSessionState"/> snapshot.</summary>
        public StreamSessionState ToSnapshot(Guid workspaceId, string platformId) =>
            new(
                workspaceId,
                platformId,
                this.IsOnline,
                this.CurrentStreamId,
                this.CurrentGame,
                this.CurrentTitle,
                this.StartedAtUtc,
                this.CurrentCategoryId);
    }
}
