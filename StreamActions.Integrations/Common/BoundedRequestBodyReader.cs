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

using System.Buffers;
using System.Text;

namespace StreamActions.Integrations.Common;

/// <summary>
/// Represents the outcome of reading an HTTP request body within a configured maximum byte limit.
/// </summary>
public sealed record BoundedRequestBodyResult
{
    /// <summary>
    /// Gets a value indicating whether the incoming stream exceeded the configured byte limit.
    /// </summary>
    public bool IsTooLarge { get; init; }

    /// <summary>
    /// Gets the raw request bytes when <see cref="IsTooLarge"/> is <see langword="false"/>; otherwise empty.
    /// </summary>
    public ReadOnlyMemory<byte> RawBytes { get; init; }

    /// <summary>
    /// Gets the UTF-8 decoded request text when <see cref="IsTooLarge"/> is <see langword="false"/>; otherwise empty.
    /// </summary>
    public string RawText { get; init; } = string.Empty;

    /// <summary>
    /// Creates a result representing an oversized payload.
    /// </summary>
    /// <returns>A <see cref="BoundedRequestBodyResult"/> with <see cref="IsTooLarge"/> set to <see langword="true"/>.</returns>
    public static BoundedRequestBodyResult TooLarge() => new()
    {
        IsTooLarge = true,
        RawBytes = ReadOnlyMemory<byte>.Empty,
        RawText = string.Empty
    };

    /// <summary>
    /// Creates a successful result from the exact buffered request bytes.
    /// </summary>
    /// <param name="rawBytes">The exact request payload bytes.</param>
    /// <returns>A <see cref="BoundedRequestBodyResult"/> containing the raw bytes and decoded UTF-8 text.</returns>
    public static BoundedRequestBodyResult Success(byte[] rawBytes)
    {
        ArgumentNullException.ThrowIfNull(rawBytes);

        return new()
        {
            IsTooLarge = false,
            RawBytes = rawBytes,
            RawText = rawBytes.Length == 0 ? string.Empty : Encoding.UTF8.GetString(rawBytes)
        };
    }
}

/// <summary>
/// Reads request streams using pooled buffers while enforcing a strict maximum payload size.
/// </summary>
public static class BoundedRequestBodyReader
{
    /// <summary>
    /// Gets the default maximum request body size in bytes (256 KiB).
    /// </summary>
    public const int DefaultMaxBytes = 256 * 1024;

    /// <summary>
    /// The maximum chunk size rented per read iteration from <see cref="ArrayPool{T}.Shared"/>.
    /// </summary>
    private const int _readChunkSize = 16 * 1024;

    /// <summary>
    /// Reads <paramref name="stream"/> into memory up to <paramref name="maxBytes"/> without buffering unbounded input.
    /// </summary>
    /// <param name="stream">The readable input stream.</param>
    /// <param name="maxBytes">The maximum permitted payload size in bytes. Defaults to <see cref="DefaultMaxBytes"/>.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous read.</param>
    /// <returns>
    /// A <see cref="BoundedRequestBodyResult"/> indicating either overflow (<see cref="BoundedRequestBodyResult.IsTooLarge"/>)
    /// so callers can respond with HTTP 413 Payload Too Large, or the exact buffered bytes and UTF-8 text.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="stream"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maxBytes"/> is zero or negative.</exception>
    public static async Task<BoundedRequestBodyResult> ReadAsync(
        Stream stream,
        int maxBytes = DefaultMaxBytes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);

        byte[] chunkBuffer = ArrayPool<byte>.Shared.Rent(Math.Min(_readChunkSize, maxBytes));
        byte[]? assembledBuffer = null;
        int totalBytes = 0;

        try
        {
            while (true)
            {
                int remaining = maxBytes - totalBytes;
                int bytesToRequest = remaining > 0 ? Math.Min(chunkBuffer.Length, remaining) : 1;
                int bytesRead = await stream.ReadAsync(chunkBuffer.AsMemory(0, bytesToRequest), cancellationToken).ConfigureAwait(false);

                if (bytesRead == 0)
                {
                    if (totalBytes == 0)
                    {
                        return BoundedRequestBodyResult.Success([]);
                    }

                    byte[] exact = new byte[totalBytes];
                    assembledBuffer.AsSpan(0, totalBytes).CopyTo(exact);
                    return BoundedRequestBodyResult.Success(exact);
                }

                if (remaining == 0)
                {
                    return BoundedRequestBodyResult.TooLarge();
                }

                int requiredCapacity = totalBytes + bytesRead;
                if (assembledBuffer is null)
                {
                    int initialSize = Math.Min(maxBytes, Math.Max(_readChunkSize, requiredCapacity));
                    assembledBuffer = ArrayPool<byte>.Shared.Rent(initialSize);
                }
                else if (assembledBuffer.Length < requiredCapacity)
                {
                    int doubledSize = assembledBuffer.Length > maxBytes / 2 ? maxBytes : assembledBuffer.Length * 2;
                    int newSize = Math.Min(maxBytes, Math.Max(doubledSize, requiredCapacity));
                    byte[] grown = ArrayPool<byte>.Shared.Rent(newSize);
                    assembledBuffer.AsSpan(0, totalBytes).CopyTo(grown);
                    ArrayPool<byte>.Shared.Return(assembledBuffer, clearArray: true);
                    assembledBuffer = grown;
                }

                chunkBuffer.AsSpan(0, bytesRead).CopyTo(assembledBuffer.AsSpan(totalBytes));
                totalBytes = requiredCapacity;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunkBuffer, clearArray: true);
            if (assembledBuffer is not null)
            {
                ArrayPool<byte>.Shared.Return(assembledBuffer, clearArray: true);
            }
        }
    }
}
