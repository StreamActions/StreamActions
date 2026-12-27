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

using StreamActions.Core.Moderation;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Messaging;

/// <summary>
/// Default <see cref="IPlatformModerationEvaluator"/> delegating to <see cref="IModerationService"/>.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="PlatformModerationEvaluator"/> class.
/// </remarks>
/// <param name="moderationService">Optional core moderation service.</param>
/// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
public sealed class PlatformModerationEvaluator(
    IModerationService? moderationService = null,
    TimeProvider? timeProvider = null) : IPlatformModerationEvaluator
{
    /// <summary>
    /// Optional core moderation service.
    /// </summary>
    private readonly IModerationService? _moderationService = moderationService;

    /// <summary>
    /// Time provider used to stamp constructed chat message envelopes.
    /// </summary>
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform identifiers to lowercase invariant.")]
    public async ValueTask<(bool IsFlagged, string? Reason)> EvaluateMessageAsync(
        Guid workspaceId,
        string platformId,
        string channelId,
        string userId,
        string username,
        string message,
        PlatformUserDesignations designations = PlatformUserDesignations.None,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty || this._moderationService is null)
        {
            return (false, null);
        }

        string normalizedPlatformId = string.IsNullOrWhiteSpace(platformId)
            ? string.Empty
            : platformId.Trim().ToLowerInvariant();
        string resolvedUsername = string.IsNullOrWhiteSpace(username) ? userId : username.Trim();
        ChatUser sender = new(normalizedPlatformId, userId, resolvedUsername, resolvedUsername, designations);
        ChatChannel channel = new(workspaceId, normalizedPlatformId, channelId, channelId);
        ChatMessage envelope = new(
            workspaceId,
            normalizedPlatformId,
            Guid.NewGuid().ToString("N"),
            sender,
            channel,
            message ?? string.Empty,
            this._timeProvider.GetUtcNow());

        ModerationResult verdict = await this._moderationService
            .EvaluateAndEnforceMessageAsync(envelope, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        if (verdict.IsAllowed)
        {
            return (false, null);
        }

        string reason = verdict.Reason
            ?? verdict.MatchedRuleName
            ?? verdict.WarningMessage
            ?? verdict.FilterCategory?.ToString()
            ?? "Message flagged by moderation.";
        return (true, reason);
    }
}
