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

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace StreamActions.Core.Events;

/// <summary>
/// Represents an emitted gift subscription announcement payload produced by <see cref="IGiftSubDebounceAggregator"/>.
/// </summary>
/// <param name="WorkspaceId">The workspace identifier.</param>
/// <param name="PlatformId">The platform identifier.</param>
/// <param name="ChannelId">The channel identifier.</param>
/// <param name="ChannelLogin">The channel login name.</param>
/// <param name="GifterUserId">The gifter's platform user identifier or fallback key.</param>
/// <param name="GifterDisplayName">The gifter's display name.</param>
/// <param name="Tier">The subscription tier label (for example, <c>1</c>, <c>2</c>, or <c>3</c>).</param>
/// <param name="TotalCount">The total number of gifted subscriptions in the emitted announcement.</param>
/// <param name="Recipients">The recipient display names included in the announcement.</param>
/// <param name="AnnouncementMessage">The formatted summary announcement message.</param>
/// <param name="OccurredAtUtc">The UTC timestamp of the latest event in the window.</param>
/// <param name="Metadata">Optional metadata carried from the source event.</param>
public sealed record GiftSubAnnouncementPayload(
    Guid WorkspaceId,
    string PlatformId,
    string ChannelId,
    string ChannelLogin,
    string GifterUserId,
    string GifterDisplayName,
    string Tier,
    int TotalCount,
    IReadOnlyList<string> Recipients,
    string AnnouncementMessage,
    DateTimeOffset OccurredAtUtc,
    IReadOnlyDictionary<string, string>? Metadata = null);

/// <summary>
/// Represents the immediate outcome of submitting a gift subscription event to <see cref="IGiftSubDebounceAggregator"/>.
/// </summary>
/// <param name="LedgerInvoked">Whether the immediate ledger callback was executed for the gift event.</param>
/// <param name="BufferedForDebounce">Whether announcement output was buffered into a sliding debounce window.</param>
/// <param name="AnnouncedImmediately">Whether an announcement payload was emitted immediately.</param>
/// <param name="EmittedAnnouncement">The emitted announcement payload when <paramref name="AnnouncedImmediately"/> is <see langword="true"/>.</param>
public sealed record GiftSubSubmissionResult(
    bool LedgerInvoked,
    bool BufferedForDebounce,
    bool AnnouncedImmediately,
    GiftSubAnnouncementPayload? EmittedAnnouncement = null);

/// <summary>
/// Aggregates gift subscription events across a configurable sliding window per gifter and channel according to <see cref="GiftSubAnnouncementMode"/>.
/// </summary>
public interface IGiftSubDebounceAggregator
{
    /// <summary>
    /// Submits a gift subscription event, always invoking <paramref name="ledgerCallback"/> immediately while buffering or emitting presentation output according to <paramref name="mode"/>.
    /// </summary>
    /// <param name="giftSubEvent">The normalized gift subscription event.</param>
    /// <param name="mode">The configured <see cref="GiftSubAnnouncementMode"/>.</param>
    /// <param name="debounceWindow">Optional sliding window duration; defaults to 2 seconds.</param>
    /// <param name="ledgerCallback">Optional callback invoked immediately for ledger/action processing regardless of mode.</param>
    /// <param name="announcementCallback">Optional callback invoked when an announcement payload is emitted.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="GiftSubSubmissionResult"/> describing the immediate handling.</returns>
    ValueTask<GiftSubSubmissionResult> SubmitAsync(
        NormalizedPlatformEvent giftSubEvent,
        GiftSubAnnouncementMode mode,
        TimeSpan? debounceWindow = null,
        Func<NormalizedPlatformEvent, CancellationToken, ValueTask>? ledgerCallback = null,
        Func<GiftSubAnnouncementPayload, CancellationToken, ValueTask>? announcementCallback = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Flushes all sliding windows whose expiration instant has elapsed at the current <see cref="TimeProvider"/> time.
    /// </summary>
    /// <param name="announcementCallback">Optional callback override used for emitted announcements lacking a per-submission callback.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The list of <see cref="GiftSubAnnouncementPayload"/> announcements emitted during this flush.</returns>
    ValueTask<IReadOnlyList<GiftSubAnnouncementPayload>> FlushDueWindowsAsync(
        Func<GiftSubAnnouncementPayload, CancellationToken, ValueTask>? announcementCallback = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Thread-safe <see cref="TimeProvider"/>-driven 4-mode sliding-window implementation of <see cref="IGiftSubDebounceAggregator"/>.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="GiftSubDebounceAggregator"/> class.
/// </remarks>
/// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
/// <param name="defaultWindow">Optional default sliding window duration; defaults to 2 seconds.</param>
/// <param name="defaultAnnouncementCallback">Optional default callback invoked when a debounced announcement is emitted.</param>
/// <param name="logger">Optional logger instance.</param>
public sealed partial class GiftSubDebounceAggregator(
    TimeProvider? timeProvider = null,
    TimeSpan? defaultWindow = null,
    Func<GiftSubAnnouncementPayload, CancellationToken, ValueTask>? defaultAnnouncementCallback = null,
    ILogger<GiftSubDebounceAggregator>? logger = null) : IGiftSubDebounceAggregator, IDisposable
{
    /// <summary>
    /// Default sliding debounce window duration (2 seconds).
    /// </summary>
    private static readonly TimeSpan _defaultDebounceWindow = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Maximum number of individual recipient names rendered before summarizing the remainder.
    /// </summary>
    private const int _maxListedRecipients = 5;

    /// <summary>
    /// Time provider driving sliding window deadlines and timers.
    /// </summary>
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <summary>
    /// Default sliding debounce window duration.
    /// </summary>
    private readonly TimeSpan _defaultWindow = defaultWindow is not null && defaultWindow.Value > TimeSpan.Zero
            ? defaultWindow.Value
            : _defaultDebounceWindow;

    /// <summary>
    /// Optional default announcement callback invoked when a window flushes without a submission-specific callback.
    /// </summary>
    private readonly Func<GiftSubAnnouncementPayload, CancellationToken, ValueTask>? _defaultAnnouncementCallback = defaultAnnouncementCallback;

    /// <summary>
    /// Logger for debounce flush diagnostics.
    /// </summary>
    private readonly ILogger<GiftSubDebounceAggregator> _logger = logger ?? NullLogger<GiftSubDebounceAggregator>.Instance;

    /// <summary>
    /// Synchronization lock protecting active sliding windows and pending async flush tasks.
    /// </summary>
    private readonly Lock _lock = new();

    /// <summary>
    /// Active sliding windows keyed by <see cref="GiftSubWindowKey"/>.
    /// </summary>
    private readonly Dictionary<GiftSubWindowKey, MutableGiftSubWindow> _windows = [];

    /// <summary>
    /// Tracks in-flight asynchronous timer callbacks so <see cref="FlushDueWindowsAsync"/> can await completion.
    /// </summary>
    private readonly List<Task> _inFlightCallbacks = [];

    /// <summary>
    /// Disposal state flag (<c>0</c> when active, <c>1</c> when disposed).
    /// </summary>
    private int _disposed;

    /// <inheritdoc />
    public async ValueTask<GiftSubSubmissionResult> SubmitAsync(
        NormalizedPlatformEvent giftSubEvent,
        GiftSubAnnouncementMode mode,
        TimeSpan? debounceWindow = null,
        Func<NormalizedPlatformEvent, CancellationToken, ValueTask>? ledgerCallback = null,
        Func<GiftSubAnnouncementPayload, CancellationToken, ValueTask>? announcementCallback = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(giftSubEvent);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();

        if (ledgerCallback is not null)
        {
            await ledgerCallback(giftSubEvent, cancellationToken).ConfigureAwait(false);
        }

        if (mode == GiftSubAnnouncementMode.Disabled)
        {
            return new GiftSubSubmissionResult(
                LedgerInvoked: ledgerCallback is not null,
                BufferedForDebounce: false,
                AnnouncedImmediately: false,
                EmittedAnnouncement: null);
        }

        string tier = ExtractTier(giftSubEvent.Metadata);
        int declaredCount = ExtractGiftCount(giftSubEvent.Metadata);
        string gifterDisplay = ResolveGifterDisplayName(giftSubEvent);
        string gifterKey = ResolveGifterKey(giftSubEvent, gifterDisplay);
        string? recipientName = ResolveRecipientName(giftSubEvent);
        DateTimeOffset now = this._timeProvider.GetUtcNow();

        if (mode == GiftSubAnnouncementMode.Individual)
        {
            List<string> recipients = string.IsNullOrWhiteSpace(recipientName) ? [] : [recipientName];
            string message = FormatAnnouncementMessage(gifterDisplay, declaredCount, tier, recipients);
            GiftSubAnnouncementPayload payload = new(
                giftSubEvent.WorkspaceId,
                giftSubEvent.PlatformId,
                giftSubEvent.ChannelId,
                giftSubEvent.ChannelLogin,
                gifterKey,
                gifterDisplay,
                tier,
                declaredCount,
                recipients,
                message,
                giftSubEvent.OccurredAtUtc == default ? now : giftSubEvent.OccurredAtUtc,
                giftSubEvent.Metadata);

            Func<GiftSubAnnouncementPayload, CancellationToken, ValueTask>? callback = announcementCallback ?? this._defaultAnnouncementCallback;
            if (callback is not null)
            {
                await callback(payload, cancellationToken).ConfigureAwait(false);
            }

            return new GiftSubSubmissionResult(
                LedgerInvoked: ledgerCallback is not null,
                BufferedForDebounce: false,
                AnnouncedImmediately: true,
                EmittedAnnouncement: payload);
        }

        TimeSpan effectiveWindow = debounceWindow is not null && debounceWindow.Value > TimeSpan.Zero
            ? debounceWindow.Value
            : this._defaultWindow;
        GiftSubWindowKey windowKey = new(
            giftSubEvent.WorkspaceId,
            NormalizePlatformId(giftSubEvent.PlatformId),
            giftSubEvent.ChannelId.Trim(),
            gifterKey);

        lock (this._lock)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);

            if (!this._windows.TryGetValue(windowKey, out MutableGiftSubWindow? window))
            {
                window = new MutableGiftSubWindow(
                    windowKey,
                    giftSubEvent.ChannelLogin,
                    gifterDisplay,
                    tier,
                    mode)
                {
                    Timer = this._timeProvider.CreateTimer(
                        this.OnWindowTimerElapsed,
                        windowKey,
                        effectiveWindow,
                        Timeout.InfiniteTimeSpan)
                };
                this._windows[windowKey] = window;
            }
            else
            {
                window.Mode = mode;
                window.Tier = tier;
                window.GifterDisplayName = gifterDisplay;
                _ = window.Timer?.Change(effectiveWindow, Timeout.InfiniteTimeSpan);
            }

            window.EventCount++;
            window.MaxDeclaredCount = Math.Max(window.MaxDeclaredCount, declaredCount);
            window.LatestOccurredAtUtc = giftSubEvent.OccurredAtUtc == default ? now : giftSubEvent.OccurredAtUtc;
            window.LatestMetadata = giftSubEvent.Metadata;
            window.ExpiresAtUtc = now + effectiveWindow;

            if (announcementCallback is not null)
            {
                window.Callback = announcementCallback;
            }

            if (!string.IsNullOrWhiteSpace(recipientName))
            {
                window.Recipients.Add(recipientName);
            }
        }

        return new GiftSubSubmissionResult(
            LedgerInvoked: ledgerCallback is not null,
            BufferedForDebounce: true,
            AnnouncedImmediately: false,
            EmittedAnnouncement: null);
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<GiftSubAnnouncementPayload>> FlushDueWindowsAsync(
        Func<GiftSubAnnouncementPayload, CancellationToken, ValueTask>? announcementCallback = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        List<MutableGiftSubWindow> dueWindows = [];
        List<Task> pendingCallbacks;

        lock (this._lock)
        {
            foreach (KeyValuePair<GiftSubWindowKey, MutableGiftSubWindow> entry in this._windows)
            {
                if (now >= entry.Value.ExpiresAtUtc)
                {
                    dueWindows.Add(entry.Value);
                }
            }

            foreach (MutableGiftSubWindow due in dueWindows)
            {
                _ = this._windows.Remove(due.Key);
                due.Timer?.Dispose();
                due.Timer = null;
            }

            pendingCallbacks = [.. this._inFlightCallbacks];
        }

        if (pendingCallbacks.Count > 0)
        {
            await Task.WhenAll(pendingCallbacks).ConfigureAwait(false);
        }

        List<GiftSubAnnouncementPayload> emitted = [];
        foreach (MutableGiftSubWindow window in dueWindows)
        {
            GiftSubAnnouncementPayload? payload = BuildEmittedPayload(window);
            if (payload is null)
            {
                continue;
            }

            emitted.Add(payload);
            Func<GiftSubAnnouncementPayload, CancellationToken, ValueTask>? callback =
                announcementCallback ?? window.Callback ?? this._defaultAnnouncementCallback;
            if (callback is not null)
            {
                await callback(payload, cancellationToken).ConfigureAwait(false);
            }
        }

        return emitted;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        lock (this._lock)
        {
            foreach (MutableGiftSubWindow window in this._windows.Values)
            {
                window.Timer?.Dispose();
                window.Timer = null;
            }

            this._windows.Clear();
            this._inFlightCallbacks.Clear();
        }
    }

    /// <summary>
    /// Timer callback invoked when a sliding window expires on <see cref="_timeProvider"/>.
    /// </summary>
    /// <param name="state">The <see cref="GiftSubWindowKey"/> identifying the window.</param>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Timer callback exceptions must be isolated and logged.")]
    private void OnWindowTimerElapsed(object? state)
    {
        if (state is not GiftSubWindowKey windowKey || Volatile.Read(ref this._disposed) != 0)
        {
            return;
        }

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        MutableGiftSubWindow? dueWindow = null;

        lock (this._lock)
        {
            if (this._windows.TryGetValue(windowKey, out MutableGiftSubWindow? candidate) && now >= candidate.ExpiresAtUtc)
            {
                _ = this._windows.Remove(windowKey);
                candidate.Timer?.Dispose();
                candidate.Timer = null;
                dueWindow = candidate;
            }
        }

        if (dueWindow is null)
        {
            return;
        }

        GiftSubAnnouncementPayload? payload = BuildEmittedPayload(dueWindow);
        if (payload is null)
        {
            return;
        }

        Func<GiftSubAnnouncementPayload, CancellationToken, ValueTask>? callback =
            dueWindow.Callback ?? this._defaultAnnouncementCallback;
        if (callback is null)
        {
            return;
        }

        try
        {
            ValueTask vt = callback(payload, CancellationToken.None);
            if (!vt.IsCompletedSuccessfully)
            {
                Task asyncTask = AwaitCallbackSafelyAsync(vt, payload.WorkspaceId, this._logger);
                lock (this._lock)
                {
                    if (Volatile.Read(ref this._disposed) == 0)
                    {
                        this._inFlightCallbacks.Add(asyncTask);
                    }
                }

                _ = asyncTask.ContinueWith(
                    t =>
                    {
                        lock (this._lock)
                        {
                            _ = this._inFlightCallbacks.Remove(t);
                        }
                    },
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }
        }
        catch (Exception ex)
        {
            LogDebounceCallbackError(this._logger, payload.WorkspaceId, ex);
        }
    }

    /// <summary>
    /// Awaits an asynchronous debounce announcement callback and logs any unhandled exceptions.
    /// </summary>
    /// <param name="valueTask">The callback value task.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="logger">The logger instance.</param>
    /// <returns>A task representing completion of the callback.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Background timer callback exceptions must be caught and logged.")]
    private static async Task AwaitCallbackSafelyAsync(
        ValueTask valueTask,
        Guid workspaceId,
        ILogger logger)
    {
        try
        {
            await valueTask.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogDebounceCallbackError(logger, workspaceId, ex);
        }
    }

    /// <summary>
    /// Builds the final announcement payload for an expired debounce window according to its <see cref="GiftSubAnnouncementMode"/>.
    /// </summary>
    /// <param name="window">The expired debounce window.</param>
    /// <returns>A <see cref="GiftSubAnnouncementPayload"/>, or <see langword="null"/> when output is suppressed.</returns>
    private static GiftSubAnnouncementPayload? BuildEmittedPayload(MutableGiftSubWindow window)
    {
        int totalCount = Math.Max(window.EventCount, window.MaxDeclaredCount);

        if (window.Mode == GiftSubAnnouncementMode.Disabled)
        {
            return null;
        }

        if (window.Mode == GiftSubAnnouncementMode.SingleOnly && totalCount != 1)
        {
            return null;
        }

        IReadOnlyList<string> recipients = [.. window.Recipients];
        string message = FormatAnnouncementMessage(window.GifterDisplayName, totalCount, window.Tier, recipients);

        return new GiftSubAnnouncementPayload(
            window.Key.WorkspaceId,
            window.Key.PlatformId,
            window.Key.ChannelId,
            window.ChannelLogin,
            window.Key.GifterUserId,
            window.GifterDisplayName,
            window.Tier,
            totalCount,
            recipients,
            message,
            window.LatestOccurredAtUtc,
            window.LatestMetadata);
    }

    /// <summary>
    /// Formats a human-readable gift subscription announcement message summarizing gifter, count, tier, and recipients.
    /// </summary>
    /// <param name="gifterDisplayName">The gifter display name.</param>
    /// <param name="totalCount">The total number of gifted subscriptions.</param>
    /// <param name="tier">The subscription tier label.</param>
    /// <param name="recipients">The recipient display names.</param>
    /// <returns>The formatted announcement string.</returns>
    private static string FormatAnnouncementMessage(
        string gifterDisplayName,
        int totalCount,
        string tier,
        IReadOnlyList<string> recipients)
    {
        string noun = totalCount == 1 ? "sub" : "subs";
        string recipientsSummary = recipients.Count switch
        {
            0 => "the community",
            <= _maxListedRecipients => string.Join(", ", recipients),
            _ => string.Create(
                CultureInfo.InvariantCulture,
                $"{string.Join(", ", recipients.Take(_maxListedRecipients))}, and {recipients.Count - _maxListedRecipients} others"),
        };

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{gifterDisplayName} gifted {totalCount} Tier {tier} {noun} to {recipientsSummary}!");
    }

    /// <summary>
    /// Extracts the subscription tier from event metadata, defaulting to <c>1</c>.
    /// </summary>
    /// <param name="metadata">Optional event metadata.</param>
    /// <returns>The tier label string.</returns>
    private static string ExtractTier(IReadOnlyDictionary<string, string>? metadata) => metadata is not null
            && metadata.TryGetValue("tier", out string? rawTier)
            && !string.IsNullOrWhiteSpace(rawTier)
            ? rawTier.Trim()
            : "1";

    /// <summary>
    /// Extracts the gift subscription count from event metadata, defaulting to <c>1</c>.
    /// </summary>
    /// <param name="metadata">Optional event metadata.</param>
    /// <returns>A positive integer gift count.</returns>
    private static int ExtractGiftCount(IReadOnlyDictionary<string, string>? metadata) =>
        metadata is not null
            && metadata.TryGetValue("giftCount", out string? rawGiftCount)
            && int.TryParse(rawGiftCount, NumberStyles.Integer, CultureInfo.InvariantCulture, out int giftCount)
            && giftCount > 0
            ? giftCount
            : metadata is not null
                && metadata.TryGetValue("total", out string? rawTotal)
                && int.TryParse(rawTotal, NumberStyles.Integer, CultureInfo.InvariantCulture, out int total)
                && total > 0
                ? total
                : 1;

    /// <summary>
    /// Resolves the gifter display name from the normalized platform event.
    /// </summary>
    /// <param name="giftSubEvent">The normalized event.</param>
    /// <returns>The gifter display name or fallback label.</returns>
    private static string ResolveGifterDisplayName(NormalizedPlatformEvent giftSubEvent) =>
        !string.IsNullOrWhiteSpace(giftSubEvent.ActorDisplayName)
            ? giftSubEvent.ActorDisplayName.Trim()
            : !string.IsNullOrWhiteSpace(giftSubEvent.ActorLogin)
                ? giftSubEvent.ActorLogin.Trim()
                : !string.IsNullOrWhiteSpace(giftSubEvent.ActorUserId)
                    ? giftSubEvent.ActorUserId.Trim()
                    : "Anonymous";

    /// <summary>
    /// Resolves a stable gifter identifier key for grouping sliding windows.
    /// </summary>
    /// <param name="giftSubEvent">The normalized event.</param>
    /// <param name="fallbackDisplayName">Fallback gifter name when user identifier is absent.</param>
    /// <returns>The normalized gifter key.</returns>
    private static string ResolveGifterKey(NormalizedPlatformEvent giftSubEvent, string fallbackDisplayName) =>
        !string.IsNullOrWhiteSpace(giftSubEvent.ActorUserId)
            ? giftSubEvent.ActorUserId.Trim()
            : !string.IsNullOrWhiteSpace(giftSubEvent.ActorLogin)
                ? giftSubEvent.ActorLogin.Trim()
                : fallbackDisplayName;

    /// <summary>
    /// Resolves the recipient display name or login from the normalized platform event, if present.
    /// </summary>
    /// <param name="giftSubEvent">The normalized event.</param>
    /// <returns>The recipient name, or <see langword="null"/> if not supplied.</returns>
    private static string? ResolveRecipientName(NormalizedPlatformEvent giftSubEvent) =>
        !string.IsNullOrWhiteSpace(giftSubEvent.TargetDisplayName)
            ? giftSubEvent.TargetDisplayName.Trim()
            : !string.IsNullOrWhiteSpace(giftSubEvent.TargetLogin)
                ? giftSubEvent.TargetLogin.Trim()
                : !string.IsNullOrWhiteSpace(giftSubEvent.TargetUserId)
                    ? giftSubEvent.TargetUserId.Trim()
                    : null;

    /// <summary>
    /// Normalizes a platform identifier to lowercase invariant.
    /// </summary>
    /// <param name="platformId">The raw platform identifier.</param>
    /// <returns>The normalized platform identifier.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform identifiers to lowercase invariant.")]
    private static string NormalizePlatformId(string platformId) => platformId.Trim().ToLowerInvariant();

    /// <summary>
    /// Logs a non-fatal exception thrown by a debounced announcement callback.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="exception">The exception thrown by the callback.</param>
    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to emit debounced gift subscription announcement for workspace {WorkspaceId}.")]
    private static partial void LogDebounceCallbackError(ILogger logger, Guid workspaceId, Exception exception);

    /// <summary>
    /// Composite key isolating gift subscription sliding windows by workspace, platform, channel, and gifter.
    /// </summary>
    /// <param name="WorkspaceId">The workspace identifier.</param>
    /// <param name="PlatformId">The normalized platform identifier.</param>
    /// <param name="ChannelId">The channel identifier.</param>
    /// <param name="GifterUserId">The gifter user identifier or fallback key.</param>
    private readonly record struct GiftSubWindowKey(
        Guid WorkspaceId,
        string PlatformId,
        string ChannelId,
        string GifterUserId);

    /// <summary>
    /// Mutable state for an active gift subscription sliding window.
    /// </summary>
    /// <param name="key">The window composite key.</param>
    /// <param name="channelLogin">The channel login name.</param>
    /// <param name="gifterDisplayName">The gifter display name.</param>
    /// <param name="tier">The subscription tier.</param>
    /// <param name="mode">The active announcement mode.</param>
    private sealed class MutableGiftSubWindow(
        GiftSubWindowKey key,
        string channelLogin,
        string gifterDisplayName,
        string tier,
        GiftSubAnnouncementMode mode)
    {
        /// <summary>Gets the window composite key.</summary>
        public GiftSubWindowKey Key { get; } = key;

        /// <summary>Gets the channel login name.</summary>
        public string ChannelLogin { get; } = channelLogin;

        /// <summary>Gets or sets the gifter display name.</summary>
        public string GifterDisplayName { get; set; } = gifterDisplayName;

        /// <summary>Gets or sets the subscription tier label.</summary>
        public string Tier { get; set; } = tier;

        /// <summary>Gets or sets the active announcement mode.</summary>
        public GiftSubAnnouncementMode Mode { get; set; } = mode;

        /// <summary>Gets or sets the number of gift events observed in this window.</summary>
        public int EventCount { get; set; }

        /// <summary>Gets or sets the maximum platform-declared gift count observed in this window.</summary>
        public int MaxDeclaredCount { get; set; }

        /// <summary>Gets the list of recipient display names collected in this window.</summary>
        public List<string> Recipients { get; } = [];

        /// <summary>Gets or sets the sliding expiration UTC timestamp.</summary>
        public DateTimeOffset ExpiresAtUtc { get; set; }

        /// <summary>Gets or sets the latest event occurrence UTC timestamp.</summary>
        public DateTimeOffset LatestOccurredAtUtc { get; set; }

        /// <summary>Gets or sets the latest event metadata.</summary>
        public IReadOnlyDictionary<string, string>? LatestMetadata { get; set; }

        /// <summary>Gets or sets the optional submission callback.</summary>
        public Func<GiftSubAnnouncementPayload, CancellationToken, ValueTask>? Callback { get; set; }

        /// <summary>Gets or sets the timer scheduled for <see cref="ExpiresAtUtc"/>.</summary>
        public ITimer? Timer { get; set; }
    }
}
