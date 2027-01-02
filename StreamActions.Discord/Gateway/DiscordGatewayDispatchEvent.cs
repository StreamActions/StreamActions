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

using StreamActions.Common.Attributes;
using System.Text.Json;

namespace StreamActions.Discord.Gateway;

/// <summary>
/// Represents a dispatched Discord Gateway event (<c>op: 0</c>) along with its typed parsed payload and originating shard index.
/// </summary>
[DocParser("Discord Gateway Events", 283, "https://docs.discord.com/developers/events/gateway-events", "discord/DiscordParser")]
public sealed record DiscordGatewayDispatchEvent
{
    #region Public Properties

    /// <summary>
    /// Gets the Gateway dispatch event name (<c>t</c>), such as <c>MESSAGE_CREATE</c> or <c>INTERACTION_CREATE</c>.
    /// </summary>
    public string? EventName { get; init; }

    /// <summary>
    /// Gets the strongly typed parsed event payload for supported dispatch event types, or <see langword="null"/> if unrecognized.
    /// </summary>
    public object? ParsedEvent { get; init; }

    /// <summary>
    /// Gets the raw JSON <c>d</c> element for this dispatch event.
    /// </summary>
    public JsonElement? RawData { get; init; }

    /// <summary>
    /// Gets the monotonic sequence number (<c>s</c>) associated with this event.
    /// </summary>
    public long? Sequence { get; init; }

    /// <summary>
    /// Gets the zero-based shard index that received this event.
    /// </summary>
    public int? ShardId { get; init; }

    #endregion Public Properties
}
