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
using StreamActions.Core.Entities.Features;

namespace StreamActions.Core.Polls;

/// <summary>
/// <see cref="IAdditionalCommandTriggerProvider"/> exposing non-closed polls' <see cref="WorkspacePoll.CustomVotingCommand"/>
/// triggers to <see cref="IWorkspaceCommandCollisionChecker"/>.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="PollCustomCommandTriggerProvider"/> class.
/// </para>
/// </remarks>
/// <param name="pollStore">Optional poll persistence store.</param>
[method: ActivatorUtilitiesConstructor]
public sealed class PollCustomCommandTriggerProvider(
    IPollStore? pollStore = null) : IAdditionalCommandTriggerProvider
{
    /// <summary>
    /// Optional poll persistence store.
    /// </summary>
    private readonly IPollStore? _pollStore = pollStore;

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<AdditionalCommandTriggerEntry>> GetTriggersAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        if (this._pollStore is null || workspaceId == Guid.Empty)
        {
            return [];
        }

        IReadOnlyList<WorkspacePoll> activeAndDraftPolls = await this._pollStore
            .ListByWorkspaceAsync(workspaceId, includeClosed: false, includeDetails: false, cancellationToken)
            .ConfigureAwait(false);

        List<AdditionalCommandTriggerEntry> entries = [];
        foreach (WorkspacePoll poll in activeAndDraftPolls)
        {
            if (!string.IsNullOrWhiteSpace(poll.CustomVotingCommand))
            {
                entries.Add(new AdditionalCommandTriggerEntry(
                    EntityId: poll.Id,
                    Trigger: poll.CustomVotingCommand,
                    Source: "Poll",
                    OwnerName: poll.Title));
            }
        }

        return entries.AsReadOnly();
    }
}
