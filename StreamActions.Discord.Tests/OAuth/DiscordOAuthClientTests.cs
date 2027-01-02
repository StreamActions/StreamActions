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

using Microsoft.Extensions.Time.Testing;
using StreamActions.Discord.Exceptions;
using StreamActions.Discord.Tests.Infrastructure;
using System.Collections.Specialized;
using System.Net;
using System.Web;

namespace StreamActions.Discord.Tests.OAuth;

/// <summary>
/// Offline integration tests for <see cref="DiscordOAuthClient"/> backed by <see cref="DiscordKestrelServerFixture"/>.
/// </summary>
public sealed class DiscordOAuthClientTests : IClassFixture<DiscordKestrelServerFixture>
{
    #region Private Fields

    /// <summary>
    /// Expected OAuth2 scopes for authorization tests.
    /// </summary>
    private static readonly string[] _authScopes = ["identify", "guilds"];

    /// <summary>
    /// The shared Kestrel loopback server fixture.
    /// </summary>
    private readonly DiscordKestrelServerFixture _server;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordOAuthClientTests"/> class.
    /// </summary>
    /// <param name="server">The Kestrel loopback server fixture.</param>
    public DiscordOAuthClientTests(DiscordKestrelServerFixture server)
    {
        this._server = server;
        this._server.Reset();
    }

    #endregion Public Constructors

    #region BuildAuthorizeUri

    [Fact]
    [Trait("Member", "BuildAuthorizeUri")]
    public void BuildAuthorizeUri_WithPkceBotPermissionsAndGuildSelection_GeneratesExpectedQueryParameters()
    {
        using DiscordOAuthClient client = this._server.CreateOAuthClient();
        string verifier = DiscordOAuthClient.GenerateCodeVerifier(32);
        string challenge = DiscordOAuthClient.ComputeCodeChallengeS256(verifier);

        DiscordPermissions botPermissions = DiscordPermissions.SendMessages | DiscordPermissions.ManageRoles | DiscordPermissions.ModerateMembers;
        Uri authorizeUri = client.BuildAuthorizeUri(
            clientId: "123456789012345678",
            redirectUri: new Uri("https://localhost:5001/oauth/discord/callback"),
            scopes: ["identify", "bot", "applications.commands"],
            state: "opaque-csrf-state",
            codeChallenge: challenge,
            permissions: botPermissions,
            guildId: "987654321098765432",
            disableGuildSelect: true,
            prompt: "consent");

        NameValueCollection query = HttpUtility.ParseQueryString(authorizeUri.Query);
        query["client_id"].Should().Be("123456789012345678");
        query["redirect_uri"].Should().Be("https://localhost:5001/oauth/discord/callback");
        query["response_type"].Should().Be("code");
        query["scope"].Should().Be("identify bot applications.commands");
        query["state"].Should().Be("opaque-csrf-state");
        query["code_challenge"].Should().Be(challenge);
        query["code_challenge_method"].Should().Be("S256");
        query["permissions"].Should().Be(((ulong)botPermissions).ToString(System.Globalization.CultureInfo.InvariantCulture));
        query["guild_id"].Should().Be("987654321098765432");
        query["disable_guild_select"].Should().Be("true");
        query["prompt"].Should().Be("consent");

        // Minimal BuildAuthorizeUri without optional parameters.
        Uri minimalUri = client.BuildAuthorizeUri("123456789012345678", new Uri("https://localhost/cb"), ["identify"]);
        NameValueCollection minimalQuery = HttpUtility.ParseQueryString(minimalUri.Query);
        minimalQuery["state"].Should().BeNull();
        minimalQuery["guild_id"].Should().BeNull();
    }

    [Fact]
    [Trait("Member", "ComputeCodeChallengeS256")]
    public async Task GenerateCodeVerifierAndComputeChallenge_ValidatesBoundsAndCharacters()
    {
        Action invalidLength = () => DiscordOAuthClient.GenerateCodeVerifier(16);
        invalidLength.Should().Throw<ArgumentOutOfRangeException>();

        Action shortVerifier = () => DiscordOAuthClient.ComputeCodeChallengeS256("too-short");
        shortVerifier.Should().Throw<ArgumentException>();

        Action invalidChars = () => DiscordOAuthClient.ComputeCodeChallengeS256(new string('!', 50));
        invalidChars.Should().Throw<ArgumentException>();

        Action emptyVerifier = () => DiscordOAuthClient.ComputeCodeChallengeS256(" ");
        emptyVerifier.Should().Throw<ArgumentNullException>();

        using HttpClient customHttp = new();
        using DiscordOAuthClient clientWithCustomHttp = new(new DiscordOAuthClientOptions { HttpClient = customHttp });
        Action badClientId = () => clientWithCustomHttp.BuildAuthorizeUri(" ", new Uri("https://localhost/cb"), ["identify"]);
        badClientId.Should().Throw<ArgumentNullException>();

        Action emptyScopes = () => clientWithCustomHttp.BuildAuthorizeUri("cid", new Uri("https://localhost/cb"), [" "]);
        emptyScopes.Should().Throw<ArgumentNullException>();

        Action emptyRespType = () => clientWithCustomHttp.BuildAuthorizeUri("cid", new Uri("https://localhost/cb"), ["identify"], responseType: " ");
        emptyRespType.Should().Throw<ArgumentNullException>();

        // Default constructor uses internal pooled HttpClient and disposes cleanly.
        using DiscordOAuthClient defaultClient = new();
        Func<Task> blankTokenLookup = () => defaultClient.GetCurrentAuthorizationAsync(" ");
        await blankTokenLookup.Should().ThrowAsync<ArgumentNullException>();
        Func<Task> blankRefresh = () => defaultClient.RefreshTokenAsync(" ", "s", "r");
        await blankRefresh.Should().ThrowAsync<ArgumentNullException>();
        Func<Task> blankSecret = () => defaultClient.RefreshTokenAsync("c", " ", "r");
        await blankSecret.Should().ThrowAsync<ArgumentNullException>();
        Func<Task> blankRt = () => defaultClient.RefreshTokenAsync("c", "s", " ");
        await blankRt.Should().ThrowAsync<ArgumentNullException>();
        Func<Task> blankRevoke = () => defaultClient.RevokeTokenAsync("c", "s", " ");
        await blankRevoke.Should().ThrowAsync<ArgumentNullException>();
        Func<Task> blankCode = () => defaultClient.ExchangeCodeAsync("c", "s", " ", new Uri("https://localhost/cb"));
        await blankCode.Should().ThrowAsync<ArgumentNullException>();
        Func<Task> blankCid = () => defaultClient.ExchangeCodeAsync(" ", "s", "code", new Uri("https://localhost/cb"));
        await blankCid.Should().ThrowAsync<ArgumentNullException>();
        Func<Task> blankCsec = () => defaultClient.ExchangeCodeAsync("c", " ", "code", new Uri("https://localhost/cb"));
        await blankCsec.Should().ThrowAsync<ArgumentNullException>();
        Func<Task> blankRevokeCid = () => defaultClient.RevokeTokenAsync(" ", "s", "tok");
        await blankRevokeCid.Should().ThrowAsync<ArgumentNullException>();
        Func<Task> blankRevokeSec = () => defaultClient.RevokeTokenAsync("c", " ", "tok");
        await blankRevokeSec.Should().ThrowAsync<ArgumentNullException>();
    }

    #endregion BuildAuthorizeUri

    #region ExchangeCodeAsync

    [Fact]
    [Trait("Member", "ExchangeCodeAsync")]
    public async Task ExchangeCodeAsync_WithValidCodeAndPkceVerifier_PostsFormAndReturnsTokenResponse()
    {
        this._server.MapJson("POST", "/api/oauth2/token", 200, new
        {
            access_token = "discord-access-token",
            token_type = "Bearer",
            expires_in = 604800,
            refresh_token = "discord-refresh-token",
            scope = "identify bot",
            guild = new { id = "111222333444555666", name = "Test Guild" }
        });

        using DiscordOAuthClient client = this._server.CreateOAuthClient();
        string verifier = DiscordOAuthClient.GenerateCodeVerifier();
        DiscordOAuthTokenResponse response = await client.ExchangeCodeAsync(
            "client-id-1",
            "client-secret-1",
            "auth-code-1",
            new Uri("https://localhost:5001/callback"),
            verifier);

        response.IsSuccessStatusCode.Should().BeTrue();
        response.AccessToken.Should().Be("discord-access-token");
        response.RefreshToken.Should().Be("discord-refresh-token");
        response.ExpiresInSeconds.Should().Be(604800);
        response.Guild!.Name.Should().Be("Test Guild");

        RecordedDiscordHttpRequest recorded = this._server.LastRequest!;
        recorded.Method.Should().Be("POST");
        recorded.Path.Should().Be("/api/oauth2/token");
        recorded.Body.Should().Contain("grant_type=authorization_code");
        recorded.Body.Should().Contain($"code_verifier={Uri.EscapeDataString(verifier)}");

        FakeTimeProvider clock = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        DiscordToken token = DiscordToken.FromOAuthResponse(response, clock);
        token.AccessToken.Should().Be("discord-access-token");
        token.ExpiresAtUtc.Should().Be(clock.GetUtcNow().AddSeconds(604800));
        token.Scopes.Should().Equal("identify", "bot");
    }

    #endregion ExchangeCodeAsync

    #region RefreshTokenAsync

    [Fact]
    [Trait("Member", "RefreshTokenAsync")]
    public async Task RefreshTokenAsync_WithValidRefreshToken_ReturnsNewTokens()
    {
        this._server.MapJson("POST", "/api/oauth2/token", 200, new
        {
            access_token = "new-access",
            token_type = "Bearer",
            expires_in = 3600,
            refresh_token = "new-refresh",
            scope = "identify"
        });

        using DiscordOAuthClient client = this._server.CreateOAuthClient();
        DiscordOAuthTokenResponse refreshed = await client.RefreshTokenAsync("cid", "csecret", "old-refresh");

        refreshed.AccessToken.Should().Be("new-access");
        refreshed.RefreshToken.Should().Be("new-refresh");
        this._server.LastRequest!.Body.Should().Contain("grant_type=refresh_token").And.Contain("refresh_token=old-refresh");
    }

    #endregion RefreshTokenAsync

    #region RevokeTokenAsync

    [Fact]
    [Trait("Member", "RevokeTokenAsync")]
    public async Task RevokeTokenAsync_SucceedsOn200AndThrowsOnError()
    {
        this._server.MapJson("POST", "/api/oauth2/token/revoke", 200, new { });
        using DiscordOAuthClient client = this._server.CreateOAuthClient();

        await client.RevokeTokenAsync("cid", "csecret", "tok-123", "access_token");
        this._server.LastRequest!.Body.Should().Contain("token=tok-123").And.Contain("token_type_hint=access_token");

        this._server.MapJson("POST", "/api/oauth2/token/revoke", 400, new { error = "invalid_request" });
        Func<Task> act = () => client.RevokeTokenAsync("cid", "csecret", "tok-123");
        await act.Should().ThrowAsync<DiscordApiException>().Where(e => e.StatusCode == HttpStatusCode.BadRequest);
    }

    #endregion RevokeTokenAsync

    #region GetCurrentAuthorizationAsync

    [Fact]
    [Trait("Member", "GetCurrentAuthorizationAsync")]
    public async Task GetCurrentAuthorizationAsync_SendsBearerHeaderAndParsesAuthorization()
    {
        this._server.MapJson("GET", "/api/v10/oauth2/@me", 200, new
        {
            application = new { id = "111222333444555666", name = "StreamActions Bot" },
            scopes = _authScopes,
            expires = "2026-12-31T23:59:59+00:00",
            user = new { id = "222333444555666777", username = "streamer" }
        });

        using DiscordOAuthClient client = this._server.CreateOAuthClient();
        DiscordApplicationAuthorization auth = await client.GetCurrentAuthorizationAsync("bearer-token-xyz");

        auth.Application!.Name.Should().Be("StreamActions Bot");
        auth.Scopes.Should().Equal("identify", "guilds");
        auth.User!.Username.Should().Be("streamer");
        this._server.LastRequest!.Headers["Authorization"].Should().Be("Bearer bearer-token-xyz");

        this._server.MapJson("GET", "/api/v10/oauth2/@me", 401, new { message = "401: Unauthorized" });
        Func<Task> unauthorized = () => client.GetCurrentAuthorizationAsync("bad-token");
        await unauthorized.Should().ThrowAsync<DiscordApiException>().Where(e => e.StatusCode == HttpStatusCode.Unauthorized);

        this._server.MapJson("POST", "/api/oauth2/token", 200, new { access_token = "no-pkce" });
        DiscordOAuthTokenResponse withoutPkce = await client.ExchangeCodeAsync("cid", "csec", "code1", new Uri("https://localhost/cb"));
        withoutPkce.AccessToken.Should().Be("no-pkce");
    }

    #endregion GetCurrentAuthorizationAsync
}
