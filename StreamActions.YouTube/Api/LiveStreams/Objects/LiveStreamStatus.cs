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
/// Contains status and health metadata for a YouTube live stream.
/// </summary>
public sealed record LiveStreamStatus
{
    /// <summary>
    /// The health evaluation of the ingested stream.
    /// </summary>
    [JsonPropertyName("healthStatus")]
    public LiveStreamHealthStatus? HealthStatus { get; init; }

    /// <summary>
    /// The stream status (<c>created</c>, <c>ready</c>, <c>active</c>, <c>inactive</c>, or <c>error</c>).
    /// </summary>
    [JsonPropertyName("streamStatus")]
    public string? StreamStatus { get; init; }
}
