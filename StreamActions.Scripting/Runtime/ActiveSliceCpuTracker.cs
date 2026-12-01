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

using System.Diagnostics;

namespace StreamActions.Scripting.Runtime;

/// <summary>
/// Tracks rolling active synchronous V8 execution slices (excluding async <c>await</c> / Promise wait time)
/// to compute cross-platform active CPU utilization percentages.
/// </summary>
internal sealed class ActiveSliceCpuTracker
{
    /// <summary>
    /// Default bounded ring-buffer capacity for completed active execution slices.
    /// </summary>
    public const int DefaultCapacity = 128;

    /// <summary>
    /// Default rolling window duration over which active-slice CPU utilization is computed.
    /// </summary>
    public static readonly TimeSpan DefaultWindowDuration = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Minimum effective rolling window duration (100 ms) so newly loaded spin-loops immediately report ~100%.
    /// </summary>
    private static readonly TimeSpan _minimumEffectiveWindow = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// Synchronization lock protecting ring-buffer writes, in-flight slice state, and window reads.
    /// </summary>
    private readonly Lock _lock = new();

    /// <summary>
    /// Time provider supplying UTC timestamps for slice anchoring.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Configured rolling window duration.
    /// </summary>
    private readonly TimeSpan _windowDuration;

    /// <summary>
    /// Fixed-size ring buffer storing completed synchronous execution slices.
    /// </summary>
    private readonly ActiveSliceEntry[] _slices;

    /// <summary>
    /// Next write slot index inside <see cref="_slices"/>.
    /// </summary>
    private int _writeIndex;

    /// <summary>
    /// Number of valid entries currently stored in <see cref="_slices"/>.
    /// </summary>
    private int _count;

    /// <summary>
    /// Re-entrant nesting depth for active synchronous execution slices.
    /// </summary>
    private int _inFlightDepth;

    /// <summary>
    /// UTC timestamp when the outermost in-flight synchronous slice started.
    /// </summary>
    private DateTimeOffset _inFlightStartUtc;

    /// <summary>
    /// High-resolution <see cref="Stopwatch"/> timestamp captured when the outermost in-flight slice started.
    /// </summary>
    private long _inFlightStartStopwatchTicks;

    /// <summary>
    /// Initializes a new instance of the <see cref="ActiveSliceCpuTracker"/> class.
    /// </summary>
    /// <param name="timeProvider">Optional time provider (defaults to <see cref="TimeProvider.System"/>).</param>
    /// <param name="windowDuration">Optional rolling window duration (defaults to 15 seconds).</param>
    /// <param name="capacity">Optional bounded ring-buffer capacity (defaults to 128 entries).</param>
    public ActiveSliceCpuTracker(TimeProvider? timeProvider = null, TimeSpan? windowDuration = null, int capacity = DefaultCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);

        TimeSpan effectiveWindow = windowDuration ?? DefaultWindowDuration;
        if (effectiveWindow <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(windowDuration), effectiveWindow, "Rolling window duration must be positive.");
        }

        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._windowDuration = effectiveWindow;
        this._slices = new ActiveSliceEntry[capacity];
    }

    /// <summary>
    /// Marks the start of a synchronous V8 execution slice, supporting re-entrant nesting safely.
    /// </summary>
    public void BeginActiveSlice()
    {
        lock (this._lock)
        {
            if (this._inFlightDepth == 0)
            {
                this._inFlightStartUtc = this._timeProvider.GetUtcNow();
                this._inFlightStartStopwatchTicks = Stopwatch.GetTimestamp();
            }

            this._inFlightDepth++;
        }
    }

    /// <summary>
    /// Marks the end of the current synchronous V8 execution slice and records it when the outermost depth completes.
    /// </summary>
    public void EndActiveSlice()
    {
        lock (this._lock)
        {
            if (this._inFlightDepth <= 0)
            {
                return;
            }

            this._inFlightDepth--;
            if (this._inFlightDepth > 0)
            {
                return;
            }

            DateTimeOffset endUtc = this._timeProvider.GetUtcNow().ToUniversalTime();
            TimeSpan wallElapsed = Stopwatch.GetElapsedTime(this._inFlightStartStopwatchTicks);
            TimeSpan clockElapsed = endUtc > this._inFlightStartUtc
                ? endUtc - this._inFlightStartUtc
                : TimeSpan.Zero;
            TimeSpan elapsed = wallElapsed >= clockElapsed ? wallElapsed : clockElapsed;
            DateTimeOffset startUtc = endUtc - elapsed;
            this.AppendSliceLocked(startUtc, endUtc);
        }
    }

    /// <summary>
    /// Directly records a completed active execution slice bounded by <paramref name="startUtc"/> and <paramref name="endUtc"/>.
    /// </summary>
    /// <param name="startUtc">UTC start timestamp of the active slice.</param>
    /// <param name="endUtc">UTC end timestamp of the active slice.</param>
    public void RecordSlice(DateTimeOffset startUtc, DateTimeOffset endUtc)
    {
        DateTimeOffset normalizedStart = startUtc.ToUniversalTime();
        DateTimeOffset normalizedEnd = endUtc.ToUniversalTime();
        if (normalizedEnd <= normalizedStart)
        {
            return;
        }

        lock (this._lock)
        {
            this.AppendSliceLocked(normalizedStart, normalizedEnd);
        }
    }

    /// <summary>
    /// Computes the rolling active-slice CPU utilization percentage (0..100) at <paramref name="nowUtc"/>
    /// for an isolate loaded at <paramref name="loadedAtUtc"/>.
    /// </summary>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <param name="loadedAtUtc">UTC timestamp when the isolate was loaded.</param>
    /// <returns>Rolling active CPU percentage clamped to <c>[0.0, 100.0]</c>.</returns>
    public double GetRecentActiveCpuPercent(DateTimeOffset nowUtc, DateTimeOffset loadedAtUtc)
    {
        DateTimeOffset normalizedNow = nowUtc.ToUniversalTime();
        DateTimeOffset normalizedLoaded = loadedAtUtc.ToUniversalTime();

        TimeSpan effectiveWindow = TimeSpan.FromTicks(
            Math.Min(
                this._windowDuration.Ticks,
                Math.Max(
                    _minimumEffectiveWindow.Ticks,
                    Math.Max(0L, (normalizedNow - normalizedLoaded).Ticks))));

        long windowEndTicks = normalizedNow.UtcTicks;
        long windowStartTicks = (normalizedNow - effectiveWindow).UtcTicks;
        long activeTicks = 0L;

        lock (this._lock)
        {
            for (int i = 0; i < this._count; i++)
            {
                ActiveSliceEntry entry = this._slices[i];
                activeTicks += ComputeOverlapTicks(entry.StartUtc.UtcTicks, entry.EndUtc.UtcTicks, windowStartTicks, windowEndTicks);
            }

            if (this._inFlightDepth > 0)
            {
                TimeSpan wallElapsed = Stopwatch.GetElapsedTime(this._inFlightStartStopwatchTicks);
                TimeSpan clockElapsed = normalizedNow > this._inFlightStartUtc
                    ? normalizedNow - this._inFlightStartUtc
                    : TimeSpan.Zero;
                TimeSpan inFlightElapsed = wallElapsed >= clockElapsed ? wallElapsed : clockElapsed;
                long inFlightStartTicks = (normalizedNow - inFlightElapsed).UtcTicks;
                activeTicks += ComputeOverlapTicks(inFlightStartTicks, windowEndTicks, windowStartTicks, windowEndTicks);
            }
        }

        double activeMs = (double)activeTicks / TimeSpan.TicksPerMillisecond;
        double effectiveWindowMs = (double)effectiveWindow.Ticks / TimeSpan.TicksPerMillisecond;
        return effectiveWindowMs <= 0.0
            ? 0.0
            : Math.Clamp(activeMs / effectiveWindowMs * 100.0, 0.0, 100.0);
    }

    /// <summary>
    /// Appends a completed slice to the ring buffer while <see cref="_lock"/> is held.
    /// </summary>
    /// <param name="startUtc">Normalized UTC start timestamp.</param>
    /// <param name="endUtc">Normalized UTC end timestamp.</param>
    private void AppendSliceLocked(DateTimeOffset startUtc, DateTimeOffset endUtc)
    {
        if (endUtc <= startUtc)
        {
            return;
        }

        this._slices[this._writeIndex] = new ActiveSliceEntry(startUtc, endUtc);
        this._writeIndex = (this._writeIndex + 1) % this._slices.Length;
        if (this._count < this._slices.Length)
        {
            this._count++;
        }
    }

    /// <summary>
    /// Computes the tick overlap between a slice interval and a rolling window interval.
    /// </summary>
    /// <param name="sliceStartTicks">Slice start UTC ticks.</param>
    /// <param name="sliceEndTicks">Slice end UTC ticks.</param>
    /// <param name="windowStartTicks">Window start UTC ticks.</param>
    /// <param name="windowEndTicks">Window end UTC ticks.</param>
    /// <returns>Overlapping ticks, or <c>0</c> if disjoint.</returns>
    private static long ComputeOverlapTicks(
        long sliceStartTicks,
        long sliceEndTicks,
        long windowStartTicks,
        long windowEndTicks)
    {
        long overlapStart = Math.Max(sliceStartTicks, windowStartTicks);
        long overlapEnd = Math.Min(sliceEndTicks, windowEndTicks);
        return overlapEnd > overlapStart ? overlapEnd - overlapStart : 0L;
    }

    /// <summary>
    /// Ring-buffer entry representing a completed synchronous V8 execution slice.
    /// </summary>
    /// <param name="StartUtc">UTC start timestamp of the slice.</param>
    /// <param name="EndUtc">UTC end timestamp of the slice.</param>
    private readonly record struct ActiveSliceEntry(DateTimeOffset StartUtc, DateTimeOffset EndUtc);
}
