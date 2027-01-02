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

using Microsoft.AspNetCore.Http;
using System.Buffers;
using System.Text;

namespace StreamActions.Web.Security;

/// <summary>
/// Reads HTTP request bodies as UTF-8 text while enforcing a strict maximum byte limit to prevent unbounded allocations.
/// </summary>
internal static class BoundedHttpBodyReader
{
    /// <summary>
    /// Default chunk size rented from <see cref="ArrayPool{T}.Shared"/> during bounded reads.
    /// </summary>
    private const int _chunkSizeBytes = 16 * 1024;

    /// <summary>
    /// Attempts to read the body of <paramref name="request"/> as UTF-8 text without exceeding <paramref name="maxBytes"/>.
    /// </summary>
    /// <param name="request">The incoming HTTP request.</param>
    /// <param name="maxBytes">The maximum permitted body size in bytes.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>
    /// A tuple where <c>TooLarge</c> is <see langword="true"/> if the request body exceeds <paramref name="maxBytes"/>;
    /// otherwise <c>Text</c> contains the decoded UTF-8 body string.
    /// </returns>
    public static async ValueTask<(bool TooLarge, string Text)> ReadUtf8Async(
        HttpRequest request,
        int maxBytes,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);

        if (request.ContentLength is long contentLength && contentLength > maxBytes)
        {
            return (true, string.Empty);
        }

        byte[] buffer = ArrayPool<byte>.Shared.Rent(_chunkSizeBytes);
        try
        {
            int initialCapacity = request.ContentLength is long length and > 0
                ? (int)Math.Min(length, maxBytes)
                : 0;
            using MemoryStream stream = initialCapacity > 0 ? new(initialCapacity) : new();

            int totalRead = 0;
            while (true)
            {
                int remainingAllowed = maxBytes - totalRead;
                int bytesToRead = Math.Min(buffer.Length, remainingAllowed + 1);
                int bytesRead = await request.Body
                    .ReadAsync(buffer.AsMemory(0, bytesToRead), cancellationToken)
                    .ConfigureAwait(false);
                if (bytesRead == 0)
                {
                    break;
                }

                totalRead += bytesRead;
                if (totalRead > maxBytes)
                {
                    return (true, string.Empty);
                }

                await stream.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken).ConfigureAwait(false);
            }

            if (stream.Length == 0)
            {
                return (false, string.Empty);
            }

            string text = stream.TryGetBuffer(out ArraySegment<byte> segment)
                ? Encoding.UTF8.GetString(segment.Array!, segment.Offset, segment.Count)
                : Encoding.UTF8.GetString(stream.ToArray());
            return (false, text);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
