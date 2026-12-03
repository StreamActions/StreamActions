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
/// High-level service managing custom counters across global and per-game scopes,
/// cross-game totals, and command-bound counter usage behaviors.
/// </summary>
public interface ICounterService
{
    /// <summary>
    /// Retrieves a counter by name and scope within a workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="counterName">The counter name.</param>
    /// <param name="scopeMode">The counter scope mode.</param>
    /// <param name="gameCategory">Optional game or category name for <see cref="CounterScopeMode.PerGame"/> counters.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="WorkspaceCounterInfo"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspaceCounterInfo?> GetAsync(
        Guid workspaceId,
        string counterName,
        CounterScopeMode scopeMode = CounterScopeMode.Global,
        string? gameCategory = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves all counters configured within a workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of <see cref="WorkspaceCounterInfo"/> snapshots.</returns>
    ValueTask<IReadOnlyList<WorkspaceCounterInfo>> GetAllAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Computes the aggregate total for <paramref name="counterName"/> by summing all <see cref="CounterScopeMode.PerGame"/> rows,
    /// or returning the <see cref="CounterScopeMode.Global"/> row value if only a global entry exists.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="counterName">The counter name.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The aggregated counter total, or <c>0</c> if no matching counters exist.</returns>
    ValueTask<long> GetTotalAsync(
        Guid workspaceId,
        string counterName,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Increments a counter by <paramref name="delta"/>, resolving the active game category when <paramref name="scopeMode"/> is <see cref="CounterScopeMode.PerGame"/> and <paramref name="gameCategory"/> is omitted.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="counterName">The counter name.</param>
    /// <param name="delta">The non-negative increment delta.</param>
    /// <param name="scopeMode">The counter scope mode.</param>
    /// <param name="gameCategory">Optional explicit game or category name.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated <see cref="WorkspaceCounterInfo"/>.</returns>
    ValueTask<WorkspaceCounterInfo> IncrementAsync(
        Guid workspaceId,
        string counterName,
        long delta = 1,
        CounterScopeMode scopeMode = CounterScopeMode.Global,
        string? gameCategory = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Decrements a counter by <paramref name="delta"/>, resolving the active game category when <paramref name="scopeMode"/> is <see cref="CounterScopeMode.PerGame"/> and <paramref name="gameCategory"/> is omitted.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="counterName">The counter name.</param>
    /// <param name="delta">The non-negative decrement delta.</param>
    /// <param name="scopeMode">The counter scope mode.</param>
    /// <param name="gameCategory">Optional explicit game or category name.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated <see cref="WorkspaceCounterInfo"/>.</returns>
    ValueTask<WorkspaceCounterInfo> DecrementAsync(
        Guid workspaceId,
        string counterName,
        long delta = 1,
        CounterScopeMode scopeMode = CounterScopeMode.Global,
        string? gameCategory = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Sets a counter to an explicit <paramref name="value"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="counterName">The counter name.</param>
    /// <param name="value">The target counter value.</param>
    /// <param name="scopeMode">The counter scope mode.</param>
    /// <param name="gameCategory">Optional explicit game or category name.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated <see cref="WorkspaceCounterInfo"/>.</returns>
    ValueTask<WorkspaceCounterInfo> SetAsync(
        Guid workspaceId,
        string counterName,
        long value,
        CounterScopeMode scopeMode = CounterScopeMode.Global,
        string? gameCategory = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Resets a counter to <c>0</c>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="counterName">The counter name.</param>
    /// <param name="scopeMode">The counter scope mode.</param>
    /// <param name="gameCategory">Optional explicit game or category name.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated <see cref="WorkspaceCounterInfo"/>.</returns>
    ValueTask<WorkspaceCounterInfo> ResetAsync(
        Guid workspaceId,
        string counterName,
        CounterScopeMode scopeMode = CounterScopeMode.Global,
        string? gameCategory = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a counter entry.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="counterName">The counter name.</param>
    /// <param name="scopeMode">The counter scope mode.</param>
    /// <param name="gameCategory">Optional explicit game or category name.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the counter existed and was deleted; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> DeleteAsync(
        Guid workspaceId,
        string counterName,
        CounterScopeMode scopeMode = CounterScopeMode.Global,
        string? gameCategory = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Executes a command-bound counter operation according to <see cref="CounterCommandExecutionRequest.UsageBehavior"/>.
    /// </summary>
    /// <param name="request">The counter command execution request.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="CounterCommandExecutionResult"/> summarizing the mutation and formatted output.</returns>
    ValueTask<CounterCommandExecutionResult> ExecuteCommandBehaviorAsync(
        CounterCommandExecutionRequest request,
        CancellationToken cancellationToken = default);
}
