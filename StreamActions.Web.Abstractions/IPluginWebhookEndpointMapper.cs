/*
 * This file is part of StreamActions.
 * Copyright © 2019-2027 StreamActions Team (streamactions.github.io)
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

using Microsoft.AspNetCore.Routing;

namespace StreamActions.Web.Abstractions;

/// <summary>
/// Maps inbound webhook HTTP endpoints contributed by a StreamActions plugin for deterministic source-node webhook routing.
/// </summary>
public interface IPluginWebhookEndpointMapper
{
    /// <summary>
    /// Gets the unique plugin identifier owning these webhook endpoints.
    /// </summary>
    string PluginId { get; }

    /// <summary>
    /// Registers webhook endpoints contributed by this plugin onto <paramref name="endpoints"/>.
    /// </summary>
    /// <param name="endpoints">The ASP.NET Core endpoint route builder.</param>
    void MapWebhookEndpoints(IEndpointRouteBuilder endpoints);
}
