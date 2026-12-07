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

using StreamActions.Core.Entities.Features;

namespace StreamActions.Core.Betting;

/// <summary>
/// Defines the lifecycle state of a <see cref="WorkspaceBettingPool"/>.
/// </summary>
public enum BettingPoolStatus
{
    /// <summary>
    /// The betting pool is open and accepting viewer wagers.
    /// </summary>
    Open = 0,

    /// <summary>
    /// The betting pool is locked; no additional wagers may be placed while awaiting resolution.
    /// </summary>
    Locked = 1,

    /// <summary>
    /// The betting pool has been resolved with a winning option and winners have been credited.
    /// </summary>
    Resolved = 2,

    /// <summary>
    /// The betting pool was canceled and all wagers have been refunded.
    /// </summary>
    Canceled = 3,
}

/// <summary>
/// Defines how winning payouts are calculated for a <see cref="WorkspaceBettingPool"/>.
/// </summary>
public enum BettingPayoutMode
{
    /// <summary>
    /// Total wagered points across all options are distributed proportionally among winning wagers.
    /// </summary>
    Parimutuel = 0,

    /// <summary>
    /// Each winning wager pays out <c>AmountPoints * FixedOddsMultiplier</c> configured on the winning option.
    /// </summary>
    FixedOdds = 1,
}

/// <summary>
/// Defines an option entry when creating a new betting pool.
/// </summary>
/// <param name="Label">The option display label.</param>
/// <param name="FixedOddsMultiplier">The payout multiplier used when <see cref="BettingPayoutMode.FixedOdds"/> is active (defaults to <c>2.0m</c>).</param>
public sealed record BettingOptionDraft(
    string Label,
    decimal FixedOddsMultiplier = 2.0m);

/// <summary>
/// Input parameters for opening a new multi-option betting pool.
/// </summary>
/// <param name="WorkspaceId">The owning workspace identifier.</param>
/// <param name="Title">The betting pool title or question.</param>
/// <param name="Options">Two or more ordered betting options.</param>
/// <param name="Slug">Optional requested slug; derived from <paramref name="Title"/> when blank.</param>
/// <param name="PayoutMode">The payout calculation mode.</param>
/// <param name="MinBetPoints">Minimum wager amount in loyalty points.</param>
/// <param name="MaxBetPoints">Maximum wager amount in loyalty points (<c>0</c> for unlimited).</param>
/// <param name="LockDurationSeconds">Optional auto-lock timer duration in seconds.</param>
public sealed record BettingPoolCreateRequest(
    Guid WorkspaceId,
    string Title,
    IReadOnlyList<BettingOptionDraft> Options,
    string Slug = "",
    BettingPayoutMode PayoutMode = BettingPayoutMode.Parimutuel,
    long MinBetPoints = 10,
    long MaxBetPoints = 0,
    int? LockDurationSeconds = null);

/// <summary>
/// Input parameters for placing a viewer wager on a betting pool.
/// </summary>
/// <param name="WorkspaceId">The owning workspace identifier.</param>
/// <param name="OptionInput">The 1-based option number or exact case-insensitive option label.</param>
/// <param name="AmountInput">The bet amount expression (integer, <c>all</c>, <c>half</c>, or <c>&lt;N&gt;%</c> such as <c>25%</c>).</param>
/// <param name="PlatformId">The originating platform identifier.</param>
/// <param name="PlatformUserId">The originating platform-specific user identifier.</param>
/// <param name="DisplayName">The viewer's display name.</param>
/// <param name="PoolId">Optional explicit betting pool identifier; defaults to the active pool when <see langword="null"/>.</param>
/// <param name="ViewerProfileId">Optional pre-resolved canonical viewer profile identifier.</param>
public sealed record BettingPlaceBetRequest(
    Guid WorkspaceId,
    string OptionInput,
    string AmountInput,
    string PlatformId,
    string PlatformUserId,
    string DisplayName,
    Guid? PoolId = null,
    Guid? ViewerProfileId = null);

/// <summary>
/// Result of attempting to place a wager on a betting pool.
/// </summary>
/// <param name="Succeeded"><see langword="true"/> if the wager was accepted and deducted; otherwise, <see langword="false"/>.</param>
/// <param name="FailureReason">Machine-readable failure code when <paramref name="Succeeded"/> is <see langword="false"/>.</param>
/// <param name="Pool">The updated pool snapshot, if available.</param>
/// <param name="Option">The matched betting option, if available.</param>
/// <param name="Wager">The persisted wager record, if succeeded.</param>
/// <param name="AmountPoints">The resolved points wagered.</param>
public sealed record BettingPlaceBetResult(
    bool Succeeded,
    string? FailureReason = null,
    WorkspaceBettingPool? Pool = null,
    WorkspaceBettingOption? Option = null,
    WorkspaceBettingWager? Wager = null,
    long AmountPoints = 0);

/// <summary>
/// Result of resolving a betting pool and crediting winning wagers.
/// </summary>
/// <param name="Succeeded"><see langword="true"/> if the pool was resolved; otherwise, <see langword="false"/>.</param>
/// <param name="FailureReason">Machine-readable failure code when <paramref name="Succeeded"/> is <see langword="false"/>.</param>
/// <param name="Pool">The resolved pool snapshot, if available.</param>
/// <param name="WinningOption">The winning option, if available.</param>
/// <param name="TotalPoolPoints">Total points wagered across all options.</param>
/// <param name="TotalPaidOutPoints">Total points credited to winning wagers.</param>
/// <param name="WinnerCount">Number of winning wagers credited.</param>
public sealed record BettingResolveResult(
    bool Succeeded,
    string? FailureReason = null,
    WorkspaceBettingPool? Pool = null,
    WorkspaceBettingOption? WinningOption = null,
    long TotalPoolPoints = 0,
    long TotalPaidOutPoints = 0,
    int WinnerCount = 0);

/// <summary>
/// Result of canceling a betting pool and refunding all unrefunded wagers.
/// </summary>
/// <param name="Pool">The canceled betting pool snapshot.</param>
/// <param name="RefundedCount">Number of wagers refunded.</param>
/// <param name="TotalPointsRefunded">Total points returned to bettors.</param>
public sealed record BettingCancelResult(
    WorkspaceBettingPool Pool,
    int RefundedCount,
    long TotalPointsRefunded);

/// <summary>
/// Computed wager totals and win-to-bet payout ratio for a single <see cref="WorkspaceBettingOption"/>.
/// </summary>
/// <param name="OptionId">The option identifier.</param>
/// <param name="OptionNumber">The 1-based option number.</param>
/// <param name="Label">The option label.</param>
/// <param name="FixedOddsMultiplier">Configured fixed-odds payout multiplier.</param>
/// <param name="TotalBetPoints">Total points wagered on this option.</param>
/// <param name="WagerCount">Number of wagers placed on this option.</param>
/// <param name="WinToBetRatio">Effective win-to-bet payout multiplier (<c>0</c> for parimutuel options with no wagers).</param>
/// <param name="PoolSharePercent">Percentage share of the total betting pool wagered on this option.</param>
public sealed record BettingOptionSummary(
    Guid OptionId,
    int OptionNumber,
    string Label,
    decimal FixedOddsMultiplier,
    long TotalBetPoints,
    int WagerCount,
    decimal WinToBetRatio,
    double PoolSharePercent);

/// <summary>
/// Aggregated summary snapshot for a <see cref="WorkspaceBettingPool"/> including per-option payout ratios.
/// </summary>
/// <param name="PoolId">The betting pool identifier.</param>
/// <param name="WorkspaceId">The owning workspace identifier.</param>
/// <param name="Title">The betting pool title.</param>
/// <param name="Slug">The normalized unique slug.</param>
/// <param name="Status">The current pool status.</param>
/// <param name="PayoutMode">The payout calculation mode.</param>
/// <param name="MinBetPoints">Minimum allowed wager points.</param>
/// <param name="MaxBetPoints">Maximum allowed wager points (<c>0</c> = unlimited).</param>
/// <param name="LockDurationSeconds">Optional configured auto-lock duration in seconds.</param>
/// <param name="LocksAtUtc">Optional UTC timestamp when the pool automatically locks.</param>
/// <param name="WinningOptionId">Winning option identifier when resolved.</param>
/// <param name="TotalPoolPoints">Total points wagered across all options.</param>
/// <param name="TotalWagers">Total number of wagers placed.</param>
/// <param name="Options">Ordered per-option statistics and payout ratios.</param>
/// <param name="CreatedAtUtc">UTC timestamp when created.</param>
/// <param name="UpdatedAtUtc">UTC timestamp when last updated.</param>
/// <param name="LockedAtUtc">UTC timestamp when locked, if locked.</param>
/// <param name="ResolvedAtUtc">UTC timestamp when resolved or canceled, if applicable.</param>
public sealed record BettingPoolSummary(
    Guid PoolId,
    Guid WorkspaceId,
    string Title,
    string Slug,
    BettingPoolStatus Status,
    BettingPayoutMode PayoutMode,
    long MinBetPoints,
    long MaxBetPoints,
    int? LockDurationSeconds,
    DateTimeOffset? LocksAtUtc,
    Guid? WinningOptionId,
    long TotalPoolPoints,
    int TotalWagers,
    IReadOnlyList<BettingOptionSummary> Options,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    DateTimeOffset? LockedAtUtc,
    DateTimeOffset? ResolvedAtUtc);

/// <summary>
/// Event published on <see cref="IEventBus"/> whenever a betting pool or its wagers change.
/// </summary>
/// <param name="WorkspaceId">The owning workspace identifier.</param>
/// <param name="PoolId">The affected betting pool identifier.</param>
/// <param name="EventType">The change classification (for example, <c>Opened</c>, <c>BetPlaced</c>, <c>Locked</c>, <c>Resolved</c>, <c>Canceled</c>).</param>
/// <param name="Status">The pool status after the change.</param>
/// <param name="PayoutMode">The pool payout mode.</param>
/// <param name="Title">The pool title.</param>
/// <param name="Slug">The normalized pool slug.</param>
/// <param name="TotalPoolPoints">Total points wagered across all options.</param>
/// <param name="TotalWagers">Total number of wagers placed.</param>
/// <param name="WinningOptionId">Winning option identifier when resolved.</param>
/// <param name="Options">Per-option payout ratios and wager summaries.</param>
/// <param name="OccurredAtUtc">UTC timestamp when the change occurred.</param>
public sealed record BettingPoolUpdatedEvent(
    Guid WorkspaceId,
    Guid PoolId,
    string EventType,
    BettingPoolStatus Status,
    BettingPayoutMode PayoutMode,
    string Title,
    string Slug,
    long TotalPoolPoints,
    int TotalWagers,
    Guid? WinningOptionId,
    IReadOnlyList<BettingOptionSummary> Options,
    DateTimeOffset OccurredAtUtc);

