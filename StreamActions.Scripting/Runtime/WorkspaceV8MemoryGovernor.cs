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

using StreamActions.Core.Scripting;

namespace StreamActions.Scripting.Runtime;

/// <summary>
/// Exception thrown when a workspace's ClearScript V8 isolates exceed its Tier 1 <c>MaxClearScriptTotalRamBytes</c> quota.
/// </summary>
public sealed class ScriptMemoryQuotaExceededException : InvalidOperationException
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ScriptMemoryQuotaExceededException"/> class.
    /// </summary>
    public ScriptMemoryQuotaExceededException()
        : base("Workspace ClearScript V8 memory quota exceeded.")
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ScriptMemoryQuotaExceededException"/> class with a message.
    /// </summary>
    /// <param name="message">The error message.</param>
    public ScriptMemoryQuotaExceededException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ScriptMemoryQuotaExceededException"/> class with a message and inner exception.
    /// </summary>
    /// <param name="message">The error message.</param>
    /// <param name="innerException">The inner exception.</param>
    public ScriptMemoryQuotaExceededException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Result of auditing a workspace's ClearScript V8 isolates against its base and transient burst quotas.
/// </summary>
/// <param name="TotalUsedHeapBytes">Total V8 heap bytes measured across the workspace after any exhaustive GC pass.</param>
/// <param name="EffectiveCeilingBytes">The active ceiling used during the audit (base quota when idle, or base plus burst when actively executing).</param>
/// <param name="BurstReclaimed">Whether exhaustive garbage collection reclaimed temporary burst allocations back within the effective ceiling without eviction.</param>
/// <param name="IsolatesToEvict">Ordered list of isolates that must be unloaded to return retained heap within the effective ceiling.</param>
internal sealed record WorkspaceMemoryAuditResult(
    long TotalUsedHeapBytes,
    long EffectiveCeilingBytes,
    bool BurstReclaimed,
    IReadOnlyList<ScriptIsolateInstance> IsolatesToEvict);

/// <summary>
/// Monitors total V8 heap memory across all loaded <see cref="ScriptIsolateInstance"/> isolates in a workspace
/// against the Tier 1 <c>MaxClearScriptTotalRamBytes</c> base quota and <c>MaxClearScriptBurstRamBytes</c> transient burst allowance.
/// </summary>
internal sealed class WorkspaceV8MemoryGovernor
{
    /// <summary>
    /// Computes the combined V8 used heap bytes across all loaded isolates in the workspace.
    /// </summary>
    /// <param name="isolates">Currently loaded script isolates.</param>
    /// <returns>Total used heap bytes.</returns>
    public static long GetTotalUsedHeapBytes(IEnumerable<ScriptIsolateInstance> isolates)
    {
        ArgumentNullException.ThrowIfNull(isolates);

        long total = 0;
        foreach (ScriptIsolateInstance isolate in isolates)
        {
            if (!isolate.IsDisposed)
            {
                total += isolate.GetUsedHeapBytes();
            }
        }

        return total;
    }

    /// <summary>
    /// Validates whether the workspace has remaining memory headroom against its base quota before loading a new isolate
    /// and returns the clamped per-isolate heap limit. Burst RAM is never used to admit additional isolates.
    /// </summary>
    /// <param name="isolates">Currently loaded script isolates.</param>
    /// <param name="baseQuotaBytes">Effective Tier 1 <c>MaxClearScriptTotalRamBytes</c> limit.</param>
    /// <returns>The clamped <see cref="UIntPtr"/> heap limit for a new V8 isolate.</returns>
    public static nuint ComputeNextIsolateHeapLimit(
        IEnumerable<ScriptIsolateInstance> isolates,
        long baseQuotaBytes)
    {
        long used = GetTotalUsedHeapBytes(isolates);
        long remaining = baseQuotaBytes - used;
        return remaining <= 0
            ? throw new ScriptMemoryQuotaExceededException(
                $"Workspace ClearScript RAM usage ({used} bytes) has reached Tier 1 MaxClearScriptTotalRamBytes ({baseQuotaBytes} bytes).")
            : (nuint)remaining;
    }

    /// <summary>
    /// Clamps individual isolate <c>MaxRuntimeHeapSize</c> limits against either the base quota or <c>base + burst</c> during active execution.
    /// </summary>
    /// <param name="isolates">Currently loaded script isolates.</param>
    /// <param name="baseQuotaBytes">Effective Tier 1 <c>MaxClearScriptTotalRamBytes</c> limit.</param>
    /// <param name="burstQuotaBytes">Effective Tier 1 <c>MaxClearScriptBurstRamBytes</c> allowance.</param>
    /// <param name="hasActiveExecution">Whether at least one isolate in the workspace is currently executing.</param>
    public static void ClampIsolateHeapLimits(
        IEnumerable<ScriptIsolateInstance> isolates,
        long baseQuotaBytes,
        long burstQuotaBytes,
        bool hasActiveExecution)
    {
        ArgumentNullException.ThrowIfNull(isolates);

        List<ScriptIsolateInstance> snapshot = [.. isolates.Where(static i => !i.IsDisposed)];
        if (snapshot.Count == 0)
        {
            return;
        }

        long effectiveCeiling = hasActiveExecution
            ? baseQuotaBytes + Math.Max(0L, burstQuotaBytes)
            : baseQuotaBytes;

        long totalUsed = GetTotalUsedHeapBytes(snapshot);
        ClampLimitsCore(snapshot, totalUsed, baseQuotaBytes, burstQuotaBytes, effectiveCeiling);
    }

    /// <summary>
    /// Audits aggregate workspace V8 heap usage against <paramref name="baseQuotaBytes"/> and transient <paramref name="burstQuotaBytes"/>,
    /// performing exhaustive garbage collection when needed and returning any isolates that must be evicted.
    /// </summary>
    /// <param name="isolates">Currently loaded script isolates.</param>
    /// <param name="baseQuotaBytes">Effective Tier 1 <c>MaxClearScriptTotalRamBytes</c> limit.</param>
    /// <param name="burstQuotaBytes">Effective Tier 1 <c>MaxClearScriptBurstRamBytes</c> allowance.</param>
    /// <param name="hasActiveExecution">Whether at least one isolate in the workspace is currently executing.</param>
    /// <param name="offendingScriptId">Optional script identifier to prioritize for eviction if retained heap exceeds the ceiling.</param>
    /// <returns>The <see cref="WorkspaceMemoryAuditResult"/> detailing measured heap, GC reclaim status, and eviction candidates.</returns>
    public static WorkspaceMemoryAuditResult AuditWorkspaceQuota(
        IEnumerable<ScriptIsolateInstance> isolates,
        long baseQuotaBytes,
        long burstQuotaBytes,
        bool hasActiveExecution,
        Guid? offendingScriptId = null)
    {
        ArgumentNullException.ThrowIfNull(isolates);

        List<ScriptIsolateInstance> snapshot = [.. isolates.Where(static i => !i.IsDisposed)];
        long safeBurst = Math.Max(0L, burstQuotaBytes);
        long effectiveCeiling = hasActiveExecution
            ? baseQuotaBytes + safeBurst
            : baseQuotaBytes;

        if (snapshot.Count == 0)
        {
            return new WorkspaceMemoryAuditResult(0, effectiveCeiling, BurstReclaimed: false, []);
        }

        long totalUsed = GetTotalUsedHeapBytes(snapshot);
        bool burstReclaimed = false;
        List<ScriptIsolateInstance> toEvict = [];

        if (totalUsed > baseQuotaBytes)
        {
            if (hasActiveExecution && totalUsed <= effectiveCeiling)
            {
                // Transient burst within base + burst during active execution is allowed without eviction.
            }
            else
            {
                foreach (ScriptIsolateInstance isolate in snapshot)
                {
                    isolate.CollectGarbage(exhaustive: true);
                }

                totalUsed = GetTotalUsedHeapBytes(snapshot);
                if (totalUsed <= effectiveCeiling)
                {
                    burstReclaimed = true;
                }
                else
                {
                    List<(ScriptIsolateInstance Isolate, long UsedBytes)> ordered = [.. snapshot
                        .Select(static i => (Isolate: i, UsedBytes: i.GetUsedHeapBytes()))
                        .OrderBy(item => offendingScriptId.HasValue && item.Isolate.ScriptId == offendingScriptId.Value ? 0 : 1)
                        .ThenBy(static item => item.Isolate.LifecycleMode != ScriptLifecycleMode.PermanentResident ? 0 : 1)
                        .ThenByDescending(static item => item.UsedBytes)
                        .ThenBy(static item => item.Isolate.LastActivityAtUtc)
                        .ThenBy(static item => item.Isolate.ScriptId)];

                    long remainingUsed = totalUsed;
                    foreach ((ScriptIsolateInstance candidate, long candidateUsed) in ordered)
                    {
                        if (remainingUsed <= effectiveCeiling)
                        {
                            break;
                        }

                        toEvict.Add(candidate);
                        remainingUsed = Math.Max(0L, remainingUsed - candidateUsed);
                    }
                }
            }
        }

        if (toEvict.Count == 0)
        {
            ClampLimitsCore(snapshot, totalUsed, baseQuotaBytes, safeBurst, effectiveCeiling);
        }
        else
        {
            HashSet<Guid> evictedIds = [.. toEvict.Select(static i => i.ScriptId)];
            List<ScriptIsolateInstance> survivors = [.. snapshot.Where(i => !evictedIds.Contains(i.ScriptId))];
            if (survivors.Count > 0)
            {
                long survivorUsed = GetTotalUsedHeapBytes(survivors);
                ClampLimitsCore(survivors, survivorUsed, baseQuotaBytes, safeBurst, effectiveCeiling);
            }
        }

        return new WorkspaceMemoryAuditResult(totalUsed, effectiveCeiling, burstReclaimed, toEvict);
    }

    /// <summary>
    /// Updates each isolate's <c>MaxRuntimeHeapSize</c> ceiling relative to the remaining workspace headroom.
    /// </summary>
    /// <param name="isolates">Active non-disposed isolates.</param>
    /// <param name="totalUsed">Combined used heap bytes across <paramref name="isolates"/>.</param>
    /// <param name="baseQuotaBytes">Effective Tier 1 base RAM quota in bytes.</param>
    /// <param name="burstQuotaBytes">Effective Tier 1 burst RAM allowance in bytes.</param>
    /// <param name="effectiveCeiling">The current workspace ceiling (base or base + burst).</param>
    private static void ClampLimitsCore(
        List<ScriptIsolateInstance> isolates,
        long totalUsed,
        long baseQuotaBytes,
        long burstQuotaBytes,
        long effectiveCeiling)
    {
        foreach (ScriptIsolateInstance isolate in isolates)
        {
            long isolateUsed = isolate.GetUsedHeapBytes();
            long otherUsed = Math.Max(0L, totalUsed - isolateUsed);
            long maxForIsolate = Math.Max(isolateUsed, Math.Max(1L, effectiveCeiling - otherUsed));
            isolate.UpdateMaxRuntimeHeapSize((nuint)maxForIsolate, baseQuotaBytes, burstQuotaBytes);
        }
    }
}

