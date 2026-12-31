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
using StreamActions.Core.Auth;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Platforms;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Platforms;
using StreamActions.Core.Tests.Commands;
using StreamActions.Core.Workspaces;
using Xunit;

namespace StreamActions.Core.Tests.Platforms;

/// <summary>
/// Unit tests for <see cref="PlatformSessionCredentialProvider"/> application credential resolution and OAuth flow routing.
/// </summary>
public sealed class PlatformSessionCredentialProviderTests
{
    #region GetSessionCredentialsAsync
    [Fact]
    [Trait("Member", "GetSessionCredentialsAsync")]
    public async Task GetSessionCredentialsAsyncWhenInstanceAppTokenFallbackSelectedUsesInstanceBotFlowAndSetsIsInstanceApp()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();

        CommandTestHarness.InMemoryWorkspaceStore workspaceStore = CreateWorkspaceStore(workspaceId, "twitch", "12345");
        InMemoryCredentialStore credentialStore = new();
        RecordingOAuthConfigResolver oauthResolver = new()
        {
            InstanceConfig = new ResolvedOAuthClientConfig("twitch", "inst-client", "inst-secret", null, IsWorkspaceOverride: false, WorkspaceId: null),
        };

        PlatformTokenPayload appPayload = new("app-access-token", null, null, [], "bearer", ClientId: "inst-client");
        _ = await credentialStore.SaveTokenAsync(null, "twitch", TokenRole.App, appPayload, CredentialStatus.Active, ct);

        PlatformSessionCredentialProvider provider = new(credentialStore, oauthResolver, workspaceStore);
        PlatformWorkspaceSessionCredentials? credentials = await provider.GetSessionCredentialsAsync(workspaceId, "twitch", ct);

        _ = credentials.Should().NotBeNull();
        _ = oauthResolver.LastFlow.Should().Be("instance-bot");
        _ = credentials.ScopeWorkspaceId.Should().BeNull();
        _ = credentials.ResolvedRole.Should().Be(TokenRole.App);
        _ = credentials.IsInstanceApp.Should().BeTrue();
        _ = credentials.ClientId.Should().Be("inst-client");
        _ = credentials.ClientSecret.Should().Be("inst-secret");
        _ = credentials.Payload.AccessToken.Should().Be("app-access-token");
    }
    #endregion

    #region GetAppCredentialsAsync
    [Fact]
    [Trait("Member", "GetAppCredentialsAsync")]
    public async Task GetAppCredentialsAsyncWhenUserTokensExistReturnsAppTokenWithoutShadowing()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();

        CommandTestHarness.InMemoryWorkspaceStore workspaceStore = CreateWorkspaceStore(workspaceId, "twitch", "12345");
        InMemoryCredentialStore credentialStore = new();
        RecordingOAuthConfigResolver oauthResolver = new()
        {
            InstanceConfig = new ResolvedOAuthClientConfig("twitch", "inst-client", "inst-secret", null, IsWorkspaceOverride: false, WorkspaceId: workspaceId),
        };

        _ = await credentialStore.SaveTokenAsync(workspaceId, "twitch", TokenRole.Broadcaster, new PlatformTokenPayload("user-broadcaster-token"), CredentialStatus.Active, ct);
        _ = await credentialStore.SaveTokenAsync(workspaceId, "twitch", TokenRole.BotChat, new PlatformTokenPayload("user-bot-token"), CredentialStatus.Active, ct);
        _ = await credentialStore.SaveTokenAsync(null, "twitch", TokenRole.App, new PlatformTokenPayload("stored-instance-app-token", ClientId: "inst-client"), CredentialStatus.Active, ct);

        PlatformSessionCredentialProvider provider = new(credentialStore, oauthResolver, workspaceStore);
        PlatformWorkspaceSessionCredentials? credentials = await provider.GetAppCredentialsAsync(workspaceId, "twitch", ct);

        _ = credentials.Should().NotBeNull();
        _ = oauthResolver.LastFlow.Should().Be("broadcaster");
        _ = credentials.ScopeWorkspaceId.Should().BeNull();
        _ = credentials.ResolvedRole.Should().Be(TokenRole.App);
        _ = credentials.IsInstanceApp.Should().BeTrue();
        _ = credentials.Payload.AccessToken.Should().Be("stored-instance-app-token");
        _ = credentials.ClientId.Should().Be("inst-client");
        _ = credentials.ClientSecret.Should().Be("inst-secret");
    }

    [Fact]
    [Trait("Member", "GetAppCredentialsAsync")]
    public async Task GetAppCredentialsAsyncWhenNoStoredAppTokenExistsReturnsEmptyAccessTokenWithClientCredentials()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        CommandTestHarness.InMemoryWorkspaceStore workspaceStore = new();
        InMemoryCredentialStore credentialStore = new();
        RecordingOAuthConfigResolver oauthResolver = new()
        {
            InstanceConfig = new ResolvedOAuthClientConfig("twitch", "inst-client", "inst-secret", null, IsWorkspaceOverride: false, WorkspaceId: null),
        };

        PlatformSessionCredentialProvider provider = new(credentialStore, oauthResolver, workspaceStore);
        PlatformWorkspaceSessionCredentials? credentials = await provider.GetAppCredentialsAsync(null, "twitch", ct);

        _ = credentials.Should().NotBeNull();
        _ = oauthResolver.LastFlow.Should().Be("instance-bot");
        _ = credentials.ScopeWorkspaceId.Should().BeNull();
        _ = credentials.ResolvedRole.Should().Be(TokenRole.App);
        _ = credentials.IsInstanceApp.Should().BeTrue();
        _ = credentials.ClientId.Should().Be("inst-client");
        _ = credentials.ClientSecret.Should().Be("inst-secret");
        _ = credentials.Payload.AccessToken.Should().BeEmpty();
        _ = credentials.Payload.ClientId.Should().Be("inst-client");
    }

    [Fact]
    [Trait("Member", "GetAppCredentialsAsync")]
    public async Task GetAppCredentialsAsyncUnderInstanceLoginWithStreamerApiOAuthNullWorkspaceUsesInstanceAppCredentials()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();

        CommandTestHarness.InMemoryWorkspaceStore workspaceStore = CreateWorkspaceStore(workspaceId, "twitch", "12345");
        InMemoryCredentialStore credentialStore = new();
        _ = await credentialStore.SaveTokenAsync(null, "twitch", TokenRole.App, new PlatformTokenPayload("inst-app-token", ClientId: "inst-client"), CredentialStatus.Active, ct);

        InstanceSettings settings = new();
        AuthPolicyParser.SetPlatformOAuthAppPolicy(settings, "twitch", InstanceOAuthAppPolicy.InstanceLoginWithStreamerApiOAuth);
        OAuthClientConfigResolver resolver = new(
            new StubInstanceSettingsService(settings),
            new StubInstanceOAuthConfigService(new PlatformOAuthAppCredentials("inst-client", "inst-secret", null)),
            workspaceStore,
            new AllowAllPermissionService());

        PlatformSessionCredentialProvider provider = new(credentialStore, resolver, workspaceStore);
        PlatformWorkspaceSessionCredentials? credentials = await provider.GetAppCredentialsAsync(null, "twitch", ct);

        _ = credentials.Should().NotBeNull();
        _ = credentials.ScopeWorkspaceId.Should().BeNull();
        _ = credentials.ResolvedRole.Should().Be(TokenRole.App);
        _ = credentials.IsInstanceApp.Should().BeTrue();
        _ = credentials.ClientId.Should().Be("inst-client");
        _ = credentials.ClientSecret.Should().Be("inst-secret");
        _ = credentials.Payload.AccessToken.Should().Be("inst-app-token");
    }

    [Fact]
    [Trait("Member", "GetAppCredentialsAsync")]
    public async Task GetAppCredentialsAsyncWhenWorkspaceOverrideConfiguredReturnsWorkspaceScopedAppCredentials()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();

        CommandTestHarness.InMemoryWorkspaceStore workspaceStore = CreateWorkspaceStore(workspaceId, "twitch", "98765");
        InMemoryCredentialStore credentialStore = new();
        RecordingOAuthConfigResolver oauthResolver = new()
        {
            WorkspaceOverrideConfig = new ResolvedOAuthClientConfig("twitch", "ws-client", "ws-secret", null, IsWorkspaceOverride: true, WorkspaceId: workspaceId),
        };

        _ = await credentialStore.SaveTokenAsync(workspaceId, "twitch", TokenRole.Broadcaster, new PlatformTokenPayload("broadcaster-user-token"), CredentialStatus.Active, ct);
        _ = await credentialStore.SaveTokenAsync(workspaceId, "twitch", TokenRole.App, new PlatformTokenPayload("ws-app-token", ClientId: "ws-client"), CredentialStatus.Active, ct);

        PlatformSessionCredentialProvider provider = new(credentialStore, oauthResolver, workspaceStore);
        PlatformWorkspaceSessionCredentials? credentials = await provider.GetAppCredentialsAsync(workspaceId, "twitch", ct);

        _ = credentials.Should().NotBeNull();
        _ = oauthResolver.LastFlow.Should().Be("broadcaster");
        _ = credentials.ScopeWorkspaceId.Should().Be(workspaceId);
        _ = credentials.ResolvedRole.Should().Be(TokenRole.App);
        _ = credentials.IsInstanceApp.Should().BeFalse();
        _ = credentials.ClientId.Should().Be("ws-client");
        _ = credentials.ClientSecret.Should().Be("ws-secret");
        _ = credentials.Payload.AccessToken.Should().Be("ws-app-token");
        _ = credentials.BroadcasterId.Should().Be("98765");
    }
    #endregion

    /// <summary>
    /// Creates an in-memory workspace store seeded with a single workspace and platform record.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="channelId">The platform channel identifier.</param>
    /// <returns>A seeded <see cref="CommandTestHarness.InMemoryWorkspaceStore"/>.</returns>
    private static CommandTestHarness.InMemoryWorkspaceStore CreateWorkspaceStore(
        Guid workspaceId,
        string platformId,
        string channelId)
    {
        CommandTestHarness.InMemoryWorkspaceStore workspaceStore = new();
        workspaceStore.Workspaces[workspaceId] = new Workspace
        {
            Id = workspaceId,
            OwnerUserId = CommandTestHarness.DefaultOwnerUserId,
            Name = "Test Workspace",
            Slug = "test-workspace",
            PrimaryPlatformId = platformId,
        };
        workspaceStore.Platforms[(workspaceId, platformId)] = new WorkspacePlatform
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            PlatformId = platformId,
            Role = PlatformRole.Primary,
            PlatformChannelId = channelId,
        };
        return workspaceStore;
    }

    /// <summary>
    /// In-memory <see cref="IPlatformCredentialStore"/> for session credential provider tests.
    /// </summary>
    private sealed class InMemoryCredentialStore : IPlatformCredentialStore
    {
        /// <summary>
        /// Stored tokens keyed by scope workspace, platform identifier, and token role.
        /// </summary>
        private readonly Dictionary<(Guid? WorkspaceId, string PlatformId, TokenRole Role), (CredentialStatus Status, PlatformTokenPayload Payload)> _tokens = [];

        /// <inheritdoc/>
        public ValueTask<(bool Found, CredentialStatus Status, PlatformTokenPayload? Payload)> TryGetTokenAsync(
            Guid? workspaceId,
            string platformId,
            TokenRole tokenRole,
            CancellationToken cancellationToken = default) =>
            this._tokens.TryGetValue((workspaceId, platformId, tokenRole), out (CredentialStatus Status, PlatformTokenPayload Payload) entry)
                ? ValueTask.FromResult<(bool, CredentialStatus, PlatformTokenPayload?)>((true, entry.Status, entry.Payload))
                : ValueTask.FromResult<(bool, CredentialStatus, PlatformTokenPayload?)>((false, default, null));

        /// <inheritdoc/>
        public ValueTask<PlatformCredential> SaveTokenAsync(
            Guid? workspaceId,
            string platformId,
            TokenRole tokenRole,
            PlatformTokenPayload payload,
            CredentialStatus status = CredentialStatus.Active,
            CancellationToken cancellationToken = default)
        {
            this._tokens[(workspaceId, platformId, tokenRole)] = (status, payload);
            return ValueTask.FromResult(new PlatformCredential
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                PlatformId = platformId,
                TokenRole = tokenRole,
                Status = status,
            });
        }

        /// <inheritdoc/>
        public ValueTask<bool> DeleteTokenAsync(Guid? workspaceId, string platformId, TokenRole tokenRole, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._tokens.Remove((workspaceId, platformId, tokenRole)));

        /// <inheritdoc/>
        public ValueTask<PlatformCredential?> GetCredentialRecordAsync(Guid? workspaceId, string platformId, TokenRole tokenRole, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<PlatformCredential?>(null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PlatformCredential>> GetCredentialsForWorkspaceAsync(Guid? workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PlatformCredential>>([]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PlatformCredential>> GetAllCredentialsAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PlatformCredential>>([]);

        /// <inheritdoc/>
        public ValueTask<bool> UpdateStatusAsync(Guid? workspaceId, string platformId, TokenRole tokenRole, CredentialStatus status, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }

    /// <summary>
    /// Stub <see cref="IOAuthClientConfigResolver"/> recording the last requested flow.
    /// </summary>
    private sealed class RecordingOAuthConfigResolver : IOAuthClientConfigResolver
    {
        /// <summary>
        /// Gets the last flow string passed to <see cref="ResolveAsync"/>.
        /// </summary>
        public string? LastFlow { get; private set; }

        /// <summary>
        /// Gets or sets the instance-level OAuth configuration to return when no workspace override is configured.
        /// </summary>
        public ResolvedOAuthClientConfig? InstanceConfig { get; set; }

        /// <summary>
        /// Gets or sets the workspace override OAuth configuration to return when <c>workspaceId</c> is provided.
        /// </summary>
        public ResolvedOAuthClientConfig? WorkspaceOverrideConfig { get; set; }

        /// <inheritdoc/>
        public ValueTask<ResolvedOAuthClientConfig?> ResolveAsync(
            string platformId,
            Guid? workspaceId = null,
            PlatformUserIdentity? actor = null,
            string? flow = null,
            CancellationToken cancellationToken = default)
        {
            this.LastFlow = flow;
            return workspaceId.HasValue && this.WorkspaceOverrideConfig is not null
                ? ValueTask.FromResult<ResolvedOAuthClientConfig?>(this.WorkspaceOverrideConfig)
                : ValueTask.FromResult(this.InstanceConfig);
        }
    }

    /// <summary>
    /// Stub <see cref="IInstanceSettingsService"/> returning a fixed <see cref="InstanceSettings"/> instance.
    /// </summary>
    /// <param name="settings">The settings instance to return.</param>
    private sealed class StubInstanceSettingsService(InstanceSettings settings) : IInstanceSettingsService
    {
        /// <inheritdoc/>
        public event EventHandler<InstanceSettingsChangedEventArgs>? SettingsChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc/>
        public ValueTask<InstanceSettings> GetAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(settings);

        /// <inheritdoc/>
        public ValueTask UpdateAsync(InstanceSettings updatedSettings, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }

    /// <summary>
    /// Stub <see cref="IInstanceOAuthConfigService"/> returning fixed instance OAuth credentials.
    /// </summary>
    /// <param name="credentials">The credentials to return.</param>
    private sealed class StubInstanceOAuthConfigService(PlatformOAuthAppCredentials credentials) : IInstanceOAuthConfigService
    {
        /// <inheritdoc/>
        public ValueTask<PlatformOAuthAppCredentials?> GetAsync(string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<PlatformOAuthAppCredentials?>(credentials);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyDictionary<string, PlatformOAuthAppCredentials>> GetAllAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyDictionary<string, PlatformOAuthAppCredentials>>(new Dictionary<string, PlatformOAuthAppCredentials>(StringComparer.OrdinalIgnoreCase));

        /// <inheritdoc/>
        public ValueTask SetAsync(string platformId, PlatformOAuthAppCredentials updatedCredentials, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<bool> RemoveAsync(string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }

    /// <summary>
    /// Stub <see cref="IPermissionService"/> allowing every permission check.
    /// </summary>
    private sealed class AllowAllPermissionService : IPermissionService
    {
        /// <inheritdoc/>
        public ValueTask<PermissionEvaluationResult> EvaluateAsync(
            Guid workspaceId,
            PlatformUserIdentity actor,
            string permissionKey,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new PermissionEvaluationResult(true, PermissionState.Allow, "allowed"));

        /// <inheritdoc/>
        public ValueTask<bool> IsAllowedAsync(
            Guid workspaceId,
            PlatformUserIdentity actor,
            string permissionKey,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(true);

        /// <inheritdoc/>
        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(
            Guid workspaceId,
            string permissionKey,
            bool viewerIsRootOrGlobalAdmin = true,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(
            Guid workspaceId,
            bool viewerIsRootOrGlobalAdmin = true,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PermissionAuditBreakdown>>([]);

        /// <inheritdoc/>
        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(
            Guid workspaceId,
            PlatformUserIdentity actor,
            string permissionKey,
            bool viewerIsRootOrGlobalAdmin = false,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(
            Guid workspaceId,
            PlatformUserIdentity actor,
            bool viewerIsRootOrGlobalAdmin = false,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PermissionAuditBreakdown>>([]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(
            Guid workspaceId,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(WorkspaceResourceQuotas.DefaultBaseline);
    }
}
