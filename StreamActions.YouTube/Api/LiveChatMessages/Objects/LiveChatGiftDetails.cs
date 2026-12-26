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
/// Contains details for a <see cref="LiveChatMessageTypes.GiftEvent"/> message.
/// </summary>
public sealed record LiveChatGiftDetails
{
    /// <summary>
    /// Alternative accessibility text describing the gift.
    /// </summary>
    [JsonPropertyName("altText")]
    public string? AltText { get; init; }

    /// <summary>
    /// The number of consecutive times the gift has been sent in a combo.
    /// </summary>
    [JsonPropertyName("comboCount")]
    public int? ComboCount { get; init; }

    /// <summary>
    /// The duration of the gift effect.
    /// </summary>
    [JsonPropertyName("giftDuration")]
    public TimeSpan? GiftDuration { get; init; }

    /// <summary>
    /// The display name of the gift.
    /// </summary>
    [JsonPropertyName("giftName")]
    public string? GiftName { get; init; }

    /// <summary>
    /// The URL of the gift image.
    /// </summary>
    [JsonPropertyName("giftUrl")]
    public Uri? GiftUrl { get; init; }

    /// <summary>
    /// Whether the gift triggers an on-screen visual effect.
    /// </summary>
    [JsonPropertyName("hasVisualEffect")]
    public bool? HasVisualEffect { get; init; }

    /// <summary>
    /// The value of the gift in YouTube Jewels.
    /// </summary>
    [JsonPropertyName("jewelsAmount")]
    public int? JewelsAmount { get; init; }

    /// <summary>
    /// The BCP-47 language code of the gift.
    /// </summary>
    [JsonPropertyName("language")]
    public string? Language { get; init; }
}
