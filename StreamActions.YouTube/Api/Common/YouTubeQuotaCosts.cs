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

namespace StreamActions.YouTube.Api.Common;

/// <summary>
/// Provides verified YouTube Data API v3 and Live Streaming API quota unit costs per method call.
/// </summary>
public static class YouTubeQuotaCosts
{
    #region Public Constants

    /// <summary>
    /// Quota cost for <c>liveBroadcasts.list</c>.
    /// </summary>
    public const int LiveBroadcastsList = 1;

    /// <summary>
    /// Quota cost for <c>liveBroadcasts.update</c>.
    /// </summary>
    public const int LiveBroadcastsUpdate = 1;

    /// <summary>
    /// Quota cost for <c>liveBroadcasts.transition</c>.
    /// </summary>
    public const int LiveBroadcastsTransition = 1;

    /// <summary>
    /// Quota cost for <c>liveBroadcasts.cuepoint</c>.
    /// </summary>
    public const int LiveBroadcastsCuepoint = 1;

    /// <summary>
    /// Quota cost for <c>liveStreams.list</c>.
    /// </summary>
    public const int LiveStreamsList = 1;

    /// <summary>
    /// Quota cost for <c>channels.list</c>.
    /// </summary>
    public const int ChannelsList = 1;

    /// <summary>
    /// Quota cost for <c>playlistItems.list</c>.
    /// </summary>
    public const int PlaylistItemsList = 1;

    /// <summary>
    /// Quota cost for <c>videos.list</c>.
    /// </summary>
    public const int VideosList = 1;

    /// <summary>
    /// Quota cost for <c>videos.update</c>.
    /// </summary>
    public const int VideosUpdate = 50;

    /// <summary>
    /// Quota cost for <c>liveChatMessages.list</c>.
    /// </summary>
    public const int LiveChatMessagesList = 5;

    /// <summary>
    /// Quota cost for <c>liveChatMessages.streamList</c>.
    /// </summary>
    public const int LiveChatMessagesStreamList = 5;

    /// <summary>
    /// Quota cost for <c>liveChatMessages.insert</c>.
    /// </summary>
    public const int LiveChatMessagesInsert = 20;

    /// <summary>
    /// Quota cost for <c>liveChatMessages.delete</c>.
    /// </summary>
    public const int LiveChatMessagesDelete = 20;

    /// <summary>
    /// Quota cost for <c>liveChatBans.insert</c>.
    /// </summary>
    public const int LiveChatBansInsert = 200;

    /// <summary>
    /// Quota cost for <c>liveChatBans.delete</c>.
    /// </summary>
    public const int LiveChatBansDelete = 200;

    /// <summary>
    /// Quota cost for <c>liveChatModerators.list</c>.
    /// </summary>
    public const int LiveChatModeratorsList = 50;

    /// <summary>
    /// Quota cost for <c>liveChatModerators.insert</c>.
    /// </summary>
    public const int LiveChatModeratorsInsert = 200;

    /// <summary>
    /// Quota cost for <c>liveChatModerators.delete</c>.
    /// </summary>
    public const int LiveChatModeratorsDelete = 200;

    /// <summary>
    /// Quota cost for <c>superChatEvents.list</c>.
    /// </summary>
    public const int SuperChatEventsList = 1;

    #endregion Public Constants
}
