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
/// Defines the abstraction for a chat or streaming platform integration.
/// </summary>
public interface IChatPlatform
{
    /// <summary>
    /// Gets the unique platform identifier (for example, <c>twitch</c> or <c>discord</c>).
    /// </summary>
    string PlatformId { get; }

    /// <summary>
    /// Gets the human-readable platform display name.
    /// </summary>
    string DisplayName { get; }

    /// <summary>
    /// Gets the capabilities supported by this platform integration.
    /// </summary>
    PlatformCapabilities Capabilities { get; }

    /// <summary>
    /// Gets the maximum character length allowed per single outbound chat message on this platform.
    /// </summary>
    int MaxMessageLength => 500;

    /// <summary>
    /// Gets a value indicating whether the platform permits non-moderator bots to send identical consecutive messages within the duplicate window.
    /// </summary>
    bool SupportsDuplicateMessagesAsNonModerator => false;

    /// <summary>
    /// Gets a value indicating whether the platform natively supports issuing moderation warnings to users.
    /// </summary>
    bool SupportsNativeWarnings => false;

    /// <summary>
    /// Connects the platform integration for the specified workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous connection operation.</returns>
    ValueTask ConnectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Disconnects the platform integration for the specified workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous disconnection operation.</returns>
    ValueTask DisconnectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends a chat message to a channel on this platform.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="channelId">The target platform channel identifier.</param>
    /// <param name="message">The message text to send.</param>
    /// <param name="replyToMessageId">An optional message identifier to reply to.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous send operation.</returns>
    ValueTask SendMessageAsync(Guid workspaceId, string channelId, string message, string? replyToMessageId = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Determines whether the bot account holds moderator or VIP status in the specified channel.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="channelId">The target platform channel identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the bot is a moderator or VIP in the channel; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> IsBotModeratorOrVipAsync(Guid workspaceId, string channelId, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(false);

    /// <summary>
    /// Sends a private whisper or direct message to a user on this platform.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="targetPlatformUserId">The recipient's platform-specific user identifier.</param>
    /// <param name="message">The whisper message text to send.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous whisper send operation.</returns>
    ValueTask SendWhisperAsync(Guid workspaceId, string targetPlatformUserId, string message, CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;

    /// <summary>
    /// Issues a native moderation warning to a user in the specified channel, if supported by the platform.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="channelId">The target platform channel identifier.</param>
    /// <param name="platformUserId">The target user's platform-specific identifier.</param>
    /// <param name="reason">The warning reason shown to the user.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the platform delivered a native warning; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> WarnUserAsync(Guid workspaceId, string channelId, string platformUserId, string reason, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(false);

    /// <summary>
    /// Deletes a specific message from the specified channel.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="channelId">The target platform channel identifier.</param>
    /// <param name="messageId">The platform-specific identifier of the message to delete.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous message deletion operation.</returns>
    ValueTask DeleteMessageAsync(Guid workspaceId, string channelId, string messageId, CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;

    /// <summary>
    /// Temporarily times out a user in the specified channel.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="channelId">The target platform channel identifier.</param>
    /// <param name="platformUserId">The target user's platform-specific identifier.</param>
    /// <param name="duration">The timeout duration.</param>
    /// <param name="reason">An optional moderation reason for the timeout.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous timeout operation.</returns>
    ValueTask TimeoutUserAsync(Guid workspaceId, string channelId, string platformUserId, TimeSpan duration, string? reason = null, CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;

    /// <summary>
    /// Permanently bans a user from the specified channel.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="channelId">The target platform channel identifier.</param>
    /// <param name="platformUserId">The target user's platform-specific identifier.</param>
    /// <param name="reason">An optional moderation reason for the ban.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous ban operation.</returns>
    ValueTask BanUserAsync(Guid workspaceId, string channelId, string platformUserId, string? reason = null, CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;

    /// <summary>
    /// Enables or disables platform shield mode protection for the specified channel.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="channelId">The target platform channel identifier.</param>
    /// <param name="isActive"><see langword="true"/> to activate shield mode; <see langword="false"/> to deactivate it.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous shield mode update operation.</returns>
    ValueTask SetShieldModeAsync(Guid workspaceId, string channelId, bool isActive, CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;
}

