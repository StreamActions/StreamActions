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
using StreamActions.Abstractions.Actions;
using StreamActions.YouTube.UI.Abstractions;
using System.Globalization;

namespace StreamActions.YouTube.UI.Actions;

/// <summary>
/// Provides memoized YouTube Live read-state predicates for Action Block profile conditions and <see cref="IfActionBlock"/> branches.
/// </summary>
public sealed class YouTubeActionBlockPredicateProvider : IActionBlockPredicateProvider
{
    #region Private Constants

    /// <summary>
    /// Memoization cache key prefix for broadcast state lookups.
    /// </summary>
    private const string _broadcastCachePrefix = "youtube:pred:broadcast:";

    /// <summary>
    /// Memoization cache key prefix for quota snapshot lookups.
    /// </summary>
    private const string _quotaCachePrefix = "youtube:pred:quota:";

    #endregion Private Constants

    #region Private Fields

    /// <summary>
    /// Ordered catalog of all YouTube read-state predicate descriptors.
    /// </summary>
    private static readonly IReadOnlyList<ActionBlockPredicateDescriptor> _descriptors =
    [
        new("YouTube.Stream.IsLive", "YouTube Stream Is Live", ["YouTube", "Stream"], ActionInputKind.Boolean, "True when the workspace's YouTube Live broadcast is currently live."),
        new("YouTube.Stream.Title", "YouTube Stream Title", ["YouTube", "Stream"], ActionInputKind.TemplateString, "The title of the active YouTube Live broadcast."),
        new("YouTube.Stream.ViewerCount", "YouTube Concurrent Viewers", ["YouTube", "Stream"], ActionInputKind.Integer, "Current concurrent viewer count on the active YouTube Live broadcast."),
        new("YouTube.Broadcast.Id", "YouTube Active Broadcast ID", ["YouTube", "Broadcast"], ActionInputKind.TemplateString, "The identifier of the currently active YouTube Live broadcast."),
        new("YouTube.Quota.PercentUsed", "YouTube Daily Quota Used (%)", ["YouTube", "Quota"], ActionInputKind.Decimal, "Percentage of the daily YouTube Data API v3 quota cap consumed for this client ID."),
    ];

    /// <summary>
    /// Case-insensitive lookup dictionary of descriptors keyed by predicate key.
    /// </summary>
    private static readonly Dictionary<string, ActionBlockPredicateDescriptor> _descriptorsByKey =
        _descriptors.ToDictionary(static d => d.Key, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Optional DI scope factory used when <see cref="ActionBlockPredicateContext.ServiceProvider"/> lacks a direct service.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Optional root service provider used for lazy resolution of singleton YouTube services without introducing DI cycles.
    /// </summary>
    private readonly IServiceProvider? _serviceProvider;

    /// <summary>
    /// Optional direct broadcast resolver override for testing.
    /// </summary>
    private readonly IYouTubeBroadcastResolver? _broadcastResolver;

    /// <summary>
    /// Optional direct quota budget service override for testing.
    /// </summary>
    private readonly IYouTubeQuotaBudgetService? _quotaBudgetService;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="YouTubeActionBlockPredicateProvider"/> class for dependency injection.
    /// </summary>
    /// <param name="scopeFactory">Optional DI scope factory.</param>
    /// <param name="serviceProvider">Optional root service provider for lazy singleton service resolution.</param>
    [ActivatorUtilitiesConstructor]
    public YouTubeActionBlockPredicateProvider(
        IServiceScopeFactory? scopeFactory = null,
        IServiceProvider? serviceProvider = null)
    {
        this._scopeFactory = scopeFactory;
        this._serviceProvider = serviceProvider;
    }

    #endregion Public Constructors

    #region Internal Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="YouTubeActionBlockPredicateProvider"/> class with explicit test doubles.
    /// </summary>
    /// <param name="scopeFactory">Optional DI scope factory.</param>
    /// <param name="broadcastResolver">Optional broadcast resolver override.</param>
    /// <param name="quotaBudgetService">Optional quota budget service override.</param>
    internal YouTubeActionBlockPredicateProvider(
        IServiceScopeFactory? scopeFactory,
        IYouTubeBroadcastResolver? broadcastResolver,
        IYouTubeQuotaBudgetService? quotaBudgetService = null)
    {
        this._scopeFactory = scopeFactory;
        this._broadcastResolver = broadcastResolver;
        this._quotaBudgetService = quotaBudgetService;
    }

    #endregion Internal Constructors

    #region Public Methods

    /// <inheritdoc/>
    public IReadOnlyList<ActionBlockPredicateDescriptor> GetPredicates() => _descriptors;

    /// <inheritdoc/>
    public async ValueTask<ActionBlockPredicateResolution> TryResolveAsync(
        string key,
        ActionBlockPredicateContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (string.IsNullOrWhiteSpace(key)
            || !_descriptorsByKey.TryGetValue(key.Trim(), out ActionBlockPredicateDescriptor? descriptor))
        {
            return ActionBlockPredicateResolution.NotHandled;
        }

        string canonicalKey = descriptor.Key;
        if (string.Equals(canonicalKey, "YouTube.Quota.PercentUsed", StringComparison.Ordinal))
        {
            YouTubeQuotaSnapshot? quota = await this.GetOrFetchQuotaAsync(context, cancellationToken).ConfigureAwait(false);
            return ActionBlockPredicateResolution.Found(
                quota?.PercentUsed.ToString(CultureInfo.InvariantCulture));
        }

        YouTubeBroadcastState? broadcast = await this.GetOrFetchBroadcastAsync(context, cancellationToken).ConfigureAwait(false);
        return canonicalKey switch
        {
            "YouTube.Stream.IsLive" => ActionBlockPredicateResolution.Found(broadcast?.IsLive == true ? "true" : "false"),
            "YouTube.Stream.Title" => ActionBlockPredicateResolution.Found(broadcast?.IsLive == true ? broadcast.Title : null),
            "YouTube.Stream.ViewerCount" => ActionBlockPredicateResolution.Found(
                broadcast?.IsLive == true && broadcast.ConcurrentViewers.HasValue
                    ? broadcast.ConcurrentViewers.Value.ToString(CultureInfo.InvariantCulture)
                    : null),
            "YouTube.Broadcast.Id" => ActionBlockPredicateResolution.Found(broadcast?.IsLive == true ? broadcast.BroadcastId : null),
            _ => ActionBlockPredicateResolution.NotHandled,
        };
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Resolves and memoizes the workspace <see cref="YouTubeBroadcastState"/> inside <see cref="ActionBlockPredicateContext.EvaluationCache"/>.
    /// </summary>
    private async ValueTask<YouTubeBroadcastState?> GetOrFetchBroadcastAsync(
        ActionBlockPredicateContext context,
        CancellationToken cancellationToken)
    {
        string cacheKey = $"{_broadcastCachePrefix}{context.WorkspaceId}";
        if (context.EvaluationCache.TryGetValue(cacheKey, out object? cached))
        {
            return cached as YouTubeBroadcastState;
        }

        IYouTubeBroadcastResolver? resolver = this._broadcastResolver
            ?? context.ServiceProvider?.GetService<IYouTubeBroadcastResolver>()
            ?? this._serviceProvider?.GetService<IYouTubeBroadcastResolver>();
        YouTubeBroadcastState? state = resolver is not null
            ? await resolver.GetStateAsync(context.WorkspaceId, cancellationToken).ConfigureAwait(false)
            : null;

        context.EvaluationCache[cacheKey] = state;
        return state;
    }

    /// <summary>
    /// Resolves and memoizes the workspace <see cref="YouTubeQuotaSnapshot"/> inside <see cref="ActionBlockPredicateContext.EvaluationCache"/>.
    /// </summary>
    private async ValueTask<YouTubeQuotaSnapshot?> GetOrFetchQuotaAsync(
        ActionBlockPredicateContext context,
        CancellationToken cancellationToken)
    {
        string cacheKey = $"{_quotaCachePrefix}{context.WorkspaceId}";
        if (context.EvaluationCache.TryGetValue(cacheKey, out object? cached))
        {
            return cached as YouTubeQuotaSnapshot;
        }

        IYouTubeQuotaBudgetService? quotaService = this._quotaBudgetService
            ?? context.ServiceProvider?.GetService<IYouTubeQuotaBudgetService>()
            ?? this._serviceProvider?.GetService<IYouTubeQuotaBudgetService>();
        if (quotaService is null)
        {
            context.EvaluationCache[cacheKey] = null;
            return null;
        }

        string? clientId = null;
        IYouTubeWorkspaceSessionProvider? sessionProvider = context.ServiceProvider?.GetService<IYouTubeWorkspaceSessionProvider>();
        AsyncServiceScope? scope = null;
        try
        {
            if (sessionProvider is null && this._scopeFactory is not null)
            {
                scope = this._scopeFactory.CreateAsyncScope();
                sessionProvider = scope.Value.ServiceProvider.GetService<IYouTubeWorkspaceSessionProvider>();
            }

            if (sessionProvider is not null)
            {
                YouTubeWorkspaceSessionLease? lease = await sessionProvider
                    .GetSessionAsync(context.WorkspaceId, cancellationToken)
                    .ConfigureAwait(false);
                if (lease is not null)
                {
                    await using (lease.ConfigureAwait(false))
                    {
                        clientId = lease.ClientId;
                    }
                }
            }
        }
        finally
        {
            if (scope.HasValue)
            {
                await scope.Value.DisposeAsync().ConfigureAwait(false);
            }
        }

        YouTubeQuotaSnapshot snapshot = quotaService.GetSnapshot(clientId);
        context.EvaluationCache[cacheKey] = snapshot;
        return snapshot;
    }

    #endregion Private Methods
}
