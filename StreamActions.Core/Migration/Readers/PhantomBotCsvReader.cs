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

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace StreamActions.Core.Migration.Readers;

/// <summary>
/// Streaming RFC-4180 CSV reader supporting PhantomBot <c>exportpoints</c> (<c>Username,Seconds,Points</c>)
/// and <c>createcmdlist</c> exports with full quoted-field, embedded-newline, and escaped-quote handling.
/// </summary>
public static class PhantomBotCsvReader
{
    /// <summary>
    /// Streams parsed CSV rows from <paramref name="stream"/> as case-insensitive header-to-value dictionaries.
    /// </summary>
    /// <param name="stream">The readable UTF-8 CSV stream.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>An asynchronous stream of parsed CSV row dictionaries.</returns>
    public static async IAsyncEnumerable<IReadOnlyDictionary<string, string?>> ReadRowsAsync(
        Stream stream,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);

        using StreamReader reader = new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 16 * 1024, leaveOpen: true);
        await foreach (IReadOnlyDictionary<string, string?> row in ReadRowsAsync(reader, cancellationToken).ConfigureAwait(false))
        {
            yield return row;
        }
    }

    /// <summary>
    /// Streams parsed CSV rows from <paramref name="reader"/> as case-insensitive header-to-value dictionaries.
    /// </summary>
    /// <param name="reader">The text reader over RFC-4180 CSV content.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>An asynchronous stream of parsed CSV row dictionaries.</returns>
    public static async IAsyncEnumerable<IReadOnlyDictionary<string, string?>> ReadRowsAsync(
        TextReader reader,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reader);

        List<string>? headers = await ReadRecordAsync(reader, cancellationToken).ConfigureAwait(false);
        if (headers is null || headers.Count == 0)
        {
            yield break;
        }

        if (headers[0].StartsWith('\uFEFF'))
        {
            headers[0] = headers[0][1..];
        }

        for (int i = 0; i < headers.Count; i++)
        {
            headers[i] = headers[i].Trim();
        }

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            List<string>? fields = await ReadRecordAsync(reader, cancellationToken).ConfigureAwait(false);
            if (fields is null)
            {
                yield break;
            }

            if (fields.Count == 1 && string.IsNullOrWhiteSpace(fields[0]))
            {
                continue;
            }

            Dictionary<string, string?> row = new(headers.Count, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < headers.Count; i++)
            {
                string key = string.IsNullOrEmpty(headers[i])
                    ? string.Create(CultureInfo.InvariantCulture, $"col{i}")
                    : headers[i];
                string? value = i < fields.Count ? fields[i] : null;
                row[key] = value;
            }

            yield return row;
        }
    }

    /// <summary>
    /// Reads a single RFC-4180 record (handling quotes, doubled quotes, commas, and CRLF/LF/CR newlines).
    /// </summary>
    /// <param name="reader">The text reader supplying CSV characters.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The parsed field list, or <see langword="null"/> at end of stream.</returns>
    private static async ValueTask<List<string>?> ReadRecordAsync(
        TextReader reader,
        CancellationToken cancellationToken)
    {
        List<string> fields = [];
        StringBuilder field = new();
        bool inQuotes = false;
        bool hasContent = false;
        char[] singleChar = new char[1];
        int pendingChar = -1;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int next;
            if (pendingChar >= 0)
            {
                next = pendingChar;
                pendingChar = -1;
            }
            else
            {
                int read = await reader.ReadAsync(singleChar.AsMemory(), cancellationToken).ConfigureAwait(false);
                next = read == 0 ? -1 : singleChar[0];
            }

            if (next < 0)
            {
                if (!hasContent && fields.Count == 0 && field.Length == 0)
                {
                    return null;
                }

                fields.Add(field.ToString());
                return fields;
            }

            char ch = (char)next;
            hasContent = true;

            if (inQuotes)
            {
                if (ch == '"')
                {
                    int peekRead = await reader.ReadAsync(singleChar.AsMemory(), cancellationToken).ConfigureAwait(false);
                    if (peekRead > 0 && singleChar[0] == '"')
                    {
                        _ = field.Append('"');
                    }
                    else
                    {
                        inQuotes = false;
                        if (peekRead > 0)
                        {
                            pendingChar = singleChar[0];
                        }
                    }
                }
                else
                {
                    _ = field.Append(ch);
                }

                continue;
            }

            if (ch == '"' && field.Length == 0)
            {
                inQuotes = true;
            }
            else if (ch == ',')
            {
                fields.Add(field.ToString());
                _ = field.Clear();
            }
            else if (ch == '\r')
            {
                int peekRead = await reader.ReadAsync(singleChar.AsMemory(), cancellationToken).ConfigureAwait(false);
                if (peekRead > 0 && singleChar[0] != '\n')
                {
                    _ = singleChar[0];
                }

                fields.Add(field.ToString());
                return fields;
            }
            else if (ch == '\n')
            {
                fields.Add(field.ToString());
                return fields;
            }
            else
            {
                _ = field.Append(ch);
            }
        }
    }
}
