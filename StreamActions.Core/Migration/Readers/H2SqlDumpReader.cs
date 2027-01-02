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
/// Streaming pure-.NET reader for H2 SQL dumps (<c>.h2.sql.gz</c> and <c>.sql</c>),
/// supporting <c>CREATE [CACHED|MEMORY] TABLE</c>, <c>INSERT INTO ... VALUES (...)</c>,
/// SQL single-quote escaping, and H2 <c>STRINGDECODE('...')</c> literals with bounded decompression.
/// </summary>
public static class H2SqlDumpReader
{
    /// <summary>
    /// Streams parsed table rows from an H2 SQL dump stream (plain UTF-8 or GZip-compressed).
    /// </summary>
    /// <param name="stream">The input stream containing H2 SQL text or GZip-compressed H2 SQL text.</param>
    /// <param name="isGzip">Explicit GZip override, or <see langword="null"/> to auto-detect from magic bytes.</param>
    /// <param name="maxDecompressedBytes">Maximum allowed decompressed bytes when reading GZip input (defaults to 64 MiB).</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>An asynchronous stream of <see cref="ImportedTableRow"/> values.</returns>
    public static async IAsyncEnumerable<ImportedTableRow> ReadRowsAsync(
        Stream stream,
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
            (actuallyGzip, effectiveStream) = await DetectGzipHeaderAsync(stream, cancellationToken).ConfigureAwait(false);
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

                    await foreach (ImportedTableRow row in ReadRowsAsync(reader, cancellationToken).ConfigureAwait(false))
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
                await foreach (ImportedTableRow row in ReadRowsAsync(reader, cancellationToken).ConfigureAwait(false))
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
    /// Streams parsed table rows from an H2 SQL <see cref="TextReader"/>.
    /// </summary>
    /// <param name="reader">The text reader over H2 SQL statements.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>An asynchronous stream of <see cref="ImportedTableRow"/> values.</returns>
    public static async IAsyncEnumerable<ImportedTableRow> ReadRowsAsync(
        TextReader reader,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reader);

        BufferedTextCursor cursor = new(reader);
        Dictionary<string, List<string>> tableSchemas = new(StringComparer.OrdinalIgnoreCase);

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await SkipWhitespaceAndCommentsAsync(cursor, cancellationToken).ConfigureAwait(false);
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
                await ParseCreateTableAsync(cursor, tableSchemas, cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (string.Equals(keyword, "INSERT", StringComparison.OrdinalIgnoreCase))
            {
                await foreach (ImportedTableRow row in ParseInsertRowsAsync(cursor, tableSchemas, cancellationToken).ConfigureAwait(false))
                {
                    yield return row;
                }

                continue;
            }

            await SkipUntilSemicolonAsync(cursor, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Decodes an H2 <c>STRINGDECODE</c> Java-escaped string payload (after outer SQL single quotes are stripped).
    /// </summary>
    /// <param name="escaped">The raw Java-escaped string contents.</param>
    /// <returns>The decoded string value.</returns>
    public static string DecodeStringDecode(string escaped)
    {
        if (string.IsNullOrEmpty(escaped) || !escaped.Contains('\\', StringComparison.Ordinal))
        {
            return escaped;
        }

        StringBuilder result = new(escaped.Length);
        int i = 0;

        while (i < escaped.Length)
        {
            char ch = escaped[i++];
            if (ch != '\\' || i >= escaped.Length)
            {
                _ = result.Append(ch);
                continue;
            }

            char esc = escaped[i++];
            switch (esc)
            {
                case 'n':
                    _ = result.Append('\n');
                    break;
                case 'r':
                    _ = result.Append('\r');
                    break;
                case 't':
                    _ = result.Append('\t');
                    break;
                case 'b':
                    _ = result.Append('\b');
                    break;
                case 'f':
                    _ = result.Append('\f');
                    break;
                case '\'':
                    _ = result.Append('\'');
                    break;
                case '"':
                    _ = result.Append('"');
                    break;
                case '\\':
                    _ = result.Append('\\');
                    break;
                case 'u':
                    if (i + 4 <= escaped.Length
                        && int.TryParse(escaped.AsSpan(i, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int codeUnit))
                    {
                        _ = result.Append((char)codeUnit);
                        i += 4;
                    }
                    else
                    {
                        _ = result.Append("\\u");
                    }

                    break;
                default:
                    if (esc is >= '0' and <= '7')
                    {
                        int value = esc - '0';
                        int maxExtra = esc <= '3' ? 2 : 1;
                        int extra = 0;
                        while (extra < maxExtra && i < escaped.Length && escaped[i] is >= '0' and <= '7')
                        {
                            value = (value * 8) + (escaped[i] - '0');
                            i++;
                            extra++;
                        }

                        _ = result.Append((char)value);
                    }
                    else
                    {
                        _ = result.Append(esc);
                    }

                    break;
            }
        }

        return result.ToString();
    }

    /// <summary>
    /// Checks whether <paramref name="stream"/> begins with the two-byte GZip magic header (<c>0x1F 0x8B</c>)
    /// while preserving all bytes via seek rewind or a prefix replay wrapper.
    /// </summary>
    /// <param name="stream">The input stream.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Tuple of whether GZip magic bytes were present and a stream positioned at byte 0.</returns>
    private static async ValueTask<(bool IsGzip, Stream ReplayStream)> DetectGzipHeaderAsync(
        Stream stream,
        CancellationToken cancellationToken)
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

        bool isGzip = totalRead == 2 && header[0] == 0x1F && header[1] == 0x8B;
        Stream replayStream;
        if (stream.CanSeek)
        {
            _ = stream.Seek(-totalRead, SeekOrigin.Current);
            replayStream = stream;
        }
        else
        {
            replayStream = new PrefixStream(header[..totalRead], stream);
        }

        return (isGzip, replayStream);
    }

    /// <summary>
    /// Parses a <c>CREATE [CACHED|MEMORY|...] TABLE</c> statement to record table column names.
    /// </summary>
    /// <param name="cursor">Buffered SQL character cursor positioned after <c>CREATE</c>.</param>
    /// <param name="tableSchemas">Schema registry updated with the table's ordered column list.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    private static async ValueTask ParseCreateTableAsync(
        BufferedTextCursor cursor,
        Dictionary<string, List<string>> tableSchemas,
        CancellationToken cancellationToken)
    {
        while (true)
        {
            await SkipWhitespaceAndCommentsAsync(cursor, cancellationToken).ConfigureAwait(false);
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
                || string.Equals(token, "USER", StringComparison.OrdinalIgnoreCase)
                || string.Equals(token, "SEQUENCE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(token, "ALIAS", StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrEmpty(token))
            {
                await SkipUntilSemicolonAsync(cursor, cancellationToken).ConfigureAwait(false);
                return;
            }
        }

        await SkipWhitespaceAndCommentsAsync(cursor, cancellationToken).ConfigureAwait(false);
        string tableName = await ReadTableNameAsync(cursor, cancellationToken).ConfigureAwait(false);
        if (string.Equals(tableName, "IF", StringComparison.OrdinalIgnoreCase))
        {
            // Consume "NOT EXISTS"
            _ = await ReadWordAsync(cursor, cancellationToken).ConfigureAwait(false);
            _ = await ReadWordAsync(cursor, cancellationToken).ConfigureAwait(false);
            tableName = await ReadTableNameAsync(cursor, cancellationToken).ConfigureAwait(false);
        }

        await SkipWhitespaceAndCommentsAsync(cursor, cancellationToken).ConfigureAwait(false);
        if (await cursor.PeekAsync(cancellationToken).ConfigureAwait(false) != '(')
        {
            await SkipUntilSemicolonAsync(cursor, cancellationToken).ConfigureAwait(false);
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
            if (inQuotes)
            {
                _ = currentDef.Append(ch);
                if (ch == '\'')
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

        await SkipUntilSemicolonAsync(cursor, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Extracts the leading column name from a <c>CREATE TABLE</c> item if it is not a table constraint.
    /// </summary>
    /// <param name="rawDefinition">Raw column or constraint definition text.</param>
    /// <param name="columns">Target ordered column list.</param>
    private static void TryAddColumnDefinition(string rawDefinition, List<string> columns)
    {
        string trimmed = rawDefinition.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return;
        }

        string leading;
        if (trimmed[0] == '"')
        {
            int endQuote = trimmed.IndexOf('"', 1);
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
    /// Streams one <see cref="ImportedTableRow"/> per tuple from an H2 <c>INSERT INTO</c> statement.
    /// </summary>
    /// <param name="cursor">Buffered SQL character cursor positioned after <c>INSERT</c>.</param>
    /// <param name="tableSchemas">Recorded table schemas from prior <c>CREATE TABLE</c> statements.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>An asynchronous stream of parsed rows.</returns>
    private static async IAsyncEnumerable<ImportedTableRow> ParseInsertRowsAsync(
        BufferedTextCursor cursor,
        Dictionary<string, List<string>> tableSchemas,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        string nextWord = await ReadWordAsync(cursor, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(nextWord, "INTO", StringComparison.OrdinalIgnoreCase))
        {
            await SkipUntilSemicolonAsync(cursor, cancellationToken).ConfigureAwait(false);
            yield break;
        }

        string tableName = await ReadTableNameAsync(cursor, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(tableName))
        {
            await SkipUntilSemicolonAsync(cursor, cancellationToken).ConfigureAwait(false);
            yield break;
        }

        List<string>? explicitColumns = null;
        await SkipWhitespaceAndCommentsAsync(cursor, cancellationToken).ConfigureAwait(false);
        if (await cursor.PeekAsync(cancellationToken).ConfigureAwait(false) == '(')
        {
            explicitColumns = await ReadColumnListAsync(cursor, cancellationToken).ConfigureAwait(false);
        }

        string valuesKeyword = await ReadWordAsync(cursor, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(valuesKeyword, "VALUES", StringComparison.OrdinalIgnoreCase))
        {
            await SkipUntilSemicolonAsync(cursor, cancellationToken).ConfigureAwait(false);
            yield break;
        }

        List<string>? schemaColumns = explicitColumns ?? (tableSchemas.TryGetValue(tableName, out List<string>? found) ? found : null);

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await SkipWhitespaceAndCommentsAsync(cursor, cancellationToken).ConfigureAwait(false);
            int peek = await cursor.PeekAsync(cancellationToken).ConfigureAwait(false);
            if (peek == '(')
            {
                List<string?> values = await ReadValueTupleAsync(cursor, cancellationToken).ConfigureAwait(false);
                Dictionary<string, string?> row = new(values.Count, StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < values.Count; i++)
                {
                    string colName = schemaColumns is not null && i < schemaColumns.Count
                        ? schemaColumns[i]
                        : string.Create(CultureInfo.InvariantCulture, $"col{i}");
                    row[colName] = values[i];
                }

                yield return new ImportedTableRow(tableName, row);

                await SkipWhitespaceAndCommentsAsync(cursor, cancellationToken).ConfigureAwait(false);
                int sep = await cursor.PeekAsync(cancellationToken).ConfigureAwait(false);
                if (sep == ',')
                {
                    _ = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
                    continue;
                }

                if (sep == ';')
                {
                    _ = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
                }

                yield break;
            }

            await SkipUntilSemicolonAsync(cursor, cancellationToken).ConfigureAwait(false);
            yield break;
        }
    }

    /// <summary>
    /// Reads an optional parenthesized column name list following the table name in an <c>INSERT</c> statement.
    /// </summary>
    /// <param name="cursor">Buffered SQL character cursor positioned at <c>(</c>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The ordered list of column names.</returns>
    private static async ValueTask<List<string>> ReadColumnListAsync(
        BufferedTextCursor cursor,
        CancellationToken cancellationToken)
    {
        List<string> columns = [];
        _ = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);

        while (true)
        {
            await SkipWhitespaceAndCommentsAsync(cursor, cancellationToken).ConfigureAwait(false);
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

            string col = await ReadIdentifierAsync(cursor, cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(col))
            {
                columns.Add(col);
            }
        }

        return columns;
    }

    /// <summary>
    /// Reads a single <c>(val1, val2, ...)</c> tuple from an H2 <c>VALUES</c> clause.
    /// </summary>
    /// <param name="cursor">Buffered SQL character cursor positioned at <c>(</c>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>List of decoded column values.</returns>
    private static async ValueTask<List<string?>> ReadValueTupleAsync(
        BufferedTextCursor cursor,
        CancellationToken cancellationToken)
    {
        List<string?> values = [];
        _ = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);

        while (true)
        {
            await SkipWhitespaceAndCommentsAsync(cursor, cancellationToken).ConfigureAwait(false);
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

            string? value = await ReadSqlValueAsync(cursor, cancellationToken).ConfigureAwait(false);
            values.Add(value);

            await SkipWhitespaceAndCommentsAsync(cursor, cancellationToken).ConfigureAwait(false);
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
    /// Reads a single SQL expression value (<c>NULL</c>, single-quoted string, <c>STRINGDECODE('...')</c>, or literal).
    /// </summary>
    /// <param name="cursor">Buffered SQL character cursor.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The decoded value string, or <see langword="null"/> for SQL <c>NULL</c>.</returns>
    private static async ValueTask<string?> ReadSqlValueAsync(
        BufferedTextCursor cursor,
        CancellationToken cancellationToken)
    {
        await SkipWhitespaceAndCommentsAsync(cursor, cancellationToken).ConfigureAwait(false);
        int peek = await cursor.PeekAsync(cancellationToken).ConfigureAwait(false);
        if (peek == '\'')
        {
            return await ReadSingleQuotedStringAsync(cursor, cancellationToken).ConfigureAwait(false);
        }

        StringBuilder token = new();
        while (true)
        {
            int next = await cursor.PeekAsync(cancellationToken).ConfigureAwait(false);
            if (next < 0 || next == ',' || next == ')' || next == '(' || char.IsWhiteSpace((char)next))
            {
                break;
            }

            _ = token.Append((char)await cursor.ReadAsync(cancellationToken).ConfigureAwait(false));
        }

        string word = token.ToString();
        if (string.Equals(word, "NULL", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (string.Equals(word, "STRINGDECODE", StringComparison.OrdinalIgnoreCase))
        {
            await SkipWhitespaceAndCommentsAsync(cursor, cancellationToken).ConfigureAwait(false);
            if (await cursor.PeekAsync(cancellationToken).ConfigureAwait(false) == '(')
            {
                _ = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
                await SkipWhitespaceAndCommentsAsync(cursor, cancellationToken).ConfigureAwait(false);
                string rawInner = await ReadSingleQuotedStringAsync(cursor, cancellationToken).ConfigureAwait(false);
                await SkipWhitespaceAndCommentsAsync(cursor, cancellationToken).ConfigureAwait(false);
                if (await cursor.PeekAsync(cancellationToken).ConfigureAwait(false) == ')')
                {
                    _ = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
                }

                return DecodeStringDecode(rawInner);
            }
        }

        // Handle any wrapped expression such as CAST(... AS ...)
        await SkipWhitespaceAndCommentsAsync(cursor, cancellationToken).ConfigureAwait(false);
        if (await cursor.PeekAsync(cancellationToken).ConfigureAwait(false) == '(')
        {
            _ = token.Append('(');
            _ = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
            int depth = 1;
            bool inQuotes = false;
            while (depth > 0)
            {
                int next = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
                if (next < 0)
                {
                    break;
                }

                char ch = (char)next;
                _ = token.Append(ch);
                if (inQuotes)
                {
                    if (ch == '\'')
                    {
                        if (await cursor.PeekAsync(cancellationToken).ConfigureAwait(false) == '\'')
                        {
                            _ = token.Append((char)await cursor.ReadAsync(cancellationToken).ConfigureAwait(false));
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
                else if (ch == '(')
                {
                    depth++;
                }
                else if (ch == ')')
                {
                    depth--;
                }
            }

            return token.ToString();
        }

        return word;
    }

    /// <summary>
    /// Reads a SQL single-quoted string literal, unescaping doubled <c>''</c> quotes.
    /// </summary>
    /// <param name="cursor">Buffered SQL character cursor positioned at <c>'</c>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The unquoted string content.</returns>
    private static async ValueTask<string> ReadSingleQuotedStringAsync(
        BufferedTextCursor cursor,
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
    /// Reads a possibly schema-qualified table name and returns only the unquoted table identifier.
    /// </summary>
    /// <param name="cursor">Buffered SQL character cursor.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The unquoted table name.</returns>
    private static async ValueTask<string> ReadTableNameAsync(
        BufferedTextCursor cursor,
        CancellationToken cancellationToken)
    {
        string part = await ReadIdentifierAsync(cursor, cancellationToken).ConfigureAwait(false);
        while (true)
        {
            await SkipWhitespaceAndCommentsAsync(cursor, cancellationToken).ConfigureAwait(false);
            if (await cursor.PeekAsync(cancellationToken).ConfigureAwait(false) != '.')
            {
                break;
            }

            _ = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
            part = await ReadIdentifierAsync(cursor, cancellationToken).ConfigureAwait(false);
        }

        return part;
    }

    /// <summary>
    /// Reads a double-quoted or unquoted SQL identifier.
    /// </summary>
    /// <param name="cursor">Buffered SQL character cursor.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The unquoted identifier string.</returns>
    private static async ValueTask<string> ReadIdentifierAsync(
        BufferedTextCursor cursor,
        CancellationToken cancellationToken)
    {
        await SkipWhitespaceAndCommentsAsync(cursor, cancellationToken).ConfigureAwait(false);
        int peek = await cursor.PeekAsync(cancellationToken).ConfigureAwait(false);
        if (peek == '"')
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
                if (ch == '"')
                {
                    if (await cursor.PeekAsync(cancellationToken).ConfigureAwait(false) == '"')
                    {
                        _ = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
                        _ = sb.Append('"');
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
    /// <param name="cursor">Buffered SQL character cursor.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The token text.</returns>
    private static async ValueTask<string> ReadWordAsync(
        BufferedTextCursor cursor,
        CancellationToken cancellationToken)
    {
        await SkipWhitespaceAndCommentsAsync(cursor, cancellationToken).ConfigureAwait(false);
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
    /// Advances past whitespace and SQL <c>--</c> or <c>/* ... */</c> comments.
    /// </summary>
    /// <param name="cursor">Buffered SQL character cursor.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    private static async ValueTask SkipWhitespaceAndCommentsAsync(
        BufferedTextCursor cursor,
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

            if (ch == '-')
            {
                int second = await cursor.PeekAtAsync(1, cancellationToken).ConfigureAwait(false);
                if (second == '-')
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
            }

            if (ch == '/')
            {
                int second = await cursor.PeekAtAsync(1, cancellationToken).ConfigureAwait(false);
                if (second == '*')
                {
                    _ = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
                    _ = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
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
            }

            return;
        }
    }

    /// <summary>
    /// Advances past an unhandled SQL statement until its terminating semicolon, respecting quoted literals.
    /// </summary>
    /// <param name="cursor">Buffered SQL character cursor.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    private static async ValueTask SkipUntilSemicolonAsync(
        BufferedTextCursor cursor,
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
                if (ch == '\'')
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
    /// Buffered async character cursor over a <see cref="TextReader"/> supporting two-character lookahead.
    /// </summary>
    /// <param name="reader">The underlying text reader.</param>
    private sealed class BufferedTextCursor(TextReader reader)
    {
        /// <summary>
        /// Character read buffer.
        /// </summary>
        private readonly char[] _buffer = new char[4096];

        /// <summary>
        /// Current read offset within <see cref="_buffer"/>.
        /// </summary>
        private int _pos;

        /// <summary>
        /// Valid character count in <see cref="_buffer"/>.
        /// </summary>
        private int _length;

        /// <summary>
        /// Whether the underlying reader reached EOF.
        /// </summary>
        private bool _eof;

        /// <summary>
        /// Peeks at the next character without consuming it.
        /// </summary>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The next UTF-16 code unit, or <c>-1</c> at EOF.</returns>
        public ValueTask<int> PeekAsync(CancellationToken cancellationToken) =>
            this.PeekAtAsync(0, cancellationToken);

        /// <summary>
        /// Peeks ahead by <paramref name="offset"/> characters (0 or 1).
        /// </summary>
        /// <param name="offset">Zero-based lookahead offset.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The character code unit, or <c>-1</c> at EOF.</returns>
        public async ValueTask<int> PeekAtAsync(int offset, CancellationToken cancellationToken)
        {
            await this.EnsureBufferedAsync(offset + 1, cancellationToken).ConfigureAwait(false);
            return this._pos + offset < this._length ? this._buffer[this._pos + offset] : -1;
        }

        /// <summary>
        /// Consumes and returns the next character.
        /// </summary>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The character code unit, or <c>-1</c> at EOF.</returns>
        public async ValueTask<int> ReadAsync(CancellationToken cancellationToken)
        {
            await this.EnsureBufferedAsync(1, cancellationToken).ConfigureAwait(false);
            return this._pos >= this._length ? -1 : this._buffer[this._pos++];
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
    /// Replays a small sniffed header prefix before delegating subsequent reads to an inner non-seekable stream.
    /// </summary>
    /// <param name="prefix">The already-consumed prefix bytes.</param>
    /// <param name="inner">The remainder stream.</param>
    private sealed class PrefixStream(byte[] prefix, Stream inner) : Stream
    {
        /// <summary>
        /// Read offset within the prefix byte array.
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
