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
using System.Globalization;

namespace StreamActions.Core.Actions;

/// <summary>
/// Provides cross-platform IANA/Windows timezone resolution, validation, and DST-safe schedule conversion helpers.
/// </summary>
public static class ScheduleTimeZoneHelper
{
    /// <summary>
    /// Maximum supported timezone identifier length matching database column constraints.
    /// </summary>
    private const int _maxTimeZoneIdLength = 64;

    /// <summary>
    /// Maximum number of minutes to search forward when locating the next valid local instant after a DST spring-forward gap.
    /// </summary>
    private const int _maxDstGapSearchMinutes = 24 * 60;

    /// <summary>
    /// Attempts to resolve an IANA or Windows timezone identifier into a <see cref="TimeZoneInfo"/> instance.
    /// </summary>
    /// <param name="timeZoneId">The timezone identifier to resolve (supporting IANA, Windows, <c>UTC</c>, <c>Etc/UTC</c>, and <c>Z</c>).</param>
    /// <param name="timeZone">When this method returns <see langword="true"/>, contains the resolved <see cref="TimeZoneInfo"/>; otherwise, <see cref="TimeZoneInfo.Utc"/>.</param>
    /// <returns><see langword="true"/> if <paramref name="timeZoneId"/> is recognized; otherwise, <see langword="false"/>.</returns>
    public static bool TryResolveTimeZone(string? timeZoneId, out TimeZoneInfo timeZone)
    {
        if (string.IsNullOrWhiteSpace(timeZoneId))
        {
            timeZone = TimeZoneInfo.Utc;
            return false;
        }

        string trimmed = timeZoneId.Trim();
        if (string.Equals(trimmed, "UTC", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "Etc/UTC", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "Z", StringComparison.OrdinalIgnoreCase))
        {
            timeZone = TimeZoneInfo.Utc;
            return true;
        }

        if (TimeZoneInfo.TryFindSystemTimeZoneById(trimmed, out TimeZoneInfo? direct))
        {
            timeZone = direct;
            return true;
        }

        if (TimeZoneInfo.TryConvertIanaIdToWindowsId(trimmed, out string? windowsId)
            && TimeZoneInfo.TryFindSystemTimeZoneById(windowsId, out TimeZoneInfo? convertedFromIana))
        {
            timeZone = convertedFromIana;
            return true;
        }

        if (TimeZoneInfo.TryConvertWindowsIdToIanaId(trimmed, out string? ianaId)
            && TimeZoneInfo.TryFindSystemTimeZoneById(ianaId, out TimeZoneInfo? convertedFromWindows))
        {
            timeZone = convertedFromWindows;
            return true;
        }

        timeZone = TimeZoneInfo.Utc;
        return false;
    }

    /// <summary>
    /// Normalizes and validates a timezone identifier, returning <see langword="null"/> or <c>UTC</c> when omitted, or throwing <see cref="ArgumentException"/> when unknown.
    /// </summary>
    /// <param name="timeZoneId">The raw timezone identifier.</param>
    /// <param name="allowNullForInherit">
    /// When <see langword="true"/>, null or whitespace returns <see langword="null"/> (meaning inherit workspace default);
    /// when <see langword="false"/>, null or whitespace normalizes to <c>UTC</c>.
    /// </param>
    /// <returns>The trimmed, validated timezone identifier, or <see langword="null"/> when inherited.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="timeZoneId"/> is not recognized or exceeds 64 characters.</exception>
    public static string? NormalizeOrThrow(string? timeZoneId, bool allowNullForInherit)
    {
        if (string.IsNullOrWhiteSpace(timeZoneId))
        {
            return allowNullForInherit ? null : "UTC";
        }

        string trimmed = timeZoneId.Trim();
        return trimmed.Length > _maxTimeZoneIdLength || !TryResolveTimeZone(trimmed, out _)
            ? throw new ArgumentException($"Unknown timezone identifier '{trimmed}'.", nameof(timeZoneId))
            : string.Equals(trimmed, "UTC", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "Z", StringComparison.OrdinalIgnoreCase)
            ? "UTC"
            : trimmed;
    }

    /// <summary>
    /// Resolves the effective <see cref="TimeZoneInfo"/> using trigger -&gt; workspace -&gt; <see cref="TimeZoneInfo.Utc"/> fallback.
    /// </summary>
    /// <param name="triggerTimeZoneId">The optional trigger-level timezone identifier.</param>
    /// <param name="workspaceTimeZoneId">The optional workspace default timezone identifier.</param>
    /// <returns>The resolved <see cref="TimeZoneInfo"/>.</returns>
    public static TimeZoneInfo ResolveEffectiveTimeZone(string? triggerTimeZoneId, string? workspaceTimeZoneId) =>
        !string.IsNullOrWhiteSpace(triggerTimeZoneId) && TryResolveTimeZone(triggerTimeZoneId, out TimeZoneInfo triggerTimeZone)
            ? triggerTimeZone
            : !string.IsNullOrWhiteSpace(workspaceTimeZoneId) && TryResolveTimeZone(workspaceTimeZoneId, out TimeZoneInfo workspaceTimeZone)
            ? workspaceTimeZone
            : TimeZoneInfo.Utc;

    /// <summary>
    /// Converts a wall-clock local date/time in <paramref name="timeZone"/> to a UTC <see cref="DateTimeOffset"/> using deterministic DST rules.
    /// </summary>
    /// <param name="unspecifiedOrLocalDateTime">The wall-clock date/time (or UTC timestamp when <see cref="DateTime.Kind"/> is <see cref="DateTimeKind.Utc"/>).</param>
    /// <param name="timeZone">The target timezone used to interpret wall-clock date/time values.</param>
    /// <param name="utcInstant">When this method returns <see langword="true"/>, contains the resolved UTC instant.</param>
    /// <param name="validationError">When this method returns <see langword="false"/>, contains a diagnostic message describing why the local time is invalid.</param>
    /// <returns><see langword="true"/> if conversion succeeded; <see langword="false"/> when <paramref name="unspecifiedOrLocalDateTime"/> falls inside a nonexistent DST spring-forward gap.</returns>
    [SuppressMessage("Design", "CA1021:Avoid out parameters", Justification = "Try-convert pattern intentionally outputs both the converted UTC instant and an optional validation error message.")]
    public static bool TryConvertOneShotLocalTimeToUtc(
        DateTime unspecifiedOrLocalDateTime,
        TimeZoneInfo timeZone,
        out DateTimeOffset utcInstant,
        out string? validationError)
    {
        ArgumentNullException.ThrowIfNull(timeZone);

        if (unspecifiedOrLocalDateTime.Kind == DateTimeKind.Utc)
        {
            utcInstant = new DateTimeOffset(unspecifiedOrLocalDateTime, TimeSpan.Zero);
            validationError = null;
            return true;
        }

        DateTime wallClock = DateTime.SpecifyKind(unspecifiedOrLocalDateTime, DateTimeKind.Unspecified);

        if (timeZone.IsInvalidTime(wallClock))
        {
            DateTimeOffset? nextValid = FindNextValidInstantAfterGap(wallClock, timeZone);
            string nextValidText = nextValid.HasValue
                ? $" The next valid instant is '{nextValid.Value.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture)}' ({nextValid.Value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)})."
                : string.Empty;

            utcInstant = default;
            validationError = $"Local time '{wallClock.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}' does not exist in timezone '{timeZone.Id}' due to a Daylight Saving Time transition.{nextValidText}";
            return false;
        }

        if (timeZone.IsAmbiguousTime(wallClock))
        {
            TimeSpan earlierOffset = GetEarlierAmbiguousOffset(timeZone, wallClock);
            utcInstant = new DateTimeOffset(wallClock, earlierOffset).ToUniversalTime();
            validationError = null;
            return true;
        }

        TimeSpan offset = timeZone.GetUtcOffset(wallClock);
        utcInstant = new DateTimeOffset(wallClock, offset).ToUniversalTime();
        validationError = null;
        return true;
    }

    /// <summary>
    /// Returns the larger UTC offset for an ambiguous local date/time, corresponding to the earlier UTC occurrence in a DST fall-back fold.
    /// </summary>
    /// <param name="timeZone">The timezone containing the fold.</param>
    /// <param name="unspecifiedLocalDateTime">The ambiguous unspecified wall-clock date/time.</param>
    /// <returns>The maximum <see cref="TimeSpan"/> offset for the earlier occurrence.</returns>
    internal static TimeSpan GetEarlierAmbiguousOffset(TimeZoneInfo timeZone, DateTime unspecifiedLocalDateTime)
    {
        TimeSpan[] offsets = timeZone.GetAmbiguousTimeOffsets(unspecifiedLocalDateTime);
        if (offsets.Length == 0)
        {
            return timeZone.GetUtcOffset(unspecifiedLocalDateTime);
        }

        TimeSpan earlierOffset = offsets[0];
        for (int index = 1; index < offsets.Length; index++)
        {
            if (offsets[index] > earlierOffset)
            {
                earlierOffset = offsets[index];
            }
        }

        return earlierOffset;
    }

    /// <summary>
    /// Locates the first valid local instant following a DST spring-forward gap.
    /// </summary>
    /// <param name="invalidWallClock">The invalid local date/time inside the gap.</param>
    /// <param name="timeZone">The target timezone.</param>
    /// <returns>The next valid <see cref="DateTimeOffset"/> in <paramref name="timeZone"/>, or <see langword="null"/> if not found within 24 hours.</returns>
    private static DateTimeOffset? FindNextValidInstantAfterGap(DateTime invalidWallClock, TimeZoneInfo timeZone)
    {
        DateTime probe = new(
            invalidWallClock.Year,
            invalidWallClock.Month,
            invalidWallClock.Day,
            invalidWallClock.Hour,
            invalidWallClock.Minute,
            0,
            DateTimeKind.Unspecified);

        for (int minute = 1; minute <= _maxDstGapSearchMinutes; minute++)
        {
            DateTime candidate = probe.AddMinutes(minute);
            if (!timeZone.IsInvalidTime(candidate))
            {
                TimeSpan offset = timeZone.IsAmbiguousTime(candidate)
                    ? GetEarlierAmbiguousOffset(timeZone, candidate)
                    : timeZone.GetUtcOffset(candidate);
                return new DateTimeOffset(candidate, offset);
            }
        }

        return null;
    }
}
