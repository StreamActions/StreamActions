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
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Events;
using StreamActions.Core.Loyalty;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace StreamActions.Core.Timers;

/// <summary>
/// Thread-safe multi-instance stream countdown timer service implementing <see cref="TimeProvider"/>-anchored
/// countdown evaluation, cumulative duration caps, all 5 zero-crossing modes, smart 30-minute pre-stream buffering
/// and post-stream offline grace windows, per-platform and third-party trigger matrices, and deduplication.
/// </summary>
public sealed partial class CountdownTimerService : ICountdownTimerService, IDisposable
{
    /// <summary>
    /// Duration of the smart pre-stream buffering and post-stream offline grace windows.
    /// </summary>
    public static TimeSpan SmartSessionWindowDuration { get; } = TimeSpan.FromMinutes(30);

    /// <summary>
    /// Maximum number of pre-stream buffered triggers retained per timer session.
    /// </summary>
    public const int MaxBufferedEntries = 500;

    /// <summary>
    /// Shared JSON serializer options for platform trigger matrix persistence.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Backing timer persistence store (falls back to an in-memory store when omitted).
    /// </summary>
    private readonly ICountdownTimerStore _store;

    /// <summary>
    /// Time provider driving all timestamps, elapsed calculations, and smart session windows.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Optional currency exchange rate service used when platform amount rules convert foreign currencies.
    /// </summary>
    private readonly ICurrencyExchangeRateService? _currencyExchangeRateService;

    /// <summary>
    /// Optional viewer profile service used to check permanent <c>HasEverFollowed</c> history.
    /// </summary>
    private readonly IViewerProfileService? _viewerProfileService;

    /// <summary>
    /// Logger for countdown timer diagnostics.
    /// </summary>
    private readonly ILogger<CountdownTimerService> _logger;

    /// <summary>
    /// Per-timer semaphores serializing mutations and transition evaluations.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _timerLocks = new();

    /// <summary>
    /// Per-timer ephemeral session runtime state (deduplication sets and pre-stream trigger buffer).
    /// </summary>
    private readonly ConcurrentDictionary<Guid, TimerSessionRuntimeState> _sessionStates = new();

    /// <summary>
    /// Disposal guard flag (<c>0</c> active, <c>1</c> disposed).
    /// </summary>
    private int _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="CountdownTimerService"/> class.
    /// </summary>
    /// <param name="store">Optional persistence store; defaults to an in-memory store when <see langword="null"/>.</param>
    /// <param name="currencyExchangeRateService">Optional currency exchange rate service.</param>
    /// <param name="viewerProfileService">Optional viewer profile service for permanent follow deduplication.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger.</param>
    [ActivatorUtilitiesConstructor]
    public CountdownTimerService(
        ICountdownTimerStore? store = null,
        ICurrencyExchangeRateService? currencyExchangeRateService = null,
        IViewerProfileService? viewerProfileService = null,
        TimeProvider? timeProvider = null,
        ILogger<CountdownTimerService>? logger = null)
    {
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._store = store ?? new InMemoryCountdownTimerStore(this._timeProvider);
        this._currencyExchangeRateService = currencyExchangeRateService;
        this._viewerProfileService = viewerProfileService;
        this._logger = logger ?? NullLogger<CountdownTimerService>.Instance;
    }

    /// <inheritdoc />
    public event EventHandler<CountdownTimerChangedEventArgs>? TimerChanged;

    /// <inheritdoc />
    public async ValueTask<WorkspaceCountdownTimer> CreateTimerAsync(
        CreateCountdownTimerRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Name);
        ArgumentOutOfRangeException.ThrowIfNegative(request.InitialDurationSeconds);
        if (request.MaxTotalDurationSeconds.HasValue)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(request.MaxTotalDurationSeconds.Value, request.InitialDurationSeconds);
        }

        if (request.DefaultExternalAppIncreaseSeconds < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                request.DefaultExternalAppIncreaseSeconds,
                "DefaultExternalAppIncreaseSeconds cannot be negative.");
        }

        string trimmedName = Truncate(request.Name.Trim(), 128);
        string slug = NormalizeSlug(string.IsNullOrWhiteSpace(request.TimerSlug) ? trimmedName : request.TimerSlug);

        WorkspaceCountdownTimer? duplicate = await this._store
            .GetTimerBySlugOrNameAsync(request.WorkspaceId, slug, cancellationToken)
            .ConfigureAwait(false);
        if (duplicate is not null && string.Equals(duplicate.TimerSlug, slug, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"A countdown timer with slug '{slug}' already exists in this workspace.");
        }

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        WorkspaceCountdownTimer entity = new()
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = request.WorkspaceId,
            Name = trimmedName,
            TimerSlug = slug,
            InitialDurationSeconds = request.InitialDurationSeconds,
            MaxTotalDurationSeconds = request.MaxTotalDurationSeconds,
            DisplayTemplate = string.IsNullOrWhiteSpace(request.DisplayTemplate) ? "{timeleft}" : Truncate(request.DisplayTemplate.Trim(), 512),
            ZeroMode = request.ZeroMode,
            ZeroCustomText = string.IsNullOrWhiteSpace(request.ZeroCustomText) ? null : Truncate(request.ZeroCustomText.Trim(), 512),
            AllowIncreaseWhilePaused = request.AllowIncreaseWhilePaused,
            DefaultExternalAppIncreaseSeconds = request.DefaultExternalAppIncreaseSeconds,
            RunStatus = CountdownTimerRunStatus.Stopped,
            SessionState = CountdownTimerSessionState.Idle,
            RemainingSecondsAtAnchor = request.InitialDurationSeconds,
            CumulativeNetIncreaseSeconds = 0,
            StateAnchoredAtUtc = null,
            StreamSessionStartedAtUtc = null,
            OfflineGraceStartedAtUtc = null,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };

        WorkspaceCountdownTimer saved = await this._store.UpsertTimerAsync(entity, cancellationToken).ConfigureAwait(false);
        _ = this._sessionStates.GetOrAdd(saved.Id, static _ => new TimerSessionRuntimeState());
        this.NotifyChanged(saved.WorkspaceId, saved.Id, "created");
        return saved;
    }

    /// <inheritdoc />
    public async ValueTask<WorkspaceCountdownTimer> UpdateTimerAsync(
        UpdateCountdownTimerRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Name);
        ArgumentOutOfRangeException.ThrowIfNegative(request.InitialDurationSeconds);
        if (request.MaxTotalDurationSeconds.HasValue)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(request.MaxTotalDurationSeconds.Value, request.InitialDurationSeconds);
        }

        if (request.DefaultExternalAppIncreaseSeconds < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                request.DefaultExternalAppIncreaseSeconds,
                "DefaultExternalAppIncreaseSeconds cannot be negative.");
        }

        SemaphoreSlim timerLock = this.GetTimerLock(request.TimerId);
        await timerLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspaceCountdownTimer timer = await this._store
                .GetTimerByIdAsync(request.WorkspaceId, request.TimerId, cancellationToken)
                .ConfigureAwait(false)
                ?? throw new KeyNotFoundException($"Countdown timer '{request.TimerId}' was not found.");

            string trimmedName = Truncate(request.Name.Trim(), 128);
            string slug = NormalizeSlug(string.IsNullOrWhiteSpace(request.TimerSlug) ? trimmedName : request.TimerSlug);

            WorkspaceCountdownTimer? conflicting = await this._store
                .GetTimerBySlugOrNameAsync(request.WorkspaceId, slug, cancellationToken)
                .ConfigureAwait(false);
            if (conflicting is not null
                && conflicting.Id != timer.Id
                && string.Equals(conflicting.TimerSlug, slug, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"A countdown timer with slug '{slug}' already exists in this workspace.");
            }

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            TimerSessionRuntimeState runtimeState = this.GetRuntimeState(timer.Id);
            _ = EvaluateDueTransitionsLocked(timer, runtimeState, now);

            bool wasUntouchedStopped = timer.RunStatus == CountdownTimerRunStatus.Stopped
                && timer.CumulativeNetIncreaseSeconds == 0
                && timer.RemainingSecondsAtAnchor == timer.InitialDurationSeconds;

            timer.Name = trimmedName;
            timer.TimerSlug = slug;
            timer.InitialDurationSeconds = request.InitialDurationSeconds;
            timer.MaxTotalDurationSeconds = request.MaxTotalDurationSeconds;
            timer.DisplayTemplate = string.IsNullOrWhiteSpace(request.DisplayTemplate) ? "{timeleft}" : Truncate(request.DisplayTemplate.Trim(), 512);
            timer.ZeroMode = request.ZeroMode;
            timer.ZeroCustomText = string.IsNullOrWhiteSpace(request.ZeroCustomText) ? null : Truncate(request.ZeroCustomText.Trim(), 512);
            timer.AllowIncreaseWhilePaused = request.AllowIncreaseWhilePaused;
            timer.DefaultExternalAppIncreaseSeconds = request.DefaultExternalAppIncreaseSeconds;

            if (wasUntouchedStopped)
            {
                timer.RemainingSecondsAtAnchor = timer.InitialDurationSeconds;
            }

            if (timer.ZeroMode != CountdownTimerZeroMode.AllowNegative && timer.RemainingSecondsAtAnchor < 0)
            {
                timer.RemainingSecondsAtAnchor = 0;
            }

            timer.UpdatedAtUtc = now;
            WorkspaceCountdownTimer saved = await this._store.UpsertTimerAsync(timer, cancellationToken).ConfigureAwait(false);
            this.NotifyChanged(saved.WorkspaceId, saved.Id, "updated");
            return saved;
        }
        finally
        {
            _ = timerLock.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask<bool> DeleteTimerAsync(
        Guid workspaceId,
        Guid timerId,
        CancellationToken cancellationToken = default)
    {
        SemaphoreSlim timerLock = this.GetTimerLock(timerId);
        await timerLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            bool deleted = await this._store.DeleteTimerAsync(workspaceId, timerId, cancellationToken).ConfigureAwait(false);
            if (deleted)
            {
                _ = this._sessionStates.TryRemove(timerId, out _);
                this.NotifyChanged(workspaceId, timerId, "deleted");
            }

            return deleted;
        }
        finally
        {
            _ = timerLock.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<CountdownTimerSnapshot>> ListTimersAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<WorkspaceCountdownTimer> timers = await this._store
            .ListTimersAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);

        List<CountdownTimerSnapshot> snapshots = new(timers.Count);
        foreach (WorkspaceCountdownTimer item in timers)
        {
            CountdownTimerSnapshot? snapshot = await this
                .GetTimerByIdAsync(workspaceId, item.Id, cancellationToken)
                .ConfigureAwait(false);
            if (snapshot is not null)
            {
                snapshots.Add(snapshot);
            }
        }

        return snapshots;
    }

    /// <inheritdoc />
    public async ValueTask<CountdownTimerSnapshot?> GetTimerAsync(
        Guid workspaceId,
        string nameOrSlug,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(nameOrSlug))
        {
            return null;
        }

        WorkspaceCountdownTimer? timer = await this._store
            .GetTimerBySlugOrNameAsync(workspaceId, nameOrSlug.Trim(), cancellationToken)
            .ConfigureAwait(false);
        return timer is null
            ? null
            : await this.GetTimerByIdAsync(workspaceId, timer.Id, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<CountdownTimerSnapshot?> GetTimerByIdAsync(
        Guid workspaceId,
        Guid timerId,
        CancellationToken cancellationToken = default)
    {
        SemaphoreSlim timerLock = this.GetTimerLock(timerId);
        await timerLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspaceCountdownTimer? timer = await this._store
                .GetTimerByIdAsync(workspaceId, timerId, cancellationToken)
                .ConfigureAwait(false);
            if (timer is null)
            {
                return null;
            }

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            TimerSessionRuntimeState runtimeState = this.GetRuntimeState(timer.Id);
            if (EvaluateDueTransitionsLocked(timer, runtimeState, now))
            {
                timer.UpdatedAtUtc = now;
                timer = await this._store.UpsertTimerAsync(timer, cancellationToken).ConfigureAwait(false);
            }

            return BuildSnapshot(timer, runtimeState, now);
        }
        finally
        {
            _ = timerLock.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask<CountdownTimerSnapshot> StartAsync(
        Guid workspaceId,
        Guid timerId,
        CancellationToken cancellationToken = default)
    {
        SemaphoreSlim timerLock = this.GetTimerLock(timerId);
        await timerLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspaceCountdownTimer timer = await this._store
                .GetTimerByIdAsync(workspaceId, timerId, cancellationToken)
                .ConfigureAwait(false)
                ?? throw new KeyNotFoundException($"Countdown timer '{timerId}' was not found.");

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            TimerSessionRuntimeState runtimeState = this.GetRuntimeState(timer.Id);
            _ = EvaluateDueTransitionsLocked(timer, runtimeState, now);

            bool isFreshStartFromStopped = timer.RunStatus is CountdownTimerRunStatus.Stopped or CountdownTimerRunStatus.LatchedAtZero;
            if (timer.RunStatus == CountdownTimerRunStatus.LatchedAtZero)
            {
                // Manually starting a latched-at-zero timer resets its run back to InitialDurationSeconds if currently at 0.
                if (timer.RemainingSecondsAtAnchor <= 0)
                {
                    timer.RemainingSecondsAtAnchor = timer.InitialDurationSeconds;
                    timer.CumulativeNetIncreaseSeconds = 0;
                    runtimeState.ClearSessionDeduplication();
                    runtimeState.BufferedTriggersAppliedInCurrentRun = false;
                }
            }

            if (isFreshStartFromStopped)
            {
                bool withinPreStreamWindow = timer.StreamSessionStartedAtUtc.HasValue
                    && (now - timer.StreamSessionStartedAtUtc.Value) < SmartSessionWindowDuration;
                if ((timer.SessionState == CountdownTimerSessionState.PreStreamBuffering || withinPreStreamWindow)
                    && !runtimeState.BufferedTriggersAppliedInCurrentRun
                    && runtimeState.BufferedTriggers.Count > 0)
                {
                    foreach (BufferedTriggerItem buffered in runtimeState.BufferedTriggers)
                    {
                        _ = ApplyPositiveSecondsWithCapLocked(timer, buffered.DeltaSeconds);
                    }

                    runtimeState.BufferedTriggersAppliedInCurrentRun = true;
                }
            }

            if (timer.SessionState is CountdownTimerSessionState.Idle
                or CountdownTimerSessionState.PreStreamBuffering
                or CountdownTimerSessionState.OfflineGraceWindow)
            {
                timer.SessionState = CountdownTimerSessionState.ActiveInUse;
                timer.OfflineGraceStartedAtUtc = null;
            }

            if (timer.RunStatus != CountdownTimerRunStatus.Running)
            {
                timer.RunStatus = CountdownTimerRunStatus.Running;
                timer.StateAnchoredAtUtc = now;
            }

            timer.UpdatedAtUtc = now;
            WorkspaceCountdownTimer saved = await this._store.UpsertTimerAsync(timer, cancellationToken).ConfigureAwait(false);
            this.NotifyChanged(saved.WorkspaceId, saved.Id, "started");
            return BuildSnapshot(saved, runtimeState, now);
        }
        finally
        {
            _ = timerLock.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask<CountdownTimerSnapshot> PauseAsync(
        Guid workspaceId,
        Guid timerId,
        CancellationToken cancellationToken = default)
    {
        SemaphoreSlim timerLock = this.GetTimerLock(timerId);
        await timerLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspaceCountdownTimer timer = await this._store
                .GetTimerByIdAsync(workspaceId, timerId, cancellationToken)
                .ConfigureAwait(false)
                ?? throw new KeyNotFoundException($"Countdown timer '{timerId}' was not found.");

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            TimerSessionRuntimeState runtimeState = this.GetRuntimeState(timer.Id);
            _ = EvaluateDueTransitionsLocked(timer, runtimeState, now);

            if (timer.RunStatus == CountdownTimerRunStatus.Running)
            {
                timer.RemainingSecondsAtAnchor = ComputeRemainingSeconds(timer, now);
                timer.StateAnchoredAtUtc = now;
                timer.RunStatus = CountdownTimerRunStatus.Paused;
                timer.UpdatedAtUtc = now;
                timer = await this._store.UpsertTimerAsync(timer, cancellationToken).ConfigureAwait(false);
                this.NotifyChanged(timer.WorkspaceId, timer.Id, "paused");
            }

            return BuildSnapshot(timer, runtimeState, now);
        }
        finally
        {
            _ = timerLock.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask<CountdownTimerSnapshot> ResetAsync(
        Guid workspaceId,
        Guid timerId,
        CancellationToken cancellationToken = default)
    {
        SemaphoreSlim timerLock = this.GetTimerLock(timerId);
        await timerLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspaceCountdownTimer timer = await this._store
                .GetTimerByIdAsync(workspaceId, timerId, cancellationToken)
                .ConfigureAwait(false)
                ?? throw new KeyNotFoundException($"Countdown timer '{timerId}' was not found.");

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            TimerSessionRuntimeState runtimeState = this.GetRuntimeState(timer.Id);
            _ = EvaluateDueTransitionsLocked(timer, runtimeState, now);

            timer.RemainingSecondsAtAnchor = timer.InitialDurationSeconds;
            timer.CumulativeNetIncreaseSeconds = 0;
            timer.RunStatus = CountdownTimerRunStatus.Stopped;
            timer.StateAnchoredAtUtc = null;
            timer.UpdatedAtUtc = now;

            runtimeState.ClearSessionDeduplication();
            runtimeState.BufferedTriggersAppliedInCurrentRun = false;

            if (timer.StreamSessionStartedAtUtc.HasValue
                && (now - timer.StreamSessionStartedAtUtc.Value) < SmartSessionWindowDuration
                && runtimeState.BufferedTriggers.Count > 0)
            {
                timer.SessionState = CountdownTimerSessionState.PreStreamBuffering;
            }
            else if (timer.SessionState != CountdownTimerSessionState.PreStreamBuffering)
            {
                runtimeState.BufferedTriggers.Clear();
            }

            WorkspaceCountdownTimer saved = await this._store.UpsertTimerAsync(timer, cancellationToken).ConfigureAwait(false);
            this.NotifyChanged(saved.WorkspaceId, saved.Id, "reset");
            return BuildSnapshot(saved, runtimeState, now);
        }
        finally
        {
            _ = timerLock.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask<CountdownTimerTriggerOutcome> AdjustManualDurationAsync(
        Guid workspaceId,
        Guid timerId,
        long deltaSeconds,
        string? actorName = null,
        string? description = null,
        CancellationToken cancellationToken = default)
    {
        if (deltaSeconds == 0)
        {
            CountdownTimerSnapshot? current = await this.GetTimerByIdAsync(workspaceId, timerId, cancellationToken).ConfigureAwait(false);
            return new CountdownTimerTriggerOutcome(
                Accepted: false,
                Snapshot: current,
                Reason: "Adjustment delta must be non-zero.");
        }

        SemaphoreSlim timerLock = this.GetTimerLock(timerId);
        await timerLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspaceCountdownTimer? timer = await this._store
                .GetTimerByIdAsync(workspaceId, timerId, cancellationToken)
                .ConfigureAwait(false);
            if (timer is null)
            {
                return new CountdownTimerTriggerOutcome(Accepted: false, Reason: "Countdown timer not found.");
            }

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            TimerSessionRuntimeState runtimeState = this.GetRuntimeState(timer.Id);
            _ = EvaluateDueTransitionsLocked(timer, runtimeState, now);

            if (deltaSeconds > 0)
            {
                return await this.ApplyTriggerAdjustmentLockedAsync(
                    timer,
                    runtimeState,
                    requestedDeltaSeconds: deltaSeconds,
                    origin: "manual",
                    externalAppName: null,
                    viewerName: actorName,
                    eventType: "manual_adjust",
                    eventDescription: string.IsNullOrWhiteSpace(description)
                        ? $"Manual +{deltaSeconds}s adjustment"
                        : description.Trim(),
                    rawAmount: null,
                    rawCurrency: null,
                    allowPreStreamBuffer: false,
                    bypassPausedGuard: true,
                    now: now,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            // Negative manual adjustment.
            long currentRemaining = ComputeRemainingSeconds(timer, now);
            long updatedRemaining = currentRemaining + deltaSeconds;
            if (timer.ZeroMode != CountdownTimerZeroMode.AllowNegative && updatedRemaining < 0)
            {
                updatedRemaining = 0;
            }

            long actualDelta = updatedRemaining - currentRemaining;
            timer.RemainingSecondsAtAnchor = updatedRemaining;
            if (timer.RunStatus == CountdownTimerRunStatus.Running)
            {
                timer.StateAnchoredAtUtc = now;
                if (updatedRemaining <= 0 && timer.ZeroMode != CountdownTimerZeroMode.AllowNegative)
                {
                    timer.RunStatus = timer.ZeroMode == CountdownTimerZeroMode.StopOnZeroAllowTriggeredResume
                        ? CountdownTimerRunStatus.Stopped
                        : CountdownTimerRunStatus.LatchedAtZero;
                }
            }

            timer.CumulativeNetIncreaseSeconds = Math.Max(0, timer.CumulativeNetIncreaseSeconds + actualDelta);
            timer.UpdatedAtUtc = now;

            WorkspaceCountdownTimer saved = await this._store.UpsertTimerAsync(timer, cancellationToken).ConfigureAwait(false);
            await this._store.AddHistoryEntryAsync(
                new WorkspaceCountdownTimerHistoryEntry
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = saved.WorkspaceId,
                    TimerId = saved.Id,
                    TimestampUtc = now,
                    Origin = "manual",
                    ViewerName = string.IsNullOrWhiteSpace(actorName) ? null : Truncate(actorName.Trim(), 128),
                    EventType = "manual_adjust",
                    EventDescription = Truncate(
                        string.IsNullOrWhiteSpace(description)
                            ? string.Create(CultureInfo.InvariantCulture, $"Manual {actualDelta}s adjustment")
                            : description.Trim(),
                        512),
                    AppliedDeltaSeconds = actualDelta,
                    WasBuffered = false,
                    WasClamped = false,
                },
                cancellationToken).ConfigureAwait(false);

            this.NotifyChanged(saved.WorkspaceId, saved.Id, "adjusted");
            return new CountdownTimerTriggerOutcome(
                Accepted: true,
                AppliedDeltaSeconds: actualDelta,
                Snapshot: BuildSnapshot(saved, runtimeState, now));
        }
        finally
        {
            _ = timerLock.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<CountdownTimerPlatformTriggerSummary>> GetPlatformTriggersAsync(
        Guid workspaceId,
        Guid timerId,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<WorkspaceCountdownTimerPlatformTrigger> entities = await this._store
            .GetPlatformTriggersAsync(workspaceId, timerId, cancellationToken)
            .ConfigureAwait(false);

        List<CountdownTimerPlatformTriggerSummary> results = new(entities.Count);
        foreach (WorkspaceCountdownTimerPlatformTrigger entity in entities)
        {
            results.Add(new CountdownTimerPlatformTriggerSummary(entity, DeserializePlatformConfig(entity.ConfigJson)));
        }

        return results;
    }

    /// <inheritdoc />
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform identifiers are normalized to lowercase invariant.")]
    public async ValueTask<CountdownTimerPlatformTriggerSummary> UpsertPlatformTriggerAsync(
        Guid workspaceId,
        Guid timerId,
        string platformId,
        bool isEnabled,
        CountdownTimerPlatformTriggerConfig config,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentNullException.ThrowIfNull(config);

        string normalizedPlatformId = Truncate(platformId.Trim().ToLowerInvariant(), 64);
        SemaphoreSlim timerLock = this.GetTimerLock(timerId);
        await timerLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _ = await this._store
                .GetTimerByIdAsync(workspaceId, timerId, cancellationToken)
                .ConfigureAwait(false)
                ?? throw new KeyNotFoundException($"Countdown timer '{timerId}' was not found.");

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            WorkspaceCountdownTimerPlatformTrigger entity = new()
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                TimerId = timerId,
                PlatformId = normalizedPlatformId,
                IsEnabled = isEnabled,
                ConfigJson = JsonSerializer.Serialize(config, _jsonOptions),
                UpdatedAtUtc = now,
            };

            WorkspaceCountdownTimerPlatformTrigger saved = await this._store
                .UpsertPlatformTriggerAsync(entity, cancellationToken)
                .ConfigureAwait(false);
            this.NotifyChanged(workspaceId, timerId, "trigger_updated");
            return new CountdownTimerPlatformTriggerSummary(saved, DeserializePlatformConfig(saved.ConfigJson));
        }
        finally
        {
            _ = timerLock.Release();
        }
    }

    /// <inheritdoc />
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform identifiers are normalized to lowercase invariant.")]
    public async ValueTask<bool> DeletePlatformTriggerAsync(
        Guid workspaceId,
        Guid timerId,
        string platformId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(platformId))
        {
            return false;
        }

        string normalizedPlatformId = platformId.Trim().ToLowerInvariant();
        bool deleted = await this._store
            .DeletePlatformTriggerAsync(workspaceId, timerId, normalizedPlatformId, cancellationToken)
            .ConfigureAwait(false);
        if (deleted)
        {
            this.NotifyChanged(workspaceId, timerId, "trigger_deleted");
        }

        return deleted;
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<WorkspaceCountdownTimerHistoryEntry>> GetTriggerHistoryAsync(
        Guid workspaceId,
        Guid timerId,
        int limit = 200,
        CancellationToken cancellationToken = default) =>
        this._store.GetHistoryAsync(workspaceId, timerId, Math.Clamp(limit, 1, 2000), cancellationToken);

    /// <inheritdoc />
    public async ValueTask<int> DeleteTriggerHistoryAsync(
        Guid workspaceId,
        Guid timerId,
        CancellationToken cancellationToken = default)
    {
        SemaphoreSlim timerLock = this.GetTimerLock(timerId);
        await timerLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            TimerSessionRuntimeState runtimeState = this.GetRuntimeState(timerId);
            runtimeState.BufferedTriggers.Clear();
            runtimeState.BufferedTriggersAppliedInCurrentRun = false;

            int deletedCount = await this._store
                .DeleteHistoryAsync(workspaceId, timerId, cancellationToken)
                .ConfigureAwait(false);
            this.NotifyChanged(workspaceId, timerId, "history_deleted");
            return deletedCount;
        }
        finally
        {
            _ = timerLock.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask<CountdownTimerTriggerOutcome> TriggerExternalAsync(
        ExternalCountdownTimerTriggerRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.TimerSlug))
        {
            return new CountdownTimerTriggerOutcome(Accepted: false, Reason: "Timer slug is required.");
        }

        WorkspaceCountdownTimer? located = await this._store
            .GetTimerBySlugOrNameAsync(request.WorkspaceId, request.TimerSlug.Trim(), cancellationToken)
            .ConfigureAwait(false);
        if (located is null)
        {
            return new CountdownTimerTriggerOutcome(Accepted: false, Reason: "Countdown timer not found.");
        }

        SemaphoreSlim timerLock = this.GetTimerLock(located.Id);
        await timerLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspaceCountdownTimer? timer = await this._store
                .GetTimerByIdAsync(request.WorkspaceId, located.Id, cancellationToken)
                .ConfigureAwait(false);
            if (timer is null)
            {
                return new CountdownTimerTriggerOutcome(Accepted: false, Reason: "Countdown timer not found.");
            }

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            TimerSessionRuntimeState runtimeState = this.GetRuntimeState(timer.Id);
            _ = EvaluateDueTransitionsLocked(timer, runtimeState, now);

            long effectiveIncrease = request.IncreaseSeconds ?? timer.DefaultExternalAppIncreaseSeconds;
            if (effectiveIncrease <= 0)
            {
                return new CountdownTimerTriggerOutcome(
                    Accepted: false,
                    Snapshot: BuildSnapshot(timer, runtimeState, now),
                    Reason: "External trigger increase duration must be positive.");
            }

            string appName = string.IsNullOrWhiteSpace(request.AppName) ? "External API" : request.AppName.Trim();
            string description = string.IsNullOrWhiteSpace(request.EventDescription)
                ? string.Create(CultureInfo.InvariantCulture, $"External trigger from {appName} (+{effectiveIncrease}s)")
                : request.EventDescription.Trim();

            return await this.ApplyTriggerAdjustmentLockedAsync(
                timer,
                runtimeState,
                requestedDeltaSeconds: effectiveIncrease,
                origin: "external_api",
                externalAppName: appName,
                viewerName: request.ViewerName,
                eventType: "external_trigger",
                eventDescription: description,
                rawAmount: null,
                rawCurrency: null,
                allowPreStreamBuffer: true,
                bypassPausedGuard: false,
                now: now,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _ = timerLock.Release();
        }
    }

    /// <inheritdoc />
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform identifiers are normalized to lowercase invariant.")]
    public async ValueTask<CountdownTimerIncreaseResult> TryIncreaseFromLoyaltyStoreAsync(
        Guid workspaceId,
        string timerSlug,
        TimeSpan increaseDuration,
        string platformId,
        string platformUserId,
        string displayName,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(timerSlug) || increaseDuration <= TimeSpan.Zero)
        {
            return new CountdownTimerIncreaseResult(false, "Countdown timer slug or positive duration is missing.");
        }

        long increaseSeconds = (long)Math.Floor(increaseDuration.TotalSeconds);
        if (increaseSeconds <= 0)
        {
            return new CountdownTimerIncreaseResult(false, "Increase duration must be at least 1 second.");
        }

        WorkspaceCountdownTimer? located = await this._store
            .GetTimerBySlugOrNameAsync(workspaceId, timerSlug.Trim(), cancellationToken)
            .ConfigureAwait(false);
        if (located is null)
        {
            return new CountdownTimerIncreaseResult(false, $"Countdown timer '{timerSlug}' was not found.");
        }

        SemaphoreSlim timerLock = this.GetTimerLock(located.Id);
        await timerLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspaceCountdownTimer? timer = await this._store
                .GetTimerByIdAsync(workspaceId, located.Id, cancellationToken)
                .ConfigureAwait(false);
            if (timer is null)
            {
                return new CountdownTimerIncreaseResult(false, $"Countdown timer '{timerSlug}' was not found.");
            }

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            TimerSessionRuntimeState runtimeState = this.GetRuntimeState(timer.Id);
            _ = EvaluateDueTransitionsLocked(timer, runtimeState, now);

            string normalizedPlatform = string.IsNullOrWhiteSpace(platformId) ? "loyalty_store" : platformId.Trim().ToLowerInvariant();
            string viewer = string.IsNullOrWhiteSpace(displayName) ? platformUserId : displayName.Trim();

            CountdownTimerTriggerOutcome outcome = await this.ApplyTriggerAdjustmentLockedAsync(
                timer,
                runtimeState,
                requestedDeltaSeconds: increaseSeconds,
                origin: "loyalty_store",
                externalAppName: normalizedPlatform,
                viewerName: viewer,
                eventType: "loyalty_redemption",
                eventDescription: string.Create(CultureInfo.InvariantCulture, $"Loyalty Store redemption (+{increaseSeconds}s)"),
                rawAmount: null,
                rawCurrency: null,
                allowPreStreamBuffer: true,
                bypassPausedGuard: false,
                now: now,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            return new CountdownTimerIncreaseResult(outcome.Accepted, outcome.Reason);
        }
        finally
        {
            _ = timerLock.Release();
        }
    }

    /// <inheritdoc />
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform identifiers are normalized to lowercase invariant.")]
    public async ValueTask<ChannelPointRedemptionHandlerResult> HandleChannelPointRedemptionAsync(
        ChannelPointRedemptionRequestedEvent redemption,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(redemption);

        string normalizedPlatform = string.IsNullOrWhiteSpace(redemption.PlatformId)
            ? string.Empty
            : redemption.PlatformId.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(normalizedPlatform))
        {
            return new ChannelPointRedemptionHandlerResult(Handled: false, Succeeded: true);
        }

        IReadOnlyList<WorkspaceCountdownTimer> timers = await this._store
            .ListTimersAsync(redemption.WorkspaceId, cancellationToken)
            .ConfigureAwait(false);

        bool matchedAny = false;
        foreach (WorkspaceCountdownTimer candidate in timers)
        {
            IReadOnlyList<WorkspaceCountdownTimerPlatformTrigger> rules = await this._store
                .GetPlatformTriggersAsync(redemption.WorkspaceId, candidate.Id, cancellationToken)
                .ConfigureAwait(false);
            WorkspaceCountdownTimerPlatformTrigger? platformRule = rules.FirstOrDefault(
                r => r.IsEnabled && string.Equals(r.PlatformId, normalizedPlatform, StringComparison.OrdinalIgnoreCase));
            if (platformRule is null)
            {
                continue;
            }

            CountdownTimerPlatformTriggerConfig config = DeserializePlatformConfig(platformRule.ConfigJson);
            CountdownTimerChannelPointRewardRule? rewardRule = MatchChannelPointReward(
                config.ChannelPointRewards,
                redemption.RewardId,
                redemption.RewardTitle);
            if (rewardRule is null || rewardRule.IncreaseSeconds <= 0)
            {
                continue;
            }

            matchedAny = true;

            SemaphoreSlim timerLock = this.GetTimerLock(candidate.Id);
            await timerLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                WorkspaceCountdownTimer? timer = await this._store
                    .GetTimerByIdAsync(redemption.WorkspaceId, candidate.Id, cancellationToken)
                    .ConfigureAwait(false);
                if (timer is null)
                {
                    continue;
                }

                DateTimeOffset now = this._timeProvider.GetUtcNow();
                TimerSessionRuntimeState runtimeState = this.GetRuntimeState(timer.Id);
                _ = EvaluateDueTransitionsLocked(timer, runtimeState, now);

                string viewer = string.IsNullOrWhiteSpace(redemption.UserDisplayName)
                    ? redemption.UserLogin
                    : redemption.UserDisplayName.Trim();

                CountdownTimerTriggerOutcome outcome = await this.ApplyTriggerAdjustmentLockedAsync(
                    timer,
                    runtimeState,
                    requestedDeltaSeconds: rewardRule.IncreaseSeconds,
                    origin: normalizedPlatform,
                    externalAppName: null,
                    viewerName: viewer,
                    eventType: "channel_points",
                    eventDescription: string.Create(
                        CultureInfo.InvariantCulture,
                        $"Channel Point reward '{redemption.RewardTitle}' (+{rewardRule.IncreaseSeconds}s)"),
                    rawAmount: redemption.RewardCost,
                    rawCurrency: "POINTS",
                    allowPreStreamBuffer: true,
                    bypassPausedGuard: false,
                    now: now,
                    cancellationToken: cancellationToken).ConfigureAwait(false);

                if (!outcome.Accepted)
                {
                    return new ChannelPointRedemptionHandlerResult(
                        Handled: true,
                        Succeeded: false,
                        Reason: outcome.Reason ?? "Countdown timer rejected or capped the increase.");
                }
            }
            finally
            {
                _ = timerLock.Release();
            }
        }

        return matchedAny
            ? new ChannelPointRedemptionHandlerResult(Handled: true, Succeeded: true)
            : new ChannelPointRedemptionHandlerResult(Handled: false, Succeeded: true);
    }

    /// <inheritdoc />
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform identifiers and event types are normalized to lowercase invariant.")]
    public async ValueTask<CountdownTimerPlatformEventBatchResult> HandlePlatformEventAsync(
        CountdownTimerPlatformEventRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.PlatformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.EventType);

        string normalizedPlatform = request.PlatformId.Trim().ToLowerInvariant();
        string normalizedEventType = request.EventType.Trim().ToLowerInvariant();
        DateTimeOffset now = request.OccurredAtUtc == default ? this._timeProvider.GetUtcNow() : request.OccurredAtUtc;

        IReadOnlyList<WorkspaceCountdownTimer> timers = await this._store
            .ListTimersAsync(request.WorkspaceId, cancellationToken)
            .ConfigureAwait(false);

        if (timers.Count == 0)
        {
            return new CountdownTimerPlatformEventBatchResult(0, 0, []);
        }

        if (normalizedEventType is "stream.online" or "stream.offline")
        {
            bool isOnline = string.Equals(normalizedEventType, "stream.online", StringComparison.Ordinal);
            List<CountdownTimerTriggerOutcome> lifecycleOutcomes = new(timers.Count);
            int lifecycleAffected = 0;

            foreach (WorkspaceCountdownTimer candidate in timers)
            {
                SemaphoreSlim timerLock = this.GetTimerLock(candidate.Id);
                await timerLock.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    WorkspaceCountdownTimer? timer = await this._store
                        .GetTimerByIdAsync(request.WorkspaceId, candidate.Id, cancellationToken)
                        .ConfigureAwait(false);
                    if (timer is null)
                    {
                        continue;
                    }

                    TimerSessionRuntimeState runtimeState = this.GetRuntimeState(timer.Id);
                    _ = EvaluateDueTransitionsLocked(timer, runtimeState, now);

                    bool changed = isOnline
                        ? HandleStreamOnlineLocked(timer, runtimeState, now)
                        : HandleStreamOfflineLocked(timer, runtimeState, now);

                    if (changed)
                    {
                        timer.UpdatedAtUtc = now;
                        timer = await this._store.UpsertTimerAsync(timer, cancellationToken).ConfigureAwait(false);
                        this.NotifyChanged(timer.WorkspaceId, timer.Id, normalizedEventType);
                        lifecycleAffected++;
                    }

                    lifecycleOutcomes.Add(new CountdownTimerTriggerOutcome(
                        Accepted: changed,
                        Snapshot: BuildSnapshot(timer, runtimeState, now),
                        Reason: isOnline ? "Processed stream.online." : "Processed stream.offline."));
                }
                finally
                {
                    _ = timerLock.Release();
                }
            }

            return new CountdownTimerPlatformEventBatchResult(timers.Count, lifecycleAffected, lifecycleOutcomes);
        }

        bool? preResolvedPreviouslyFollowed = null;
        if (string.Equals(normalizedEventType, "follow", StringComparison.Ordinal))
        {
            if (request.AlreadyFollowedPreviously.HasValue)
            {
                preResolvedPreviouslyFollowed = request.AlreadyFollowedPreviously.Value;
            }
            else if (this._viewerProfileService is not null && !string.IsNullOrWhiteSpace(request.ActorUserId))
            {
                preResolvedPreviouslyFollowed = await this._viewerProfileService
                    .HasEverFollowedAsync(request.WorkspaceId, normalizedPlatform, request.ActorUserId.Trim(), cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        List<CountdownTimerTriggerOutcome> outcomes = new(timers.Count);
        int affected = 0;

        foreach (WorkspaceCountdownTimer candidate in timers)
        {
            IReadOnlyList<WorkspaceCountdownTimerPlatformTrigger> rules = await this._store
                .GetPlatformTriggersAsync(request.WorkspaceId, candidate.Id, cancellationToken)
                .ConfigureAwait(false);
            WorkspaceCountdownTimerPlatformTrigger? platformRule = rules.FirstOrDefault(
                r => r.IsEnabled && string.Equals(r.PlatformId, normalizedPlatform, StringComparison.OrdinalIgnoreCase));
            if (platformRule is null)
            {
                continue;
            }

            CountdownTimerPlatformTriggerConfig config = DeserializePlatformConfig(platformRule.ConfigJson);
            (long deltaSeconds, string description, decimal? rawAmount, string? rawCurrency, bool matchedRule) =
                await this.EvaluatePlatformRuleDeltaAsync(
                    config,
                    normalizedEventType,
                    request,
                    cancellationToken).ConfigureAwait(false);

            if (!matchedRule || deltaSeconds <= 0)
            {
                continue;
            }

            SemaphoreSlim timerLock = this.GetTimerLock(candidate.Id);
            await timerLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                WorkspaceCountdownTimer? timer = await this._store
                    .GetTimerByIdAsync(request.WorkspaceId, candidate.Id, cancellationToken)
                    .ConfigureAwait(false);
                if (timer is null)
                {
                    continue;
                }

                TimerSessionRuntimeState runtimeState = this.GetRuntimeState(timer.Id);
                _ = EvaluateDueTransitionsLocked(timer, runtimeState, now);

                // Deduplication rules before mutation.
                if (string.Equals(normalizedEventType, "follow", StringComparison.Ordinal))
                {
                    string followerKey = request.ActorUserId?.Trim() ?? string.Empty;
                    if (preResolvedPreviouslyFollowed == true
                        || (!string.IsNullOrEmpty(followerKey) && !runtimeState.SeenSessionFollowers.Add((normalizedPlatform, followerKey))))
                    {
                        outcomes.Add(new CountdownTimerTriggerOutcome(
                            Accepted: false,
                            WasDeduplicated: true,
                            Snapshot: BuildSnapshot(timer, runtimeState, now),
                            Reason: "Follow deduplicated."));
                        continue;
                    }
                }
                else if (normalizedEventType is "subscribe" or "resub")
                {
                    string? recipientKey = !string.IsNullOrWhiteSpace(request.TargetUserId)
                        ? request.TargetUserId.Trim()
                        : request.ActorUserId?.Trim();
                    if (!string.IsNullOrEmpty(recipientKey)
                        && !runtimeState.SeenPersonalSubscribers.Add((normalizedPlatform, recipientKey)))
                    {
                        outcomes.Add(new CountdownTimerTriggerOutcome(
                            Accepted: false,
                            WasDeduplicated: true,
                            Snapshot: BuildSnapshot(timer, runtimeState, now),
                            Reason: "Personal subscription/resub deduplicated for active timer session."));
                        continue;
                    }
                }

                string? viewerName = !string.IsNullOrWhiteSpace(request.ActorDisplayName)
                    ? request.ActorDisplayName.Trim()
                    : request.TargetDisplayName?.Trim();

                CountdownTimerTriggerOutcome outcome = await this.ApplyTriggerAdjustmentLockedAsync(
                    timer,
                    runtimeState,
                    requestedDeltaSeconds: deltaSeconds,
                    origin: normalizedPlatform,
                    externalAppName: null,
                    viewerName: viewerName,
                    eventType: normalizedEventType,
                    eventDescription: description,
                    rawAmount: rawAmount,
                    rawCurrency: rawCurrency,
                    allowPreStreamBuffer: true,
                    bypassPausedGuard: false,
                    now: now,
                    cancellationToken: cancellationToken).ConfigureAwait(false);

                outcomes.Add(outcome);
                if (outcome.Accepted)
                {
                    affected++;
                }
            }
            finally
            {
                _ = timerLock.Release();
            }
        }

        return new CountdownTimerPlatformEventBatchResult(timers.Count, affected, outcomes);
    }

    /// <inheritdoc />
    public async ValueTask<int> ProcessDueTransitionsAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<WorkspaceCountdownTimer> candidates = await this._store
            .ListDueCandidateTimersAsync(cancellationToken)
            .ConfigureAwait(false);

        int transitioned = 0;
        DateTimeOffset now = this._timeProvider.GetUtcNow();

        foreach (WorkspaceCountdownTimer candidate in candidates)
        {
            SemaphoreSlim timerLock = this.GetTimerLock(candidate.Id);
            await timerLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                WorkspaceCountdownTimer? timer = await this._store
                    .GetTimerByIdAsync(candidate.WorkspaceId, candidate.Id, cancellationToken)
                    .ConfigureAwait(false);
                if (timer is null)
                {
                    continue;
                }

                TimerSessionRuntimeState runtimeState = this.GetRuntimeState(timer.Id);
                if (EvaluateDueTransitionsLocked(timer, runtimeState, now))
                {
                    timer.UpdatedAtUtc = now;
                    _ = await this._store.UpsertTimerAsync(timer, cancellationToken).ConfigureAwait(false);
                    this.NotifyChanged(timer.WorkspaceId, timer.Id, "transitioned");
                    transitioned++;
                }
            }
            finally
            {
                _ = timerLock.Release();
            }
        }

        return transitioned;
    }

    /// <inheritdoc />
    public string FormatDisplay(WorkspaceCountdownTimer timer, DateTimeOffset? utcNow = null)
    {
        ArgumentNullException.ThrowIfNull(timer);

        DateTimeOffset effectiveNow = utcNow ?? this._timeProvider.GetUtcNow();
        long remaining = ComputeRemainingSeconds(timer, effectiveNow);
        return FormatDisplayFromRemaining(timer, remaining);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        foreach (SemaphoreSlim semaphore in this._timerLocks.Values)
        {
            semaphore.Dispose();
        }

        this._timerLocks.Clear();
    }

    /// <summary>
    /// Computes the remaining seconds for <paramref name="timer"/> at <paramref name="utcNow"/>.
    /// </summary>
    /// <param name="timer">The countdown timer entity.</param>
    /// <param name="utcNow">The evaluation UTC timestamp.</param>
    /// <returns>The computed remaining seconds.</returns>
    public static long ComputeRemainingSeconds(WorkspaceCountdownTimer timer, DateTimeOffset utcNow)
    {
        ArgumentNullException.ThrowIfNull(timer);

        if (timer.RunStatus == CountdownTimerRunStatus.LatchedAtZero)
        {
            return 0;
        }

        if (timer.RunStatus != CountdownTimerRunStatus.Running)
        {
            return timer.ZeroMode == CountdownTimerZeroMode.AllowNegative
                ? timer.RemainingSecondsAtAnchor
                : Math.Max(0, timer.RemainingSecondsAtAnchor);
        }

        if (!timer.StateAnchoredAtUtc.HasValue)
        {
            return timer.ZeroMode == CountdownTimerZeroMode.AllowNegative
                ? timer.RemainingSecondsAtAnchor
                : Math.Max(0, timer.RemainingSecondsAtAnchor);
        }

        long elapsedSeconds = Math.Max(0L, (long)Math.Floor((utcNow - timer.StateAnchoredAtUtc.Value).TotalSeconds));
        long rawRemaining = timer.RemainingSecondsAtAnchor - elapsedSeconds;

        return timer.ZeroMode == CountdownTimerZeroMode.AllowNegative
            ? rawRemaining
            : Math.Max(0L, rawRemaining);
    }

    /// <summary>
    /// Formats a signed duration in seconds as <c>HH:MM:SS</c> (or <c>-HH:MM:SS</c> when negative),
    /// using total hours when durations meet or exceed 24 hours.
    /// </summary>
    /// <param name="totalSeconds">The signed duration in seconds.</param>
    /// <returns>The formatted <c>HH:MM:SS</c> string.</returns>
    public static string FormatHhMmSs(long totalSeconds)
    {
        bool isNegative = totalSeconds < 0;
        long absSeconds = isNegative
            ? (totalSeconds == long.MinValue ? long.MaxValue : -totalSeconds)
            : totalSeconds;
        long hours = absSeconds / 3600;
        long minutes = absSeconds % 3600 / 60;
        long seconds = absSeconds % 60;

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{(isNegative ? "-" : string.Empty)}{hours:D2}:{minutes:D2}:{seconds:D2}");
    }

    /// <summary>
    /// Formats the rendered display string for <paramref name="timer"/> given pre-computed <paramref name="remainingSeconds"/>.
    /// </summary>
    /// <param name="timer">The timer entity.</param>
    /// <param name="remainingSeconds">The computed remaining seconds.</param>
    /// <returns>The formatted display text honoring zero-crossing mode and template placeholders.</returns>
    public static string FormatDisplayFromRemaining(WorkspaceCountdownTimer timer, long remainingSeconds)
    {
        ArgumentNullException.ThrowIfNull(timer);

        if (remainingSeconds <= 0)
        {
            if (timer.ZeroMode == CountdownTimerZeroMode.BlankOnZero)
            {
                return string.Empty;
            }

            if (timer.ZeroMode == CountdownTimerZeroMode.CustomTextOnZero)
            {
                return timer.ZeroCustomText ?? string.Empty;
            }
        }

        string formattedTime = FormatHhMmSs(remainingSeconds);
        string template = string.IsNullOrWhiteSpace(timer.DisplayTemplate) ? "{timeleft}" : timer.DisplayTemplate;
        return template
            .Replace("{timeleft}", formattedTime, StringComparison.OrdinalIgnoreCase)
            .Replace("{countdown}", formattedTime, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Applies a positive trigger adjustment to a locked timer, enforcing smart session state,
    /// paused-increase policy, zero-latch rules, cumulative duration caps, and history logging.
    /// </summary>
    private async ValueTask<CountdownTimerTriggerOutcome> ApplyTriggerAdjustmentLockedAsync(
        WorkspaceCountdownTimer timer,
        TimerSessionRuntimeState runtimeState,
        long requestedDeltaSeconds,
        string origin,
        string? externalAppName,
        string? viewerName,
        string eventType,
        string eventDescription,
        decimal? rawAmount,
        string? rawCurrency,
        bool allowPreStreamBuffer,
        bool bypassPausedGuard,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (requestedDeltaSeconds <= 0)
        {
            return new CountdownTimerTriggerOutcome(
                Accepted: false,
                Snapshot: BuildSnapshot(timer, runtimeState, now),
                Reason: "Trigger increase must be positive.");
        }

        if (timer.SessionState == CountdownTimerSessionState.DormantForStream)
        {
            return new CountdownTimerTriggerOutcome(
                Accepted: false,
                Snapshot: BuildSnapshot(timer, runtimeState, now),
                Reason: "Timer is dormant for the current stream session.");
        }

        // Pre-stream buffering during the first 30m after stream.online before StartAsync is invoked.
        if (allowPreStreamBuffer && timer.SessionState == CountdownTimerSessionState.PreStreamBuffering)
        {
            if (runtimeState.BufferedTriggers.Count >= MaxBufferedEntries)
            {
                return new CountdownTimerTriggerOutcome(
                    Accepted: false,
                    Snapshot: BuildSnapshot(timer, runtimeState, now),
                    Reason: "Pre-stream trigger buffer limit reached.");
            }

            runtimeState.BufferedTriggers.Add(new BufferedTriggerItem(requestedDeltaSeconds));
            await this._store.AddHistoryEntryAsync(
                new WorkspaceCountdownTimerHistoryEntry
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = timer.WorkspaceId,
                    TimerId = timer.Id,
                    TimestampUtc = now,
                    Origin = Truncate(origin, 64),
                    ExternalAppName = string.IsNullOrWhiteSpace(externalAppName) ? null : Truncate(externalAppName.Trim(), 128),
                    ViewerName = string.IsNullOrWhiteSpace(viewerName) ? null : Truncate(viewerName.Trim(), 128),
                    EventType = Truncate(eventType, 64),
                    EventDescription = Truncate(eventDescription, 512),
                    RawAmount = rawAmount,
                    RawCurrency = string.IsNullOrWhiteSpace(rawCurrency) ? null : Truncate(rawCurrency.Trim().ToUpperInvariant(), 16),
                    AppliedDeltaSeconds = requestedDeltaSeconds,
                    WasBuffered = true,
                    WasClamped = false,
                },
                cancellationToken).ConfigureAwait(false);

            this.NotifyChanged(timer.WorkspaceId, timer.Id, "buffered");
            return new CountdownTimerTriggerOutcome(
                Accepted: true,
                AppliedDeltaSeconds: requestedDeltaSeconds,
                WasBuffered: true,
                Snapshot: BuildSnapshot(timer, runtimeState, now),
                Reason: "Buffered during pre-stream window.");
        }

        if (timer.RunStatus == CountdownTimerRunStatus.Paused && !bypassPausedGuard && !timer.AllowIncreaseWhilePaused)
        {
            return new CountdownTimerTriggerOutcome(
                Accepted: false,
                Snapshot: BuildSnapshot(timer, runtimeState, now),
                Reason: "Timer is paused and increases while paused are disabled.");
        }

        if (timer.RunStatus == CountdownTimerRunStatus.LatchedAtZero)
        {
            return new CountdownTimerTriggerOutcome(
                Accepted: false,
                Snapshot: BuildSnapshot(timer, runtimeState, now),
                Reason: "Timer has latched at zero and ignores triggers until manually reset or started.");
        }

        (long appliedDelta, bool wasClamped) = ComputeClampedIncrease(timer, requestedDeltaSeconds);
        if (appliedDelta <= 0)
        {
            return new CountdownTimerTriggerOutcome(
                Accepted: false,
                AppliedDeltaSeconds: 0,
                WasClamped: true,
                Snapshot: BuildSnapshot(timer, runtimeState, now),
                Reason: "Maximum cumulative duration cap reached.");
        }

        long currentRemaining = ComputeRemainingSeconds(timer, now);
        bool resumeFromZero = timer.ZeroMode == CountdownTimerZeroMode.StopOnZeroAllowTriggeredResume
            && timer.RunStatus == CountdownTimerRunStatus.Stopped
            && currentRemaining <= 0;

        if (resumeFromZero)
        {
            timer.RemainingSecondsAtAnchor = appliedDelta;
            timer.RunStatus = CountdownTimerRunStatus.Running;
            timer.StateAnchoredAtUtc = now;
            if (timer.SessionState == CountdownTimerSessionState.Idle)
            {
                timer.SessionState = CountdownTimerSessionState.ActiveInUse;
            }
        }
        else if (timer.RunStatus == CountdownTimerRunStatus.Running)
        {
            timer.RemainingSecondsAtAnchor = currentRemaining + appliedDelta;
            timer.StateAnchoredAtUtc = now;
        }
        else
        {
            timer.RemainingSecondsAtAnchor = currentRemaining + appliedDelta;
        }

        timer.CumulativeNetIncreaseSeconds += appliedDelta;
        timer.UpdatedAtUtc = now;

        WorkspaceCountdownTimer saved = await this._store.UpsertTimerAsync(timer, cancellationToken).ConfigureAwait(false);
        await this._store.AddHistoryEntryAsync(
            new WorkspaceCountdownTimerHistoryEntry
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = saved.WorkspaceId,
                TimerId = saved.Id,
                TimestampUtc = now,
                Origin = Truncate(origin, 64),
                ExternalAppName = string.IsNullOrWhiteSpace(externalAppName) ? null : Truncate(externalAppName.Trim(), 128),
                ViewerName = string.IsNullOrWhiteSpace(viewerName) ? null : Truncate(viewerName.Trim(), 128),
                EventType = Truncate(eventType, 64),
                EventDescription = Truncate(eventDescription, 512),
                RawAmount = rawAmount,
                RawCurrency = string.IsNullOrWhiteSpace(rawCurrency) ? null : Truncate(rawCurrency.Trim().ToUpperInvariant(), 16),
                AppliedDeltaSeconds = appliedDelta,
                WasBuffered = false,
                WasClamped = wasClamped,
            },
            cancellationToken).ConfigureAwait(false);

        this.NotifyChanged(saved.WorkspaceId, saved.Id, "triggered");
        return new CountdownTimerTriggerOutcome(
            Accepted: true,
            AppliedDeltaSeconds: appliedDelta,
            WasBuffered: false,
            WasClamped: wasClamped,
            Snapshot: BuildSnapshot(saved, runtimeState, now));
    }

    /// <summary>
    /// Computes the clamped positive seconds to add based on <see cref="WorkspaceCountdownTimer.MaxTotalDurationSeconds"/>.
    /// </summary>
    /// <param name="timer">The timer entity.</param>
    /// <param name="requestedDeltaSeconds">The requested positive increase in seconds.</param>
    /// <returns>The clamped delta and whether clamping occurred.</returns>
    private static (long AppliedDelta, bool WasClamped) ComputeClampedIncrease(
        WorkspaceCountdownTimer timer,
        long requestedDeltaSeconds)
    {
        if (!timer.MaxTotalDurationSeconds.HasValue)
        {
            return (requestedDeltaSeconds, false);
        }

        long cumulativeTotal = timer.InitialDurationSeconds + timer.CumulativeNetIncreaseSeconds;
        long headroom = Math.Max(0L, timer.MaxTotalDurationSeconds.Value - cumulativeTotal);
        if (headroom <= 0)
        {
            return (0L, true);
        }

        long applied = Math.Min(requestedDeltaSeconds, headroom);
        return (applied, applied < requestedDeltaSeconds);
    }

    /// <summary>
    /// Applies a buffered positive duration directly to <paramref name="timer"/> respecting <see cref="WorkspaceCountdownTimer.MaxTotalDurationSeconds"/>.
    /// </summary>
    /// <param name="timer">The timer entity.</param>
    /// <param name="requestedDeltaSeconds">The buffered positive seconds.</param>
    /// <returns>The applied seconds.</returns>
    private static long ApplyPositiveSecondsWithCapLocked(WorkspaceCountdownTimer timer, long requestedDeltaSeconds)
    {
        (long applied, _) = ComputeClampedIncrease(timer, requestedDeltaSeconds);
        if (applied <= 0)
        {
            return 0;
        }

        timer.RemainingSecondsAtAnchor += applied;
        timer.CumulativeNetIncreaseSeconds += applied;
        return applied;
    }

    /// <summary>
    /// Evaluates time-dependent zero-crossing latches, 30-minute pre-stream buffer expirations,
    /// and 30-minute offline grace expirations against <paramref name="now"/>.
    /// </summary>
    /// <param name="timer">The timer entity.</param>
    /// <param name="runtimeState">The ephemeral runtime session state.</param>
    /// <param name="now">The current evaluation timestamp.</param>
    /// <returns><see langword="true"/> if any timer property mutated; otherwise, <see langword="false"/>.</returns>
    private static bool EvaluateDueTransitionsLocked(
        WorkspaceCountdownTimer timer,
        TimerSessionRuntimeState runtimeState,
        DateTimeOffset now)
    {
        bool changed = false;

        if (timer.SessionState == CountdownTimerSessionState.PreStreamBuffering
            && timer.StreamSessionStartedAtUtc.HasValue
            && (now - timer.StreamSessionStartedAtUtc.Value) >= SmartSessionWindowDuration)
        {
            timer.SessionState = CountdownTimerSessionState.DormantForStream;
            runtimeState.BufferedTriggers.Clear();
            runtimeState.BufferedTriggersAppliedInCurrentRun = false;
            changed = true;
        }
        else if (timer.SessionState == CountdownTimerSessionState.OfflineGraceWindow
            && timer.OfflineGraceStartedAtUtc.HasValue
            && (now - timer.OfflineGraceStartedAtUtc.Value) >= SmartSessionWindowDuration)
        {
            if (timer.RunStatus == CountdownTimerRunStatus.Running)
            {
                timer.RemainingSecondsAtAnchor = ComputeRemainingSeconds(timer, now);
                timer.RunStatus = CountdownTimerRunStatus.Stopped;
                timer.StateAnchoredAtUtc = null;
            }

            timer.SessionState = CountdownTimerSessionState.Idle;
            timer.OfflineGraceStartedAtUtc = null;
            timer.StreamSessionStartedAtUtc = null;
            runtimeState.ClearAll();
            changed = true;
        }

        if (timer.RunStatus == CountdownTimerRunStatus.Running && timer.ZeroMode != CountdownTimerZeroMode.AllowNegative)
        {
            long remaining = ComputeRemainingSeconds(timer, now);
            if (remaining <= 0)
            {
                timer.RemainingSecondsAtAnchor = 0;
                timer.StateAnchoredAtUtc = now;
                timer.RunStatus = timer.ZeroMode == CountdownTimerZeroMode.StopOnZeroAllowTriggeredResume
                    ? CountdownTimerRunStatus.Stopped
                    : CountdownTimerRunStatus.LatchedAtZero;
                changed = true;
            }
        }

        return changed;
    }

    /// <summary>
    /// Transitions smart session state on <c>stream.online</c>.
    /// </summary>
    private static bool HandleStreamOnlineLocked(
        WorkspaceCountdownTimer timer,
        TimerSessionRuntimeState runtimeState,
        DateTimeOffset now)
    {
        if (timer.SessionState == CountdownTimerSessionState.OfflineGraceWindow
            && timer.OfflineGraceStartedAtUtc.HasValue
            && (now - timer.OfflineGraceStartedAtUtc.Value) <= SmartSessionWindowDuration)
        {
            timer.SessionState = CountdownTimerSessionState.ActiveInUse;
            timer.OfflineGraceStartedAtUtc = null;
            return true;
        }

        if (timer.RunStatus == CountdownTimerRunStatus.Running)
        {
            timer.SessionState = CountdownTimerSessionState.ActiveInUse;
            timer.StreamSessionStartedAtUtc ??= now;
            timer.OfflineGraceStartedAtUtc = null;
            return true;
        }

        runtimeState.ClearAll();
        timer.SessionState = CountdownTimerSessionState.PreStreamBuffering;
        timer.StreamSessionStartedAtUtc = now;
        timer.OfflineGraceStartedAtUtc = null;
        return true;
    }

    /// <summary>
    /// Transitions smart session state on <c>stream.offline</c>.
    /// </summary>
    private static bool HandleStreamOfflineLocked(
        WorkspaceCountdownTimer timer,
        TimerSessionRuntimeState runtimeState,
        DateTimeOffset now)
    {
        if (timer.SessionState == CountdownTimerSessionState.ActiveInUse)
        {
            timer.SessionState = CountdownTimerSessionState.OfflineGraceWindow;
            timer.OfflineGraceStartedAtUtc = now;
            return true;
        }

        if (timer.SessionState is CountdownTimerSessionState.PreStreamBuffering or CountdownTimerSessionState.DormantForStream)
        {
            timer.SessionState = CountdownTimerSessionState.Idle;
            timer.StreamSessionStartedAtUtc = null;
            timer.OfflineGraceStartedAtUtc = null;
            runtimeState.ClearAll();
            return true;
        }

        return false;
    }

    /// <summary>
    /// Evaluates how many seconds a platform event rule adds, performing currency conversion and rounding if configured.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Exchange rate failure logs a warning and skips applying a miscalculated rule.")]
    private async ValueTask<(long DeltaSeconds, string Description, decimal? RawAmount, string? RawCurrency, bool MatchedRule)> EvaluatePlatformRuleDeltaAsync(
        CountdownTimerPlatformTriggerConfig config,
        string normalizedEventType,
        CountdownTimerPlatformEventRequest request,
        CancellationToken cancellationToken)
    {
        switch (normalizedEventType)
        {
            case "follow":
                return config.FollowIncreaseSeconds > 0
                    ? (config.FollowIncreaseSeconds,
                        string.Create(CultureInfo.InvariantCulture, $"Follow (+{config.FollowIncreaseSeconds}s)"),
                        null,
                        null,
                        true)
                    : (0, string.Empty, null, null, false);

            case "subscribe":
            case "resub":
                {
                    long seconds = ResolveSubscriptionTierSeconds(config.DirectSubTierSeconds, request.Tier);
                    if (seconds <= 0)
                    {
                        return (0, string.Empty, null, null, false);
                    }

                    string tierLabel = string.IsNullOrWhiteSpace(request.Tier) ? "default" : request.Tier.Trim();
                    string eventLabel = normalizedEventType == "resub" ? "Resub" : "Subscription";
                    return (
                        seconds,
                        string.Create(CultureInfo.InvariantCulture, $"{eventLabel} (tier {tierLabel}, +{seconds}s)"),
                        null,
                        null,
                        true);
                }

            case "gift_sub":
                {
                    Dictionary<string, long> tierTable = config.UseSeparateGiftedSubAmounts
                        ? config.GiftedSubTierSeconds
                        : config.DirectSubTierSeconds;
                    long perSubSeconds = ResolveSubscriptionTierSeconds(tierTable, request.Tier);
                    int giftCount = Math.Max(1, request.GiftCount);
                    long totalSeconds = perSubSeconds * giftCount;
                    if (totalSeconds <= 0)
                    {
                        return (0, string.Empty, null, null, false);
                    }

                    string tierLabel = string.IsNullOrWhiteSpace(request.Tier) ? "default" : request.Tier.Trim();
                    return (
                        totalSeconds,
                        string.Create(CultureInfo.InvariantCulture, $"Gifted {giftCount} sub(s) (tier {tierLabel}, +{totalSeconds}s)"),
                        giftCount,
                        null,
                        true);
                }

            case "cheer":
            case "bits":
                {
                    decimal amount = request.Amount ?? 0m;
                    long seconds = await this.EvaluateAmountRuleAsync(config.BitsRule, amount, rawCurrency: null, cancellationToken).ConfigureAwait(false);
                    return seconds > 0
                        ? (seconds,
                            string.Create(CultureInfo.InvariantCulture, $"Cheer {amount.ToString(CultureInfo.InvariantCulture)} bits (+{seconds}s)"),
                            amount,
                            "BITS",
                            true)
                        : (0, string.Empty, amount, "BITS", false);
                }

            case "superchat":
            case "super_chat":
                {
                    CountdownTimerAmountRule? rule = config.SuperChatRule ?? config.TipRule;
                    return await this.EvaluateMonetaryEventAsync(rule, "Super Chat", request, cancellationToken).ConfigureAwait(false);
                }

            case "supersticker":
            case "super_sticker":
            case "sticker":
                {
                    CountdownTimerAmountRule? rule = config.StickerRule ?? config.TipRule;
                    return await this.EvaluateMonetaryEventAsync(rule, "Super Sticker", request, cancellationToken).ConfigureAwait(false);
                }

            case "tip":
            case "donation":
                {
                    string? subType = request.SubEventType?.Trim();
                    CountdownTimerAmountRule? rule = subType switch
                    {
                        not null when subType.Equals("superchat", StringComparison.OrdinalIgnoreCase)
                            || subType.Equals("super_chat", StringComparison.OrdinalIgnoreCase) => config.SuperChatRule ?? config.TipRule,
                        not null when subType.Equals("sticker", StringComparison.OrdinalIgnoreCase)
                            || subType.Equals("supersticker", StringComparison.OrdinalIgnoreCase)
                            || subType.Equals("super_sticker", StringComparison.OrdinalIgnoreCase) => config.StickerRule ?? config.TipRule,
                        _ => config.TipRule,
                    };
                    string label = string.IsNullOrWhiteSpace(subType) ? "Tip" : subType;
                    return await this.EvaluateMonetaryEventAsync(rule, label, request, cancellationToken).ConfigureAwait(false);
                }

            case "charity":
            case "charity_donation":
                return await this.EvaluateMonetaryEventAsync(config.TipRule, "Charity Donation", request, cancellationToken).ConfigureAwait(false);

            case "wishlist":
            case "wishlist_gift":
                return await this.EvaluateMonetaryEventAsync(config.TipRule, "Wishlist Gift", request, cancellationToken).ConfigureAwait(false);

            case "wishlist_contribution":
                return await this.EvaluateMonetaryEventAsync(config.TipRule, "Wishlist Contribution", request, cancellationToken).ConfigureAwait(false);

            default:
                return (0, string.Empty, null, null, false);
        }
    }

    /// <summary>
    /// Evaluates a monetary event (tip, Super Chat, sticker, charity donation, or wishlist gift/contribution) against a <see cref="CountdownTimerAmountRule"/>.
    /// </summary>
    private async ValueTask<(long DeltaSeconds, string Description, decimal? RawAmount, string? RawCurrency, bool MatchedRule)> EvaluateMonetaryEventAsync(
        CountdownTimerAmountRule? rule,
        string label,
        CountdownTimerPlatformEventRequest request,
        CancellationToken cancellationToken)
    {
        decimal amount = request.Amount ?? 0m;
        string rawCurrency = string.IsNullOrWhiteSpace(request.Currency)
            ? (rule?.TargetCurrency ?? "USD")
            : request.Currency.Trim().ToUpperInvariant();

        long seconds = await this.EvaluateAmountRuleAsync(rule, amount, rawCurrency, cancellationToken).ConfigureAwait(false);
        return seconds > 0
            ? (seconds,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{label} {amount.ToString("0.##", CultureInfo.InvariantCulture)} {rawCurrency} (+{seconds}s)"),
                amount,
                rawCurrency,
                true)
            : (0, string.Empty, amount, rawCurrency, false);
    }

    /// <summary>
    /// Evaluates an amount rule including optional currency conversion, minimum amount threshold, and calculation/rounding mode.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Currency conversion failure logs a warning and rejects the rule rather than crashing event processing.")]
    private async ValueTask<long> EvaluateAmountRuleAsync(
        CountdownTimerAmountRule? rule,
        decimal amount,
        string? rawCurrency,
        CancellationToken cancellationToken)
    {
        if (rule is null || !rule.Enabled || rule.UnitQuantity <= 0m || rule.IncreaseSeconds <= 0 || amount <= 0m)
        {
            return 0;
        }

        decimal effectiveAmount = amount;
        if (rule.CurrencyMode == CountdownTimerCurrencyMode.ConvertToTargetCurrency
            && !string.IsNullOrWhiteSpace(rawCurrency)
            && !string.IsNullOrWhiteSpace(rule.TargetCurrency)
            && !string.Equals(rawCurrency.Trim(), rule.TargetCurrency.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            if (this._currencyExchangeRateService is null)
            {
                return 0;
            }

            try
            {
                CurrencyConversionResult conversion = await this._currencyExchangeRateService
                    .ConvertAsync(amount, rawCurrency, rule.TargetCurrency, cancellationToken)
                    .ConfigureAwait(false);
                effectiveAmount = conversion.ConvertedAmount;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                LogCurrencyConversionFailed(this._logger, rawCurrency, rule.TargetCurrency, ex);
                return 0;
            }
        }

        if (effectiveAmount < rule.MinimumAmount)
        {
            return 0;
        }

        if (rule.CalculationMode == CountdownTimerCalculationMode.PerEach)
        {
            long wholeUnits = (long)decimal.Floor(effectiveAmount / rule.UnitQuantity);
            return wholeUnits * rule.IncreaseSeconds;
        }

        decimal exactSeconds = effectiveAmount / rule.UnitQuantity * rule.IncreaseSeconds;
        decimal rounded = rule.RoundingMode switch
        {
            CountdownTimerRoundingMode.Floor => decimal.Floor(exactSeconds),
            CountdownTimerRoundingMode.Ceiling => decimal.Ceiling(exactSeconds),
            CountdownTimerRoundingMode.HalfUp => Math.Round(exactSeconds, 0, MidpointRounding.AwayFromZero),
            CountdownTimerRoundingMode.HalfEven => Math.Round(exactSeconds, 0, MidpointRounding.ToEven),
            _ => decimal.Floor(exactSeconds),
        };

        return Math.Max(0L, (long)rounded);
    }

    /// <summary>
    /// Resolves subscription seconds from a tier dictionary supporting canonical aliases (<c>1000</c>/<c>1</c>, <c>2000</c>/<c>2</c>, <c>3000</c>/<c>3</c>, <c>prime</c>).
    /// </summary>
    private static long ResolveSubscriptionTierSeconds(Dictionary<string, long> tierMap, string? rawTier)
    {
        if (tierMap.Count == 0)
        {
            return 0;
        }

        string candidate = string.IsNullOrWhiteSpace(rawTier) ? "1000" : rawTier.Trim();
        if (tierMap.TryGetValue(candidate, out long direct))
        {
            return Math.Max(0L, direct);
        }

        string? alias = candidate.ToUpperInvariant() switch
        {
            "1" or "TIER1" or "TIER 1" => "1000",
            "1000" => "1",
            "2" or "TIER2" or "TIER 2" => "2000",
            "2000" => "2",
            "3" or "TIER3" or "TIER 3" => "3000",
            "3000" => "3",
            "TWITCH_PRIME" or "PRIME" => "prime",
            _ => null,
        };

        return alias is not null && tierMap.TryGetValue(alias, out long aliased)
            ? Math.Max(0L, aliased)
            : tierMap.TryGetValue("default", out long fallback) ? Math.Max(0L, fallback) : 0;
    }

    /// <summary>
    /// Matches an incoming channel point reward against configured reward rules.
    /// </summary>
    private static CountdownTimerChannelPointRewardRule? MatchChannelPointReward(
        IReadOnlyList<CountdownTimerChannelPointRewardRule> rules,
        string rewardId,
        string rewardTitle)
    {
        foreach (CountdownTimerChannelPointRewardRule rule in rules)
        {
            if (!rule.IsEnabled)
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(rule.RewardId)
                && string.Equals(rule.RewardId.Trim(), rewardId.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return rule;
            }

            if (!string.IsNullOrWhiteSpace(rule.RewardTitle)
                && string.Equals(rule.RewardTitle.Trim(), rewardTitle.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return rule;
            }
        }

        return null;
    }

    /// <summary>
    /// Deserializes <see cref="WorkspaceCountdownTimerPlatformTrigger.ConfigJson"/> with case-insensitive dictionaries.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Malformed JSON falls back to an empty trigger matrix instead of crashing callers.")]
    private static CountdownTimerPlatformTriggerConfig DeserializePlatformConfig(string configJson)
    {
        if (string.IsNullOrWhiteSpace(configJson))
        {
            return new CountdownTimerPlatformTriggerConfig();
        }

        try
        {
            CountdownTimerPlatformTriggerConfig? parsed = JsonSerializer.Deserialize<CountdownTimerPlatformTriggerConfig>(configJson, _jsonOptions);
            if (parsed is null)
            {
                return new CountdownTimerPlatformTriggerConfig();
            }

            parsed.DirectSubTierSeconds = new Dictionary<string, long>(parsed.DirectSubTierSeconds, StringComparer.OrdinalIgnoreCase);
            parsed.GiftedSubTierSeconds = new Dictionary<string, long>(parsed.GiftedSubTierSeconds, StringComparer.OrdinalIgnoreCase);
            return parsed;
        }
        catch
        {
            return new CountdownTimerPlatformTriggerConfig();
        }
    }

    /// <summary>
    /// Builds a live <see cref="CountdownTimerSnapshot"/> for <paramref name="timer"/> at <paramref name="now"/>.
    /// </summary>
    private static CountdownTimerSnapshot BuildSnapshot(
        WorkspaceCountdownTimer timer,
        TimerSessionRuntimeState runtimeState,
        DateTimeOffset now)
    {
        long remaining = ComputeRemainingSeconds(timer, now);
        long cumulativeTotal = timer.InitialDurationSeconds + timer.CumulativeNetIncreaseSeconds;
        long? headroom = timer.MaxTotalDurationSeconds.HasValue
            ? Math.Max(0L, timer.MaxTotalDurationSeconds.Value - cumulativeTotal)
            : null;

        return new CountdownTimerSnapshot(
            Timer: timer,
            RemainingSeconds: remaining,
            FormattedRemaining: FormatHhMmSs(remaining),
            FormattedDisplayText: FormatDisplayFromRemaining(timer, remaining),
            CumulativeTotalDurationSeconds: cumulativeTotal,
            RemainingCapHeadroomSeconds: headroom,
            BufferedTriggerCount: runtimeState.BufferedTriggers.Count);
    }

    /// <summary>
    /// Gets or creates the per-timer synchronization semaphore.
    /// </summary>
    private SemaphoreSlim GetTimerLock(Guid timerId) =>
        this._timerLocks.GetOrAdd(timerId, static _ => new SemaphoreSlim(1, 1));

    /// <summary>
    /// Gets or creates the per-timer runtime session state.
    /// </summary>
    private TimerSessionRuntimeState GetRuntimeState(Guid timerId) =>
        this._sessionStates.GetOrAdd(timerId, static _ => new TimerSessionRuntimeState());

    /// <summary>
    /// Raises <see cref="TimerChanged"/> safely without crashing on subscriber errors.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "UI event subscribers must not fail core timer mutations.")]
    private void NotifyChanged(Guid workspaceId, Guid timerId, string changeType)
    {
        try
        {
            this.TimerChanged?.Invoke(this, new CountdownTimerChangedEventArgs(workspaceId, timerId, changeType));
        }
        catch (Exception ex)
        {
            LogNotificationFailed(this._logger, timerId, ex);
        }
    }

    /// <summary>
    /// Normalizes a timer name or slug into a lowercase URL-safe slug capped at 128 characters.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Timer slugs are normalized to lowercase invariant.")]
    private static string NormalizeSlug(string rawSlug)
    {
        string trimmed = rawSlug.Trim().ToLowerInvariant();
        StringBuilder sb = new(trimmed.Length);
        bool previousDash = false;

        foreach (char ch in trimmed)
        {
            if (char.IsAsciiLetterOrDigit(ch) || ch == '_')
            {
                _ = sb.Append(ch);
                previousDash = false;
            }
            else if (ch is '-' or ' ' or '.' or '/')
            {
                if (!previousDash && sb.Length > 0)
                {
                    _ = sb.Append('-');
                    previousDash = true;
                }
            }
        }

        string result = sb.ToString().Trim('-');
        return result.Length == 0 ? "timer" : Truncate(result, 128);
    }

    /// <summary>
    /// Truncates <paramref name="value"/> to at most <paramref name="maxLength"/> characters.
    /// </summary>
    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];

    /// <summary>
    /// Logs a currency conversion failure during event evaluation.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Currency conversion failed from {SourceCurrency} to {TargetCurrency}; skipping timer amount trigger.")]
    private static partial void LogCurrencyConversionFailed(ILogger logger, string sourceCurrency, string targetCurrency, Exception exception);

    /// <summary>
    /// Logs a subscriber notification error.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "TimerChanged subscriber failed for timer {TimerId}.")]
    private static partial void LogNotificationFailed(ILogger logger, Guid timerId, Exception exception);

    /// <summary>
    /// Ephemeral per-timer session runtime state tracking deduplication sets and pre-stream buffered triggers.
    /// </summary>
    private sealed class TimerSessionRuntimeState
    {
        /// <summary>
        /// Case-insensitive comparer for <c>(PlatformId, UserId)</c> pairs.
        /// </summary>
        private static readonly PlatformUserPairComparer _pairComparer = new();

        /// <summary>
        /// Gets the personal subscriber deduplication set for the active timer session.
        /// </summary>
        public HashSet<(string PlatformId, string UserId)> SeenPersonalSubscribers { get; } = new(_pairComparer);

        /// <summary>
        /// Gets the follower deduplication set for the active timer session.
        /// </summary>
        public HashSet<(string PlatformId, string UserId)> SeenSessionFollowers { get; } = new(_pairComparer);

        /// <summary>
        /// Gets the pre-stream buffered trigger items for the active stream session.
        /// </summary>
        public List<BufferedTriggerItem> BufferedTriggers { get; } = [];

        /// <summary>
        /// Gets or sets a value indicating whether <see cref="BufferedTriggers"/> have already been applied in the current run.
        /// </summary>
        public bool BufferedTriggersAppliedInCurrentRun { get; set; }

        /// <summary>
        /// Clears session deduplication sets while retaining any pre-stream buffered triggers.
        /// </summary>
        public void ClearSessionDeduplication()
        {
            this.SeenPersonalSubscribers.Clear();
            this.SeenSessionFollowers.Clear();
        }

        /// <summary>
        /// Clears all session deduplication sets and pre-stream buffered triggers.
        /// </summary>
        public void ClearAll()
        {
            this.ClearSessionDeduplication();
            this.BufferedTriggers.Clear();
            this.BufferedTriggersAppliedInCurrentRun = false;
        }
    }

    /// <summary>
    /// Represents a buffered pre-stream trigger delta.
    /// </summary>
    /// <param name="DeltaSeconds">The positive duration in seconds captured during buffering.</param>
    private sealed record BufferedTriggerItem(long DeltaSeconds);

    /// <summary>
    /// Case-insensitive equality comparer for <c>(PlatformId, UserId)</c> deduplication tuples.
    /// </summary>
    private sealed class PlatformUserPairComparer : IEqualityComparer<(string PlatformId, string UserId)>
    {
        /// <inheritdoc />
        public bool Equals((string PlatformId, string UserId) x, (string PlatformId, string UserId) y) =>
            string.Equals(x.PlatformId, y.PlatformId, StringComparison.OrdinalIgnoreCase)
            && string.Equals(x.UserId, y.UserId, StringComparison.OrdinalIgnoreCase);

        /// <inheritdoc />
        public int GetHashCode((string PlatformId, string UserId) obj) =>
            HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.PlatformId),
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.UserId));
    }

    /// <summary>
    /// Thread-safe in-memory <see cref="ICountdownTimerStore"/> fallback used when no EF Core store is provided.
    /// </summary>
    private sealed class InMemoryCountdownTimerStore(TimeProvider timeProvider) : ICountdownTimerStore
    {
        /// <summary>
        /// Stored timers keyed by timer identifier.
        /// </summary>
        private readonly ConcurrentDictionary<Guid, WorkspaceCountdownTimer> _timers = new();

        /// <summary>
        /// Stored per-platform triggers keyed by timer identifier and normalized platform identifier.
        /// </summary>
        private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<string, WorkspaceCountdownTimerPlatformTrigger>> _triggers = new();

        /// <summary>
        /// Stored trigger history entries keyed by timer identifier.
        /// </summary>
        private readonly ConcurrentDictionary<Guid, List<WorkspaceCountdownTimerHistoryEntry>> _history = new();

        /// <summary>
        /// Synchronization lock protecting history list reads and writes.
        /// </summary>
        private readonly Lock _historyLock = new();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceCountdownTimer>> ListTimersAsync(
            Guid workspaceId,
            CancellationToken cancellationToken = default)
        {
            IReadOnlyList<WorkspaceCountdownTimer> list =
            [
                .. this._timers.Values
                    .Where(t => t.WorkspaceId == workspaceId)
                    .OrderBy(static t => t.CreatedAtUtc)
                    .Select(CloneTimer),
            ];
            return ValueTask.FromResult(list);
        }

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceCountdownTimer>> ListDueCandidateTimersAsync(
            CancellationToken cancellationToken = default)
        {
            IReadOnlyList<WorkspaceCountdownTimer> list =
            [
                .. this._timers.Values
                    .Where(static t => t.RunStatus == CountdownTimerRunStatus.Running
                        || t.SessionState is CountdownTimerSessionState.PreStreamBuffering or CountdownTimerSessionState.OfflineGraceWindow)
                    .Select(CloneTimer),
            ];
            return ValueTask.FromResult(list);
        }

        /// <inheritdoc />
        public ValueTask<WorkspaceCountdownTimer?> GetTimerByIdAsync(
            Guid workspaceId,
            Guid timerId,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(
                this._timers.TryGetValue(timerId, out WorkspaceCountdownTimer? found) && found.WorkspaceId == workspaceId
                    ? CloneTimer(found)
                    : null);

        /// <inheritdoc />
        public ValueTask<WorkspaceCountdownTimer?> GetTimerBySlugOrNameAsync(
            Guid workspaceId,
            string nameOrSlug,
            CancellationToken cancellationToken = default)
        {
            string trimmed = nameOrSlug.Trim();
            WorkspaceCountdownTimer? bySlug = this._timers.Values.FirstOrDefault(t =>
                t.WorkspaceId == workspaceId
                && string.Equals(t.TimerSlug, trimmed, StringComparison.OrdinalIgnoreCase));
            if (bySlug is not null)
            {
                return ValueTask.FromResult<WorkspaceCountdownTimer?>(CloneTimer(bySlug));
            }

            WorkspaceCountdownTimer? byName = this._timers.Values.FirstOrDefault(t =>
                t.WorkspaceId == workspaceId
                && string.Equals(t.Name, trimmed, StringComparison.OrdinalIgnoreCase));
            return ValueTask.FromResult(byName is null ? null : CloneTimer(byName));
        }

        /// <inheritdoc />
        public ValueTask<WorkspaceCountdownTimer> UpsertTimerAsync(
            WorkspaceCountdownTimer timer,
            CancellationToken cancellationToken = default)
        {
            WorkspaceCountdownTimer copy = CloneTimer(timer);
            if (copy.CreatedAtUtc == default)
            {
                copy.CreatedAtUtc = timeProvider.GetUtcNow();
            }

            this._timers[copy.Id] = copy;
            return ValueTask.FromResult(CloneTimer(copy));
        }

        /// <inheritdoc />
        public ValueTask<bool> DeleteTimerAsync(
            Guid workspaceId,
            Guid timerId,
            CancellationToken cancellationToken = default)
        {
            if (!this._timers.TryGetValue(timerId, out WorkspaceCountdownTimer? existing) || existing.WorkspaceId != workspaceId)
            {
                return ValueTask.FromResult(false);
            }

            _ = this._timers.TryRemove(timerId, out _);
            _ = this._triggers.TryRemove(timerId, out _);
            lock (this._historyLock)
            {
                _ = this._history.TryRemove(timerId, out _);
            }

            return ValueTask.FromResult(true);
        }

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceCountdownTimerPlatformTrigger>> GetPlatformTriggersAsync(
            Guid workspaceId,
            Guid timerId,
            CancellationToken cancellationToken = default)
        {
            if (!this._triggers.TryGetValue(timerId, out ConcurrentDictionary<string, WorkspaceCountdownTimerPlatformTrigger>? map))
            {
                return ValueTask.FromResult<IReadOnlyList<WorkspaceCountdownTimerPlatformTrigger>>([]);
            }

            IReadOnlyList<WorkspaceCountdownTimerPlatformTrigger> list =
            [
                .. map.Values
                    .Where(x => x.WorkspaceId == workspaceId)
                    .OrderBy(static x => x.PlatformId, StringComparer.OrdinalIgnoreCase)
                    .Select(CloneTrigger),
            ];
            return ValueTask.FromResult(list);
        }

        /// <inheritdoc />
        [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform identifiers are normalized to lowercase invariant.")]
        public ValueTask<WorkspaceCountdownTimerPlatformTrigger> UpsertPlatformTriggerAsync(
            WorkspaceCountdownTimerPlatformTrigger trigger,
            CancellationToken cancellationToken = default)
        {
            ConcurrentDictionary<string, WorkspaceCountdownTimerPlatformTrigger> map = this._triggers.GetOrAdd(
                trigger.TimerId,
                static _ => new ConcurrentDictionary<string, WorkspaceCountdownTimerPlatformTrigger>(StringComparer.OrdinalIgnoreCase));

            string key = trigger.PlatformId.Trim().ToLowerInvariant();
            WorkspaceCountdownTimerPlatformTrigger copy = CloneTrigger(trigger);
            copy.PlatformId = key;
            if (map.TryGetValue(key, out WorkspaceCountdownTimerPlatformTrigger? existing))
            {
                copy.Id = existing.Id;
            }

            map[key] = copy;
            return ValueTask.FromResult(CloneTrigger(copy));
        }

        /// <inheritdoc />
        public ValueTask<bool> DeletePlatformTriggerAsync(
            Guid workspaceId,
            Guid timerId,
            string platformId,
            CancellationToken cancellationToken = default) => !this._triggers.TryGetValue(timerId, out ConcurrentDictionary<string, WorkspaceCountdownTimerPlatformTrigger>? map)
                ? ValueTask.FromResult(false)
                : ValueTask.FromResult(map.TryGetValue(platformId, out WorkspaceCountdownTimerPlatformTrigger? existing)
                && existing.WorkspaceId == workspaceId
                && map.TryRemove(platformId, out _));

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceCountdownTimerHistoryEntry>> GetHistoryAsync(
            Guid workspaceId,
            Guid timerId,
            int limit = 200,
            CancellationToken cancellationToken = default)
        {
            lock (this._historyLock)
            {
                if (!this._history.TryGetValue(timerId, out List<WorkspaceCountdownTimerHistoryEntry>? entries))
                {
                    return ValueTask.FromResult<IReadOnlyList<WorkspaceCountdownTimerHistoryEntry>>([]);
                }

                IReadOnlyList<WorkspaceCountdownTimerHistoryEntry> list =
                [
                    .. entries
                        .Where(e => e.WorkspaceId == workspaceId)
                        .OrderByDescending(static e => e.TimestampUtc)
                        .Take(limit)
                        .Select(CloneHistory),
                ];
                return ValueTask.FromResult(list);
            }
        }

        /// <inheritdoc />
        public ValueTask AddHistoryEntryAsync(
            WorkspaceCountdownTimerHistoryEntry entry,
            CancellationToken cancellationToken = default)
        {
            lock (this._historyLock)
            {
                List<WorkspaceCountdownTimerHistoryEntry> list = this._history.GetOrAdd(entry.TimerId, static _ => []);
                list.Add(CloneHistory(entry));
            }

            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        public ValueTask<int> DeleteHistoryAsync(
            Guid workspaceId,
            Guid timerId,
            CancellationToken cancellationToken = default)
        {
            lock (this._historyLock)
            {
                if (!this._history.TryGetValue(timerId, out List<WorkspaceCountdownTimerHistoryEntry>? list))
                {
                    return ValueTask.FromResult(0);
                }

                int removed = list.RemoveAll(e => e.WorkspaceId == workspaceId);
                return ValueTask.FromResult(removed);
            }
        }

        /// <summary>
        /// Clones a <see cref="WorkspaceCountdownTimer"/> so callers cannot mutate store state outside locks.
        /// </summary>
        private static WorkspaceCountdownTimer CloneTimer(WorkspaceCountdownTimer source) => new()
        {
            Id = source.Id,
            WorkspaceId = source.WorkspaceId,
            Name = source.Name,
            TimerSlug = source.TimerSlug,
            InitialDurationSeconds = source.InitialDurationSeconds,
            MaxTotalDurationSeconds = source.MaxTotalDurationSeconds,
            DisplayTemplate = source.DisplayTemplate,
            ZeroMode = source.ZeroMode,
            ZeroCustomText = source.ZeroCustomText,
            AllowIncreaseWhilePaused = source.AllowIncreaseWhilePaused,
            DefaultExternalAppIncreaseSeconds = source.DefaultExternalAppIncreaseSeconds,
            RunStatus = source.RunStatus,
            SessionState = source.SessionState,
            RemainingSecondsAtAnchor = source.RemainingSecondsAtAnchor,
            CumulativeNetIncreaseSeconds = source.CumulativeNetIncreaseSeconds,
            StateAnchoredAtUtc = source.StateAnchoredAtUtc,
            StreamSessionStartedAtUtc = source.StreamSessionStartedAtUtc,
            OfflineGraceStartedAtUtc = source.OfflineGraceStartedAtUtc,
            CreatedAtUtc = source.CreatedAtUtc,
            UpdatedAtUtc = source.UpdatedAtUtc,
        };

        /// <summary>
        /// Clones a <see cref="WorkspaceCountdownTimerPlatformTrigger"/>.
        /// </summary>
        private static WorkspaceCountdownTimerPlatformTrigger CloneTrigger(WorkspaceCountdownTimerPlatformTrigger source) => new()
        {
            Id = source.Id,
            WorkspaceId = source.WorkspaceId,
            TimerId = source.TimerId,
            PlatformId = source.PlatformId,
            IsEnabled = source.IsEnabled,
            ConfigJson = source.ConfigJson,
            UpdatedAtUtc = source.UpdatedAtUtc,
        };

        /// <summary>
        /// Clones a <see cref="WorkspaceCountdownTimerHistoryEntry"/>.
        /// </summary>
        private static WorkspaceCountdownTimerHistoryEntry CloneHistory(WorkspaceCountdownTimerHistoryEntry source) => new()
        {
            Id = source.Id,
            WorkspaceId = source.WorkspaceId,
            TimerId = source.TimerId,
            TimestampUtc = source.TimestampUtc,
            Origin = source.Origin,
            ExternalAppName = source.ExternalAppName,
            ViewerName = source.ViewerName,
            EventType = source.EventType,
            EventDescription = source.EventDescription,
            RawAmount = source.RawAmount,
            RawCurrency = source.RawCurrency,
            AppliedDeltaSeconds = source.AppliedDeltaSeconds,
            WasBuffered = source.WasBuffered,
            WasClamped = source.WasClamped,
        };
    }
}
