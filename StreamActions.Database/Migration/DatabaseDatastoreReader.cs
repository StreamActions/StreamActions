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

using Microsoft.Data.Sqlite;
using MySqlConnector;
using Npgsql;
using StreamActions.Core.Migration;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;

namespace StreamActions.Database.Migration;

/// <summary>
/// Streams validated PhantomBot table rows from SQLite database files/streams, live MySQL/MariaDB servers,
/// and live PostgreSQL servers while strictly validating every table identifier and never leaking connection strings in errors.
/// </summary>
public sealed partial class DatabaseDatastoreReader : ILiveDatabaseDatastoreReader
{
    /// <summary>
    /// Strict allowlist pattern permitting only valid PhantomBot table identifiers.
    /// </summary>
    /// <returns>The compiled validation regex.</returns>
    [GeneratedRegex("^phantombot2?_[A-Za-z0-9_]+$", RegexOptions.CultureInvariant)]
    private static partial Regex ValidPhantomBotTableRegex();

    /// <inheritdoc/>
    public IAsyncEnumerable<ImportedTableRow> ReadTablesAsync(
        LiveDatabaseKind kind,
        string connectionString,
        IReadOnlyList<string>? tableFilter = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        List<string>? validatedFilter = ValidateTableFilter(tableFilter);

        return kind switch
        {
            LiveDatabaseKind.Sqlite => ReadSqliteFileInternalAsync(connectionString, validatedFilter, cancellationToken),
            LiveDatabaseKind.MySql => ReadMySqlInternalAsync(connectionString, validatedFilter, cancellationToken),
            LiveDatabaseKind.PostgreSql => ReadPostgreSqlInternalAsync(connectionString, validatedFilter, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unsupported live database kind."),
        };
    }

    /// <inheritdoc/>
    public async IAsyncEnumerable<ImportedTableRow> ReadSqliteStreamAsync(
        Stream sqliteStream,
        IReadOnlyList<string>? tableFilter = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sqliteStream);
        List<string>? validatedFilter = ValidateTableFilter(tableFilter);

        string tempPath = Path.Combine(Path.GetTempPath(), $"streamactions_import_{Guid.NewGuid():N}.db");
        try
        {
            FileStream fs = new(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 81920, useAsync: true);
            await using (fs.ConfigureAwait(false))
            {
                await sqliteStream.CopyToAsync(fs, cancellationToken).ConfigureAwait(false);
            }

            await foreach (ImportedTableRow row in ReadSqliteFileInternalAsync(tempPath, validatedFilter, cancellationToken).ConfigureAwait(false))
            {
                yield return row;
            }
        }
        finally
        {
            TryDeleteTempFile(tempPath);
        }
    }

    /// <inheritdoc/>
    public IAsyncEnumerable<ImportedTableRow> ReadSqliteFileAsync(
        string filePath,
        IReadOnlyList<string>? tableFilter = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        List<string>? validatedFilter = ValidateTableFilter(tableFilter);
        return ReadSqliteFileInternalAsync(filePath, validatedFilter, cancellationToken);
    }

    /// <summary>
    /// Validates a table identifier against <c>^phantombot2?_[A-Za-z0-9_]+$</c>.
    /// </summary>
    /// <param name="tableName">Candidate table name.</param>
    /// <returns><see langword="true"/> when valid; otherwise, <see langword="false"/>.</returns>
    internal static bool IsValidTableName(string? tableName) =>
        !string.IsNullOrWhiteSpace(tableName) && ValidPhantomBotTableRegex().IsMatch(tableName);

    /// <summary>
    /// Validates an optional caller-supplied table allowlist, rejecting any invalid table identifier before querying.
    /// </summary>
    /// <param name="tableFilter">Optional table allowlist.</param>
    /// <returns>Validated table list, or <see langword="null"/> when no filter was specified.</returns>
    private static List<string>? ValidateTableFilter(IReadOnlyList<string>? tableFilter)
    {
        if (tableFilter is null)
        {
            return null;
        }

        List<string> validated = new(tableFilter.Count);
        foreach (string table in tableFilter)
        {
            if (!IsValidTableName(table))
            {
                throw new ArgumentException(
                    $"Invalid table identifier '{table}'. Table names must match ^phantombot2?_[A-Za-z0-9_]+$.",
                    nameof(tableFilter));
            }

            validated.Add(table);
        }

        return validated;
    }

    /// <summary>
    /// Streams rows from a SQLite file opened strictly read-only with pooling disabled.
    /// </summary>
    /// <param name="filePath">SQLite file path.</param>
    /// <param name="validatedFilter">Optional pre-validated table allowlist.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>An asynchronous stream of rows.</returns>
    private static async IAsyncEnumerable<ImportedTableRow> ReadSqliteFileInternalAsync(
        string filePath,
        List<string>? validatedFilter,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        SqliteConnectionStringBuilder csb = new()
        {
            DataSource = filePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        };

        SqliteConnection connection = new(csb.ToString());
        await using (connection.ConfigureAwait(false))
        {
            await OpenSanitizedAsync(connection, "SQLite", cancellationToken).ConfigureAwait(false);

            List<string> tables = await DiscoverTablesAsync(
                connection,
                "SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name;",
                validatedFilter,
                "SQLite",
                cancellationToken).ConfigureAwait(false);

            foreach (string table in tables)
            {
                await foreach (ImportedTableRow row in ReadSingleTableRowsAsync(
                    connection,
                    table,
                    $"SELECT * FROM \"{table}\";",
                    cancellationToken).ConfigureAwait(false))
                {
                    yield return row;
                }
            }
        }
    }

    /// <summary>
    /// Streams rows from a live MySQL or MariaDB server via <see cref="MySqlConnection"/>.
    /// </summary>
    /// <param name="connectionString">MySQL/MariaDB connection string.</param>
    /// <param name="validatedFilter">Optional pre-validated table allowlist.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>An asynchronous stream of rows.</returns>
    private static async IAsyncEnumerable<ImportedTableRow> ReadMySqlInternalAsync(
        string connectionString,
        List<string>? validatedFilter,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        MySqlConnection connection = new(connectionString);
        await using (connection.ConfigureAwait(false))
        {
            await OpenSanitizedAsync(connection, "MySQL/MariaDB", cancellationToken).ConfigureAwait(false);

            List<string> tables = await DiscoverTablesAsync(
                connection,
                "SELECT table_name FROM information_schema.tables WHERE table_schema = DATABASE() AND table_type = 'BASE TABLE' ORDER BY table_name;",
                validatedFilter,
                "MySQL/MariaDB",
                cancellationToken).ConfigureAwait(false);

            foreach (string table in tables)
            {
                await foreach (ImportedTableRow row in ReadSingleTableRowsAsync(
                    connection,
                    table,
                    $"SELECT * FROM `{table}`;",
                    cancellationToken).ConfigureAwait(false))
                {
                    yield return row;
                }
            }
        }
    }

    /// <summary>
    /// Streams rows from a live PostgreSQL server via <see cref="NpgsqlConnection"/>.
    /// </summary>
    /// <param name="connectionString">PostgreSQL connection string.</param>
    /// <param name="validatedFilter">Optional pre-validated table allowlist.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>An asynchronous stream of rows.</returns>
    private static async IAsyncEnumerable<ImportedTableRow> ReadPostgreSqlInternalAsync(
        string connectionString,
        List<string>? validatedFilter,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        NpgsqlConnection connection = new(connectionString);
        await using (connection.ConfigureAwait(false))
        {
            await OpenSanitizedAsync(connection, "PostgreSQL", cancellationToken).ConfigureAwait(false);

            List<string> tables = await DiscoverTablesAsync(
                connection,
                "SELECT table_name FROM information_schema.tables WHERE table_schema = current_schema() AND table_type = 'BASE TABLE' ORDER BY table_name;",
                validatedFilter,
                "PostgreSQL",
                cancellationToken).ConfigureAwait(false);

            foreach (string table in tables)
            {
                await foreach (ImportedTableRow row in ReadSingleTableRowsAsync(
                    connection,
                    table,
                    $"SELECT * FROM \"{table}\";",
                    cancellationToken).ConfigureAwait(false))
                {
                    yield return row;
                }
            }
        }
    }

    /// <summary>
    /// Opens a database connection while wrapping provider exceptions so connection strings never leak.
    /// </summary>
    /// <param name="connection">The provider connection to open.</param>
    /// <param name="engineLabel">Friendly engine name for error messages.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Wraps any driver connection error into a sanitized InvalidOperationException so connection strings and credentials are never leaked.")]
    private static async ValueTask OpenSanitizedAsync(
        DbConnection connection,
        string engineLabel,
        CancellationToken cancellationToken)
    {
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"Failed to connect to the {engineLabel} datastore ({ex.GetType().Name}). Verify the connection target, credentials, and network access.");
        }
    }

    /// <summary>
    /// Discovers database tables matching the strict PhantomBot identifier allowlist and optional caller filter.
    /// </summary>
    /// <param name="connection">Open database connection.</param>
    /// <param name="metadataSql">Constant catalog query returning table names in column 0.</param>
    /// <param name="validatedFilter">Optional pre-validated allowlist.</param>
    /// <param name="engineLabel">Friendly engine name for error messages.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Ordered validated table names to query.</returns>
    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Caller supplies only compile-time constant metadata catalog SQL statements.")]
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Wraps driver catalog query errors into a sanitized InvalidOperationException without leaking connection strings.")]
    private static async ValueTask<List<string>> DiscoverTablesAsync(
        DbConnection connection,
        string metadataSql,
        List<string>? validatedFilter,
        string engineLabel,
        CancellationToken cancellationToken)
    {
        try
        {
            HashSet<string>? filterSet = validatedFilter is not null
                ? new HashSet<string>(validatedFilter, StringComparer.OrdinalIgnoreCase)
                : null;

            List<string> discovered = [];
            DbCommand command = connection.CreateCommand();
            await using (command.ConfigureAwait(false))
            {
                command.CommandText = metadataSql;
                DbDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        if (await reader.IsDBNullAsync(0, cancellationToken).ConfigureAwait(false))
                        {
                            continue;
                        }

                        string name = reader.GetString(0);
                        if (!IsValidTableName(name))
                        {
                            continue;
                        }

                        if (filterSet is null || filterSet.Contains(name))
                        {
                            discovered.Add(name);
                        }
                    }
                }
            }

            return discovered;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"Failed to enumerate {engineLabel} tables ({ex.GetType().Name}). Verify read permissions on the target database.");
        }
    }

    /// <summary>
    /// Streams every row from a single pre-validated PhantomBot table.
    /// </summary>
    /// <param name="connection">Open database connection.</param>
    /// <param name="validatedTableName">Table name already validated against <see cref="ValidPhantomBotTableRegex"/>.</param>
    /// <param name="selectSql">Dialect-quoted <c>SELECT *</c> statement built solely from <paramref name="validatedTableName"/>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>An asynchronous stream of <see cref="ImportedTableRow"/> values.</returns>
    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Every table identifier is strictly validated against ^phantombot2?_[A-Za-z0-9_]+$ before being interpolated.")]
    private static async IAsyncEnumerable<ImportedTableRow> ReadSingleTableRowsAsync(
        DbConnection connection,
        string validatedTableName,
        string selectSql,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (!IsValidTableName(validatedTableName))
        {
            throw new ArgumentException($"Invalid table identifier '{validatedTableName}'.", nameof(validatedTableName));
        }

        DbCommand command = connection.CreateCommand();
        await using (command.ConfigureAwait(false))
        {
            command.CommandText = selectSql;
            DbDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                int fieldCount = reader.FieldCount;
                string[] columnNames = new string[fieldCount];
                for (int i = 0; i < fieldCount; i++)
                {
                    columnNames[i] = reader.GetName(i);
                }

                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    Dictionary<string, string?> values = new(fieldCount, StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < fieldCount; i++)
                    {
                        values[columnNames[i]] = await reader.IsDBNullAsync(i, cancellationToken).ConfigureAwait(false)
                            ? null
                            : FormatColumnValue(reader.GetValue(i));
                    }

                    yield return new ImportedTableRow(validatedTableName, values);
                }
            }
        }
    }

    /// <summary>
    /// Converts a non-null ADO.NET column value into its invariant string representation.
    /// </summary>
    /// <param name="rawValue">Raw database value.</param>
    /// <returns>Normalized string value.</returns>
    private static string FormatColumnValue(object rawValue) => rawValue switch
    {
        string str => str,
        bool flag => flag ? "true" : "false",
        byte[] bytes => TryDecodeUtf8(bytes),
        DateTime dt => dt.ToString("O", CultureInfo.InvariantCulture),
        DateTimeOffset dto => dto.ToString("O", CultureInfo.InvariantCulture),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => rawValue.ToString() ?? string.Empty,
    };

    /// <summary>
    /// Decodes a byte array as strict UTF-8 text when valid, falling back to Base64 for binary payloads.
    /// </summary>
    /// <param name="bytes">Raw column bytes.</param>
    /// <returns>UTF-8 text or Base64 string.</returns>
    private static string TryDecodeUtf8(byte[] bytes)
    {
        UTF8Encoding strictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
        try
        {
            return strictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Convert.ToBase64String(bytes);
        }
    }

    /// <summary>
    /// Best-effort cleanup for temporary SQLite files created from uploaded streams.
    /// </summary>
    /// <param name="tempPath">Temporary file path.</param>
    private static void TryDeleteTempFile(string tempPath)
    {
        try
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
        catch (IOException)
        {
            // Ignore transient cleanup failure on temp files.
        }
        catch (UnauthorizedAccessException)
        {
            // Ignore permission-restricted temp file cleanup failure.
        }
    }
}
