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

using StreamActions.Core.Entities.Features;

namespace StreamActions.Core.Moderation;

/// <summary>
/// Represents the current emergency lockdown status for a workspace.
/// </summary>
/// <param name="IsActive"><see langword="true"/> if lockdown mode is currently active; otherwise, <see langword="false"/>.</param>
/// <param name="Policy">The configured or active <see cref="LockdownPolicy"/>.</param>
/// <param name="TimeoutSeconds">The timeout duration in seconds used when <paramref name="Policy"/> is <see cref="LockdownPolicy.TimeoutAllNonExempt"/>.</param>
/// <param name="ActivatedAtUtc">The UTC timestamp when the current lockdown was activated, if active.</param>
/// <param name="ExpiresAtUtc">The UTC timestamp when the current lockdown automatically expires, if configured.</param>
/// <param name="Reason">The optional lockdown reason.</param>
public sealed record LockdownStatus(
    bool IsActive,
    LockdownPolicy Policy,
    int TimeoutSeconds,
    DateTimeOffset? ActivatedAtUtc,
    DateTimeOffset? ExpiresAtUtc,
    string? Reason);

/// <summary>
/// Manages workspace emergency chat lockdown state, automatic expiration, platform shield mode, and exemption checks.
/// </summary>
public interface ILockdownService
{
    /// <summary>
    /// Enables emergency chat lockdown for the specified workspace, optionally activating platform shield mode and publishing a moderation event.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="policy">The lockdown policy to enforce.</param>
    /// <param name="duration">Optional automatic expiration duration.</param>
    /// <param name="reason">Optional human-readable reason for the lockdown.</param>
    /// <param name="timeoutSeconds">Optional timeout duration in seconds for <see cref="LockdownPolicy.TimeoutAllNonExempt"/>.</param>
    /// <param name="platformId">Optional target platform identifier for platform shield mode.</param>
    /// <param name="channelId">Optional target platform channel identifier for platform shield mode.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated <see cref="LockdownStatus"/>.</returns>
    ValueTask<LockdownStatus> EnableLockdownAsync(
        Guid workspaceId,
        LockdownPolicy policy,
        TimeSpan? duration = null,
        string? reason = null,
        int? timeoutSeconds = null,
        string? platformId = null,
        string? channelId = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Disables emergency chat lockdown for the specified workspace, deactivating platform shield mode if active and publishing a moderation event.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">Optional target platform identifier for platform shield mode.</param>
    /// <param name="channelId">Optional target platform channel identifier for platform shield mode.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated <see cref="LockdownStatus"/>.</returns>
    ValueTask<LockdownStatus> DisableLockdownAsync(
        Guid workspaceId,
        string? platformId = null,
        string? channelId = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the current workspace lockdown status, automatically expiring elapsed timed lockdowns.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The current <see cref="LockdownStatus"/>.</returns>
    ValueTask<LockdownStatus> GetStatusAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Determines whether the sender of <paramref name="message"/> is exempt from the workspace's active lockdown policy.
    /// </summary>
    /// <param name="message">The inbound chat message to inspect.</param>
    /// <param name="settings">The workspace moderation settings containing lockdown policy configuration.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the sender is exempt; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> IsExemptFromLockdownAsync(
        IChatMessage message,
        WorkspaceModerationSettings settings,
        CancellationToken cancellationToken = default);
}
