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
/// Describes metadata for a YouTube Super Sticker item.
/// </summary>
public sealed record SuperStickerMetadata
{
    /// <summary>
    /// Internationalized accessibility description of the sticker image and animation.
    /// </summary>
    [JsonPropertyName("altText")]
    public string? AltText { get; init; }

    /// <summary>
    /// The localization language code in which <see cref="AltText"/> is returned.
    /// </summary>
    [JsonPropertyName("altTextLanguage")]
    public string? AltTextLanguage { get; init; }

    /// <summary>
    /// Unique identifier of the Super Sticker.
    /// </summary>
    [JsonPropertyName("stickerId")]
    public string? StickerId { get; init; }
}
