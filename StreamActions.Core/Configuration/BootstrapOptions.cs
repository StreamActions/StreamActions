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

using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Configuration;

/// <summary>
/// Host-level bootstrap configuration strictly limited to pre-database startup categories.
/// </summary>
public sealed class BootstrapOptions
{
    /// <summary>
    /// The configuration section name for bootstrap options.
    /// </summary>
    public const string SectionName = "Bootstrap";

    /// <summary>
    /// Gets or sets the database connectivity bootstrap options.
    /// </summary>
    public DatabaseBootstrapOptions Database { get; set; } = new();

    /// <summary>
    /// Gets or sets the pre-database Sentry telemetry bootstrap options.
    /// </summary>
    public SentryBootstrapOptions Sentry { get; set; } = new();

    /// <summary>
    /// Gets or sets the Data Protection key-ring wrapping bootstrap options.
    /// </summary>
    public DataProtectionBootstrapOptions DataProtection { get; set; } = new();

    /// <summary>
    /// Gets or sets the per-node cluster identity bootstrap options.
    /// </summary>
    public NodeBootstrapOptions Node { get; set; } = new();

    /// <summary>
    /// Gets or sets the immutable host filesystem path bootstrap options.
    /// </summary>
    public PathBootstrapOptions Paths { get; set; } = new();

    /// <summary>
    /// Gets or sets the immutable host security disable switch bootstrap options.
    /// </summary>
    public SecurityBootstrapOptions Security { get; set; } = new();

    /// <summary>
    /// Gets or sets the media blob storage bootstrap options.
    /// </summary>
    public MediaStorageBootstrapOptions MediaStorage { get; set; } = new();

    /// <summary>
    /// Gets or sets the Kestrel HTTP server limit bootstrap options.
    /// </summary>
    public ServerBootstrapOptions Server { get; set; } = new();

    /// <summary>
    /// Gets or sets the bootstrap log level used before runtime log levels load from the database.
    /// </summary>
    public string BootstrapLogLevel { get; set; } = "Information";
}

/// <summary>
/// Pre-database connectivity options.
/// </summary>
public sealed class DatabaseBootstrapOptions
{
    /// <summary>
    /// Gets or sets the database provider.
    /// </summary>
    public DatabaseProvider Provider { get; set; } = DatabaseProvider.Sqlite;

    /// <summary>
    /// Gets or sets the optional database connection string.
    /// </summary>
    public string? ConnectionString { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether pending core and plugin database migrations are applied automatically on startup.
    /// </summary>
    /// <remarks>
    /// <para>
    /// When <see langword="false"/>, startup verifies that no core or plugin migrations are pending and exits with an error if any are required. Already-applied future migrations are tolerated for rolling rollback compatibility.
    /// </para>
    /// </remarks>
    public bool AutoMigrate { get; set; } = true;
}

/// <summary>
/// Early pre-database Sentry initialization options.
/// </summary>
public sealed class SentryBootstrapOptions
{
    /// <summary>
    /// Gets or sets a value indicating whether Sentry is enabled at startup.
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// Gets or sets the Sentry DSN.
    /// </summary>
    public string? Dsn { get; set; }

    /// <summary>
    /// Gets or sets the Sentry environment name.
    /// </summary>
    public string? Environment { get; set; }

    /// <summary>
    /// Gets or sets the Sentry traces sample rate.
    /// </summary>
    public double TracesSampleRate { get; set; }
}

/// <summary>
/// Cryptographic key-ring separation options for ASP.NET Core Data Protection.
/// </summary>
public sealed class DataProtectionBootstrapOptions
{
    /// <summary>
    /// Gets or sets the directory where Data Protection keys are persisted.
    /// </summary>
    public string? KeyRingDir { get; set; }

    /// <summary>
    /// Gets or sets the optional path to the 256-bit (32-byte) Base64 root key file used to encrypt the Data Protection key ring with AES-256-GCM.
    /// </summary>
    public string? RootKeyPath { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether opt-in Windows DPAPI key-ring protection should be used instead of the default portable AES-256-GCM root key.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Windows DPAPI binds the key ring to the local Windows machine and service user account. Leave <see langword="false"/> to use the default portable ACL-hardened <c>AES-256-GCM</c> root key across Windows, Linux, macOS, and Docker hosts. Ignored on non-Windows hosts.
    /// </para>
    /// </remarks>
    public bool UseWindowsDpapi { get; set; }

    /// <summary>
    /// Gets or sets the optional legacy X.509 certificate path used to protect the Data Protection key ring via classical X.509 certificate wrapping.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This option is retained as a legacy fallback and uses classical RSA <c>EncryptedXml</c> key wrapping, which is deprecated under NIST IR 8547. Prefer <see cref="RootKeyPath"/> or platform DPAPI.
    /// </para>
    /// </remarks>
    public string? CertificatePath { get; set; }

    /// <summary>
    /// Gets or sets the optional password used to decrypt the X.509 certificate specified by <see cref="CertificatePath"/>.
    /// </summary>
    public string? CertificatePassword { get; set; }
}

/// <summary>
/// Per-node identity and clustering options for shared-database deployments.
/// </summary>
public sealed class NodeBootstrapOptions
{
    /// <summary>
    /// Gets or sets the unique identifier for this node instance.
    /// </summary>
    public string InstanceId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the operational mode of this node.
    /// </summary>
    public NodeMode Mode { get; set; } = NodeMode.AllInOne;

    /// <summary>
    /// Gets or sets the zero-based shard index for this node.
    /// </summary>
    public int ShardId { get; set; }

    /// <summary>
    /// Gets or sets the total number of shards in the cluster.
    /// </summary>
    public int TotalShards { get; set; } = 1;

    /// <summary>
    /// Gets or sets the optional SignalR backplane URL for multi-node synchronization.
    /// </summary>
    [SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "Bound from host configuration/environment variables.")]
    public string? SignalRBackplaneUrl { get; set; }

    /// <summary>
    /// Gets or sets the shared secret authenticating sink nodes to source nodes.
    /// </summary>
    public string? ClusterSharedSecret { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this node also hosts the cluster SignalR backplane hub when running in non-<see cref="NodeMode.Hub"/> modes.
    /// </summary>
    public bool HostClusterHub { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether single-shard (<see cref="TotalShards"/> equal to <c>1</c>) <see cref="NodeMode.Source"/> or <see cref="NodeMode.Sink"/> nodes, or <see cref="NodeMode.Hub"/> nodes, co-host the Blazor web frontend unless <c>--no-web</c> is set.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Ignored on multi-shard (<see cref="TotalShards"/> greater than <c>1</c>) <see cref="NodeMode.Source"/> and <see cref="NodeMode.Sink"/> nodes, which remain headless so web traffic is served by dedicated <see cref="NodeMode.Web"/> nodes behind a load balancer.
    /// </para>
    /// </remarks>
    public bool HostWebFrontend { get; set; }

    /// <summary>
    /// Gets or sets comma- or semicolon-separated SHA-256 X.509 certificate thumbprints trusted for cluster mTLS connections.
    /// </summary>
    public string? TrustedClusterCertThumbprints { get; set; }

    /// <summary>
    /// Gets or sets the cluster workspace shard assignment strategy.
    /// </summary>
    public ShardAssignmentMode ShardingMode { get; set; } = ShardAssignmentMode.Static;

    /// <summary>
    /// Gets or sets the total number of virtual partition buckets used when <see cref="ShardingMode"/> is <see cref="ShardAssignmentMode.DynamicLease"/>.
    /// </summary>
    public int VirtualBucketCount { get; set; } = 256;

    /// <summary>
    /// Gets or sets the virtual partition lease and node heartbeat expiration duration in seconds.
    /// </summary>
    public int LeaseDurationSeconds { get; set; } = 15;

    /// <summary>
    /// Gets or sets the interval in seconds at which active nodes renew heartbeats and partition leases.
    /// </summary>
    public int LeaseRenewIntervalSeconds { get; set; } = 5;

    /// <summary>
    /// Gets or sets the maximum graceful drain timeout in seconds before shutdown forcibly releases remaining leases.
    /// </summary>
    public int GracefulDrainTimeoutSeconds { get; set; } = 30;

    /// <summary>
    /// Gets or sets the optional internal SignalR peer hub URL advertised by this node when hosting the cluster hub.
    /// </summary>
    [SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "Bound from host configuration/environment variables.")]
    public string? HubPeerUrl { get; set; }

    /// <summary>
    /// Gets or sets optional comma- or semicolon-separated static peer hub URLs for multi-hub mesh synchronization.
    /// </summary>
    public string? PeerHubUrls { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether Prometheus/OpenTelemetry metrics endpoints are exposed by this host.
    /// </summary>
    public bool ExposeMetrics { get; set; } = true;
}

/// <summary>
/// Host-level filesystem paths that cannot be overridden from the database or web UI.
/// </summary>
public sealed class PathBootstrapOptions
{
    /// <summary>
    /// Gets or sets the configuration directory path.
    /// </summary>
    public string ConfigDir { get; set; } = "config";

    /// <summary>
    /// Gets or sets the data directory path.
    /// </summary>
    public string DataDir { get; set; } = "data";

    /// <summary>
    /// Gets or sets the log directory path.
    /// </summary>
    public string LogDir { get; set; } = "logs";

    /// <summary>
    /// Gets or sets the external plugins directory path.
    /// </summary>
    public string PluginsDir { get; set; } = "plugins";

    /// <summary>
    /// Gets or sets the database backup directory path.
    /// </summary>
    public string BackupDir { get; set; } = "backups";
}

/// <summary>
/// Immutable host-level security ceiling flags.
/// </summary>
public sealed class SecurityBootstrapOptions
{
    /// <summary>
    /// Gets or sets a value indicating whether loading external plugins is disabled at the host level.
    /// </summary>
    public bool DisableExternalPlugins { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether unsigned local external plugins are allowed to load.
    /// </summary>
    public bool AllowUnsignedLocalPlugins { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether ClearScript JavaScript execution is disabled at the host level.
    /// </summary>
    public bool DisableClearScript { get; set; }

    /// <summary>
    /// Gets or sets the cryptographic signature verification policy applied to external plugin packages.
    /// </summary>
    public PluginSignaturePolicy PluginSignaturePolicy { get; set; } = PluginSignaturePolicy.PreferPqcWithFallback;

    /// <summary>
    /// Gets or sets the maximum permitted <c>.saplugin</c> archive size in bytes (defaults to 50 MiB).
    /// </summary>
    public long MaxPluginArchiveBytes { get; set; } = 50L * 1024L * 1024L;

    /// <summary>
    /// Gets a value indicating whether unsigned local external plugins are effectively allowed after enforcing <see cref="DisableExternalPlugins"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// When <see cref="DisableExternalPlugins"/> is <see langword="true"/>, external plugin loading is unconditionally disabled and this property always evaluates to <see langword="false"/>.
    /// </para>
    /// </remarks>
    public bool EffectiveAllowUnsignedLocalPlugins => !this.DisableExternalPlugins && this.AllowUnsignedLocalPlugins;
}

/// <summary>
/// Supported backing providers for content-addressed workspace overlay media blobs.
/// </summary>
public enum MediaStorageProvider
{
    /// <summary>
    /// Local host filesystem storage under <see cref="PathBootstrapOptions.DataDir"/>.
    /// </summary>
    Local = 0,

    /// <summary>
    /// S3- or MinIO-compatible object storage accessed over HTTP/HTTPS with AWS Signature V4.
    /// </summary>
    S3 = 1,
}

/// <summary>
/// Media blob storage configuration options for <see cref="IMediaBlobStore"/> provider selection.
/// </summary>
public sealed class MediaStorageBootstrapOptions
{
    /// <summary>
    /// Gets or sets the active media storage provider.
    /// </summary>
    public MediaStorageProvider Provider { get; set; } = MediaStorageProvider.Local;

    /// <summary>
    /// Gets or sets the S3-compatible HTTP or HTTPS endpoint URL (for example, <c>https://s3.us-east-1.amazonaws.com</c> or <c>http://minio:9000</c>).
    /// </summary>
    public string? Endpoint { get; set; }

    /// <summary>
    /// Gets or sets the target S3 bucket name.
    /// </summary>
    public string? Bucket { get; set; }

    /// <summary>
    /// Gets or sets the AWS signing region (defaults to <c>us-east-1</c>).
    /// </summary>
    public string Region { get; set; } = "us-east-1";

    /// <summary>
    /// Gets or sets the S3 access key identifier.
    /// </summary>
    public string? AccessKeyId { get; set; }

    /// <summary>
    /// Gets or sets the S3 secret access key.
    /// </summary>
    public string? SecretAccessKey { get; set; }

    /// <summary>
    /// Gets or sets an optional object key prefix prepended to <c>{workspaceId:N}/{sha256}</c>.
    /// </summary>
    public string? KeyPrefix { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether path-style S3 URLs (<c>{endpoint}/{bucket}/{key}</c>) should be used instead of virtual-host-style URLs.
    /// </summary>
    public bool ForcePathStyle { get; set; } = true;
}

/// <summary>
/// Pre-database Kestrel server connection, header, and request body limits.
/// </summary>
public sealed class ServerBootstrapOptions
{
    /// <summary>
    /// Gets or sets the default maximum HTTP request body size in bytes (defaults to 32 MiB).
    /// </summary>
    public long MaxRequestBodySizeBytes { get; set; } = 32L * 1024L * 1024L;

    /// <summary>
    /// Gets or sets the maximum number of concurrent open HTTP connections (defaults to 2000).
    /// </summary>
    public long MaxConcurrentConnections { get; set; } = 2000;

    /// <summary>
    /// Gets or sets the maximum number of concurrent upgraded connections such as WebSockets (defaults to 1000).
    /// </summary>
    public long MaxConcurrentUpgradedConnections { get; set; } = 1000;

    /// <summary>
    /// Gets or sets the maximum time in seconds to receive HTTP request headers (defaults to 15).
    /// </summary>
    public int RequestHeadersTimeoutSeconds { get; set; } = 15;

    /// <summary>
    /// Gets or sets the maximum number of headers allowed per HTTP request (defaults to 64).
    /// </summary>
    public int MaxRequestHeaderCount { get; set; } = 64;
}
