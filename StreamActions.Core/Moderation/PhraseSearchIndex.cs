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

namespace StreamActions.Core.Moderation;

/// <summary>
/// Represents a phrase hit identified by <see cref="PhraseSearchIndex{TMetadata}"/>.
/// </summary>
/// <typeparam name="TMetadata">The metadata type associated with the matched phrase entry.</typeparam>
/// <param name="Metadata">The metadata associated with the matched phrase entry.</param>
/// <param name="MatchedPhrase">The normalized phrase that matched.</param>
/// <param name="Index">The zero-based character index in the scanned text where the match occurred.</param>
public sealed record PhraseMatch<TMetadata>(
    TMetadata Metadata,
    string MatchedPhrase,
    int Index);

/// <summary>
/// Immutable SIMD-vectorized literal phrase scanner backed by .NET 10 <see cref="SearchValues{T}"/> (<see cref="StringComparison.OrdinalIgnoreCase"/>).
/// </summary>
/// <typeparam name="TMetadata">The metadata type associated with each indexed phrase.</typeparam>
public sealed class PhraseSearchIndex<TMetadata>
{
    /// <summary>
    /// Shared empty index returning no matches.
    /// </summary>
    internal static PhraseSearchIndex<TMetadata> EmptyInstance { get; } = new([], null);

    /// <summary>
    /// Ordered index entries preserved for metadata lookup when <see cref="_searchValues"/> detects a hit.
    /// </summary>
    private readonly IReadOnlyList<PhraseIndexEntry> _entries;

    /// <summary>
    /// Vectorized multi-needle <see cref="SearchValues{T}"/> instance, or <see langword="null"/> when empty.
    /// </summary>
    private readonly SearchValues<string>? _searchValues;

    /// <summary>
    /// Initializes a new instance of the <see cref="PhraseSearchIndex{TMetadata}"/> class.
    /// </summary>
    /// <param name="entries">The ordered normalized phrase entries.</param>
    /// <param name="searchValues">The compiled <see cref="SearchValues{T}"/> instance, or <see langword="null"/> when empty.</param>
    private PhraseSearchIndex(IReadOnlyList<PhraseIndexEntry> entries, SearchValues<string>? searchValues)
    {
        this._entries = entries;
        this._searchValues = searchValues;
    }

    /// <summary>
    /// Gets a value indicating whether this index contains zero phrases.
    /// </summary>
    public bool IsEmpty => this._entries.Count == 0;

    /// <summary>
    /// Gets the number of indexed phrases.
    /// </summary>
    public int Count => this._entries.Count;

    /// <summary>
    /// Builds a <see cref="PhraseSearchIndex{TMetadata}"/> from normalized phrase-and-metadata pairs.
    /// </summary>
    /// <param name="items">The source phrase and metadata items.</param>
    /// <returns>An immutable <see cref="PhraseSearchIndex{TMetadata}"/>.</returns>
    internal static PhraseSearchIndex<TMetadata> Build(IEnumerable<(string Phrase, TMetadata Metadata)> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        List<PhraseIndexEntry> entries = [];
        List<string> phrases = [];
        HashSet<string> uniqueSearchNeedles = new(StringComparer.OrdinalIgnoreCase);

        foreach ((string phrase, TMetadata metadata) in items)
        {
            if (string.IsNullOrWhiteSpace(phrase))
            {
                continue;
            }

            string normalized = UnicodeHomoglyphNormalizer.Normalize(phrase.Trim());
            if (string.IsNullOrWhiteSpace(normalized))
            {
                continue;
            }

            entries.Add(new PhraseIndexEntry(normalized, metadata));
            if (uniqueSearchNeedles.Add(normalized))
            {
                phrases.Add(normalized);
            }
        }

        if (entries.Count == 0)
        {
            return EmptyInstance;
        }

        SearchValues<string> searchValues = SearchValues.Create([.. phrases], StringComparison.OrdinalIgnoreCase);
        return new PhraseSearchIndex<TMetadata>(entries.AsReadOnly(), searchValues);
    }

    /// <summary>
    /// Determines in linear SIMD-vectorized time whether any indexed phrase occurs in <paramref name="normalizedText"/>.
    /// </summary>
    /// <param name="normalizedText">The already Unicode-normalized text to scan.</param>
    /// <returns><see langword="true"/> if at least one indexed phrase occurs; otherwise, <see langword="false"/>.</returns>
    public bool ContainsAny(ReadOnlySpan<char> normalizedText) =>
        this._searchValues is not null
        && !normalizedText.IsEmpty
        && normalizedText.IndexOfAny(this._searchValues) >= 0;

    /// <summary>
    /// Scans <paramref name="normalizedText"/> using <see cref="SearchValues{T}"/> and returns the first matching entry (respecting entry order and optional <paramref name="predicate"/>).
    /// </summary>
    /// <param name="normalizedText">The already Unicode-normalized text to scan.</param>
    /// <param name="predicate">Optional filter predicate evaluated against candidate metadata only when a hit occurs.</param>
    /// <returns>The first matching <see cref="PhraseMatch{TMetadata}"/>, or <see langword="null"/> if no eligible phrase matched.</returns>
    public PhraseMatch<TMetadata>? FindMatch(string? normalizedText, Func<TMetadata, bool>? predicate = null)
    {
        if (this._searchValues is null || string.IsNullOrEmpty(normalizedText))
        {
            return null;
        }

        ReadOnlySpan<char> span = normalizedText.AsSpan();
        int firstHit = span.IndexOfAny(this._searchValues);
        if (firstHit < 0)
        {
            return null;
        }

        ReadOnlySpan<char> tail = span[firstHit..];
        foreach (PhraseIndexEntry entry in this._entries)
        {
            if (predicate is not null && !predicate(entry.Metadata))
            {
                continue;
            }

            int relativeIndex = tail.IndexOf(entry.NormalizedPhrase.AsSpan(), StringComparison.OrdinalIgnoreCase);
            if (relativeIndex >= 0)
            {
                return new PhraseMatch<TMetadata>(entry.Metadata, entry.NormalizedPhrase, firstHit + relativeIndex);
            }
        }

        return null;
    }

    /// <summary>
    /// Internal entry pairing a normalized phrase needle with its metadata.
    /// </summary>
    /// <param name="NormalizedPhrase">The normalized phrase needle.</param>
    /// <param name="Metadata">The associated metadata.</param>
    private sealed record PhraseIndexEntry(string NormalizedPhrase, TMetadata Metadata);
}

/// <summary>
/// Non-generic factory helpers for building <see cref="PhraseSearchIndex{TMetadata}"/> instances.
/// </summary>
public static class PhraseSearchIndex
{
    /// <summary>
    /// Returns a shared empty <see cref="PhraseSearchIndex{TMetadata}"/> containing zero phrases.
    /// </summary>
    /// <typeparam name="TMetadata">The metadata type associated with indexed phrases.</typeparam>
    /// <returns>An empty <see cref="PhraseSearchIndex{TMetadata}"/>.</returns>
    public static PhraseSearchIndex<TMetadata> Empty<TMetadata>() =>
        PhraseSearchIndex<TMetadata>.EmptyInstance;

    /// <summary>
    /// Creates a <see cref="PhraseSearchIndex{TMetadata}"/> from phrase-and-metadata pairs.
    /// </summary>
    /// <typeparam name="TMetadata">The metadata type associated with each indexed phrase.</typeparam>
    /// <param name="items">The source phrase and metadata items.</param>
    /// <returns>An immutable <see cref="PhraseSearchIndex{TMetadata}"/>.</returns>
    public static PhraseSearchIndex<TMetadata> Create<TMetadata>(IEnumerable<(string Phrase, TMetadata Metadata)> items) =>
        PhraseSearchIndex<TMetadata>.Build(items);

    /// <summary>
    /// Creates a <see cref="PhraseSearchIndex{TMetadata}"/> over literal string entries where each phrase serves as its own metadata.
    /// </summary>
    /// <param name="phrases">The literal phrases to index.</param>
    /// <returns>An immutable <see cref="PhraseSearchIndex{TMetadata}"/>.</returns>
    public static PhraseSearchIndex<string> Create(IEnumerable<string> phrases)
    {
        ArgumentNullException.ThrowIfNull(phrases);
        return PhraseSearchIndex<string>.Build(phrases.Select(static p => (p, p)));
    }
}
