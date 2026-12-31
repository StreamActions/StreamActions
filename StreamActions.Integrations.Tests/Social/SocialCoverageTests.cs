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
using StreamActions.Integrations.Social.Bluesky;
using StreamActions.Integrations.Social.Mastodon;
using StreamActions.Integrations.Social.Threads;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace StreamActions.Integrations.Tests.Social;

public sealed class SocialCoverageTests
{
    #region StubHttpMessageHandler

    /// <summary>
    /// Deterministic in-memory <see cref="HttpMessageHandler"/> for offline social client tests.
    /// </summary>
    /// <param name="handler">Delegate generating a response for each outgoing request.</param>
    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        /// <summary>
        /// Gets the captured outgoing requests in arrival order.
        /// </summary>
        public List<HttpRequestMessage> Requests { get; } = [];

        /// <summary>
        /// Initializes a new instance of the <see cref="StubHttpMessageHandler"/> class with a synchronous delegate.
        /// </summary>
        /// <param name="syncHandler">Synchronous response factory.</param>
        public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> syncHandler)
            : this((request, _) => Task.FromResult(syncHandler(request)))
        {
        }

        /// <inheritdoc />
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.Requests.Add(request);
            return handler(request, cancellationToken);
        }
    }

    /// <summary>
    /// Creates a JSON <see cref="HttpResponseMessage"/> with the given status code and payload.
    /// </summary>
    /// <param name="json">The raw JSON response body.</param>
    /// <param name="statusCode">The HTTP status code.</param>
    /// <returns>The constructed response message.</returns>
    private static HttpResponseMessage JsonResponse(string json, HttpStatusCode statusCode = HttpStatusCode.OK) =>
        new(statusCode)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

    #endregion StubHttpMessageHandler

    #region BlueskyModels

    [Theory]
    [Trait("Member", "ExpiresIn")]
    [InlineData(90L, 90)]
    [InlineData(0L, null)]
    [InlineData(-5L, null)]
    [InlineData(null, null)]
    public void BlueskyParResponse_ExpiresIn_HandlesAllSecondsValues(long? seconds, int? expectedSeconds)
    {
        BlueskyParResponse response = new() { ExpiresInSeconds = seconds };
        TimeSpan? expected = expectedSeconds.HasValue ? TimeSpan.FromSeconds(expectedSeconds.Value) : null;

        _ = response.ExpiresIn.Should().Be(expected);
    }

    [Theory]
    [Trait("Member", "ExpiresIn")]
    [InlineData(3600L, 3600)]
    [InlineData(0L, null)]
    [InlineData(-10L, null)]
    [InlineData(null, null)]
    public void BlueskyOAuthTokenResponse_ExpiresIn_HandlesAllSecondsValues(long? seconds, int? expectedSeconds)
    {
        BlueskyOAuthTokenResponse response = new() { ExpiresInSeconds = seconds };
        TimeSpan? expected = expectedSeconds.HasValue ? TimeSpan.FromSeconds(expectedSeconds.Value) : null;

        _ = response.ExpiresIn.Should().Be(expected);
    }

    #endregion BlueskyModels

    #region BlueskyDpopProofGenerator

    [Theory]
    [Trait("Member", "BlueskyDpopProofGenerator")]
    [InlineData(true)]
    [InlineData(false)]
    public void BlueskyDpopProofGenerator_WhenKeyIsNotP256_ThrowsArgumentException(bool ownsKey)
    {
        using ECDsa p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        Action act = () => _ = new BlueskyDpopProofGenerator(p384, ownsKey);
        _ = act.Should().Throw<ArgumentException>().WithParameterName("ecdsa");
    }

    [Fact]
    [Trait("Member", "ExportPublicJwkJson")]
    public void ExportPublicJwkJson_AndGetJwkThumbprint_ReturnCanonicalP256Metadata()
    {
        using BlueskyDpopProofGenerator generator = new();

        string jwkJson = generator.ExportPublicJwkJson();
        string thumbprint = generator.GetJwkThumbprint();

        using JsonDocument document = JsonDocument.Parse(jwkJson);
        _ = document.RootElement.GetProperty("crv").GetString().Should().Be("P-256");
        _ = document.RootElement.GetProperty("kty").GetString().Should().Be("EC");
        _ = document.RootElement.GetProperty("x").GetString().Should().NotBeNullOrWhiteSpace();
        _ = document.RootElement.GetProperty("y").GetString().Should().NotBeNullOrWhiteSpace();
        _ = thumbprint.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    [Trait("Member", "UpdateNonce")]
    public void UpdateNonce_WhenBlank_DoesNotOverwriteExistingNonce()
    {
        using BlueskyDpopProofGenerator generator = new();
        Uri target = new("https://bsky.social/xrpc/app.bsky.feed.getAuthorFeed");

        generator.UpdateNonce(target, "nonce-1");
        generator.UpdateNonce(target, "   ");
        generator.UpdateNonce(target, null);

        _ = generator.GetNonce(target).Should().Be("nonce-1");
    }

    [Fact]
    [Trait("Member", "CreateProof")]
    public void CreateProof_WhenTargetUriIsRelative_ThrowsArgumentException()
    {
        using BlueskyDpopProofGenerator generator = new();
        Action act = () => _ = generator.CreateProof("POST", new Uri("/oauth/token", UriKind.Relative));

        _ = act.Should().Throw<ArgumentException>().WithParameterName("requestUri");
    }

    [Fact]
    [Trait("Member", "Dispose")]
    public void Dispose_WhenCalledMultipleTimesOrWithoutOwnership_IsSafe()
    {
        using ECDsa sharedKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using BlueskyDpopProofGenerator generator = new(sharedKey, ownsKey: false);

        generator.Dispose();
        generator.Dispose();

        Action exportAfterGeneratorDispose = () => _ = sharedKey.ExportParameters(includePrivateParameters: false);
        _ = exportAfterGeneratorDispose.Should().NotThrow();
    }

    #endregion BlueskyDpopProofGenerator

    #region BlueskyRichTextHelper

    [Theory]
    [Trait("Member", "CountGraphemes")]
    [InlineData(null, 0)]
    [InlineData("", 0)]
    [InlineData("hi", 2)]
    public void CountGraphemes_HandlesNullEmptyAndText(string? input, int expected) =>
        _ = BlueskyRichTextHelper.CountGraphemes(input).Should().Be(expected);

    [Theory]
    [Trait("Member", "CountUtf8Bytes")]
    [InlineData(null, 0)]
    [InlineData("", 0)]
    [InlineData("hi", 2)]
    public void CountUtf8Bytes_HandlesNullEmptyAndText(string? input, int expected) =>
        _ = BlueskyRichTextHelper.CountUtf8Bytes(input).Should().Be(expected);

    [Fact]
    [Trait("Member", "Truncate")]
    public void Truncate_HandlesEmptyZeroBudgetsAndNoEllipsisBudget()
    {
        _ = BlueskyRichTextHelper.Truncate(null).Should().BeEmpty();
        _ = BlueskyRichTextHelper.Truncate("abc", maxGraphemes: 0).Should().BeEmpty();
        _ = BlueskyRichTextHelper.Truncate("abc", maxUtf8Bytes: 0).Should().BeEmpty();
        _ = BlueskyRichTextHelper.Truncate("abc", maxGraphemes: 1, maxUtf8Bytes: 3).Should().Be("…");
        _ = BlueskyRichTextHelper.Truncate("abc", maxGraphemes: 2, maxUtf8Bytes: 2).Should().Be("ab");
    }

    [Fact]
    [Trait("Member", "BuildFacetsAsync")]
    public async Task BuildFacetsAsync_HandlesEmptyNegativeLimitOverlapAndInvalidHashtags()
    {
        IReadOnlyList<BlueskyRichTextFacet> empty = await BlueskyRichTextHelper.BuildFacetsAsync(
            string.Empty,
            cancellationToken: TestContext.Current.CancellationToken);
        _ = empty.Should().BeEmpty();

        Func<Task> negative = () => BlueskyRichTextHelper.BuildFacetsAsync(
            "hello",
            maxMentionLookups: -1,
            cancellationToken: TestContext.Current.CancellationToken);
        _ = await negative.Should().ThrowAsync<ArgumentOutOfRangeException>().WithParameterName("maxMentionLookups");

        string longTag = new('a', 65);
        string text = $"See https://example.com/@overlap.bsky.social#dup! https://example.com/(#foo) #12345 #{longTag} @missing.bsky.social #valid,";
        int calls = 0;

        IReadOnlyList<BlueskyRichTextFacet> facets = await BlueskyRichTextHelper.BuildFacetsAsync(
            text,
            (handle, _) =>
            {
                calls++;
                return Task.FromResult<string?>(string.Equals(handle, "missing.bsky.social", StringComparison.Ordinal) ? null : "did:plc:123");
            },
            maxMentionLookups: 2,
            cancellationToken: TestContext.Current.CancellationToken);

        _ = calls.Should().Be(1);
        _ = facets.Should().HaveCount(3);
        _ = facets[0].Features![0].Type.Should().Be(BlueskyRichTextHelper.LinkFacetType);
        _ = facets[0].Features![0].Uri.Should().Be(new Uri("https://example.com/@overlap.bsky.social#dup"));
        _ = facets[1].Features![0].Type.Should().Be(BlueskyRichTextHelper.LinkFacetType);
        _ = facets[2].Features![0].Tag.Should().Be("valid");
    }

    [Fact]
    [Trait("Member", "BuildFacetsAsync")]
    public async Task BuildFacetsAsync_RespectsMaxMentionLookupsCap()
    {
        string text = "@one.example @two.example @three.example";
        int calls = 0;

        IReadOnlyList<BlueskyRichTextFacet> facets = await BlueskyRichTextHelper.BuildFacetsAsync(
            text,
            (handle, _) =>
            {
                calls++;
                return Task.FromResult<string?>($"did:plc:{handle}");
            },
            maxMentionLookups: 1,
            cancellationToken: TestContext.Current.CancellationToken);

        _ = calls.Should().Be(1);
        _ = facets.Should().ContainSingle();
    }

    #endregion BlueskyRichTextHelper

    #region BlueskyClient

    [Fact]
    [Trait("Member", "BlueskyClient")]
    public void BlueskyClient_PublicConstructorAndValidation_EnforceAbsoluteHttpsEndpoints()
    {
        using HttpClient httpClient = new();
        BlueskyClient defaultClient = new(httpClient);
        _ = defaultClient.ServiceUri.Should().Be(BlueskyClient.DefaultServiceUri);

        Action relative = () => _ = new BlueskyClient(httpClient, new Uri("/relative", UriKind.Relative));
        _ = relative.Should().Throw<ArgumentException>().WithParameterName("serviceUri");

        Action insecure = () => _ = new BlueskyClient(httpClient, new Uri("http://example.com/"));
        _ = insecure.Should().Throw<ArgumentException>().WithParameterName("serviceUri");
    }

    [Fact]
    [Trait("Member", "BuildClientMetadata")]
    public void BuildClientMetadata_AndPkce_HandleDefaultsAndValidation()
    {
        BlueskyPkceChallenge randomPkce = BlueskyClient.CreatePkceChallenge();
        _ = randomPkce.CodeVerifier.Should().NotBeNullOrWhiteSpace();
        _ = randomPkce.CodeChallengeMethod.Should().Be("S256");

        Action emptyRedirects = () => _ = BlueskyClient.BuildClientMetadata(
            new Uri("https://app.example/client.json"),
            "StreamActions",
            new Uri("https://app.example/"),
            []);
        _ = emptyRedirects.Should().Throw<ArgumentException>().WithParameterName("redirectUris");

        BlueskyOAuthClientMetadata metadata = BlueskyClient.BuildClientMetadata(
            new Uri("https://app.example/client.json"),
            "StreamActions",
            new Uri("https://app.example/"),
            [new Uri("https://app.example/callback")],
            scope: "   ",
            applicationType: " ");

        _ = metadata.Scope.Should().Be(BlueskyClient.DefaultOAuthScope);
        _ = metadata.ApplicationType.Should().Be("web");
    }

    [Fact]
    [Trait("Member", "ConvertAtUriToWebUrl")]
    public void ConvertAtUriToWebUrl_HandlesInvalidAndFallbackActors()
    {
        _ = BlueskyClient.ConvertAtUriToWebUrl(null).Should().BeNull();
        _ = BlueskyClient.ConvertAtUriToWebUrl("https://bsky.app/profile/alice").Should().BeNull();
        _ = BlueskyClient.ConvertAtUriToWebUrl("at://did:plc:abc/app.bsky.feed.like/123").Should().BeNull();

        Uri? url = BlueskyClient.ConvertAtUriToWebUrl("at://did:plc:abc/app.bsky.feed.post/xyz");
        _ = url.Should().Be(new Uri("https://bsky.app/profile/did%3Aplc%3Aabc/post/xyz"));
    }

    [Fact]
    [Trait("Member", "ResolveHandleAsync")]
    public async Task ResolveHandleAsync_WhenNotFoundBadRequestOrEmpty_ReturnsNull()
    {
        int call = 0;
        using StubHttpMessageHandler handler = new(_ =>
        {
            call++;
            return call switch
            {
                1 => new HttpResponseMessage(HttpStatusCode.NotFound),
                2 => new HttpResponseMessage(HttpStatusCode.BadRequest),
                _ => JsonResponse("""{"did":"   "}""")
            };
        });
        using HttpClient httpClient = new(handler);
        BlueskyClient client = new(httpClient, new Uri("http://127.0.0.1:5000"), new Uri("http://127.0.0.1:5000"), allowLoopbackForTesting: true);

        _ = (await client.ResolveHandleAsync("missing.bsky.social", TestContext.Current.CancellationToken)).Should().BeNull();
        _ = (await client.ResolveHandleAsync("bad.bsky.social", TestContext.Current.CancellationToken)).Should().BeNull();
        _ = (await client.ResolveHandleAsync("blank.bsky.social", TestContext.Current.CancellationToken)).Should().BeNull();
    }

    [Fact]
    [Trait("Member", "ResolvePdsEndpointAsync")]
    public async Task ResolvePdsEndpointAsync_HandlesDidWebUnsupportedAndMissingService()
    {
        using StubHttpMessageHandler handler = new(request => request.RequestUri!.AbsolutePath.EndsWith("/did%3Aplc%3Amissing", StringComparison.OrdinalIgnoreCase)
                ? JsonResponse("""{"id":"did:plc:missing","service":[]}""")
                : JsonResponse("""{"id":"did:plc:alt","service":[{"id":"#atproto_pds","type":"Other","serviceEndpoint":"https://pds.example"}]}"""));
        using HttpClient httpClient = new(handler);
        BlueskyClient client = new(httpClient, new Uri("http://127.0.0.1:5000"), new Uri("http://127.0.0.1:5000"), allowLoopbackForTesting: true);

        Func<Task> unsupported = () => client.ResolvePdsEndpointAsync("did:key:z123", TestContext.Current.CancellationToken);
        _ = await unsupported.Should().ThrowAsync<NotSupportedException>();

        Func<Task> missing = () => client.ResolvePdsEndpointAsync("did:plc:missing", TestContext.Current.CancellationToken);
        _ = await missing.Should().ThrowAsync<InvalidOperationException>();

        Uri discovered = await client.ResolvePdsEndpointAsync("did:plc:alt", TestContext.Current.CancellationToken);
        _ = discovered.Should().Be(new Uri("https://pds.example/"));

        Uri webDiscovered = await client.ResolvePdsEndpointAsync("did:web:example.com", TestContext.Current.CancellationToken);
        _ = webDiscovered.Should().Be(new Uri("https://pds.example/"));
        _ = handler.Requests[^1].RequestUri.Should().Be(new Uri("https://example.com/.well-known/did.json"));
    }

    [Fact]
    [Trait("Member", "BuildAuthorizeUri")]
    public void BuildAuthorizeUri_ConstructsExpectedQueryParameters()
    {
        Uri result = BlueskyClient.BuildAuthorizeUri(
            new Uri("https://bsky.social/oauth/authorize"),
            new Uri("https://app.example/client-metadata.json"),
            "urn:ietf:params:oauth:request_uri:abc");

        _ = result.ToString().Should().Be("https://bsky.social/oauth/authorize?client_id=https%3A%2F%2Fapp.example%2Fclient-metadata.json&request_uri=urn%3Aietf%3Aparams%3Aoauth%3Arequest_uri%3Aabc");
    }

    [Fact]
    [Trait("Member", "RefreshOAuthTokenAsync")]
    public async Task RefreshOAuthTokenAsync_RetriesWithDpopNonceAndHandlesEmptyResponse()
    {
        int call = 0;
        using StubHttpMessageHandler handler = new(_ =>
        {
            call++;
            if (call == 1)
            {
                HttpResponseMessage challenge = new(HttpStatusCode.Unauthorized);
                challenge.Headers.Add(BlueskyClient.DpopNonceHeader, "nonce-refresh-1");
                challenge.Headers.WwwAuthenticate.Add(new AuthenticationHeaderValue("DPoP", "error=\"use_dpop_nonce\""));
                return challenge;
            }

            if (call == 2)
            {
                HttpResponseMessage ok = JsonResponse("""{"access_token":"new-at","refresh_token":"new-rt","token_type":"DPoP","expires_in":3600}""");
                ok.Headers.Add(BlueskyClient.DpopNonceHeader, "nonce-refresh-2");
                return ok;
            }

            return JsonResponse("null");
        });
        using BlueskyDpopProofGenerator dpop = new();
        using HttpClient httpClient = new(handler);
        BlueskyClient client = new(httpClient, new Uri("http://127.0.0.1:5000"), new Uri("http://127.0.0.1:5000"), dpop, allowLoopbackForTesting: true);

        BlueskyOAuthTokenResponse rotated = await client.RefreshOAuthTokenAsync(
            new Uri("https://auth.example/oauth/token"),
            new Uri("https://app.example/client-metadata.json"),
            "old-rt",
            TestContext.Current.CancellationToken);

        _ = rotated.AccessToken.Should().Be("new-at");
        _ = rotated.ExpiresIn.Should().Be(TimeSpan.FromHours(1));
        _ = dpop.GetNonce(new Uri("https://auth.example/oauth/token")).Should().Be("nonce-refresh-2");

        Func<Task> empty = () => client.RefreshOAuthTokenAsync(
            new Uri("https://auth.example/oauth/token"),
            new Uri("https://app.example/client-metadata.json"),
            "old-rt",
            TestContext.Current.CancellationToken);
        _ = await empty.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    [Trait("Member", "SendWithDpopRetryAsync")]
    public async Task SendWithDpopRetryAsync_DoesNotRetryNonNonceErrorsAndCoversNonJsonBodies()
    {
        int call = 0;
        using StubHttpMessageHandler handler = new(_ =>
        {
            call++;
            HttpResponseMessage response = call switch
            {
                1 => new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("   ") },
                2 => new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("not-json") },
                3 => CreateNonNonceWwwAuthenticateResponse(),
                4 => JsonResponse("[]", HttpStatusCode.BadRequest),
                5 => JsonResponse("""{"other":1}""", HttpStatusCode.BadRequest),
                _ => JsonResponse("""{"error":"invalid_grant"}""", HttpStatusCode.BadRequest)
            };
            response.Headers.Add(BlueskyClient.DpopNonceHeader, "nonce-value");
            return response;
        });
        using BlueskyDpopProofGenerator dpop = new();
        using HttpClient httpClient = new(handler);
        BlueskyClient client = new(httpClient, new Uri("http://127.0.0.1:5000"), new Uri("http://127.0.0.1:5000"), dpop, allowLoopbackForTesting: true);

        for (int attempt = 0; attempt < 6; attempt++)
        {
            Func<Task> callAction = () => client.GetAuthorFeedAsync("at-token", "did:plc:1", useDpop: true, cancellationToken: TestContext.Current.CancellationToken);
            _ = await callAction.Should().ThrowAsync<HttpRequestException>();
        }

        _ = call.Should().Be(6);

        static HttpResponseMessage CreateNonNonceWwwAuthenticateResponse()
        {
            HttpResponseMessage message = new(HttpStatusCode.BadRequest)
            {
                Content = new StringContent(" ")
            };
            message.Headers.WwwAuthenticate.Add(new AuthenticationHeaderValue("DPoP", "realm=\"api\""));
            return message;
        }
    }

    [Fact]
    [Trait("Member", "BlueskyClient")]
    public async Task BlueskyClient_Endpoints_HandleValidationOptionalParametersAndNullBodies()
    {
        using StubHttpMessageHandler handler = new(request =>
        {
            string path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("uploadBlob", StringComparison.Ordinal))
            {
                _ = request.Headers.Authorization?.Scheme.Should().Be("DPoP");
                return JsonResponse("""{"blob":{"$type":"blob","mimeType":"image/png","size":3}}""");
            }

            if (path.EndsWith("getRepostedBy", StringComparison.Ordinal))
            {
                string query = request.RequestUri.Query;
                _ = query.Should().Contain("cid=cid123").And.Contain("cursor=cur1");
                return JsonResponse("null");
            }

            return JsonResponse("null");
        });
        using BlueskyDpopProofGenerator dpop = new();
        using HttpClient httpClient = new(handler);
        BlueskyClient client = new(httpClient, new Uri("http://127.0.0.1:5000"), new Uri("http://127.0.0.1:5000"), dpop, allowLoopbackForTesting: true);

        _ = await FluentActions.Awaiting(() => client.DiscoverProtectedResourceAsync(new Uri("http://127.0.0.1:5000"), TestContext.Current.CancellationToken))
            .Should().ThrowAsync<InvalidOperationException>();
        _ = await FluentActions.Awaiting(() => client.DiscoverAuthorizationServerAsync(new Uri("http://127.0.0.1:5000"), TestContext.Current.CancellationToken))
            .Should().ThrowAsync<InvalidOperationException>();
        _ = await FluentActions.Awaiting(() => client.PushAuthorizationRequestAsync(
                new Uri("http://127.0.0.1:5000/par"),
                new Uri("https://app.example/client.json"),
                new Uri("https://app.example/cb"),
                "state",
                BlueskyClient.CreatePkceChallenge("verifier"),
                scope: "atproto",
                loginHint: "alice.bsky.social",
                cancellationToken: TestContext.Current.CancellationToken))
            .Should().ThrowAsync<InvalidOperationException>();
        _ = await FluentActions.Awaiting(() => client.ExchangeAuthorizationCodeAsync(
                new Uri("http://127.0.0.1:5000/token"),
                new Uri("https://app.example/client.json"),
                new Uri("https://app.example/cb"),
                "code",
                "verifier",
                TestContext.Current.CancellationToken))
            .Should().ThrowAsync<InvalidOperationException>();
        _ = await FluentActions.Awaiting(() => client.CreateSessionAsync("alice", "pw", TestContext.Current.CancellationToken))
            .Should().ThrowAsync<InvalidOperationException>();
        _ = await FluentActions.Awaiting(() => client.RefreshSessionAsync("rt", TestContext.Current.CancellationToken))
            .Should().ThrowAsync<InvalidOperationException>();
        _ = await FluentActions.Awaiting(() => client.UploadBlobAsync("token", [], "image/png", cancellationToken: TestContext.Current.CancellationToken))
            .Should().ThrowAsync<ArgumentException>().WithParameterName("data");

        BlueskyBlobRef blob = await client.UploadBlobAsync("token", [1, 2, 3], "image/png", useDpop: true, cancellationToken: TestContext.Current.CancellationToken);
        _ = blob.Size.Should().Be(3);

        _ = await FluentActions.Awaiting(() => client.CreatePostRecordAsync("token", "did:plc:1", new BlueskyPostRecord { Text = "hi" }, cancellationToken: TestContext.Current.CancellationToken))
            .Should().ThrowAsync<InvalidOperationException>();

        _ = await FluentActions.Awaiting(() => client.GetAuthorFeedAsync("token", "did:plc:1", limit: 0, cancellationToken: TestContext.Current.CancellationToken))
            .Should().ThrowAsync<ArgumentOutOfRangeException>().WithParameterName("limit");
        BlueskyAuthorFeedResponse feed = await client.GetAuthorFeedAsync("token", "did:plc:1", filter: " ", limit: 10, cursor: "c1", cancellationToken: TestContext.Current.CancellationToken);
        _ = feed.Feed.Should().BeEmpty();

        _ = await FluentActions.Awaiting(() => client.ListNotificationsAsync("token", limit: 101, cancellationToken: TestContext.Current.CancellationToken))
            .Should().ThrowAsync<ArgumentOutOfRangeException>().WithParameterName("limit");
        BlueskyNotificationsResponse notifications = await client.ListNotificationsAsync("token", ["mention", " "], limit: 10, cursor: "c2", cancellationToken: TestContext.Current.CancellationToken);
        _ = notifications.Notifications.Should().BeEmpty();

        IReadOnlyList<BlueskyPostView> emptyPosts = await client.GetPostsAsync("token", ["   "], cancellationToken: TestContext.Current.CancellationToken);
        _ = emptyPosts.Should().BeEmpty();
        IReadOnlyList<BlueskyPostView> nullPosts = await client.GetPostsAsync("token", ["at://did:plc:1/app.bsky.feed.post/1"], cancellationToken: TestContext.Current.CancellationToken);
        _ = nullPosts.Should().BeEmpty();

        _ = await FluentActions.Awaiting(() => client.GetRepostedByAsync("token", "at://did:plc:1/app.bsky.feed.post/1", limit: 0, cancellationToken: TestContext.Current.CancellationToken))
            .Should().ThrowAsync<ArgumentOutOfRangeException>().WithParameterName("limit");
        BlueskyGetRepostedByResponse repostedBy = await client.GetRepostedByAsync(
            "token",
            "at://did:plc:1/app.bsky.feed.post/1",
            cid: "cid123",
            limit: 10,
            cursor: "cur1",
            cancellationToken: TestContext.Current.CancellationToken);
        _ = repostedBy.RepostedBy.Should().BeEmpty();
    }

    [Fact]
    [Trait("Member", "UploadBlobAsync")]
    public async Task UploadBlobAsync_WhenResponseIsNull_ThrowsInvalidOperationException()
    {
        using StubHttpMessageHandler handler = new(_ => JsonResponse("null"));
        using HttpClient httpClient = new(handler);
        BlueskyClient client = new(httpClient, new Uri("http://127.0.0.1:5000"), new Uri("http://127.0.0.1:5000"), allowLoopbackForTesting: true);

        _ = await FluentActions.Awaiting(() => client.UploadBlobAsync("token", [1, 2], "image/png", cancellationToken: TestContext.Current.CancellationToken))
            .Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    [Trait("Member", "SendAuthenticatedAsync")]
    public async Task SendAuthenticatedAsync_WhenDpopRequestedWithoutGenerator_ThrowsInvalidOperationException()
    {
        using StubHttpMessageHandler handler = new(_ => JsonResponse("{}"));
        using HttpClient httpClient = new(handler);
        BlueskyClient client = new(httpClient, new Uri("http://127.0.0.1:5000"), new Uri("http://127.0.0.1:5000"), dpopProofGenerator: null, allowLoopbackForTesting: true);

        _ = await FluentActions.Awaiting(() => client.GetAuthorFeedAsync("token", "did:plc:1", useDpop: true, cancellationToken: TestContext.Current.CancellationToken))
            .Should().ThrowAsync<InvalidOperationException>();
    }

    #endregion BlueskyClient

    #region BlueskySocialPlatform

    [Fact]
    [Trait("Member", "ProfileUrl")]
    public void BlueskySocialPlatform_AccountNameAndProfileUrl_HandleHandleDidAndBlank()
    {
        using HttpClient httpClient = new();
        BlueskyClient client = new(httpClient, new Uri("http://127.0.0.1:5000"), new Uri("http://127.0.0.1:5000"), allowLoopbackForTesting: true);

        BlueskySocialPlatform withHandle = new(client, new BlueskyPlatformOptions { Handle = " @alice.bsky.social ", Did = "did:plc:1" });
        _ = withHandle.AccountName.Should().Be("@alice.bsky.social");
        _ = withHandle.ProfileUrl.Should().Be(new Uri("https://bsky.app/profile/alice.bsky.social"));

        BlueskySocialPlatform withDidOnly = new(client, new BlueskyPlatformOptions { Did = "did:plc:123" });
        _ = withDidOnly.AccountName.Should().BeNull();
        _ = withDidOnly.ProfileUrl.Should().Be(new Uri("https://bsky.app/profile/did%3Aplc%3A123"));

        BlueskySocialPlatform empty = new(client, new BlueskyPlatformOptions());
        _ = empty.IsConfigured.Should().BeFalse();
        _ = empty.ProfileUrl.Should().BeNull();
        _ = empty.SupportedPollTypes.Should().Contain(SocialPollType.Posts);
    }

    [Fact]
    [Trait("Member", "FetchAsync")]
    public async Task BlueskySocialPlatform_FetchAsync_HandlesUnconfiguredUnsupportedAndHttpErrors()
    {
        using StubHttpMessageHandler handler = new(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        using HttpClient httpClient = new(handler);
        BlueskyClient client = new(httpClient, new Uri("http://127.0.0.1:5000"), new Uri("http://127.0.0.1:5000"), allowLoopbackForTesting: true);

        BlueskySocialPlatform unconfigured = new(client, new BlueskyPlatformOptions());
        SocialFetchResult notConfigured = await unconfigured.FetchAsync(SocialPollType.Posts, cancellationToken: TestContext.Current.CancellationToken);
        _ = notConfigured.Succeeded.Should().BeFalse();

        BlueskySocialPlatform configured = new(client, new BlueskyPlatformOptions
        {
            ServiceUri = new Uri("http://127.0.0.1:5000"),
            AccessToken = "token",
            Did = "did:plc:me"
        });

        SocialFetchResult unsupported = await configured.FetchAsync((SocialPollType)999, cancellationToken: TestContext.Current.CancellationToken);
        _ = unsupported.Succeeded.Should().BeFalse();
        _ = unsupported.ErrorMessage.Should().Contain("Unsupported");

        SocialFetchResult failed = await configured.FetchAsync(SocialPollType.Posts, cancellationToken: TestContext.Current.CancellationToken);
        _ = failed.Succeeded.Should().BeFalse();
        _ = failed.ErrorMessage.Should().Contain("ServiceUnavailable");
    }

    [Fact]
    [Trait("Member", "CreatePostAsync")]
    public async Task BlueskySocialPlatform_CreatePostAsync_HandlesValidationEmbedLangsAndErrors()
    {
        bool fail = false;
        using StubHttpMessageHandler handler = new(_ => fail
            ? new HttpResponseMessage(HttpStatusCode.InternalServerError)
            : JsonResponse("""{"uri":"at://did:plc:me/app.bsky.feed.post/abc","cid":"bafy1"}"""));
        using HttpClient httpClient = new(handler);
        BlueskyClient client = new(httpClient, new Uri("http://127.0.0.1:5000"), new Uri("http://127.0.0.1:5000"), allowLoopbackForTesting: true);

        BlueskySocialPlatform unconfigured = new(client, new BlueskyPlatformOptions());
        _ = (await unconfigured.CreatePostAsync("hi", cancellationToken: TestContext.Current.CancellationToken)).Succeeded.Should().BeFalse();

        BlueskySocialPlatform configured = new(client, new BlueskyPlatformOptions
        {
            ServiceUri = new Uri("http://127.0.0.1:5000"),
            AccessToken = "token",
            Did = "did:plc:me",
            Handle = "me.bsky.social",
            Langs = ["en"]
        });

        _ = (await configured.CreatePostAsync("   ", cancellationToken: TestContext.Current.CancellationToken)).Succeeded.Should().BeFalse();

        SocialPostResult posted = await configured.CreatePostAsync(
            "Live now!",
            new SocialLinkCard { Url = new Uri("https://example.com/live") },
            TestContext.Current.CancellationToken);
        _ = posted.Succeeded.Should().BeTrue();
        _ = posted.PostUrl.Should().Be(new Uri("https://bsky.app/profile/me.bsky.social/post/abc"));

        fail = true;
        SocialPostResult failed = await configured.CreatePostAsync("oops", cancellationToken: TestContext.Current.CancellationToken);
        _ = failed.Succeeded.Should().BeFalse();
        _ = failed.ErrorMessage.Should().Contain("InternalServerError");
    }

    [Fact]
    [Trait("Member", "ResolveAccountIdAsync")]
    public async Task BlueskySocialPlatform_ResolveAccountIdAsync_HandlesBlankAndHttpErrors()
    {
        using StubHttpMessageHandler handler = new(_ => new HttpResponseMessage(HttpStatusCode.BadGateway));
        using HttpClient httpClient = new(handler);
        BlueskyClient client = new(httpClient, new Uri("http://127.0.0.1:5000"), new Uri("http://127.0.0.1:5000"), allowLoopbackForTesting: true);
        BlueskySocialPlatform platform = new(client, new BlueskyPlatformOptions());

        _ = (await platform.ResolveAccountIdAsync(" ", TestContext.Current.CancellationToken)).Should().BeNull();
        _ = (await platform.ResolveAccountIdAsync("alice.bsky.social", TestContext.Current.CancellationToken)).Should().BeNull();
    }

    [Fact]
    [Trait("Member", "FetchAsync")]
    public async Task BlueskySocialPlatform_FetchNotificationsAndPosts_HandlesEdgeShapesAndBatchErrors()
    {
        using StubHttpMessageHandler handler = new(request =>
        {
            string path = request.RequestUri!.AbsolutePath;
            return path.EndsWith("getAuthorFeed", StringComparison.Ordinal)
                ? JsonResponse("""{"feed":[{"post":{"uri":"at://did:plc:me/app.bsky.feed.post/1","author":{"did":"did:plc:me"},"record":null}}]}""")
                : path.EndsWith("listNotifications", StringComparison.Ordinal)
                ? JsonResponse("""
                {
                  "notifications": [
                    { "uri": "", "reason": "mention" },
                    { "uri": "at://did:plc:a/app.bsky.feed.post/1", "reason": "reply", "author": { "did": "did:plc:a", "handle": "a.bsky.social" }, "record": { "text": "reply text" } },
                    { "uri": "at://did:plc:b/app.bsky.feed.post/2", "reason": "quote", "reasonSubject": "at://did:plc:me/app.bsky.feed.post/1", "author": { "did": "did:plc:b" }, "record": { "text": "quote text" } },
                    { "uri": "at://did:plc:c/app.bsky.feed.repost/3", "reason": "repost", "reasonSubject": "at://did:plc:me/app.bsky.feed.post/1", "record": "non-object" }
                  ]
                }
                """)
                : new HttpResponseMessage(HttpStatusCode.InternalServerError);
        });
        using HttpClient httpClient = new(handler);
        BlueskyClient client = new(httpClient, new Uri("http://127.0.0.1:5000"), new Uri("http://127.0.0.1:5000"), allowLoopbackForTesting: true);
        BlueskySocialPlatform platform = new(client, new BlueskyPlatformOptions
        {
            ServiceUri = new Uri("http://127.0.0.1:5000"),
            AccessToken = "token",
            Did = "did:plc:me"
        });

        SocialFetchResult posts = await platform.FetchAsync(SocialPollType.Posts, cancellationToken: TestContext.Current.CancellationToken);
        _ = posts.Items.Should().ContainSingle();
        _ = posts.Items[0].Text.Should().BeNull();

        SocialFetchResult mentions = await platform.FetchAsync(SocialPollType.Mentions, cancellationToken: TestContext.Current.CancellationToken);
        _ = mentions.Items.Should().HaveCount(3);
        _ = mentions.Items[0].ItemType.Should().Be(SocialItemType.Reply);
        _ = mentions.Items[1].ItemType.Should().Be(SocialItemType.Quote);
        _ = mentions.Items[2].ItemType.Should().Be(SocialItemType.Repost);
    }

    #endregion BlueskySocialPlatform

    #region ThreadsModels

    [Theory]
    [Trait("Member", "ExpiresIn")]
    [InlineData(5184000L, 5184000)]
    [InlineData(0L, null)]
    [InlineData(-1L, null)]
    [InlineData(null, null)]
    public void ThreadsTokenResponse_ExpiresIn_HandlesAllSecondsValues(long? seconds, int? expectedSeconds)
    {
        ThreadsTokenResponse response = new() { ExpiresInSeconds = seconds };
        TimeSpan? expected = expectedSeconds.HasValue ? TimeSpan.FromSeconds(expectedSeconds.Value) : null;

        _ = response.ExpiresIn.Should().Be(expected);
    }

    [Fact]
    [Trait("Member", "ThreadsTimestampConverter")]
    public void ThreadsTimestampConverter_ReadAndWrite_HandleNullCompactOffsetAndInvalidTokens()
    {
        JsonSerializerOptions options = new();
        options.Converters.Add(new ThreadsTimestampConverter());

        _ = JsonSerializer.Deserialize<DateTimeOffset?>("null", options).Should().BeNull();
        _ = JsonSerializer.Deserialize<DateTimeOffset?>("\"   \"", options).Should().BeNull();

        DateTimeOffset? parsed = JsonSerializer.Deserialize<DateTimeOffset?>("\"2026-01-15T12:30:00+0000\"", options);
        _ = parsed.Should().Be(new DateTimeOffset(2026, 1, 15, 12, 30, 0, TimeSpan.Zero));

        Action nonString = () => _ = JsonSerializer.Deserialize<DateTimeOffset?>("12345", options);
        _ = nonString.Should().Throw<JsonException>();

        Action invalidString = () => _ = JsonSerializer.Deserialize<DateTimeOffset?>("\"not-a-timestamp\"", options);
        _ = invalidString.Should().Throw<JsonException>();

        string serializedValue = JsonSerializer.Serialize(parsed, options);
        _ = serializedValue.Should().Contain("2026-01-15T12:30:00+00:00");

        string serializedNull = JsonSerializer.Serialize<DateTimeOffset?>(null, options);
        _ = serializedNull.Should().Be("null");

        ThreadsTimestampConverter converter = new();
        Utf8JsonReader nullReader = new("null"u8);
        _ = nullReader.Read().Should().BeTrue();
        _ = converter.Read(ref nullReader, typeof(DateTimeOffset?), options).Should().BeNull();

        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer))
        {
            converter.Write(writer, null, options);
        }

        _ = Encoding.UTF8.GetString(buffer.ToArray()).Should().Be("null");
    }

    #endregion ThreadsModels

    #region ThreadsClient

    [Fact]
    [Trait("Member", "ThreadsClient")]
    public void ThreadsClient_PublicConstructorAndValidation_EnforceAbsoluteHttpsEndpoints()
    {
        using HttpClient httpClient = new();
        ThreadsClient defaultClient = new(httpClient);
        _ = defaultClient.ApiBaseUri.Should().Be(ThreadsClient.DefaultApiBaseUri);

        Action relative = () => _ = new ThreadsClient(httpClient, new Uri("/relative", UriKind.Relative), null, allowLoopbackForTesting: false);
        _ = relative.Should().Throw<ArgumentException>().WithParameterName("apiBaseUri");

        Action insecure = () => _ = new ThreadsClient(httpClient, new Uri("http://graph.threads.net/"), null, allowLoopbackForTesting: false);
        _ = insecure.Should().Throw<ArgumentException>().WithParameterName("apiBaseUri");
    }

    [Fact]
    [Trait("Member", "TruncateText")]
    public void ThreadsClient_TruncateText_HandlesEmptyZeroBudgetsAndNoEllipsisBudget()
    {
        _ = ThreadsClient.TruncateText(null).Should().BeEmpty();
        _ = ThreadsClient.TruncateText("abc", maxCharacters: 0).Should().BeEmpty();
        _ = ThreadsClient.TruncateText("abc", maxUtf8Bytes: 0).Should().BeEmpty();
        _ = ThreadsClient.TruncateText("abc", maxCharacters: 1, maxUtf8Bytes: 3).Should().Be("…");
        _ = ThreadsClient.TruncateText("abc", maxCharacters: 2, maxUtf8Bytes: 2).Should().Be("ab");
    }

    [Fact]
    [Trait("Member", "EvaluateTokenHealth")]
    public void ThreadsClient_EvaluateTokenHealth_HandlesNullExpiryAndPublicProfile()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 5, 1, 0, 0, 0, TimeSpan.Zero));
        using HttpClient httpClient = new();
        ThreadsClient client = new(httpClient, time);

        ThreadsTokenHealthSnapshot health = client.EvaluateTokenHealth(null, null, isPrivateProfile: false);
        _ = health.NeedsTokenRefresh.Should().BeFalse();
        _ = health.NeedsManualPrivateProfileReauth.Should().BeFalse();
    }

    [Fact]
    [Trait("Member", "GetUserProfileAsync")]
    public async Task ThreadsClient_GetUserProfileAsync_ParsesProfileAndRejectsNull()
    {
        int call = 0;
        using StubHttpMessageHandler handler = new(_ =>
        {
            call++;
            return call == 1
                ? JsonResponse("""{"id":"42","username":"streamer","name":"Streamer"}""")
                : JsonResponse("null");
        });
        using HttpClient httpClient = new(handler);
        ThreadsClient client = new(httpClient, new Uri("http://127.0.0.1:5000"), null, allowLoopbackForTesting: true);

        ThreadsUserProfile profile = await client.GetUserProfileAsync("token", "me", TestContext.Current.CancellationToken);
        _ = profile.Username.Should().Be("streamer");

        _ = await FluentActions.Awaiting(() => client.GetUserProfileAsync("token", "me", TestContext.Current.CancellationToken))
            .Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    [Trait("Member", "FetchMediaListAsync")]
    public async Task ThreadsClient_FetchMediaListAsync_HandlesQueryOptionsAndInvalidLimits()
    {
        using StubHttpMessageHandler handler = new(_ => JsonResponse("null"));
        using HttpClient httpClient = new(handler);
        ThreadsClient client = new(httpClient, new Uri("http://127.0.0.1:5000"), null, allowLoopbackForTesting: true);

        _ = await FluentActions.Awaiting(() => client.GetUserThreadsAsync("token", "42", limit: 0, cancellationToken: TestContext.Current.CancellationToken))
            .Should().ThrowAsync<ArgumentOutOfRangeException>().WithParameterName("limit");
        _ = await FluentActions.Awaiting(() => client.GetUserThreadsAsync("token", "42", limit: 101, cancellationToken: TestContext.Current.CancellationToken))
            .Should().ThrowAsync<ArgumentOutOfRangeException>().WithParameterName("limit");

        ThreadsMediaListResponse beforeRes = await client.GetUserThreadsAsync("token", "42", before: "b1", limit: 10, cancellationToken: TestContext.Current.CancellationToken);
        ThreadsMediaListResponse afterRes = await client.GetUserMentionsAsync("token", "42", after: "a1", limit: 5, cancellationToken: TestContext.Current.CancellationToken);
        ThreadsMediaListResponse repliesRes = await client.GetMediaRepliesAsync("token", "99", reverse: true, cancellationToken: TestContext.Current.CancellationToken);
        ThreadsMediaListResponse convRes = await client.GetMediaConversationAsync("token", "99", reverse: false, cancellationToken: TestContext.Current.CancellationToken);

        _ = beforeRes.Data.Should().BeEmpty();
        _ = afterRes.Data.Should().BeEmpty();
        _ = repliesRes.Data.Should().BeEmpty();
        _ = convRes.Data.Should().BeEmpty();
        _ = handler.Requests[0].RequestUri!.Query.Should().Contain("before=b1").And.Contain("limit=10");
        _ = handler.Requests[1].RequestUri!.Query.Should().Contain("after=a1").And.Contain("limit=5");
        _ = handler.Requests[2].RequestUri!.Query.Should().Contain("reverse=true");
        _ = handler.Requests[3].RequestUri!.Query.Should().Contain("reverse=false");
    }

    [Fact]
    [Trait("Member", "CreateContainerAsync")]
    public async Task ThreadsClient_CreateContainerAndTokenMethods_HandleOptionalFieldsAndNullResponses()
    {
        using StubHttpMessageHandler handler = new(_ => JsonResponse("null"));
        using HttpClient httpClient = new(handler);
        ThreadsClient client = new(httpClient, new Uri("http://127.0.0.1:5000"), null, allowLoopbackForTesting: true);

        _ = await FluentActions.Awaiting(() => client.ExchangeLongLivedTokenAsync("secret", "short", TestContext.Current.CancellationToken))
            .Should().ThrowAsync<InvalidOperationException>();
        _ = await FluentActions.Awaiting(() => client.RefreshLongLivedTokenAsync("long", TestContext.Current.CancellationToken))
            .Should().ThrowAsync<InvalidOperationException>();
        _ = await FluentActions.Awaiting(() => client.GetContainerStatusAsync("token", "c1", TestContext.Current.CancellationToken))
            .Should().ThrowAsync<InvalidOperationException>();
        _ = await FluentActions.Awaiting(() => client.PublishContainerAsync("token", "42", "c1", TestContext.Current.CancellationToken))
            .Should().ThrowAsync<InvalidOperationException>();
        _ = await FluentActions.Awaiting(() => client.CreateContainerAsync(
                "token",
                "42",
                new ThreadsCreateContainerRequest
                {
                    MediaType = " ",
                    VideoUrl = new Uri("https://cdn.example/video.mp4"),
                    AltText = "Clip description",
                    ReplyToId = "parent-1"
                },
                TestContext.Current.CancellationToken))
            .Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    [Trait("Member", "PublishTextOrMediaAsync")]
    public async Task PublishTextOrMediaAsync_HandlesMissingContainerIdErrorExpiredDelayAndTimeout()
    {
        int scenario = 0;
        int statusCalls = 0;
        using StubHttpMessageHandler handler = new(request =>
        {
            if (request.Method == HttpMethod.Post)
            {
                return scenario == 0
                    ? JsonResponse("""{"id":""}""")
                    : JsonResponse("""{"id":"container-1"}""");
            }

            statusCalls++;
            return scenario switch
            {
                1 => JsonResponse("""{"id":"container-1","status":"ERROR","error_message":"bad media"}"""),
                2 => JsonResponse("""{"id":"container-1","status":"EXPIRED"}"""),
                _ => JsonResponse("""{"id":"container-1","status":"IN_PROGRESS"}""")
            };
        });
        using HttpClient httpClient = new(handler);
        ThreadsClient client = new(httpClient, new Uri("http://127.0.0.1:5000"), null, allowLoopbackForTesting: true);

        _ = await FluentActions.Awaiting(() => client.PublishTextOrMediaAsync("token", "42", new ThreadsCreateContainerRequest { Text = "hi" }, cancellationToken: TestContext.Current.CancellationToken))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*container identifier*");

        scenario = 1;
        _ = await FluentActions.Awaiting(() => client.PublishTextOrMediaAsync("token", "42", new ThreadsCreateContainerRequest { MediaType = "IMAGE", ImageUrl = new Uri("https://cdn.example/a.png") }, cancellationToken: TestContext.Current.CancellationToken))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*bad media*");

        scenario = 2;
        _ = await FluentActions.Awaiting(() => client.PublishTextOrMediaAsync("token", "42", new ThreadsCreateContainerRequest { MediaType = "VIDEO", VideoUrl = new Uri("https://cdn.example/a.mp4") }, cancellationToken: TestContext.Current.CancellationToken))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*no error details*");

        scenario = 3;
        statusCalls = 0;
        _ = await FluentActions.Awaiting(() => client.PublishTextOrMediaAsync(
                "token",
                "42",
                new ThreadsCreateContainerRequest { MediaType = "IMAGE", ImageUrl = new Uri("https://cdn.example/a.png") },
                maxStatusPolls: 2,
                pollDelay: TimeSpan.FromMilliseconds(1),
                cancellationToken: TestContext.Current.CancellationToken))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*did not reach FINISHED*");
        _ = statusCalls.Should().Be(2);
    }

    #endregion ThreadsClient

    #region ThreadsSocialPlatform

    [Fact]
    [Trait("Member", "ProfileUrl")]
    public void ThreadsSocialPlatform_ProfileUrlQuotaAndImpressions_WorkAsExpected()
    {
        using HttpClient httpClient = new();
        ThreadsClient client = new(httpClient, new Uri("http://127.0.0.1:5000"), null, allowLoopbackForTesting: true);

        ThreadsSocialPlatform configured = new(client, new ThreadsPlatformOptions
        {
            AccessToken = "token",
            UserId = "42",
            Username = "@streamer",
            UserImpressions = 20
        });
        _ = configured.ProfileUrl.Should().Be(new Uri("https://www.threads.net/@streamer"));
        _ = configured.GetQuotaSnapshot().UserImpressions.Should().Be(20);

        ThreadsSocialPlatform blank = new(client, new ThreadsPlatformOptions());
        _ = blank.ProfileUrl.Should().BeNull();
    }

    [Fact]
    [Trait("Member", "FetchAsync")]
    public async Task ThreadsSocialPlatform_FetchAsync_HandlesUnconfiguredUnsupportedAndHttpErrors()
    {
        using StubHttpMessageHandler handler = new(_ => new HttpResponseMessage(HttpStatusCode.BadGateway));
        using HttpClient httpClient = new(handler);
        ThreadsClient client = new(httpClient, new Uri("http://127.0.0.1:5000"), null, allowLoopbackForTesting: true);

        ThreadsSocialPlatform unconfigured = new(client, new ThreadsPlatformOptions());
        _ = (await unconfigured.FetchAsync(SocialPollType.Posts, cancellationToken: TestContext.Current.CancellationToken)).Succeeded.Should().BeFalse();

        ThreadsSocialPlatform configured = new(client, new ThreadsPlatformOptions
        {
            AccessToken = "token",
            UserId = "42"
        });
        SocialFetchResult unsupported = await configured.FetchAsync((SocialPollType)999, cancellationToken: TestContext.Current.CancellationToken);
        _ = unsupported.Succeeded.Should().BeFalse();

        SocialFetchResult failed = await configured.FetchAsync(SocialPollType.Posts, cancellationToken: TestContext.Current.CancellationToken);
        _ = failed.Succeeded.Should().BeFalse();
        _ = failed.ErrorMessage.Should().Contain("BadGateway");
    }

    [Fact]
    [Trait("Member", "CreatePostAsync")]
    public async Task ThreadsSocialPlatform_CreatePostAsync_HandlesValidationHttpAndInvalidOperationErrors()
    {
        int mode = 0;
        using StubHttpMessageHandler handler = new(_ => mode switch
        {
            0 => new HttpResponseMessage(HttpStatusCode.InternalServerError),
            _ => JsonResponse("""{"id":""}""")
        });
        using HttpClient httpClient = new(handler);
        ThreadsClient client = new(httpClient, new Uri("http://127.0.0.1:5000"), null, allowLoopbackForTesting: true);

        ThreadsSocialPlatform unconfigured = new(client, new ThreadsPlatformOptions());
        _ = (await unconfigured.CreatePostAsync("hi", cancellationToken: TestContext.Current.CancellationToken)).Succeeded.Should().BeFalse();

        ThreadsSocialPlatform configured = new(client, new ThreadsPlatformOptions
        {
            AccessToken = "token",
            UserId = "42"
        });
        _ = (await configured.CreatePostAsync("   ", cancellationToken: TestContext.Current.CancellationToken)).Succeeded.Should().BeFalse();

        SocialPostResult httpError = await configured.CreatePostAsync("hi", cancellationToken: TestContext.Current.CancellationToken);
        _ = httpError.Succeeded.Should().BeFalse();
        _ = httpError.ErrorMessage.Should().Contain("InternalServerError");

        mode = 1;
        SocialPostResult invalidOp = await configured.CreatePostAsync("hi", cancellationToken: TestContext.Current.CancellationToken);
        _ = invalidOp.Succeeded.Should().BeFalse();
        _ = invalidOp.ErrorMessage.Should().Contain("container identifier");
    }

    [Fact]
    [Trait("Member", "ResolveAccountIdAsync")]
    public async Task ThreadsSocialPlatform_ResolveAccountIdAsync_MatchesConfiguredUsernameCaseInsensitively()
    {
        using HttpClient httpClient = new();
        ThreadsClient client = new(httpClient, new Uri("http://127.0.0.1:5000"), null, allowLoopbackForTesting: true);

        ThreadsSocialPlatform unconfigured = new(client, new ThreadsPlatformOptions());
        _ = (await unconfigured.ResolveAccountIdAsync("streamer", TestContext.Current.CancellationToken)).Should().BeNull();

        ThreadsSocialPlatform configured = new(client, new ThreadsPlatformOptions
        {
            AccessToken = "token",
            UserId = "42",
            Username = "@Streamer"
        });
        _ = (await configured.ResolveAccountIdAsync(" ", TestContext.Current.CancellationToken)).Should().BeNull();
        _ = (await configured.ResolveAccountIdAsync("@streamer", TestContext.Current.CancellationToken)).Should().Be("42");
        _ = (await configured.ResolveAccountIdAsync("other", TestContext.Current.CancellationToken)).Should().BeNull();
    }

    #endregion ThreadsSocialPlatform

    #region MastodonClient

    [Fact]
    [Trait("Member", "ValidateInstanceUri")]
    public void MastodonClient_PublicConstructorAndValidation_CoverRelativeAndPrivateIps()
    {
        using HttpClient httpClient = new();
        MastodonClient publicClient = new(httpClient, new Uri("https://mastodon.example"));
        _ = publicClient.InstanceUri.Should().Be(new Uri("https://mastodon.example/"));

        Action relative = () => _ = MastodonClient.ValidateInstanceUri(new Uri("/relative", UriKind.Relative));
        _ = relative.Should().Throw<ArgumentException>().WithParameterName("instanceUri");

        Action mappedLoopback = () => _ = MastodonClient.ValidateInstanceUri(new Uri("https://[::ffff:127.0.0.1]/"));
        _ = mappedLoopback.Should().Throw<ArgumentException>();

        Action privateV4 = () => _ = MastodonClient.ValidateInstanceUri(new Uri("https://10.0.0.5/"));
        _ = privateV4.Should().Throw<ArgumentException>();

        Action linkLocalV6 = () => _ = MastodonClient.ValidateInstanceUri(new Uri("https://[fe80::1]/"));
        _ = linkLocalV6.Should().Throw<ArgumentException>();

        Action uniqueLocalV6 = () => _ = MastodonClient.ValidateInstanceUri(new Uri("https://[fc00::1]/"));
        _ = uniqueLocalV6.Should().Throw<ArgumentException>();

        Uri validPublicV6 = MastodonClient.ValidateInstanceUri(new Uri("https://[2001:4860:4860::8888]/"));
        _ = validPublicV6.Host.Should().Contain("2001:4860");
    }

    [Fact]
    [Trait("Member", "TruncateStatusText")]
    public void MastodonClient_TruncateAndStripHtml_HandleBlankAndEdgeLengths()
    {
        _ = MastodonClient.TruncateStatusText(null).Should().BeEmpty();
        _ = MastodonClient.TruncateStatusText("abc", maxCharacters: 0).Should().BeEmpty();
        _ = MastodonClient.TruncateStatusText("abc", maxCharacters: 1).Should().Be("a");
        _ = MastodonClient.StripHtml("   ").Should().BeEmpty();
    }

    [Fact]
    [Trait("Member", "MastodonClient")]
    public async Task MastodonClient_Endpoints_HandleValidationOptionalQueryAndNullResponses()
    {
        using StubHttpMessageHandler handler = new(_ =>
        {
            HttpResponseMessage response = JsonResponse("null");
            response.Headers.Add(MastodonClient.RateLimitLimitHeader, "not-an-int");
            response.Headers.Add(MastodonClient.RateLimitResetHeader, "not-a-date");
            return response;
        });
        using HttpClient httpClient = new(handler);
        MastodonClient client = new(httpClient, new Uri("http://127.0.0.1:5000"), allowLoopbackForTesting: true);

        _ = await FluentActions.Awaiting(() => client.UploadMediaAsync("token", [], "a.png", "image/png", cancellationToken: TestContext.Current.CancellationToken))
            .Should().ThrowAsync<ArgumentException>().WithParameterName("content");
        _ = await FluentActions.Awaiting(() => client.CreateStatusAsync("token", new MastodonCreateStatusRequest { Status = " " }, cancellationToken: TestContext.Current.CancellationToken))
            .Should().ThrowAsync<ArgumentException>().WithParameterName("statusRequest");
        _ = await FluentActions.Awaiting(() => client.GetNotificationsAsync("token", limit: 0, cancellationToken: TestContext.Current.CancellationToken))
            .Should().ThrowAsync<ArgumentOutOfRangeException>().WithParameterName("limit");
        _ = await FluentActions.Awaiting(() => client.GetStatusRebloggedByAsync("token", "1", limit: 81, cancellationToken: TestContext.Current.CancellationToken))
            .Should().ThrowAsync<ArgumentOutOfRangeException>().WithParameterName("limit");

        MastodonApiResponse<IReadOnlyList<MastodonStatus>> statuses = await client.GetAccountStatusesAsync("token", "1", sinceId: "99", cancellationToken: TestContext.Current.CancellationToken);
        MastodonApiResponse<IReadOnlyList<MastodonNotification>> notifications = await client.GetNotificationsAsync("token", ["mention", " "], minId: "1", sinceId: "2", cancellationToken: TestContext.Current.CancellationToken);
        MastodonApiResponse<IReadOnlyList<MastodonAccount>> rebloggers = await client.GetStatusRebloggedByAsync("token", "1", limit: 10, cancellationToken: TestContext.Current.CancellationToken);

        _ = statuses.Data.Should().BeEmpty();
        _ = notifications.Data.Should().BeEmpty();
        _ = rebloggers.Data.Should().BeEmpty();
        _ = client.LastRateLimit!.Limit.Should().BeNull();
        _ = client.LastRateLimit.ResetAtUtc.Should().BeNull();
    }

    #endregion MastodonClient

    #region MastodonSocialPlatform

    [Fact]
    [Trait("Member", "ProfileUrl")]
    public void MastodonSocialPlatform_AccountNameAndProfileUrl_HandleBlankLocalAndRemoteHandles()
    {
        using HttpClient httpClient = new();
        MastodonClient client = new(httpClient, new Uri("http://127.0.0.1:5000"), allowLoopbackForTesting: true);

        MastodonSocialPlatform blank = new(client, new MastodonPlatformOptions());
        _ = blank.AccountName.Should().BeNull();
        _ = blank.ProfileUrl.Should().BeNull();

        MastodonSocialPlatform remote = new(client, new MastodonPlatformOptions
        {
            AccountHandle = "@alice@other.example",
            MaxCharacters = 300,
            QuoteNotificationsSupported = false
        });
        _ = remote.AccountName.Should().Be("@alice@other.example");
        _ = remote.ProfileUrl.Should().Be(new Uri("http://127.0.0.1:5000/@alice"));
    }

    [Fact]
    [Trait("Member", "FetchAsync")]
    public async Task MastodonSocialPlatform_FetchAsync_HandlesUnconfiguredUnsupportedHttpErrorsAndMediaUrls()
    {
        int mode = 0;
        using StubHttpMessageHandler handler = new(_ => mode == 0
                ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                : mode == 1
                ? JsonResponse("""
                [
                  { "id": "10", "visibility": "public", "reblog": { "id": "9" }, "content": "<p>reblog</p>" },
                  {
                    "id": "11",
                    "visibility": "public",
                    "content": "<p>original</p>",
                    "media_attachments": [
                      { "id": "m1", "url": "https://cdn.example/full.png" },
                      { "id": "m2", "preview_url": "https://cdn.example/preview.png" },
                      { "id": "m3" }
                    ]
                  }
                ]
                """)
                : JsonResponse("""
            [
              {
                "id": "20",
                "type": "quote",
                "status": { "id": "21", "visibility": "public", "content": "<p>quoted</p>", "account": { "id": "99", "acct": "bob" } }
              }
            ]
            """));
        using HttpClient httpClient = new(handler);
        MastodonClient client = new(httpClient, new Uri("http://127.0.0.1:5000"), allowLoopbackForTesting: true);

        MastodonSocialPlatform unconfigured = new(client, new MastodonPlatformOptions());
        _ = (await unconfigured.FetchAsync(SocialPollType.Posts, cancellationToken: TestContext.Current.CancellationToken)).Succeeded.Should().BeFalse();

        MastodonSocialPlatform configured = new(client, new MastodonPlatformOptions
        {
            InstanceUri = new Uri("http://127.0.0.1:5000"),
            AccessToken = "token",
            AccountId = "1"
        });

        _ = (await configured.FetchAsync((SocialPollType)999, cancellationToken: TestContext.Current.CancellationToken)).Succeeded.Should().BeFalse();

        SocialFetchResult failed = await configured.FetchAsync(SocialPollType.Posts, cancellationToken: TestContext.Current.CancellationToken);
        _ = failed.Succeeded.Should().BeFalse();
        _ = failed.ErrorMessage.Should().Contain("ServiceUnavailable");

        mode = 1;
        SocialFetchResult posts = await configured.FetchAsync(SocialPollType.Posts, cancellationToken: TestContext.Current.CancellationToken);
        _ = posts.Items.Should().ContainSingle();
        _ = posts.Items[0].MediaUrls.Should().Equal(
            new Uri("https://cdn.example/full.png"),
            new Uri("https://cdn.example/preview.png"));

        mode = 2;
        SocialFetchResult quotes = await configured.FetchAsync(SocialPollType.Mentions, cancellationToken: TestContext.Current.CancellationToken);
        _ = quotes.Items.Should().ContainSingle();
        _ = quotes.Items[0].ItemType.Should().Be(SocialItemType.Quote);
    }

    [Fact]
    [Trait("Member", "CreatePostAsync")]
    public async Task MastodonSocialPlatform_CreatePostAsync_HandlesValidationLinkCompositionAndErrors()
    {
        bool fail = false;
        using StubHttpMessageHandler handler = new(request => request.RequestUri!.AbsolutePath.EndsWith("/api/v2/instance", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.InternalServerError)
                : fail
                ? new HttpResponseMessage(HttpStatusCode.InternalServerError)
                : JsonResponse("""{"id":"55","url":"https://mastodon.example/@me/55"}"""));
        using HttpClient httpClient = new(handler);
        MastodonClient client = new(httpClient, new Uri("http://127.0.0.1:5000"), allowLoopbackForTesting: true);

        MastodonSocialPlatform unconfigured = new(client, new MastodonPlatformOptions());
        _ = (await unconfigured.CreatePostAsync("hi", cancellationToken: TestContext.Current.CancellationToken)).Succeeded.Should().BeFalse();

        MastodonSocialPlatform configured = new(client, new MastodonPlatformOptions
        {
            InstanceUri = new Uri("http://127.0.0.1:5000"),
            AccessToken = "token",
            AccountId = "1"
        });

        _ = (await configured.CreatePostAsync("  ", cancellationToken: TestContext.Current.CancellationToken)).Succeeded.Should().BeFalse();

        SocialPostResult withLinkOnly = await configured.CreatePostAsync(
            string.Empty,
            new SocialLinkCard { Url = new Uri("https://example.com/watch") },
            TestContext.Current.CancellationToken);
        _ = withLinkOnly.Succeeded.Should().BeTrue();

        SocialPostResult withEmbeddedLink = await configured.CreatePostAsync(
            "Watch at https://example.com/watch",
            new SocialLinkCard { Url = new Uri("https://example.com/watch") },
            TestContext.Current.CancellationToken);
        _ = withEmbeddedLink.Succeeded.Should().BeTrue();

        fail = true;
        SocialPostResult failed = await configured.CreatePostAsync("boom", cancellationToken: TestContext.Current.CancellationToken);
        _ = failed.Succeeded.Should().BeFalse();
        _ = failed.ErrorMessage.Should().Contain("InternalServerError");

        fail = false;
        MastodonSocialPlatform cachedLimit = new(client, new MastodonPlatformOptions
        {
            InstanceUri = new Uri("http://127.0.0.1:5000"),
            AccessToken = "token",
            AccountId = "1",
            MaxCharacters = 300
        });
        _ = (await cachedLimit.CreatePostAsync("cached", cancellationToken: TestContext.Current.CancellationToken)).Succeeded.Should().BeTrue();
    }

    [Fact]
    [Trait("Member", "ResolveAccountIdAsync")]
    public async Task MastodonSocialPlatform_ResolveAccountIdAsync_HandlesUnconfiguredBlankAndErrors()
    {
        using StubHttpMessageHandler handler = new(_ => new HttpResponseMessage(HttpStatusCode.BadGateway));
        using HttpClient httpClient = new(handler);
        MastodonClient client = new(httpClient, new Uri("http://127.0.0.1:5000"), allowLoopbackForTesting: true);

        MastodonSocialPlatform unconfigured = new(client, new MastodonPlatformOptions());
        _ = (await unconfigured.ResolveAccountIdAsync("alice", TestContext.Current.CancellationToken)).Should().BeNull();

        MastodonSocialPlatform configured = new(client, new MastodonPlatformOptions
        {
            InstanceUri = new Uri("http://127.0.0.1:5000"),
            AccessToken = "token",
            AccountId = "1"
        });
        _ = (await configured.ResolveAccountIdAsync(" ", TestContext.Current.CancellationToken)).Should().BeNull();
        _ = (await configured.ResolveAccountIdAsync("alice", TestContext.Current.CancellationToken)).Should().BeNull();
    }

    #endregion MastodonSocialPlatform
}
