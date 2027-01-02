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
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Database.Security;
using StreamActions.Database.Services;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Database.Tests;

/// <summary>
/// SQLite in-memory persistence tests for <see cref="VerifierTokenStore"/> and verifier token policy persistence
/// on <see cref="WorkspaceStore"/> and <see cref="InstanceSettingsService"/>.
/// </summary>
public sealed class VerifierTokenStoreTests
{
    #region VerifierTokenStore

    /// <summary>
    /// Verifies CRUD lifecycle, <see cref="WorkspaceVerifierToken.OverlayId"/> persistence,
    /// <see cref="WorkspaceVerifierToken.LastUsedAtUtc"/> updates, rotation, and revocation.
    /// </summary>
    [Fact]
    [Trait("Member", "VerifierTokenStore")]
    public async Task VerifierTokenStore_CrudTouchRotateAndRevoke_PersistsCorrectly()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        VerifierTokenStore store = new(factory);

        Guid overlayId = Guid.NewGuid();
        DateTimeOffset createdAt = new(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);
        DateTimeOffset expiresAt = createdAt.AddDays(30);
        string initialHash = new('a', 64);

        WorkspaceVerifierToken created = await store.CreateAsync(new WorkspaceVerifierToken
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = "Main Overlay",
            TokenHashSha256 = initialHash,
            ScopesJson = "[\"overlay:view\"]",
            OverlayId = overlayId,
            ExpiresAtUtc = expiresAt,
            CreatedAtUtc = createdAt,
        }, ct);

        WorkspaceVerifierToken? byId = await store.GetByIdAsync(workspaceId, created.Id, ct);
        _ = byId.Should().NotBeNull();
        _ = byId!.OverlayId.Should().Be(overlayId);
        _ = byId.LastUsedAtUtc.Should().BeNull();

        WorkspaceVerifierToken? byHash = await store.GetByHashAsync(initialHash, ct);
        _ = byHash.Should().NotBeNull();
        _ = byHash!.Id.Should().Be(created.Id);

        IReadOnlyList<WorkspaceVerifierToken> listed = await store.ListByWorkspaceAsync(workspaceId, ct);
        _ = listed.Should().ContainSingle(t => t.Id == created.Id);

        DateTimeOffset usedAt = createdAt.AddMinutes(5);
        await store.TouchLastUsedAsync(created.Id, usedAt, ct);
        WorkspaceVerifierToken? touched = await store.GetByIdAsync(workspaceId, created.Id, ct);
        _ = touched!.LastUsedAtUtc.Should().Be(usedAt);

        string rotatedHash = new('b', 64);
        DateTimeOffset rotatedExpiry = createdAt.AddDays(15);
        WorkspaceVerifierToken? rotated = await store.RotateAsync(workspaceId, created.Id, rotatedHash, rotatedExpiry, ct);
        _ = rotated.Should().NotBeNull();
        _ = rotated!.TokenHashSha256.Should().Be(rotatedHash);
        _ = rotated.ExpiresAtUtc.Should().Be(rotatedExpiry);
        _ = rotated.LastUsedAtUtc.Should().BeNull();
        _ = (await store.GetByHashAsync(initialHash, ct)).Should().BeNull();
        _ = (await store.GetByHashAsync(rotatedHash, ct)).Should().NotBeNull();

        // Cross-workspace revoke must not delete the token.
        _ = (await store.RevokeAsync(Guid.NewGuid(), created.Id, ct)).Should().BeFalse();
        _ = (await store.RevokeAsync(workspaceId, created.Id, ct)).Should().BeTrue();
        _ = (await store.RevokeAsync(workspaceId, created.Id, ct)).Should().BeFalse();
        _ = (await store.ListByWorkspaceAsync(workspaceId, ct)).Should().BeEmpty();
    }

    /// <summary>
    /// Verifies unique index enforcement on <see cref="WorkspaceVerifierToken.TokenHashSha256"/>
    /// and cascade deletion when the parent <see cref="Workspace"/> is deleted.
    /// </summary>
    [Fact]
    [Trait("Member", "VerifierTokenStore")]
    public async Task VerifierTokenStore_EnforcesUniqueHashIndexAndCascadeDeletesWithWorkspace()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        VerifierTokenStore store = new(factory);
        string duplicateHash = new('c', 64);

        _ = await store.CreateAsync(new WorkspaceVerifierToken
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = "Token 1",
            TokenHashSha256 = duplicateHash,
            ScopesJson = "[\"api:commands:read\"]",
            CreatedAtUtc = DateTimeOffset.UtcNow,
        }, ct);

        Func<Task> insertDuplicate = async () => _ = await store.CreateAsync(new WorkspaceVerifierToken
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = "Token 2",
            TokenHashSha256 = duplicateHash,
            ScopesJson = "[\"api:commands:read\"]",
            CreatedAtUtc = DateTimeOffset.UtcNow,
        }, ct).ConfigureAwait(false);
        _ = await insertDuplicate.Should().ThrowAsync<DbUpdateException>();

        // Delete parent workspace -> token must be cascade-deleted.
        StreamActionsDbContext db = factory.CreateDbContext();
        await using (db.ConfigureAwait(false))
        {
            _ = await db.Workspaces.Where(w => w.Id == workspaceId).ExecuteDeleteAsync(ct);
        }

        _ = (await store.ListByWorkspaceAsync(workspaceId, ct)).Should().BeEmpty();
    }

    /// <summary>
    /// Verifies root-scoped personal access token CRUD isolation from workspace queries
    /// and <c>SetNull</c> handling when the issuing panel user is deleted.
    /// </summary>
    [Fact]
    [Trait("Member", "ListRootTokensAsync")]
    public async Task VerifierTokenStore_RootTokensRemainIsolatedAndNullCreatorOnUserDelete()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (Guid userId, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        VerifierTokenStore store = new(factory);
        DateTimeOffset createdAt = new(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);

        WorkspaceVerifierToken rootToken = await store.CreateAsync(new WorkspaceVerifierToken
        {
            Id = Guid.CreateVersion7(),
            ScopeLevel = VerifierTokenOwnerScope.Root,
            WorkspaceId = null,
            CreatedByUserId = userId,
            Name = "Root Automation",
            TokenHashSha256 = new string('d', 64),
            ScopesJson = "[\"root:backups:read\"]",
            CreatedAtUtc = createdAt,
        }, ct);

        _ = (await store.ListByWorkspaceAsync(workspaceId, ct)).Should().BeEmpty();
        _ = (await store.GetByIdAsync(workspaceId, rootToken.Id, ct)).Should().BeNull();
        _ = (await store.ListRootTokensAsync(ct)).Should().ContainSingle(t => t.Id == rootToken.Id);
        _ = (await store.GetRootByIdAsync(rootToken.Id, ct))!.CreatedByUserId.Should().Be(userId);

        string rotatedHash = new('e', 64);
        WorkspaceVerifierToken? rotated = await store.RotateRootAsync(rootToken.Id, rotatedHash, createdAt.AddDays(7), ct);
        _ = rotated.Should().NotBeNull();
        _ = rotated!.TokenHashSha256.Should().Be(rotatedHash);

        // Delete creator user -> CreatedByUserId must be nulled instead of deleting the root token.
        StreamActionsDbContext db = factory.CreateDbContext();
        await using (db.ConfigureAwait(false))
        {
            _ = await db.Workspaces.Where(w => w.Id == workspaceId).ExecuteDeleteAsync(ct);
            _ = await db.PanelUsers.Where(u => u.Id == userId).ExecuteDeleteAsync(ct);
        }

        WorkspaceVerifierToken? afterUserDelete = await store.GetRootByIdAsync(rootToken.Id, ct);
        _ = afterUserDelete.Should().NotBeNull();
        _ = afterUserDelete!.CreatedByUserId.Should().BeNull();

        _ = (await store.RevokeRootAsync(rootToken.Id, ct)).Should().BeTrue();
        _ = (await store.ListRootTokensAsync(ct)).Should().BeEmpty();
    }

    #endregion

    #region PolicyPersistence

    /// <summary>
    /// Verifies that <see cref="WorkspaceStore"/> and <see cref="InstanceSettingsService"/> persist and validate
    /// <c>RequireVerifierTokenExpiry</c> and <c>MaxVerifierTokenLifetimeDays</c>.
    /// </summary>
    [Fact]
    [Trait("Member", "UpdateWorkspaceAsync")]
    public async Task WorkspaceStoreAndInstanceSettingsService_PersistAndValidateVerifierTokenPolicies()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (Guid userId, _) = await factory.SeedWorkspaceAsync(ct);
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero));

        SecretProtectionService protection = new(new EphemeralDataProtectionProvider(), NullLogger<SecretProtectionService>.Instance);
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        PermissionStore permissionStore = new(factory, fakeTime, eventBus);
        WorkspaceStore workspaceStore = new(factory, protection, permissionStore, fakeTime);
        using InstanceSettingsService settingsService = new(factory, fakeTime);

        Workspace created = await workspaceStore.CreateWorkspaceAsync(new Workspace
        {
            OwnerUserId = userId,
            Name = "Policy Workspace",
            PrimaryPlatformId = "twitch",
            RequireVerifierTokenExpiry = true,
            MaxVerifierTokenLifetimeDays = 90,
        }, cancellationToken: ct);

        _ = created.RequireVerifierTokenExpiry.Should().BeTrue();
        _ = created.MaxVerifierTokenLifetimeDays.Should().Be(90);

        created.RequireVerifierTokenExpiry = false;
        created.MaxVerifierTokenLifetimeDays = 30;
        Workspace updated = await workspaceStore.UpdateWorkspaceAsync(created, ct);
        _ = updated.RequireVerifierTokenExpiry.Should().BeFalse();
        _ = updated.MaxVerifierTokenLifetimeDays.Should().Be(30);

        Workspace? reloaded = await workspaceStore.GetByIdAsync(created.Id, ct);
        _ = reloaded!.RequireVerifierTokenExpiry.Should().BeFalse();
        _ = reloaded.MaxVerifierTokenLifetimeDays.Should().Be(30);

        created.MaxVerifierTokenLifetimeDays = 0;
        Func<Task> invalidWorkspaceMax = async () => _ = await workspaceStore.UpdateWorkspaceAsync(created, ct).ConfigureAwait(false);
        _ = await invalidWorkspaceMax.Should().ThrowAsync<ArgumentOutOfRangeException>();

        InstanceSettings settings = await settingsService.GetAsync(ct);
        settings.RequireVerifierTokenExpiry = true;
        settings.MaxVerifierTokenLifetimeDays = 365;
        await settingsService.UpdateAsync(settings, ct);

        using InstanceSettingsService freshSettingsService = new(factory, fakeTime);
        InstanceSettings reloadedSettings = await freshSettingsService.GetAsync(ct);
        _ = reloadedSettings.RequireVerifierTokenExpiry.Should().BeTrue();
        _ = reloadedSettings.MaxVerifierTokenLifetimeDays.Should().Be(365);

        reloadedSettings.MaxVerifierTokenLifetimeDays = 3651;
        Func<Task> invalidInstanceMax = async () => await freshSettingsService.UpdateAsync(reloadedSettings, ct).ConfigureAwait(false);
        _ = await invalidInstanceMax.Should().ThrowAsync<ArgumentOutOfRangeException>();
    }

    #endregion
}
