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

namespace StreamActions.Core.Counters;

/// <summary>
/// Represents a request to evaluate or mutate a command-bound counter according to its <see cref="CounterUsageBehavior"/>.
/// </summary>
/// <param name="WorkspaceId">The workspace identifier.</param>
/// <param name="CounterName">The counter name.</param>
/// <param name="ScopeMode">The counter scope mode (<see cref="CounterScopeMode.Global"/> or <see cref="CounterScopeMode.PerGame"/>).</param>
/// <param name="UsageBehavior">The configured command usage behavior.</param>
/// <param name="Arguments">Optional parsed command arguments.</param>
/// <param name="CanMutate">Whether the invoking actor is authorized to mutate the counter in <see cref="CounterUsageBehavior.Parameterized"/> mode.</param>
/// <param name="SuppressPrefix">Whether localized status prefixes (<c>[Increased]</c>, <c>[Decreased]</c>, <c>[Set]</c>) are suppressed.</param>
/// <param name="PlatformId">Optional platform identifier used when resolving active game/category from <see cref="IStreamStatusProvider"/>.</param>
/// <param name="GameCategory">Optional explicit game or category name for <see cref="CounterScopeMode.PerGame"/> counters.</param>
public sealed record CounterCommandExecutionRequest(
    Guid WorkspaceId,
    string CounterName,
    CounterScopeMode ScopeMode = CounterScopeMode.Global,
    CounterUsageBehavior UsageBehavior = CounterUsageBehavior.ReadOnly,
    IReadOnlyList<string>? Arguments = null,
    bool CanMutate = false,
    bool SuppressPrefix = false,
    string? PlatformId = null,
    string? GameCategory = null);

/// <summary>
/// Represents the outcome of evaluating or mutating a command-bound counter via <see cref="ICounterService"/>.
/// </summary>
/// <param name="CounterName">The normalized counter name.</param>
/// <param name="ScopeMode">The resolved counter scope mode.</param>
/// <param name="GameCategory">The resolved game or category name, or empty for global counters.</param>
/// <param name="PreviousValue">The counter value prior to the operation, or <see langword="null"/> if unavailable.</param>
/// <param name="CurrentValue">The counter value after the operation.</param>
/// <param name="Kind">The <see cref="CounterMutationKind"/> performed.</param>
/// <param name="FormattedOutput">The formatted counter output including any localized mutation prefix.</param>
public sealed record CounterCommandExecutionResult(
    string CounterName,
    CounterScopeMode ScopeMode,
    string GameCategory,
    long? PreviousValue,
    long CurrentValue,
    CounterMutationKind Kind,
    string FormattedOutput);
