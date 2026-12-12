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

using StreamActions.Core.Entities.Configuration;

namespace StreamActions.Core.Workspaces;

/// <summary>
/// Event published on <see cref="IEventBus"/> when the global instance broadcast banner configuration changes.
/// </summary>
/// <param name="Message">The broadcast banner message, or <see langword="null"/> when cleared.</param>
/// <param name="Severity">The broadcast banner severity level.</param>
/// <param name="ExpiresAtUtc">The optional UTC expiration timestamp of the broadcast banner.</param>
/// <param name="UpdatedAtUtc">The UTC timestamp when the instance settings update occurred.</param>
public sealed record InstanceBroadcastUpdatedEvent(
    string? Message,
    InstanceBroadcastSeverity Severity,
    DateTimeOffset? ExpiresAtUtc,
    DateTimeOffset UpdatedAtUtc);

