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
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Workspaces;

namespace StreamActions.Database.Services;

/// <summary>
/// Entity Framework Core implementation of <see cref="IAuditLogService"/> for recording and querying immutable workspace audit logs.
/// </summary>
public sealed class AuditLogService : IAuditLogService
{
    /// <summary>
    /// Maximum length in characters retained for redacted before/after audit JSON snapshots.
    /// </summary>
    public const int MaxJsonPayloadLength = 32_768;

    /// <summary>
    /// Maximum number of entries returned by a single <see cref="GetRecentAsync"/> call.
    /// </summary>
    public const int MaxRecentCount = 500;

    /// <summary>
    /// Suffix appended when a redacted audit JSON snapshot is truncated to <see cref="MaxJsonPayloadLength"/>.
    /// </summary>
    private const string _truncationMarker = "...[truncated]";

    /// <summary>
    /// The database context factory.
    /// </summary>
    private readonly IDbContextFactory<StreamActionsDbContext> _dbContextFactory;

    /// <summary>
    /// Optional secret redactor applied to JSON snapshot payloads before persistence.
    /// </summary>
    private readonly ISecretRedactor? _secretRedactor;

    /// <summary>
    /// The time provider used for default audit timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="AuditLogService"/> class.
    /// </summary>
    /// <param name="dbContextFactory">The database context factory.</param>
    /// <param name="secretRedactor">Optional secret redactor.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    public AuditLogService(
        IDbContextFactory<StreamActionsDbContext> dbContextFactory,
        ISecretRedactor? secretRedactor = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);

        this._dbContextFactory = dbContextFactory;
        this._secretRedactor = secretRedactor;
        this._timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc/>
    public async ValueTask RecordAsync(WorkspaceAuditLog entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentException.ThrowIfNullOrWhiteSpace(entry.ActionType);

        DateTimeOffset timestamp = entry.TimestampUtc == default
            ? this._timeProvider.GetUtcNow()
            : entry.TimestampUtc;

        string? beforeJson = TruncateSnapshot(
            entry.BeforeJsonRedacted is not null && this._secretRedactor is not null
                ? this._secretRedactor.Redact(entry.BeforeJsonRedacted)
                : entry.BeforeJsonRedacted);
        string? afterJson = TruncateSnapshot(
            entry.AfterJsonRedacted is not null && this._secretRedactor is not null
                ? this._secretRedactor.Redact(entry.AfterJsonRedacted)
                : entry.AfterJsonRedacted);

        WorkspaceAuditLog persisted = new()
        {
            Id = entry.Id == Guid.Empty ? Guid.CreateVersion7() : entry.Id,
            WorkspaceId = entry.WorkspaceId,
            ActorUserId = entry.ActorUserId,
            ActorDisplayName = string.IsNullOrWhiteSpace(entry.ActorDisplayName) ? "System" : entry.ActorDisplayName.Trim(),
            Source = entry.Source,
            ActionType = entry.ActionType.Trim(),
            EntityId = string.IsNullOrWhiteSpace(entry.EntityId) ? null : entry.EntityId.Trim(),
            BeforeJsonRedacted = beforeJson,
            AfterJsonRedacted = afterJson,
            TimestampUtc = timestamp,
        };

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            _ = db.WorkspaceAuditLogs.Add(persisted);
            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<WorkspaceAuditLog>> GetRecentAsync(
        Guid workspaceId,
        int count = 50,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);

        if (count == 0)
        {
            return [];
        }

        int clampedCount = Math.Min(count, MaxRecentCount);
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.WorkspaceAuditLogs
                .Where(x => x.WorkspaceId == workspaceId)
                .OrderByDescending(static x => x.TimestampUtc)
                .ThenByDescending(static x => x.Id)
                .Take(clampedCount)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Truncates an optional redacted JSON snapshot so persisted payloads never exceed <see cref="MaxJsonPayloadLength"/> characters.
    /// </summary>
    /// <param name="json">The redacted JSON snapshot text.</param>
    /// <returns>The original text when within limits, or a truncated string ending with <see cref="_truncationMarker"/>.</returns>
    private static string? TruncateSnapshot(string? json) =>
        json is null || json.Length <= MaxJsonPayloadLength
            ? json
            : string.Concat(json.AsSpan(0, MaxJsonPayloadLength - _truncationMarker.Length), _truncationMarker);

    /// <inheritdoc/>
    public async ValueTask<WorkspaceAuditLog?> GetByIdAsync(
        Guid workspaceId,
        Guid auditLogId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.WorkspaceAuditLogs
                .FirstOrDefaultAsync(x => (x.WorkspaceId == workspaceId) && (x.Id == auditLogId), cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
