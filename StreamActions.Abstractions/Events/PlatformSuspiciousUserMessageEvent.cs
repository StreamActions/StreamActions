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

using StreamActions.Abstractions.Messaging;

namespace StreamActions.Abstractions.Events;

/// <summary>
/// Event published on <see cref="IEventBus"/> when a platform flags an incoming chat message from a suspicious or low-trust user.
/// </summary>
/// <param name="WorkspaceId">The workspace identifier.</param>
/// <param name="PlatformId">The platform identifier where the message was received.</param>
/// <param name="ChannelId">The channel's platform-specific identifier.</param>
/// <param name="MessageId">The platform-specific message identifier.</param>
/// <param name="Sender">The chat user who sent the flagged message.</param>
/// <param name="RawText">The raw message text.</param>
/// <param name="LowTrustStatus">Optional platform-reported low-trust status classification.</param>
/// <param name="BanEvasionEvaluation">Optional platform-reported ban evasion evaluation result.</param>
/// <param name="ReceivedAtUtc">The UTC timestamp when the message was received.</param>
public sealed record PlatformSuspiciousUserMessageEvent(
    Guid WorkspaceId,
    string PlatformId,
    string ChannelId,
    string MessageId,
    IChatUser Sender,
    string RawText,
    string? LowTrustStatus,
    string? BanEvasionEvaluation,
    DateTimeOffset ReceivedAtUtc);
