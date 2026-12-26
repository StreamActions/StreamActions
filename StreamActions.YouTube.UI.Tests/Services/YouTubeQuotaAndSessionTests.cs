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
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Abstractions.Platforms;
using StreamActions.YouTube.Api;
using StreamActions.YouTube.Api.Common;
using StreamActions.YouTube.UI.Abstractions;
using StreamActions.YouTube.UI.Platforms;
using StreamActions.YouTube.UI.Plugins;
using StreamActions.YouTube.UI.Services;
using StreamActions.YouTube.UI.Tests.TestDoubles;
using System.Text.Json;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.YouTube.UI.Tests.Services;

/// <summary>
/// Unit and Kestrel integration tests for <see cref="YouTubeQuotaBudgetService"/>,
/// <see cref="YouTubeWorkspaceSessionProvider"/>, and <see cref="YouTubePlatformOAuthProvider"/>.
/// </summary>
public sealed class YouTubeQuotaAndSessionTests
{
    #region YouTubeQuotaBudgetService

    [Fact]
    [Trait("Member", "GetSnapshot")]
    public void QuotaBudgetIsolatesByClientIdComputesBackoffAndResetsAtPacificMidnight()
    {
        // 2026-06-15 06:59:00Z == 2026-06-14 23:59:00 PDT (UTC-7)
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 15, 6, 59, 0, TimeSpan.Zero));
        YouTubePluginOptions options = new()
        {
            DailyQuotaSoftCap = 7_500,
            DailyQuotaHardCap = 10_000,
        };
        YouTubeQuotaBudgetService budget = new(options, timeProvider);

        budget.RecordConsumption("client-a", "videos.list", 5_999);
        YouTubeQuotaSnapshot s1 = budget.GetSnapshot("client-a");
        _ = s1.PacificDate.Should().Be(new DateOnly(2026, 6, 14));
        _ = s1.SlowPollBackoffMultiplier.Should().Be(1.0);
        _ = s1.IsSoftCapReached.Should().BeFalse();
        _ = s1.IsHardCapReached.Should().BeFalse();

        budget.RecordConsumption("client-a", "videos.list", 1); // 6,000 == 60%
        _ = budget.GetSlowPollBackoffMultiplier("client-a").Should().Be(1.5);

        budget.RecordConsumption("client-a", "videos.list", 1_500); // 7,500 == 75% (soft cap)
        YouTubeQuotaSnapshot sSoft = budget.GetSnapshot("client-a");
        _ = sSoft.SlowPollBackoffMultiplier.Should().Be(2.0);
        _ = sSoft.IsSoftCapReached.Should().BeTrue();
        _ = sSoft.IsHardCapReached.Should().BeFalse();
        _ = budget.CanPollNonEssential("client-a").Should().BeTrue();

        budget.RecordConsumption("client-a", "videos.list", 1_500); // 9,000 == 90%
        _ = budget.GetSlowPollBackoffMultiplier("client-a").Should().Be(3.0);

        budget.RecordConsumption("client-a", "videos.update", 1_000); // 10,000 == hard cap
        _ = budget.GetSnapshot("client-a").IsHardCapReached.Should().BeTrue();
        _ = budget.CanPollNonEssential("client-a").Should().BeFalse();

        // Separate ClientId has completely isolated quota budget.
        _ = budget.GetSnapshot("client-b").UnitsUsed.Should().Be(0);
        _ = budget.CanPollNonEssential("client-b").Should().BeTrue();
        _ = budget.GetAllSnapshots().Should().ContainSingle(static s => s.ClientId == "client-a");

        // Advance 2 minutes -> 2026-06-15 07:01:00Z == 2026-06-15 00:01:00 PDT -> Pacific midnight rollover!
        timeProvider.Advance(TimeSpan.FromMinutes(2));
        YouTubeQuotaSnapshot rolledOver = budget.GetSnapshot("client-a");
        _ = rolledOver.PacificDate.Should().Be(new DateOnly(2026, 6, 15));
        _ = rolledOver.UnitsUsed.Should().Be(0);
        _ = rolledOver.SlowPollBackoffMultiplier.Should().Be(1.0);
        _ = budget.CanPollNonEssential("client-a").Should().BeTrue();
    }

    #endregion YouTubeQuotaBudgetService

    #region YouTubeWorkspaceSessionProvider

    [Fact]
    [Trait("Member", "GetSessionAsync")]
    public async Task WorkspaceSessionProviderIsolatesClientCredentialsWiresRefreshAndRecordsQuota()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero));
        YouTubeQuotaBudgetService quotaService = new(new YouTubePluginOptions(), timeProvider);
        StubPlatformSessionCredentialProvider credentialProvider = new();

        credentialProvider.CredentialsByWorkspace[workspaceId] = new PlatformWorkspaceSessionCredentials(
            BroadcasterId: "UC-channel-1",
            BroadcasterLogin: "@streamer",
            ExtraSettings: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            ScopeWorkspaceId: workspaceId,
            ResolvedRole: TokenRole.Broadcaster,
            Payload: new PlatformTokenPayload(
                AccessToken: "initial-access-token",
                RefreshToken: "refresh-token-1",
                ExpiresAtUtc: timeProvider.GetUtcNow().AddHours(1),
                Scopes: ["https://www.googleapis.com/auth/youtube"],
                TokenType: "Bearer",
                ClientId: "byo-client-1"),
            ClientId: "byo-client-1",
            ClientSecret: "byo-secret-1");

        credentialProvider.OnRefresh = (_, _, _, _) => ValueTask.FromResult<PlatformTokenPayload?>(
            new PlatformTokenPayload(
                AccessToken: "refreshed-access-token",
                RefreshToken: "refresh-token-1",
                ExpiresAtUtc: timeProvider.GetUtcNow().AddHours(2),
                Scopes: ["https://www.googleapis.com/auth/youtube"],
                TokenType: "Bearer",
                ClientId: "byo-client-1"));

        int authHeaderAttempt = 0;
        KestrelMockServer mockServer = await KestrelMockServer.StartAsync(async (ctx, _) =>
        {
            if (ctx.Request.Path == "/channels")
            {
                authHeaderAttempt++;
                if (authHeaderAttempt == 1)
                {
                    ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    await ctx.Response.WriteAsync("{\"error\":{\"message\":\"Expired\"}}").ConfigureAwait(false);
                    return;
                }

                ctx.Response.StatusCode = StatusCodes.Status200OK;
                await ctx.Response.WriteAsJsonAsync(new
                {
                    items = new[] { new { id = "UC-channel-1", snippet = new { title = "Streamer", customUrl = "@streamer" } } },
                }).ConfigureAwait(false);
                return;
            }

            ctx.Response.StatusCode = StatusCodes.Status404NotFound;
        }, ct);
        await using (mockServer.ConfigureAwait(true))
        {
            YouTubeWorkspaceSessionProvider provider = new(
                credentialProvider,
                quotaService,
                timeProvider,
                customBaseUri: mockServer.BaseUri);

            _ = await provider.GetSessionAsync(Guid.Empty, ct);

            YouTubeWorkspaceSessionLease? lease = await provider.GetSessionAsync(workspaceId, ct);
            _ = lease.Should().NotBeNull();
            await using (lease!.ConfigureAwait(true))
            {
                _ = lease.ChannelId.Should().Be("UC-channel-1");
                _ = lease.ChannelHandle.Should().Be("@streamer");
                _ = lease.ClientId.Should().Be("byo-client-1");
                _ = lease.YouTubeSession.CustomClientId.Should().Be("byo-client-1");
                _ = lease.YouTubeSession.CustomClientSecret.Should().Be("byo-secret-1");

                YouTubeListResponse<YouTube.Api.Channels.Channel>? res = await YouTube.Api.Channels.Channel
                    .GetAsync(lease.YouTubeSession, ids: ["UC-channel-1"]);

                _ = res.Should().NotBeNull();
                _ = res!.IsSuccessStatusCode.Should().BeTrue();
                _ = credentialProvider.RefreshCallCount.Should().Be(1);
                _ = mockServer.Requests.Should().Contain(static r => r.AuthorizationHeader == "Bearer refreshed-access-token");
                _ = quotaService.GetSnapshot("byo-client-1").UnitsUsed.Should().Be(1);
            }
        }
    }

    #endregion YouTubeWorkspaceSessionProvider

    #region YouTubePlatformOAuthProvider

    [Fact]
    [Trait("Member", "ExchangeCodeAsync")]
    public async Task OAuthProviderHonorsPerCallCredentialsForAuthorizeExchangeRefreshValidateAndRevoke()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero));
        string? priorGlobalClientId = YouTubeApi.ClientId;

        KestrelMockServer mockServer = await KestrelMockServer.StartAsync(async (ctx, _) =>
        {
            switch (ctx.Request.Path.Value)
            {
                case "/token":
                    ctx.Response.StatusCode = StatusCodes.Status200OK;
                    await ctx.Response.WriteAsync(JsonSerializer.Serialize(new
                    {
                        access_token = "yt-access-1",
                        refresh_token = "yt-refresh-1",
                        expires_in = 3600,
                        scope = "https://www.googleapis.com/auth/youtube https://www.googleapis.com/auth/youtube.readonly",
                        token_type = "Bearer",
                    })).ConfigureAwait(false);
                    return;

                case "/userinfo":
                    ctx.Response.StatusCode = StatusCodes.Status200OK;
                    await ctx.Response.WriteAsync(JsonSerializer.Serialize(new
                    {
                        sub = "google-sub-1",
                        name = "Google User",
                        email = "user@example.com",
                        email_verified = true,
                    })).ConfigureAwait(false);
                    return;

                case "/channels":
                    ctx.Response.StatusCode = StatusCodes.Status200OK;
                    await ctx.Response.WriteAsync(JsonSerializer.Serialize(new
                    {
                        items = new[]
                        {
                            new
                            {
                                id = "UC-broadcaster-9",
                                snippet = new { title = "My Channel", customUrl = "@mychannel" },
                            },
                        },
                    })).ConfigureAwait(false);
                    return;

                case "/tokeninfo":
                    ctx.Response.StatusCode = StatusCodes.Status200OK;
                    await ctx.Response.WriteAsync(JsonSerializer.Serialize(new
                    {
                        aud = "custom-oauth-client",
                        sub = "google-sub-1",
                        email = "user@example.com",
                        expires_in = 1800,
                        scope = "openid profile email",
                    })).ConfigureAwait(false);
                    return;

                case "/revoke":
                    ctx.Response.StatusCode = StatusCodes.Status200OK;
                    await ctx.Response.WriteAsync("{}").ConfigureAwait(false);
                    return;

                default:
                    ctx.Response.StatusCode = StatusCodes.Status404NotFound;
                    return;
            }
        }, ct);
        await using (mockServer.ConfigureAwait(true))
        {
            YouTubeOAuthEndpointOptions endpoints = new()
            {
                AuthorizeEndpoint = new Uri(mockServer.BaseUri, "authorize").ToString(),
                TokenEndpoint = new Uri(mockServer.BaseUri, "token").ToString(),
                RevokeEndpoint = new Uri(mockServer.BaseUri, "revoke").ToString(),
                TokenInfoEndpoint = new Uri(mockServer.BaseUri, "tokeninfo").ToString(),
                UserInfoEndpoint = new Uri(mockServer.BaseUri, "userinfo").ToString(),
                CustomApiBaseUri = mockServer.BaseUri,
                CustomOAuthBaseUri = mockServer.BaseUri,
            };

            using HttpClient httpClient = new();
            YouTubePlatformOAuthProvider oauth = new(endpoints, httpClient, timeProvider);

            _ = oauth.PlatformId.Should().Be("youtube");
            _ = oauth.DefaultLoginScopes.Should().BeEquivalentTo(["openid", "profile", "email"]);
            _ = oauth.DefaultBroadcasterScopes.Should().Contain("https://www.googleapis.com/auth/youtube");
            _ = oauth.DefaultBotScopes.Should().Contain("https://www.googleapis.com/auth/youtube.force-ssl");

            Uri authUri = oauth.BuildAuthorizationUri(
                "custom-oauth-client",
                new Uri("https://localhost/callback"),
                oauth.DefaultBroadcasterScopes,
                "state-xyz",
                forceVerify: true);
            _ = authUri.Query.Should().Contain("client_id=custom-oauth-client").And.Contain("prompt=consent");

            PlatformOAuthTokenResult exchanged = await oauth.ExchangeCodeAsync(
                "custom-oauth-client",
                "custom-oauth-secret",
                "auth-code-123",
                new Uri("https://localhost/callback"),
                cancellationToken: ct);

            _ = exchanged.AccessToken.Should().Be("yt-access-1");
            _ = exchanged.PlatformUserId.Should().Be("UC-broadcaster-9");
            _ = exchanged.PlatformUsername.Should().Be("@mychannel");
            _ = exchanged.DisplayName.Should().Be("My Channel");
            _ = mockServer.Requests.Should().Contain(static r =>
                r.Path == "/token"
                && r.Body.Contains("client_id=custom-oauth-client", StringComparison.Ordinal)
                && r.Body.Contains("client_secret=custom-oauth-secret", StringComparison.Ordinal));

            PlatformOAuthTokenResult refreshed = await oauth.RefreshTokenAsync(
                "custom-oauth-client",
                "custom-oauth-secret",
                "yt-refresh-1",
                ct);
            _ = refreshed.AccessToken.Should().Be("yt-access-1");

            PlatformTokenValidationResult validated = await oauth.ValidateTokenAsync("yt-access-1", ct);
            _ = validated.IsValid.Should().BeTrue();
            _ = validated.ClientId.Should().Be("custom-oauth-client");
            _ = validated.PlatformUserId.Should().Be("google-sub-1");

            await oauth.RevokeTokenAsync("custom-oauth-client", "yt-refresh-1", ct);
            _ = mockServer.Requests.Should().Contain(static r => r.Path == "/revoke");
            _ = YouTubeApi.ClientId.Should().Be(priorGlobalClientId);
        }
    }

    #endregion YouTubePlatformOAuthProvider
}
