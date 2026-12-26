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

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using StreamActions.Web.Cluster;
using StreamActions.Web.Overlays;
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
            .AllowAnonymous();

        return endpoints;
    }

    /// <summary>
    /// Renders current node and cluster gauges in Prometheus <c>0.0.4</c> text exposition format.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <returns>An <see cref="IResult"/> containing the Prometheus metrics payload.</returns>
    private static IResult HandleGetMetrics(HttpContext httpContext)
    {
        IServiceProvider services = httpContext.RequestServices;
        INodeLifecycleState? lifecycleState = services.GetService<INodeLifecycleState>();
        IPartitionLeaseCoordinator? leaseCoordinator = services.GetService<IPartitionLeaseCoordinator>();
        INodeTopology? nodeTopology = services.GetService<INodeTopology>();
        ClusterNodeRegistry? nodeRegistry = services.GetService<ClusterNodeRegistry>();
        IClusterHubBackplane? hubBackplane = services.GetService<IClusterHubBackplane>();
        IOverlayPresenceTracker? overlayTracker = services.GetService<IOverlayPresenceTracker>();

        int draining = lifecycleState?.IsDraining == true ? 1 : 0;
        int hubConnections = nodeRegistry?.GetConnectedCount() ?? 0;
        int peerHubsConnected = hubBackplane?.ConnectedPeerHubCount ?? 0;
        int visibleRenderers = overlayTracker?.GetTotalVisibleRendererCount() ?? 0;
        long workingSetBytes = Environment.WorkingSet;
        long gcHeapBytes = GC.GetTotalMemory(forceFullCollection: false);

        StringBuilder builder = new(512);
        AppendMetricHeader(
            builder,
            "streamactions_node_draining",
            "Whether this node is gracefully draining (1) or active (0).");
        AppendGaugeLine(builder, "streamactions_node_draining", draining);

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
    /// Appends an unlabeled Prometheus gauge sample line using invariant formatting and LF line ending.
    /// </summary>
    /// <param name="builder">The output string builder.</param>
    /// <param name="name">The metric name.</param>
    /// <param name="value">The metric value.</param>
    private static void AppendGaugeLine(StringBuilder builder, string name, long value) => _ = builder.Append(name).Append(' ')
            .Append(value.ToString(CultureInfo.InvariantCulture))
            .Append('\n');

    /// <summary>
    /// Appends a single-labeled Prometheus gauge sample line using invariant formatting and LF line ending.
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
            .Append('{').Append(labelName).Append("=\"").Append(labelValue).Append("\"} ")
            .Append(value.ToString(CultureInfo.InvariantCulture))
            .Append('\n');
}
