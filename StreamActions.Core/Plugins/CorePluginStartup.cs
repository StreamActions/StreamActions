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
using Microsoft.Extensions.DependencyInjection.Extensions;
using StreamActions.Core.Commands;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Moderation;

namespace StreamActions.Core.Plugins;

/// <summary>
/// First-party <see cref="IPluginStartup"/> registering built-in command management, moderation, and loyalty plugin services.
/// </summary>
public sealed class CorePluginStartup : IPluginStartup
{
    /// <inheritdoc/>
    public void ConfigureServices(IServiceCollection services, IPluginHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(environment);

        services.TryAddSingleton<BotCommandSubCommandHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, BotCommandSubCommandHandler>(
            static sp => sp.GetRequiredService<BotCommandSubCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, CommandsPlugin>());

        services.TryAddSingleton<PermitCommandHandler>();
        services.TryAddSingleton<FilterCommandHandler>();
        services.TryAddSingleton<ForgiveCommandHandler>();
        services.TryAddSingleton<LockdownCommandHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, PermitCommandHandler>(
            static sp => sp.GetRequiredService<PermitCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, FilterCommandHandler>(
            static sp => sp.GetRequiredService<FilterCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, ForgiveCommandHandler>(
            static sp => sp.GetRequiredService<ForgiveCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, LockdownCommandHandler>(
            static sp => sp.GetRequiredService<LockdownCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, ModerationPlugin>());

        services.TryAddSingleton<PointsCommandHandler>();
        services.TryAddSingleton<RedeemCommandHandler>();
        services.TryAddSingleton<UserManagementCommandHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, PointsCommandHandler>(
            static sp => sp.GetRequiredService<PointsCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, RedeemCommandHandler>(
            static sp => sp.GetRequiredService<RedeemCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, UserManagementCommandHandler>(
            static sp => sp.GetRequiredService<UserManagementCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, LoyaltyPlugin>());
    }
}

