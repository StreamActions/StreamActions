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

using StreamActions.Core.Entities.Features;

namespace StreamActions.Core.Moderation;

/// <summary>
/// Represents a blocklist match discovered while scanning normalized text against cached subscription snapshots.
/// </summary>
/// <param name="SubscriptionId">The identifier of the matched <see cref="BlocklistSubscription"/>.</param>
/// <param name="SubscriptionName">The display name of the matched subscription.</param>
/// <param name="WorkspaceId">The owning workspace identifier, or <see langword="null"/> for an instance-wide subscription.</param>
/// <param name="MatchedEntry">The normalized blocklist entry that matched.</param>
public sealed record BlocklistMatch(
    Guid SubscriptionId,
    string SubscriptionName,
    Guid? WorkspaceId,
    string MatchedEntry);

/// <summary>
/// Summarizes the outcome of synchronizing a single <see cref="BlocklistSubscription"/>.
/// </summary>
/// <param name="Succeeded"><see langword="true"/> if the fetch completed with 2xx or 304 Not Modified; otherwise, <see langword="false"/>.</param>
/// <param name="StatusCode">The HTTP status code returned by the remote endpoint, if any.</param>
/// <param name="NotModified"><see langword="true"/> if the remote endpoint returned 304 Not Modified.</param>
/// <param name="EntryCount">The number of cached normalized entries retained after the sync.</param>
/// <param name="ErrorMessage">The error message when <paramref name="Succeeded"/> is <see langword="false"/>.</param>
/// <param name="Subscription">The updated <see cref="BlocklistSubscription"/> entity, or <see langword="null"/> if not found.</param>
public sealed record BlocklistSyncResult(
    bool Succeeded,
    int? StatusCode,
    bool NotModified,
    int EntryCount,
    string? ErrorMessage,
    BlocklistSubscription? Subscription);

/// <summary>
/// Synchronizes external community moderation blocklists and scans normalized text using compiled <see cref="System.Buffers.SearchValues{T}"/> snapshots.
/// </summary>
public interface IBlocklistSubscriptionService
{
    /// <summary>
    /// Synchronizes a specific blocklist subscription immediately using conditional HTTP <c>If-None-Match</c> caching.
    /// </summary>
    /// <param name="subscriptionId">The subscription identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="BlocklistSyncResult"/> summarizing the sync attempt.</returns>
    ValueTask<BlocklistSyncResult> SyncSubscriptionAsync(
        Guid subscriptionId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Synchronizes all enabled blocklist subscriptions whose refresh interval has elapsed.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The number of due subscriptions processed.</returns>
    ValueTask<int> SyncDueSubscriptionsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Scans <paramref name="normalizedText"/> against enabled workspace-scoped and instance-wide blocklist subscriptions.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="normalizedText">The Unicode-normalized text to scan.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The first matching <see cref="BlocklistMatch"/>, or <see langword="null"/> if no entry matched.</returns>
    ValueTask<BlocklistMatch?> FindMatchAsync(
        Guid workspaceId,
        string normalizedText,
        CancellationToken cancellationToken = default);
}
