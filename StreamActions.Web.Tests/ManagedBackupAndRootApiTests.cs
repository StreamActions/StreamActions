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

using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Microsoft.JSInterop;
using StreamActions.Core.Auth;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Permissions;
using StreamActions.Core.Security;
using StreamActions.Core.Workspaces;
using StreamActions.Web.Components.Layout;
using StreamActions.Web.Components.Pages;
using StreamActions.Web.Endpoints;
using StreamActions.Web.Security;
using System.Diagnostics.CodeAnalysis;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.RateLimiting;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Web.Tests;

/// <summary>
/// Comprehensive Kestrel and bUnit integration tests for Wave 5 managed workspace backups,
/// root-only global instance backup endpoints, root API token cron automation endpoints,
/// <see cref="MainLayout"/> out-of-page notifications, <see cref="WorkspaceBackup"/>,
/// <see cref="AdminAuth"/> Root API Tokens, <see cref="GlobalPermissions"/> quotas, and <see cref="AdminSettings"/>.
/// </summary>
public sealed class ManagedBackupAndRootApiTests
{
    /// <summary>
    /// JSON serializer options matching minimal API camelCase serialization.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    #region WorkspaceExportEndpointsManaged

    /// <summary>
    /// Verifies the full managed workspace and global instance backup HTTP lifecycle including
    /// create (<c>202</c>), cooldown (<c>429</c>), in-flight conflict (<c>409</c>), disk/quota (<c>507</c>),
    /// range-enabled download with <c>X-Backup-Sha256</c>, sudo-guarded delete, streaming multipart import,
    /// cross-workspace step-up enforcement, and root-only global endpoints.
    /// </summary>
    [Fact]
    [Trait("Member", "MapWorkspaceExportEndpoints")]
    public async Task ManagedBackupEndpoints_EnforceAuthStepUpQuotasRangeDownloadsAndRootGlobalScope()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 9, 1, 10, 0, 0, TimeSpan.Zero));

        Guid wsAId = Guid.CreateVersion7();
        Guid wsBId = Guid.CreateVersion7();
        PanelUser owner = new() { Id = Guid.CreateVersion7(), DisplayName = "Owner" };
        PanelUser globalAdmin = new() { Id = Guid.CreateVersion7(), DisplayName = "GlobalAdmin", IsGlobalAdmin = true };
        PanelUser rootUser = new() { Id = Guid.CreateVersion7(), DisplayName = "Root", IsRoot = true, IsGlobalAdmin = true };
        Workspace wsA = CreateWorkspace(wsAId, owner.Id, "StudioA", "studio-a");
        Workspace wsB = CreateWorkspace(wsBId, Guid.CreateVersion7(), "StudioB", "studio-b");

        Dictionary<Guid, PanelUser> users = new()
        {
            [owner.Id] = owner,
            [globalAdmin.Id] = globalAdmin,
            [rootUser.Id] = rootUser,
        };
        InMemoryWorkspaceBackupService backupService = new(fakeTime);
        InMemoryPortableArchiveService archiveService = new();
        AllowBackupPermissionService permissions = new();

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseKestrel(static opt => opt.Listen(IPAddress.Loopback, 0));
        _ = builder.Services.AddAuthentication("Test")
            .AddScheme<AuthenticationSchemeOptions, MultiUserAuthHandler>("Test", null);
        _ = builder.Services.AddAuthorization(static options =>
        {
            options.AddPolicy(AuthClaims.PanelAuthenticatedPolicy, static policy =>
                _ = policy.RequireAuthenticatedUser());
            options.AddPolicy(AuthClaims.RootOnlyPolicy, static policy =>
                _ = policy.RequireAssertion(static ctx => AuthClaims.HasTrueClaim(ctx.User, AuthClaims.IsRootClaimType)));
        });
        _ = builder.Services.AddAntiforgery();
        _ = builder.Services.AddRateLimiter(static options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            _ = options.AddPolicy(RateLimitPolicyNames.WorkspaceExport, static _ => RateLimitPartition.GetNoLimiter("unlimited"));
        });
        _ = builder.Services.AddSingleton<TimeProvider>(fakeTime);
        _ = builder.Services.AddSingleton<IPanelUserStore>(new MultiPanelUserStore(users));
        _ = builder.Services.AddSingleton<IWorkspaceAccessService>(new MultiWorkspaceAccessService(wsA, wsB));
        _ = builder.Services.AddSingleton<IPermissionService>(permissions);
        _ = builder.Services.AddSingleton<IWorkspaceBackupService>(backupService);
        _ = builder.Services.AddSingleton<IWorkspacePortableArchiveService>(archiveService);
        _ = builder.Services.AddSingleton<IInstanceSettingsService>(new StubInstanceSettingsService(new InstanceSettings()));
        _ = builder.Services.AddSingleton(users);

        await using WebApplication app = builder.Build();
        _ = app.UseAuthentication();
        _ = app.UseRateLimiter();
        _ = app.UseAuthorization();
        _ = app.UseAntiforgery();
        _ = app.MapGet("/__af", (IAntiforgery antiforgery, HttpContext ctx) =>
            Results.Ok(new { token = antiforgery.GetAndStoreTokens(ctx).RequestToken }));
        _ = app.MapWorkspaceExportEndpoints();
        await app.StartAsync(ct);

        Uri baseUri = new(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single());
        CookieContainer cookies = new();
        using HttpClientHandler handler = new() { CookieContainer = cookies, AllowAutoRedirect = false, CheckCertificateRevocationList = true };
        using HttpClient client = new(handler) { BaseAddress = baseUri };

        string ownerAfToken = await FetchAntiforgeryTokenAsync(client, owner.Id, ct);

        // 1. Legacy synchronous endpoint removed -> 404.
        using HttpRequestMessage legacyReq = CreateRequest(HttpMethod.Get, "/workspace/backup/export", owner.Id);
        _ = (await client.SendAsync(legacyReq, ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // 2. Owner creates backup -> 202 Accepted; bypassCooldown ignored for non-admin.
        backupService.NextResultOverride = null;
        using HttpRequestMessage createReq = CreateJsonRequest(HttpMethod.Post, "/workspace/backup/jobs", owner.Id, ownerAfToken, new { bypassCooldown = true });
        using HttpResponseMessage createResp = await client.SendAsync(createReq, ct);
        _ = createResp.StatusCode.Should().Be(HttpStatusCode.Accepted);
        _ = backupService.LastBypassCooldown.Should().BeFalse();

        using JsonDocument createdJson = await createResp.Content.ReadFromJsonAsync<JsonDocument>(ct) ?? throw new InvalidOperationException();
        Guid wsJobId = createdJson.RootElement.GetProperty("id").GetGuid();

        // 3. AlreadyInFlight -> 409 Conflict.
        backupService.NextResultOverride = new WorkspaceBackupRequestResult(BackupJobCreateOutcome.AlreadyInFlight, ErrorMessage: "Already running");
        using HttpRequestMessage inFlightReq = CreateJsonRequest(HttpMethod.Post, "/workspace/backup/jobs", owner.Id, ownerAfToken, new { });
        _ = (await client.SendAsync(inFlightReq, ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // 4. CooldownActive -> 429 Too Many Requests with Retry-After.
        backupService.NextResultOverride = new WorkspaceBackupRequestResult(
            BackupJobCreateOutcome.CooldownActive,
            RetryAfterUtc: fakeTime.GetUtcNow().AddSeconds(120),
            ErrorMessage: "Cooldown active");
        using HttpRequestMessage cooldownReq = CreateJsonRequest(HttpMethod.Post, "/workspace/backup/jobs", owner.Id, ownerAfToken, new { });
        using HttpResponseMessage cooldownResp = await client.SendAsync(cooldownReq, ct);
        _ = cooldownResp.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        _ = cooldownResp.Headers.RetryAfter.Should().NotBeNull();

        // 5. Storage quota / disk floor -> 507 Insufficient Storage.
        backupService.NextResultOverride = new WorkspaceBackupRequestResult(
            BackupJobCreateOutcome.GlobalStorageQuotaExceeded,
            ErrorMessage: "Disk space below floor",
            RejectedForDiskSpace: true);
        using HttpRequestMessage diskReq = CreateJsonRequest(HttpMethod.Post, "/workspace/backup/jobs", owner.Id, ownerAfToken, new { });
        _ = (await client.SendAsync(diskReq, ct)).StatusCode.Should().Be(HttpStatusCode.InsufficientStorage);
        backupService.NextResultOverride = null;

        // 6. Cross-workspace Root create requires Step-Up Sudo Mode (403 un-elevated, 202 elevated).
        string rootAfToken = await FetchAntiforgeryTokenAsync(client, rootUser.Id, ct);
        cookies.Add(baseUri, new Cookie(AuthClaims.WorkspaceCookieName, wsAId.ToString("D")));
        using HttpRequestMessage crossNoSudo = CreateJsonRequest(HttpMethod.Post, "/workspace/backup/jobs", rootUser.Id, rootAfToken, new { workspaceId = wsBId, bypassCooldown = true });
        _ = (await client.SendAsync(crossNoSudo, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using HttpRequestMessage crossSudo = CreateJsonRequest(HttpMethod.Post, "/workspace/backup/jobs", rootUser.Id, rootAfToken, new { workspaceId = wsBId, bypassCooldown = true }, elevated: true);
        _ = (await client.SendAsync(crossSudo, ct)).StatusCode.Should().Be(HttpStatusCode.Accepted);
        _ = backupService.LastBypassCooldown.Should().BeTrue();
        cookies.Add(baseUri, new Cookie(AuthClaims.WorkspaceCookieName, string.Empty) { Expired = true });

        // 7. List ?scope=all denied for owner, allowed for Global Admin (excludes GlobalInstance jobs).
        WorkspaceBackupJob globalReadyJob = backupService.SeedReadyBackup(BackupArchiveScope.GlobalInstance, null, "global-bytes-0123456789");
        WorkspaceBackupJob wsReadyJob = backupService.SeedReadyBackup(BackupArchiveScope.Workspace, wsAId, "workspace-archive-payload-0123456789");

        using HttpRequestMessage ownerScopeAll = CreateRequest(HttpMethod.Get, "/workspace/backup/jobs?scope=all", owner.Id);
        _ = (await client.SendAsync(ownerScopeAll, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using HttpRequestMessage gaScopeAll = CreateRequest(HttpMethod.Get, "/workspace/backup/jobs?scope=all", globalAdmin.Id);
        using HttpResponseMessage gaScopeAllResp = await client.SendAsync(gaScopeAll, ct);
        _ = gaScopeAllResp.StatusCode.Should().Be(HttpStatusCode.OK);
        string gaBody = await gaScopeAllResp.Content.ReadAsStringAsync(ct);
        _ = gaBody.Should().Contain(wsReadyJob.Id.ToString("D")).And.NotContain(globalReadyJob.Id.ToString("D"));

        // 8. Range-enabled download returns X-Backup-Sha256 and standardized filename.
        using HttpRequestMessage dlReq = CreateRequest(HttpMethod.Get, $"/workspace/backup/jobs/{wsReadyJob.Id:D}/download", owner.Id);
        dlReq.Headers.Range = new RangeHeaderValue(0, 8);
        using HttpResponseMessage dlResp = await client.SendAsync(dlReq, ct);
        _ = dlResp.StatusCode.Should().Be(HttpStatusCode.PartialContent);
        _ = dlResp.Headers.GetValues(WorkspaceExportEndpoints.BackupSha256HeaderName).Single().Should().Be(wsReadyJob.Sha256);
        _ = dlResp.Content.Headers.ContentDisposition!.FileName.Should().StartWith($"streamactions-{wsAId:D}-").And.EndWith("Z.sabackup");
        _ = (await dlResp.Content.ReadAsStringAsync(ct)).Should().Be("workspace");

        // 9. GlobalInstance download denied for non-Root and un-elevated Root; allowed for elevated Root.
        using HttpRequestMessage globalDlGa = CreateRequest(HttpMethod.Get, $"/workspace/backup/jobs/{globalReadyJob.Id:D}/download", globalAdmin.Id, elevated: true);
        _ = (await client.SendAsync(globalDlGa, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using HttpRequestMessage globalDlRootNoSudo = CreateRequest(HttpMethod.Get, $"/workspace/backup/jobs/{globalReadyJob.Id:D}/download", rootUser.Id, elevated: false);
        _ = (await client.SendAsync(globalDlRootNoSudo, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using HttpRequestMessage globalDlRootSudo = CreateRequest(HttpMethod.Get, $"/workspace/backup/jobs/{globalReadyJob.Id:D}/download", rootUser.Id, elevated: true);
        using HttpResponseMessage globalDlResp = await client.SendAsync(globalDlRootSudo, ct);
        _ = globalDlResp.StatusCode.Should().Be(HttpStatusCode.OK);
        _ = globalDlResp.Content.Headers.ContentDisposition!.FileName.Should().StartWith("streamactions-global-").And.EndWith("Z.sabackup");

        // 10. DELETE enforces antiforgery, Step-Up Sudo, and rejects in-flight jobs.
        ownerAfToken = await FetchAntiforgeryTokenAsync(client, owner.Id, ct);
        using HttpRequestMessage delNoCsrf = CreateRequest(HttpMethod.Delete, $"/workspace/backup/jobs/{wsReadyJob.Id:D}", owner.Id, elevated: true);
        _ = (await client.SendAsync(delNoCsrf, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using HttpRequestMessage delNoSudo = CreateRequest(HttpMethod.Delete, $"/workspace/backup/jobs/{wsReadyJob.Id:D}", owner.Id, elevated: false);
        delNoSudo.Headers.Add("RequestVerificationToken", ownerAfToken);
        _ = (await client.SendAsync(delNoSudo, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using HttpRequestMessage delInFlight = CreateRequest(HttpMethod.Delete, $"/workspace/backup/jobs/{wsJobId:D}", owner.Id, elevated: true);
        delInFlight.Headers.Add("RequestVerificationToken", ownerAfToken);
        _ = (await client.SendAsync(delInFlight, ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);

        using HttpRequestMessage delOk = CreateRequest(HttpMethod.Delete, $"/workspace/backup/jobs/{wsReadyJob.Id:D}", owner.Id, elevated: true);
        delOk.Headers.Add("RequestVerificationToken", ownerAfToken);
        _ = (await client.SendAsync(delOk, ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        // 11. Streaming multipart workspace import validates header token + step-up and returns ExcludedSecrets.
        byte[] zipBytes = CreateZipBytes("manifest.json");
        using HttpRequestMessage importNoHeader = CreateMultipartRequest("/workspace/backup/import", owner.Id, afToken: null, elevated: true, zipBytes, "OverwriteExisting");
        _ = (await client.SendAsync(importNoHeader, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using HttpRequestMessage importNoSudo = CreateMultipartRequest("/workspace/backup/import", owner.Id, ownerAfToken, elevated: false, zipBytes, "OverwriteExisting");
        _ = (await client.SendAsync(importNoSudo, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using HttpRequestMessage importOk = CreateMultipartRequest("/workspace/backup/import", owner.Id, ownerAfToken, elevated: true, zipBytes, "OverwriteExisting");
        using HttpResponseMessage importResp = await client.SendAsync(importOk, ct);
        _ = importResp.StatusCode.Should().Be(HttpStatusCode.OK);
        WorkspaceArchiveImportSummary? importSummary = await importResp.Content.ReadFromJsonAsync<WorkspaceArchiveImportSummary>(_jsonOptions, ct);
        _ = importSummary.Should().NotBeNull();
        _ = importSummary!.ConflictMode.Should().Be(WorkspaceArchiveConflictMode.OverwriteExisting);
        _ = importSummary.ExcludedSecrets.Should().Contain(static item => item.Identifier == "webhook_token");

        // 12. Root-only global instance endpoints deny Global Admin (403) and un-elevated Root (403), allow elevated Root.
        string gaAfToken = await FetchAntiforgeryTokenAsync(client, globalAdmin.Id, ct);
        using HttpRequestMessage globalCreateGa = CreateJsonRequest(HttpMethod.Post, "/admin/backup/global/jobs", globalAdmin.Id, gaAfToken, new { includeAllWorkspaces = true }, elevated: true);
        _ = (await client.SendAsync(globalCreateGa, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using HttpRequestMessage globalListRootNoSudo = CreateRequest(HttpMethod.Get, "/admin/backup/global/jobs", rootUser.Id, elevated: false);
        _ = (await client.SendAsync(globalListRootNoSudo, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        rootAfToken = await FetchAntiforgeryTokenAsync(client, rootUser.Id, ct);
        using HttpRequestMessage globalCreateRoot = CreateJsonRequest(HttpMethod.Post, "/admin/backup/global/jobs", rootUser.Id, rootAfToken, new { includeAllWorkspaces = true }, elevated: true);
        _ = (await client.SendAsync(globalCreateRoot, ct)).StatusCode.Should().Be(HttpStatusCode.Accepted);

        using HttpRequestMessage globalListRoot = CreateRequest(HttpMethod.Get, "/admin/backup/global/jobs", rootUser.Id, elevated: true);
        _ = (await client.SendAsync(globalListRoot, ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        using HttpRequestMessage globalImportRoot = CreateMultipartRequest("/admin/backup/global/import", rootUser.Id, rootAfToken, elevated: true, zipBytes, "SkipExisting");
        _ = (await client.SendAsync(globalImportRoot, ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    #endregion

    #region RootBackupApiEndpoints

    /// <summary>
    /// Verifies Root PAT cron-automation endpoints: token isolation between <c>sa_rt_</c> and <c>sa_vt_</c>,
    /// paged workspace listing rejecting <c>pageSize=-1</c>, mega backup triggering with <c>bypassCooldown</c> disallowed,
    /// status polling with <c>Retry-After</c>, download with <c>X-Backup-Sha256</c>, delete, and rate limiting.
    /// </summary>
    [Fact]
    [Trait("Member", "MapRootBackupApiEndpoints")]
    public async Task RootBackupApiEndpoints_EnforcePatIsolationPagingNoCooldownBypassRetryAfterAndRateLimiting()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero));
        Guid ws1Id = Guid.CreateVersion7();
        Guid ws2Id = Guid.CreateVersion7();
        Workspace ws1 = CreateWorkspace(ws1Id, Guid.CreateVersion7(), "AlphaChannel", "alpha");
        Workspace ws2 = CreateWorkspace(ws2Id, Guid.CreateVersion7(), "BetaChannel", "beta");

        InMemoryTokenStore tokenStore = new();
        InMemoryWorkspaceStore workspaceStore = new([ws1, ws2]);
        StubInstanceSettingsService settingsService = new(new InstanceSettings());
        VerifierTokenService tokenService = new(tokenStore, workspaceStore, settingsService, fakeTime);
        InMemoryWorkspaceBackupService backupService = new(fakeTime);

        VerifierTokenCreationResult workspaceToken = await tokenService.CreateTokenAsync(
            new CreateVerifierTokenRequest(ws1Id, "WsToken", [VerifierTokenScopes.ApiCommandsRead]),
            ct);
        RootVerifierTokenCreationResult rootReadToken = await tokenService.CreateRootTokenAsync(
            new CreateRootVerifierTokenRequest("Cron Reader", [VerifierTokenScopes.RootWorkspacesRead, VerifierTokenScopes.RootBackupsRead]),
            ct);
        RootVerifierTokenCreationResult rootWriteToken = await tokenService.CreateRootTokenAsync(
            new CreateRootVerifierTokenRequest("Cron Writer", [VerifierTokenScopes.RootBackupsRead, VerifierTokenScopes.RootBackupsWrite]),
            ct);

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseKestrel(static opt => opt.Listen(IPAddress.Loopback, 0));
        _ = builder.Services.AddRateLimiter(static options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            _ = options.AddPolicy(RateLimitPolicyNames.ApiRootBackupsRead, static _ =>
                RateLimitPartition.GetFixedWindowLimiter("read", static _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 30,
                    Window = TimeSpan.FromMinutes(1),
                }));
            _ = options.AddPolicy(RateLimitPolicyNames.ApiRootBackupsWrite, static _ =>
                RateLimitPartition.GetFixedWindowLimiter("write", static _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 4,
                    Window = TimeSpan.FromMinutes(1),
                }));
        });
        _ = builder.Services.AddSingleton<TimeProvider>(fakeTime);
        _ = builder.Services.AddSingleton<IVerifierTokenService>(tokenService);
        _ = builder.Services.AddSingleton<IWorkspaceStore>(workspaceStore);
        _ = builder.Services.AddSingleton<IWorkspaceBackupService>(backupService);

        await using WebApplication app = builder.Build();
        _ = app.UseRateLimiter();
        _ = app.MapRootBackupApiEndpoints();
        _ = app.MapGet("/api/v1/test-ws/{workspaceId:guid}", async (HttpContext ctx, Guid workspaceId) =>
        {
            VerifierTokenAuthResult res = await VerifierTokenEndpointAuth
                .AuthenticateAsync(ctx, workspaceId, VerifierTokenScopes.ApiCommandsRead, cancellationToken: ctx.RequestAborted)
                .ConfigureAwait(false);
            return res.IsAuthenticated ? Results.Ok() : res.FailureResult!;
        });
        await app.StartAsync(ct);

        Uri baseUri = new(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single());
        using HttpClient client = new() { BaseAddress = baseUri };

        // 1. Workspace token rejected on Root API; Root token rejected on workspace API.
        using HttpRequestMessage wsOnRoot = new(HttpMethod.Get, "/api/v1/root/workspaces");
        wsOnRoot.Headers.Authorization = new AuthenticationHeaderValue("Bearer", workspaceToken.RawToken);
        _ = (await client.SendAsync(wsOnRoot, ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using HttpRequestMessage rootOnWs = new(HttpMethod.Get, $"/api/v1/test-ws/{ws1Id:D}");
        rootOnWs.Headers.Authorization = new AuthenticationHeaderValue("Bearer", rootReadToken.RawToken);
        _ = (await client.SendAsync(rootOnWs, ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 2. Workspaces paged list + search + rejects pageSize=-1 / 0 / 101.
        using HttpRequestMessage badPageSize = new(HttpMethod.Get, "/api/v1/root/workspaces?pageSize=-1");
        badPageSize.Headers.Add(VerifierTokenEndpointAuth.TokenHeaderName, rootReadToken.RawToken);
        _ = (await client.SendAsync(badPageSize, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using HttpRequestMessage listWs = new(HttpMethod.Get, "/api/v1/root/workspaces?page=1&pageSize=1&search=Alpha");
        listWs.Headers.Authorization = new AuthenticationHeaderValue("Bearer", rootReadToken.RawToken);
        using HttpResponseMessage listWsResp = await client.SendAsync(listWs, ct);
        _ = listWsResp.StatusCode.Should().Be(HttpStatusCode.OK);
        PagedResult<RootBackupApiEndpoints.RootWorkspaceDto>? pagedWs =
            await listWsResp.Content.ReadFromJsonAsync<PagedResult<RootBackupApiEndpoints.RootWorkspaceDto>>(_jsonOptions, ct);
        _ = pagedWs!.Items.Should().ContainSingle().Which.Slug.Should().Be("alpha");

        // 3. Read-only token denied write route -> 403.
        using HttpRequestMessage readOnWrite = new(HttpMethod.Post, "/api/v1/root/backups/global/jobs");
        readOnWrite.Headers.Authorization = new AuthenticationHeaderValue("Bearer", rootReadToken.RawToken);
        _ = (await client.SendAsync(readOnWrite, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 4. Write token triggers mega backup -> 202 + Location + attributed to Root API Token.
        using HttpRequestMessage megaReq = new(HttpMethod.Post, "/api/v1/root/backups/global/jobs");
        megaReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", rootWriteToken.RawToken);
        megaReq.Content = JsonContent.Create(new { includeAllWorkspaces = true });
        using HttpResponseMessage megaResp = await client.SendAsync(megaReq, ct);
        _ = megaResp.StatusCode.Should().Be(HttpStatusCode.Accepted);
        _ = megaResp.Headers.Location.Should().NotBeNull();
        using JsonDocument megaJson = await megaResp.Content.ReadFromJsonAsync<JsonDocument>(ct) ?? throw new InvalidOperationException();
        Guid megaJobId = megaJson.RootElement.GetProperty("jobId").GetGuid();
        WorkspaceBackupJob megaJob = (await backupService.GetJobAsync(megaJobId, ct))!;
        _ = megaJob.InitiatedByUserId.Should().BeNull();
        _ = megaJob.InitiatedByDisplayName.Should().Be("Root API Token: Cron Writer");

        // 5. Workspace backup forces bypassCooldown = false and isPersonalAccessToken = true.
        using HttpRequestMessage wsJobReq = new(HttpMethod.Post, $"/api/v1/root/workspaces/{ws1Id:D}/backups/jobs");
        wsJobReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", rootWriteToken.RawToken);
        wsJobReq.Content = JsonContent.Create(new { bypassCooldown = true, includeMediaAssets = false });
        using HttpResponseMessage wsJobResp = await client.SendAsync(wsJobReq, ct);
        _ = wsJobResp.StatusCode.Should().Be(HttpStatusCode.Accepted);
        _ = backupService.LastBypassCooldown.Should().BeFalse();
        _ = backupService.LastIsPersonalAccessToken.Should().BeTrue();

        // 6. Status polling emits Retry-After while Queued/Running.
        using HttpRequestMessage pollReq = new(HttpMethod.Get, $"/api/v1/root/backups/jobs/{megaJobId:D}");
        pollReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", rootReadToken.RawToken);
        using HttpResponseMessage pollResp = await client.SendAsync(pollReq, ct);
        _ = pollResp.StatusCode.Should().Be(HttpStatusCode.OK);
        _ = pollResp.Headers.RetryAfter.Should().NotBeNull();

        // 7. Job list rejects pageSize=-1.
        using HttpRequestMessage badJobsPage = new(HttpMethod.Get, "/api/v1/root/backups/jobs?pageSize=-1");
        badJobsPage.Headers.Authorization = new AuthenticationHeaderValue("Bearer", rootReadToken.RawToken);
        _ = (await client.SendAsync(badJobsPage, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 8. Ready job download returns X-Backup-Sha256 and DELETE removes staged artifact.
        WorkspaceBackupJob readyJob = backupService.SeedReadyBackup(BackupArchiveScope.GlobalInstance, null, "cron-global-archive");
        using HttpRequestMessage dlReq = new(HttpMethod.Get, $"/api/v1/root/backups/jobs/{readyJob.Id:D}/download");
        dlReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", rootReadToken.RawToken);
        using HttpResponseMessage dlResp = await client.SendAsync(dlReq, ct);
        _ = dlResp.StatusCode.Should().Be(HttpStatusCode.OK);
        _ = dlResp.Headers.GetValues(WorkspaceExportEndpoints.BackupSha256HeaderName).Single().Should().Be(readyJob.Sha256);

        using HttpRequestMessage delReq = new(HttpMethod.Delete, $"/api/v1/root/backups/jobs/{readyJob.Id:D}");
        delReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", rootWriteToken.RawToken);
        _ = (await client.SendAsync(delReq, ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        // 9. Rate limiting returns 429 after exceeding permit limit (4 writes/min were already consumed above).
        using HttpRequestMessage extraWrite = new(HttpMethod.Post, "/api/v1/root/backups/global/jobs");
        extraWrite.Headers.Authorization = new AuthenticationHeaderValue("Bearer", rootWriteToken.RawToken);
        _ = (await client.SendAsync(extraWrite, ct)).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    #endregion

    #region WorkspaceBackupComponent

    /// <summary>
    /// Verifies scope tabs, live progress bar updates, auto-download JS invocation + fallback button,
    /// Root Global Instance tab, and Post-Restore Secret Re-Entry Checklist with safe server-derived links.
    /// </summary>
    [Fact]
    [Trait("Member", "WorkspaceBackup")]
    public async Task WorkspaceBackup_ShowsScopeTabsLiveProgressAutoDownloadAndChecklist()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 9, 1, 14, 0, 0, TimeSpan.Zero));
        Guid wsId = Guid.CreateVersion7();
        PanelUser rootUser = new() { Id = Guid.CreateVersion7(), DisplayName = "RootOp", IsRoot = true, IsGlobalAdmin = true };
        Workspace ws = CreateWorkspace(wsId, rootUser.Id, "MainStudio", "main-studio");
        AccessibleWorkspace accessible = new(ws, IsOwner: true, [], WorkspaceSessionAuthStatus.Ready);
        InMemoryWorkspaceBackupService backupService = new(fakeTime);
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        InMemoryPortableArchiveService archiveService = new();
        InMemorySecretVault secretVault = new();

        using BunitContext ctx = new();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ = ctx.AddAuthorization().SetAuthorized(rootUser.DisplayName).SetPolicies(AuthClaims.PanelAuthenticatedPolicy);
        ClaimsPrincipal elevatedRoot = AuthClaims.BuildClaimsPrincipal(
            rootUser,
            mfaElevatedUntilUtc: fakeTime.GetUtcNow().AddMinutes(10));
        _ = ctx.Services.AddSingleton<AuthenticationStateProvider>(new FixedAuthStateProvider(elevatedRoot));
        _ = ctx.Services.AddSingleton<TimeProvider>(fakeTime);
        _ = ctx.Services.AddSingleton<IWorkspaceSessionContext>(new SingleWorkspaceSessionContext(accessible));
        _ = ctx.Services.AddSingleton<IWorkspaceStore>(new InMemoryWorkspaceStore([ws]));
        _ = ctx.Services.AddSingleton<IWorkspaceBackupService>(backupService);
        _ = ctx.Services.AddSingleton<IWorkspacePortableArchiveService>(archiveService);
        _ = ctx.Services.AddSingleton<ISecretVault>(secretVault);
        _ = ctx.Services.AddSingleton<IEventBus>(eventBus);
        _ = ctx.Services.AddSingleton<IInstanceSettingsService>(new StubInstanceSettingsService(new InstanceSettings { StepUpSudoPolicy = StepUpSudoPolicy.Required }));
        _ = ctx.Services.AddSingleton<IMfaPolicyService>(new ConfigurableMfaPolicyService(StepUpSudoPolicy.Required));

        IRenderedComponent<WorkspaceBackup> cut = ctx.Render<WorkspaceBackup>();

        cut.WaitForAssertion(() =>
        {
            _ = cut.Find("[data-backup-secret-notice='true']").TextContent.Should().Contain("exec backup-root-key");
            _ = cut.Find("[data-backup-tab='active-workspace']").Should().NotBeNull();
            _ = cut.Find("[data-backup-tab='all-workspaces']").Should().NotBeNull();
            _ = cut.Find("[data-backup-tab='global-instance']").Should().NotBeNull();
            _ = cut.FindAll("[style]").Should().BeEmpty();
        });

        // Trigger backup job and simulate live progress -> Ready event.
        await cut.Find("[data-backup-create-button='true']").ClickAsync();
        WorkspaceBackupJob createdJob = backupService.Jobs.Values.Single();

        await eventBus.PublishAsync(
            new WorkspaceBackupUpdatedEvent(
                createdJob.Id,
                BackupArchiveScope.Workspace,
                wsId,
                WorkspaceBackupJobStatus.Running,
                45,
                "packaging_media",
                null,
                null,
                null,
                fakeTime.GetUtcNow()),
            ct);

        cut.WaitForAssertion(() =>
        {
            _ = cut.Find($"[data-backup-progress-bar='{createdJob.Id:D}']").GetAttribute("value").Should().Be("45");
            _ = cut.Find($"[data-backup-progress-stage='{createdJob.Id:D}']").TextContent.Should().Contain("Packaging media assets");
        });

        await eventBus.PublishAsync(
            new WorkspaceBackupUpdatedEvent(
                createdJob.Id,
                BackupArchiveScope.Workspace,
                wsId,
                WorkspaceBackupJobStatus.Ready,
                100,
                "ready",
                $"streamactions-{wsId:D}-20260901-140000Z.sabackup",
                1024,
                null,
                fakeTime.GetUtcNow()),
            ct);

        cut.WaitForAssertion(() =>
        {
            _ = cut.Find($"[data-backup-auto-download-fallback='{createdJob.Id:D}']").Should().NotBeNull();
            _ = ctx.JSInterop.Invocations.Should().Contain(static i => i.Identifier == "streamActionsBackup.triggerDownload");
        });

        // Upload & restore archive returning ExcludedSecrets with unsafe SafeContextJson URL (must be ignored!).
        byte[] zip = CreateZipBytes("manifest.json");
        IRenderedComponent<InputFile> inputFile = cut.FindComponent<InputFile>();
        await cut.InvokeAsync(() => inputFile.UploadFiles(InputFileContent.CreateFromBinary(zip, "restore.sabackup", contentType: "application/zip")));
        await cut.Find("[data-backup-restore-submit='true']").ClickAsync();

        cut.WaitForAssertion(() =>
        {
            _ = cut.Find("[data-backup-checklist-group='PlatformOAuthToken']").Should().NotBeNull();
            _ = cut.Find("[data-backup-checklist-link='PlatformOAuthToken']").GetAttribute("href").Should().Be("/workspace/platforms");
            _ = cut.Markup.Should().NotContain("https://evil.example");
        });

        await cut.Find("[data-backup-mark-reviewed='twitch']").ClickAsync();
        cut.WaitForAssertion(() => _ = cut.Find("[data-backup-secret-saved='twitch']").TextContent.Should().Contain("Reviewed"));

        // Switch to Global Instance tab and verify Include all workspaces checkbox toggles nested options.
        await cut.Find("[data-backup-tab='global-instance']").ClickAsync();
        cut.WaitForAssertion(() =>
        {
            _ = cut.Find("[data-backup-include-all-workspaces='true']").Should().NotBeNull();
            _ = cut.FindAll("[data-backup-include-media='true']").Should().BeEmpty();
        });
        await cut.Find("[data-backup-include-all-workspaces='true']").ChangeAsync(true);
        _ = cut.Find("[data-backup-include-media='true']").Should().NotBeNull();
    }

    /// <summary>
    /// Verifies that non-Root Global Admins cannot see the Global Instance tab.
    /// </summary>
    [Fact]
    [Trait("Member", "WorkspaceBackup")]
    public void WorkspaceBackup_GlobalAdmin_SeesAllWorkspacesButNotGlobalInstanceTab()
    {
        PanelUser gaUser = new() { Id = Guid.CreateVersion7(), DisplayName = "GlobalAdmin", IsRoot = false, IsGlobalAdmin = true };
        Workspace ws = CreateWorkspace(Guid.CreateVersion7(), gaUser.Id, "GAStudio", "ga-studio");
        AccessibleWorkspace accessible = new(ws, IsOwner: true, [], WorkspaceSessionAuthStatus.Ready);

        using BunitContext ctx = new();
        _ = ctx.AddAuthorization().SetAuthorized(gaUser.DisplayName).SetPolicies(AuthClaims.PanelAuthenticatedPolicy);
        _ = ctx.Services.AddSingleton<AuthenticationStateProvider>(new FixedAuthStateProvider(AuthClaims.BuildClaimsPrincipal(gaUser)));
        _ = ctx.Services.AddSingleton<TimeProvider>(TimeProvider.System);
        _ = ctx.Services.AddSingleton<IWorkspaceSessionContext>(new SingleWorkspaceSessionContext(accessible));
        _ = ctx.Services.AddSingleton<IWorkspaceBackupService>(new InMemoryWorkspaceBackupService(TimeProvider.System));
        _ = ctx.Services.AddSingleton<IInstanceSettingsService>(new StubInstanceSettingsService(new InstanceSettings()));
        _ = ctx.Services.AddSingleton<IMfaPolicyService>(new ConfigurableMfaPolicyService(StepUpSudoPolicy.Optional));

        IRenderedComponent<WorkspaceBackup> cut = ctx.Render<WorkspaceBackup>();
        _ = cut.Find("[data-backup-tab='all-workspaces']").Should().NotBeNull();
        _ = cut.FindAll("[data-backup-tab='global-instance']").Should().BeEmpty();
    }

    #endregion

    #region MainLayoutBackupBanner

    /// <summary>
    /// Verifies that <see cref="MainLayout"/> displays an out-of-page per-user backup notification banner
    /// when a matching user's backup finishes outside <c>/workspace/backup</c>, hides it for other users
    /// and while on <c>/workspace/backup</c>, and supports dismissal.
    /// </summary>
    [Fact]
    [Trait("Member", "MainLayout")]
    public async Task MainLayout_BackupNotificationBanner_ShowsOnlyForInitiatingUserOutsideBackupPage()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 9, 1, 16, 0, 0, TimeSpan.Zero));
        PanelUser userA = new() { Id = Guid.CreateVersion7(), DisplayName = "UserA" };
        PanelUser userB = new() { Id = Guid.CreateVersion7(), DisplayName = "UserB" };
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        InMemoryWorkspaceBackupService backupService = new(fakeTime);
        WorkspaceBackupJob jobA = backupService.SeedReadyBackup(BackupArchiveScope.Workspace, Guid.CreateVersion7(), "data-a", userA.Id);
        WorkspaceBackupJob jobB = backupService.SeedReadyBackup(BackupArchiveScope.Workspace, Guid.CreateVersion7(), "data-b", userB.Id);

        using BunitContext ctx = new();
        _ = ctx.AddAuthorization().SetAuthorized(userA.DisplayName).SetPolicies(AuthClaims.PanelAuthenticatedPolicy);
        _ = ctx.Services.AddSingleton<AuthenticationStateProvider>(new FixedAuthStateProvider(AuthClaims.BuildClaimsPrincipal(userA)));
        _ = ctx.Services.AddSingleton<IWorkspaceSessionContext>(new SingleWorkspaceSessionContext(null));
        _ = ctx.Services.AddSingleton<IInstanceSettingsService>(new StubInstanceSettingsService(new InstanceSettings()));
        _ = ctx.Services.AddSingleton<IEventBus>(eventBus);
        _ = ctx.Services.AddSingleton<IWorkspaceBackupService>(backupService);

        NavigationManager nav = ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("/commands");

        IRenderedComponent<MainLayout> layout = ctx.Render<MainLayout>();

        // Publish event for user B -> must remain hidden for user A.
        await eventBus.PublishAsync(
            new WorkspaceBackupUpdatedEvent(jobB.Id, jobB.Scope, jobB.WorkspaceId, WorkspaceBackupJobStatus.Ready, 100, "ready", jobB.FileName, 10, null, fakeTime.GetUtcNow()),
            ct);
        _ = layout.FindAll($"[data-backup-notification-banner='{jobB.Id:D}']").Should().BeEmpty();

        // Publish event for user A -> banner appears with direct download link.
        await eventBus.PublishAsync(
            new WorkspaceBackupUpdatedEvent(jobA.Id, jobA.Scope, jobA.WorkspaceId, WorkspaceBackupJobStatus.Ready, 100, "ready", jobA.FileName, 10, null, fakeTime.GetUtcNow()),
            ct);

        layout.WaitForAssertion(() =>
        {
            _ = layout.Find($"[data-backup-notification-banner='{jobA.Id:D}']").Should().NotBeNull();
            _ = layout.Find($"[data-backup-notification-download='{jobA.Id:D}']").GetAttribute("href")
                .Should().Be($"/workspace/backup/jobs/{jobA.Id:D}/download");
        });

        // Navigating to /workspace/backup hides the banner.
        nav.NavigateTo("/workspace/backup");
        layout.WaitForAssertion(() => _ = layout.FindAll($"[data-backup-notification-banner='{jobA.Id:D}']").Should().BeEmpty());

        // Returning to another page shows it again, and Dismiss removes it.
        nav.NavigateTo("/commands");
        layout.WaitForAssertion(() => _ = layout.Find($"[data-backup-notification-banner='{jobA.Id:D}']").Should().NotBeNull());
        await layout.Find($"[data-backup-notification-dismiss='{jobA.Id:D}']").ClickAsync();
        _ = layout.FindAll($"[data-backup-notification-banner='{jobA.Id:D}']").Should().BeEmpty();
    }

    #endregion

    #region AdminAuthRootTokens

    /// <summary>
    /// Verifies that <see cref="AdminAuth"/> shows the Root API Tokens section strictly to Root operators,
    /// hides it from Global Admins, and supports create, rotate, and revoke of <c>sa_rt_...</c> tokens.
    /// </summary>
    [Fact]
    [Trait("Member", "AdminAuth")]
    public async Task AdminAuth_RootApiTokens_VisibleOnlyToRoot_AndSupportsCreateRotateRevoke()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 9, 1, 18, 0, 0, TimeSpan.Zero));
        InMemoryTokenStore tokenStore = new();
        StubInstanceSettingsService settingsService = new(new InstanceSettings { StepUpSudoPolicy = StepUpSudoPolicy.Optional });
        VerifierTokenService tokenService = new(tokenStore, new InMemoryWorkspaceStore([]), settingsService, fakeTime);

        // Global Admin cannot see Root API Tokens.
        using (BunitContext gaCtx = new())
        {
            PanelUser ga = new() { Id = Guid.CreateVersion7(), DisplayName = "GA", IsRoot = false, IsGlobalAdmin = true };
            _ = gaCtx.AddAuthorization().SetAuthorized("GA").SetPolicies(AuthClaims.RootOrGlobalAdminPolicy);
            _ = gaCtx.Services.AddSingleton<AuthenticationStateProvider>(new FixedAuthStateProvider(AuthClaims.BuildClaimsPrincipal(ga)));
            _ = gaCtx.Services.AddSingleton<IInstanceSettingsService>(settingsService);
            _ = gaCtx.Services.AddSingleton<IInstanceOAuthConfigService>(new StubInstanceOAuthConfigService());
            _ = gaCtx.Services.AddSingleton<IExternalOidcProviderStore>(new StubOidcProviderStore());
            _ = gaCtx.Services.AddSingleton<IMfaPolicyService>(new ConfigurableMfaPolicyService(StepUpSudoPolicy.Optional));
            _ = gaCtx.Services.AddSingleton<IVerifierTokenService>(tokenService);
            _ = gaCtx.Services.AddSingleton<TimeProvider>(fakeTime);

            IRenderedComponent<AdminAuth> gaCut = gaCtx.Render<AdminAuth>();
            _ = gaCut.FindAll("[data-admin-root-tokens-section='true']").Should().BeEmpty();
        }

        // Root creates, rotates, and revokes a Root API token.
        using BunitContext rootCtx = new();
        PanelUser root = new() { Id = Guid.CreateVersion7(), DisplayName = "Root", IsRoot = true, IsGlobalAdmin = true };
        _ = rootCtx.AddAuthorization().SetAuthorized("Root").SetPolicies(AuthClaims.RootOrGlobalAdminPolicy);
        _ = rootCtx.Services.AddSingleton<AuthenticationStateProvider>(new FixedAuthStateProvider(AuthClaims.BuildClaimsPrincipal(root)));
        _ = rootCtx.Services.AddSingleton<IInstanceSettingsService>(settingsService);
        _ = rootCtx.Services.AddSingleton<IInstanceOAuthConfigService>(new StubInstanceOAuthConfigService());
        _ = rootCtx.Services.AddSingleton<IExternalOidcProviderStore>(new StubOidcProviderStore());
        _ = rootCtx.Services.AddSingleton<IMfaPolicyService>(new ConfigurableMfaPolicyService(StepUpSudoPolicy.Optional));
        _ = rootCtx.Services.AddSingleton<IVerifierTokenService>(tokenService);
        _ = rootCtx.Services.AddSingleton<TimeProvider>(fakeTime);

        IRenderedComponent<AdminAuth> cut = rootCtx.Render<AdminAuth>();
        _ = cut.Find("[data-admin-root-tokens-section='true']").Should().NotBeNull();

        await cut.Find("[data-root-token-name-input='true']").ChangeAsync("Nightly Cron");
        await cut.Find($"[data-root-token-scope='{VerifierTokenScopes.RootBackupsRead}']").ChangeAsync(true);
        await cut.Find("[data-root-token-create-submit='true']").ClickAsync();

        string rawToken = cut.Find("[data-root-token-reveal-value='true']").TextContent.Trim();
        _ = rawToken.Should().StartWith("sa_rt_");
        RootVerifierTokenSummary created = (await tokenService.ListRootTokensAsync(ct)).Should().ContainSingle().Subject;

        await cut.Find($"[data-root-token-rotate='{created.Id:D}']").ClickAsync();
        string rotatedRaw = cut.Find("[data-root-token-reveal-value='true']").TextContent.Trim();
        _ = rotatedRaw.Should().StartWith("sa_rt_").And.NotBe(rawToken);

        await cut.Find($"[data-root-token-revoke='{created.Id:D}']").ClickAsync();
        _ = (await tokenService.ListRootTokensAsync(ct)).Should().BeEmpty();
    }

    #endregion

    #region GlobalPermissionsAndAdminSettings

    /// <summary>
    /// Verifies that <see cref="GlobalPermissions"/> persists the 6 backup and key-value Tier-1 quotas.
    /// </summary>
    [Fact]
    [Trait("Member", "GlobalPermissions")]
    public async Task GlobalPermissions_PersistsBackupAndKeyValueTier1Quotas()
    {
        PermissionGroup group = new()
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = null,
            Name = PermissionCategories.DefaultWorkspacePlanGroupName,
        };
        InMemoryPermissionStore permStore = new(group);

        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        using BunitContext ctx = new();
        _ = ctx.AddAuthorization().SetAuthorized("Root").SetPolicies(AuthClaims.RootOrGlobalAdminPolicy);
        _ = ctx.Services.AddSingleton<IPermissionStore>(permStore);
        _ = ctx.Services.AddSingleton<IPermissionService>(new AllowBackupPermissionService());
        _ = ctx.Services.AddSingleton<IPermissionRegistry>(new EmptyPermissionRegistry());
        _ = ctx.Services.AddSingleton<IEventBus>(eventBus);
        _ = ctx.Services.AddSingleton<IInstanceSettingsService>(new StubInstanceSettingsService(new InstanceSettings()));

        IRenderedComponent<GlobalPermissions> cut = ctx.Render<GlobalPermissions>();
        await cut.Find($"[data-group-edit='{group.Id}']").ClickAsync();
        await cut.Find("[data-quota-backup-cooldown-min='true']").ChangeAsync("15");
        await cut.Find("[data-quota-max-ready-backups='true']").ChangeAsync("5");
        await cut.Find("[data-quota-max-backup-storage-mib='true']").ChangeAsync("1024");
        await cut.Find("[data-quota-backup-retention-hours='true']").ChangeAsync("48");
        await cut.Find("[data-quota-max-kv-entries='true']").ChangeAsync("20000");
        await cut.Find("[data-quota-max-kv-kib='true']").ChangeAsync("512");
        await cut.Find("[data-save-permissions='true']").ClickAsync();

        _ = permStore.Group.WorkspaceBackupCooldownMinutes.Should().Be(15);
        _ = permStore.Group.MaxReadyBackupsPerWorkspace.Should().Be(5);
        _ = permStore.Group.MaxWorkspaceBackupStorageBytes.Should().Be(1024L * 1024L * 1024L);
        _ = permStore.Group.WorkspaceBackupRetentionHours.Should().Be(48);
        _ = permStore.Group.MaxKeyValueEntries.Should().Be(20000);
        _ = permStore.Group.MaxKeyValueBytes.Should().Be(512 * 1024);
    }

    /// <summary>
    /// Verifies that <see cref="AdminSettings"/> validates and persists the 6 global backup and audit retention settings.
    /// </summary>
    [Fact]
    [Trait("Member", "AdminSettings")]
    public async Task AdminSettings_PersistsGlobalBackupAndAuditRetentionSettings()
    {
        StubInstanceSettingsService settingsService = new(new InstanceSettings { StepUpSudoPolicy = StepUpSudoPolicy.Optional });
        using BunitContext ctx = new();
        _ = ctx.AddAuthorization().SetAuthorized("Root").SetPolicies(AuthClaims.RootOrGlobalAdminPolicy);
        _ = ctx.Services.AddSingleton<IInstanceSettingsService>(settingsService);
        _ = ctx.Services.AddSingleton<IMfaPolicyService>(new ConfigurableMfaPolicyService(StepUpSudoPolicy.Optional));
        _ = ctx.Services.AddSingleton<TimeProvider>(TimeProvider.System);

        IRenderedComponent<AdminSettings> cut = ctx.Render<AdminSettings>();
        await cut.Find("[data-admin-max-concurrent-backups='true']").ChangeAsync("4");
        await cut.Find("[data-admin-max-queued-backups='true']").ChangeAsync("32");
        await cut.Find("[data-admin-max-global-backup-storage-mib='true']").ChangeAsync("8192");
        await cut.Find("[data-admin-backup-job-timeout-minutes='true']").ChangeAsync("25");
        await cut.Find("[data-admin-max-db-backup-storage-mib='true']").ChangeAsync("1024");
        await cut.Find("[data-admin-audit-log-retention-days='true']").ChangeAsync("180");
        await cut.Find("[data-admin-save-backup-retention='true']").ClickAsync();

        _ = settingsService.Settings.MaxConcurrentGlobalBackups.Should().Be(4);
        _ = settingsService.Settings.MaxQueuedGlobalBackups.Should().Be(32);
        _ = settingsService.Settings.MaxGlobalBackupStorageBytes.Should().Be(8192L * 1024L * 1024L);
        _ = settingsService.Settings.WorkspaceBackupJobTimeoutMinutes.Should().Be(25);
        _ = settingsService.Settings.MaxDatabaseBackupStorageBytes.Should().Be(1024L * 1024L * 1024L);
        _ = settingsService.Settings.AuditLogRetentionDays.Should().Be(180);
    }

    #endregion

    /// <summary>
    /// Creates a sample workspace entity.
    /// </summary>
    /// <param name="id">Workspace identifier.</param>
    /// <param name="ownerUserId">Owner user identifier.</param>
    /// <param name="name">Display name.</param>
    /// <param name="slug">URL slug.</param>
    /// <returns>The created <see cref="Workspace"/>.</returns>
    private static Workspace CreateWorkspace(Guid id, Guid ownerUserId, string name, string slug) => new()
    {
        Id = id,
        OwnerUserId = ownerUserId,
        Name = name,
        Slug = slug,
        PrimaryPlatformId = "twitch",
        BotCulture = "en-US",
        TimeZoneId = "UTC",
        CreatedAtUtc = new DateTimeOffset(2026, 8, 1, 0, 0, 0, TimeSpan.Zero),
    };

    /// <summary>
    /// Fetches an antiforgery request token bound to <paramref name="userId"/> and stores the associated cookie in the client's container.
    /// </summary>
    /// <param name="client">HTTP client.</param>
    /// <param name="userId">Simulated panel user identifier.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The request verification token string.</returns>
    private static async Task<string> FetchAntiforgeryTokenAsync(HttpClient client, Guid userId, CancellationToken ct)
    {
        using HttpRequestMessage req = CreateRequest(HttpMethod.Get, "/__af", userId);
        using HttpResponseMessage resp = await client.SendAsync(req, ct).ConfigureAwait(false);
        _ = resp.EnsureSuccessStatusCode();
        using JsonDocument doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        return doc.RootElement.GetProperty("token").GetString()!;
    }

    /// <summary>
    /// Creates an HTTP request carrying test identity headers.
    /// </summary>
    /// <param name="method">HTTP method.</param>
    /// <param name="path">Relative path.</param>
    /// <param name="userId">Simulated panel user identifier.</param>
    /// <param name="elevated">Whether to include an active step-up elevation claim.</param>
    /// <returns>The configured <see cref="HttpRequestMessage"/>.</returns>
    private static HttpRequestMessage CreateRequest(HttpMethod method, string path, Guid userId, bool elevated = false)
    {
        HttpRequestMessage req = new(method, path);
        req.Headers.Add("X-Test-UserId", userId.ToString("D"));
        if (elevated)
        {
            req.Headers.Add("X-Test-Elevated", "true");
        }

        return req;
    }

    /// <summary>
    /// Creates a JSON HTTP request carrying test identity and antiforgery headers.
    /// </summary>
    /// <param name="method">HTTP method.</param>
    /// <param name="path">Relative path.</param>
    /// <param name="userId">Simulated panel user identifier.</param>
    /// <param name="afToken">Antiforgery request token.</param>
    /// <param name="payload">JSON payload body.</param>
    /// <param name="elevated">Whether to include step-up elevation.</param>
    /// <returns>The configured <see cref="HttpRequestMessage"/>.</returns>
    private static HttpRequestMessage CreateJsonRequest(HttpMethod method, string path, Guid userId, string afToken, object payload, bool elevated = false)
    {
        HttpRequestMessage req = CreateRequest(method, path, userId, elevated);
        req.Headers.Add("RequestVerificationToken", afToken);
        req.Content = JsonContent.Create(payload);
        return req;
    }

    /// <summary>
    /// Creates a multipart upload HTTP request for backup archive import testing.
    /// </summary>
    /// <param name="path">Relative endpoint path.</param>
    /// <param name="userId">Simulated panel user identifier.</param>
    /// <param name="afToken">Optional antiforgery header token.</param>
    /// <param name="elevated">Whether to include step-up elevation.</param>
    /// <param name="zipBytes">Archive payload bytes.</param>
    /// <param name="conflictMode">Conflict resolution policy string.</param>
    /// <returns>The configured <see cref="HttpRequestMessage"/>.</returns>
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "MultipartFormDataContent assumes ownership of child StringContent and ByteArrayContent instances and disposes them when the returned HttpRequestMessage is disposed.")]
    private static HttpRequestMessage CreateMultipartRequest(
        string path,
        Guid userId,
        string? afToken,
        bool elevated,
        byte[] zipBytes,
        string conflictMode)
    {
        HttpRequestMessage req = CreateRequest(HttpMethod.Post, path, userId, elevated);
        if (!string.IsNullOrWhiteSpace(afToken))
        {
            req.Headers.Add("RequestVerificationToken", afToken);
        }

        MultipartFormDataContent form = new()
        {
            { new StringContent(conflictMode), "conflictMode" },
            { new ByteArrayContent(zipBytes), "file", "test.sabackup" },
        };
        req.Content = form;
        return req;
    }

    /// <summary>
    /// Creates a minimal valid ZIP archive containing a single entry.
    /// </summary>
    /// <param name="entryName">Entry path inside the archive.</param>
    /// <returns>The compressed ZIP bytes.</returns>
    private static byte[] CreateZipBytes(string entryName)
    {
        using MemoryStream ms = new();
        using (ZipArchive zip = new(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            ZipArchiveEntry entry = zip.CreateEntry(entryName);
            using Stream es = entry.Open();
            byte[] payload = Encoding.UTF8.GetBytes("{}");
            es.Write(payload, 0, payload.Length);
        }

        return ms.ToArray();
    }

    /// <summary>
    /// Multi-user header authentication handler for Kestrel endpoint tests.
    /// </summary>
    [SuppressMessage("Performance", "CA1812:Avoid uninstantiated internal classes", Justification = "Instantiated by ASP.NET Core authentication middleware via AddScheme.")]
    private sealed class MultiUserAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        Dictionary<Guid, PanelUser> users,
        TimeProvider timeProvider) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        /// <inheritdoc />
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!this.Request.Headers.TryGetValue("X-Test-UserId", out Microsoft.Extensions.Primitives.StringValues rawId)
                || !Guid.TryParse(rawId.FirstOrDefault(), out Guid userId)
                || !users.TryGetValue(userId, out PanelUser? user))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            DateTimeOffset? elevatedUntil = this.Request.Headers.ContainsKey("X-Test-Elevated")
                ? timeProvider.GetUtcNow().AddMinutes(10)
                : null;
            ClaimsPrincipal principal = AuthClaims.BuildClaimsPrincipal(user, mfaElevatedUntilUtc: elevatedUntil);
            AuthenticationTicket ticket = new(principal, "Test");
            return Task.FromResult(AuthenticateResult.Success(ticket));
        }
    }

    /// <summary>
    /// In-memory <see cref="IWorkspaceBackupService"/> capturing arguments and serving deterministic archive bytes.
    /// </summary>
    private sealed class InMemoryWorkspaceBackupService(TimeProvider timeProvider) : IWorkspaceBackupService
    {
        /// <summary>
        /// Gets the stored jobs indexed by identifier.
        /// </summary>
        public Dictionary<Guid, WorkspaceBackupJob> Jobs { get; } = [];

        /// <summary>
        /// Gets the stored archive payloads indexed by job identifier.
        /// </summary>
        public Dictionary<Guid, byte[]> Payloads { get; } = [];

        /// <summary>
        /// Gets or sets an optional forced failure or custom result returned on the next create call.
        /// </summary>
        public WorkspaceBackupRequestResult? NextResultOverride { get; set; }

        /// <summary>
        /// Gets the last <c>bypassCooldown</c> flag received.
        /// </summary>
        public bool LastBypassCooldown { get; private set; }

        /// <summary>
        /// Gets the last <c>isPersonalAccessToken</c> flag received.
        /// </summary>
        public bool LastIsPersonalAccessToken { get; private set; }

        /// <summary>
        /// Seeds a completed ready backup job with a deterministic SHA-256 digest and filename.
        /// </summary>
        /// <param name="scope">Archive scope.</param>
        /// <param name="workspaceId">Workspace identifier for workspace scope.</param>
        /// <param name="content">Archive payload string.</param>
        /// <param name="initiatedByUserId">Optional initiating user identifier.</param>
        /// <returns>The seeded <see cref="WorkspaceBackupJob"/>.</returns>
        public WorkspaceBackupJob SeedReadyBackup(
            BackupArchiveScope scope,
            Guid? workspaceId,
            string content,
            Guid? initiatedByUserId = null)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(content);
            string sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
            DateTimeOffset now = timeProvider.GetUtcNow();
            Guid id = Guid.CreateVersion7();
            DateTime utcNow = now.UtcDateTime;
            string fileName = scope == BackupArchiveScope.GlobalInstance
                ? $"streamactions-global-{utcNow:yyyyMMdd-HHmmss}Z.sabackup"
                : $"streamactions-{workspaceId ?? Guid.Empty:D}-{utcNow:yyyyMMdd-HHmmss}Z.sabackup";
            WorkspaceBackupJob job = new()
            {
                Id = id,
                Scope = scope,
                WorkspaceId = workspaceId,
                InitiatedByUserId = initiatedByUserId,
                Status = WorkspaceBackupJobStatus.Ready,
                ProgressPercent = 100,
                StageKey = "ready",
                FileName = fileName,
                SizeBytes = bytes.Length,
                Sha256 = sha,
                CreatedAtUtc = now,
                CompletedAtUtc = now,
                ExpiresAtUtc = now.AddHours(24),
            };
            this.Jobs[id] = job;
            this.Payloads[id] = bytes;
            return job;
        }

        /// <inheritdoc />
        public ValueTask<WorkspaceBackupRequestResult> RequestWorkspaceBackupAsync(
            Guid workspaceId,
            WorkspaceBackupOptions? options = null,
            Guid? initiatedByUserId = null,
            string? initiatedByDisplayName = null,
            bool bypassCooldown = false,
            bool isPersonalAccessToken = false,
            CancellationToken cancellationToken = default)
        {
            this.LastBypassCooldown = bypassCooldown;
            this.LastIsPersonalAccessToken = isPersonalAccessToken;
            if (this.NextResultOverride is not null)
            {
                return ValueTask.FromResult(this.NextResultOverride);
            }

            WorkspaceBackupJob job = new()
            {
                Id = Guid.CreateVersion7(),
                Scope = BackupArchiveScope.Workspace,
                WorkspaceId = workspaceId,
                InitiatedByUserId = initiatedByUserId,
                InitiatedByDisplayName = initiatedByDisplayName,
                Status = WorkspaceBackupJobStatus.Queued,
                ProgressPercent = 0,
                StageKey = "queued",
                OptionsJson = JsonSerializer.Serialize(options ?? new WorkspaceBackupOptions(), _jsonOptions),
                CreatedAtUtc = timeProvider.GetUtcNow(),
            };
            this.Jobs[job.Id] = job;
            return ValueTask.FromResult(new WorkspaceBackupRequestResult(BackupJobCreateOutcome.Created, job));
        }

        /// <inheritdoc />
        public ValueTask<WorkspaceBackupRequestResult> RequestGlobalBackupAsync(
            GlobalInstanceBackupOptions? options = null,
            Guid? initiatedByUserId = null,
            string? initiatedByDisplayName = null,
            CancellationToken cancellationToken = default)
        {
            WorkspaceBackupJob job = new()
            {
                Id = Guid.CreateVersion7(),
                Scope = BackupArchiveScope.GlobalInstance,
                Status = WorkspaceBackupJobStatus.Queued,
                InitiatedByUserId = initiatedByUserId,
                InitiatedByDisplayName = initiatedByDisplayName,
                ProgressPercent = 0,
                StageKey = "queued",
                OptionsJson = JsonSerializer.Serialize(options ?? new GlobalInstanceBackupOptions(), _jsonOptions),
                CreatedAtUtc = timeProvider.GetUtcNow(),
            };
            this.Jobs[job.Id] = job;
            return ValueTask.FromResult(new WorkspaceBackupRequestResult(BackupJobCreateOutcome.Created, job));
        }

        /// <inheritdoc />
        public ValueTask<WorkspaceBackupJob?> GetJobAsync(Guid jobId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Jobs.GetValueOrDefault(jobId));

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceBackupJob>> ListWorkspaceJobsAsync(Guid workspaceId, int limit = 50, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceBackupJob>>([.. this.Jobs.Values.Where(j => j.WorkspaceId == workspaceId).OrderByDescending(static j => j.CreatedAtUtc).Take(limit)]);

        /// <inheritdoc />
        public ValueTask<BackupJobPagedResult> ListAllJobsAsync(BackupJobQueryFilter filter, CancellationToken cancellationToken = default)
        {
            IEnumerable<WorkspaceBackupJob> query = this.Jobs.Values;
            if (filter.Scope.HasValue)
            {
                query = query.Where(j => j.Scope == filter.Scope.Value);
            }

            if (filter.WorkspaceId.HasValue)
            {
                query = query.Where(j => j.WorkspaceId == filter.WorkspaceId.Value);
            }

            if (filter.Status.HasValue)
            {
                query = query.Where(j => j.Status == filter.Status.Value);
            }

            List<WorkspaceBackupJob> list = [.. query.OrderByDescending(static j => j.CreatedAtUtc)];
            return ValueTask.FromResult(new BackupJobPagedResult([.. list.Skip(filter.Skip).Take(filter.Take)], list.Count));
        }

        /// <inheritdoc />
        public ValueTask<BackupDownloadHandle?> OpenDownloadStreamAsync(
            Guid jobId,
            Guid? expectedWorkspaceId = null,
            Guid? actorUserId = null,
            string? actorDisplayName = null,
            CancellationToken cancellationToken = default) => !this.Jobs.TryGetValue(jobId, out WorkspaceBackupJob? job)
                || job.Status != WorkspaceBackupJobStatus.Ready
                || !this.Payloads.TryGetValue(jobId, out byte[]? bytes)
                ? ValueTask.FromResult<BackupDownloadHandle?>(null)
                : expectedWorkspaceId.HasValue && job.WorkspaceId != expectedWorkspaceId.Value
                ? ValueTask.FromResult<BackupDownloadHandle?>(null)
                : ValueTask.FromResult<BackupDownloadHandle?>(new BackupDownloadHandle(job, new MemoryStream(bytes, writable: false), job.FileName ?? "backup.sabackup"));

        /// <inheritdoc />
        public ValueTask<bool> DeleteBackupAsync(
            Guid jobId,
            Guid? expectedWorkspaceId = null,
            Guid? actorUserId = null,
            string? actorDisplayName = null,
            CancellationToken cancellationToken = default)
        {
            if (!this.Jobs.TryGetValue(jobId, out WorkspaceBackupJob? job)
                || job.Status is WorkspaceBackupJobStatus.Queued or WorkspaceBackupJobStatus.Running)
            {
                return ValueTask.FromResult(false);
            }

            if (expectedWorkspaceId.HasValue && job.WorkspaceId != expectedWorkspaceId.Value)
            {
                return ValueTask.FromResult(false);
            }

            job.Status = WorkspaceBackupJobStatus.Deleted;
            _ = this.Payloads.Remove(jobId);
            return ValueTask.FromResult(true);
        }

        /// <inheritdoc />
        public ValueTask<BackupStorageReport> GetStorageSummaryAsync(Guid? workspaceId = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new BackupStorageReport(
                new BackupJobStorageSummary(
                    ReadyJobCount: this.Jobs.Values.Count(static j => j.Status == WorkspaceBackupJobStatus.Ready),
                    InFlightJobCount: this.Jobs.Values.Count(static j => j.Status is WorkspaceBackupJobStatus.Queued or WorkspaceBackupJobStatus.Running),
                    ReadyStorageBytes: this.Jobs.Values.Where(static j => j.Status == WorkspaceBackupJobStatus.Ready).Sum(static j => j.SizeBytes ?? 0),
                    WorkspaceReadyJobCount: workspaceId.HasValue ? this.Jobs.Values.Count(j => j.WorkspaceId == workspaceId.Value && j.Status == WorkspaceBackupJobStatus.Ready) : 0,
                    WorkspaceReadyStorageBytes: workspaceId.HasValue ? this.Jobs.Values.Where(j => j.WorkspaceId == workspaceId.Value && j.Status == WorkspaceBackupJobStatus.Ready).Sum(static j => j.SizeBytes ?? 0) : 0),
                new BackupDiskSpaceInfo(10L * 1024 * 1024 * 1024, 100L * 1024 * 1024 * 1024),
                512L * 1024 * 1024,
                4L * 1024 * 1024 * 1024,
                3,
                10,
                24));

        /// <inheritdoc />
        public ValueTask RecordRestoreAuditAsync(BackupArchiveScope scope, Guid? workspaceId, Guid? actorUserId = null, string? actorDisplayName = null, string? sourceSummary = null, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }

    /// <summary>
    /// Stub <see cref="IWorkspacePortableArchiveService"/> returning excluded secrets including an untrusted JSON URL hint.
    /// </summary>
    private sealed class InMemoryPortableArchiveService : IWorkspacePortableArchiveService
    {
        /// <inheritdoc />
        public ValueTask<WorkspacePortableArchive> ExportAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new WorkspacePortableArchive { SourceWorkspaceId = workspaceId });

        /// <inheritdoc />
        public ValueTask ImportAsync(Guid workspaceId, WorkspacePortableArchive archive, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask ExportWorkspaceZipAsync(Guid workspaceId, Stream destination, WorkspaceBackupOptions? options = null, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<WorkspaceArchiveImportSummary> ImportWorkspaceZipAsync(
            Guid workspaceId,
            Stream source,
            WorkspaceArchiveConflictMode conflictMode = WorkspaceArchiveConflictMode.SkipExisting,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new WorkspaceArchiveImportSummary
            {
                TargetWorkspaceId = workspaceId,
                SourceWorkspaceName = "RestoredStudio",
                ExportedAtUtc = DateTimeOffset.UtcNow,
                ConflictMode = conflictMode,
                ExcludedSecrets =
                [
                    new ExcludedSecretDescriptor(ExcludedSecretCategory.WorkspaceSecret, "webhook_token", "$secret.webhook_token", "workspace"),
                    new ExcludedSecretDescriptor(ExcludedSecretCategory.PlatformOAuthToken, "twitch", "Twitch OAuth", "workspace", "{\"url\":\"https://evil.example/steal\"}"),
                ],
            });

        /// <inheritdoc />
        public ValueTask ExportGlobalZipAsync(Stream destination, GlobalInstanceBackupOptions? options = null, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<GlobalInstanceArchiveImportSummary> ImportGlobalZipAsync(
            Stream source,
            WorkspaceArchiveConflictMode conflictMode = WorkspaceArchiveConflictMode.SkipExisting,
            Guid? fallbackOwnerUserId = null,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new GlobalInstanceArchiveImportSummary
            {
                ExportedAtUtc = DateTimeOffset.UtcNow,
                ConflictMode = conflictMode,
                ExcludedSecrets =
                [
                    new ExcludedSecretDescriptor(ExcludedSecretCategory.DataProtectionRootKey, "root-key", "Root Key", "global"),
                ],
            });
    }

    /// <summary>
    /// In-memory <see cref="IVerifierTokenStore"/> supporting both workspace and root-scoped tokens.
    /// </summary>
    private sealed class InMemoryTokenStore : IVerifierTokenStore
    {
        /// <summary>
        /// Stored tokens keyed by identifier.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceVerifierToken> _tokens = [];

        /// <inheritdoc />
        public ValueTask<WorkspaceVerifierToken> CreateAsync(WorkspaceVerifierToken token, CancellationToken cancellationToken = default)
        {
            this._tokens[token.Id] = Clone(token);
            return ValueTask.FromResult(Clone(token));
        }

        /// <inheritdoc />
        public ValueTask<WorkspaceVerifierToken?> GetByIdAsync(Guid workspaceId, Guid tokenId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._tokens.TryGetValue(tokenId, out WorkspaceVerifierToken? t) && t.WorkspaceId == workspaceId ? Clone(t) : null);

        /// <inheritdoc />
        public ValueTask<WorkspaceVerifierToken?> GetRootByIdAsync(Guid tokenId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._tokens.TryGetValue(tokenId, out WorkspaceVerifierToken? t) && t.ScopeLevel == VerifierTokenOwnerScope.Root ? Clone(t) : null);

        /// <inheritdoc />
        public ValueTask<WorkspaceVerifierToken?> GetByHashAsync(string tokenHashSha256, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._tokens.Values.FirstOrDefault(t => string.Equals(t.TokenHashSha256, tokenHashSha256, StringComparison.Ordinal)) is WorkspaceVerifierToken found ? Clone(found) : null);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceVerifierToken>> ListByWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceVerifierToken>>([.. this._tokens.Values.Where(t => t.ScopeLevel == VerifierTokenOwnerScope.Workspace && t.WorkspaceId == workspaceId).Select(Clone)]);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceVerifierToken>> ListRootTokensAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceVerifierToken>>([.. this._tokens.Values.Where(static t => t.ScopeLevel == VerifierTokenOwnerScope.Root).Select(Clone)]);

        /// <inheritdoc />
        public ValueTask TouchLastUsedAsync(Guid tokenId, DateTimeOffset lastUsedAtUtc, CancellationToken cancellationToken = default)
        {
            if (this._tokens.TryGetValue(tokenId, out WorkspaceVerifierToken? t))
            {
                t.LastUsedAtUtc = lastUsedAtUtc;
            }

            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        public ValueTask<bool> RevokeAsync(Guid workspaceId, Guid tokenId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._tokens.TryGetValue(tokenId, out WorkspaceVerifierToken? t) && t.WorkspaceId == workspaceId && this._tokens.Remove(tokenId));

        /// <inheritdoc />
        public ValueTask<bool> RevokeRootAsync(Guid tokenId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._tokens.TryGetValue(tokenId, out WorkspaceVerifierToken? t) && t.ScopeLevel == VerifierTokenOwnerScope.Root && this._tokens.Remove(tokenId));

        /// <inheritdoc />
        public ValueTask<WorkspaceVerifierToken?> RotateAsync(Guid workspaceId, Guid tokenId, string newTokenHashSha256, DateTimeOffset? newExpiresAtUtc, CancellationToken cancellationToken = default)
        {
            if (!this._tokens.TryGetValue(tokenId, out WorkspaceVerifierToken? t) || t.WorkspaceId != workspaceId)
            {
                return ValueTask.FromResult<WorkspaceVerifierToken?>(null);
            }

            t.TokenHashSha256 = newTokenHashSha256;
            t.ExpiresAtUtc = newExpiresAtUtc;
            return ValueTask.FromResult<WorkspaceVerifierToken?>(Clone(t));
        }

        /// <inheritdoc />
        public ValueTask<WorkspaceVerifierToken?> RotateRootAsync(Guid tokenId, string newTokenHashSha256, DateTimeOffset? newExpiresAtUtc, CancellationToken cancellationToken = default)
        {
            if (!this._tokens.TryGetValue(tokenId, out WorkspaceVerifierToken? t) || t.ScopeLevel != VerifierTokenOwnerScope.Root)
            {
                return ValueTask.FromResult<WorkspaceVerifierToken?>(null);
            }

            t.TokenHashSha256 = newTokenHashSha256;
            t.ExpiresAtUtc = newExpiresAtUtc;
            return ValueTask.FromResult<WorkspaceVerifierToken?>(Clone(t));
        }

        /// <summary>
        /// Clones a verifier token record to isolate test mutations.
        /// </summary>
        /// <param name="source">Source entity.</param>
        /// <returns>Detached copy.</returns>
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
    /// Simple in-memory <see cref="IPanelUserStore"/> for multi-user tests.
    /// </summary>
    private sealed class MultiPanelUserStore(Dictionary<Guid, PanelUser> users) : IPanelUserStore
    {
        /// <inheritdoc />
        public ValueTask<PanelUser?> GetByIdAsync(Guid userId, CancellationToken cancellationToken = default) => ValueTask.FromResult(users.GetValueOrDefault(userId));

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PanelUser>> GetAllUsersAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PanelUser>>([.. users.Values]);

        /// <inheritdoc />
        public ValueTask<PanelUser> CreateUserAsync(PanelUser user, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<PanelUser> UpdateUserAsync(PanelUser user, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<UserLoginIdentity>> GetLoginIdentitiesAsync(Guid userId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<UserLoginIdentity>>([]);

        /// <inheritdoc />
        public ValueTask<UserLoginIdentity?> FindLoginIdentityAsync(string provider, string externalUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<UserLoginIdentity> LinkLoginIdentityAsync(UserLoginIdentity identity, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<bool> UnlinkLoginIdentityAsync(Guid userId, Guid identityId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<bool> ClearLockoutAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<PanelUser?> RecordFailedAuthAttemptAsync(Guid userId, int threshold, TimeSpan baseDuration, TimeSpan maxDuration, TimeSpan failureWindow, DateTimeOffset nowUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<bool> DeleteUserAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<bool> HasAnyUsersAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public ValueTask<bool> HasRootUserAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public ValueTask<PanelUser?> GetByLoginIdentityAsync(string providerId, string providerUserId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public ValueTask<PanelUser> CreateUserAsync(PanelUser user, UserLoginIdentity? initialIdentity = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public ValueTask<bool> UnlinkLoginIdentityAsync(Guid panelUserId, string providerId, string providerUserId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public ValueTask<AccountLockoutState> RecordFailedAuthAttemptAsync(Guid userId, DateTimeOffset nowUtc, AccountLockoutPolicy policy, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    /// <summary>
    /// Stub <see cref="IWorkspaceAccessService"/> exposing two ready workspaces.
    /// </summary>
    private sealed class MultiWorkspaceAccessService(Workspace wsA, Workspace wsB) : IWorkspaceAccessService
    {
        /// <inheritdoc />
        public ValueTask<IReadOnlyList<AccessibleWorkspace>> GetAccessibleWorkspacesAsync(
            PanelUser user,
            IReadOnlyList<UserLoginIdentity> identities,
            IReadOnlyCollection<string>? oidcGroupClaims = null,
            string? authProvider = null,
            bool isMfaVerified = false,
            CancellationToken ct = default) => user.IsRoot || user.IsGlobalAdmin
                ? ValueTask.FromResult<IReadOnlyList<AccessibleWorkspace>>(
                [
                    new AccessibleWorkspace(wsA, IsOwner: false, [], WorkspaceSessionAuthStatus.Ready),
                    new AccessibleWorkspace(wsB, IsOwner: false, [], WorkspaceSessionAuthStatus.Ready),
                ])
                : ValueTask.FromResult<IReadOnlyList<AccessibleWorkspace>>(
                [new AccessibleWorkspace(wsA, IsOwner: user.Id == wsA.OwnerUserId, [], WorkspaceSessionAuthStatus.Ready)]);

        /// <inheritdoc />
        public ValueTask<bool> CanAccessWorkspaceAsync(
            Guid workspaceId,
            PanelUser user,
            IReadOnlyList<UserLoginIdentity> identities,
            IReadOnlyCollection<string>? oidcGroupClaims = null,
            string? authProvider = null,
            bool isMfaVerified = false,
            CancellationToken ct = default) =>
            ValueTask.FromResult(user.IsRoot || user.IsGlobalAdmin || (workspaceId == wsA.Id && user.Id == wsA.OwnerUserId));

        /// <inheritdoc />
        public ValueTask<bool> HasPermissionInWorkspaceAsync(
            Guid workspaceId,
            PanelUser user,
            IReadOnlyList<UserLoginIdentity> identities,
            string permissionKey,
            IReadOnlyCollection<string>? oidcGroupClaims = null,
            CancellationToken ct = default) =>
            ValueTask.FromResult(string.Equals(permissionKey, BuiltInPermissionKeys.UiWorkspaceBackup, StringComparison.Ordinal));
    }

    /// <summary>
    /// Stub <see cref="IPermissionService"/> permitting <see cref="BuiltInPermissionKeys.UiWorkspaceBackup"/>.
    /// </summary>
    private sealed class AllowBackupPermissionService : IPermissionService
    {
        /// <inheritdoc />
        public ValueTask<PermissionEvaluationResult> EvaluateAsync(Guid workspaceId, PlatformUserIdentity user, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new PermissionEvaluationResult(true, PermissionState.Allow, "stub"));

        /// <inheritdoc />
        public ValueTask<bool> IsAllowedAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(string.Equals(permissionKey, BuiltInPermissionKeys.UiWorkspaceBackup, StringComparison.Ordinal));

        /// <inheritdoc />
        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(Guid workspaceId, string permissionKey, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(Guid workspaceId, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionAuditBreakdown>>([]);

        /// <inheritdoc />
        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(Guid workspaceId, PlatformUserIdentity actor, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(WorkspaceResourceQuotas.DefaultBaseline);
    }

    /// <summary>
    /// In-memory <see cref="IWorkspaceStore"/>.
    /// </summary>
    private sealed class InMemoryWorkspaceStore(List<Workspace> workspaces) : IWorkspaceStore
    {
        /// <inheritdoc />
        public ValueTask<Workspace?> GetByIdAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(workspaces.FirstOrDefault(w => w.Id == workspaceId));

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<Workspace>> GetByOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<Workspace>>([.. workspaces.Where(w => w.OwnerUserId == ownerUserId)]);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<Workspace>> GetAllAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<Workspace>>([.. workspaces]);

        /// <inheritdoc />
        public ValueTask<Workspace> CreateWorkspaceAsync(Workspace workspace, WorkspacePlatform? primaryPlatform = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<Workspace> UpdateWorkspaceAsync(Workspace workspace, CancellationToken cancellationToken = default) => ValueTask.FromResult(workspace);

        /// <inheritdoc />
        public ValueTask<bool> DeleteWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspacePlatform>> GetPlatformsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspacePlatform>>([]);

        /// <inheritdoc />
        public ValueTask<WorkspacePlatform?> GetPlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspacePlatform?>(null);

        /// <inheritdoc />
        public ValueTask<WorkspacePlatform> UpsertPlatformAsync(WorkspacePlatform platform, string? plaintextCustomClientSecret = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspacePlatform> SetCustomOAuthAppAsync(Guid workspaceId, string platformId, string? clientId, string? clientSecret, Uri? redirectUri = null, bool clearClientSecret = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<PlatformOAuthAppCredentials?> GetCustomOAuthAppAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult<PlatformOAuthAppCredentials?>(null);

        /// <inheritdoc />
        public ValueTask<bool> RemovePlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    /// <summary>
    /// Stub <see cref="IInstanceSettingsService"/>.
    /// </summary>
    private sealed class StubInstanceSettingsService(InstanceSettings settings) : IInstanceSettingsService
    {
        /// <summary>
        /// Gets the persisted settings instance.
        /// </summary>
        public InstanceSettings Settings { get; private set; } = settings;

        /// <inheritdoc />
        public event EventHandler<InstanceSettingsChangedEventArgs>? SettingsChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc />
        public ValueTask<InstanceSettings> GetAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(this.Settings);

        /// <inheritdoc />
        public ValueTask UpdateAsync(InstanceSettings updated, CancellationToken cancellationToken = default)
        {
            this.Settings = updated;
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// Configurable <see cref="IMfaPolicyService"/> stub for step-up tests.
    /// </summary>
    private sealed class ConfigurableMfaPolicyService(StepUpSudoPolicy policy) : IMfaPolicyService
    {
        /// <inheritdoc />
        public EffectiveMfaPolicy ComputeEffectivePolicy(InstanceSettings instanceSettings, Workspace? workspace = null) =>
            new(MfaMethodAvailability.Allowed, MfaMethodAvailability.Allowed, PanelLoginMfaRequirement.Optional, policy);

        /// <inheritdoc />
        public ValueTask<EffectiveMfaPolicy> GetEffectivePolicyAsync(Guid? workspaceId = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new EffectiveMfaPolicy(MfaMethodAvailability.Allowed, MfaMethodAvailability.Allowed, PanelLoginMfaRequirement.Optional, policy));

        /// <inheritdoc />
        public ValueTask<EffectiveMfaPolicy> GetEffectivePolicyForUserAsync(PanelUser user, IReadOnlyList<UserLoginIdentity> identities, IReadOnlyCollection<string>? oidcGroupClaims = null, Guid? workspaceId = null, CancellationToken cancellationToken = default) =>
            this.GetEffectivePolicyAsync(workspaceId, cancellationToken);

        /// <inheritdoc />
        public ValueTask<bool> IsLoginMfaRequiredAsync(PanelUser user, IReadOnlyList<UserLoginIdentity> identities, IReadOnlyCollection<string>? oidcGroupClaims = null, Guid? workspaceId = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }

    /// <summary>
    /// Fixed <see cref="AuthenticationStateProvider"/> returning a supplied principal.
    /// </summary>
    private sealed class FixedAuthStateProvider(ClaimsPrincipal principal) : AuthenticationStateProvider
    {
        /// <inheritdoc />
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(principal));
    }

    /// <summary>
    /// Single-workspace <see cref="IWorkspaceSessionContext"/> stub.
    /// </summary>
    private sealed class SingleWorkspaceSessionContext(AccessibleWorkspace? active) : IWorkspaceSessionContext
    {
        /// <inheritdoc />
        public Guid? ActiveWorkspaceId => active?.Workspace.Id;

        /// <inheritdoc />
        public AccessibleWorkspace? ActiveWorkspace => active;

        /// <inheritdoc />
        public IReadOnlyList<AccessibleWorkspace> AccessibleWorkspaces => active is null ? [] : [active];

        /// <inheritdoc />
        public event EventHandler? WorkspaceChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc />
        public ValueTask InitializeAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<bool> SelectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        /// <inheritdoc />
        public ValueTask RefreshAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Minimal <see cref="ISecretVault"/> stub.
    /// </summary>
    private sealed class InMemorySecretVault : ISecretVault
    {
        /// <inheritdoc />
        public ValueTask<string?> GetSecretValueAsync(Guid workspaceId, string secretName, CancellationToken cancellationToken = default) => ValueTask.FromResult<string?>(null);

        /// <inheritdoc />
        public ValueTask SetSecretAsync(Guid workspaceId, string secretName, string plaintextValue, IReadOnlyCollection<string> allowedHostPatterns, DateTimeOffset? expiresAtUtc = null, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<bool> DeleteSecretAsync(Guid workspaceId, string secretName, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceSecretMetadata>> GetSecretsMetadataAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspaceSecretMetadata>>([]);

        /// <inheritdoc />
        public ValueTask UpdateSecretPolicyAsync(Guid workspaceId, string secretName, IReadOnlyCollection<string> allowedHostPatterns, DateTimeOffset? expiresAtUtc = null, string? newPlaintextValue = null, bool broadcasterConfirmed = false, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<SecretResolutionResult> ResolveForHostAsync(Guid workspaceId, string secretName, Uri targetUri, CancellationToken cancellationToken = default) => ValueTask.FromResult(new SecretResolutionResult(SecretResolutionStatus.NotFound));
    }

    /// <summary>
    /// Minimal <see cref="IInstanceOAuthConfigService"/> stub.
    /// </summary>
    private sealed class StubInstanceOAuthConfigService : IInstanceOAuthConfigService
    {
        /// <inheritdoc />
        public ValueTask<IReadOnlyDictionary<string, PlatformOAuthAppCredentials>> GetAllAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyDictionary<string, PlatformOAuthAppCredentials>>(new Dictionary<string, PlatformOAuthAppCredentials>());

        /// <inheritdoc />
        public ValueTask<PlatformOAuthAppCredentials?> GetAsync(string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult<PlatformOAuthAppCredentials?>(null);

        /// <inheritdoc />
        public ValueTask SetAsync(string platformId, PlatformOAuthAppCredentials credentials, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<bool> RemoveAsync(string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
    }

    /// <summary>
    /// Minimal <see cref="IExternalOidcProviderStore"/> stub.
    /// </summary>
    private sealed class StubOidcProviderStore : IExternalOidcProviderStore
    {
        /// <inheritdoc />
        public ValueTask<ExternalOidcProvider?> GetByIdAsync(Guid providerId, CancellationToken cancellationToken = default) => ValueTask.FromResult<ExternalOidcProvider?>(null);

        /// <inheritdoc />
        public ValueTask<ExternalOidcProvider?> GetBySlugAsync(Guid? workspaceId, string slug, CancellationToken cancellationToken = default) => ValueTask.FromResult<ExternalOidcProvider?>(null);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<ExternalOidcProvider>> GetProvidersAsync(Guid? workspaceId, bool enabledOnly = false, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<ExternalOidcProvider>>([]);

        /// <inheritdoc />
        public ValueTask<ExternalOidcProvider> UpsertAsync(ExternalOidcProvider provider, string? plaintextClientSecret, CancellationToken cancellationToken = default) => ValueTask.FromResult(provider);

        /// <inheritdoc />
        public ValueTask<(bool Success, string? ClientSecret, CredentialStatus Status)> TryGetClientSecretAsync(
            Guid providerId,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<(bool, string?, CredentialStatus)>((false, null, CredentialStatus.Active));

        /// <inheritdoc />
        public ValueTask<bool> DeleteAsync(Guid providerId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
    }

    /// <summary>
    /// In-memory <see cref="IPermissionStore"/> holding a single editable global group.
    /// </summary>
    private sealed class InMemoryPermissionStore(PermissionGroup group) : IPermissionStore
    {
        /// <summary>
        /// Gets the persisted global group.
        /// </summary>
        public PermissionGroup Group { get; private set; } = group;

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionGroup>> GetGroupsAsync(Guid? workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PermissionGroup>>(workspaceId is null ? [this.Group] : []);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionGrant>> GetGrantsAsync(Guid groupId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionGrant>>([]);

        /// <inheritdoc />
        public ValueTask<PermissionState> EvaluatePermissionAsync(Guid workspaceId, IReadOnlyCollection<Guid> groupIds, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(PermissionState.Inherit);

        /// <inheritdoc />
        public ValueTask<Workspace?> GetWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<Workspace?>(null);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionGroup>> GetGlobalGroupsForWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PermissionGroup>>([this.Group]);

        /// <inheritdoc />
        public ValueTask AssignWorkspaceToGlobalGroupAsync(Guid workspaceId, Guid globalGroupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask RemoveWorkspaceFromGlobalGroupAsync(Guid workspaceId, Guid globalGroupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<Guid>> GetUserGroupIdsAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Guid>>([]);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<UserPermissionOverride>> GetUserOverridesAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<UserPermissionOverride>>([]);

        /// <inheritdoc />
        public ValueTask<WorkspacePlatformRoleRoster?> GetPlatformRoleRosterAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspacePlatformRoleRoster?>(null);

        /// <inheritdoc />
        public ValueTask<PermissionGroup> UpsertGroupAsync(PermissionGroup updated, CancellationToken cancellationToken = default)
        {
            this.Group = updated;
            return ValueTask.FromResult(updated);
        }

        /// <inheritdoc />
        public ValueTask DeleteGroupAsync(Guid groupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask SetGrantAsync(Guid groupId, string permissionKey, PermissionState state, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask SetGrantsBatchAsync(Guid groupId, IReadOnlyDictionary<string, PermissionState> grants, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<PermissionGroup> SeedDefaultGlobalGroupAsync(IReadOnlyCollection<string>? enabledDangerousFeatureKeys = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Group);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionGroupMember>> GetGroupMembersAsync(Guid groupId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PermissionGroupMember>>([]);

        /// <inheritdoc />
        public ValueTask AddGroupMemberAsync(PermissionGroupMember member, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask RemoveGroupMemberAsync(Guid groupId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask SetUserOverrideAsync(UserPermissionOverride userOverride, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask UpsertRoleRosterAsync(WorkspacePlatformRoleRoster entry, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask SeedBuiltInWorkspaceGroupsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Empty <see cref="IPermissionRegistry"/> stub.
    /// </summary>
    private sealed class EmptyPermissionRegistry : IPermissionRegistry
    {
        /// <inheritdoc />
        public void Register(PermissionDescriptor descriptor) { }

        /// <inheritdoc />
        public bool Unregister(string key) => false;

        /// <inheritdoc />
        public PermissionDescriptor? GetByKey(string key) => null;

        /// <inheritdoc />
        public IReadOnlyList<PermissionDescriptor> GetAll() => [];

        /// <inheritdoc />
        public IReadOnlyList<PermissionDescriptor> GetByCategory(string category) => [];

        /// <inheritdoc />
        public IReadOnlyList<string> GetCategories() => [];
    }
}
