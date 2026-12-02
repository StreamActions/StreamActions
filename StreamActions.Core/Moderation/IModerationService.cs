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
/// Orchestrates automated chat moderation, dry-run filter simulation, zero-bypass alert payload screening, and strike forgiveness.
/// </summary>
public interface IModerationService
{
    /// <summary>
    /// Evaluates an inbound chat message through lockdown, bypass, homoglyph normalization, filters, temporary permits, strike escalation, and platform enforcement.
    /// </summary>
    /// <param name="message">The inbound chat message to evaluate.</param>
    /// <param name="currentGame">Optional active stream game or category name for contextual rules.</param>
    /// <param name="currentTitle">Optional active stream title for contextual rules.</param>
    /// <param name="isSuspiciousUser"><see langword="true"/> if the platform flagged the sender as suspicious or low-trust.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ModerationResult"/> describing the moderation verdict and any executed action.</returns>
    ValueTask<ModerationResult> EvaluateAndEnforceMessageAsync(
        IChatMessage message,
        string? currentGame = null,
        string? currentTitle = null,
        bool isSuspiciousUser = false,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Performs a pure dry-run simulation of workspace moderation filters against <paramref name="sampleText"/> without mutating strikes, consuming permits, or executing platform actions.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="sampleText">The sample chat text to evaluate.</param>
    /// <param name="currentGame">Optional simulated stream game or category.</param>
    /// <param name="currentTitle">Optional simulated stream title.</param>
    /// <param name="isFirstMessage">Whether to simulate a first-time chatter.</param>
    /// <param name="accountAgeDays">Optional simulated account age in days.</param>
    /// <param name="isSuspiciousUser">Whether to simulate a platform-flagged suspicious user.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ModerationSimulationResult"/> describing whether the text would be allowed or which filter and policy would apply.</returns>
    ValueTask<ModerationSimulationResult> SimulateAsync(
        Guid workspaceId,
        string sampleText,
        string? currentGame = null,
        string? currentTitle = null,
        bool isFirstMessage = false,
        int? accountAgeDays = null,
        bool isSuspiciousUser = false,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Screens an overlay or TTS alert payload across both <paramref name="actorDisplayName"/> and <paramref name="viewerMessageText"/> with zero role/permission bypasses and zero punitive chat/user actions.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="actorDisplayName">The alert actor's display name or username.</param>
    /// <param name="viewerMessageText">The viewer-supplied resub, cheer, or TTS message text.</param>
    /// <param name="eventCategory">The alert event category (for example, <c>resub</c> or <c>cheer</c>).</param>
    /// <param name="currentGame">Optional active stream game or category.</param>
    /// <param name="currentTitle">Optional active stream title.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>An <see cref="AlertPayloadModerationResult"/> indicating whether the alert is safe to render.</returns>
    ValueTask<AlertPayloadModerationResult> EvaluateAlertPayloadAsync(
        Guid workspaceId,
        string? actorDisplayName,
        string? viewerMessageText,
        string eventCategory,
        string? currentGame = null,
        string? currentTitle = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Resets accumulated moderation strikes for a user in a workspace, optionally scoped to a single <see cref="ModerationFilterCategory"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="platformUserId">The platform-specific user identifier.</param>
    /// <param name="category">Optional filter category to reset; <see langword="null"/> resets all categories.</param>
    /// <param name="forgivenByUserId">Optional identifier of the moderator or operator forgiving strikes.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The number of user moderation strike records reset.</returns>
    ValueTask<int> ResetUserStrikesAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        ModerationFilterCategory? category = null,
        string? forgivenByUserId = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Validates a <see cref="ModerationFilterRule"/> prior to persistence.
    /// </summary>
    /// <param name="rule">The filter rule to validate.</param>
    /// <returns>A <see cref="FilterValidationResult"/>.</returns>
    FilterValidationResult ValidateFilterRule(ModerationFilterRule rule);

    /// <summary>
    /// Invalidates cached compiled moderation rules and settings snapshots for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    void InvalidateWorkspaceCache(Guid workspaceId);
}
