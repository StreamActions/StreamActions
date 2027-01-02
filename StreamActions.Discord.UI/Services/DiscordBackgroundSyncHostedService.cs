/*
 * This file is part of StreamActions.
 * Copyright © 2019-2027 StreamActions Team (streamactions.github.io)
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

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StreamActions.Abstractions.Platforms;
using StreamActions.Abstractions.Plugins;
using StreamActions.Discord.UI.Plugins;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Discord.UI.Services;

/// <summary>
/// Hosted background service driving periodic Discord role-expiration sweeps and
/// add-on content feed polling (Twitch clips and YouTube videos/Shorts).
/// </summary>
public sealed partial class DiscordBackgroundSyncHostedService : BackgroundService
{
    #region Private Fields

    /// <summary>
    /// Workspace platform attachment registry.
    /// </summary>
    private readonly IWorkspacePlatformRegistry _platformRegistry;

    /// <summary>
    /// Role sync service processing grace-period and temporary role expirations.
    /// </summary>
    private readonly DiscordRoleSyncService _roleSyncService;

    /// <summary>
    /// Content feed poster service polling clip and video feeds.
    /// </summary>
    private readonly DiscordContentFeedPosterService _contentFeedPosterService;

    /// <summary>
    /// Plugin options controlling background execution and intervals.
    /// </summary>
    private readonly DiscordPluginOptions _options;

    /// <summary>
    /// Time provider driving background periodic ticks.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Optional node topology restricting background work to source nodes.
    /// </summary>
    private readonly INodeTopology? _nodeTopology;

    /// <summary>
    /// Optional workspace shard router restricting work to owned workspaces.
    /// </summary>
    private readonly IWorkspaceShardRouter? _shardRouter;

    /// <summary>
    /// Logger for background sync diagnostics.
    /// </summary>
    private readonly ILogger<DiscordBackgroundSyncHostedService> _logger;

    /// <summary>
    /// Tracks the last time content feeds were polled.
    /// </summary>
    private DateTimeOffset _lastFeedPollUtc = DateTimeOffset.MinValue;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordBackgroundSyncHostedService"/> class.
    /// </summary>
    public DiscordBackgroundSyncHostedService(
        IWorkspacePlatformRegistry platformRegistry,
        DiscordRoleSyncService roleSyncService,
        DiscordContentFeedPosterService contentFeedPosterService,
        IOptions<DiscordPluginOptions>? options = null,
        TimeProvider? timeProvider = null,
        INodeTopology? nodeTopology = null,
        IWorkspaceShardRouter? shardRouter = null,
        ILogger<DiscordBackgroundSyncHostedService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(platformRegistry);
        ArgumentNullException.ThrowIfNull(roleSyncService);
        ArgumentNullException.ThrowIfNull(contentFeedPosterService);

        this._platformRegistry = platformRegistry;
        this._roleSyncService = roleSyncService;
        this._contentFeedPosterService = contentFeedPosterService;
        this._options = options?.Value ?? new DiscordPluginOptions();
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._nodeTopology = nodeTopology;
        this._shardRouter = shardRouter;
        this._logger = logger ?? NullLogger<DiscordBackgroundSyncHostedService>.Instance;
    }

    #endregion Public Constructors

    #region Public Methods

    /// <summary>
    /// Executes a single background sweep across all owned Discord workspaces.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the sweep operation.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Background sweep errors per workspace must not terminate the hosted service.")]
    public async ValueTask RunSweepOnceAsync(CancellationToken cancellationToken = default)
    {
        if (this._nodeTopology is not null && !this._nodeTopology.RunsPlatformSources)
        {
            return;
        }

        IReadOnlyList<WorkspacePlatformAttachment> attachments = await this._platformRegistry
            .GetAttachmentsForPlatformAsync("discord", cancellationToken)
            .ConfigureAwait(false);

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        bool shouldPollFeeds = now - this._lastFeedPollUtc >= this._options.ContentFeedPollInterval;
        if (shouldPollFeeds)
        {
            this._lastFeedPollUtc = now;
        }

        foreach (WorkspacePlatformAttachment attachment in attachments)
        {
            if (this._shardRouter is not null && !this._shardRouter.IsWorkspaceOwnedByCurrentNode(attachment.WorkspaceId))
            {
                continue;
            }

            try
            {
                _ = await this._roleSyncService
                    .ProcessExpiredRemovalsAsync(attachment.WorkspaceId, cancellationToken)
                    .ConfigureAwait(false);

                if (shouldPollFeeds && attachment.Role != PlatformRole.Primary)
                {
                    _ = await this._contentFeedPosterService
                        .PollAndPostAsync(attachment.WorkspaceId, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                LogSweepFailed(this._logger, attachment.WorkspaceId, ex);
            }
        }
    }

    #endregion Public Methods

    #region Protected Methods

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!this._options.EnableBackgroundServices)
        {
            return;
        }

        TimeSpan interval = this._options.ExpirationCheckInterval > TimeSpan.Zero
            ? this._options.ExpirationCheckInterval
            : TimeSpan.FromMinutes(1);

        using PeriodicTimer timer = new(interval, this._timeProvider);
        while (!stoppingToken.IsCancellationRequested)
        {
            await this.RunSweepOnceAsync(stoppingToken).ConfigureAwait(false);

            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
                {
                    break;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    #endregion Protected Methods

    #region Logging

    /// <summary>
    /// Logs a warning when a periodic Discord sweep fails for a workspace.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Periodic Discord background sync failed for workspace {WorkspaceId}.")]
    private static partial void LogSweepFailed(ILogger logger, Guid workspaceId, Exception exception);

    #endregion Logging
}
