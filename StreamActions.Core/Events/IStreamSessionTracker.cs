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

namespace StreamActions.Core.Events;

/// <summary>
/// Immutable snapshot of a workspace platform's current stream session state.
/// </summary>
/// <param name="WorkspaceId">The workspace identifier.</param>
/// <param name="PlatformId">The platform identifier.</param>
/// <param name="IsOnline"><see langword="true"/> when the stream is live; otherwise, <see langword="false"/>.</param>
/// <param name="CurrentStreamId">Optional active platform stream identifier.</param>
/// <param name="CurrentGame">Optional active game or category name.</param>
/// <param name="CurrentTitle">Optional active stream title.</param>
/// <param name="StartedAtUtc">Optional UTC timestamp when the current live session started.</param>
/// <param name="CurrentCategoryId">Optional active platform game or category identifier.</param>
public sealed record StreamSessionState(
    Guid WorkspaceId,
    string PlatformId,
    bool IsOnline,
    string? CurrentStreamId = null,
    string? CurrentGame = null,
    string? CurrentTitle = null,
    DateTimeOffset? StartedAtUtc = null,
    string? CurrentCategoryId = null);

/// <summary>
/// Tracks live stream sessions, per-stream first-chat walk-on tracking, and active viewer lurk durations.
/// </summary>
public interface IStreamSessionTracker : IStreamStatusProvider
{
    /// <summary>
    /// Marks a workspace platform stream as online, clearing prior session walk-on and lurk state for that platform session.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="streamId">Optional platform stream identifier.</param>
    /// <param name="currentGame">Optional current game or category name.</param>
    /// <param name="currentTitle">Optional current stream title.</param>
    /// <param name="currentCategoryId">Optional current game or category identifier.</param>
    void OnStreamOnline(
        Guid workspaceId,
        string platformId,
        string? streamId = null,
        string? currentGame = null,
        string? currentTitle = null,
        string? currentCategoryId = null);

    /// <summary>
    /// Marks a workspace platform stream as offline and clears per-stream walk-on and lurk tracking for that platform session.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    void OnStreamOffline(Guid workspaceId, string platformId);

    /// <summary>
    /// Updates the active game/category and/or stream title for a workspace platform without resetting session state.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="currentGame">Optional updated game or category name.</param>
    /// <param name="currentTitle">Optional updated stream title.</param>
    /// <param name="currentCategoryId">Optional updated game or category identifier.</param>
    void OnChannelUpdate(
        Guid workspaceId,
        string platformId,
        string? currentGame = null,
        string? currentTitle = null,
        string? currentCategoryId = null);

    /// <summary>
    /// Retrieves the tracked <see cref="StreamSessionState"/> for a workspace platform, or the primary/first live platform when <paramref name="platformId"/> is omitted.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">Optional platform identifier.</param>
    /// <returns>The tracked <see cref="StreamSessionState"/>, or <see langword="null"/> if not tracked.</returns>
    StreamSessionState? GetSessionState(Guid workspaceId, string? platformId = null);

    /// <summary>
    /// Records a viewer's chat participation during the active live stream session and returns <see langword="true"/> only on their first message of the session.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="platformUserId">The platform user identifier.</param>
    /// <returns><see langword="true"/> if the stream is live and this is the viewer's first recorded message of the session; otherwise, <see langword="false"/>.</returns>
    bool TryRecordFirstChatOfStream(Guid workspaceId, string platformId, string platformUserId);

    /// <summary>
    /// Marks a viewer as currently lurking in the workspace platform channel.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="platformUserId">The platform user identifier.</param>
    /// <param name="username">Optional viewer username/display name for name-based chatter filtering.</param>
    void SetLurking(Guid workspaceId, string platformId, string platformUserId, string? username = null);

    /// <summary>
    /// Ends a viewer's lurk state if active and outputs the exact elapsed lurk duration.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="platformUserId">The platform user identifier.</param>
    /// <param name="lurkDuration">When this method returns <see langword="true"/>, contains the elapsed lurk duration.</param>
    /// <returns><see langword="true"/> if the viewer was lurking and is now unlurked; otherwise, <see langword="false"/>.</returns>
    bool TryEndLurk(Guid workspaceId, string platformId, string platformUserId, out TimeSpan lurkDuration);

    /// <summary>
    /// Determines whether a viewer is currently marked as lurking.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="platformUserId">The platform user identifier.</param>
    /// <returns><see langword="true"/> if the viewer is currently lurking; otherwise, <see langword="false"/>.</returns>
    bool IsLurking(Guid workspaceId, string platformId, string platformUserId);

    /// <summary>
    /// Determines whether a viewer matching either user identifier or username is currently lurking.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="userIdOrUsername">The user identifier or username/display name.</param>
    /// <returns><see langword="true"/> if a matching lurking viewer is active; otherwise, <see langword="false"/>.</returns>
    bool IsLurkingByIdOrUsername(Guid workspaceId, string platformId, string userIdOrUsername);

    /// <summary>
    /// Retrieves the list of platform user identifiers currently marked as lurking.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">Optional platform identifier filter, or <see langword="null"/> for all platforms in the workspace.</param>
    /// <returns>A read-only list of lurking platform user identifiers.</returns>
    IReadOnlyList<string> GetLurkingUserIds(Guid workspaceId, string? platformId = null);
}
