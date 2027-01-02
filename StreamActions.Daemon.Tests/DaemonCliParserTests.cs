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

using FluentAssertions;
using Microsoft.Extensions.Configuration;
using StreamActions.Core.Configuration;
using StreamActions.Daemon.Cli;
using Xunit;

namespace StreamActions.Daemon.Tests;

public sealed class DaemonCliParserTests
{
    #region Parse
    [Fact]
    [Trait("Member", "Parse")]
    public void Parse_WhenAllDaemonFlagsProvided_MapsBootstrapOverridesAndOptions()
    {
        string[] args =
        [
            "--no-web",
            "--mode=source",
            "--shard-id=3",
            "--total-shards=8",
            "--disable-external-plugins",
            "--allow-unsigned-local-plugins",
            "--plugin-signature-policy=RequirePqc",
            "--config-dir=/tmp/cfg",
            "--data-dir=/tmp/data",
            "--log-dir=/tmp/logs",
            "--plugins-dir=/tmp/plugins",
            "--backup-dir=/tmp/backups",
            "--bootstrap-log-level=Debug",
            "--sentry-opt-in",
        ];

        DaemonCliOptions parsed = DaemonCliParser.Parse(args);

        _ = parsed.NoWeb.Should().BeTrue();
        _ = parsed.HealthCheck.Should().BeFalse();
        _ = parsed.SentryOptIn.Should().BeTrue();
        _ = parsed.IsExecMode.Should().BeFalse();
        _ = parsed.RemainingArgs.Should().BeEmpty();
        _ = parsed.ConfigurationOverrides.Should().Contain(new KeyValuePair<string, string?>("Bootstrap:Node:Mode", "Source"));
        _ = parsed.ConfigurationOverrides.Should().Contain(new KeyValuePair<string, string?>("Bootstrap:Node:ShardId", "3"));
        _ = parsed.ConfigurationOverrides.Should().Contain(new KeyValuePair<string, string?>("Bootstrap:Node:TotalShards", "8"));
        _ = parsed.ConfigurationOverrides.Should().Contain(new KeyValuePair<string, string?>("Bootstrap:Security:DisableExternalPlugins", "true"));
        _ = parsed.ConfigurationOverrides.Should().Contain(new KeyValuePair<string, string?>("Bootstrap:Security:AllowUnsignedLocalPlugins", "true"));
        _ = parsed.ConfigurationOverrides.Should().Contain(new KeyValuePair<string, string?>("Bootstrap:Security:PluginSignaturePolicy", "RequirePqc"));
        _ = parsed.ConfigurationOverrides.Should().Contain(new KeyValuePair<string, string?>("Bootstrap:Paths:ConfigDir", "/tmp/cfg"));
        _ = parsed.ConfigurationOverrides.Should().Contain(new KeyValuePair<string, string?>("Bootstrap:Paths:DataDir", "/tmp/data"));
        _ = parsed.ConfigurationOverrides.Should().Contain(new KeyValuePair<string, string?>("Bootstrap:Paths:LogDir", "/tmp/logs"));
        _ = parsed.ConfigurationOverrides.Should().Contain(new KeyValuePair<string, string?>("Bootstrap:Paths:PluginsDir", "/tmp/plugins"));
        _ = parsed.ConfigurationOverrides.Should().Contain(new KeyValuePair<string, string?>("Bootstrap:Paths:BackupDir", "/tmp/backups"));
        _ = parsed.ConfigurationOverrides.Should().Contain(new KeyValuePair<string, string?>("Bootstrap:BootstrapLogLevel", "Debug"));
        _ = parsed.ConfigurationOverrides.Should().Contain(new KeyValuePair<string, string?>("Bootstrap:Sentry:Enabled", "true"));
    }

    [Theory]
    [Trait("Member", "Parse")]
    [InlineData("all", "AllInOne")]
    [InlineData("allinone", "AllInOne")]
    [InlineData("source", "Source")]
    [InlineData("sink", "Sink")]
    [InlineData("web", "Web")]
    [InlineData("hub", "Hub")]
    public void Parse_WhenSpaceSeparatedModeProvided_MapsExpectedNodeMode(string inputMode, string expectedMode)
    {
        DaemonCliOptions parsed = DaemonCliParser.Parse(["--mode", inputMode]);

        _ = parsed.ConfigurationOverrides["Bootstrap:Node:Mode"].Should().Be(expectedMode);
    }

    [Fact]
    [Trait("Member", "Parse")]
    public void Parse_WhenClusterAndMediaStorageFlagsProvided_MapsExpectedBootstrapOverrides()
    {
        string[] args =
        [
            "--mode=web",
            "--host-cluster-hub",
            "--backplane-url", "https://hub.internal:8443",
            "--cluster-shared-secret=0123456789abcdef0123456789abcdef",
            "--trusted-cluster-certs", "AABBCCDD,EEFF0011",
            "--media-storage-provider=s3",
            "--media-storage-endpoint", "http://minio:9000",
            "--media-storage-bucket=sa-media",
            "--media-storage-region=us-west-2",
            "--media-storage-access-key-id=access-key",
            "--media-storage-secret-access-key=secret-key",
            "--media-storage-key-prefix=prod/",
            "--media-storage-force-path-style=false",
        ];

        DaemonCliOptions parsed = DaemonCliParser.Parse(args);

        _ = parsed.ConfigurationOverrides["Bootstrap:Node:Mode"].Should().Be("Web");
        _ = parsed.ConfigurationOverrides["Bootstrap:Node:HostClusterHub"].Should().Be("true");
        _ = parsed.ConfigurationOverrides["Bootstrap:Node:SignalRBackplaneUrl"].Should().Be("https://hub.internal:8443");
        _ = parsed.ConfigurationOverrides["Bootstrap:Node:ClusterSharedSecret"].Should().Be("0123456789abcdef0123456789abcdef");
        _ = parsed.ConfigurationOverrides["Bootstrap:Node:TrustedClusterCertThumbprints"].Should().Be("AABBCCDD,EEFF0011");
        _ = parsed.ConfigurationOverrides["Bootstrap:MediaStorage:Provider"].Should().Be("S3");
        _ = parsed.ConfigurationOverrides["Bootstrap:MediaStorage:Endpoint"].Should().Be("http://minio:9000");
        _ = parsed.ConfigurationOverrides["Bootstrap:MediaStorage:Bucket"].Should().Be("sa-media");
        _ = parsed.ConfigurationOverrides["Bootstrap:MediaStorage:Region"].Should().Be("us-west-2");
        _ = parsed.ConfigurationOverrides["Bootstrap:MediaStorage:AccessKeyId"].Should().Be("access-key");
        _ = parsed.ConfigurationOverrides["Bootstrap:MediaStorage:SecretAccessKey"].Should().Be("secret-key");
        _ = parsed.ConfigurationOverrides["Bootstrap:MediaStorage:KeyPrefix"].Should().Be("prod/");
        _ = parsed.ConfigurationOverrides["Bootstrap:MediaStorage:ForcePathStyle"].Should().Be("false");
    }

    [Theory]
    [Trait("Member", "Parse")]
    [InlineData("--host-web", "true")]
    [InlineData("--host-web=true", "true")]
    [InlineData("--host-web=false", "false")]
    public void Parse_WhenHostWebFlagProvided_MapsHostWebFrontendOverride(string flag, string expectedValue)
    {
        DaemonCliOptions parsed = DaemonCliParser.Parse(["--mode=sink", flag]);

        _ = parsed.ConfigurationOverrides["Bootstrap:Node:HostWebFrontend"].Should().Be(expectedValue);
    }

    [Fact]
    [Trait("Member", "BuildPreDatabaseOptions")]
    public void BuildPreDatabaseOptions_WhenClusterAndMediaEnvVarsProvided_BindsNodeAndMediaStorageOptions()
    {
        DaemonCliOptions emptyCli = DaemonCliParser.Parse([]);

        BootstrapOptions resolved = DaemonBootstrapConfiguration.BuildPreDatabaseOptions(
            emptyCli,
            name => name switch
            {
                "STREAMACTIONS_NODE_MODE" => "hub",
                "STREAMACTIONS_HOST_CLUSTER_HUB" => "true",
                "STREAMACTIONS_SIGNALR_BACKPLANE_URL" => "https://hub.cluster.local",
                "STREAMACTIONS_CLUSTER_SHARED_SECRET" => "0123456789abcdef0123456789abcdef",
                "STREAMACTIONS_TRUSTED_CLUSTER_CERTS" => "11223344",
                "STREAMACTIONS_MEDIA_STORAGE_PROVIDER" => "s3",
                "STREAMACTIONS_MEDIA_STORAGE_ENDPOINT" => "https://s3.us-east-1.amazonaws.com",
                "STREAMACTIONS_MEDIA_STORAGE_BUCKET" => "streamactions-assets",
                "STREAMACTIONS_MEDIA_STORAGE_REGION" => "eu-central-1",
                "STREAMACTIONS_MEDIA_STORAGE_ACCESS_KEY_ID" => "key-id",
                "STREAMACTIONS_MEDIA_STORAGE_SECRET_ACCESS_KEY" => "secret-access",
                "STREAMACTIONS_MEDIA_STORAGE_KEY_PREFIX" => "cluster-a/",
                "STREAMACTIONS_MEDIA_STORAGE_FORCE_PATH_STYLE" => "false",
                _ => null,
            });

        _ = resolved.Node.Mode.Should().Be(NodeMode.Hub);
        _ = resolved.Node.HostClusterHub.Should().BeTrue();
        _ = resolved.Node.SignalRBackplaneUrl.Should().Be("https://hub.cluster.local");
        _ = resolved.Node.ClusterSharedSecret.Should().Be("0123456789abcdef0123456789abcdef");
        _ = resolved.Node.TrustedClusterCertThumbprints.Should().Be("11223344");
        _ = resolved.MediaStorage.Provider.Should().Be(MediaStorageProvider.S3);
        _ = resolved.MediaStorage.Endpoint.Should().Be("https://s3.us-east-1.amazonaws.com");
        _ = resolved.MediaStorage.Bucket.Should().Be("streamactions-assets");
        _ = resolved.MediaStorage.Region.Should().Be("eu-central-1");
        _ = resolved.MediaStorage.AccessKeyId.Should().Be("key-id");
        _ = resolved.MediaStorage.SecretAccessKey.Should().Be("secret-access");
        _ = resolved.MediaStorage.KeyPrefix.Should().Be("cluster-a/");
        _ = resolved.MediaStorage.ForcePathStyle.Should().BeFalse();
    }

    [Theory]
    [Trait("Member", "BuildPreDatabaseOptions")]
    [InlineData("STREAMACTIONS_HOST_WEB", "true", true)]
    [InlineData("STREAMACTIONS_HOST_WEB", "false", false)]
    [InlineData("STREAMACTIONS_HOST_WEB_FRONTEND", "true", true)]
    [InlineData("STREAMACTIONS_HOST_WEB_FRONTEND", "false", false)]
    public void BuildPreDatabaseOptions_WhenHostWebEnvVarProvided_BindsHostWebFrontend(
        string envVarName,
        string envVarValue,
        bool expectedHostWebFrontend)
    {
        DaemonCliOptions emptyCli = DaemonCliParser.Parse([]);

        BootstrapOptions resolved = DaemonBootstrapConfiguration.BuildPreDatabaseOptions(
            emptyCli,
            name => string.Equals(name, envVarName, StringComparison.Ordinal) ? envVarValue : null);

        _ = resolved.Node.HostWebFrontend.Should().Be(expectedHostWebFrontend);
    }

    [Fact]
    [Trait("Member", "Parse")]
    public void Parse_WhenExecCommandProvided_CapturesExecModeAndArguments()
    {
        DaemonCliOptions parsed = DaemonCliParser.Parse(["--data-dir=/var/lib/sa", "exec", "unlock-user", "broadcaster1"]);

        _ = parsed.IsExecMode.Should().BeTrue();
        _ = parsed.ExecCommand.Should().Be("unlock-user broadcaster1");
        _ = parsed.ConfigurationOverrides["Bootstrap:Paths:DataDir"].Should().Be("/var/lib/sa");
    }

    [Fact]
    [Trait("Member", "Parse")]
    public void Parse_WhenUnknownHostFlagsProvided_PreservesThemWithoutError()
    {
        string[] args = ["--environment", "Testing", "--applicationName=StreamActions.Daemon", "--unknown-flag=123", "--no-web"];

        DaemonCliOptions parsed = DaemonCliParser.Parse(args);

        _ = parsed.NoWeb.Should().BeTrue();
        _ = parsed.RemainingArgs.Should().Equal(["--environment", "Testing", "--applicationName=StreamActions.Daemon", "--unknown-flag=123"]);
    }
    [Theory]
    [Trait("Member", "Parse")]
    [InlineData("PreferPqcWithFallback", "PreferPqcWithFallback")]
    [InlineData("RequirePqc", "RequirePqc")]
    [InlineData("prefer-pqc-with-fallback", "PreferPqcWithFallback")]
    [InlineData("require-pqc", "RequirePqc")]
    public void Parse_WhenPluginSignaturePolicyProvided_MapsExpectedPolicy(string inputPolicy, string expectedPolicy)
    {
        DaemonCliOptions parsed = DaemonCliParser.Parse(["--plugin-signature-policy", inputPolicy]);

        _ = parsed.ConfigurationOverrides["Bootstrap:Security:PluginSignaturePolicy"].Should().Be(expectedPolicy);
    }
    #endregion

    #region GetLinuxFhsDefaults
    [Fact]
    [Trait("Member", "GetLinuxFhsDefaults")]
    public void GetLinuxFhsDefaults_WhenCalled_ReturnsStandardFhsPaths()
    {
        PathBootstrapOptions fhs = DaemonBootstrapConfiguration.GetLinuxFhsDefaults();

        _ = fhs.ConfigDir.Should().Be("/etc/streamactions");
        _ = fhs.DataDir.Should().Be("/var/lib/streamactions");
        _ = fhs.LogDir.Should().Be("/var/log/streamactions");
        _ = fhs.PluginsDir.Should().Be("/var/lib/streamactions/plugins");
        _ = fhs.BackupDir.Should().Be("/var/lib/streamactions/backups");
    }

    [Fact]
    [Trait("Member", "GetDefaultPathConfiguration")]
    public void GetDefaultPathConfiguration_WhenFhsEnabled_AllowsCliOverridesToTakePrecedence()
    {
        IReadOnlyDictionary<string, string?> fhs = DaemonBootstrapConfiguration.GetDefaultPathConfiguration(useLinuxFhs: true);
        DaemonCliOptions cli = DaemonCliParser.Parse(["--data-dir=/custom/data"]);

        ConfigurationBuilder builder = new();
        _ = builder.AddInMemoryCollection(fhs);
        _ = builder.AddInMemoryCollection(cli.ConfigurationOverrides);
        IConfigurationRoot config = builder.Build();

        _ = config["Bootstrap:Paths:ConfigDir"].Should().Be("/etc/streamactions");
        _ = config["Bootstrap:Paths:DataDir"].Should().Be("/custom/data");
    }

    [Fact]
    [Trait("Member", "BuildPreDatabaseOptions")]
    public void BuildPreDatabaseOptions_WhenDisableExternalPluginsSetViaCliOrEnv_OverridesAllowUnsignedLocalPlugins()
    {
        DaemonCliOptions cliBoth = DaemonCliParser.Parse(["--disable-external-plugins", "--allow-unsigned-local-plugins"]);
        BootstrapOptions cliBootstrap = DaemonBootstrapConfiguration.BuildPreDatabaseOptions(cliBoth);

        _ = cliBootstrap.Security.DisableExternalPlugins.Should().BeTrue();
        _ = cliBootstrap.Security.AllowUnsignedLocalPlugins.Should().BeTrue();
        _ = cliBootstrap.Security.EffectiveAllowUnsignedLocalPlugins.Should().BeFalse();

        DaemonCliOptions emptyCli = DaemonCliParser.Parse([]);
        BootstrapOptions envBoth = DaemonBootstrapConfiguration.BuildPreDatabaseOptions(
            emptyCli,
            name => name switch
            {
                "STREAMACTIONS_DISABLE_EXTERNAL_PLUGINS" => "true",
                "STREAMACTIONS_ALLOW_UNSIGNED_LOCAL_PLUGINS" => "true",
                _ => null,
            });

        _ = envBoth.Security.DisableExternalPlugins.Should().BeTrue();
        _ = envBoth.Security.AllowUnsignedLocalPlugins.Should().BeTrue();
        _ = envBoth.Security.EffectiveAllowUnsignedLocalPlugins.Should().BeFalse();

        BootstrapOptions envAllowUnsignedOnly = DaemonBootstrapConfiguration.BuildPreDatabaseOptions(
            emptyCli,
            name => name switch
            {
                "STREAMACTIONS_ALLOW_UNSIGNED_LOCAL_PLUGINS" => "true",
                _ => null,
            });

        _ = envAllowUnsignedOnly.Security.DisableExternalPlugins.Should().BeFalse();
        _ = envAllowUnsignedOnly.Security.AllowUnsignedLocalPlugins.Should().BeTrue();
        _ = envAllowUnsignedOnly.Security.EffectiveAllowUnsignedLocalPlugins.Should().BeTrue();

        BootstrapOptions envPolicy = DaemonBootstrapConfiguration.BuildPreDatabaseOptions(
            emptyCli,
            name => name switch
            {
                "STREAMACTIONS_PLUGIN_SIGNATURE_POLICY" => "RequirePqc",
                _ => null,
            });

        _ = envPolicy.Security.PluginSignaturePolicy.Should().Be(PluginSignaturePolicy.RequirePqc);
    }

    [Fact]
    [Trait("Member", "Parse")]
    public void Parse_WhenDynamicShardingHubMeshAndMetricsFlagsProvided_MapsExpectedBootstrapOverrides()
    {
        string[] args =
        [
            "--sharding-mode=dynamic",
            "--virtual-buckets", "512",
            "--lease-duration-seconds=20",
            "--lease-renew-seconds", "4",
            "--drain-timeout-seconds=45",
            "--hub-peer-url=https://hub-0.internal:8443",
            "--peer-hub-urls", "https://hub-1.internal:8443,https://hub-2.internal:8443",
            "--expose-metrics=false",
        ];

        DaemonCliOptions parsed = DaemonCliParser.Parse(args);

        _ = parsed.ConfigurationOverrides["Bootstrap:Node:ShardingMode"].Should().Be("DynamicLease");
        _ = parsed.ConfigurationOverrides["Bootstrap:Node:VirtualBucketCount"].Should().Be("512");
        _ = parsed.ConfigurationOverrides["Bootstrap:Node:LeaseDurationSeconds"].Should().Be("20");
        _ = parsed.ConfigurationOverrides["Bootstrap:Node:LeaseRenewIntervalSeconds"].Should().Be("4");
        _ = parsed.ConfigurationOverrides["Bootstrap:Node:GracefulDrainTimeoutSeconds"].Should().Be("45");
        _ = parsed.ConfigurationOverrides["Bootstrap:Node:HubPeerUrl"].Should().Be("https://hub-0.internal:8443");
        _ = parsed.ConfigurationOverrides["Bootstrap:Node:PeerHubUrls"].Should().Be("https://hub-1.internal:8443,https://hub-2.internal:8443");
        _ = parsed.ConfigurationOverrides["Bootstrap:Node:ExposeMetrics"].Should().Be("false");

        DaemonCliOptions staticAndBareMetrics = DaemonCliParser.Parse(["--sharding-mode", "static", "--expose-metrics"]);
        _ = staticAndBareMetrics.ConfigurationOverrides["Bootstrap:Node:ShardingMode"].Should().Be("Static");
        _ = staticAndBareMetrics.ConfigurationOverrides["Bootstrap:Node:ExposeMetrics"].Should().Be("true");
    }

    [Fact]
    [Trait("Member", "BuildPreDatabaseOptions")]
    public void BuildPreDatabaseOptions_WhenDynamicShardingHubMeshAndMetricsEnvVarsProvided_BindsNodeOptions()
    {
        DaemonCliOptions emptyCli = DaemonCliParser.Parse([]);

        BootstrapOptions resolved = DaemonBootstrapConfiguration.BuildPreDatabaseOptions(
            emptyCli,
            name => name switch
            {
                "STREAMACTIONS_SHARDING_MODE" => "dynamic",
                "STREAMACTIONS_VIRTUAL_BUCKETS" => "128",
                "STREAMACTIONS_LEASE_DURATION_SECONDS" => "25",
                "STREAMACTIONS_LEASE_RENEW_SECONDS" => "6",
                "STREAMACTIONS_DRAIN_TIMEOUT_SECONDS" => "60",
                "STREAMACTIONS_HUB_PEER_URL" => "https://hub-a.internal:9443",
                "STREAMACTIONS_PEER_HUB_URLS" => "https://hub-b.internal:9443;https://hub-c.internal:9443",
                "STREAMACTIONS_EXPOSE_METRICS" => "false",
                _ => null,
            });

        _ = resolved.Node.ShardingMode.Should().Be(ShardAssignmentMode.DynamicLease);
        _ = resolved.Node.VirtualBucketCount.Should().Be(128);
        _ = resolved.Node.LeaseDurationSeconds.Should().Be(25);
        _ = resolved.Node.LeaseRenewIntervalSeconds.Should().Be(6);
        _ = resolved.Node.GracefulDrainTimeoutSeconds.Should().Be(60);
        _ = resolved.Node.HubPeerUrl.Should().Be("https://hub-a.internal:9443");
        _ = resolved.Node.PeerHubUrls.Should().Be("https://hub-b.internal:9443;https://hub-c.internal:9443");
        _ = resolved.Node.ExposeMetrics.Should().BeFalse();
    }
    #endregion
}
