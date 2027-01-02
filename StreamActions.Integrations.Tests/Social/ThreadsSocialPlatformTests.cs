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
using StreamActions.Integrations.Social.Threads;
using System.Text;

namespace StreamActions.Integrations.Tests.Social;

public sealed class ThreadsSocialPlatformTests
{
    #region DocParserAttribute

    [Fact]
    [Trait("Member", "DocParserAttribute")]
    public void ThreadsClient_IsDecoratedWithExpectedDocParserAttributes()
    {
        DocParserAttribute[] attributes = [.. typeof(ThreadsClient)
            .GetCustomAttributes(typeof(DocParserAttribute), inherit: false)
            .Cast<DocParserAttribute>()];

        _ = attributes.Should().BeEquivalentTo(
        [
            new
            {
                FriendlyName = "Meta Threads API",
                IssueId = 299,
                Uri = "https://developers.facebook.com/documentation/threads/reference/publishing",
                Parser = "threads/ThreadsParser"
            },
            new
            {
                FriendlyName = "Meta Threads API User Reference",
                IssueId = 299,
                Uri = "https://developers.facebook.com/documentation/threads/reference/user",
                Parser = "threads/ThreadsParser"
            },
            new
            {
                FriendlyName = "Meta Threads API Reply Management",
                IssueId = 299,
                Uri = "https://developers.facebook.com/documentation/threads/reference/reply-management",
                Parser = "threads/ThreadsParser"
            },
            new
            {
                FriendlyName = "Meta Threads API Access Tokens and Permissions",
                IssueId = 299,
                Uri = "https://developers.facebook.com/documentation/threads/get-started/get-access-tokens-and-permissions",
                Parser = "threads/ThreadsParser"
            },
            new
            {
                FriendlyName = "Meta Threads API Long-Lived Tokens",
                IssueId = 299,
                Uri = "https://developers.facebook.com/documentation/threads/get-started/long-lived-tokens",
                Parser = "threads/ThreadsParser"
            },
            new
            {
                FriendlyName = "Meta Threads API Overview",
                IssueId = 299,
                Uri = "https://developers.facebook.com/documentation/threads/overview",
                Parser = "threads/ThreadsParser"
            }
        ]);
    }

    [Fact]
    [Trait("Member", "DocParserAttribute")]
    public void ThreadsSocialPlatform_IsNotDecoratedWithDocParserAttribute() => _ = typeof(ThreadsSocialPlatform)
            .GetCustomAttributes(typeof(DocParserAttribute), inherit: false)
            .Should().BeEmpty();

    #endregion DocParserAttribute

    #region TokenHealthTextAndQuotas

    [Fact]
    [Trait("Member", "BuildAuthorizeUri")]
    public void BuildAuthorizeUri_IncludesRequiredScopesAndOptionalMentionsScope()
    {
        using HttpClient httpClient = new();
        ThreadsClient client = new(httpClient);

        Uri baseAuth = client.BuildAuthorizeUri("app-1", new Uri("https://app.example/cb"), "st-1", includeMentionsScope: false);
        Uri withMentions = client.BuildAuthorizeUri("app-1", new Uri("https://app.example/cb"), "st-1", includeMentionsScope: true);

        _ = baseAuth.Should().HaveQueryParameter("scope", "threads_basic,threads_content_publish,threads_read_replies");
        _ = withMentions.Should().HaveQueryParameter("scope", "threads_basic,threads_content_publish,threads_read_replies,threads_manage_mentions");
    }

    [Fact]
    [Trait("Member", "EvaluateTokenHealth")]
    public void EvaluateTokenHealth_Tracks60DayRefreshAnd90DayPrivateProfileReauth()
    {
        DateTimeOffset now = new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(now);
        using HttpClient httpClient = new();
        ThreadsClient client = new(httpClient, timeProvider);

        ThreadsTokenHealthSnapshot healthyPrivate = client.EvaluateTokenHealth(
            tokenExpiresAtUtc: now.AddDays(40),
            permissionGrantExpiresAtUtc: now.AddDays(60),
            isPrivateProfile: true);
        _ = healthyPrivate.NeedsTokenRefresh.Should().BeFalse();
        _ = healthyPrivate.NeedsManualPrivateProfileReauth.Should().BeFalse();

        ThreadsTokenHealthSnapshot expiringPublic = client.EvaluateTokenHealth(
            tokenExpiresAtUtc: now.AddDays(5),
            permissionGrantExpiresAtUtc: now.AddDays(3),
            isPrivateProfile: false);
        _ = expiringPublic.NeedsTokenRefresh.Should().BeTrue();
        _ = expiringPublic.NeedsManualPrivateProfileReauth.Should().BeFalse();

        ThreadsTokenHealthSnapshot expiringPrivate = client.EvaluateTokenHealth(
            tokenExpiresAtUtc: now.AddDays(25),
            permissionGrantExpiresAtUtc: now.AddDays(4),
            isPrivateProfile: true);
        _ = expiringPrivate.NeedsTokenRefresh.Should().BeFalse();
        _ = expiringPrivate.NeedsManualPrivateProfileReauth.Should().BeTrue();
    }

    [Fact]
    [Trait("Member", "TruncateText")]
    public void TruncateText_Enforces500CharsAnd500Utf8Bytes()
    {
        string longAscii = new('x', 550);
        string truncatedAscii = ThreadsClient.TruncateText(longAscii);
        _ = truncatedAscii.Length.Should().Be(498);
        _ = Encoding.UTF8.GetByteCount(truncatedAscii).Should().Be(500);
        _ = truncatedAscii.Should().EndWith("…");

        string multiByte = string.Concat(Enumerable.Repeat("🎉", 150));
        _ = Encoding.UTF8.GetByteCount(multiByte).Should().Be(600);
        string truncatedEmoji = ThreadsClient.TruncateText(multiByte);
        _ = Encoding.UTF8.GetByteCount(truncatedEmoji).Should().BeLessThanOrEqualTo(500);
        _ = truncatedEmoji.Should().EndWith("…");
    }

    [Theory]
    [InlineData(0, 48_000)]
    [InlineData(5, 48_000)]
    [InlineData(10, 48_000)]
    [InlineData(20, 96_000)]
    [InlineData(100, 480_000)]
    [Trait("Member", "ComputeApiCallLimit")]
    public void ComputeApiCallLimit_Applies4800PerImpressionWith48000Floor(int impressions, int expectedLimit) =>
        _ = ThreadsClient.ComputeApiCallLimit(impressions).Should().Be(expectedLimit);

    #endregion TokenHealthTextAndQuotas

    #region PublishingPollingAndQuotas

    [Fact]
    [Trait("Member", "PublishTextOrMediaAsync")]
    public async Task ClientAndPlatform_HandleTokenExchangeTwoStepPublishRepostFacadeSkipAnd250PostQuota()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        int containerStatusPoll = 0;
        int repostsEndpointCalls = 0;
        string? observedFields = null;
        string? observedMediaType = null;
        string? observedLinkAttachment = null;
        string? observedTopicTag = null;
        string? observedGrantType = null;

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using WebApplication app = builder.Build();

        _ = app.MapGet("/access_token", (HttpRequest request) =>
        {
            observedGrantType = request.Query["grant_type"].FirstOrDefault();
            return Results.Content("""{"access_token":"ll-tok","token_type":"bearer","expires_in":5184000}""", "application/json");
        });

        _ = app.MapGet("/refresh_access_token", (HttpRequest request) =>
        {
            observedGrantType = request.Query["grant_type"].FirstOrDefault();
            return Results.Content("""{"access_token":"ll-tok-2","token_type":"bearer","expires_in":5184000}""", "application/json");
        });

        _ = app.MapPost("/v1.0/{userId}/threads", async (string userId, HttpRequest request) =>
        {
            _ = userId;
            IFormCollection form = await request.ReadFormAsync(ct);
            observedMediaType = form["media_type"].FirstOrDefault();
            observedLinkAttachment = form["link_attachment"].FirstOrDefault();
            observedTopicTag = form["topic_tag"].FirstOrDefault();
            return Results.Content("""{"id":"cont-1"}""", "application/json");
        });

        _ = app.MapGet("/v1.0/{containerId}", (string containerId) =>
        {
            _ = containerId;
            containerStatusPoll++;
            string status = containerStatusPoll == 1 ? "IN_PROGRESS" : "FINISHED";
            return Results.Content($$"""{"id":"cont-1","status":"{{status}}"}""", "application/json");
        });

        _ = app.MapPost("/v1.0/{userId}/threads_publish", (string userId) =>
        {
            _ = userId;
            return Results.Content("""{"id":"pub-1"}""", "application/json");
        });

        _ = app.MapGet("/v1.0/{userId}/threads", (string userId, HttpRequest request) =>
        {
            _ = userId;
            observedFields = request.Query["fields"].FirstOrDefault();
            return Results.Content(
                """
                {
                  "data":[
                    {"id":"t1","media_product_type":"THREADS","media_type":"TEXT_POST","text":"Original thread","timestamp":"2026-12-27T10:00:00+0000","permalink":"https://www.threads.net/@creator/post/t1","is_quote_post":false},
                    {"id":"t2","media_product_type":"THREADS","media_type":"REPOST_FACADE","reposted_post":{"id":"other-1"}},
                    {"id":"t3","media_product_type":"THREADS","media_type":"TEXT_POST","text":"Quoted thread","timestamp":"2026-12-27T10:05:00+0000","permalink":"https://www.threads.net/@creator/post/t3","is_quote_post":true,"quoted_post":{"id":"q-1"}}
                  ],
                  "paging":{"cursors":{"after":"cur-after-1"}}
                }
                """,
                "application/json");
        });

        _ = app.MapGet("/v1.0/{userId}/mentions", (string userId) =>
        {
            _ = userId;
            return Results.Content(
                """{"data":[{"id":"m1","media_type":"TEXT_POST","text":"Hey @creator","username":"fan","timestamp":"2026-12-27T11:00:00+0000"}]}""",
                "application/json");
        });

        _ = app.MapGet("/v1.0/{mediaId}/replies", (string mediaId) =>
        {
            _ = mediaId;
            return Results.Content("""{"data":[{"id":"r1","text":"Nice!","username":"fan"}]}""", "application/json");
        });

        _ = app.MapGet("/v1.0/{mediaId}/conversation", (string mediaId) =>
        {
            _ = mediaId;
            return Results.Content("""{"data":[{"id":"c1","text":"Full thread reply","username":"fan"}]}""", "application/json");
        });

        _ = app.MapGet("/v1.0/{userId}/reposts", (string userId) =>
        {
            _ = userId;
            repostsEndpointCalls++;
            return Results.Ok();
        });

        await app.StartAsync(ct);
        try
        {
            Uri baseUri = new(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single());
            DateTimeOffset now = new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);
            FakeTimeProvider timeProvider = new(now);
            using HttpClient httpClient = new();
            ThreadsClient client = new(httpClient, baseUri, ThreadsClient.DefaultAuthorizeUri, timeProvider, userImpressions: 25, allowLoopbackForTesting: true);

            ThreadsTokenResponse exchanged = await client.ExchangeLongLivedTokenAsync("sec", "short-tok", ct);
            _ = observedGrantType.Should().Be("th_exchange_token");
            _ = exchanged.AccessToken.Should().Be("ll-tok");
            _ = exchanged.ExpiresIn.Should().Be(TimeSpan.FromDays(60));

            ThreadsTokenResponse refreshed = await client.RefreshLongLivedTokenAsync("ll-tok", ct);
            _ = observedGrantType.Should().Be("th_refresh_token");
            _ = refreshed.AccessToken.Should().Be("ll-tok-2");

            ThreadsPublishResponse mediaPublished = await client.PublishTextOrMediaAsync(
                "ll-tok-2",
                "u-1",
                new ThreadsCreateContainerRequest
                {
                    MediaType = "IMAGE",
                    Text = "Stream thumbnail",
                    ImageUrl = new Uri("https://cdn.example/thumb.png"),
                    TopicTag = "gaming"
                },
                cancellationToken: ct);
            _ = mediaPublished.Id.Should().Be("pub-1");
            _ = containerStatusPoll.Should().Be(2);
            _ = observedMediaType.Should().Be("IMAGE");
            _ = observedTopicTag.Should().Be("gaming");

            ThreadsSocialPlatform platform = new(client, new ThreadsPlatformOptions
            {
                UserId = "u-1",
                Username = "creator",
                AccessToken = "ll-tok-2",
                TokenExpiresAtUtc = now.AddDays(60),
                PermissionGrantExpiresAtUtc = now.AddDays(5),
                IsPrivateProfile = true,
                UserImpressions = 25
            });

            _ = platform.Id.Should().Be(IntegrationProviderIds.Threads);
            _ = platform.SupportsRepostRewards.Should().BeFalse();
            _ = platform.SupportedPollTypes.Should().BeEquivalentTo([SocialPollType.Posts, SocialPollType.Mentions]);
            _ = platform.GetTokenHealthSnapshot().NeedsManualPrivateProfileReauth.Should().BeTrue();

            SocialPostResult textPost = await platform.CreatePostAsync(
                "Now live!",
                new SocialLinkCard { Url = new Uri("https://stream.example") },
                ct);
            _ = textPost.Succeeded.Should().BeTrue();
            _ = observedLinkAttachment.Should().Be("https://stream.example/");

            SocialFetchResult posts = await platform.FetchAsync(SocialPollType.Posts, cancellationToken: ct);
            _ = posts.Succeeded.Should().BeTrue();
            _ = observedFields.Should().Be(ThreadsClient.DefaultThreadFields);
            _ = posts.Items!.Select(static i => i.Id).Should().Equal("t1", "t3");
            _ = posts.Items![1].ItemType.Should().Be(SocialItemType.Quote);
            _ = posts.NextCursor.Should().Be("cur-after-1");

            SocialFetchResult mentions = await platform.FetchAsync(SocialPollType.Mentions, cancellationToken: ct);
            _ = mentions.Succeeded.Should().BeTrue();
            _ = mentions.Items.Should().ContainSingle().Which.Id.Should().Be("m1");

            SocialFetchResult reposts = await platform.FetchAsync(SocialPollType.Reposts, cancellationToken: ct);
            _ = reposts.Succeeded.Should().BeTrue();
            _ = reposts.Items.Should().BeEmpty();
            _ = repostsEndpointCalls.Should().Be(0);

            ThreadsMediaListResponse replies = await client.GetMediaRepliesAsync("ll-tok-2", "t1", cancellationToken: ct);
            _ = replies.Data.Should().ContainSingle().Which.Id.Should().Be("r1");

            ThreadsMediaListResponse conversation = await client.GetMediaConversationAsync("ll-tok-2", "t1", cancellationToken: ct);
            _ = conversation.Data.Should().ContainSingle().Which.Id.Should().Be("c1");

            Func<Task> mutuallyExclusiveCursors = () => client.GetUserThreadsAsync("ll-tok-2", "u-1", before: "b1", after: "a1", cancellationToken: ct);
            _ = await mutuallyExclusiveCursors.Should().ThrowAsync<ArgumentOutOfRangeException>();

            // Two posts already published above; consume remaining 248 to hit the 250/24h cap.
            for (int i = 0; i < 248; i++)
            {
                _ = await client.PublishContainerAsync("ll-tok-2", "u-1", "cont-1", ct);
            }

            ThreadsQuotaSnapshot fullQuota = client.GetQuotaSnapshot();
            _ = fullQuota.PostsUsedLast24h.Should().Be(250);
            _ = fullQuota.CanPublishPost.Should().BeFalse();
            _ = fullQuota.ApiCallsLimitPer24h.Should().Be(120_000);

            Func<Task> overQuota = () => client.PublishContainerAsync("ll-tok-2", "u-1", "cont-1", ct);
            _ = await overQuota.Should().ThrowAsync<InvalidOperationException>().WithMessage("*250*");

            timeProvider.Advance(TimeSpan.FromHours(24) + TimeSpan.FromSeconds(1));
            _ = client.GetQuotaSnapshot().CanPublishPost.Should().BeTrue();
        }
        finally
        {
            await app.StopAsync(ct);
        }
    }

    #endregion PublishingPollingAndQuotas
}
