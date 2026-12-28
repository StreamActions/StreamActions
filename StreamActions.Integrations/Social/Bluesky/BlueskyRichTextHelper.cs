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
using System.Text;
using System.Text.RegularExpressions;

namespace StreamActions.Integrations.Social.Bluesky;

/// <summary>
/// Provides ATProto rich-text helpers enforcing the dual 300-grapheme and 3,000-UTF-8-byte post limits
/// and building <c>app.bsky.richtext.facet</c> entries with exact UTF-8 byte offsets.
/// </summary>
public static partial class BlueskyRichTextHelper
{
    /// <summary>
    /// Maximum number of extended grapheme clusters permitted in a Bluesky post.
    /// </summary>
    public const int MaxGraphemes = 300;

    /// <summary>
    /// Maximum number of UTF-8 bytes permitted in a Bluesky post.
    /// </summary>
    public const int MaxUtf8Bytes = 3_000;

    /// <summary>
    /// Default maximum number of unique <c>@mention</c> handles resolved per post.
    /// </summary>
    public const int DefaultMaxMentionLookups = 10;

    /// <summary>
    /// Lexicon type identifier for link facets.
    /// </summary>
    public const string LinkFacetType = "app.bsky.richtext.facet#link";

    /// <summary>
    /// Lexicon type identifier for mention facets.
    /// </summary>
    public const string MentionFacetType = "app.bsky.richtext.facet#mention";

    /// <summary>
    /// Lexicon type identifier for hashtag facets.
    /// </summary>
    public const string TagFacetType = "app.bsky.richtext.facet#tag";

    /// <summary>
    /// Ellipsis character appended when truncating text if budget allows.
    /// </summary>
    private const char _ellipsis = '…';

    /// <summary>
    /// UTF-8 byte length of <see cref="_ellipsis"/>.
    /// </summary>
    private const int _ellipsisUtf8Bytes = 3;

    /// <summary>
    /// Counts extended grapheme clusters in <paramref name="text"/> using <see cref="StringInfo"/>.
    /// </summary>
    /// <param name="text">The text to measure.</param>
    /// <returns>The grapheme count, or <c>0</c> when <paramref name="text"/> is empty.</returns>
    public static int CountGraphemes(string? text) =>
        string.IsNullOrEmpty(text) ? 0 : new StringInfo(text).LengthInTextElements;

    /// <summary>
    /// Counts UTF-8 encoded bytes in <paramref name="text"/>.
    /// </summary>
    /// <param name="text">The text to measure.</param>
    /// <returns>The UTF-8 byte count, or <c>0</c> when <paramref name="text"/> is empty.</returns>
    public static int CountUtf8Bytes(string? text) =>
        string.IsNullOrEmpty(text) ? 0 : Encoding.UTF8.GetByteCount(text);

    /// <summary>
    /// Deterministically truncates <paramref name="text"/> on extended grapheme cluster boundaries so that
    /// it satisfies both <paramref name="maxGraphemes"/> and <paramref name="maxUtf8Bytes"/>.
    /// </summary>
    /// <param name="text">The input post text.</param>
    /// <param name="maxGraphemes">Maximum allowed grapheme count (defaults to <see cref="MaxGraphemes"/>).</param>
    /// <param name="maxUtf8Bytes">Maximum allowed UTF-8 byte count (defaults to <see cref="MaxUtf8Bytes"/>).</param>
    /// <returns>The original text if it fits, or a boundary-safe truncated string.</returns>
    public static string Truncate(
        string? text,
        int maxGraphemes = MaxGraphemes,
        int maxUtf8Bytes = MaxUtf8Bytes)
    {
        if (string.IsNullOrEmpty(text) || maxGraphemes <= 0 || maxUtf8Bytes <= 0)
        {
            return string.Empty;
        }

        StringInfo info = new(text);
        if (info.LengthInTextElements <= maxGraphemes && Encoding.UTF8.GetByteCount(text) <= maxUtf8Bytes)
        {
            return text;
        }

        bool canAppendEllipsis = maxGraphemes >= 1 && maxUtf8Bytes >= _ellipsisUtf8Bytes;
        int graphemeBudget = canAppendEllipsis ? maxGraphemes - 1 : maxGraphemes;
        int byteBudget = canAppendEllipsis ? maxUtf8Bytes - _ellipsisUtf8Bytes : maxUtf8Bytes;

        StringBuilder builder = new(Math.Min(text.Length, byteBudget + _ellipsisUtf8Bytes));
        TextElementEnumerator enumerator = StringInfo.GetTextElementEnumerator(text);
        int graphemes = 0;
        int utf8Bytes = 0;

        while (enumerator.MoveNext())
        {
            string element = enumerator.GetTextElement();
            int elementBytes = Encoding.UTF8.GetByteCount(element);

            if (graphemes + 1 > graphemeBudget || utf8Bytes + elementBytes > byteBudget)
            {
                break;
            }

            _ = builder.Append(element);
            graphemes++;
            utf8Bytes += elementBytes;
        }

        if (canAppendEllipsis && (builder.Length > 0 || maxGraphemes == 1))
        {
            _ = builder.Append(_ellipsis);
        }

        return builder.ToString();
    }

    /// <summary>
    /// Detects links, <c>@mentions</c>, and <c>#hashtags</c> in <paramref name="text"/> and builds
    /// ATProto rich-text facets using exact UTF-8 byte offsets.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Mention handles are only emitted when <paramref name="resolveHandleAsync"/> returns a non-empty DID.
    /// Unique handle lookups are capped by <paramref name="maxMentionLookups"/>.
    /// Links take precedence when ranges overlap (for example, URLs containing fragments or <c>@</c> segments).
    /// </para>
    /// </remarks>
    /// <param name="text">The post text to scan.</param>
    /// <param name="resolveHandleAsync">Optional asynchronous delegate resolving a handle (without leading <c>@</c>) to a DID.</param>
    /// <param name="maxMentionLookups">Maximum number of unique handles resolved per call.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>Facets sorted in ascending <see cref="BlueskyFacetIndex.ByteStart"/> order.</returns>
    public static async Task<IReadOnlyList<BlueskyRichTextFacet>> BuildFacetsAsync(
        string? text,
        Func<string, CancellationToken, Task<string?>>? resolveHandleAsync = null,
        int maxMentionLookups = DefaultMaxMentionLookups,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        ArgumentOutOfRangeException.ThrowIfNegative(maxMentionLookups);

        List<FacetSpan> occupied = [];
        List<BlueskyRichTextFacet> facets = [];

        foreach (Match match in UrlRegex().Matches(text))
        {
            string rawUrl = TrimTrailingPunctuation(match.Value);
            if (Uri.TryCreate(rawUrl, UriKind.Absolute, out Uri? parsedUri)
                && (string.Equals(parsedUri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(parsedUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
            {
                int byteStart = Encoding.UTF8.GetByteCount(text.AsSpan(0, match.Index));
                int byteEnd = byteStart + Encoding.UTF8.GetByteCount(text.AsSpan(match.Index, rawUrl.Length));
                occupied.Add(new FacetSpan(match.Index, match.Index + rawUrl.Length));
                facets.Add(new BlueskyRichTextFacet
                {
                    Index = new BlueskyFacetIndex { ByteStart = byteStart, ByteEnd = byteEnd },
                    Features =
                    [
                        new BlueskyFacetFeature
                        {
                            Type = LinkFacetType,
                            Uri = parsedUri
                        }
                    ]
                });
            }
        }

        if (resolveHandleAsync is not null && maxMentionLookups > 0)
        {
            Dictionary<string, string?> handleCache = new(StringComparer.OrdinalIgnoreCase);
            int lookupsUsed = 0;

            foreach (Match match in MentionRegex().Matches(text))
            {
                Group handleGroup = match.Groups["handle"];
                int startIndex = handleGroup.Index - 1;
                int length = handleGroup.Length + 1;
                if (Overlaps(occupied, startIndex, startIndex + length))
                {
                    continue;
                }

                string handle = handleGroup.Value;
                if (!handleCache.TryGetValue(handle, out string? did))
                {
                    if (lookupsUsed >= maxMentionLookups)
                    {
                        continue;
                    }

                    lookupsUsed++;
                    did = await resolveHandleAsync(handle, cancellationToken).ConfigureAwait(false);
                    handleCache[handle] = did;
                }

                if (string.IsNullOrWhiteSpace(did))
                {
                    continue;
                }

                int byteStart = Encoding.UTF8.GetByteCount(text.AsSpan(0, startIndex));
                int byteEnd = byteStart + Encoding.UTF8.GetByteCount(text.AsSpan(startIndex, length));
                occupied.Add(new FacetSpan(startIndex, startIndex + length));
                facets.Add(new BlueskyRichTextFacet
                {
                    Index = new BlueskyFacetIndex { ByteStart = byteStart, ByteEnd = byteEnd },
                    Features =
                    [
                        new BlueskyFacetFeature
                        {
                            Type = MentionFacetType,
                            Did = did.Trim()
                        }
                    ]
                });
            }
        }

        foreach (Match match in HashtagRegex().Matches(text))
        {
            Group tagGroup = match.Groups["tag"];
            string rawTag = TrimTrailingPunctuation(tagGroup.Value);
            if (string.IsNullOrEmpty(rawTag) || rawTag.Length > 64 || IsAllDigits(rawTag))
            {
                continue;
            }

            int startIndex = tagGroup.Index - 1;
            int length = rawTag.Length + 1;
            if (Overlaps(occupied, startIndex, startIndex + length))
            {
                continue;
            }

            int byteStart = Encoding.UTF8.GetByteCount(text.AsSpan(0, startIndex));
            int byteEnd = byteStart + Encoding.UTF8.GetByteCount(text.AsSpan(startIndex, length));
            occupied.Add(new FacetSpan(startIndex, startIndex + length));
            facets.Add(new BlueskyRichTextFacet
            {
                Index = new BlueskyFacetIndex { ByteStart = byteStart, ByteEnd = byteEnd },
                Features =
                [
                    new BlueskyFacetFeature
                    {
                        Type = TagFacetType,
                        Tag = rawTag
                    }
                ]
            });
        }

        facets.Sort((left, right) => (left.Index?.ByteStart ?? 0).CompareTo(right.Index?.ByteStart ?? 0));
        return facets;
    }

    /// <summary>
    /// Checks whether a candidate UTF-16 character span overlaps any already-claimed facet span.
    /// </summary>
    /// <param name="spans">Existing claimed spans.</param>
    /// <param name="start">Inclusive candidate start index.</param>
    /// <param name="end">Exclusive candidate end index.</param>
    /// <returns><see langword="true"/> if an overlap exists; otherwise <see langword="false"/>.</returns>
    private static bool Overlaps(List<FacetSpan> spans, int start, int end)
    {
        foreach (FacetSpan span in spans)
        {
            if (start < span.End && end > span.Start)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Trims common trailing sentence punctuation from a matched URL or hashtag.
    /// </summary>
    /// <param name="value">The raw matched text.</param>
    /// <returns>The trimmed token string.</returns>
    private static string TrimTrailingPunctuation(string value)
    {
        int end = value.Length;
        while (end > 0 && value[end - 1] is '.' or ',' or '!' or '?' or ';' or ':' or ')' or ']')
        {
            end--;
        }

        return end == value.Length ? value : value[..end];
    }

    /// <summary>
    /// Checks whether every character in <paramref name="value"/> is an ASCII digit.
    /// </summary>
    /// <param name="value">The tag text without the leading <c>#</c>.</param>
    /// <returns><see langword="true"/> when all characters are digits; otherwise <see langword="false"/>.</returns>
    private static bool IsAllDigits(string value)
    {
        foreach (char character in value)
        {
            if (!char.IsAsciiDigit(character))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Matches HTTP and HTTPS URLs in plain text.
    /// </summary>
    /// <returns>A compiled regular expression matching URLs.</returns>
    [GeneratedRegex(@"https?://[^\s<>""]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UrlRegex();

    /// <summary>
    /// Matches ATProto <c>@handle</c> mentions preceded by start-of-string or a non-identifier boundary.
    /// </summary>
    /// <returns>A compiled regular expression matching mentions.</returns>
    [GeneratedRegex(@"(?:^|(?<=[^\p{L}\p{N}_]))@(?<handle>[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?(?:\.[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?)+)", RegexOptions.CultureInvariant)]
    private static partial Regex MentionRegex();

    /// <summary>
    /// Matches <c>#hashtags</c> preceded by start-of-string or whitespace/opening punctuation.
    /// </summary>
    /// <returns>A compiled regular expression matching hashtags.</returns>
    [GeneratedRegex(@"(?:^|(?<=[\s(\[{]))#(?<tag>[\p{L}\p{N}_][\p{L}\p{N}_.-]*)", RegexOptions.CultureInvariant)]
    private static partial Regex HashtagRegex();

    /// <summary>
    /// Tracks a claimed UTF-16 span during facet extraction.
    /// </summary>
    /// <param name="Start">Inclusive start index.</param>
    /// <param name="End">Exclusive end index.</param>
    private readonly record struct FacetSpan(int Start, int End);
}
