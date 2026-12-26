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

using System.Diagnostics.CodeAnalysis;

namespace StreamActions.YouTube.Api.LatestVideos;

/// <summary>
/// Specifies the video format filter applied by <see cref="YouTubeLatestVideosClient"/>.
/// </summary>
public enum YouTubeVideoFilterType
{
    /// <summary>
    /// Include both standard videos and Shorts.
    /// </summary>
    All,

    /// <summary>
    /// Include only standard (long-form) videos whose duration exceeds the Shorts threshold.
    /// </summary>
    Video,

    /// <summary>
    /// Include only YouTube Shorts whose duration is within the Shorts threshold.
    /// </summary>
    [SuppressMessage("Naming", "CA1720:Identifier contains type name", Justification = "Matches YouTube Shorts product terminology.")]
    Short
}
