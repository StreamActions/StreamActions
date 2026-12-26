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

using StreamActions.YouTube.Api.Common;
using System.Text.Json.Serialization;

namespace StreamActions.YouTube.Api.SuperChatEvents.Objects;

/// <summary>
/// Contains purchase, supporter, and Super Sticker details for a YouTube Super Chat event.
/// </summary>
public sealed record SuperChatEventSnippet
{
    /// <summary>
    /// The purchase amount in micros of <see cref="Currency"/> (for example, <c>1,000,000</c> equals <c>1.00</c>).
    /// </summary>
    [JsonPropertyName("amountMicros")]
    public ulong? AmountMicros { get; init; }

    /// <summary>
    /// The YouTube channel ID where the event occurred.
    /// </summary>
    [JsonPropertyName("channelId")]
    public string? ChannelId { get; init; }

    /// <summary>
    /// The comment text entered by the supporter.
    /// </summary>
    [JsonPropertyName("commentText")]
    public string? CommentText { get; init; }

    /// <summary>
    /// The UTC timestamp when the Super Chat event occurred.
    /// </summary>
    [JsonPropertyName("createdAt")]
    public DateTime? CreatedAt { get; init; }

    /// <summary>
    /// The ISO 4217 currency code in which the purchase was made.
    /// </summary>
    [JsonPropertyName("currency")]
    public string? Currency { get; init; }

    /// <summary>
    /// A rendered string displaying the purchase amount and currency (for example, <c>$5.00</c>).
    /// </summary>
    [JsonPropertyName("displayString")]
    public string? DisplayString { get; init; }

    /// <summary>
    /// Whether this event represents a Super Sticker purchase rather than a Super Chat message.
    /// </summary>
    [JsonPropertyName("isSuperStickerEvent")]
    public bool? IsSuperStickerEvent { get; init; }

    /// <summary>
    /// The tier assigned to the paid message based on the purchase amount.
    /// </summary>
    [JsonPropertyName("messageType")]
    public uint? MessageType { get; init; }

    /// <summary>
    /// Metadata about the Super Sticker when <see cref="IsSuperStickerEvent"/> is <see langword="true"/>.
    /// </summary>
    [JsonPropertyName("superStickerMetadata")]
    public SuperStickerMetadata? SuperStickerMetadata { get; init; }

    /// <summary>
    /// Channel profile details for the supporter.
    /// </summary>
    [JsonPropertyName("supporterDetails")]
    public YouTubeChannelProfileDetails? SupporterDetails { get; init; }
}
