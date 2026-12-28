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

namespace StreamActions.Abstractions.Events;

/// <summary>
/// Event published on <see cref="IEventBus"/> when a workspace goal bar updates from a clean monetary or membership event.
/// </summary>
/// <param name="WorkspaceId">The owning workspace identifier.</param>
/// <param name="GoalType">The normalized goal category (for example, <c>tips</c>, <c>charity</c>, or <c>memberships</c>).</param>
/// <param name="CurrentValue">The current progress value for the goal bar.</param>
/// <param name="TargetValue">Optional target value for the goal bar when supplied by the event source.</param>
/// <param name="Currency">Optional ISO-4217 currency code associated with monetary goals.</param>
/// <param name="SourceProvider">Optional provider identifier that emitted the goal update.</param>
/// <param name="IsTest">Whether the update originated from a synthetic test event.</param>
/// <param name="UpdatedAtUtc">The UTC timestamp when the goal update occurred.</param>
public sealed record OverlayGoalBarUpdatedEvent(
    Guid WorkspaceId,
    string GoalType,
    decimal CurrentValue,
    decimal? TargetValue,
    string? Currency,
    string? SourceProvider,
    bool IsTest,
    DateTimeOffset UpdatedAtUtc);
