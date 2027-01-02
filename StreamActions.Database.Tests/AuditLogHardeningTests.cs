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

using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Security;
using StreamActions.Core.Workspaces;
using StreamActions.Database.Services;
using Xunit;

namespace StreamActions.Database.Tests;

/// <summary>
/// Integration tests covering SQL-bounded audit log queries, snapshot truncation, and retention purging on SQLite.
/// </summary>
public sealed class AuditLogHardeningTests
{
    #region RecordAsync

    /// <summary>
    /// Verifies that <see cref="AuditLogService.RecordAsync"/> redacts secrets and truncates oversized JSON snapshots to 32,768 characters.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "RecordAsync")]
    public async Task RecordAsync_WhenJsonSnapshotsExceed32KiB_RedactsAndTruncatesSafely()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (Guid userId, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        SecretRedactor redactor = new();
        redactor.RegisterSecret("ultra-secret-value");
        AuditLogService service = new(factory, redactor, new FakeTimeProvider(new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero)));

        string largeBefore = $"{{\"secret\":\"ultra-secret-value\",\"pad\":\"{new string('b', 40_000)}\"}}";
        string largeAfter = $"{{\"secret\":\"ultra-secret-value\",\"pad\":\"{new string('a', 40_000)}\"}}";

        await service.RecordAsync(new WorkspaceAuditLog
        {
            WorkspaceId = workspaceId,
            ActorUserId = userId,
            ActorDisplayName = "Owner",
            Source = AuditSource.WebUI,
            ActionType = "LargeChange",
            BeforeJsonRedacted = largeBefore,
            AfterJsonRedacted = largeAfter,
        }, ct);

        IReadOnlyList<WorkspaceAuditLog> recent = await service.GetRecentAsync(workspaceId, 5, ct);
        WorkspaceAuditLog persisted = recent.Should().ContainSingle().Subject;
        _ = persisted.BeforeJsonRedacted.Should().NotBeNull();
        _ = persisted.BeforeJsonRedacted.Length.Should().Be(AuditLogService.MaxJsonPayloadLength);
        _ = persisted.BeforeJsonRedacted.Should().EndWith("...[truncated]").And.NotContain("ultra-secret-value");
        _ = persisted.AfterJsonRedacted.Should().NotBeNull();
        _ = persisted.AfterJsonRedacted.Length.Should().Be(AuditLogService.MaxJsonPayloadLength);
        _ = persisted.AfterJsonRedacted.Should().EndWith("...[truncated]").And.NotContain("ultra-secret-value");
    }

    #endregion

    #region GetRecentAsync

    /// <summary>
    /// Verifies that <see cref="AuditLogService.GetRecentAsync"/> sorts UTC instants accurately in SQLite across mixed offsets and clamps results to <see cref="AuditLogService.MaxRecentCount"/>.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "GetRecentAsync")]
    public async Task GetRecentAsync_OnSqlite_OrdersByUtcInstantInSqlAndClampsCount()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        DateTimeOffset baseUtc = new(2026, 9, 1, 12, 0, 0, TimeSpan.Zero);
        AuditLogService service = new(factory, timeProvider: new FakeTimeProvider(baseUtc));

        await service.RecordAsync(new WorkspaceAuditLog
        {
            WorkspaceId = workspaceId,
            ActorDisplayName = "Op",
            ActionType = "Earliest",
            TimestampUtc = baseUtc.ToOffset(TimeSpan.FromHours(2)),
        }, ct);

        await service.RecordAsync(new WorkspaceAuditLog
        {
            WorkspaceId = workspaceId,
            ActorDisplayName = "Op",
            ActionType = "Newest",
            TimestampUtc = baseUtc.AddMinutes(30).ToOffset(TimeSpan.FromHours(-5)),
        }, ct);

        await service.RecordAsync(new WorkspaceAuditLog
        {
            WorkspaceId = workspaceId,
            ActorDisplayName = "Op",
            ActionType = "Middle",
            TimestampUtc = baseUtc.AddMinutes(10),
        }, ct);

        IReadOnlyList<WorkspaceAuditLog> topTwo = await service.GetRecentAsync(workspaceId, 2, ct);
        _ = topTwo.Select(static x => x.ActionType).Should().Equal("Newest", "Middle");

        IReadOnlyList<WorkspaceAuditLog> ordered = await service.GetRecentAsync(workspaceId, 1000, ct);
        _ = ordered.Select(static x => x.ActionType).Should().Equal("Newest", "Middle", "Earliest");
    }

    #endregion

    #region AuditLogRetentionHostedService

    /// <summary>
    /// Verifies that <see cref="AuditLogRetentionHostedService.PurgeExpiredAsync"/> deletes only entries older than <see cref="InstanceSettings.AuditLogRetentionDays"/>.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "PurgeExpiredAsync")]
    public async Task PurgeExpiredAsync_DeletesOnlyEntriesOlderThanRetentionWindow()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        DateTimeOffset nowUtc = new(2026, 9, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(nowUtc);
        using InstanceSettingsService settingsService = new(factory, timeProvider);

        InstanceSettings settings = await settingsService.GetAsync(ct);
        settings.AuditLogRetentionDays = 30;
        await settingsService.UpdateAsync(settings, ct);

        AuditLogService auditLogService = new(factory, timeProvider: timeProvider);
        await auditLogService.RecordAsync(new WorkspaceAuditLog
        {
            WorkspaceId = workspaceId,
            ActorDisplayName = "System",
            ActionType = "ExpiredEntry",
            TimestampUtc = nowUtc.AddDays(-31),
        }, ct);
        await auditLogService.RecordAsync(new WorkspaceAuditLog
        {
            WorkspaceId = workspaceId,
            ActorDisplayName = "System",
            ActionType = "RetainedEntry",
            TimestampUtc = nowUtc.AddDays(-29),
        }, ct);

        using AuditLogRetentionHostedService retentionService = new(factory, settingsService, timeProvider);
        int deleted = await retentionService.PurgeExpiredAsync(ct);
        _ = deleted.Should().Be(1);

        StreamActionsDbContext db = factory.CreateDbContext();
        await using (db.ConfigureAwait(false))
        {
            List<string> remaining = await db.WorkspaceAuditLogs
                .Select(static x => x.ActionType)
                .ToListAsync(ct);
            _ = remaining.Should().ContainSingle().Which.Should().Be("RetainedEntry");
        }
    }

    #endregion
}
