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

namespace StreamActions.Core.Timers;

/// <summary>
/// Defines how a countdown timer behaves upon reaching zero.
/// </summary>
public enum CountdownTimerZeroMode
{
    /// <summary>
    /// Latches at <c>00:00:00</c> and ignores subsequent triggers until manually reset or started.
    /// </summary>
    StopOnZero = 0,

    /// <summary>
    /// Stops at zero and renders an empty string once zero is reached.
    /// </summary>
    BlankOnZero = 1,

    /// <summary>
    /// Stops at zero and renders the configured custom text once zero is reached.
    /// </summary>
    CustomTextOnZero = 2,

    /// <summary>
    /// Stops at <c>00:00:00</c> and automatically resumes counting down when a valid trigger adds positive time.
    /// </summary>
    StopOnZeroAllowTriggeredResume = 3,

    /// <summary>
    /// Continues counting down below zero with negative formatting (for example, <c>-00:00:01</c>).
    /// </summary>
    AllowNegative = 4,
}

/// <summary>
/// Represents the current playback run state of a countdown timer.
/// </summary>
public enum CountdownTimerRunStatus
{
    /// <summary>
    /// The timer is stopped and not counting down.
    /// </summary>
    Stopped = 0,

    /// <summary>
    /// The timer is actively counting down.
    /// </summary>
    Running = 1,

    /// <summary>
    /// The timer is paused at its remaining balance.
    /// </summary>
    Paused = 2,

    /// <summary>
    /// The timer reached zero and latched against further triggers until manually reset or started.
    /// </summary>
    LatchedAtZero = 3,
}

/// <summary>
/// Represents the smart stream-session lifecycle state of a countdown timer.
/// </summary>
public enum CountdownTimerSessionState
{
    /// <summary>
    /// No active stream session is bound to the timer.
    /// </summary>
    Idle = 0,

    /// <summary>
    /// Stream started within the 30-minute pre-start window; incoming triggers are buffered until started.
    /// </summary>
    PreStreamBuffering = 1,

    /// <summary>
    /// The timer is actively used during the current stream session.
    /// </summary>
    ActiveInUse = 2,

    /// <summary>
    /// The 30-minute pre-stream window elapsed without starting; triggers are ignored for the rest of the stream.
    /// </summary>
    DormantForStream = 3,

    /// <summary>
    /// Stream went offline while active; preserves session state for 30 minutes to allow seamless reconnects.
    /// </summary>
    OfflineGraceWindow = 4,
}

/// <summary>
/// Defines how monetary or unit amounts are converted into countdown timer seconds.
/// </summary>
public enum CountdownTimerCalculationMode
{
    /// <summary>
    /// Adds a fixed block of seconds for each whole unit of <c>UnitQuantity</c>.
    /// </summary>
    PerEach = 0,

    /// <summary>
    /// Divides the amount proportionally by <c>UnitQuantity</c> and applies the configured rounding mode.
    /// </summary>
    DivisionRounding = 1,
}

/// <summary>
/// Defines rounding behavior when <see cref="CountdownTimerCalculationMode.DivisionRounding"/> produces fractional seconds.
/// </summary>
public enum CountdownTimerRoundingMode
{
    /// <summary>
    /// Rounds down toward zero (floor).
    /// </summary>
    Floor = 0,

    /// <summary>
    /// Rounds up away from zero (ceiling).
    /// </summary>
    Ceiling = 1,

    /// <summary>
    /// Rounds to the nearest integer, rounding midpoints away from zero.
    /// </summary>
    HalfUp = 2,

    /// <summary>
    /// Rounds to the nearest even integer on midpoints (banker's rounding).
    /// </summary>
    HalfEven = 3,
}

/// <summary>
/// Defines whether multi-currency amounts are converted to a target currency before threshold and duration calculations.
/// </summary>
public enum CountdownTimerCurrencyMode
{
    /// <summary>
    /// Converts incoming foreign currency amounts using <see cref="ICurrencyExchangeRateService"/>.
    /// </summary>
    ConvertToTargetCurrency = 0,

    /// <summary>
    /// Uses raw numeric amounts directly without foreign exchange conversion.
    /// </summary>
    NoConversion = 1,
}
