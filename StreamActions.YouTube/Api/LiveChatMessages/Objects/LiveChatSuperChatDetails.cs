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
/// Contains purchase and comment details for a <see cref="LiveChatMessageTypes.SuperChatEvent"/> message.
/// </summary>
public sealed record LiveChatSuperChatDetails
{
    /// <summary>
    /// A rendered string displaying the purchase amount and currency (for example, <c>$5.00</c>).
    /// </summary>
    [JsonPropertyName("amountDisplayString")]
    public string? AmountDisplayString { get; init; }

    /// <summary>
    /// The purchase amount in micros of <see cref="Currency"/> (for example, <c>1,750,000</c> micros equals <c>1.75</c>).
    /// </summary>
    [JsonPropertyName("amountMicros")]
    public ulong? AmountMicros { get; init; }

    /// <summary>
    /// The ISO 4217 currency code in which the purchase was made.
    /// </summary>
    [JsonPropertyName("currency")]
    public string? Currency { get; init; }

    /// <summary>
    /// The Super Chat tier (with <c>1</c> representing the lowest tier).
    /// </summary>
    [JsonPropertyName("tier")]
    public uint? Tier { get; init; }

    /// <summary>
    /// The optional comment included by the supporter.
    /// </summary>
    [JsonPropertyName("userComment")]
    public string? UserComment { get; init; }
}
