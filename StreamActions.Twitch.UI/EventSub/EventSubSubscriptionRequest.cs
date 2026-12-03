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

using StreamActions.Abstractions.Events;
using StreamActions.Twitch.Api.Common;
using StreamActions.Twitch.Api.EventSub.Conditions;

namespace StreamActions.Twitch.UI.EventSub;

/// <summary>
/// Describes a workspace-scoped EventSub WebSocket subscription request routed through <see cref="EventSubConnectionPool"/>.
/// </summary>
/// <param name="WorkspaceId">The target workspace identifier.</param>
/// <param name="PlatformOrigin">The workspace origin role for normalized events produced by this subscription.</param>
/// <param name="ChannelId">The originating Twitch channel or broadcaster identifier.</param>
/// <param name="ChannelLogin">The originating Twitch channel or broadcaster login name.</param>
/// <param name="Session">The authorized user <see cref="TwitchSession"/> owning the EventSub WebSocket credential scope.</param>
/// <param name="SubscriptionType">The Twitch EventSub subscription type (for example, <c>channel.follow</c>).</param>
/// <param name="Version">The Twitch EventSub subscription version (for example, <c>2</c>).</param>
/// <param name="Condition">The strongly-typed EventSub subscription condition.</param>
public sealed record EventSubSubscriptionRequest(
    Guid WorkspaceId,
    PlatformEventOrigin PlatformOrigin,
    string ChannelId,
    string ChannelLogin,
    TwitchSession Session,
    string SubscriptionType,
    string Version,
    EventSubCondition Condition);
