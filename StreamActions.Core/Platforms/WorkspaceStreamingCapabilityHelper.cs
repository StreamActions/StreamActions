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

using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Workspaces;

namespace StreamActions.Core.Platforms;

/// <summary>
/// Evaluates whether a workspace includes at least one attached <see cref="PlatformRole.Primary"/> or <see cref="PlatformRole.SimulcastPeer"/>
/// platform declaring <see cref="PlatformCapabilities.Streaming"/>.
/// </summary>
internal static class WorkspaceStreamingCapabilityHelper
{
    /// <summary>
    /// Determines whether <paramref name="workspaceId"/> has at least one streaming-capable <see cref="PlatformRole.Primary"/>
    /// or <see cref="PlatformRole.SimulcastPeer"/> platform.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="workspaceStore">Optional workspace store for inspecting attached platforms and primary platform metadata.</param>
    /// <param name="platforms">Optional registered <see cref="IChatPlatform"/> adapters.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>
    /// <see langword="false"/> when the workspace's <see cref="PlatformRole.Primary"/> and <see cref="PlatformRole.SimulcastPeer"/>
    /// platforms are all registered in <paramref name="platforms"/> and none declare <see cref="PlatformCapabilities.Streaming"/>;
    /// otherwise, <see langword="true"/>.
    /// </returns>
    internal static async ValueTask<bool> HasStreamingCapablePlatformAsync(
        Guid workspaceId,
        IWorkspaceStore? workspaceStore,
        IEnumerable<IChatPlatform>? platforms,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty || workspaceStore is null || platforms is null)
        {
            return true;
        }

        Dictionary<string, IChatPlatform> platformMap = BuildPlatformMap(platforms);
        if (platformMap.Count == 0)
        {
            return true;
        }

        IReadOnlyList<WorkspacePlatform> attached = await workspaceStore
            .GetPlatformsAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);

        Workspace? workspace = null;
        if (!attached.Any(static p => p.Role is PlatformRole.Primary or PlatformRole.SimulcastPeer))
        {
            workspace = await workspaceStore.GetByIdAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        }

        return HasStreamingCapablePlatform(attached, workspace, platformMap);
    }

    /// <summary>
    /// Determines whether the supplied workspace attachments or primary platform declaration include at least one streaming-capable platform.
    /// </summary>
    /// <param name="attachedPlatforms">The workspace platform attachments.</param>
    /// <param name="workspace">Optional workspace entity used as a fallback when no <see cref="PlatformRole.Primary"/> attachment is present.</param>
    /// <param name="platformMap">Case-insensitive lookup of registered <see cref="IChatPlatform"/> instances.</param>
    /// <returns>
    /// <see langword="false"/> when all <see cref="PlatformRole.Primary"/>/<see cref="PlatformRole.SimulcastPeer"/> platforms
    /// are known in <paramref name="platformMap"/> and none declare <see cref="PlatformCapabilities.Streaming"/>; otherwise, <see langword="true"/>.
    /// </returns>
    internal static bool HasStreamingCapablePlatform(
        IReadOnlyList<WorkspacePlatform> attachedPlatforms,
        Workspace? workspace,
        IReadOnlyDictionary<string, IChatPlatform>? platformMap)
    {
        if (platformMap is null || platformMap.Count == 0)
        {
            return true;
        }

        List<string> candidateIds = [];
        foreach (WorkspacePlatform attachment in attachedPlatforms)
        {
            if (attachment.Role is PlatformRole.Primary or PlatformRole.SimulcastPeer
                && !string.IsNullOrWhiteSpace(attachment.PlatformId))
            {
                candidateIds.Add(attachment.PlatformId.Trim());
            }
        }

        if (candidateIds.Count == 0 && !string.IsNullOrWhiteSpace(workspace?.PrimaryPlatformId))
        {
            candidateIds.Add(workspace.PrimaryPlatformId.Trim());
        }

        if (candidateIds.Count == 0)
        {
            return true;
        }

        foreach (string candidateId in candidateIds)
        {
            if (!platformMap.TryGetValue(candidateId, out IChatPlatform? platform))
            {
                return true;
            }

            if ((platform.Capabilities & PlatformCapabilities.Streaming) == PlatformCapabilities.Streaming)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Builds a case-insensitive lookup dictionary from registered <see cref="IChatPlatform"/> instances.
    /// </summary>
    /// <param name="platforms">The registered chat platform adapters.</param>
    /// <returns>A dictionary keyed by <see cref="IChatPlatform.PlatformId"/>.</returns>
    private static Dictionary<string, IChatPlatform> BuildPlatformMap(IEnumerable<IChatPlatform> platforms)
    {
        Dictionary<string, IChatPlatform> map = new(StringComparer.OrdinalIgnoreCase);
        foreach (IChatPlatform platform in platforms)
        {
            if (!string.IsNullOrWhiteSpace(platform.PlatformId))
            {
                map[platform.PlatformId.Trim()] = platform;
            }
        }

        return map;
    }
}
