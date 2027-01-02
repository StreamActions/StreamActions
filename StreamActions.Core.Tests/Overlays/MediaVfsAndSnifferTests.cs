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

using FluentAssertions;
using Microsoft.Extensions.Options;
using StreamActions.Core.Configuration;
using StreamActions.Core.Overlays;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace StreamActions.Core.Tests.Overlays;

/// <summary>
/// Unit tests for <see cref="MediaVfsPathNormalizer"/>, <see cref="MediaFormatSniffer"/>,
/// <see cref="LocalFileSystemMediaBlobStore"/>, and <see cref="WorkspaceResourceQuotas"/> overlay limits.
/// </summary>
public sealed class MediaVfsAndSnifferTests
{
    #region NormalizeVfsPath

    /// <summary>
    /// Verifies that valid VFS paths are normalized with forward slashes and no leading slash.
    /// </summary>
    /// <param name="input">Raw VFS path input.</param>
    /// <param name="expected">Expected normalized VFS path.</param>
    [Theory]
    [Trait("Member", "NormalizeVfsPath")]
    [InlineData("follow.png", "follow.png")]
    [InlineData("/alerts/follow.png", "alerts/follow.png")]
    [InlineData("///alerts/sub/ding.mp3", "alerts/sub/ding.mp3")]
    [InlineData(@"alerts\sub\ding.mp3", "alerts/sub/ding.mp3")]
    [InlineData("  /fonts/custom.woff2  ", "fonts/custom.woff2")]
    public void NormalizeVfsPathWithValidInputsNormalizesCorrectly(string input, string expected)
    {
        string actual = MediaVfsPathNormalizer.NormalizeVfsPath(input);

        _ = actual.Should().Be(expected);
    }

    /// <summary>
    /// Verifies that traversal, drive prefixes, null bytes, control chars, empty segments, and overlong paths are rejected.
    /// </summary>
    /// <param name="invalidInput">The invalid VFS path input.</param>
    [Theory]
    [Trait("Member", "NormalizeVfsPath")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("/")]
    [InlineData("../secret.png")]
    [InlineData("alerts/../secret.png")]
    [InlineData(@"..\secret.png")]
    [InlineData(@"alerts\..\secret.png")]
    [InlineData("./alert.png")]
    [InlineData("alerts//follow.png")]
    [InlineData("alerts/follow.png/")]
    [InlineData(@"C:\Windows\win.ini")]
    [InlineData("C:/test.png")]
    [InlineData("/C:/test.png")]
    [InlineData(@"\\server\share\file.png")]
    [InlineData("alerts/evil\0.png")]
    [InlineData("alerts/evil\n.png")]
    public void NormalizeVfsPathWithUnsafeInputsThrowsArgumentException(string? invalidInput)
    {
        Action act = () => MediaVfsPathNormalizer.NormalizeVfsPath(invalidInput);

        _ = act.Should().Throw<ArgumentException>();
    }

    /// <summary>
    /// Verifies that VFS paths exceeding 256 characters are rejected.
    /// </summary>
    [Fact]
    [Trait("Member", "NormalizeVfsPath")]
    public void NormalizeVfsPathWhenExceedingMaxLengthThrowsArgumentException()
    {
        string overlong = new string('a', 253) + ".png";

        Action act = () => MediaVfsPathNormalizer.NormalizeVfsPath(overlong);

        _ = act.Should().Throw<ArgumentException>();
    }

    #endregion

    #region Sniff

    /// <summary>
    /// Verifies all 13 Chromium-safe media formats pass strict magic-byte validation.
    /// </summary>
    /// <param name="formatId">Format identifier.</param>
    /// <param name="declaredMime">Declared MIME type.</param>
    /// <param name="expectedMime">Expected canonical detected MIME type.</param>
    [Theory]
    [Trait("Member", "Sniff")]
    [InlineData("png", "image/png", "image/png")]
    [InlineData("jpeg", "image/jpeg", "image/jpeg")]
    [InlineData("webp", "image/webp", "image/webp")]
    [InlineData("gif", "image/gif", "image/gif")]
    [InlineData("avif", "image/avif", "image/avif")]
    [InlineData("webm-video", "video/webm", "video/webm")]
    [InlineData("webm-audio", "audio/webm", "audio/webm")]
    [InlineData("mp4", "video/mp4", "video/mp4")]
    [InlineData("mp3-id3", "audio/mpeg", "audio/mpeg")]
    [InlineData("mp3-frame", "audio/mpeg", "audio/mpeg")]
    [InlineData("ogg", "audio/ogg", "audio/ogg")]
    [InlineData("wav", "audio/wav", "audio/wav")]
    [InlineData("m4a", "audio/mp4", "audio/mp4")]
    [InlineData("flac", "audio/flac", "audio/flac")]
    [InlineData("woff2", "font/woff2", "font/woff2")]
    public void SniffWithAllowedChromiumSafeFormatsSucceeds(
        string formatId,
        string declaredMime,
        string expectedMime)
    {
        byte[] payload = BuildSampleHeader(formatId);

        MediaSniffResult result = MediaFormatSniffer.Sniff(payload, declaredMime);

        _ = result.IsValid.Should().BeTrue();
        _ = result.MimeType.Should().Be(expectedMime);
    }

    /// <summary>
    /// Verifies image dimension extraction for PNG, JPEG, GIF, and WebP.
    /// </summary>
    [Fact]
    [Trait("Member", "Sniff")]
    public void SniffWithImageHeadersExtractsDimensions()
    {
        MediaSniffResult png = MediaFormatSniffer.Sniff(BuildSampleHeader("png"), "image/png");
        MediaSniffResult jpeg = MediaFormatSniffer.Sniff(BuildSampleHeader("jpeg"), "image/jpeg");
        MediaSniffResult gif = MediaFormatSniffer.Sniff(BuildSampleHeader("gif"), "image/gif");
        MediaSniffResult webp = MediaFormatSniffer.Sniff(BuildSampleHeader("webp"), "image/webp");

        _ = (png.Width, png.Height).Should().Be((320, 180));
        _ = (jpeg.Width, jpeg.Height).Should().Be((640, 480));
        _ = (gif.Width, gif.Height).Should().Be((128, 96));
        _ = (webp.Width, webp.Height).Should().Be((512, 256));
    }

    /// <summary>
    /// Verifies raw SVG (including XML/UTF-8 BOM variants), HTML, JavaScript, and spoofed MIME types are rejected.
    /// </summary>
    /// <param name="payload">Raw byte payload.</param>
    /// <param name="declaredMime">Declared Content-Type.</param>
    [Theory]
    [Trait("Member", "Sniff")]
    [MemberData(nameof(GetRejectedPayloads))]
    public void SniffWithUnsafeOrSpoofedPayloadsReturnsInvalid(byte[] payload, string? declaredMime)
    {
        MediaSniffResult result = MediaFormatSniffer.Sniff(payload, declaredMime);

        _ = result.IsValid.Should().BeFalse();
        _ = result.MimeType.Should().BeNull();
    }

    /// <summary>
    /// Provides invalid and spoofed media payloads for <see cref="SniffWithUnsafeOrSpoofedPayloadsReturnsInvalid"/>.
    /// </summary>
    /// <returns>Test cases of byte payload and declared MIME type.</returns>
    public static TheoryData<byte[], string?> GetRejectedPayloads()
    {
        byte[] png = BuildSampleHeader("png");
        byte[] woff2 = BuildSampleHeader("woff2");
        byte[] svgBom = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"></svg>")];

        return new TheoryData<byte[], string?>
        {
            { Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>"), "image/svg+xml" },
            { Encoding.UTF8.GetBytes("<?xml version=\"1.0\"?><svg></svg>"), "image/png" },
            { svgBom, "image/png" },
            { Encoding.UTF8.GetBytes("   \n<svg></svg>"), null },
            { Encoding.UTF8.GetBytes("<!DOCTYPE html><html><script>alert(1)</script></html>"), "text/html" },
            { Encoding.UTF8.GetBytes("console.log('xss');"), "application/javascript" },
            { png, "image/svg+xml" },
            { png, "text/html" },
            { png, "image/jpeg" },
            { woff2, "application/javascript" },
        };
    }

    #endregion

    #region WriteIfMissingAsync

    /// <summary>
    /// Verifies content-addressed storage, deduplication, reading, deletion, and path traversal rejection.
    /// </summary>
    [Fact]
    [Trait("Member", "WriteIfMissingAsync")]
    public async Task LocalFileSystemMediaBlobStoreDeduplicatesAndRejectsTraversal()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempRoot = Path.Combine(Path.GetTempPath(), $"sa-blobstore-test-{Guid.NewGuid():N}");
        try
        {
            BootstrapOptions bootstrap = new()
            {
                Paths = new PathBootstrapOptions { DataDir = tempRoot },
            };
            LocalFileSystemMediaBlobStore store = new(Options.Create(bootstrap));
            Guid workspaceId = Guid.CreateVersion7();

            byte[] content = BuildSampleHeader("png");
            string sha256 = Convert.ToHexStringLower(SHA256.HashData(content));

            MemoryStream first = new(content);
            await using (first.ConfigureAwait(true))
            {
                await store.WriteIfMissingAsync(workspaceId, sha256, first, ct).ConfigureAwait(true);
            }

            // Second write with same digest deduplicates without error.
            MemoryStream duplicate = new(content);
            await using (duplicate.ConfigureAwait(true))
            {
                await store.WriteIfMissingAsync(workspaceId, sha256, duplicate, ct).ConfigureAwait(true);
            }

            bool exists = await store.ExistsAsync(workspaceId, sha256, ct).ConfigureAwait(true);
            _ = exists.Should().BeTrue();

            Stream? readStream = await store.OpenReadAsync(workspaceId, sha256, ct).ConfigureAwait(true);
            _ = readStream.Should().NotBeNull();
            await using (readStream.ConfigureAwait(true))
            {
                using MemoryStream copy = new();
                await readStream.CopyToAsync(copy, ct).ConfigureAwait(true);
                _ = copy.ToArray().Should().Equal(content);
            }

            bool deleted = await store.DeleteIfUnusedAsync(workspaceId, sha256, ct).ConfigureAwait(true);
            _ = deleted.Should().BeTrue();
            _ = (await store.ExistsAsync(workspaceId, sha256, ct).ConfigureAwait(true)).Should().BeFalse();

            Func<Task> traversalWrite = async () =>
            {
                MemoryStream ms = new(content);
                await using (ms.ConfigureAwait(true))
                {
                    await store.WriteIfMissingAsync(workspaceId, "../escape", ms, ct).ConfigureAwait(true);
                }
            };
            _ = await traversalWrite.Should().ThrowAsync<ArgumentException>().ConfigureAwait(true);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    #endregion

    #region ResolveEffective

    /// <summary>
    /// Verifies default baseline values and MAX resolution for the overlay/media/queue Tier-1 quotas.
    /// </summary>
    [Fact]
    [Trait("Member", "ResolveEffective")]
    public void WorkspaceResourceQuotasResolveEffectiveAppliesMaxAcrossMediaAndOverlayLimits()
    {
        WorkspaceResourceQuotas baseline = WorkspaceResourceQuotas.DefaultBaseline;
        _ = baseline.EffectiveMaxMediaFileSizeBytes.Should().Be(15L * 1024L * 1024L);
        _ = baseline.EffectiveMaxWorkspaceMediaStorageBytes.Should().Be(250L * 1024L * 1024L);
        _ = baseline.EffectiveMaxOverlaysPerWorkspace.Should().Be(25);
        _ = baseline.EffectiveMaxComponentsPerOverlay.Should().Be(100);
        _ = baseline.EffectiveMaxQueuedAnnouncementsPerWorkspace.Should().Be(250);

        WorkspaceResourceQuotas resolved = WorkspaceResourceQuotas.ResolveEffective(
        [
            new WorkspaceResourceQuotas(
                MaxMediaFileSizeBytes: 10L * 1024L * 1024L,
                MaxWorkspaceMediaStorageBytes: 100L * 1024L * 1024L,
                MaxOverlaysPerWorkspace: 10,
                MaxComponentsPerOverlay: 50,
                MaxQueuedAnnouncementsPerWorkspace: 120),
            new WorkspaceResourceQuotas(
                MaxMediaFileSizeBytes: 40L * 1024L * 1024L,
                MaxOverlaysPerWorkspace: 60),
        ]);

        _ = resolved.EffectiveMaxMediaFileSizeBytes.Should().Be(40L * 1024L * 1024L);
        _ = resolved.EffectiveMaxWorkspaceMediaStorageBytes.Should().Be(100L * 1024L * 1024L);
        _ = resolved.EffectiveMaxOverlaysPerWorkspace.Should().Be(60);
        _ = resolved.EffectiveMaxComponentsPerOverlay.Should().Be(50);
        _ = resolved.EffectiveMaxQueuedAnnouncementsPerWorkspace.Should().Be(120);
    }

    #endregion

    /// <summary>
    /// Constructs minimal valid binary headers for each of the 13 supported Chromium-safe media formats.
    /// </summary>
    /// <param name="formatId">The test format identifier.</param>
    /// <returns>The header bytes.</returns>
    private static byte[] BuildSampleHeader(string formatId)
    {
        switch (formatId)
        {
            case "png":
                {
                    byte[] bytes = new byte[32];
                    byte[] sig = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
                    sig.CopyTo(bytes, 0);
                    BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(8, 4), 13);
                    "IHDR"u8.CopyTo(bytes.AsSpan(12, 4));
                    BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(16, 4), 320);
                    BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(20, 4), 180);
                    return bytes;
                }

            case "jpeg":
                {
                    byte[] bytes = new byte[16];
                    bytes[0] = 0xFF;
                    bytes[1] = 0xD8;
                    bytes[2] = 0xFF;
                    bytes[3] = 0xC0;
                    BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(4, 2), 11);
                    bytes[6] = 8;
                    BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(7, 2), 480);
                    BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(9, 2), 640);
                    return bytes;
                }

            case "webp":
                {
                    byte[] bytes = new byte[32];
                    "RIFF"u8.CopyTo(bytes.AsSpan(0, 4));
                    BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4, 4), 24);
                    "WEBP"u8.CopyTo(bytes.AsSpan(8, 4));
                    "VP8X"u8.CopyTo(bytes.AsSpan(12, 4));
                    int wMinusOne = 512 - 1;
                    int hMinusOne = 256 - 1;
                    bytes[24] = (byte)(wMinusOne & 0xFF);
                    bytes[25] = (byte)((wMinusOne >> 8) & 0xFF);
                    bytes[26] = (byte)((wMinusOne >> 16) & 0xFF);
                    bytes[27] = (byte)(hMinusOne & 0xFF);
                    bytes[28] = (byte)((hMinusOne >> 8) & 0xFF);
                    bytes[29] = (byte)((hMinusOne >> 16) & 0xFF);
                    return bytes;
                }

            case "gif":
                {
                    byte[] bytes = new byte[16];
                    "GIF89a"u8.CopyTo(bytes.AsSpan(0, 6));
                    BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(6, 2), 128);
                    BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(8, 2), 96);
                    return bytes;
                }

            case "avif":
                {
                    byte[] bytes = new byte[24];
                    BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(0, 4), 24);
                    "ftypavif"u8.CopyTo(bytes.AsSpan(4, 8));
                    "mif1avif"u8.CopyTo(bytes.AsSpan(16, 8));
                    return bytes;
                }

            case "webm-video":
            case "webm-audio":
                {
                    byte[] bytes = new byte[32];
                    bytes[0] = 0x1A;
                    bytes[1] = 0x45;
                    bytes[2] = 0xDF;
                    bytes[3] = 0xA3;
                    bytes[4] = 0x42;
                    bytes[5] = 0x82;
                    bytes[6] = 0x84;
                    "webm"u8.CopyTo(bytes.AsSpan(7, 4));
                    return bytes;
                }

            case "mp4":
                {
                    byte[] bytes = new byte[24];
                    BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(0, 4), 24);
                    "ftypisom"u8.CopyTo(bytes.AsSpan(4, 8));
                    "isommp42"u8.CopyTo(bytes.AsSpan(16, 8));
                    return bytes;
                }

            case "m4a":
                {
                    byte[] bytes = new byte[24];
                    BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(0, 4), 24);
                    "ftypM4A "u8.CopyTo(bytes.AsSpan(4, 8));
                    "M4A mp42"u8.CopyTo(bytes.AsSpan(16, 8));
                    return bytes;
                }

            case "mp3-id3":
                return [.. "ID3"u8, 0x04, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00];

            case "mp3-frame":
                return [0xFF, 0xFB, 0x90, 0x00, 0x00, 0x00];

            case "ogg":
                return [.. "OggS"u8, 0x00, 0x02, 0x00, 0x00];

            case "wav":
                return [.. "RIFF"u8, 0x24, 0x00, 0x00, 0x00, .. "WAVE"u8];

            case "flac":
                return [.. "fLaC"u8, 0x00, 0x00, 0x00, 0x22];

            case "woff2":
                return [.. "wOF2"u8, 0x00, 0x01, 0x00, 0x00];

            default:
                throw new ArgumentOutOfRangeException(nameof(formatId));
        }
    }
}
