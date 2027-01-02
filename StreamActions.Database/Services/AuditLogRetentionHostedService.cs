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

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Workspaces;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Database.Services;

/// <summary>
/// Periodically purges <c>WorkspaceAuditLogs</c> entries older than <see cref="InstanceSettings.AuditLogRetentionDays"/>.
/// </summary>
public sealed partial class AuditLogRetentionHostedService : BackgroundService
{
    /// <summary>
    /// Default interval between retention sweeps.
    /// </summary>
    private static readonly TimeSpan _sweepInterval = TimeSpan.FromDays(1);

    /// <summary>
    /// The database context factory.
    /// </summary>
    private readonly IDbContextFactory<StreamActionsDbContext> _dbContextFactory;

    /// <summary>
    /// The instance settings service supplying the retention window.
    /// </summary>
    private readonly IInstanceSettingsService _instanceSettingsService;

    /// <summary>
    /// The time provider used for retention cutoff computation and timer scheduling.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// The logger instance for purge counts and failure diagnostics.
    /// </summary>
    private readonly ILogger<AuditLogRetentionHostedService> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="AuditLogRetentionHostedService"/> class.
    /// </summary>
    /// <param name="dbContextFactory">The database context factory.</param>
    /// <param name="instanceSettingsService">The instance settings service.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger instance.</param>
    public AuditLogRetentionHostedService(
        IDbContextFactory<StreamActionsDbContext> dbContextFactory,
        IInstanceSettingsService instanceSettingsService,
        TimeProvider? timeProvider = null,
        ILogger<AuditLogRetentionHostedService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(instanceSettingsService);

        this._dbContextFactory = dbContextFactory;
        this._instanceSettingsService = instanceSettingsService;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<AuditLogRetentionHostedService>.Instance;
    }

    /// <summary>
    /// Deletes all workspace audit log rows older than the configured retention period.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The number of deleted audit log rows.</returns>
    internal async ValueTask<int> PurgeExpiredAsync(CancellationToken cancellationToken = default)
    {
        InstanceSettings settings = await this._instanceSettingsService
            .GetAsync(cancellationToken)
            .ConfigureAwait(false);

        int retentionDays = Math.Clamp(settings.AuditLogRetentionDays, 7, 3650);
        DateTimeOffset cutoffUtc = this._timeProvider.GetUtcNow().AddDays(-retentionDays);

        StreamActionsDbContext db = await this._dbContextFactory
            .CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            int deletedCount = await db.WorkspaceAuditLogs
                .Where(x => x.TimestampUtc < cutoffUtc)
                .ExecuteDeleteAsync(cancellationToken)
                .ConfigureAwait(false);

            if (deletedCount > 0)
            {
                LogPurgedAuditLogs(this._logger, deletedCount, retentionDays, cutoffUtc);
            }

            return deletedCount;
        }
    }

    /// <inheritdoc/>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Retention sweeps must isolate transient database failures so the background loop continues running.")]
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            _ = await this.PurgeExpiredAsync(stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            LogPurgeFailed(this._logger, ex);
        }

        using PeriodicTimer timer = new(_sweepInterval, this._timeProvider);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                _ = await this.PurgeExpiredAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                LogPurgeFailed(this._logger, ex);
            }
        }
    }

    /// <summary>
    /// Logs the number of expired workspace audit log rows deleted during a retention sweep.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="deletedCount">The number of deleted rows.</param>
    /// <param name="retentionDays">The applied retention window in days.</param>
    /// <param name="cutoffUtc">The UTC expiration cutoff timestamp.</param>
    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Information,
        Message = "Purged {DeletedCount} expired workspace audit log entry(s) older than {RetentionDays} day(s) (cutoff {CutoffUtc}).")]
    private static partial void LogPurgedAuditLogs(
        ILogger logger,
        int deletedCount,
        int retentionDays,
        DateTimeOffset cutoffUtc);

    /// <summary>
    /// Logs a warning when a scheduled audit log retention sweep fails.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="exception">The caught exception.</param>
    [LoggerMessage(
        EventId = 2,
        Level = LogLevel.Warning,
        Message = "Workspace audit log retention sweep failed.")]
    private static partial void LogPurgeFailed(ILogger logger, Exception exception);
}
