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

using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Microsoft.Extensions.Time.Testing;
using StreamActions.YouTube.LiveChat;
using StreamActions.YouTube.LiveChat.Proto;
using StreamActions.YouTube.Tests.Infrastructure;
using System.Net;
using ApiLiveChatBanTypes = StreamActions.YouTube.Api.LiveChatMessages.Objects.LiveChatBanTypes;
using ApiLiveChatMessageListResponse = StreamActions.YouTube.Api.LiveChatMessages.Objects.LiveChatMessageListResponse;
using ApiLiveChatMessageTypes = StreamActions.YouTube.Api.LiveChatMessages.Objects.LiveChatMessageTypes;
using ApiLiveChatPollStatuses = StreamActions.YouTube.Api.LiveChatMessages.Objects.LiveChatPollStatuses;
using ProtoLiveChatMessage = StreamActions.YouTube.LiveChat.Proto.LiveChatMessage;
using ProtoLiveChatMessageAuthorDetails = StreamActions.YouTube.LiveChat.Proto.LiveChatMessageAuthorDetails;
using ProtoLiveChatMessageListResponse = StreamActions.YouTube.LiveChat.Proto.LiveChatMessageListResponse;
using ProtoLiveChatMessageSnippet = StreamActions.YouTube.LiveChat.Proto.LiveChatMessageSnippet;
using ProtoSuperStickerMetadata = StreamActions.YouTube.LiveChat.Proto.SuperStickerMetadata;

namespace StreamActions.YouTube.Tests.LiveChat;

/// <summary>
/// Kestrel HTTP/2 gRPC + HTTP/1.1 REST fallback integration tests for <see cref="YouTubeLiveChatStreamClient"/>.
/// </summary>
[Collection("YouTubeKestrelCollection")]
public sealed class YouTubeLiveChatStreamClientTests
{
    #region Private Fields

    /// <summary>
    /// Shared Kestrel loopback server fixture.
    /// </summary>
    private readonly YouTubeKestrelServerFixture _fixture;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="YouTubeLiveChatStreamClientTests"/> class.
    /// </summary>
    /// <param name="fixture">The shared Kestrel loopback server fixture.</param>
    public YouTubeLiveChatStreamClientTests(YouTubeKestrelServerFixture fixture)
    {
        this._fixture = fixture;
        this._fixture.Reset();
    }

    #endregion Public Constructors

    #region StreamMessagesAsync

    [Fact]
    [Trait("Member", "StreamMessagesAsync")]
    public async Task StreamMessagesAsyncMapsAllMessageTypesReconnectsWithPageTokenAndStopsOnOfflineAt()
    {
        this._fixture.QueueGrpcHandler(async (request, responseStream, context) => await responseStream.WriteAsync(new ProtoLiveChatMessageListResponse
        {
            NextPageToken = "page-2",
            PageInfo = new PageInfo { TotalResults = 7, ResultsPerPage = 7 },
            ActivePollItem = new ProtoLiveChatMessage
            {
                Id = "poll-active",
                Snippet = new ProtoLiveChatMessageSnippet
                {
                    Type = ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.PollEvent,
                    PollDetails = new LiveChatPollDetails
                    {
                        Status = LiveChatPollDetails.Types.PollStatusWrapper.Types.PollStatus.Active,
                        Metadata = new LiveChatPollDetails.Types.PollMetadata
                        {
                            QuestionText = "Next game?",
                            Options =
                                {
                                    new LiveChatPollDetails.Types.PollMetadata.Types.PollOption { OptionText = "A", Tally = 12 }
                                }
                        }
                    }
                }
            },
            Items =
                {
                    new ProtoLiveChatMessage
                    {
                        Id = "m-text",
                        Snippet = new ProtoLiveChatMessageSnippet
                        {
                            Type = ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.TextMessageEvent,
                            LiveChatId = request.LiveChatId,
                            AuthorChannelId = "UC_CHATTER",
                            PublishedAt = "2026-05-01T12:00:00Z",
                            HasDisplayContent = true,
                            DisplayMessage = "Hello gRPC!",
                            TextMessageDetails = new LiveChatTextMessageDetails { MessageText = "Hello gRPC!" }
                        },
                        AuthorDetails = new ProtoLiveChatMessageAuthorDetails
                        {
                            ChannelId = "UC_CHATTER",
                            ChannelUrl = "https://www.youtube.com/channel/UC_CHATTER",
                            DisplayName = "Chatter",
                            ProfileImageUrl = "https://yt3.ggpht.com/avatar.png",
                            IsVerified = true,
                            IsChatModerator = true
                        }
                    },
                    new ProtoLiveChatMessage
                    {
                        Id = "m-superchat",
                        Snippet = new ProtoLiveChatMessageSnippet
                        {
                            Type = ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.SuperChatEvent,
                            SuperChatDetails = new LiveChatSuperChatDetails
                            {
                                AmountMicros = 2_000_000,
                                Currency = "USD",
                                AmountDisplayString = "$2.00",
                                UserComment = "GG!",
                                Tier = 2
                            }
                        }
                    },
                    new ProtoLiveChatMessage
                    {
                        Id = "m-supersticker",
                        Snippet = new ProtoLiveChatMessageSnippet
                        {
                            Type = ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.SuperStickerEvent,
                            SuperStickerDetails = new LiveChatSuperStickerDetails
                            {
                                AmountMicros = 3_000_000,
                                Currency = "USD",
                                AmountDisplayString = "$3.00",
                                Tier = 2,
                                SuperStickerMetadata = new ProtoSuperStickerMetadata
                                {
                                    StickerId = "st-1",
                                    AltText = "Hype",
                                    AltTextLanguage = "en"
                                }
                            }
                        }
                    },
                    new ProtoLiveChatMessage
                    {
                        Id = "m-newsponsor",
                        Snippet = new ProtoLiveChatMessageSnippet
                        {
                            Type = ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.NewSponsorEvent,
                            NewSponsorDetails = new LiveChatNewSponsorDetails { MemberLevelName = "Silver", IsUpgrade = true }
                        }
                    },
                    new ProtoLiveChatMessage
                    {
                        Id = "m-milestone",
                        Snippet = new ProtoLiveChatMessageSnippet
                        {
                            Type = ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.MemberMilestoneChatEvent,
                            MemberMilestoneChatDetails = new LiveChatMemberMilestoneChatDetails
                            {
                                MemberLevelName = "Gold",
                                MemberMonth = 12,
                                UserComment = "1 year!"
                            }
                        }
                    },
                    new ProtoLiveChatMessage
                    {
                        Id = "m-gifting",
                        Snippet = new ProtoLiveChatMessageSnippet
                        {
                            Type = ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.MembershipGiftingEvent,
                            MembershipGiftingDetails = new LiveChatMembershipGiftingDetails
                            {
                                GiftMembershipsCount = 5,
                                GiftMembershipsLevelName = "Silver"
                            }
                        }
                    },
                    new ProtoLiveChatMessage
                    {
                        Id = "m-giftreceived",
                        Snippet = new ProtoLiveChatMessageSnippet
                        {
                            Type = ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.GiftMembershipReceivedEvent,
                            GiftMembershipReceivedDetails = new LiveChatGiftMembershipReceivedDetails
                            {
                                MemberLevelName = "Silver",
                                GifterChannelId = "UC_GIFTER",
                                AssociatedMembershipGiftingMessageId = "m-gifting"
                            }
                        }
                    }
                }
        }).ConfigureAwait(false));

        this._fixture.QueueGrpcHandler(async (request, responseStream, context) => await responseStream.WriteAsync(new ProtoLiveChatMessageListResponse
        {
            NextPageToken = "page-3",
            OfflineAt = "2026-05-01T12:05:00Z",
            Items =
                {
                    new ProtoLiveChatMessage
                    {
                        Id = "m-ban",
                        Snippet = new ProtoLiveChatMessageSnippet
                        {
                            Type = ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.UserBannedEvent,
                            UserBannedDetails = new LiveChatUserBannedMessageDetails
                            {
                                BanType = LiveChatUserBannedMessageDetails.Types.BanTypeWrapper.Types.BanType.Temporary,
                                BanDurationSeconds = 120,
                                BannedUserDetails = new ChannelProfileDetails { ChannelId = "UC_BANNED", DisplayName = "BannedUser" }
                            }
                        }
                    },
                    new ProtoLiveChatMessage
                    {
                        Id = "m-gift",
                        Snippet = new ProtoLiveChatMessageSnippet
                        {
                            Type = ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.GiftEvent,
                            GiftDetails = new LiveChatGiftDetails
                            {
                                GiftName = "Heart",
                                GiftDuration = Duration.FromTimeSpan(TimeSpan.FromSeconds(5)),
                                JewelsAmount = 100,
                                HasVisualEffect = true,
                                ComboCount = 2
                            }
                        }
                    }
                }
        }).ConfigureAwait(false));

        List<(string Op, int Cost)> quotaLog = [];
        using YouTubeSession session = this._fixture.CreateSession(
            accessToken: "grpc-oauth-token",
            onQuotaConsumed: (op, cost) => quotaLog.Add((op, cost)));

        List<ApiLiveChatMessageListResponse> batches = [];
        await foreach (ApiLiveChatMessageListResponse batch in YouTubeLiveChatStreamClient.StreamMessagesAsync(session, "lc-grpc-1", cancellationToken: TestContext.Current.CancellationToken))
        {
            batches.Add(batch);
        }

        _ = batches.Should().HaveCount(2);
        _ = this._fixture.RecordedGrpcCalls.Should().HaveCount(2);
        _ = this._fixture.RecordedGrpcCalls[0].Headers["authorization"].Should().Be("Bearer grpc-oauth-token");
        _ = this._fixture.RecordedGrpcCalls[0].Request.PageToken.Should().BeEmpty();
        _ = this._fixture.RecordedGrpcCalls[1].Request.PageToken.Should().Be("page-2");

        ApiLiveChatMessageListResponse first = batches[0];
        _ = first.ActivePollItem!.Snippet!.PollDetails!.Status.Should().Be(ApiLiveChatPollStatuses.Active);
        _ = first.Items.Should().HaveCount(7);
        _ = first.Items![0].Snippet!.TextMessageDetails!.MessageText.Should().Be("Hello gRPC!");
        _ = first.Items[0].AuthorDetails!.IsChatModerator.Should().BeTrue();
        _ = first.Items[1].Snippet!.SuperChatDetails!.AmountMicros.Should().Be(2_000_000UL);
        _ = first.Items[2].Snippet!.SuperStickerDetails!.SuperStickerMetadata!.StickerId.Should().Be("st-1");
        _ = first.Items[3].Snippet!.NewSponsorDetails!.IsUpgrade.Should().BeTrue();
        _ = first.Items[4].Snippet!.MemberMilestoneChatDetails!.MemberMonth.Should().Be(12U);
        _ = first.Items[5].Snippet!.MembershipGiftingDetails!.GiftMembershipsCount.Should().Be(5);
        _ = first.Items[6].Snippet!.GiftMembershipReceivedDetails!.GifterChannelId.Should().Be("UC_GIFTER");

        ApiLiveChatMessageListResponse second = batches[1];
        _ = second.OfflineAt.Should().Be(new DateTime(2026, 5, 1, 12, 5, 0, DateTimeKind.Utc));
        _ = second.Items![0].Snippet!.UserBannedDetails!.BanType.Should().Be(ApiLiveChatBanTypes.Temporary);
        _ = second.Items[0].Snippet!.UserBannedDetails!.BanDuration.Should().Be(TimeSpan.FromSeconds(120));
        _ = second.Items[1].Snippet!.GiftDetails!.JewelsAmount.Should().Be(100);
        _ = second.Items[1].Snippet!.GiftDetails!.GiftDuration.Should().Be(TimeSpan.FromSeconds(5));

        _ = quotaLog.Should().Equal(
            ("liveChatMessages.streamList", 5),
            ("liveChatMessages.streamList", 5));
    }

    [Fact]
    [Trait("Member", "StreamMessagesAsync")]
    public async Task StreamMessagesAsyncWithApiKeySendsXGoogApiKeyMetadataAndStopsOnEmptyPageToken()
    {
        this._fixture.QueueGrpcHandler(async (request, responseStream, context) => await responseStream.WriteAsync(new ProtoLiveChatMessageListResponse
        {
            Items =
                {
                    new ProtoLiveChatMessage
                    {
                        Id = "m-api-key",
                        Snippet = new ProtoLiveChatMessageSnippet
                        {
                            Type = ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.TextMessageEvent,
                            TextMessageDetails = new LiveChatTextMessageDetails { MessageText = "API key stream" }
                        }
                    }
                }
        }).ConfigureAwait(false));

        using YouTubeSession session = this._fixture.CreateSession(
            accessToken: null,
            refreshToken: null,
            apiKey: "AIzaGrpcKey999");

        List<ApiLiveChatMessageListResponse> batches = [];
        await foreach (ApiLiveChatMessageListResponse batch in YouTubeLiveChatStreamClient.StreamMessagesAsync(session, "lc-key", cancellationToken: TestContext.Current.CancellationToken))
        {
            batches.Add(batch);
        }

        _ = batches.Should().ContainSingle();
        _ = this._fixture.RecordedGrpcCalls.Should().ContainSingle();
        _ = this._fixture.RecordedGrpcCalls[0].Headers["x-goog-api-key"].Should().Be("AIzaGrpcKey999");
        _ = this._fixture.RecordedGrpcCalls[0].Headers.Should().NotContainKey("authorization");
    }

    [Fact]
    [Trait("Member", "StreamMessagesAsync")]
    public async Task StreamMessagesAsyncTransientGrpcFailureFallsBackToRestAdaptivePollingWithTimeProvider()
    {
        this._fixture.QueueGrpcHandler((request, responseStream, context) =>
            throw new RpcException(new Status(StatusCode.Unavailable, "Simulated gRPC outage")));

        int restCall = 0;
        this._fixture.RegisterHandler("GET", "/liveChat/messages", async context =>
        {
            int call = Interlocked.Increment(ref restCall);
            context.Response.StatusCode = StatusCodes.Status200OK;
            context.Response.ContentType = "application/json";

            if (call == 1)
            {
                await context.Response.WriteAsync(
                    """
                    {
                      "nextPageToken": "rest-p2",
                      "pollingIntervalMillis": 4500,
                      "items": [
                        {
                          "id": "rest-m1",
                          "snippet": { "type": "textMessageEvent", "textMessageDetails": { "messageText": "Fallback 1" } }
                        }
                      ]
                    }
                    """).ConfigureAwait(false);
                return;
            }

            await context.Response.WriteAsync(
                """
                {
                  "nextPageToken": "",
                  "pollingIntervalMillis": 4500,
                  "items": [
                    {
                      "id": "rest-m2",
                      "snippet": { "type": "textMessageEvent", "textMessageDetails": { "messageText": "Fallback 2" } }
                    }
                  ]
                }
                """).ConfigureAwait(false);
        });

        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 8, 1, 0, 0, 0, TimeSpan.Zero));
        List<(string Op, int Cost)> quotaLog = [];
        using YouTubeSession session = this._fixture.CreateSession(
            timeProvider: fakeTime,
            onQuotaConsumed: (op, cost) => quotaLog.Add((op, cost)));

        List<ApiLiveChatMessageListResponse> batches = [];
        await using IAsyncEnumerator<ApiLiveChatMessageListResponse> enumerator =
            YouTubeLiveChatStreamClient.StreamMessagesAsync(session, "lc-fallback", cancellationToken: TestContext.Current.CancellationToken).GetAsyncEnumerator(TestContext.Current.CancellationToken);

        _ = (await enumerator.MoveNextAsync()).Should().BeTrue();
        batches.Add(enumerator.Current);

        ValueTask<bool> secondMoveTask = enumerator.MoveNextAsync();
        fakeTime.Advance(TimeSpan.FromMilliseconds(4500));

        _ = (await secondMoveTask.ConfigureAwait(true)).Should().BeTrue();
        batches.Add(enumerator.Current);

        _ = (await enumerator.MoveNextAsync()).Should().BeFalse();

        _ = batches.Should().HaveCount(2);
        _ = batches[0].Items!.Single().Id.Should().Be("rest-m1");
        _ = batches[1].Items!.Single().Id.Should().Be("rest-m2");
        _ = this._fixture.RecordedRequests[1].Query["pageToken"].ToString().Should().Be("rest-p2");
        _ = quotaLog.Should().Equal(
            ("liveChatMessages.streamList", 5),
            ("liveChatMessages.list", 5),
            ("liveChatMessages.list", 5));
    }

    [Fact]
    [Trait("Member", "StreamMessagesAsync")]
    public async Task StreamMessagesAsyncInvalidParametersThrowsExpectedExceptions()
    {
        using YouTubeSession session = this._fixture.CreateSession();

        Func<Task> blankChatId = async () =>
        {
            await foreach (ApiLiveChatMessageListResponse _ in YouTubeLiveChatStreamClient.StreamMessagesAsync(session, " ").ConfigureAwait(false))
            {
            }
        };
        _ = await blankChatId.Should().ThrowAsync<ArgumentNullException>();

        Func<Task> badProfileSize = async () =>
        {
            await foreach (ApiLiveChatMessageListResponse _ in YouTubeLiveChatStreamClient.StreamMessagesAsync(session, "lc-1", profileImageSize: 800).ConfigureAwait(false))
            {
            }
        };
        _ = await badProfileSize.Should().ThrowAsync<ArgumentOutOfRangeException>();
    }

    [Fact]
    [Trait("Member", "StreamMessagesAsync")]
    public async Task StreamMessagesAsyncWithCustomHttpClientInvokerAndRemainingMessageTypesMapsCleanly()
    {
        this._fixture.QueueGrpcHandler(async (request, responseStream, context) => await responseStream.WriteAsync(new ProtoLiveChatMessageListResponse
        {
            Items =
                {
                    new ProtoLiveChatMessage { Id = "m1", Snippet = new ProtoLiveChatMessageSnippet { Type = ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.Tombstone } },
                    new ProtoLiveChatMessage { Id = "m2", Snippet = new ProtoLiveChatMessageSnippet { Type = ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.FanFundingEvent } },
                    new ProtoLiveChatMessage { Id = "m3", Snippet = new ProtoLiveChatMessageSnippet { Type = ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.ChatEndedEvent } },
                    new ProtoLiveChatMessage { Id = "m4", Snippet = new ProtoLiveChatMessageSnippet { Type = ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.SponsorOnlyModeStartedEvent } },
                    new ProtoLiveChatMessage { Id = "m5", Snippet = new ProtoLiveChatMessageSnippet { Type = ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.SponsorOnlyModeEndedEvent } },
                    new ProtoLiveChatMessage
                    {
                        Id = "m6",
                        Snippet = new ProtoLiveChatMessageSnippet
                        {
                            Type = ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.PollEvent,
                            PollDetails = new LiveChatPollDetails { Status = LiveChatPollDetails.Types.PollStatusWrapper.Types.PollStatus.Closed }
                        }
                    }
                }
        }).ConfigureAwait(false));

        using SocketsHttpHandler socketsHandler = new() { EnableMultipleHttp2Connections = true };
        using HttpMessageInvoker invoker = new(socketsHandler);
        using YouTubeSession session = new()
        {
            Token = new YouTubeToken { AccessToken = "invoker-token" },
            CustomGrpcEndpoint = this._fixture.GrpcBaseUri,
            CustomHttpClient = invoker
        };

        List<ApiLiveChatMessageListResponse> batches = [];
        await foreach (ApiLiveChatMessageListResponse batch in YouTubeLiveChatStreamClient.StreamMessagesAsync(
            session,
            "lc-invoker",
            hl: "en",
            profileImageSize: 64,
            maxResults: 200,
            parts: ["id", "snippet"],
            cancellationToken: TestContext.Current.CancellationToken))
        {
            batches.Add(batch);
        }

        _ = batches.Should().ContainSingle();
        _ = batches[0].Items!.Select(static m => m.Snippet!.Type).Should().Equal(
            ApiLiveChatMessageTypes.Tombstone,
            ApiLiveChatMessageTypes.FanFundingEvent,
            ApiLiveChatMessageTypes.ChatEndedEvent,
            ApiLiveChatMessageTypes.SponsorOnlyModeStartedEvent,
            ApiLiveChatMessageTypes.SponsorOnlyModeEndedEvent,
            ApiLiveChatMessageTypes.PollEvent);
        _ = batches[0].Items![5].Snippet!.PollDetails!.Status.Should().Be(ApiLiveChatPollStatuses.Closed);
    }

    [Fact]
    [Trait("Member", "StreamMessagesAsync")]
    public async Task StreamMessagesAsyncWithHttpClientOverrideAndSparseOrFallbackProtoPayloadsMapsAllBranches()
    {
        this._fixture.QueueGrpcHandler(async (request, responseStream, context) => await responseStream.WriteAsync(new ProtoLiveChatMessageListResponse
        {
            Kind = "youtube#liveChatMessageListResponse",
            Etag = "etag-list",
            PageInfo = new PageInfo(),
            Items =
                {
                    new ProtoLiveChatMessage(),
                    new ProtoLiveChatMessage
                    {
                        Kind = "youtube#liveChatMessage",
                        Etag = "etag-msg",
                        Id = "m-sparse-details",
                        AuthorDetails = new ProtoLiveChatMessageAuthorDetails
                        {
                            ChannelUrl = "http://[invalid",
                            ProfileImageUrl = "http://[invalid",
                            IsChatOwner = true,
                            IsChatSponsor = true
                        },
                        Snippet = new ProtoLiveChatMessageSnippet
                        {
                            PublishedAt = "not-a-timestamp",
                            TextMessageDetails = new LiveChatTextMessageDetails()
                        }
                    },
                    new ProtoLiveChatMessage
                    {
                        Id = "m-invalid-type",
                        AuthorDetails = new ProtoLiveChatMessageAuthorDetails(),
                        Snippet = new ProtoLiveChatMessageSnippet
                        {
                            Type = ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.InvalidType,
                            SuperChatDetails = new LiveChatSuperChatDetails()
                        }
                    },
                    new ProtoLiveChatMessage
                    {
                        Id = "m-empty-author",
                        AuthorDetails = new ProtoLiveChatMessageAuthorDetails(),
                        Snippet = new ProtoLiveChatMessageSnippet
                        {
                            Type = (ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type)999,
                            SuperChatDetails = new LiveChatSuperChatDetails()
                        }
                    },
                    new ProtoLiveChatMessage
                    {
                        Id = "m-ban-perm",
                        Snippet = new ProtoLiveChatMessageSnippet
                        {
                            Type = ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.UserBannedEvent,
                            UserBannedDetails = new LiveChatUserBannedMessageDetails
                            {
                                BanType = LiveChatUserBannedMessageDetails.Types.BanTypeWrapper.Types.BanType.Permanent,
                                BannedUserDetails = new ChannelProfileDetails
                                {
                                    ChannelUrl = "https://www.youtube.com/channel/UC_BANNED",
                                    ProfileImageUrl = "https://yt3.ggpht.com/banned.png"
                                }
                            }
                        }
                    },
                    new ProtoLiveChatMessage
                    {
                        Id = "m-ban-unknown-empty",
                        Snippet = new ProtoLiveChatMessageSnippet
                        {
                            Type = ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.UserBannedEvent,
                            UserBannedDetails = new LiveChatUserBannedMessageDetails()
                        }
                    },
                    new ProtoLiveChatMessage
                    {
                        Id = "m-ban-default-enum",
                        Snippet = new ProtoLiveChatMessageSnippet
                        {
                            Type = ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.UserBannedEvent,
                            UserBannedDetails = new LiveChatUserBannedMessageDetails
                            {
                                BanType = (LiveChatUserBannedMessageDetails.Types.BanTypeWrapper.Types.BanType)999,
                                BannedUserDetails = new ChannelProfileDetails()
                            }
                        }
                    },
                    new ProtoLiveChatMessage
                    {
                        Id = "m-sticker-no-meta",
                        Snippet = new ProtoLiveChatMessageSnippet
                        {
                            Type = ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.SuperStickerEvent,
                            SuperStickerDetails = new LiveChatSuperStickerDetails()
                        }
                    },
                    new ProtoLiveChatMessage
                    {
                        Id = "m-sticker-empty-meta",
                        Snippet = new ProtoLiveChatMessageSnippet
                        {
                            Type = ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.SuperStickerEvent,
                            SuperStickerDetails = new LiveChatSuperStickerDetails
                            {
                                SuperStickerMetadata = new ProtoSuperStickerMetadata()
                            }
                        }
                    },
                    new ProtoLiveChatMessage
                    {
                        Id = "m-newsponsor-empty",
                        Snippet = new ProtoLiveChatMessageSnippet
                        {
                            Type = ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.NewSponsorEvent,
                            NewSponsorDetails = new LiveChatNewSponsorDetails()
                        }
                    },
                    new ProtoLiveChatMessage
                    {
                        Id = "m-milestone-empty",
                        Snippet = new ProtoLiveChatMessageSnippet
                        {
                            Type = ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.MemberMilestoneChatEvent,
                            MemberMilestoneChatDetails = new LiveChatMemberMilestoneChatDetails()
                        }
                    },
                    new ProtoLiveChatMessage
                    {
                        Id = "m-gifting-empty",
                        Snippet = new ProtoLiveChatMessageSnippet
                        {
                            Type = ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.MembershipGiftingEvent,
                            MembershipGiftingDetails = new LiveChatMembershipGiftingDetails()
                        }
                    },
                    new ProtoLiveChatMessage
                    {
                        Id = "m-giftreceived-empty",
                        Snippet = new ProtoLiveChatMessageSnippet
                        {
                            Type = ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.GiftMembershipReceivedEvent,
                            GiftMembershipReceivedDetails = new LiveChatGiftMembershipReceivedDetails()
                        }
                    },
                    new ProtoLiveChatMessage
                    {
                        Id = "m-poll-empty",
                        Snippet = new ProtoLiveChatMessageSnippet
                        {
                            Type = ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.PollEvent,
                            PollDetails = new LiveChatPollDetails()
                        }
                    },
                    new ProtoLiveChatMessage
                    {
                        Id = "m-poll-proto-unknown-status",
                        Snippet = new ProtoLiveChatMessageSnippet
                        {
                            Type = ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.PollEvent,
                            PollDetails = new LiveChatPollDetails
                            {
                                Status = LiveChatPollDetails.Types.PollStatusWrapper.Types.PollStatus.Unknown
                            }
                        }
                    },
                    new ProtoLiveChatMessage
                    {
                        Id = "m-poll-unknown-status-empty-opt",
                        Snippet = new ProtoLiveChatMessageSnippet
                        {
                            Type = ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.PollEvent,
                            PollDetails = new LiveChatPollDetails
                            {
                                Status = (LiveChatPollDetails.Types.PollStatusWrapper.Types.PollStatus)999,
                                Metadata = new LiveChatPollDetails.Types.PollMetadata
                                {
                                    Options = { new LiveChatPollDetails.Types.PollMetadata.Types.PollOption() }
                                }
                            }
                        }
                    },
                    new ProtoLiveChatMessage
                    {
                        Id = "m-gift-empty",
                        Snippet = new ProtoLiveChatMessageSnippet
                        {
                            Type = ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.GiftEvent,
                            GiftDetails = new LiveChatGiftDetails { GiftUrl = "https://yt.example/gift.png" }
                        }
                    },
                    new ProtoLiveChatMessage
                    {
                        Id = "m-gift-no-url",
                        Snippet = new ProtoLiveChatMessageSnippet
                        {
                            Type = ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.GiftEvent,
                            GiftDetails = new LiveChatGiftDetails()
                        }
                    }
                }
        }).ConfigureAwait(false));

        using SocketsHttpHandler socketsHandler = new() { EnableMultipleHttp2Connections = true };
        using HttpClient customHttpClient = new(socketsHandler)
        {
            DefaultRequestVersion = HttpVersion.Version20,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact
        };
        using YouTubeSession session = new()
        {
            Token = new YouTubeToken { AccessToken = "httpclient-token" },
            CustomGrpcEndpoint = this._fixture.GrpcBaseUri,
            CustomHttpClient = customHttpClient
        };

        List<ApiLiveChatMessageListResponse> batches = [];
        await foreach (ApiLiveChatMessageListResponse batch in YouTubeLiveChatStreamClient.StreamMessagesAsync(
            session,
            "lc-sparse",
            pageToken: "initial-page",
            parts: ["  "],
            cancellationToken: TestContext.Current.CancellationToken))
        {
            batches.Add(batch);
        }

        _ = batches.Should().ContainSingle();
        ApiLiveChatMessageListResponse response = batches[0];
        _ = response.Kind.Should().Be("youtube#liveChatMessageListResponse");
        _ = response.ETag.Should().Be("etag-list");
        _ = response.PageInfo!.TotalResults.Should().BeNull();
        _ = response.Items.Should().HaveCount(18);
        _ = response.Items![1].AuthorDetails!.IsChatOwner.Should().BeTrue();
        _ = response.Items[1].AuthorDetails!.IsChatSponsor.Should().BeTrue();
        _ = response.Items[1].AuthorDetails!.ChannelUrl.Should().BeNull();
        _ = response.Items[1].Snippet!.PublishedAt.Should().BeNull();
        _ = response.Items[2].Snippet!.Type.Should().Be(ApiLiveChatMessageTypes.Unknown);
        _ = response.Items[3].Snippet!.Type.Should().Be(ApiLiveChatMessageTypes.Unknown);
        _ = response.Items[4].Snippet!.UserBannedDetails!.BanType.Should().Be(ApiLiveChatBanTypes.Permanent);
        _ = response.Items[4].Snippet!.UserBannedDetails!.BannedUserDetails!.ChannelUrl.Should().Be(new Uri("https://www.youtube.com/channel/UC_BANNED"));
        _ = response.Items[6].Snippet!.UserBannedDetails!.BanType.Should().Be(ApiLiveChatBanTypes.Unknown);
        _ = response.Items[14].Snippet!.PollDetails!.Status.Should().Be(ApiLiveChatPollStatuses.Unknown);
        _ = response.Items[15].Snippet!.PollDetails!.Status.Should().Be(ApiLiveChatPollStatuses.Unknown);
        _ = response.Items[16].Snippet!.GiftDetails!.GiftUrl.Should().Be(new Uri("https://yt.example/gift.png"));
        _ = this._fixture.RecordedGrpcCalls[0].Request.Part.Should().Equal("id", "snippet", "authorDetails");
        _ = this._fixture.RecordedGrpcCalls[0].Request.PageToken.Should().Be("initial-page");
    }

    [Theory]
    [Trait("Member", "StreamMessagesAsync")]
    [InlineData(StatusCode.Internal)]
    [InlineData(StatusCode.Unknown)]
    [InlineData(StatusCode.DeadlineExceeded)]
    [InlineData(StatusCode.Aborted)]
    [InlineData(StatusCode.ResourceExhausted)]
    public async Task StreamMessagesAsyncTransientGrpcStatusCodesEngageRestFallbackAndStopOnOfflineOrErrorOrNull(StatusCode transientStatus)
    {
        this._fixture.QueueGrpcHandler((request, responseStream, context) =>
            throw new RpcException(new Status(transientStatus, "Transient gRPC error")));
        this._fixture.RegisterRawResponse(
            "GET",
            "/liveChat/messages",
            """{"offlineAt":"2026-05-01T12:10:00Z","nextPageToken":"ignored","items":[]}""");

        using YouTubeSession session = this._fixture.CreateSession();
        List<ApiLiveChatMessageListResponse> batches = [];
        await foreach (ApiLiveChatMessageListResponse batch in YouTubeLiveChatStreamClient.StreamMessagesAsync(session, "lc-offline", cancellationToken: TestContext.Current.CancellationToken))
        {
            batches.Add(batch);
        }

        _ = batches.Should().ContainSingle();
        _ = batches[0].OfflineAt.Should().NotBeNull();
    }

    [Fact]
    [Trait("Member", "StreamMessagesAsync")]
    public async Task StreamMessagesAsyncRestFallbackHandlesHttpRequestExceptionNullResponseErrorResponseDefaultDelayAndCancellation()
    {
        // 1. HttpRequestException from gRPC transport -> REST fallback returns 403 error -> stops after yielding error
        this._fixture.RegisterRawResponse(
            "GET",
            "/liveChat/messages",
            """{"error":{"code":403,"message":"Chat ended"}}""",
            statusCode: StatusCodes.Status403Forbidden);

        using GrpcFailRestPassHandler grpcFailHandler = new(this._fixture.RestBaseUri);
        using HttpClient splitClient = new(grpcFailHandler);
        using YouTubeSession splitSession = new()
        {
            Token = new YouTubeToken { AccessToken = "tok" },
            CustomBaseUri = this._fixture.RestBaseUri,
            CustomGrpcEndpoint = this._fixture.GrpcBaseUri,
            CustomHttpClient = splitClient
        };

        List<ApiLiveChatMessageListResponse> errorBatches = [];
        await foreach (ApiLiveChatMessageListResponse batch in YouTubeLiveChatStreamClient.StreamMessagesAsync(splitSession, "lc-err", cancellationToken: TestContext.Current.CancellationToken))
        {
            errorBatches.Add(batch);
        }

        _ = errorBatches.Should().ContainSingle();
        _ = errorBatches[0].IsSuccessStatusCode.Should().BeFalse();

        // 2. REST fallback returning literal "null" body -> yields empty response without NextPageToken and breaks cleanly
        this._fixture.QueueGrpcHandler((request, responseStream, context) =>
            throw new RpcException(new Status(StatusCode.Unavailable, "Down")));
        this._fixture.RegisterRawResponse("GET", "/liveChat/messages", "null");
        using YouTubeSession nullRestSession = this._fixture.CreateSession();
        List<ApiLiveChatMessageListResponse> nullBatches = [];
        await foreach (ApiLiveChatMessageListResponse batch in YouTubeLiveChatStreamClient.StreamMessagesAsync(nullRestSession, "lc-null", cancellationToken: TestContext.Current.CancellationToken))
        {
            nullBatches.Add(batch);
        }

        _ = nullBatches.Should().ContainSingle().Which.NextPageToken.Should().BeNull();

        // 3. REST fallback with missing pollingIntervalMillis (defaults to 5000ms) + cancellation during delay
        this._fixture.QueueGrpcHandler((request, responseStream, context) =>
            throw new RpcException(new Status(StatusCode.Unavailable, "Down")));
        this._fixture.RegisterRawResponse("GET", "/liveChat/messages", """{"nextPageToken":"p2","items":[]}""");

        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 8, 1, 0, 0, 0, TimeSpan.Zero));
        using YouTubeSession delaySession = this._fixture.CreateSession(timeProvider: fakeTime);
        using CancellationTokenSource cts = new();
        await using IAsyncEnumerator<ApiLiveChatMessageListResponse> enumerator =
            YouTubeLiveChatStreamClient.StreamMessagesAsync(delaySession, "lc-delay", cancellationToken: cts.Token).GetAsyncEnumerator(cts.Token);

        _ = (await enumerator.MoveNextAsync()).Should().BeTrue();
        ValueTask<bool> delayedMove = enumerator.MoveNextAsync();
        await cts.CancelAsync();
        Func<Task> cancelledAct = async () => _ = await delayedMove.ConfigureAwait(true);
        _ = await cancelledAct.Should().ThrowAsync<OperationCanceledException>();

        // 4. Non-transient RpcException propagates out
        this._fixture.QueueGrpcHandler((request, responseStream, context) =>
            throw new RpcException(new Status(StatusCode.PermissionDenied, "Denied")));
        Func<Task> nonTransientAct = async () =>
        {
            await foreach (ApiLiveChatMessageListResponse _ in YouTubeLiveChatStreamClient.StreamMessagesAsync(nullRestSession, "lc-denied").ConfigureAwait(false))
            {
            }
        };
        _ = await nonTransientAct.Should().ThrowAsync<RpcException>();

        // 5. Pre-cancelled token exits immediately without invoking gRPC
        using CancellationTokenSource preCancelled = new();
        await preCancelled.CancelAsync();
        List<ApiLiveChatMessageListResponse> cancelledBatches = [];
        await foreach (ApiLiveChatMessageListResponse batch in YouTubeLiveChatStreamClient.StreamMessagesAsync(nullRestSession, "lc-pre-cancel", cancellationToken: preCancelled.Token))
        {
            cancelledBatches.Add(batch);
        }

        _ = cancelledBatches.Should().BeEmpty();
    }

    #endregion StreamMessagesAsync

    #region Private Nested Types

    /// <summary>
    /// Stub HTTP handler that fails gRPC requests with <see cref="HttpRequestException"/> while forwarding REST fallback requests over a real handler.
    /// </summary>
    /// <param name="restBaseUri">The loopback REST base URI used to distinguish REST requests from gRPC requests.</param>
    private sealed class GrpcFailRestPassHandler(Uri restBaseUri) : HttpMessageHandler
    {
        /// <summary>
        /// Inner handler used for forwarding REST fallback requests.
        /// </summary>
        private readonly SocketsHttpHandler _inner = new();

        /// <inheritdoc/>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri is not null && request.RequestUri.Port == restBaseUri.Port)
            {
                using HttpMessageInvoker invoker = new(this._inner, disposeHandler: false);
                return invoker.SendAsync(request, cancellationToken);
            }

            throw new HttpRequestException("Simulated gRPC HTTP transport failure");
        }

        /// <inheritdoc/>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                this._inner.Dispose();
            }

            base.Dispose(disposing);
        }
    }

    #endregion Private Nested Types
}
