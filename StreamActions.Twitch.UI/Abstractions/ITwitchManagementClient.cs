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

using StreamActions.Abstractions.Plugins;
using StreamActions.Twitch.Api.ChannelPoints;
using StreamActions.Twitch.Api.Polls;
using StreamActions.Twitch.Api.Polls.Objects;
using StreamActions.Twitch.Api.Predictions;
using StreamActions.Twitch.Api.Predictions.Objects;
using StreamActions.Twitch.UI.EventSub;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Twitch.UI.Abstractions;

/// <summary>
/// Represents diagnostic state for a single Twitch EventSub Conduit shard lease.
/// </summary>
/// <param name="ShardIndex">The zero-based shard index.</param>
/// <param name="OwnerInstanceId">The owning source node instance identifier, or <see langword="null"/> if unowned.</param>
/// <param name="TransportKind">The shard transport mechanism.</param>
/// <param name="ShardStatus">The optional provider-reported shard status string.</param>
/// <param name="IsHandingOff">Whether the shard is currently marked for graceful handoff.</param>
/// <param name="LeaseExpiresAtUtc">The UTC expiration timestamp of the shard lease.</param>
public sealed record TwitchConduitShardDiagnostics(
    int ShardIndex,
    string? OwnerInstanceId,
    PlatformShardTransportKind TransportKind,
    string? ShardStatus,
    bool IsHandingOff,
    DateTimeOffset LeaseExpiresAtUtc);

/// <summary>
/// Represents diagnostic state for a managed Twitch EventSub Conduit and its shards.
/// </summary>
/// <param name="ConduitId">The Twitch Conduit identifier.</param>
/// <param name="ScopeKey">The owning Twitch client identifier.</param>
/// <param name="DesiredShardCount">The desired shard count.</param>
/// <param name="ActiveShardCount">The active provisioned shard count on Twitch.</param>
/// <param name="PreferredTransportKind">The preferred shard transport mechanism.</param>
/// <param name="ScaleDownCandidateSinceUtc">The optional UTC timestamp when scale-down cooldown began.</param>
/// <param name="Shards">The shard lease diagnostic entries.</param>
public sealed record TwitchConduitDiagnostics(
    string? ConduitId,
    string ScopeKey,
    int DesiredShardCount,
    int ActiveShardCount,
    PlatformShardTransportKind PreferredTransportKind,
    DateTimeOffset? ScaleDownCandidateSinceUtc,
    IReadOnlyList<TwitchConduitShardDiagnostics> Shards);

/// <summary>
/// Represents a point-in-time summary of a workspace's Twitch session and EventSub WebSocket shard pool state.
/// </summary>
/// <param name="IsConnected">Whether an authorized broadcaster session is available for the workspace.</param>
/// <param name="BroadcasterId">The Twitch broadcaster user identifier when connected, or <see langword="null"/>.</param>
/// <param name="BroadcasterLogin">The Twitch broadcaster login name when connected, or <see langword="null"/>.</param>
/// <param name="Shards">Active EventSub WebSocket shard snapshots serving the workspace.</param>
/// <param name="ShardSplitThreshold">The configured subscription threshold per shard that triggers proactive shard splitting.</param>
/// <param name="MaxSubscriptionsPerShard">The configured maximum subscriptions permitted per shard.</param>
/// <param name="MaxConnectionsPerCredentialPair">The configured maximum concurrent WebSocket connections per credential pair.</param>
/// <param name="TransportMode">The active concrete EventSub transport mode for the workspace.</param>
/// <param name="WebhookUrl">The direct per-workspace webhook callback URL when Direct Webhook transport is active.</param>
/// <param name="CanOverrideTransport">Whether the workspace can choose its EventSub transport override (custom OAuth app with public HTTPS webhooks enabled).</param>
/// <param name="WorkspaceTransportOverride">The persisted workspace transport override (<c>Auto</c>, <c>WebSocket</c>, or <c>Webhook</c>).</param>
/// <param name="RequiresReauthorization">Whether Twitch revoked authorization or removed a user, requiring reauthorization.</param>
/// <param name="PendingResubscribe">Whether notification delivery failures triggered a pending resubscription retry.</param>
/// <param name="ConduitDiagnostics">Optional Conduit shard diagnostics for Root or global administrators.</param>
[SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "WebhookUrl is displayed verbatim in read-only copyable UI inputs.")]
[SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "WebhookUrl is displayed verbatim in read-only copyable UI inputs.")]
public sealed record TwitchConnectionSummary(
    bool IsConnected,
    string? BroadcasterId,
    string? BroadcasterLogin,
    IReadOnlyList<EventSubShardSnapshot> Shards,
    int ShardSplitThreshold,
    int MaxSubscriptionsPerShard,
    int MaxConnectionsPerCredentialPair,
    TwitchEventSubTransportMode TransportMode = TwitchEventSubTransportMode.WebSocket,
    string? WebhookUrl = null,
    bool CanOverrideTransport = false,
    string WorkspaceTransportOverride = "Auto",
    bool RequiresReauthorization = false,
    bool PendingResubscribe = false,
    TwitchConduitDiagnostics? ConduitDiagnostics = null);

/// <summary>
/// Scoped UI management facade for inspecting EventSub shards and managing Twitch Channel Points, Redemptions, Predictions, and Polls.
/// </summary>
public interface ITwitchManagementClient
{
    /// <summary>
    /// Retrieves the Twitch connection and EventSub shard summary for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="TwitchConnectionSummary"/> describing connection and shard state.</returns>
    ValueTask<TwitchConnectionSummary> GetConnectionSummaryAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Disconnects and cleans up EventSub WebSocket shards and tracked subscriptions for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous cleanup operation.</returns>
    ValueTask DisconnectEventSubWorkspaceAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Persists the workspace EventSub transport override (<c>Auto</c>, <c>WebSocket</c>, or <c>Webhook</c>) for custom OAuth apps.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="transportMode">The selected transport override (<c>Auto</c>, <c>WebSocket</c>, or <c>Webhook</c>).</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous save operation.</returns>
    ValueTask SetWorkspaceTransportOverrideAsync(
        Guid workspaceId,
        string transportMode,
        CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;

    /// <summary>
    /// Retrieves custom Channel Points rewards for the workspace's Twitch channel.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="onlyManageable">Whether to return only rewards manageable by the current client application.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of <see cref="ChannelPointsReward"/> entries.</returns>
    ValueTask<IReadOnlyList<ChannelPointsReward>> GetCustomRewardsAsync(
        Guid workspaceId,
        bool onlyManageable = false,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates a new custom Channel Points reward on the workspace's Twitch channel.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="parameters">The reward creation parameters.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The created <see cref="ChannelPointsReward"/>, or <see langword="null"/> if no session is available.</returns>
    ValueTask<ChannelPointsReward?> CreateCustomRewardAsync(
        Guid workspaceId,
        ChannelPointsRewardCreationParameters parameters,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates an existing custom Channel Points reward on the workspace's Twitch channel.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="rewardId">The custom reward identifier.</param>
    /// <param name="parameters">The reward update parameters.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated <see cref="ChannelPointsReward"/>, or <see langword="null"/> if no session is available.</returns>
    ValueTask<ChannelPointsReward?> UpdateCustomRewardAsync(
        Guid workspaceId,
        Guid rewardId,
        ChannelPointsRewardUpdateParameters parameters,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a custom Channel Points reward from the workspace's Twitch channel.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="rewardId">The custom reward identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the reward was deleted; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> DeleteCustomRewardAsync(
        Guid workspaceId,
        Guid rewardId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves redemptions for the specified custom reward filtered by <paramref name="status"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="rewardId">The custom reward identifier.</param>
    /// <param name="status">The redemption status filter.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of <see cref="ChannelPointsRedemption"/> entries.</returns>
    ValueTask<IReadOnlyList<ChannelPointsRedemption>> GetRedemptionsAsync(
        Guid workspaceId,
        Guid rewardId,
        ChannelPointsRedemption.RedemptionStatus status = ChannelPointsRedemption.RedemptionStatus.Unfulfilled,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates the status of a pending Channel Points redemption to fulfilled or canceled (refunded).
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="rewardId">The custom reward identifier.</param>
    /// <param name="redemptionId">The redemption identifier.</param>
    /// <param name="fulfill"><see langword="true"/> to fulfill; <see langword="false"/> to cancel and refund points.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the redemption was updated; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> UpdateRedemptionStatusAsync(
        Guid workspaceId,
        Guid rewardId,
        Guid redemptionId,
        bool fulfill,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves Channel Points predictions for the workspace's Twitch channel.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of <see cref="Prediction"/> entries.</returns>
    ValueTask<IReadOnlyList<Prediction>> GetPredictionsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates a new Channel Points prediction on the workspace's Twitch channel.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="parameters">The prediction creation parameters.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The created <see cref="Prediction"/>, or <see langword="null"/> if no session is available.</returns>
    ValueTask<Prediction?> CreatePredictionAsync(
        Guid workspaceId,
        PredictionCreationParameters parameters,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Locks, resolves, or cancels an active Channel Points prediction.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="predictionId">The prediction identifier.</param>
    /// <param name="status">The target prediction status.</param>
    /// <param name="winningOutcomeId">The winning outcome identifier when <paramref name="status"/> is <see cref="Prediction.PredictionStatus.Resolved"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated <see cref="Prediction"/>, or <see langword="null"/> if no session is available.</returns>
    ValueTask<Prediction?> EndPredictionAsync(
        Guid workspaceId,
        Guid predictionId,
        Prediction.PredictionStatus status,
        Guid? winningOutcomeId = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves native Twitch polls for the workspace's Twitch channel.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of <see cref="Poll"/> entries.</returns>
    ValueTask<IReadOnlyList<Poll>> GetPollsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates a new native Twitch poll on the workspace's Twitch channel.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="parameters">The poll creation parameters.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The created <see cref="Poll"/>, or <see langword="null"/> if no session is available.</returns>
    ValueTask<Poll?> CreatePollAsync(
        Guid workspaceId,
        PollCreationParameters parameters,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Terminates or archives an active native Twitch poll.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="pollId">The poll identifier.</param>
    /// <param name="status">The target poll status (<see cref="Poll.PollStatus.Terminated"/> or <see cref="Poll.PollStatus.Archived"/>).</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated <see cref="Poll"/>, or <see langword="null"/> if no session is available.</returns>
    ValueTask<Poll?> EndPollAsync(
        Guid workspaceId,
        string pollId,
        Poll.PollStatus status,
        CancellationToken cancellationToken = default);
}
