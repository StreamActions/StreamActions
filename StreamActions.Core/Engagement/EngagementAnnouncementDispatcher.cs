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
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Workspaces;
using System.Globalization;

namespace StreamActions.Core.Engagement;

/// <summary>
/// Default implementation of <see cref="IEngagementAnnouncementDispatcher"/> resolving workspace platform channels
/// via <see cref="IWorkspaceStore"/> and <see cref="IStreamStatusProvider"/> and enqueueing messages to <see cref="IOutboundChatDispatcher"/>.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="EngagementAnnouncementDispatcher"/> class.
/// </para>
/// </remarks>
/// <param name="outboundChatDispatcher">Optional outbound chat dispatcher.</param>
/// <param name="workspaceStore">Optional workspace store.</param>
/// <param name="streamStatusProvider">Optional stream status provider.</param>
[method: ActivatorUtilitiesConstructor]
public sealed class EngagementAnnouncementDispatcher(
    IOutboundChatDispatcher? outboundChatDispatcher = null,
    IWorkspaceStore? workspaceStore = null,
    IStreamStatusProvider? streamStatusProvider = null) : IEngagementAnnouncementDispatcher
{
    /// <summary>
    /// Optional outbound chat dispatcher used to enqueue platform-targeted announcements.
    /// </summary>
    private readonly IOutboundChatDispatcher? _outboundChatDispatcher = outboundChatDispatcher;

    /// <summary>
    /// Optional workspace store used to resolve attached platform channel identifiers.
    /// </summary>
    private readonly IWorkspaceStore? _workspaceStore = workspaceStore;

    /// <summary>
    /// Optional stream status provider used to identify currently live stream platforms.
    /// </summary>
    private readonly IStreamStatusProvider? _streamStatusProvider = streamStatusProvider;

    /// <inheritdoc/>
    public ValueTask<int> DispatchAutoCloseWarningAsync(
        Guid workspaceId,
        EngagementFeatureType featureType,
        string title,
        TimeSpan remainingTime,
        IReadOnlyList<string>? allowedPlatformIds = null,
        string? messageOverride = null,
        CancellationToken cancellationToken = default)
    {
        string effectiveMessage = !string.IsNullOrWhiteSpace(messageOverride)
            ? messageOverride.Trim()
            : FormatDefaultWarningMessage(featureType, title, remainingTime);

        return this.DispatchToTargetsAsync(workspaceId, effectiveMessage, allowedPlatformIds, cancellationToken);
    }

    /// <inheritdoc/>
    public ValueTask<int> DispatchClosedAsync(
        Guid workspaceId,
        EngagementFeatureType featureType,
        string title,
        IReadOnlyList<string>? allowedPlatformIds = null,
        string? messageOverride = null,
        CancellationToken cancellationToken = default)
    {
        string effectiveMessage = !string.IsNullOrWhiteSpace(messageOverride)
            ? messageOverride.Trim()
            : FormatDefaultClosedMessage(featureType, title);

        return this.DispatchToTargetsAsync(workspaceId, effectiveMessage, allowedPlatformIds, cancellationToken);
    }

    /// <summary>
    /// Resolves destination platform channels and enqueues <paramref name="message"/> via <see cref="IOutboundChatDispatcher"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="message">The announcement message text.</param>
    /// <param name="allowedPlatformIds">Optional allowed platform identifiers.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The number of platform channels to which the message was enqueued.</returns>
    private async ValueTask<int> DispatchToTargetsAsync(
        Guid workspaceId,
        string message,
        IReadOnlyList<string>? allowedPlatformIds,
        CancellationToken cancellationToken)
    {
        if (this._outboundChatDispatcher is null
            || this._workspaceStore is null
            || string.IsNullOrWhiteSpace(message))
        {
            return 0;
        }

        IReadOnlyList<WorkspacePlatform> attachedPlatforms = await this._workspaceStore
            .GetPlatformsAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);

        if (attachedPlatforms.Count == 0)
        {
            return 0;
        }

        IReadOnlyList<string> activePlatformIds = this._streamStatusProvider is not null
            ? await this._streamStatusProvider.GetActiveStreamPlatformIdsAsync(workspaceId, cancellationToken).ConfigureAwait(false)
            : [];

        List<(string PlatformId, string ChannelId)> targets = ResolveTargets(
            attachedPlatforms,
            activePlatformIds,
            allowedPlatformIds);

        foreach ((string platformId, string channelId) in targets)
        {
            OutboundChatMessage outbound = new(
                workspaceId,
                platformId,
                channelId,
                message,
                Priority: OutboundChatPriority.EventAnnouncement,
                TargetScope: OutboundTargetScope.OriginPlatform);

            await this._outboundChatDispatcher.EnqueueAsync(outbound, cancellationToken).ConfigureAwait(false);
        }

        return targets.Count;
    }

    /// <summary>
    /// Resolves unique <c>(PlatformId, ChannelId)</c> pairs honoring <paramref name="allowedPlatformIds"/> and live stream status.
    /// </summary>
    /// <param name="attachedPlatforms">All workspace platform attachments.</param>
    /// <param name="activePlatformIds">Currently active live stream platform identifiers.</param>
    /// <param name="allowedPlatformIds">Optional allowed platform identifiers restricting target channels.</param>
    /// <returns>An ordered, deduplicated list of destination platform/channel pairs.</returns>
    private static List<(string PlatformId, string ChannelId)> ResolveTargets(
        IReadOnlyList<WorkspacePlatform> attachedPlatforms,
        IReadOnlyList<string> activePlatformIds,
        IReadOnlyList<string>? allowedPlatformIds)
    {
        HashSet<string> allowedSet = new(StringComparer.OrdinalIgnoreCase);
        if (allowedPlatformIds is not null)
        {
            foreach (string id in allowedPlatformIds)
            {
                if (!string.IsNullOrWhiteSpace(id))
                {
                    _ = allowedSet.Add(id.Trim());
                }
            }
        }

        HashSet<string> activeSet = new(StringComparer.OrdinalIgnoreCase);
        foreach (string activeId in activePlatformIds)
        {
            if (!string.IsNullOrWhiteSpace(activeId))
            {
                _ = activeSet.Add(activeId.Trim());
            }
        }

        List<(string PlatformId, string ChannelId)> targets = [];
        HashSet<TargetKey> seen = [];

        if (allowedSet.Count > 0)
        {
            foreach (WorkspacePlatform platform in attachedPlatforms)
            {
                if (string.IsNullOrWhiteSpace(platform.PlatformId)
                    || string.IsNullOrWhiteSpace(platform.PlatformChannelId))
                {
                    continue;
                }

                string platformId = platform.PlatformId.Trim();
                if (!allowedSet.Contains(platformId))
                {
                    continue;
                }

                bool isStreamPlatform = platform.Role is PlatformRole.Primary or PlatformRole.SimulcastPeer;
                if (isStreamPlatform && activeSet.Count > 0 && !activeSet.Contains(platformId))
                {
                    continue;
                }

                string channelId = platform.PlatformChannelId.Trim();
                if (seen.Add(new TargetKey(platformId, channelId)))
                {
                    targets.Add((platformId, channelId));
                }
            }

            return targets;
        }

        if (activeSet.Count > 0)
        {
            foreach (WorkspacePlatform platform in attachedPlatforms)
            {
                if (platform.Role is not (PlatformRole.Primary or PlatformRole.SimulcastPeer)
                    || string.IsNullOrWhiteSpace(platform.PlatformId)
                    || string.IsNullOrWhiteSpace(platform.PlatformChannelId))
                {
                    continue;
                }

                string platformId = platform.PlatformId.Trim();
                if (!activeSet.Contains(platformId))
                {
                    continue;
                }

                string channelId = platform.PlatformChannelId.Trim();
                if (seen.Add(new TargetKey(platformId, channelId)))
                {
                    targets.Add((platformId, channelId));
                }
            }

            return targets;
        }

        WorkspacePlatform? fallbackPrimary = attachedPlatforms.FirstOrDefault(static p =>
            p.Role == PlatformRole.Primary
            && !string.IsNullOrWhiteSpace(p.PlatformId)
            && !string.IsNullOrWhiteSpace(p.PlatformChannelId));

        if (fallbackPrimary is not null)
        {
            targets.Add((fallbackPrimary.PlatformId.Trim(), fallbackPrimary.PlatformChannelId.Trim()));
        }

        return targets;
    }

    /// <summary>
    /// Formats a default auto-close warning announcement message.
    /// </summary>
    /// <param name="featureType">The engagement feature type.</param>
    /// <param name="title">The engagement instance title.</param>
    /// <param name="remainingTime">The remaining duration until closure.</param>
    /// <returns>The formatted warning text.</returns>
    private static string FormatDefaultWarningMessage(
        EngagementFeatureType featureType,
        string title,
        TimeSpan remainingTime)
    {
        string featureLabel = GetFeatureLabel(featureType);
        string safeTitle = string.IsNullOrWhiteSpace(title) ? featureLabel : title.Trim();
        int remainingSeconds = Math.Max(1, (int)Math.Ceiling(remainingTime.TotalSeconds));
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{featureLabel} \"{safeTitle}\" is closing in {remainingSeconds}s!");
    }

    /// <summary>
    /// Formats a default closure announcement message.
    /// </summary>
    /// <param name="featureType">The engagement feature type.</param>
    /// <param name="title">The engagement instance title.</param>
    /// <returns>The formatted closure text.</returns>
    private static string FormatDefaultClosedMessage(
        EngagementFeatureType featureType,
        string title)
    {
        string featureLabel = GetFeatureLabel(featureType);
        string safeTitle = string.IsNullOrWhiteSpace(title) ? featureLabel : title.Trim();
        return $"{featureLabel} \"{safeTitle}\" is now closed!";
    }

    /// <summary>
    /// Returns a human-readable singular feature label for <paramref name="featureType"/>.
    /// </summary>
    /// <param name="featureType">The engagement feature type.</param>
    /// <returns>A display label string.</returns>
    private static string GetFeatureLabel(EngagementFeatureType featureType) => featureType switch
    {
        EngagementFeatureType.Queue => "Queue",
        EngagementFeatureType.Poll => "Poll",
        EngagementFeatureType.Raffle => "Raffle",
        EngagementFeatureType.Betting => "Betting",
        EngagementFeatureType.Minigames => "Minigames",
        _ => "Engagement",
    };

    /// <summary>
    /// Deduplication key for resolved platform/channel destinations.
    /// </summary>
    /// <param name="PlatformId">The platform identifier.</param>
    /// <param name="ChannelId">The channel identifier.</param>
    private readonly record struct TargetKey(string PlatformId, string ChannelId) : IEquatable<TargetKey>
    {
        /// <inheritdoc/>
        public bool Equals(TargetKey other) =>
            string.Equals(this.PlatformId, other.PlatformId, StringComparison.OrdinalIgnoreCase)
            && string.Equals(this.ChannelId, other.ChannelId, StringComparison.Ordinal);

        /// <inheritdoc/>
        public override int GetHashCode() =>
            HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(this.PlatformId),
                StringComparer.Ordinal.GetHashCode(this.ChannelId));
    }
}
