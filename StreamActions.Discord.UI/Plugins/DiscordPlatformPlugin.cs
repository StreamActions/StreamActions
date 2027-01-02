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

using Microsoft.Extensions.DependencyInjection;
using StreamActions.Abstractions.Permissions;
using StreamActions.Abstractions.Plugins;
using StreamActions.Discord.UI.Actions;
using StreamActions.Discord.UI.Platforms;

namespace StreamActions.Discord.UI.Plugins;

/// <summary>
/// First-party <see cref="IPlugin"/> (<c>platform.discord</c>) representing the dual-mode Discord integration.
/// </summary>
public sealed class DiscordPlatformPlugin : IPlugin
{
    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordPlatformPlugin"/> class.
    /// </summary>
    /// <param name="oauthProvider">Optional Discord OAuth provider supplying broadcaster scope requirements.</param>
    public DiscordPlatformPlugin(DiscordPlatformOAuthProvider? oauthProvider = null)
    {
        IReadOnlyCollection<string> scopes = oauthProvider?.DefaultBroadcasterScopes
            ?? DiscordPlatformOAuthProvider.BroadcasterDefaultScopes;

        this.RequiredPlatformScopes = new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["discord"] = scopes,
        };
    }

    /// <inheritdoc/>
    public string Id => "platform.discord";

    /// <inheritdoc/>
    public string Name => "Discord";

    /// <inheritdoc/>
    public Version Version { get; } = new(1, 0, 0);

    /// <inheritdoc/>
    public string RequiredPlatformId => "discord";

    /// <inheritdoc/>
    public IReadOnlyDictionary<string, IReadOnlyCollection<string>> RequiredPlatformScopes { get; }

    /// <inheritdoc/>
    public ValueTask InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        if (context.Services.GetService<IPermissionRegistry>() is IPermissionRegistry permissionRegistry)
        {
            DiscordActionPermissions.RegisterPermissions(permissionRegistry);
            DiscordUiPermissions.RegisterPermissions(permissionRegistry);
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public ValueTask ShutdownAsync(CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;
}
