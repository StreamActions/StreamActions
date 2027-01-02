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

using Microsoft.Extensions.Configuration.Memory;
using StreamActions.Core.Configuration;
using StreamActions.Daemon.Telemetry;

namespace StreamActions.Daemon.Cli;

/// <summary>
/// Resolves Linux FHS filesystem defaults and pre-database <see cref="BootstrapOptions"/> before host DI initialization.
/// </summary>
internal static class DaemonBootstrapConfiguration
{
    /// <summary>
    /// Returns standard Linux Filesystem Hierarchy Standard (FHS) path defaults for privileged or container daemon runs.
    /// </summary>
    /// <returns>A <see cref="PathBootstrapOptions"/> populated with Linux FHS directories.</returns>
    public static PathBootstrapOptions GetLinuxFhsDefaults() => new()
    {
        ConfigDir = "/etc/streamactions",
        DataDir = "/var/lib/streamactions",
        LogDir = "/var/log/streamactions",
        PluginsDir = "/var/lib/streamactions/plugins",
        BackupDir = "/var/lib/streamactions/backups",
    };

    /// <summary>
    /// Determines whether Linux FHS directory defaults should be applied for the current process environment.
    /// </summary>
    /// <returns><see langword="true"/> when running on Linux as a privileged/container process or explicitly requested; otherwise <see langword="false"/>.</returns>
    public static bool ShouldUseLinuxFhsDefaults() => OperatingSystem.IsLinux() && (string.Equals(Environment.GetEnvironmentVariable("STREAMACTIONS_FHS_PATHS"), "true", StringComparison.OrdinalIgnoreCase) || Environment.IsPrivilegedProcess
            || string.Equals(Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"), "true", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Returns configuration key/value defaults for Linux FHS paths when active, or an empty dictionary otherwise.
    /// </summary>
    /// <param name="useLinuxFhs">Whether to emit Linux FHS path overrides.</param>
    /// <returns>A dictionary of <c>Bootstrap:Paths:*</c> configuration defaults.</returns>
    public static IReadOnlyDictionary<string, string?> GetDefaultPathConfiguration(bool useLinuxFhs)
    {
        if (!useLinuxFhs)
        {
            return new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        }

        PathBootstrapOptions fhs = GetLinuxFhsDefaults();
        return new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["Bootstrap:Paths:ConfigDir"] = fhs.ConfigDir,
            ["Bootstrap:Paths:DataDir"] = fhs.DataDir,
            ["Bootstrap:Paths:LogDir"] = fhs.LogDir,
            ["Bootstrap:Paths:PluginsDir"] = fhs.PluginsDir,
            ["Bootstrap:Paths:BackupDir"] = fhs.BackupDir,
        };
    }

    /// <summary>
    /// Resolves database bootstrap configuration overrides from flat <c>STREAMACTIONS_*</c> environment variables.
    /// </summary>
    /// <param name="getEnvironmentVariable">Optional environment variable lookup delegate used for testing.</param>
    /// <returns>A dictionary of <c>Bootstrap:Database:*</c> configuration overrides.</returns>
    public static IReadOnlyDictionary<string, string?> GetDatabaseEnvironmentConfiguration(
        Func<string, string?>? getEnvironmentVariable = null)
    {
        Func<string, string?> lookup = getEnvironmentVariable ?? Environment.GetEnvironmentVariable;
        Dictionary<string, string?> overrides = new(StringComparer.OrdinalIgnoreCase);

        AddTrimmedIfPresent(lookup, "STREAMACTIONS_DATABASE_AUTOMIGRATE", "Bootstrap:Database:AutoMigrate", overrides);

        return overrides;
    }

    /// <summary>
    /// Resolves host security configuration overrides from flat <c>STREAMACTIONS_*</c> environment variables.
    /// </summary>
    /// <param name="getEnvironmentVariable">Optional environment variable lookup delegate used for testing.</param>
    /// <returns>A dictionary of <c>Bootstrap:Security:*</c> configuration overrides.</returns>
    public static IReadOnlyDictionary<string, string?> GetSecurityEnvironmentConfiguration(
        Func<string, string?>? getEnvironmentVariable = null)
    {
        Func<string, string?> lookup = getEnvironmentVariable ?? Environment.GetEnvironmentVariable;
        Dictionary<string, string?> overrides = new(StringComparer.OrdinalIgnoreCase);

        string? disableExternal = lookup("STREAMACTIONS_DISABLE_EXTERNAL_PLUGINS");
        if (!string.IsNullOrWhiteSpace(disableExternal))
        {
            overrides["Bootstrap:Security:DisableExternalPlugins"] = disableExternal.Trim();
        }

        string? allowUnsigned = lookup("STREAMACTIONS_ALLOW_UNSIGNED_LOCAL_PLUGINS");
        if (!string.IsNullOrWhiteSpace(allowUnsigned))
        {
            overrides["Bootstrap:Security:AllowUnsignedLocalPlugins"] = allowUnsigned.Trim();
        }

        string? signaturePolicy = lookup("STREAMACTIONS_PLUGIN_SIGNATURE_POLICY");
        if (!string.IsNullOrWhiteSpace(signaturePolicy))
        {
            overrides["Bootstrap:Security:PluginSignaturePolicy"] = signaturePolicy.Trim();
        }

        return overrides;
    }

    /// <summary>
    /// Resolves cluster node topology and media blob storage configuration overrides from flat <c>STREAMACTIONS_*</c> environment variables.
    /// </summary>
    /// <param name="getEnvironmentVariable">Optional environment variable lookup delegate used for testing.</param>
    /// <returns>A dictionary of <c>Bootstrap:Node:*</c> and <c>Bootstrap:MediaStorage:*</c> configuration overrides.</returns>
    public static IReadOnlyDictionary<string, string?> GetClusterAndMediaEnvironmentConfiguration(
        Func<string, string?>? getEnvironmentVariable = null)
    {
        Func<string, string?> lookup = getEnvironmentVariable ?? Environment.GetEnvironmentVariable;
        Dictionary<string, string?> overrides = new(StringComparer.OrdinalIgnoreCase);

        string? nodeMode = lookup("STREAMACTIONS_NODE_MODE");
        if (!string.IsNullOrWhiteSpace(nodeMode)
            && DaemonCliParser.TryParseNodeMode(nodeMode.Trim(), out NodeMode parsedMode))
        {
            overrides["Bootstrap:Node:Mode"] = parsedMode.ToString();
        }

        AddTrimmedIfPresent(lookup, "STREAMACTIONS_NODE_INSTANCE_ID", "Bootstrap:Node:InstanceId", overrides);
        AddTrimmedIfPresent(lookup, "STREAMACTIONS_NODE_SHARD_ID", "Bootstrap:Node:ShardId", overrides);
        AddTrimmedIfPresent(lookup, "STREAMACTIONS_NODE_TOTAL_SHARDS", "Bootstrap:Node:TotalShards", overrides);
        AddTrimmedIfPresent(lookup, "STREAMACTIONS_HOST_CLUSTER_HUB", "Bootstrap:Node:HostClusterHub", overrides);
        AddTrimmedIfPresent(lookup, "STREAMACTIONS_HOST_WEB", "Bootstrap:Node:HostWebFrontend", overrides);
        AddTrimmedIfPresent(lookup, "STREAMACTIONS_HOST_WEB_FRONTEND", "Bootstrap:Node:HostWebFrontend", overrides);
        AddTrimmedIfPresent(lookup, "STREAMACTIONS_SIGNALR_BACKPLANE_URL", "Bootstrap:Node:SignalRBackplaneUrl", overrides);
        AddTrimmedIfPresent(lookup, "STREAMACTIONS_CLUSTER_SHARED_SECRET", "Bootstrap:Node:ClusterSharedSecret", overrides);
        AddTrimmedIfPresent(lookup, "STREAMACTIONS_TRUSTED_CLUSTER_CERTS", "Bootstrap:Node:TrustedClusterCertThumbprints", overrides);

        string? shardingMode = lookup("STREAMACTIONS_SHARDING_MODE");
        if (!string.IsNullOrWhiteSpace(shardingMode)
            && DaemonCliParser.TryParseShardingMode(shardingMode.Trim(), out ShardAssignmentMode parsedShardingMode))
        {
            overrides["Bootstrap:Node:ShardingMode"] = parsedShardingMode.ToString();
        }

        AddTrimmedIfPresent(lookup, "STREAMACTIONS_VIRTUAL_BUCKETS", "Bootstrap:Node:VirtualBucketCount", overrides);
        AddTrimmedIfPresent(lookup, "STREAMACTIONS_LEASE_DURATION_SECONDS", "Bootstrap:Node:LeaseDurationSeconds", overrides);
        AddTrimmedIfPresent(lookup, "STREAMACTIONS_LEASE_RENEW_SECONDS", "Bootstrap:Node:LeaseRenewIntervalSeconds", overrides);
        AddTrimmedIfPresent(lookup, "STREAMACTIONS_DRAIN_TIMEOUT_SECONDS", "Bootstrap:Node:GracefulDrainTimeoutSeconds", overrides);
        AddTrimmedIfPresent(lookup, "STREAMACTIONS_HUB_PEER_URL", "Bootstrap:Node:HubPeerUrl", overrides);
        AddTrimmedIfPresent(lookup, "STREAMACTIONS_PEER_HUB_URLS", "Bootstrap:Node:PeerHubUrls", overrides);
        AddTrimmedIfPresent(lookup, "STREAMACTIONS_EXPOSE_METRICS", "Bootstrap:Node:ExposeMetrics", overrides);

        string? mediaProvider = lookup("STREAMACTIONS_MEDIA_STORAGE_PROVIDER");
        if (!string.IsNullOrWhiteSpace(mediaProvider)
            && DaemonCliParser.TryParseMediaStorageProvider(mediaProvider.Trim(), out MediaStorageProvider parsedProvider))
        {
            overrides["Bootstrap:MediaStorage:Provider"] = parsedProvider.ToString();
        }

        AddTrimmedIfPresent(lookup, "STREAMACTIONS_MEDIA_STORAGE_ENDPOINT", "Bootstrap:MediaStorage:Endpoint", overrides);
        AddTrimmedIfPresent(lookup, "STREAMACTIONS_MEDIA_STORAGE_BUCKET", "Bootstrap:MediaStorage:Bucket", overrides);
        AddTrimmedIfPresent(lookup, "STREAMACTIONS_MEDIA_STORAGE_REGION", "Bootstrap:MediaStorage:Region", overrides);
        AddTrimmedIfPresent(lookup, "STREAMACTIONS_MEDIA_STORAGE_ACCESS_KEY_ID", "Bootstrap:MediaStorage:AccessKeyId", overrides);
        AddTrimmedIfPresent(lookup, "STREAMACTIONS_MEDIA_STORAGE_SECRET_ACCESS_KEY", "Bootstrap:MediaStorage:SecretAccessKey", overrides);
        AddTrimmedIfPresent(lookup, "STREAMACTIONS_MEDIA_STORAGE_KEY_PREFIX", "Bootstrap:MediaStorage:KeyPrefix", overrides);
        AddTrimmedIfPresent(lookup, "STREAMACTIONS_MEDIA_STORAGE_FORCE_PATH_STYLE", "Bootstrap:MediaStorage:ForcePathStyle", overrides);

        return overrides;
    }

    /// <summary>
    /// Applies default path configuration, flat security/cluster/media environment variables, and parsed CLI overrides to the host configuration builder.
    /// </summary>
    /// <param name="configurationBuilder">The configuration builder to update.</param>
    /// <param name="cliOptions">The parsed CLI options.</param>
    public static void ApplyToConfigurationBuilder(
        IConfigurationBuilder configurationBuilder,
        DaemonCliOptions cliOptions)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);
        ArgumentNullException.ThrowIfNull(cliOptions);

        IReadOnlyDictionary<string, string?> fhsDefaults = GetDefaultPathConfiguration(ShouldUseLinuxFhsDefaults());
        if (fhsDefaults.Count > 0)
        {
            configurationBuilder.Sources.Insert(0, new MemoryConfigurationSource
            {
                InitialData = fhsDefaults,
            });
        }

        IReadOnlyDictionary<string, string?> databaseEnv = GetDatabaseEnvironmentConfiguration();
        if (databaseEnv.Count > 0)
        {
            _ = configurationBuilder.AddInMemoryCollection(databaseEnv);
        }

        IReadOnlyDictionary<string, string?> securityEnv = GetSecurityEnvironmentConfiguration();
        if (securityEnv.Count > 0)
        {
            _ = configurationBuilder.AddInMemoryCollection(securityEnv);
        }

        IReadOnlyDictionary<string, string?> clusterMediaEnv = GetClusterAndMediaEnvironmentConfiguration();
        if (clusterMediaEnv.Count > 0)
        {
            _ = configurationBuilder.AddInMemoryCollection(clusterMediaEnv);
        }

        if (cliOptions.ConfigurationOverrides.Count > 0)
        {
            _ = configurationBuilder.AddInMemoryCollection(cliOptions.ConfigurationOverrides);
        }
    }

    /// <summary>
    /// Builds pre-database <see cref="BootstrapOptions"/> from FHS defaults, environment variables, CLI arguments, and optional <c>bootstrap.sentry.json</c>.
    /// </summary>
    /// <param name="cliOptions">The parsed CLI options.</param>
    /// <param name="getEnvironmentVariable">Optional environment variable lookup delegate used for testing.</param>
    /// <returns>The resolved <see cref="BootstrapOptions"/>.</returns>
    public static BootstrapOptions BuildPreDatabaseOptions(
        DaemonCliOptions cliOptions,
        Func<string, string?>? getEnvironmentVariable = null)
    {
        ArgumentNullException.ThrowIfNull(cliOptions);

        ConfigurationBuilder configBuilder = new();
        IReadOnlyDictionary<string, string?> fhsDefaults = GetDefaultPathConfiguration(ShouldUseLinuxFhsDefaults());
        if (fhsDefaults.Count > 0)
        {
            _ = configBuilder.AddInMemoryCollection(fhsDefaults);
        }

        _ = configBuilder.AddEnvironmentVariables();
        _ = configBuilder.AddEnvironmentVariables("STREAMACTIONS_");

        IReadOnlyDictionary<string, string?> databaseEnv = GetDatabaseEnvironmentConfiguration(getEnvironmentVariable);
        if (databaseEnv.Count > 0)
        {
            _ = configBuilder.AddInMemoryCollection(databaseEnv);
        }

        IReadOnlyDictionary<string, string?> securityEnv = GetSecurityEnvironmentConfiguration(getEnvironmentVariable);
        if (securityEnv.Count > 0)
        {
            _ = configBuilder.AddInMemoryCollection(securityEnv);
        }

        IReadOnlyDictionary<string, string?> clusterMediaEnv = GetClusterAndMediaEnvironmentConfiguration(getEnvironmentVariable);
        if (clusterMediaEnv.Count > 0)
        {
            _ = configBuilder.AddInMemoryCollection(clusterMediaEnv);
        }

        if (cliOptions.ConfigurationOverrides.Count > 0)
        {
            _ = configBuilder.AddInMemoryCollection(cliOptions.ConfigurationOverrides);
        }

        IConfigurationRoot config = configBuilder.Build();
        BootstrapOptions bootstrap = new();
        config.GetSection(BootstrapOptions.SectionName).Bind(bootstrap);
        if (string.IsNullOrWhiteSpace(config["Bootstrap:Database:AutoMigrate"])
            && bool.TryParse(config["Database:AutoMigrate"], out bool autoMigrateFallback))
        {
            bootstrap.Database.AutoMigrate = autoMigrateFallback;
        }

        SentryBootstrapInitializer.ApplyBootstrapFileToOptions(bootstrap, cliOptions.SentryOptIn);
        return bootstrap;
    }

    /// <summary>
    /// Copies a non-whitespace environment variable value into <paramref name="overrides"/> under <paramref name="configKey"/>.
    /// </summary>
    /// <param name="lookup">The environment variable lookup delegate.</param>
    /// <param name="envVarName">The environment variable name.</param>
    /// <param name="configKey">The target configuration key.</param>
    /// <param name="overrides">The dictionary collecting configuration overrides.</param>
    private static void AddTrimmedIfPresent(
        Func<string, string?> lookup,
        string envVarName,
        string configKey,
        Dictionary<string, string?> overrides)
    {
        string? value = lookup(envVarName);
        if (!string.IsNullOrWhiteSpace(value))
        {
            overrides[configKey] = value.Trim();
        }
    }
}
