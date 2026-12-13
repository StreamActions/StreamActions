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
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Database.Security;
using StreamActions.Database.Services;
using Xunit;

namespace StreamActions.Database.Tests;

public sealed class WorkspaceStoreTests
{
    #region CreateWorkspaceAsync

    [Fact]
    [Trait("Member", "CreateWorkspaceAsync")]
    public async Task CreateWorkspaceAsync_NormalizesPlatformIdAndSeedsBuiltInWorkspaceGroups()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (Guid userId, _) = await factory.SeedWorkspaceAsync(ct);

        SecretProtectionService protection = new(new EphemeralDataProtectionProvider(), NullLogger<SecretProtectionService>.Instance);
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        PermissionStore permissionStore = new(factory, timeProvider, eventBus);
        WorkspaceStore store = new(factory, protection, permissionStore, timeProvider);

        Workspace created = await store.CreateWorkspaceAsync(
            new Workspace
            {
                OwnerUserId = userId,
                Name = "  Main Channel  ",
                PrimaryPlatformId = "  TWITCH ",
            },
            new WorkspacePlatform
            {
                PlatformId = " TWITCH ",
                Role = PlatformRole.Primary,
                PlatformChannelId = "12345",
            },
            ct);

        _ = created.PrimaryPlatformId.Should().Be("twitch");
        _ = created.Name.Should().Be("Main Channel");
        _ = created.CreatedAtUtc.Should().Be(timeProvider.GetUtcNow());

        IReadOnlyList<WorkspacePlatform> platforms = await store.GetPlatformsAsync(created.Id, ct);
        _ = platforms.Should().ContainSingle();
        _ = platforms[0].PlatformId.Should().Be("twitch");

        IReadOnlyList<PermissionGroup> groups = await permissionStore.GetGroupsAsync(created.Id, ct);
        _ = groups.Select(static g => g.Name).Should().Contain(["Broadcaster", "Moderator", "VIP", "Subscriber", "Regular", "Follower", "Everyone"]);
    }

    [Fact]
    [Trait("Member", "CreateWorkspaceAsync")]
    public async Task CreateWorkspaceAsync_GeneratesUniqueNormalizedSlugsAndPersistsRequireExternalOidcLogin()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (Guid userId, _) = await factory.SeedWorkspaceAsync(ct);

        SecretProtectionService protection = new(new EphemeralDataProtectionProvider(), NullLogger<SecretProtectionService>.Instance);
        FakeTimeProvider timeProvider = new();
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        PermissionStore permissionStore = new(factory, timeProvider, eventBus);
        WorkspaceStore store = new(factory, protection, permissionStore, timeProvider);

        Workspace first = await store.CreateWorkspaceAsync(
            new Workspace
            {
                OwnerUserId = userId,
                Name = "My Awesome Stream!",
                PrimaryPlatformId = "twitch",
                RequireExternalOidcLogin = true,
            },
            cancellationToken: ct);
        Workspace second = await store.CreateWorkspaceAsync(
            new Workspace
            {
                OwnerUserId = userId,
                Name = "My Awesome Stream!",
                PrimaryPlatformId = "twitch",
            },
            cancellationToken: ct);
        Workspace explicitSlug = await store.CreateWorkspaceAsync(
            new Workspace
            {
                OwnerUserId = userId,
                Name = "Custom",
                Slug = "  Custom-Slug  ",
                PrimaryPlatformId = "twitch",
            },
            cancellationToken: ct);

        _ = first.Slug.Should().Be("my-awesome-stream");
        _ = first.RequireExternalOidcLogin.Should().BeTrue();
        _ = second.Slug.Should().Be("my-awesome-stream-2");
        _ = second.RequireExternalOidcLogin.Should().BeFalse();
        _ = explicitSlug.Slug.Should().Be("custom-slug");

        second.RequireExternalOidcLogin = true;
        Workspace updatedSecond = await store.UpdateWorkspaceAsync(second, ct);
        _ = updatedSecond.RequireExternalOidcLogin.Should().BeTrue();
    }

    [Fact]
    [Trait("Member", "CreateWorkspaceAsync")]
    public async Task CreateWorkspaceAsync_DefaultsAndPersistsNormalizedBotCultureAcrossCreateAndUpdate()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (Guid userId, _) = await factory.SeedWorkspaceAsync(ct);

        SecretProtectionService protection = new(new EphemeralDataProtectionProvider(), NullLogger<SecretProtectionService>.Instance);
        FakeTimeProvider timeProvider = new();
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        PermissionStore permissionStore = new(factory, timeProvider, eventBus);
        WorkspaceStore store = new(factory, protection, permissionStore, timeProvider);

        Workspace defaulted = await store.CreateWorkspaceAsync(
            new Workspace
            {
                OwnerUserId = userId,
                Name = "Default Culture Workspace",
                PrimaryPlatformId = "twitch",
                BotCulture = "   ",
            },
            cancellationToken: ct);
        _ = defaulted.BotCulture.Should().Be("en-US");

        Workspace custom = await store.CreateWorkspaceAsync(
            new Workspace
            {
                OwnerUserId = userId,
                Name = "Custom Culture Workspace",
                PrimaryPlatformId = "twitch",
                BotCulture = "  es-ES  ",
            },
            cancellationToken: ct);
        _ = custom.BotCulture.Should().Be("es-ES");

        Workspace? reloadedCustom = await store.GetByIdAsync(custom.Id, ct);
        _ = reloadedCustom.Should().NotBeNull();
        _ = reloadedCustom!.BotCulture.Should().Be("es-ES");

        defaulted.BotCulture = "  es-ES ";
        Workspace updated = await store.UpdateWorkspaceAsync(defaulted, ct);
        _ = updated.BotCulture.Should().Be("es-ES");

        Workspace? reloadedUpdated = await store.GetByIdAsync(defaulted.Id, ct);
        _ = reloadedUpdated.Should().NotBeNull();
        _ = reloadedUpdated!.BotCulture.Should().Be("es-ES");

        updated.BotCulture = string.Empty;
        Workspace reset = await store.UpdateWorkspaceAsync(updated, ct);
        _ = reset.BotCulture.Should().Be("en-US");
    }

    [Fact]
    [Trait("Member", "CreateWorkspaceAsync")]
    public async Task CreateAndUpdateWorkspaceAsync_DefaultsPersistsAndValidatesTimeZoneId()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (Guid userId, _) = await factory.SeedWorkspaceAsync(ct);

        SecretProtectionService protection = new(new EphemeralDataProtectionProvider(), NullLogger<SecretProtectionService>.Instance);
        FakeTimeProvider timeProvider = new();
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        PermissionStore permissionStore = new(factory, timeProvider, eventBus);
        WorkspaceStore store = new(factory, protection, permissionStore, timeProvider);

        Workspace defaulted = await store.CreateWorkspaceAsync(
            new Workspace
            {
                OwnerUserId = userId,
                Name = "Default TZ Workspace",
                PrimaryPlatformId = "twitch",
                TimeZoneId = "   ",
            },
            cancellationToken: ct);
        _ = defaulted.TimeZoneId.Should().Be("UTC");

        Workspace ianaWorkspace = await store.CreateWorkspaceAsync(
            new Workspace
            {
                OwnerUserId = userId,
                Name = "IANA TZ Workspace",
                PrimaryPlatformId = "twitch",
                TimeZoneId = "  America/New_York  ",
            },
            cancellationToken: ct);
        _ = ianaWorkspace.TimeZoneId.Should().Be("America/New_York");

        Workspace? reloadedIana = await store.GetByIdAsync(ianaWorkspace.Id, ct);
        _ = reloadedIana.Should().NotBeNull();
        _ = reloadedIana!.TimeZoneId.Should().Be("America/New_York");

        defaulted.TimeZoneId = "Eastern Standard Time";
        Workspace windowsUpdated = await store.UpdateWorkspaceAsync(defaulted, ct);
        _ = windowsUpdated.TimeZoneId.Should().Be("Eastern Standard Time");

        Workspace? reloadedWindows = await store.GetByIdAsync(defaulted.Id, ct);
        _ = reloadedWindows.Should().NotBeNull();
        _ = reloadedWindows!.TimeZoneId.Should().Be("Eastern Standard Time");

        windowsUpdated.TimeZoneId = string.Empty;
        Workspace reset = await store.UpdateWorkspaceAsync(windowsUpdated, ct);
        _ = reset.TimeZoneId.Should().Be("UTC");

        Func<Task> createInvalid = async () => _ = await store.CreateWorkspaceAsync(
            new Workspace
            {
                OwnerUserId = userId,
                Name = "Invalid TZ Workspace",
                PrimaryPlatformId = "twitch",
                TimeZoneId = "Invalid/TimeZone",
            },
            cancellationToken: ct).ConfigureAwait(true);
        _ = await createInvalid.Should().ThrowAsync<ArgumentException>();

        reset.TimeZoneId = "Invalid/TimeZone";
        Func<Task> updateInvalid = async () => _ = await store.UpdateWorkspaceAsync(reset, ct).ConfigureAwait(true);
        _ = await updateInvalid.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    [Trait("Member", "CreateWorkspaceAsync")]
    public async Task CreateAndUpdateWorkspaceAsync_DefaultsAndPersistsPublicPortalToggles()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (Guid userId, _) = await factory.SeedWorkspaceAsync(ct);

        SecretProtectionService protection = new(new EphemeralDataProtectionProvider(), NullLogger<SecretProtectionService>.Instance);
        FakeTimeProvider timeProvider = new();
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        PermissionStore permissionStore = new(factory, timeProvider, eventBus);
        WorkspaceStore store = new(factory, protection, permissionStore, timeProvider);

        Workspace createdDefaults = await store.CreateWorkspaceAsync(
            new Workspace
            {
                OwnerUserId = userId,
                Name = "Portal Defaults",
                PrimaryPlatformId = "twitch",
            },
            cancellationToken: ct);
        _ = createdDefaults.AllowAnonymousPublicPages.Should().BeTrue();
        _ = createdDefaults.AllowViewerLogin.Should().BeTrue();

        Workspace createdDisabled = await store.CreateWorkspaceAsync(
            new Workspace
            {
                OwnerUserId = userId,
                Name = "Portal Private",
                PrimaryPlatformId = "twitch",
                AllowAnonymousPublicPages = false,
                AllowViewerLogin = false,
            },
            cancellationToken: ct);
        _ = createdDisabled.AllowAnonymousPublicPages.Should().BeFalse();
        _ = createdDisabled.AllowViewerLogin.Should().BeFalse();

        Workspace? reloadedDisabled = await store.GetByIdAsync(createdDisabled.Id, ct);
        _ = reloadedDisabled.Should().NotBeNull();
        _ = reloadedDisabled!.AllowAnonymousPublicPages.Should().BeFalse();
        _ = reloadedDisabled.AllowViewerLogin.Should().BeFalse();

        createdDefaults.AllowAnonymousPublicPages = false;
        createdDefaults.AllowViewerLogin = false;
        Workspace updated = await store.UpdateWorkspaceAsync(createdDefaults, ct);
        _ = updated.AllowAnonymousPublicPages.Should().BeFalse();
        _ = updated.AllowViewerLogin.Should().BeFalse();

        Workspace? reloadedUpdated = await store.GetByIdAsync(createdDefaults.Id, ct);
        _ = reloadedUpdated.Should().NotBeNull();
        _ = reloadedUpdated!.AllowAnonymousPublicPages.Should().BeFalse();
        _ = reloadedUpdated.AllowViewerLogin.Should().BeFalse();
    }

    #endregion

    #region GetBySlugAsync

    [Fact]
    [Trait("Member", "GetBySlugAsync")]
    public async Task GetBySlugAsync_MatchesCaseInsensitivelyAndReturnsNullForMissingOrBlankSlug()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (Guid userId, _) = await factory.SeedWorkspaceAsync(ct);

        SecretProtectionService protection = new(new EphemeralDataProtectionProvider(), NullLogger<SecretProtectionService>.Instance);
        FakeTimeProvider timeProvider = new();
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        PermissionStore permissionStore = new(factory, timeProvider, eventBus);
        WorkspaceStore store = new(factory, protection, permissionStore, timeProvider);

        Workspace created = await store.CreateWorkspaceAsync(
            new Workspace
            {
                OwnerUserId = userId,
                Name = "Portal Lookup",
                Slug = "My-Portal-Slug",
                PrimaryPlatformId = "twitch",
                AllowAnonymousPublicPages = false,
                AllowViewerLogin = true,
            },
            cancellationToken: ct);

        Workspace? exact = await store.GetBySlugAsync("my-portal-slug", ct);
        _ = exact.Should().NotBeNull();
        _ = exact!.Id.Should().Be(created.Id);
        _ = exact.AllowAnonymousPublicPages.Should().BeFalse();
        _ = exact.AllowViewerLogin.Should().BeTrue();

        Workspace? caseInsensitive = await store.GetBySlugAsync("  MY-Portal-SLUG  ", ct);
        _ = caseInsensitive.Should().NotBeNull();
        _ = caseInsensitive!.Id.Should().Be(created.Id);

        Workspace? missing = await store.GetBySlugAsync("does-not-exist", ct);
        _ = missing.Should().BeNull();

        Workspace? blank = await store.GetBySlugAsync("   ", ct);
        _ = blank.Should().BeNull();
    }

    #endregion

    #region CustomOAuthApp

    [Fact]
    [Trait("Member", "SetCustomOAuthAppAsync")]
    public async Task SetAndGetCustomOAuthAppAsync_EncryptsSecretAndHandlesKeyRingMismatchSafely()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);

        FakeTimeProvider timeProvider = new();
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        PermissionStore permissionStore = new(factory, timeProvider, eventBus);
        SecretProtectionService protectionA = new(new EphemeralDataProtectionProvider(), NullLogger<SecretProtectionService>.Instance);
        WorkspaceStore storeA = new(factory, protectionA, permissionStore, timeProvider);

        _ = await storeA.UpsertPlatformAsync(
            new WorkspacePlatform
            {
                WorkspaceId = workspaceId,
                PlatformId = "TWITCH",
                Role = PlatformRole.Primary,
                PlatformChannelId = "999",
            },
            cancellationToken: ct);

        WorkspacePlatform updated = await storeA.SetCustomOAuthAppAsync(workspaceId, "TWITCH", "custom-cid", "custom-secret", cancellationToken: ct);
        _ = updated.PlatformId.Should().Be("twitch");
        _ = updated.CustomClientId.Should().Be("custom-cid");
        _ = updated.EncryptedCustomClientSecret.Should().NotBeNullOrWhiteSpace().And.NotContain("custom-secret");

        PlatformOAuthAppCredentials? decrypted = await storeA.GetCustomOAuthAppAsync(workspaceId, "twitch", ct);
        _ = decrypted.Should().NotBeNull();
        _ = decrypted!.ClientId.Should().Be("custom-cid");
        _ = decrypted.ClientSecret.Should().Be("custom-secret");

        SecretProtectionService protectionB = new(new EphemeralDataProtectionProvider(), NullLogger<SecretProtectionService>.Instance);
        WorkspaceStore storeB = new(factory, protectionB, permissionStore, timeProvider);

        PlatformOAuthAppCredentials? mismatch = await storeB.GetCustomOAuthAppAsync(workspaceId, "twitch", ct);
        _ = mismatch.Should().BeNull();
    }

    [Fact]
    [Trait("Member", "SetCustomOAuthAppAsync")]
    public async Task SetAndGetCustomOAuthAppAsync_PreservesCustomRedirectUriAndAllowsSharedClientIdAcrossWorkspaces()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (Guid userId, Guid workspace1Id) = await factory.SeedWorkspaceAsync(ct);

        FakeTimeProvider timeProvider = new();
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        PermissionStore permissionStore = new(factory, timeProvider, eventBus);
        SecretProtectionService protection = new(new EphemeralDataProtectionProvider(), NullLogger<SecretProtectionService>.Instance);
        WorkspaceStore store = new(factory, protection, permissionStore, timeProvider);

        Uri customRedirect = new("https://panel.example.com/auth/twitch/callback");
        _ = await store.UpsertPlatformAsync(
            new WorkspacePlatform
            {
                WorkspaceId = workspace1Id,
                PlatformId = "twitch",
                Role = PlatformRole.Primary,
                PlatformChannelId = "100",
            },
            cancellationToken: ct);
        _ = await store.SetCustomOAuthAppAsync(workspace1Id, "twitch", "shared-cid", "secret-1", customRedirect, cancellationToken: ct);

        Workspace workspace2 = await store.CreateWorkspaceAsync(
            new Workspace
            {
                OwnerUserId = userId,
                Name = "Second Channel",
                PrimaryPlatformId = "twitch",
            },
            new WorkspacePlatform
            {
                PlatformId = "twitch",
                Role = PlatformRole.Primary,
                PlatformChannelId = "200",
                CustomRedirectUri = customRedirect.ToString(),
            },
            ct);
        _ = await store.SetCustomOAuthAppAsync(workspace2.Id, "twitch", "shared-cid", "secret-2", customRedirect, cancellationToken: ct);

        PlatformOAuthAppCredentials? creds1 = await store.GetCustomOAuthAppAsync(workspace1Id, "twitch", ct);
        PlatformOAuthAppCredentials? creds2 = await store.GetCustomOAuthAppAsync(workspace2.Id, "twitch", ct);
        _ = creds1.Should().NotBeNull();
        _ = creds1!.RedirectUri.Should().Be(customRedirect);
        _ = creds2.Should().NotBeNull();
        _ = creds2!.ClientId.Should().Be("shared-cid");
        _ = creds2.RedirectUri.Should().Be(customRedirect);

        // UpsertPlatformAsync preserves CustomRedirectUri.
        WorkspacePlatform? platform1 = await store.GetPlatformAsync(workspace1Id, "twitch", ct);
        _ = platform1.Should().NotBeNull();
        platform1!.Role = PlatformRole.SimulcastPeer;
        WorkspacePlatform updated = await store.UpsertPlatformAsync(platform1, cancellationToken: ct);
        _ = updated.CustomRedirectUri.Should().Be(customRedirect.ToString());
    }

    [Fact]
    [Trait("Member", "SetCustomOAuthAppAsync")]
    public async Task SetAndGetCustomOAuthAppAsync_SupportsPublicClientsPreserveAndClearSecretAndRejectsUndecryptableSecret()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);

        FakeTimeProvider timeProvider = new();
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        PermissionStore permissionStore = new(factory, timeProvider, eventBus);
        SecretProtectionService protectionA = new(new EphemeralDataProtectionProvider(), NullLogger<SecretProtectionService>.Instance);
        WorkspaceStore storeA = new(factory, protectionA, permissionStore, timeProvider);

        Uri publicRedirect = new("https://panel.example.com/auth/twitch/callback");
        _ = await storeA.UpsertPlatformAsync(
            new WorkspacePlatform
            {
                WorkspaceId = workspaceId,
                PlatformId = "twitch",
                Role = PlatformRole.Primary,
                PlatformChannelId = "999",
            },
            cancellationToken: ct);

        // 1. Save a public client (no clientSecret).
        WorkspacePlatform savedPublic = await storeA.SetCustomOAuthAppAsync(
            workspaceId,
            "twitch",
            "public-cid",
            clientSecret: null,
            redirectUri: publicRedirect,
            cancellationToken: ct);
        _ = savedPublic.CustomClientId.Should().Be("public-cid");
        _ = savedPublic.EncryptedCustomClientSecret.Should().BeNull();

        PlatformOAuthAppCredentials? retrievedPublic = await storeA.GetCustomOAuthAppAsync(workspaceId, "twitch", ct);
        _ = retrievedPublic.Should().NotBeNull();
        _ = retrievedPublic!.ClientId.Should().Be("public-cid");
        _ = retrievedPublic.ClientSecret.Should().BeNull();
        _ = retrievedPublic.RedirectUri.Should().Be(publicRedirect);

        // 2. Upgrade to confidential client.
        _ = await storeA.SetCustomOAuthAppAsync(
            workspaceId,
            "twitch",
            "conf-cid",
            "conf-secret",
            redirectUri: publicRedirect,
            cancellationToken: ct);

        // 3. Updating clientId with null clientSecret and clearClientSecret: false preserves existing secret.
        _ = await storeA.SetCustomOAuthAppAsync(
            workspaceId,
            "twitch",
            "conf-cid-2",
            clientSecret: "   ",
            redirectUri: publicRedirect,
            cancellationToken: ct);

        PlatformOAuthAppCredentials? preserved = await storeA.GetCustomOAuthAppAsync(workspaceId, "twitch", ct);
        _ = preserved.Should().NotBeNull();
        _ = preserved!.ClientId.Should().Be("conf-cid-2");
        _ = preserved.ClientSecret.Should().Be("conf-secret");

        // 4. Corrupt/undecryptable encrypted secret returns null (never silently downgrades to public).
        SecretProtectionService protectionB = new(new EphemeralDataProtectionProvider(), NullLogger<SecretProtectionService>.Instance);
        WorkspaceStore storeB = new(factory, protectionB, permissionStore, timeProvider);
        PlatformOAuthAppCredentials? corrupt = await storeB.GetCustomOAuthAppAsync(workspaceId, "twitch", ct);
        _ = corrupt.Should().BeNull();

        // 5. Passing clearClientSecret: true clears the stored secret and transitions to public client.
        WorkspacePlatform cleared = await storeA.SetCustomOAuthAppAsync(
            workspaceId,
            "twitch",
            "conf-cid-2",
            clientSecret: null,
            redirectUri: publicRedirect,
            clearClientSecret: true,
            cancellationToken: ct);
        _ = cleared.EncryptedCustomClientSecret.Should().BeNull();

        PlatformOAuthAppCredentials? downgradedToPublic = await storeA.GetCustomOAuthAppAsync(workspaceId, "twitch", ct);
        _ = downgradedToPublic.Should().NotBeNull();
        _ = downgradedToPublic!.ClientId.Should().Be("conf-cid-2");
        _ = downgradedToPublic.ClientSecret.Should().BeNull();
    }

    #endregion
}
