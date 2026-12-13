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
using StreamActions.Abstractions.Permissions;
using StreamActions.Abstractions.Plugins;
using StreamActions.Twitch.UI.Actions;
using StreamActions.Twitch.UI.Platforms;

namespace StreamActions.Twitch.UI.Plugins;

/// <summary>
/// First-party <see cref="IPlugin"/> (<c>platform.twitch</c>) representing the Twitch platform integration.
/// </summary>
public sealed class TwitchPlatformPlugin : IPlugin
{

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchPlatformPlugin"/> class.
    /// </summary>
    /// <param name="oauthProvider">Optional Twitch OAuth provider supplying broadcaster scope requirements.</param>
    public TwitchPlatformPlugin(TwitchPlatformOAuthProvider? oauthProvider = null)
    {
        IReadOnlyCollection<string> scopes = oauthProvider?.DefaultBroadcasterScopes
            ?? TwitchPlatformOAuthProvider.BroadcasterDefaultScopes;

        this.RequiredPlatformScopes = new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["twitch"] = scopes,
        };
    }

    /// <inheritdoc/>
    public string Id => "platform.twitch";

    /// <inheritdoc/>
    public string Name => "Twitch";

    /// <inheritdoc/>
    public Version Version { get; } = new(1, 0, 0);

    /// <inheritdoc/>
    public string RequiredPlatformId => "twitch";

    /// <inheritdoc/>
    public IReadOnlyDictionary<string, IReadOnlyCollection<string>> RequiredPlatformScopes { get; }

    /// <inheritdoc/>
    public ValueTask InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        if (context.Services.GetService<IPermissionRegistry>() is IPermissionRegistry permissionRegistry)
        {
            TwitchActionPermissions.RegisterPermissions(permissionRegistry);
            TwitchUiPermissions.RegisterPermissions(permissionRegistry);
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public ValueTask ShutdownAsync(CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;
}
