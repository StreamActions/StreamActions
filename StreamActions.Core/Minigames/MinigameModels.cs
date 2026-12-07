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

namespace StreamActions.Core.Minigames;

/// <summary>
/// Outcome of playing <c>!roll</c>.
/// </summary>
/// <param name="Succeeded"><see langword="true"/> if the roll executed; otherwise, <see langword="false"/>.</param>
/// <param name="FailureReason">Machine-readable failure code when <paramref name="Succeeded"/> is <see langword="false"/>.</param>
/// <param name="Die1">First die value.</param>
/// <param name="Die2">Second die value.</param>
/// <param name="Total">Sum of both dice.</param>
/// <param name="IsDoubles"><see langword="true"/> if both dice rolled the same face.</param>
/// <param name="CostPoints">Loyalty points deducted to play.</param>
/// <param name="PayoutPoints">Bonus points awarded for doubles.</param>
/// <param name="CooldownRemainingSeconds">Remaining cooldown seconds when rejected for cooldown.</param>
public sealed record MinigameRollResult(
    bool Succeeded,
    string? FailureReason = null,
    int Die1 = 0,
    int Die2 = 0,
    int Total = 0,
    bool IsDoubles = false,
    long CostPoints = 0,
    long PayoutPoints = 0,
    int CooldownRemainingSeconds = 0);

/// <summary>
/// Outcome of playing <c>!slot</c>.
/// </summary>
/// <param name="Succeeded"><see langword="true"/> if the spin executed; otherwise, <see langword="false"/>.</param>
/// <param name="FailureReason">Machine-readable failure code when <paramref name="Succeeded"/> is <see langword="false"/>.</param>
/// <param name="Reels">The three landed slot symbols.</param>
/// <param name="IsJackpot"><see langword="true"/> when all three reels matched.</param>
/// <param name="IsPair"><see langword="true"/> when exactly two reels matched.</param>
/// <param name="CostPoints">Loyalty points deducted to spin.</param>
/// <param name="PayoutPoints">Points awarded for a jackpot or pair.</param>
/// <param name="CooldownRemainingSeconds">Remaining cooldown seconds when rejected for cooldown.</param>
public sealed record MinigameSlotResult(
    bool Succeeded,
    string? FailureReason = null,
    IReadOnlyList<string>? Reels = null,
    bool IsJackpot = false,
    bool IsPair = false,
    long CostPoints = 0,
    long PayoutPoints = 0,
    int CooldownRemainingSeconds = 0);

/// <summary>
/// Outcome of playing <c>!roulette</c>.
/// </summary>
/// <param name="Succeeded"><see langword="true"/> if the roulette pull executed; otherwise, <see langword="false"/>.</param>
/// <param name="FailureReason">Machine-readable failure code when <paramref name="Succeeded"/> is <see langword="false"/>.</param>
/// <param name="Eliminated"><see langword="true"/> if the active chamber fired; <see langword="false"/> if the viewer survived.</param>
/// <param name="RewardPoints">Points awarded upon survival.</param>
/// <param name="CooldownRemainingSeconds">Remaining cooldown seconds when rejected for cooldown.</param>
public sealed record MinigameRouletteResult(
    bool Succeeded,
    string? FailureReason = null,
    bool Eliminated = false,
    long RewardPoints = 0,
    int CooldownRemainingSeconds = 0);

/// <summary>
/// Outcome of playing <c>!8ball</c>.
/// </summary>
/// <param name="Succeeded"><see langword="true"/> if the 8-ball answered; otherwise, <see langword="false"/>.</param>
/// <param name="FailureReason">Machine-readable failure code when <paramref name="Succeeded"/> is <see langword="false"/>.</param>
/// <param name="Question">The question asked by the viewer.</param>
/// <param name="Answer">The localized 8-ball response.</param>
/// <param name="CooldownRemainingSeconds">Remaining cooldown seconds when rejected for cooldown.</param>
public sealed record MinigameEightBallResult(
    bool Succeeded,
    string? FailureReason = null,
    string? Question = null,
    string? Answer = null,
    int CooldownRemainingSeconds = 0);

/// <summary>
/// Outcome of starting or joining a multiplayer <c>!adventure</c> lobby.
/// </summary>
/// <param name="Succeeded"><see langword="true"/> if the viewer joined or started the lobby; otherwise, <see langword="false"/>.</param>
/// <param name="FailureReason">Machine-readable failure code when <paramref name="Succeeded"/> is <see langword="false"/>.</param>
/// <param name="StartedNewLobby"><see langword="true"/> if this invocation opened a new lobby.</param>
/// <param name="WagerPoints">Loyalty points wagered by the viewer.</param>
/// <param name="ResolvesAtUtc">UTC timestamp when the active lobby join window closes and resolves.</param>
/// <param name="ParticipantCount">Current number of participants in the lobby.</param>
/// <param name="CooldownRemainingSeconds">Remaining workspace adventure cooldown seconds when rejected.</param>
public sealed record MinigameAdventureJoinResult(
    bool Succeeded,
    string? FailureReason = null,
    bool StartedNewLobby = false,
    long WagerPoints = 0,
    DateTimeOffset? ResolvesAtUtc = null,
    int ParticipantCount = 0,
    int CooldownRemainingSeconds = 0);

/// <summary>
/// Individual participant outcome produced when an <c>!adventure</c> lobby resolves.
/// </summary>
/// <param name="ViewerProfileId">Canonical viewer profile identifier.</param>
/// <param name="PlatformId">Normalized platform identifier.</param>
/// <param name="PlatformUserId">Normalized platform user identifier.</param>
/// <param name="DisplayName">Participant display name.</param>
/// <param name="WagerPoints">Points wagered on the adventure.</param>
/// <param name="Survived">Whether the participant succeeded and received a payout.</param>
/// <param name="PayoutPoints">Points credited to the participant.</param>
public sealed record MinigameAdventureParticipantOutcome(
    Guid ViewerProfileId,
    string PlatformId,
    string PlatformUserId,
    string DisplayName,
    long WagerPoints,
    bool Survived,
    long PayoutPoints);

/// <summary>
/// Summary of resolving a multiplayer <c>!adventure</c> lobby.
/// </summary>
/// <param name="WorkspaceId">The owning workspace identifier.</param>
/// <param name="ResolvedAtUtc">UTC timestamp when the adventure resolved.</param>
/// <param name="PartySucceeded">Whether the adventure party succeeded.</param>
/// <param name="StoryText">The formatted localized story text announced to chat.</param>
/// <param name="TotalWageredPoints">Total points wagered across all participants.</param>
/// <param name="TotalPaidOutPoints">Total points paid out to winning participants.</param>
/// <param name="Outcomes">Per-participant outcomes.</param>
public sealed record MinigameAdventureResolutionResult(
    Guid WorkspaceId,
    DateTimeOffset ResolvedAtUtc,
    bool PartySucceeded,
    string StoryText,
    long TotalWageredPoints,
    long TotalPaidOutPoints,
    IReadOnlyList<MinigameAdventureParticipantOutcome> Outcomes);

