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

using StreamActions.Abstractions.Overlays;

namespace StreamActions.Abstractions.Events;

/// <summary>
/// Event published on <see cref="IEventBus"/> when an overlay physics cup receives new tokens, is reconfigured, or is cleared.
/// </summary>
/// <param name="WorkspaceId">The owning workspace identifier.</param>
/// <param name="CupId">The cup identifier.</param>
/// <param name="CupSlug">The normalized cup slug.</param>
/// <param name="OverlayId">Optional associated overlay identifier.</param>
/// <param name="ComponentId">Optional associated overlay component identifier.</param>
/// <param name="Snapshot">The updated cup state snapshot.</param>
/// <param name="AddedTokens">The newly dropped tokens to spawn with physics impulses, if any.</param>
/// <param name="IsCleared">Whether the cup was cleared.</param>
/// <param name="IsTest">Whether the update represents an isolated test drop.</param>
/// <param name="OccurredAtUtc">The UTC timestamp when the update occurred.</param>
public sealed record OverlayCupUpdatedEvent(
    Guid WorkspaceId,
    Guid CupId,
    string CupSlug,
    Guid? OverlayId,
    Guid? ComponentId,
    CupStateSnapshot Snapshot,
    IReadOnlyList<CupTokenState> AddedTokens,
    bool IsCleared,
    bool IsTest,
    DateTimeOffset OccurredAtUtc);
