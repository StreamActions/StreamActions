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

using StreamActions.Core.Commands;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Moderation;
using System.Text.Json;

namespace StreamActions.Core.Workspaces;

/// <summary>
/// Restores supported workspace configuration entities from <see cref="WorkspaceAuditLog.BeforeJsonRedacted"/> snapshots
/// and records a corresponding <c>AuditLogRollback</c> audit trail entry.
/// </summary>
public sealed class AuditLogRollbackService : IAuditLogRollbackService
{
    /// <summary>
    /// Canonical action type recorded when an audit log entry is rolled back.
    /// </summary>
    public const string RollbackActionType = "AuditLogRollback";

    /// <summary>
    /// Web-compatible case-insensitive JSON serializer options matching UI audit snapshots.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>
    /// Action types supported for command restoration.
    /// </summary>
    private static readonly HashSet<string> _commandActionTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "command.updated",
        "command.edited",
        "command.toggled",
        "command.deleted",
        "CommandUpdated",
        "CommandEdited",
        "CommandToggled",
        "CommandDeleted",
    };

    /// <summary>
    /// Action types supported for timer restoration.
    /// </summary>
    private static readonly HashSet<string> _timerActionTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "timer.updated",
        "timer.edited",
        "timer.toggled",
        "timer.deleted",
        "TimerUpdated",
        "TimerEdited",
        "TimerToggled",
        "TimerDeleted",
    };

    /// <summary>
    /// Action types supported for datastore key-value and virtual-file restoration.
    /// </summary>
    private static readonly HashSet<string> _dataStoreActionTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "datastore.updated",
        "datastore.edited",
        "datastore.deleted",
        "datastore.entry.updated",
        "datastore.entry.deleted",
        "file.updated",
        "file.edited",
        "file.deleted",
        "vfs.updated",
        "vfs.deleted",
        "DataStoreUpdated",
        "DataStoreDeleted",
        "VirtualFileUpdated",
        "VirtualFileDeleted",
    };

    /// <summary>
    /// Action types supported for moderation filter rule restoration.
    /// </summary>
    private static readonly HashSet<string> _moderationRuleActionTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "moderation.rule.updated",
        "moderation.rule.edited",
        "moderation.rule.toggled",
        "moderation_rule.updated",
        "moderation_rule.toggled",
        "filter_rule.updated",
        "filter_rule.toggled",
        "ModerationRuleUpdated",
        "ModerationRuleToggled",
    };

    /// <summary>
    /// The audit log service used to fetch target entries and record rollback entries.
    /// </summary>
    private readonly IAuditLogService _auditLogService;

    /// <summary>
    /// The time provider used to stamp rollback audit entries.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Optional command repository used to restore custom commands.
    /// </summary>
    private readonly ICommandRepository? _commandRepository;

    /// <summary>
    /// Optional workspace key-value store used to restore datastore and virtual-file entries.
    /// </summary>
    private readonly IWorkspaceKeyValueStore? _keyValueStore;

    /// <summary>
    /// Optional timer repository used to restore scheduled timers.
    /// </summary>
    private readonly ITimerRepository? _timerRepository;

    /// <summary>
    /// Optional moderation store used to restore moderation filter rules.
    /// </summary>
    private readonly IModerationStore? _moderationStore;

    /// <summary>
    /// Initializes a new instance of the <see cref="AuditLogRollbackService"/> class.
    /// </summary>
    /// <param name="auditLogService">The audit log service.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="commandRepository">Optional custom command repository.</param>
    /// <param name="keyValueStore">Optional workspace key-value store.</param>
    /// <param name="timerRepository">Optional scheduled timer repository.</param>
    /// <param name="moderationStore">Optional moderation store.</param>
    public AuditLogRollbackService(
        IAuditLogService auditLogService,
        TimeProvider? timeProvider = null,
        ICommandRepository? commandRepository = null,
        IWorkspaceKeyValueStore? keyValueStore = null,
        ITimerRepository? timerRepository = null,
        IModerationStore? moderationStore = null)
    {
        ArgumentNullException.ThrowIfNull(auditLogService);

        this._auditLogService = auditLogService;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._commandRepository = commandRepository;
        this._keyValueStore = keyValueStore;
        this._timerRepository = timerRepository;
        this._moderationStore = moderationStore;
    }

    /// <inheritdoc/>
    public bool CanRollback(WorkspaceAuditLog entry)
    {
        if (entry is null
            || string.IsNullOrWhiteSpace(entry.BeforeJsonRedacted)
            || string.IsNullOrWhiteSpace(entry.ActionType))
        {
            return false;
        }

        string actionType = entry.ActionType.Trim();
        return _commandActionTypes.Contains(actionType)
            || _timerActionTypes.Contains(actionType)
            || _dataStoreActionTypes.Contains(actionType)
            || _moderationRuleActionTypes.Contains(actionType);
    }

    /// <inheritdoc/>
    public async ValueTask<AuditLogRollbackResult> RollbackAsync(
        Guid workspaceId,
        Guid auditLogId,
        Guid? actorUserId,
        string actorDisplayName,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            throw new ArgumentException("WorkspaceId must not be empty.", nameof(workspaceId));
        }

        if (auditLogId == Guid.Empty)
        {
            throw new ArgumentException("AuditLogId must not be empty.", nameof(auditLogId));
        }

        WorkspaceAuditLog? entry = await this._auditLogService
            .GetByIdAsync(workspaceId, auditLogId, cancellationToken)
            .ConfigureAwait(false);

        if (entry is null)
        {
            return new AuditLogRollbackResult(false, $"Audit log entry '{auditLogId}' was not found in workspace '{workspaceId}'.");
        }

        if (!this.CanRollback(entry))
        {
            return new AuditLogRollbackResult(false, $"Audit log entry '{entry.ActionType}' does not support rollback.");
        }

        string actionType = entry.ActionType.Trim();
        string beforeJson = entry.BeforeJsonRedacted!;

        try
        {
            if (_commandActionTypes.Contains(actionType))
            {
                if (this._commandRepository is null)
                {
                    return new AuditLogRollbackResult(false, "Command repository is unavailable for rollback.");
                }

                CustomCommand? restoredCommand = JsonSerializer.Deserialize<CustomCommand>(beforeJson, _jsonOptions);
                if (restoredCommand is null || string.IsNullOrWhiteSpace(restoredCommand.Trigger))
                {
                    return new AuditLogRollbackResult(false, "Audit snapshot does not contain a valid custom command.");
                }

                restoredCommand.WorkspaceId = workspaceId;
                if ((restoredCommand.Id == Guid.Empty) && Guid.TryParse(entry.EntityId, out Guid parsedCommandId))
                {
                    restoredCommand.Id = parsedCommandId;
                }

                await this._commandRepository.UpsertAsync(restoredCommand, cancellationToken).ConfigureAwait(false);
            }
            else if (_timerActionTypes.Contains(actionType))
            {
                if (this._timerRepository is null)
                {
                    return new AuditLogRollbackResult(false, "Timer repository is unavailable for rollback.");
                }

                WorkspaceTimer? restoredTimer = JsonSerializer.Deserialize<WorkspaceTimer>(beforeJson, _jsonOptions);
                if (restoredTimer is null || string.IsNullOrWhiteSpace(restoredTimer.PoolName))
                {
                    return new AuditLogRollbackResult(false, "Audit snapshot does not contain a valid timer.");
                }

                restoredTimer.WorkspaceId = workspaceId;
                if ((restoredTimer.Id == Guid.Empty) && Guid.TryParse(entry.EntityId, out Guid parsedTimerId))
                {
                    restoredTimer.Id = parsedTimerId;
                }

                _ = await this._timerRepository.UpsertAsync(restoredTimer, cancellationToken).ConfigureAwait(false);
            }
            else if (_dataStoreActionTypes.Contains(actionType))
            {
                if (this._keyValueStore is null)
                {
                    return new AuditLogRollbackResult(false, "Workspace key-value store is unavailable for rollback.");
                }

                DataStoreSnapshot? restoredItem = JsonSerializer.Deserialize<DataStoreSnapshot>(beforeJson, _jsonOptions);
                string? table = restoredItem?.TableName ?? restoredItem?.Table;
                string? section = restoredItem?.Section;
                string? variable = restoredItem?.Variable ?? restoredItem?.Key;

                if (restoredItem is null
                    || string.IsNullOrWhiteSpace(table)
                    || string.IsNullOrWhiteSpace(section)
                    || string.IsNullOrWhiteSpace(variable))
                {
                    return new AuditLogRollbackResult(false, "Audit snapshot does not contain valid datastore key coordinates.");
                }

                await this._keyValueStore
                    .SetAsync(workspaceId, table, section, variable, restoredItem.Value ?? string.Empty, cancellationToken)
                    .ConfigureAwait(false);
            }
            else if (_moderationRuleActionTypes.Contains(actionType))
            {
                if (this._moderationStore is null)
                {
                    return new AuditLogRollbackResult(false, "Moderation store is unavailable for rollback.");
                }

                ModerationFilterRule? restoredRule = JsonSerializer.Deserialize<ModerationFilterRule>(beforeJson, _jsonOptions);
                if (restoredRule is null || string.IsNullOrWhiteSpace(restoredRule.Name))
                {
                    return new AuditLogRollbackResult(false, "Audit snapshot does not contain a valid moderation filter rule.");
                }

                restoredRule.WorkspaceId = workspaceId;
                if ((restoredRule.Id == Guid.Empty) && Guid.TryParse(entry.EntityId, out Guid parsedRuleId))
                {
                    restoredRule.Id = parsedRuleId;
                }

                restoredRule.UpdatedAtUtc = this._timeProvider.GetUtcNow();
                _ = await this._moderationStore.UpsertFilterRuleAsync(restoredRule, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (JsonException ex)
        {
            return new AuditLogRollbackResult(false, $"Failed to deserialize pre-change audit snapshot: {ex.Message}");
        }

        Guid rollbackAuditId = Guid.CreateVersion7();
        string afterRollbackJson = JsonSerializer.Serialize(
            new
            {
                RolledBackAuditLogId = entry.Id,
                OriginalActionType = entry.ActionType,
                RestoredEntityId = entry.EntityId,
            },
            _jsonOptions);

        await this._auditLogService.RecordAsync(
            new WorkspaceAuditLog
            {
                Id = rollbackAuditId,
                WorkspaceId = workspaceId,
                ActorUserId = actorUserId,
                ActorDisplayName = string.IsNullOrWhiteSpace(actorDisplayName) ? "System" : actorDisplayName.Trim(),
                Source = AuditSource.WebUI,
                ActionType = RollbackActionType,
                EntityId = string.IsNullOrWhiteSpace(entry.EntityId) ? entry.Id.ToString("D") : entry.EntityId,
                BeforeJsonRedacted = entry.AfterJsonRedacted,
                AfterJsonRedacted = afterRollbackJson,
                TimestampUtc = this._timeProvider.GetUtcNow(),
            },
            cancellationToken).ConfigureAwait(false);

        return new AuditLogRollbackResult(
            true,
            $"Rolled back '{entry.ActionType}' ({entry.Id:D}).",
            rollbackAuditId);
    }

    /// <summary>
    /// Flexible deserialization DTO for datastore and virtual-file audit snapshots.
    /// </summary>
    private sealed class DataStoreSnapshot
    {
        /// <summary>
        /// Gets or sets the table name.
        /// </summary>
        public string? TableName { get; set; }

        /// <summary>
        /// Gets or sets the alternate table name property.
        /// </summary>
        public string? Table { get; set; }

        /// <summary>
        /// Gets or sets the section name.
        /// </summary>
        public string? Section { get; set; }

        /// <summary>
        /// Gets or sets the variable name.
        /// </summary>
        public string? Variable { get; set; }

        /// <summary>
        /// Gets or sets the alternate variable key property.
        /// </summary>
        public string? Key { get; set; }

        /// <summary>
        /// Gets or sets the stored string value.
        /// </summary>
        public string? Value { get; set; }
    }
}
