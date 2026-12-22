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

namespace StreamActions.Core.Overlays;

/// <summary>
/// Describes a resolved cheermote tier option (denomination threshold, static image URI, and optional tier color).
/// </summary>
/// <param name="MinBits">The minimum bits threshold for this tier.</param>
/// <param name="StaticImageUrl">The static cheermote image URI for the selected theme.</param>
/// <param name="ColorHex">Optional hex tint color associated with this tier.</param>
public sealed record CheermoteTierDescriptor(
    int MinBits,
    Uri StaticImageUrl,
    string? ColorHex = null);

/// <summary>
/// Represents a single parsed cheermote fragment inside a chat message.
/// </summary>
/// <param name="Prefix">The cheermote prefix (for example, <c>Cheer</c> or <c>PogChamp</c>).</param>
/// <param name="Bits">The cheered bit amount for this fragment.</param>
public sealed record CheermoteChatFragment(
    string Prefix,
    int Bits);

/// <summary>
/// Pure helper decomposing Twitch cheermote bits and chat fragments into capped <see cref="CupTokenVisual"/> lists
/// backed by <see cref="IOverlayCupIconRegistry"/>.
/// </summary>
public static class TwitchCheermoteHelper
{
    /// <summary>
    /// Standard Twitch cheermote tier denominations in descending order.
    /// </summary>
    public static IReadOnlyList<int> StandardDenominations { get; } = [100000, 10000, 5000, 1000, 100, 1];

    /// <summary>
    /// Builds a canonical symbolic <see cref="IOverlayCupIconRegistry"/> key for a Twitch cheermote tier and theme.
    /// </summary>
    /// <param name="prefix">The cheermote prefix.</param>
    /// <param name="tierMinBits">The tier minimum bits threshold.</param>
    /// <param name="theme">The static image theme (<c>light</c> or <c>dark</c>).</param>
    /// <returns>The normalized symbolic provider icon key.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Symbolic provider icon keys are normalized to lowercase invariant.")]
    public static string BuildProviderIconKey(string prefix, int tierMinBits, string theme)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prefix);
        string normalizedTheme = NormalizeTheme(theme);
        return $"twitch:{prefix.Trim().ToLowerInvariant()}:{Math.Max(1, tierMinBits)}:{normalizedTheme}";
    }

    /// <summary>
    /// Normalizes a cheermote theme name to <c>light</c> or <c>dark</c> (defaulting to <c>dark</c>).
    /// </summary>
    /// <param name="theme">The candidate theme string.</param>
    /// <returns><c>"light"</c> or <c>"dark"</c>.</returns>
    public static string NormalizeTheme(string? theme) =>
        string.Equals(theme?.Trim(), "light", StringComparison.OrdinalIgnoreCase) ? "light" : "dark";

    /// <summary>
    /// Greedily decomposes <paramref name="totalBits"/> into standard or custom cheermote tier denominations,
    /// capped strictly at <paramref name="maxTokens"/>.
    /// </summary>
    /// <param name="totalBits">The total bit count to decompose.</param>
    /// <param name="availableDenominations">Optional available tier thresholds; defaults to <see cref="StandardDenominations"/>.</param>
    /// <param name="maxTokens">Maximum number of token denominations emitted.</param>
    /// <returns>An ordered list of denomination bit values (largest first).</returns>
    public static IReadOnlyList<int> DecomposeBitsIntoDenominations(
        int totalBits,
        IReadOnlyList<int>? availableDenominations = null,
        int maxTokens = 50)
    {
        if (totalBits <= 0 || maxTokens <= 0)
        {
            return [];
        }

        IReadOnlyList<int> source = availableDenominations is { Count: > 0 }
            ? availableDenominations
            : StandardDenominations;

        int[] descending =
        [
            .. source
                .Where(static d => d > 0)
                .Distinct()
                .OrderByDescending(static d => d),
        ];

        if (descending.Length == 0)
        {
            return [];
        }

        int smallest = descending[^1];
        int remaining = totalBits;
        List<int> result = new(Math.Min(maxTokens, 64));

        foreach (int denom in descending)
        {
            while (remaining >= denom && result.Count < maxTokens)
            {
                result.Add(denom);
                remaining -= denom;
            }

            if (result.Count >= maxTokens)
            {
                break;
            }
        }

        if (remaining > 0 && result.Count == 0 && result.Count < maxTokens)
        {
            result.Add(smallest);
        }

        return result.AsReadOnly();
    }

    /// <summary>
    /// Resolves <see cref="CupTokenVisual"/> items for a cheer event using either <see cref="CupCheermoteSpawnMode.PerCheermoteFragment"/>
    /// or <see cref="CupCheermoteSpawnMode.DenominationBreakdown"/>, caching tier static URLs in <paramref name="iconRegistry"/>.
    /// </summary>
    /// <param name="prefix">The cheermote prefix.</param>
    /// <param name="theme">The target image theme (<c>light</c> or <c>dark</c>).</param>
    /// <param name="tiers">Available tiers for <paramref name="prefix"/>.</param>
    /// <param name="spawnMode">The spawn mode determining fragment vs denomination breakdown.</param>
    /// <param name="fragments">Optional parsed chat cheermote fragments.</param>
    /// <param name="totalBits">Total cheered bits used for <see cref="CupCheermoteSpawnMode.DenominationBreakdown"/> or fragment fallback.</param>
    /// <param name="iconRegistry">The icon registry where resolved provider icon keys are cached.</param>
    /// <param name="maxTokensPerDrop">Maximum tokens emitted.</param>
    /// <returns>The resolved, capped list of <see cref="CupTokenVisual"/> records.</returns>
    public static IReadOnlyList<CupTokenVisual> BuildCheermoteTokens(
        string prefix,
        string theme,
        IReadOnlyList<CheermoteTierDescriptor> tiers,
        CupCheermoteSpawnMode spawnMode,
        IReadOnlyList<CheermoteChatFragment>? fragments,
        int totalBits,
        IOverlayCupIconRegistry iconRegistry,
        int maxTokensPerDrop = 50)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prefix);
        ArgumentNullException.ThrowIfNull(tiers);
        ArgumentNullException.ThrowIfNull(iconRegistry);

        if (maxTokensPerDrop <= 0 || tiers.Count == 0)
        {
            return [];
        }

        string normalizedTheme = NormalizeTheme(theme);
        List<CheermoteTierDescriptor> orderedTiers =
        [
            .. tiers.Where(static t => t.MinBits > 0).OrderBy(static t => t.MinBits),
        ];

        if (orderedTiers.Count == 0)
        {
            return [];
        }

        if (spawnMode == CupCheermoteSpawnMode.PerCheermoteFragment && fragments is { Count: > 0 })
        {
            List<CupTokenVisual> fragmentTokens = new(Math.Min(fragments.Count, maxTokensPerDrop));
            foreach (CheermoteChatFragment fragment in fragments)
            {
                if (fragmentTokens.Count >= maxTokensPerDrop)
                {
                    break;
                }

                if (fragment.Bits <= 0)
                {
                    continue;
                }

                CheermoteTierDescriptor matchedTier = MatchTierForBits(orderedTiers, fragment.Bits);
                string fragPrefix = string.IsNullOrWhiteSpace(fragment.Prefix) ? prefix : fragment.Prefix;
                string key = BuildProviderIconKey(fragPrefix, matchedTier.MinBits, normalizedTheme);
                iconRegistry.RegisterProviderIcon(key, matchedTier.StaticImageUrl);

                fragmentTokens.Add(new CupTokenVisual(
                    ProviderIconKey: key,
                    Label: $"{fragPrefix.Trim()}{fragment.Bits}",
                    SizePx: ResolveSizeForBits(matchedTier.MinBits),
                    TintColor: matchedTier.ColorHex));
            }

            return fragmentTokens.AsReadOnly();
        }

        int[] tierThresholds = [.. orderedTiers.Select(static t => t.MinBits)];
        IReadOnlyList<int> breakdown = DecomposeBitsIntoDenominations(totalBits, tierThresholds, maxTokensPerDrop);
        List<CupTokenVisual> result = new(breakdown.Count);

        foreach (int denom in breakdown)
        {
            CheermoteTierDescriptor tier = MatchTierForBits(orderedTiers, denom);
            string key = BuildProviderIconKey(prefix, tier.MinBits, normalizedTheme);
            iconRegistry.RegisterProviderIcon(key, tier.StaticImageUrl);

            result.Add(new CupTokenVisual(
                ProviderIconKey: key,
                Label: $"{prefix.Trim()}{denom}",
                SizePx: ResolveSizeForBits(tier.MinBits),
                TintColor: tier.ColorHex));
        }

        return result.AsReadOnly();
    }

    /// <summary>
    /// Selects the highest tier whose <see cref="CheermoteTierDescriptor.MinBits"/> does not exceed <paramref name="bits"/>.
    /// </summary>
    private static CheermoteTierDescriptor MatchTierForBits(
        List<CheermoteTierDescriptor> ascendingTiers,
        int bits)
    {
        CheermoteTierDescriptor selected = ascendingTiers[0];
        foreach (CheermoteTierDescriptor tier in ascendingTiers)
        {
            if (tier.MinBits <= bits)
            {
                selected = tier;
            }
            else
            {
                break;
            }
        }

        return selected;
    }

    /// <summary>
    /// Computes a visually distinct diameter in pixels based on cheermote tier denomination.
    /// </summary>
    private static int ResolveSizeForBits(int minBits) => minBits switch
    {
        >= 10000 => 48,
        >= 5000 => 44,
        >= 1000 => 40,
        >= 100 => 34,
        _ => 28,
    };
}
