/*
 * This file is part of StreamActions.
 * Copyright © 2019-2027 StreamActions Team (streamactions.github.io)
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
/// Parses a legacy chatbot export or datastore into a workspace-agnostic <see cref="BotMigrationPlan"/> for preview and commit.
/// </summary>
public interface IBotMigrationImporter
{
    /// <summary>
    /// Gets the <see cref="LegacyBotSource"/> handled by this importer.
    /// </summary>
    LegacyBotSource Source { get; }

    /// <summary>
    /// Parses <paramref name="request"/> without modifying persistent storage and returns the resulting <see cref="BotMigrationPlan"/>.
    /// </summary>
    /// <param name="request">The migration request containing input streams, file paths, or connection details.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="BotMigrationPlan"/> describing all importable items and diagnostics.</returns>
    ValueTask<BotMigrationPlan> PreviewAsync(
        BotMigrationRequest request,
        CancellationToken cancellationToken = default);
}
