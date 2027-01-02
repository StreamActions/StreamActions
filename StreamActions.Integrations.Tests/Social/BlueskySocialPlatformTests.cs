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

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Common.Attributes;
using StreamActions.Integrations.Social.Bluesky;
using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace StreamActions.Integrations.Tests.Social;

public sealed class BlueskySocialPlatformTests
{
    #region DocParserAttribute

    [Fact]
    [Trait("Member", "DocParserAttribute")]
    public void BlueskyDpopProofGenerator_IsDecoratedWithExpectedDocParserAttribute()
    {
        DocParserAttribute attribute = typeof(BlueskyDpopProofGenerator)
            .GetCustomAttributes(typeof(DocParserAttribute), inherit: false)
            .Should().ContainSingle()
            .Which.Should().BeOfType<DocParserAttribute>()
            .Subject;

        _ = attribute.FriendlyName.Should().Be("ATProto OAuth Specification");
        _ = attribute.IssueId.Should().Be(298);
        _ = attribute.Uri.Should().Be("https://atproto.com/specs/oauth");
        _ = attribute.Parser.Should().Be("bluesky/BlueskyParser");
    }

    [Fact]
    [Trait("Member", "DocParserAttribute")]
    public void BlueskyClient_IsDecoratedWithExpectedDocParserAttributes()
    {
        DocParserAttribute[] attributes = [.. typeof(BlueskyClient)
            .GetCustomAttributes(typeof(DocParserAttribute), inherit: false)
            .Cast<DocParserAttribute>()];

        _ = attributes.Should().BeEquivalentTo(
        [
            new
            {
                FriendlyName = "Bluesky API Docs",
                IssueId = 298,
                Uri = "https://endpoints.bsky.app/openapi.bluesky-app.json",
                Parser = "bluesky/BlueskyParser"
            },
            new
            {
                FriendlyName = "ATProto XRPC Specification",
                IssueId = 298,
                Uri = "https://atproto.com/specs/xrpc",
                Parser = "bluesky/BlueskyParser"
            },
            new
            {
                FriendlyName = "ATProto DID Specification",
                IssueId = 298,
                Uri = "https://atproto.com/specs/did",
                Parser = "bluesky/BlueskyParser"
            }
        ]);
    }

    [Fact]
    [Trait("Member", "DocParserAttribute")]
    public void BlueskySocialPlatform_IsNotDecoratedWithDocParserAttribute() => _ = typeof(BlueskySocialPlatform)
            .GetCustomAttributes(typeof(DocParserAttribute), inherit: false)
            .Should().BeEmpty();

    #endregion DocParserAttribute

    #region DpopProofGenerator

    [Fact]
    [Trait("Member", "CreateProof")]
    public void DpopProofGenerator_ProducesVerifiableEs256JwtWithExpectedClaims()
    {
        DateTimeOffset now = new(2026, 12, 27, 21, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(now);
        using BlueskyDpopProofGenerator generator = new(timeProvider);

        string token = "atproto-dpop-access-token";
        string jwt = generator.CreateProof(
            "post",
            new Uri("https://bsky.social/xrpc/com.atproto.repo.createRecord?ignored=1#frag"),
            nonce: "server-nonce-42",
            accessToken: token,
            jti: "jti-fixed");

        string[] parts = jwt.Split('.');
        _ = parts.Should().HaveCount(3);

        using JsonDocument headerDoc = JsonDocument.Parse(Base64Url.DecodeFromChars(parts[0]));
        _ = headerDoc.RootElement.GetProperty("typ").GetString().Should().Be("dpop+jwt");
        _ = headerDoc.RootElement.GetProperty("alg").GetString().Should().Be("ES256");
        JsonElement jwk = headerDoc.RootElement.GetProperty("jwk");
        _ = jwk.GetProperty("kty").GetString().Should().Be("EC");
        _ = jwk.GetProperty("crv").GetString().Should().Be("P-256");
        _ = Base64Url.DecodeFromChars(jwk.GetProperty("x").GetString()!).Should().HaveCount(32);
        _ = Base64Url.DecodeFromChars(jwk.GetProperty("y").GetString()!).Should().HaveCount(32);

        using JsonDocument payloadDoc = JsonDocument.Parse(Base64Url.DecodeFromChars(parts[1]));
        _ = payloadDoc.RootElement.GetProperty("htm").GetString().Should().Be("POST");
        _ = payloadDoc.RootElement.GetProperty("htu").GetString().Should().Be("https://bsky.social/xrpc/com.atproto.repo.createRecord");
        _ = payloadDoc.RootElement.GetProperty("jti").GetString().Should().Be("jti-fixed");
        _ = payloadDoc.RootElement.GetProperty("iat").GetInt64().Should().Be(now.ToUnixTimeSeconds());
        _ = payloadDoc.RootElement.GetProperty("nonce").GetString().Should().Be("server-nonce-42");
        _ = payloadDoc.RootElement.GetProperty("ath").GetString().Should().Be(BlueskyDpopProofGenerator.ComputeAccessTokenHash(token));

        byte[] signature = Base64Url.DecodeFromChars(parts[2]);
        _ = signature.Should().HaveCount(64);

        using ECDsa verifier = ECDsa.Create(generator.ExportPublicParameters());
        bool isValid = verifier.VerifyData(
            Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"),
            signature,
            HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        _ = isValid.Should().BeTrue();
    }

    #endregion DpopProofGenerator

    #region RichTextAndHelpers

    [Fact]
    [Trait("Member", "Truncate")]
    public void Truncate_EnforcesBoth300GraphemesAnd3000Utf8Bytes()
    {
        string manyAscii = new('a', 320);
        string truncatedAscii = BlueskyRichTextHelper.Truncate(manyAscii);
        _ = BlueskyRichTextHelper.CountGraphemes(truncatedAscii).Should().Be(300);
        _ = BlueskyRichTextHelper.CountUtf8Bytes(truncatedAscii).Should().BeLessThanOrEqualTo(3_000);

        // 200 family ZWJ emoji = 200 graphemes (< 300), but 5,000 UTF-8 bytes (> 3,000).
        string manyEmoji = string.Concat(Enumerable.Repeat("👨‍👩‍👧‍👦", 200));
        _ = BlueskyRichTextHelper.CountGraphemes(manyEmoji).Should().Be(200);
        _ = BlueskyRichTextHelper.CountUtf8Bytes(manyEmoji).Should().BeGreaterThan(3_000);

        string truncatedEmoji = BlueskyRichTextHelper.Truncate(manyEmoji);
        _ = BlueskyRichTextHelper.CountGraphemes(truncatedEmoji).Should().BeLessThanOrEqualTo(300);
        _ = BlueskyRichTextHelper.CountUtf8Bytes(truncatedEmoji).Should().BeLessThanOrEqualTo(3_000);
        _ = truncatedEmoji.Should().EndWith("…");
    }

    [Fact]
    [Trait("Member", "BuildFacetsAsync")]
    public async Task BuildFacetsAsync_ComputesExactUtf8ByteOffsetsWithEmojiAndCjkAndCapsMentionLookups()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        const string text = "🚀 日本語 @alice.bsky.social check https://example.com/path#frag @bob.bsky.social #LiveStream!";
        byte[] utf8 = Encoding.UTF8.GetBytes(text);
        int lookupCount = 0;

        IReadOnlyList<BlueskyRichTextFacet> facets = await BlueskyRichTextHelper.BuildFacetsAsync(
            text,
            (handle, _) =>
            {
                lookupCount++;
                return Task.FromResult<string?>(handle switch
                {
                    "alice.bsky.social" => "did:plc:alice",
                    "bob.bsky.social" => "did:plc:bob",
                    _ => null
                });
            },
            maxMentionLookups: 1,
            cancellationToken: ct);

        _ = lookupCount.Should().Be(1);
        _ = facets.Should().HaveCount(3);

        string Slice(BlueskyRichTextFacet facet) =>
            Encoding.UTF8.GetString(utf8, facet.Index!.ByteStart!.Value, facet.Index.ByteEnd!.Value - facet.Index.ByteStart.Value);

        _ = Slice(facets[0]).Should().Be("@alice.bsky.social");
        _ = facets[0].Features![0].Type.Should().Be(BlueskyRichTextHelper.MentionFacetType);
        _ = facets[0].Features![0].Did.Should().Be("did:plc:alice");

        _ = Slice(facets[1]).Should().Be("https://example.com/path#frag");
        _ = facets[1].Features![0].Type.Should().Be(BlueskyRichTextHelper.LinkFacetType);
        _ = facets[1].Features![0].Uri.Should().Be(new Uri("https://example.com/path#frag"));

        _ = Slice(facets[2]).Should().Be("#LiveStream");
        _ = facets[2].Features![0].Type.Should().Be(BlueskyRichTextHelper.TagFacetType);
        _ = facets[2].Features![0].Tag.Should().Be("LiveStream");
    }

    [Fact]
    [Trait("Member", "BuildClientMetadata")]
    public void BuildClientMetadata_AndConvertAtUriToWebUrl_ReturnExpectedDescriptors()
    {
        BlueskyOAuthClientMetadata metadata = BlueskyClient.BuildClientMetadata(
            new Uri("https://app.example/client-metadata.json"),
            "StreamActions",
            new Uri("https://app.example"),
            [new Uri("https://app.example/oauth/bluesky")]);

        _ = metadata.DpopBoundAccessTokens.Should().BeTrue();
        _ = metadata.TokenEndpointAuthMethod.Should().Be("none");
        _ = metadata.GrantTypes.Should().BeEquivalentTo("authorization_code", "refresh_token");

        Uri? webUrl = BlueskyClient.ConvertAtUriToWebUrl("at://did:plc:abc123/app.bsky.feed.post/3kxyz", "streamer.bsky.social");
        _ = webUrl.Should().Be(new Uri("https://bsky.app/profile/streamer.bsky.social/post/3kxyz"));
        _ = BlueskyClient.ConvertAtUriToWebUrl("https://not-at-uri.example").Should().BeNull();
    }

    #endregion RichTextAndHelpers

    #region OAuthDpopRetryAndAppPassword

    [Fact]
    [Trait("Member", "PushAuthorizationRequestAsync")]
    public async Task Client_DiscoversOAuthRetriesUseDpopNonceAndSupportsAppPasswordFallback()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        int parCalls = 0;
        int tokenCalls = 0;
        string? secondParProof = null;
        string? secondTokenProof = null;

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using WebApplication app = builder.Build();
        string baseUrl = string.Empty;

        _ = app.MapGet("/{did}", (string did) =>
        {
            _ = did;
            return Results.Content($$"""{"id":"did:plc:streamer","service":[{"id":"#atproto_pds","type":"AtprotoPersonalDataServer","serviceEndpoint":"{{baseUrl}}"}]}""", "application/json");
        });

        _ = app.MapGet("/.well-known/oauth-protected-resource", () =>
            Results.Content($$"""{"resource":"{{baseUrl}}","authorization_servers":["{{baseUrl}}"]}""", "application/json"));

        _ = app.MapGet("/.well-known/oauth-authorization-server", () =>
            Results.Content($$"""{"issuer":"{{baseUrl}}","authorization_endpoint":"{{baseUrl}}/oauth/authorize","token_endpoint":"{{baseUrl}}/oauth/token","pushed_authorization_request_endpoint":"{{baseUrl}}/oauth/par","require_pushed_authorization_requests":true}""", "application/json"));

        _ = app.MapPost("/oauth/par", (HttpRequest request, HttpResponse response) =>
        {
            parCalls++;
            if (parCalls == 1)
            {
                response.Headers[BlueskyClient.DpopNonceHeader] = "nonce-par-1";
                return Results.Content("""{"error":"use_dpop_nonce"}""", "application/json", statusCode: StatusCodes.Status400BadRequest);
            }

            secondParProof = request.Headers[BlueskyClient.DpopHeader].FirstOrDefault();
            return Results.Content("""{"request_uri":"urn:ietf:params:oauth:request_uri:abc","expires_in":90}""", "application/json", statusCode: StatusCodes.Status201Created);
        });

        _ = app.MapPost("/oauth/token", (HttpRequest request, HttpResponse response) =>
        {
            tokenCalls++;
            if (tokenCalls == 1)
            {
                response.Headers[BlueskyClient.DpopNonceHeader] = "nonce-tok-1";
                return Results.Content("""{"error":"use_dpop_nonce"}""", "application/json", statusCode: StatusCodes.Status401Unauthorized);
            }

            secondTokenProof = request.Headers[BlueskyClient.DpopHeader].FirstOrDefault();
            return Results.Content("""{"access_token":"oauth-at","refresh_token":"oauth-rt","token_type":"DPoP","expires_in":3600,"sub":"did:plc:streamer"}""", "application/json");
        });

        _ = app.MapPost("/xrpc/com.atproto.server.createSession", () =>
            Results.Content("""{"accessJwt":"app-at","refreshJwt":"app-rt","did":"did:plc:streamer","handle":"streamer.bsky.social"}""", "application/json"));

        _ = app.MapPost("/xrpc/com.atproto.server.refreshSession", () =>
            Results.Content("""{"accessJwt":"app-at-2","refreshJwt":"app-rt-2","did":"did:plc:streamer","handle":"streamer.bsky.social"}""", "application/json"));

        await app.StartAsync(ct);
        try
        {
            baseUrl = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            Uri baseUri = new(baseUrl);
            using HttpClient httpClient = new();
            using BlueskyDpopProofGenerator dpop = new();
            BlueskyClient client = new(httpClient, baseUri, baseUri, dpop, allowLoopbackForTesting: true);

            Uri pdsUri = await client.ResolvePdsEndpointAsync("did:plc:streamer", ct);
            BlueskyProtectedResourceMetadata resource = await client.DiscoverProtectedResourceAsync(pdsUri, ct);
            BlueskyAuthorizationServerMetadata authServer = await client.DiscoverAuthorizationServerAsync(resource.AuthorizationServers![0], ct);

            BlueskyPkceChallenge pkce = BlueskyClient.CreatePkceChallenge("deterministic-verifier-123");
            BlueskyParResponse par = await client.PushAuthorizationRequestAsync(
                authServer.PushedAuthorizationRequestEndpoint!,
                new Uri("https://app.example/client-metadata.json"),
                new Uri("https://app.example/callback"),
                "state-1",
                pkce,
                cancellationToken: ct);

            _ = par.RequestUri.Should().Be("urn:ietf:params:oauth:request_uri:abc");
            _ = parCalls.Should().Be(2);
            _ = ReadJwtClaim(secondParProof!, "nonce").Should().Be("nonce-par-1");

            BlueskyOAuthTokenResponse tokens = await client.ExchangeAuthorizationCodeAsync(
                authServer.TokenEndpoint!,
                new Uri("https://app.example/client-metadata.json"),
                new Uri("https://app.example/callback"),
                "code-1",
                pkce.CodeVerifier,
                ct);

            _ = tokens.AccessToken.Should().Be("oauth-at");
            _ = tokenCalls.Should().Be(2);
            _ = ReadJwtClaim(secondTokenProof!, "nonce").Should().Be("nonce-tok-1");

            BlueskySessionResponse session = await client.CreateSessionAsync("streamer.bsky.social", "xxxx-xxxx-xxxx-xxxx", ct);
            _ = session.AccessJwt.Should().Be("app-at");

            BlueskySessionResponse refreshed = await client.RefreshSessionAsync(session.RefreshJwt!, ct);
            _ = refreshed.AccessJwt.Should().Be("app-at-2");
        }
        finally
        {
            await app.StopAsync(ct);
        }
    }

    #endregion OAuthDpopRetryAndAppPassword

    #region PublishingAndPolling

    [Fact]
    [Trait("Member", "FetchAsync")]
    public async Task Platform_EnforcesBlobCapPublishesFacetsSkipsTombstonesAndBatchesGetPostsAt25()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        bool updateSeenCalled = false;
        List<int> getPostsBatchSizes = [];
        string? observedFilter = null;
        string? observedLimit = null;
        JsonElement? observedCreateRecordBody = null;

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using WebApplication app = builder.Build();

        _ = app.MapPost("/xrpc/com.atproto.notification.updateSeen", () =>
        {
            updateSeenCalled = true;
            return Results.Ok();
        });

        _ = app.MapGet("/xrpc/com.atproto.identity.resolveHandle", (HttpRequest request) =>
        {
            string? handle = request.Query["handle"].FirstOrDefault();
            return string.Equals(handle, "alice.bsky.social", StringComparison.OrdinalIgnoreCase)
                ? Results.Content("""{"did":"did:plc:alice"}""", "application/json")
                : Results.NotFound();
        });

        _ = app.MapPost("/xrpc/com.atproto.repo.uploadBlob", () =>
            Results.Content("""{"blob":{"$type":"blob","ref":{"$link":"bafkreiabc"},"mimeType":"image/png","size":4}}""", "application/json"));

        _ = app.MapPost("/xrpc/com.atproto.repo.createRecord", async (HttpRequest request) =>
        {
            using JsonDocument doc = await JsonDocument.ParseAsync(request.Body, cancellationToken: ct);
            observedCreateRecordBody = doc.RootElement.Clone();
            return Results.Content("""{"uri":"at://did:plc:me/app.bsky.feed.post/3knew","cid":"bafynew"}""", "application/json");
        });

        _ = app.MapGet("/xrpc/app.bsky.feed.getAuthorFeed", (HttpRequest request) =>
        {
            observedFilter = request.Query["filter"].FirstOrDefault();
            observedLimit = request.Query["limit"].FirstOrDefault();
            return Results.Content(
                """
                {
                  "cursor":"feed-c1",
                  "feed":[
                    {"post":{"uri":"at://did:plc:me/app.bsky.feed.post/3k1","cid":"c1","author":{"did":"did:plc:me","handle":"me.bsky.social"},"record":{"text":"Original post","createdAt":"2026-12-27T10:00:00Z"}}},
                    {"post":{"uri":"at://did:plc:me/app.bsky.feed.post/3k1","cid":"c1","author":{"did":"did:plc:me","handle":"me.bsky.social"},"record":{"text":"Duplicate post","createdAt":"2026-12-27T10:00:00Z"}}},
                    {"post":{"uri":"at://did:plc:other/app.bsky.feed.post/3k2","cid":"c2"},"reason":{"$type":"app.bsky.feed.defs#reasonRepost"}},
                    {"post":{"uri":"at://did:plc:me/app.bsky.feed.post/3k3","cid":"c3"},"reason":{"$type":"app.bsky.feed.defs#reasonPin"}},
                    {"post":{"$type":"app.bsky.feed.defs#notFoundPost","uri":"at://did:plc:gone/app.bsky.feed.post/3k4"}},
                    {"post":{"$type":"app.bsky.feed.defs#blockedPost","uri":"at://did:plc:blk/app.bsky.feed.post/3k5"}}
                  ]
                }
                """,
                "application/json");
        });

        _ = app.MapGet("/xrpc/app.bsky.notification.listNotifications", (HttpRequest request) =>
        {
            string[] reasons = [.. request.Query["reasons"].OfType<string>()];
            if (reasons.Contains("repost", StringComparer.Ordinal))
            {
                List<object> repostItems = [];
                for (int i = 0; i < 30; i++)
                {
                    repostItems.Add(new
                    {
                        uri = $"at://did:plc:user{i}/app.bsky.feed.repost/r{i}",
                        cid = $"rc{i}",
                        author = new { did = $"did:plc:user{i}", handle = $"user{i}.bsky.social" },
                        reason = "repost",
                        reasonSubject = $"at://did:plc:me/app.bsky.feed.post/p{i}",
                        indexedAt = "2026-12-27T12:00:00Z"
                    });
                }

                return Results.Json(new { cursor = "rep-c1", notifications = repostItems });
            }

            return Results.Content(
                """
                {
                  "cursor":"not-c1",
                  "notifications":[
                    {"uri":"at://did:plc:me/app.bsky.feed.post/self","cid":"cs","author":{"did":"did:plc:me","handle":"me.bsky.social"},"reason":"mention","record":{"text":"self"}},
                    {"uri":"at://did:plc:viewer/app.bsky.feed.post/m1","cid":"cm1","author":{"did":"did:plc:viewer","handle":"viewer.bsky.social"},"reason":"mention","record":{"text":"Hey @me!"}},
                    {"uri":"at://did:plc:viewer/app.bsky.feed.post/m1","cid":"cm1","author":{"did":"did:plc:viewer","handle":"viewer.bsky.social"},"reason":"mention","record":{"text":"Duplicate"}}
                  ]
                }
                """,
                "application/json");
        });

        _ = app.MapGet("/xrpc/app.bsky.feed.getPosts", (HttpRequest request) =>
        {
            string[] uris = [.. request.Query["uris"].OfType<string>()];
            getPostsBatchSizes.Add(uris.Length);
            List<object> posts = [.. uris.Select(u => (object)new
            {
                uri = u,
                cid = "pc",
                author = new { did = "did:plc:me", handle = "me.bsky.social" },
                record = new { text = $"Subject {u}" }
            })];
            return Results.Json(new { posts });
        });

        _ = app.MapGet("/xrpc/app.bsky.feed.getRepostedBy", () =>
            Results.Content("""{"uri":"at://did:plc:me/app.bsky.feed.post/3k1","repostedBy":[{"did":"did:plc:fan","handle":"fan.bsky.social"}]}""", "application/json"));

        await app.StartAsync(ct);
        try
        {
            Uri baseUri = new(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single());
            using HttpClient httpClient = new();
            BlueskyClient client = new(httpClient, baseUri, baseUri, allowLoopbackForTesting: true);
            BlueskySocialPlatform platform = new(client, new BlueskyPlatformOptions
            {
                ServiceUri = baseUri,
                Did = "did:plc:me",
                Handle = "me.bsky.social",
                AccessToken = "app-at",
                Langs = ["en"]
            });

            Func<Task> oversizedBlob = () => client.UploadBlobAsync("app-at", new byte[BlueskyClient.MaxThumbnailBytes + 1], "image/png", cancellationToken: ct);
            _ = await oversizedBlob.Should().ThrowAsync<ArgumentOutOfRangeException>();

            BlueskyBlobRef blob = await client.UploadBlobAsync("app-at", [1, 2, 3, 4], "image/png", cancellationToken: ct);
            _ = blob.Ref!.Link.Should().Be("bafkreiabc");

            SocialPostResult posted = await platform.CreatePostAsync(
                "Hello @alice.bsky.social #Live!",
                new SocialLinkCard { Url = new Uri("https://stream.example"), Title = "Live", Description = "Desc" },
                ct);
            _ = posted.Succeeded.Should().BeTrue();
            _ = posted.PostUrl.Should().Be(new Uri("https://bsky.app/profile/me.bsky.social/post/3knew"));
            _ = observedCreateRecordBody.Should().NotBeNull();
            JsonElement record = observedCreateRecordBody!.Value.GetProperty("record");
            _ = record.GetProperty("embed").GetProperty("$type").GetString().Should().Be("app.bsky.embed.external");
            _ = record.GetProperty("facets").GetArrayLength().Should().Be(2);
            _ = record.GetProperty("langs")[0].GetString().Should().Be("en");

            SocialFetchResult posts = await platform.FetchAsync(SocialPollType.Posts, cancellationToken: ct);
            _ = posts.Succeeded.Should().BeTrue();
            _ = observedFilter.Should().Be("posts_no_replies");
            _ = observedLimit.Should().Be("20");
            _ = posts.Items.Should().ContainSingle().Which.Url.Should().Be(new Uri("https://bsky.app/profile/me.bsky.social/post/3k1"));

            SocialFetchResult mentions = await platform.FetchAsync(SocialPollType.Mentions, cancellationToken: ct);
            _ = mentions.Succeeded.Should().BeTrue();
            _ = mentions.Items.Should().ContainSingle().Which.AuthorId.Should().Be("did:plc:viewer");

            SocialFetchResult reposts = await platform.FetchAsync(SocialPollType.Reposts, cancellationToken: ct);
            _ = reposts.Succeeded.Should().BeTrue();
            _ = reposts.Items.Should().HaveCount(30);
            _ = getPostsBatchSizes.Should().Equal(25, 5);
            _ = updateSeenCalled.Should().BeFalse();

            BlueskyGetRepostedByResponse repostedBy = await client.GetRepostedByAsync("app-at", "at://did:plc:me/app.bsky.feed.post/3k1", cancellationToken: ct);
            _ = repostedBy.RepostedBy.Should().ContainSingle().Which.Handle.Should().Be("fan.bsky.social");

            _ = (await platform.ResolveAccountIdAsync("@alice.bsky.social", ct)).Should().Be("did:plc:alice");
        }
        finally
        {
            await app.StopAsync(ct);
        }
    }

    #endregion PublishingAndPolling

    private static string? ReadJwtClaim(string jwt, string claimName)
    {
        string[] parts = jwt.Split('.');
        using JsonDocument payload = JsonDocument.Parse(Base64Url.DecodeFromChars(parts[1]));
        return payload.RootElement.TryGetProperty(claimName, out JsonElement value)
            ? value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetInt64().ToString(CultureInfo.InvariantCulture)
            : null;
    }
}
