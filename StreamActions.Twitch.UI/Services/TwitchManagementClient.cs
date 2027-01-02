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

using Microsoft.Extensions.Options;
using StreamActions.Abstractions.Platforms;
using StreamActions.Abstractions.Plugins;
using StreamActions.Common.Net;
using StreamActions.Twitch.Api.ChannelPoints;
using StreamActions.Twitch.Api.Common;
using StreamActions.Twitch.Api.Polls;
using StreamActions.Twitch.Api.Polls.Objects;
using StreamActions.Twitch.Api.Predictions;
using StreamActions.Twitch.Api.Predictions.Objects;
using StreamActions.Twitch.UI.Abstractions;
using StreamActions.Twitch.UI.EventSub;

namespace StreamActions.Twitch.UI.Services;

/// <summary>
/// Default <see cref="ITwitchManagementClient"/> delegating to <see cref="ITwitchWorkspaceSessionProvider"/>,
/// <see cref="EventSubConnectionPool"/>, <see cref="IChannelPointRedemptionUpdater"/>, and Twitch Helix APIs.
/// </summary>
public sealed class TwitchManagementClient : ITwitchManagementClient
{
    #region Private Fields

    /// <summary>
    /// The workspace-scoped Twitch session provider.
    /// </summary>
    private readonly ITwitchWorkspaceSessionProvider _sessionProvider;

    /// <summary>
    /// The EventSub WebSocket connection pool.
    /// </summary>
    private readonly EventSubConnectionPool _connectionPool;

    /// <summary>
    /// Optional channel point redemption status updater.
    /// </summary>
    private readonly IChannelPointRedemptionUpdater? _redemptionUpdater;

    /// <summary>
    /// Effective EventSub connection pool options.
    /// </summary>
    private readonly EventSubConnectionPoolOptions _poolOptions;

    /// <summary>
    /// Optional EventSub transport synchronizer tracking active mode and revocation health.
    /// </summary>
    private readonly TwitchEventSubTransportSynchronizer? _transportSynchronizer;

    /// <summary>
    /// Optional Conduit coordinator providing shard diagnostics.
    /// </summary>
    private readonly TwitchConduitCoordinator? _conduitCoordinator;

    /// <summary>
    /// Optional platform sharding settings provider exposing the configured public webhook base URL.
    /// </summary>
    private readonly IPlatformShardingSettingsProvider? _shardingSettingsProvider;

    /// <summary>
    /// Optional workspace platform registry used to read and persist per-workspace transport overrides.
    /// </summary>
    private readonly IWorkspacePlatformRegistry? _workspacePlatformRegistry;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchManagementClient"/> class.
    /// </summary>
    /// <param name="sessionProvider">The workspace-scoped Twitch session provider.</param>
    /// <param name="connectionPool">The EventSub connection pool.</param>
    /// <param name="redemptionUpdater">Optional channel point redemption status updater.</param>
    /// <param name="poolOptions">Optional EventSub connection pool configuration.</param>
    /// <param name="transportSynchronizer">Optional EventSub transport synchronizer.</param>
    /// <param name="conduitCoordinator">Optional Twitch Conduit coordinator.</param>
    /// <param name="shardingSettingsProvider">Optional platform sharding settings provider.</param>
    /// <param name="workspacePlatformRegistry">Optional workspace platform registry.</param>
    public TwitchManagementClient(
        ITwitchWorkspaceSessionProvider sessionProvider,
        EventSubConnectionPool connectionPool,
        IChannelPointRedemptionUpdater? redemptionUpdater = null,
        IOptions<EventSubConnectionPoolOptions>? poolOptions = null,
        TwitchEventSubTransportSynchronizer? transportSynchronizer = null,
        TwitchConduitCoordinator? conduitCoordinator = null,
        IPlatformShardingSettingsProvider? shardingSettingsProvider = null,
        IWorkspacePlatformRegistry? workspacePlatformRegistry = null)
    {
        ArgumentNullException.ThrowIfNull(sessionProvider);
        ArgumentNullException.ThrowIfNull(connectionPool);

        this._sessionProvider = sessionProvider;
        this._connectionPool = connectionPool;
        this._redemptionUpdater = redemptionUpdater;
        this._poolOptions = poolOptions?.Value ?? new EventSubConnectionPoolOptions();
        this._transportSynchronizer = transportSynchronizer;
        this._conduitCoordinator = conduitCoordinator;
        this._shardingSettingsProvider = shardingSettingsProvider;
        this._workspacePlatformRegistry = workspacePlatformRegistry;
    }

    #endregion Public Constructors

    #region Public Methods

    /// <inheritdoc />
    public async ValueTask<TwitchConnectionSummary> GetConnectionSummaryAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        int maxPerShard = Math.Clamp(this._poolOptions.MaxSubscriptionsPerShard, 1, EventSubConnectionPoolOptions.TwitchMaxSubscriptionsPerShard);
        int splitThreshold = Math.Clamp(this._poolOptions.ShardSplitThreshold, 1, maxPerShard);
        int maxConnections = Math.Clamp(this._poolOptions.MaxConnectionsPerCredentialPair, 1, EventSubConnectionPoolOptions.TwitchMaxConnectionsPerCredentialPair);

        if (workspaceId == Guid.Empty)
        {
            return new TwitchConnectionSummary(
                IsConnected: false,
                BroadcasterId: null,
                BroadcasterLogin: null,
                Shards: [],
                ShardSplitThreshold: splitThreshold,
                MaxSubscriptionsPerShard: maxPerShard,
                MaxConnectionsPerCredentialPair: maxConnections);
        }

        IReadOnlyList<EventSubShardSnapshot> shards = this._connectionPool.GetWorkspaceShardSnapshots(workspaceId);
        TwitchEventSubRevocationState? revocationState = this._transportSynchronizer?.GetWorkspaceRevocationState(workspaceId);
        TwitchEventSubTransportMode? activeMode = this._transportSynchronizer?.GetWorkspaceMode(workspaceId);

        PlatformShardingSettings? shardingSettings = this._shardingSettingsProvider is not null
            ? await this._shardingSettingsProvider.GetSettingsAsync(cancellationToken).ConfigureAwait(false)
            : null;
        bool hasPublicHttpsWebhook = TwitchEventSubTransportResolver.TryParsePublicHttpsWebhookBaseUri(
            shardingSettings?.PublicWebhookBaseUrl,
            out _);

        string workspaceOverride = "Auto";
        bool isCustomOAuth = false;
        if (this._workspacePlatformRegistry is not null)
        {
            IReadOnlyList<WorkspacePlatformAttachment> attachments = await this._workspacePlatformRegistry
                .GetAttachmentsForPlatformAsync(TwitchWorkspaceSessionProvider.TwitchPlatformId, cancellationToken)
                .ConfigureAwait(false);
            WorkspacePlatformAttachment? match = attachments.FirstOrDefault(a => a.WorkspaceId == workspaceId);
            if (match?.ExtraSettings is { Count: > 0 } extra
                && extra.TryGetValue(TwitchEventSubTransportResolver.WorkspaceTransportModeSettingKey, out string? rawOverride)
                && !string.IsNullOrWhiteSpace(rawOverride))
            {
                TwitchEventSubTransportMode parsed = TwitchEventSubTransportResolver.ParseWorkspaceMode(rawOverride);
                workspaceOverride = parsed switch
                {
                    TwitchEventSubTransportMode.WebSocket => "WebSocket",
                    TwitchEventSubTransportMode.Webhook => "Webhook",
                    TwitchEventSubTransportMode.Auto => "Auto",
                    TwitchEventSubTransportMode.ConduitWebSocket => "Auto",
                    TwitchEventSubTransportMode.ConduitWebhook => "Auto",
                    _ => "Auto",
                };
            }
        }

        TwitchConduitDiagnostics? conduitDiagnostics = null;
        if (this._conduitCoordinator is not null)
        {
            IReadOnlyList<TwitchConduitDiagnosticsSnapshot> snapshots = await this._conduitCoordinator
                .GetDiagnosticsAsync(clientId: null, cancellationToken)
                .ConfigureAwait(false);
            TwitchConduitDiagnosticsSnapshot? first = snapshots.Count > 0 ? snapshots[0] : null;
            if (first is not null)
            {
                conduitDiagnostics = new TwitchConduitDiagnostics(
                    first.ConduitId,
                    first.ScopeKey,
                    first.DesiredShardCount,
                    first.ActiveShardCount,
                    first.PreferredTransportKind,
                    first.ScaleDownCandidateSinceUtc,
                    [
                        .. first.Shards.Select(static s => new TwitchConduitShardDiagnostics(
                            s.ShardIndex,
                            s.OwnerInstanceId,
                            s.TransportKind,
                            s.ShardStatus,
                            s.IsHandingOff,
                            s.LeaseExpiresAtUtc)),
                    ]);
            }
        }

        TwitchWorkspaceSessionLease? appLease = await this._sessionProvider.GetAppSessionAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (appLease is not null)
        {
            await using (appLease.ConfigureAwait(false))
            {
                isCustomOAuth = !appLease.IsInstanceApp;
            }
        }

        TwitchEventSubTransportMode resolvedMode = activeMode ?? TwitchEventSubTransportMode.WebSocket;
        string? webhookUrl = resolvedMode == TwitchEventSubTransportMode.Webhook
            ? TwitchEventSubTransportResolver.BuildDirectWebhookCallbackUrl(shardingSettings?.PublicWebhookBaseUrl, workspaceId)
            : null;
        bool canOverrideTransport = isCustomOAuth && hasPublicHttpsWebhook;

        TwitchWorkspaceSessionLease? lease = await this._sessionProvider.GetSessionAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return new TwitchConnectionSummary(
                IsConnected: false,
                BroadcasterId: null,
                BroadcasterLogin: null,
                Shards: shards,
                ShardSplitThreshold: splitThreshold,
                MaxSubscriptionsPerShard: maxPerShard,
                MaxConnectionsPerCredentialPair: maxConnections,
                TransportMode: resolvedMode,
                WebhookUrl: webhookUrl,
                CanOverrideTransport: canOverrideTransport,
                WorkspaceTransportOverride: workspaceOverride,
                RequiresReauthorization: revocationState?.RequiresReauthorization ?? false,
                PendingResubscribe: revocationState?.PendingResubscribe ?? false,
                ConduitDiagnostics: conduitDiagnostics);
        }

        await using (lease.ConfigureAwait(false))
        {
            bool isConnected = !string.IsNullOrWhiteSpace(lease.BroadcasterId);
            return new TwitchConnectionSummary(
                IsConnected: isConnected,
                BroadcasterId: isConnected ? lease.BroadcasterId : null,
                BroadcasterLogin: isConnected && !string.IsNullOrWhiteSpace(lease.BroadcasterLogin) ? lease.BroadcasterLogin : null,
                Shards: shards,
                ShardSplitThreshold: splitThreshold,
                MaxSubscriptionsPerShard: maxPerShard,
                MaxConnectionsPerCredentialPair: maxConnections,
                TransportMode: resolvedMode,
                WebhookUrl: webhookUrl,
                CanOverrideTransport: canOverrideTransport,
                WorkspaceTransportOverride: workspaceOverride,
                RequiresReauthorization: revocationState?.RequiresReauthorization ?? false,
                PendingResubscribe: revocationState?.PendingResubscribe ?? false,
                ConduitDiagnostics: conduitDiagnostics);
        }
    }

    /// <inheritdoc />
    public async ValueTask SetWorkspaceTransportOverrideAsync(
        Guid workspaceId,
        string transportMode,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty || this._workspacePlatformRegistry is null)
        {
            return;
        }

        TwitchEventSubTransportMode parsed = TwitchEventSubTransportResolver.ParseWorkspaceMode(transportMode);
        string normalized = parsed switch
        {
            TwitchEventSubTransportMode.WebSocket => "WebSocket",
            TwitchEventSubTransportMode.Webhook => "Webhook",
            TwitchEventSubTransportMode.Auto => "Auto",
            TwitchEventSubTransportMode.ConduitWebSocket => "Auto",
            TwitchEventSubTransportMode.ConduitWebhook => "Auto",
            _ => "Auto",
        };

        IReadOnlyList<WorkspacePlatformAttachment> attachments = await this._workspacePlatformRegistry
            .GetAttachmentsForPlatformAsync(TwitchWorkspaceSessionProvider.TwitchPlatformId, cancellationToken)
            .ConfigureAwait(false);
        WorkspacePlatformAttachment? existing = attachments.FirstOrDefault(a => a.WorkspaceId == workspaceId);
        if (existing is null)
        {
            return;
        }

        Dictionary<string, string> settings = new(StringComparer.OrdinalIgnoreCase)
        {
            [TwitchEventSubTransportResolver.WorkspaceTransportModeSettingKey] = normalized,
        };
        await this._workspacePlatformRegistry
            .UpsertPlatformAttachmentAsync(
                workspaceId,
                TwitchWorkspaceSessionProvider.TwitchPlatformId,
                existing.Role,
                existing.PlatformChannelId,
                settings,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask DisconnectEventSubWorkspaceAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            return;
        }

        await this._connectionPool.DisconnectWorkspaceAsync(workspaceId, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<ChannelPointsReward>> GetCustomRewardsAsync(
        Guid workspaceId,
        bool onlyManageable = false,
        CancellationToken cancellationToken = default)
    {
        TwitchWorkspaceSessionLease? lease = await this.AcquireValidLeaseAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return [];
        }

        await using (lease.ConfigureAwait(false))
        {
            ResponseData<ChannelPointsReward>? response = await ChannelPointsReward
                .GetCustomReward(lease.TwitchSession, lease.BroadcasterId, onlyManageableRewards: onlyManageable)
                .ConfigureAwait(false);

            ResponseData<ChannelPointsReward> valid = EnsureSuccess(response, nameof(ChannelPointsReward.GetCustomReward));
            return valid.Data ?? [];
        }
    }

    /// <inheritdoc />
    public async ValueTask<ChannelPointsReward?> CreateCustomRewardAsync(
        Guid workspaceId,
        ChannelPointsRewardCreationParameters parameters,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(parameters);

        TwitchWorkspaceSessionLease? lease = await this.AcquireValidLeaseAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return null;
        }

        await using (lease.ConfigureAwait(false))
        {
            ResponseData<ChannelPointsReward>? response = await ChannelPointsReward
                .CreateCustomReward(lease.TwitchSession, lease.BroadcasterId, parameters)
                .ConfigureAwait(false);

            ResponseData<ChannelPointsReward> valid = EnsureSuccess(response, nameof(ChannelPointsReward.CreateCustomReward));
            return valid.Data is { Count: > 0 } data ? data[0] : null;
        }
    }

    /// <inheritdoc />
    public async ValueTask<ChannelPointsReward?> UpdateCustomRewardAsync(
        Guid workspaceId,
        Guid rewardId,
        ChannelPointsRewardUpdateParameters parameters,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        if (rewardId == Guid.Empty)
        {
            throw new ArgumentException("Reward identifier cannot be empty.", nameof(rewardId));
        }

        TwitchWorkspaceSessionLease? lease = await this.AcquireValidLeaseAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return null;
        }

        await using (lease.ConfigureAwait(false))
        {
            ResponseData<ChannelPointsReward>? response = await ChannelPointsReward
                .UpdateCustomReward(lease.TwitchSession, lease.BroadcasterId, rewardId, parameters)
                .ConfigureAwait(false);

            ResponseData<ChannelPointsReward> valid = EnsureSuccess(response, nameof(ChannelPointsReward.UpdateCustomReward));
            return valid.Data is { Count: > 0 } data ? data[0] : null;
        }
    }

    /// <inheritdoc />
    public async ValueTask<bool> DeleteCustomRewardAsync(
        Guid workspaceId,
        Guid rewardId,
        CancellationToken cancellationToken = default)
    {
        if (rewardId == Guid.Empty)
        {
            return false;
        }

        TwitchWorkspaceSessionLease? lease = await this.AcquireValidLeaseAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return false;
        }

        await using (lease.ConfigureAwait(false))
        {
            JsonApiResponse? response = await ChannelPointsReward
                .DeleteCustomReward(lease.TwitchSession, lease.BroadcasterId, rewardId)
                .ConfigureAwait(false);

            return response is not null && response.IsSuccessStatusCode;
        }
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<ChannelPointsRedemption>> GetRedemptionsAsync(
        Guid workspaceId,
        Guid rewardId,
        ChannelPointsRedemption.RedemptionStatus status = ChannelPointsRedemption.RedemptionStatus.Unfulfilled,
        CancellationToken cancellationToken = default)
    {
        if (rewardId == Guid.Empty)
        {
            return [];
        }

        TwitchWorkspaceSessionLease? lease = await this.AcquireValidLeaseAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return [];
        }

        await using (lease.ConfigureAwait(false))
        {
            ResponseData<ChannelPointsRedemption>? response = await ChannelPointsRedemption
                .GetCustomRewardRedemption(lease.TwitchSession, lease.BroadcasterId, rewardId, status)
                .ConfigureAwait(false);

            ResponseData<ChannelPointsRedemption> valid = EnsureSuccess(response, nameof(ChannelPointsRedemption.GetCustomRewardRedemption));
            return valid.Data ?? [];
        }
    }

    /// <inheritdoc />
    public async ValueTask<bool> UpdateRedemptionStatusAsync(
        Guid workspaceId,
        Guid rewardId,
        Guid redemptionId,
        bool fulfill,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty || rewardId == Guid.Empty || redemptionId == Guid.Empty)
        {
            return false;
        }

        if (this._redemptionUpdater is not null)
        {
            return await this._redemptionUpdater
                .UpdateRedemptionStatusAsync(workspaceId, string.Empty, rewardId, redemptionId, fulfill, cancellationToken)
                .ConfigureAwait(false);
        }

        TwitchWorkspaceSessionLease? lease = await this.AcquireValidLeaseAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return false;
        }

        await using (lease.ConfigureAwait(false))
        {
            ResponseData<ChannelPointsRedemption>? response = await ChannelPointsRedemption
                .UpdateRedemptionStatus(
                    lease.TwitchSession,
                    [redemptionId],
                    lease.BroadcasterId,
                    rewardId,
                    new ChannelPointsRedemptionUpdateParameters
                    {
                        Status = fulfill
                            ? ChannelPointsRedemption.RedemptionStatus.Fulfilled
                            : ChannelPointsRedemption.RedemptionStatus.Canceled,
                    })
                .ConfigureAwait(false);

            return response is not null && response.IsSuccessStatusCode;
        }
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<Prediction>> GetPredictionsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        TwitchWorkspaceSessionLease? lease = await this.AcquireValidLeaseAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return [];
        }

        await using (lease.ConfigureAwait(false))
        {
            ResponseData<Prediction>? response = await Prediction
                .GetPredictions(lease.TwitchSession, lease.BroadcasterId)
                .ConfigureAwait(false);

            ResponseData<Prediction> valid = EnsureSuccess(response, nameof(Prediction.GetPredictions));
            return valid.Data ?? [];
        }
    }

    /// <inheritdoc />
    public async ValueTask<Prediction?> CreatePredictionAsync(
        Guid workspaceId,
        PredictionCreationParameters parameters,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(parameters);

        TwitchWorkspaceSessionLease? lease = await this.AcquireValidLeaseAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return null;
        }

        await using (lease.ConfigureAwait(false))
        {
            PredictionCreationParameters resolvedParameters = string.IsNullOrWhiteSpace(parameters.BroadcasterId)
                ? parameters with { BroadcasterId = lease.BroadcasterId }
                : parameters;

            ResponseData<Prediction>? response = await Prediction
                .CreatePrediction(lease.TwitchSession, resolvedParameters)
                .ConfigureAwait(false);

            ResponseData<Prediction> valid = EnsureSuccess(response, nameof(Prediction.CreatePrediction));
            return valid.Data is { Count: > 0 } data ? data[0] : null;
        }
    }

    /// <inheritdoc />
    public async ValueTask<Prediction?> EndPredictionAsync(
        Guid workspaceId,
        Guid predictionId,
        Prediction.PredictionStatus status,
        Guid? winningOutcomeId = null,
        CancellationToken cancellationToken = default)
    {
        if (predictionId == Guid.Empty)
        {
            throw new ArgumentException("Prediction identifier cannot be empty.", nameof(predictionId));
        }

        TwitchWorkspaceSessionLease? lease = await this.AcquireValidLeaseAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return null;
        }

        await using (lease.ConfigureAwait(false))
        {
            ResponseData<Prediction>? response = await Prediction
                .EndPrediction(
                    lease.TwitchSession,
                    new PredictionEndParameters
                    {
                        BroadcasterId = lease.BroadcasterId,
                        Id = predictionId,
                        Status = status,
                        WinningOutcomeId = winningOutcomeId,
                    })
                .ConfigureAwait(false);

            ResponseData<Prediction> valid = EnsureSuccess(response, nameof(Prediction.EndPrediction));
            return valid.Data is { Count: > 0 } data ? data[0] : null;
        }
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<Poll>> GetPollsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        TwitchWorkspaceSessionLease? lease = await this.AcquireValidLeaseAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return [];
        }

        await using (lease.ConfigureAwait(false))
        {
            ResponseData<Poll>? response = await Poll
                .GetPolls(lease.TwitchSession, lease.BroadcasterId)
                .ConfigureAwait(false);

            ResponseData<Poll> valid = EnsureSuccess(response, nameof(Poll.GetPolls));
            return valid.Data ?? [];
        }
    }

    /// <inheritdoc />
    public async ValueTask<Poll?> CreatePollAsync(
        Guid workspaceId,
        PollCreationParameters parameters,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(parameters);

        TwitchWorkspaceSessionLease? lease = await this.AcquireValidLeaseAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return null;
        }

        await using (lease.ConfigureAwait(false))
        {
            PollCreationParameters resolvedParameters = string.IsNullOrWhiteSpace(parameters.BroadcasterId)
                ? parameters with { BroadcasterId = lease.BroadcasterId }
                : parameters;

            ResponseData<Poll>? response = await Poll
                .CreatePoll(lease.TwitchSession, resolvedParameters)
                .ConfigureAwait(false);

            ResponseData<Poll> valid = EnsureSuccess(response, nameof(Poll.CreatePoll));
            return valid.Data is { Count: > 0 } data ? data[0] : null;
        }
    }

    /// <inheritdoc />
    public async ValueTask<Poll?> EndPollAsync(
        Guid workspaceId,
        string pollId,
        Poll.PollStatus status,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pollId);

        TwitchWorkspaceSessionLease? lease = await this.AcquireValidLeaseAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return null;
        }

        await using (lease.ConfigureAwait(false))
        {
            ResponseData<Poll>? response = await Poll
                .EndPoll(
                    lease.TwitchSession,
                    new PollEndParameters
                    {
                        BroadcasterId = lease.BroadcasterId,
                        Id = pollId.Trim(),
                        Status = status,
                    })
                .ConfigureAwait(false);

            ResponseData<Poll> valid = EnsureSuccess(response, nameof(Poll.EndPoll));
            return valid.Data is { Count: > 0 } data ? data[0] : null;
        }
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Acquires a valid <see cref="TwitchWorkspaceSessionLease"/> with a non-empty broadcaster identifier.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The active lease, or <see langword="null"/> if unavailable.</returns>
    private async ValueTask<TwitchWorkspaceSessionLease?> AcquireValidLeaseAsync(
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        if (workspaceId == Guid.Empty)
        {
            return null;
        }

        TwitchWorkspaceSessionLease? lease = await this._sessionProvider.GetSessionAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(lease.BroadcasterId))
        {
            await lease.DisposeAsync().ConfigureAwait(false);
            return null;
        }

        return lease;
    }

    /// <summary>
    /// Validates that a Helix API response succeeded without exposing credentials.
    /// </summary>
    /// <typeparam name="TResponse">The response type deriving from <see cref="JsonApiResponse"/>.</typeparam>
    /// <param name="response">The Helix response instance.</param>
    /// <param name="operationName">The calling operation name.</param>
    /// <returns>The validated <typeparamref name="TResponse"/>.</returns>
    private static TResponse EnsureSuccess<TResponse>(TResponse? response, string operationName)
        where TResponse : JsonApiResponse
    {
        if (response is null)
        {
            throw new InvalidOperationException($"Twitch Helix request '{operationName}' returned an empty response.");
        }

        if (!response.IsSuccessStatusCode)
        {
            string message = string.IsNullOrWhiteSpace(response.Message) ? response.Error : response.Message;
            throw new InvalidOperationException($"Twitch Helix request '{operationName}' failed with status {(int)response.Status} ({response.Status}): {message}");
        }

        return response;
    }

    #endregion Private Methods
}
