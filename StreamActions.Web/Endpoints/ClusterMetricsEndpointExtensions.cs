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

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using StreamActions.Core.Cluster;
using StreamActions.Web.Cluster;
using StreamActions.Web.Overlays;
using StreamActions.Web.Security;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace StreamActions.Web.Endpoints;

/// <summary>
/// Maps the Prometheus text exposition <c>/metrics</c> endpoint for Kubernetes HPA/KEDA autoscaling and cluster telemetry.
/// </summary>
public static class ClusterMetricsEndpointExtensions
{
    /// <summary>
    /// Prometheus text exposition content type (<c>0.0.4</c>).
    /// </summary>
    private const string _prometheusContentType = "text/plain; version=0.0.4; charset=utf-8";

    /// <summary>
    /// Maps <c>GET /metrics</c> emitting cluster sharding, hub mesh, overlay presence, drain state, and runtime memory gauges.
    /// </summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The configured <see cref="IEndpointRouteBuilder"/>.</returns>
    public static IEndpointRouteBuilder MapClusterMetrics(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        _ = endpoints.MapGet("/metrics", HandleGetMetrics)
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicyNames.PublicPortalRead);

        return endpoints;
    }

    /// <summary>
    /// Renders current node and cluster gauges and counters in Prometheus <c>0.0.4</c> text exposition format.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="cancellationToken">A token to monitor for request cancellation.</param>
    /// <returns>An <see cref="IResult"/> containing the Prometheus metrics payload.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Metrics scraping must isolate load score provider failures so /metrics stays available.")]
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Prometheus transport labels use lowercase canonical names.")]
    private static async Task<IResult> HandleGetMetrics(HttpContext httpContext, CancellationToken cancellationToken)
    {
        IServiceProvider services = httpContext.RequestServices;
        INodeLifecycleState? lifecycleState = services.GetService<INodeLifecycleState>();
        IPartitionLeaseCoordinator? leaseCoordinator = services.GetService<IPartitionLeaseCoordinator>();
        INodeTopology? nodeTopology = services.GetService<INodeTopology>();
        ClusterNodeRegistry? nodeRegistry = services.GetService<ClusterNodeRegistry>();
        IClusterHubBackplane? hubBackplane = services.GetService<IClusterHubBackplane>();
        IOverlayPresenceTracker? overlayTracker = services.GetService<IOverlayPresenceTracker>();
        IPlatformShardMetricsProvider? shardMetricsProvider = services.GetService<IPlatformShardMetricsProvider>();
        INodeLoadScoreProvider? loadScoreProvider = services.GetService<INodeLoadScoreProvider>();

        int draining = lifecycleState?.IsDraining == true ? 1 : 0;
        int hubConnections = nodeRegistry?.GetConnectedCount() ?? 0;
        int peerHubsConnected = hubBackplane?.ConnectedPeerHubCount ?? 0;
        int visibleRenderers = overlayTracker?.GetTotalVisibleRendererCount() ?? 0;
        long workingSetBytes = Environment.WorkingSet;
        long gcHeapBytes = GC.GetTotalMemory(forceFullCollection: false);
        PlatformShardMetricsSnapshot? shardSnapshot = shardMetricsProvider?.GetSnapshot();
        double nodeLoadScore = shardSnapshot?.LastLoadScore ?? 0.0d;
        if (loadScoreProvider is not null)
        {
            try
            {
                nodeLoadScore = await loadScoreProvider
                    .GetCurrentLoadScoreAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                nodeLoadScore = shardSnapshot?.LastLoadScore ?? 0.0d;
            }
        }

        if (!double.IsFinite(nodeLoadScore) || nodeLoadScore < 0.0d)
        {
            nodeLoadScore = 0.0d;
        }

        StringBuilder builder = new(768);
        AppendMetricHeader(
            builder,
            "streamactions_node_draining",
            "Whether this node is gracefully draining (1) or active (0).");
        AppendGaugeLine(builder, "streamactions_node_draining", draining);

        AppendMetricHeader(
            builder,
            "streamactions_node_load_score",
            "Aggregate relative platform shard load score reported by this node.");
        AppendDoubleGaugeLine(builder, "streamactions_node_load_score", nodeLoadScore);

        AppendMetricHeader(
            builder,
            "streamactions_cluster_owned_buckets",
            "Number of dynamic virtual partition buckets currently owned by this node.");
        if (nodeTopology?.Mode == NodeMode.Source)
        {
            int sourceOwned = leaseCoordinator?.GetOwnedBuckets("source").Count ?? 0;
            AppendLabeledGaugeLine(builder, "streamactions_cluster_owned_buckets", "role", "source", sourceOwned);
        }
        else if (nodeTopology?.Mode == NodeMode.Sink)
        {
            int sinkOwned = leaseCoordinator?.GetOwnedBuckets("sink").Count ?? 0;
            AppendLabeledGaugeLine(builder, "streamactions_cluster_owned_buckets", "role", "sink", sinkOwned);
        }

        AppendMetricHeader(
            builder,
            "streamactions_platform_shards_owned",
            "Number of platform-managed shards currently owned by this node grouped by platform and transport.");
        if (shardSnapshot is not null && shardSnapshot.OwnedShardsByPlatformAndTransport.Count > 0)
        {
            foreach (KeyValuePair<(string PlatformId, PlatformShardTransportKind TransportKind), int> entry in
                shardSnapshot.OwnedShardsByPlatformAndTransport
                    .OrderBy(static pair => pair.Key.PlatformId, StringComparer.Ordinal)
                    .ThenBy(static pair => pair.Key.TransportKind))
            {
                AppendTwoLabelSampleLine(
                    builder,
                    "streamactions_platform_shards_owned",
                    "platform",
                    entry.Key.PlatformId,
                    "transport",
                    entry.Key.TransportKind.ToString().ToLowerInvariant(),
                    entry.Value);
            }
        }

        AppendCounterHeader(
            builder,
            "streamactions_platform_conduit_shard_reassignments_total",
            "Total number of platform Conduit shard ownership reassignments recorded by this node.");
        if (shardSnapshot is not null)
        {
            AppendLabeledGaugeLine(
                builder,
                "streamactions_platform_conduit_shard_reassignments_total",
                "platform",
                "all",
                shardSnapshot.TotalReassignments);
        }

        AppendMetricHeader(
            builder,
            "streamactions_cluster_hub_connections",
            "Number of connected cluster client peer nodes on this Hub.");
        AppendGaugeLine(builder, "streamactions_cluster_hub_connections", hubConnections);

        AppendMetricHeader(
            builder,
            "streamactions_cluster_peer_hubs_connected",
            "Number of connected peer cluster Hubs in the mesh.");
        AppendGaugeLine(builder, "streamactions_cluster_peer_hubs_connected", peerHubsConnected);

        AppendMetricHeader(
            builder,
            "streamactions_overlay_visible_renderers",
            "Total number of live visible overlay renderers tracked by this node.");
        AppendGaugeLine(builder, "streamactions_overlay_visible_renderers", visibleRenderers);

        AppendMetricHeader(
            builder,
            "streamactions_process_working_set_bytes",
            "Current process working set memory in bytes.");
        AppendGaugeLine(builder, "streamactions_process_working_set_bytes", workingSetBytes);

        AppendMetricHeader(
            builder,
            "streamactions_gc_heap_bytes",
            "Current managed GC heap memory in bytes.");
        AppendGaugeLine(builder, "streamactions_gc_heap_bytes", gcHeapBytes);

        return Results.Text(builder.ToString(), _prometheusContentType);
    }

    /// <summary>
    /// Appends Prometheus <c># HELP</c> and <c># TYPE ... gauge</c> header lines using LF line endings.
    /// </summary>
    /// <param name="builder">The output string builder.</param>
    /// <param name="name">The metric name.</param>
    /// <param name="help">The metric help description.</param>
    private static void AppendMetricHeader(StringBuilder builder, string name, string help)
    {
        _ = builder.Append("# HELP ").Append(name).Append(' ').Append(help).Append('\n');
        _ = builder.Append("# TYPE ").Append(name).Append(" gauge\n");
    }

    /// <summary>
    /// Appends Prometheus <c># HELP</c> and <c># TYPE ... counter</c> header lines using LF line endings.
    /// </summary>
    /// <param name="builder">The output string builder.</param>
    /// <param name="name">The metric name.</param>
    /// <param name="help">The metric help description.</param>
    private static void AppendCounterHeader(StringBuilder builder, string name, string help)
    {
        _ = builder.Append("# HELP ").Append(name).Append(' ').Append(help).Append('\n');
        _ = builder.Append("# TYPE ").Append(name).Append(" counter\n");
    }

    /// <summary>
    /// Appends an unlabeled Prometheus gauge sample line using invariant formatting and LF line ending.
    /// </summary>
    /// <param name="builder">The output string builder.</param>
    /// <param name="name">The metric name.</param>
    /// <param name="value">The metric value.</param>
    private static void AppendGaugeLine(StringBuilder builder, string name, long value) => _ = builder.Append(name).Append(' ')
            .Append(value.ToString(CultureInfo.InvariantCulture))
            .Append('\n');

    /// <summary>
    /// Appends an unlabeled floating-point Prometheus gauge sample line using invariant formatting and LF line ending.
    /// </summary>
    /// <param name="builder">The output string builder.</param>
    /// <param name="name">The metric name.</param>
    /// <param name="value">The finite non-negative metric value.</param>
    private static void AppendDoubleGaugeLine(StringBuilder builder, string name, double value) => _ = builder.Append(name).Append(' ')
            .Append(value.ToString("G", CultureInfo.InvariantCulture))
            .Append('\n');

    /// <summary>
    /// Appends a single-labeled Prometheus sample line using invariant formatting and LF line ending.
    /// </summary>
    /// <param name="builder">The output string builder.</param>
    /// <param name="name">The metric name.</param>
    /// <param name="labelName">The label key.</param>
    /// <param name="labelValue">The label value.</param>
    /// <param name="value">The metric value.</param>
    private static void AppendLabeledGaugeLine(
        StringBuilder builder,
        string name,
        string labelName,
        string labelValue,
        long value) => _ = builder.Append(name)
            .Append('{').Append(labelName).Append("=\"").Append(EscapePrometheusLabelValue(labelValue)).Append("\"} ")
            .Append(value.ToString(CultureInfo.InvariantCulture))
            .Append('\n');

    /// <summary>
    /// Appends a two-label Prometheus sample line using invariant formatting and LF line ending.
    /// </summary>
    /// <param name="builder">The output string builder.</param>
    /// <param name="name">The metric name.</param>
    /// <param name="firstLabelName">The first label key.</param>
    /// <param name="firstLabelValue">The first label value.</param>
    /// <param name="secondLabelName">The second label key.</param>
    /// <param name="secondLabelValue">The second label value.</param>
    /// <param name="value">The metric value.</param>
    private static void AppendTwoLabelSampleLine(
        StringBuilder builder,
        string name,
        string firstLabelName,
        string firstLabelValue,
        string secondLabelName,
        string secondLabelValue,
        long value) => _ = builder.Append(name)
            .Append('{')
            .Append(firstLabelName).Append("=\"").Append(EscapePrometheusLabelValue(firstLabelValue)).Append("\",")
            .Append(secondLabelName).Append("=\"").Append(EscapePrometheusLabelValue(secondLabelValue)).Append("\"} ")
            .Append(value.ToString(CultureInfo.InvariantCulture))
            .Append('\n');

    /// <summary>
    /// Escapes a Prometheus label value according to the <c>0.0.4</c> text exposition format specification.
    /// </summary>
    /// <param name="value">The raw label value.</param>
    /// <returns>The escaped label value.</returns>
    private static string EscapePrometheusLabelValue(string value) =>
        value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal);
}
