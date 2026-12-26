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

using Microsoft.Extensions.Time.Testing;
using StreamActions.YouTube.Exceptions;
using StreamActions.YouTube.Tests.Infrastructure;
using System.Collections.Specialized;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Web;

namespace StreamActions.YouTube.Tests.OAuth;

/// <summary>
/// Unit and Kestrel loopback tests for Google OAuth 2.0, OpenID Connect, scopes, and token redaction.
/// </summary>
[Collection("YouTubeKestrelCollection")]
public sealed class GoogleOAuthTests
{
    #region Private Fields

    /// <summary>
    /// Shared Kestrel loopback server fixture.
    /// </summary>
    private readonly YouTubeKestrelServerFixture _fixture;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="GoogleOAuthTests"/> class.
    /// </summary>
    /// <param name="fixture">The shared Kestrel loopback server fixture.</param>
    public GoogleOAuthTests(YouTubeKestrelServerFixture fixture)
    {
        this._fixture = fixture;
        this._fixture.Reset();
    }

    #endregion Public Constructors

    #region YouTubeScope

    [Fact]
    [Trait("Member", "YouTubeScope")]
    public void YouTubeScopeScopesContainsAllKnownGoogleAndYouTubeScopes()
    {
        _ = YouTubeScope.Scopes.Should().ContainKeys(
            "https://www.googleapis.com/auth/youtube",
            "https://www.googleapis.com/auth/youtube.readonly",
            "https://www.googleapis.com/auth/youtube.force-ssl",
            "https://www.googleapis.com/auth/youtube.upload",
            "https://www.googleapis.com/auth/youtube.channel-memberships.creator",
            "https://www.googleapis.com/auth/youtubepartner",
            "https://www.googleapis.com/auth/youtubepartner-channel-audit",
            "openid",
            "profile",
            "email");
        _ = YouTubeScope.Scopes.Should().HaveCount(10);
    }

    [Fact]
    [Trait("Member", "YouTubeScope")]
    public void YouTubeScopeJsonSerializationRoundTripsKnownAndUnknownScopes()
    {
        YouTubeScope[] scopes =
        [
            YouTubeScope.YouTubeReadonly,
            YouTubeScope.OpenId,
            YouTubeScope.CreateUnknown("https://www.googleapis.com/auth/custom.scope")
        ];

        string json = JsonSerializer.Serialize(scopes, YouTubeApi.SerializerOptions);
        YouTubeScope[]? roundTripped = JsonSerializer.Deserialize<YouTubeScope[]>(json, YouTubeApi.SerializerOptions);

        _ = roundTripped.Should().NotBeNull();
        _ = roundTripped!.Should().SatisfyRespectively(
            first => first.Should().BeSameAs(YouTubeScope.YouTubeReadonly),
            second => second.Should().BeSameAs(YouTubeScope.OpenId),
            third =>
            {
                _ = third.Name.Should().Be("https://www.googleapis.com/auth/custom.scope");
                _ = third.Description.Should().BeNull();
            });
    }

    [Fact]
    [Trait("Member", "YouTubeScope")]
    public void YouTubeScopeListJsonConverterReadsSpaceDelimitedStringAndArrayAndNull()
    {
        const string spaceDelimitedJson = """{"scope":"https://www.googleapis.com/auth/youtube.readonly openid custom.unknown"}""";
        const string arrayJson = """{"scope":["profile","email"]}""";
        const string emptyJson = """{"scope":"   "}""";
        const string nullJson = """{"scope":null}""";

        GoogleOAuthToken? spaceToken = JsonSerializer.Deserialize<GoogleOAuthToken>(spaceDelimitedJson, YouTubeApi.SerializerOptions);
        GoogleOAuthToken? arrayToken = JsonSerializer.Deserialize<GoogleOAuthToken>(arrayJson, YouTubeApi.SerializerOptions);
        GoogleOAuthToken? emptyToken = JsonSerializer.Deserialize<GoogleOAuthToken>(emptyJson, YouTubeApi.SerializerOptions);
        GoogleOAuthToken? nullToken = JsonSerializer.Deserialize<GoogleOAuthToken>(nullJson, YouTubeApi.SerializerOptions);

        _ = spaceToken!.Scopes.Should().Equal(
            YouTubeScope.YouTubeReadonly,
            YouTubeScope.OpenId,
            YouTubeScope.CreateUnknown("custom.unknown"));
        _ = arrayToken!.Scopes.Should().Equal(YouTubeScope.Profile, YouTubeScope.Email);
        _ = emptyToken!.Scopes.Should().BeEmpty();
        _ = nullToken!.Scopes.Should().BeNull();

        string serialized = JsonSerializer.Serialize(spaceToken, YouTubeApi.SerializerOptions);
        _ = serialized.Should().Contain("https://www.googleapis.com/auth/youtube.readonly openid custom.unknown");
    }

    #endregion YouTubeScope

    #region YouTubeToken

    [Fact]
    [Trait("Member", "YouTubeToken")]
    public void YouTubeTokenToStringRedactsSensitiveTokens()
    {
        YouTubeToken populated = new()
        {
            AccessToken = "secret-access-value",
            RefreshToken = "secret-refresh-value",
            IdToken = "secret-jwt-value",
            ChannelId = "UC123"
        };

        string populatedText = populated.ToString();
        string emptyText = YouTubeToken.Empty.ToString();

        _ = populatedText.Should().NotContain("secret-access-value");
        _ = populatedText.Should().NotContain("secret-refresh-value");
        _ = populatedText.Should().NotContain("secret-jwt-value");
        _ = populatedText.Should().Contain("AccessToken = [REDACTED]");
        _ = populatedText.Should().Contain("RefreshToken = [REDACTED]");
        _ = populatedText.Should().Contain("IdToken = [REDACTED]");
        _ = populatedText.Should().Contain("ChannelId = UC123");

        _ = emptyText.Should().Contain("AccessToken = [EMPTY]");
        _ = emptyText.Should().Contain("RefreshToken = [EMPTY]");
        _ = emptyText.Should().Contain("IdToken = [EMPTY]");
    }

    [Fact]
    [Trait("Member", "YouTubeToken")]
    public void YouTubeTokenIsExpiredUsesTimeProviderAndClockSkew()
    {
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 5, 1, 12, 0, 0, TimeSpan.Zero));
        YouTubeToken token = new()
        {
            AccessToken = "tok",
            Expires = new DateTime(2026, 5, 1, 12, 5, 0, DateTimeKind.Utc)
        };

        _ = token.IsExpired(timeProvider).Should().BeFalse();
        _ = token.IsExpired(timeProvider, TimeSpan.FromMinutes(6)).Should().BeTrue();

        timeProvider.Advance(TimeSpan.FromMinutes(5));
        _ = token.IsExpired(timeProvider).Should().BeTrue();

        YouTubeToken noExpiryToken = new() { AccessToken = "tok" };
        _ = noExpiryToken.IsExpired(timeProvider).Should().BeFalse();
    }

    [Fact]
    [Trait("Member", "YouTubeToken")]
    public void YouTubeTokenFromApiResponseAndScopeHelpersWorkAsExpected()
    {
        GoogleOAuthToken apiResponse = new()
        {
            AccessToken = "new-access",
            RefreshToken = null,
            ExpiresIn = 3600,
            Scopes = [YouTubeScope.YouTubeReadonly, YouTubeScope.OpenId],
            TokenType = "Bearer"
        };

        YouTubeToken oldToken = new()
        {
            AccessToken = "old-access",
            RefreshToken = "preserved-refresh",
            ChannelId = "UC_OWNER",
            IdToken = "preserved-id-token"
        };

        YouTubeToken refreshed = YouTubeToken.FromApiResponse(apiResponse, oldToken);

        _ = refreshed.AccessToken.Should().Be("new-access");
        _ = refreshed.RefreshToken.Should().Be("preserved-refresh");
        _ = refreshed.ChannelId.Should().Be("UC_OWNER");
        _ = refreshed.IdToken.Should().Be("preserved-id-token");
        _ = refreshed.HasScope("openid").Should().BeTrue();
        _ = refreshed.HasScope("").Should().BeFalse();
        _ = refreshed.HasAllScopes("openid", YouTubeScope.YouTubeReadonly.Name!).Should().BeTrue();
        _ = refreshed.HasAnyScope("email", "openid").Should().BeTrue();
        (string[] found, string[] missing) = refreshed.CheckScopes("openid", "email");
        _ = found.Should().Equal("openid");
        _ = missing.Should().Equal("email");
    }

    [Fact]
    [Trait("Member", "YouTubeToken")]
    public void YouTubeTokenAccessTokenBlankThrowsArgumentNullException()
    {
        Action act = () => _ = new YouTubeToken { AccessToken = "   " };
        _ = act.Should().Throw<ArgumentNullException>();
    }

    #endregion YouTubeToken

    #region BuildAuthorizationUri

    [Fact]
    [Trait("Member", "BuildAuthorizationUri")]
    public void BuildAuthorizationUriWithPkceOfflineAndPromptConstructsExpectedGoogleUri()
    {
        string verifier = GoogleOAuthToken.GenerateCodeVerifier();
        string challenge = GoogleOAuthToken.ComputeCodeChallenge(verifier);
        using YouTubeSession session = this._fixture.CreateSession();

        Uri uri = GoogleOAuthToken.BuildAuthorizationUri(
            "my-client-id",
            new Uri("https://localhost:5000/callback"),
            [YouTubeScope.YouTubeReadonly, YouTubeScope.OpenId],
            state: "csrf-state-123",
            offlineAccess: true,
            prompt: "consent",
            codeChallenge: challenge,
            loginHint: "creator@example.com",
            includeGrantedScopes: true,
            session: session);

        NameValueCollection query = HttpUtility.ParseQueryString(uri.Query);

        _ = uri.AbsolutePath.Should().Be("/oauth2/authorize");
        _ = query["response_type"].Should().Be("code");
        _ = query["client_id"].Should().Be("my-client-id");
        _ = query["redirect_uri"].Should().Be("https://localhost:5000/callback");
        _ = query["state"].Should().Be("csrf-state-123");
        _ = query["access_type"].Should().Be("offline");
        _ = query["prompt"].Should().Be("consent");
        _ = query["login_hint"].Should().Be("creator@example.com");
        _ = query["include_granted_scopes"].Should().Be("true");
        _ = query["code_challenge"].Should().Be(challenge);
        _ = query["code_challenge_method"].Should().Be("S256");
        _ = query["scope"].Should().Be("https://www.googleapis.com/auth/youtube.readonly openid");
    }

    [Theory]
    [Trait("Member", "BuildAuthorizationUri")]
    [InlineData("", "state", null, null, typeof(ArgumentNullException))]
    [InlineData("client", "", null, null, typeof(ArgumentNullException))]
    [InlineData("client", "state", "challenge", "MD5", typeof(ArgumentException))]
    [InlineData("client", "state", null, "S256", typeof(ArgumentException))]
    public void BuildAuthorizationUriInvalidArgumentsThrowsExpectedException(
        string clientId,
        string state,
        string? challenge,
        string? method,
        Type expectedException)
    {
        Action act = () => GoogleOAuthToken.BuildAuthorizationUri(
            clientId,
            new Uri("https://localhost/cb"),
            [YouTubeScope.OpenId],
            state,
            codeChallenge: challenge,
            codeChallengeMethod: method);

        _ = act.Should().Throw<Exception>().Which.Should().BeOfType(expectedException);
    }

    #endregion BuildAuthorizationUri

    #region ExchangeCodeAsync

    [Fact]
    [Trait("Member", "ExchangeCodeAsync")]
    public async Task ExchangeCodeAsyncWithPkceAndTimeProviderReturnsNonSlidingTokenAndRedactsToString()
    {
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero));
        this._fixture.RegisterRawResponse(
            "POST",
            "/oauth2/token",
            """
            {
              "access_token": "ya29.exchange-access",
              "expires_in": 3599,
              "refresh_token": "1//exchange-refresh",
              "scope": "https://www.googleapis.com/auth/youtube.readonly openid",
              "token_type": "Bearer",
              "id_token": "eyJhbGciOiJSUzI1NiJ9.payload.sig"
            }
            """);

        string verifier = GoogleOAuthToken.GenerateCodeVerifier();
        using YouTubeSession session = this._fixture.CreateSession(timeProvider: timeProvider);

        GoogleOAuthToken? token = await GoogleOAuthToken.ExchangeCodeAsync(
            "auth-code-xyz",
            new Uri("https://localhost/callback"),
            session,
            codeVerifier: verifier);

        _ = token.Should().NotBeNull();
        _ = token!.IsSuccessStatusCode.Should().BeTrue();
        _ = token.AccessToken.Should().Be("ya29.exchange-access");
        _ = token.RefreshToken.Should().Be("1//exchange-refresh");
        _ = token.Scopes.Should().Equal(YouTubeScope.YouTubeReadonly, YouTubeScope.OpenId);

        DateTime initialExpires = token.Expires;
        _ = initialExpires.Should().Be(new DateTime(2026, 6, 1, 10, 59, 59, DateTimeKind.Utc));
        timeProvider.Advance(TimeSpan.FromMinutes(10));
        _ = token.Expires.Should().Be(initialExpires);

        string redacted = token.ToString();
        _ = redacted.Should().NotContain("ya29.exchange-access");
        _ = redacted.Should().NotContain("1//exchange-refresh");
        _ = redacted.Should().NotContain("eyJhbGciOiJSUzI1NiJ9");
        _ = redacted.Should().Contain("AccessToken = [REDACTED]");

        NameValueCollection form = HttpUtility.ParseQueryString(this._fixture.LastRequest!.Body);
        _ = form["grant_type"].Should().Be("authorization_code");
        _ = form["code"].Should().Be("auth-code-xyz");
        _ = form["code_verifier"].Should().Be(verifier);
        _ = form["client_id"].Should().Be(this._fixture.ClientId);
        _ = form["client_secret"].Should().Be(this._fixture.ClientSecret);
    }

    [Fact]
    [Trait("Member", "ExchangeCodeAsync")]
    public async Task ExchangeCodeAsyncWithCustomClientIdAndNoCustomSecretDoesNotFallbackToGlobalSecret()
    {
        this._fixture.RegisterRawResponse(
            "POST",
            "/oauth2/token",
            """{"access_token":"pkce-access","expires_in":3600,"token_type":"Bearer"}""");

        string verifier = GoogleOAuthToken.GenerateCodeVerifier();
        using YouTubeSession session = new()
        {
            Token = YouTubeToken.Empty,
            CustomClientId = "custom-public-client-id",
            CustomClientSecret = null,
            CustomOAuthBaseUri = this._fixture.OAuthBaseUri
        };

        GoogleOAuthToken? token = await GoogleOAuthToken.ExchangeCodeAsync(
            "auth-code-pkce",
            new Uri("https://localhost/callback"),
            session,
            codeVerifier: verifier);

        _ = token.Should().NotBeNull();
        NameValueCollection form = HttpUtility.ParseQueryString(this._fixture.LastRequest!.Body);
        _ = form["client_id"].Should().Be("custom-public-client-id");
        _ = form["client_secret"].Should().BeNull();
    }

    [Fact]
    [Trait("Member", "ExchangeCodeAsync")]
    public async Task ExchangeCodeAsyncWithoutVerifierOrSecretThrowsInvalidOperationException()
    {
        using YouTubeSession session = new()
        {
            Token = YouTubeToken.Empty,
            CustomClientId = "public-client-without-secret",
            CustomClientSecret = null,
            CustomOAuthBaseUri = this._fixture.OAuthBaseUri
        };

        Func<Task> act = async () => _ = await GoogleOAuthToken.ExchangeCodeAsync(
            "code",
            new Uri("https://localhost/cb"),
            session).ConfigureAwait(true);

        _ = await act.Should().ThrowAsync<InvalidOperationException>();
    }

    #endregion ExchangeCodeAsync

    #region RefreshRevokeAndTokenInfo

    [Fact]
    [Trait("Member", "RefreshAsync")]
    public async Task RefreshAsyncValidRefreshTokenSendsFormAndParsesNewAccessToken()
    {
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 7, 1, 8, 0, 0, TimeSpan.Zero));
        this._fixture.RegisterRawResponse(
            "POST",
            "/oauth2/token",
            """{"access_token":"ya29.refreshed","expires_in":3600,"scope":"openid","token_type":"Bearer"}""");

        using YouTubeSession session = this._fixture.CreateSession(timeProvider: timeProvider);
        GoogleOAuthToken? refreshed = await GoogleOAuthToken.RefreshAsync(session);

        _ = refreshed.Should().NotBeNull();
        _ = refreshed!.IsSuccessStatusCode.Should().BeTrue();
        _ = refreshed.AccessToken.Should().Be("ya29.refreshed");
        _ = refreshed.Expires.Should().Be(new DateTime(2026, 7, 1, 9, 0, 0, DateTimeKind.Utc));

        NameValueCollection form = HttpUtility.ParseQueryString(this._fixture.LastRequest!.Body);
        _ = form["grant_type"].Should().Be("refresh_token");
        _ = form["refresh_token"].Should().Be("test-refresh-token");
    }

    [Fact]
    [Trait("Member", "RevokeAsync")]
    public async Task RevokeAsyncValidSessionPostsTokenToRevokeEndpoint()
    {
        this._fixture.RegisterStatusCode("POST", "/oauth2/revoke", StatusCodes.Status200OK);
        using YouTubeSession session = this._fixture.CreateSession();

        JsonApiResponse? result = await GoogleOAuthToken.RevokeAsync(session);

        _ = result.Should().NotBeNull();
        _ = result!.Status.Should().Be(HttpStatusCode.OK);
        NameValueCollection form = HttpUtility.ParseQueryString(this._fixture.LastRequest!.Body);
        _ = form["token"].Should().Be("test-refresh-token");
    }

    [Fact]
    [Trait("Member", "GetTokenInfoAsync")]
    public async Task GetTokenInfoAsyncValidAccessTokenReturnsParsedTokenInfo()
    {
        this._fixture.RegisterRawResponse(
            "GET",
            "/oauth2/tokeninfo",
            """
            {
              "azp": "client-1",
              "aud": "client-1",
              "sub": "10987654321",
              "scope": "https://www.googleapis.com/auth/youtube.readonly openid",
              "exp": "1780000000",
              "expires_in": "3500",
              "email": "streamer@example.com",
              "email_verified": "true",
              "access_type": "offline"
            }
            """);

        using YouTubeSession session = this._fixture.CreateSession();
        GoogleTokenInfo? info = await GoogleOAuthToken.GetTokenInfoAsync(session);

        _ = info.Should().NotBeNull();
        _ = info!.IsSuccessStatusCode.Should().BeTrue();
        _ = info.Subject.Should().Be("10987654321");
        _ = info.Email.Should().Be("streamer@example.com");
        _ = info.ExpiresUnix.Should().Be(1780000000);
        _ = info.Expires.Should().Be(DateTime.UnixEpoch.AddSeconds(1780000000));
        _ = info.Scopes.Should().Equal(YouTubeScope.YouTubeReadonly, YouTubeScope.OpenId);
        _ = this._fixture.LastRequest!.Query["access_token"].ToString().Should().Be("test-access-token");
    }

    #endregion RefreshRevokeAndTokenInfo

    #region GoogleUserInfo

    [Fact]
    [Trait("Member", "GetAsync")]
    public async Task GoogleUserInfoGetAsyncValidOidcSessionReturnsUserClaims()
    {
        this._fixture.RegisterRawResponse(
            "GET",
            "/oauth2/userinfo",
            """
            {
              "sub": "1055512345",
              "name": "Stream Creator",
              "given_name": "Stream",
              "family_name": "Creator",
              "picture": "https://lh3.googleusercontent.com/a/avatar.png",
              "email": "creator@example.com",
              "email_verified": true,
              "locale": "en"
            }
            """);

        using YouTubeSession session = this._fixture.CreateSession(scopes: [YouTubeScope.OpenId, YouTubeScope.Profile, YouTubeScope.Email]);
        GoogleUserInfo? userInfo = await GoogleUserInfo.GetAsync(session);

        _ = userInfo.Should().NotBeNull();
        _ = userInfo!.Subject.Should().Be("1055512345");
        _ = userInfo.Name.Should().Be("Stream Creator");
        _ = userInfo.Picture.Should().Be(new Uri("https://lh3.googleusercontent.com/a/avatar.png"));
        _ = userInfo.EmailVerified.Should().BeTrue();
        _ = this._fixture.LastRequest!.Headers.Authorization.ToString().Should().Be("Bearer test-access-token");
    }

    [Fact]
    [Trait("Member", "GetAsync")]
    public async Task GoogleUserInfoGetAsyncMissingOidcScopeThrowsYouTubeScopeMissingException()
    {
        using YouTubeSession session = this._fixture.CreateSession(scopes: [YouTubeScope.YouTubeReadonly]);

        Func<Task> act = async () => _ = await GoogleUserInfo.GetAsync(session).ConfigureAwait(true);

        _ = await act.Should().ThrowAsync<YouTubeScopeMissingException>();
    }

    [Fact]
    [Trait("Member", "YouTubeScopeMissingException")]
    public void YouTubeScopeMissingExceptionConstructorsPopulateScopeMessage()
    {
        Exception inner = new InvalidOperationException("inner");
        YouTubeScopeMissingException[] exceptions =
        [
            new(),
            new("openid"),
            new(YouTubeScope.Profile),
            new("openid", "email"),
            new(YouTubeScope.OpenId, YouTubeScope.Email),
            new("openid", inner),
            new(YouTubeScope.Profile, inner),
            new(["openid", "email"], inner),
            new([YouTubeScope.OpenId, YouTubeScope.Email], inner)
        ];

        _ = exceptions[0].Scope.Should().BeNull();
        _ = exceptions[1].Scope.Should().Be("openid");
        _ = exceptions[2].Scope.Should().Be("profile");
        _ = exceptions[3].Scope.Should().Be("openid, email");
        _ = exceptions[4].Scope.Should().Be("openid, email");
        _ = exceptions[5].InnerException.Should().BeSameAs(inner);
        _ = exceptions[6].InnerException.Should().BeSameAs(inner);
        _ = exceptions[7].InnerException.Should().BeSameAs(inner);
        _ = exceptions[8].InnerException.Should().BeSameAs(inner);
    }

    [Fact]
    [Trait("Member", "Converters")]
    public void JsonConvertersHandleEdgeCasesAndRoundTrips()
    {
        GoogleTokenInfo? info = JsonSerializer.Deserialize<GoogleTokenInfo>(
            """{"email_verified":true,"sub":"123"}""",
            YouTubeApi.SerializerOptions);
        _ = info!.EmailVerified.Should().BeTrue();

        GoogleTokenInfo? falseInfo = JsonSerializer.Deserialize<GoogleTokenInfo>(
            """{"email_verified":"false"}""",
            YouTubeApi.SerializerOptions);
        _ = falseInfo!.EmailVerified.Should().BeFalse();

        GoogleTokenInfo? blankBoolInfo = JsonSerializer.Deserialize<GoogleTokenInfo>(
            """{"email_verified":"  "}""",
            YouTubeApi.SerializerOptions);
        _ = blankBoolInfo!.EmailVerified.Should().BeNull();

        string serializedInfo = JsonSerializer.Serialize(info, YouTubeApi.SerializerOptions);
        _ = serializedInfo.Should().Contain("\"email_verified\":true");

        GoogleUserInfo? emptyPicUser = JsonSerializer.Deserialize<GoogleUserInfo>(
            """{"sub":"u1","picture":""}""",
            YouTubeApi.SerializerOptions);
        _ = emptyPicUser!.Picture.Should().BeNull();

        Action badVerifierShort = () => GoogleOAuthToken.ComputeCodeChallenge("too-short");
        _ = badVerifierShort.Should().Throw<ArgumentException>();

        Action badVerifierChar = () => GoogleOAuthToken.ComputeCodeChallenge(new string('!', 43));
        _ = badVerifierChar.Should().Throw<ArgumentException>();

        YouTubeToken constructed = YouTubeToken.FromApiResponse(
            new GoogleOAuthToken { AccessToken = "acc", RefreshToken = "ref", ExpiresIn = 60, Scopes = [YouTubeScope.OpenId] },
            "UC_CHAN");
        _ = constructed.ChannelId.Should().Be("UC_CHAN");
        _ = constructed.HasScope(YouTubeScope.Email, retIfNull: true).Should().BeFalse();
        _ = new YouTubeToken { AccessToken = "acc" }.HasScope(YouTubeScope.Email, retIfNull: true).Should().BeTrue();

        (string[] nullFound, string[] nullMissing) = constructed.CheckScopes((string[]?)null);
        _ = nullFound.Should().BeEmpty();
        _ = nullMissing.Should().BeEmpty();

        (YouTubeScope?[] nullScopeFound, YouTubeScope?[] nullScopeMissing) = constructed.CheckScopes((YouTubeScope?[]?)null);
        _ = nullScopeFound.Should().BeEmpty();
        _ = nullScopeMissing.Should().BeEmpty();

        YouTubeToken noScopesToken = new() { AccessToken = "acc" };
        (string[] strAllFound, string[] strNoneMissing) = noScopesToken.CheckScopes("openid");
        _ = strAllFound.Should().Equal("openid");
        _ = strNoneMissing.Should().BeEmpty();

        (YouTubeScope?[] scopeAllFound, YouTubeScope?[] scopeNoneMissing) = noScopesToken.CheckScopes(YouTubeScope.OpenId);
        _ = scopeAllFound.Should().Equal(YouTubeScope.OpenId);
        _ = scopeNoneMissing.Should().BeEmpty();

        GoogleUserInfo? nullPicUser = JsonSerializer.Deserialize<GoogleUserInfo>(
            """{"sub":"u2","picture":null}""",
            YouTubeApi.SerializerOptions);
        _ = nullPicUser!.Picture.Should().BeNull();
        string serializedNullPic = JsonSerializer.Serialize(nullPicUser, YouTubeApi.SerializerOptions);
        _ = serializedNullPic.Should().Contain("\"picture\":null");

        YouTubeScope? nullScope = JsonSerializer.Deserialize<YouTubeScope>("null", YouTubeApi.SerializerOptions);
        _ = nullScope.Should().BeNull();
        string serializedNullScope = JsonSerializer.Serialize(nullScope, YouTubeApi.SerializerOptions);
        _ = serializedNullScope.Should().Be("null");

        GoogleTokenInfo emptyTokenInfo = new();
        _ = emptyTokenInfo.Expires.Should().BeNull();
    }

    [Fact]
    [Trait("Member", "Converters")]
    public void JsonConvertersCoverRemainingNullWhitespaceAndInvalidTokenBranches()
    {
        // YouTubeScopeJsonConverter: whitespace string -> null, direct Read on Null, Write with null
        YouTubeScope? blankScope = JsonSerializer.Deserialize<YouTubeScope>("\"   \"", YouTubeApi.SerializerOptions);
        _ = blankScope.Should().BeNull();

        YouTubeScopeJsonConverter scopeConverter = new();
        Utf8JsonReader nullReader = new("null"u8);
        _ = nullReader.Read();
        _ = scopeConverter.Read(ref nullReader, typeof(YouTubeScope), YouTubeApi.SerializerOptions).Should().BeNull();

        using (MemoryStream stream = new())
        using (Utf8JsonWriter writer = new(stream))
        {
            scopeConverter.Write(writer, null!, YouTubeApi.SerializerOptions);
            writer.Flush();
            _ = Encoding.UTF8.GetString(stream.ToArray()).Should().Be("null");
        }

        // YouTubeScopeListJsonConverter: array with null & blank items, invalid item, invalid root token, direct Read(Null), Write(null)
        GoogleOAuthToken? mixedArray = JsonSerializer.Deserialize<GoogleOAuthToken>(
            """{"scope":["openid",null,"  ","email"]}""",
            YouTubeApi.SerializerOptions);
        _ = mixedArray!.Scopes.Should().Equal(YouTubeScope.OpenId, YouTubeScope.Email);

        Action badArrayItem = () => _ = JsonSerializer.Deserialize<GoogleOAuthToken>("""{"scope":[123]}""", YouTubeApi.SerializerOptions);
        _ = badArrayItem.Should().Throw<JsonException>();

        Action badRootToken = () => _ = JsonSerializer.Deserialize<GoogleOAuthToken>("""{"scope":123}""", YouTubeApi.SerializerOptions);
        _ = badRootToken.Should().Throw<JsonException>();

        YouTubeScopeListJsonConverter listConverter = new();
        Utf8JsonReader listNullReader = new("null"u8);
        _ = listNullReader.Read();
        _ = listConverter.Read(ref listNullReader, typeof(IReadOnlyList<YouTubeScope>), YouTubeApi.SerializerOptions).Should().BeNull();

        Action truncatedArray = () =>
        {
            Utf8JsonReader reader = new("[\"openid\""u8, isFinalBlock: false, state: default);
            _ = reader.Read();
            _ = listConverter.Read(ref reader, typeof(IReadOnlyList<YouTubeScope>), YouTubeApi.SerializerOptions);
        };
        _ = truncatedArray.Should().Throw<JsonException>();

        using (MemoryStream stream = new())
        using (Utf8JsonWriter writer = new(stream))
        {
            listConverter.Write(writer, null!, YouTubeApi.SerializerOptions);
            writer.Flush();
            _ = Encoding.UTF8.GetString(stream.ToArray()).Should().Be("null");
        }

        // JsonEmptyStringToNullUriConverter: write non-null URI, invalid URI string, unexpected token
        GoogleUserInfo userWithPic = new() { Picture = new Uri("https://example.com/avatar.png") };
        string serializedWithPic = JsonSerializer.Serialize(userWithPic, YouTubeApi.SerializerOptions);
        _ = serializedWithPic.Should().Contain("https://example.com/avatar.png");

        Action invalidUri = () => _ = JsonSerializer.Deserialize<GoogleUserInfo>("""{"picture":"http://[invalid"}""", YouTubeApi.SerializerOptions);
        _ = invalidUri.Should().Throw<JsonException>();

        Action nonStringUri = () => _ = JsonSerializer.Deserialize<GoogleUserInfo>("""{"picture":123}""", YouTubeApi.SerializerOptions);
        _ = nonStringUri.Should().Throw<JsonException>();

        // JsonStringOrBooleanConverter: null token, false bool, invalid bool string, unexpected token, write null
        GoogleTokenInfo? nullBool = JsonSerializer.Deserialize<GoogleTokenInfo>("""{"email_verified":null}""", YouTubeApi.SerializerOptions);
        _ = nullBool!.EmailVerified.Should().BeNull();
        _ = JsonSerializer.Serialize(nullBool, YouTubeApi.SerializerOptions).Should().Contain("\"email_verified\":null");

        GoogleTokenInfo? falseBool = JsonSerializer.Deserialize<GoogleTokenInfo>("""{"email_verified":false}""", YouTubeApi.SerializerOptions);
        _ = falseBool!.EmailVerified.Should().BeFalse();

        Action invalidBoolStr = () => _ = JsonSerializer.Deserialize<GoogleTokenInfo>("""{"email_verified":"maybe"}""", YouTubeApi.SerializerOptions);
        _ = invalidBoolStr.Should().Throw<JsonException>();

        Action invalidBoolToken = () => _ = JsonSerializer.Deserialize<GoogleTokenInfo>("""{"email_verified":42}""", YouTubeApi.SerializerOptions);
        _ = invalidBoolToken.Should().Throw<JsonException>();
    }

    [Fact]
    [Trait("Member", "YouTubeScopeMissingException")]
    public void YouTubeScopeMissingExceptionNullScopeArgumentsHandleGracefully()
    {
        Exception inner = new InvalidOperationException("inner");
        YouTubeScopeMissingException nullSingle = new((YouTubeScope?)null);
        YouTubeScopeMissingException nullArray = new((YouTubeScope?[])null!);
        YouTubeScopeMissingException nullSingleWithInner = new((YouTubeScope?)null, inner);
        YouTubeScopeMissingException nullArrayWithInner = new((YouTubeScope?[])null!, inner);

        _ = nullSingle.Scope.Should().BeNull();
        _ = nullArray.Scope.Should().BeEmpty();
        _ = nullSingleWithInner.InnerException.Should().BeSameAs(inner);
        _ = nullArrayWithInner.InnerException.Should().BeSameAs(inner);
    }

    [Fact]
    [Trait("Member", "YouTubeToken")]
    public void YouTubeTokenAdditionalEdgeCasesWorkAsExpected()
    {
        GoogleOAuthToken refreshWithNewSecrets = new()
        {
            AccessToken = "brand-new-access",
            RefreshToken = "brand-new-refresh",
            IdToken = "brand-new-id",
            Scopes = [],
            TokenType = null
        };

        YouTubeToken oldToken = new()
        {
            AccessToken = "old-access",
            RefreshToken = "old-refresh",
            IdToken = "old-id",
            Scopes = [YouTubeScope.OpenId],
            TokenType = "Bearer"
        };

        YouTubeToken updated = YouTubeToken.FromApiResponse(refreshWithNewSecrets, oldToken);
        _ = updated.RefreshToken.Should().Be("brand-new-refresh");
        _ = updated.IdToken.Should().Be("brand-new-id");
        _ = updated.Scopes.Should().Equal(YouTubeScope.OpenId);
        _ = updated.TokenType.Should().Be("Bearer");

        _ = updated.HasScope("custom.unknown.scope").Should().BeFalse();
        _ = updated.HasScope((YouTubeScope?)null).Should().BeFalse();

        YouTubeToken futureToken = new()
        {
            AccessToken = "tok",
            Expires = DateTime.UtcNow.AddHours(2)
        };
        _ = futureToken.IsExpired().Should().BeFalse();
    }

    [Fact]
    [Trait("Member", "BuildAuthorizationUri")]
    public void BuildAuthorizationUriOnlineEmptyScopesAndExplicitEndpointWorkAsExpected()
    {
        Uri uri = GoogleOAuthToken.BuildAuthorizationUri(
            "cid",
            new Uri("https://localhost/cb"),
            scopes: (IEnumerable<YouTubeScope>?)null,
            state: "st",
            offlineAccess: false,
            authorizeEndpoint: $"{this._fixture.OAuthBaseUri}/authorize");

        NameValueCollection query = HttpUtility.ParseQueryString(uri.Query);
        _ = query["access_type"].Should().Be("online");
        _ = query["scope"].Should().BeNull();
        _ = uri.AbsolutePath.Should().Be("/oauth2/authorize");

        Uri rawScopesUri = GoogleOAuthToken.BuildAuthorizationUri(
            "cid",
            new Uri("https://localhost/cb"),
            scopes: (IEnumerable<string>?)null,
            state: "st");
        _ = HttpUtility.ParseQueryString(rawScopesUri.Query)["scope"].Should().BeNull();
    }

    [Fact]
    [Trait("Member", "ExchangeCodeAsync")]
    public async Task ExchangeCodeAsyncExplicitEndpointNullSessionAndGuardBranchesWorkAsExpected()
    {
        this._fixture.RegisterRawResponse(
            "POST",
            "/oauth2/token",
            """{"access_token":"exchanged-null-session","expires_in":3600,"token_type":"Bearer"}""");

        GoogleOAuthToken? nullSessionToken = await GoogleOAuthToken.ExchangeCodeAsync(
            "code-1",
            new Uri("https://localhost/cb"),
            session: null,
            tokenEndpoint: $"{this._fixture.OAuthBaseUri}/token");
        _ = nullSessionToken!.AccessToken.Should().Be("exchanged-null-session");

        Func<Task> blankCode = async () => _ = await GoogleOAuthToken.ExchangeCodeAsync(" ", new Uri("https://localhost/cb")).ConfigureAwait(true);
        _ = await blankCode.Should().ThrowAsync<ArgumentNullException>();

        try
        {
            YouTubeApi.Init(null, null, this._fixture.RestBaseUri.ToString());
            Func<Task> missingClientId = async () => _ = await GoogleOAuthToken.ExchangeCodeAsync("code-1", new Uri("https://localhost/cb")).ConfigureAwait(true);
            _ = await missingClientId.Should().ThrowAsync<InvalidOperationException>();
        }
        finally
        {
            this._fixture.Reset();
        }
    }

    [Fact]
    [Trait("Member", "RefreshAsync")]
    public async Task RefreshAsyncGuardsExplicitEndpointAndEmptySecretWorkAsExpected()
    {
        this._fixture.RegisterRawResponse(
            "POST",
            "/oauth2/token",
            """{"access_token":"refreshed-explicit","expires_in":3600,"token_type":"Bearer"}""");

        using YouTubeSession customNoSecretSession = new()
        {
            Token = new YouTubeToken { AccessToken = "a", RefreshToken = "r" },
            CustomClientId = "public-cid",
            CustomOAuthBaseUri = this._fixture.OAuthBaseUri
        };
        GoogleOAuthToken? explicitRes = await GoogleOAuthToken.RefreshAsync(customNoSecretSession, $"{this._fixture.OAuthBaseUri}/token");
        _ = explicitRes!.AccessToken.Should().Be("refreshed-explicit");

        using YouTubeSession noRefreshSession = this._fixture.CreateSession(refreshToken: null);
        Func<Task> missingRefresh = async () => _ = await GoogleOAuthToken.RefreshAsync(noRefreshSession).ConfigureAwait(true);
        _ = await missingRefresh.Should().ThrowAsync<InvalidOperationException>();

        try
        {
            YouTubeApi.Init(null, null, this._fixture.RestBaseUri.ToString());
            using YouTubeSession noClientIdSession = this._fixture.CreateSession();
            Func<Task> missingClientId = async () => _ = await GoogleOAuthToken.RefreshAsync(noClientIdSession).ConfigureAwait(true);
            _ = await missingClientId.Should().ThrowAsync<InvalidOperationException>();
        }
        finally
        {
            this._fixture.Reset();
        }
    }

    [Fact]
    [Trait("Member", "RevokeAsync")]
    public async Task RevokeAsyncAccessTokenFallbackExplicitEndpointEmptyGuardAndPrintMembersWorkAsExpected()
    {
        this._fixture.RegisterStatusCode("POST", "/oauth2/revoke", StatusCodes.Status200OK);
        this._fixture.RegisterRawResponse("GET", "/oauth2/tokeninfo", """{"sub":"u1"}""");
        this._fixture.RegisterRawResponse("GET", "/oauth2/userinfo", """{"sub":"u1"}""");

        using YouTubeSession accessOnlySession = this._fixture.CreateSession(accessToken: "only-access", refreshToken: null);
        JsonApiResponse? revoked = await GoogleOAuthToken.RevokeAsync(accessOnlySession, $"{this._fixture.OAuthBaseUri}/revoke");
        _ = revoked!.Status.Should().Be(HttpStatusCode.OK);
        _ = HttpUtility.ParseQueryString(this._fixture.LastRequest!.Body)["token"].Should().Be("only-access");

        using YouTubeSession emptyTokenSession = new() { Token = YouTubeToken.Empty, CustomOAuthBaseUri = this._fixture.OAuthBaseUri };
        Func<Task> missingBoth = async () => _ = await GoogleOAuthToken.RevokeAsync(emptyTokenSession).ConfigureAwait(true);
        _ = await missingBoth.Should().ThrowAsync<InvalidOperationException>();

        using YouTubeSession infoSession = this._fixture.CreateSession(scopes: [YouTubeScope.OpenId]);
        GoogleTokenInfo? info = await GoogleOAuthToken.GetTokenInfoAsync(infoSession, $"{this._fixture.OAuthBaseUri}/tokeninfo");
        _ = info!.Subject.Should().Be("u1");

        GoogleUserInfo? userInfo = await GoogleUserInfo.GetAsync(infoSession, $"{this._fixture.OAuthBaseUri}/userinfo");
        _ = userInfo!.Subject.Should().Be("u1");

        string emptyOAuthText = new GoogleOAuthToken().ToString();
        _ = emptyOAuthText.Should().Contain("AccessToken = [EMPTY]");
        _ = emptyOAuthText.Should().Contain("RefreshToken = [EMPTY]");
        _ = emptyOAuthText.Should().Contain("IdToken = [EMPTY]");
    }

    #endregion GoogleUserInfo
}
