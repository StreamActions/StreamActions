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

using StreamActions.Core.Commands;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Polls;
using StreamActions.Core.Queues;
using StreamActions.Core.Raffles;

namespace StreamActions.Core.Platforms;

/// <summary>
/// Default <see cref="IPlatformEngagementBridge"/> delegating to core identity, command, queue, raffle, poll, and loyalty services.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="PlatformEngagementBridge"/> class.
/// </remarks>
/// <param name="viewerIdentityService">Optional viewer identity service.</param>
/// <param name="commandRepository">Optional custom command repository.</param>
/// <param name="viewerQueueService">Optional viewer queue service.</param>
/// <param name="raffleService">Optional raffle service.</param>
/// <param name="pollService">Optional poll service.</param>
/// <param name="loyaltyStoreService">Optional loyalty store service.</param>
public sealed class PlatformEngagementBridge(
    IViewerIdentityService? viewerIdentityService = null,
    ICommandRepository? commandRepository = null,
    IViewerQueueService? viewerQueueService = null,
    IRaffleService? raffleService = null,
    IPollService? pollService = null,
    ILoyaltyStoreService? loyaltyStoreService = null) : IPlatformEngagementBridge
{
    /// <summary>
    /// Optional viewer identity resolution service.
    /// </summary>
    private readonly IViewerIdentityService? _viewerIdentityService = viewerIdentityService;

    /// <summary>
    /// Optional custom command repository.
    /// </summary>
    private readonly ICommandRepository? _commandRepository = commandRepository;

    /// <summary>
    /// Optional viewer queue service.
    /// </summary>
    private readonly IViewerQueueService? _viewerQueueService = viewerQueueService;

    /// <summary>
    /// Optional raffle service.
    /// </summary>
    private readonly IRaffleService? _raffleService = raffleService;

    /// <summary>
    /// Optional poll service.
    /// </summary>
    private readonly IPollService? _pollService = pollService;

    /// <summary>
    /// Optional loyalty store redemption service.
    /// </summary>
    private readonly ILoyaltyStoreService? _loyaltyStoreService = loyaltyStoreService;

    /// <inheritdoc/>
    public async ValueTask<Guid?> ResolveViewerProfileIdAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        CancellationToken cancellationToken = default) => workspaceId == Guid.Empty
            || string.IsNullOrWhiteSpace(platformId)
            || string.IsNullOrWhiteSpace(platformUserId)
            || this._viewerIdentityService is null
            ? null
            : await this._viewerIdentityService
            .ResolveProfileIdAsync(workspaceId, platformId, platformUserId, cancellationToken)
            .ConfigureAwait(false);

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<PlatformSlashCommandDescriptor>> GetDiscordSlashCommandsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty || this._commandRepository is null)
        {
            return [];
        }

        IReadOnlyList<CustomCommand> commands = await this._commandRepository
            .GetCommandsAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);

        return
        [
            .. commands
                .Where(static c => c.ExposeAsDiscordSlashCommand && !string.IsNullOrWhiteSpace(c.Trigger))
                .OrderBy(static c => c.Trigger, StringComparer.OrdinalIgnoreCase)
                .Select(static c => new PlatformSlashCommandDescriptor(
                    c.Id,
                    c.Trigger.Trim(),
                    c.IsEnabled,
                    c.Metadata?.AllowedPlatforms is { Count: > 0 } allowed
                        ? [.. allowed]
                        : null)),
        ];
    }

    /// <inheritdoc/>
    public async ValueTask<PlatformEngagementActionResult> JoinQueueAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        string displayName,
        Guid? queueId = null,
        string? note = null,
        PlatformUserDesignations designations = PlatformUserDesignations.None,
        IReadOnlyCollection<string>? discordRoleIds = null,
        CancellationToken cancellationToken = default)
    {
        if (this._viewerQueueService is null)
        {
            return new PlatformEngagementActionResult(false, "service_unavailable", "Viewer queue service is unavailable.");
        }

        Guid targetQueueId = queueId ?? Guid.Empty;
        if (targetQueueId == Guid.Empty)
        {
            WorkspaceViewerQueue? activeQueue = await this._viewerQueueService
                .GetPrimaryActiveAsync(workspaceId, includeEntries: false, cancellationToken)
                .ConfigureAwait(false);
            if (activeQueue is null)
            {
                return new PlatformEngagementActionResult(false, "no_active_queue", "No active viewer queue is currently open.");
            }

            targetQueueId = activeQueue.Id;
        }

        ViewerQueueJoinResult result = await this._viewerQueueService
            .JoinAsync(
                new ViewerQueueJoinRequest(
                    workspaceId,
                    targetQueueId,
                    platformId,
                    platformUserId,
                    displayName,
                    Note: note,
                    IsNonChatChannel: true,
                    Designations: designations,
                    DiscordRoleIds: discordRoleIds),
                cancellationToken)
            .ConfigureAwait(false);

        return new PlatformEngagementActionResult(
            result.Succeeded,
            result.FailureReason,
            result.Succeeded ? $"Joined queue '{result.Queue?.Title ?? "Queue"}'." : result.FailureReason);
    }

    /// <inheritdoc/>
    public async ValueTask<PlatformEngagementActionResult> LeaveQueueAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        Guid? queueId = null,
        CancellationToken cancellationToken = default)
    {
        if (this._viewerQueueService is null)
        {
            return new PlatformEngagementActionResult(false, "service_unavailable", "Viewer queue service is unavailable.");
        }

        Guid targetQueueId = queueId ?? Guid.Empty;
        if (targetQueueId == Guid.Empty)
        {
            WorkspaceViewerQueue? activeQueue = await this._viewerQueueService
                .GetPrimaryActiveAsync(workspaceId, includeEntries: false, cancellationToken)
                .ConfigureAwait(false);
            if (activeQueue is null)
            {
                return new PlatformEngagementActionResult(false, "no_active_queue", "No active viewer queue is currently open.");
            }

            targetQueueId = activeQueue.Id;
        }

        ViewerQueueLeaveResult result = await this._viewerQueueService
            .LeaveAsync(workspaceId, targetQueueId, platformId, platformUserId, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        return new PlatformEngagementActionResult(
            result.Succeeded,
            result.FailureReason,
            result.Succeeded ? "Left the viewer queue." : result.FailureReason);
    }

    /// <inheritdoc/>
    public async ValueTask<PlatformEngagementActionResult> EnterRaffleAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        string displayName,
        Guid? raffleId = null,
        int requestedEntries = 1,
        PlatformUserDesignations designations = PlatformUserDesignations.None,
        IReadOnlyCollection<string>? discordRoleIds = null,
        CancellationToken cancellationToken = default)
    {
        if (this._raffleService is null)
        {
            return new PlatformEngagementActionResult(false, "service_unavailable", "Raffle service is unavailable.");
        }

        Guid targetRaffleId = raffleId ?? Guid.Empty;
        if (targetRaffleId == Guid.Empty)
        {
            WorkspaceRaffle? activeRaffle = await this._raffleService
                .GetPrimaryActiveAsync(workspaceId, includeDetails: false, cancellationToken)
                .ConfigureAwait(false);
            if (activeRaffle is null)
            {
                return new PlatformEngagementActionResult(false, "no_active_raffle", "No active raffle is currently open.");
            }

            targetRaffleId = activeRaffle.Id;
        }

        RaffleEnterResult result = await this._raffleService
            .EnterAsync(
                new RaffleEnterRequest(
                    workspaceId,
                    targetRaffleId,
                    platformId,
                    platformUserId,
                    displayName,
                    RequestedEntries: Math.Max(1, requestedEntries),
                    IsNonChatChannel: true,
                    Designations: designations,
                    DiscordRoleIds: discordRoleIds),
                cancellationToken)
            .ConfigureAwait(false);

        return new PlatformEngagementActionResult(
            result.Succeeded,
            result.FailureReason,
            result.Succeeded ? $"Entered raffle '{result.Raffle?.Title ?? "Raffle"}'." : result.FailureReason);
    }

    /// <inheritdoc/>
    public async ValueTask<PlatformEngagementActionResult> CastPollVoteAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        string displayName,
        Guid? pollId = null,
        IReadOnlyList<Guid>? optionIds = null,
        string? input = null,
        PlatformUserDesignations designations = PlatformUserDesignations.None,
        IReadOnlyCollection<string>? discordRoleIds = null,
        CancellationToken cancellationToken = default)
    {
        if (this._pollService is null)
        {
            return new PlatformEngagementActionResult(false, "service_unavailable", "Poll service is unavailable.");
        }

        Guid targetPollId = pollId ?? Guid.Empty;
        if (targetPollId == Guid.Empty)
        {
            WorkspacePoll? activePoll = await this._pollService
                .GetPrimaryActiveAsync(workspaceId, includeDetails: false, cancellationToken)
                .ConfigureAwait(false);
            if (activePoll is null)
            {
                return new PlatformEngagementActionResult(false, "no_active_poll", "No active poll is currently open.");
            }

            targetPollId = activePoll.Id;
        }

        PollVoteResult result = optionIds is { Count: > 0 }
            ? await this._pollService
                .CastVoteByOptionIdsAsync(
                    new PollVoteByOptionIdsRequest(
                        workspaceId,
                        targetPollId,
                        optionIds,
                        platformId,
                        platformUserId,
                        displayName,
                        IsNonChatChannel: true,
                        Designations: designations,
                        DiscordRoleIds: discordRoleIds),
                    cancellationToken)
                .ConfigureAwait(false)
            : await this._pollService
                .CastVoteFromInputAsync(
                    new PollVoteFromInputRequest(
                        workspaceId,
                        targetPollId,
                        input ?? string.Empty,
                        platformId,
                        platformUserId,
                        displayName,
                        IsBareChatMessage: false,
                        IsNonChatChannel: true,
                        Designations: designations,
                        DiscordRoleIds: discordRoleIds),
                    cancellationToken)
                .ConfigureAwait(false);

        return new PlatformEngagementActionResult(
            result.Succeeded,
            result.FailureReason,
            result.Succeeded ? "Vote recorded." : result.FailureReason);
    }

    /// <inheritdoc/>
    public async ValueTask<PlatformEngagementActionResult> RedeemLoyaltyStoreItemAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        string username,
        string displayName,
        string itemSlug,
        string? userInput = null,
        string? channelId = null,
        string? channelName = null,
        PlatformUserDesignations designations = PlatformUserDesignations.None,
        CancellationToken cancellationToken = default)
    {
        if (this._loyaltyStoreService is null)
        {
            return new PlatformEngagementActionResult(false, "service_unavailable", "Loyalty store service is unavailable.");
        }

        LoyaltyRedemptionResult result = await this._loyaltyStoreService
            .RedeemAsync(
                new LoyaltyRedemptionRequest(
                    workspaceId,
                    platformId,
                    platformUserId,
                    username,
                    displayName,
                    itemSlug,
                    UserInput: userInput,
                    ChannelId: channelId,
                    ChannelName: channelName,
                    ActorDesignations: designations),
                cancellationToken)
            .ConfigureAwait(false);

        return new PlatformEngagementActionResult(
            result.Succeeded,
            result.FailureReason,
            result.Succeeded
                ? (result.RenderedReply ?? $"Redeemed '{result.Item?.Title ?? itemSlug}'.")
                : result.FailureReason);
    }
}
