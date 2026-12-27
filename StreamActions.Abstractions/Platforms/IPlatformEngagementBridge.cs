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
/// Describes a workspace custom command exposed for native Discord slash command registration.
/// </summary>
/// <param name="CommandId">The unique custom command identifier.</param>
/// <param name="Trigger">The primary command trigger without prefix.</param>
/// <param name="IsEnabled">Whether the custom command is currently enabled.</param>
/// <param name="AllowedPlatforms">Optional platform restriction list configured on the command.</param>
public sealed record PlatformSlashCommandDescriptor(
    Guid CommandId,
    string Trigger,
    bool IsEnabled,
    IReadOnlyList<string>? AllowedPlatforms = null);

/// <summary>
/// Represents the outcome of an interactive engagement action invoked from a platform bridge.
/// </summary>
/// <param name="Succeeded">Whether the action completed successfully.</param>
/// <param name="FailureReason">Optional machine-readable or human-readable failure reason when <paramref name="Succeeded"/> is <see langword="false"/>.</param>
/// <param name="Message">Optional reply message suitable for displaying back to the invoking user.</param>
public sealed record PlatformEngagementActionResult(
    bool Succeeded,
    string? FailureReason = null,
    string? Message = null);

/// <summary>
/// Provides plugin-safe access to viewer identity resolution, Discord slash command descriptors, and interactive engagement actions.
/// </summary>
public interface IPlatformEngagementBridge
{
    /// <summary>
    /// Resolves the canonical viewer profile identifier for a platform user within a workspace, if linked or persisted.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="platformUserId">The platform-specific user identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The canonical viewer profile identifier, or <see langword="null"/> if not found.</returns>
    ValueTask<Guid?> ResolveViewerProfileIdAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves workspace custom commands marked for Discord slash command exposure.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of <see cref="PlatformSlashCommandDescriptor"/> entries.</returns>
    ValueTask<IReadOnlyList<PlatformSlashCommandDescriptor>> GetDiscordSlashCommandsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Enqueues a viewer into the specified or active primary viewer queue.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The originating platform identifier.</param>
    /// <param name="platformUserId">The platform-specific user identifier.</param>
    /// <param name="displayName">The viewer's display name.</param>
    /// <param name="queueId">Optional target queue identifier; when <see langword="null"/>, targets the active primary queue.</param>
    /// <param name="note">Optional join note or in-game tag.</param>
    /// <param name="designations">Runtime platform designations held by the viewer.</param>
    /// <param name="discordRoleIds">Optional runtime Discord role identifiers held by the viewer.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="PlatformEngagementActionResult"/> describing the outcome.</returns>
    ValueTask<PlatformEngagementActionResult> JoinQueueAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        string displayName,
        Guid? queueId = null,
        string? note = null,
        PlatformUserDesignations designations = PlatformUserDesignations.None,
        IReadOnlyCollection<string>? discordRoleIds = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes a viewer from the specified or active primary viewer queue.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The originating platform identifier.</param>
    /// <param name="platformUserId">The platform-specific user identifier.</param>
    /// <param name="queueId">Optional target queue identifier; when <see langword="null"/>, targets the active primary queue.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="PlatformEngagementActionResult"/> describing the outcome.</returns>
    ValueTask<PlatformEngagementActionResult> LeaveQueueAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        Guid? queueId = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Enters a viewer into the specified or active primary raffle.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The originating platform identifier.</param>
    /// <param name="platformUserId">The platform-specific user identifier.</param>
    /// <param name="displayName">The viewer's display name.</param>
    /// <param name="raffleId">Optional target raffle identifier; when <see langword="null"/>, targets the active primary raffle.</param>
    /// <param name="requestedEntries">The number of entries requested.</param>
    /// <param name="designations">Runtime platform designations held by the viewer.</param>
    /// <param name="discordRoleIds">Optional runtime Discord role identifiers held by the viewer.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="PlatformEngagementActionResult"/> describing the outcome.</returns>
    ValueTask<PlatformEngagementActionResult> EnterRaffleAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        string displayName,
        Guid? raffleId = null,
        int requestedEntries = 1,
        PlatformUserDesignations designations = PlatformUserDesignations.None,
        IReadOnlyCollection<string>? discordRoleIds = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Casts or updates a viewer's vote on the specified or active primary poll.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The originating platform identifier.</param>
    /// <param name="platformUserId">The platform-specific user identifier.</param>
    /// <param name="displayName">The voter's display name.</param>
    /// <param name="pollId">Optional target poll identifier; when <see langword="null"/>, targets the active primary poll.</param>
    /// <param name="optionIds">Optional explicit option identifiers selected by the voter.</param>
    /// <param name="input">Optional text selection input when <paramref name="optionIds"/> is not supplied.</param>
    /// <param name="designations">Runtime platform designations held by the voter.</param>
    /// <param name="discordRoleIds">Optional runtime Discord role identifiers held by the voter.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="PlatformEngagementActionResult"/> describing the outcome.</returns>
    ValueTask<PlatformEngagementActionResult> CastPollVoteAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        string displayName,
        Guid? pollId = null,
        IReadOnlyList<Guid>? optionIds = null,
        string? input = null,
        PlatformUserDesignations designations = PlatformUserDesignations.None,
        IReadOnlyCollection<string>? discordRoleIds = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Redeems a workspace loyalty store item on behalf of a viewer.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The originating platform identifier.</param>
    /// <param name="platformUserId">The platform-specific user identifier.</param>
    /// <param name="username">The viewer's login handle.</param>
    /// <param name="displayName">The viewer's display name.</param>
    /// <param name="itemSlug">The slug of the loyalty store item to redeem.</param>
    /// <param name="userInput">Optional viewer-supplied message or prompt input.</param>
    /// <param name="channelId">Optional originating channel identifier.</param>
    /// <param name="channelName">Optional originating channel name.</param>
    /// <param name="designations">Runtime platform designations held by the redeeming viewer.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="PlatformEngagementActionResult"/> describing the outcome.</returns>
    ValueTask<PlatformEngagementActionResult> RedeemLoyaltyStoreItemAsync(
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
        CancellationToken cancellationToken = default);
}
