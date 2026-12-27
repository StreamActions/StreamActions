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
/// Streams table rows from live relational datastores or SQLite files for bot migration without introducing database driver dependencies into <c>StreamActions.Core</c>.
/// </summary>
public interface ILiveDatabaseDatastoreReader
{
    /// <summary>
    /// Streams rows from validated PhantomBot tables in a live SQLite, MySQL/MariaDB, or PostgreSQL database.
    /// </summary>
    /// <param name="kind">The database engine kind.</param>
    /// <param name="connectionString">The connection string or SQLite file path.</param>
    /// <param name="tableFilter">Optional explicit allowlist of table names to query.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>An asynchronous stream of <see cref="ImportedTableRow"/> values.</returns>
    IAsyncEnumerable<ImportedTableRow> ReadTablesAsync(
        LiveDatabaseKind kind,
        string connectionString,
        IReadOnlyList<string>? tableFilter = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Streams rows from validated PhantomBot tables in a SQLite database uploaded as a <see cref="Stream"/>.
    /// </summary>
    /// <param name="sqliteStream">A readable stream containing the SQLite database file bytes.</param>
    /// <param name="tableFilter">Optional explicit allowlist of table names to query.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>An asynchronous stream of <see cref="ImportedTableRow"/> values.</returns>
    IAsyncEnumerable<ImportedTableRow> ReadSqliteStreamAsync(
        Stream sqliteStream,
        IReadOnlyList<string>? tableFilter = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Streams rows from validated PhantomBot tables in a SQLite database file on disk.
    /// </summary>
    /// <param name="filePath">The path to the SQLite database file.</param>
    /// <param name="tableFilter">Optional explicit allowlist of table names to query.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>An asynchronous stream of <see cref="ImportedTableRow"/> values.</returns>
    IAsyncEnumerable<ImportedTableRow> ReadSqliteFileAsync(
        string filePath,
        IReadOnlyList<string>? tableFilter = null,
        CancellationToken cancellationToken = default);
}
