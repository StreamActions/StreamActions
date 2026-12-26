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
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Permissions;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Loyalty;

/// <summary>
/// Hosted background service driving periodic watch-time loyalty ticks and scheduled inactivity decay sweeps
/// across enabled workspaces using <see cref="PeriodicTimer"/> and <see cref="TimeProvider"/>.
/// </summary>
public sealed partial class LoyaltyEconomyHostedService : BackgroundService
{
    /// <summary>
    /// Default timer cadence between loyalty economy evaluations.
    /// </summary>
    public static TimeSpan DefaultTickInterval { get; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Loyalty points service executing watch-time payouts and inactivity decay.
    /// </summary>
    private readonly ILoyaltyPointsService _loyaltyPointsService;

    /// <summary>
    /// Viewer profile service providing active viewer snapshots.
    /// </summary>
    private readonly IViewerProfileService _viewerProfileService;

    /// <summary>
    /// Optional loyalty settings store enumerating enabled workspaces and payout configuration.
    /// </summary>
    private readonly ILoyaltySettingsStore? _settingsStore;

    /// <summary>
    /// Optional stream status provider determining online vs. offline payout cadence.
    /// </summary>
    private readonly IStreamStatusProvider? _streamStatusProvider;

    /// <summary>
    /// Optional permission store used to detect subscriber designations when resolving watch-time tier multipliers.
    /// </summary>
    private readonly IPermissionStore? _permissionStore;

    /// <summary>
    /// Time provider driving the <see cref="PeriodicTimer"/> and elapsed interval checks.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Configured timer tick interval.
    /// </summary>
    private readonly TimeSpan _tickInterval;

    /// <summary>
    /// Logger used for diagnostic error reporting.
    /// </summary>
    private readonly ILogger<LoyaltyEconomyHostedService> _logger;

    /// <summary>
    /// Optional node topology used to skip economy ticks when this node does not run processing sinks.
    /// </summary>
    private readonly INodeTopology? _nodeTopology;

    /// <summary>
    /// Timestamp when the service started or was initialized, used as the baseline for initial due checks.
    /// </summary>
    private DateTimeOffset _serviceStartedUtc;

    /// <summary>
    /// Tracks the last watch-time tick UTC timestamp per workspace.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _lastWatchTickUtc = new();

    /// <summary>
    /// Tracks the last inactivity decay UTC timestamp per workspace.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _lastDecayUtc = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="LoyaltyEconomyHostedService"/> class.
    /// </summary>
    /// <param name="loyaltyPointsService">The loyalty points service.</param>
    /// <param name="viewerProfileService">The viewer profile service.</param>
    /// <param name="settingsStore">Optional loyalty settings store.</param>
    /// <param name="streamStatusProvider">Optional stream status provider.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger.</param>
    /// <param name="tickInterval">Optional timer tick interval; defaults to <see cref="DefaultTickInterval"/>.</param>
    /// <param name="permissionStore">Optional permission store used to check persisted subscriber designations.</param>
    /// <param name="nodeTopology">Optional node topology.</param>
    [ActivatorUtilitiesConstructor]
    public LoyaltyEconomyHostedService(
        ILoyaltyPointsService loyaltyPointsService,
        IViewerProfileService viewerProfileService,
        ILoyaltySettingsStore? settingsStore = null,
        IStreamStatusProvider? streamStatusProvider = null,
        TimeProvider? timeProvider = null,
        ILogger<LoyaltyEconomyHostedService>? logger = null,
        TimeSpan? tickInterval = null,
        IPermissionStore? permissionStore = null,
        INodeTopology? nodeTopology = null)
    {
        ArgumentNullException.ThrowIfNull(loyaltyPointsService);
        ArgumentNullException.ThrowIfNull(viewerProfileService);

        TimeSpan effectiveInterval = tickInterval ?? DefaultTickInterval;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(effectiveInterval, TimeSpan.Zero);

        this._loyaltyPointsService = loyaltyPointsService;
        this._viewerProfileService = viewerProfileService;
        this._settingsStore = settingsStore;
        this._streamStatusProvider = streamStatusProvider;
        this._permissionStore = permissionStore;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<LoyaltyEconomyHostedService>.Instance;
        this._tickInterval = effectiveInterval;
        this._nodeTopology = nodeTopology;
        this._serviceStartedUtc = this._timeProvider.GetUtcNow();
    }

    /// <summary>
    /// Evaluates due watch-time ticks and inactivity decay sweeps for all enabled workspaces.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous evaluation pass.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Per-workspace loyalty evaluation failures must be logged without aborting other workspaces.")]
    internal async ValueTask EvaluateTickAsync(CancellationToken cancellationToken = default)
    {
        if (this._settingsStore is null)
        {
            return;
        }

        IReadOnlyList<Guid> enabledWorkspaces = await this._settingsStore
            .GetAllEnabledWorkspaceIdsAsync(cancellationToken)
            .ConfigureAwait(false);

        if (enabledWorkspaces.Count == 0)
        {
            return;
        }

        DateTimeOffset now = this._timeProvider.GetUtcNow();

        foreach (Guid workspaceId in enabledWorkspaces)
        {
            try
            {
                await this.EvaluateWorkspaceTickAsync(workspaceId, now, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                LogWorkspaceTickFailed(this._logger, workspaceId, ex);
            }
        }
    }

    /// <inheritdoc/>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Hosted economy loop must log and survive transient failures across ticks.")]
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (this._nodeTopology is { RunsProcessingSinks: false })
        {
            return;
        }

        this._serviceStartedUtc = this._timeProvider.GetUtcNow();

        using PeriodicTimer timer = new(this._tickInterval, this._timeProvider);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                try
                {
                    await this.EvaluateTickAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    LogEconomyTickFailed(this._logger, ex);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Clean shutdown.
        }
    }

    /// <summary>
    /// Evaluates watch-time payouts and inactivity decay for a single enabled workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="now">The current UTC timestamp.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the workspace evaluation.</returns>
    private async ValueTask EvaluateWorkspaceTickAsync(
        Guid workspaceId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        WorkspaceLoyaltySettings settings = await this._settingsStore!
            .GetOrDefaultAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);

        if (!settings.IsLoyaltyEnabled)
        {
            return;
        }

        bool isStreamOnline = this._streamStatusProvider is not null
            && await this._streamStatusProvider
                .IsStreamLiveAsync(workspaceId, platformId: null, cancellationToken)
                .ConfigureAwait(false);

        int intervalSeconds = isStreamOnline
            ? settings.OnlineTickIntervalSeconds
            : settings.OfflineTickIntervalSeconds;

        if (intervalSeconds > 0)
        {
            TimeSpan watchInterval = TimeSpan.FromSeconds(intervalSeconds);
            DateTimeOffset lastWatch = this._lastWatchTickUtc.GetValueOrDefault(workspaceId, this._serviceStartedUtc);

            if (now - lastWatch >= watchInterval)
            {
                this._lastWatchTickUtc[workspaceId] = now;
                IReadOnlyList<ViewerLoyaltyProfile> activeViewers = this._viewerProfileService.GetActiveViewers(workspaceId, watchInterval);

                if (activeViewers.Count > 0)
                {
                    List<ActiveViewerWatchInfo> watchInfos = new(activeViewers.Count);
                    foreach (ViewerLoyaltyProfile viewer in activeViewers)
                    {
                        SubscriptionTier tier = await this.ResolveSubscriptionTierAsync(
                            workspaceId,
                            viewer.PlatformId,
                            viewer.PlatformUserId,
                            cancellationToken).ConfigureAwait(false);

                        watchInfos.Add(new ActiveViewerWatchInfo(
                            viewer.PlatformId,
                            viewer.PlatformUserId,
                            tier,
                            viewer.LastKnownLogin,
                            viewer.LastKnownDisplayName));
                    }

                    _ = await this._loyaltyPointsService
                        .AwardWatchTimeTickAsync(workspaceId, watchInfos, isStreamOnline, intervalSeconds, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }

        if (settings.InactivityDecayEnabled && settings.InactivityDecayIntervalHours > 0)
        {
            TimeSpan decayInterval = TimeSpan.FromHours(settings.InactivityDecayIntervalHours);
            DateTimeOffset lastDecay = this._lastDecayUtc.GetValueOrDefault(workspaceId, this._serviceStartedUtc);

            if (now - lastDecay >= decayInterval)
            {
                this._lastDecayUtc[workspaceId] = now;
                _ = await this._loyaltyPointsService.ApplyInactivityDecayAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Resolves a viewer's <see cref="SubscriptionTier"/> from optional persisted role roster designations.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="platformUserId">The platform user identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The resolved <see cref="SubscriptionTier"/>.</returns>
    private async ValueTask<SubscriptionTier> ResolveSubscriptionTierAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        CancellationToken cancellationToken)
    {
        if (this._permissionStore is null)
        {
            return SubscriptionTier.None;
        }

        WorkspacePlatformRoleRoster? roster = await this._permissionStore
            .GetPlatformRoleRosterAsync(workspaceId, platformId, platformUserId, cancellationToken)
            .ConfigureAwait(false);

        return roster is not null && roster.Designations.HasFlag(PlatformUserDesignations.Subscriber)
            ? SubscriptionTier.Tier1
            : SubscriptionTier.None;
    }

    /// <summary>
    /// Logs an unexpected failure while evaluating a periodic loyalty economy tick.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Error, Message = "Error evaluating periodic loyalty economy tick.")]
    private static partial void LogEconomyTickFailed(ILogger logger, Exception exception);

    /// <summary>
    /// Logs an unexpected failure while evaluating loyalty economy tasks for a specific workspace.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Error evaluating loyalty economy tick for workspace {WorkspaceId}.")]
    private static partial void LogWorkspaceTickFailed(ILogger logger, Guid workspaceId, Exception exception);
}
