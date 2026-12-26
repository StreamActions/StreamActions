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

namespace StreamActions.YouTube.Api.LiveStreams.Objects;

/// <summary>
/// Contains descriptive metadata for a YouTube live video ingestion stream.
/// </summary>
public sealed record LiveStreamSnippet
{
    /// <summary>
    /// The YouTube channel ID owning the stream.
    /// </summary>
    [JsonPropertyName("channelId")]
    public string? ChannelId { get; init; }

    /// <summary>
    /// The stream's description.
    /// </summary>
    [JsonPropertyName("description")]
    public string? Description { get; init; }

    /// <summary>
    /// Whether this is the channel's default live stream.
    /// </summary>
    [JsonPropertyName("isDefaultStream")]
    public bool? IsDefaultStream { get; init; }

    /// <summary>
    /// The UTC date and time when the stream was created.
    /// </summary>
    [JsonPropertyName("publishedAt")]
    public DateTime? PublishedAt { get; init; }

    /// <summary>
    /// The stream's display title.
    /// </summary>
    [JsonPropertyName("title")]
    public string? Title { get; init; }
}
