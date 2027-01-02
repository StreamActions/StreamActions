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

using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Auth;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Security;
using StreamActions.Core.Workspaces;
using StreamActions.Web.Components.Pages;
using StreamActions.Web.Components.Security;
using StreamActions.Web.Navigation;
using StreamActions.Web.Security;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Web.Tests;

/// <summary>
/// Endpoint and bUnit UI tests for <see cref="VerifierTokenEndpointAuth"/>, <see cref="VerifierTokens"/>,
/// <see cref="AdminAuth"/> verifier token policies, and <see cref="ShellNavigationCatalog"/>.
/// </summary>
public sealed class VerifierTokenTests
{
    #region VerifierTokenEndpointAuth

    /// <summary>
    /// Verifies <see cref="VerifierTokenEndpointAuth"/> over a Kestrel minimal server for <c>Bearer</c> and
    /// <c>X-StreamActions-Token</c> headers, HTTP 401 on missing/invalid/expired tokens, HTTP 403 on scope
    /// and overlay mismatches, and HTTP 200 on valid tokens.
    /// </summary>
    [Fact]
    [Trait("Member", "VerifierTokenEndpointAuth")]
    public async Task VerifierTokenEndpointAuth_EnforcesBearerAndHeaderAuthStatusCodesOverKestrel()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero));
        Guid workspaceId = Guid.NewGuid();
        Guid overlayA = Guid.NewGuid();
        Guid overlayB = Guid.NewGuid();

        Workspace workspace = new()
        {
            Id = workspaceId,
            OwnerUserId = Guid.NewGuid(),
            Name = "Kestrel Tokens",
            PrimaryPlatformId = "twitch",
        };
        InMemoryTokenStore tokenStore = new();
        VerifierTokenService tokenService = new(
            tokenStore,
            new StubWorkspaceStore(workspace),
            new StubInstanceSettingsService(new InstanceSettings()),
            fakeTime);

        VerifierTokenCreationResult apiToken = await tokenService.CreateTokenAsync(
            new CreateVerifierTokenRequest(
                workspaceId,
                "Commands Reader",
                [VerifierTokenScopes.ApiCommandsRead],
                ExpiresAtUtc: fakeTime.GetUtcNow().AddHours(2)),
            ct);

        VerifierTokenCreationResult overlayToken = await tokenService.CreateTokenAsync(
            new CreateVerifierTokenRequest(
                workspaceId,
                "Overlay A",
                [VerifierTokenScopes.OverlayView],
                OverlayId: overlayA),
            ct);

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseKestrel(static options => options.Listen(IPAddress.Loopback, 0));
        _ = builder.Services.AddSingleton<IVerifierTokenService>(tokenService);

        await using WebApplication app = builder.Build();
        _ = app.MapGet("/api/v1/workspaces/{wsId:guid}/commands", async (HttpContext ctx, Guid wsId) =>
        {
            VerifierTokenAuthResult auth = await VerifierTokenEndpointAuth
                .AuthenticateAsync(ctx, wsId, VerifierTokenScopes.ApiCommandsRead, cancellationToken: ctx.RequestAborted)
                .ConfigureAwait(false);
            return auth.IsAuthenticated
                ? Results.Ok(new { tokenName = auth.ValidationResult.Token!.Name })
                : auth.FailureResult!;
        });

        _ = app.MapGet("/api/v1/workspaces/{wsId:guid}/overlays/{overlayId:guid?}", async (HttpContext ctx, Guid wsId, Guid? overlayId) =>
        {
            VerifierTokenAuthResult auth = await VerifierTokenEndpointAuth
                .AuthenticateAsync(ctx, wsId, VerifierTokenScopes.OverlayView, overlayId, ctx.RequestAborted)
                .ConfigureAwait(false);
            return auth.IsAuthenticated
                ? Results.Ok(new { overlayId })
                : auth.FailureResult!;
        });

        await app.StartAsync(ct);
        string baseUrl = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        using HttpClient client = new() { BaseAddress = new Uri(baseUrl) };

        // 1. Missing token -> 401.
        using HttpResponseMessage missingResp = await client.GetAsync(new Uri($"/api/v1/workspaces/{workspaceId}/commands", UriKind.Relative), ct);
        _ = missingResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 2. Invalid token -> 401.
        using HttpRequestMessage invalidReq = new(HttpMethod.Get, $"/api/v1/workspaces/{workspaceId}/commands");
        invalidReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "sa_vt_invalid_value");
        using HttpResponseMessage invalidResp = await client.SendAsync(invalidReq, ct);
        _ = invalidResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 3. Valid Bearer token -> 200.
        using HttpRequestMessage bearerReq = new(HttpMethod.Get, $"/api/v1/workspaces/{workspaceId}/commands");
        bearerReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiToken.RawToken);
        using HttpResponseMessage bearerResp = await client.SendAsync(bearerReq, ct);
        _ = bearerResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // 4. Valid X-StreamActions-Token header -> 200.
        using HttpRequestMessage headerReq = new(HttpMethod.Get, $"/api/v1/workspaces/{workspaceId}/commands");
        headerReq.Headers.Add(VerifierTokenEndpointAuth.TokenHeaderName, apiToken.RawToken);
        using HttpResponseMessage headerResp = await client.SendAsync(headerReq, ct);
        _ = headerResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // 5. Insufficient scope -> 403.
        using HttpRequestMessage scopeMismatchReq = new(HttpMethod.Get, $"/api/v1/workspaces/{workspaceId}/overlays/{overlayA}");
        scopeMismatchReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiToken.RawToken);
        using HttpResponseMessage scopeMismatchResp = await client.SendAsync(scopeMismatchReq, ct);
        _ = scopeMismatchResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 6. OverlayId mismatch (different overlay or missing overlay) -> 403; matching overlay -> 200.
        using HttpRequestMessage wrongOverlayReq = new(HttpMethod.Get, $"/api/v1/workspaces/{workspaceId}/overlays/{overlayB}");
        wrongOverlayReq.Headers.Add(VerifierTokenEndpointAuth.TokenHeaderName, overlayToken.RawToken);
        using HttpResponseMessage wrongOverlayResp = await client.SendAsync(wrongOverlayReq, ct);
        _ = wrongOverlayResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using HttpRequestMessage missingOverlayReq = new(HttpMethod.Get, $"/api/v1/workspaces/{workspaceId}/overlays");
        missingOverlayReq.Headers.Add(VerifierTokenEndpointAuth.TokenHeaderName, overlayToken.RawToken);
        using HttpResponseMessage missingOverlayResp = await client.SendAsync(missingOverlayReq, ct);
        _ = missingOverlayResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using HttpRequestMessage matchOverlayReq = new(HttpMethod.Get, $"/api/v1/workspaces/{workspaceId}/overlays/{overlayA}");
        matchOverlayReq.Headers.Add(VerifierTokenEndpointAuth.TokenHeaderName, overlayToken.RawToken);
        using HttpResponseMessage matchOverlayResp = await client.SendAsync(matchOverlayReq, ct);
        _ = matchOverlayResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // 7. Expired token -> 401.
        fakeTime.Advance(TimeSpan.FromHours(3));
        using HttpRequestMessage expiredReq = new(HttpMethod.Get, $"/api/v1/workspaces/{workspaceId}/commands");
        expiredReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiToken.RawToken);
        using HttpResponseMessage expiredResp = await client.SendAsync(expiredReq, ct);
        _ = expiredResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        using JsonDocument? expiredBody = await expiredResp.Content.ReadFromJsonAsync<JsonDocument>(ct);
        _ = expiredBody!.RootElement.GetProperty("code").GetString().Should().Be("token_expired");
    }

    #endregion

    #region VerifierTokensPage

    /// <summary>
    /// Verifies that <see cref="VerifierTokens"/> enforces <see cref="BuiltInPermissionKeys.UiTokensManage"/>
    /// and <see cref="StepUpMfaGuard"/>, and renders zero inline <c>style=</c> attributes.
    /// </summary>
    [Fact]
    [Trait("Member", "VerifierTokens")]
    public void VerifierTokens_EnforcesPermissionAndStepUpGuard_WithZeroInlineStyles()
    {
        using TokensPageHarness deniedHarness = new(hasPermission: false, stepUpRequired: false, isElevated: false);
        IRenderedComponent<VerifierTokens> denied = deniedHarness.Context.Render<VerifierTokens>();
        _ = denied.Find("[data-tokens-unauthorized='true']").Should().NotBeNull();
        _ = denied.FindAll("[data-token-create-section='true']").Should().BeEmpty();
        _ = denied.Markup.Should().NotContain("style=");

        using TokensPageHarness unElevatedHarness = new(hasPermission: true, stepUpRequired: true, isElevated: false);
        IRenderedComponent<VerifierTokens> guarded = unElevatedHarness.Context.Render<VerifierTokens>();
        _ = guarded.Find("[data-step-up-guard='true']").Should().NotBeNull();
        _ = guarded.FindAll("[data-token-create-section='true']").Should().BeEmpty();
        _ = guarded.Markup.Should().NotContain("style=");
    }

    /// <summary>
    /// Verifies end-to-end token creation (with scopes, optional <c>OverlayId</c>, one-time raw token reveal),
    /// rotation, revocation, workspace policy updates, root policy notices, redacted audit logging, and zero inline styles.
    /// </summary>
    [Fact]
    [Trait("Member", "VerifierTokens")]
    public async Task VerifierTokens_CreateRotateRevokeAndPolicy_WorkWithAuditRedactionAndZeroInlineStyles()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TokensPageHarness harness = new(hasPermission: true, stepUpRequired: true, isElevated: true);
        harness.InstanceSettings.RequireVerifierTokenExpiry = true;
        harness.InstanceSettings.MaxVerifierTokenLifetimeDays = 90;

        IRenderedComponent<VerifierTokens> component = harness.Context.Render<VerifierTokens>();
        _ = component.Markup.Should().NotContain("style=");
        _ = component.Find("[data-token-policy-root-require-expiry='true']").TextContent.Should().Contain("enforced by root policy");
        _ = component.Find("[data-token-policy-root-max-days='true']").TextContent.Should().Contain("90 days");

        // OverlayId field is hidden until overlay:view is selected.
        _ = component.FindAll("[data-token-overlay-id-field='true']").Should().BeEmpty();

        Guid overlayId = Guid.NewGuid();
        await component.Find("[data-token-name-input='true']").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "OBS Alerts Overlay" });
        await component.Find($"[data-token-scope='{VerifierTokenScopes.OverlayView}']").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = true });
        _ = component.Find("[data-token-overlay-id-input='true']").Should().NotBeNull();
        await component.Find("[data-token-overlay-id-input='true']").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = overlayId.ToString() });
        await component.Find("[data-token-expiry-days-input='true']").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "30" });
        await component.Find("[data-token-create-submit='true']").ClickAsync(new());

        string createdRawToken = component.Find("[data-token-reveal-value='true']").TextContent.Trim();
        _ = createdRawToken.Should().StartWith("sa_vt_");
        _ = component.Find("[data-token-reveal-banner='true']").TextContent.Should().Contain("never be shown again");
        _ = component.Markup.Should().NotContain("style=");

        IReadOnlyList<VerifierTokenSummary> listed = await harness.TokenService.ListTokensAsync(harness.Workspace.Id, ct);
        VerifierTokenSummary created = listed.Should().ContainSingle().Subject;
        _ = created.Name.Should().Be("OBS Alerts Overlay");
        _ = created.OverlayId.Should().Be(overlayId);
        _ = component.Find($"[data-token-row='{created.Id}']").TextContent.Should().Contain("OBS Alerts Overlay");
        _ = component.Find($"[data-mobile-token-card='{created.Id}']").TextContent.Should().Contain("OBS Alerts Overlay");

        // Update workspace policy cap to 15 days.
        await component.Find("[data-token-policy-max-days='true']").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "15" });
        await component.Find("[data-token-policy-save='true']").ClickAsync(new());
        _ = harness.Workspace.MaxVerifierTokenLifetimeDays.Should().Be(15);

        // Rotate token -> new one-time raw token revealed.
        await component.Find($"[data-token-rotate='{created.Id}']").ClickAsync(new());
        string rotatedRawToken = component.Find("[data-token-reveal-value='true']").TextContent.Trim();
        _ = rotatedRawToken.Should().StartWith("sa_vt_").And.NotBe(createdRawToken);

        // Dismiss reveal banner.
        await component.Find("[data-token-reveal-dismiss='true']").ClickAsync(new());
        _ = component.FindAll("[data-token-reveal-banner='true']").Should().BeEmpty();

        // Revoke token.
        await component.Find($"[data-token-revoke='{created.Id}']").ClickAsync(new());
        _ = (await harness.TokenService.ListTokensAsync(harness.Workspace.Id, ct)).Should().BeEmpty();

        // Audit log recorded all operations without ever recording raw tokens.
        _ = harness.AuditLog.Entries.Select(static e => e.ActionType).Should().ContainInOrder(
            "WorkspaceVerifierTokenCreated",
            "WorkspaceVerifierTokenPolicyUpdated",
            "WorkspaceVerifierTokenRotated",
            "WorkspaceVerifierTokenRevoked");
        foreach (WorkspaceAuditLog entry in harness.AuditLog.Entries)
        {
            _ = entry.Source.Should().Be(AuditSource.WebUI);
            _ = (entry.BeforeJsonRedacted ?? string.Empty).Should().NotContain(createdRawToken).And.NotContain(rotatedRawToken);
            _ = (entry.AfterJsonRedacted ?? string.Empty).Should().NotContain(createdRawToken).And.NotContain(rotatedRawToken);
        }
    }

    #endregion

    #region AdminAuthVerifierTokenPolicy

    /// <summary>
    /// Verifies that <see cref="AdminAuth"/> exposes and saves root <c>RequireVerifierTokenExpiry</c>
    /// and <c>MaxVerifierTokenLifetimeDays</c> policies, and <see cref="ShellNavigationCatalog"/> includes <c>/tokens</c>.
    /// </summary>
    [Fact]
    [Trait("Member", "AdminAuth")]
    public void AdminAuth_PersistsRootVerifierTokenPolicy_AndNavigationCatalogIncludesTokensRoute()
    {
        UiNavCategory workspaceCategory = ShellNavigationCatalog.CoreCategories.Should()
            .ContainSingle(static c => c.Id == "workspace")
            .Subject;
        _ = workspaceCategory.Items.Should().Contain(static item =>
            item.Route == "/tokens"
            && item.RequiredPermission == BuiltInPermissionKeys.UiTokensManage);

        using BunitContext context = new();
        _ = context.AddAuthorization().SetAuthorized("root").SetPolicies(AuthClaims.RootOrGlobalAdminPolicy);

        StubInstanceSettingsService settingsService = new(new InstanceSettings
        {
            StepUpSudoPolicy = StepUpSudoPolicy.Optional,
        });

        _ = context.Services.AddSingleton<IInstanceSettingsService>(settingsService);
        _ = context.Services.AddSingleton<IInstanceOAuthConfigService>(new StubInstanceOAuthConfigService());
        _ = context.Services.AddSingleton<IExternalOidcProviderStore>(new StubOidcProviderStore());
        _ = context.Services.AddSingleton<IMfaPolicyService>(new StubMfaPolicyService(settingsService));
        _ = context.Services.AddSingleton(TimeProvider.System);

        IRenderedComponent<AdminAuth> component = context.Render<AdminAuth>();
        component.Find("[data-admin-require-token-expiry='true']").Change(true);
        component.Find("[data-admin-max-token-lifetime-days='true']").Change("180");
        component.Find("button:contains('Save Policies')").Click();

        _ = settingsService.Settings.RequireVerifierTokenExpiry.Should().BeTrue();
        _ = settingsService.Settings.MaxVerifierTokenLifetimeDays.Should().Be(180);
    }

    #endregion

    /// <summary>
    /// Self-contained bUnit test harness for <see cref="VerifierTokens"/>.
    /// </summary>
    private sealed class TokensPageHarness : IDisposable
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="TokensPageHarness"/> class.
        /// </summary>
        /// <param name="hasPermission">Whether the test user holds <see cref="BuiltInPermissionKeys.UiTokensManage"/>.</param>
        /// <param name="stepUpRequired">Whether step-up MFA is required by policy.</param>
        /// <param name="isElevated">Whether the test user holds an active step-up MFA elevation claim.</param>
        public TokensPageHarness(bool hasPermission, bool stepUpRequired, bool isElevated)
        {
            this.TimeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero));
            this.Workspace = new Workspace
            {
                Id = Guid.NewGuid(),
                OwnerUserId = Guid.NewGuid(),
                Name = "Creator Channel",
                PrimaryPlatformId = "twitch",
                StepUpSudoPolicy = stepUpRequired ? StepUpSudoPolicy.Required : StepUpSudoPolicy.Optional,
            };
            this.InstanceSettings = new InstanceSettings
            {
                StepUpSudoPolicy = stepUpRequired ? StepUpSudoPolicy.Required : StepUpSudoPolicy.Optional,
            };
            this.TokenStore = new InMemoryTokenStore();
            this.WorkspaceStore = new StubWorkspaceStore(this.Workspace);
            this.SettingsService = new StubInstanceSettingsService(this.InstanceSettings);
            this.TokenService = new VerifierTokenService(this.TokenStore, this.WorkspaceStore, this.SettingsService, this.TimeProvider);
            this.AuditLog = new RecordingAuditLogService();

            this.Context = new BunitContext();
            if (isElevated)
            {
                DateTimeOffset elevatedUntil = this.TimeProvider.GetUtcNow().AddMinutes(10);
                _ = this.Context.AddAuthorization()
                    .SetAuthorized("broadcaster")
                    .SetPolicies(AuthClaims.PanelAuthenticatedPolicy)
                    .SetClaims(new Claim(AuthClaims.MfaElevatedUntilClaimType, elevatedUntil.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)));
            }
            else
            {
                _ = this.Context.AddAuthorization()
                    .SetAuthorized("broadcaster")
                    .SetPolicies(AuthClaims.PanelAuthenticatedPolicy);
            }

            _ = this.Context.Services.AddSingleton<TimeProvider>(this.TimeProvider);
            _ = this.Context.Services.AddSingleton<IWorkspaceSessionContext>(
                new SingleWorkspaceSessionContext(new AccessibleWorkspace(this.Workspace, IsOwner: true, [])));
            _ = this.Context.Services.AddSingleton<IWorkspaceStore>(this.WorkspaceStore);
            _ = this.Context.Services.AddSingleton<IInstanceSettingsService>(this.SettingsService);
            _ = this.Context.Services.AddSingleton<IVerifierTokenService>(this.TokenService);
            _ = this.Context.Services.AddSingleton<IAuditLogService>(this.AuditLog);
            _ = this.Context.Services.AddSingleton<IPermissionService>(new StubPermissionService(hasPermission));
            _ = this.Context.Services.AddSingleton<IMfaPolicyService>(new StubMfaPolicyService(this.SettingsService, stepUpRequired ? StepUpSudoPolicy.Required : StepUpSudoPolicy.Optional));
        }

        /// <summary>
        /// Gets the bUnit test context.
        /// </summary>
        public BunitContext Context { get; }

        /// <summary>
        /// Gets the fake time provider.
        /// </summary>
        public FakeTimeProvider TimeProvider { get; }

        /// <summary>
        /// Gets the active workspace entity.
        /// </summary>
        public Workspace Workspace { get; }

        /// <summary>
        /// Gets the instance settings entity.
        /// </summary>
        public InstanceSettings InstanceSettings { get; }

        /// <summary>
        /// Gets the in-memory token store.
        /// </summary>
        public InMemoryTokenStore TokenStore { get; }

        /// <summary>
        /// Gets the stub workspace store.
        /// </summary>
        public StubWorkspaceStore WorkspaceStore { get; }

        /// <summary>
        /// Gets the stub instance settings service.
        /// </summary>
        public StubInstanceSettingsService SettingsService { get; }

        /// <summary>
        /// Gets the verifier token service under test.
        /// </summary>
        public VerifierTokenService TokenService { get; }

        /// <summary>
        /// Gets the recording audit log service.
        /// </summary>
        public RecordingAuditLogService AuditLog { get; }

        /// <inheritdoc/>
        public void Dispose() => this.Context.Dispose();
    }

    /// <summary>
    /// In-memory <see cref="IVerifierTokenStore"/> for Web tests.
    /// </summary>
    private sealed class InMemoryTokenStore : IVerifierTokenStore
    {
        /// <summary>
        /// Stored tokens keyed by identifier.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceVerifierToken> _tokens = [];

        /// <inheritdoc/>
        public ValueTask<WorkspaceVerifierToken> CreateAsync(WorkspaceVerifierToken token, CancellationToken cancellationToken = default)
        {
            WorkspaceVerifierToken copy = Clone(token);
            this._tokens[copy.Id] = copy;
            return ValueTask.FromResult(Clone(copy));
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceVerifierToken?> GetByIdAsync(Guid workspaceId, Guid tokenId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._tokens.TryGetValue(tokenId, out WorkspaceVerifierToken? t) && t.WorkspaceId == workspaceId ? Clone(t) : null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceVerifierToken?> GetByHashAsync(string tokenHashSha256, CancellationToken cancellationToken = default)
        {
            WorkspaceVerifierToken? found = this._tokens.Values.FirstOrDefault(t => string.Equals(t.TokenHashSha256, tokenHashSha256, StringComparison.Ordinal));
            return ValueTask.FromResult(found is null ? null : Clone(found));
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceVerifierToken>> ListByWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceVerifierToken>>([.. this._tokens.Values.Where(t => t.WorkspaceId == workspaceId).OrderByDescending(static t => t.CreatedAtUtc).Select(Clone)]);

        /// <inheritdoc/>
        public ValueTask TouchLastUsedAsync(Guid tokenId, DateTimeOffset lastUsedAtUtc, CancellationToken cancellationToken = default)
        {
            if (this._tokens.TryGetValue(tokenId, out WorkspaceVerifierToken? token))
            {
                token.LastUsedAtUtc = lastUsedAtUtc;
            }

            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<bool> RevokeAsync(Guid workspaceId, Guid tokenId, CancellationToken cancellationToken = default)
        {
            if (this._tokens.TryGetValue(tokenId, out WorkspaceVerifierToken? token) && token.WorkspaceId == workspaceId)
            {
                _ = this._tokens.Remove(tokenId);
                return ValueTask.FromResult(true);
            }

            return ValueTask.FromResult(false);
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceVerifierToken?> RotateAsync(Guid workspaceId, Guid tokenId, string newTokenHashSha256, DateTimeOffset? newExpiresAtUtc, CancellationToken cancellationToken = default)
        {
            if (!this._tokens.TryGetValue(tokenId, out WorkspaceVerifierToken? token) || token.ScopeLevel != VerifierTokenOwnerScope.Workspace || token.WorkspaceId != workspaceId)
            {
                return ValueTask.FromResult<WorkspaceVerifierToken?>(null);
            }

            token.TokenHashSha256 = newTokenHashSha256;
            token.ExpiresAtUtc = newExpiresAtUtc;
            token.LastUsedAtUtc = null;
            return ValueTask.FromResult<WorkspaceVerifierToken?>(Clone(token));
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceVerifierToken?> GetRootByIdAsync(Guid tokenId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceVerifierToken?>(null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceVerifierToken>> ListRootTokensAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceVerifierToken>>([]);

        /// <inheritdoc/>
        public ValueTask<bool> RevokeRootAsync(Guid tokenId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<WorkspaceVerifierToken?> RotateRootAsync(Guid tokenId, string newTokenHashSha256, DateTimeOffset? newExpiresAtUtc, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceVerifierToken?>(null);

        /// <summary>
        /// Creates a detached copy of a <see cref="WorkspaceVerifierToken"/>.
        /// </summary>
        /// <param name="source">The source entity.</param>
        /// <returns>The cloned entity.</returns>
        private static WorkspaceVerifierToken Clone(WorkspaceVerifierToken source) => new()
        {
            Id = source.Id,
            ScopeLevel = source.ScopeLevel,
            WorkspaceId = source.WorkspaceId,
            CreatedByUserId = source.CreatedByUserId,
            Name = source.Name,
            TokenHashSha256 = source.TokenHashSha256,
            ScopesJson = source.ScopesJson,
            OverlayId = source.OverlayId,
            ExpiresAtUtc = source.ExpiresAtUtc,
            CreatedAtUtc = source.CreatedAtUtc,
            LastUsedAtUtc = source.LastUsedAtUtc,
        };
    }

    /// <summary>
    /// Recording <see cref="IAuditLogService"/> for verifying audit entries without secret leakage.
    /// </summary>
    private sealed class RecordingAuditLogService : IAuditLogService
    {
        /// <summary>
        /// Gets the recorded audit entries.
        /// </summary>
        public List<WorkspaceAuditLog> Entries { get; } = [];

        /// <inheritdoc/>
        public ValueTask RecordAsync(WorkspaceAuditLog entry, CancellationToken cancellationToken = default)
        {
            this.Entries.Add(entry);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceAuditLog>> GetRecentAsync(Guid workspaceId, int count = 50, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceAuditLog>>([.. this.Entries.Where(e => e.WorkspaceId == workspaceId).Take(count)]);
    }

    /// <summary>
    /// Stub workspace session context exposing a single active workspace.
    /// </summary>
    /// <param name="workspace">The active accessible workspace.</param>
    private sealed class SingleWorkspaceSessionContext(AccessibleWorkspace workspace) : IWorkspaceSessionContext
    {
        /// <inheritdoc/>
        public Guid? ActiveWorkspaceId => workspace.Workspace.Id;

        /// <inheritdoc/>
        public AccessibleWorkspace? ActiveWorkspace => workspace;

        /// <inheritdoc/>
        public IReadOnlyList<AccessibleWorkspace> AccessibleWorkspaces => [workspace];

        /// <inheritdoc/>
        public event EventHandler? WorkspaceChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc/>
        public ValueTask InitializeAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<bool> SelectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        /// <inheritdoc/>
        public ValueTask RefreshAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Stub <see cref="IPermissionService"/> allowing or denying <see cref="BuiltInPermissionKeys.UiTokensManage"/>.
    /// </summary>
    /// <param name="allowed">Whether to allow the permission.</param>
    private sealed class StubPermissionService(bool allowed) : IPermissionService
    {
        /// <inheritdoc/>
        public ValueTask<PermissionEvaluationResult> EvaluateAsync(Guid workspaceId, PlatformUserIdentity user, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(allowed && string.Equals(permissionKey, BuiltInPermissionKeys.UiTokensManage, StringComparison.Ordinal)
                ? new PermissionEvaluationResult(true, PermissionState.Allow, "stub")
                : new PermissionEvaluationResult(false, PermissionState.Inherit, "stub"));

        /// <inheritdoc/>
        public ValueTask<bool> IsAllowedAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(allowed && string.Equals(permissionKey, BuiltInPermissionKeys.UiTokensManage, StringComparison.Ordinal));

        /// <inheritdoc/>
        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(Guid workspaceId, string permissionKey, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(Guid workspaceId, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(Guid workspaceId, PlatformUserIdentity actor, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    /// <summary>
    /// Stub <see cref="IWorkspaceStore"/> supporting reads and updates for verifier token policy tests.
    /// </summary>
    /// <param name="workspace">The workspace instance.</param>
    private sealed class StubWorkspaceStore(Workspace workspace) : IWorkspaceStore
    {
        /// <inheritdoc/>
        public ValueTask<Workspace?> GetByIdAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(workspaceId == workspace.Id ? workspace : null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Workspace>> GetByOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Workspace>> GetAllAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<Workspace>>([workspace]);

        /// <inheritdoc/>
        public ValueTask<Workspace> CreateWorkspaceAsync(Workspace workspaceToCreate, WorkspacePlatform? primaryPlatform = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<Workspace> UpdateWorkspaceAsync(Workspace updated, CancellationToken cancellationToken = default)
        {
            workspace.RequireVerifierTokenExpiry = updated.RequireVerifierTokenExpiry;
            workspace.MaxVerifierTokenLifetimeDays = updated.MaxVerifierTokenLifetimeDays;
            return ValueTask.FromResult(workspace);
        }

        /// <inheritdoc/>
        public ValueTask<bool> DeleteWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspacePlatform>> GetPlatformsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform?> GetPlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform> UpsertPlatformAsync(WorkspacePlatform platform, string? plaintextCustomClientSecret = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform> SetCustomOAuthAppAsync(Guid workspaceId, string platformId, string? clientId, string? clientSecret, Uri? redirectUri = null, bool clearClientSecret = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PlatformOAuthAppCredentials?> GetCustomOAuthAppAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<bool> RemovePlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    /// <summary>
    /// Stub <see cref="IInstanceSettingsService"/> for verifier token tests.
    /// </summary>
    /// <param name="settings">The instance settings entity.</param>
    private sealed class StubInstanceSettingsService(InstanceSettings settings) : IInstanceSettingsService
    {
        /// <summary>
        /// Gets the underlying settings object.
        /// </summary>
        public InstanceSettings Settings { get; private set; } = settings;

        /// <inheritdoc/>
        public event EventHandler<InstanceSettingsChangedEventArgs>? SettingsChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc/>
        public ValueTask<InstanceSettings> GetAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(this.Settings);

        /// <inheritdoc/>
        public ValueTask UpdateAsync(InstanceSettings updated, CancellationToken cancellationToken = default)
        {
            this.Settings = updated;
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// Stub <see cref="IMfaPolicyService"/> for step-up guard tests.
    /// </summary>
    /// <param name="settingsService">The settings service.</param>
    /// <param name="overrideStepUpPolicy">Optional explicit step-up policy override.</param>
    private sealed class StubMfaPolicyService(
        IInstanceSettingsService settingsService,
        StepUpSudoPolicy? overrideStepUpPolicy = null) : IMfaPolicyService
    {
        /// <inheritdoc/>
        public EffectiveMfaPolicy ComputeEffectivePolicy(InstanceSettings instanceSettings, Workspace? workspace = null) =>
            new(
                MfaMethodAvailability.Allowed,
                MfaMethodAvailability.Allowed,
                PanelLoginMfaRequirement.Optional,
                overrideStepUpPolicy ?? instanceSettings.StepUpSudoPolicy);

        /// <inheritdoc/>
        public async ValueTask<EffectiveMfaPolicy> GetEffectivePolicyAsync(Guid? workspaceId = null, CancellationToken cancellationToken = default) =>
            this.ComputeEffectivePolicy(await settingsService.GetAsync(cancellationToken).ConfigureAwait(false));

        /// <inheritdoc/>
        public ValueTask<EffectiveMfaPolicy> GetEffectivePolicyForUserAsync(
            PanelUser user,
            IReadOnlyList<UserLoginIdentity> identities,
            IReadOnlyCollection<string>? oidcGroupClaims = null,
            Guid? workspaceId = null,
            CancellationToken cancellationToken = default) =>
            this.GetEffectivePolicyAsync(workspaceId, cancellationToken);

        /// <inheritdoc/>
        public ValueTask<bool> IsLoginMfaRequiredAsync(
            PanelUser user,
            IReadOnlyList<UserLoginIdentity> identities,
            IReadOnlyCollection<string>? oidcGroupClaims = null,
            Guid? workspaceId = null,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }

    /// <summary>
    /// Minimal stub <see cref="IInstanceOAuthConfigService"/> for <see cref="AdminAuth"/> tests.
    /// </summary>
    private sealed class StubInstanceOAuthConfigService : IInstanceOAuthConfigService
    {
        /// <inheritdoc/>
        public ValueTask<IReadOnlyDictionary<string, PlatformOAuthAppCredentials>> GetAllAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyDictionary<string, PlatformOAuthAppCredentials>>(new Dictionary<string, PlatformOAuthAppCredentials>());

        /// <inheritdoc/>
        public ValueTask<PlatformOAuthAppCredentials?> GetAsync(string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<PlatformOAuthAppCredentials?>(null);

        /// <inheritdoc/>
        public ValueTask SetAsync(string platformId, PlatformOAuthAppCredentials credentials, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<bool> RemoveAsync(string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }

    /// <summary>
    /// Minimal stub <see cref="IExternalOidcProviderStore"/> for <see cref="AdminAuth"/> tests.
    /// </summary>
    private sealed class StubOidcProviderStore : IExternalOidcProviderStore
    {
        /// <inheritdoc/>
        public ValueTask<ExternalOidcProvider?> GetByIdAsync(Guid providerId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<ExternalOidcProvider?>(null);

        /// <inheritdoc/>
        public ValueTask<ExternalOidcProvider?> GetBySlugAsync(Guid? workspaceId, string slug, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<ExternalOidcProvider?>(null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<ExternalOidcProvider>> GetProvidersAsync(Guid? workspaceId, bool enabledOnly = false, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<ExternalOidcProvider>>([]);

        /// <inheritdoc/>
        public ValueTask<ExternalOidcProvider> UpsertAsync(ExternalOidcProvider provider, string? plaintextClientSecret = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<(bool Success, string? ClientSecret, CredentialStatus Status)> TryGetClientSecretAsync(Guid providerId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<(bool, string?, CredentialStatus)>((false, null, CredentialStatus.Active));

        /// <inheritdoc/>
        public ValueTask<bool> DeleteAsync(Guid providerId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }
}
