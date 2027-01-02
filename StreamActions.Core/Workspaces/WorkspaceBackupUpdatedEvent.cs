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
/// Event published on <see cref="IEventBus"/> and fanned out to web nodes when a backup job changes status or progress.
/// </summary>
/// <param name="JobId">The backup job identifier.</param>
/// <param name="Scope">The backup archive scope.</param>
/// <param name="WorkspaceId">The owning workspace identifier, or <see langword="null"/> for global instance backups.</param>
/// <param name="Status">The current backup job lifecycle status.</param>
/// <param name="ProgressPercent">The completion progress percentage from <c>0</c> to <c>100</c>.</param>
/// <param name="StageKey">Optional machine-readable stage localization key.</param>
/// <param name="FileName">Optional download file name once available.</param>
/// <param name="SizeBytes">Optional archive size in bytes once completed.</param>
/// <param name="ErrorMessage">Optional error summary when failed.</param>
/// <param name="UpdatedAtUtc">The UTC timestamp when the event was emitted.</param>
public sealed record WorkspaceBackupUpdatedEvent(
    Guid JobId,
    BackupArchiveScope Scope,
    Guid? WorkspaceId,
    WorkspaceBackupJobStatus Status,
    int ProgressPercent,
    string? StageKey,
    string? FileName,
    long? SizeBytes,
    string? ErrorMessage,
    DateTimeOffset UpdatedAtUtc);
