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

using Grpc.Core;
using Grpc.Net.Client;
using StreamActions.Common.Attributes;
using StreamActions.YouTube.Api;
using StreamActions.YouTube.Api.Common;
using StreamActions.YouTube.Api.LiveChatMessages.Objects;
using StreamActions.YouTube.LiveChat.Proto;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using ApiLiveChatMessage = StreamActions.YouTube.Api.LiveChatMessages.LiveChatMessage;
using ApiLiveChatMessageAuthorDetails = StreamActions.YouTube.Api.LiveChatMessages.Objects.LiveChatMessageAuthorDetails;
using ApiLiveChatMessageListResponse = StreamActions.YouTube.Api.LiveChatMessages.Objects.LiveChatMessageListResponse;
using ApiLiveChatMessageSnippet = StreamActions.YouTube.Api.LiveChatMessages.Objects.LiveChatMessageSnippet;
using ProtoLiveChatMessage = StreamActions.YouTube.LiveChat.Proto.LiveChatMessage;
using ProtoLiveChatMessageAuthorDetails = StreamActions.YouTube.LiveChat.Proto.LiveChatMessageAuthorDetails;
using ProtoLiveChatMessageListResponse = StreamActions.YouTube.LiveChat.Proto.LiveChatMessageListResponse;
using ProtoLiveChatMessageSnippet = StreamActions.YouTube.LiveChat.Proto.LiveChatMessageSnippet;

namespace StreamActions.YouTube.LiveChat;

/// <summary>
/// Streams YouTube live chat messages over gRPC <c>V3DataLiveChatMessageService.StreamList</c>, automatically reconnecting with <c>nextPageToken</c> and falling back to adaptive REST polling on transient gRPC transport errors.
/// </summary>
[DocParser("YouTube Live Chat gRPC Streaming", 280, "https://developers.google.com/youtube/data/live/streaming-live-chat", "youtube/YouTubeStreamingChatParser")]
public static class YouTubeLiveChatStreamClient
{
    #region Public Methods

    /// <summary>
    /// Streams live chat message batches for <paramref name="liveChatId"/> over server-streaming gRPC, falling back to adaptive REST <see cref="ApiLiveChatMessage.GetAsync"/> polling on transient gRPC transport errors.
    /// </summary>
    /// <param name="session">The <see cref="YouTubeSession"/> providing credentials, custom endpoints, <see cref="TimeProvider"/>, and quota callbacks.</param>
    /// <param name="liveChatId">The YouTube live chat ID to stream.</param>
    /// <param name="pageToken">Optional initial pagination cursor.</param>
    /// <param name="hl">Optional BCP-47 localization language for system messages.</param>
    /// <param name="profileImageSize">Optional square avatar pixel dimension (16 to 720).</param>
    /// <param name="maxResults">Optional maximum results hint (used by REST fallback when polling).</param>
    /// <param name="parts">Optional protobuf resource parts to request. Defaults to <c>id</c>, <c>snippet</c>, and <c>authorDetails</c>.</param>
    /// <param name="cancellationToken">Optional cancellation token combined with <see cref="YouTubeSession.CancellationToken"/>.</param>
    /// <returns>An asynchronous sequence of <see cref="ApiLiveChatMessageListResponse"/> pages.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>, or <paramref name="liveChatId"/> is <see langword="null"/> or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="profileImageSize"/> is outside 16..720.</exception>
    /// <exception cref="InvalidOperationException">Neither an API key nor a valid OAuth token is present on <paramref name="session"/>.</exception>
    public static async IAsyncEnumerable<ApiLiveChatMessageListResponse> StreamMessagesAsync(
        YouTubeSession session,
        string liveChatId,
        string? pageToken = null,
        string? hl = null,
        uint? profileImageSize = null,
        int? maxResults = null,
        IEnumerable<string>? parts = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);

        if (string.IsNullOrWhiteSpace(liveChatId))
        {
            throw new ArgumentNullException(nameof(liveChatId));
        }

        if (profileImageSize is < 16 or > 720)
        {
            throw new ArgumentOutOfRangeException(nameof(profileImageSize), profileImageSize, "profileImageSize must be between 16 and 720.");
        }

        session.RequireApiKeyOrUserToken();

        using CancellationTokenSource linkedCts = CancellationTokenSource.CreateLinkedTokenSource(session.CancellationToken, cancellationToken);
        CancellationToken effectiveToken = linkedCts.Token;

        string[] requestedParts = parts is not null
            ? [.. parts.Where(static p => !string.IsNullOrWhiteSpace(p))]
            : [];

        if (requestedParts.Length == 0)
        {
            requestedParts = ["id", "snippet", "authorDetails"];
        }

        Uri grpcEndpoint = session.CustomGrpcEndpoint ?? new Uri(YouTubeApi.DefaultGrpcEndpoint);
        string? currentPageToken = pageToken;
        bool useRestFallback = false;

        using GrpcChannel channel = CreateGrpcChannel(grpcEndpoint, session);
        V3DataLiveChatMessageService.V3DataLiveChatMessageServiceClient client = new(channel);

        while (!effectiveToken.IsCancellationRequested && !useRestFallback)
        {
            LiveChatMessageListRequest request = new()
            {
                LiveChatId = liveChatId
            };

            request.Part.AddRange(requestedParts);

            if (!string.IsNullOrWhiteSpace(currentPageToken))
            {
                request.PageToken = currentPageToken;
            }

            if (!string.IsNullOrWhiteSpace(hl))
            {
                request.Hl = hl;
            }

            if (profileImageSize.HasValue)
            {
                request.ProfileImageSize = profileImageSize.Value;
            }

            if (maxResults.HasValue)
            {
                request.MaxResults = (uint)Math.Max(maxResults.Value, 0);
            }

            Metadata headers = BuildAuthMetadata(session);
            session.OnQuotaConsumed?.Invoke("liveChatMessages.streamList", YouTubeQuotaCosts.LiveChatMessagesStreamList);

            using AsyncServerStreamingCall<ProtoLiveChatMessageListResponse> call = client.StreamList(
                request,
                headers,
                cancellationToken: effectiveToken);

            bool wentOffline = false;
            bool streamFailed = false;
            List<ApiLiveChatMessageListResponse> bufferedResponses = [];

            // Enumerate responses outside try/catch around yield return by yielding directly per MoveNext.
            while (true)
            {
                bool hasNext;
                try
                {
                    hasNext = await call.ResponseStream.MoveNext(effectiveToken).ConfigureAwait(false);
                }
                catch (RpcException ex) when (IsTransientGrpcError(ex, effectiveToken))
                {
                    useRestFallback = true;
                    streamFailed = true;
                    break;
                }
                catch (HttpRequestException) when (!effectiveToken.IsCancellationRequested)
                {
                    useRestFallback = true;
                    streamFailed = true;
                    break;
                }

                if (!hasNext)
                {
                    break;
                }

                ApiLiveChatMessageListResponse mapped = MapResponse(call.ResponseStream.Current);
                currentPageToken = mapped.NextPageToken;
                wentOffline = mapped.OfflineAt.HasValue;
                bufferedResponses.Add(mapped);

                // Yield immediately by flushing single item so callers receive real-time events.
                foreach (ApiLiveChatMessageListResponse item in bufferedResponses)
                {
                    yield return item;
                }

                bufferedResponses.Clear();

                if (wentOffline)
                {
                    break;
                }
            }

            if (streamFailed)
            {
                break;
            }

            if (wentOffline || string.IsNullOrEmpty(currentPageToken))
            {
                yield break;
            }
        }

        if (useRestFallback)
        {
            string restPart = string.Join(',', requestedParts);
            int? restProfileSize = profileImageSize.HasValue ? (int)profileImageSize.Value : null;

            while (!effectiveToken.IsCancellationRequested)
            {
                ApiLiveChatMessageListResponse? restResponse = await ApiLiveChatMessage.GetAsync(
                    session,
                    liveChatId,
                    part: restPart,
                    hl: hl,
                    profileImageSize: restProfileSize,
                    maxResults: maxResults,
                    pageToken: currentPageToken).ConfigureAwait(false);

                if (restResponse is null)
                {
                    yield break;
                }

                yield return restResponse;

                if (!restResponse.IsSuccessStatusCode || restResponse.OfflineAt.HasValue || string.IsNullOrEmpty(restResponse.NextPageToken))
                {
                    yield break;
                }

                currentPageToken = restResponse.NextPageToken;
                long delayMs = Math.Max(restResponse.PollingIntervalMillis ?? 5000, 1);
                await Task.Delay(TimeSpan.FromMilliseconds(delayMs), session.TimeProvider, effectiveToken).ConfigureAwait(false);
            }
        }
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Builds gRPC call metadata containing either an OAuth Bearer token or API key header.
    /// </summary>
    /// <param name="session">The active <see cref="YouTubeSession"/>.</param>
    /// <returns>A populated <see cref="Metadata"/> header collection.</returns>
    private static Metadata BuildAuthMetadata(YouTubeSession session)
    {
        Metadata metadata = [];

        if (session.Token is not null && session.Token != YouTubeToken.Empty && !string.IsNullOrWhiteSpace(session.Token.AccessToken))
        {
            metadata.Add("authorization", "Bearer " + session.Token.AccessToken);
        }
        else if (!string.IsNullOrWhiteSpace(session.ApiKey))
        {
            metadata.Add("x-goog-api-key", session.ApiKey);
        }

        return metadata;
    }

    /// <summary>
    /// Creates a <see cref="GrpcChannel"/> targeting <paramref name="endpoint"/>, honoring <see cref="YouTubeSession.CustomHttpClient"/> when configured.
    /// </summary>
    /// <param name="endpoint">The gRPC server endpoint URI.</param>
    /// <param name="session">The active <see cref="YouTubeSession"/>.</param>
    /// <returns>A configured <see cref="GrpcChannel"/>.</returns>
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "GrpcChannel owns and disposes the HttpClient/handler when DisposeHttpClient is true.")]
    private static GrpcChannel CreateGrpcChannel(Uri endpoint, YouTubeSession session)
    {
        GrpcChannelOptions options = new();

        if (session.CustomHttpClient is HttpClient customHttpClient)
        {
            options.HttpClient = customHttpClient;
            options.DisposeHttpClient = false;
        }
        else if (session.CustomHttpClient is not null)
        {
            options.HttpHandler = new InvokerAdapterHandler(session.CustomHttpClient);
            options.DisposeHttpClient = true;
        }
        else
        {
            SocketsHttpHandler socketsHandler = new()
            {
                PooledConnectionLifetime = TimeSpan.FromMinutes(2),
                EnableMultipleHttp2Connections = true
            };

            HttpClient defaultClient = new(socketsHandler, disposeHandler: true)
            {
                DefaultRequestVersion = HttpVersion.Version20,
                DefaultVersionPolicy = string.Equals(endpoint.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                    ? HttpVersionPolicy.RequestVersionExact
                    : HttpVersionPolicy.RequestVersionOrHigher
            };

            options.HttpClient = defaultClient;
            options.DisposeHttpClient = true;
        }

        return GrpcChannel.ForAddress(endpoint, options);
    }

    /// <summary>
    /// Determines whether an <see cref="RpcException"/> represents a transient transport or server error that warrants REST fallback.
    /// </summary>
    /// <param name="exception">The caught <see cref="RpcException"/>.</param>
    /// <param name="cancellationToken">The effective cancellation token.</param>
    /// <returns><see langword="true"/> if REST fallback should be engaged; otherwise, <see langword="false"/>.</returns>
    private static bool IsTransientGrpcError(RpcException exception, CancellationToken cancellationToken) => !cancellationToken.IsCancellationRequested && exception.StatusCode is StatusCode.Unavailable
            or StatusCode.Internal
            or StatusCode.Unknown
            or StatusCode.DeadlineExceeded
            or StatusCode.Aborted
            or StatusCode.ResourceExhausted;

    /// <summary>
    /// Maps a protobuf <see cref="ProtoLiveChatMessageListResponse"/> to the public REST/streaming <see cref="ApiLiveChatMessageListResponse"/> model.
    /// </summary>
    /// <param name="proto">The protobuf response message.</param>
    /// <returns>The mapped <see cref="ApiLiveChatMessageListResponse"/>.</returns>
    private static ApiLiveChatMessageListResponse MapResponse(ProtoLiveChatMessageListResponse proto)
    {
        List<ApiLiveChatMessage> items = new(proto.Items.Count);
        foreach (ProtoLiveChatMessage item in proto.Items)
        {
            items.Add(MapMessage(item));
        }

        return new ApiLiveChatMessageListResponse
        {
            Status = HttpStatusCode.OK,
            Kind = proto.HasKind ? proto.Kind : null,
            ETag = proto.HasEtag ? proto.Etag : null,
            OfflineAt = proto.HasOfflineAt ? ParseIso8601Timestamp(proto.OfflineAt) : null,
            NextPageToken = proto.HasNextPageToken ? proto.NextPageToken : null,
            PageInfo = proto.PageInfo is not null
                ? new YouTubePageInfo
                {
                    TotalResults = proto.PageInfo.HasTotalResults ? proto.PageInfo.TotalResults : null,
                    ResultsPerPage = proto.PageInfo.HasResultsPerPage ? proto.PageInfo.ResultsPerPage : null
                }
                : null,
            Items = items,
            ActivePollItem = proto.ActivePollItem is not null ? MapMessage(proto.ActivePollItem) : null
        };
    }

    /// <summary>
    /// Maps a protobuf <see cref="ProtoLiveChatMessage"/> to <see cref="ApiLiveChatMessage"/>.
    /// </summary>
    /// <param name="proto">The protobuf message.</param>
    /// <returns>The mapped <see cref="ApiLiveChatMessage"/>.</returns>
    private static ApiLiveChatMessage MapMessage(ProtoLiveChatMessage proto) => new()
    {
        Status = HttpStatusCode.OK,
        Kind = proto.HasKind ? proto.Kind : null,
        ETag = proto.HasEtag ? proto.Etag : null,
        Id = proto.HasId ? proto.Id : null,
        Snippet = proto.Snippet is not null ? MapSnippet(proto.Snippet) : null,
        AuthorDetails = proto.AuthorDetails is not null ? MapAuthorDetails(proto.AuthorDetails) : null
    };

    /// <summary>
    /// Maps protobuf author details to <see cref="ApiLiveChatMessageAuthorDetails"/>.
    /// </summary>
    /// <param name="proto">The protobuf author details.</param>
    /// <returns>The mapped <see cref="ApiLiveChatMessageAuthorDetails"/>.</returns>
    private static ApiLiveChatMessageAuthorDetails MapAuthorDetails(ProtoLiveChatMessageAuthorDetails proto) => new()
    {
        ChannelId = proto.HasChannelId ? proto.ChannelId : null,
        ChannelUrl = proto.HasChannelUrl ? ParseUri(proto.ChannelUrl) : null,
        DisplayName = proto.HasDisplayName ? proto.DisplayName : null,
        ProfileImageUrl = proto.HasProfileImageUrl ? ParseUri(proto.ProfileImageUrl) : null,
        IsVerified = proto.HasIsVerified ? proto.IsVerified : null,
        IsChatOwner = proto.HasIsChatOwner ? proto.IsChatOwner : null,
        IsChatSponsor = proto.HasIsChatSponsor ? proto.IsChatSponsor : null,
        IsChatModerator = proto.HasIsChatModerator ? proto.IsChatModerator : null
    };

    /// <summary>
    /// Maps a protobuf message snippet and its <c>oneof displayed_content</c> payload to <see cref="ApiLiveChatMessageSnippet"/>.
    /// </summary>
    /// <param name="proto">The protobuf snippet.</param>
    /// <returns>The mapped <see cref="ApiLiveChatMessageSnippet"/>.</returns>
    private static ApiLiveChatMessageSnippet MapSnippet(ProtoLiveChatMessageSnippet proto)
    {
        LiveChatMessageTypes? messageType = proto.HasType ? MapMessageType(proto.Type) : null;

        return new ApiLiveChatMessageSnippet
        {
            Type = messageType,
            LiveChatId = proto.HasLiveChatId ? proto.LiveChatId : null,
            AuthorChannelId = proto.HasAuthorChannelId ? proto.AuthorChannelId : null,
            PublishedAt = proto.HasPublishedAt ? ParseIso8601Timestamp(proto.PublishedAt) : null,
            HasDisplayContent = proto.HasHasDisplayContent ? proto.HasDisplayContent : null,
            DisplayMessage = proto.HasDisplayMessage ? proto.DisplayMessage : null,
            TextMessageDetails = proto.DisplayedContentCase == ProtoLiveChatMessageSnippet.DisplayedContentOneofCase.TextMessageDetails && proto.TextMessageDetails is not null
                ? new Api.LiveChatMessages.Objects.LiveChatTextMessageDetails
                {
                    MessageText = proto.TextMessageDetails.HasMessageText ? proto.TextMessageDetails.MessageText : null
                }
                : null,
            UserBannedDetails = proto.DisplayedContentCase == ProtoLiveChatMessageSnippet.DisplayedContentOneofCase.UserBannedDetails && proto.UserBannedDetails is not null
                ? new LiveChatUserBannedDetails
                {
                    BanType = proto.UserBannedDetails.HasBanType
                        ? proto.UserBannedDetails.BanType switch
                        {
                            LiveChatUserBannedMessageDetails.Types.BanTypeWrapper.Types.BanType.Permanent => LiveChatBanTypes.Permanent,
                            LiveChatUserBannedMessageDetails.Types.BanTypeWrapper.Types.BanType.Temporary => LiveChatBanTypes.Temporary,
                            _ => LiveChatBanTypes.Unknown
                        }
                        : null,
                    BanDurationSeconds = proto.UserBannedDetails.HasBanDurationSeconds ? proto.UserBannedDetails.BanDurationSeconds : null,
                    BannedUserDetails = proto.UserBannedDetails.BannedUserDetails is not null
                        ? MapChannelProfile(proto.UserBannedDetails.BannedUserDetails)
                        : null
                }
                : null,
            SuperChatDetails = proto.DisplayedContentCase == ProtoLiveChatMessageSnippet.DisplayedContentOneofCase.SuperChatDetails && proto.SuperChatDetails is not null
                ? new Api.LiveChatMessages.Objects.LiveChatSuperChatDetails
                {
                    AmountMicros = proto.SuperChatDetails.HasAmountMicros ? proto.SuperChatDetails.AmountMicros : null,
                    Currency = proto.SuperChatDetails.HasCurrency ? proto.SuperChatDetails.Currency : null,
                    AmountDisplayString = proto.SuperChatDetails.HasAmountDisplayString ? proto.SuperChatDetails.AmountDisplayString : null,
                    UserComment = proto.SuperChatDetails.HasUserComment ? proto.SuperChatDetails.UserComment : null,
                    Tier = proto.SuperChatDetails.HasTier ? proto.SuperChatDetails.Tier : null
                }
                : null,
            SuperStickerDetails = proto.DisplayedContentCase == ProtoLiveChatMessageSnippet.DisplayedContentOneofCase.SuperStickerDetails && proto.SuperStickerDetails is not null
                ? new Api.LiveChatMessages.Objects.LiveChatSuperStickerDetails
                {
                    AmountMicros = proto.SuperStickerDetails.HasAmountMicros ? proto.SuperStickerDetails.AmountMicros : null,
                    Currency = proto.SuperStickerDetails.HasCurrency ? proto.SuperStickerDetails.Currency : null,
                    AmountDisplayString = proto.SuperStickerDetails.HasAmountDisplayString ? proto.SuperStickerDetails.AmountDisplayString : null,
                    Tier = proto.SuperStickerDetails.HasTier ? proto.SuperStickerDetails.Tier : null,
                    SuperStickerMetadata = proto.SuperStickerDetails.SuperStickerMetadata is not null
                        ? new Api.Common.SuperStickerMetadata
                        {
                            StickerId = proto.SuperStickerDetails.SuperStickerMetadata.HasStickerId ? proto.SuperStickerDetails.SuperStickerMetadata.StickerId : null,
                            AltText = proto.SuperStickerDetails.SuperStickerMetadata.HasAltText ? proto.SuperStickerDetails.SuperStickerMetadata.AltText : null,
                            AltTextLanguage = proto.SuperStickerDetails.SuperStickerMetadata.HasAltTextLanguage ? proto.SuperStickerDetails.SuperStickerMetadata.AltTextLanguage : null
                        }
                        : null
                }
                : null,
            NewSponsorDetails = proto.DisplayedContentCase == ProtoLiveChatMessageSnippet.DisplayedContentOneofCase.NewSponsorDetails && proto.NewSponsorDetails is not null
                ? new Api.LiveChatMessages.Objects.LiveChatNewSponsorDetails
                {
                    MemberLevelName = proto.NewSponsorDetails.HasMemberLevelName ? proto.NewSponsorDetails.MemberLevelName : null,
                    IsUpgrade = proto.NewSponsorDetails.HasIsUpgrade ? proto.NewSponsorDetails.IsUpgrade : null
                }
                : null,
            MemberMilestoneChatDetails = proto.DisplayedContentCase == ProtoLiveChatMessageSnippet.DisplayedContentOneofCase.MemberMilestoneChatDetails && proto.MemberMilestoneChatDetails is not null
                ? new Api.LiveChatMessages.Objects.LiveChatMemberMilestoneChatDetails
                {
                    MemberLevelName = proto.MemberMilestoneChatDetails.HasMemberLevelName ? proto.MemberMilestoneChatDetails.MemberLevelName : null,
                    MemberMonth = proto.MemberMilestoneChatDetails.HasMemberMonth ? proto.MemberMilestoneChatDetails.MemberMonth : null,
                    UserComment = proto.MemberMilestoneChatDetails.HasUserComment ? proto.MemberMilestoneChatDetails.UserComment : null
                }
                : null,
            MembershipGiftingDetails = proto.DisplayedContentCase == ProtoLiveChatMessageSnippet.DisplayedContentOneofCase.MembershipGiftingDetails && proto.MembershipGiftingDetails is not null
                ? new Api.LiveChatMessages.Objects.LiveChatMembershipGiftingDetails
                {
                    GiftMembershipsCount = proto.MembershipGiftingDetails.HasGiftMembershipsCount ? proto.MembershipGiftingDetails.GiftMembershipsCount : null,
                    GiftMembershipsLevelName = proto.MembershipGiftingDetails.HasGiftMembershipsLevelName ? proto.MembershipGiftingDetails.GiftMembershipsLevelName : null
                }
                : null,
            GiftMembershipReceivedDetails = proto.DisplayedContentCase == ProtoLiveChatMessageSnippet.DisplayedContentOneofCase.GiftMembershipReceivedDetails && proto.GiftMembershipReceivedDetails is not null
                ? new Api.LiveChatMessages.Objects.LiveChatGiftMembershipReceivedDetails
                {
                    MemberLevelName = proto.GiftMembershipReceivedDetails.HasMemberLevelName ? proto.GiftMembershipReceivedDetails.MemberLevelName : null,
                    GifterChannelId = proto.GiftMembershipReceivedDetails.HasGifterChannelId ? proto.GiftMembershipReceivedDetails.GifterChannelId : null,
                    AssociatedMembershipGiftingMessageId = proto.GiftMembershipReceivedDetails.HasAssociatedMembershipGiftingMessageId ? proto.GiftMembershipReceivedDetails.AssociatedMembershipGiftingMessageId : null
                }
                : null,
            PollDetails = proto.DisplayedContentCase == ProtoLiveChatMessageSnippet.DisplayedContentOneofCase.PollDetails && proto.PollDetails is not null
                ? MapPollDetails(proto.PollDetails)
                : null,
            GiftDetails = proto.DisplayedContentCase == ProtoLiveChatMessageSnippet.DisplayedContentOneofCase.GiftDetails && proto.GiftDetails is not null
                ? new Api.LiveChatMessages.Objects.LiveChatGiftDetails
                {
                    GiftName = proto.GiftDetails.HasGiftName ? proto.GiftDetails.GiftName : null,
                    GiftDuration = proto.GiftDetails.GiftDuration?.ToTimeSpan(),
                    JewelsAmount = proto.GiftDetails.HasJewelsAmount ? proto.GiftDetails.JewelsAmount : null,
                    GiftUrl = proto.GiftDetails.HasGiftUrl ? ParseUri(proto.GiftDetails.GiftUrl) : null,
                    AltText = proto.GiftDetails.HasAltText ? proto.GiftDetails.AltText : null,
                    Language = proto.GiftDetails.HasLanguage ? proto.GiftDetails.Language : null,
                    HasVisualEffect = proto.GiftDetails.HasHasVisualEffect ? proto.GiftDetails.HasVisualEffect : null,
                    ComboCount = proto.GiftDetails.HasComboCount ? proto.GiftDetails.ComboCount : null
                }
                : null
        };
    }

    /// <summary>
    /// Maps a protobuf poll details payload to <see cref="Api.LiveChatMessages.Objects.LiveChatPollDetails"/>.
    /// </summary>
    /// <param name="proto">The protobuf poll details.</param>
    /// <returns>The mapped <see cref="Api.LiveChatMessages.Objects.LiveChatPollDetails"/>.</returns>
    private static Api.LiveChatMessages.Objects.LiveChatPollDetails MapPollDetails(Proto.LiveChatPollDetails proto)
    {
        List<LiveChatPollOption>? options = null;
        if (proto.Metadata is not null)
        {
            options = new List<LiveChatPollOption>(proto.Metadata.Options.Count);
            foreach (Proto.LiveChatPollDetails.Types.PollMetadata.Types.PollOption opt in proto.Metadata.Options)
            {
                options.Add(new LiveChatPollOption
                {
                    OptionText = opt.HasOptionText ? opt.OptionText : null,
                    Tally = opt.HasTally ? opt.Tally : null
                });
            }
        }

        return new Api.LiveChatMessages.Objects.LiveChatPollDetails
        {
            Status = proto.HasStatus
                ? proto.Status switch
                {
                    Proto.LiveChatPollDetails.Types.PollStatusWrapper.Types.PollStatus.Active => LiveChatPollStatuses.Active,
                    Proto.LiveChatPollDetails.Types.PollStatusWrapper.Types.PollStatus.Closed => LiveChatPollStatuses.Closed,
                    Proto.LiveChatPollDetails.Types.PollStatusWrapper.Types.PollStatus.Unknown or _ => LiveChatPollStatuses.Unknown
                }
                : null,
            Metadata = proto.Metadata is not null
                ? new LiveChatPollMetadata
                {
                    QuestionText = proto.Metadata.HasQuestionText ? proto.Metadata.QuestionText : null,
                    Options = options
                }
                : null
        };
    }

    /// <summary>
    /// Maps protobuf <see cref="ChannelProfileDetails"/> to <see cref="YouTubeChannelProfileDetails"/>.
    /// </summary>
    /// <param name="proto">The protobuf channel profile details.</param>
    /// <returns>The mapped <see cref="YouTubeChannelProfileDetails"/>.</returns>
    private static YouTubeChannelProfileDetails MapChannelProfile(ChannelProfileDetails proto) => new()
    {
        ChannelId = proto.HasChannelId ? proto.ChannelId : null,
        ChannelUrl = proto.HasChannelUrl ? ParseUri(proto.ChannelUrl) : null,
        DisplayName = proto.HasDisplayName ? proto.DisplayName : null,
        ProfileImageUrl = proto.HasProfileImageUrl ? ParseUri(proto.ProfileImageUrl) : null
    };

    /// <summary>
    /// Maps a protobuf snippet type enum to <see cref="LiveChatMessageTypes"/>.
    /// </summary>
    /// <param name="protoType">The protobuf message type enum value.</param>
    /// <returns>The corresponding <see cref="LiveChatMessageTypes"/> value.</returns>
    private static LiveChatMessageTypes MapMessageType(ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type protoType) =>
        protoType switch
        {
            ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.TextMessageEvent => LiveChatMessageTypes.TextMessageEvent,
            ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.Tombstone => LiveChatMessageTypes.Tombstone,
            ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.FanFundingEvent => LiveChatMessageTypes.FanFundingEvent,
            ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.ChatEndedEvent => LiveChatMessageTypes.ChatEndedEvent,
            ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.SponsorOnlyModeStartedEvent => LiveChatMessageTypes.SponsorOnlyModeStartedEvent,
            ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.SponsorOnlyModeEndedEvent => LiveChatMessageTypes.SponsorOnlyModeEndedEvent,
            ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.NewSponsorEvent => LiveChatMessageTypes.NewSponsorEvent,
            ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.MemberMilestoneChatEvent => LiveChatMessageTypes.MemberMilestoneChatEvent,
            ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.MembershipGiftingEvent => LiveChatMessageTypes.MembershipGiftingEvent,
            ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.GiftMembershipReceivedEvent => LiveChatMessageTypes.GiftMembershipReceivedEvent,
            ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.UserBannedEvent => LiveChatMessageTypes.UserBannedEvent,
            ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.SuperChatEvent => LiveChatMessageTypes.SuperChatEvent,
            ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.SuperStickerEvent => LiveChatMessageTypes.SuperStickerEvent,
            ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.PollEvent => LiveChatMessageTypes.PollEvent,
            ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.GiftEvent => LiveChatMessageTypes.GiftEvent,
            ProtoLiveChatMessageSnippet.Types.TypeWrapper.Types.Type.InvalidType or _ => LiveChatMessageTypes.Unknown
        };

    /// <summary>
    /// Parses an ISO 8601 timestamp string into a UTC <see cref="DateTime"/>.
    /// </summary>
    /// <param name="value">The ISO 8601 timestamp string.</param>
    /// <returns>The parsed UTC <see cref="DateTime"/>, or <see langword="null"/> if invalid.</returns>
    private static DateTime? ParseIso8601Timestamp(string? value) =>
        !string.IsNullOrWhiteSpace(value) &&
        DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime parsed)
            ? parsed
            : null;

    /// <summary>
    /// Parses a URI string safely without throwing on malformed input.
    /// </summary>
    /// <param name="value">The URI string.</param>
    /// <returns>The parsed <see cref="Uri"/>, or <see langword="null"/> if empty or invalid.</returns>
    private static Uri? ParseUri(string? value) =>
        !string.IsNullOrWhiteSpace(value) && Uri.TryCreate(value, UriKind.RelativeOrAbsolute, out Uri? uri)
            ? uri
            : null;

    #endregion Private Methods

    #region Private Nested Types

    /// <summary>
    /// Adapts a caller-supplied <see cref="HttpMessageInvoker"/> to an <see cref="HttpMessageHandler"/> for <see cref="GrpcChannelOptions.HttpHandler"/> without disposing the wrapped invoker.
    /// </summary>
    /// <param name="invoker">The <see cref="HttpMessageInvoker"/> to delegate requests to.</param>
    private sealed class InvokerAdapterHandler(HttpMessageInvoker invoker) : HttpMessageHandler
    {
        /// <inheritdoc/>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            invoker.SendAsync(request, cancellationToken);
    }

    #endregion Private Nested Types
}
