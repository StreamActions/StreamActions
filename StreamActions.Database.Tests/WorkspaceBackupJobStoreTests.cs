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
using Microsoft.EntityFrameworkCore;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Workspaces;
using StreamActions.Database.Services;
using Xunit;

namespace StreamActions.Database.Tests;

/// <summary>
/// SQLite in-memory persistence tests for <see cref="WorkspaceBackupJobStore"/>.
/// </summary>
public sealed class WorkspaceBackupJobStoreTests
{
    #region TryCreateQueuedJobAsync

    [Fact]
    [Trait("Member", "TryCreateQueuedJobAsync")]
    public async Task TryCreateQueuedJobAsync_EnforcesInFlightCooldownReadyCountAndStorageQuotas()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (Guid userId, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        using WorkspaceBackupJobStore store = new(factory);
        DateTimeOffset now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

        BackupJobQuotaConstraints constraints = new(
            CooldownMinutes: 10,
            MaxReadyBackupsPerWorkspace: 2,
            MaxWorkspaceStorageBytes: 1000,
            MaxGlobalStorageBytes: 1500,
            MaxQueuedGlobalJobs: 2);

        BackupJobCreateResult first = await store.TryCreateQueuedJobAsync(
            new WorkspaceBackupJob
            {
                Scope = BackupArchiveScope.Workspace,
                WorkspaceId = workspaceId,
                InitiatedByUserId = userId,
                InitiatedByDisplayName = "Owner",
                OptionsJson = "{\"includeMedia\":true}",
            },
            constraints,
            now,
            ct);

        _ = first.IsCreated.Should().BeTrue();
        _ = first.Job.Should().NotBeNull();
        _ = first.Job!.Status.Should().Be(WorkspaceBackupJobStatus.Queued);

        // Second concurrent job for same workspace is rejected as AlreadyInFlight.
        BackupJobCreateResult duplicateInFlight = await store.TryCreateQueuedJobAsync(
            new WorkspaceBackupJob
            {
                Scope = BackupArchiveScope.Workspace,
                WorkspaceId = workspaceId,
            },
            constraints,
            now.AddSeconds(5),
            ct);
        _ = duplicateInFlight.Outcome.Should().Be(BackupJobCreateOutcome.AlreadyInFlight);

        // Update progress (clamped) and mark first job ready.
        _ = (await store.UpdateProgressAsync(first.Job.Id, WorkspaceBackupJobStatus.Running, 150, "stage.export", now.AddSeconds(10), ct)).Should().BeTrue();
        WorkspaceBackupJob? running = await store.GetByIdAsync(first.Job.Id, ct);
        _ = running!.ProgressPercent.Should().Be(100);
        _ = running.StartedAtUtc.Should().Be(now.AddSeconds(10));

        _ = (await store.MarkCompletedAsync(
            first.Job.Id,
            "ws-backup-1.sabackup",
            "backups/ws-1.sabackup",
            600,
            new string('A', 64),
            now.AddMinutes(1),
            now.AddHours(24),
            ct)).Should().BeTrue();

        // Cooldown blocks immediately after completion and reports RetryAfterUtc.
        BackupJobCreateResult duringCooldown = await store.TryCreateQueuedJobAsync(
            new WorkspaceBackupJob
            {
                Scope = BackupArchiveScope.Workspace,
                WorkspaceId = workspaceId,
            },
            constraints,
            now.AddMinutes(5),
            ct);
        _ = duringCooldown.Outcome.Should().Be(BackupJobCreateOutcome.CooldownActive);
        _ = duringCooldown.RetryAfterUtc.Should().Be(now.AddMinutes(11));

        // After cooldown, second job succeeds and reaches max ready count of 2.
        BackupJobCreateResult second = await store.TryCreateQueuedJobAsync(
            new WorkspaceBackupJob
            {
                Scope = BackupArchiveScope.Workspace,
                WorkspaceId = workspaceId,
            },
            constraints,
            now.AddMinutes(12),
            ct);
        _ = second.IsCreated.Should().BeTrue();
        _ = (await store.MarkCompletedAsync(
            second.Job!.Id,
            "ws-backup-2.sabackup",
            "backups/ws-2.sabackup",
            500,
            new string('b', 64),
            now.AddMinutes(13),
            now.AddHours(24),
            ct)).Should().BeTrue();

        BackupJobCreateResult overReadyCount = await store.TryCreateQueuedJobAsync(
            new WorkspaceBackupJob
            {
                Scope = BackupArchiveScope.Workspace,
                WorkspaceId = workspaceId,
            },
            constraints,
            now.AddMinutes(30),
            ct);
        _ = overReadyCount.Outcome.Should().Be(BackupJobCreateOutcome.MaxReadyBackupsReached);

        // Deleting one ready backup frees the count slot, but workspace bytes check still applies when tightened.
        _ = (await store.MarkDeletedAsync(first.Job.Id, now.AddMinutes(31), ct)).Should().BeTrue();
        BackupJobCreateResult overWorkspaceBytes = await store.TryCreateQueuedJobAsync(
            new WorkspaceBackupJob
            {
                Scope = BackupArchiveScope.Workspace,
                WorkspaceId = workspaceId,
            },
            constraints with { MaxWorkspaceStorageBytes = 500 },
            now.AddMinutes(32),
            ct);
        _ = overWorkspaceBytes.Outcome.Should().Be(BackupJobCreateOutcome.WorkspaceStorageQuotaExceeded);

        // Deleting second frees workspace bytes, then verify global storage quota rejection for global scope.
        BackupJobCreateResult globalOverBytes = await store.TryCreateQueuedJobAsync(
            new WorkspaceBackupJob
            {
                Scope = BackupArchiveScope.GlobalInstance,
                WorkspaceId = null,
            },
            constraints with { MaxGlobalStorageBytes = 500 },
            now.AddMinutes(35),
            ct);
        _ = globalOverBytes.Outcome.Should().Be(BackupJobCreateOutcome.GlobalStorageQuotaExceeded);
    }

    [Fact]
    [Trait("Member", "TryCreateQueuedJobAsync")]
    public async Task TryCreateQueuedJobAsync_EnforcesGlobalQueueCapAndRejectsInvalidScopeWorkspaceCombination()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        using WorkspaceBackupJobStore store = new(factory);
        DateTimeOffset now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

        Func<Task> workspaceMissingId = async () => _ = await store.TryCreateQueuedJobAsync(
            new WorkspaceBackupJob { Scope = BackupArchiveScope.Workspace, WorkspaceId = null },
            new BackupJobQuotaConstraints(0, 0, 0, 0),
            now,
            ct).ConfigureAwait(false);
        _ = await workspaceMissingId.Should().ThrowAsync<ArgumentException>();

        Func<Task> globalWithWorkspaceId = async () => _ = await store.TryCreateQueuedJobAsync(
            new WorkspaceBackupJob { Scope = BackupArchiveScope.GlobalInstance, WorkspaceId = workspaceId },
            new BackupJobQuotaConstraints(0, 0, 0, 0),
            now,
            ct).ConfigureAwait(false);
        _ = await globalWithWorkspaceId.Should().ThrowAsync<ArgumentException>();

        BackupJobQuotaConstraints queueCapOne = new(0, 0, 0, 0, MaxQueuedGlobalJobs: 1);
        _ = (await store.TryCreateQueuedJobAsync(
            new WorkspaceBackupJob { Scope = BackupArchiveScope.Workspace, WorkspaceId = workspaceId },
            queueCapOne,
            now,
            ct)).IsCreated.Should().BeTrue();

        BackupJobCreateResult queueFull = await store.TryCreateQueuedJobAsync(
            new WorkspaceBackupJob { Scope = BackupArchiveScope.GlobalInstance, WorkspaceId = null },
            queueCapOne,
            now.AddSeconds(1),
            ct);
        _ = queueFull.Outcome.Should().Be(BackupJobCreateOutcome.GlobalQueueFull);
    }

    #endregion

    #region LifecycleAndQueries

    [Fact]
    [Trait("Member", "GetStorageSummaryAsync")]
    public async Task LifecycleMethods_HandleExpiryInterruptedFailurePagingSummaryAndCascadeRules()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (Guid userId, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        using WorkspaceBackupJobStore store = new(factory);
        DateTimeOffset now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        BackupJobQuotaConstraints open = new(0, 0, 0, 0, 0);

        BackupJobCreateResult wsJob = await store.TryCreateQueuedJobAsync(
            new WorkspaceBackupJob
            {
                Scope = BackupArchiveScope.Workspace,
                WorkspaceId = workspaceId,
                InitiatedByUserId = userId,
            },
            open,
            now,
            ct);
        _ = (await store.MarkCompletedAsync(
            wsJob.Job!.Id,
            "ws.sabackup",
            "backups/ws.sabackup",
            400,
            new string('1', 64),
            now.AddMinutes(1),
            now.AddHours(1),
            ct)).Should().BeTrue();

        BackupJobCreateResult globalJob = await store.TryCreateQueuedJobAsync(
            new WorkspaceBackupJob
            {
                Scope = BackupArchiveScope.GlobalInstance,
                InitiatedByUserId = userId,
            },
            open,
            now.AddMinutes(2),
            ct);
        _ = (await store.MarkCompletedAsync(
            globalJob.Job!.Id,
            "global.sabackup",
            "backups/global.sabackup",
            900,
            new string('2', 64),
            now.AddMinutes(3),
            now.AddHours(5),
            ct)).Should().BeTrue();

        BackupJobCreateResult inFlight = await store.TryCreateQueuedJobAsync(
            new WorkspaceBackupJob
            {
                Scope = BackupArchiveScope.Workspace,
                WorkspaceId = workspaceId,
                InitiatedByUserId = userId,
            },
            open,
            now.AddMinutes(4),
            ct);

        BackupJobStorageSummary summary = await store.GetStorageSummaryAsync(workspaceId, ct);
        _ = summary.ReadyJobCount.Should().Be(2);
        _ = summary.InFlightJobCount.Should().Be(1);
        _ = summary.ReadyStorageBytes.Should().Be(1300);
        _ = summary.WorkspaceReadyJobCount.Should().Be(1);
        _ = summary.WorkspaceReadyStorageBytes.Should().Be(400);

        BackupJobPagedResult paged = await store.ListAllAsync(
            new BackupJobQueryFilter(Scope: BackupArchiveScope.Workspace, WorkspaceId: workspaceId, Skip: 0, Take: 1),
            ct);
        _ = paged.TotalCount.Should().Be(2);
        _ = paged.Items.Should().ContainSingle(j => j.Id == inFlight.Job!.Id);

        _ = (await store.ListByWorkspaceAsync(workspaceId, 10, ct)).Should().HaveCount(2);

        // Fail interrupted in-flight jobs.
        _ = (await store.FailInterruptedInFlightJobsAsync("Host restarted", now.AddMinutes(5), ct)).Should().Be(1);
        WorkspaceBackupJob? failed = await store.GetByIdAsync(inFlight.Job!.Id, ct);
        _ = failed!.Status.Should().Be(WorkspaceBackupJobStatus.Failed);
        _ = failed.ErrorMessage.Should().Be("Host restarted");

        // MarkFailedAsync works directly as well.
        _ = (await store.MarkFailedAsync(failed.Id, "Updated failure", now.AddMinutes(6), ct)).Should().BeTrue();
        _ = (await store.GetByIdAsync(failed.Id, ct))!.ErrorMessage.Should().Be("Updated failure");

        // Expiry lists only ready jobs past ExpiresAtUtc.
        IReadOnlyList<WorkspaceBackupJob> expired = await store.ListExpiredReadyJobsAsync(now.AddHours(2), 10, ct);
        _ = expired.Should().ContainSingle(j => j.Id == wsJob.Job!.Id);
        _ = (await store.MarkExpiredAsync(wsJob.Job!.Id, now.AddHours(2), ct)).Should().BeTrue();
        WorkspaceBackupJob? afterExpire = await store.GetByIdAsync(wsJob.Job!.Id, ct);
        _ = afterExpire!.Status.Should().Be(WorkspaceBackupJobStatus.Expired);
        _ = afterExpire.BlobKey.Should().BeNull();

        // Deleting workspace cascades workspace jobs; deleting user nulls InitiatedByUserId on global job.
        StreamActionsDbContext db = factory.CreateDbContext();
        await using (db.ConfigureAwait(false))
        {
            _ = await db.Workspaces.Where(w => w.Id == workspaceId).ExecuteDeleteAsync(ct);
            _ = await db.PanelUsers.Where(u => u.Id == userId).ExecuteDeleteAsync(ct);
        }

        _ = (await store.ListByWorkspaceAsync(workspaceId, 10, ct)).Should().BeEmpty();
        WorkspaceBackupJob? globalAfterUserDelete = await store.GetByIdAsync(globalJob.Job!.Id, ct);
        _ = globalAfterUserDelete.Should().NotBeNull();
        _ = globalAfterUserDelete!.InitiatedByUserId.Should().BeNull();
    }

    #endregion
}
