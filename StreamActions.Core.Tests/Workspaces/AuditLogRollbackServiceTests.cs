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

using FluentAssertions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Commands;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Moderation;
using StreamActions.Core.Workspaces;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using Xunit;

namespace StreamActions.Core.Tests.Workspaces;

/// <summary>
/// Unit tests for <see cref="AuditLogRollbackService"/>.
/// </summary>
public sealed class AuditLogRollbackServiceTests
{
    /// <summary>
    /// Shared web JSON serializer options matching panel audit snapshots.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    #region CanRollback

    /// <summary>
    /// Verifies <see cref="AuditLogRollbackService.CanRollback"/> accepts supported action types with pre-change snapshots
    /// and rejects unsupported action types or entries missing <see cref="WorkspaceAuditLog.BeforeJsonRedacted"/>.
    /// </summary>
    /// <param name="actionType">The audit action type.</param>
    /// <param name="beforeJson">The pre-change JSON snapshot.</param>
    /// <param name="expected">The expected eligibility result.</param>
    [Theory]
    [Trait("Member", "CanRollback")]
    [InlineData("command.updated", "{\"trigger\":\"!hi\"}", true)]
    [InlineData("command.toggled", "{\"trigger\":\"!hi\"}", true)]
    [InlineData("command.deleted", "{\"trigger\":\"!hi\"}", true)]
    [InlineData("timer.updated", "{\"poolName\":\"Default\"}", true)]
    [InlineData("timer.deleted", "{\"poolName\":\"Default\"}", true)]
    [InlineData("datastore.updated", "{\"tableName\":\"t\",\"section\":\"s\",\"variable\":\"v\",\"value\":\"1\"}", true)]
    [InlineData("file.deleted", "{\"tableName\":\"vfs\",\"section\":\"scripts\",\"variable\":\"a.js\",\"value\":\"x\"}", true)]
    [InlineData("moderation.rule.updated", "{\"name\":\"Links\"}", true)]
    [InlineData("moderation.rule.toggled", "{\"name\":\"Links\"}", true)]
    [InlineData("command.updated", null, false)]
    [InlineData("command.updated", "   ", false)]
    [InlineData("command.created", "{\"trigger\":\"!hi\"}", false)]
    [InlineData("AuditLogRollback", "{\"trigger\":\"!hi\"}", false)]
    public void CanRollbackEvaluatesActionTypeAndBeforeSnapshot(string actionType, string? beforeJson, bool expected)
    {
        AuditLogRollbackService service = new(new InMemoryAuditLogService());
        WorkspaceAuditLog entry = new()
        {
            Id = Guid.NewGuid(),
            WorkspaceId = Guid.NewGuid(),
            ActionType = actionType,
            BeforeJsonRedacted = beforeJson,
        };

        bool actual = service.CanRollback(entry);

        _ = actual.Should().Be(expected);
    }

    #endregion

    #region RollbackAsync

    /// <summary>
    /// Verifies that <see cref="AuditLogRollbackService.RollbackAsync"/> restores a deleted custom command
    /// and appends an <c>AuditLogRollback</c> audit entry.
    /// </summary>
    [Fact]
    [Trait("Member", "RollbackAsync")]
    public async Task RollbackAsyncWhenCommandDeletedRestoresCommandAndRecordsRollbackAuditEntry()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        Guid commandId = Guid.NewGuid();
        Guid actorId = Guid.NewGuid();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 5, 1, 12, 0, 0, TimeSpan.Zero));

        CustomCommand original = new()
        {
            Id = commandId,
            WorkspaceId = workspaceId,
            Trigger = "!shout",
            AliasesJson = "[\"!so\"]",
            RoutineJson = "{\"steps\":[]}",
            IsEnabled = true,
        };

        InMemoryAuditLogService auditLogService = new();
        InMemoryCommandRepository commandRepository = new();
        Guid auditId = Guid.NewGuid();
        await auditLogService.RecordAsync(
            new WorkspaceAuditLog
            {
                Id = auditId,
                WorkspaceId = workspaceId,
                ActorDisplayName = "Moderator",
                Source = AuditSource.WebUI,
                ActionType = "command.deleted",
                EntityId = commandId.ToString("D"),
                BeforeJsonRedacted = JsonSerializer.Serialize(original, _jsonOptions),
                TimestampUtc = timeProvider.GetUtcNow().AddMinutes(-5),
            },
            ct);

        AuditLogRollbackService service = new(
            auditLogService,
            timeProvider,
            commandRepository: commandRepository);

        AuditLogRollbackResult result = await service.RollbackAsync(workspaceId, auditId, actorId, "Broadcaster", ct);

        _ = result.Succeeded.Should().BeTrue();
        _ = result.RollbackAuditLogId.Should().NotBeNull();

        CustomCommand? restored = await commandRepository.GetByTriggerAsync(workspaceId, "!shout", ct);
        _ = restored.Should().NotBeNull();
        _ = restored.Id.Should().Be(commandId);
        _ = restored.IsEnabled.Should().BeTrue();

        IReadOnlyList<WorkspaceAuditLog> logs = await auditLogService.GetRecentAsync(workspaceId, 10, ct);
        _ = logs.Should().ContainSingle(l =>
            (l.ActionType == AuditLogRollbackService.RollbackActionType)
            && (l.Id == result.RollbackAuditLogId)
            && (l.ActorUserId == actorId)
            && (l.ActorDisplayName == "Broadcaster"));
    }

    /// <summary>
    /// Verifies that <see cref="AuditLogRollbackService.RollbackAsync"/> restores timer, datastore, and moderation filter rule snapshots.
    /// </summary>
    [Fact]
    [Trait("Member", "RollbackAsync")]
    public async Task RollbackAsyncWhenTimerDataStoreOrModerationRuleRestoresEntity()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        InMemoryAuditLogService auditLogService = new();
        InMemoryTimerRepository timerRepo = new();
        InMemoryKeyValueStore kvStore = new();
        InMemoryModerationStore moderationStore = new();

        Guid timerAuditId = Guid.NewGuid();
        Guid timerId = Guid.NewGuid();
        WorkspaceTimer timerSnapshot = new()
        {
            Id = timerId,
            WorkspaceId = workspaceId,
            PoolName = "Promos",
            IntervalSeconds = 600,
            RoutineJson = "{\"steps\":[]}",
            IsEnabled = true,
        };
        await auditLogService.RecordAsync(
            new WorkspaceAuditLog
            {
                Id = timerAuditId,
                WorkspaceId = workspaceId,
                ActorDisplayName = "Admin",
                Source = AuditSource.WebUI,
                ActionType = "timer.updated",
                EntityId = timerId.ToString("D"),
                BeforeJsonRedacted = JsonSerializer.Serialize(timerSnapshot, _jsonOptions),
                TimestampUtc = DateTimeOffset.UtcNow,
            },
            ct);

        Guid kvAuditId = Guid.NewGuid();
        await auditLogService.RecordAsync(
            new WorkspaceAuditLog
            {
                Id = kvAuditId,
                WorkspaceId = workspaceId,
                ActorDisplayName = "Admin",
                Source = AuditSource.WebUI,
                ActionType = "datastore.deleted",
                EntityId = "custom:vars:motd",
                BeforeJsonRedacted = JsonSerializer.Serialize(new WorkspaceKeyValueItem("custom", "vars", "motd", "Hello chat!"), _jsonOptions),
                TimestampUtc = DateTimeOffset.UtcNow,
            },
            ct);

        Guid ruleAuditId = Guid.NewGuid();
        Guid ruleId = Guid.NewGuid();
        ModerationFilterRule ruleSnapshot = new()
        {
            Id = ruleId,
            WorkspaceId = workspaceId,
            Name = "No Bad Links",
            Category = ModerationFilterCategory.Links,
            RuleType = ModerationFilterRuleType.Phrase,
            Pattern = "bad.example",
            IsEnabled = true,
            Priority = 1,
        };
        await auditLogService.RecordAsync(
            new WorkspaceAuditLog
            {
                Id = ruleAuditId,
                WorkspaceId = workspaceId,
                ActorDisplayName = "Admin",
                Source = AuditSource.WebUI,
                ActionType = "moderation.rule.toggled",
                EntityId = ruleId.ToString("D"),
                BeforeJsonRedacted = JsonSerializer.Serialize(ruleSnapshot, _jsonOptions),
                TimestampUtc = DateTimeOffset.UtcNow,
            },
            ct);

        AuditLogRollbackService service = new(
            auditLogService,
            TimeProvider.System,
            keyValueStore: kvStore,
            timerRepository: timerRepo,
            moderationStore: moderationStore);

        AuditLogRollbackResult timerResult = await service.RollbackAsync(workspaceId, timerAuditId, null, "Admin", ct);
        AuditLogRollbackResult kvResult = await service.RollbackAsync(workspaceId, kvAuditId, null, "Admin", ct);
        AuditLogRollbackResult ruleResult = await service.RollbackAsync(workspaceId, ruleAuditId, null, "Admin", ct);

        _ = timerResult.Succeeded.Should().BeTrue();
        _ = kvResult.Succeeded.Should().BeTrue();
        _ = ruleResult.Succeeded.Should().BeTrue();

        _ = (await timerRepo.GetByIdAsync(workspaceId, timerId, ct))!.IntervalSeconds.Should().Be(600);
        _ = (await kvStore.GetStringAsync(workspaceId, "custom", "vars", "motd", null, ct)).Should().Be("Hello chat!");
        _ = (await moderationStore.GetFilterRuleByIdAsync(workspaceId, ruleId, ct))!.IsEnabled.Should().BeTrue();
    }

    #endregion

    /// <summary>
    /// In-memory <see cref="IAuditLogService"/> test double.
    /// </summary>
    private sealed class InMemoryAuditLogService : IAuditLogService
    {
        /// <summary>
        /// Recorded audit entries.
        /// </summary>
        private readonly List<WorkspaceAuditLog> _entries = [];

        /// <inheritdoc/>
        public ValueTask RecordAsync(WorkspaceAuditLog entry, CancellationToken cancellationToken = default)
        {
            this._entries.Add(entry);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceAuditLog>> GetRecentAsync(Guid workspaceId, int count = 50, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceAuditLog>>([.. this._entries
                .Where(e => e.WorkspaceId == workspaceId)
                .OrderByDescending(static e => e.TimestampUtc)
                .Take(count)]);
    }

    /// <summary>
    /// In-memory <see cref="ICommandRepository"/> test double.
    /// </summary>
    private sealed class InMemoryCommandRepository : ICommandRepository
    {
        /// <summary>
        /// Commands keyed by identifier.
        /// </summary>
        private readonly ConcurrentDictionary<Guid, CustomCommand> _commands = new();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<CustomCommand>> GetCommandsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<CustomCommand>>([.. this._commands.Values.Where(c => c.WorkspaceId == workspaceId)]);

        /// <inheritdoc/>
        public ValueTask<CustomCommand?> GetByTriggerAsync(Guid workspaceId, string trigger, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._commands.Values.FirstOrDefault(c =>
                (c.WorkspaceId == workspaceId)
                && string.Equals(c.Trigger, trigger, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc/>
        public ValueTask UpsertAsync(CustomCommand command, CancellationToken cancellationToken = default)
        {
            this._commands[command.Id] = command;
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask DeleteAsync(Guid workspaceId, Guid commandId, CancellationToken cancellationToken = default)
        {
            _ = this._commands.TryRemove(commandId, out _);
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// In-memory <see cref="ITimerRepository"/> test double.
    /// </summary>
    private sealed class InMemoryTimerRepository : ITimerRepository
    {
        /// <summary>
        /// Timers keyed by identifier.
        /// </summary>
        private readonly ConcurrentDictionary<Guid, WorkspaceTimer> _timers = new();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceTimer>> GetTimersAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceTimer>>([.. this._timers.Values.Where(t => t.WorkspaceId == workspaceId)]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceTimer?> GetByIdAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._timers.TryGetValue(timerId, out WorkspaceTimer? t) && (t.WorkspaceId == workspaceId) ? t : null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceTimer?> GetByCommandTriggerAsync(Guid workspaceId, string trigger, CancellationToken cancellationToken = default)
        {
            string normalized = BuiltInCommandRegistry.NormalizeTrigger(trigger);
            return ValueTask.FromResult(string.IsNullOrEmpty(normalized)
                ? null
                : this._timers.Values.FirstOrDefault(t =>
                    t.WorkspaceId == workspaceId
                    && string.Equals(BuiltInCommandRegistry.NormalizeTrigger(t.CommandTrigger), normalized, StringComparison.OrdinalIgnoreCase)));
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceTimer> UpsertAsync(WorkspaceTimer timer, CancellationToken cancellationToken = default)
        {
            this._timers[timer.Id] = timer;
            return ValueTask.FromResult(timer);
        }

        /// <inheritdoc/>
        public ValueTask DeleteAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default)
        {
            _ = this._timers.TryRemove(timerId, out _);
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// In-memory <see cref="IWorkspaceKeyValueStore"/> test double.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Matches WorkspaceKeyValueStore lowercase key normalization.")]
    private sealed class InMemoryKeyValueStore : IWorkspaceKeyValueStore
    {
        /// <summary>
        /// Stored entries keyed by normalized composite tuple.
        /// </summary>
        private readonly ConcurrentDictionary<(Guid WorkspaceId, string Table, string Section, string Variable), string> _store = new();

        /// <inheritdoc/>
        public ValueTask<string?> GetStringAsync(Guid workspaceId, string table, string section, string variable, string? defaultValue = null, CancellationToken ct = default) =>
            ValueTask.FromResult(this._store.TryGetValue((workspaceId, table.ToLowerInvariant(), section.ToLowerInvariant(), variable.ToLowerInvariant()), out string? val) ? val : defaultValue);

        /// <inheritdoc/>
        public ValueTask<bool> GetBoolAsync(Guid workspaceId, string table, string section, string variable, bool defaultValue = false, CancellationToken ct = default) =>
            ValueTask.FromResult(defaultValue);

        /// <inheritdoc/>
        public ValueTask<int> GetIntAsync(Guid workspaceId, string table, string section, string variable, int defaultValue = 0, CancellationToken ct = default) =>
            ValueTask.FromResult(defaultValue);

        /// <inheritdoc/>
        public ValueTask<long> GetLongAsync(Guid workspaceId, string table, string section, string variable, long defaultValue = 0, CancellationToken ct = default) =>
            ValueTask.FromResult(defaultValue);

        /// <inheritdoc/>
        public ValueTask<float> GetFloatAsync(Guid workspaceId, string table, string section, string variable, float defaultValue = 0, CancellationToken ct = default) =>
            ValueTask.FromResult(defaultValue);

        /// <inheritdoc/>
        public ValueTask<double> GetDoubleAsync(Guid workspaceId, string table, string section, string variable, double defaultValue = 0, CancellationToken ct = default) =>
            ValueTask.FromResult(defaultValue);

        /// <inheritdoc/>
        public ValueTask SetAsync<T>(Guid workspaceId, string table, string section, string variable, T value, CancellationToken ct = default)
        {
            string formatted = value is IFormattable f ? f.ToString(null, CultureInfo.InvariantCulture) : value?.ToString() ?? string.Empty;
            this._store[(workspaceId, table.ToLowerInvariant(), section.ToLowerInvariant(), variable.ToLowerInvariant())] = formatted;
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<long> IncrementLongAsync(Guid workspaceId, string table, string section, string variable, long delta = 1, CancellationToken ct = default) =>
            ValueTask.FromResult(delta);

        /// <inheritdoc/>
        public ValueTask<bool> DeleteAsync(Guid workspaceId, string table, string section, string variable, CancellationToken ct = default) =>
            ValueTask.FromResult(this._store.TryRemove((workspaceId, table.ToLowerInvariant(), section.ToLowerInvariant(), variable.ToLowerInvariant()), out _));

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<string>> GetKeysAsync(Guid workspaceId, string table, string section, CancellationToken ct = default) =>
            ValueTask.FromResult<IReadOnlyList<string>>([]);
    }
}
