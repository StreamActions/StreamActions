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

using StreamActions.Common.Json.Serialization;
using System.Text.Json.Serialization;

namespace StreamActions.YouTube.Api.LiveChatMessages.Objects;

/// <summary>
/// Identifies the event type of a YouTube live chat message.
/// </summary>
[JsonConverter(typeof(JsonCustomEnumConverter<LiveChatMessageTypes>))]
public enum LiveChatMessageTypes
{
    /// <summary>
    /// Unknown or invalid message type.
    /// </summary>
    Unknown,

    /// <summary>
    /// A standard chat message sent by a viewer, moderator, or broadcaster.
    /// </summary>
    [JsonCustomEnum("textMessageEvent")]
    TextMessageEvent,

    /// <summary>
    /// A silent placeholder indicating a message was deleted.
    /// </summary>
    [JsonCustomEnum("tombstone")]
    Tombstone,

    /// <summary>
    /// A legacy Fan Funding event.
    /// </summary>
    [JsonCustomEnum("fanFundingEvent")]
    FanFundingEvent,

    /// <summary>
    /// A silent event indicating the live chat has ended.
    /// </summary>
    [JsonCustomEnum("chatEndedEvent")]
    ChatEndedEvent,

    /// <summary>
    /// Indicates members-only chat mode started.
    /// </summary>
    [JsonCustomEnum("sponsorOnlyModeStartedEvent")]
    SponsorOnlyModeStartedEvent,

    /// <summary>
    /// Indicates members-only chat mode ended.
    /// </summary>
    [JsonCustomEnum("sponsorOnlyModeEndedEvent")]
    SponsorOnlyModeEndedEvent,

    /// <summary>
    /// A new channel membership purchase or upgrade event.
    /// </summary>
    [JsonCustomEnum("newSponsorEvent")]
    NewSponsorEvent,

    /// <summary>
    /// A member milestone chat message event.
    /// </summary>
    [JsonCustomEnum("memberMilestoneChatEvent")]
    MemberMilestoneChatEvent,

    /// <summary>
    /// A channel membership gifting purchase event.
    /// </summary>
    [JsonCustomEnum("membershipGiftingEvent")]
    MembershipGiftingEvent,

    /// <summary>
    /// Indicates a viewer received a gifted channel membership.
    /// </summary>
    [JsonCustomEnum("giftMembershipReceivedEvent")]
    GiftMembershipReceivedEvent,

    /// <summary>
    /// Indicates a user was banned or timed out from chat.
    /// </summary>
    [JsonCustomEnum("userBannedEvent")]
    UserBannedEvent,

    /// <summary>
    /// A Super Chat paid message event.
    /// </summary>
    [JsonCustomEnum("superChatEvent")]
    SuperChatEvent,

    /// <summary>
    /// A Super Sticker paid sticker event.
    /// </summary>
    [JsonCustomEnum("superStickerEvent")]
    SuperStickerEvent,

    /// <summary>
    /// A live chat poll event.
    /// </summary>
    [JsonCustomEnum("pollEvent")]
    PollEvent,

    /// <summary>
    /// A YouTube Live gift event.
    /// </summary>
    [JsonCustomEnum("giftEvent")]
    GiftEvent
}
