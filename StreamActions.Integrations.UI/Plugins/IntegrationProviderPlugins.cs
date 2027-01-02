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
using Microsoft.Extensions.DependencyInjection.Extensions;
using StreamActions.Abstractions.Permissions;
using StreamActions.Abstractions.Plugins;
using StreamActions.Integrations.Common;

namespace StreamActions.Integrations.UI.Plugins;

/// <summary>
/// Shared lifecycle base class for modular per-provider external integration <see cref="IPlugin"/> registrations.
/// </summary>
public abstract class IntegrationProviderPluginBase : IPlugin
{
    /// <summary>
    /// Initializes a new instance of the <see cref="IntegrationProviderPluginBase"/> class.
    /// </summary>
    /// <param name="providerId">The canonical lowercase provider identifier from <see cref="IntegrationProviderIds"/>.</param>
    /// <param name="displayName">The human-readable provider display name.</param>
    protected IntegrationProviderPluginBase(string providerId, string displayName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);

        this.ProviderId = providerId.Trim();
        this.Id = $"integration.{this.ProviderId}";
        this.Name = displayName.Trim();
    }

    /// <summary>
    /// Gets the canonical provider identifier from <see cref="IntegrationProviderIds"/>.
    /// </summary>
    public string ProviderId { get; }

    /// <inheritdoc/>
    public string Id { get; }

    /// <inheritdoc/>
    public string Name { get; }

    /// <inheritdoc/>
    public Version Version { get; } = new(1, 0, 0);

    /// <inheritdoc/>
    public string? RequiredPlatformId => null;

    /// <inheritdoc/>
    public ValueTask InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        if (context.Services.GetService<IPermissionRegistry>() is IPermissionRegistry permissionRegistry)
        {
            IntegrationsUiPermissions.RegisterPermissions(permissionRegistry);
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public ValueTask ShutdownAsync(CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;
}

/// <summary>
/// Modular <see cref="IPlugin"/> for Streamlabs (<c>integration.streamlabs</c>).
/// </summary>
public sealed class StreamlabsIntegrationPlugin : IntegrationProviderPluginBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="StreamlabsIntegrationPlugin"/> class.
    /// </summary>
    public StreamlabsIntegrationPlugin()
        : base(IntegrationProviderIds.Streamlabs, "Streamlabs")
    {
    }
}

/// <summary>
/// Modular <see cref="IPlugin"/> for StreamElements (<c>integration.streamelements</c>).
/// </summary>
public sealed class StreamElementsIntegrationPlugin : IntegrationProviderPluginBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="StreamElementsIntegrationPlugin"/> class.
    /// </summary>
    public StreamElementsIntegrationPlugin()
        : base(IntegrationProviderIds.StreamElements, "StreamElements")
    {
    }
}

/// <summary>
/// Modular <see cref="IPlugin"/> for Ko-fi (<c>integration.kofi</c>).
/// </summary>
public sealed class KoFiIntegrationPlugin : IntegrationProviderPluginBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="KoFiIntegrationPlugin"/> class.
    /// </summary>
    public KoFiIntegrationPlugin()
        : base(IntegrationProviderIds.KoFi, "Ko-fi")
    {
    }
}

/// <summary>
/// Modular <see cref="IPlugin"/> for TipeeeStream (<c>integration.tipeeestream</c>).
/// </summary>
public sealed class TipeeeStreamIntegrationPlugin : IntegrationProviderPluginBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="TipeeeStreamIntegrationPlugin"/> class.
    /// </summary>
    public TipeeeStreamIntegrationPlugin()
        : base(IntegrationProviderIds.TipeeeStream, "TipeeeStream")
    {
    }
}

/// <summary>
/// Modular <see cref="IPlugin"/> for Patreon (<c>integration.patreon</c>).
/// </summary>
public sealed class PatreonIntegrationPlugin : IntegrationProviderPluginBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PatreonIntegrationPlugin"/> class.
    /// </summary>
    public PatreonIntegrationPlugin()
        : base(IntegrationProviderIds.Patreon, "Patreon")
    {
    }
}

/// <summary>
/// Modular <see cref="IPlugin"/> for Buy Me a Coffee (<c>integration.buymeacoffee</c>).
/// </summary>
public sealed class BuyMeACoffeeIntegrationPlugin : IntegrationProviderPluginBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="BuyMeACoffeeIntegrationPlugin"/> class.
    /// </summary>
    public BuyMeACoffeeIntegrationPlugin()
        : base(IntegrationProviderIds.BuyMeACoffee, "Buy Me a Coffee")
    {
    }
}

/// <summary>
/// Modular <see cref="IPlugin"/> for Fourthwall (<c>integration.fourthwall</c>).
/// </summary>
public sealed class FourthwallIntegrationPlugin : IntegrationProviderPluginBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="FourthwallIntegrationPlugin"/> class.
    /// </summary>
    public FourthwallIntegrationPlugin()
        : base(IntegrationProviderIds.Fourthwall, "Fourthwall")
    {
    }
}

/// <summary>
/// Modular <see cref="IPlugin"/> for Throne (<c>integration.throne</c>).
/// </summary>
public sealed class ThroneIntegrationPlugin : IntegrationProviderPluginBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ThroneIntegrationPlugin"/> class.
    /// </summary>
    public ThroneIntegrationPlugin()
        : base(IntegrationProviderIds.Throne, "Throne")
    {
    }
}

/// <summary>
/// Modular <see cref="IPlugin"/> for Tiltify (<c>integration.tiltify</c>).
/// </summary>
public sealed class TiltifyIntegrationPlugin : IntegrationProviderPluginBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="TiltifyIntegrationPlugin"/> class.
    /// </summary>
    public TiltifyIntegrationPlugin()
        : base(IntegrationProviderIds.Tiltify, "Tiltify")
    {
    }
}

/// <summary>
/// Modular <see cref="IPlugin"/> for DonorDrive (<c>integration.donordrive</c>).
/// </summary>
public sealed class DonorDriveIntegrationPlugin : IntegrationProviderPluginBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="DonorDriveIntegrationPlugin"/> class.
    /// </summary>
    public DonorDriveIntegrationPlugin()
        : base(IntegrationProviderIds.DonorDrive, "DonorDrive")
    {
    }
}

/// <summary>
/// Modular <see cref="IPlugin"/> for JustGiving (<c>integration.justgiving</c>).
/// </summary>
public sealed class JustGivingIntegrationPlugin : IntegrationProviderPluginBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="JustGivingIntegrationPlugin"/> class.
    /// </summary>
    public JustGivingIntegrationPlugin()
        : base(IntegrationProviderIds.JustGiving, "JustGiving")
    {
    }
}

/// <summary>
/// Modular <see cref="IPlugin"/> for Streamlabs Charity (<c>integration.streamlabs_charity</c>).
/// </summary>
public sealed class StreamlabsCharityIntegrationPlugin : IntegrationProviderPluginBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="StreamlabsCharityIntegrationPlugin"/> class.
    /// </summary>
    public StreamlabsCharityIntegrationPlugin()
        : base(IntegrationProviderIds.StreamlabsCharity, "Streamlabs Charity")
    {
    }
}

/// <summary>
/// Modular <see cref="IPlugin"/> for Mastodon (<c>integration.mastodon</c>).
/// </summary>
public sealed class MastodonIntegrationPlugin : IntegrationProviderPluginBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="MastodonIntegrationPlugin"/> class.
    /// </summary>
    public MastodonIntegrationPlugin()
        : base(IntegrationProviderIds.Mastodon, "Mastodon")
    {
    }
}

/// <summary>
/// Modular <see cref="IPlugin"/> for Bluesky (<c>integration.bluesky</c>).
/// </summary>
public sealed class BlueskyIntegrationPlugin : IntegrationProviderPluginBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="BlueskyIntegrationPlugin"/> class.
    /// </summary>
    public BlueskyIntegrationPlugin()
        : base(IntegrationProviderIds.Bluesky, "Bluesky")
    {
    }
}

/// <summary>
/// Modular <see cref="IPlugin"/> for Threads (<c>integration.threads</c>).
/// </summary>
public sealed class ThreadsIntegrationPlugin : IntegrationProviderPluginBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ThreadsIntegrationPlugin"/> class.
    /// </summary>
    public ThreadsIntegrationPlugin()
        : base(IntegrationProviderIds.Threads, "Threads")
    {
    }
}

/// <summary>
/// Factory and DI registration helper for all 15 modular external integration provider plugins.
/// </summary>
public static class IntegrationProviderPlugins
{
    /// <summary>
    /// Registers all 15 modular per-provider <see cref="IPlugin"/> implementations into <paramref name="services"/>.
    /// </summary>
    /// <param name="services">The target dependency injection service collection.</param>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> is <see langword="null"/>.</exception>
    public static void RegisterAll(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, StreamlabsIntegrationPlugin>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, StreamElementsIntegrationPlugin>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, KoFiIntegrationPlugin>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, TipeeeStreamIntegrationPlugin>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, PatreonIntegrationPlugin>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, BuyMeACoffeeIntegrationPlugin>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, FourthwallIntegrationPlugin>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, ThroneIntegrationPlugin>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, TiltifyIntegrationPlugin>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, DonorDriveIntegrationPlugin>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, JustGivingIntegrationPlugin>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, StreamlabsCharityIntegrationPlugin>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, MastodonIntegrationPlugin>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, BlueskyIntegrationPlugin>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, ThreadsIntegrationPlugin>());
    }
}
