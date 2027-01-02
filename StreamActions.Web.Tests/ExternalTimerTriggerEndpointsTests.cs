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
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Security;
using StreamActions.Core.Timers;
using StreamActions.Core.Workspaces;
using StreamActions.Web.Endpoints;
using StreamActions.Web.Security;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.RateLimiting;
using Xunit;

namespace StreamActions.Web.Tests;

/// <summary>
/// Kestrel minimal server tests for <see cref="ExternalTimerTriggerEndpoints"/>.
/// </summary>
public sealed class ExternalTimerTriggerEndpointsTests
{
    #region MapExternalTimerTriggerEndpoints

    /// <summary>
    /// Verifies verifier token scope enforcement (<c>401</c>/<c>403</c>), <c>increaseDuration</c> parsing via
    /// <see cref="StreamActions.Common.Util.DurationStringToTimeSpan"/>, <c>increaseSeconds</c> overrides,
    /// fallback to <see cref="WorkspaceCountdownTimer.DefaultExternalAppIncreaseSeconds"/>,
    /// <c>400 Bad Request</c> on invalid/non-positive durations, and trigger history log creation over Kestrel.
    /// </summary>
    [Fact]
    [Trait("Member", "MapExternalTimerTriggerEndpoints")]
    public async Task ExternalTimerTriggerEndpoint_EnforcesScopesDurationsAndHistoryOverKestrel()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
        Guid workspaceId = Guid.NewGuid();
        Workspace workspace = new()
        {
            Id = workspaceId,
            OwnerUserId = Guid.NewGuid(),
            Name = "Kestrel Timer Workspace",
            PrimaryPlatformId = "twitch",
        };

        InMemoryTokenStore tokenStore = new();
        VerifierTokenService tokenService = new(
            tokenStore,
            new StubWorkspaceStore(workspace),
            new StubInstanceSettingsService(new InstanceSettings()),
            fakeTime);

        VerifierTokenCreationResult triggerToken = await tokenService.CreateTokenAsync(
            new CreateVerifierTokenRequest(workspaceId, "Timer Trigger App", [VerifierTokenScopes.ApiTimersTrigger]),
            ct);
        VerifierTokenCreationResult wrongScopeToken = await tokenService.CreateTokenAsync(
            new CreateVerifierTokenRequest(workspaceId, "Read Only", [VerifierTokenScopes.ApiCommandsRead]),
            ct);

        using CountdownTimerService timerService = new(timeProvider: fakeTime);
        WorkspaceCountdownTimer timer = await timerService.CreateTimerAsync(
            new CreateCountdownTimerRequest(
                workspaceId,
                "Subathon",
                "subathon",
                InitialDurationSeconds: 600,
                DefaultExternalAppIncreaseSeconds: 45),
            ct);
        _ = await timerService.StartAsync(workspaceId, timer.Id, ct);

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseKestrel(static options => options.Listen(IPAddress.Loopback, 0));
        _ = builder.Services.AddSingleton<IVerifierTokenService>(tokenService);
        _ = builder.Services.AddSingleton<ICountdownTimerService>(timerService);
        _ = builder.Services.AddSingleton<TimeProvider>(fakeTime);
        _ = builder.Services.AddRateLimiter(static options =>
            _ = options.AddPolicy(RateLimitPolicyNames.ApiVerifier, static _ => RateLimitPartition.GetNoLimiter("test")));

        await using WebApplication app = builder.Build();
        _ = app.UseRateLimiter();
        _ = app.MapExternalTimerTriggerEndpoints();
        await app.StartAsync(ct);

        string baseUrl = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        using HttpClient client = new() { BaseAddress = new Uri(baseUrl) };
        string url = $"/api/v1/workspaces/{workspaceId}/timers/subathon/trigger";

        // 1. Missing token -> 401.
        using HttpResponseMessage missingResp = await client.PostAsJsonAsync(url, new { appName = "Deck" }, ct);
        _ = missingResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 2. Wrong scope -> 403.
        using HttpRequestMessage wrongScopeReq = new(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(new { appName = "Deck" }),
        };
        wrongScopeReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", wrongScopeToken.RawToken);
        using HttpResponseMessage wrongScopeResp = await client.SendAsync(wrongScopeReq, ct);
        _ = wrongScopeResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 3. Invalid duration string -> 400 Bad Request.
        using HttpRequestMessage badDurationReq = new(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(new { appName = "Deck", increaseDuration = "not-a-duration" }),
        };
        badDurationReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", triggerToken.RawToken);
        using HttpResponseMessage badDurationResp = await client.SendAsync(badDurationReq, ct);
        _ = badDurationResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 4. Non-positive increaseSeconds -> 400 Bad Request.
        using HttpRequestMessage zeroSecReq = new(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(new { appName = "Deck", increaseSeconds = 0 }),
        };
        zeroSecReq.Headers.Add(VerifierTokenEndpointAuth.TokenHeaderName, triggerToken.RawToken);
        using HttpResponseMessage zeroSecResp = await client.SendAsync(zeroSecReq, ct);
        _ = zeroSecResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 5. Fallback to DefaultExternalAppIncreaseSeconds (45s).
        using HttpRequestMessage defaultReq = new(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(new { appName = "StreamDeck", viewerName = "Alice", eventDescription = "Button Press" }),
        };
        defaultReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", triggerToken.RawToken);
        using HttpResponseMessage defaultResp = await client.SendAsync(defaultReq, ct);
        _ = defaultResp.StatusCode.Should().Be(HttpStatusCode.OK);
        using JsonDocument? defaultJson = await defaultResp.Content.ReadFromJsonAsync<JsonDocument>(ct);
        _ = defaultJson!.RootElement.GetProperty("appliedDeltaSeconds").GetInt64().Should().Be(45);

        // 6. Explicit increaseSeconds (+30s).
        using HttpRequestMessage secReq = new(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(new { appName = "Webhook", viewerName = "Bob", increaseSeconds = 30 }),
        };
        secReq.Headers.Add(VerifierTokenEndpointAuth.TokenHeaderName, triggerToken.RawToken);
        using HttpResponseMessage secResp = await client.SendAsync(secReq, ct);
        _ = secResp.StatusCode.Should().Be(HttpStatusCode.OK);
        using JsonDocument? secJson = await secResp.Content.ReadFromJsonAsync<JsonDocument>(ct);
        _ = secJson!.RootElement.GetProperty("appliedDeltaSeconds").GetInt64().Should().Be(30);

        // 7. Duration string ("1m30s" = 90s) via Util.DurationStringToTimeSpan.
        using HttpRequestMessage durReq = new(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(new { appName = "Tiltify", viewerName = "Carol", eventDescription = "Charity Bonus", increaseDuration = "1m30s" }),
        };
        durReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", triggerToken.RawToken);
        using HttpResponseMessage durResp = await client.SendAsync(durReq, ct);
        _ = durResp.StatusCode.Should().Be(HttpStatusCode.OK);
        using JsonDocument? durJson = await durResp.Content.ReadFromJsonAsync<JsonDocument>(ct);
        _ = durJson!.RootElement.GetProperty("appliedDeltaSeconds").GetInt64().Should().Be(90);
        _ = durJson.RootElement.GetProperty("remainingSeconds").GetInt64().Should().Be(765);

        // Verify trigger history entries persisted with ExternalAppName and ViewerName.
        IReadOnlyList<WorkspaceCountdownTimerHistoryEntry> history = await timerService.GetTriggerHistoryAsync(workspaceId, timer.Id, cancellationToken: ct);
        _ = history.Should().HaveCount(3);
        _ = history.Should().Contain(static h => h.ExternalAppName == "Tiltify" && h.ViewerName == "Carol" && h.AppliedDeltaSeconds == 90);
        _ = history.Should().Contain(static h => h.ExternalAppName == "StreamDeck" && h.ViewerName == "Alice" && h.AppliedDeltaSeconds == 45);
    }

    #endregion

    private sealed class InMemoryTokenStore : IVerifierTokenStore
    {
        private readonly Dictionary<Guid, WorkspaceVerifierToken> _tokens = [];

        public ValueTask<WorkspaceVerifierToken> CreateAsync(WorkspaceVerifierToken token, CancellationToken cancellationToken = default)
        {
            this._tokens[token.Id] = token;
            return ValueTask.FromResult(token);
        }

        public ValueTask<WorkspaceVerifierToken?> GetByIdAsync(Guid workspaceId, Guid tokenId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._tokens.TryGetValue(tokenId, out WorkspaceVerifierToken? t) && t.WorkspaceId == workspaceId ? t : null);

        public ValueTask<WorkspaceVerifierToken?> GetByHashAsync(string tokenHashSha256, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._tokens.Values.FirstOrDefault(t => string.Equals(t.TokenHashSha256, tokenHashSha256, StringComparison.Ordinal)));

        public ValueTask<IReadOnlyList<WorkspaceVerifierToken>> ListByWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceVerifierToken>>([.. this._tokens.Values.Where(t => t.WorkspaceId == workspaceId)]);

        public ValueTask<bool> RevokeAsync(Guid workspaceId, Guid tokenId, CancellationToken cancellationToken = default)
        {
            if (this._tokens.TryGetValue(tokenId, out WorkspaceVerifierToken? token) && token.WorkspaceId == workspaceId)
            {
                _ = this._tokens.Remove(tokenId);
                return ValueTask.FromResult(true);
            }

            return ValueTask.FromResult(false);
        }

        public ValueTask<WorkspaceVerifierToken?> RotateAsync(Guid workspaceId, Guid tokenId, string newTokenHashSha256, DateTimeOffset? newExpiresAtUtc, CancellationToken cancellationToken = default)
        {
            if (!this._tokens.TryGetValue(tokenId, out WorkspaceVerifierToken? token) || token.ScopeLevel != VerifierTokenOwnerScope.Workspace || token.WorkspaceId != workspaceId)
            {
                return ValueTask.FromResult<WorkspaceVerifierToken?>(null);
            }

            token.TokenHashSha256 = newTokenHashSha256;
            token.ExpiresAtUtc = newExpiresAtUtc;
            token.LastUsedAtUtc = null;
            return ValueTask.FromResult<WorkspaceVerifierToken?>(token);
        }

        public ValueTask<WorkspaceVerifierToken?> GetRootByIdAsync(Guid tokenId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceVerifierToken?>(null);

        public ValueTask<IReadOnlyList<WorkspaceVerifierToken>> ListRootTokensAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceVerifierToken>>([]);

        public ValueTask<bool> RevokeRootAsync(Guid tokenId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        public ValueTask<WorkspaceVerifierToken?> RotateRootAsync(Guid tokenId, string newTokenHashSha256, DateTimeOffset? newExpiresAtUtc, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceVerifierToken?>(null);

        public ValueTask TouchLastUsedAsync(Guid tokenId, DateTimeOffset lastUsedAtUtc, CancellationToken cancellationToken = default)
        {
            if (this._tokens.TryGetValue(tokenId, out WorkspaceVerifierToken? token))
            {
                token.LastUsedAtUtc = lastUsedAtUtc;
            }

            return ValueTask.CompletedTask;
        }
    }

    private sealed class StubWorkspaceStore(Workspace workspace) : IWorkspaceStore
    {
        public ValueTask<Workspace?> GetByIdAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<Workspace?>(workspaceId == workspace.Id ? workspace : null);

        public ValueTask<IReadOnlyList<Workspace>> GetByOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<IReadOnlyList<Workspace>> GetAllAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<Workspace>>([workspace]);
        public ValueTask<Workspace> CreateWorkspaceAsync(Workspace workspaceToCreate, WorkspacePlatform? primaryPlatform = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<Workspace> UpdateWorkspaceAsync(Workspace updated, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<bool> DeleteWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<IReadOnlyList<WorkspacePlatform>> GetPlatformsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspacePlatform>>([]);
        public ValueTask<WorkspacePlatform?> GetPlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspacePlatform?>(null);
        public ValueTask<WorkspacePlatform> UpsertPlatformAsync(WorkspacePlatform platform, string? plaintextCustomClientSecret = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<WorkspacePlatform> SetCustomOAuthAppAsync(Guid workspaceId, string platformId, string? clientId, string? clientSecret, Uri? redirectUri = null, bool clearClientSecret = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<PlatformOAuthAppCredentials?> GetCustomOAuthAppAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<bool> RemovePlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class StubInstanceSettingsService(InstanceSettings settings) : IInstanceSettingsService
    {
        public event EventHandler<InstanceSettingsChangedEventArgs>? SettingsChanged
        {
            add { }
            remove { }
        }

        public ValueTask<InstanceSettings> GetAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(settings);
        public ValueTask UpdateAsync(InstanceSettings updated, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }
}
