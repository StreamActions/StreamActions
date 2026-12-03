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
/// Event published on <see cref="IEventBus"/> to trigger playback of a featured clip on an overlay during a shoutout or raid highlight.
/// </summary>
/// <param name="WorkspaceId">The workspace identifier.</param>
/// <param name="PlatformId">The platform identifier.</param>
/// <param name="ChannelId">The workspace channel identifier.</param>
/// <param name="TargetBroadcasterId">The shouted-out broadcaster's platform user identifier.</param>
/// <param name="TargetBroadcasterLogin">The shouted-out broadcaster's login name.</param>
/// <param name="TargetBroadcasterDisplayName">The shouted-out broadcaster's display name.</param>
/// <param name="ClipId">The platform clip identifier.</param>
/// <param name="ClipUrl">The public clip URL.</param>
/// <param name="ClipEmbedUrl">Optional embeddable clip player URL.</param>
/// <param name="ClipTitle">The clip title.</param>
/// <param name="ClipDurationSeconds">The clip duration in seconds.</param>
/// <param name="TriggeredAtUtc">The UTC timestamp when the clip trigger was emitted.</param>
public sealed record OverlayClipTriggerEvent(
    Guid WorkspaceId,
    string PlatformId,
    string ChannelId,
    string TargetBroadcasterId,
    string TargetBroadcasterLogin,
    string TargetBroadcasterDisplayName,
    string ClipId,
    Uri ClipUrl,
    Uri? ClipEmbedUrl,
    string ClipTitle,
    double ClipDurationSeconds,
    DateTimeOffset TriggeredAtUtc);
