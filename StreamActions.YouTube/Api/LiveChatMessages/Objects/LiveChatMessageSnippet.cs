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

using System.Text.Json.Serialization;

namespace StreamActions.YouTube.Api.LiveChatMessages.Objects;

/// <summary>
/// Contains type-specific payload details for a YouTube live chat message.
/// </summary>
public sealed record LiveChatMessageSnippet
{
    /// <summary>
    /// The YouTube channel ID of the user or moderator associated with this message.
    /// </summary>
    [JsonPropertyName("authorChannelId")]
    public string? AuthorChannelId { get; init; }

    /// <summary>
    /// The human-readable message text suitable for display, omitted for silent events.
    /// </summary>
    [JsonPropertyName("displayMessage")]
    public string? DisplayMessage { get; init; }

    /// <summary>
    /// Legacy Fan Funding details, present when <see cref="Type"/> is <see cref="LiveChatMessageTypes.FanFundingEvent"/>.
    /// </summary>
    [JsonPropertyName("fanFundingEventDetails")]
    public LiveChatFanFundingEventDetails? FanFundingEventDetails { get; init; }

    /// <summary>
    /// Gift details, present when <see cref="Type"/> is <see cref="LiveChatMessageTypes.GiftEvent"/>.
    /// </summary>
    [JsonPropertyName("giftDetails")]
    public LiveChatGiftDetails? GiftDetails { get; init; }

    /// <summary>
    /// Gift membership recipient details, present when <see cref="Type"/> is <see cref="LiveChatMessageTypes.GiftMembershipReceivedEvent"/>.
    /// </summary>
    [JsonPropertyName("giftMembershipReceivedDetails")]
    public LiveChatGiftMembershipReceivedDetails? GiftMembershipReceivedDetails { get; init; }

    /// <summary>
    /// Whether the message contains displayable content.
    /// </summary>
    [JsonPropertyName("hasDisplayContent")]
    public bool? HasDisplayContent { get; init; }

    /// <summary>
    /// The live chat ID to which this message belongs.
    /// </summary>
    [JsonPropertyName("liveChatId")]
    public string? LiveChatId { get; init; }

    /// <summary>
    /// Member milestone chat details, present when <see cref="Type"/> is <see cref="LiveChatMessageTypes.MemberMilestoneChatEvent"/>.
    /// </summary>
    [JsonPropertyName("memberMilestoneChatDetails")]
    public LiveChatMemberMilestoneChatDetails? MemberMilestoneChatDetails { get; init; }

    /// <summary>
    /// Membership gifting purchase details, present when <see cref="Type"/> is <see cref="LiveChatMessageTypes.MembershipGiftingEvent"/>.
    /// </summary>
    [JsonPropertyName("membershipGiftingDetails")]
    public LiveChatMembershipGiftingDetails? MembershipGiftingDetails { get; init; }

    /// <summary>
    /// New member announcement details, present when <see cref="Type"/> is <see cref="LiveChatMessageTypes.NewSponsorEvent"/>.
    /// </summary>
    [JsonPropertyName("newSponsorDetails")]
    public LiveChatNewSponsorDetails? NewSponsorDetails { get; init; }

    /// <summary>
    /// Poll details, present when <see cref="Type"/> is <see cref="LiveChatMessageTypes.PollEvent"/>.
    /// </summary>
    [JsonPropertyName("pollDetails")]
    public LiveChatPollDetails? PollDetails { get; init; }

    /// <summary>
    /// The UTC timestamp when the message was originally published.
    /// </summary>
    [JsonPropertyName("publishedAt")]
    public DateTime? PublishedAt { get; init; }

    /// <summary>
    /// Super Chat purchase details, present when <see cref="Type"/> is <see cref="LiveChatMessageTypes.SuperChatEvent"/>.
    /// </summary>
    [JsonPropertyName("superChatDetails")]
    public LiveChatSuperChatDetails? SuperChatDetails { get; init; }

    /// <summary>
    /// Super Sticker purchase details, present when <see cref="Type"/> is <see cref="LiveChatMessageTypes.SuperStickerEvent"/>.
    /// </summary>
    [JsonPropertyName("superStickerDetails")]
    public LiveChatSuperStickerDetails? SuperStickerDetails { get; init; }

    /// <summary>
    /// Text message details, present when <see cref="Type"/> is <see cref="LiveChatMessageTypes.TextMessageEvent"/>.
    /// </summary>
    [JsonPropertyName("textMessageDetails")]
    public LiveChatTextMessageDetails? TextMessageDetails { get; init; }

    /// <summary>
    /// The message event type, which determines which details property is populated.
    /// </summary>
    [JsonPropertyName("type")]
    public LiveChatMessageTypes? Type { get; init; }

    /// <summary>
    /// User ban details, present when <see cref="Type"/> is <see cref="LiveChatMessageTypes.UserBannedEvent"/>.
    /// </summary>
    [JsonPropertyName("userBannedDetails")]
    public LiveChatUserBannedDetails? UserBannedDetails { get; init; }
}
