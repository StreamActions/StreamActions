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
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Platforms;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Workspaces;
using StreamActions.Database.Services;
using System.Text;
using Xunit;

namespace StreamActions.Database.Tests;

public sealed class WorkspacePortableArchiveServiceTests
{
    #region ExportAsync
    [Fact]
    [Trait("Member", "ExportAsync")]
    public async Task ExportAndImport_RoundTripsWorkspaceData_WithoutLeakingSecretsOrTokens()
    {
        using TestSqliteContextFactory factory = new();
        (_, Guid sourceWorkspaceId) = await factory.SeedWorkspaceAsync(TestContext.Current.CancellationToken);
        (_, Guid targetWorkspaceId) = await factory.SeedWorkspaceAsync(TestContext.Current.CancellationToken);
        CancellationToken ct = TestContext.Current.CancellationToken;

        Guid groupId = Guid.CreateVersion7();
        const string encryptedSecretValue = "SUPER_SENSITIVE_ENCRYPTED_SECRET_VALUE";
        const string encryptedTokenJson = "SUPER_SENSITIVE_OAUTH_TOKEN_JSON";

        await using (StreamActionsDbContext db = factory.CreateDbContext())
        {
            _ = db.CustomCommands.Add(new CustomCommand
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = sourceWorkspaceId,
                Trigger = "!lurk",
                AliasesJson = "[\"!brb\"]",
                RoutineJson = "{\"steps\":[]}",
                IsEnabled = true,
            });

            _ = db.PermissionGroups.Add(new PermissionGroup
            {
                Id = groupId,
                WorkspaceId = sourceWorkspaceId,
                Name = "VIP",
            });

            _ = db.PermissionGrants.Add(new PermissionGrant
            {
                Id = Guid.CreateVersion7(),
                GroupId = groupId,
                PermissionKey = "command.lurk",
                State = PermissionState.Allow,
            });

            _ = db.WorkspaceSecrets.Add(new WorkspaceSecret
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = sourceWorkspaceId,
                SecretName = "external_api_key",
                EncryptedValue = encryptedSecretValue,
                AllowedHostPatternsJson = "[\"api.example.com\"]",
                Status = CredentialStatus.Active,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            });

            _ = db.PlatformCredentials.Add(new PlatformCredential
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = sourceWorkspaceId,
                PlatformId = "twitch",
                TokenRole = TokenRole.Broadcaster,
                EncryptedTokenJson = encryptedTokenJson,
                Status = CredentialStatus.Active,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            });

            DateTimeOffset followAt = new(2026, 1, 15, 8, 0, 0, TimeSpan.Zero);
            DateTimeOffset activityAt = new(2026, 1, 30, 18, 0, 0, TimeSpan.Zero);
            Guid viewerProfileId = Guid.CreateVersion7();
            _ = db.WorkspaceViewerProfiles.Add(new WorkspaceViewerProfile
            {
                Id = viewerProfileId,
                WorkspaceId = sourceWorkspaceId,
                LastKnownLogin = "viewerone",
                LastKnownDisplayName = "ViewerOne",
                Points = 500,
                WatchTimeSeconds = 3600,
                ChatXp = 120,
                HasEverFollowed = true,
                FirstFollowedAtUtc = followAt,
                LastActivityAtUtc = activityAt,
                UpdatedAtUtc = activityAt,
            });
            db.WorkspaceViewerIdentities.AddRange(
                new WorkspaceViewerIdentity
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = sourceWorkspaceId,
                    ViewerProfileId = viewerProfileId,
                    PlatformId = "twitch",
                    PlatformUserId = "viewer-1",
                    NormalizedLogin = "viewerone",
                    DisplayName = "ViewerOne",
                    IsPrimary = true,
                    LinkedAtUtc = followAt,
                },
                new WorkspaceViewerIdentity
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = sourceWorkspaceId,
                    ViewerProfileId = viewerProfileId,
                    PlatformId = "discord",
                    PlatformUserId = "viewer-dc-1",
                    NormalizedLogin = "viewerone_dc",
                    DisplayName = "ViewerOneDC",
                    IsPrimary = false,
                    LinkedAtUtc = activityAt,
                });

            _ = await db.SaveChangesAsync(ct);
        }

        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 2, 1, 12, 0, 0, TimeSpan.Zero));
        WorkspacePortableArchiveService service = new(factory, timeProvider);

        MemoryStream zipStream = new();
        await using (zipStream.ConfigureAwait(false))
        {
            await service.ExportWorkspaceZipAsync(sourceWorkspaceId, zipStream, cancellationToken: ct);

            byte[] archiveBytes = zipStream.ToArray();
            string rawArchiveAscii = Encoding.UTF8.GetString(archiveBytes);
            _ = rawArchiveAscii.Should().NotContain(encryptedSecretValue);
            _ = rawArchiveAscii.Should().NotContain(encryptedTokenJson);

            zipStream.Position = 0;
            _ = await service.ImportWorkspaceZipAsync(targetWorkspaceId, zipStream, cancellationToken: ct);
        }

        await using StreamActionsDbContext verifyDb = factory.CreateDbContext();
        CustomCommand? importedCommand = await verifyDb.CustomCommands
            .FirstOrDefaultAsync(x => (x.WorkspaceId == targetWorkspaceId) && (x.Trigger == "!lurk"), ct);
        PermissionGroup? importedGroup = await verifyDb.PermissionGroups
            .FirstOrDefaultAsync(x => (x.WorkspaceId == targetWorkspaceId) && (x.Name == "VIP"), ct);

        _ = importedCommand.Should().NotBeNull();
        _ = importedGroup.Should().NotBeNull();

        PermissionGrant? importedGrant = await verifyDb.PermissionGrants
            .FirstOrDefaultAsync(x => x.GroupId == importedGroup!.Id, ct);
        _ = importedGrant.Should().NotBeNull();
        _ = importedGrant!.PermissionKey.Should().Be("command.lurk");
        _ = (await verifyDb.WorkspaceSecrets.CountAsync(x => x.WorkspaceId == targetWorkspaceId, ct)).Should().Be(0);
        _ = (await verifyDb.PlatformCredentials.CountAsync(x => x.WorkspaceId == targetWorkspaceId, ct)).Should().Be(0);

        WorkspaceViewerIdentity? importedTwitch = await verifyDb.WorkspaceViewerIdentities
            .Include(static x => x.ViewerProfile)
            .FirstOrDefaultAsync(x => (x.WorkspaceId == targetWorkspaceId) && (x.PlatformId == "twitch") && (x.PlatformUserId == "viewer-1"), ct);
        WorkspaceViewerIdentity? importedDiscord = await verifyDb.WorkspaceViewerIdentities
            .FirstOrDefaultAsync(x => (x.WorkspaceId == targetWorkspaceId) && (x.PlatformId == "discord") && (x.PlatformUserId == "viewer-dc-1"), ct);
        _ = importedTwitch.Should().NotBeNull();
        _ = importedDiscord.Should().NotBeNull();
        _ = importedDiscord!.ViewerProfileId.Should().Be(importedTwitch!.ViewerProfileId);
        _ = importedTwitch.ViewerProfile!.HasEverFollowed.Should().BeTrue();
        _ = importedTwitch.ViewerProfile.FirstFollowedAtUtc.Should().Be(new DateTimeOffset(2026, 1, 15, 8, 0, 0, TimeSpan.Zero));
        _ = importedTwitch.ViewerProfile.LastActivityAtUtc.Should().Be(new DateTimeOffset(2026, 1, 30, 18, 0, 0, TimeSpan.Zero));
    }
    #endregion

    #region ImportAsync
    [Fact]
    [Trait("Member", "ImportAsync")]
    public async Task ImportAsync_WhenArchiveLacksViewerIdentities_SynthesizesPrimaryIdentityFromLegacyProfileDto()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid targetWorkspaceId) = await factory.SeedWorkspaceAsync(ct);

        DateTimeOffset updatedAt = new(2026, 1, 20, 10, 0, 0, TimeSpan.Zero);
        WorkspacePortableArchive legacyArchive = new()
        {
            FormatVersion = 1,
            ExportedAtUtc = updatedAt,
            SourceWorkspaceId = Guid.CreateVersion7(),
            WorkspaceName = "Legacy Workspace",
            PrimaryPlatformId = "twitch",
            ViewerProfiles =
            [
                new PortableViewerProfileDto
                {
                    PlatformId = "Twitch",
                    PlatformUserId = "Legacy-1",
                    LastKnownLogin = "LegacyUser",
                    LastKnownDisplayName = "LegacyUser",
                    Points = 350,
                    WatchTimeSeconds = 900,
                    ChatXp = 45,
                    HasEverFollowed = true,
                    FirstFollowedAtUtc = updatedAt.AddDays(-5),
                    LastActivityAtUtc = updatedAt,
                    UpdatedAtUtc = updatedAt,
                },
            ],
            ViewerIdentities = [],
        };

        WorkspacePortableArchiveService service = new(factory, new FakeTimeProvider(updatedAt));
        await service.ImportAsync(targetWorkspaceId, legacyArchive, ct);

        await using StreamActionsDbContext verifyDb = factory.CreateDbContext();
        WorkspaceViewerIdentity? synthesized = await verifyDb.WorkspaceViewerIdentities
            .Include(static x => x.ViewerProfile)
            .FirstOrDefaultAsync(x => (x.WorkspaceId == targetWorkspaceId) && (x.PlatformUserId == "legacy-1"), ct);

        _ = synthesized.Should().NotBeNull();
        _ = synthesized!.PlatformId.Should().Be("twitch");
        _ = synthesized.IsPrimary.Should().BeTrue();
        _ = synthesized.ViewerProfile!.Points.Should().Be(350);
    }
    #endregion
}
