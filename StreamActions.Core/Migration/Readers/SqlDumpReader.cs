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

using System.Globalization;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;

namespace StreamActions.Core.Migration.Readers;

/// <summary>
/// Identifies the SQL dialect used when parsing SQL dump files via <see cref="SqlDumpReader"/>.
/// </summary>
public enum SqlDumpDialect
{
    /// <summary>
    /// Automatically detects MySQL/MariaDB versus PostgreSQL syntax markers from the stream contents.
    /// </summary>
    Auto = 0,

    /// <summary>
    /// MySQL or MariaDB dump syntax (backticks and backslash-escaped string literals).
    /// </summary>
    MySql = 1,

    /// <summary>
    /// PostgreSQL dump syntax (double-quoted identifiers, <c>''</c>, <c>E'...'</c>, and <c>COPY ... FROM stdin;</c>).
    /// </summary>
    PostgreSql = 2,
}

/// <summary>
/// Streaming pure-.NET SQL dump reader supporting MySQL/MariaDB JOOQ dumps and PostgreSQL dumps
/// (including <c>INSERT INTO ... VALUES (...)</c> and <c>COPY ... FROM stdin;</c>).
/// </summary>
public static class SqlDumpReader
{
    /// <summary>
    /// Streams parsed table rows from a SQL dump stream (optionally GZip-compressed with bounded decompression).
    /// </summary>
    /// <param name="stream">The readable SQL dump stream.</param>
    /// <param name="dialect">The SQL dialect, or <see cref="SqlDumpDialect.Auto"/> to detect automatically.</param>
    /// <param name="isGzip">Explicit GZip flag, or <see langword="null"/> to auto-detect from magic bytes.</param>
    /// <param name="maxDecompressedBytes">Maximum allowed decompressed bytes when reading GZip input (defaults to 64 MiB).</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>An asynchronous stream of <see cref="ImportedTableRow"/> values.</returns>
    public static async IAsyncEnumerable<ImportedTableRow> ReadRowsAsync(
        Stream stream,
        SqlDumpDialect dialect = SqlDumpDialect.Auto,
        bool? isGzip = null,
        long maxDecompressedBytes = BoundedDecompressionStream.DefaultMaxDecompressedBytes,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxDecompressedBytes);

        bool actuallyGzip = isGzip == true;
        Stream effectiveStream = stream;

        if (isGzip is null)
        {
            byte[] header = new byte[2];
            int totalRead = 0;
            while (totalRead < 2)
            {
                int read = await stream.ReadAsync(header.AsMemory(totalRead, 2 - totalRead), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                totalRead += read;
            }

            actuallyGzip = totalRead == 2 && header[0] == 0x1F && header[1] == 0x8B;
            if (stream.CanSeek)
            {
                _ = stream.Seek(-totalRead, SeekOrigin.Current);
            }
            else
            {
                effectiveStream = new PrefixStream(header[..totalRead], stream);
            }
        }

        if (actuallyGzip)
        {
            GZipStream gzipStream = new(effectiveStream, CompressionMode.Decompress, leaveOpen: true);
            await using (gzipStream.ConfigureAwait(false))
            {
                BoundedDecompressionStream boundedStream = new(gzipStream, maxDecompressedBytes, leaveOpen: false);
                await using (boundedStream.ConfigureAwait(false))
                {
                    using StreamReader reader = new(boundedStream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 16 * 1024, leaveOpen: true);
                    await foreach (ImportedTableRow row in ReadRowsAsync(reader, dialect, cancellationToken).ConfigureAwait(false))
                    {
                        yield return row;
                    }
                }
            }
        }
        else
        {
            try
            {
                using StreamReader reader = new(effectiveStream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 16 * 1024, leaveOpen: true);
                await foreach (ImportedTableRow row in ReadRowsAsync(reader, dialect, cancellationToken).ConfigureAwait(false))
                {
                    yield return row;
                }
            }
            finally
            {
                if (!ReferenceEquals(effectiveStream, stream))
                {
                    await effectiveStream.DisposeAsync().ConfigureAwait(false);
                }
            }
        }
    }

    /// <summary>
    /// Streams parsed table rows from a SQL dump <see cref="TextReader"/>.
    /// </summary>
    /// <param name="reader">The text reader over SQL statements.</param>
    /// <param name="dialect">The SQL dialect, or <see cref="SqlDumpDialect.Auto"/> to detect automatically.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>An asynchronous stream of <see cref="ImportedTableRow"/> values.</returns>
    public static async IAsyncEnumerable<ImportedTableRow> ReadRowsAsync(
        TextReader reader,
        SqlDumpDialect dialect = SqlDumpDialect.Auto,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reader);

        BufferedTextCursor cursor = new(reader);
        Dictionary<string, List<string>> tableSchemas = new(StringComparer.OrdinalIgnoreCase);
        DialectTracker tracker = new(dialect);

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await SkipWhitespaceAndCommentsAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
            int peek = await cursor.PeekAsync(cancellationToken).ConfigureAwait(false);
            if (peek < 0)
            {
                yield break;
            }

            if (peek == ';')
            {
                _ = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
                continue;
            }

            string keyword = await ReadWordAsync(cursor, cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrEmpty(keyword))
            {
                _ = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (string.Equals(keyword, "CREATE", StringComparison.OrdinalIgnoreCase))
            {
                await ParseCreateTableAsync(cursor, tableSchemas, tracker, cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (string.Equals(keyword, "INSERT", StringComparison.OrdinalIgnoreCase))
            {
                await foreach (ImportedTableRow row in ParseInsertRowsAsync(cursor, tableSchemas, tracker, cancellationToken).ConfigureAwait(false))
                {
                    yield return row;
                }

                continue;
            }

            if (string.Equals(keyword, "COPY", StringComparison.OrdinalIgnoreCase))
            {
                tracker.ObservePostgreSql();
                await foreach (ImportedTableRow row in ParseCopyRowsAsync(cursor, tableSchemas, tracker, cancellationToken).ConfigureAwait(false))
                {
                    yield return row;
                }

                continue;
            }

            if (string.Equals(keyword, "LOCK", StringComparison.OrdinalIgnoreCase))
            {
                tracker.ObserveMySql();
            }

            await SkipUntilSemicolonAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Parses a <c>CREATE TABLE</c> statement to record ordered column names for implicit <c>INSERT</c> or <c>COPY</c> rows.
    /// </summary>
    /// <param name="cursor">SQL character cursor positioned after <c>CREATE</c>.</param>
    /// <param name="tableSchemas">Map updated with table column names.</param>
    /// <param name="tracker">Active dialect tracker.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    private static async ValueTask ParseCreateTableAsync(
        BufferedTextCursor cursor,
        Dictionary<string, List<string>> tableSchemas,
        DialectTracker tracker,
        CancellationToken cancellationToken)
    {
        while (true)
        {
            await SkipWhitespaceAndCommentsAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
            int peek = await cursor.PeekAsync(cancellationToken).ConfigureAwait(false);
            if (peek is < 0 or ';')
            {
                if (peek == ';')
                {
                    _ = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
                }

                return;
            }

            string token = await ReadWordAsync(cursor, cancellationToken).ConfigureAwait(false);
            if (string.Equals(token, "TABLE", StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            if (string.Equals(token, "INDEX", StringComparison.OrdinalIgnoreCase)
                || string.Equals(token, "VIEW", StringComparison.OrdinalIgnoreCase)
                || string.Equals(token, "SEQUENCE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(token, "SCHEMA", StringComparison.OrdinalIgnoreCase)
                || string.Equals(token, "DATABASE", StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrEmpty(token))
            {
                await SkipUntilSemicolonAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
                return;
            }
        }

        string tableName = await ReadTableNameAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
        if (string.Equals(tableName, "IF", StringComparison.OrdinalIgnoreCase))
        {
            await SkipWhitespaceAndCommentsAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
            _ = await ReadWordAsync(cursor, cancellationToken).ConfigureAwait(false);
            await SkipWhitespaceAndCommentsAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
            _ = await ReadWordAsync(cursor, cancellationToken).ConfigureAwait(false);
            tableName = await ReadTableNameAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
        }

        await SkipWhitespaceAndCommentsAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
        if (await cursor.PeekAsync(cancellationToken).ConfigureAwait(false) != '(')
        {
            await SkipUntilSemicolonAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
            return;
        }

        _ = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
        List<string> columns = [];
        int depth = 1;
        StringBuilder currentDef = new();
        bool inQuotes = false;

        while (depth > 0)
        {
            int next = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
            if (next < 0)
            {
                break;
            }

            char ch = (char)next;
            if (ch == '`')
            {
                tracker.ObserveMySql();
            }

            if (inQuotes)
            {
                _ = currentDef.Append(ch);
                if (ch == '\\' && tracker.UseMySqlEscapes)
                {
                    int escaped = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
                    if (escaped >= 0)
                    {
                        _ = currentDef.Append((char)escaped);
                    }
                }
                else if (ch == '\'')
                {
                    if (await cursor.PeekAsync(cancellationToken).ConfigureAwait(false) == '\'')
                    {
                        _ = currentDef.Append((char)await cursor.ReadAsync(cancellationToken).ConfigureAwait(false));
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }

                continue;
            }

            if (ch == '\'')
            {
                inQuotes = true;
                _ = currentDef.Append(ch);
            }
            else if (ch == '(')
            {
                depth++;
                _ = currentDef.Append(ch);
            }
            else if (ch == ')')
            {
                depth--;
                if (depth == 0)
                {
                    TryAddColumnDefinition(currentDef.ToString(), columns);
                    break;
                }

                _ = currentDef.Append(ch);
            }
            else if (ch == ',' && depth == 1)
            {
                TryAddColumnDefinition(currentDef.ToString(), columns);
                _ = currentDef.Clear();
            }
            else
            {
                _ = currentDef.Append(ch);
            }
        }

        if (!string.IsNullOrWhiteSpace(tableName) && columns.Count > 0)
        {
            tableSchemas[tableName] = columns;
        }

        await SkipUntilSemicolonAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Extracts a column name from a <c>CREATE TABLE</c> entry if it is not a constraint or index definition.
    /// </summary>
    /// <param name="rawDefinition">Raw definition text.</param>
    /// <param name="columns">Destination ordered column list.</param>
    private static void TryAddColumnDefinition(string rawDefinition, List<string> columns)
    {
        string trimmed = rawDefinition.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return;
        }

        string leading;
        if (trimmed[0] is '`' or '"')
        {
            char quote = trimmed[0];
            int endQuote = trimmed.IndexOf(quote, 1);
            if (endQuote <= 1)
            {
                return;
            }

            leading = trimmed[1..endQuote];
        }
        else
        {
            int sep = trimmed.IndexOfAny([' ', '\t', '\r', '\n', '(']);
            leading = sep < 0 ? trimmed : trimmed[..sep];
            if (string.Equals(leading, "PRIMARY", StringComparison.OrdinalIgnoreCase)
                || string.Equals(leading, "UNIQUE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(leading, "KEY", StringComparison.OrdinalIgnoreCase)
                || string.Equals(leading, "INDEX", StringComparison.OrdinalIgnoreCase)
                || string.Equals(leading, "FULLTEXT", StringComparison.OrdinalIgnoreCase)
                || string.Equals(leading, "SPATIAL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(leading, "FOREIGN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(leading, "CONSTRAINT", StringComparison.OrdinalIgnoreCase)
                || string.Equals(leading, "CHECK", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }

        if (!string.IsNullOrWhiteSpace(leading))
        {
            columns.Add(leading);
        }
    }

    /// <summary>
    /// Streams one <see cref="ImportedTableRow"/> per tuple from a MySQL or PostgreSQL <c>INSERT</c> statement.
    /// </summary>
    /// <param name="cursor">SQL character cursor positioned after <c>INSERT</c>.</param>
    /// <param name="tableSchemas">Recorded table schemas.</param>
    /// <param name="tracker">Active dialect tracker.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>An asynchronous stream of parsed rows.</returns>
    private static async IAsyncEnumerable<ImportedTableRow> ParseInsertRowsAsync(
        BufferedTextCursor cursor,
        Dictionary<string, List<string>> tableSchemas,
        DialectTracker tracker,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await SkipWhitespaceAndCommentsAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
        string modifier = await ReadWordAsync(cursor, cancellationToken).ConfigureAwait(false);
        while (string.Equals(modifier, "IGNORE", StringComparison.OrdinalIgnoreCase)
            || string.Equals(modifier, "LOW_PRIORITY", StringComparison.OrdinalIgnoreCase)
            || string.Equals(modifier, "DELAYED", StringComparison.OrdinalIgnoreCase)
            || string.Equals(modifier, "HIGH_PRIORITY", StringComparison.OrdinalIgnoreCase))
        {
            tracker.ObserveMySql();
            await SkipWhitespaceAndCommentsAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
            modifier = await ReadWordAsync(cursor, cancellationToken).ConfigureAwait(false);
        }

        if (!string.Equals(modifier, "INTO", StringComparison.OrdinalIgnoreCase))
        {
            await SkipUntilSemicolonAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
            yield break;
        }

        string tableName = await ReadTableNameAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(tableName))
        {
            await SkipUntilSemicolonAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
            yield break;
        }

        List<string>? explicitColumns = null;
        await SkipWhitespaceAndCommentsAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
        if (await cursor.PeekAsync(cancellationToken).ConfigureAwait(false) == '(')
        {
            explicitColumns = await ReadColumnListAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
        }

        await SkipWhitespaceAndCommentsAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
        string valuesKeyword = await ReadWordAsync(cursor, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(valuesKeyword, "VALUES", StringComparison.OrdinalIgnoreCase))
        {
            await SkipUntilSemicolonAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
            yield break;
        }

        List<string>? schemaColumns = explicitColumns ?? (tableSchemas.TryGetValue(tableName, out List<string>? found) ? found : null);

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await SkipWhitespaceAndCommentsAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
            int peek = await cursor.PeekAsync(cancellationToken).ConfigureAwait(false);
            if (peek == '(')
            {
                List<string?> values = await ReadValueTupleAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
                Dictionary<string, string?> row = new(values.Count, StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < values.Count; i++)
                {
                    string colName = schemaColumns is not null && i < schemaColumns.Count
                        ? schemaColumns[i]
                        : string.Create(CultureInfo.InvariantCulture, $"col{i}");
                    row[colName] = values[i];
                }

                yield return new ImportedTableRow(tableName, row);

                await SkipWhitespaceAndCommentsAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
                int sep = await cursor.PeekAsync(cancellationToken).ConfigureAwait(false);
                if (sep == ',')
                {
                    _ = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
                    continue;
                }

                await SkipUntilSemicolonAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
                yield break;
            }

            await SkipUntilSemicolonAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
            yield break;
        }
    }

    /// <summary>
    /// Streams rows from a PostgreSQL <c>COPY table (cols) FROM stdin;</c> block terminated by <c>\.</c>.
    /// </summary>
    /// <param name="cursor">SQL character cursor positioned after <c>COPY</c>.</param>
    /// <param name="tableSchemas">Recorded table schemas.</param>
    /// <param name="tracker">Active dialect tracker.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>An asynchronous stream of parsed rows.</returns>
    private static async IAsyncEnumerable<ImportedTableRow> ParseCopyRowsAsync(
        BufferedTextCursor cursor,
        Dictionary<string, List<string>> tableSchemas,
        DialectTracker tracker,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        string tableName = await ReadTableNameAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(tableName))
        {
            await SkipUntilSemicolonAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
            yield break;
        }

        List<string>? explicitColumns = null;
        await SkipWhitespaceAndCommentsAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
        if (await cursor.PeekAsync(cancellationToken).ConfigureAwait(false) == '(')
        {
            explicitColumns = await ReadColumnListAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
        }

        await SkipWhitespaceAndCommentsAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
        string fromKeyword = await ReadWordAsync(cursor, cancellationToken).ConfigureAwait(false);
        await SkipWhitespaceAndCommentsAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
        string sourceKeyword = await ReadWordAsync(cursor, cancellationToken).ConfigureAwait(false);
        await SkipUntilSemicolonAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);

        if (!string.Equals(fromKeyword, "FROM", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(sourceKeyword, "stdin", StringComparison.OrdinalIgnoreCase))
        {
            yield break;
        }

        // Advance past the line break immediately following FROM stdin;
        int next = await cursor.PeekAsync(cancellationToken).ConfigureAwait(false);
        if (next == '\r')
        {
            _ = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
            if (await cursor.PeekAsync(cancellationToken).ConfigureAwait(false) == '\n')
            {
                _ = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        else if (next == '\n')
        {
            _ = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
        }

        List<string>? schemaColumns = explicitColumns ?? (tableSchemas.TryGetValue(tableName, out List<string>? found) ? found : null);

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string? line = await cursor.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line is null || string.Equals(line, @"\.", StringComparison.Ordinal))
            {
                yield break;
            }

            if (line.Length == 0)
            {
                continue;
            }

            string[] rawFields = line.Split('\t');
            Dictionary<string, string?> row = new(rawFields.Length, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < rawFields.Length; i++)
            {
                string colName = schemaColumns is not null && i < schemaColumns.Count
                    ? schemaColumns[i]
                    : string.Create(CultureInfo.InvariantCulture, $"col{i}");
                row[colName] = string.Equals(rawFields[i], @"\N", StringComparison.Ordinal)
                    ? null
                    : UnescapeCopyText(rawFields[i]);
            }

            yield return new ImportedTableRow(tableName, row);
        }
    }

    /// <summary>
    /// Decodes PostgreSQL <c>COPY</c> text-format escape sequences.
    /// </summary>
    /// <param name="raw">The raw tab-separated field text.</param>
    /// <returns>The unescaped string value.</returns>
    private static string UnescapeCopyText(string raw)
    {
        if (!raw.Contains('\\', StringComparison.Ordinal))
        {
            return raw;
        }

        StringBuilder sb = new(raw.Length);
        int i = 0;
        while (i < raw.Length)
        {
            char ch = raw[i++];
            if (ch != '\\' || i >= raw.Length)
            {
                _ = sb.Append(ch);
                continue;
            }

            char esc = raw[i++];
            switch (esc)
            {
                case 'b':
                    _ = sb.Append('\b');
                    break;
                case 'f':
                    _ = sb.Append('\f');
                    break;
                case 'n':
                    _ = sb.Append('\n');
                    break;
                case 'r':
                    _ = sb.Append('\r');
                    break;
                case 't':
                    _ = sb.Append('\t');
                    break;
                case 'v':
                    _ = sb.Append('\v');
                    break;
                case '\\':
                    _ = sb.Append('\\');
                    break;
                case 'x':
                    if (i + 2 <= raw.Length
                        && int.TryParse(raw.AsSpan(i, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int hexByte))
                    {
                        _ = sb.Append((char)hexByte);
                        i += 2;
                    }
                    else
                    {
                        _ = sb.Append("\\x");
                    }

                    break;
                default:
                    if (esc is >= '0' and <= '7')
                    {
                        int value = esc - '0';
                        int extra = 0;
                        while (extra < 2 && i < raw.Length && raw[i] is >= '0' and <= '7')
                        {
                            value = (value * 8) + (raw[i] - '0');
                            i++;
                            extra++;
                        }

                        _ = sb.Append((char)value);
                    }
                    else
                    {
                        _ = sb.Append(esc);
                    }

                    break;
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// Reads a parenthesized column list.
    /// </summary>
    /// <param name="cursor">SQL character cursor positioned at <c>(</c>.</param>
    /// <param name="tracker">Active dialect tracker.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Ordered list of column names.</returns>
    private static async ValueTask<List<string>> ReadColumnListAsync(
        BufferedTextCursor cursor,
        DialectTracker tracker,
        CancellationToken cancellationToken)
    {
        List<string> columns = [];
        _ = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);

        while (true)
        {
            await SkipWhitespaceAndCommentsAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
            int peek = await cursor.PeekAsync(cancellationToken).ConfigureAwait(false);
            if (peek < 0)
            {
                break;
            }

            if (peek == ')')
            {
                _ = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
                break;
            }

            if (peek == ',')
            {
                _ = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
                continue;
            }

            string col = await ReadIdentifierAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(col))
            {
                columns.Add(col);
            }
        }

        return columns;
    }

    /// <summary>
    /// Reads a single parenthesized tuple from a <c>VALUES</c> clause.
    /// </summary>
    /// <param name="cursor">SQL character cursor positioned at <c>(</c>.</param>
    /// <param name="tracker">Active dialect tracker.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>List of decoded field values.</returns>
    private static async ValueTask<List<string?>> ReadValueTupleAsync(
        BufferedTextCursor cursor,
        DialectTracker tracker,
        CancellationToken cancellationToken)
    {
        List<string?> values = [];
        _ = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);

        while (true)
        {
            await SkipWhitespaceAndCommentsAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
            int peek = await cursor.PeekAsync(cancellationToken).ConfigureAwait(false);
            if (peek < 0)
            {
                break;
            }

            if (peek == ')')
            {
                _ = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
                break;
            }

            if (peek == ',')
            {
                _ = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
                continue;
            }

            values.Add(await ReadSqlValueAsync(cursor, tracker, cancellationToken).ConfigureAwait(false));

            await SkipWhitespaceAndCommentsAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
            int after = await cursor.PeekAsync(cancellationToken).ConfigureAwait(false);
            if (after == ',')
            {
                _ = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
            }
            else if (after == ')')
            {
                _ = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
                break;
            }
        }

        return values;
    }

    /// <summary>
    /// Reads a single SQL literal value according to the active dialect.
    /// </summary>
    /// <param name="cursor">SQL character cursor.</param>
    /// <param name="tracker">Active dialect tracker.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The decoded value string, or <see langword="null"/> for SQL <c>NULL</c>.</returns>
    private static async ValueTask<string?> ReadSqlValueAsync(
        BufferedTextCursor cursor,
        DialectTracker tracker,
        CancellationToken cancellationToken)
    {
        await SkipWhitespaceAndCommentsAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
        int peek = await cursor.PeekAsync(cancellationToken).ConfigureAwait(false);

        if ((peek == 'E' || peek == 'e') && await cursor.PeekAtAsync(1, cancellationToken).ConfigureAwait(false) == '\'')
        {
            tracker.ObservePostgreSql();
            _ = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
            return await ReadQuotedStringAsync(cursor, allowBackslashEscapes: true, cancellationToken).ConfigureAwait(false);
        }

        if (peek == '\'')
        {
            return await ReadQuotedStringAsync(cursor, tracker.UseMySqlEscapes, cancellationToken).ConfigureAwait(false);
        }

        StringBuilder sb = new();
        while (true)
        {
            int next = await cursor.PeekAsync(cancellationToken).ConfigureAwait(false);
            if (next < 0 || next == ',' || next == ')' || char.IsWhiteSpace((char)next))
            {
                break;
            }

            _ = sb.Append((char)await cursor.ReadAsync(cancellationToken).ConfigureAwait(false));
        }

        string token = sb.ToString();
        return string.Equals(token, "NULL", StringComparison.OrdinalIgnoreCase) ? null : token;
    }

    /// <summary>
    /// Reads a SQL single-quoted string literal, handling <c>''</c> and optional backslash escapes.
    /// </summary>
    /// <param name="cursor">SQL character cursor positioned at <c>'</c>.</param>
    /// <param name="allowBackslashEscapes">Whether backslash escape sequences are interpreted.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The decoded string value.</returns>
    private static async ValueTask<string> ReadQuotedStringAsync(
        BufferedTextCursor cursor,
        bool allowBackslashEscapes,
        CancellationToken cancellationToken)
    {
        _ = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
        StringBuilder sb = new();

        while (true)
        {
            int next = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
            if (next < 0)
            {
                break;
            }

            char ch = (char)next;
            if (ch == '\\' && allowBackslashEscapes)
            {
                int escapedInt = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
                if (escapedInt < 0)
                {
                    break;
                }

                char esc = (char)escapedInt;
                switch (esc)
                {
                    case 'n':
                        _ = sb.Append('\n');
                        break;
                    case 'r':
                        _ = sb.Append('\r');
                        break;
                    case 't':
                        _ = sb.Append('\t');
                        break;
                    case 'b':
                        _ = sb.Append('\b');
                        break;
                    case 'f':
                        _ = sb.Append('\f');
                        break;
                    case '0':
                        _ = sb.Append('\0');
                        break;
                    case 'Z':
                        _ = sb.Append('\x1A');
                        break;
                    case '\'':
                        _ = sb.Append('\'');
                        break;
                    case '"':
                        _ = sb.Append('"');
                        break;
                    case '\\':
                        _ = sb.Append('\\');
                        break;
                    case 'u':
                        await AppendHexCodeUnitAsync(cursor, sb, 4, 'u', cancellationToken).ConfigureAwait(false);
                        break;
                    case 'x':
                        await AppendHexCodeUnitAsync(cursor, sb, 2, 'x', cancellationToken).ConfigureAwait(false);
                        break;
                    default:
                        _ = sb.Append(esc);
                        break;
                }

                continue;
            }

            if (ch == '\'')
            {
                if (await cursor.PeekAsync(cancellationToken).ConfigureAwait(false) == '\'')
                {
                    _ = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
                    _ = sb.Append('\'');
                }
                else
                {
                    break;
                }
            }
            else
            {
                _ = sb.Append(ch);
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// Reads fixed-width hexadecimal escape digits and appends the decoded character to <paramref name="sb"/>.
    /// </summary>
    /// <param name="cursor">SQL character cursor.</param>
    /// <param name="sb">Destination string builder.</param>
    /// <param name="digitCount">Expected number of hexadecimal digits.</param>
    /// <param name="escapeChar">Escape specifier character (<c>u</c> or <c>x</c>).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    private static async ValueTask AppendHexCodeUnitAsync(
        BufferedTextCursor cursor,
        StringBuilder sb,
        int digitCount,
        char escapeChar,
        CancellationToken cancellationToken)
    {
        char[] digits = new char[digitCount];
        int readCount = 0;
        while (readCount < digitCount)
        {
            int next = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
            if (next < 0)
            {
                break;
            }

            digits[readCount++] = (char)next;
        }

        if (readCount == digitCount
            && int.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int codeUnit))
        {
            _ = sb.Append((char)codeUnit);
            return;
        }

        _ = sb.Append('\\').Append(escapeChar).Append(digits, 0, readCount);
    }

    /// <summary>
    /// Reads a schema-qualified table name and returns the unquoted table identifier.
    /// </summary>
    /// <param name="cursor">SQL character cursor.</param>
    /// <param name="tracker">Active dialect tracker.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The unquoted table name.</returns>
    private static async ValueTask<string> ReadTableNameAsync(
        BufferedTextCursor cursor,
        DialectTracker tracker,
        CancellationToken cancellationToken)
    {
        string part = await ReadIdentifierAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
        while (true)
        {
            await SkipWhitespaceAndCommentsAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
            if (await cursor.PeekAsync(cancellationToken).ConfigureAwait(false) != '.')
            {
                break;
            }

            _ = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
            part = await ReadIdentifierAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
        }

        return part;
    }

    /// <summary>
    /// Reads a backtick-quoted, double-quoted, or unquoted SQL identifier.
    /// </summary>
    /// <param name="cursor">SQL character cursor.</param>
    /// <param name="tracker">Active dialect tracker.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The unquoted identifier string.</returns>
    private static async ValueTask<string> ReadIdentifierAsync(
        BufferedTextCursor cursor,
        DialectTracker tracker,
        CancellationToken cancellationToken)
    {
        await SkipWhitespaceAndCommentsAsync(cursor, tracker, cancellationToken).ConfigureAwait(false);
        int peek = await cursor.PeekAsync(cancellationToken).ConfigureAwait(false);
        if (peek is '`' or '"')
        {
            char quote = (char)await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
            if (quote == '`')
            {
                tracker.ObserveMySql();
            }
            else
            {
                tracker.ObservePostgreSql();
            }

            StringBuilder sb = new();
            while (true)
            {
                int next = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
                if (next < 0)
                {
                    break;
                }

                char ch = (char)next;
                if (ch == quote)
                {
                    if (await cursor.PeekAsync(cancellationToken).ConfigureAwait(false) == quote)
                    {
                        _ = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
                        _ = sb.Append(quote);
                    }
                    else
                    {
                        break;
                    }
                }
                else
                {
                    _ = sb.Append(ch);
                }
            }

            return sb.ToString();
        }

        return await ReadWordAsync(cursor, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads an unquoted SQL keyword or identifier token.
    /// </summary>
    /// <param name="cursor">SQL character cursor.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The token text.</returns>
    private static async ValueTask<string> ReadWordAsync(
        BufferedTextCursor cursor,
        CancellationToken cancellationToken)
    {
        StringBuilder sb = new();
        while (true)
        {
            int next = await cursor.PeekAsync(cancellationToken).ConfigureAwait(false);
            if (next < 0)
            {
                break;
            }

            char ch = (char)next;
            if (!char.IsLetterOrDigit(ch) && ch != '_' && ch != '$')
            {
                break;
            }

            _ = sb.Append((char)await cursor.ReadAsync(cancellationToken).ConfigureAwait(false));
        }

        return sb.ToString();
    }

    /// <summary>
    /// Skips whitespace and SQL comments (<c>--</c>, <c>#</c>, and <c>/* ... */</c>).
    /// </summary>
    /// <param name="cursor">SQL character cursor.</param>
    /// <param name="tracker">Active dialect tracker.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    private static async ValueTask SkipWhitespaceAndCommentsAsync(
        BufferedTextCursor cursor,
        DialectTracker tracker,
        CancellationToken cancellationToken)
    {
        while (true)
        {
            int peek = await cursor.PeekAsync(cancellationToken).ConfigureAwait(false);
            if (peek < 0)
            {
                return;
            }

            char ch = (char)peek;
            if (char.IsWhiteSpace(ch))
            {
                _ = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (ch == '#')
            {
                tracker.ObserveMySql();
                while (true)
                {
                    int next = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
                    if (next is < 0 or '\n')
                    {
                        break;
                    }
                }

                continue;
            }

            if (ch == '-' && await cursor.PeekAtAsync(1, cancellationToken).ConfigureAwait(false) == '-')
            {
                _ = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
                _ = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
                while (true)
                {
                    int next = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
                    if (next is < 0 or '\n')
                    {
                        break;
                    }
                }

                continue;
            }

            if (ch == '/' && await cursor.PeekAtAsync(1, cancellationToken).ConfigureAwait(false) == '*')
            {
                _ = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
                _ = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
                if (await cursor.PeekAsync(cancellationToken).ConfigureAwait(false) == '!')
                {
                    tracker.ObserveMySql();
                }

                int prev = 0;
                while (true)
                {
                    int next = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
                    if (next < 0 || (prev == '*' && next == '/'))
                    {
                        break;
                    }

                    prev = next;
                }

                continue;
            }

            return;
        }
    }

    /// <summary>
    /// Advances past an unhandled SQL statement until its terminating semicolon, respecting quoted strings.
    /// </summary>
    /// <param name="cursor">SQL character cursor.</param>
    /// <param name="tracker">Active dialect tracker.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    private static async ValueTask SkipUntilSemicolonAsync(
        BufferedTextCursor cursor,
        DialectTracker tracker,
        CancellationToken cancellationToken)
    {
        bool inQuotes = false;
        while (true)
        {
            int next = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
            if (next < 0)
            {
                return;
            }

            char ch = (char)next;
            if (inQuotes)
            {
                if (ch == '\\' && tracker.UseMySqlEscapes)
                {
                    _ = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
                }
                else if (ch == '\'')
                {
                    if (await cursor.PeekAsync(cancellationToken).ConfigureAwait(false) == '\'')
                    {
                        _ = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
            }
            else if (ch == '\'')
            {
                inQuotes = true;
            }
            else if (ch == ';')
            {
                return;
            }
        }
    }

    /// <summary>
    /// Tracks explicit or auto-detected SQL dialect state across statements.
    /// </summary>
    /// <param name="initialDialect">Configured dialect mode.</param>
    private sealed class DialectTracker(SqlDumpDialect initialDialect)
    {
        /// <summary>
        /// Current effective dialect.
        /// </summary>
        private SqlDumpDialect _current = initialDialect;

        /// <summary>
        /// Gets a value indicating whether single-quoted string literals interpret backslash escapes.
        /// </summary>
        public bool UseMySqlEscapes => this._current == SqlDumpDialect.MySql;

        /// <summary>
        /// Locks auto-detection to MySQL/MariaDB semantics when a MySQL marker is observed.
        /// </summary>
        public void ObserveMySql()
        {
            if (this._current == SqlDumpDialect.Auto)
            {
                this._current = SqlDumpDialect.MySql;
            }
        }

        /// <summary>
        /// Locks auto-detection to PostgreSQL semantics when a PostgreSQL marker is observed.
        /// </summary>
        public void ObservePostgreSql()
        {
            if (this._current == SqlDumpDialect.Auto)
            {
                this._current = SqlDumpDialect.PostgreSql;
            }
        }
    }

    /// <summary>
    /// Buffered async character cursor over a <see cref="TextReader"/> with lookahead and line reading.
    /// </summary>
    /// <param name="reader">Underlying text reader.</param>
    private sealed class BufferedTextCursor(TextReader reader)
    {
        /// <summary>
        /// Character read buffer.
        /// </summary>
        private readonly char[] _buffer = new char[4096];

        /// <summary>
        /// Current offset within <see cref="_buffer"/>.
        /// </summary>
        private int _pos;

        /// <summary>
        /// Valid character count in <see cref="_buffer"/>.
        /// </summary>
        private int _length;

        /// <summary>
        /// Whether EOF has been reached on the underlying reader.
        /// </summary>
        private bool _eof;

        /// <summary>
        /// Peeks at the next character without consuming it.
        /// </summary>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>Next character code unit or <c>-1</c> at EOF.</returns>
        public ValueTask<int> PeekAsync(CancellationToken cancellationToken) =>
            this.PeekAtAsync(0, cancellationToken);

        /// <summary>
        /// Peeks ahead by <paramref name="offset"/> characters.
        /// </summary>
        /// <param name="offset">Zero-based lookahead offset.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>Character code unit or <c>-1</c> at EOF.</returns>
        public async ValueTask<int> PeekAtAsync(int offset, CancellationToken cancellationToken)
        {
            await this.EnsureBufferedAsync(offset + 1, cancellationToken).ConfigureAwait(false);
            return this._pos + offset < this._length ? this._buffer[this._pos + offset] : -1;
        }

        /// <summary>
        /// Consumes and returns the next character.
        /// </summary>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>Character code unit or <c>-1</c> at EOF.</returns>
        public async ValueTask<int> ReadAsync(CancellationToken cancellationToken)
        {
            await this.EnsureBufferedAsync(1, cancellationToken).ConfigureAwait(false);
            return this._pos >= this._length ? -1 : this._buffer[this._pos++];
        }

        /// <summary>
        /// Reads the next line (handling CRLF, LF, and CR) or returns <see langword="null"/> at EOF.
        /// </summary>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>Line text without newline characters, or <see langword="null"/> at EOF.</returns>
        public async ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken)
        {
            int first = await this.PeekAsync(cancellationToken).ConfigureAwait(false);
            if (first < 0)
            {
                return null;
            }

            StringBuilder sb = new();
            while (true)
            {
                int next = await this.ReadAsync(cancellationToken).ConfigureAwait(false);
                if (next < 0)
                {
                    break;
                }

                if (next == '\r')
                {
                    if (await this.PeekAsync(cancellationToken).ConfigureAwait(false) == '\n')
                    {
                        _ = await this.ReadAsync(cancellationToken).ConfigureAwait(false);
                    }

                    break;
                }

                if (next == '\n')
                {
                    break;
                }

                _ = sb.Append((char)next);
            }

            return sb.ToString();
        }

        /// <summary>
        /// Refills <see cref="_buffer"/> until at least <paramref name="needed"/> characters are available or EOF is reached.
        /// </summary>
        /// <param name="needed">Minimum unread characters required.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        private async ValueTask EnsureBufferedAsync(int needed, CancellationToken cancellationToken)
        {
            while (this._length - this._pos < needed && !this._eof)
            {
                if (this._pos > 0)
                {
                    int remaining = this._length - this._pos;
                    if (remaining > 0)
                    {
                        Array.Copy(this._buffer, this._pos, this._buffer, 0, remaining);
                    }

                    this._pos = 0;
                    this._length = remaining;
                }

                int read = await reader.ReadAsync(
                    this._buffer.AsMemory(this._length, this._buffer.Length - this._length),
                    cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    this._eof = true;
                }
                else
                {
                    this._length += read;
                }
            }
        }
    }

    /// <summary>
    /// Replays a sniffed header prefix before delegating reads to a non-seekable inner stream.
    /// </summary>
    /// <param name="prefix">Already-read header bytes.</param>
    /// <param name="inner">Remaining stream.</param>
    private sealed class PrefixStream(byte[] prefix, Stream inner) : Stream
    {
        /// <summary>
        /// Current offset inside the prefix byte array.
        /// </summary>
        private int _prefixOffset;

        /// <inheritdoc/>
        public override bool CanRead => true;

        /// <inheritdoc/>
        public override bool CanSeek => false;

        /// <inheritdoc/>
        public override bool CanWrite => false;

        /// <inheritdoc/>
        public override long Length => throw new NotSupportedException();

        /// <inheritdoc/>
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        /// <inheritdoc/>
        public override void Flush()
        {
        }

        /// <inheritdoc/>
        public override int Read(byte[] buffer, int offset, int count)
        {
            ArgumentNullException.ThrowIfNull(buffer);
            if (this._prefixOffset < prefix.Length)
            {
                int copy = Math.Min(count, prefix.Length - this._prefixOffset);
                Array.Copy(prefix, this._prefixOffset, buffer, offset, copy);
                this._prefixOffset += copy;
                return copy;
            }

            return inner.Read(buffer, offset, count);
        }

        /// <inheritdoc/>
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (this._prefixOffset < prefix.Length)
            {
                int copy = Math.Min(buffer.Length, prefix.Length - this._prefixOffset);
                prefix.AsMemory(this._prefixOffset, copy).CopyTo(buffer);
                this._prefixOffset += copy;
                return copy;
            }

            return await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        }

        /// <inheritdoc/>
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        /// <inheritdoc/>
        public override void SetLength(long value) => throw new NotSupportedException();

        /// <inheritdoc/>
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
