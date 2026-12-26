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

using StreamActions.YouTube.Api.LiveBroadcasts;
using StreamActions.YouTube.Api.LiveBroadcasts.Objects;
using StreamActions.YouTube.Api.LiveChatBans;
using StreamActions.YouTube.Api.LiveChatBans.Objects;
using StreamActions.YouTube.Api.LiveChatMessages;
using StreamActions.YouTube.Api.LiveChatMessages.Objects;
using StreamActions.YouTube.Api.LiveChatModerators;
using StreamActions.YouTube.Api.LiveStreams;
using StreamActions.YouTube.Api.LiveStreams.Objects;
using StreamActions.YouTube.Api.SuperChatEvents;
using StreamActions.YouTube.Tests.Infrastructure;
using System.Net;

namespace StreamActions.YouTube.Tests.Api;

/// <summary>
/// Kestrel loopback integration tests for <see cref="LiveBroadcast"/>, <see cref="LiveStream"/>, <see cref="LiveChatMessage"/>, <see cref="LiveChatBan"/>, <see cref="LiveChatModerator"/>, and <see cref="SuperChatEvent"/>.
/// </summary>
[Collection("YouTubeKestrelCollection")]
public sealed class LiveBroadcastsStreamsAndModerationTests
{
    #region Private Fields

    /// <summary>
    /// Shared Kestrel loopback server fixture.
    /// </summary>
    private readonly YouTubeKestrelServerFixture _fixture;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="LiveBroadcastsStreamsAndModerationTests"/> class.
    /// </summary>
    /// <param name="fixture">The shared Kestrel loopback server fixture.</param>
    public LiveBroadcastsStreamsAndModerationTests(YouTubeKestrelServerFixture fixture)
    {
        this._fixture = fixture;
        this._fixture.Reset();
    }

    #endregion Public Constructors

    #region LiveBroadcast

    [Fact]
    [Trait("Member", "LiveBroadcast")]
    public async Task LiveBroadcastGetUpdateTransitionAndCuepointExecuteWithExpectedQuota()
    {
        this._fixture.RegisterRawResponse(
            "GET",
            "/liveBroadcasts",
            """
            {
              "items": [
                {
                  "id": "bc-1",
                  "snippet": { "title": "My Stream", "liveChatId": "lc-1" },
                  "contentDetails": { "boundStreamId": "ls-1", "enableDvr": true },
                  "status": { "lifeCycleStatus": "live", "privacyStatus": "public" }
                }
              ]
            }
            """);

        this._fixture.RegisterRawResponse(
            "PUT",
            "/liveBroadcasts",
            """{"id":"bc-1","snippet":{"title":"Updated Stream"},"status":{"privacyStatus":"unlisted"}}""");

        this._fixture.RegisterRawResponse(
            "POST",
            "/liveBroadcasts/transition",
            """{"id":"bc-1","status":{"lifeCycleStatus":"complete"}}""");

        this._fixture.RegisterRawResponse(
            "POST",
            "/liveBroadcasts/cuepoint",
            """{"id":"cue-1","cueType":"cueTypeAd","durationSecs":30}""");

        List<(string Op, int Cost)> quotaLog = [];
        using YouTubeSession session = this._fixture.CreateSession(
            scopes: [YouTubeScope.YouTubeForceSsl],
            onQuotaConsumed: (op, cost) => quotaLog.Add((op, cost)));

        YouTubeListResponse<LiveBroadcast>? list = await LiveBroadcast.GetAsync(session, broadcastStatus: "active");
        _ = list!.Items.Should().ContainSingle().Which.Snippet!.LiveChatId.Should().Be("lc-1");
        _ = list.Items![0].BroadcastStatus!.LifeCycleStatus.Should().Be(LiveBroadcastStatusTypes.Live);

        LiveBroadcast? updated = await LiveBroadcast.UpdateAsync(
            session,
            new LiveBroadcastUpdateRequest
            {
                Id = "bc-1",
                Snippet = new LiveBroadcastUpdateSnippet { Title = "Updated Stream" },
                Status = new LiveBroadcastUpdateStatus { PrivacyStatus = "unlisted" }
            });
        _ = updated!.IsSuccessStatusCode.Should().BeTrue();
        _ = updated.Snippet!.Title.Should().Be("Updated Stream");

        LiveBroadcast? transitioned = await LiveBroadcast.TransitionAsync(session, "bc-1", LiveBroadcastStatusTypes.Complete);
        _ = transitioned!.BroadcastStatus!.LifeCycleStatus.Should().Be(LiveBroadcastStatusTypes.Complete);

        LiveBroadcastCuepoint? cuepoint = await LiveBroadcast.InsertCuepointAsync(session, "bc-1", durationSeconds: 30);
        _ = cuepoint!.Id.Should().Be("cue-1");
        _ = cuepoint.Duration.Should().Be(TimeSpan.FromSeconds(30));

        _ = quotaLog.Should().Equal(
            ("liveBroadcasts.list", 1),
            ("liveBroadcasts.update", 1),
            ("liveBroadcasts.transition", 1),
            ("liveBroadcasts.cuepoint", 1));
    }

    [Theory]
    [Trait("Member", "LiveBroadcast")]
    [InlineData(StatusCodes.Status400BadRequest, HttpStatusCode.BadRequest, "invalidBroadcast", "Invalid broadcast payload")]
    [InlineData(StatusCodes.Status403Forbidden, HttpStatusCode.Forbidden, "forbidden", "The caller does not have permission")]
    [InlineData(StatusCodes.Status404NotFound, HttpStatusCode.NotFound, "notFound", "Broadcast not found")]
    public async Task LiveBroadcastUpdateAndTransitionWithGoogleErrorResponseReturnsCleanErrorWithoutJsonException(
        int statusCode,
        HttpStatusCode expectedHttpStatus,
        string reason,
        string errorMessage)
    {
        string errorPayload =
            $$$"""{"error":{"code":{{{statusCode}}},"message":"{{{errorMessage}}}","errors":[{"domain":"youtube.liveBroadcast","reason":"{{{reason}}}","message":"{{{errorMessage}}}"}]}}""";

        this._fixture.RegisterRawResponse("PUT", "/liveBroadcasts", errorPayload, statusCode: statusCode);
        this._fixture.RegisterRawResponse("POST", "/liveBroadcasts/transition", errorPayload, statusCode: statusCode);

        using YouTubeSession session = this._fixture.CreateSession(scopes: [YouTubeScope.YouTubeForceSsl]);

        LiveBroadcast? updated = await LiveBroadcast.UpdateAsync(
            session,
            new LiveBroadcastUpdateRequest
            {
                Id = "bc-err",
                Snippet = new LiveBroadcastUpdateSnippet { Title = "Updated" }
            });

        _ = updated.Should().NotBeNull();
        _ = updated!.IsSuccessStatusCode.Should().BeFalse();
        _ = updated.HttpStatus.Should().Be(expectedHttpStatus);
        _ = updated.Message.Should().Be(errorMessage);
        _ = updated.BroadcastStatus.Should().BeNull();
        _ = updated.ApiError.Should().NotBeNull();
        _ = updated.ApiError!.Code.Should().Be(statusCode);
        _ = updated.ApiError.Errors.Should().ContainSingle().Which.Reason.Should().Be(reason);

        LiveBroadcast? transitioned = await LiveBroadcast.TransitionAsync(session, "bc-err", LiveBroadcastStatusTypes.Live);

        _ = transitioned.Should().NotBeNull();
        _ = transitioned!.IsSuccessStatusCode.Should().BeFalse();
        _ = transitioned.HttpStatus.Should().Be(expectedHttpStatus);
        _ = transitioned.Message.Should().Be(errorMessage);
        _ = transitioned.BroadcastStatus.Should().BeNull();
        _ = transitioned.ApiError.Should().NotBeNull();
        _ = transitioned.ApiError!.Code.Should().Be(statusCode);
    }

    #endregion LiveBroadcast

    #region LiveStream

    [Fact]
    [Trait("Member", "LiveStream")]
    public async Task LiveStreamGetAsyncParsesCdnAndRedactsStreamNameInToString()
    {
        this._fixture.RegisterRawResponse(
            "GET",
            "/liveStreams",
            """
            {
              "items": [
                {
                  "id": "ls-1",
                  "snippet": { "title": "Primary Stream" },
                  "cdn": {
                    "frameRate": "60fps",
                    "resolution": "1080p",
                    "ingestionType": "rtmp",
                    "ingestionInfo": {
                      "streamName": "super-secret-stream-key",
                      "ingestionAddress": "rtmp://a.rtmp.youtube.com/live2"
                    }
                  },
                  "status": {
                    "streamStatus": "active",
                    "healthStatus": { "status": "good" }
                  }
                }
              ]
            }
            """);

        using YouTubeSession session = this._fixture.CreateSession(scopes: [YouTubeScope.YouTubeReadonly]);
        YouTubeListResponse<LiveStream>? result = await LiveStream.GetAsync(session, mine: true);

        _ = result!.Items.Should().ContainSingle();
        LiveStreamIngestionInfo ingestion = result.Items![0].Cdn!.IngestionInfo!;
        _ = ingestion.StreamName.Should().Be("super-secret-stream-key");
        _ = ingestion.ToString().Should().NotContain("super-secret-stream-key");
        _ = ingestion.ToString().Should().Contain("StreamName = [REDACTED]");
    }

    #endregion LiveStream

    #region LiveChatMessage

    [Fact]
    [Trait("Member", "LiveChatMessage")]
    public async Task LiveChatMessageGetInsertDeleteParsesMonetizationDetailsAndReportsQuota()
    {
        this._fixture.RegisterRawResponse(
            "GET",
            "/liveChat/messages",
            """
            {
              "nextPageToken": "next-1",
              "pollingIntervalMillis": 2500,
              "items": [
                {
                  "id": "msg-sc",
                  "snippet": {
                    "type": "superChatEvent",
                    "liveChatId": "lc-1",
                    "superChatDetails": {
                      "amountMicros": "5000000",
                      "currency": "USD",
                      "amountDisplayString": "$5.00",
                      "userComment": "Keep it up!",
                      "tier": 3
                    }
                  },
                  "authorDetails": {
                    "channelId": "UC_SUPPORTER",
                    "displayName": "Supporter",
                    "isChatSponsor": true
                  }
                },
                {
                  "id": "msg-gift",
                  "snippet": {
                    "type": "giftMembershipReceivedEvent",
                    "giftMembershipReceivedDetails": {
                      "memberLevelName": "Gold",
                      "gifterChannelId": "UC_GIFTER",
                      "associatedMembershipGiftingMessageId": "msg-gifting-parent"
                    }
                  }
                }
              ]
            }
            """);

        this._fixture.RegisterRawResponse(
            "POST",
            "/liveChat/messages",
            """{"id":"msg-posted","snippet":{"type":"textMessageEvent","textMessageDetails":{"messageText":"Hello chat!"}}}""");

        this._fixture.RegisterStatusCode("DELETE", "/liveChat/messages", StatusCodes.Status204NoContent);

        List<(string Op, int Cost)> quotaLog = [];
        using YouTubeSession session = this._fixture.CreateSession(
            scopes: [YouTubeScope.YouTubeForceSsl],
            onQuotaConsumed: (op, cost) => quotaLog.Add((op, cost)));

        LiveChatMessageListResponse? listed = await LiveChatMessage.GetAsync(session, "lc-1");
        _ = listed!.PollingIntervalMillis.Should().Be(2500);
        _ = listed.Items.Should().HaveCount(2);
        _ = listed.Items![0].Snippet!.SuperChatDetails!.AmountMicros.Should().Be(5_000_000UL);
        _ = listed.Items[1].Snippet!.GiftMembershipReceivedDetails!.GifterChannelId.Should().Be("UC_GIFTER");

        LiveChatMessage? posted = await LiveChatMessage.InsertAsync(session, "lc-1", "Hello chat!");
        _ = posted!.Id.Should().Be("msg-posted");
        _ = this._fixture.LastRequest!.Body.Should().Contain("\"messageText\":\"Hello chat!\"");

        JsonApiResponse? deleted = await LiveChatMessage.DeleteAsync(session, "msg-posted");
        _ = deleted!.Status.Should().Be(HttpStatusCode.NoContent);

        _ = quotaLog.Should().Equal(
            ("liveChatMessages.list", 5),
            ("liveChatMessages.insert", 20),
            ("liveChatMessages.delete", 20));
    }

    #endregion LiveChatMessage

    #region LiveChatBansAndModerators

    [Fact]
    [Trait("Member", "LiveChatBan")]
    public async Task LiveChatBanInsertTemporaryPermanentAndDeleteValidatesAndCharges200Units()
    {
        this._fixture.RegisterRawResponse(
            "POST",
            "/liveChat/bans",
            """{"id":"ban-1","snippet":{"liveChatId":"lc-1","type":"temporary","banDurationSeconds":"300","bannedUserDetails":{"channelId":"UC_TROLL"}}}""");
        this._fixture.RegisterStatusCode("DELETE", "/liveChat/bans", StatusCodes.Status204NoContent);

        List<(string Op, int Cost)> quotaLog = [];
        using YouTubeSession session = this._fixture.CreateSession(
            scopes: [YouTubeScope.YouTubeForceSsl],
            onQuotaConsumed: (op, cost) => quotaLog.Add((op, cost)));

        LiveChatBan? ban = await LiveChatBan.InsertAsync(session, "lc-1", "UC_TROLL", LiveChatBanTypes.Temporary, 300);
        _ = ban!.Id.Should().Be("ban-1");
        _ = ban.Snippet!.BanDuration.Should().Be(TimeSpan.FromSeconds(300));

        JsonApiResponse? unban = await LiveChatBan.DeleteAsync(session, "ban-1");
        _ = unban!.Status.Should().Be(HttpStatusCode.NoContent);

        Func<Task> tempWithoutDuration = async () => _ = await LiveChatBan.InsertAsync(session, "lc-1", "UC_TROLL", LiveChatBanTypes.Temporary, null).ConfigureAwait(true);
        _ = await tempWithoutDuration.Should().ThrowAsync<ArgumentOutOfRangeException>();

        Func<Task> permWithDuration = async () => _ = await LiveChatBan.InsertAsync(session, "lc-1", "UC_TROLL", LiveChatBanTypes.Permanent, 60).ConfigureAwait(true);
        _ = await permWithDuration.Should().ThrowAsync<ArgumentOutOfRangeException>();

        _ = quotaLog.Should().Equal(("liveChatBans.insert", 200), ("liveChatBans.delete", 200));
    }

    [Fact]
    [Trait("Member", "LiveChatModerator")]
    public async Task LiveChatModeratorGetInsertDeleteReportsExpectedQuotaCosts()
    {
        this._fixture.RegisterRawResponse(
            "GET",
            "/liveChat/moderators",
            """{"items":[{"id":"mod-1","snippet":{"liveChatId":"lc-1","moderatorDetails":{"channelId":"UC_MOD","displayName":"ModUser"}}}]}""");
        this._fixture.RegisterRawResponse(
            "POST",
            "/liveChat/moderators",
            """{"id":"mod-2","snippet":{"liveChatId":"lc-1","moderatorDetails":{"channelId":"UC_MOD2"}}}""");
        this._fixture.RegisterStatusCode("DELETE", "/liveChat/moderators", StatusCodes.Status204NoContent);

        List<(string Op, int Cost)> quotaLog = [];
        using YouTubeSession session = this._fixture.CreateSession(
            scopes: [YouTubeScope.YouTubeForceSsl],
            onQuotaConsumed: (op, cost) => quotaLog.Add((op, cost)));

        YouTubeListResponse<LiveChatModerator>? mods = await LiveChatModerator.GetAsync(session, "lc-1");
        _ = mods!.Items.Should().ContainSingle().Which.Snippet!.ModeratorDetails!.DisplayName.Should().Be("ModUser");

        LiveChatModerator? added = await LiveChatModerator.InsertAsync(session, "lc-1", "UC_MOD2");
        _ = added!.Id.Should().Be("mod-2");

        JsonApiResponse? removed = await LiveChatModerator.DeleteAsync(session, "mod-2");
        _ = removed!.Status.Should().Be(HttpStatusCode.NoContent);

        _ = quotaLog.Should().Equal(
            ("liveChatModerators.list", 50),
            ("liveChatModerators.insert", 200),
            ("liveChatModerators.delete", 200));
    }

    #endregion LiveChatBansAndModerators

    #region SuperChatEvent

    [Fact]
    [Trait("Member", "SuperChatEvent")]
    public async Task SuperChatEventGetAsyncParsesSuperChatAndSuperStickerEvents()
    {
        this._fixture.RegisterRawResponse(
            "GET",
            "/superChatEvents",
            """
            {
              "items": [
                {
                  "id": "sc-1",
                  "snippet": {
                    "channelId": "UC_BROADCASTER",
                    "commentText": "Awesome stream!",
                    "amountMicros": "10000000",
                    "currency": "USD",
                    "displayString": "$10.00",
                    "messageType": 4,
                    "isSuperStickerEvent": true,
                    "superStickerMetadata": {
                      "stickerId": "sticker-cat",
                      "altText": "Cheering Cat",
                      "altTextLanguage": "en"
                    },
                    "supporterDetails": {
                      "channelId": "UC_FAN",
                      "displayName": "SuperFan"
                    }
                  }
                }
              ]
            }
            """);

        List<(string Op, int Cost)> quotaLog = [];
        using YouTubeSession session = this._fixture.CreateSession(
            scopes: [YouTubeScope.YouTubeReadonly],
            onQuotaConsumed: (op, cost) => quotaLog.Add((op, cost)));

        YouTubeListResponse<SuperChatEvent>? events = await SuperChatEvent.GetAsync(session);

        _ = events!.Items.Should().ContainSingle();
        SuperChatEvent item = events.Items![0];
        _ = item.Snippet!.AmountMicros.Should().Be(10_000_000UL);
        _ = item.Snippet.IsSuperStickerEvent.Should().BeTrue();
        _ = item.Snippet.SuperStickerMetadata!.StickerId.Should().Be("sticker-cat");
        _ = item.Snippet.SupporterDetails!.DisplayName.Should().Be("SuperFan");
        _ = quotaLog.Should().ContainSingle().Which.Should().Be(("superChatEvents.list", 1));
    }

    [Fact]
    [Trait("Member", "Validations")]
    public async Task LiveEndpointsOptionalParametersAndInvalidArgumentsExerciseAllGuards()
    {
        this._fixture.RegisterRawResponse("GET", "/liveBroadcasts", """{"items":[{"id":"bc-id"}]}""");
        this._fixture.RegisterRawResponse("GET", "/liveStreams", """{"items":[{"id":"ls-id"}]}""");
        this._fixture.RegisterRawResponse("GET", "/liveChat/messages", """{"items":[]}""");
        this._fixture.RegisterRawResponse("GET", "/liveChat/moderators", """{"items":[]}""");
        this._fixture.RegisterRawResponse("GET", "/superChatEvents", """{"items":[]}""");

        using YouTubeSession session = this._fixture.CreateSession(scopes: [YouTubeScope.YouTubeForceSsl]);

        _ = await LiveBroadcast.GetAsync(session, ids: ["bc-id"], broadcastType: "event", maxResults: 5, pageToken: "p1");
        _ = await LiveStream.GetAsync(session, ids: ["ls-id"], maxResults: 5, pageToken: "p1");
        _ = await LiveChatMessage.GetAsync(session, "lc-1", hl: "en", profileImageSize: 64, maxResults: 200, pageToken: "p1");
        _ = await LiveChatModerator.GetAsync(session, "lc-1", maxResults: 10, pageToken: "p1");
        _ = await SuperChatEvent.GetAsync(session, hl: "en", maxResults: 10, pageToken: "p1");

        Func<Task> bcEmpty = async () => _ = await LiveBroadcast.GetAsync(session).ConfigureAwait(true);
        _ = await bcEmpty.Should().ThrowAsync<ArgumentNullException>();

        Func<Task> bcBadStatus = async () => _ = await LiveBroadcast.TransitionAsync(session, "bc-1", LiveBroadcastStatusTypes.Created).ConfigureAwait(true);
        _ = await bcBadStatus.Should().ThrowAsync<ArgumentOutOfRangeException>();

        Func<Task> lsEmpty = async () => _ = await LiveStream.GetAsync(session).ConfigureAwait(true);
        _ = await lsEmpty.Should().ThrowAsync<ArgumentNullException>();

        Func<Task> chatBadSize = async () => _ = await LiveChatMessage.GetAsync(session, "lc-1", profileImageSize: 10).ConfigureAwait(true);
        _ = await chatBadSize.Should().ThrowAsync<ArgumentOutOfRangeException>();

        Func<Task> chatBadMax = async () => _ = await LiveChatMessage.GetAsync(session, "lc-1", maxResults: 50).ConfigureAwait(true);
        _ = await chatBadMax.Should().ThrowAsync<ArgumentOutOfRangeException>();

        Func<Task> modEmpty = async () => _ = await LiveChatModerator.GetAsync(session, " ").ConfigureAwait(true);
        _ = await modEmpty.Should().ThrowAsync<ArgumentNullException>();

        Func<Task> scBadMax = async () => _ = await SuperChatEvent.GetAsync(session, maxResults: 100).ConfigureAwait(true);
        _ = await scBadMax.Should().ThrowAsync<ArgumentOutOfRangeException>();

        Func<Task> msgInsertEmpty = async () => _ = await LiveChatMessage.InsertAsync(session, " ", "hi").ConfigureAwait(true);
        _ = await msgInsertEmpty.Should().ThrowAsync<ArgumentNullException>();

        Func<Task> msgTextEmpty = async () => _ = await LiveChatMessage.InsertAsync(session, "lc-1", " ").ConfigureAwait(true);
        _ = await msgTextEmpty.Should().ThrowAsync<ArgumentNullException>();

        Func<Task> msgDeleteEmpty = async () => _ = await LiveChatMessage.DeleteAsync(session, " ").ConfigureAwait(true);
        _ = await msgDeleteEmpty.Should().ThrowAsync<ArgumentNullException>();

        Func<Task> banInsertEmptyChat = async () => _ = await LiveChatBan.InsertAsync(session, " ", "UC1").ConfigureAwait(true);
        _ = await banInsertEmptyChat.Should().ThrowAsync<ArgumentNullException>();

        Func<Task> banInsertEmptyUser = async () => _ = await LiveChatBan.InsertAsync(session, "lc-1", " ").ConfigureAwait(true);
        _ = await banInsertEmptyUser.Should().ThrowAsync<ArgumentNullException>();

        Func<Task> banDeleteEmpty = async () => _ = await LiveChatBan.DeleteAsync(session, " ").ConfigureAwait(true);
        _ = await banDeleteEmpty.Should().ThrowAsync<ArgumentNullException>();

        Func<Task> modInsertEmpty = async () => _ = await LiveChatModerator.InsertAsync(session, " ", "UC1").ConfigureAwait(true);
        _ = await modInsertEmpty.Should().ThrowAsync<ArgumentNullException>();

        Func<Task> modInsertEmptyUser = async () => _ = await LiveChatModerator.InsertAsync(session, "lc-1", " ").ConfigureAwait(true);
        _ = await modInsertEmptyUser.Should().ThrowAsync<ArgumentNullException>();

        Func<Task> modDeleteEmpty = async () => _ = await LiveChatModerator.DeleteAsync(session, " ").ConfigureAwait(true);
        _ = await modDeleteEmpty.Should().ThrowAsync<ArgumentNullException>();
    }

    [Fact]
    [Trait("Member", "Validations")]
    public async Task LiveEndpointsOptionalNullBranchesAndObjectHelpersCoverAllPaths()
    {
        // Nullable TimeSpan helpers & PrintMembers empty streamName
        _ = new LiveBroadcastCuepoint().Duration.Should().BeNull();
        _ = new LiveChatBanSnippet().BanDuration.Should().BeNull();
        _ = new LiveChatUserBannedDetails().BanDuration.Should().BeNull();
        _ = new LiveStreamIngestionInfo().ToString().Should().Contain("StreamName = [EMPTY]");

        this._fixture.RegisterRawResponse("GET", "/liveBroadcasts", """{"items":[{"id":"bc-1"}]}""");
        this._fixture.RegisterRawResponse("PUT", "/liveBroadcasts", """{"id":"bc-1"}""");
        this._fixture.RegisterRawResponse("POST", "/liveBroadcasts/transition", """{"id":"bc-1"}""");
        this._fixture.RegisterRawResponse("POST", "/liveBroadcasts/cuepoint", """{"id":"cue-1"}""");
        this._fixture.RegisterRawResponse("GET", "/liveStreams", """{"items":[{"id":"ls-1"}]}""");
        this._fixture.RegisterRawResponse("GET", "/liveChat/messages", """{"items":[]}""");
        this._fixture.RegisterRawResponse("POST", "/liveChat/messages", """{"id":"m-1"}""");
        this._fixture.RegisterRawResponse("GET", "/liveChat/moderators", """{"items":[]}""");
        this._fixture.RegisterRawResponse("POST", "/liveChat/moderators", """{"id":"mod-1"}""");
        this._fixture.RegisterRawResponse("POST", "/liveChat/bans", """{"id":"ban-1"}""");
        this._fixture.RegisterRawResponse("GET", "/superChatEvents", """{"items":[]}""");

        using YouTubeSession session = this._fixture.CreateSession(scopes: [YouTubeScope.YouTubeForceSsl]);

        // LiveBroadcast.GetAsync: blank part, mine: false, ids + broadcastStatus, invalid maxResults
        _ = await LiveBroadcast.GetAsync(session, broadcastStatus: "all", mine: false, part: " ");
        _ = this._fixture.LastRequest!.Query["part"].ToString().Should().Be("snippet,contentDetails,status");
        _ = this._fixture.LastRequest.Query["mine"].ToString().Should().Be("false");

        Func<Task> bcConflictingIdsAndStatus = async () => _ = await LiveBroadcast.GetAsync(session, ids: ["bc-1"], broadcastStatus: "active").ConfigureAwait(true);
        _ = await bcConflictingIdsAndStatus.Should().ThrowAsync<ArgumentOutOfRangeException>();

        Func<Task> bcConflictingIdsAndMine = async () => _ = await LiveBroadcast.GetAsync(session, ids: ["bc-1"], mine: true).ConfigureAwait(true);
        _ = await bcConflictingIdsAndMine.Should().ThrowAsync<ArgumentOutOfRangeException>();

        Func<Task> bcBadMax = async () => _ = await LiveBroadcast.GetAsync(session, mine: true, maxResults: 51).ConfigureAwait(true);
        _ = await bcBadMax.Should().ThrowAsync<ArgumentOutOfRangeException>();

        // LiveBroadcast.UpdateAsync: blank Id, explicit part, ContentDetails-only, empty parts fallback, non-2xx IsSuccessStatusCode
        Func<Task> bcUpdateBlankId = async () => _ = await LiveBroadcast.UpdateAsync(session, new LiveBroadcastUpdateRequest { Id = " " }).ConfigureAwait(true);
        _ = await bcUpdateBlankId.Should().ThrowAsync<ArgumentNullException>();

        _ = await LiveBroadcast.UpdateAsync(session, new LiveBroadcastUpdateRequest { Id = "bc-1" }, part: "snippet");
        _ = this._fixture.LastRequest.Query["part"].ToString().Should().Be("snippet");

        _ = await LiveBroadcast.UpdateAsync(session, new LiveBroadcastUpdateRequest { Id = "bc-1", ContentDetails = new LiveBroadcastContentDetails { EnableDvr = true } });
        _ = this._fixture.LastRequest.Query["part"].ToString().Should().Be("contentDetails");

        _ = await LiveBroadcast.UpdateAsync(session, new LiveBroadcastUpdateRequest { Id = "bc-1" });
        _ = this._fixture.LastRequest.Query["part"].ToString().Should().Be("snippet,status");

        this._fixture.RegisterRawResponse("PUT", "/liveBroadcasts", """{"message":"Forbidden"}""", statusCode: StatusCodes.Status403Forbidden);
        LiveBroadcast? forbiddenBroadcast = await LiveBroadcast.UpdateAsync(session, new LiveBroadcastUpdateRequest { Id = "bc-1" });
        _ = forbiddenBroadcast!.IsSuccessStatusCode.Should().BeFalse();
        _ = forbiddenBroadcast.Message.Should().Be("Forbidden");

        // LiveBroadcast.TransitionAsync: blank id, Testing, Live, blank part
        Func<Task> bcTransBlankId = async () => _ = await LiveBroadcast.TransitionAsync(session, " ", LiveBroadcastStatusTypes.Live).ConfigureAwait(true);
        _ = await bcTransBlankId.Should().ThrowAsync<ArgumentNullException>();

        _ = await LiveBroadcast.TransitionAsync(session, "bc-1", LiveBroadcastStatusTypes.Testing, part: " ");
        _ = this._fixture.LastRequest.Query["broadcastStatus"].ToString().Should().Be("testing");
        _ = this._fixture.LastRequest.Query["part"].ToString().Should().Be("snippet,contentDetails,status");

        _ = await LiveBroadcast.TransitionAsync(session, "bc-1", LiveBroadcastStatusTypes.Live);
        _ = this._fixture.LastRequest.Query["broadcastStatus"].ToString().Should().Be("live");

        // LiveBroadcast.InsertCuepointAsync: blank id, blank cueType, walltimeMs, insertionOffsetTimeMs
        Func<Task> bcCueBlankId = async () => _ = await LiveBroadcast.InsertCuepointAsync(session, " ").ConfigureAwait(true);
        _ = await bcCueBlankId.Should().ThrowAsync<ArgumentNullException>();

        _ = await LiveBroadcast.InsertCuepointAsync(session, "bc-1", cueType: " ", walltimeMs: 1000, insertionOffsetTimeMs: 500);
        _ = this._fixture.LastRequest.Query["cueType"].ToString().Should().Be("cueTypeAd");
        _ = this._fixture.LastRequest.Query["walltimeMs"].ToString().Should().Be("1000");
        _ = this._fixture.LastRequest.Query["insertionOffsetTimeMs"].ToString().Should().Be("500");

        // LiveStream.GetAsync: ids + mine, bad maxResults, blank part
        Func<Task> lsBoth = async () => _ = await LiveStream.GetAsync(session, ids: ["ls-1"], mine: true).ConfigureAwait(true);
        _ = await lsBoth.Should().ThrowAsync<ArgumentOutOfRangeException>();

        Func<Task> lsBadMax = async () => _ = await LiveStream.GetAsync(session, mine: true, maxResults: 0).ConfigureAwait(true);
        _ = await lsBadMax.Should().ThrowAsync<ArgumentOutOfRangeException>();

        _ = await LiveStream.GetAsync(session, ids: ["ls-1"], part: " ");
        _ = this._fixture.LastRequest.Query["part"].ToString().Should().Be("snippet,cdn,status");

        // LiveChatMessage.GetAsync & InsertAsync: blank liveChatId, blank part
        Func<Task> chatBlankId = async () => _ = await LiveChatMessage.GetAsync(session, " ").ConfigureAwait(true);
        _ = await chatBlankId.Should().ThrowAsync<ArgumentNullException>();

        _ = await LiveChatMessage.GetAsync(session, "lc-1", part: " ");
        _ = this._fixture.LastRequest.Query["part"].ToString().Should().Be("id,snippet,authorDetails");

        _ = await LiveChatMessage.InsertAsync(session, "lc-1", "hi", part: " ");
        _ = this._fixture.LastRequest.Query["part"].ToString().Should().Be("snippet");

        // LiveChatModerator.GetAsync & InsertAsync: bad maxResults, blank part
        Func<Task> modBadMax = async () => _ = await LiveChatModerator.GetAsync(session, "lc-1", maxResults: 51).ConfigureAwait(true);
        _ = await modBadMax.Should().ThrowAsync<ArgumentOutOfRangeException>();

        _ = await LiveChatModerator.GetAsync(session, "lc-1", part: " ");
        _ = this._fixture.LastRequest.Query["part"].ToString().Should().Be("id,snippet");

        _ = await LiveChatModerator.InsertAsync(session, "lc-1", "UC_MOD", part: " ");
        _ = this._fixture.LastRequest.Query["part"].ToString().Should().Be("snippet");

        // LiveChatBan.InsertAsync: unknown banType, 0 temp duration, blank part
        Func<Task> banUnknownType = async () => _ = await LiveChatBan.InsertAsync(session, "lc-1", "UC_TROLL", LiveChatBanTypes.Unknown).ConfigureAwait(true);
        _ = await banUnknownType.Should().ThrowAsync<ArgumentOutOfRangeException>();

        Func<Task> banZeroTemp = async () => _ = await LiveChatBan.InsertAsync(session, "lc-1", "UC_TROLL", LiveChatBanTypes.Temporary, 0).ConfigureAwait(true);
        _ = await banZeroTemp.Should().ThrowAsync<ArgumentOutOfRangeException>();

        _ = await LiveChatBan.InsertAsync(session, "lc-1", "UC_TROLL", LiveChatBanTypes.Permanent, part: " ");
        _ = this._fixture.LastRequest.Query["part"].ToString().Should().Be("snippet");

        // SuperChatEvent.GetAsync: blank part
        _ = await SuperChatEvent.GetAsync(session, part: " ");
        _ = this._fixture.LastRequest.Query["part"].ToString().Should().Be("id,snippet");
    }

    #endregion SuperChatEvent
}
