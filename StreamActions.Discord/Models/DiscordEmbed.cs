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

using System.Text.Json.Serialization;

namespace StreamActions.Discord.Models;

/// <summary>
/// Represents a rich embed object attached to a Discord message or webhook payload.
/// </summary>
public sealed record DiscordEmbed
{
    #region Public Properties

    /// <summary>
    /// Gets the author information for the embed.
    /// </summary>
    [JsonPropertyName("author")]
    public DiscordEmbedAuthor? Author { get; init; }

    /// <summary>
    /// Gets the 24-bit RGB color code of the embed sidebar.
    /// </summary>
    [JsonPropertyName("color")]
    public int? Color { get; init; }

    /// <summary>
    /// Gets the description text of the embed (up to 4096 characters).
    /// </summary>
    [JsonPropertyName("description")]
    public string? Description { get; init; }

    /// <summary>
    /// Gets the fields displayed inside the embed (up to 25 fields).
    /// </summary>
    [JsonPropertyName("fields")]
    public IReadOnlyList<DiscordEmbedField>? Fields { get; init; }

    /// <summary>
    /// Gets the footer information for the embed.
    /// </summary>
    [JsonPropertyName("footer")]
    public DiscordEmbedFooter? Footer { get; init; }

    /// <summary>
    /// Gets the primary image displayed in the embed.
    /// </summary>
    [JsonPropertyName("image")]
    public DiscordEmbedMedia? Image { get; init; }

    /// <summary>
    /// Gets the thumbnail image displayed in the embed.
    /// </summary>
    [JsonPropertyName("thumbnail")]
    public DiscordEmbedMedia? Thumbnail { get; init; }

    /// <summary>
    /// Gets the ISO8601 timestamp displayed in the embed footer.
    /// </summary>
    [JsonPropertyName("timestamp")]
    public DateTimeOffset? Timestamp { get; init; }

    /// <summary>
    /// Gets the title of the embed (up to 256 characters).
    /// </summary>
    [JsonPropertyName("title")]
    public string? Title { get; init; }

    /// <summary>
    /// Gets the embed type (typically <c>rich</c>).
    /// </summary>
    [JsonPropertyName("type")]
    public string? Type { get; init; }

    /// <summary>
    /// Gets the URL linked by the embed title.
    /// </summary>
    [JsonPropertyName("url")]
    public Uri? Url { get; init; }

    #endregion Public Properties
}
