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

namespace StreamActions.Core.Migration.Readers;

/// <summary>
/// Wraps a readable stream (such as a decompression stream) and throws <see cref="InvalidDataException"/>
/// as soon as cumulative bytes read exceed a configured maximum byte limit.
/// </summary>
public sealed class BoundedDecompressionStream : Stream
{
    /// <summary>
    /// Default maximum number of decompressed bytes permitted (64 MiB).
    /// </summary>
    public const long DefaultMaxDecompressedBytes = BotMigrationRequest.DefaultMaxDecompressedBytes;

    /// <summary>
    /// The wrapped inner stream being read.
    /// </summary>
    private readonly Stream _innerStream;

    /// <summary>
    /// Whether <see cref="_innerStream"/> remains open when this wrapper is disposed.
    /// </summary>
    private readonly bool _leaveOpen;

    /// <summary>
    /// Tracks whether this stream has been disposed.
    /// </summary>
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="BoundedDecompressionStream"/> class.
    /// </summary>
    /// <param name="innerStream">The readable inner stream to bound.</param>
    /// <param name="maxDecompressedBytes">Maximum allowed bytes read from <paramref name="innerStream"/>; defaults to 64 MiB.</param>
    /// <param name="leaveOpen"><see langword="true"/> to leave <paramref name="innerStream"/> open on disposal; otherwise, <see langword="false"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="innerStream"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="innerStream"/> is not readable.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxDecompressedBytes"/> is not positive.</exception>
    public BoundedDecompressionStream(
        Stream innerStream,
        long maxDecompressedBytes = DefaultMaxDecompressedBytes,
        bool leaveOpen = false)
    {
        ArgumentNullException.ThrowIfNull(innerStream);

        if (!innerStream.CanRead)
        {
            throw new ArgumentException("Inner stream must be readable.", nameof(innerStream));
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxDecompressedBytes);

        this._innerStream = innerStream;
        this.MaxDecompressedBytes = maxDecompressedBytes;
        this._leaveOpen = leaveOpen;
    }

    /// <summary>
    /// Gets the maximum cumulative number of bytes permitted.
    /// </summary>
    public long MaxDecompressedBytes { get; }

    /// <summary>
    /// Gets the total number of bytes read so far.
    /// </summary>
    public long TotalBytesRead { get; private set; }

    /// <inheritdoc/>
    public override bool CanRead => !this._disposed && this._innerStream.CanRead;

    /// <inheritdoc/>
    public override bool CanSeek => false;

    /// <inheritdoc/>
    public override bool CanWrite => false;

    /// <inheritdoc/>
    public override long Length => throw new NotSupportedException();

    /// <inheritdoc/>
    public override long Position
    {
        get => this.TotalBytesRead;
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
        ObjectDisposedException.ThrowIf(this._disposed, this);

        int bytesRead = this._innerStream.Read(buffer, offset, count);
        this.AccountBytesRead(bytesRead);
        return bytesRead;
    }

    /// <inheritdoc/>
    public override int Read(Span<byte> buffer)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        int bytesRead = this._innerStream.Read(buffer);
        this.AccountBytesRead(bytesRead);
        return bytesRead;
    }

    /// <inheritdoc/>
    public override async Task<int> ReadAsync(
        byte[] buffer,
        int offset,
        int count,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        ObjectDisposedException.ThrowIf(this._disposed, this);

        int bytesRead = await this._innerStream.ReadAsync(buffer.AsMemory(offset, count), cancellationToken).ConfigureAwait(false);
        this.AccountBytesRead(bytesRead);
        return bytesRead;
    }

    /// <inheritdoc/>
    public override async ValueTask<int> ReadAsync(
        Memory<byte> buffer,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        int bytesRead = await this._innerStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        this.AccountBytesRead(bytesRead);
        return bytesRead;
    }

    /// <inheritdoc/>
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    /// <inheritdoc/>
    public override void SetLength(long value) => throw new NotSupportedException();

    /// <inheritdoc/>
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (!this._disposed)
        {
            this._disposed = true;
            if (disposing && !this._leaveOpen)
            {
                this._innerStream.Dispose();
            }
        }

        base.Dispose(disposing);
    }

    /// <inheritdoc/>
    public override async ValueTask DisposeAsync()
    {
        if (!this._disposed)
        {
            this._disposed = true;
            if (!this._leaveOpen)
            {
                await this._innerStream.DisposeAsync().ConfigureAwait(false);
            }
        }

        await base.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Adds <paramref name="bytesRead"/> to the running total and throws <see cref="InvalidDataException"/> if the cap is exceeded.
    /// </summary>
    /// <param name="bytesRead">Number of bytes returned by the latest read operation.</param>
    /// <exception cref="InvalidDataException">Cumulative bytes read exceeded <see cref="MaxDecompressedBytes"/>.</exception>
    private void AccountBytesRead(int bytesRead)
    {
        if (bytesRead <= 0)
        {
            return;
        }

        if (bytesRead > this.MaxDecompressedBytes - this.TotalBytesRead)
        {
            throw new InvalidDataException(
                $"Decompressed stream exceeded the maximum permitted size of {this.MaxDecompressedBytes} bytes.");
        }

        this.TotalBytesRead += bytesRead;
    }
}
