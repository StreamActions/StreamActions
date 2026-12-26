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
/// Represents the snippet payload sent to <c>liveChatMessages.insert</c>.
/// </summary>
public sealed record LiveChatMessageInsertSnippet
{
    /// <summary>
    /// The target live chat ID.
    /// </summary>
    [JsonPropertyName("liveChatId")]
    public string? LiveChatId { get; init; }

    /// <summary>
    /// The text message details containing the message text to post.
    /// </summary>
    [JsonPropertyName("textMessageDetails")]
    public LiveChatTextMessageDetails? TextMessageDetails { get; init; }

    /// <summary>
    /// The message type (must be <see cref="LiveChatMessageTypes.TextMessageEvent"/>).
    /// </summary>
    [JsonPropertyName("type")]
    public LiveChatMessageTypes? Type { get; init; }
}
