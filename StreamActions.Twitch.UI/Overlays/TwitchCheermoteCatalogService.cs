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

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Abstractions.Overlays;
using StreamActions.Twitch.Api.Bits;
using StreamActions.Twitch.Api.Bits.Objects;
using StreamActions.Twitch.Api.Common;
using StreamActions.Twitch.UI.Abstractions;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Twitch.UI.Overlays;

/// <summary>
/// Resolves Twitch <see cref="Cheermote"/> static <c>light</c>/<c>dark</c> tier image sets via <see cref="Cheermote.GetCheermotes"/>,
/// caches their symbolic keys into <see cref="IOverlayCupIconRegistry"/>, and constructs capped <see cref="CupTokenVisual"/> drops.
/// </summary>
public sealed partial class TwitchCheermoteCatalogService
{
    /// <summary>
    /// Standard Twitch cheermote denomination sequence used when decomposing total bit amounts.
    /// </summary>
    private static readonly int[] _standardDenominations = [100000, 10000, 5000, 1000, 100, 1];

    /// <summary>
    /// Registry storing resolved cheermote static image URLs under safe symbolic keys.
    /// </summary>
    private readonly IOverlayCupIconRegistry _iconRegistry;

    /// <summary>
    /// Optional DI scope factory resolving <see cref="ITwitchWorkspaceSessionProvider"/>.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Optional explicit <see cref="ITwitchWorkspaceSessionProvider"/> override for testing.
    /// </summary>
    private readonly ITwitchWorkspaceSessionProvider? _sessionProvider;

    /// <summary>
    /// Delegate invoking <see cref="Cheermote.GetCheermotes"/>.
    /// </summary>
    private readonly Func<TwitchSession, string?, Task<ResponseData<Cheermote>?>> _getCheermotesAsync;

    /// <summary>
    /// Logger for non-fatal cheermote resolution diagnostics.
    /// </summary>
    private readonly ILogger<TwitchCheermoteCatalogService> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchCheermoteCatalogService"/> class for dependency injection.
    /// </summary>
    /// <param name="iconRegistry">The cup provider icon registry.</param>
    /// <param name="scopeFactory">Optional DI scope factory resolving <see cref="ITwitchWorkspaceSessionProvider"/>.</param>
    /// <param name="logger">Optional logger instance.</param>
    [ActivatorUtilitiesConstructor]
    public TwitchCheermoteCatalogService(
        IOverlayCupIconRegistry iconRegistry,
        IServiceScopeFactory? scopeFactory = null,
        ILogger<TwitchCheermoteCatalogService>? logger = null)
        : this(iconRegistry, scopeFactory, sessionProvider: null, getCheermotesAsync: null, logger)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchCheermoteCatalogService"/> class with test seams.
    /// </summary>
    /// <param name="iconRegistry">The cup provider icon registry.</param>
    /// <param name="sessionProvider">Optional session provider override.</param>
    /// <param name="getCheermotesAsync">Optional cheermote fetcher delegate.</param>
    /// <param name="logger">Optional logger instance.</param>
    internal TwitchCheermoteCatalogService(
        IOverlayCupIconRegistry iconRegistry,
        ITwitchWorkspaceSessionProvider? sessionProvider,
        Func<TwitchSession, string?, Task<ResponseData<Cheermote>?>>? getCheermotesAsync = null,
        ILogger<TwitchCheermoteCatalogService>? logger = null)
        : this(iconRegistry, scopeFactory: null, sessionProvider, getCheermotesAsync, logger)
    {
    }

    /// <summary>
    /// Core constructor shared by DI and test entry points.
    /// </summary>
    private TwitchCheermoteCatalogService(
        IOverlayCupIconRegistry iconRegistry,
        IServiceScopeFactory? scopeFactory,
        ITwitchWorkspaceSessionProvider? sessionProvider,
        Func<TwitchSession, string?, Task<ResponseData<Cheermote>?>>? getCheermotesAsync,
        ILogger<TwitchCheermoteCatalogService>? logger)
    {
        this._iconRegistry = iconRegistry ?? throw new ArgumentNullException(nameof(iconRegistry));
        this._scopeFactory = scopeFactory;
        this._sessionProvider = sessionProvider;
        this._getCheermotesAsync = getCheermotesAsync ?? Cheermote.GetCheermotes;
        this._logger = logger ?? NullLogger<TwitchCheermoteCatalogService>.Instance;
    }

    /// <summary>
    /// Fetches Twitch cheermotes for <paramref name="workspaceId"/>, caches static tier images in <see cref="IOverlayCupIconRegistry"/>,
    /// and resolves capped <see cref="CupTokenVisual"/> tokens for either <see cref="CupCheermoteSpawnMode.PerCheermoteFragment"/>
    /// or <see cref="CupCheermoteSpawnMode.DenominationBreakdown"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="broadcasterId">Optional broadcaster ID; falls back to the leased session's broadcaster ID.</param>
    /// <param name="prefix">The target cheermote prefix (for example, <c>Cheer</c>).</param>
    /// <param name="totalBits">Total cheered bits.</param>
    /// <param name="theme">Image theme (<c>light</c> or <c>dark</c>).</param>
    /// <param name="spawnMode">Token spawning mode.</param>
    /// <param name="fragmentBitAmounts">Optional parsed per-fragment bit amounts used when <paramref name="spawnMode"/> is <see cref="CupCheermoteSpawnMode.PerCheermoteFragment"/>.</param>
    /// <param name="maxTokensPerDrop">Maximum tokens emitted.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The resolved, capped list of <see cref="CupTokenVisual"/> entries.</returns>
    public async ValueTask<IReadOnlyList<CupTokenVisual>> ResolveCheerTokensAsync(
        Guid workspaceId,
        string? broadcasterId,
        string prefix,
        int totalBits,
        string theme = "dark",
        CupCheermoteSpawnMode spawnMode = CupCheermoteSpawnMode.DenominationBreakdown,
        IReadOnlyList<int>? fragmentBitAmounts = null,
        int maxTokensPerDrop = 50,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty || totalBits <= 0 || maxTokensPerDrop <= 0)
        {
            return [];
        }

        string effectivePrefix = string.IsNullOrWhiteSpace(prefix) ? "Cheer" : prefix.Trim();
        string normalizedTheme = string.Equals(theme?.Trim(), "light", StringComparison.OrdinalIgnoreCase) ? "light" : "dark";

        TwitchWorkspaceSessionLease? lease = await this.AcquireLeaseAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return [];
        }

        await using (lease.ConfigureAwait(false))
        {
            try
            {
                string? targetBroadcasterId = string.IsNullOrWhiteSpace(broadcasterId)
                    ? lease.BroadcasterId
                    : broadcasterId.Trim();

                ResponseData<Cheermote>? response = await this._getCheermotesAsync(lease.TwitchSession, targetBroadcasterId).ConfigureAwait(false);
                if (response?.Data is not { Count: > 0 })
                {
                    return [];
                }

                Cheermote? matched = response.Data.FirstOrDefault(c =>
                    string.Equals(c.Prefix, effectivePrefix, StringComparison.OrdinalIgnoreCase))
                    ?? response.Data[0];

                List<(int MinBits, Uri StaticUri, string? ColorString)> resolvedTiers = ExtractStaticTiers(matched, normalizedTheme);
                if (resolvedTiers.Count == 0)
                {
                    return [];
                }

                string resolvedPrefix = string.IsNullOrWhiteSpace(matched.Prefix) ? effectivePrefix : matched.Prefix.Trim();

                if (spawnMode == CupCheermoteSpawnMode.PerCheermoteFragment && fragmentBitAmounts is { Count: > 0 })
                {
                    int cap = Math.Min(fragmentBitAmounts.Count, maxTokensPerDrop);
                    List<CupTokenVisual> fragTokens = new(cap);
                    for (int i = 0; i < cap; i++)
                    {
                        int bits = fragmentBitAmounts[i];
                        if (bits <= 0)
                        {
                            continue;
                        }

                        (int minBits, Uri staticUri, string? colorHex) = MatchTier(resolvedTiers, bits);
                        string iconKey = BuildIconKey(resolvedPrefix, minBits, normalizedTheme);
                        this._iconRegistry.RegisterProviderIcon(iconKey, staticUri);

                        fragTokens.Add(new CupTokenVisual(
                            ProviderIconKey: iconKey,
                            Label: $"{resolvedPrefix}{bits}",
                            SizePx: ResolveSizeForBits(minBits),
                            TintColor: colorHex));
                    }

                    return fragTokens.AsReadOnly();
                }

                int[] denominations = resolvedTiers.Count > 0
                    ? [.. resolvedTiers.Select(static t => t.MinBits).OrderByDescending(static b => b)]
                    : _standardDenominations;

                List<int> breakdown = Decompose(totalBits, denominations, maxTokensPerDrop);
                List<CupTokenVisual> result = new(breakdown.Count);
                foreach (int denom in breakdown)
                {
                    (int minBits, Uri staticUri, string? colorHex) = MatchTier(resolvedTiers, denom);
                    string iconKey = BuildIconKey(resolvedPrefix, minBits, normalizedTheme);
                    this._iconRegistry.RegisterProviderIcon(iconKey, staticUri);

                    result.Add(new CupTokenVisual(
                        ProviderIconKey: iconKey,
                        Label: $"{resolvedPrefix}{denom}",
                        SizePx: ResolveSizeForBits(minBits),
                        TintColor: colorHex));
                }

                return result.AsReadOnly();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogCheermoteFetchFailure(this._logger, workspaceId, effectivePrefix, ex);
                return [];
            }
        }
    }

    /// <summary>
    /// Acquires a <see cref="TwitchWorkspaceSessionLease"/> from the explicit override or DI scope factory.
    /// </summary>
    private async ValueTask<TwitchWorkspaceSessionLease?> AcquireLeaseAsync(
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        if (this._sessionProvider is not null)
        {
            return await this._sessionProvider.GetSessionAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        }

        if (this._scopeFactory is null)
        {
            return null;
        }

        AsyncServiceScope scope = this._scopeFactory.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            ITwitchWorkspaceSessionProvider? provider = scope.ServiceProvider.GetService<ITwitchWorkspaceSessionProvider>();
            return provider is null
                ? null
                : await provider.GetSessionAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Extracts static <c>light</c> or <c>dark</c> tier image URIs ordered ascending by <see cref="CheermoteTier.MinBits"/>.
    /// </summary>
    private static List<(int MinBits, Uri StaticUri, string? ColorString)> ExtractStaticTiers(
        Cheermote cheermote,
        string theme)
    {
        if (cheermote.Tiers is null || cheermote.Tiers.Count == 0)
        {
            return [];
        }

        List<(int MinBits, Uri StaticUri, string? ColorString)> tiers = [];
        foreach (CheermoteTier tier in cheermote.Tiers)
        {
            if (tier.MinBits is not int minBits || minBits <= 0)
            {
                continue;
            }

            CheermoteImageSet? imageSet = string.Equals(theme, "light", StringComparison.OrdinalIgnoreCase)
                ? tier.Images?.Light ?? tier.Images?.Dark
                : tier.Images?.Dark ?? tier.Images?.Light;

            CheermoteImageUris? uris = imageSet?.Static ?? imageSet?.Animated;
            Uri? selected = uris?.Uri4X ?? uris?.Uri3X ?? uris?.Uri2X ?? uris?.Uri1P5X ?? uris?.Uri1X;
            if (selected is null)
            {
                continue;
            }

            tiers.Add((minBits, selected, tier.ColorString));
        }

        tiers.Sort(static (a, b) => a.MinBits.CompareTo(b.MinBits));
        return tiers;
    }

    /// <summary>
    /// Selects the highest tier whose minimum bits does not exceed <paramref name="bits"/>.
    /// </summary>
    private static (int MinBits, Uri StaticUri, string? ColorString) MatchTier(
        List<(int MinBits, Uri StaticUri, string? ColorString)> ascendingTiers,
        int bits)
    {
        (int MinBits, Uri StaticUri, string? ColorString) selected = ascendingTiers[0];
        foreach ((int MinBits, Uri StaticUri, string? ColorString) tier in ascendingTiers)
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
    /// Decomposes total bits greedily across descending denominations capped at <paramref name="maxTokens"/>.
    /// </summary>
    private static List<int> Decompose(int totalBits, int[] descendingDenominations, int maxTokens)
    {
        int remaining = totalBits;
        List<int> tokens = new(Math.Min(maxTokens, 64));

        foreach (int denom in descendingDenominations)
        {
            while (remaining >= denom && tokens.Count < maxTokens)
            {
                tokens.Add(denom);
                remaining -= denom;
            }

            if (tokens.Count >= maxTokens)
            {
                break;
            }
        }

        return tokens;
    }

    /// <summary>
    /// Builds a canonical symbolic provider icon key for a Twitch cheermote tier and theme.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Symbolic provider icon keys are normalized to lowercase invariant.")]
    private static string BuildIconKey(string prefix, int minBits, string theme) =>
        $"twitch:{prefix.ToLowerInvariant()}:{minBits}:{theme}";

    /// <summary>
    /// Computes rendered diameter in pixels based on tier denomination.
    /// </summary>
    private static int ResolveSizeForBits(int minBits) => minBits switch
    {
        >= 10000 => 48,
        >= 5000 => 44,
        >= 1000 => 40,
        >= 100 => 34,
        _ => 28,
    };

    /// <summary>
    /// Logs a non-fatal Twitch Helix cheermote fetch failure.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Debug, Message = "Failed to fetch Twitch cheermotes for workspace {WorkspaceId} prefix '{Prefix}'.")]
    private static partial void LogCheermoteFetchFailure(ILogger logger, Guid workspaceId, string prefix, Exception exception);
}
