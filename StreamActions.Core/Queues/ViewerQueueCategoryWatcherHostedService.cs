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
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Queues;

/// <summary>
/// Background service subscribing to <see cref="IEventBus"/> for <see cref="NormalizedPlatformEvent"/>
/// (<c>channel.update</c> / <c>core.stream.channel_update</c>) and <see cref="StreamLifecycleChangedEvent"/>
/// (<c>IsOnline == true</c>) to auto-open matching <see cref="EngagementInstanceStatus.Draft"/> viewer queues.
/// </summary>
public sealed partial class ViewerQueueCategoryWatcherHostedService : BackgroundService
{
    /// <summary>
    /// The event bus supplying stream lifecycle and channel update events.
    /// </summary>
    private readonly IEventBus _eventBus;

    /// <summary>
    /// Optional viewer queue store used to query auto-activation candidate drafts.
    /// </summary>
    private readonly IViewerQueueStore? _queueStore;

    /// <summary>
    /// Optional viewer queue service used to open matching queues.
    /// </summary>
    private readonly IViewerQueueService? _queueService;

    /// <summary>
    /// Logger used for category watcher diagnostics.
    /// </summary>
    private readonly ILogger<ViewerQueueCategoryWatcherHostedService> _logger;

    /// <summary>
    /// Active subscription for <see cref="NormalizedPlatformEvent"/> notifications.
    /// </summary>
    private IDisposable? _normalizedSubscription;

    /// <summary>
    /// Active subscription for <see cref="StreamLifecycleChangedEvent"/> notifications.
    /// </summary>
    private IDisposable? _lifecycleSubscription;

    /// <summary>
    /// Initializes a new instance of the <see cref="ViewerQueueCategoryWatcherHostedService"/> class.
    /// </summary>
    /// <param name="eventBus">The event bus.</param>
    /// <param name="queueStore">Optional viewer queue store.</param>
    /// <param name="queueService">Optional viewer queue service.</param>
    /// <param name="logger">Optional logger.</param>
    [ActivatorUtilitiesConstructor]
    public ViewerQueueCategoryWatcherHostedService(
        IEventBus eventBus,
        IViewerQueueStore? queueStore = null,
        IViewerQueueService? queueService = null,
        ILogger<ViewerQueueCategoryWatcherHostedService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(eventBus);

        this._eventBus = eventBus;
        this._queueStore = queueStore;
        this._queueService = queueService;
        this._logger = logger ?? NullLogger<ViewerQueueCategoryWatcherHostedService>.Instance;
    }

    /// <inheritdoc/>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        this.EnsureSubscribed();
        return base.StartAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public override Task StopAsync(CancellationToken cancellationToken)
    {
        this.Unsubscribe();
        return base.StopAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public override void Dispose()
    {
        this.Unsubscribe();
        base.Dispose();
    }

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        this.EnsureSubscribed();
        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal hosted service shutdown.
        }
    }

    /// <summary>
    /// Ensures <see cref="IEventBus"/> subscriptions are registered once.
    /// </summary>
    private void EnsureSubscribed()
    {
        this._normalizedSubscription ??= this._eventBus.Subscribe<NormalizedPlatformEvent>(this.OnNormalizedPlatformEventAsync);
        this._lifecycleSubscription ??= this._eventBus.Subscribe<StreamLifecycleChangedEvent>(this.OnStreamLifecycleChangedAsync);
    }

    /// <summary>
    /// Releases active <see cref="IEventBus"/> subscriptions.
    /// </summary>
    private void Unsubscribe()
    {
        this._normalizedSubscription?.Dispose();
        this._normalizedSubscription = null;
        this._lifecycleSubscription?.Dispose();
        this._lifecycleSubscription = null;
    }

    /// <summary>
    /// Evaluates channel update events for category-bound queue auto-activation.
    /// </summary>
    /// <param name="evt">The normalized platform event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous evaluation.</returns>
    private ValueTask OnNormalizedPlatformEventAsync(
        NormalizedPlatformEvent evt,
        CancellationToken cancellationToken)
    {
        if (!string.Equals(evt.EventType, "channel.update", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(evt.EventType, "core.stream.channel_update", StringComparison.OrdinalIgnoreCase))
        {
            return ValueTask.CompletedTask;
        }

        string? categoryName = GetMetadata(evt.Metadata, "categoryName")
            ?? GetMetadata(evt.Metadata, "gameCategory")
            ?? GetMetadata(evt.Metadata, "game");
        string? categoryId = GetMetadata(evt.Metadata, "categoryId")
            ?? GetMetadata(evt.Metadata, "gameId");

        return this.TryActivateMatchingQueuesAsync(evt.WorkspaceId, categoryName, categoryId, cancellationToken);
    }

    /// <summary>
    /// Evaluates stream-online lifecycle events for category-bound queue auto-activation.
    /// </summary>
    /// <param name="evt">The stream lifecycle event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous evaluation.</returns>
    private ValueTask OnStreamLifecycleChangedAsync(
        StreamLifecycleChangedEvent evt,
        CancellationToken cancellationToken) =>
        !evt.IsOnline
            ? ValueTask.CompletedTask
            : this.TryActivateMatchingQueuesAsync(evt.WorkspaceId, evt.CategoryName, evt.CategoryId, cancellationToken);

    /// <summary>
    /// Matches candidate draft queues in <paramref name="workspaceId"/> against <paramref name="categoryName"/>
    /// or <paramref name="categoryId"/> and opens any matching queues.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="categoryName">The active stream game or category display name.</param>
    /// <param name="categoryId">The active platform category identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes category match keys to lowercase invariant.")]
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Individual queue auto-activation failures must be logged and must not crash the event bus dispatcher.")]
    private async ValueTask TryActivateMatchingQueuesAsync(
        Guid workspaceId,
        string? categoryName,
        string? categoryId,
        CancellationToken cancellationToken)
    {
        if (this._queueStore is null || this._queueService is null || workspaceId == Guid.Empty)
        {
            return;
        }

        string? normalizedCategory = string.IsNullOrWhiteSpace(categoryName)
            ? null
            : categoryName.Trim().ToLowerInvariant();
        string? trimmedCategoryId = string.IsNullOrWhiteSpace(categoryId)
            ? null
            : categoryId.Trim();

        if (normalizedCategory is null && trimmedCategoryId is null)
        {
            return;
        }

        IReadOnlyList<WorkspaceViewerQueue> candidates = await this._queueStore
            .GetAutoActivateCandidatesAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);

        foreach (WorkspaceViewerQueue candidate in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!candidate.AutoActivateOnCategoryMatch || candidate.Status != EngagementInstanceStatus.Draft)
            {
                continue;
            }

            if (!IsCategoryMatch(candidate, normalizedCategory, trimmedCategoryId))
            {
                continue;
            }

            try
            {
                bool? promote = candidate.PromoteToPrimaryOnAutoActivate ? true : null;
                _ = await this._queueService
                    .OpenAsync(workspaceId, candidate.Id, setAsPrimary: promote, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                LogAutoActivateFailed(this._logger, workspaceId, candidate.Id, ex);
            }
        }
    }

    /// <summary>
    /// Determines whether <paramref name="candidate"/> matches <paramref name="normalizedCategory"/> or <paramref name="categoryId"/>.
    /// </summary>
    /// <param name="candidate">The draft queue candidate.</param>
    /// <param name="normalizedCategory">The normalized lowercase invariant category name.</param>
    /// <param name="categoryId">The trimmed platform category identifier.</param>
    /// <returns><see langword="true"/> if matched; otherwise, <see langword="false"/>.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes category match keys to lowercase invariant.")]
    private static bool IsCategoryMatch(
        WorkspaceViewerQueue candidate,
        string? normalizedCategory,
        string? categoryId)
    {
        if (!string.IsNullOrWhiteSpace(categoryId)
            && !string.IsNullOrWhiteSpace(candidate.BoundPlatformCategoryId)
            && string.Equals(candidate.BoundPlatformCategoryId.Trim(), categoryId, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(normalizedCategory))
        {
            string? queueNormalized = !string.IsNullOrWhiteSpace(candidate.NormalizedBoundGameCategory)
                ? candidate.NormalizedBoundGameCategory.Trim().ToLowerInvariant()
                : string.IsNullOrWhiteSpace(candidate.BoundGameCategory)
                    ? null
                    : candidate.BoundGameCategory.Trim().ToLowerInvariant();

            if (!string.IsNullOrWhiteSpace(queueNormalized)
                && string.Equals(queueNormalized, normalizedCategory, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Extracts an optional metadata string by key.
    /// </summary>
    /// <param name="metadata">The metadata dictionary.</param>
    /// <param name="key">The key to look up.</param>
    /// <returns>The metadata value, or <see langword="null"/>.</returns>
    private static string? GetMetadata(IReadOnlyDictionary<string, string>? metadata, string key) =>
        metadata is not null && metadata.TryGetValue(key, out string? value) ? value : null;

    /// <summary>
    /// Logs a failed category auto-activation attempt for a draft queue.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="queueId">The queue identifier.</param>
    /// <param name="exception">The captured exception.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to auto-activate viewer queue {QueueId} in workspace {WorkspaceId} on category match.")]
    private static partial void LogAutoActivateFailed(ILogger logger, Guid workspaceId, Guid queueId, Exception exception);
}
