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
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Engagement;

/// <summary>
/// Participant invoked periodically by <see cref="EngagementTimerWorkerHostedService"/> to evaluate
/// auto-close warnings and scheduled closures for engagement instances.
/// </summary>
public interface IEngagementAutoCloseParticipant
{
    /// <summary>
    /// Evaluates due auto-close warnings and closures as of <paramref name="utcNow"/>.
    /// </summary>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The number of timer actions (warnings or closures) processed.</returns>
    ValueTask<int> ProcessTimersAsync(
        DateTimeOffset utcNow,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Background hosted service driving <see cref="IEngagementAutoCloseParticipant"/> evaluations via
/// <see cref="TimeProvider"/> and <see cref="PeriodicTimer"/>.
/// </summary>
public sealed partial class EngagementTimerWorkerHostedService : BackgroundService
{
    /// <summary>
    /// Default polling interval between engagement timer evaluations.
    /// </summary>
    public static TimeSpan DefaultPollInterval { get; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Registered auto-close participants evaluated on each tick.
    /// </summary>
    private readonly IReadOnlyList<IEngagementAutoCloseParticipant> _participants;

    /// <summary>
    /// Time provider driving <see cref="PeriodicTimer"/> and UTC timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Configured polling interval.
    /// </summary>
    private readonly TimeSpan _pollInterval;

    /// <summary>
    /// Logger used for background loop error diagnostics.
    /// </summary>
    private readonly ILogger<EngagementTimerWorkerHostedService> _logger;

    /// <summary>
    /// Optional node topology used to skip timer execution when this node does not run processing sinks.
    /// </summary>
    private readonly INodeTopology? _nodeTopology;

    /// <summary>
    /// Initializes a new instance of the <see cref="EngagementTimerWorkerHostedService"/> class.
    /// </summary>
    /// <param name="participants">The registered <see cref="IEngagementAutoCloseParticipant"/> instances.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger.</param>
    /// <param name="pollInterval">Optional polling interval; defaults to <see cref="DefaultPollInterval"/>.</param>
    /// <param name="nodeTopology">Optional node topology.</param>
    [ActivatorUtilitiesConstructor]
    public EngagementTimerWorkerHostedService(
        IEnumerable<IEngagementAutoCloseParticipant> participants,
        TimeProvider? timeProvider = null,
        ILogger<EngagementTimerWorkerHostedService>? logger = null,
        TimeSpan? pollInterval = null,
        INodeTopology? nodeTopology = null)
    {
        ArgumentNullException.ThrowIfNull(participants);

        TimeSpan effectiveInterval = pollInterval ?? DefaultPollInterval;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(effectiveInterval, TimeSpan.Zero);

        this._participants = [.. participants.Where(static p => p is not null)];
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<EngagementTimerWorkerHostedService>.Instance;
        this._pollInterval = effectiveInterval;
        this._nodeTopology = nodeTopology;
    }

    /// <summary>
    /// Executes a single deterministic timer evaluation tick across all registered <see cref="IEngagementAutoCloseParticipant"/>
    /// instances using the current UTC time from <see cref="TimeProvider"/>.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The total number of timer actions processed across all participants.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Hosted timer loop must isolate participant failures and continue evaluating remaining participants.")]
    public async ValueTask<int> RunTickAsync(CancellationToken cancellationToken = default)
    {
        DateTimeOffset utcNow = this._timeProvider.GetUtcNow();
        int totalProcessed = 0;

        foreach (IEngagementAutoCloseParticipant participant in this._participants)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                int processed = await participant.ProcessTimersAsync(utcNow, cancellationToken).ConfigureAwait(false);
                totalProcessed += processed;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                LogParticipantTickFailed(this._logger, participant.GetType().Name, ex);
            }
        }

        return totalProcessed;
    }

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (this._nodeTopology is { RunsProcessingSinks: false })
        {
            return;
        }

        using PeriodicTimer timer = new(this._pollInterval, this._timeProvider);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                _ = await this.RunTickAsync(stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal hosted service shutdown.
        }
    }

    /// <summary>
    /// Logs an unexpected failure from an <see cref="IEngagementAutoCloseParticipant"/> during a timer tick.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="participantType">The failing participant type name.</param>
    /// <param name="exception">The captured exception.</param>
    [LoggerMessage(Level = LogLevel.Error, Message = "Error processing engagement auto-close timers for participant {ParticipantType}.")]
    private static partial void LogParticipantTickFailed(ILogger logger, string participantType, Exception exception);
}
