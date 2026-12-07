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

using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace StreamActions.Core.Engagement;

/// <summary>
/// Provides slug normalization, unique collision-free slug generation, and unsaved-Draft clone title/slug helpers
/// for multi-instance engagement entities.
/// </summary>
public static partial class EngagementSlugHelper
{
    /// <summary>
    /// Maximum character length allowed for normalized engagement slugs.
    /// </summary>
    public const int MaxSlugLength = 64;

    /// <summary>
    /// Default fallback slug when input produces no valid alphanumeric characters.
    /// </summary>
    private const string _defaultFallbackSlug = "item";

    /// <summary>
    /// Suffix appended when cloning an existing engagement instance's title.
    /// </summary>
    private const string _cloneTitleSuffix = " (Copy)";

    /// <summary>
    /// Suffix appended when cloning an existing engagement instance's slug.
    /// </summary>
    private const string _cloneSlugSuffix = "-copy";

    /// <summary>
    /// Matches one or more characters outside the allowed lowercase alphanumeric range.
    /// </summary>
    [GeneratedRegex("[^a-z0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex InvalidSlugCharactersRegex();

    /// <summary>
    /// Normalizes <paramref name="input"/> to lowercase <c>[a-z0-9-]</c> with collapsed hyphens and a maximum length of 64 characters.
    /// </summary>
    /// <param name="input">The raw title or slug candidate.</param>
    /// <param name="fallback">Optional fallback used when <paramref name="input"/> normalizes to an empty string.</param>
    /// <returns>The normalized slug string.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "URL and engagement slugs use lowercase invariant [a-z0-9-] format.")]
    public static string NormalizeSlug(string? input, string fallback = _defaultFallbackSlug)
    {
        string normalized = NormalizeRaw(input);
        if (!string.IsNullOrEmpty(normalized))
        {
            return normalized;
        }

        string normalizedFallback = NormalizeRaw(fallback);
        return string.IsNullOrEmpty(normalizedFallback) ? _defaultFallbackSlug : normalizedFallback;
    }

    /// <summary>
    /// Builds a unique normalized slug by appending <c>-2</c>, <c>-3</c>, etc., when <paramref name="existingSlugs"/>
    /// already contains the normalized base slug, while keeping the result within <see cref="MaxSlugLength"/> characters.
    /// </summary>
    /// <param name="baseSlugOrTitle">The candidate slug or source title.</param>
    /// <param name="existingSlugs">Existing slugs already in use within the workspace/feature scope.</param>
    /// <param name="fallback">Optional fallback used when <paramref name="baseSlugOrTitle"/> normalizes to empty.</param>
    /// <returns>A unique normalized slug not present in <paramref name="existingSlugs"/>.</returns>
    public static string BuildUniqueSlug(
        string? baseSlugOrTitle,
        IEnumerable<string>? existingSlugs,
        string fallback = _defaultFallbackSlug)
    {
        string baseSlug = NormalizeSlug(baseSlugOrTitle, fallback);
        if (existingSlugs is null)
        {
            return baseSlug;
        }

        HashSet<string> used = new(StringComparer.OrdinalIgnoreCase);
        foreach (string slug in existingSlugs)
        {
            if (!string.IsNullOrWhiteSpace(slug))
            {
                _ = used.Add(slug.Trim());
            }
        }

        if (!used.Contains(baseSlug))
        {
            return baseSlug;
        }

        int suffixIndex = 2;
        while (true)
        {
            string suffix = $"-{suffixIndex}";
            string candidate = AppendSuffixWithinLimit(baseSlug, suffix);
            if (!used.Contains(candidate))
            {
                return candidate;
            }

            suffixIndex++;
        }
    }

    /// <summary>
    /// Generates an unsaved-Draft clone title by appending <c>" (Copy)"</c> to <paramref name="sourceTitle"/>.
    /// </summary>
    /// <param name="sourceTitle">The source engagement instance title.</param>
    /// <param name="fallbackTitle">Fallback title used when <paramref name="sourceTitle"/> is blank.</param>
    /// <returns>The cloned title string.</returns>
    public static string BuildCloneTitle(string? sourceTitle, string fallbackTitle = "Untitled")
    {
        string baseTitle = string.IsNullOrWhiteSpace(sourceTitle)
            ? (string.IsNullOrWhiteSpace(fallbackTitle) ? "Untitled" : fallbackTitle.Trim())
            : sourceTitle.Trim();

        return string.Concat(baseTitle, _cloneTitleSuffix);
    }

    /// <summary>
    /// Generates an unsaved-Draft clone slug by normalizing <paramref name="sourceSlugOrTitle"/>, appending <c>"-copy"</c>
    /// within <see cref="MaxSlugLength"/>, and optionally de-duplicating against <paramref name="existingSlugs"/>.
    /// </summary>
    /// <param name="sourceSlugOrTitle">The source slug or title.</param>
    /// <param name="existingSlugs">Optional collection of existing slugs to avoid colliding with.</param>
    /// <param name="fallback">Fallback slug used when <paramref name="sourceSlugOrTitle"/> normalizes to empty.</param>
    /// <returns>The cloned normalized slug.</returns>
    public static string BuildCloneSlug(
        string? sourceSlugOrTitle,
        IEnumerable<string>? existingSlugs = null,
        string fallback = _defaultFallbackSlug)
    {
        string baseSlug = NormalizeSlug(sourceSlugOrTitle, fallback);
        string copySlug = AppendSuffixWithinLimit(baseSlug, _cloneSlugSuffix);
        return existingSlugs is null
            ? copySlug
            : BuildUniqueSlug(copySlug, existingSlugs, fallback);
    }

    /// <summary>
    /// Appends <paramref name="suffix"/> to <paramref name="baseSlug"/> while truncating the base segment
    /// so the combined length never exceeds <see cref="MaxSlugLength"/>.
    /// </summary>
    /// <param name="baseSlug">The normalized base slug.</param>
    /// <param name="suffix">The suffix to append (for example, <c>-2</c> or <c>-copy</c>).</param>
    /// <returns>The combined slug truncated cleanly to <see cref="MaxSlugLength"/>.</returns>
    private static string AppendSuffixWithinLimit(string baseSlug, string suffix)
    {
        int maxBaseLength = Math.Max(0, MaxSlugLength - suffix.Length);
        string truncatedBase = baseSlug.Length <= maxBaseLength
            ? baseSlug
            : baseSlug[..maxBaseLength].TrimEnd('-');

        return string.IsNullOrEmpty(truncatedBase)
            ? suffix.TrimStart('-')
            : string.Concat(truncatedBase, suffix);
    }

    /// <summary>
    /// Normalizes a raw string into <c>[a-z0-9-]</c> without applying a fallback when empty.
    /// </summary>
    /// <param name="value">The raw string to normalize.</param>
    /// <returns>The normalized string, or <see cref="string.Empty"/> when no alphanumeric characters exist.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "URL and engagement slugs use lowercase invariant [a-z0-9-] format.")]
    private static string NormalizeRaw(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        string lower = value.Trim().ToLowerInvariant();
        string collapsed = InvalidSlugCharactersRegex().Replace(lower, "-").Trim('-');
        if (collapsed.Length > MaxSlugLength)
        {
            collapsed = collapsed[..MaxSlugLength].TrimEnd('-');
        }

        return collapsed;
    }
}
