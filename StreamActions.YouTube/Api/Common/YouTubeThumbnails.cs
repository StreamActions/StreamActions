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

namespace StreamActions.YouTube.Api.Common;

/// <summary>
/// Represents the map of thumbnail resolutions for a YouTube resource.
/// </summary>
public sealed record YouTubeThumbnails
{
    /// <summary>
    /// The default thumbnail image.
    /// </summary>
    [JsonPropertyName("default")]
    public YouTubeThumbnail? Default { get; init; }

    /// <summary>
    /// A high-resolution version of the thumbnail image.
    /// </summary>
    [JsonPropertyName("high")]
    public YouTubeThumbnail? High { get; init; }

    /// <summary>
    /// The maximum-resolution version of the thumbnail image, if available.
    /// </summary>
    [JsonPropertyName("maxres")]
    public YouTubeThumbnail? MaxRes { get; init; }

    /// <summary>
    /// A medium-resolution version of the thumbnail image.
    /// </summary>
    [JsonPropertyName("medium")]
    public YouTubeThumbnail? Medium { get; init; }

    /// <summary>
    /// A standard-resolution version of the thumbnail image, if available.
    /// </summary>
    [JsonPropertyName("standard")]
    public YouTubeThumbnail? Standard { get; init; }
}
