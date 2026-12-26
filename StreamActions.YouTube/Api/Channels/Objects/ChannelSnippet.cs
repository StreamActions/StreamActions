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
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;

namespace StreamActions.YouTube.Api.Channels.Objects;

/// <summary>
/// Contains basic profile details for a YouTube channel.
/// </summary>
public sealed record ChannelSnippet
{
    /// <summary>
    /// The ISO 3166-1 alpha-2 country code with which the channel is associated.
    /// </summary>
    [JsonPropertyName("country")]
    public string? Country { get; init; }

    /// <summary>
    /// The channel's custom handle or URL suffix (for example, <c>@handle</c>).
    /// </summary>
    [JsonPropertyName("customUrl")]
    [SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "YouTube API returns a channel handle string such as '@handle' rather than a URI.")]
    public string? CustomUrl { get; init; }

    /// <summary>
    /// The channel's description text.
    /// </summary>
    [JsonPropertyName("description")]
    public string? Description { get; init; }

    /// <summary>
    /// The UTC date and time that the channel was created.
    /// </summary>
    [JsonPropertyName("publishedAt")]
    public DateTime? PublishedAt { get; init; }

    /// <summary>
    /// A map of thumbnail images associated with the channel.
    /// </summary>
    [JsonPropertyName("thumbnails")]
    public YouTubeThumbnails? Thumbnails { get; init; }

    /// <summary>
    /// The channel's display title.
    /// </summary>
    [JsonPropertyName("title")]
    public string? Title { get; init; }
}
