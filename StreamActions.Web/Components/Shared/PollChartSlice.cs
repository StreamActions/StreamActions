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

namespace StreamActions.Web.Components.Shared;

/// <summary>
/// Represents a single option slice rendered by <see cref="PollChart"/>.
/// </summary>
/// <param name="Label">The human-readable option label.</param>
/// <param name="Votes">The non-negative vote count recorded for this option.</param>
/// <param name="ColorToken">Optional CSS color or custom property token (such as <c>--sa-accent</c>) overriding the default palette.</param>
public sealed record PollChartSlice(string Label, int Votes, string? ColorToken = null);
