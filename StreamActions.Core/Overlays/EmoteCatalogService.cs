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

using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace StreamActions.Core.Overlays;

/// <summary>
/// Default <see cref="IEmoteCatalogService"/> aggregating <see cref="IEmoteProvider"/> instances,
/// caching catalogs in <see cref="HybridCache"/>, building <see cref="FrozenDictionary{TKey, TValue}"/> lookups,
/// and enforcing operator filters, flood caps, cooldowns, and CSS class validation.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="EmoteCatalogService"/> class.
/// </para>
/// </remarks>
/// <param name="providers">Registered emote providers.</param>
/// <param name="cache">HybridCache instance caching provider catalogs.</param>
/// <param name="endpointOptions">Optional cache duration configuration.</param>
/// <param name="timeProvider">Optional time provider for cooldown and lookup TTL evaluation.</param>
/// <param name="logger">Optional logger instance.</param>
public sealed partial class EmoteCatalogService(
    IEnumerable<IEmoteProvider> providers,
    HybridCache cache,
    IOptions<EmoteProviderEndpointOptions>? endpointOptions = null,
    TimeProvider? timeProvider = null,
    ILogger<EmoteCatalogService>? logger = null) : IEmoteCatalogService
{
    /// <summary>
    /// Registered emote providers ordered deterministically.
    /// </summary>
    private readonly IReadOnlyList<IEmoteProvider> _providers = [.. providers ?? throw new ArgumentNullException(nameof(providers))];

    /// <summary>
    /// HybridCache storing per-provider global and channel emote lists.
    /// </summary>
    private readonly HybridCache _cache = cache ?? throw new ArgumentNullException(nameof(cache));

    /// <summary>
    /// Time provider controlling per-user cooldowns and frozen-lookup expiry.
    /// </summary>
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <summary>
    /// Cache TTL applied to provider catalog entries.
    /// </summary>
    private readonly TimeSpan _cacheDuration = endpointOptions?.Value.CacheDuration > TimeSpan.Zero
        ? endpointOptions.Value.CacheDuration
        : TimeSpan.FromMinutes(15);

    /// <summary>
    /// Logger for catalog aggregation diagnostics.
    /// </summary>
    private readonly ILogger<EmoteCatalogService> _logger = logger ?? NullLogger<EmoteCatalogService>.Instance;

    /// <summary>
    /// In-memory cache of compiled <see cref="FrozenDictionary{TKey, TValue}"/> lookups keyed by workspace, channel, and provider set.
    /// </summary>
    private readonly ConcurrentDictionary<string, CachedFrozenLookup> _frozenLookups = new(StringComparer.Ordinal);

    /// <summary>
    /// Tracks the last emote burst timestamp per <c>(WorkspaceId, ChannelId, SenderUserId)</c> for cooldown enforcement.
    /// </summary>
    private readonly ConcurrentDictionary<(Guid WorkspaceId, string ChannelId, string SenderUserId), DateTimeOffset> _userCooldowns = new();

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Provider identifiers are normalized to lowercase invariant.")]
    public async ValueTask<FrozenDictionary<string, IReadOnlyList<EmoteDescriptor>>> GetChannelLookupAsync(
        Guid workspaceId,
        string channelId,
        IReadOnlyList<string>? enabledProviders = null,
        CancellationToken cancellationToken = default)
    {
        string normalizedChannel = string.IsNullOrWhiteSpace(channelId) ? string.Empty : channelId.Trim();
        List<IEmoteProvider> selectedProviders = this.SelectProviders(enabledProviders);
        if (selectedProviders.Count == 0)
        {
            return FrozenDictionary<string, IReadOnlyList<EmoteDescriptor>>.Empty;
        }

        string providersKey = string.Join('|', selectedProviders.Select(static p => p.PlatformId.ToLowerInvariant()).OrderBy(static x => x, StringComparer.Ordinal));
        string lookupKey = $"{workspaceId:N}:{normalizedChannel}:{providersKey}";
        DateTimeOffset now = this._timeProvider.GetUtcNow();

        if (this._frozenLookups.TryGetValue(lookupKey, out CachedFrozenLookup? cached) && cached.ExpiresAtUtc > now)
        {
            return cached.Lookup;
        }

        HybridCacheEntryOptions cacheEntryOptions = new()
        {
            Expiration = this._cacheDuration,
            LocalCacheExpiration = this._cacheDuration,
        };

        Dictionary<string, List<EmoteDescriptor>> byCode = new(StringComparer.Ordinal);

        foreach (IEmoteProvider provider in selectedProviders)
        {
            if (!string.IsNullOrWhiteSpace(normalizedChannel))
            {
                string channelCacheKey = BuildChannelCacheKey(workspaceId, provider.PlatformId, normalizedChannel);
                IReadOnlyList<EmoteDescriptor> channelEmotes = await this._cache.GetOrCreateAsync(
                    channelCacheKey,
                    (Provider: provider, WorkspaceId: workspaceId, ChannelId: normalizedChannel),
                    static async (state, ct) => await state.Provider.GetChannelEmotesAsync(state.WorkspaceId, state.ChannelId, ct).ConfigureAwait(false),
                    cacheEntryOptions,
                    cancellationToken: cancellationToken).ConfigureAwait(false);

                AddEmotes(byCode, channelEmotes);
            }

            string globalCacheKey = BuildGlobalCacheKey(provider.PlatformId);
            IReadOnlyList<EmoteDescriptor> globalEmotes = await this._cache.GetOrCreateAsync(
                globalCacheKey,
                provider,
                static async (prov, ct) => await prov.GetGlobalEmotesAsync(ct).ConfigureAwait(false),
                cacheEntryOptions,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            AddEmotes(byCode, globalEmotes);
        }

        FrozenDictionary<string, IReadOnlyList<EmoteDescriptor>> frozen = byCode.ToFrozenDictionary(
            static kvp => kvp.Key,
            static kvp => (IReadOnlyList<EmoteDescriptor>)kvp.Value.AsReadOnly(),
            StringComparer.Ordinal);

        this._frozenLookups[lookupKey] = new CachedFrozenLookup(frozen, now + this._cacheDuration);
        return frozen;
    }

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform and channel identifiers are normalized to lowercase invariant.")]
    public async ValueTask<EmoteMatchResult> MatchEmotesAsync(
        EmoteMatchRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        FlyingEmotesFilterOptions options = request.Options ?? new FlyingEmotesFilterOptions();
        HashSet<string> enabledProviders = BuildProviderSet(options.EnabledProviders);
        if (enabledProviders.Count == 0)
        {
            return new EmoteMatchResult(IsCooldownBlocked: false, []);
        }

        HashSet<string> allowlist = BuildTokenFilterSet(options.Allowlist);
        HashSet<string> denylist = BuildTokenFilterSet(options.Denylist);
        int maxPerMessage = Math.Max(1, options.MaxEmotesPerMessage);

        Dictionary<string, Queue<EmoteDescriptor>> nativeByCode = new(StringComparer.Ordinal);
        List<EmoteDescriptor> allNativeCandidates = [];
        if (request.NativeFragments is { Count: > 0 })
        {
            foreach (NativeChatEmoteFragment frag in request.NativeFragments)
            {
                if (string.IsNullOrWhiteSpace(frag.Code) || string.IsNullOrWhiteSpace(frag.EmoteId))
                {
                    continue;
                }

                EmoteDescriptor descriptor = new(
                    EmoteId: frag.EmoteId.Trim(),
                    Code: frag.Code.Trim(),
                    PlatformId: string.IsNullOrWhiteSpace(frag.PlatformId)
                        ? (string.IsNullOrWhiteSpace(request.PlatformId) ? string.Empty : request.PlatformId.Trim().ToLowerInvariant())
                        : frag.PlatformId.Trim().ToLowerInvariant(),
                    ImageUrl: frag.ImageUrl,
                    IsAnimated: frag.IsAnimated,
                    SetId: null,
                    IsGlobal: frag.IsGlobal,
                    StaticImageUrl: frag.StaticImageUrl);

                if (!PassesFilters(descriptor, enabledProviders, options.Scope, allowlist, denylist))
                {
                    continue;
                }

                if (!nativeByCode.TryGetValue(descriptor.Code, out Queue<EmoteDescriptor>? queue))
                {
                    queue = new Queue<EmoteDescriptor>();
                    nativeByCode[descriptor.Code] = queue;
                }

                queue.Enqueue(descriptor);
                allNativeCandidates.Add(descriptor);
            }
        }

        FrozenDictionary<string, IReadOnlyList<EmoteDescriptor>> lookup = await this
            .GetChannelLookupAsync(request.WorkspaceId, request.ChannelId, options.EnabledProviders, cancellationToken)
            .ConfigureAwait(false);

        List<EmoteDescriptor> matched = [];
        if (!string.IsNullOrWhiteSpace(request.MessageText))
        {
            string[] tokens = request.MessageText.Split(
                (char[]?)null,
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            foreach (string token in tokens)
            {
                if (matched.Count >= maxPerMessage)
                {
                    break;
                }

                if (nativeByCode.TryGetValue(token, out Queue<EmoteDescriptor>? nativeQueue) && nativeQueue.Count > 0)
                {
                    matched.Add(nativeQueue.Dequeue());
                    continue;
                }

                if (lookup.TryGetValue(token, out IReadOnlyList<EmoteDescriptor>? candidates))
                {
                    foreach (EmoteDescriptor candidate in candidates)
                    {
                        if (PassesFilters(candidate, enabledProviders, options.Scope, allowlist, denylist))
                        {
                            matched.Add(candidate);
                            break;
                        }
                    }
                }
            }
        }

        if (matched.Count < maxPerMessage && allNativeCandidates.Count > 0)
        {
            foreach (Queue<EmoteDescriptor> remaining in nativeByCode.Values)
            {
                while (remaining.Count > 0 && matched.Count < maxPerMessage)
                {
                    matched.Add(remaining.Dequeue());
                }

                if (matched.Count >= maxPerMessage)
                {
                    break;
                }
            }
        }

        if (matched.Count == 0)
        {
            return new EmoteMatchResult(IsCooldownBlocked: false, []);
        }

        if (options.PerUserCooldownSeconds > 0 && !string.IsNullOrWhiteSpace(request.SenderUserId))
        {
            DateTimeOffset now = this._timeProvider.GetUtcNow();
            (Guid, string, string) cooldownKey = (
                request.WorkspaceId,
                request.ChannelId.Trim().ToLowerInvariant(),
                request.SenderUserId.Trim().ToLowerInvariant());

            if (this._userCooldowns.TryGetValue(cooldownKey, out DateTimeOffset lastBurstUtc)
                && lastBurstUtc.AddSeconds(options.PerUserCooldownSeconds) > now)
            {
                LogCooldownBlocked(this._logger, request.WorkspaceId, cooldownKey.Item3);
                return new EmoteMatchResult(IsCooldownBlocked: true, []);
            }

            this._userCooldowns[cooldownKey] = now;
        }

        int minSize = Math.Clamp(options.MinSizePx, 16, 256);
        int maxSize = Math.Clamp(Math.Max(minSize, options.MaxSizePx), minSize, 256);

        List<MatchedEmoteParticle> particles = new(matched.Count);
        for (int i = 0; i < matched.Count; i++)
        {
            EmoteDescriptor emote = matched[i];
            bool useStatic = !options.PreferAnimated && emote.StaticImageUrl is not null;
            Uri selectedUri = useStatic ? emote.StaticImageUrl! : emote.ImageUrl;
            bool isAnimated = options.PreferAnimated && emote.IsAnimated;

            int sizePx = minSize == maxSize
                ? minSize
                : request.RandomSizeSeed.HasValue
                    ? minSize + (Math.Abs(unchecked(request.RandomSizeSeed.Value + (i * 31))) % (maxSize - minSize + 1))
                    : RandomNumberGenerator.GetInt32(minSize, maxSize + 1);

            string? cssClass = this.ResolveValidatedCssClass(emote, options.EmoteCssClassMap);
            particles.Add(new MatchedEmoteParticle(
                EmoteId: emote.EmoteId,
                Code: emote.Code,
                PlatformId: emote.PlatformId,
                SelectedImageUrl: selectedUri,
                IsAnimated: isAnimated,
                SizePx: sizePx,
                CssClass: cssClass));
        }

        return new EmoteMatchResult(IsCooldownBlocked: false, particles.AsReadOnly());
    }

    /// <inheritdoc/>
    public string? ValidateCssClassName(string? cssClass)
    {
        if (string.IsNullOrWhiteSpace(cssClass))
        {
            return null;
        }

        string trimmed = cssClass.Trim();
        return ValidCssClassRegex().IsMatch(trimmed) ? trimmed : null;
    }

    /// <inheritdoc/>
    public async ValueTask InvalidateChannelCacheAsync(
        Guid workspaceId,
        string channelId,
        CancellationToken cancellationToken = default)
    {
        string normalizedChannel = string.IsNullOrWhiteSpace(channelId) ? string.Empty : channelId.Trim();
        string prefix = $"{workspaceId:N}:{normalizedChannel}:";

        foreach (string key in this._frozenLookups.Keys)
        {
            if (key.StartsWith(prefix, StringComparison.Ordinal))
            {
                _ = this._frozenLookups.TryRemove(key, out _);
            }
        }

        foreach (IEmoteProvider provider in this._providers)
        {
            await this._cache
                .RemoveAsync(BuildChannelCacheKey(workspaceId, provider.PlatformId, normalizedChannel), cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Selects providers matching <paramref name="enabledProviders"/>, or all providers when <see langword="null"/>.
    /// </summary>
    private List<IEmoteProvider> SelectProviders(IReadOnlyList<string>? enabledProviders)
    {
        if (enabledProviders is null)
        {
            return [.. this._providers];
        }

        HashSet<string> allowed = BuildProviderSet(enabledProviders);
        return allowed.Count == 0
            ? []
            : [.. this._providers.Where(p => allowed.Contains(p.PlatformId))];
    }

    /// <summary>
    /// Resolves and validates a configured CSS class for <paramref name="emote"/>.
    /// </summary>
    private string? ResolveValidatedCssClass(
        EmoteDescriptor emote,
        IReadOnlyDictionary<string, string>? cssClassMap)
    {
        if (cssClassMap is null || cssClassMap.Count == 0)
        {
            return null;
        }

        string compositeKey = $"{emote.PlatformId}:{emote.Code}";
        return cssClassMap.TryGetValue(compositeKey, out string? mapped)
            || cssClassMap.TryGetValue(emote.EmoteId, out mapped)
            || cssClassMap.TryGetValue(emote.Code, out mapped)
            ? this.ValidateCssClassName(mapped)
            : null;
    }

    /// <summary>
    /// Evaluates provider, scope, denylist, and allowlist rules for a candidate <see cref="EmoteDescriptor"/>.
    /// </summary>
    private static bool PassesFilters(
        EmoteDescriptor emote,
        HashSet<string> enabledProviders,
        EmoteScopeFilter scope,
        HashSet<string> allowlist,
        HashSet<string> denylist) =>
        enabledProviders.Contains(emote.PlatformId)
            && (scope != EmoteScopeFilter.GlobalOnly || emote.IsGlobal)
            && (scope != EmoteScopeFilter.ChannelOnly || !emote.IsGlobal)
            && (denylist.Count <= 0 || (!denylist.Contains(emote.Code) && !denylist.Contains(emote.EmoteId)))
            && (allowlist.Count <= 0 || allowlist.Contains(emote.Code) || allowlist.Contains(emote.EmoteId));

    /// <summary>
    /// Adds emotes into the temporary grouping dictionary indexed by exact emote code.
    /// </summary>
    private static void AddEmotes(
        Dictionary<string, List<EmoteDescriptor>> destination,
        IReadOnlyList<EmoteDescriptor> source)
    {
        foreach (EmoteDescriptor emote in source)
        {
            if (string.IsNullOrWhiteSpace(emote.Code))
            {
                continue;
            }

            if (!destination.TryGetValue(emote.Code, out List<EmoteDescriptor>? list))
            {
                list = [];
                destination[emote.Code] = list;
            }

            list.Add(emote);
        }
    }

    /// <summary>
    /// Builds a case-insensitive set of enabled provider identifiers.
    /// </summary>
    private static HashSet<string> BuildProviderSet(IReadOnlyList<string>? providers)
    {
        HashSet<string> set = new(StringComparer.OrdinalIgnoreCase);
        if (providers is null)
        {
            return set;
        }

        foreach (string item in providers)
        {
            if (!string.IsNullOrWhiteSpace(item))
            {
                _ = set.Add(item.Trim());
            }
        }

        return set;
    }

    /// <summary>
    /// Builds a case-insensitive set of allowlist or denylist emote codes/IDs.
    /// </summary>
    private static HashSet<string> BuildTokenFilterSet(IReadOnlyList<string>? values)
    {
        HashSet<string> set = new(StringComparer.OrdinalIgnoreCase);
        if (values is null)
        {
            return set;
        }

        foreach (string item in values)
        {
            if (!string.IsNullOrWhiteSpace(item))
            {
                _ = set.Add(item.Trim());
            }
        }

        return set;
    }

    /// <summary>
    /// Builds the <see cref="HybridCache"/> key for a provider's global emote catalog.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Cache keys use lowercase invariant provider identifiers.")]
    private static string BuildGlobalCacheKey(string platformId) =>
        $"emotes:global:{platformId.Trim().ToLowerInvariant()}";

    /// <summary>
    /// Builds the <see cref="HybridCache"/> key for a provider's channel emote catalog.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Cache keys use lowercase invariant provider identifiers.")]
    private static string BuildChannelCacheKey(Guid workspaceId, string platformId, string channelId) =>
        $"emotes:channel:{workspaceId:N}:{platformId.Trim().ToLowerInvariant()}:{channelId}";

    /// <summary>
    /// Validates safe CSS class identifiers matching <c>^[a-zA-Z_-][a-zA-Z0-9_-]*$</c>.
    /// </summary>
    [GeneratedRegex("^[a-zA-Z_-][a-zA-Z0-9_-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex ValidCssClassRegex();

    /// <summary>
    /// Logs a debug trace when a sender's emote burst is suppressed by per-user cooldown.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Debug, Message = "Flying Emotes cooldown blocked sender {SenderUserId} in workspace {WorkspaceId}.")]
    private static partial void LogCooldownBlocked(ILogger logger, Guid workspaceId, string senderUserId);

    /// <summary>
    /// Cached <see cref="FrozenDictionary{TKey, TValue}"/> lookup paired with its expiration timestamp.
    /// </summary>
    /// <param name="Lookup">The frozen emote lookup dictionary.</param>
    /// <param name="ExpiresAtUtc">UTC expiration timestamp.</param>
    private sealed record CachedFrozenLookup(
        FrozenDictionary<string, IReadOnlyList<EmoteDescriptor>> Lookup,
        DateTimeOffset ExpiresAtUtc);
}
