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

using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Loyalty;

/// <summary>
/// Thread-safe write-behind cache entry separating viewer identity state (<see cref="IsIdentityDirty"/>)
/// from coalesced telemetry deltas (<see cref="IsTelemetryDirty"/>).
/// </summary>
[SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform, user, and login identifiers to lowercase invariant.")]
public sealed class ViewerProfileCacheEntry
{
    /// <summary>
    /// Synchronization lock protecting all mutable state in this entry.
    /// </summary>
    private readonly Lock _lock = new();

    /// <summary>
    /// Profile identifier seeded from persistence, or a newly generated identifier for unpersisted viewers.
    /// </summary>
    private Guid _profileId;

    /// <summary>
    /// Last known login handle stored in or pending flush to persistence.
    /// </summary>
    private string _lastKnownLogin;

    /// <summary>
    /// Last known display name stored in or pending flush to persistence.
    /// </summary>
    private string _lastKnownDisplayName;

    /// <summary>
    /// Timestamp when the current pending identity change was observed.
    /// </summary>
    private DateTimeOffset _identityObservedAtUtc;

    /// <summary>
    /// Indicates whether identity fields differ from persistence and require an identity flush.
    /// </summary>
    private bool _isIdentityDirty;

    /// <summary>
    /// Watch-time seconds persisted prior to or seeded at cache creation.
    /// </summary>
    private long _seededWatchTimeSeconds;

    /// <summary>
    /// Watch-time seconds flushed after cache creation.
    /// </summary>
    private long _flushedWatchTimeSeconds;

    /// <summary>
    /// Watch-time seconds currently in flight to persistence.
    /// </summary>
    private long _inFlightWatchTimeSeconds;

    /// <summary>
    /// Watch-time seconds buffered and pending flush.
    /// </summary>
    private long _watchTimeSecondsDelta;

    /// <summary>
    /// Chat XP persisted prior to or seeded at cache creation.
    /// </summary>
    private long _seededChatXp;

    /// <summary>
    /// Chat XP flushed after cache creation.
    /// </summary>
    private long _flushedChatXp;

    /// <summary>
    /// Chat XP currently in flight to persistence.
    /// </summary>
    private long _inFlightChatXp;

    /// <summary>
    /// Chat XP buffered and pending flush.
    /// </summary>
    private long _chatXpDelta;

    /// <summary>
    /// Points balance seeded from persistence.
    /// </summary>
    private long _seededPoints;

    /// <summary>
    /// Indicates whether the viewer has ever followed the channel.
    /// </summary>
    private bool _hasEverFollowed;

    /// <summary>
    /// Timestamp of the viewer's first recorded follow, if any.
    /// </summary>
    private DateTimeOffset? _firstFollowedAtUtc;

    /// <summary>
    /// Latest observed watch or chat activity timestamp.
    /// </summary>
    private DateTimeOffset? _lastActivityAtUtc;

    /// <summary>
    /// Timestamp of the last chat XP award for cooldown enforcement.
    /// </summary>
    private DateTimeOffset? _lastXpAwardedAtUtc;

    /// <summary>
    /// Timestamp when the profile was last updated.
    /// </summary>
    private DateTimeOffset _updatedAtUtc;

    /// <summary>
    /// Indicates whether buffered telemetry deltas or activity timestamps require a telemetry flush.
    /// </summary>
    private bool _isTelemetryDirty;

    /// <summary>
    /// Initializes a new instance of the <see cref="ViewerProfileCacheEntry"/> class.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The normalized platform identifier.</param>
    /// <param name="platformUserId">The normalized platform user identifier.</param>
    /// <param name="lastKnownLogin">The initial known login handle.</param>
    /// <param name="lastKnownDisplayName">The initial known display name.</param>
    /// <param name="isIdentityDirty">Whether the initial identity needs to be flushed.</param>
    public ViewerProfileCacheEntry(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        string lastKnownLogin = "",
        string lastKnownDisplayName = "",
        bool isIdentityDirty = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(platformUserId);

        this.WorkspaceId = workspaceId;
        this.PlatformId = platformId.Trim().ToLowerInvariant();
        this.PlatformUserId = platformUserId.Trim().ToLowerInvariant();
        this._profileId = Guid.CreateVersion7();
        this._lastKnownLogin = (lastKnownLogin ?? string.Empty).Trim().ToLowerInvariant();
        this._lastKnownDisplayName = (lastKnownDisplayName ?? string.Empty).Trim();
        this._isIdentityDirty = isIdentityDirty;
    }

    /// <summary>
    /// Gets the canonical viewer profile identifier associated with this cache entry.
    /// </summary>
    public Guid ProfileId
    {
        get
        {
            lock (this._lock)
            {
                return this._profileId;
            }
        }
    }

    /// <summary>
    /// Gets the workspace identifier.
    /// </summary>
    public Guid WorkspaceId { get; }

    /// <summary>
    /// Gets the normalized platform identifier.
    /// </summary>
    public string PlatformId { get; }

    /// <summary>
    /// Gets the normalized platform-specific user identifier.
    /// </summary>
    public string PlatformUserId { get; }

    /// <summary>
    /// Gets the cached last known login handle.
    /// </summary>
    public string LastKnownLogin
    {
        get
        {
            lock (this._lock)
            {
                return this._lastKnownLogin;
            }
        }
    }

    /// <summary>
    /// Gets the cached last known display name.
    /// </summary>
    public string LastKnownDisplayName
    {
        get
        {
            lock (this._lock)
            {
                return this._lastKnownDisplayName;
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether identity metadata has un-flushed changes.
    /// </summary>
    public bool IsIdentityDirty
    {
        get
        {
            lock (this._lock)
            {
                return this._isIdentityDirty;
            }
        }
    }

    /// <summary>
    /// Gets the buffered watch-time delta in seconds awaiting flush.
    /// </summary>
    public long WatchTimeSecondsDelta
    {
        get
        {
            lock (this._lock)
            {
                return this._watchTimeSecondsDelta;
            }
        }
    }

    /// <summary>
    /// Gets the buffered chat XP delta awaiting flush.
    /// </summary>
    public long ChatXpDelta
    {
        get
        {
            lock (this._lock)
            {
                return this._chatXpDelta;
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether telemetry deltas or activity timestamps have un-flushed changes.
    /// </summary>
    public bool IsTelemetryDirty
    {
        get
        {
            lock (this._lock)
            {
                return this._isTelemetryDirty;
            }
        }
    }

    /// <summary>
    /// Gets the latest observed activity timestamp.
    /// </summary>
    public DateTimeOffset? LastActivityAtUtc
    {
        get
        {
            lock (this._lock)
            {
                return this._lastActivityAtUtc;
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether the viewer has ever followed the channel.
    /// </summary>
    public bool HasEverFollowed
    {
        get
        {
            lock (this._lock)
            {
                return this._hasEverFollowed;
            }
        }
    }

    /// <summary>
    /// Creates a <see cref="ViewerProfileCacheEntry"/> seeded from a persisted <see cref="ViewerLoyaltyProfile"/> with <see cref="IsIdentityDirty"/> set to <see langword="false"/>.
    /// </summary>
    /// <param name="profile">The persisted profile snapshot.</param>
    /// <returns>A seeded <see cref="ViewerProfileCacheEntry"/>.</returns>
    public static ViewerProfileCacheEntry FromPersisted(ViewerLoyaltyProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        ViewerProfileCacheEntry entry = new(
            profile.WorkspaceId,
            profile.PlatformId,
            profile.PlatformUserId,
            profile.LastKnownLogin,
            profile.LastKnownDisplayName,
            isIdentityDirty: false);

        lock (entry._lock)
        {
            entry._profileId = profile.Id;
            entry._seededPoints = profile.Points;
            entry._seededWatchTimeSeconds = profile.WatchTimeSeconds;
            entry._seededChatXp = profile.ChatXp;
            entry._hasEverFollowed = profile.HasEverFollowed;
            entry._firstFollowedAtUtc = profile.FirstFollowedAtUtc;
            entry._lastActivityAtUtc = profile.LastActivityAtUtc;
            entry._updatedAtUtc = profile.UpdatedAtUtc;
        }

        return entry;
    }

    /// <summary>
    /// Compares observed login and display name against cached identity values using <c>.Trim().ToLowerInvariant()</c> and <see cref="StringComparison.Ordinal"/>,
    /// marking <see cref="IsIdentityDirty"/> only when either value differs.
    /// </summary>
    /// <param name="currentLogin">The currently observed login handle.</param>
    /// <param name="currentDisplayName">The currently observed display name.</param>
    /// <param name="observedAtUtc">Optional UTC observation timestamp.</param>
    /// <returns><see langword="true"/> if the identity changed and was marked dirty; otherwise, <see langword="false"/>.</returns>
    public bool ObserveIdentity(
        string currentLogin,
        string currentDisplayName,
        DateTimeOffset? observedAtUtc = null)
    {
        string trimmedLogin = (currentLogin ?? string.Empty).Trim();
        string normalizedLogin = trimmedLogin.ToLowerInvariant();
        string trimmedDisplayName = (currentDisplayName ?? string.Empty).Trim();
        string normalizedDisplayName = trimmedDisplayName.ToLowerInvariant();

        lock (this._lock)
        {
            string cachedLogin = this._lastKnownLogin.Trim().ToLowerInvariant();
            string cachedDisplayName = this._lastKnownDisplayName.Trim().ToLowerInvariant();

            if (string.Equals(cachedLogin, normalizedLogin, StringComparison.Ordinal)
                && string.Equals(cachedDisplayName, normalizedDisplayName, StringComparison.Ordinal))
            {
                return false;
            }

            this._lastKnownLogin = normalizedLogin;
            this._lastKnownDisplayName = trimmedDisplayName;
            if (observedAtUtc.HasValue)
            {
                this._identityObservedAtUtc = observedAtUtc.Value;
                this._updatedAtUtc = observedAtUtc.Value;
            }

            this._isIdentityDirty = true;
            return true;
        }
    }

    /// <summary>
    /// Coalesces watch-time seconds into the buffered telemetry delta and marks <see cref="IsTelemetryDirty"/>.
    /// </summary>
    /// <param name="seconds">The non-negative watch time seconds to add.</param>
    /// <param name="activityAtUtc">Optional UTC activity timestamp.</param>
    public void AddWatchTimeDelta(long seconds, DateTimeOffset? activityAtUtc = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(seconds);

        lock (this._lock)
        {
            bool changed = false;
            if (seconds > 0L)
            {
                this._watchTimeSecondsDelta += seconds;
                changed = true;
            }

            if (activityAtUtc.HasValue && (!this._lastActivityAtUtc.HasValue || activityAtUtc.Value > this._lastActivityAtUtc.Value))
            {
                this._lastActivityAtUtc = activityAtUtc.Value;
                changed = true;
            }

            if (changed)
            {
                this._isTelemetryDirty = true;
            }
        }
    }

    /// <summary>
    /// Coalesces chat XP into the buffered telemetry delta and marks <see cref="IsTelemetryDirty"/>.
    /// </summary>
    /// <param name="xp">The non-negative chat XP to add.</param>
    /// <param name="activityAtUtc">Optional UTC activity timestamp.</param>
    public void AddChatXpDelta(long xp, DateTimeOffset? activityAtUtc = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(xp);

        lock (this._lock)
        {
            bool changed = false;
            if (xp > 0L)
            {
                this._chatXpDelta += xp;
                changed = true;
            }

            if (activityAtUtc.HasValue && (!this._lastActivityAtUtc.HasValue || activityAtUtc.Value > this._lastActivityAtUtc.Value))
            {
                this._lastActivityAtUtc = activityAtUtc.Value;
                changed = true;
            }

            if (changed)
            {
                this._isTelemetryDirty = true;
            }
        }
    }

    /// <summary>
    /// Updates the viewer's last activity timestamp and marks <see cref="IsTelemetryDirty"/> if newer.
    /// </summary>
    /// <param name="activityAtUtc">The UTC activity timestamp.</param>
    public void RecordActivity(DateTimeOffset activityAtUtc)
    {
        lock (this._lock)
        {
            if (!this._lastActivityAtUtc.HasValue || activityAtUtc > this._lastActivityAtUtc.Value)
            {
                this._lastActivityAtUtc = activityAtUtc;
                this._isTelemetryDirty = true;
            }
        }
    }

    /// <summary>
    /// Checks and consumes the per-viewer chat XP cooldown, adding <paramref name="xpAmount"/> atomically when eligible.
    /// </summary>
    /// <param name="now">The current UTC timestamp.</param>
    /// <param name="cooldown">The required cooldown duration between XP awards.</param>
    /// <param name="xpAmount">The XP amount to award if eligible.</param>
    /// <returns>A tuple indicating whether XP was awarded along with the previous and updated effective chat XP totals.</returns>
    public (bool Awarded, long PreviousTotalXp, long NewTotalXp) TryAwardChatXp(
        DateTimeOffset now,
        TimeSpan cooldown,
        long xpAmount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(xpAmount);

        lock (this._lock)
        {
            long previousTotalXp = this._seededChatXp + this._flushedChatXp + this._inFlightChatXp + this._chatXpDelta;
            if (this._lastXpAwardedAtUtc.HasValue && (now - this._lastXpAwardedAtUtc.Value) < cooldown)
            {
                return (false, previousTotalXp, previousTotalXp);
            }

            this._lastXpAwardedAtUtc = now;
            if (xpAmount > 0L)
            {
                this._chatXpDelta += xpAmount;
            }

            if (!this._lastActivityAtUtc.HasValue || now > this._lastActivityAtUtc.Value)
            {
                this._lastActivityAtUtc = now;
            }

            this._isTelemetryDirty = true;
            return (true, previousTotalXp, previousTotalXp + xpAmount);
        }
    }

    /// <summary>
    /// Updates cached follow state after a follow record is persisted.
    /// </summary>
    /// <param name="firstFollowedAtUtc">The preserved first follow UTC timestamp.</param>
    /// <param name="login">Optional updated login handle.</param>
    /// <param name="displayName">Optional updated display name.</param>
    public void ApplyFollowState(DateTimeOffset firstFollowedAtUtc, string? login, string? displayName)
    {
        lock (this._lock)
        {
            this._hasEverFollowed = true;
            this._firstFollowedAtUtc ??= firstFollowedAtUtc;

            if (!string.IsNullOrWhiteSpace(login))
            {
                this._lastKnownLogin = login.Trim().ToLowerInvariant();
            }

            if (!string.IsNullOrWhiteSpace(displayName))
            {
                this._lastKnownDisplayName = displayName.Trim();
            }
        }
    }

    /// <summary>
    /// Atomically drains pending identity changes for persistence, clearing <see cref="IsIdentityDirty"/>.
    /// </summary>
    /// <param name="fallbackTimestampUtc">Fallback timestamp used if no explicit observation timestamp was recorded.</param>
    /// <param name="item">Receives the drained <see cref="ViewerIdentityFlushItem"/> when dirty.</param>
    /// <returns><see langword="true"/> if an identity item was drained; otherwise, <see langword="false"/>.</returns>
    public bool TryDrainIdentity(DateTimeOffset fallbackTimestampUtc, out ViewerIdentityFlushItem? item)
    {
        lock (this._lock)
        {
            if (!this._isIdentityDirty)
            {
                item = null;
                return false;
            }

            DateTimeOffset observedAt = this._identityObservedAtUtc == default
                ? fallbackTimestampUtc
                : this._identityObservedAtUtc;

            item = new ViewerIdentityFlushItem(
                this.WorkspaceId,
                this.PlatformId,
                this.PlatformUserId,
                this._lastKnownLogin,
                this._lastKnownDisplayName,
                observedAt);

            this._isIdentityDirty = false;
            return true;
        }
    }

    /// <summary>
    /// Restores <see cref="IsIdentityDirty"/> after a failed identity flush.
    /// </summary>
    /// <param name="failedItem">The failed flush item.</param>
    public void RestoreIdentityFailure(ViewerIdentityFlushItem failedItem)
    {
        ArgumentNullException.ThrowIfNull(failedItem);

        lock (this._lock)
        {
            if (this._identityObservedAtUtc == default || failedItem.ObservedAtUtc >= this._identityObservedAtUtc)
            {
                this._identityObservedAtUtc = failedItem.ObservedAtUtc;
            }

            this._isIdentityDirty = true;
        }
    }

    /// <summary>
    /// Atomically drains buffered telemetry deltas for persistence, resetting deltas and clearing <see cref="IsTelemetryDirty"/>.
    /// </summary>
    /// <param name="item">Receives the drained <see cref="ViewerTelemetryFlushItem"/> when dirty.</param>
    /// <returns><see langword="true"/> if a telemetry item was drained; otherwise, <see langword="false"/>.</returns>
    public bool TryDrainTelemetry(out ViewerTelemetryFlushItem? item)
    {
        lock (this._lock)
        {
            if (!this._isTelemetryDirty)
            {
                item = null;
                return false;
            }

            item = new ViewerTelemetryFlushItem(
                this.WorkspaceId,
                this.PlatformId,
                this.PlatformUserId,
                this._watchTimeSecondsDelta,
                this._chatXpDelta,
                this._lastActivityAtUtc);

            this._inFlightWatchTimeSeconds += this._watchTimeSecondsDelta;
            this._inFlightChatXp += this._chatXpDelta;
            this._watchTimeSecondsDelta = 0L;
            this._chatXpDelta = 0L;
            this._isTelemetryDirty = false;
            return true;
        }
    }

    /// <summary>
    /// Acknowledges that a drained telemetry batch persisted successfully.
    /// </summary>
    /// <param name="flushedItem">The persisted telemetry item.</param>
    public void AcknowledgeTelemetryFlushed(ViewerTelemetryFlushItem flushedItem)
    {
        ArgumentNullException.ThrowIfNull(flushedItem);

        lock (this._lock)
        {
            this._inFlightWatchTimeSeconds = Math.Max(0L, this._inFlightWatchTimeSeconds - flushedItem.WatchTimeSecondsDelta);
            this._inFlightChatXp = Math.Max(0L, this._inFlightChatXp - flushedItem.ChatXpDelta);
            this._flushedWatchTimeSeconds += flushedItem.WatchTimeSecondsDelta;
            this._flushedChatXp += flushedItem.ChatXpDelta;
        }
    }

    /// <summary>
    /// Restores buffered telemetry deltas and <see cref="IsTelemetryDirty"/> after a failed telemetry flush.
    /// </summary>
    /// <param name="failedItem">The failed telemetry item.</param>
    public void RestoreTelemetryFailure(ViewerTelemetryFlushItem failedItem)
    {
        ArgumentNullException.ThrowIfNull(failedItem);

        lock (this._lock)
        {
            this._inFlightWatchTimeSeconds = Math.Max(0L, this._inFlightWatchTimeSeconds - failedItem.WatchTimeSecondsDelta);
            this._inFlightChatXp = Math.Max(0L, this._inFlightChatXp - failedItem.ChatXpDelta);
            this._watchTimeSecondsDelta += failedItem.WatchTimeSecondsDelta;
            this._chatXpDelta += failedItem.ChatXpDelta;

            if (failedItem.LastActivityAtUtc.HasValue
                && (!this._lastActivityAtUtc.HasValue || failedItem.LastActivityAtUtc.Value > this._lastActivityAtUtc.Value))
            {
                this._lastActivityAtUtc = failedItem.LastActivityAtUtc.Value;
            }

            this._isTelemetryDirty = true;
        }
    }

    /// <summary>
    /// Updates the canonical <see cref="ProfileId"/> associated with this cache entry.
    /// </summary>
    /// <param name="profileId">The canonical profile identifier.</param>
    public void UpdateProfileId(Guid profileId)
    {
        if (profileId == Guid.Empty)
        {
            return;
        }

        lock (this._lock)
        {
            this._profileId = profileId;
        }
    }

    /// <summary>
    /// Updates the cached last XP award timestamp so sibling linked identities respect canonical cooldowns.
    /// </summary>
    /// <param name="awardedAtUtc">The UTC timestamp when XP was last awarded.</param>
    public void SyncLastXpAwardedAtUtc(DateTimeOffset awardedAtUtc)
    {
        lock (this._lock)
        {
            if (!this._lastXpAwardedAtUtc.HasValue || awardedAtUtc > this._lastXpAwardedAtUtc.Value)
            {
                this._lastXpAwardedAtUtc = awardedAtUtc;
            }
        }
    }

    /// <summary>
    /// Records telemetry flushed by a sibling linked identity sharing the same canonical <see cref="ProfileId"/>.
    /// </summary>
    /// <param name="watchTimeSecondsFlushed">The watch-time seconds flushed by the sibling identity.</param>
    /// <param name="chatXpFlushed">The chat XP flushed by the sibling identity.</param>
    /// <param name="lastActivityAtUtc">The optional latest activity timestamp flushed by the sibling identity.</param>
    public void ApplySiblingFlushedTelemetry(
        long watchTimeSecondsFlushed,
        long chatXpFlushed,
        DateTimeOffset? lastActivityAtUtc)
    {
        lock (this._lock)
        {
            this._flushedWatchTimeSeconds += watchTimeSecondsFlushed;
            this._flushedChatXp += chatXpFlushed;
            if (lastActivityAtUtc.HasValue && (!this._lastActivityAtUtc.HasValue || lastActivityAtUtc.Value > this._lastActivityAtUtc.Value))
            {
                this._lastActivityAtUtc = lastActivityAtUtc.Value;
            }
        }
    }

    /// <summary>
    /// Returns a snapshot of this entry's un-flushed (in-flight + buffered) telemetry deltas and follow state for canonical aggregation.
    /// </summary>
    /// <returns>A tuple of un-flushed watch-time seconds, un-flushed chat XP, total effective chat XP, latest activity timestamp, follow flag, and first follow timestamp.</returns>
    public (
        long PendingWatchTimeSeconds,
        long PendingChatXp,
        long EntryTotalChatXp,
        DateTimeOffset? LastActivityAtUtc,
        bool HasEverFollowed,
        DateTimeOffset? FirstFollowedAtUtc) GetPendingTelemetrySnapshot()
    {
        lock (this._lock)
        {
            return (
                this._inFlightWatchTimeSeconds + this._watchTimeSecondsDelta,
                this._inFlightChatXp + this._chatXpDelta,
                this._seededChatXp + this._flushedChatXp + this._inFlightChatXp + this._chatXpDelta,
                this._lastActivityAtUtc,
                this._hasEverFollowed,
                this._firstFollowedAtUtc);
        }
    }

    /// <summary>
    /// Builds an effective <see cref="ViewerLoyaltyProfile"/> combining persisted state (when supplied) with un-flushed buffered deltas.
    /// </summary>
    /// <param name="persisted">The persisted profile snapshot, or <see langword="null"/> if not yet persisted.</param>
    /// <param name="fallbackNowUtc">Fallback UTC timestamp if no update timestamp is recorded.</param>
    /// <returns>The effective <see cref="ViewerLoyaltyProfile"/> snapshot.</returns>
    public ViewerLoyaltyProfile ToEffectiveProfile(ViewerLoyaltyProfile? persisted, DateTimeOffset fallbackNowUtc) =>
        this.ToEffectiveProfile(persisted, fallbackNowUtc, 0L, 0L, null, false, null);

    /// <summary>
    /// Builds an effective <see cref="ViewerLoyaltyProfile"/> combining persisted state with un-flushed buffered deltas
    /// from this identity and any linked sibling identities sharing the same canonical profile.
    /// </summary>
    /// <param name="persisted">The persisted profile snapshot, or <see langword="null"/> if not yet persisted.</param>
    /// <param name="fallbackNowUtc">Fallback UTC timestamp if no update timestamp is recorded.</param>
    /// <param name="siblingPendingWatchTimeSeconds">Un-flushed watch-time seconds buffered on sibling linked identities.</param>
    /// <param name="siblingPendingChatXp">Un-flushed chat XP buffered on sibling linked identities.</param>
    /// <param name="siblingLastActivityAtUtc">Latest activity timestamp observed on sibling linked identities.</param>
    /// <param name="siblingHasEverFollowed">Whether any sibling linked identity observed a follow.</param>
    /// <param name="siblingFirstFollowedAtUtc">First follow timestamp observed on sibling linked identities.</param>
    /// <returns>The effective <see cref="ViewerLoyaltyProfile"/> snapshot.</returns>
    public ViewerLoyaltyProfile ToEffectiveProfile(
        ViewerLoyaltyProfile? persisted,
        DateTimeOffset fallbackNowUtc,
        long siblingPendingWatchTimeSeconds,
        long siblingPendingChatXp,
        DateTimeOffset? siblingLastActivityAtUtc,
        bool siblingHasEverFollowed,
        DateTimeOffset? siblingFirstFollowedAtUtc)
    {
        lock (this._lock)
        {
            DateTimeOffset? combinedLocalActivity = Latest(this._lastActivityAtUtc, siblingLastActivityAtUtc);
            DateTimeOffset? combinedFirstFollow = Earliest(this._firstFollowedAtUtc, siblingFirstFollowedAtUtc);

            if (persisted is not null)
            {
                DateTimeOffset? effectiveActivity = Latest(persisted.LastActivityAtUtc, combinedLocalActivity);
                string effectiveLogin = this._isIdentityDirty && !string.IsNullOrWhiteSpace(this._lastKnownLogin)
                    ? this._lastKnownLogin
                    : persisted.LastKnownLogin;
                string effectiveDisplayName = this._isIdentityDirty && !string.IsNullOrWhiteSpace(this._lastKnownDisplayName)
                    ? this._lastKnownDisplayName
                    : persisted.LastKnownDisplayName;

                return persisted with
                {
                    LastKnownLogin = effectiveLogin,
                    LastKnownDisplayName = effectiveDisplayName,
                    WatchTimeSeconds = persisted.WatchTimeSeconds + this._inFlightWatchTimeSeconds + this._watchTimeSecondsDelta + siblingPendingWatchTimeSeconds,
                    ChatXp = persisted.ChatXp + this._inFlightChatXp + this._chatXpDelta + siblingPendingChatXp,
                    HasEverFollowed = persisted.HasEverFollowed || this._hasEverFollowed || siblingHasEverFollowed,
                    FirstFollowedAtUtc = Earliest(persisted.FirstFollowedAtUtc, combinedFirstFollow),
                    LastActivityAtUtc = effectiveActivity,
                };
            }

            return new ViewerLoyaltyProfile(
                this._profileId,
                this.WorkspaceId,
                this.PlatformId,
                this.PlatformUserId,
                this._lastKnownLogin,
                this._lastKnownDisplayName,
                this._seededPoints,
                this._seededWatchTimeSeconds + this._flushedWatchTimeSeconds + this._inFlightWatchTimeSeconds + this._watchTimeSecondsDelta + siblingPendingWatchTimeSeconds,
                this._seededChatXp + this._flushedChatXp + this._inFlightChatXp + this._chatXpDelta + siblingPendingChatXp,
                this._updatedAtUtc == default ? fallbackNowUtc : this._updatedAtUtc,
                this._hasEverFollowed || siblingHasEverFollowed,
                combinedFirstFollow,
                combinedLocalActivity);
        }
    }

    /// <summary>
    /// Clears dirty flags upon GDPR cache eviction so any concurrent flush ignores this evicted instance.
    /// </summary>
    public void ClearOnEviction()
    {
        lock (this._lock)
        {
            this._isIdentityDirty = false;
            this._isTelemetryDirty = false;
            this._watchTimeSecondsDelta = 0L;
            this._chatXpDelta = 0L;
        }
    }

    /// <summary>
    /// Returns the earlier of two optional UTC timestamps.
    /// </summary>
    private static DateTimeOffset? Earliest(DateTimeOffset? a, DateTimeOffset? b) =>
        (a, b) switch
        {
            (null, null) => null,
            (not null, null) => a,
            (null, not null) => b,
            (not null, not null) => a.Value <= b.Value ? a.Value : b.Value,
        };

    /// <summary>
    /// Returns the later of two optional UTC timestamps.
    /// </summary>
    private static DateTimeOffset? Latest(DateTimeOffset? a, DateTimeOffset? b) =>
        (a, b) switch
        {
            (null, null) => null,
            (not null, null) => a,
            (null, not null) => b,
            (not null, not null) => a.Value >= b.Value ? a.Value : b.Value,
        };
}
