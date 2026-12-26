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

using StreamActions.YouTube.Api.Channels;
using StreamActions.YouTube.Api.Common;
using StreamActions.YouTube.Api.Videos;

namespace StreamActions.YouTube.UI.Abstractions;

/// <summary>
/// Represents the resolved live broadcast and polling state for a workspace's YouTube channel.
/// </summary>
/// <param name="WorkspaceId">The workspace identifier.</param>
/// <param name="IsLive">Whether a broadcast is currently live.</param>
/// <param name="BroadcastId">The active broadcast identifier, if live.</param>
/// <param name="LiveChatId">The active live chat identifier, if live.</param>
/// <param name="ChannelId">The workspace's YouTube channel identifier, if resolved.</param>
/// <param name="ChannelTitle">The workspace's YouTube channel title or handle, if resolved.</param>
/// <param name="Title">The current broadcast title, if live.</param>
/// <param name="CategoryId">The current YouTube category identifier, if known.</param>
/// <param name="ConcurrentViewers">The concurrent viewer count, if live.</param>
/// <param name="ActualStartTimeUtc">The UTC timestamp when the broadcast actually started, if live.</param>
/// <param name="ChatConnected">Whether the live chat stream listener is currently connected.</param>
/// <param name="LastPolledAtUtc">The UTC timestamp of the most recent poll attempt.</param>
/// <param name="CurrentPollInterval">The effective polling cadence currently applied to this workspace.</param>
/// <param name="LastError">Optional error summary from the most recent poll attempt.</param>
public sealed record YouTubeBroadcastState(
    Guid WorkspaceId,
    bool IsLive,
    string? BroadcastId,
    string? LiveChatId,
    string? ChannelId,
    string? ChannelTitle,
    string? Title,
    string? CategoryId,
    ulong? ConcurrentViewers,
    DateTimeOffset? ActualStartTimeUtc,
    bool ChatConnected,
    DateTimeOffset? LastPolledAtUtc,
    TimeSpan CurrentPollInterval,
    string? LastError = null);

/// <summary>
/// Manages two-tier YouTube broadcast lifecycle polling, active chat binding, stream event emission, and batched public lookups.
/// </summary>
public interface IYouTubeBroadcastResolver
{
    /// <summary>
    /// Registers a workspace for two-tier broadcast polling when permitted by cluster topology and shard ownership.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous registration operation.</returns>
    ValueTask RegisterWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Unregisters a workspace from two-tier broadcast polling and detaches any active chat stream listener.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous unregistration operation.</returns>
    ValueTask UnregisterWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Immediately polls and reconciles the broadcast lifecycle state for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated <see cref="YouTubeBroadcastState"/>, or <see langword="null"/> if skipped or unavailable.</returns>
    ValueTask<YouTubeBroadcastState?> RefreshWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Polls all registered workspaces whose next scheduled poll time has elapsed.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the polling pass.</returns>
    ValueTask PollDueWorkspacesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the cached or current <see cref="YouTubeBroadcastState"/> for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The <see cref="YouTubeBroadcastState"/>, or <see langword="null"/> if unknown.</returns>
    ValueTask<YouTubeBroadcastState?> GetStateAsync(Guid workspaceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Queries public video metadata in batches of up to 50 video IDs per <c>videos.list</c> call.
    /// </summary>
    /// <param name="session">The <see cref="YouTubeSession"/> authorizing the request.</param>
    /// <param name="videoIds">The video identifiers to retrieve.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A dictionary mapping video ID to retrieved <see cref="Video"/> metadata.</returns>
    ValueTask<IReadOnlyDictionary<string, Video>> GetPublicVideosBatchedAsync(
        YouTubeSession session,
        IEnumerable<string> videoIds,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Queries public channel metadata in batches of up to 50 channel IDs per <c>channels.list</c> call.
    /// </summary>
    /// <param name="session">The <see cref="YouTubeSession"/> authorizing the request.</param>
    /// <param name="channelIds">The channel identifiers to retrieve.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A dictionary mapping channel ID to retrieved <see cref="Channel"/> metadata.</returns>
    ValueTask<IReadOnlyDictionary<string, Channel>> GetPublicChannelsBatchedAsync(
        YouTubeSession session,
        IEnumerable<string> channelIds,
        CancellationToken cancellationToken = default);
}
