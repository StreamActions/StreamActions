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
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using StreamActions.Abstractions.Storage;
using StreamActions.YouTube.Api.Common;
using StreamActions.YouTube.Api.LatestVideos;
using StreamActions.YouTube.UI.Abstractions;
using StreamActions.YouTube.UI.Plugins;

namespace StreamActions.YouTube.UI.Services;

/// <summary>
/// Quota-efficient read-only service retrieving a channel's latest videos and Shorts using
/// <see cref="YouTubeLatestVideosClient.GetLatestAsync"/> (never <c>search.list</c>), with <see cref="IWorkspaceKeyValueStore"/>
/// persistence for immutable <c>UploadsPlaylistId</c> values and <see cref="HybridCache"/> query caching.
/// </summary>
public sealed class YouTubeLatestVideosService : IYouTubeLatestVideosService
{
    #region Public Constants

    /// <summary>
    /// Key-value table name storing cached YouTube channel metadata.
    /// </summary>
    public const string ChannelMetadataTableName = "youtube_channels";

    /// <summary>
    /// Key-value variable storing a channel's immutable uploads playlist ID.
    /// </summary>
    public const string UploadsPlaylistVariableName = "uploads_playlist_id";

    #endregion Public Constants

    #region Private Fields

    /// <summary>
    /// Optional DI scope factory used to acquire scoped <see cref="IYouTubeWorkspaceSessionProvider"/> instances.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Optional direct <see cref="IYouTubeWorkspaceSessionProvider"/> override for testing.
    /// </summary>
    private readonly IYouTubeWorkspaceSessionProvider? _sessionProvider;

    /// <summary>
    /// Optional workspace key-value store persisting channel uploads playlist IDs.
    /// </summary>
    private readonly IWorkspaceKeyValueStore? _keyValueStore;

    /// <summary>
    /// Optional <see cref="HybridCache"/> caching latest-video query results and playlist IDs.
    /// </summary>
    private readonly HybridCache? _hybridCache;

    /// <summary>
    /// Plugin options governing cache TTL and optional public API key fallback.
    /// </summary>
    private readonly YouTubePluginOptions _options;

    /// <summary>
    /// Optional endpoint options for custom base URIs in tests.
    /// </summary>
    private readonly YouTubeOAuthEndpointOptions _endpoints;

    /// <summary>
    /// Quota budget service used when falling back to a public API key session.
    /// </summary>
    private readonly IYouTubeQuotaBudgetService _quotaBudgetService;

    /// <summary>
    /// Time provider passed to fallback sessions.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="YouTubeLatestVideosService"/> class for dependency injection.
    /// </summary>
    /// <param name="scopeFactory">Optional DI scope factory.</param>
    /// <param name="keyValueStore">Optional workspace key-value store.</param>
    /// <param name="hybridCache">Optional <see cref="HybridCache"/>.</param>
    /// <param name="quotaBudgetService">Optional quota budget service.</param>
    /// <param name="options">Optional plugin options.</param>
    /// <param name="endpointOptions">Optional endpoint overrides.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    [ActivatorUtilitiesConstructor]
    public YouTubeLatestVideosService(
        IServiceScopeFactory? scopeFactory = null,
        IWorkspaceKeyValueStore? keyValueStore = null,
        HybridCache? hybridCache = null,
        IYouTubeQuotaBudgetService? quotaBudgetService = null,
        IOptions<YouTubePluginOptions>? options = null,
        IOptions<YouTubeOAuthEndpointOptions>? endpointOptions = null,
        TimeProvider? timeProvider = null)
    {
        this._scopeFactory = scopeFactory;
        this._keyValueStore = keyValueStore;
        this._hybridCache = hybridCache;
        this._quotaBudgetService = quotaBudgetService ?? new YouTubeQuotaBudgetService(options, timeProvider);
        this._options = options?.Value ?? new YouTubePluginOptions();
        this._endpoints = endpointOptions?.Value ?? new YouTubeOAuthEndpointOptions();
        this._timeProvider = timeProvider ?? TimeProvider.System;
    }

    #endregion Public Constructors

    #region Internal Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="YouTubeLatestVideosService"/> class with explicit test doubles.
    /// </summary>
    /// <param name="sessionProvider">The workspace session provider.</param>
    /// <param name="keyValueStore">Optional workspace key-value store.</param>
    /// <param name="hybridCache">Optional <see cref="HybridCache"/>.</param>
    /// <param name="quotaBudgetService">Optional quota budget service.</param>
    /// <param name="options">Optional plugin options.</param>
    /// <param name="endpointOptions">Optional endpoint overrides.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    internal YouTubeLatestVideosService(
        IYouTubeWorkspaceSessionProvider sessionProvider,
        IWorkspaceKeyValueStore? keyValueStore = null,
        HybridCache? hybridCache = null,
        IYouTubeQuotaBudgetService? quotaBudgetService = null,
        YouTubePluginOptions? options = null,
        YouTubeOAuthEndpointOptions? endpointOptions = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(sessionProvider);

        this._sessionProvider = sessionProvider;
        this._keyValueStore = keyValueStore;
        this._hybridCache = hybridCache;
        this._quotaBudgetService = quotaBudgetService ?? new YouTubeQuotaBudgetService(options, timeProvider);
        this._options = options ?? new YouTubePluginOptions();
        this._endpoints = endpointOptions ?? new YouTubeOAuthEndpointOptions();
        this._timeProvider = timeProvider ?? TimeProvider.System;
    }

    #endregion Internal Constructors

    #region Public Methods

    /// <inheritdoc/>
    public async ValueTask<YouTubeLatestVideosResult> GetLatestAsync(
        Guid workspaceId,
        YouTubeLatestVideosQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        YouTubeLatestVideosQuery effectiveQuery = query ?? new YouTubeLatestVideosQuery();
        int maxResults = Math.Clamp(effectiveQuery.MaxResults, 1, 50);

        if (this._hybridCache is not null)
        {
            string cacheKey = BuildQueryCacheKey(workspaceId, effectiveQuery, maxResults);
            HybridCacheEntryOptions cacheOptions = new()
            {
                Expiration = this._options.LatestVideosCacheTtl > TimeSpan.Zero
                    ? this._options.LatestVideosCacheTtl
                    : TimeSpan.FromMinutes(10),
            };

            return await this._hybridCache.GetOrCreateAsync(
                cacheKey,
                async ct => await this.FetchLatestCoreAsync(workspaceId, effectiveQuery, maxResults, ct).ConfigureAwait(false),
                cacheOptions,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        return await this.FetchLatestCoreAsync(workspaceId, effectiveQuery, maxResults, cancellationToken).ConfigureAwait(false);
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Executes the underlying uploads-playlist lookup and <see cref="YouTubeLatestVideosClient.GetLatestAsync"/> query.
    /// </summary>
    private async ValueTask<YouTubeLatestVideosResult> FetchLatestCoreAsync(
        Guid workspaceId,
        YouTubeLatestVideosQuery query,
        int maxResults,
        CancellationToken cancellationToken)
    {
        AcquiredSession acquired = await this.AcquireSessionAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        await using (acquired.ConfigureAwait(false))
        {
            YouTubeSession? session = acquired.Lease?.YouTubeSession;
            YouTubeSession? fallbackSession = null;

            string? channelId = !string.IsNullOrWhiteSpace(query.ChannelId)
                ? query.ChannelId.Trim()
                : acquired.Lease?.ChannelId;

            if (session is null)
            {
                if (string.IsNullOrWhiteSpace(this._options.PublicApiKey) || string.IsNullOrWhiteSpace(channelId))
                {
                    return new YouTubeLatestVideosResult { UploadsPlaylistId = null, Videos = [] };
                }

                fallbackSession = new YouTubeSession
                {
                    ApiKey = this._options.PublicApiKey,
                    CancellationToken = cancellationToken,
                    CustomBaseUri = this._endpoints.CustomApiBaseUri,
                    OnQuotaConsumed = (op, cost) => this._quotaBudgetService.RecordConsumption("public_api_key", op, cost),
                    TimeProvider = this._timeProvider,
                    Token = YouTubeToken.Empty,
                };
                session = fallbackSession;
            }

            try
            {
                if (string.IsNullOrWhiteSpace(channelId))
                {
                    return new YouTubeLatestVideosResult { UploadsPlaylistId = null, Videos = [] };
                }

                string? cachedPlaylistId = await this.GetCachedUploadsPlaylistIdAsync(workspaceId, channelId, cancellationToken).ConfigureAwait(false);

                YouTubeLatestVideosResult result = await YouTubeLatestVideosClient.GetLatestAsync(
                    session,
                    channelId,
                    new YouTubeLatestVideosOptions
                    {
                        FilterType = query.FilterType,
                        MaxResults = maxResults,
                        ExcludeLive = query.ExcludeLive,
                        TitleQuery = query.TitleQuery,
                        Tag = query.Tag,
                        UploadsPlaylistId = cachedPlaylistId,
                    }).ConfigureAwait(false);

                if (!string.IsNullOrWhiteSpace(result.UploadsPlaylistId)
                    && !string.Equals(cachedPlaylistId, result.UploadsPlaylistId, StringComparison.Ordinal))
                {
                    await this.SaveCachedUploadsPlaylistIdAsync(workspaceId, channelId, result.UploadsPlaylistId, cancellationToken).ConfigureAwait(false);
                }

                return result;
            }
            finally
            {
                fallbackSession?.Dispose();
            }
        }
    }

    /// <summary>
    /// Retrieves a previously cached <c>UploadsPlaylistId</c> from <see cref="_hybridCache"/> or <see cref="_keyValueStore"/>.
    /// </summary>
    private async ValueTask<string?> GetCachedUploadsPlaylistIdAsync(
        Guid workspaceId,
        string channelId,
        CancellationToken cancellationToken)
    {
        if (this._hybridCache is not null)
        {
            string? fromHybrid = await this._hybridCache.GetOrCreateAsync<string?>(
                $"yt:uploads_playlist:{workspaceId}:{channelId}",
                async ct => this._keyValueStore is not null && workspaceId != Guid.Empty
                    ? await this._keyValueStore.GetStringAsync(workspaceId, ChannelMetadataTableName, channelId, UploadsPlaylistVariableName, null, ct).ConfigureAwait(false)
                    : null,
                new HybridCacheEntryOptions { Expiration = TimeSpan.FromHours(12) },
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (!string.IsNullOrWhiteSpace(fromHybrid))
            {
                return fromHybrid.Trim();
            }
        }

        if (this._keyValueStore is not null && workspaceId != Guid.Empty)
        {
            string? fromStore = await this._keyValueStore
                .GetStringAsync(workspaceId, ChannelMetadataTableName, channelId, UploadsPlaylistVariableName, null, cancellationToken)
                .ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(fromStore))
            {
                return fromStore.Trim();
            }
        }

        return null;
    }

    /// <summary>
    /// Persists the resolved <c>UploadsPlaylistId</c> into <see cref="_keyValueStore"/> and <see cref="_hybridCache"/>.
    /// </summary>
    private async ValueTask SaveCachedUploadsPlaylistIdAsync(
        Guid workspaceId,
        string channelId,
        string uploadsPlaylistId,
        CancellationToken cancellationToken)
    {
        if (this._keyValueStore is not null && workspaceId != Guid.Empty)
        {
            await this._keyValueStore
                .SetAsync(workspaceId, ChannelMetadataTableName, channelId, UploadsPlaylistVariableName, uploadsPlaylistId, cancellationToken)
                .ConfigureAwait(false);
        }

        if (this._hybridCache is not null)
        {
            await this._hybridCache.SetAsync(
                $"yt:uploads_playlist:{workspaceId}:{channelId}",
                uploadsPlaylistId,
                new HybridCacheEntryOptions { Expiration = TimeSpan.FromHours(12) },
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Builds a deterministic cache key for a latest-videos query.
    /// </summary>
    private static string BuildQueryCacheKey(Guid workspaceId, YouTubeLatestVideosQuery query, int maxResults) =>
        $"yt:latest:{workspaceId}:{(int)query.FilterType}:{maxResults}:{(query.ExcludeLive ? 1 : 0)}:{query.ChannelId?.Trim() ?? string.Empty}:{query.TitleQuery?.Trim() ?? string.Empty}:{query.Tag?.Trim() ?? string.Empty}";

    /// <summary>
    /// Acquires a <see cref="YouTubeWorkspaceSessionLease"/> from the explicit provider or DI scope factory.
    /// </summary>
    private async ValueTask<AcquiredSession> AcquireSessionAsync(
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        if (workspaceId == Guid.Empty)
        {
            return default;
        }

        if (this._sessionProvider is not null)
        {
            YouTubeWorkspaceSessionLease? directLease = await this._sessionProvider
                .GetSessionAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);
            return new AcquiredSession(scope: null, directLease);
        }

        if (this._scopeFactory is null)
        {
            return default;
        }

        AsyncServiceScope scope = this._scopeFactory.CreateAsyncScope();
        try
        {
            IYouTubeWorkspaceSessionProvider? provider = scope.ServiceProvider.GetService<IYouTubeWorkspaceSessionProvider>();
            if (provider is null)
            {
                await scope.DisposeAsync().ConfigureAwait(false);
                return default;
            }

            YouTubeWorkspaceSessionLease? lease = await provider
                .GetSessionAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);

            if (lease is null)
            {
                await scope.DisposeAsync().ConfigureAwait(false);
                return default;
            }

            return new AcquiredSession(scope, lease);
        }
        catch
        {
            await scope.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    #endregion Private Methods

    #region Nested Types

    /// <summary>
    /// Holds an acquired <see cref="YouTubeWorkspaceSessionLease"/> and its owning <see cref="AsyncServiceScope"/>, if created.
    /// </summary>
    private readonly struct AcquiredSession(AsyncServiceScope? scope, YouTubeWorkspaceSessionLease? lease) : IAsyncDisposable
    {
        /// <summary>
        /// Optional DI async scope owning the resolved <see cref="IYouTubeWorkspaceSessionProvider"/>.
        /// </summary>
        private readonly AsyncServiceScope? _scope = scope;

        /// <summary>
        /// Gets the acquired <see cref="YouTubeWorkspaceSessionLease"/>, if available.
        /// </summary>
        public YouTubeWorkspaceSessionLease? Lease { get; } = lease;

        /// <inheritdoc/>
        public async ValueTask DisposeAsync()
        {
            if (this.Lease is not null)
            {
                await this.Lease.DisposeAsync().ConfigureAwait(false);
            }

            if (this._scope.HasValue)
            {
                await this._scope.Value.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    #endregion Nested Types
}
