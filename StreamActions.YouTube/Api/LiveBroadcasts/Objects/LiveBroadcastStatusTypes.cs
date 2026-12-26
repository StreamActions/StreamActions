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

using StreamActions.Common.Json.Serialization;
using System.Text.Json.Serialization;

namespace StreamActions.YouTube.Api.LiveBroadcasts.Objects;

/// <summary>
/// Represents the lifecycle states of a YouTube live broadcast.
/// </summary>
[JsonConverter(typeof(JsonCustomEnumConverter<LiveBroadcastStatusTypes>))]
public enum LiveBroadcastStatusTypes
{
    /// <summary>
    /// Unknown or unrecognized broadcast status.
    /// </summary>
    Unknown,

    /// <summary>
    /// The broadcast has been created but lacks complete settings or stream binding.
    /// </summary>
    [JsonCustomEnum("created")]
    Created,

    /// <summary>
    /// The broadcast is configured and ready to start testing or go live.
    /// </summary>
    [JsonCustomEnum("ready")]
    Ready,

    /// <summary>
    /// The broadcast is in private testing mode prior to going live.
    /// </summary>
    [JsonCustomEnum("testing")]
    Testing,

    /// <summary>
    /// The broadcast is actively streaming to viewers.
    /// </summary>
    [JsonCustomEnum("live")]
    Live,

    /// <summary>
    /// The broadcast has ended.
    /// </summary>
    [JsonCustomEnum("complete")]
    Complete,

    /// <summary>
    /// The broadcast was revoked or terminated.
    /// </summary>
    [JsonCustomEnum("revoked")]
    Revoked
}
