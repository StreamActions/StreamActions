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
/// Application service executing chat minigames (<c>!roll</c>, <c>!slot</c>, <c>!roulette</c>, <c>!8ball</c>, and multiplayer <c>!adventure</c>).
/// </summary>
public interface IMinigameService
{
    /// <summary>
    /// Rolls two dice for a viewer, awarding a doubles bonus when both dice match.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The originating platform identifier.</param>
    /// <param name="platformUserId">The originating platform user identifier.</param>
    /// <param name="displayName">The viewer display name.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="MinigameRollResult"/> describing the roll outcome.</returns>
    ValueTask<MinigameRollResult> PlayRollAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        string displayName,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Spins a 3-reel slot machine for a viewer with jackpot and pair payouts.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The originating platform identifier.</param>
    /// <param name="platformUserId">The originating platform user identifier.</param>
    /// <param name="displayName">The viewer display name.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="MinigameSlotResult"/> describing the spin outcome.</returns>
    ValueTask<MinigameSlotResult> PlaySlotAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        string displayName,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Plays a round of roulette with a <c>1</c> in <c>RouletteChambers</c> elimination chance.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The originating platform identifier.</param>
    /// <param name="platformUserId">The originating platform user identifier.</param>
    /// <param name="displayName">The viewer display name.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="MinigameRouletteResult"/> describing survival or elimination.</returns>
    ValueTask<MinigameRouletteResult> PlayRouletteAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        string displayName,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Answers a viewer's question using localized Magic 8-Ball responses.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The originating platform identifier.</param>
    /// <param name="platformUserId">The originating platform user identifier.</param>
    /// <param name="displayName">The viewer display name.</param>
    /// <param name="question">The viewer's question.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="MinigameEightBallResult"/> containing the chosen localized response.</returns>
    ValueTask<MinigameEightBallResult> PlayEightBallAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        string displayName,
        string question,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Starts or joins an active multiplayer <c>!adventure</c> lobby in <paramref name="workspaceId"/>, deducting <paramref name="wagerPoints"/> atomically.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The originating platform identifier.</param>
    /// <param name="platformUserId">The originating platform user identifier.</param>
    /// <param name="displayName">The viewer display name.</param>
    /// <param name="wagerPoints">The wager amount in loyalty points.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="MinigameAdventureJoinResult"/> describing lobby entry.</returns>
    ValueTask<MinigameAdventureJoinResult> JoinOrStartAdventureAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        string displayName,
        long wagerPoints,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Resolves all open multiplayer <c>!adventure</c> lobbies whose join window has elapsed at or before <paramref name="utcNow"/>.
    /// </summary>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of <see cref="MinigameAdventureResolutionResult"/> outcomes.</returns>
    ValueTask<IReadOnlyList<MinigameAdventureResolutionResult>> ResolveDueAdventuresAsync(
        DateTimeOffset utcNow,
        CancellationToken cancellationToken = default);
}

