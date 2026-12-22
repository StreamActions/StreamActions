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
/// Event published on <see cref="IEventBus"/> for live overlay control mutations including
/// <c>"show_layer"</c>, <c>"hide_layer"</c>, <c>"toggle_component"</c>, <c>"trigger_custom_alert"</c>, <c>"skip_alert"</c>, and <c>"overlay_updated"</c>.
/// </summary>
/// <param name="WorkspaceId">The target workspace identifier.</param>
/// <param name="OverlayId">Optional target overlay identifier.</param>
/// <param name="ActionType">The normalized control action type (<c>"show_layer"</c>, <c>"hide_layer"</c>, <c>"toggle_component"</c>, <c>"trigger_custom_alert"</c>, <c>"skip_alert"</c>, or <c>"overlay_updated"</c>).</param>
/// <param name="TargetId">Optional target layer, component, or alert identifier.</param>
/// <param name="IsVisible">Optional visibility override for layer or component mutations.</param>
/// <param name="PayloadJson">Optional serialized JSON payload accompanying the control action.</param>
/// <param name="IsTest">Whether the control mutation represents an isolated test dispatch.</param>
/// <param name="OccurredAtUtc">The UTC timestamp when the control mutation occurred.</param>
public sealed record OverlayControlEvent(
    Guid WorkspaceId,
    Guid? OverlayId,
    string ActionType,
    string? TargetId,
    bool? IsVisible,
    string? PayloadJson,
    bool IsTest,
    DateTimeOffset OccurredAtUtc);
