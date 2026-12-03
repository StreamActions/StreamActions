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
/// Categorizes the native platform shoutout dispatch outcome.
/// </summary>
public enum NativeShoutoutOutcome
{
    /// <summary>
    /// The native shoutout was accepted immediately by the platform provider.
    /// </summary>
    Sent = 0,

    /// <summary>
    /// The 2-minute global cooldown was active and the shoutout was placed in the FIFO queue.
    /// </summary>
    QueuedGlobalCooldown = 1,

    /// <summary>
    /// The target broadcaster is already in the FIFO queue for this channel.
    /// </summary>
    DeduplicatedAlreadyQueued = 2,

    /// <summary>
    /// The target broadcaster is still within the 60-minute per-target cooldown and was skipped.
    /// </summary>
    SkippedTargetCooldown = 3,

    /// <summary>
    /// The platform provider returned a rate-limit response and the shoutout was queued for retry.
    /// </summary>
    RequeuedRateLimited = 4,

    /// <summary>
    /// No <see cref="IRaidShoutoutPlatformProvider"/> or target broadcaster identifier was available.
    /// </summary>
    SkippedUnavailable = 5,

    /// <summary>
    /// The platform provider rejected the native shoutout without a rate-limit indicator.
    /// </summary>
    Failed = 6,
}

/// <summary>
/// Input parameters for an automatic raid shoutout triggered by an incoming raid event.
/// </summary>
/// <param name="WorkspaceId">The workspace identifier.</param>
/// <param name="PlatformId">The platform identifier.</param>
/// <param name="FromBroadcasterId">The host channel/broadcaster identifier.</param>
/// <param name="ChannelName">The host channel name.</param>
/// <param name="ToBroadcasterId">The raiding broadcaster's platform user identifier.</param>
/// <param name="TargetLogin">The raiding broadcaster's login username.</param>
/// <param name="TargetDisplayName">The raiding broadcaster's display name.</param>
/// <param name="ViewerCount">The incoming raid viewer count.</param>
public sealed record RaidAutoShoutoutRequest(
    Guid WorkspaceId,
    string PlatformId,
    string FromBroadcasterId,
    string ChannelName,
    string ToBroadcasterId,
    string TargetLogin,
    string TargetDisplayName,
    int ViewerCount = 0);

/// <summary>
/// Input parameters for a manual <c>!so &lt;streamer&gt;</c> shoutout command invocation.
/// </summary>
/// <param name="WorkspaceId">The workspace identifier.</param>
/// <param name="PlatformId">The platform identifier.</param>
/// <param name="FromBroadcasterId">The host channel/broadcaster identifier.</param>
/// <param name="ChannelName">The host channel name.</param>
/// <param name="TargetLoginOrId">The target streamer's login handle or platform user identifier.</param>
/// <param name="RequestedByDisplayName">Optional display name of the moderator/broadcaster invoking the shoutout.</param>
public sealed record ManualShoutoutRequest(
    Guid WorkspaceId,
    string PlatformId,
    string FromBroadcasterId,
    string ChannelName,
    string TargetLoginOrId,
    string? RequestedByDisplayName = null);

/// <summary>
/// Represents the combined outcome of chat template shoutout dispatch, native platform shoutout, and overlay clip highlight trigger.
/// </summary>
/// <param name="ChatDispatched">Whether a chat shoutout message was dispatched via <see cref="IOutboundChatDispatcher"/>.</param>
/// <param name="RenderedChatMessage">The evaluated chat shoutout message, if any.</param>
/// <param name="NativeStatus">The native shoutout queue/dispatch status.</param>
/// <param name="ClipTriggered">Whether a recent clip highlight was fetched and triggered on the overlay.</param>
/// <param name="Clip">The featured clip metadata when <paramref name="ClipTriggered"/> is <see langword="true"/>.</param>
/// <param name="ErrorMessage">Optional diagnostic error message.</param>
public sealed record RaidShoutoutExecutionResult(
    bool ChatDispatched,
    string? RenderedChatMessage,
    NativeShoutoutOutcome NativeStatus,
    bool ClipTriggered,
    PlatformClipInfo? Clip = null,
    string? ErrorMessage = null);

/// <summary>
/// Coordinates combined chat shoutouts, rate-limit-aware native platform shoutout queues
/// (2-minute global cooldown, 60-minute per-target cooldown), and random recent clip overlay triggers.
/// </summary>
public interface IRaidShoutoutService
{
    /// <summary>
    /// Executes an automatic raid shoutout combining chat template dispatch, native shoutout send/queue, and optional clip overlay trigger.
    /// </summary>
    /// <param name="request">The raid auto-shoutout request.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="RaidShoutoutExecutionResult"/> describing all three actions.</returns>
    ValueTask<RaidShoutoutExecutionResult> ExecuteRaidAutoShoutoutAsync(
        RaidAutoShoutoutRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Executes a manual <c>!so &lt;streamer&gt;</c> shoutout combining chat template dispatch, native shoutout send/queue, and optional clip overlay trigger.
    /// </summary>
    /// <param name="request">The manual shoutout request.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="RaidShoutoutExecutionResult"/> describing all three actions.</returns>
    ValueTask<RaidShoutoutExecutionResult> ExecuteManualShoutoutAsync(
        ManualShoutoutRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Drains queued native shoutouts in FIFO order whenever their 2-minute global cooldown window has elapsed.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The number of queued native shoutouts successfully sent during this pass.</returns>
    ValueTask<int> ProcessQueuedShoutoutsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the number of native shoutouts currently queued for a workspace channel.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="fromBroadcasterId">The host broadcaster identifier.</param>
    /// <returns>The queued shoutout count.</returns>
    int GetQueuedCount(Guid workspaceId, string platformId, string fromBroadcasterId);
}
