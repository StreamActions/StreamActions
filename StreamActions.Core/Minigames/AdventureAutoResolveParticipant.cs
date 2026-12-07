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

using Microsoft.Extensions.DependencyInjection;
using StreamActions.Core.Engagement;

namespace StreamActions.Core.Minigames;

/// <summary>
/// <see cref="IEngagementAutoCloseParticipant"/> resolving due multiplayer <c>!adventure</c> lobbies
/// via <see cref="IMinigameService.ResolveDueAdventuresAsync"/>.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="AdventureAutoResolveParticipant"/> class.
/// </para>
/// </remarks>
/// <param name="minigameService">Optional minigame service.</param>
[method: ActivatorUtilitiesConstructor]
public sealed class AdventureAutoResolveParticipant(
    IMinigameService? minigameService = null) : IEngagementAutoCloseParticipant
{
    /// <summary>
    /// Optional minigame service.
    /// </summary>
    private readonly IMinigameService? _minigameService = minigameService;

    /// <inheritdoc/>
    public async ValueTask<int> ProcessTimersAsync(
        DateTimeOffset utcNow,
        CancellationToken cancellationToken = default)
    {
        if (this._minigameService is null)
        {
            return 0;
        }

        IReadOnlyList<MinigameAdventureResolutionResult> resolved = await this._minigameService
            .ResolveDueAdventuresAsync(utcNow, cancellationToken)
            .ConfigureAwait(false);

        return resolved.Count;
    }
}

