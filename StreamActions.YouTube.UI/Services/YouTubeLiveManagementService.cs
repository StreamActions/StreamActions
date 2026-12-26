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
using StreamActions.YouTube.Api.LatestVideos;
using StreamActions.YouTube.Api.Videos;
using StreamActions.YouTube.UI.Abstractions;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.YouTube.UI.Services;

/// <summary>
/// Aggregates broadcast state, quota snapshots, VOD chapter markers, and latest videos/Shorts
/// for the YouTube Live Blazor management page and dashboard status widget.
/// </summary>
public sealed class YouTubeLiveManagementService : IYouTubeLiveManagementService
{
    #region Private Fields

    /// <summary>
    /// Optional DI scope factory used to acquire scoped <see cref="IYouTubeWorkspaceSessionProvider"/> instances.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Broadcast resolver tracking two-tier polling state.
    /// </summary>
    private readonly IYouTubeBroadcastResolver _broadcastResolver;

    /// <summary>
    /// Quota budget service tracking daily Pacific Time consumption.
    /// </summary>
    private readonly IYouTubeQuotaBudgetService _quotaBudgetService;

    /// <summary>
    /// VOD chapter marker tracker.
    /// </summary>
    private readonly IYouTubeChapterTracker _chapterTracker;

    /// <summary>
    /// Latest videos and Shorts query service.
    /// </summary>
    private readonly IYouTubeLatestVideosService _latestVideosService;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="YouTubeLiveManagementService"/> class.
    /// </summary>
    /// <param name="broadcastResolver">The broadcast resolver.</param>
    /// <param name="quotaBudgetService">The quota budget service.</param>
    /// <param name="chapterTracker">The VOD chapter tracker.</param>
    /// <param name="latestVideosService">The latest videos service.</param>
    /// <param name="scopeFactory">Optional DI scope factory.</param>
    [ActivatorUtilitiesConstructor]
    public YouTubeLiveManagementService(
        IYouTubeBroadcastResolver broadcastResolver,
        IYouTubeQuotaBudgetService quotaBudgetService,
        IYouTubeChapterTracker chapterTracker,
        IYouTubeLatestVideosService latestVideosService,
        IServiceScopeFactory? scopeFactory = null)
    {
        ArgumentNullException.ThrowIfNull(broadcastResolver);
        ArgumentNullException.ThrowIfNull(quotaBudgetService);
        ArgumentNullException.ThrowIfNull(chapterTracker);
        ArgumentNullException.ThrowIfNull(latestVideosService);

        this._broadcastResolver = broadcastResolver;
        this._quotaBudgetService = quotaBudgetService;
        this._chapterTracker = chapterTracker;
        this._latestVideosService = latestVideosService;
        this._scopeFactory = scopeFactory;
    }

    #endregion Public Constructors

    #region Public Methods

    /// <inheritdoc/>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Latest-videos preview failures must not fail the entire management summary load.")]
    public async ValueTask<YouTubeLiveWorkspaceSummary> GetSummaryAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        (bool isConnected, string? clientId) = await this.ProbeWorkspaceConnectionAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        YouTubeBroadcastState? broadcast = await this._broadcastResolver.GetStateAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        YouTubeQuotaSnapshot quota = this._quotaBudgetService.GetSnapshot(clientId);
        IReadOnlyList<YouTubeChapterMarker> chapters = await this._chapterTracker.GetMarkersAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        string formattedChapters = await this._chapterTracker.FormatChaptersBlockAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        bool autoAppend = await this._chapterTracker.GetAutoAppendEnabledAsync(workspaceId, cancellationToken).ConfigureAwait(false);

        IReadOnlyList<Video> latestVideos = [];
        IReadOnlyList<Video> latestShorts = [];

        if (isConnected)
        {
            try
            {
                YouTubeLatestVideosResult videosRes = await this._latestVideosService.GetLatestAsync(
                    workspaceId,
                    new YouTubeLatestVideosQuery(YouTubeVideoFilterType.Video, MaxResults: 5, ExcludeLive: true),
                    cancellationToken).ConfigureAwait(false);
                latestVideos = videosRes.Videos ?? [];

                YouTubeLatestVideosResult shortsRes = await this._latestVideosService.GetLatestAsync(
                    workspaceId,
                    new YouTubeLatestVideosQuery(YouTubeVideoFilterType.Short, MaxResults: 5, ExcludeLive: true),
                    cancellationToken).ConfigureAwait(false);
                latestShorts = shortsRes.Videos ?? [];
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested)
            {
                // Keep summary available even when optional latest-videos preview fails.
            }
        }

        return new YouTubeLiveWorkspaceSummary(
            IsConnected: isConnected,
            Broadcast: broadcast,
            Quota: quota,
            Chapters: chapters,
            FormattedChapters: formattedChapters,
            AutoAppendChaptersOnStreamEnd: autoAppend,
            LatestVideos: latestVideos,
            LatestShorts: latestShorts);
    }

    /// <inheritdoc/>
    public async ValueTask<YouTubeLiveWorkspaceSummary> RefreshBroadcastAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        _ = await this._broadcastResolver.RefreshWorkspaceAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        return await this.GetSummaryAsync(workspaceId, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public ValueTask<YouTubeChapterMarker> AddChapterMarkerAsync(
        Guid workspaceId,
        string label,
        CancellationToken cancellationToken = default) =>
        this._chapterTracker.RecordMarkerAsync(workspaceId, label, "manual", explicitOffset: null, cancellationToken);

    /// <inheritdoc/>
    public ValueTask SetAutoAppendChaptersAsync(
        Guid workspaceId,
        bool enabled,
        CancellationToken cancellationToken = default) =>
        this._chapterTracker.SetAutoAppendEnabledAsync(workspaceId, enabled, cancellationToken);

    /// <inheritdoc/>
    public ValueTask ClearChaptersAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default) =>
        this._chapterTracker.ClearMarkersAsync(workspaceId, cancellationToken);

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Checks whether a YouTube credential lease exists for <paramref name="workspaceId"/> and resolves its <c>ClientId</c>.
    /// </summary>
    private async ValueTask<(bool IsConnected, string? ClientId)> ProbeWorkspaceConnectionAsync(
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        if (workspaceId == Guid.Empty || this._scopeFactory is null)
        {
            return (false, null);
        }

        AsyncServiceScope scope = this._scopeFactory.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            IYouTubeWorkspaceSessionProvider? provider = scope.ServiceProvider.GetService<IYouTubeWorkspaceSessionProvider>();
            if (provider is null)
            {
                return (false, null);
            }

            YouTubeWorkspaceSessionLease? lease = await provider.GetSessionAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            if (lease is null)
            {
                return (false, null);
            }

            await using (lease.ConfigureAwait(false))
            {
                return (true, lease.ClientId);
            }
        }
    }

    #endregion Private Methods
}
