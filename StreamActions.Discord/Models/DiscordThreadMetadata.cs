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

using StreamActions.Common.Attributes;
using System.Text.Json.Serialization;

namespace StreamActions.Discord.Models;

/// <summary>
/// Represents thread-specific archive and lock metadata on a Discord thread channel.
/// </summary>
[DocParser("Discord Threads", 282, "https://docs.discord.com/developers/topics/threads", "discord/DiscordParser")]
public sealed record DiscordThreadMetadata
{
    #region Public Properties

    /// <summary>
    /// Gets the timestamp when the thread's archive status was last changed.
    /// </summary>
    [JsonPropertyName("archive_timestamp")]
    public DateTimeOffset? ArchiveTimestamp { get; init; }

    /// <summary>
    /// Gets a value indicating whether the thread is archived.
    /// </summary>
    [JsonPropertyName("archived")]
    public bool? Archived { get; init; }

    /// <summary>
    /// Gets the duration in minutes after which the thread will automatically archive.
    /// </summary>
    [JsonPropertyName("auto_archive_duration")]
    public int? AutoArchiveDuration { get; init; }

    /// <summary>
    /// Gets the timestamp when the thread was created.
    /// </summary>
    [JsonPropertyName("create_timestamp")]
    public DateTimeOffset? CreateTimestamp { get; init; }

    /// <summary>
    /// Gets a value indicating whether non-moderators can add other non-moderators to a private thread.
    /// </summary>
    [JsonPropertyName("invitable")]
    public bool? Invitable { get; init; }

    /// <summary>
    /// Gets a value indicating whether the thread is locked.
    /// </summary>
    [JsonPropertyName("locked")]
    public bool? Locked { get; init; }

    #endregion Public Properties
}
