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

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StreamActions.YouTube.UI.Abstractions;
using StreamActions.YouTube.UI.Plugins;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.YouTube.UI.Services;

/// <summary>
/// Hosted background service driving <see cref="IYouTubeBroadcastResolver.PollDueWorkspacesAsync"/> on the configured tick cadence.
/// </summary>
public sealed partial class YouTubeBroadcastPollingHostedService : BackgroundService
{
    #region Private Fields

    /// <summary>
    /// Broadcast resolver executing due workspace polls.
    /// </summary>
    private readonly IYouTubeBroadcastResolver _broadcastResolver;

    /// <summary>
    /// Plugin options governing background polling enablement and tick cadence.
    /// </summary>
    private readonly YouTubePluginOptions _options;

    /// <summary>
    /// Time provider governing polling loop delays.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger for polling loop diagnostics.
    /// </summary>
    private readonly ILogger<YouTubeBroadcastPollingHostedService> _logger;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="YouTubeBroadcastPollingHostedService"/> class.
    /// </summary>
    /// <param name="broadcastResolver">The broadcast resolver.</param>
    /// <param name="options">Optional plugin options.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="logger">Optional logger instance.</param>
    public YouTubeBroadcastPollingHostedService(
        IYouTubeBroadcastResolver broadcastResolver,
        IOptions<YouTubePluginOptions>? options = null,
        TimeProvider? timeProvider = null,
        ILogger<YouTubeBroadcastPollingHostedService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(broadcastResolver);

        this._broadcastResolver = broadcastResolver;
        this._options = options?.Value ?? new YouTubePluginOptions();
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<YouTubeBroadcastPollingHostedService>.Instance;
    }

    #endregion Public Constructors

    #region Protected Methods

    /// <inheritdoc/>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Background polling loop must catch transient errors and continue running until host shutdown.")]
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!this._options.EnableBackgroundPolling)
        {
            return;
        }

        TimeSpan tickInterval = this._options.PollingTickInterval > TimeSpan.Zero
            ? this._options.PollingTickInterval
            : TimeSpan.FromSeconds(15);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await this._broadcastResolver.PollDueWorkspacesAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                LogPollingTickFailed(this._logger, ex);
            }

            try
            {
                await Task.Delay(tickInterval, this._timeProvider, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    #endregion Protected Methods

    #region Private Methods

    /// <summary>
    /// Logs a warning when a background broadcast polling tick throws an unexpected exception.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "YouTube broadcast polling tick failed.")]
    private static partial void LogPollingTickFailed(ILogger logger, Exception exception);

    #endregion Private Methods
}
