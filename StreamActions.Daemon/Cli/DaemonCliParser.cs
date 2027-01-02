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
using StreamActions.Core.Configuration;

namespace StreamActions.Daemon.Cli;

/// <summary>
/// Parses daemon command-line flags and <c>exec</c> IPC subcommands while tolerating unknown host arguments.
/// </summary>
internal static class DaemonCliParser
{
    /// <summary>
    /// Parses the provided command-line arguments into <see cref="DaemonCliOptions"/>.
    /// </summary>
    /// <param name="args">The raw command-line arguments.</param>
    /// <returns>The parsed <see cref="DaemonCliOptions"/> instance.</returns>
    public static DaemonCliOptions Parse(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        bool noWeb = false;
        bool healthCheck = false;
        bool migrateOnly = false;
        bool generateDocs = false;
        string? generateDocsOutputDir = null;
        bool verifyNoChanges = false;
        bool sentryOptIn = false;
        bool isExecMode = false;
        string? execCommand = null;
        Dictionary<string, string?> overrides = new(StringComparer.OrdinalIgnoreCase);
        List<string> remainingArgs = [];

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (string.IsNullOrWhiteSpace(arg))
            {
                continue;
            }

            if (string.Equals(arg, "exec", StringComparison.OrdinalIgnoreCase))
            {
                isExecMode = true;
                execCommand = i + 1 < args.Length
                    ? string.Join(' ', args[(i + 1)..])
                    : string.Empty;
                break;
            }

            if (string.Equals(arg, "--no-web", StringComparison.OrdinalIgnoreCase))
            {
                noWeb = true;
                continue;
            }

            if (string.Equals(arg, "--healthcheck", StringComparison.OrdinalIgnoreCase))
            {
                healthCheck = true;
                continue;
            }

            if (string.Equals(arg, "--migrate-only", StringComparison.OrdinalIgnoreCase))
            {
                migrateOnly = true;
                continue;
            }

            if (TryReadBooleanFlag(arg, "--auto-migrate", out string? autoMigrate))
            {
                overrides["Bootstrap:Database:AutoMigrate"] = autoMigrate;
                continue;
            }

            if (arg.StartsWith("--generate-docs=", StringComparison.OrdinalIgnoreCase))
            {
                generateDocs = true;
                string value = arg["--generate-docs=".Length..].Trim();
                generateDocsOutputDir = string.IsNullOrWhiteSpace(value) ? null : value;
                continue;
            }

            if (string.Equals(arg, "--generate-docs", StringComparison.OrdinalIgnoreCase))
            {
                generateDocs = true;
                if (i + 1 < args.Length
                    && !string.IsNullOrWhiteSpace(args[i + 1])
                    && !args[i + 1].StartsWith('-')
                    && !string.Equals(args[i + 1], "exec", StringComparison.OrdinalIgnoreCase))
                {
                    i++;
                    generateDocsOutputDir = args[i].Trim();
                }

                continue;
            }

            if (string.Equals(arg, "--verify-no-changes", StringComparison.OrdinalIgnoreCase))
            {
                verifyNoChanges = true;
                continue;
            }

            if (string.Equals(arg, "--sentry-opt-in", StringComparison.OrdinalIgnoreCase))
            {
                sentryOptIn = true;
                overrides["Bootstrap:Sentry:Enabled"] = "true";
                continue;
            }

            if (TryReadBooleanFlag(arg, "--disable-external-plugins", out string? disableExternalPlugins))
            {
                overrides["Bootstrap:Security:DisableExternalPlugins"] = disableExternalPlugins;
                continue;
            }

            if (TryReadBooleanFlag(args[i], "--allow-unsigned-local-plugins", out string? allowUnsignedLocalPlugins))
            {
                overrides["Bootstrap:Security:AllowUnsignedLocalPlugins"] = allowUnsignedLocalPlugins;
                continue;
            }

            if (TryReadOption(args, ref i, "--plugin-signature-policy", out string? signaturePolicy))
            {
                if (TryParsePluginSignaturePolicy(signaturePolicy, out PluginSignaturePolicy parsedPolicy))
                {
                    overrides["Bootstrap:Security:PluginSignaturePolicy"] = parsedPolicy.ToString();
                }

                continue;
            }

            if (TryReadOption(args, ref i, "--mode", out string? modeValue))
            {
                if (TryParseNodeMode(modeValue, out NodeMode parsedMode))
                {
                    overrides["Bootstrap:Node:Mode"] = parsedMode.ToString();
                }

                continue;
            }

            if (TryReadBooleanFlag(arg, "--host-cluster-hub", out string? hostClusterHub))
            {
                overrides["Bootstrap:Node:HostClusterHub"] = hostClusterHub;
                continue;
            }

            if (TryReadBooleanFlag(arg, "--host-web", out string? hostWeb))
            {
                overrides["Bootstrap:Node:HostWebFrontend"] = hostWeb;
                continue;
            }

            if (TryReadOption(args, ref i, "--backplane-url", out string? backplaneUrl))
            {
                overrides["Bootstrap:Node:SignalRBackplaneUrl"] = backplaneUrl;
                continue;
            }

            if (TryReadOption(args, ref i, "--cluster-shared-secret", out string? clusterSecret))
            {
                overrides["Bootstrap:Node:ClusterSharedSecret"] = clusterSecret;
                continue;
            }

            if (TryReadOption(args, ref i, "--trusted-cluster-certs", out string? trustedCerts))
            {
                overrides["Bootstrap:Node:TrustedClusterCertThumbprints"] = trustedCerts;
                continue;
            }

            if (TryReadOption(args, ref i, "--media-storage-provider", out string? mediaProvider))
            {
                if (TryParseMediaStorageProvider(mediaProvider, out MediaStorageProvider parsedProvider))
                {
                    overrides["Bootstrap:MediaStorage:Provider"] = parsedProvider.ToString();
                }

                continue;
            }

            if (TryReadOption(args, ref i, "--media-storage-endpoint", out string? mediaEndpoint))
            {
                overrides["Bootstrap:MediaStorage:Endpoint"] = mediaEndpoint;
                continue;
            }

            if (TryReadOption(args, ref i, "--media-storage-bucket", out string? mediaBucket))
            {
                overrides["Bootstrap:MediaStorage:Bucket"] = mediaBucket;
                continue;
            }

            if (TryReadOption(args, ref i, "--media-storage-region", out string? mediaRegion))
            {
                overrides["Bootstrap:MediaStorage:Region"] = mediaRegion;
                continue;
            }

            if (TryReadOption(args, ref i, "--media-storage-access-key-id", out string? mediaAccessKeyId))
            {
                overrides["Bootstrap:MediaStorage:AccessKeyId"] = mediaAccessKeyId;
                continue;
            }

            if (TryReadOption(args, ref i, "--media-storage-secret-access-key", out string? mediaSecretAccessKey))
            {
                overrides["Bootstrap:MediaStorage:SecretAccessKey"] = mediaSecretAccessKey;
                continue;
            }

            if (TryReadOption(args, ref i, "--media-storage-key-prefix", out string? mediaKeyPrefix))
            {
                overrides["Bootstrap:MediaStorage:KeyPrefix"] = mediaKeyPrefix;
                continue;
            }

            if (TryReadBooleanFlag(arg, "--media-storage-force-path-style", out string? mediaForcePathStyle))
            {
                overrides["Bootstrap:MediaStorage:ForcePathStyle"] = mediaForcePathStyle;
                continue;
            }

            if (TryReadOption(args, ref i, "--shard-id", out string? shardId))
            {
                overrides["Bootstrap:Node:ShardId"] = shardId;
                continue;
            }

            if (TryReadOption(args, ref i, "--total-shards", out string? totalShards))
            {
                overrides["Bootstrap:Node:TotalShards"] = totalShards;
                continue;
            }

            if (TryReadOption(args, ref i, "--sharding-mode", out string? shardingMode))
            {
                if (TryParseShardingMode(shardingMode, out ShardAssignmentMode parsedShardingMode))
                {
                    overrides["Bootstrap:Node:ShardingMode"] = parsedShardingMode.ToString();
                }

                continue;
            }

            if (TryReadOption(args, ref i, "--virtual-buckets", out string? virtualBuckets))
            {
                overrides["Bootstrap:Node:VirtualBucketCount"] = virtualBuckets;
                continue;
            }

            if (TryReadOption(args, ref i, "--lease-duration-seconds", out string? leaseDurationSeconds))
            {
                overrides["Bootstrap:Node:LeaseDurationSeconds"] = leaseDurationSeconds;
                continue;
            }

            if (TryReadOption(args, ref i, "--lease-renew-seconds", out string? leaseRenewSeconds))
            {
                overrides["Bootstrap:Node:LeaseRenewIntervalSeconds"] = leaseRenewSeconds;
                continue;
            }

            if (TryReadOption(args, ref i, "--drain-timeout-seconds", out string? drainTimeoutSeconds))
            {
                overrides["Bootstrap:Node:GracefulDrainTimeoutSeconds"] = drainTimeoutSeconds;
                continue;
            }

            if (TryReadOption(args, ref i, "--hub-peer-url", out string? hubPeerUrl))
            {
                overrides["Bootstrap:Node:HubPeerUrl"] = hubPeerUrl;
                continue;
            }

            if (TryReadOption(args, ref i, "--peer-hub-urls", out string? peerHubUrls))
            {
                overrides["Bootstrap:Node:PeerHubUrls"] = peerHubUrls;
                continue;
            }

            if (TryReadBooleanFlag(arg, "--expose-metrics", out string? exposeMetrics))
            {
                overrides["Bootstrap:Node:ExposeMetrics"] = exposeMetrics;
                continue;
            }

            if (TryReadOption(args, ref i, "--config-dir", out string? configDir))
            {
                overrides["Bootstrap:Paths:ConfigDir"] = configDir;
                continue;
            }

            if (TryReadOption(args, ref i, "--data-dir", out string? dataDir))
            {
                overrides["Bootstrap:Paths:DataDir"] = dataDir;
                continue;
            }

            if (TryReadOption(args, ref i, "--log-dir", out string? logDir))
            {
                overrides["Bootstrap:Paths:LogDir"] = logDir;
                continue;
            }

            if (TryReadOption(args, ref i, "--plugins-dir", out string? pluginsDir))
            {
                overrides["Bootstrap:Paths:PluginsDir"] = pluginsDir;
                continue;
            }

            if (TryReadOption(args, ref i, "--backup-dir", out string? backupDir))
            {
                overrides["Bootstrap:Paths:BackupDir"] = backupDir;
                continue;
            }

            if (TryReadOption(args, ref i, "--bootstrap-log-level", out string? logLevel))
            {
                overrides["Bootstrap:BootstrapLogLevel"] = logLevel;
                continue;
            }

            remainingArgs.Add(arg);
        }

        return new DaemonCliOptions
        {
            NoWeb = noWeb,
            HealthCheck = healthCheck,
            MigrateOnly = migrateOnly,
            GenerateDocs = generateDocs,
            GenerateDocsOutputDir = generateDocsOutputDir,
            VerifyNoChanges = verifyNoChanges,
            SentryOptIn = sentryOptIn,
            IsExecMode = isExecMode,
            ExecCommand = execCommand,
            ConfigurationOverrides = overrides,
            RemainingArgs = remainingArgs,
        };
    }

    /// <summary>
    /// Attempts to read an option value from <paramref name="args"/> at <paramref name="index"/> in either <c>--opt=val</c> or <c>--opt val</c> form.
    /// </summary>
    /// <param name="args">The command-line argument array.</param>
    /// <param name="index">The current argument index, advanced if the value is read from the next argument.</param>
    /// <param name="optionName">The option flag name to match.</param>
    /// <param name="value">When this method returns, contains the option value if matched; otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> if the option was matched; otherwise <see langword="false"/>.</returns>
    private static bool TryReadOption(string[] args, ref int index, string optionName, out string? value)
    {
        string arg = args[index];
        string prefix = $"{optionName}=";
        if (arg.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            value = arg[prefix.Length..];
            return true;
        }

        if (string.Equals(arg, optionName, StringComparison.OrdinalIgnoreCase) && (index + 1 < args.Length))
        {
            index++;
            value = args[index];
            return true;
        }

        value = null;
        return false;
    }

    /// <summary>
    /// Attempts to parse a boolean CLI flag in either bare (<c>--flag</c>) or explicit (<c>--flag=true|false</c>) form.
    /// </summary>
    /// <param name="arg">The raw argument token.</param>
    /// <param name="flagName">The flag name to match.</param>
    /// <param name="value">When this method returns <see langword="true"/>, contains the normalized boolean string value.</param>
    /// <returns><see langword="true"/> if the argument matched <paramref name="flagName"/>; otherwise <see langword="false"/>.</returns>
    private static bool TryReadBooleanFlag(string arg, string flagName, out string? value)
    {
        if (string.Equals(arg, flagName, StringComparison.OrdinalIgnoreCase))
        {
            value = "true";
            return true;
        }

        string prefix = $"{flagName}=";
        if (arg.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            string rawValue = arg[prefix.Length..].Trim();
            value = string.IsNullOrWhiteSpace(rawValue) ? "true" : rawValue;
            return true;
        }

        value = null;
        return false;
    }

    /// <summary>
    /// Attempts to parse a node mode string or alias into a <see cref="NodeMode"/> value.
    /// </summary>
    /// <param name="value">The raw mode string.</param>
    /// <param name="mode">When this method returns, contains the parsed <see cref="NodeMode"/> if successful.</param>
    /// <returns><see langword="true"/> if <paramref name="value"/> was recognized; otherwise <see langword="false"/>.</returns>
    internal static bool TryParseNodeMode(string? value, out NodeMode mode)
    {
        if (string.Equals(value, "all", StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "allinone", StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "all-in-one", StringComparison.OrdinalIgnoreCase))
        {
            mode = NodeMode.AllInOne;
            return true;
        }

        if (string.Equals(value, "source", StringComparison.OrdinalIgnoreCase))
        {
            mode = NodeMode.Source;
            return true;
        }

        if (string.Equals(value, "sink", StringComparison.OrdinalIgnoreCase))
        {
            mode = NodeMode.Sink;
            return true;
        }

        if (string.Equals(value, "web", StringComparison.OrdinalIgnoreCase))
        {
            mode = NodeMode.Web;
            return true;
        }

        if (string.Equals(value, "hub", StringComparison.OrdinalIgnoreCase))
        {
            mode = NodeMode.Hub;
            return true;
        }

        return Enum.TryParse(value, ignoreCase: true, out mode);
    }

    /// <summary>
    /// Attempts to parse a sharding mode string or alias into a <see cref="ShardAssignmentMode"/> value.
    /// </summary>
    /// <param name="value">The raw sharding mode string.</param>
    /// <param name="mode">When this method returns, contains the parsed <see cref="ShardAssignmentMode"/> if successful.</param>
    /// <returns><see langword="true"/> if <paramref name="value"/> was recognized; otherwise <see langword="false"/>.</returns>
    internal static bool TryParseShardingMode(string? value, out ShardAssignmentMode mode)
    {
        if (string.Equals(value, "dynamic", StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "dynamic-lease", StringComparison.OrdinalIgnoreCase))
        {
            mode = ShardAssignmentMode.DynamicLease;
            return true;
        }

        if (string.Equals(value, "static", StringComparison.OrdinalIgnoreCase))
        {
            mode = ShardAssignmentMode.Static;
            return true;
        }

        return Enum.TryParse(value?.Trim(), ignoreCase: true, out mode) && Enum.IsDefined(mode);
    }

    /// <summary>
    /// Attempts to parse a media storage provider string into a <see cref="MediaStorageProvider"/> value.
    /// </summary>
    /// <param name="value">The raw provider string.</param>
    /// <param name="provider">When this method returns, contains the parsed <see cref="MediaStorageProvider"/> if successful.</param>
    /// <returns><see langword="true"/> if <paramref name="value"/> was recognized; otherwise <see langword="false"/>.</returns>
    internal static bool TryParseMediaStorageProvider(string? value, out MediaStorageProvider provider)
    {
        if (string.Equals(value, "local", StringComparison.OrdinalIgnoreCase))
        {
            provider = MediaStorageProvider.Local;
            return true;
        }

        if (string.Equals(value, "s3", StringComparison.OrdinalIgnoreCase))
        {
            provider = MediaStorageProvider.S3;
            return true;
        }

        return Enum.TryParse(value, ignoreCase: true, out provider);
    }

    /// <summary>
    /// Attempts to parse a plugin signature policy string or kebab-case alias into a <see cref="PluginSignaturePolicy"/> value.
    /// </summary>
    /// <param name="value">The raw policy string.</param>
    /// <param name="policy">When this method returns, contains the parsed <see cref="PluginSignaturePolicy"/> if successful.</param>
    /// <returns><see langword="true"/> if <paramref name="value"/> was recognized; otherwise <see langword="false"/>.</returns>
    private static bool TryParsePluginSignaturePolicy(string? value, out PluginSignaturePolicy policy)
    {
        if (string.Equals(value, "prefer-pqc-with-fallback", StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "prefer-pqc", StringComparison.OrdinalIgnoreCase))
        {
            policy = PluginSignaturePolicy.PreferPqcWithFallback;
            return true;
        }

        if (string.Equals(value, "require-pqc", StringComparison.OrdinalIgnoreCase))
        {
            policy = PluginSignaturePolicy.RequirePqc;
            return true;
        }

        return Enum.TryParse(value?.Trim(), ignoreCase: true, out policy) && Enum.IsDefined(policy);
    }
}
