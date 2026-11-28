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

using Microsoft.Extensions.DependencyInjection;

namespace StreamActions.Abstractions.Plugins;

/// <summary>
/// Configures dependency injection services for a built-in or external StreamActions plugin.
/// </summary>
public interface IPluginStartup
{
    /// <summary>
    /// Registers services contributed by this plugin into the host service collection.
    /// </summary>
    /// <param name="services">The dependency injection service collection.</param>
    /// <param name="environment">The plugin host environment metadata.</param>
    void ConfigureServices(IServiceCollection services, IPluginHostEnvironment environment);
}

