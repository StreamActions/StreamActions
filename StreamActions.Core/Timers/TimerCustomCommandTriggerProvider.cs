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
using StreamActions.Core.Commands;
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;

namespace StreamActions.Core.Timers;

/// <summary>
/// <see cref="IAdditionalCommandTriggerProvider"/> exposing timer-bound <see cref="WorkspaceTimer.CommandTrigger"/>
/// triggers to <see cref="IWorkspaceCommandCollisionChecker"/>.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="TimerCustomCommandTriggerProvider"/> class.
/// </para>
/// </remarks>
/// <param name="timerRepository">Optional timer repository.</param>
[method: ActivatorUtilitiesConstructor]
public sealed class TimerCustomCommandTriggerProvider(
    ITimerRepository? timerRepository = null) : IAdditionalCommandTriggerProvider
{
    /// <summary>
    /// Optional timer persistence repository.
    /// </summary>
    private readonly ITimerRepository? _timerRepository = timerRepository;

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<AdditionalCommandTriggerEntry>> GetTriggersAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        if (this._timerRepository is null || workspaceId == Guid.Empty)
        {
            return [];
        }

        IReadOnlyList<WorkspaceTimer> timers = await this._timerRepository
            .GetTimersAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);

        List<AdditionalCommandTriggerEntry> entries = [];
        foreach (WorkspaceTimer timer in timers)
        {
            if (!string.IsNullOrWhiteSpace(timer.CommandTrigger))
            {
                entries.Add(new AdditionalCommandTriggerEntry(
                    EntityId: timer.Id,
                    Trigger: timer.CommandTrigger,
                    Source: "Timer",
                    OwnerName: timer.PoolName));
            }
        }

        return entries.AsReadOnly();
    }
}
