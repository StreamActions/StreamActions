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

namespace StreamActions.YouTube.Api.LiveBroadcasts.Objects;

/// <summary>
/// Contains lifecycle, privacy, and recording status details for a YouTube live broadcast.
/// </summary>
public sealed record LiveBroadcastStatus
{
    /// <summary>
    /// The broadcast's lifecycle state (for example, <see cref="LiveBroadcastStatusTypes.Live"/> or <see cref="LiveBroadcastStatusTypes.Testing"/>).
    /// </summary>
    [JsonPropertyName("lifeCycleStatus")]
    public LiveBroadcastStatusTypes? LifeCycleStatus { get; init; }

    /// <summary>
    /// Whether the broadcast is designated as made for kids.
    /// </summary>
    [JsonPropertyName("madeForKids")]
    public bool? MadeForKids { get; init; }

    /// <summary>
    /// The broadcast's privacy status (<c>public</c>, <c>unlisted</c>, or <c>private</c>).
    /// </summary>
    [JsonPropertyName("privacyStatus")]
    public string? PrivacyStatus { get; init; }

    /// <summary>
    /// The recording status of the broadcast (<c>notRecording</c>, <c>recording</c>, or <c>recorded</c>).
    /// </summary>
    [JsonPropertyName("recordingStatus")]
    public string? RecordingStatus { get; init; }
}
