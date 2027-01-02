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
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Workspaces;
using StreamActions.Database.Services;
using System.Text.Json;
using Xunit;

namespace StreamActions.Database.Tests;

/// <summary>
/// Integration tests for <see cref="WorkspaceKeyValueStore"/> explorer enumeration,
/// <see cref="AuditLogService.GetByIdAsync"/>, <see cref="AuditLogRollbackService"/>, and
/// <see cref="WorkspacePortableArchiveService.ImportWorkspaceZipAsync"/>.
/// </summary>
public sealed class WorkspaceKeyValueExplorerAndAuditRollbackTests
{
    /// <summary>
    /// Shared web JSON serializer options.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    #region ListEntriesAsync

    /// <summary>
    /// Verifies that <see cref="WorkspaceKeyValueStore.ListEntriesAsync"/> returns ordered entries isolated by workspace and optionally filtered by table.
    /// </summary>
    [Fact]
    [Trait("Member", "ListEntriesAsync")]
    public async Task ListEntriesAsync_FiltersByWorkspaceAndOptionalTableName()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid wsA) = await factory.SeedWorkspaceAsync(ct);
        (_, Guid wsB) = await factory.SeedWorkspaceAsync(ct);
        WorkspaceKeyValueStore store = new(factory);

        await store.SetAsync(wsA, "i18n", "core", "ui.title", "My Bot", ct);
        await store.SetAsync(wsA, "Custom", "Settings", "Greeting", "Hello!", ct);
        await store.SetAsync(wsB, "Custom", "Settings", "Greeting", "Other", ct);

        IReadOnlyList<WorkspaceKeyValueItem> allWsA = await store.ListEntriesAsync(wsA, tableName: null, ct);
        _ = allWsA.Should().HaveCount(2);
        _ = allWsA[0].Should().Be(new WorkspaceKeyValueItem("custom", "settings", "greeting", "Hello!"));
        _ = allWsA[1].Should().Be(new WorkspaceKeyValueItem("i18n", "core", "ui.title", "My Bot"));

        IReadOnlyList<WorkspaceKeyValueItem> onlyI18n = await store.ListEntriesAsync(wsA, "I18N", ct);
        _ = onlyI18n.Should().ContainSingle()
            .Which.Should().Be(new WorkspaceKeyValueItem("i18n", "core", "ui.title", "My Bot"));
    }

    #endregion

    #region GetByIdAsync

    /// <summary>
    /// Verifies that <see cref="AuditLogService.GetByIdAsync"/> fetches workspace-scoped entries and rolls back via EF Core persistence.
    /// </summary>
    [Fact]
    [Trait("Member", "GetByIdAsync")]
    public async Task AuditLogServiceGetByIdAndRollback_RestoresDatastoreEntryInSqlite()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (Guid userId, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        (_, Guid otherWorkspaceId) = await factory.SeedWorkspaceAsync(ct);

        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 14, 0, 0, TimeSpan.Zero));
        AuditLogService auditService = new(factory, timeProvider: timeProvider);
        WorkspaceKeyValueStore kvStore = new(factory);

        Guid auditId = Guid.CreateVersion7();
        await auditService.RecordAsync(
            new WorkspaceAuditLog
            {
                Id = auditId,
                WorkspaceId = workspaceId,
                ActorUserId = userId,
                ActorDisplayName = "Owner",
                Source = AuditSource.WebUI,
                ActionType = "datastore.updated",
                EntityId = "vars:main:topic",
                BeforeJsonRedacted = JsonSerializer.Serialize(new WorkspaceKeyValueItem("vars", "main", "topic", "Old Stream Topic"), _jsonOptions),
                AfterJsonRedacted = JsonSerializer.Serialize(new WorkspaceKeyValueItem("vars", "main", "topic", "New Stream Topic"), _jsonOptions),
                TimestampUtc = timeProvider.GetUtcNow(),
            },
            ct);

        await kvStore.SetAsync(workspaceId, "vars", "main", "topic", "New Stream Topic", ct);

        _ = (await auditService.GetByIdAsync(otherWorkspaceId, auditId, ct)).Should().BeNull();
        _ = (await auditService.GetByIdAsync(workspaceId, auditId, ct)).Should().NotBeNull();

        AuditLogRollbackService rollbackService = new(auditService, timeProvider, keyValueStore: kvStore);
        AuditLogRollbackResult result = await rollbackService.RollbackAsync(workspaceId, auditId, userId, "Owner", ct);

        _ = result.Succeeded.Should().BeTrue();
        _ = (await kvStore.GetStringAsync(workspaceId, "vars", "main", "topic", null, ct)).Should().Be("Old Stream Topic");
    }

    #endregion

    #region ImportWorkspaceZipAsync

    /// <summary>
    /// Verifies that <see cref="WorkspacePortableArchiveService.ImportWorkspaceZipAsync"/> imports the archive
    /// and returns referenced <see cref="WorkspaceArchiveImportSummary.SecretMetadata"/> names.
    /// </summary>
    [Fact]
    [Trait("Member", "ImportWorkspaceZipAsync")]
    public async Task ImportWorkspaceZipAsync_ReturnsSummaryWithSecretMetadataNames()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid sourceWs) = await factory.SeedWorkspaceAsync(ct);
        (_, Guid targetWs) = await factory.SeedWorkspaceAsync(ct);

        await using (StreamActionsDbContext db = factory.CreateDbContext())
        {
            _ = db.WorkspaceSecrets.Add(new WorkspaceSecret
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = sourceWs,
                SecretName = "webhook_bearer",
                EncryptedValue = "ENCRYPTED_NEVER_EXPORTED",
                AllowedHostPatternsJson = "[\"hooks.example.com\"]",
                Status = CredentialStatus.Active,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            });
            _ = await db.SaveChangesAsync(ct);
        }

        WorkspacePortableArchiveService service = new(factory, TimeProvider.System);
        using MemoryStream ms = new();
        await service.ExportWorkspaceZipAsync(sourceWs, ms, cancellationToken: ct);
        ms.Position = 0;

        WorkspaceArchiveImportSummary summary = await service.ImportWorkspaceZipAsync(targetWs, ms, cancellationToken: ct);

        _ = summary.SecretMetadata.Should().ContainSingle(s => s.SecretName == "webhook_bearer");
    }

    #endregion
}
