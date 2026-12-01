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

using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Actions;

/// <summary>
/// Thread-safe default implementation of <see cref="IRuntimeExecutionTracker"/> backing Workspace and Root Scoped Task Manager views.
/// </summary>
public sealed class RuntimeExecutionTracker : IRuntimeExecutionTracker
{
    /// <summary>
    /// Active Action Block flow executions keyed by execution identifier.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, TrackedFlowEntry> _flows = new();

    /// <summary>
    /// Active ClearScript V8 isolate instances keyed by (WorkspaceId, ScriptId).
    /// </summary>
    private readonly ConcurrentDictionary<ScriptTrackerKey, TrackedScriptEntry> _scripts = new();

    /// <summary>
    /// Cumulative burst reclaim and memory-pressure shed counters keyed by workspace identifier.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, WorkspaceTelemetryCounters> _workspaceTelemetry = new();

    /// <summary>
    /// Most recent global ClearScript V8 memory telemetry summary.
    /// </summary>
    private GlobalClearScriptRuntimeSummary _globalSummary = new(0, 0, 0, 0, false, 0, DateTimeOffset.MinValue);

    /// <inheritdoc/>
    public void RegisterFlow(RunningActionFlowInfo info, Action cancelAction)
    {
        ArgumentNullException.ThrowIfNull(info);
        ArgumentNullException.ThrowIfNull(cancelAction);

        this._flows[info.ExecutionId] = new TrackedFlowEntry(info, cancelAction);
    }

    /// <inheritdoc/>
    public void UpdateFlowStep(Guid executionId, int currentStepIndex, string currentStepName)
    {
        if (this._flows.TryGetValue(executionId, out TrackedFlowEntry? entry))
        {
            entry.Info = entry.Info with
            {
                CurrentStepIndex = currentStepIndex,
                CurrentStepName = currentStepName ?? string.Empty,
            };
        }
    }

    /// <inheritdoc/>
    public void UnregisterFlow(Guid executionId) => _ = this._flows.TryRemove(executionId, out _);

    /// <inheritdoc/>
    public void RegisterScriptIsolate(
        Guid workspaceId,
        Guid scriptId,
        Func<LoadedScriptInstanceInfo?> snapshotProvider,
        Func<CancellationToken, ValueTask> terminateAsync)
    {
        ArgumentNullException.ThrowIfNull(snapshotProvider);
        ArgumentNullException.ThrowIfNull(terminateAsync);

        ScriptTrackerKey key = new(workspaceId, scriptId);
        this._scripts[key] = new TrackedScriptEntry(snapshotProvider, terminateAsync);
    }

    /// <inheritdoc/>
    public void UnregisterScriptIsolate(Guid workspaceId, Guid scriptId)
    {
        ScriptTrackerKey key = new(workspaceId, scriptId);
        _ = this._scripts.TryRemove(key, out _);
    }

    /// <inheritdoc/>
    public IReadOnlyList<RunningActionFlowInfo> GetRunningFlows(Guid? workspaceId = null) =>
        [.. this._flows.Values
            .Select(static entry => entry.Info)
            .Where(info => !workspaceId.HasValue || info.WorkspaceId == workspaceId.Value)
            .OrderBy(static info => info.StartedAtUtc)];

    /// <inheritdoc/>
    public IReadOnlyList<LoadedScriptInstanceInfo> GetLoadedScripts(Guid? workspaceId = null)
    {
        List<LoadedScriptInstanceInfo> results = [];
        foreach (KeyValuePair<ScriptTrackerKey, TrackedScriptEntry> kvp in this._scripts)
        {
            if (workspaceId.HasValue && kvp.Key.WorkspaceId != workspaceId.Value)
            {
                continue;
            }

            LoadedScriptInstanceInfo? snapshot = kvp.Value.SnapshotProvider();
            if (snapshot is not null)
            {
                DateTimeOffset? trackedLastTimeout = kvp.Value.LastTimeoutAtUtc;
                DateTimeOffset? mergedLastTimeout = (snapshot.LastTimeoutAtUtc, trackedLastTimeout) switch
                {
                    (DateTimeOffset a, DateTimeOffset b) => a >= b ? a : b,
                    (DateTimeOffset a, null) => a,
                    (null, DateTimeOffset b) => b,
                    (null, null) => null,
                };

                results.Add(snapshot with
                {
                    BurstReclaimCount = Math.Max(snapshot.BurstReclaimCount, kvp.Value.BurstReclaimCount),
                    MemoryPressureShedCount = Math.Max(snapshot.MemoryPressureShedCount, kvp.Value.MemoryPressureShedCount),
                    TimeoutCount = Math.Max(snapshot.TimeoutCount, kvp.Value.TimeoutCount),
                    LastTimeoutAtUtc = mergedLastTimeout,
                });
            }
        }

        return [.. results.OrderBy(static s => s.ScriptPath, StringComparer.OrdinalIgnoreCase)];
    }

    /// <inheritdoc/>
    public IReadOnlyList<WorkspaceRuntimeSummary> GetWorkspaceSummaries()
    {
        Dictionary<Guid, WorkspaceSummaryAccumulator> byWorkspace = [];

        foreach (TrackedFlowEntry entry in this._flows.Values)
        {
            Guid wsId = entry.Info.WorkspaceId;
            if (!byWorkspace.TryGetValue(wsId, out WorkspaceSummaryAccumulator? acc))
            {
                acc = new WorkspaceSummaryAccumulator();
                byWorkspace[wsId] = acc;
            }

            acc.FlowCount++;
        }

        foreach (TrackedScriptEntry scriptEntry in this._scripts.Values)
        {
            LoadedScriptInstanceInfo? snapshot = scriptEntry.SnapshotProvider();
            if (snapshot is null)
            {
                continue;
            }

            Guid wsId = snapshot.WorkspaceId;
            if (!byWorkspace.TryGetValue(wsId, out WorkspaceSummaryAccumulator? acc))
            {
                acc = new WorkspaceSummaryAccumulator();
                byWorkspace[wsId] = acc;
            }

            acc.UsedBytes += snapshot.UsedHeapBytes;
            if (snapshot.WorkspaceRamQuotaBytes > 0)
            {
                acc.QuotaBytes = snapshot.WorkspaceRamQuotaBytes;
            }

            if (snapshot.WorkspaceBurstRamQuotaBytes > 0)
            {
                acc.BurstQuotaBytes = snapshot.WorkspaceBurstRamQuotaBytes;
            }

            acc.ScriptCount++;
            acc.AggregateActiveCpuPercent += snapshot.RecentActiveCpuPercent;
            acc.SnapshotTimeoutCount += snapshot.TimeoutCount;
        }

        foreach (KeyValuePair<Guid, WorkspaceTelemetryCounters> kvp in this._workspaceTelemetry)
        {
            if (!byWorkspace.TryGetValue(kvp.Key, out WorkspaceSummaryAccumulator? acc))
            {
                acc = new WorkspaceSummaryAccumulator();
                byWorkspace[kvp.Key] = acc;
            }

            acc.TotalBurstReclaimCount = kvp.Value.BurstReclaimCount;
            acc.TotalShedCount = kvp.Value.ShedCount;
            acc.TotalTimeoutCount = kvp.Value.TimeoutCount;
        }

        return [.. byWorkspace
            .Select(static kvp => new WorkspaceRuntimeSummary(
                kvp.Key,
                kvp.Value.UsedBytes,
                kvp.Value.QuotaBytes > 0 ? kvp.Value.QuotaBytes : WorkspaceResourceQuotas.DefaultMaxClearScriptTotalRamBytes,
                kvp.Value.FlowCount,
                kvp.Value.ScriptCount,
                kvp.Value.BurstQuotaBytes > 0 ? kvp.Value.BurstQuotaBytes : WorkspaceResourceQuotas.DefaultMaxClearScriptBurstRamBytes,
                kvp.Value.TotalBurstReclaimCount,
                kvp.Value.TotalShedCount,
                kvp.Value.AggregateActiveCpuPercent,
                Math.Max(kvp.Value.TotalTimeoutCount, kvp.Value.SnapshotTimeoutCount)))
            .OrderBy(static summary => summary.WorkspaceId)];
    }

    /// <inheritdoc/>
    public void RecordScriptBurstReclaim(Guid workspaceId, Guid scriptId)
    {
        WorkspaceTelemetryCounters counters = this._workspaceTelemetry.GetOrAdd(workspaceId, static _ => new WorkspaceTelemetryCounters());
        counters.IncrementBurstReclaim();

        if (this._scripts.TryGetValue(new ScriptTrackerKey(workspaceId, scriptId), out TrackedScriptEntry? entry))
        {
            entry.IncrementBurstReclaim();
        }
    }

    /// <inheritdoc/>
    public void RecordScriptMemoryPressureShed(Guid workspaceId, Guid scriptId, string reason)
    {
        ArgumentNullException.ThrowIfNull(reason);

        WorkspaceTelemetryCounters counters = this._workspaceTelemetry.GetOrAdd(workspaceId, static _ => new WorkspaceTelemetryCounters());
        counters.IncrementShed();

        if (this._scripts.TryGetValue(new ScriptTrackerKey(workspaceId, scriptId), out TrackedScriptEntry? entry))
        {
            entry.IncrementShed();
        }
    }

    /// <inheritdoc/>
    public void RecordScriptTimeout(Guid workspaceId, Guid scriptId, DateTimeOffset occurredAtUtc)
    {
        DateTimeOffset utc = occurredAtUtc.ToUniversalTime();
        WorkspaceTelemetryCounters counters = this._workspaceTelemetry.GetOrAdd(workspaceId, static _ => new WorkspaceTelemetryCounters());
        counters.IncrementTimeout();

        if (this._scripts.TryGetValue(new ScriptTrackerKey(workspaceId, scriptId), out TrackedScriptEntry? entry))
        {
            entry.RecordTimeout(utc);
        }
    }

    /// <inheritdoc/>
    public void UpdateGlobalClearScriptSummary(GlobalClearScriptRuntimeSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        Volatile.Write(ref this._globalSummary, summary);
    }

    /// <inheritdoc/>
    public GlobalClearScriptRuntimeSummary GetGlobalClearScriptSummary() =>
        Volatile.Read(ref this._globalSummary);

    /// <inheritdoc/>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Cancel callbacks on already-disposed flows must not prevent Task Manager cleanup.")]
    public ValueTask<bool> TerminateFlowAsync(Guid executionId, CancellationToken cancellationToken = default)
    {
        if (!this._flows.TryRemove(executionId, out TrackedFlowEntry? entry))
        {
            return ValueTask.FromResult(false);
        }

        try
        {
            entry.CancelAction();
        }
        catch (ObjectDisposedException)
        {
            // Flow completed concurrently with termination request.
        }
        catch (Exception)
        {
            // Ignore disposal races.
        }

        return ValueTask.FromResult(true);
    }

    /// <inheritdoc/>
    public async ValueTask<bool> TerminateScriptAsync(Guid workspaceId, Guid scriptId, CancellationToken cancellationToken = default)
    {
        ScriptTrackerKey key = new(workspaceId, scriptId);
        if (!this._scripts.TryRemove(key, out TrackedScriptEntry? entry))
        {
            return false;
        }

        await entry.TerminateAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <inheritdoc/>
    public async ValueTask<int> TerminateAllForWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default)
    {
        int terminatedCount = 0;

        List<Guid> flowIds = [.. this._flows.Values
            .Where(entry => entry.Info.WorkspaceId == workspaceId)
            .Select(static entry => entry.Info.ExecutionId)];

        foreach (Guid flowId in flowIds)
        {
            if (await this.TerminateFlowAsync(flowId, cancellationToken).ConfigureAwait(false))
            {
                terminatedCount++;
            }
        }

        List<ScriptTrackerKey> scriptKeys = [.. this._scripts.Keys.Where(k => k.WorkspaceId == workspaceId)];
        foreach (ScriptTrackerKey scriptKey in scriptKeys)
        {
            if (await this.TerminateScriptAsync(scriptKey.WorkspaceId, scriptKey.ScriptId, cancellationToken).ConfigureAwait(false))
            {
                terminatedCount++;
            }
        }

        return terminatedCount;
    }

    /// <summary>
    /// Composite key identifying a tracked script isolate.
    /// </summary>
    /// <param name="WorkspaceId">Workspace identifier.</param>
    /// <param name="ScriptId">Script identifier.</param>
    private readonly record struct ScriptTrackerKey(Guid WorkspaceId, Guid ScriptId);

    /// <summary>
    /// Mutable tracking record for an executing flow.
    /// </summary>
    /// <param name="info">Current flow snapshot.</param>
    /// <param name="cancelAction">Cancellation callback.</param>
    private sealed class TrackedFlowEntry(RunningActionFlowInfo info, Action cancelAction)
    {
        /// <summary>
        /// Gets or sets the current flow snapshot.
        /// </summary>
        public RunningActionFlowInfo Info { get; set; } = info;

        /// <summary>
        /// Gets the cancellation callback.
        /// </summary>
        public Action CancelAction { get; } = cancelAction;
    }

    /// <summary>
    /// Tracking record for a loaded ClearScript V8 isolate.
    /// </summary>
    /// <param name="snapshotProvider">Live metrics provider.</param>
    /// <param name="terminateAsync">Surgical termination callback.</param>
    private sealed class TrackedScriptEntry(
        Func<LoadedScriptInstanceInfo?> snapshotProvider,
        Func<CancellationToken, ValueTask> terminateAsync)
    {
        /// <summary>
        /// Per-isolate burst reclaim count.
        /// </summary>
        private long _burstReclaimCount;

        /// <summary>
        /// Per-isolate memory-pressure shed count.
        /// </summary>
        private long _memoryPressureShedCount;

        /// <summary>
        /// Synchronization lock protecting per-isolate timeout count and timestamp updates.
        /// </summary>
        private readonly Lock _timeoutLock = new();

        /// <summary>
        /// Per-isolate CPU timeout count.
        /// </summary>
        private long _timeoutCount;

        /// <summary>
        /// UTC timestamp of the most recent CPU timeout recorded for this isolate.
        /// </summary>
        private DateTimeOffset? _lastTimeoutAtUtc;

        /// <summary>
        /// Gets the live metrics provider.
        /// </summary>
        public Func<LoadedScriptInstanceInfo?> SnapshotProvider { get; } = snapshotProvider;

        /// <summary>
        /// Gets the surgical termination callback.
        /// </summary>
        public Func<CancellationToken, ValueTask> TerminateAsync { get; } = terminateAsync;

        /// <summary>
        /// Gets the recorded burst reclaim count for this isolate.
        /// </summary>
        public long BurstReclaimCount => Interlocked.Read(ref this._burstReclaimCount);

        /// <summary>
        /// Gets the recorded memory-pressure shed count for this isolate.
        /// </summary>
        public long MemoryPressureShedCount => Interlocked.Read(ref this._memoryPressureShedCount);

        /// <summary>
        /// Gets the recorded CPU timeout count for this isolate.
        /// </summary>
        public long TimeoutCount
        {
            get
            {
                lock (this._timeoutLock)
                {
                    return this._timeoutCount;
                }
            }
        }

        /// <summary>
        /// Gets the UTC timestamp of the most recent CPU timeout recorded for this isolate.
        /// </summary>
        public DateTimeOffset? LastTimeoutAtUtc
        {
            get
            {
                lock (this._timeoutLock)
                {
                    return this._lastTimeoutAtUtc;
                }
            }
        }

        /// <summary>
        /// Increments the burst reclaim count for this isolate.
        /// </summary>
        public void IncrementBurstReclaim() => _ = Interlocked.Increment(ref this._burstReclaimCount);

        /// <summary>
        /// Increments the memory-pressure shed count for this isolate.
        /// </summary>
        public void IncrementShed() => _ = Interlocked.Increment(ref this._memoryPressureShedCount);

        /// <summary>
        /// Records a CPU timeout occurrence for this isolate.
        /// </summary>
        /// <param name="occurredAtUtc">The UTC timestamp of the timeout.</param>
        public void RecordTimeout(DateTimeOffset occurredAtUtc)
        {
            lock (this._timeoutLock)
            {
                this._timeoutCount++;
                if (this._lastTimeoutAtUtc is null || occurredAtUtc > this._lastTimeoutAtUtc.Value)
                {
                    this._lastTimeoutAtUtc = occurredAtUtc;
                }
            }
        }
    }

    /// <summary>
    /// Thread-safe per-workspace telemetry counters for burst reclaims, memory-pressure sheds, and timeouts.
    /// </summary>
    private sealed class WorkspaceTelemetryCounters
    {
        /// <summary>
        /// Cumulative burst reclaim count.
        /// </summary>
        private long _burstReclaimCount;

        /// <summary>
        /// Cumulative memory-pressure shed count.
        /// </summary>
        private long _shedCount;

        /// <summary>
        /// Cumulative CPU execution timeout count.
        /// </summary>
        private long _timeoutCount;

        /// <summary>
        /// Gets the cumulative burst reclaim count.
        /// </summary>
        public long BurstReclaimCount => Interlocked.Read(ref this._burstReclaimCount);

        /// <summary>
        /// Gets the cumulative memory-pressure shed count.
        /// </summary>
        public long ShedCount => Interlocked.Read(ref this._shedCount);

        /// <summary>
        /// Gets the cumulative CPU execution timeout count.
        /// </summary>
        public long TimeoutCount => Interlocked.Read(ref this._timeoutCount);

        /// <summary>
        /// Increments the cumulative burst reclaim count.
        /// </summary>
        public void IncrementBurstReclaim() => _ = Interlocked.Increment(ref this._burstReclaimCount);

        /// <summary>
        /// Increments the cumulative shed count.
        /// </summary>
        public void IncrementShed() => _ = Interlocked.Increment(ref this._shedCount);

        /// <summary>
        /// Increments the cumulative CPU execution timeout count.
        /// </summary>
        public void IncrementTimeout() => _ = Interlocked.Increment(ref this._timeoutCount);
    }

    /// <summary>
    /// Mutable workspace summary builder used while aggregating <see cref="GetWorkspaceSummaries"/>.
    /// </summary>
    private sealed class WorkspaceSummaryAccumulator
    {
        /// <summary>Gets or sets the combined used V8 heap bytes.</summary>
        public long UsedBytes { get; set; }

        /// <summary>Gets or sets the effective workspace base RAM quota.</summary>
        public long QuotaBytes { get; set; }

        /// <summary>Gets or sets the effective workspace burst RAM allowance.</summary>
        public long BurstQuotaBytes { get; set; }

        /// <summary>Gets or sets the active Action Block flow count.</summary>
        public int FlowCount { get; set; }

        /// <summary>Gets or sets the loaded ClearScript isolate count.</summary>
        public int ScriptCount { get; set; }

        /// <summary>Gets or sets the total burst reclaim count.</summary>
        public long TotalBurstReclaimCount { get; set; }

        /// <summary>Gets or sets the total memory-pressure shed count.</summary>
        public long TotalShedCount { get; set; }

        /// <summary>Gets or sets the sum of recent active-slice CPU percentages across loaded isolates.</summary>
        public double AggregateActiveCpuPercent { get; set; }

        /// <summary>Gets or sets the cumulative workspace timeout count.</summary>
        public long TotalTimeoutCount { get; set; }

        /// <summary>Gets or sets the sum of timeout counts reported by currently loaded isolate snapshots.</summary>
        public long SnapshotTimeoutCount { get; set; }
    }
}

