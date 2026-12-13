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

using StreamActions.Core.Entities.Workspaces;

namespace StreamActions.Core.Workspaces;

/// <summary>
/// Represents the outcome of rolling back a <see cref="WorkspaceAuditLog"/> entry.
/// </summary>
/// <param name="Succeeded">Whether the rollback restored the entity and recorded an audit trail entry.</param>
/// <param name="Message">Human-readable summary or failure explanation.</param>
/// <param name="RollbackAuditLogId">The identifier of the newly recorded <c>AuditLogRollback</c> entry, if succeeded.</param>
public sealed record AuditLogRollbackResult(
    bool Succeeded,
    string Message,
    Guid? RollbackAuditLogId = null);

/// <summary>
/// Evaluates rollback eligibility and restores prior entity state from redacted <see cref="WorkspaceAuditLog"/> snapshots.
/// </summary>
public interface IAuditLogRollbackService
{
    /// <summary>
    /// Determines whether <paramref name="entry"/> has a valid pre-change snapshot and represents a rollback-eligible action.
    /// </summary>
    /// <param name="entry">The audit log entry to inspect.</param>
    /// <returns><see langword="true"/> if the entry can be rolled back; otherwise, <see langword="false"/>.</returns>
    bool CanRollback(WorkspaceAuditLog entry);

    /// <summary>
    /// Restores the entity state captured in <see cref="WorkspaceAuditLog.BeforeJsonRedacted"/> and appends an <c>AuditLogRollback</c> entry.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="auditLogId">The audit log entry identifier to roll back.</param>
    /// <param name="actorUserId">Optional panel user identifier of the operator performing the rollback.</param>
    /// <param name="actorDisplayName">Display name of the operator performing the rollback.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>An <see cref="AuditLogRollbackResult"/> describing the outcome.</returns>
    ValueTask<AuditLogRollbackResult> RollbackAsync(
        Guid workspaceId,
        Guid auditLogId,
        Guid? actorUserId,
        string actorDisplayName,
        CancellationToken cancellationToken = default);
}
