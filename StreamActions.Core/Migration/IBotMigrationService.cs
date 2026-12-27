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

namespace StreamActions.Core.Migration;

/// <summary>
/// Coordinates bot-migration preview parsing and transactional-safe workspace commits across registered <see cref="IBotMigrationImporter"/> implementations.
/// </summary>
public interface IBotMigrationService
{
    /// <summary>
    /// Dispatches <paramref name="request"/> to the matching <see cref="IBotMigrationImporter"/> and returns a preview <see cref="BotMigrationPlan"/>.
    /// </summary>
    /// <param name="request">The migration request to inspect.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The generated <see cref="BotMigrationPlan"/>.</returns>
    ValueTask<BotMigrationPlan> PreviewAsync(
        BotMigrationRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Commits approved items from <paramref name="plan"/> into <paramref name="workspaceId"/> according to <paramref name="options"/>.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="plan">The previously previewed migration plan.</param>
    /// <param name="options">Conflict resolution, category toggles, per-item exclusions, and secret host overrides.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="BotMigrationCommitResult"/> summarizing imported counts, skipped counts, and diagnostics.</returns>
    ValueTask<BotMigrationCommitResult> CommitAsync(
        Guid workspaceId,
        BotMigrationPlan plan,
        BotMigrationCommitOptions options,
        CancellationToken cancellationToken = default);
}
