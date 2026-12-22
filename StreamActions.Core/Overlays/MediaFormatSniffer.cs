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

using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace StreamActions.Core.Overlays;

/// <summary>
/// Result of inspecting a media file header using strict server-side magic-byte validation.
/// </summary>
/// <param name="IsValid">Whether the payload matched an allowed Chromium-safe media format and declared MIME check.</param>
/// <param name="MimeType">The canonical server-sniffed MIME type when valid; otherwise <see langword="null"/>.</param>
/// <param name="Width">The parsed pixel width for supported image formats when available.</param>
/// <param name="Height">The parsed pixel height for supported image formats when available.</param>
/// <param name="FailureReason">The human-readable rejection reason when invalid.</param>
public sealed record MediaSniffResult(
    bool IsValid,
    string? MimeType,
    int? Width = null,
    int? Height = null,
    string? FailureReason = null);

/// <summary>
/// Strict server-side magic-byte and container header validator for uploaded workspace media assets.
/// </summary>
public static class MediaFormatSniffer
{
    /// <summary>
    /// Canonical Chromium-safe MIME types permitted by the media VFS allowlist.
    /// </summary>
    public static IReadOnlySet<string> AllowedMimeTypes { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "image/png",
        "image/jpeg",
        "image/webp",
        "image/gif",
        "image/avif",
        "video/webm",
        "audio/webm",
        "video/mp4",
        "audio/mpeg",
        "audio/ogg",
        "audio/wav",
        "audio/mp4",
        "audio/flac",
        "font/woff2",
    };

    /// <summary>
    /// Maximum header prefix length read when sniffing format signatures and image dimensions.
    /// </summary>
    private const int _maxHeaderInspectBytes = 64 * 1024;

    /// <summary>
    /// Sniffs and validates a media stream header against the Chromium-safe format allowlist.
    /// </summary>
    /// <param name="stream">The readable media stream positioned at byte 0.</param>
    /// <param name="declaredMimeType">Optional client-declared Content-Type used to detect MIME spoofing.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="MediaSniffResult"/> describing validity, canonical MIME type, and optional dimensions.</returns>
    public static async ValueTask<MediaSniffResult> SniffAsync(
        Stream stream,
        string? declaredMimeType = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);

        byte[] buffer = new byte[_maxHeaderInspectBytes];
        int totalRead = 0;
        while (totalRead < buffer.Length)
        {
            int bytesRead = await stream.ReadAsync(buffer.AsMemory(totalRead, buffer.Length - totalRead), cancellationToken).ConfigureAwait(false);
            if (bytesRead == 0)
            {
                break;
            }

            totalRead += bytesRead;
        }

        return Sniff(buffer.AsSpan(0, totalRead), declaredMimeType);
    }

    /// <summary>
    /// Sniffs and validates a media header span against the Chromium-safe format allowlist.
    /// </summary>
    /// <param name="headerBytes">The leading bytes of the media file.</param>
    /// <param name="declaredMimeType">Optional client-declared Content-Type used to detect MIME spoofing.</param>
    /// <returns>A <see cref="MediaSniffResult"/> describing validity, canonical MIME type, and optional dimensions.</returns>
    public static MediaSniffResult Sniff(
        ReadOnlySpan<byte> headerBytes,
        string? declaredMimeType = null)
    {
        if (headerBytes.IsEmpty)
        {
            return new MediaSniffResult(false, null, FailureReason: "Media payload is empty.");
        }

        if (LooksLikeTextOrMarkup(headerBytes))
        {
            return new MediaSniffResult(false, null, FailureReason: "Text, XML/SVG, HTML, and script payloads are not permitted.");
        }

        string? normalizedDeclared = NormalizeDeclaredMime(declaredMimeType);
        if (!string.IsNullOrEmpty(normalizedDeclared)
            && !string.Equals(normalizedDeclared, "application/octet-stream", StringComparison.Ordinal)
            && !IsDeclaredMimeCompatibleWithAnyAllowed(normalizedDeclared))
        {
            return new MediaSniffResult(false, null, FailureReason: $"Declared MIME type '{normalizedDeclared}' is not permitted.");
        }

        MediaSniffResult detected = DetectFormat(headerBytes, normalizedDeclared);
        return !detected.IsValid || string.IsNullOrEmpty(detected.MimeType)
            ? detected
            : !string.IsNullOrEmpty(normalizedDeclared)
            && !string.Equals(normalizedDeclared, "application/octet-stream", StringComparison.Ordinal)
            && !AreMimeTypesCompatible(detected.MimeType, normalizedDeclared)
            ? new MediaSniffResult(
                false,
                null,
                FailureReason: $"Declared MIME type '{normalizedDeclared}' does not match detected format '{detected.MimeType}'.")
            : detected;
    }

    /// <summary>
    /// Detects one of the 13 allowed binary media formats from magic bytes and container headers.
    /// </summary>
    /// <param name="data">The header bytes.</param>
    /// <param name="normalizedDeclared">The normalized client-declared MIME type, if any.</param>
    /// <returns>The detected <see cref="MediaSniffResult"/>.</returns>
    private static MediaSniffResult DetectFormat(ReadOnlySpan<byte> data, string? normalizedDeclared)
    {
        // PNG: 89 50 4E 47 0D 0A 1A 0A
        if (data.Length >= 8
            && data[0] == 0x89
            && data[1] == 0x50
            && data[2] == 0x4E
            && data[3] == 0x47
            && data[4] == 0x0D
            && data[5] == 0x0A
            && data[6] == 0x1A
            && data[7] == 0x0A)
        {
            (int? width, int? height) = TryReadPngDimensions(data);
            return new MediaSniffResult(true, "image/png", width, height);
        }

        // JPEG: FF D8 FF
        if (data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF)
        {
            (int? width, int? height) = TryReadJpegDimensions(data);
            return new MediaSniffResult(true, "image/jpeg", width, height);
        }

        // GIF: GIF87a / GIF89a
        if (data.Length >= 6
            && data[0] == 'G'
            && data[1] == 'I'
            && data[2] == 'F'
            && data[3] == '8'
            && (data[4] == '7' || data[4] == '9')
            && data[5] == 'a')
        {
            (int? width, int? height) = TryReadGifDimensions(data);
            return new MediaSniffResult(true, "image/gif", width, height);
        }

        // RIFF containers: WebP or WAV
        if (data.Length >= 12
            && data[0] == 'R'
            && data[1] == 'I'
            && data[2] == 'F'
            && data[3] == 'F')
        {
            if (data[8] == 'W' && data[9] == 'E' && data[10] == 'B' && data[11] == 'P')
            {
                (int? width, int? height) = TryReadWebpDimensions(data);
                return new MediaSniffResult(true, "image/webp", width, height);
            }

            if (data[8] == 'W' && data[9] == 'A' && data[10] == 'V' && data[11] == 'E')
            {
                return new MediaSniffResult(true, "audio/wav");
            }
        }

        // WOFF2: wOF2
        if (data.Length >= 4 && data[0] == 'w' && data[1] == 'O' && data[2] == 'F' && data[3] == '2')
        {
            return new MediaSniffResult(true, "font/woff2");
        }

        // OGG: OggS + stream version 0x00
        if (data.Length >= 5
            && data[0] == 'O'
            && data[1] == 'g'
            && data[2] == 'g'
            && data[3] == 'S'
            && data[4] == 0x00)
        {
            return new MediaSniffResult(true, "audio/ogg");
        }

        // FLAC: fLaC
        if (data.Length >= 4 && data[0] == 'f' && data[1] == 'L' && data[2] == 'a' && data[3] == 'C')
        {
            return new MediaSniffResult(true, "audio/flac");
        }

        // WebM (EBML header 1A 45 DF A3 with DocType "webm")
        if (IsWebmHeader(data))
        {
            string webmMime = string.Equals(normalizedDeclared, "audio/webm", StringComparison.Ordinal)
                ? "audio/webm"
                : "video/webm";
            return new MediaSniffResult(true, webmMime);
        }

        // ISO BMFF (AVIF, MP4, M4A)
        if (TryDetectIsoBmff(data, normalizedDeclared, out string? bmffMime))
        {
            return new MediaSniffResult(true, bmffMime);
        }

        // MP3 (ID3v2 tag or MPEG audio frame sync)
        return IsMp3Header(data)
            ? new MediaSniffResult(true, "audio/mpeg")
            : new MediaSniffResult(false, null, FailureReason: "File magic bytes do not match an allowed media format.");
    }

    /// <summary>
    /// Rejects payloads that start with UTF-8 BOM, XML, SVG, HTML, or script markers.
    /// </summary>
    /// <param name="data">The leading bytes.</param>
    /// <returns><see langword="true"/> when text/markup markers are detected.</returns>
    private static bool LooksLikeTextOrMarkup(ReadOnlySpan<byte> data)
    {
        ReadOnlySpan<byte> span = data;
        if (span.Length >= 3 && span[0] == 0xEF && span[1] == 0xBB && span[2] == 0xBF)
        {
            span = span[3..];
        }

        int offset = 0;
        while (offset < span.Length && offset < 256 && (span[offset] == ' ' || span[offset] == '\t' || span[offset] == '\r' || span[offset] == '\n'))
        {
            offset++;
        }

        span = span[offset..];
        if (span.IsEmpty)
        {
            return true;
        }

        if (span[0] != '<')
        {
            return false;
        }

        int prefixLen = Math.Min(span.Length, 512);
        string prefix = Encoding.ASCII.GetString(span[..prefixLen]);
        return prefix.Contains("<svg", StringComparison.OrdinalIgnoreCase)
            || prefix.StartsWith("<?xml", StringComparison.OrdinalIgnoreCase)
            || prefix.StartsWith("<!doctype", StringComparison.OrdinalIgnoreCase)
            || prefix.StartsWith("<html", StringComparison.OrdinalIgnoreCase)
            || prefix.StartsWith("<script", StringComparison.OrdinalIgnoreCase)
            || prefix.StartsWith("<!--", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Checks for an EBML header containing a <c>webm</c> DocType.
    /// </summary>
    /// <param name="data">The header bytes.</param>
    /// <returns><see langword="true"/> if a WebM EBML header is detected.</returns>
    private static bool IsWebmHeader(ReadOnlySpan<byte> data)
    {
        if (data.Length < 16 || data[0] != 0x1A || data[1] != 0x45 || data[2] != 0xDF || data[3] != 0xA3)
        {
            return false;
        }

        int limit = Math.Min(data.Length, 128);
        ReadOnlySpan<byte> head = data[..limit];
        ReadOnlySpan<byte> webmDocType = "webm"u8;
        int docTypeIndex = head.IndexOf(webmDocType);
        return docTypeIndex >= 4;
    }

    /// <summary>
    /// Detects AVIF, MP4, or M4A inside an ISO Base Media File Format <c>ftyp</c> box.
    /// </summary>
    /// <param name="data">The header bytes.</param>
    /// <param name="normalizedDeclared">The normalized client-declared MIME type, if any.</param>
    /// <param name="mimeType">When matched, receives the detected MIME type.</param>
    /// <returns><see langword="true"/> when matched as AVIF, MP4, or M4A.</returns>
    private static bool TryDetectIsoBmff(
        ReadOnlySpan<byte> data,
        string? normalizedDeclared,
        out string? mimeType)
    {
        mimeType = null;
        if (data.Length < 12)
        {
            return false;
        }

        uint boxSize = BinaryPrimitives.ReadUInt32BigEndian(data[..4]);
        if (boxSize < 12 || boxSize > 4096 || data[4] != 'f' || data[5] != 't' || data[6] != 'y' || data[7] != 'p')
        {
            return false;
        }

        int inspectEnd = (int)Math.Min(boxSize, (uint)data.Length);
        ReadOnlySpan<byte> majorBrand = data.Slice(8, 4);

        if (MatchesFourCc(majorBrand, "avif"u8) || MatchesFourCc(majorBrand, "avis"u8) || ContainsBrand(data[16..inspectEnd], "avif"u8) || ContainsBrand(data[16..inspectEnd], "avis"u8))
        {
            mimeType = "image/avif";
            return true;
        }

        if (MatchesFourCc(majorBrand, "M4A "u8) || MatchesFourCc(majorBrand, "M4B "u8))
        {
            mimeType = "audio/mp4";
            return true;
        }

        bool hasMp4Brand = MatchesFourCc(majorBrand, "isom"u8)
            || MatchesFourCc(majorBrand, "iso2"u8)
            || MatchesFourCc(majorBrand, "iso3"u8)
            || MatchesFourCc(majorBrand, "iso4"u8)
            || MatchesFourCc(majorBrand, "iso5"u8)
            || MatchesFourCc(majorBrand, "iso6"u8)
            || MatchesFourCc(majorBrand, "mp41"u8)
            || MatchesFourCc(majorBrand, "mp42"u8)
            || MatchesFourCc(majorBrand, "avc1"u8)
            || MatchesFourCc(majorBrand, "M4V "u8)
            || MatchesFourCc(majorBrand, "dash"u8)
            || MatchesFourCc(majorBrand, "f4v "u8)
            || ContainsBrand(data[16..inspectEnd], "mp41"u8)
            || ContainsBrand(data[16..inspectEnd], "mp42"u8)
            || ContainsBrand(data[16..inspectEnd], "isom"u8);

        if (!hasMp4Brand)
        {
            return false;
        }

        if (ContainsBrand(data[16..inspectEnd], "M4A "u8)
            || string.Equals(normalizedDeclared, "audio/mp4", StringComparison.Ordinal))
        {
            mimeType = "audio/mp4";
            return true;
        }

        mimeType = "video/mp4";
        return true;
    }

    /// <summary>
    /// Checks whether a 4-byte slice matches a FourCC brand.
    /// </summary>
    /// <param name="slice">The 4-byte slice.</param>
    /// <param name="fourCc">The expected FourCC.</param>
    /// <returns><see langword="true"/> when equal.</returns>
    private static bool MatchesFourCc(ReadOnlySpan<byte> slice, ReadOnlySpan<byte> fourCc)
        => slice.Length == 4 && slice.SequenceEqual(fourCc);

    /// <summary>
    /// Searches the compatible-brands section of an <c>ftyp</c> box for a specific FourCC.
    /// </summary>
    /// <param name="compatibleBrands">The bytes after minor version in the <c>ftyp</c> box.</param>
    /// <param name="fourCc">The target FourCC.</param>
    /// <returns><see langword="true"/> when found.</returns>
    private static bool ContainsBrand(ReadOnlySpan<byte> compatibleBrands, ReadOnlySpan<byte> fourCc)
    {
        for (int offset = 0; offset + 4 <= compatibleBrands.Length; offset += 4)
        {
            if (compatibleBrands.Slice(offset, 4).SequenceEqual(fourCc))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Checks for an ID3v2 header or a valid MPEG audio frame sync header.
    /// </summary>
    /// <param name="data">The header bytes.</param>
    /// <returns><see langword="true"/> when an MP3 signature is detected.</returns>
    private static bool IsMp3Header(ReadOnlySpan<byte> data) =>
        (data.Length >= 10
            && data[0] == 'I'
            && data[1] == 'D'
            && data[2] == '3'
            && data[3] < 0xFF
            && data[4] < 0xFF
            && data[6] < 0x80
            && data[7] < 0x80
            && data[8] < 0x80
            && data[9] < 0x80)
        || (data.Length >= 4
            && data[0] == 0xFF
            && (data[1] & 0xE0) == 0xE0
            && (data[1] & 0x18) != 0x08
            && (data[1] & 0x06) != 0x00
            && (data[2] >> 4) != 0x0F
            && ((data[2] >> 2) & 0x03) != 0x03);

    /// <summary>
    /// Parses width and height from a PNG IHDR chunk.
    /// </summary>
    /// <param name="data">The PNG header bytes.</param>
    /// <returns>The parsed width and height when valid.</returns>
    private static (int? Width, int? Height) TryReadPngDimensions(ReadOnlySpan<byte> data)
    {
        if (data.Length < 24
            || data[12] != 'I'
            || data[13] != 'H'
            || data[14] != 'D'
            || data[15] != 'R')
        {
            return (null, null);
        }

        uint width = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(16, 4));
        uint height = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(20, 4));
        return width is > 0 and <= int.MaxValue && height is > 0 and <= int.MaxValue
            ? ((int)width, (int)height)
            : (null, null);
    }

    /// <summary>
    /// Parses width and height from a GIF logical screen descriptor.
    /// </summary>
    /// <param name="data">The GIF header bytes.</param>
    /// <returns>The parsed width and height when valid.</returns>
    private static (int? Width, int? Height) TryReadGifDimensions(ReadOnlySpan<byte> data)
    {
        if (data.Length < 10)
        {
            return (null, null);
        }

        ushort width = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(6, 2));
        ushort height = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(8, 2));
        return width > 0 && height > 0 ? (width, height) : (null, null);
    }

    /// <summary>
    /// Parses width and height from a WebP VP8, VP8L, or VP8X chunk.
    /// </summary>
    /// <param name="data">The WebP header bytes.</param>
    /// <returns>The parsed width and height when valid.</returns>
    private static (int? Width, int? Height) TryReadWebpDimensions(ReadOnlySpan<byte> data)
    {
        if (data.Length < 30)
        {
            return (null, null);
        }

        ReadOnlySpan<byte> chunk = data.Slice(12, 4);
        if (chunk.SequenceEqual("VP8 "u8))
        {
            if (data[23] == 0x9D && data[24] == 0x01 && data[25] == 0x2A)
            {
                int width = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(26, 2)) & 0x3FFF;
                int height = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(28, 2)) & 0x3FFF;
                return width > 0 && height > 0 ? (width, height) : (null, null);
            }

            return (null, null);
        }

        if (chunk.SequenceEqual("VP8L"u8))
        {
            if (data[20] == 0x2F && data.Length >= 25)
            {
                uint bits = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(21, 4));
                int width = (int)(bits & 0x3FFF) + 1;
                int height = (int)((bits >> 14) & 0x3FFF) + 1;
                return (width, height);
            }

            return (null, null);
        }

        if (chunk.SequenceEqual("VP8X"u8))
        {
            int width = 1 + (data[24] | (data[25] << 8) | (data[26] << 16));
            int height = 1 + (data[27] | (data[28] << 8) | (data[29] << 16));
            return (width, height);
        }

        return (null, null);
    }

    /// <summary>
    /// Scans JPEG Start-Of-Frame markers to extract width and height.
    /// </summary>
    /// <param name="data">The JPEG header bytes.</param>
    /// <returns>The parsed width and height when found.</returns>
    private static (int? Width, int? Height) TryReadJpegDimensions(ReadOnlySpan<byte> data)
    {
        int index = 2;
        while (index + 3 < data.Length)
        {
            while (index < data.Length && data[index] != 0xFF)
            {
                index++;
            }

            while (index < data.Length && data[index] == 0xFF)
            {
                index++;
            }

            if (index >= data.Length)
            {
                break;
            }

            byte marker = data[index++];
            if (marker is 0x00 or 0x01 or (>= 0xD0 and <= 0xD9))
            {
                if (marker is 0xD9 or 0xDA)
                {
                    break;
                }

                continue;
            }

            if (index + 2 > data.Length)
            {
                break;
            }

            int segmentLength = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(index, 2));
            if (segmentLength < 2)
            {
                break;
            }

            bool isSof = marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC);
            if (isSof && index + 7 <= data.Length && segmentLength >= 7)
            {
                int height = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(index + 3, 2));
                int width = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(index + 5, 2));
                return width > 0 && height > 0 ? (width, height) : (null, null);
            }

            index += segmentLength;
        }

        return (null, null);
    }

    /// <summary>
    /// Normalizes a client-declared MIME type and canonicalizes common browser aliases.
    /// </summary>
    /// <param name="declaredMimeType">The raw Content-Type string.</param>
    /// <returns>The normalized lowercase MIME essence without parameters, or <see langword="null"/>.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Canonical MIME media types are lowercase.")]
    private static string? NormalizeDeclaredMime(string? declaredMimeType)
    {
        if (string.IsNullOrWhiteSpace(declaredMimeType))
        {
            return null;
        }

        int semicolon = declaredMimeType.IndexOf(';', StringComparison.Ordinal);
        string essence = (semicolon >= 0 ? declaredMimeType[..semicolon] : declaredMimeType).Trim().ToLowerInvariant();
        return essence.Length == 0
            ? null
            : essence switch
            {
                "image/x-png" => "image/png",
                "image/pjpeg" or "image/jpg" => "image/jpeg",
                "audio/x-wav" or "audio/wave" or "audio/vnd.wave" => "audio/wav",
                "audio/mp3" => "audio/mpeg",
                "audio/x-m4a" => "audio/mp4",
                "audio/x-flac" => "audio/flac",
                "application/ogg" => "audio/ogg",
                "application/font-woff2" => "font/woff2",
                _ => essence,
            };
    }

    /// <summary>
    /// Checks whether a normalized declared MIME type belongs to the allowed media MIME set.
    /// </summary>
    /// <param name="normalizedDeclared">The normalized declared MIME type.</param>
    /// <returns><see langword="true"/> if allowed; otherwise <see langword="false"/>.</returns>
    private static bool IsDeclaredMimeCompatibleWithAnyAllowed(string normalizedDeclared)
        => AllowedMimeTypes.Contains(normalizedDeclared);

    /// <summary>
    /// Verifies that the client-declared MIME type is compatible with the server-detected MIME type.
    /// </summary>
    /// <param name="detectedMime">The canonical detected MIME type.</param>
    /// <param name="normalizedDeclared">The normalized declared MIME type.</param>
    /// <returns><see langword="true"/> when compatible; otherwise <see langword="false"/>.</returns>
    private static bool AreMimeTypesCompatible(string detectedMime, string normalizedDeclared) => string.Equals(detectedMime, normalizedDeclared, StringComparison.Ordinal) || (detectedMime, normalizedDeclared) switch
    {
        ("video/webm", "audio/webm") or ("audio/webm", "video/webm") => true,
        ("video/mp4", "audio/mp4") or ("audio/mp4", "video/mp4") => true,
        _ => false,
    };
}
