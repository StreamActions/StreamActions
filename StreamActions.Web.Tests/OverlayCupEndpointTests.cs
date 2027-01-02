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
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Overlays;
using StreamActions.Core.Security;
using StreamActions.Core.Workspaces;
using StreamActions.Database;
using StreamActions.Database.Providers;
using StreamActions.Database.Services;
using StreamActions.Web.Endpoints;
using StreamActions.Web.Overlays;
using StreamActions.Web.Security;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.RateLimiting;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Web.Tests;

/// <summary>
/// Kestrel minimal server tests for <see cref="OverlayCupEndpoints"/> (<c>api:overlays:cup:drop</c>),
/// <see cref="OverlayEndpoints"/> (<c>overlay-cup-physics.js</c> script inclusion),
/// and <see cref="OverlayResolverHelper"/> snapshot hydration.
/// </summary>
public sealed class OverlayCupEndpointTests
{
    #region MapOverlayCupEndpoints

    /// <summary>
    /// Verifies <c>POST /api/v1/workspaces/{workspaceId}/overlays/cups/{cupSlugOrId}/drop</c>
    /// enforces <c>api:overlays:cup:drop</c> (<c>401</c>/<c>403</c>), rejects arbitrary external image URLs (<c>400</c>),
    /// and persists valid Media VFS <c>AssetId</c> and built-in/cached provider icon drops (<c>200</c>).
    /// </summary>
    [Fact]
    [Trait("Member", "MapOverlayCupEndpoints")]
    public async Task OverlayCupDropEndpoint_EnforcesScopesRejectsExternalUrlsAndAcceptsValidTokens()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 20, 18, 0, 0, TimeSpan.Zero));

        SqliteTestDb dbHarness = new();
        await using (dbHarness.ConfigureAwait(true))
        {
            Guid ownerId = Guid.CreateVersion7();
            Guid workspaceId = Guid.NewGuid();
            Guid mediaAssetId = Guid.CreateVersion7();

            Workspace workspace = new()
            {
                Id = workspaceId,
                OwnerUserId = ownerId,
                Name = "Kestrel Cup Workspace",
                Slug = $"kestrel-cup-{workspaceId:N}",
                PrimaryPlatformId = "twitch",
            };

            StreamActionsDbContext db = await dbHarness.CreateDbContextAsync(ct).ConfigureAwait(true);
            await using (db.ConfigureAwait(true))
            {
                _ = db.PanelUsers.Add(new PanelUser
                {
                    Id = ownerId,
                    DisplayName = "Cup Owner",
                    CreatedAtUtc = fakeTime.GetUtcNow(),
                });
                _ = db.Workspaces.Add(workspace);
                _ = db.WorkspaceMediaAssets.Add(new WorkspaceMediaAsset
                {
                    Id = mediaAssetId,
                    WorkspaceId = workspaceId,
                    VfsPath = "cup/token.png",
                    DisplayName = "Token PNG",
                    MimeType = "image/png",
                    SizeBytes = 512,
                    Sha256 = new string('c', 64),
                    CreatedAtUtc = fakeTime.GetUtcNow(),
                });
                _ = await db.SaveChangesAsync(ct);
            }

            InMemoryTokenStore tokenStore = new();

            VerifierTokenService tokenService = new(
                tokenStore,
                new StubWorkspaceStore(workspace),
                new StubInstanceSettingsService(new InstanceSettings()),
                fakeTime);

            VerifierTokenCreationResult dropToken = await tokenService.CreateTokenAsync(
                new CreateVerifierTokenRequest(workspaceId, "Cup Drop App", [VerifierTokenScopes.ApiOverlaysCupDrop]),
                ct);
            VerifierTokenCreationResult overlayViewToken = await tokenService.CreateTokenAsync(
                new CreateVerifierTokenRequest(workspaceId, "Overlay View Only", [VerifierTokenScopes.OverlayView]),
                ct);
            VerifierTokenCreationResult wrongApiToken = await tokenService.CreateTokenAsync(
                new CreateVerifierTokenRequest(workspaceId, "Timer Only", [VerifierTokenScopes.ApiTimersTrigger]),
                ct);

            OverlayCupIconRegistry iconRegistry = new();
            iconRegistry.RegisterProviderIcon("twitch:cheer:100:dark", new Uri("https://static-cdn.jtvnw.net/bits/dark/static/purple/4.png"));

            using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
            using OverlayCupService cupService = new(dbHarness, iconRegistry, eventBus, fakeTime);

            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            _ = builder.WebHost.UseKestrel(static opt => opt.Listen(IPAddress.Loopback, 0));
            _ = builder.Services.AddSingleton<IVerifierTokenService>(tokenService);
            _ = builder.Services.AddSingleton<IOverlayCupIconRegistry>(iconRegistry);
            _ = builder.Services.AddSingleton<IOverlayCupService>(cupService);
            _ = builder.Services.AddSingleton<IEventBus>(eventBus);
            _ = builder.Services.AddSingleton<TimeProvider>(fakeTime);
            _ = builder.Services.AddRateLimiter(static options =>
                _ = options.AddPolicy(RateLimitPolicyNames.ApiVerifier, static _ => RateLimitPartition.GetNoLimiter("test")));

            await using WebApplication app = builder.Build();
            _ = app.UseRateLimiter();
            _ = app.MapOverlayCupEndpoints();
            await app.StartAsync(ct);

            string baseUrl = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using HttpClient client = new() { BaseAddress = new Uri(baseUrl) };
            string url = $"/api/v1/workspaces/{workspaceId}/overlays/cups/bits/drop";

            // 1. Missing token -> 401.
            using HttpResponseMessage missingResp = await client.PostAsJsonAsync(
                url,
                new { tokens = new[] { new { providerIconKey = "builtin:coin" } } },
                ct);
            _ = missingResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

            // 2. Invalid token -> 401.
            using HttpRequestMessage invalidReq = new(HttpMethod.Post, url)
            {
                Content = JsonContent.Create(new { tokens = new[] { new { providerIconKey = "builtin:coin" } } }),
            };
            invalidReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "not-a-valid-token");
            using HttpResponseMessage invalidResp = await client.SendAsync(invalidReq, ct);
            _ = invalidResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

            // 3. overlay:view token -> 403.
            using HttpRequestMessage overlayScopeReq = new(HttpMethod.Post, url)
            {
                Content = JsonContent.Create(new { tokens = new[] { new { providerIconKey = "builtin:coin" } } }),
            };
            overlayScopeReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", overlayViewToken.RawToken);
            using HttpResponseMessage overlayScopeResp = await client.SendAsync(overlayScopeReq, ct);
            _ = overlayScopeResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

            // 4. Wrong API scope -> 403.
            using HttpRequestMessage wrongScopeReq = new(HttpMethod.Post, url)
            {
                Content = JsonContent.Create(new { tokens = new[] { new { providerIconKey = "builtin:coin" } } }),
            };
            wrongScopeReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", wrongApiToken.RawToken);
            using HttpResponseMessage wrongScopeResp = await client.SendAsync(wrongScopeReq, ct);
            _ = wrongScopeResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

            // 5. Arbitrary external image URL (in imageUrl or providerIconKey) -> 400 Bad Request.
            foreach (object payload in new object[]
            {
                new { tokens = new[] { new { imageUrl = "https://evil.example/a.png" } } },
                new { tokens = new[] { new { providerIconKey = "https://evil.example/a.png" } } },
                new { tokens = new[] { new { providerIconKey = "data:image/svg+xml,<svg/>" } } },
                new { tokens = new[] { new { providerIconKey = "//cdn.example/x.png" } } },
            })
            {
                using HttpRequestMessage evilReq = new(HttpMethod.Post, url)
                {
                    Content = JsonContent.Create(payload),
                };
                evilReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", dropToken.RawToken);
                using HttpResponseMessage evilResp = await client.SendAsync(evilReq, ct);
                _ = evilResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            }

            // 6. Valid Media VFS AssetId + built-in + cached provider icon key -> 200 OK.
            using HttpRequestMessage okReq = new(HttpMethod.Post, url)
            {
                Content = JsonContent.Create(new
                {
                    tokens = new object[]
                    {
                        new { mediaAssetId },
                        new { providerIconKey = "builtin:coin" },
                        new { providerIconKey = "twitch:cheer:100:dark" },
                    },
                    actorDisplayName = "StreamFan",
                    amount = 100,
                    sourcePlatform = "twitch",
                }),
            };
            okReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", dropToken.RawToken);
            using HttpResponseMessage okResp = await client.SendAsync(okReq, ct);
            _ = okResp.StatusCode.Should().Be(HttpStatusCode.OK);

            using JsonDocument doc = JsonDocument.Parse(await okResp.Content.ReadAsStringAsync(ct));
            _ = doc.RootElement.GetProperty("accepted").GetBoolean().Should().BeTrue();
            _ = doc.RootElement.GetProperty("droppedCount").GetInt32().Should().Be(3);
            _ = doc.RootElement.GetProperty("activeBodyCount").GetInt32().Should().Be(3);
        }
    }

    /// <summary>
    /// Verifies <c>GET /overlay/{overlayId}</c> includes <c>/js/overlay-cup-physics.js</c> locally
    /// and <see cref="OverlayResolverHelper.BuildSnapshotAsync"/> includes persisted cup state for reload restoration.
    /// </summary>
    [Fact]
    [Trait("Member", "BuildSnapshotAsync")]
    public async Task OverlaySnapshotAndRendererHtml_IncludeCupPhysicsScriptAndPersistedCups()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 20, 19, 0, 0, TimeSpan.Zero));

        SqliteTestDb dbHarness = new();
        await using (dbHarness.ConfigureAwait(true))
        {
            Guid ownerId = Guid.CreateVersion7();
            Guid workspaceId = Guid.NewGuid();
            Guid overlayId = Guid.CreateVersion7();

            Workspace workspace = new()
            {
                Id = workspaceId,
                OwnerUserId = ownerId,
                Name = "Overlay Snapshot Workspace",
                Slug = $"snapshot-cup-{workspaceId:N}",
                PrimaryPlatformId = "twitch",
            };
            WorkspaceOverlay overlay = new()
            {
                Id = overlayId,
                WorkspaceId = workspaceId,
                Name = "Bits Cup Scene",
                Slug = "bits-cup-scene",
                Width = 1920,
                Height = 1080,
                Revision = 1,
                DefinitionJson = "{}",
                CreatedAtUtc = fakeTime.GetUtcNow(),
                UpdatedAtUtc = fakeTime.GetUtcNow(),
            };

            StreamActionsDbContext db = await dbHarness.CreateDbContextAsync(ct).ConfigureAwait(true);
            await using (db.ConfigureAwait(true))
            {
                _ = db.PanelUsers.Add(new PanelUser
                {
                    Id = ownerId,
                    DisplayName = "Snapshot Owner",
                    CreatedAtUtc = fakeTime.GetUtcNow(),
                });
                _ = db.Workspaces.Add(workspace);
                _ = db.WorkspaceOverlays.Add(overlay);
                _ = await db.SaveChangesAsync(ct);
            }

            using OverlayCupService cupService = new(dbHarness, new OverlayCupIconRegistry(), timeProvider: fakeTime);
            _ = await cupService.DropTokensAsync(
                new CupDropRequest(workspaceId, "bits", [new CupTokenVisual(ProviderIconKey: "builtin:star")]),
                ct);

            ServiceCollection sc = new();
            _ = sc.AddSingleton<IWorkspaceStore>(new StubWorkspaceStore(workspace));
            _ = sc.AddSingleton<IOverlayCupService>(cupService);
            _ = sc.AddSingleton<TimeProvider>(fakeTime);
            await using ServiceProvider sp = sc.BuildServiceProvider();

            OverlaySnapshotDto snapshot = await OverlayResolverHelper.BuildSnapshotAsync(sp, overlay, workspace, ct);
            _ = snapshot.Cups.Should().NotBeNull();
            _ = snapshot.Cups!.Should().ContainSingle(static c => c.CupSlug == "bits" && c.ActiveTokens.Count == 1);

            // Verify GET /overlay/{id} references /js/overlay-cup-physics.js locally.
            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            _ = builder.WebHost.UseKestrel(static opt => opt.Listen(IPAddress.Loopback, 0));
            _ = builder.Services.AddSingleton<IWorkspaceStore>(new StubWorkspaceStore(workspace));
            _ = builder.Services.AddSingleton<IWorkspaceOverlayService>(new SingleOverlayServiceStub(overlay));
            _ = builder.Services.AddSingleton<OverlayCspBuilder>();
            _ = builder.Services.AddRateLimiter(static options =>
                _ = options.AddPolicy(RateLimitPolicyNames.PublicOverlay, static _ => RateLimitPartition.GetNoLimiter("test")));

            await using WebApplication app = builder.Build();
            _ = app.UseRateLimiter();
            _ = app.MapOverlayEndpoints();
            await app.StartAsync(ct);

            string baseUrl = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using HttpClient client = new() { BaseAddress = new Uri(baseUrl) };
            string html = await client.GetStringAsync(new Uri($"/overlay/{overlayId:D}", UriKind.Relative), ct);

            _ = html.Should().Contain("/js/overlay-cup-physics.js");
            _ = html.Should().Contain("/js/overlay-renderer.js");
        }
    }

    #endregion MapOverlayCupEndpoints

    private sealed class SqliteTestDb : IDbContextFactory<StreamActionsDbContext>, IAsyncDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly DbContextOptions<SqliteStreamActionsDbContext> _options;

        public SqliteTestDb()
        {
            this._connection = new SqliteConnection("Data Source=:memory:");
            this._connection.Open();
            DbContextOptionsBuilder<SqliteStreamActionsDbContext> optionsBuilder = new();
            _ = StreamActionsDbContext.ConfigureDefaultOptions(optionsBuilder).UseSqlite(this._connection);
            this._options = optionsBuilder.Options;
            using SqliteStreamActionsDbContext db = new(this._options);
            _ = db.Database.EnsureCreated();
        }

        public StreamActionsDbContext CreateDbContext() => new SqliteStreamActionsDbContext(this._options);

        public Task<StreamActionsDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(this.CreateDbContext());

        public ValueTask DisposeAsync() => this._connection.DisposeAsync();
    }

    /// <summary>
    /// In-memory <see cref="IVerifierTokenStore"/> for cup endpoint tests.
    /// </summary>
    private sealed class InMemoryTokenStore : IVerifierTokenStore
    {
        /// <summary>
        /// Stored verifier tokens keyed by identifier.
        /// </summary>
        private readonly ConcurrentDictionary<Guid, WorkspaceVerifierToken> _tokens = new();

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
        public ValueTask<bool> RevokeAsync(Guid workspaceId, Guid tokenId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(
                this._tokens.TryGetValue(tokenId, out WorkspaceVerifierToken? token)
                && token.WorkspaceId == workspaceId
                && this._tokens.TryRemove(tokenId, out _));

        /// <inheritdoc/>
        public ValueTask<WorkspaceVerifierToken?> RotateAsync(Guid workspaceId, Guid tokenId, string newTokenHashSha256, DateTimeOffset? newExpiresAtUtc, CancellationToken cancellationToken = default)
        {
            if (!this._tokens.TryGetValue(tokenId, out WorkspaceVerifierToken? token) || token.WorkspaceId != workspaceId)
            {
                return ValueTask.FromResult<WorkspaceVerifierToken?>(null);
            }

            token.TokenHashSha256 = newTokenHashSha256;
            token.ExpiresAtUtc = newExpiresAtUtc;
            token.LastUsedAtUtc = null;
            return ValueTask.FromResult<WorkspaceVerifierToken?>(token);
        }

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
    }

    /// <summary>
    /// Stub <see cref="IWorkspaceStore"/> returning a single configured workspace.
    /// </summary>
    private sealed class StubWorkspaceStore(Workspace workspace) : IWorkspaceStore
    {
        /// <inheritdoc/>
        public ValueTask<Workspace?> GetByIdAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<Workspace?>(workspaceId == workspace.Id ? workspace : null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Workspace>> GetByOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Workspace>> GetAllAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Workspace>>([workspace]);

        /// <inheritdoc/>
        public ValueTask<Workspace> CreateWorkspaceAsync(Workspace workspaceToCreate, WorkspacePlatform? primaryPlatform = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<Workspace> UpdateWorkspaceAsync(Workspace updated, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<bool> DeleteWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspacePlatform>> GetPlatformsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspacePlatform>>([]);

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform?> GetPlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspacePlatform?>(null);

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
    /// Stub <see cref="IInstanceSettingsService"/> returning fixed settings.
    /// </summary>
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
        public ValueTask UpdateAsync(InstanceSettings updated, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }

    private sealed class SingleOverlayServiceStub(WorkspaceOverlay overlay) : IWorkspaceOverlayService
    {
        public ValueTask<IReadOnlyList<WorkspaceOverlay>> ListAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceOverlay>>([overlay]);

        public ValueTask<WorkspaceOverlay?> GetByIdAsync(Guid workspaceId, Guid overlayId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(overlayId == overlay.Id ? overlay : null);

        public ValueTask<WorkspaceOverlay?> GetBySlugAsync(Guid workspaceId, string slug, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceOverlay?>(null);

        public ValueTask<OverlaySaveResult> CreateAsync(OverlayCreateRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask<OverlaySaveResult> SaveAsync(OverlaySaveRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask<bool> DeleteAsync(Guid workspaceId, Guid overlayId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        public ValueTask<OverlaySaveResult> DuplicateAsync(Guid workspaceId, Guid overlayId, string? newName = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask<string> ExportJsonAsync(Guid workspaceId, Guid overlayId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask<OverlaySaveResult> ImportJsonAsync(Guid workspaceId, string json, string? slugOverride = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
