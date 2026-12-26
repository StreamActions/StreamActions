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

using StreamActions.YouTube.Api.Channels;
using StreamActions.YouTube.Api.LiveChatMessages;
using StreamActions.YouTube.Api.Videos;
using StreamActions.YouTube.Api.Videos.Objects;
using StreamActions.YouTube.Exceptions;
using StreamActions.YouTube.Tests.Infrastructure;
using System.Net;
using System.Text;

namespace StreamActions.YouTube.Tests.Api;

/// <summary>
/// Unit and Kestrel loopback tests for <see cref="YouTubeApi"/>, <see cref="YouTubeSession"/>, and <see cref="YouTubeQuotaCosts"/>.
/// </summary>
[Collection("YouTubeKestrelCollection")]
public sealed class YouTubeApiAndSessionTests
{
    #region Private Fields

    /// <summary>
    /// Shared Kestrel loopback server fixture.
    /// </summary>
    private readonly YouTubeKestrelServerFixture _fixture;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="YouTubeApiAndSessionTests"/> class.
    /// </summary>
    /// <param name="fixture">The shared Kestrel loopback server fixture.</param>
    public YouTubeApiAndSessionTests(YouTubeKestrelServerFixture fixture)
    {
        this._fixture = fixture;
        this._fixture.Reset();
    }

    #endregion Public Constructors

    #region Init

    [Fact]
    [Trait("Member", "Init")]
    public void InitBlankBaseAddressThrowsArgumentException()
    {
        Action act = () => YouTubeApi.Init("id", "secret", "   ");
        _ = act.Should().Throw<ArgumentException>();
    }

    #endregion Init

    #region PerformHttpRequest

    [Fact]
    [Trait("Member", "PerformHttpRequest")]
    public async Task PerformHttpRequestUnauthorizedWithRefreshTokenCallbackRefreshesOnceAndRetries()
    {
        int callCount = 0;
        this._fixture.RegisterHandler("GET", "/channels", async context =>
        {
            int attempt = Interlocked.Increment(ref callCount);
            if (attempt == 1)
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync("""{"error":{"code":401,"message":"Invalid Credentials","errors":[{"reason":"authError"}]}}""").ConfigureAwait(false);
                return;
            }

            context.Response.StatusCode = StatusCodes.Status200OK;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync("""{"items":[{"id":"UC_REFRESHED"}]}""").ConfigureAwait(false);
        });

        int callbackCount = 0;
        List<(string Op, int Cost)> quotaEvents = [];
        using YouTubeSession session = new()
        {
            Token = new YouTubeToken { AccessToken = "expired-token", RefreshToken = "rt-1" },
            CustomBaseUri = this._fixture.RestBaseUri,
            OnQuotaConsumed = (op, cost) => quotaEvents.Add((op, cost)),
            RefreshTokenCallback = (s, ct) =>
            {
                _ = Interlocked.Increment(ref callbackCount);
                return ValueTask.FromResult<YouTubeToken?>(s.Token! with { AccessToken = "fresh-callback-token" });
            }
        };

        YouTubeListResponse<Channel>? result = await Channel.GetAsync(session, ids: ["UC_REFRESHED"]);

        _ = result.Should().NotBeNull();
        _ = result!.IsSuccessStatusCode.Should().BeTrue();
        _ = result.Items.Should().ContainSingle().Which.Id.Should().Be("UC_REFRESHED");
        _ = callbackCount.Should().Be(1);
        _ = callCount.Should().Be(2);
        _ = session.Token!.AccessToken.Should().Be("fresh-callback-token");
        _ = this._fixture.LastRequest!.Headers.Authorization.ToString().Should().Be("Bearer fresh-callback-token");
        _ = quotaEvents.Should().ContainSingle().Which.Should().Be(("channels.list", YouTubeQuotaCosts.ChannelsList));
    }

    [Fact]
    [Trait("Member", "PerformHttpRequest")]
    public async Task PerformHttpRequestUnauthorizedWithoutCallbackUsesStandaloneRefreshFlow()
    {
        int channelAttempts = 0;
        this._fixture.RegisterHandler("GET", "/channels", async context =>
        {
            int attempt = Interlocked.Increment(ref channelAttempts);
            if (attempt == 1)
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync("""{"error":{"code":401,"message":"Expired"}}""").ConfigureAwait(false);
                return;
            }

            context.Response.StatusCode = StatusCodes.Status200OK;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync("""{"items":[{"id":"UC_STANDALONE"}]}""").ConfigureAwait(false);
        });

        this._fixture.RegisterRawResponse(
            "POST",
            "/oauth2/token",
            """{"access_token":"standalone-refreshed-token","expires_in":3600,"token_type":"Bearer"}""");

        using YouTubeSession session = this._fixture.CreateSession(accessToken: "stale-access", refreshToken: "valid-refresh");
        YouTubeListResponse<Channel>? result = await Channel.GetAsync(session, ids: ["UC_STANDALONE"]);

        _ = result.Should().NotBeNull();
        _ = result!.IsSuccessStatusCode.Should().BeTrue();
        _ = session.Token!.AccessToken.Should().Be("standalone-refreshed-token");
        _ = session.Token.RefreshToken.Should().Be("valid-refresh");
    }

    [Fact]
    [Trait("Member", "PerformHttpRequest")]
    public async Task PerformHttpRequestGoogleObjectErrorPayloadNormalizesIntoYouTubeApiResponse()
    {
        this._fixture.RegisterRawResponse(
            "GET",
            "/channels",
            """
            {
              "error": {
                "code": 403,
                "message": "The request cannot be completed because you have exceeded your quota.",
                "errors": [
                  {
                    "domain": "youtube.quota",
                    "reason": "quotaExceeded",
                    "message": "Quota exceeded"
                  }
                ]
              }
            }
            """,
            statusCode: StatusCodes.Status403Forbidden);

        using YouTubeSession session = this._fixture.CreateSession();
        YouTubeListResponse<Channel>? result = await Channel.GetAsync(session, ids: ["UC1"]);

        _ = result.Should().NotBeNull();
        _ = result!.Status.Should().Be(HttpStatusCode.Forbidden);
        _ = result.IsClientErrorStatusCode.Should().BeTrue();
        _ = result.Error.Should().Be("quotaExceeded");
        _ = result.Message.Should().Contain("exceeded your quota");
        _ = result.ApiError.Should().NotBeNull();
        _ = result.ApiError!.Code.Should().Be(403);
        _ = result.ApiError.Errors.Should().ContainSingle().Which.Reason.Should().Be("quotaExceeded");
    }

    [Fact]
    [Trait("Member", "PerformHttpRequest")]
    public async Task PerformHttpRequestApiKeyOnlyAppendsKeyQueryParameterWithoutBearerHeader()
    {
        this._fixture.RegisterRawResponse("GET", "/channels", """{"items":[{"id":"UC_PUBLIC"}]}""");

        using YouTubeSession session = this._fixture.CreateSession(accessToken: null, refreshToken: null, apiKey: "AIzaSyTestKey123");
        YouTubeListResponse<Channel>? result = await Channel.GetAsync(session, ids: ["UC_PUBLIC"]);

        _ = result.Should().NotBeNull();
        _ = result!.Items.Should().ContainSingle().Which.Id.Should().Be("UC_PUBLIC");
        _ = this._fixture.LastRequest!.Query["key"].ToString().Should().Be("AIzaSyTestKey123");
        _ = this._fixture.LastRequest.Headers.Authorization.ToString().Should().BeEmpty();
    }

    #endregion PerformHttpRequest

    #region YouTubeSession

    [Fact]
    [Trait("Member", "RequireUserToken")]
    public void RequireUserTokenMissingOrInvalidCredentialsThrowsExpectedExceptions()
    {
        using YouTubeSession noTokenSession = new();
        Action actNoToken = () => noTokenSession.RequireUserToken();
        _ = actNoToken.Should().Throw<InvalidOperationException>();

        Action actEmptyToken = () => YouTubeSession.Empty.RequireUserToken();
        _ = actEmptyToken.Should().Throw<InvalidOperationException>();

        using YouTubeSession missingScopeSession = this._fixture.CreateSession(scopes: [YouTubeScope.Email]);
        Action actMissingScope = () => missingScopeSession.RequireUserToken(YouTubeScope.YouTube);
        _ = actMissingScope.Should().Throw<YouTubeScopeMissingException>();
    }

    [Fact]
    [Trait("Member", "RequireApiKeyOrUserToken")]
    public void RequireApiKeyOrUserTokenNeitherPresentThrowsInvalidOperationException()
    {
        using YouTubeSession session = new() { Token = YouTubeToken.Empty };
        Action act = () => session.RequireApiKeyOrUserToken();
        _ = act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    [Trait("Member", "YouTubeQuotaCosts")]
    public void YouTubeQuotaCostsMatchesVerifiedUnitCosts()
    {
        _ = YouTubeQuotaCosts.LiveBroadcastsList.Should().Be(1);
        _ = YouTubeQuotaCosts.LiveBroadcastsUpdate.Should().Be(1);
        _ = YouTubeQuotaCosts.LiveBroadcastsTransition.Should().Be(1);
        _ = YouTubeQuotaCosts.LiveBroadcastsCuepoint.Should().Be(1);
        _ = YouTubeQuotaCosts.LiveStreamsList.Should().Be(1);
        _ = YouTubeQuotaCosts.ChannelsList.Should().Be(1);
        _ = YouTubeQuotaCosts.PlaylistItemsList.Should().Be(1);
        _ = YouTubeQuotaCosts.VideosList.Should().Be(1);
        _ = YouTubeQuotaCosts.VideosUpdate.Should().Be(50);
        _ = YouTubeQuotaCosts.LiveChatMessagesList.Should().Be(5);
        _ = YouTubeQuotaCosts.LiveChatMessagesStreamList.Should().Be(5);
        _ = YouTubeQuotaCosts.LiveChatMessagesInsert.Should().Be(20);
        _ = YouTubeQuotaCosts.LiveChatMessagesDelete.Should().Be(20);
        _ = YouTubeQuotaCosts.LiveChatBansInsert.Should().Be(200);
        _ = YouTubeQuotaCosts.LiveChatBansDelete.Should().Be(200);
        _ = YouTubeQuotaCosts.LiveChatModeratorsList.Should().Be(50);
        _ = YouTubeQuotaCosts.LiveChatModeratorsInsert.Should().Be(200);
        _ = YouTubeQuotaCosts.LiveChatModeratorsDelete.Should().Be(200);
        _ = YouTubeQuotaCosts.SuperChatEventsList.Should().Be(1);
    }

    [Fact]
    [Trait("Member", "PerformHttpRequest")]
    public async Task PerformHttpRequestNonJsonAndNetworkErrorAndConcurrentRefreshHandlesGracefully()
    {
        this._fixture.RegisterRawResponse("GET", "/channels", "Service Unavailable Plain Text", "text/plain", StatusCodes.Status503ServiceUnavailable);
        using YouTubeSession session = this._fixture.CreateSession();
        YouTubeListResponse<Channel>? plainError = await Channel.GetAsync(session, ids: ["UC1"]);

        _ = plainError.Should().NotBeNull();
        _ = plainError!.Status.Should().Be(HttpStatusCode.ServiceUnavailable);
        _ = plainError.Message.Should().Be("Service Unavailable Plain Text");

        using FailingHandler failingHandler = new();
        using HttpClient customClient = new(failingHandler);
        using YouTubeSession failingSession = new()
        {
            Token = new YouTubeToken { AccessToken = "tok" },
            CustomBaseUri = this._fixture.RestBaseUri,
            CustomHttpClient = customClient
        };

        YouTubeListResponse<Channel>? networkFailed = await Channel.GetAsync(failingSession, ids: ["UC1"]);
        _ = networkFailed.Should().NotBeNull();
        _ = ((int)networkFailed!.Status).Should().Be(0);
        _ = networkFailed.Message.Should().Contain("Simulated network failure");

        using YouTubeSession scopedTokenSession = this._fixture.CreateSession(scopes: [YouTubeScope.Email]);
        Action apiKeyOrUserMissingScope = () => scopedTokenSession.RequireApiKeyOrUserToken(YouTubeScope.YouTube);
        _ = apiKeyOrUserMissingScope.Should().Throw<YouTubeScopeMissingException>();

        this._fixture.RegisterRawResponse("GET", "/channels", "{malformed-json", "application/json", StatusCodes.Status400BadRequest);
        Func<Task> malformedAct = async () => _ = await Channel.GetAsync(session, ids: ["UC1"]).ConfigureAwait(true);
        _ = await malformedAct.Should().ThrowAsync<System.Text.Json.JsonException>();

        this._fixture.RegisterRawResponse("GET", "/channels", """{"error":{"code":401,"message":"Bad"}}""", "application/json", StatusCodes.Status401Unauthorized);
        this._fixture.RegisterRawResponse("POST", "/oauth2/token", """{"error":"invalid_grant"}""", "application/json", StatusCodes.Status400BadRequest);
        using YouTubeSession failedRefreshSession = this._fixture.CreateSession(accessToken: "stale", refreshToken: "revoked");
        YouTubeListResponse<Channel>? unauthResult = await Channel.GetAsync(failedRefreshSession, ids: ["UC1"]);
        _ = unauthResult!.Status.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    [Trait("Member", "YouTubeSession")]
    public void YouTubeSessionValidationAndNullTokenSetterCoverAllBranches()
    {
        using YouTubeSession session = new() { ApiKey = "api-key-only" };
        Action setNullToken = () => session.Token = null!;
        _ = setNullToken.Should().Throw<ArgumentNullException>();

        Action apiKeyOnly = () => session.RequireApiKeyOrUserToken(YouTubeScope.YouTubeReadonly);
        _ = apiKeyOnly.Should().NotThrow();

        using YouTubeSession scopedSession = this._fixture.CreateSession(scopes: [YouTubeScope.YouTubeReadonly]);
        Action matchingApiKeyOrUser = () => scopedSession.RequireApiKeyOrUserToken(YouTubeScope.YouTubeReadonly);
        _ = matchingApiKeyOrUser.Should().NotThrow();

        Action matchingUser = () => scopedSession.RequireUserToken(YouTubeScope.YouTubeReadonly);
        _ = matchingUser.Should().NotThrow();

        Action noScopesRequired = () => scopedSession.RequireUserToken();
        _ = noScopesRequired.Should().NotThrow();
    }

    [Fact]
    [Trait("Member", "Init")]
    public void InitNullCredentialsClearsStaticCredentials()
    {
        try
        {
            YouTubeApi.Init(null, null, this._fixture.RestBaseUri.ToString());
            _ = YouTubeApi.ClientId.Should().BeNull();
            _ = YouTubeApi.ClientSecret.Should().BeNull();
            _ = YouTubeApi.ResolveClientSecret(null).Should().BeNull();

            using YouTubeSession customSecretSession = new() { CustomClientSecret = "custom-sec" };
            _ = YouTubeApi.ResolveClientSecret(customSecretSession).Should().Be("custom-sec");
        }
        finally
        {
            this._fixture.Reset();
        }
    }

    [Fact]
    [Trait("Member", "PerformHttpRequest")]
    public async Task PerformHttpRequestErrorPayloadsTimeoutsBufferedRetriesAndConcurrentRefreshCoverAllBranches()
    {
        // Malformed token (non-Empty without AccessToken)
        using YouTubeSession malformedTokenSession = new()
        {
            Token = new YouTubeToken { RefreshToken = "only-refresh" },
            CustomBaseUri = this._fixture.RestBaseUri
        };
        Func<Task> malformedTokenAct = async () => _ = await YouTubeApi.PerformHttpRequest(HttpMethod.Get, new Uri("channels", UriKind.Relative), malformedTokenSession).ConfigureAwait(true);
        _ = await malformedTokenAct.Should().ThrowAsync<InvalidOperationException>();

        // TimeoutException resilience
        using TimeoutHandler timeoutHandler = new();
        using HttpClient timeoutClient = new(timeoutHandler);
        using YouTubeSession timeoutSession = new()
        {
            Token = new YouTubeToken { AccessToken = "tok" },
            CustomBaseUri = this._fixture.RestBaseUri,
            CustomHttpClient = timeoutClient
        };
        using HttpResponseMessage timeoutResponse = await YouTubeApi.PerformHttpRequest(HttpMethod.Get, new Uri("channels", UriKind.Relative), timeoutSession);
        _ = ((int)timeoutResponse.StatusCode).Should().Be(0);
        _ = timeoutResponse.ReasonPhrase.Should().Be(nameof(TimeoutException));

        // 401 retry on POST with buffered content + custom header, plus RefreshTokenCallback returning null
        int postAttempts = 0;
        this._fixture.RegisterHandler("POST", "/liveChat/messages", async context =>
        {
            int attempt = Interlocked.Increment(ref postAttempts);
            if (attempt == 1)
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }

            context.Response.StatusCode = StatusCodes.Status200OK;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync("""{"id":"retried-msg"}""").ConfigureAwait(false);
        });

        using YouTubeSession postRetrySession = new()
        {
            Token = new YouTubeToken { AccessToken = "stale-post-tok" },
            CustomBaseUri = this._fixture.RestBaseUri,
            RefreshTokenCallback = (s, ct) => ValueTask.FromResult<YouTubeToken?>(s.Token! with { AccessToken = "fresh-post-tok" })
        };
        LiveChatMessage? posted = await LiveChatMessage.InsertAsync(postRetrySession, "lc-1", "hi");
        _ = posted!.Id.Should().Be("retried-msg");
        _ = this._fixture.LastRequest!.Body.Should().Contain("hi");

        this._fixture.RegisterStatusCode("GET", "/channels", StatusCodes.Status401Unauthorized);
        using YouTubeSession nullCallbackSession = new()
        {
            Token = new YouTubeToken { AccessToken = "stale" },
            CustomBaseUri = this._fixture.RestBaseUri,
            RefreshTokenCallback = (s, ct) => ValueTask.FromResult<YouTubeToken?>(null)
        };
        YouTubeListResponse<Channel>? nullCallbackRes = await Channel.GetAsync(nullCallbackSession, ids: ["UC1"]);
        _ = nullCallbackRes!.Status.Should().Be(HttpStatusCode.Unauthorized);

        // Standalone 401 without refresh token and with empty access_token response
        using YouTubeSession noRefreshTokenSession = this._fixture.CreateSession(accessToken: "stale", refreshToken: null);
        YouTubeListResponse<Channel>? noRefreshRes = await Channel.GetAsync(noRefreshTokenSession, ids: ["UC1"]);
        _ = noRefreshRes!.Status.Should().Be(HttpStatusCode.Unauthorized);

        this._fixture.RegisterRawResponse("POST", "/oauth2/token", """{"token_type":"Bearer"}""");
        using YouTubeSession emptyAccessRefreshSession = this._fixture.CreateSession(accessToken: "stale", refreshToken: "rt-empty");
        YouTubeListResponse<Channel>? emptyAccessRes = await Channel.GetAsync(emptyAccessRefreshSession, ids: ["UC1"]);
        _ = emptyAccessRes!.Status.Should().Be(HttpStatusCode.Unauthorized);

        // Concurrent 401s hitting _refreshLock double-check (callback and standalone)
        int callbackCalls = 0;
        int callbackUnauthorizedCount = 0;
        TaskCompletionSource firstEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource releaseFirst = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using DelegateHttpMessageHandler concurrentCallbackHandler = new((request, cancellationToken) =>
        {
            if (string.Equals(request.Headers.Authorization?.ToString(), "Bearer stale-concurrent", StringComparison.Ordinal))
            {
                _ = Interlocked.Increment(ref callbackUnauthorizedCount);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"items":[{"id":"UC_OK"}]}""", Encoding.UTF8, "application/json")
            });
        });
        using HttpMessageInvoker concurrentCallbackInvoker = new(concurrentCallbackHandler, disposeHandler: false);
        YouTubeSession concurrentCallbackSession = new()
        {
            Token = new YouTubeToken { AccessToken = "stale-concurrent" },
            CustomBaseUri = this._fixture.RestBaseUri,
            CustomHttpClient = concurrentCallbackInvoker,
            RefreshTokenCallback = async (s, ct) =>
            {
                _ = Interlocked.Increment(ref callbackCalls);
                firstEntered.SetResult();
                await releaseFirst.Task.WaitAsync(ct).ConfigureAwait(false);
                return s.Token! with { AccessToken = "fresh-concurrent" };
            }
        };

        try
        {
            Task<YouTubeListResponse<Channel>?> req1 = Channel.GetAsync(concurrentCallbackSession, ids: ["UC1"]);
            await firstEntered.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            Task<YouTubeListResponse<Channel>?> req2 = Channel.GetAsync(concurrentCallbackSession, ids: ["UC1"]);
            _ = callbackUnauthorizedCount.Should().Be(2);
            releaseFirst.SetResult();

            YouTubeListResponse<Channel>?[] concurrentResults = await Task.WhenAll(req1, req2);
            _ = callbackCalls.Should().Be(1);
            _ = concurrentResults.Should().OnlyContain(static r => r != null && r.IsSuccessStatusCode);
        }
        finally
        {
            concurrentCallbackSession.Dispose();
        }

        TaskCompletionSource standaloneEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource standaloneRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int tokenEndpointCalls = 0;
        int standaloneUnauthorizedCount = 0;

        async Task<HttpResponseMessage> HandleStandaloneTokenRefreshAsync(CancellationToken cancellationToken)
        {
            _ = Interlocked.Increment(ref tokenEndpointCalls);
            standaloneEntered.SetResult();
            await standaloneRelease.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"access_token":"fresh-standalone","refresh_token":"new-rt","expires_in":3600}""", Encoding.UTF8, "application/json")
            };
        }

        using DelegateHttpMessageHandler concurrentStandaloneHandler = new((request, cancellationToken) =>
        {
            if (request.Method == HttpMethod.Post && request.RequestUri?.AbsolutePath.EndsWith("/oauth2/token", StringComparison.OrdinalIgnoreCase) == true)
            {
                return HandleStandaloneTokenRefreshAsync(cancellationToken);
            }

            if (string.Equals(request.Headers.Authorization?.ToString(), "Bearer stale-standalone", StringComparison.Ordinal))
            {
                _ = Interlocked.Increment(ref standaloneUnauthorizedCount);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"items":[{"id":"UC_OK"}]}""", Encoding.UTF8, "application/json")
            });
        });
        using HttpMessageInvoker concurrentStandaloneInvoker = new(concurrentStandaloneHandler, disposeHandler: false);
        YouTubeSession concurrentStandaloneSession = new()
        {
            Token = new YouTubeToken { AccessToken = "stale-standalone", RefreshToken = "old-rt" },
            CustomBaseUri = this._fixture.RestBaseUri,
            CustomOAuthBaseUri = this._fixture.OAuthBaseUri,
            CustomHttpClient = concurrentStandaloneInvoker
        };

        try
        {
            Task<YouTubeListResponse<Channel>?> sReq1 = Channel.GetAsync(concurrentStandaloneSession, ids: ["UC1"]);
            await standaloneEntered.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            Task<YouTubeListResponse<Channel>?> sReq2 = Channel.GetAsync(concurrentStandaloneSession, ids: ["UC1"]);
            _ = standaloneUnauthorizedCount.Should().Be(2);
            standaloneRelease.SetResult();

            YouTubeListResponse<Channel>?[] standaloneResults = await Task.WhenAll(sReq1, sReq2);
            _ = tokenEndpointCalls.Should().Be(1);
            _ = standaloneResults.Should().OnlyContain(static r => r != null && r.IsSuccessStatusCode);
        }
        finally
        {
            concurrentStandaloneSession.Dispose();
        }

        // NormalizeErrorResponseAsync + ReadSingleResourceAsync + ResolveRequestUri edge cases
        using YouTubeSession plainSession = this._fixture.CreateSession();
        this._fixture.RegisterRawResponse("GET", "/channels", """{"items":[{"id":"UC_PLAIN_JSON"}]}""", "text/plain", StatusCodes.Status200OK);
        YouTubeListResponse<Channel>? plainJsonRes = await Channel.GetAsync(plainSession, ids: ["UC_PLAIN_JSON"]);
        _ = plainJsonRes!.Items.Should().ContainSingle().Which.Id.Should().Be("UC_PLAIN_JSON");

        this._fixture.RegisterRawResponse("GET", "/channels", "", "application/json", StatusCodes.Status400BadRequest);
        using HttpResponseMessage emptyJsonErr = await YouTubeApi.PerformHttpRequest(HttpMethod.Get, new Uri("channels", UriKind.Relative), plainSession);
        _ = emptyJsonErr.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        this._fixture.RegisterRawResponse("GET", "/channels", """{"error":"string_error"}""", "application/json", StatusCodes.Status400BadRequest);
        using HttpResponseMessage strJsonErr = await YouTubeApi.PerformHttpRequest(HttpMethod.Get, new Uri("channels", UriKind.Relative), plainSession);
        _ = (await strJsonErr.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Should().Contain("string_error");

        this._fixture.RegisterRawResponse("GET", "/channels", """{"error":{"errors":[]}}""", "application/json", StatusCodes.Status400BadRequest);
        YouTubeListResponse<Channel>? emptyErrObj = await Channel.GetAsync(plainSession, ids: ["UC1"]);
        _ = emptyErrObj!.Error.Should().Be("BadRequest");
        _ = emptyErrObj.Message.Should().BeEmpty();

        // ReadSingleResourceAsync: 204 NoContent, whitespace body, literal null body, CustomBaseUri == null (uses Init baseAddress), file:// URI
        using HttpResponseMessage directNoContent = new(HttpStatusCode.NoContent);
        Video? emptySingle = await YouTubeApi.ReadSingleResourceAsync<Video>(directNoContent, CancellationToken.None);
        _ = emptySingle.Should().NotBeNull();

        this._fixture.RegisterRawResponse("PUT", "/videos", "{}", "application/json", StatusCodes.Status200OK);
        using YouTubeSession pooledSession = new()
        {
            Token = new YouTubeToken { AccessToken = "tok" }
        };
        using HttpResponseMessage fileUriResp = await YouTubeApi.PerformHttpRequest(HttpMethod.Put, new Uri("file:///videos"), pooledSession);
        Video? fileUriSingle = await YouTubeApi.ReadSingleResourceAsync<Video>(fileUriResp, CancellationToken.None);
        _ = fileUriSingle.Should().NotBeNull();

        this._fixture.RegisterRawResponse("PUT", "/videos", "   ", "application/json", StatusCodes.Status200OK);
        using HttpResponseMessage wsResp = await YouTubeApi.PerformHttpRequest(HttpMethod.Put, new Uri("videos", UriKind.Relative), pooledSession);
        Video? wsSingle = await YouTubeApi.ReadSingleResourceAsync<Video>(wsResp, CancellationToken.None);
        _ = wsSingle.Should().NotBeNull();

        this._fixture.RegisterRawResponse("PUT", "/videos", "null", "application/json", StatusCodes.Status200OK);
        using HttpResponseMessage nullResp = await YouTubeApi.PerformHttpRequest(HttpMethod.Put, new Uri("videos", UriKind.Relative), pooledSession);
        Video? nullSingle = await YouTubeApi.ReadSingleResourceAsync<Video>(nullResp, CancellationToken.None);
        _ = nullSingle.Should().NotBeNull();

        // ReadSingleResourceAsync error paths: raw Google error object, non-string error message, plain text error, null literal, JSON array
        using HttpResponseMessage rawGoogleErrResp = new(HttpStatusCode.Forbidden)
        {
            Content = new StringContent("""{"error":{"code":403,"message":"Raw forbidden","errors":[{"reason":"forbidden"}]}}""", Encoding.UTF8, "application/json")
        };
        Video? rawGoogleErrSingle = await YouTubeApi.ReadSingleResourceAsync<Video>(rawGoogleErrResp, CancellationToken.None);
        _ = rawGoogleErrSingle!.Message.Should().Be("Raw forbidden");
        _ = rawGoogleErrSingle.ApiError!.Code.Should().Be(403);
        _ = rawGoogleErrSingle.VideoStatus.Should().BeNull();

        using HttpResponseMessage missingMsgErrResp = new(HttpStatusCode.BadRequest)
        {
            Content = new StringContent("""{"error":{"code":400}}""", Encoding.UTF8, "application/json")
        };
        Video? missingMsgErrSingle = await YouTubeApi.ReadSingleResourceAsync<Video>(missingMsgErrResp, CancellationToken.None);
        _ = missingMsgErrSingle!.Message.Should().BeEmpty();
        _ = missingMsgErrSingle.ApiError!.Code.Should().Be(400);

        using HttpResponseMessage nonStringMsgErrResp = new(HttpStatusCode.BadRequest)
        {
            Content = new StringContent("""{"error":{"code":400,"message":123}}""", Encoding.UTF8, "application/json")
        };
        Video? nonStringMsgErrSingle = await YouTubeApi.ReadSingleResourceAsync<Video>(nonStringMsgErrResp, CancellationToken.None);
        _ = nonStringMsgErrSingle!.Message.Should().Be("""{"error":{"code":400,"message":123}}""");

        using HttpResponseMessage plainTextErrResp = new(HttpStatusCode.BadGateway)
        {
            Content = new StringContent("Bad Gateway", Encoding.UTF8, "text/plain")
        };
        Video? plainTextErrSingle = await YouTubeApi.ReadSingleResourceAsync<Video>(plainTextErrResp, CancellationToken.None);
        _ = plainTextErrSingle!.Message.Should().Be("Bad Gateway");

        using HttpResponseMessage nullErrResp = new(HttpStatusCode.InternalServerError)
        {
            Content = new StringContent("null", Encoding.UTF8, "application/json")
        };
        Video? nullErrSingle = await YouTubeApi.ReadSingleResourceAsync<Video>(nullErrResp, CancellationToken.None);
        _ = nullErrSingle.Should().NotBeNull();
        _ = nullErrSingle!.Message.Should().BeNull();

        using HttpResponseMessage arrayErrResp = new(HttpStatusCode.BadRequest)
        {
            Content = new StringContent("""[{"error":"array"}]""", Encoding.UTF8, "application/json")
        };
        Video? arrayErrSingle = await YouTubeApi.ReadSingleResourceAsync<Video>(arrayErrResp, CancellationToken.None);
        _ = arrayErrSingle!.Message.Should().Be("""[{"error":"array"}]""");

        using FailingHandler failingHandler = new();
        using HttpClient failingClient = new(failingHandler, disposeHandler: false);
        using YouTubeSession failingSession = new()
        {
            Token = new YouTubeToken { AccessToken = "tok", Scopes = [YouTubeScope.YouTubeForceSsl] },
            CustomBaseUri = this._fixture.RestBaseUri,
            CustomHttpClient = failingClient
        };
        Video? transportErrVideo = await Video.UpdateAsync(failingSession, new VideoUpdateRequest { Id = "V_ERR" });
        _ = transportErrVideo!.IsSuccessStatusCode.Should().BeFalse();
        _ = transportErrVideo.HttpStatus.Should().Be(0);
        _ = transportErrVideo.Message.Should().Contain("Simulated network failure");
    }

    #endregion YouTubeSession

    #region Private Nested Types

    /// <summary>
    /// Stub HTTP handler that delegates request handling to a caller-supplied callback for deterministic synchronization.
    /// </summary>
    /// <remarks>
    /// Initializes a new instance of the <see cref="DelegateHttpMessageHandler"/> class.
    /// </remarks>
    /// <param name="handler">The delegate invoked for each outbound <see cref="HttpRequestMessage"/>.</param>
    private sealed class DelegateHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        /// <summary>
        /// The delegate invoked to produce a response for each request.
        /// </summary>
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler = handler;

        /// <inheritdoc/>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            this._handler(request, cancellationToken);
    }

    /// <summary>
    /// Stub HTTP handler that throws <see cref="HttpRequestException"/> to test transport resilience.
    /// </summary>
    private sealed class FailingHandler : HttpMessageHandler
    {
        /// <inheritdoc/>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new HttpRequestException("Simulated network failure");
    }

    /// <summary>
    /// Stub HTTP handler that throws <see cref="TimeoutException"/> to test timeout resilience.
    /// </summary>
    private sealed class TimeoutHandler : HttpMessageHandler
    {
        /// <inheritdoc/>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new TimeoutException("Simulated timeout");
    }

    #endregion Private Nested Types
}
