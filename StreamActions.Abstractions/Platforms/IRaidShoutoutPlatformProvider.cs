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

namespace StreamActions.Abstractions.Platforms;

/// <summary>
/// Represents the outcome of sending a native platform shoutout.
/// </summary>
/// <param name="Succeeded">Whether the native shoutout was accepted by the platform.</param>
/// <param name="IsRateLimited">Whether the request was rejected due to platform shoutout cooldown or rate limits.</param>
/// <param name="RetryAfterSeconds">Optional retry delay in seconds when rate-limited.</param>
/// <param name="ErrorMessage">Optional diagnostic error message when <paramref name="Succeeded"/> is <see langword="false"/>.</param>
public sealed record ShoutoutSendResult(
    bool Succeeded,
    bool IsRateLimited = false,
    int? RetryAfterSeconds = null,
    string? ErrorMessage = null);

/// <summary>
/// Represents platform clip metadata retrieved for shoutout or overlay clip highlights.
/// </summary>
/// <param name="ClipId">The platform clip identifier.</param>
/// <param name="Url">The public clip URL.</param>
/// <param name="EmbedUrl">Optional embeddable clip player URL.</param>
/// <param name="Title">The clip title.</param>
/// <param name="DurationSeconds">The clip duration in seconds.</param>
/// <param name="CreatedAtUtc">The UTC timestamp when the clip was created.</param>
public sealed record PlatformClipInfo(
    string ClipId,
    Uri Url,
    Uri? EmbedUrl,
    string Title,
    double DurationSeconds,
    DateTimeOffset CreatedAtUtc);

/// <summary>
/// Represents summary metadata for a target broadcaster channel used in shoutouts and raid intros.
/// </summary>
/// <param name="BroadcasterId">The target broadcaster's platform user identifier.</param>
/// <param name="BroadcasterLogin">The target broadcaster's login username.</param>
/// <param name="BroadcasterDisplayName">The target broadcaster's display name.</param>
/// <param name="GameName">Optional last played or current game/category name.</param>
/// <param name="Title">Optional last or current stream title.</param>
public sealed record PlatformChannelSummary(
    string BroadcasterId,
    string BroadcasterLogin,
    string BroadcasterDisplayName,
    string? GameName = null,
    string? Title = null);

/// <summary>
/// Provides native platform shoutout, recent clip lookup, and channel summary operations for raid and shoutout workflows.
/// </summary>
public interface IRaidShoutoutPlatformProvider
{
    /// <summary>
    /// Gets the platform identifier handled by this provider (for example, <c>twitch</c>).
    /// </summary>
    string PlatformId { get; }

    /// <summary>
    /// Sends a native platform shoutout from <paramref name="fromBroadcasterId"/> to <paramref name="toBroadcasterId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="fromBroadcasterId">The host broadcaster's platform user identifier.</param>
    /// <param name="toBroadcasterId">The target broadcaster's platform user identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ShoutoutSendResult"/> describing the outcome.</returns>
    ValueTask<ShoutoutSendResult> SendNativeShoutoutAsync(
        Guid workspaceId,
        string fromBroadcasterId,
        string toBroadcasterId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves a random recent clip for <paramref name="broadcasterId"/> suitable for overlay shoutout playback.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="broadcasterId">The target broadcaster's platform user identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="PlatformClipInfo"/> if a clip is available; otherwise, <see langword="null"/>.</returns>
    ValueTask<PlatformClipInfo?> GetRandomRecentClipAsync(
        Guid workspaceId,
        string broadcasterId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves channel summary metadata for a broadcaster login or user identifier.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="broadcasterLoginOrId">The broadcaster's login username or platform user identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="PlatformChannelSummary"/> if found; otherwise, <see langword="null"/>.</returns>
    ValueTask<PlatformChannelSummary?> GetChannelSummaryAsync(
        Guid workspaceId,
        string broadcasterLoginOrId,
        CancellationToken cancellationToken = default);
}
