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
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StreamActions.Core.Configuration;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace StreamActions.Core.Plugins;

/// <summary>
/// Manages the lifecycle and lookup of registered <see cref="IPlugin"/> instances.
/// </summary>
public sealed partial class PluginManager : IPluginManager, IPluginContext
{
    /// <summary>
    /// Ordered collection of active plugins sorted deterministically by <see cref="IPlugin.Id"/>.
    /// </summary>
    private readonly List<IPlugin> _plugins;

    /// <summary>
    /// Lookup table of active plugins keyed by plugin identifier.
    /// </summary>
    private readonly Dictionary<string, IPlugin> _pluginsById;

    /// <summary>
    /// Recorded trust evaluation decisions keyed by plugin identifier.
    /// </summary>
    private readonly Dictionary<string, PluginTrustDecision> _trustMetadata;

    /// <summary>
    /// Identifiers of plugins that initialized without fault.
    /// </summary>
    private readonly HashSet<string> _initializedPluginIds = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Recoverable initialization exceptions recorded per faulted plugin identifier.
    /// </summary>
    private readonly Dictionary<string, Exception> _faultedPlugins = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Logger used for plugin lifecycle diagnostics.
    /// </summary>
    private readonly ILogger<PluginManager> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="PluginManager"/> class.
    /// </summary>
    /// <param name="plugins">The registered plugins to manage.</param>
    /// <param name="services">The application service provider.</param>
    /// <param name="eventBus">The in-process event bus.</param>
    /// <param name="loggerFactory">The logger factory for plugin and manager diagnostics.</param>
    /// <param name="bootstrapOptions">Optional host bootstrap options enforcing external and unsigned plugin security policy.</param>
    /// <param name="pluginManifests">Optional plugin manifest metadata describing external plugin provenance and signing status.</param>
    [ActivatorUtilitiesConstructor]
    public PluginManager(
        IEnumerable<IPlugin> plugins,
        IServiceProvider services,
        IEventBus eventBus,
        ILoggerFactory loggerFactory,
        IOptions<BootstrapOptions>? bootstrapOptions = null,
        IEnumerable<PluginManifestMetadata>? pluginManifests = null)
    {
        ArgumentNullException.ThrowIfNull(plugins);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(eventBus);
        ArgumentNullException.ThrowIfNull(loggerFactory);

        this.Services = services;
        this.EventBus = eventBus;
        this.LoggerFactory = loggerFactory;
        this._logger = loggerFactory.CreateLogger<PluginManager>();

        SecurityBootstrapOptions securityOptions = bootstrapOptions?.Value.Security ?? new SecurityBootstrapOptions();
        Dictionary<string, PluginManifestMetadata> manifestsById = BuildManifestLookup(pluginManifests);

        List<IPlugin> allowedPlugins = [];
        this._pluginsById = new Dictionary<string, IPlugin>(StringComparer.OrdinalIgnoreCase);
        this._trustMetadata = new Dictionary<string, PluginTrustDecision>(StringComparer.OrdinalIgnoreCase);

        foreach (IPlugin plugin in plugins)
        {
            if (plugin is null)
            {
                continue;
            }

            _ = manifestsById.TryGetValue(plugin.Id, out PluginManifestMetadata? manifest);
            bool isFirstParty = IsFirstPartyAssembly(plugin.GetType().Assembly);
            bool isExternal = manifest is not null || !isFirstParty;
            bool isSigned = manifest is not null ? !manifest.IsUnsigned : isFirstParty;

            PluginTrustDecision decision = PluginTrustEvaluator.Evaluate(securityOptions, isExternal, isSigned);
            this._trustMetadata[plugin.Id] = decision;

            if (!decision.IsAllowed)
            {
                LogPluginRejectedByTrustPolicy(
                    this._logger,
                    plugin.Id,
                    decision.RejectionReason ?? "Rejected by host plugin trust policy.");
                continue;
            }

            allowedPlugins.Add(plugin);
            this._pluginsById[plugin.Id] = plugin;
        }

        allowedPlugins.Sort(static (left, right) => StringComparer.OrdinalIgnoreCase.Compare(left.Id, right.Id));
        this._plugins = allowedPlugins;
    }

    /// <inheritdoc/>
    public IReadOnlyCollection<IPlugin> Plugins => this._plugins;

    /// <inheritdoc/>
    public IServiceProvider Services { get; }

    /// <inheritdoc/>
    public IEventBus EventBus { get; }

    /// <inheritdoc/>
    public ILoggerFactory LoggerFactory { get; }

    /// <summary>
    /// Gets the identifiers of plugins that completed <see cref="InitializeAllAsync"/> successfully.
    /// </summary>
    public IReadOnlyCollection<string> InitializedPluginIds => this._initializedPluginIds;

    /// <summary>
    /// Gets the recoverable exceptions recorded for plugins that faulted during <see cref="InitializeAllAsync"/>, keyed by plugin identifier.
    /// </summary>
    public IReadOnlyDictionary<string, Exception> FaultedPlugins => this._faultedPlugins;

    /// <summary>
    /// Gets the trust policy evaluation decisions recorded during plugin loading, keyed by plugin identifier.
    /// </summary>
    public IReadOnlyDictionary<string, PluginTrustDecision> TrustMetadata => this._trustMetadata;

    /// <inheritdoc/>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Recoverable plugin startup exceptions must be isolated, logged, and recorded so unrelated plugins continue initializing.")]
    public async ValueTask InitializeAllAsync(CancellationToken cancellationToken = default)
    {
        foreach (IPlugin plugin in this._plugins)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                LogInitializingPlugin(this._logger, plugin.Id, plugin.Name, plugin.Version);
                await plugin.InitializeAsync(this, cancellationToken).ConfigureAwait(false);
                _ = this._initializedPluginIds.Add(plugin.Id);
                _ = this._faultedPlugins.Remove(plugin.Id);
                LogInitializedPlugin(this._logger, plugin.Id);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                this._faultedPlugins[plugin.Id] = ex;
                _ = this._initializedPluginIds.Remove(plugin.Id);
                LogPluginInitializationFailed(this._logger, plugin.Id, ex);
            }
        }
    }

    /// <inheritdoc/>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Plugin shutdown exceptions must be isolated and logged so remaining plugins still shut down cleanly.")]
    public async ValueTask ShutdownAllAsync(CancellationToken cancellationToken = default)
    {
        for (int i = this._plugins.Count - 1; i >= 0; i--)
        {
            IPlugin plugin = this._plugins[i];
            try
            {
                LogShuttingDownPlugin(this._logger, plugin.Id);
                await plugin.ShutdownAsync(cancellationToken).ConfigureAwait(false);
                LogShutDownPlugin(this._logger, plugin.Id);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogPluginShutdownFailed(this._logger, plugin.Id, ex);
            }
        }
    }

    /// <inheritdoc/>
    public IPlugin? GetPlugin(string pluginId)
    {
        ArgumentNullException.ThrowIfNull(pluginId);

        return this._pluginsById.GetValueOrDefault(pluginId);
    }

    /// <summary>
    /// Builds a case-insensitive lookup dictionary from optional plugin manifest descriptors.
    /// </summary>
    /// <param name="pluginManifests">The optional plugin manifest collection.</param>
    /// <returns>A dictionary keyed by plugin identifier.</returns>
    private static Dictionary<string, PluginManifestMetadata> BuildManifestLookup(
        IEnumerable<PluginManifestMetadata>? pluginManifests)
    {
        Dictionary<string, PluginManifestMetadata> lookup = new(StringComparer.OrdinalIgnoreCase);
        if (pluginManifests is null)
        {
            return lookup;
        }

        foreach (PluginManifestMetadata manifest in pluginManifests)
        {
            if (manifest is not null && !string.IsNullOrWhiteSpace(manifest.Id))
            {
                lookup[manifest.Id] = manifest;
            }
        }

        return lookup;
    }

    /// <summary>
    /// Determines whether <paramref name="assembly"/> is a built-in StreamActions assembly.
    /// </summary>
    /// <param name="assembly">The assembly declaring the plugin implementation.</param>
    /// <returns><see langword="true"/> for built-in StreamActions assemblies; otherwise <see langword="false"/>.</returns>
    private static bool IsFirstPartyAssembly(Assembly assembly)
    {
        string? name = assembly.GetName().Name;
        return name is not null && name.StartsWith("StreamActions.", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Logs that a plugin was excluded by the host plugin trust policy.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="pluginId">The unique identifier of the excluded plugin.</param>
    /// <param name="reason">The trust policy rejection reason.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Excluded plugin {PluginId} by trust policy: {Reason}")]
    private static partial void LogPluginRejectedByTrustPolicy(ILogger logger, string pluginId, string reason);

    /// <summary>
    /// Logs that a plugin is about to be initialized.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="pluginId">The unique identifier of the plugin.</param>
    /// <param name="pluginName">The display name of the plugin.</param>
    /// <param name="pluginVersion">The version of the plugin.</param>
    [LoggerMessage(Level = LogLevel.Information, Message = "Initializing plugin {PluginId} ({PluginName} v{PluginVersion}).")]
    private static partial void LogInitializingPlugin(ILogger logger, string pluginId, string pluginName, Version pluginVersion);

    /// <summary>
    /// Logs that a plugin finished initializing.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="pluginId">The unique identifier of the plugin.</param>
    [LoggerMessage(Level = LogLevel.Information, Message = "Initialized plugin {PluginId}.")]
    private static partial void LogInitializedPlugin(ILogger logger, string pluginId);

    /// <summary>
    /// Logs a recoverable error encountered while initializing a plugin.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="pluginId">The unique identifier of the faulted plugin.</param>
    /// <param name="exception">The exception thrown during initialization.</param>
    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to initialize plugin {PluginId}; plugin isolated.")]
    private static partial void LogPluginInitializationFailed(ILogger logger, string pluginId, Exception exception);

    /// <summary>
    /// Logs that a plugin is about to be shut down.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="pluginId">The unique identifier of the plugin.</param>
    [LoggerMessage(Level = LogLevel.Information, Message = "Shutting down plugin {PluginId}.")]
    private static partial void LogShuttingDownPlugin(ILogger logger, string pluginId);

    /// <summary>
    /// Logs that a plugin finished shutting down.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="pluginId">The unique identifier of the plugin.</param>
    [LoggerMessage(Level = LogLevel.Information, Message = "Shut down plugin {PluginId}.")]
    private static partial void LogShutDownPlugin(ILogger logger, string pluginId);

    /// <summary>
    /// Logs an error encountered while shutting down a plugin.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="pluginId">The unique identifier of the plugin.</param>
    /// <param name="exception">The exception thrown during shutdown.</param>
    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to shut down plugin {PluginId}.")]
    private static partial void LogPluginShutdownFailed(ILogger logger, string pluginId, Exception exception);
}
