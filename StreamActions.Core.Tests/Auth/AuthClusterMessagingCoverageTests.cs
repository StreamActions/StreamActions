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
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Auth;
using StreamActions.Core.Caching;
using StreamActions.Core.Cluster;
using StreamActions.Core.Configuration;
using StreamActions.Core.Counters;
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Platforms;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Messaging;
using StreamActions.Core.Moderation;
using StreamActions.Core.Permissions;
using StreamActions.Core.Plugins;
using StreamActions.Core.Security;
using StreamActions.Core.Workspaces;
using System.Diagnostics.CodeAnalysis;
using Xunit;

namespace StreamActions.Core.Tests.Auth;

/// <summary>
/// Additional coverage tests for <c>Auth</c>, <c>Cluster</c>, <c>Messaging</c>, <c>Engagement</c>,
/// <c>Permissions</c>, <c>Workspaces</c>, <c>Security</c>, <c>Counters</c>, and <c>Caching</c>.
/// </summary>
public sealed class AuthClusterMessagingCoverageTests
{
    #region AuthModelsAndPrintMembers

    /// <summary>
    /// Verifies constructors and redacted <c>ToString()</c> formatting across Auth and MFA model records.
    /// </summary>
    [Fact]
    [Trait("Member", "PrintMembers")]
    public void AuthModelsWhenFormattedWithToStringRedactSecretsAndPopulateFields()
    {
        DateTimeOffset now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

        TotpSecretPayload totpFilled = new("JBSWY3DPEHPK3PXP", "user@example.com", now);
        TotpSecretPayload totpEmpty = new(string.Empty);
        _ = totpFilled.ToString().Should().Contain("[REDACTED]").And.NotContain("JBSWY3DPEHPK3PXP");
        _ = totpEmpty.ToString().Should().Contain("[EMPTY]");

        PasskeyCredentialPayload passkey = new([1, 2, 3], [4, 5], now, 7, ["internal"], true, true, false, [6], [7], "MyKey");
        _ = passkey.ToString().Should().Contain("[REDACTED]").And.Contain("3 bytes").And.Contain("MyKey");

        MfaCredentialSummary summary = new(Guid.NewGuid(), MfaMethod.Totp, "Auth App", now, 8);
        _ = summary.RemainingRecoveryCodesCount.Should().Be(8);

        TotpEnrollmentResult enrollment = new("SECRET", new Uri("otpauth://totp/test"), ["CODE-1", "CODE-2"]);
        _ = enrollment.ToString().Should().Contain("[REDACTED]").And.Contain("2 codes").And.NotContain("SECRET");

        ExternalOidcAuthorizationRequest oidcFilled = new(new Uri("https://idp.example.com/auth"), "st", "nn", "verifier-val", new Uri("https://app.example.com/cb"));
        ExternalOidcAuthorizationRequest oidcEmpty = new(new Uri("https://idp.example.com/auth"), "st", "nn", string.Empty, new Uri("https://app.example.com/cb"));
        _ = oidcFilled.ToString().Should().Contain("[REDACTED]").And.NotContain("verifier-val");
        _ = oidcEmpty.ToString().Should().Contain("[EMPTY]");

        ExternalOidcAuthenticationResult authResult = new("sub-1", "alice", "Alice", "a@example.com", ["admins"]);
        _ = authResult.Subject.Should().Be("sub-1");

        BootstrapTokenRequestResult bootstrap = new(true, "tok-123", null);
        _ = bootstrap.Succeeded.Should().BeTrue();

        ResolvedOAuthClientConfig oauthFilled = new("twitch", "cid", "secret-val", new Uri("https://app/cb"), true, Guid.NewGuid());
        ResolvedOAuthClientConfig oauthEmpty = new("twitch", "cid", null);
        _ = oauthFilled.ToString().Should().Contain("[REDACTED]").And.NotContain("secret-val");
        _ = oauthEmpty.ToString().Should().Contain("[EMPTY]");

        EffectiveMfaPolicy passkeysOnly = new(MfaMethodAvailability.Allowed, MfaMethodAvailability.Disabled, PanelLoginMfaRequirement.RequiredForAll, StepUpSudoPolicy.Required);
        _ = passkeysOnly.IsPasskeysOnly.Should().BeTrue();
        _ = passkeysOnly.IsStepUpRequired.Should().BeTrue();
        _ = passkeysOnly.IsMfaDisabled.Should().BeFalse();
    }

    #endregion

    #region TokenLifecycleService

    /// <summary>
    /// Verifies terminal statuses, missing refresh tokens, missing OAuth provider/config, refresh failure expiry marking,
    /// maintenance pass validation/refresh/error isolation, and idempotent disposal in <see cref="TokenLifecycleService"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "EnsureValidTokenAsync")]
    public async Task TokenLifecycleServiceWhenHandlingTerminalStatesAndMaintenancePassTransitionsCorrectly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider time = new(now);
        Guid wsId = Guid.CreateVersion7();

        InMemoryCredentialStore store = new(time);
        FakeOAuthProvider provider = new("twitch");
        FakeOAuthConfigResolver resolver = new(new ResolvedOAuthClientConfig("twitch", "cid", "csec"));

        ServiceCollection services = new();
        _ = services.AddScoped<IOAuthClientConfigResolver>(_ => resolver);
        using ServiceProvider sp = services.BuildServiceProvider();

        using TokenLifecycleService lifecycle = new(
            store,
            [provider],
            sp.GetRequiredService<IServiceScopeFactory>(),
            time,
            NullLogger<TokenLifecycleService>.Instance);

        // Missing record.
        _ = (await lifecycle.EnsureValidTokenAsync(wsId, "twitch", TokenRole.Broadcaster, cancellationToken: ct)).Status.Should().Be(TokenLifecycleStatus.NotFound);

        // Revoked and KeyRingMismatch terminal statuses.
        _ = await store.SaveTokenAsync(wsId, "twitch", TokenRole.Broadcaster, new PlatformTokenPayload("a", "r", now.AddHours(2), [], "bearer", "u", "u", "cid"), CredentialStatus.Revoked, ct);
        _ = (await lifecycle.EnsureValidTokenAsync(wsId, "twitch", TokenRole.Broadcaster, cancellationToken: ct)).Status.Should().Be(TokenLifecycleStatus.Revoked);

        _ = await store.UpdateStatusAsync(wsId, "twitch", TokenRole.Broadcaster, CredentialStatus.KeyRingMismatchRequiresReauth, ct);
        _ = (await lifecycle.EnsureValidTokenAsync(wsId, "twitch", TokenRole.Broadcaster, cancellationToken: ct)).Status.Should().Be(TokenLifecycleStatus.KeyRingMismatchRequiresReauth);

        // No provider registered.
        _ = await store.SaveTokenAsync(wsId, "kick", TokenRole.Broadcaster, new PlatformTokenPayload("a", "r", now.AddMinutes(-1), [], "bearer", "u", "u", "cid"), CredentialStatus.Active, ct);
        _ = (await lifecycle.EnsureValidTokenAsync(wsId, "kick", TokenRole.Broadcaster, forceRefresh: true, cancellationToken: ct)).Status.Should().Be(TokenLifecycleStatus.OAuthClientNotConfigured);

        // Missing refresh token on expired credential marks it Expired.
        _ = await store.SaveTokenAsync(wsId, "twitch", TokenRole.Broadcaster, new PlatformTokenPayload("a", null, now.AddMinutes(-1), [], "bearer", "u", "u", "cid"), CredentialStatus.Active, ct);
        TokenLifecycleResult missingRefresh = await lifecycle.EnsureValidTokenAsync(wsId, "twitch", TokenRole.Broadcaster, forceRefresh: true, cancellationToken: ct);
        _ = missingRefresh.Status.Should().Be(TokenLifecycleStatus.MissingRefreshToken);
        _ = missingRefresh.CredentialStatus.Should().Be(CredentialStatus.Expired);

        // Missing OAuth client config.
        resolver.Config = null;
        _ = await store.SaveTokenAsync(wsId, "twitch", TokenRole.BotChat, new PlatformTokenPayload("a", "r", now.AddMinutes(-1), [], "bearer", "u", "u", "cid"), CredentialStatus.Active, ct);
        _ = (await lifecycle.EnsureValidTokenAsync(wsId, "twitch", TokenRole.BotChat, forceRefresh: true, cancellationToken: ct)).Status.Should().Be(TokenLifecycleStatus.OAuthClientNotConfigured);

        // Refresh throws on expired token -> marks Expired.
        resolver.Config = new ResolvedOAuthClientConfig("twitch", "cid", "csec");
        provider.ThrowOnRefresh = true;
        TokenLifecycleResult failedRefresh = await lifecycle.EnsureValidTokenAsync(wsId, "twitch", TokenRole.BotChat, forceRefresh: true, cancellationToken: ct);
        _ = failedRefresh.Status.Should().Be(TokenLifecycleStatus.RefreshFailed);
        _ = failedRefresh.CredentialStatus.Should().Be(CredentialStatus.Expired);
        provider.ThrowOnRefresh = false;

        // Maintenance pass: expiring soon refreshes, stale valid updates metadata, validation throw continues, invalid triggers refresh.
        Guid wsValid = Guid.CreateVersion7();
        Guid wsThrow = Guid.CreateVersion7();
        Guid wsInvalid = Guid.CreateVersion7();
        Guid wsSoon = Guid.CreateVersion7();

        _ = await store.SaveTokenAsync(wsSoon, "twitch", TokenRole.Broadcaster, new PlatformTokenPayload("a1", "r1", now.AddMinutes(1), [], "bearer", "u1", "u1", "cid"), CredentialStatus.Active, ct);
        _ = await store.SaveTokenAsync(wsValid, "twitch", TokenRole.Broadcaster, new PlatformTokenPayload("valid-tok", "r2", now.AddHours(4), ["s"], "bearer", "u2", "u2", "cid"), CredentialStatus.Active, ct);
        _ = await store.SaveTokenAsync(wsThrow, "twitch", TokenRole.Broadcaster, new PlatformTokenPayload("throw-tok", "r3", now.AddHours(4), ["s"], "bearer", "u3", "u3", "cid"), CredentialStatus.Active, ct);
        _ = await store.SaveTokenAsync(wsInvalid, "twitch", TokenRole.Broadcaster, new PlatformTokenPayload("invalid-tok", "r4", now.AddHours(4), ["s"], "bearer", "u4", "u4", "cid"), CredentialStatus.Active, ct);

        time.Advance(TimeSpan.FromHours(2));
        await lifecycle.RunMaintenancePassAsync(ct);

        _ = (await store.TryGetTokenAsync(wsValid, "twitch", TokenRole.Broadcaster, ct)).Payload!.PlatformUsername.Should().Be("validated-user");
        _ = (await store.TryGetTokenAsync(wsInvalid, "twitch", TokenRole.Broadcaster, ct)).Payload!.AccessToken.Should().Be("refreshed-access");

        // Double dispose is safe.
        lifecycle.Dispose();
        lifecycle.Dispose();
    }

    #endregion

    #region ClusterCoverage

    /// <summary>
    /// Verifies <see cref="NodeLifecycleState"/>, <see cref="InMemoryClusterLeaseStore"/>, and <see cref="RendezvousPartitionAssigner"/> edge cases.
    /// </summary>
    [Fact]
    [Trait("Member", "InMemoryClusterLeaseStore")]
    public async Task ClusterComponentsWhenExercisingDrainRemovalFiltersAndEmptyPeersBehaveCorrectly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider time = new(now);

        NodeLifecycleState state = new(time);
        _ = state.IsDraining.Should().BeFalse();
        _ = state.DrainStartedAtUtc.Should().BeNull();
        state.MarkDraining();
        time.Advance(TimeSpan.FromSeconds(30));
        state.MarkDraining();
        _ = state.IsDraining.Should().BeTrue();
        _ = state.DrainStartedAtUtc.Should().Be(now);

        InMemoryClusterLeaseStore store = new();
        await store.UpsertNodeHeartbeatAsync(new ClusterNodeEntity { InstanceId = "n1", Mode = NodeMode.Source, HostsClusterHub = true, LastHeartbeatUtc = now }, ct);
        await store.UpsertNodeHeartbeatAsync(new ClusterNodeEntity { InstanceId = "n2", Mode = NodeMode.Sink, HostsClusterHub = false, LastHeartbeatUtc = now.AddMinutes(-10) }, ct);

        IReadOnlyList<ClusterNodeEntity> filtered = await store.GetActiveNodesAsync(now.AddMinutes(-1), modeFilter: NodeMode.Source, hostsClusterHubFilter: true, ct);
        _ = filtered.Should().ContainSingle(static n => n.InstanceId == "n1");

        await store.RemoveNodeAsync("n2", ct);
        await store.EnsurePartitionRowsAsync("events", 1, now, ct);
        _ = (await store.TryAcquireLeaseAsync("events", 0, "n1", 0L, now, now.AddSeconds(30), ct)).Should().NotBeNull();
        _ = (await store.TryRenewLeaseAsync("events", 0, "wrong", now, now.AddSeconds(30), ct)).Should().BeFalse();
        _ = (await store.MarkLeaseHandingOffAsync("events", 0, "wrong", now, ct)).Should().BeFalse();
        await store.ReleaseLeaseAsync("events", 0, "wrong", now, ct);

        IReadOnlyDictionary<int, string> emptyAssign = RendezvousPartitionAssigner.AssignBuckets(4, []);
        _ = emptyAssign.Should().BeEmpty();
    }

    #endregion

    #region MessagingEngagementPermissions

    /// <summary>
    /// Verifies <see cref="ChatMessagePipeline"/> source-mode forwarding, <see cref="EngagementEligibilityRules"/>,
    /// <see cref="EngagementSlugHelper"/>, <see cref="EngagementLifecycleHelper"/>, <see cref="IPermissionStore"/> default methods,
    /// <see cref="PlatformRoleRosterSync"/>, <see cref="PermissionRegistry"/>, and <see cref="PermissionService"/> audit breakdowns.
    /// </summary>
    [Fact]
    [Trait("Member", "PermissionService")]
    public async Task MessagingEngagementAndPermissionsWhenExercisingEdgeCasesReturnExpectedResults()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid wsId = Guid.CreateVersion7();
        DateTimeOffset now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider time = new(now);

        // ChatMessagePipeline Source-mode forwarding.
        using InMemoryEventBus bus = new(NullLogger<InMemoryEventBus>.Instance);
        TaskCompletionSource<ClusterInboundChatMessageEvent> received = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable sub = bus.Subscribe<ClusterInboundChatMessageEvent>((evt, cancellationToken) =>
        {
            _ = received.TrySetResult(evt);
            return ValueTask.CompletedTask;
        });

        ChatMessagePipeline sourcePipeline = new(
            new StubModerationService(),
            commandDispatcher: null,
            nodeTopology: new DefaultNodeTopology(new NodeBootstrapOptions { InstanceId = "source-1", Mode = NodeMode.Source }),
            eventBus: bus);

        StubChatMessage chatMsg = new(wsId, "twitch", "u1", "ModUser", PlatformUserDesignations.Moderator | PlatformUserDesignations.Vip, "hello", now);
        await sourcePipeline.ProcessInboundMessageAsync(chatMsg, cancellationToken: ct);
        ClusterInboundChatMessageEvent forwarded = await received.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        _ = forwarded.SenderRoles.Should().Contain(["Moderator", "Vip"]);

        // Engagement helpers.
        _ = EngagementEligibilityRules.FromJsonOrDefault("{invalid").Should().BeEquivalentTo(new EngagementEligibilityRules());
        _ = EngagementSlugHelper.BuildCloneTitle("   ", "Queue").Should().Be("Queue (Copy)");
        _ = EngagementSlugHelper.NormalizeSlug("   ", "item").Should().Be("item");
        _ = EngagementSlugHelper.BuildUniqueSlug("my-slug", ["my-slug", "my-slug-2"], "item").Should().Be("my-slug-3");

        // IPermissionStore default methods + PlatformRoleRosterSync.
        MinimalPermissionStore permStore = new();
        IPermissionStore permStoreIface = permStore;
        _ = (await permStoreIface.GetPlatformRoleRosterByPlatformAsync(wsId, "twitch", ct)).Should().BeEmpty();
        await permStoreIface.DeleteWorkspacePermissionKeyAsync(wsId, "some.key", ct);

        PlatformRoleRosterSync emptySync = new();
        await emptySync.UpsertRosterEntryAsync(wsId, "twitch", "u1", "User", PlatformUserDesignations.Vip, ct);
        _ = (await emptySync.GetRosterAsync(Guid.Empty, "twitch", ct)).Should().BeEmpty();
        _ = (await emptySync.GetRosterAsync(wsId, "twitch", ct)).Should().BeEmpty();

        PlatformRoleRosterSync sync = new(permStore, time);
        Func<Task> badWsRoster = async () => await sync.UpsertRosterEntryAsync(Guid.Empty, "twitch", "u1", "User", PlatformUserDesignations.Vip, ct).ConfigureAwait(false);
        _ = await badWsRoster.Should().ThrowAsync<ArgumentException>();
        await sync.UpsertRosterEntryAsync(wsId, "twitch", "u1", "User", PlatformUserDesignations.Vip, ct);
        _ = (await sync.GetRosterAsync(wsId, "twitch", ct)).Should().BeEmpty();

        // PermissionRegistry edge cases.
        PermissionRegistry reg = new();
        _ = reg.Unregister("missing").Should().BeFalse();
        _ = reg.GetByKey("   ").Should().BeNull();
        _ = reg.GetByCategory("   ").Should().BeEmpty();
        reg.Register(new PermissionDescriptor("custom.perm", "Custom", "Custom Perm", "Desc"));

        // PermissionService explain & invalidate.
        ServiceCollection cacheSvcs = new();
        _ = cacheSvcs.AddHybridCache();
        using ServiceProvider cacheProvider = cacheSvcs.BuildServiceProvider();
        PermissionService permService = new(permStore, reg, cacheProvider.GetRequiredService<HybridCache>(), eventBus: bus);

        PermissionGroup wsGroup = new() { Id = Guid.CreateVersion7(), WorkspaceId = wsId, Name = "Custom Group", MappedPlatformDesignation = "None" };
        permStore.WorkspaceGroups.Add(wsGroup);
        permStore.Grants.Add(new PermissionGrant { Id = Guid.CreateVersion7(), GroupId = wsGroup.Id, PermissionKey = "custom.perm", State = PermissionState.Allow });
        permStore.Overrides.Add(new UserPermissionOverride { Id = Guid.CreateVersion7(), WorkspaceId = wsId, PlatformId = "twitch", PlatformUserId = "u1", PermissionKey = "custom.perm", State = PermissionState.Deny });

        PlatformUserIdentity rootActor = new("twitch", "r1", "Root", PlatformUserDesignations.None, IsRoot: true);
        PlatformUserIdentity viewerActor = new("twitch", "u1", "Viewer", PlatformUserDesignations.None);

        _ = (await permService.ExplainUserPermissionAsync(wsId, rootActor, "custom.perm", viewerIsRootOrGlobalAdmin: true, ct)).IsAllowed.Should().BeTrue();
        PermissionAuditBreakdown deniedAudit = await permService.ExplainUserPermissionAsync(wsId, viewerActor, "custom.perm", viewerIsRootOrGlobalAdmin: false, ct);
        _ = deniedAudit.IsAllowed.Should().BeFalse();
        _ = deniedAudit.Contributions.Should().Contain(static c => c.SourceName == "User Override" && c.State == PermissionState.Deny);
        _ = (await permService.ExplainUserPermissionAsync(wsId, viewerActor, "unregistered.key", cancellationToken: ct)).Descriptor.Key.Should().Be("unregistered.key");

        await permService.InvalidateWorkspaceAsync(wsId, ct);
        await permService.InvalidateGlobalAsync(ct);
    }

    #endregion

    #region WorkspacesSecurityCountersCaching

    /// <summary>
    /// Verifies default interface methods in <c>Workspaces</c>, models/services in <c>Security</c>, null-store paths in <c>Counters</c>,
    /// and event handling/error isolation in <c>Caching</c>.
    /// </summary>
    [Fact]
    [Trait("Member", "VerifierTokenService")]
    public async Task WorkspacesSecurityCountersAndCachingWhenExercisingEdgeCasesBehaveCorrectly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid wsId = Guid.CreateVersion7();
        DateTimeOffset now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider time = new(now);

        // Workspaces defaults.
        IWorkspaceStore wsStoreIface = new MinimalWorkspaceStore(new Workspace { Id = wsId, Slug = "alpha", Name = "Alpha" });
        _ = (await wsStoreIface.GetBySlugAsync("   ", ct)).Should().BeNull();
        _ = (await wsStoreIface.GetBySlugAsync("ALPHA", ct)).Should().NotBeNull();
        InstanceSettingsChangedEventArgs settingsEvt = new(new InstanceSettings());
        _ = settingsEvt.Settings.Should().NotBeNull();

        IWorkspacePortableArchiveService archiveIface = new StubPortableArchiveService();
        using MemoryStream zipStream = new();
        await archiveIface.ExportWorkspaceZipAsync(wsId, zipStream, new WorkspaceBackupOptions(), ct);
        zipStream.Position = 0;
        _ = await archiveIface.ImportWorkspaceZipAsync(wsId, zipStream, WorkspaceArchiveConflictMode.SkipExisting, ct);

        // Security models & CryptoPostureService.
        RootKeyBackupResult backup = new([1, 2], "fp", now);
        RootKeyRestoreResult restore = new("fp", true);
        RootKeyRotationResult rotation = new("old", "new", 3, now);
        _ = (backup.RootKeyFingerprint, restore.RequiresRestart, rotation.ReEncryptedKeyCount).Should().Be(("fp", true, 3));

        CryptoPostureService legacyPosture = new(new FakePqcCaps(false, false, false, false), new CryptoPostureOptions { KeyRingProtectionMode = DataProtectionKeyProtectionMode.LegacyX509Certificate });
        CryptoPostureReport legacyReport = legacyPosture.GetPosture();
        _ = legacyReport.IsNativePqcReady.Should().BeFalse();
        _ = legacyReport.Warnings.Should().HaveCountGreaterThanOrEqualTo(2);

        CryptoPostureService unprotectedPosture = new(new FakePqcCaps(true, true, true, true), new CryptoPostureOptions { KeyRingProtectionMode = DataProtectionKeyProtectionMode.Unprotected });
        _ = unprotectedPosture.GetPosture().IsNativePqcReady.Should().BeTrue();

        // VerifierTokenService.
        InMemoryVerifierTokenStore tokenStore = new();
        VerifierTokenService verifier = new(tokenStore, wsStoreIface, new StubInstanceSettingsService(), time);
        _ = (await verifier.ListTokensAsync(Guid.Empty, ct)).Should().BeEmpty();
        _ = (await verifier.RevokeTokenAsync(Guid.Empty, Guid.NewGuid(), ct)).Should().BeFalse();
        Func<Task> rotateEmptyWs = async () => _ = await verifier.RotateTokenAsync(new RotateVerifierTokenRequest(Guid.Empty, Guid.NewGuid()), ct).ConfigureAwait(false);
        _ = await rotateEmptyWs.Should().ThrowAsync<ArgumentException>();
        Func<Task> rotateMissing = async () => _ = await verifier.RotateTokenAsync(new RotateVerifierTokenRequest(wsId, Guid.NewGuid()), ct).ConfigureAwait(false);
        _ = await rotateMissing.Should().ThrowAsync<KeyNotFoundException>();
        VerifierTokenCreationResult created = await verifier.CreateTokenAsync(new CreateVerifierTokenRequest(wsId, "CLI Token", [VerifierTokenScopes.ApiTriggersInvoke], ExpiresAtUtc: now.AddDays(10)), ct);
        _ = (await verifier.ListTokensAsync(wsId, ct)).Should().ContainSingle();
        VerifierTokenCreationResult rotated = await verifier.RotateTokenAsync(new RotateVerifierTokenRequest(wsId, created.Token.Id, ClearExpiry: true), ct);
        _ = rotated.RawToken.Should().NotBe(created.RawToken);

        // CounterService null store.
        CounterService nullCounters = new();
        _ = (await nullCounters.GetAsync(wsId, "deaths", cancellationToken: ct)).Should().BeNull();
        _ = (await nullCounters.GetAllAsync(wsId, ct)).Should().BeEmpty();
        _ = (await nullCounters.GetTotalAsync(wsId, "deaths", ct)).Should().Be(0);
        _ = (await nullCounters.DeleteAsync(wsId, "deaths", cancellationToken: ct)).Should().BeFalse();

        // ClusterCacheInvalidationHostedService.
        using InMemoryEventBus bus = new(NullLogger<InMemoryEventBus>.Instance);
        ThrowingHybridCache throwingCache = new();
        DefaultNodeTopology node = new(new NodeBootstrapOptions { InstanceId = "node-a", Mode = NodeMode.Web });
        using ClusterCacheInvalidationHostedService cacheInvalidator = new(throwingCache, bus, node, NullLogger<ClusterCacheInvalidationHostedService>.Instance);
        await cacheInvalidator.StartAsync(ct);
        await bus.PublishAsync(new CacheTagInvalidatedEvent("   ", "node-b", now), ct);
        await bus.PublishAsync(new CacheTagInvalidatedEvent("tag-1", "node-a", now), ct);
        await bus.PublishAsync(new CacheTagInvalidatedEvent("tag-2", "node-b", now), ct);
        await cacheInvalidator.StopAsync(ct);
        cacheInvalidator.Dispose();
    }

    #endregion

    /// <summary>
    /// Minimal in-memory <see cref="IPlatformCredentialStore"/> for token lifecycle tests.
    /// </summary>
    /// <param name="timeProvider">Time provider used to stamp saved records deterministically.</param>
    private sealed class InMemoryCredentialStore(TimeProvider timeProvider) : IPlatformCredentialStore
    {
        /// <summary>
        /// Stored credential entries keyed by scope, platform, and token role.
        /// </summary>
        private readonly Dictionary<(Guid?, string, TokenRole), (PlatformCredential Record, PlatformTokenPayload Payload)> _entries = [];

        /// <inheritdoc/>
        public ValueTask<PlatformCredential?> GetCredentialRecordAsync(Guid? workspaceId, string platformId, TokenRole tokenRole, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._entries.TryGetValue((workspaceId, platformId, tokenRole), out (PlatformCredential Record, PlatformTokenPayload Payload) entry) ? entry.Record : null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PlatformCredential>> GetCredentialsForWorkspaceAsync(Guid? workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PlatformCredential>>([.. this._entries.Where(kv => kv.Key.Item1 == workspaceId).Select(static kv => kv.Value.Record)]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PlatformCredential>> GetAllCredentialsAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PlatformCredential>>([.. this._entries.Values.Select(static e => e.Record)]);

        /// <inheritdoc/>
        public ValueTask<(bool Found, CredentialStatus Status, PlatformTokenPayload? Payload)> TryGetTokenAsync(Guid? workspaceId, string platformId, TokenRole tokenRole, CancellationToken cancellationToken = default) =>
            this._entries.TryGetValue((workspaceId, platformId, tokenRole), out (PlatformCredential Record, PlatformTokenPayload Payload) entry)
                ? ValueTask.FromResult<(bool, CredentialStatus, PlatformTokenPayload?)>((true, entry.Record.Status, entry.Payload))
                : ValueTask.FromResult<(bool, CredentialStatus, PlatformTokenPayload?)>((false, CredentialStatus.Revoked, null));

        /// <inheritdoc/>
        public ValueTask<PlatformCredential> SaveTokenAsync(Guid? workspaceId, string platformId, TokenRole tokenRole, PlatformTokenPayload payload, CredentialStatus status = CredentialStatus.Active, CancellationToken cancellationToken = default)
        {
            PlatformCredential record = new()
            {
                Id = this._entries.TryGetValue((workspaceId, platformId, tokenRole), out (PlatformCredential Record, PlatformTokenPayload Payload) existing) ? existing.Record.Id : Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                PlatformId = platformId,
                TokenRole = tokenRole,
                Status = status,
                ExpiresAtUtc = payload.ExpiresAtUtc,
                UpdatedAtUtc = timeProvider.GetUtcNow(),
            };
            this._entries[(workspaceId, platformId, tokenRole)] = (record, payload);
            return ValueTask.FromResult(record);
        }

        /// <inheritdoc/>
        public ValueTask<bool> UpdateStatusAsync(Guid? workspaceId, string platformId, TokenRole tokenRole, CredentialStatus status, CancellationToken cancellationToken = default)
        {
            if (!this._entries.TryGetValue((workspaceId, platformId, tokenRole), out (PlatformCredential Record, PlatformTokenPayload Payload) entry))
            {
                return ValueTask.FromResult(false);
            }

            entry.Record.Status = status;
            return ValueTask.FromResult(true);
        }

        /// <inheritdoc/>
        public ValueTask<bool> DeleteTokenAsync(Guid? workspaceId, string platformId, TokenRole tokenRole, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._entries.Remove((workspaceId, platformId, tokenRole)));
    }

    /// <summary>
    /// Fake <see cref="IPlatformOAuthProvider"/> supporting validation and refresh outcomes.
    /// </summary>
    /// <param name="platformId">The platform identifier.</param>
    private sealed class FakeOAuthProvider(string platformId) : IPlatformOAuthProvider
    {
        /// <summary>
        /// Gets or sets a value indicating whether <see cref="RefreshTokenAsync"/> should throw.
        /// </summary>
        public bool ThrowOnRefresh { get; set; }

        /// <inheritdoc/>
        public string PlatformId => platformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> DefaultLoginScopes => [];

        /// <inheritdoc/>
        public IReadOnlyList<string> DefaultBroadcasterScopes => [];

        /// <inheritdoc/>
        public IReadOnlyList<string> DefaultBotScopes => [];

        /// <inheritdoc/>
        public Uri BuildAuthorizationUri(string clientId, Uri redirectUri, IReadOnlyCollection<string>? scopes, string state, bool forceVerify = false, string? nonce = null, string? codeChallenge = null, string? codeChallengeMethod = null) =>
            new("https://example.com/auth");

        /// <inheritdoc/>
        public ValueTask<PlatformOAuthTokenResult> ExchangeCodeAsync(string clientId, string? clientSecret, string code, Uri redirectUri, string? expectedNonce = null, string? codeVerifier = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PlatformOAuthTokenResult> RefreshTokenAsync(string clientId, string? clientSecret, string refreshToken, CancellationToken cancellationToken = default) =>
            this.ThrowOnRefresh
                ? throw new InvalidOperationException("Simulated refresh error.")
                : ValueTask.FromResult(new PlatformOAuthTokenResult("refreshed-access", "refreshed-rt", DateTimeOffset.UtcNow.AddHours(4), ["scope"], "bearer", "u", "u"));

        /// <inheritdoc/>
        public ValueTask<PlatformTokenValidationResult> ValidateTokenAsync(string accessToken, CancellationToken cancellationToken = default) =>
            accessToken switch
            {
                "throw-tok" => throw new InvalidOperationException("Simulated validation failure."),
                "invalid-tok" => ValueTask.FromResult(new PlatformTokenValidationResult(false)),
                _ => ValueTask.FromResult(new PlatformTokenValidationResult(true, "cid", "u2", "validated-user", ["s"], DateTimeOffset.UtcNow.AddHours(4))),
            };

        /// <inheritdoc/>
        public ValueTask RevokeTokenAsync(string clientId, string token, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Fake <see cref="IOAuthClientConfigResolver"/> returning a configurable result.
    /// </summary>
    /// <param name="config">Initial configuration value.</param>
    private sealed class FakeOAuthConfigResolver(ResolvedOAuthClientConfig? config) : IOAuthClientConfigResolver
    {
        /// <summary>
        /// Gets or sets the resolved configuration to return.
        /// </summary>
        public ResolvedOAuthClientConfig? Config { get; set; } = config;

        /// <inheritdoc/>
        public ValueTask<ResolvedOAuthClientConfig?> ResolveAsync(string platformId, Guid? workspaceId = null, PlatformUserIdentity? actor = null, string? flow = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Config);
    }

    /// <summary>
    /// Minimal <see cref="IModerationService"/> stub for source-mode pipeline forwarding tests.
    /// </summary>
    private sealed class StubModerationService : IModerationService
    {
        /// <inheritdoc/>
        public ValueTask<ModerationResult> EvaluateAndEnforceMessageAsync(IChatMessage message, string? currentGame = null, string? currentTitle = null, bool isSuspiciousUser = false, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new ModerationResult { IsAllowed = true, RecommendedAction = ModerationActionType.None });

        /// <inheritdoc/>
        public ValueTask<ModerationSimulationResult> SimulateAsync(Guid workspaceId, string sampleText, string? currentGame = null, string? currentTitle = null, bool isFirstMessage = false, int? accountAgeDays = null, bool isSuspiciousUser = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<AlertPayloadModerationResult> EvaluateAlertPayloadAsync(Guid workspaceId, string? actorDisplayName, string? viewerMessageText, string eventCategory, string? currentGame = null, string? currentTitle = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<int> ResetUserStrikesAsync(Guid workspaceId, string platformId, string platformUserId, ModerationFilterCategory? category = null, string? forgivenByUserId = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(0);

        /// <inheritdoc/>
        public FilterValidationResult ValidateFilterRule(ModerationFilterRule rule) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public void InvalidateWorkspaceCache(Guid workspaceId)
        {
        }
    }

    /// <summary>
    /// Minimal <see cref="IChatMessage"/> stub for pipeline tests.
    /// </summary>
    private sealed class StubChatMessage(Guid workspaceId, string platformId, string userId, string username, PlatformUserDesignations designations, string rawText, DateTimeOffset receivedAtUtc) : IChatMessage
    {
        /// <inheritdoc/>
        public Guid WorkspaceId { get; } = workspaceId;

        /// <inheritdoc/>
        public string PlatformId { get; } = platformId;

        /// <inheritdoc/>
        public string MessageId => "msg-pipe-1";

        /// <inheritdoc/>
        public IChatUser Sender { get; } = new StubChatUser(platformId, userId, username, designations);

        /// <inheritdoc/>
        public IChatChannel Channel { get; } = new StubChatChannel(workspaceId, platformId);

        /// <inheritdoc/>
        public string RawText { get; } = rawText;

        /// <inheritdoc/>
        public DateTimeOffset ReceivedAtUtc { get; } = receivedAtUtc;

        /// <inheritdoc/>
        public string? ReplyToMessageId => null;

        /// <inheritdoc/>
        public bool IsAction => false;

        /// <inheritdoc/>
        public bool IsFirstMessage => false;

        /// <inheritdoc/>
        public IReadOnlyDictionary<string, string> Metadata { get; } = new Dictionary<string, string>();
    }

    /// <summary>
    /// Minimal <see cref="IChatUser"/> stub.
    /// </summary>
    private sealed class StubChatUser(string platformId, string userId, string username, PlatformUserDesignations designations) : IChatUser
    {
        /// <inheritdoc/>
        public string PlatformId { get; } = platformId;

        /// <inheritdoc/>
        public string PlatformUserId { get; } = userId;

        /// <inheritdoc/>
        public string Username { get; } = username;

        /// <inheritdoc/>
        public string DisplayName { get; } = username;

        /// <inheritdoc/>
        public PlatformUserDesignations Designations { get; } = designations;
    }

    /// <summary>
    /// Minimal <see cref="IChatChannel"/> stub.
    /// </summary>
    private sealed class StubChatChannel(Guid workspaceId, string platformId) : IChatChannel
    {
        /// <inheritdoc/>
        public Guid WorkspaceId { get; } = workspaceId;

        /// <inheritdoc/>
        public string PlatformId { get; } = platformId;

        /// <inheritdoc/>
        public string ChannelId => "chan-1";

        /// <inheritdoc/>
        public string ChannelName => "channel";
    }

    /// <summary>
    /// Minimal in-memory <see cref="IPermissionStore"/> relying on default interface implementations where applicable.
    /// </summary>
    private sealed class MinimalPermissionStore : IPermissionStore
    {
        /// <summary>
        /// Gets mutable workspace groups.
        /// </summary>
        public List<PermissionGroup> WorkspaceGroups { get; } = [];

        /// <summary>
        /// Gets mutable permission grants.
        /// </summary>
        public List<PermissionGrant> Grants { get; } = [];

        /// <summary>
        /// Gets mutable per-user overrides.
        /// </summary>
        public List<UserPermissionOverride> Overrides { get; } = [];

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGroup>> GetGroupsAsync(Guid? workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PermissionGroup>>([.. this.WorkspaceGroups.Where(g => g.WorkspaceId == workspaceId)]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGrant>> GetGrantsAsync(Guid groupId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PermissionGrant>>([.. this.Grants.Where(g => g.GroupId == groupId)]);

        /// <inheritdoc/>
        public ValueTask<PermissionState> EvaluatePermissionAsync(Guid workspaceId, IReadOnlyCollection<Guid> groupIds, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(PermissionState.Inherit);

        /// <inheritdoc/>
        public ValueTask<Workspace?> GetWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<Workspace?>(null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGroup>> GetGlobalGroupsForWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PermissionGroup>>([]);

        /// <inheritdoc/>
        public ValueTask AssignWorkspaceToGlobalGroupAsync(Guid workspaceId, Guid globalGroupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask RemoveWorkspaceFromGlobalGroupAsync(Guid workspaceId, Guid globalGroupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Guid>> GetUserGroupIdsAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Guid>>([]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<UserPermissionOverride>> GetUserOverridesAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<UserPermissionOverride>>([.. this.Overrides.Where(o => o.WorkspaceId == workspaceId && string.Equals(o.PlatformId, platformId, StringComparison.OrdinalIgnoreCase) && string.Equals(o.PlatformUserId, platformUserId, StringComparison.OrdinalIgnoreCase))]);

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatformRoleRoster?> GetPlatformRoleRosterAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspacePlatformRoleRoster?>(null);

        /// <inheritdoc/>
        public ValueTask<PermissionGroup> UpsertGroupAsync(PermissionGroup group, CancellationToken cancellationToken = default) => ValueTask.FromResult(group);

        /// <inheritdoc/>
        public ValueTask DeleteGroupAsync(Guid groupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask SetGrantAsync(Guid groupId, string permissionKey, PermissionState state, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask SetGrantsBatchAsync(Guid groupId, IReadOnlyDictionary<string, PermissionState> grants, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<PermissionGroup> SeedDefaultGlobalGroupAsync(IReadOnlyCollection<string>? enabledDangerousFeatureKeys = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGroupMember>> GetGroupMembersAsync(Guid groupId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PermissionGroupMember>>([]);

        /// <inheritdoc/>
        public ValueTask AddGroupMemberAsync(PermissionGroupMember member, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask RemoveGroupMemberAsync(Guid groupId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask SetUserOverrideAsync(UserPermissionOverride userOverride, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask UpsertRoleRosterAsync(WorkspacePlatformRoleRoster entry, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask SeedBuiltInWorkspaceGroupsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Minimal <see cref="IWorkspaceStore"/> exercising default <see cref="IWorkspaceStore.GetBySlugAsync"/>.
    /// </summary>
    /// <param name="workspace">The single stored workspace.</param>
    private sealed class MinimalWorkspaceStore(Workspace workspace) : IWorkspaceStore
    {
        /// <inheritdoc/>
        public ValueTask<Workspace?> GetByIdAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(workspace.Id == workspaceId ? workspace : null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Workspace>> GetByOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Workspace>>([workspace]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Workspace>> GetAllAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Workspace>>([workspace]);

        /// <inheritdoc/>
        public ValueTask<Workspace> CreateWorkspaceAsync(Workspace w, WorkspacePlatform? primaryPlatform = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(w);

        /// <inheritdoc/>
        public ValueTask<Workspace> UpdateWorkspaceAsync(Workspace w, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(w);

        /// <inheritdoc/>
        public ValueTask<bool> DeleteWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspacePlatform>> GetPlatformsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspacePlatform>>([]);

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform?> GetPlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspacePlatform?>(null);

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform> UpsertPlatformAsync(WorkspacePlatform platform, string? plaintextCustomClientSecret = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(platform);

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform> SetCustomOAuthAppAsync(Guid workspaceId, string platformId, string? clientId, string? clientSecret, Uri? redirectUri = null, bool clearClientSecret = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PlatformOAuthAppCredentials?> GetCustomOAuthAppAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<PlatformOAuthAppCredentials?>(null);

        /// <inheritdoc/>
        public ValueTask<bool> RemovePlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }

    /// <summary>
    /// Stub <see cref="IWorkspacePortableArchiveService"/> implementing streaming ZIP helpers.
    /// </summary>
    private sealed class StubPortableArchiveService : IWorkspacePortableArchiveService
    {
        /// <inheritdoc/>
        public ValueTask<WorkspacePortableArchive> ExportAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new WorkspacePortableArchive());

        /// <inheritdoc/>
        public ValueTask ImportAsync(Guid workspaceId, WorkspacePortableArchive archive, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask ExportWorkspaceZipAsync(
            Guid workspaceId,
            Stream destination,
            WorkspaceBackupOptions? options = null,
            CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<WorkspaceArchiveImportSummary> ImportWorkspaceZipAsync(
            Guid workspaceId,
            Stream source,
            WorkspaceArchiveConflictMode conflictMode = WorkspaceArchiveConflictMode.SkipExisting,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new WorkspaceArchiveImportSummary { TargetWorkspaceId = workspaceId, ConflictMode = conflictMode });

        /// <inheritdoc/>
        public ValueTask ExportGlobalZipAsync(
            Stream destination,
            GlobalInstanceBackupOptions? options = null,
            CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<GlobalInstanceArchiveImportSummary> ImportGlobalZipAsync(
            Stream source,
            WorkspaceArchiveConflictMode conflictMode = WorkspaceArchiveConflictMode.SkipExisting,
            Guid? fallbackOwnerUserId = null,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new GlobalInstanceArchiveImportSummary { ConflictMode = conflictMode });
    }

    /// <summary>
    /// Fake <see cref="IPqcRuntimeCapabilities"/>.
    /// </summary>
    private sealed class FakePqcCaps(bool mlKem, bool mlDsa, bool composite, bool slh) : IPqcRuntimeCapabilities
    {
        /// <inheritdoc/>
        public bool MlKemSupported => mlKem;

        /// <inheritdoc/>
        public bool MlDsaSupported => mlDsa;

        /// <inheritdoc/>
        public bool CompositeMlDsaSupported => composite;

        /// <inheritdoc/>
        public bool SlhDsaSupported => slh;
    }

    /// <summary>
    /// Stub <see cref="IInstanceSettingsService"/>.
    /// </summary>
    private sealed class StubInstanceSettingsService : IInstanceSettingsService
    {
        /// <inheritdoc/>
        [SuppressMessage("Design", "CA0000:Unused event", Justification = "Required by interface.")]
        public event EventHandler<InstanceSettingsChangedEventArgs>? SettingsChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc/>
        public ValueTask<InstanceSettings> GetAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new InstanceSettings());

        /// <inheritdoc/>
        public ValueTask UpdateAsync(InstanceSettings settings, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }

    /// <summary>
    /// Minimal in-memory <see cref="IVerifierTokenStore"/>.
    /// </summary>
    private sealed class InMemoryVerifierTokenStore : IVerifierTokenStore
    {
        /// <summary>
        /// Stored tokens keyed by identifier.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceVerifierToken> _tokens = [];

        /// <inheritdoc/>
        public ValueTask<WorkspaceVerifierToken> CreateAsync(WorkspaceVerifierToken token, CancellationToken cancellationToken = default)
        {
            this._tokens[token.Id] = token;
            return ValueTask.FromResult(token);
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceVerifierToken?> GetByIdAsync(Guid workspaceId, Guid tokenId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._tokens.TryGetValue(tokenId, out WorkspaceVerifierToken? t) && t.WorkspaceId == workspaceId ? t : null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceVerifierToken?> GetByHashAsync(string tokenHashSha256, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._tokens.Values.FirstOrDefault(t => string.Equals(t.TokenHashSha256, tokenHashSha256, StringComparison.Ordinal)));

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceVerifierToken>> ListByWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceVerifierToken>>([.. this._tokens.Values.Where(t => t.WorkspaceId == workspaceId)]);

        /// <inheritdoc/>
        public ValueTask TouchLastUsedAsync(Guid tokenId, DateTimeOffset lastUsedAtUtc, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<bool> RevokeAsync(Guid workspaceId, Guid tokenId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._tokens.Remove(tokenId));

        /// <inheritdoc/>
        public ValueTask<WorkspaceVerifierToken?> RotateAsync(Guid workspaceId, Guid tokenId, string newTokenHashSha256, DateTimeOffset? newExpiresAtUtc, CancellationToken cancellationToken = default)
        {
            if (!this._tokens.TryGetValue(tokenId, out WorkspaceVerifierToken? t) || t.ScopeLevel != VerifierTokenOwnerScope.Workspace || t.WorkspaceId != workspaceId)
            {
                return ValueTask.FromResult<WorkspaceVerifierToken?>(null);
            }

            t.TokenHashSha256 = newTokenHashSha256;
            t.ExpiresAtUtc = newExpiresAtUtc;
            return ValueTask.FromResult<WorkspaceVerifierToken?>(t);
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceVerifierToken?> GetRootByIdAsync(Guid tokenId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._tokens.TryGetValue(tokenId, out WorkspaceVerifierToken? t) && t.ScopeLevel == VerifierTokenOwnerScope.Root && t.WorkspaceId is null ? t : null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceVerifierToken>> ListRootTokensAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceVerifierToken>>([.. this._tokens.Values.Where(static t => t.ScopeLevel == VerifierTokenOwnerScope.Root && t.WorkspaceId is null)]);

        /// <inheritdoc/>
        public ValueTask<bool> RevokeRootAsync(Guid tokenId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._tokens.TryGetValue(tokenId, out WorkspaceVerifierToken? t) && t.ScopeLevel == VerifierTokenOwnerScope.Root && t.WorkspaceId is null && this._tokens.Remove(tokenId));

        /// <inheritdoc/>
        public ValueTask<WorkspaceVerifierToken?> RotateRootAsync(Guid tokenId, string newTokenHashSha256, DateTimeOffset? newExpiresAtUtc, CancellationToken cancellationToken = default)
        {
            if (!this._tokens.TryGetValue(tokenId, out WorkspaceVerifierToken? t) || t.ScopeLevel != VerifierTokenOwnerScope.Root || t.WorkspaceId is not null)
            {
                return ValueTask.FromResult<WorkspaceVerifierToken?>(null);
            }

            t.TokenHashSha256 = newTokenHashSha256;
            t.ExpiresAtUtc = newExpiresAtUtc;
            return ValueTask.FromResult<WorkspaceVerifierToken?>(t);
        }
    }

    /// <summary>
    /// Fake <see cref="HybridCache"/> throwing on <see cref="RemoveByTagAsync"/> to exercise error logging.
    /// </summary>
    private sealed class ThrowingHybridCache : HybridCache
    {
        /// <inheritdoc/>
        public override ValueTask<T> GetOrCreateAsync<TState, T>(string key, TState state, Func<TState, CancellationToken, ValueTask<T>> factory, HybridCacheEntryOptions? options = null, IEnumerable<string>? tags = null, CancellationToken cancellationToken = default) =>
            factory(state, cancellationToken);

        /// <inheritdoc/>
        public override ValueTask SetAsync<T>(string key, T value, HybridCacheEntryOptions? options = null, IEnumerable<string>? tags = null, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public override ValueTask RemoveAsync(string key, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public override ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Simulated distributed cache error.");
    }
}
