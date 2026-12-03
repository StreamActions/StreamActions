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
/// Event published on <see cref="IEventBus"/> when a workspace channel transitions online or offline.
/// </summary>
/// <param name="WorkspaceId">The workspace identifier.</param>
/// <param name="PlatformId">The platform identifier.</param>
/// <param name="PlatformOrigin">The workspace origin role of the platform source.</param>
/// <param name="ChannelId">The channel identifier.</param>
/// <param name="IsOnline"><see langword="true"/> when the stream went live; <see langword="false"/> when it went offline.</param>
/// <param name="StreamId">Optional platform stream identifier.</param>
/// <param name="Title">Optional current stream title.</param>
/// <param name="CategoryId">Optional current game or category identifier.</param>
/// <param name="CategoryName">Optional current game or category display name.</param>
/// <param name="OccurredAtUtc">The UTC timestamp of the lifecycle transition.</param>
public sealed record StreamLifecycleChangedEvent(
    Guid WorkspaceId,
    string PlatformId,
    PlatformEventOrigin PlatformOrigin,
    string ChannelId,
    bool IsOnline,
    string? StreamId = null,
    string? Title = null,
    string? CategoryId = null,
    string? CategoryName = null,
    DateTimeOffset OccurredAtUtc = default);
