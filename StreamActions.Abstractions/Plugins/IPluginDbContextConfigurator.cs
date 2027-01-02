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

namespace StreamActions.Abstractions.Plugins;

/// <summary>
/// Configures and migrates plugin-specific database schemas against the active host database provider.
/// </summary>
public interface IPluginDbContextConfigurator
{
    /// <summary>
    /// Gets the unique plugin identifier owning this database configurator.
    /// </summary>
    string PluginId { get; }

    /// <summary>
    /// Configures provider-specific database options and applies pending schema migrations for this plugin.
    /// </summary>
    /// <param name="databaseProvider">The configured host database provider name (for example, <c>sqlite</c> or <c>postgres</c>).</param>
    /// <param name="connectionString">The database connection string.</param>
    /// <param name="services">The application service provider.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous migration operation.</returns>
    ValueTask ConfigureAndMigrateAsync(
        string databaseProvider,
        string connectionString,
        IServiceProvider services,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the pending migration identifiers for this plugin against the active database.
    /// </summary>
    /// <param name="provider">The configured host database provider name (for example, <c>sqlite</c> or <c>postgres</c>).</param>
    /// <param name="connectionString">The database connection string.</param>
    /// <param name="serviceProvider">The application service provider.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A task returning the pending migration identifiers in application order.</returns>
    Task<IReadOnlyList<string>> GetPendingMigrationsAsync(
        string provider,
        string connectionString,
        IServiceProvider serviceProvider,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<string>>([]);
}

