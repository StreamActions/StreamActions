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

using System.Text;

namespace StreamActions.Integrations.Tests.Common;

public sealed class BoundedRequestBodyReaderTests
{
    #region ReadAsync

    [Fact]
    [Trait("Member", "ReadAsync")]
    public async Task ReadAsync_WhenStreamIsNull_ThrowsArgumentNullException()
    {
        Func<Task> action = () => BoundedRequestBodyReader.ReadAsync(null!, cancellationToken: TestContext.Current.CancellationToken);

        _ = await action.Should().ThrowAsync<ArgumentNullException>()
            .WithParameterName("stream");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-1024)]
    [Trait("Member", "ReadAsync")]
    public async Task ReadAsync_WhenMaxBytesIsNotPositive_ThrowsArgumentOutOfRangeException(int maxBytes)
    {
        Func<Task> action = async () =>
        {
            await using MemoryStream stream = new([]);
            _ = await BoundedRequestBodyReader.ReadAsync(stream, maxBytes, TestContext.Current.CancellationToken);
        };

        _ = await action.Should().ThrowAsync<ArgumentOutOfRangeException>()
            .WithParameterName(nameof(maxBytes));
    }

    [Fact]
    [Trait("Member", "ReadAsync")]
    public async Task ReadAsync_WhenStreamIsEmpty_ReturnsEmptySuccessResult()
    {
        await using MemoryStream stream = new([]);

        BoundedRequestBodyResult result = await BoundedRequestBodyReader.ReadAsync(stream, cancellationToken: TestContext.Current.CancellationToken);

        _ = result.IsTooLarge.Should().BeFalse();
        _ = result.RawBytes.IsEmpty.Should().BeTrue();
        _ = result.RawText.Should().BeEmpty();
    }

    [Fact]
    [Trait("Member", "ReadAsync")]
    public async Task ReadAsync_WhenPayloadMatchesExactLimit_ReturnsExactBytesAndText()
    {
        byte[] payload = Encoding.UTF8.GetBytes("{\"exact\":true}");
        await using MemoryStream stream = new(payload);

        BoundedRequestBodyResult result = await BoundedRequestBodyReader.ReadAsync(
            stream,
            maxBytes: payload.Length,
            cancellationToken: TestContext.Current.CancellationToken);

        _ = result.IsTooLarge.Should().BeFalse();
        _ = result.RawBytes.ToArray().Should().Equal(payload);
        _ = result.RawText.Should().Be("{\"exact\":true}");
    }

    [Fact]
    [Trait("Member", "ReadAsync")]
    public async Task ReadAsync_WhenPayloadExceedsLimitByOneByte_ReturnsTooLarge()
    {
        byte[] payload = Encoding.UTF8.GetBytes("12345678901");
        await using MemoryStream stream = new(payload);

        BoundedRequestBodyResult result = await BoundedRequestBodyReader.ReadAsync(
            stream,
            maxBytes: 10,
            cancellationToken: TestContext.Current.CancellationToken);

        _ = result.IsTooLarge.Should().BeTrue();
        _ = result.RawBytes.IsEmpty.Should().BeTrue();
        _ = result.RawText.Should().BeEmpty();
    }

    [Fact]
    [Trait("Member", "ReadAsync")]
    public async Task ReadAsync_WhenMultiChunkStreamMatchesLimit_ReassemblesAllChunks()
    {
        byte[] payload = [.. Enumerable.Range(0, 40_000).Select(index => (byte)('a' + (index % 26)))];
        await using ChunkedReadStream stream = new(payload, maxChunkBytes: 3_000);

        BoundedRequestBodyResult result = await BoundedRequestBodyReader.ReadAsync(
            stream,
            maxBytes: payload.Length,
            cancellationToken: TestContext.Current.CancellationToken);

        _ = result.IsTooLarge.Should().BeFalse();
        _ = result.RawBytes.ToArray().Should().Equal(payload);
        _ = result.RawText.Should().Be(Encoding.UTF8.GetString(payload));
    }

    [Fact]
    [Trait("Member", "ReadAsync")]
    public async Task ReadAsync_WhenMultiChunkStreamExceedsLimit_ReturnsTooLargeWithoutReadingRemainder()
    {
        byte[] payload = new byte[100_000];
        await using ChunkedReadStream stream = new(payload, maxChunkBytes: 777);

        BoundedRequestBodyResult result = await BoundedRequestBodyReader.ReadAsync(
            stream,
            maxBytes: 5_000,
            cancellationToken: TestContext.Current.CancellationToken);

        _ = result.IsTooLarge.Should().BeTrue();
        _ = result.RawBytes.IsEmpty.Should().BeTrue();
        _ = stream.TotalBytesRead.Should().BeLessThanOrEqualTo(5_001);
    }

    #endregion

    private sealed class ChunkedReadStream(byte[] data, int maxChunkBytes) : Stream
    {
        public int TotalBytesRead { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => this.TotalBytesRead;
            set => throw new NotSupportedException();
        }

        public override void Flush() => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count)
        {
            int remaining = data.Length - this.TotalBytesRead;
            if (remaining <= 0)
            {
                return 0;
            }

            int toCopy = Math.Min(Math.Min(count, maxChunkBytes), remaining);
            data.AsSpan(this.TotalBytesRead, toCopy).CopyTo(buffer.AsSpan(offset, toCopy));
            this.TotalBytesRead += toCopy;
            return toCopy;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            int remaining = data.Length - this.TotalBytesRead;
            if (remaining <= 0)
            {
                return ValueTask.FromResult(0);
            }

            int toCopy = Math.Min(Math.Min(buffer.Length, maxChunkBytes), remaining);
            data.AsSpan(this.TotalBytesRead, toCopy).CopyTo(buffer.Span);
            this.TotalBytesRead += toCopy;
            return ValueTask.FromResult(toCopy);
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
