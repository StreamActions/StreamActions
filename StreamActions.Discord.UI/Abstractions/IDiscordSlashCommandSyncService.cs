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

using StreamActions.Discord.Interactions;

namespace StreamActions.Discord.UI.Abstractions;

/// <summary>
/// Synchronizes standalone typed Discord slash commands and workspace custom commands exposed to Discord.
/// </summary>
public interface IDiscordSlashCommandSyncService
{
    /// <summary>
    /// Builds and bulk-overwrites all guild application commands for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The registered <see cref="DiscordApplicationCommand"/> list returned by Discord.</returns>
    ValueTask<IReadOnlyList<DiscordApplicationCommand>> SyncGuildCommandsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves standalone slash command definitions configured for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The list of configured <see cref="DiscordSlashCommandDefinition"/> items.</returns>
    ValueTask<IReadOnlyList<DiscordSlashCommandDefinition>> GetStandaloneCommandsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves standalone slash command definitions for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="commands">The command definitions to persist.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    ValueTask SaveStandaloneCommandsAsync(
        Guid workspaceId,
        IReadOnlyList<DiscordSlashCommandDefinition> commands,
        CancellationToken cancellationToken = default);
}
