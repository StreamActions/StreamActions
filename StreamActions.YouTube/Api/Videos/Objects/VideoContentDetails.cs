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
using System.Xml;

namespace StreamActions.YouTube.Api.Videos.Objects;

/// <summary>
/// Contains technical content details for a YouTube video, including its ISO 8601 duration.
/// </summary>
public sealed record VideoContentDetails
{
    /// <summary>
    /// Indicates whether closed captions are available for the video (<c>true</c> or <c>false</c>).
    /// </summary>
    [JsonPropertyName("caption")]
    public string? Caption { get; init; }

    /// <summary>
    /// The video definition (<c>hd</c> or <c>sd</c>).
    /// </summary>
    [JsonPropertyName("definition")]
    public string? Definition { get; init; }

    /// <summary>
    /// The video projection dimension (<c>2d</c> or <c>3d</c>).
    /// </summary>
    [JsonPropertyName("dimension")]
    public string? Dimension { get; init; }

    /// <summary>
    /// The parsed <see cref="TimeSpan"/> represented by <see cref="DurationString"/>, or <see langword="null"/> if absent or invalid.
    /// </summary>
    [JsonIgnore]
    public TimeSpan? Duration => ParseIso8601Duration(this.DurationString);

    /// <summary>
    /// The length of the video as an ISO 8601 duration string (for example, <c>PT1M30S</c> or <c>P0D</c> for active streams).
    /// </summary>
    [JsonPropertyName("duration")]
    public string? DurationString { get; init; }

    /// <summary>
    /// Indicates whether the video represents licensed content.
    /// </summary>
    [JsonPropertyName("licensedContent")]
    public bool? LicensedContent { get; init; }

    /// <summary>
    /// Parses an ISO 8601 duration string into a <see cref="TimeSpan"/>.
    /// </summary>
    /// <param name="durationString">The ISO 8601 duration string.</param>
    /// <returns>The parsed <see cref="TimeSpan"/>, or <see langword="null"/> if <paramref name="durationString"/> is empty or malformed.</returns>
    internal static TimeSpan? ParseIso8601Duration(string? durationString)
    {
        if (string.IsNullOrWhiteSpace(durationString))
        {
            return null;
        }

        try
        {
            return XmlConvert.ToTimeSpan(durationString);
        }
        catch (FormatException)
        {
            return null;
        }
        catch (OverflowException)
        {
            return null;
        }
    }
}
