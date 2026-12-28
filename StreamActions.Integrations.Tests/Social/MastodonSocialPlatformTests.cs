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

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using StreamActions.Common.Attributes;
using StreamActions.Integrations.Social.Mastodon;
using System.Globalization;
using System.Text.Json;

namespace StreamActions.Integrations.Tests.Social;

public sealed class MastodonSocialPlatformTests
{
    #region DocParserAttribute

    [Fact]
    [Trait("Member", "DocParserAttribute")]
    public void MastodonClient_IsDecoratedWithExpectedDocParserAttributes()
    {
        DocParserAttribute[] attributes = [.. typeof(MastodonClient)
            .GetCustomAttributes(typeof(DocParserAttribute), inherit: false)
            .Cast<DocParserAttribute>()];

        _ = attributes.Should().BeEquivalentTo(
        [
            new
            {
                FriendlyName = "Mastodon Client API Intro",
                IssueId = 297,
                Uri = "https://docs.joinmastodon.org/client/intro/",
                Parser = "mastodon/MastodonParser"
            },
            new
            {
                FriendlyName = "Mastodon OAuth Scopes",
                IssueId = 297,
                Uri = "https://docs.joinmastodon.org/api/oauth-scopes/",
                Parser = "mastodon/MastodonParser"
            },
            new
            {
                FriendlyName = "Mastodon OAuth Spec",
                IssueId = 297,
                Uri = "https://docs.joinmastodon.org/spec/oauth/",
                Parser = "mastodon/MastodonParser"
            },
            new
            {
                FriendlyName = "Mastodon API Methods",
                IssueId = 297,
                Uri = "https://docs.joinmastodon.org/methods/statuses/",
                Parser = "mastodon/MastodonParser"
            },
            new
            {
                FriendlyName = "Mastodon Apps API",
                IssueId = 297,
                Uri = "https://docs.joinmastodon.org/methods/apps/",
                Parser = "mastodon/MastodonParser"
            },
            new
            {
                FriendlyName = "Mastodon Instance API",
                IssueId = 297,
                Uri = "https://docs.joinmastodon.org/methods/instance/",
                Parser = "mastodon/MastodonParser"
            },
            new
            {
                FriendlyName = "Mastodon Media API",
                IssueId = 297,
                Uri = "https://docs.joinmastodon.org/methods/media/",
                Parser = "mastodon/MastodonParser"
            },
            new
            {
                FriendlyName = "Mastodon Accounts API",
                IssueId = 297,
                Uri = "https://docs.joinmastodon.org/methods/accounts/",
                Parser = "mastodon/MastodonParser"
            },
            new
            {
                FriendlyName = "Mastodon Notifications API",
                IssueId = 297,
                Uri = "https://docs.joinmastodon.org/methods/notifications/",
                Parser = "mastodon/MastodonParser"
            }
        ]);
    }

    [Fact]
    [Trait("Member", "DocParserAttribute")]
    public void MastodonSocialPlatform_IsNotDecoratedWithDocParserAttribute() => _ = typeof(MastodonSocialPlatform)
            .GetCustomAttributes(typeof(DocParserAttribute), inherit: false)
            .Should().BeEmpty();

    #endregion DocParserAttribute

    #region ValidateInstanceUri

    [Theory]
    [InlineData("http://mastodon.social")]
    [InlineData("https://localhost")]
    [InlineData("https://sub.localhost")]
    [InlineData("https://mybox.local")]
    [InlineData("https://127.0.0.1")]
    [InlineData("https://10.0.0.5")]
    [InlineData("https://172.16.0.10")]
    [InlineData("https://192.168.1.25")]
    [InlineData("https://169.254.169.254")]
    [InlineData("https://[::1]")]
    [InlineData("https://[fc00::1]")]
    [InlineData("https://[fe80::1]")]
    [InlineData("https://user:pass@mastodon.social")]
    [Trait("Member", "ValidateInstanceUri")]
    public void ValidateInstanceUri_WhenSchemeOrHostIsInvalid_ThrowsArgumentException(string candidate)
    {
        Action act = () => _ = MastodonClient.ValidateInstanceUri(new Uri(candidate));
        _ = act.Should().Throw<ArgumentException>();
    }

    [Fact]
    [Trait("Member", "ValidateInstanceUri")]
    public void ValidateInstanceUri_WhenPublicHttps_ReturnsNormalizedOrigin()
    {
        Uri normalized = MastodonClient.ValidateInstanceUri(new Uri("https://mastodon.social/api/v1/"));
        _ = normalized.Should().Be(new Uri("https://mastodon.social/"));
    }

    #endregion ValidateInstanceUri

    #region TruncateAndHtml

    [Fact]
    [Trait("Member", "TruncateStatusText")]
    public void TruncateStatusText_PreservesGraphemeBoundariesAndRespectsLimit()
    {
        string input = string.Concat(Enumerable.Repeat("🚀", 12));
        string truncated = MastodonClient.TruncateStatusText(input, 5);

        _ = new StringInfo(truncated).LengthInTextElements.Should().Be(5);
        _ = truncated.Should().EndWith("…");
    }

    [Fact]
    [Trait("Member", "StripHtml")]
    public void StripHtml_RemovesMarkupAndDecodesEntities()
    {
        string result = MastodonClient.StripHtml("<p>Hello &amp; welcome!<br />Next line</p>");
        _ = result.Should().Be("Hello & welcome! Next line");
    }

    #endregion TruncateAndHtml

    #region DiscoveryMediaAndPublishing

    [Fact]
    [Trait("Member", "CreatePostAsync")]
    public async Task ClientAndPlatform_SupportDiscoveryAppRegistrationMedia200And202AndIdempotentTruncatedPost()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string? observedScopes = null;
        string? observedMediaDescription = null;
        string? observedIdempotencyKey = null;
        string? observedStatusText = null;
        string? observedVisibility = null;
        string? observedSpoiler = null;
        bool? observedSensitive = null;
        int mediaCallCount = 0;

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using WebApplication app = builder.Build();

        _ = app.MapGet("/.well-known/oauth-authorization-server", () =>
            Results.Content("""{"issuer":"https://masto.example","authorization_endpoint":"https://masto.example/oauth/authorize","token_endpoint":"https://masto.example/oauth/token","scopes_supported":["read:accounts","write:statuses"]}""", "application/json"));

        _ = app.MapPost("/api/v1/apps", async (HttpRequest request) =>
        {
            using JsonDocument doc = await JsonDocument.ParseAsync(request.Body, cancellationToken: ct);
            observedScopes = doc.RootElement.GetProperty("scopes").GetString();
            return Results.Content("""{"id":"app-1","name":"StreamActions","client_id":"cid-1","client_secret":"csec-1"}""", "application/json");
        });

        _ = app.MapGet("/api/v2/instance", (HttpResponse response) =>
        {
            response.Headers[MastodonClient.RateLimitLimitHeader] = "300";
            response.Headers[MastodonClient.RateLimitRemainingHeader] = "297";
            response.Headers[MastodonClient.RateLimitResetHeader] = "2026-12-27T22:00:00.000Z";
            return Results.Content("""{"domain":"masto.example","version":"4.5.0","configuration":{"statuses":{"max_characters":20,"max_media_attachments":4}}}""", "application/json");
        });

        _ = app.MapPost("/api/v2/media", async (HttpRequest request) =>
        {
            IFormCollection form = await request.ReadFormAsync(ct);
            observedMediaDescription = form["description"].FirstOrDefault();
            mediaCallCount++;
            return mediaCallCount == 1
                ? Results.Content("""{"id":"media-1","type":"image","url":"https://masto.example/media/1.png","description":"alt text"}""", "application/json")
                : Results.Content("""{"id":"media-2","type":"video","description":"processing clip"}""", "application/json", statusCode: StatusCodes.Status202Accepted);
        });

        _ = app.MapPost("/api/v1/statuses", async (HttpRequest request, HttpResponse response) =>
        {
            observedIdempotencyKey = request.Headers[MastodonClient.IdempotencyKeyHeader].FirstOrDefault();
            using JsonDocument doc = await JsonDocument.ParseAsync(request.Body, cancellationToken: ct);
            observedStatusText = doc.RootElement.GetProperty("status").GetString();
            observedVisibility = doc.RootElement.GetProperty("visibility").GetString();
            observedSpoiler = doc.RootElement.TryGetProperty("spoiler_text", out JsonElement sp) ? sp.GetString() : null;
            observedSensitive = doc.RootElement.TryGetProperty("sensitive", out JsonElement sens) ? sens.GetBoolean() : null;
            response.Headers[MastodonClient.RateLimitRemainingHeader] = "295";
            response.Headers[MastodonClient.RateLimitResetHeader] = "2026-12-27T22:00:00.000Z";
            return Results.Content("""{"id":"1001","url":"https://masto.example/@streamer/1001","visibility":"unlisted"}""", "application/json");
        });

        await app.StartAsync(ct);
        try
        {
            Uri baseUri = new(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single());
            using HttpClient httpClient = new();
            MastodonClient client = new(httpClient, baseUri, allowLoopbackForTesting: true);

            MastodonApiResponse<MastodonOAuthMetadata> metadata = await client.DiscoverOAuthMetadataAsync(ct);
            _ = metadata.Data.AuthorizationEndpoint.Should().Be(new Uri("https://masto.example/oauth/authorize"));

            MastodonApiResponse<MastodonAppRegistration> registered = await client.RegisterAppAsync(
                new MastodonAppRegistrationRequest
                {
                    ClientName = "StreamActions",
                    RedirectUris = "https://app.example/callback"
                },
                ct);
            _ = registered.Data.ClientId.Should().Be("cid-1");
            _ = observedScopes.Should().Be("write:statuses write:media read:accounts read:statuses read:notifications");

            MastodonMediaUploadResult syncUpload = await client.UploadMediaAsync(
                "tok-1",
                [1, 2, 3, 4],
                "shot.png",
                "image/png",
                "alt text",
                ct);
            _ = syncUpload.IsProcessing.Should().BeFalse();
            _ = observedMediaDescription.Should().Be("alt text");

            MastodonMediaUploadResult asyncUpload = await client.UploadMediaAsync(
                "tok-1",
                [5, 6, 7, 8],
                "clip.mp4",
                "video/mp4",
                "processing clip",
                ct);
            _ = asyncUpload.IsProcessing.Should().BeTrue();

            MastodonApiResponse<MastodonStatus> directStatus = await client.CreateStatusAsync(
                "tok-1",
                new MastodonCreateStatusRequest
                {
                    Status = "This is a deliberately long status message exceeding twenty characters",
                    Visibility = "unlisted",
                    SpoilerText = "stream spoilers",
                    Sensitive = true,
                    IdempotencyKey = "idem-123"
                },
                maxCharacters: 20,
                ct);

            _ = directStatus.Data.Id.Should().Be("1001");
            _ = observedIdempotencyKey.Should().Be("idem-123");
            _ = observedVisibility.Should().Be("unlisted");
            _ = observedSpoiler.Should().Be("stream spoilers");
            _ = observedSensitive.Should().BeTrue();
            _ = new StringInfo(observedStatusText!).LengthInTextElements.Should().Be(20);
            _ = client.LastRateLimit.Should().NotBeNull();
            _ = client.LastRateLimit!.Remaining.Should().Be(295);
            _ = client.LastRateLimit.ResetAtUtc.Should().Be(new DateTimeOffset(2026, 12, 27, 22, 0, 0, TimeSpan.Zero));

            MastodonSocialPlatform platform = new(client, new MastodonPlatformOptions
            {
                InstanceUri = baseUri,
                AccessToken = "tok-1",
                AccountId = "42",
                AccountHandle = "streamer",
                DefaultVisibility = "unlisted"
            });

            _ = platform.Id.Should().Be(IntegrationProviderIds.Mastodon);
            _ = platform.SupportsRepostRewards.Should().BeTrue();
            _ = platform.SupportedPollTypes.Should().BeEquivalentTo([SocialPollType.Posts, SocialPollType.Mentions, SocialPollType.Reposts]);

            SocialPostResult posted = await platform.CreatePostAsync("Going live with a brand new marathon stream!", cancellationToken: ct);
            _ = posted.Succeeded.Should().BeTrue();
            _ = posted.PostId.Should().Be("1001");
            _ = new StringInfo(observedStatusText!).LengthInTextElements.Should().Be(20);
            _ = observedIdempotencyKey.Should().NotBeNullOrWhiteSpace();
        }
        finally
        {
            await app.StopAsync(ct);
        }
    }

    #endregion DiscoveryMediaAndPublishing

    #region PollingVisibilityEditsAndQuoteDegradation

    [Fact]
    [Trait("Member", "FetchAsync")]
    public async Task Platform_FiltersPrivateAndDirectSuppressesEditedRetriggersAndDegradesQuoteGracefully()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        int statusPollCount = 0;
        List<string[]> notificationTypeRequests = [];
        string? observedExcludeReplies = null;
        string? observedExcludeReblogs = null;
        string? observedLimit = null;

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using WebApplication app = builder.Build();

        _ = app.MapGet("/api/v1/accounts/{id}/statuses", (string id, HttpRequest request) =>
        {
            _ = id;
            statusPollCount++;
            observedExcludeReplies = request.Query["exclude_replies"].FirstOrDefault();
            observedExcludeReblogs = request.Query["exclude_reblogs"].FirstOrDefault();
            observedLimit = request.Query["limit"].FirstOrDefault();

            string payload = statusPollCount == 1
                ? """
                  [
                    {"id":"10","visibility":"public","content":"<p>Public post</p>","created_at":"2026-12-27T10:00:00Z","url":"https://masto.example/@s/10","account":{"id":"42","acct":"s"}},
                    {"id":"11","visibility":"unlisted","content":"<p>Unlisted post</p>","created_at":"2026-12-27T10:01:00Z","url":"https://masto.example/@s/11","account":{"id":"42","acct":"s"}},
                    {"id":"12","visibility":"private","content":"<p>Followers only secret</p>","created_at":"2026-12-27T10:02:00Z","account":{"id":"42","acct":"s"}},
                    {"id":"13","visibility":"direct","content":"<p>Private DM secret</p>","created_at":"2026-12-27T10:03:00Z","account":{"id":"42","acct":"s"}}
                  ]
                  """
                : """
                  [
                    {"id":"10","visibility":"public","edited_at":"2026-12-27T10:15:00Z","content":"<p>Edited public post</p>","created_at":"2026-12-27T10:00:00Z","url":"https://masto.example/@s/10","account":{"id":"42","acct":"s"}},
                    {"id":"14","visibility":"public","content":"<p>Brand new post</p>","created_at":"2026-12-27T10:20:00Z","url":"https://masto.example/@s/14","account":{"id":"42","acct":"s"}}
                  ]
                  """;

            return Results.Content(payload, "application/json");
        });

        _ = app.MapGet("/api/v1/notifications", (HttpRequest request) =>
        {
            string[] types = [.. request.Query["types[]"].OfType<string>()];
            notificationTypeRequests.Add(types);

            return types.Contains("quote", StringComparer.Ordinal)
                ? Results.Content("""{"error":"Unknown notification type"}""", "application/json", statusCode: StatusCodes.Status422UnprocessableEntity)
                : types.Contains("reblog", StringComparer.Ordinal)
                ? Results.Content(
                    """
                    [
                      {"id":"200","type":"reblog","created_at":"2026-12-27T11:00:00Z","account":{"id":"99","acct":"booster"},"status":{"id":"10","visibility":"public","content":"<p>Boosted</p>"}},
                      {"id":"201","type":"reblog","created_at":"2026-12-27T11:01:00Z","account":{"id":"99","acct":"booster"},"status":{"id":"12","visibility":"private","content":"<p>Secret boost</p>"}}
                    ]
                    """,
                    "application/json")
                : Results.Content(
                """
                [
                  {"id":"100","type":"mention","created_at":"2026-12-27T10:30:00Z","account":{"id":"77","acct":"viewer"},"status":{"id":"50","visibility":"public","content":"<p>Hi @s!</p>"}},
                  {"id":"101","type":"mention","created_at":"2026-12-27T10:31:00Z","account":{"id":"78","acct":"dmer"},"status":{"id":"51","visibility":"direct","content":"<p>Secret DM</p>"}},
                  {"id":"102","type":"mention","created_at":"2026-12-27T10:32:00Z","account":{"id":"79","acct":"priv"},"status":{"id":"52","visibility":"private","content":"<p>Followers mention</p>"}}
                ]
                """,
                "application/json");
        });

        _ = app.MapGet("/api/v1/statuses/{id}/reblogged_by", (string id) =>
        {
            _ = id;
            return Results.Content("""[{"id":"99","acct":"booster","username":"booster"}]""", "application/json");
        });

        _ = app.MapGet("/api/v1/accounts/lookup", (HttpRequest request) =>
        {
            string? acct = request.Query["acct"].FirstOrDefault();
            return string.Equals(acct, "missing", StringComparison.OrdinalIgnoreCase)
                ? Results.NotFound()
                : Results.Content("""{"id":"42","acct":"streamer","username":"streamer"}""", "application/json");
        });

        await app.StartAsync(ct);
        try
        {
            Uri baseUri = new(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single());
            using HttpClient httpClient = new();
            MastodonClient client = new(httpClient, baseUri, allowLoopbackForTesting: true);
            MastodonSocialPlatform platform = new(client, new MastodonPlatformOptions
            {
                InstanceUri = baseUri,
                AccessToken = "tok-1",
                AccountId = "42",
                AccountHandle = "streamer"
            });

            SocialFetchResult firstPosts = await platform.FetchAsync(SocialPollType.Posts, cancellationToken: ct);
            _ = firstPosts.Succeeded.Should().BeTrue();
            _ = observedExcludeReplies.Should().Be("true");
            _ = observedExcludeReblogs.Should().Be("true");
            _ = observedLimit.Should().Be("20");
            _ = firstPosts.Items!.Select(static i => i.Id).Should().Equal("10", "11");
            _ = firstPosts.NextCursor.Should().Be("13");

            SocialFetchResult secondPosts = await platform.FetchAsync(SocialPollType.Posts, firstPosts.NextCursor, ct);
            _ = secondPosts.Succeeded.Should().BeTrue();
            _ = secondPosts.Items!.Select(static i => i.Id).Should().Equal("14");

            SocialFetchResult firstMentions = await platform.FetchAsync(SocialPollType.Mentions, cancellationToken: ct);
            _ = firstMentions.Succeeded.Should().BeTrue();
            _ = firstMentions.Items.Should().ContainSingle().Which.Id.Should().Be("100");
            _ = notificationTypeRequests.Should().HaveCount(2);
            _ = notificationTypeRequests[0].Should().Equal("mention", "quote");
            _ = notificationTypeRequests[1].Should().Equal("mention");

            SocialFetchResult secondMentions = await platform.FetchAsync(SocialPollType.Mentions, cancellationToken: ct);
            _ = secondMentions.Succeeded.Should().BeTrue();
            _ = notificationTypeRequests.Should().HaveCount(3);
            _ = notificationTypeRequests[2].Should().Equal("mention");

            SocialFetchResult reposts = await platform.FetchAsync(SocialPollType.Reposts, cancellationToken: ct);
            _ = reposts.Succeeded.Should().BeTrue();
            _ = reposts.Items.Should().ContainSingle().Which.Id.Should().Be("200");

            MastodonApiResponse<IReadOnlyList<MastodonAccount>> rebloggers = await client.GetStatusRebloggedByAsync("tok-1", "10", cancellationToken: ct);
            _ = rebloggers.Data.Should().ContainSingle().Which.Acct.Should().Be("booster");

            _ = (await platform.ResolveAccountIdAsync("@streamer", ct)).Should().Be("42");
            _ = (await platform.ResolveAccountIdAsync("missing", ct)).Should().BeNull();

            Func<Task> badLimit = () => client.GetAccountStatusesAsync("tok-1", "42", limit: 41, cancellationToken: ct);
            _ = await badLimit.Should().ThrowAsync<ArgumentOutOfRangeException>();
        }
        finally
        {
            await app.StopAsync(ct);
        }
    }

    #endregion PollingVisibilityEditsAndQuoteDegradation
}
