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

namespace StreamActions.Abstractions.Events;

/// <summary>
/// Represents a platform-agnostic inbound event normalized for deduplication, moderation screening, action triggers, and announcement queuing.
/// </summary>
/// <param name="WorkspaceId">The target workspace identifier.</param>
/// <param name="PlatformId">The originating platform identifier (for example, <c>twitch</c>).</param>
/// <param name="PlatformOrigin">The workspace origin role of the platform source.</param>
/// <param name="ChannelId">The originating platform channel identifier.</param>
/// <param name="ChannelLogin">The originating platform channel login or slug.</param>
/// <param name="MessageId">The platform-supplied unique message or delivery identifier used for replay deduplication.</param>
/// <param name="EventType">The normalized event type (for example, <c>follow</c>, <c>subscribe</c>, <c>resub</c>, <c>gift_sub</c>, <c>cheer</c>, <c>tip</c>, <c>raid</c>, <c>redemption</c>, <c>walk_on</c>, <c>stream.online</c>, or <c>stream.offline</c>).</param>
/// <param name="ActorUserId">Optional platform user identifier of the primary actor.</param>
/// <param name="ActorLogin">Optional login username of the primary actor.</param>
/// <param name="ActorDisplayName">Optional display name of the primary actor.</param>
/// <param name="TargetUserId">Optional platform user identifier of the recipient or target user.</param>
/// <param name="TargetLogin">Optional login username of the recipient or target user.</param>
/// <param name="TargetDisplayName">Optional display name of the recipient or target user.</param>
/// <param name="ViewerMessageText">Optional viewer-supplied message text screened for moderation prior to presentation.</param>
/// <param name="OccurredAtUtc">The UTC timestamp when the platform event occurred.</param>
/// <param name="Metadata">Optional structured metadata specific to the event type.</param>
public sealed record NormalizedPlatformEvent(
    Guid WorkspaceId,
    string PlatformId,
    PlatformEventOrigin PlatformOrigin,
    string ChannelId,
    string ChannelLogin,
    string MessageId,
    string EventType,
    string? ActorUserId = null,
    string? ActorLogin = null,
    string? ActorDisplayName = null,
    string? TargetUserId = null,
    string? TargetLogin = null,
    string? TargetDisplayName = null,
    string? ViewerMessageText = null,
    DateTimeOffset OccurredAtUtc = default,
    IReadOnlyDictionary<string, string>? Metadata = null);
