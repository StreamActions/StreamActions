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
using Microsoft.Extensions.Options;
using StreamActions.Core.Configuration;

namespace StreamActions.Core.Plugins;

/// <summary>
/// Default <see cref="INodeTopology"/> backed by host <see cref="NodeBootstrapOptions"/>.
/// </summary>
public sealed class DefaultNodeTopology : INodeTopology
{
    /// <summary>
    /// Initializes a new instance of the <see cref="DefaultNodeTopology"/> class from bound <see cref="BootstrapOptions"/>.
    /// </summary>
    /// <param name="bootstrapOptions">The host bootstrap options.</param>
    [ActivatorUtilitiesConstructor]
    public DefaultNodeTopology(IOptions<BootstrapOptions> bootstrapOptions)
        : this(ValidateBootstrapOptions(bootstrapOptions))
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DefaultNodeTopology"/> class from <see cref="NodeBootstrapOptions"/>.
    /// </summary>
    /// <param name="nodeOptions">The node bootstrap options.</param>
    public DefaultNodeTopology(NodeBootstrapOptions nodeOptions)
    {
        ArgumentNullException.ThrowIfNull(nodeOptions);

        int totalShards = Math.Max(1, nodeOptions.TotalShards);
        this.TotalShards = totalShards;
        this.ShardId = Math.Clamp(nodeOptions.ShardId, 0, totalShards - 1);
        this.Mode = nodeOptions.Mode;
        this.InstanceId = string.IsNullOrWhiteSpace(nodeOptions.InstanceId)
            ? Environment.MachineName
            : nodeOptions.InstanceId.Trim();
    }

    /// <inheritdoc/>
    public string InstanceId { get; }

    /// <inheritdoc/>
    public NodeMode Mode { get; }

    /// <inheritdoc/>
    public int ShardId { get; }

    /// <inheritdoc/>
    public int TotalShards { get; }

    /// <summary>
    /// Extracts and validates <see cref="NodeBootstrapOptions"/> from <paramref name="bootstrapOptions"/>.
    /// </summary>
    /// <param name="bootstrapOptions">The host bootstrap options wrapper.</param>
    /// <returns>The validated <see cref="NodeBootstrapOptions"/> instance.</returns>
    private static NodeBootstrapOptions ValidateBootstrapOptions(IOptions<BootstrapOptions> bootstrapOptions)
    {
        ArgumentNullException.ThrowIfNull(bootstrapOptions);
        return bootstrapOptions.Value.Node;
    }
}

