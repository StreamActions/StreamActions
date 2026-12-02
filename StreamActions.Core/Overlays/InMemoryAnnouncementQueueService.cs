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

using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Overlays;

/// <summary>
/// Thread-safe in-memory implementation of <see cref="IAnnouncementQueueService"/> tracking composable <see cref="QueuePauseReason"/> bitmasks per workspace, scope, and channel.
/// </summary>
public sealed class InMemoryAnnouncementQueueService : IAnnouncementQueueService
{
    /// <summary>
    /// Synchronization lock protecting active hold bitmasks.
    /// </summary>
    private readonly Lock _lock = new();

    /// <summary>
    /// Active hold bitmasks keyed by workspace, scope, and normalized channel name.
    /// </summary>
    private readonly Dictionary<HoldKey, QueuePauseReason> _holds = [];

    /// <inheritdoc />
    public ValueTask SetHoldReasonAsync(
        Guid workspaceId,
        QueuePauseReason reason,
        AnnouncementHoldScope scope = AnnouncementHoldScope.All,
        string? channelName = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (reason == QueuePauseReason.None)
        {
            return ValueTask.CompletedTask;
        }

        HoldKey key = new(workspaceId, scope, NormalizeChannelName(channelName));

        lock (this._lock)
        {
            QueuePauseReason current = this._holds.GetValueOrDefault(key);
            this._holds[key] = current | reason;
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask ClearHoldReasonAsync(
        Guid workspaceId,
        QueuePauseReason reason,
        AnnouncementHoldScope scope = AnnouncementHoldScope.All,
        string? channelName = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (reason == QueuePauseReason.None)
        {
            return ValueTask.CompletedTask;
        }

        HoldKey key = new(workspaceId, scope, NormalizeChannelName(channelName));

        lock (this._lock)
        {
            if (this._holds.TryGetValue(key, out QueuePauseReason current))
            {
                QueuePauseReason updated = current & ~reason;
                if (updated == QueuePauseReason.None)
                {
                    _ = this._holds.Remove(key);
                }
                else
                {
                    this._holds[key] = updated;
                }
            }
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask<QueuePauseReason> GetActiveHoldReasonsAsync(
        Guid workspaceId,
        AnnouncementHoldScope scope = AnnouncementHoldScope.All,
        string? channelName = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string normalizedChannel = NormalizeChannelName(channelName);

        lock (this._lock)
        {
            QueuePauseReason active = this._holds.GetValueOrDefault(new(workspaceId, AnnouncementHoldScope.All, string.Empty));

            if (normalizedChannel.Length > 0)
            {
                active |= this._holds.GetValueOrDefault(new(workspaceId, AnnouncementHoldScope.All, normalizedChannel));
            }

            if (scope != AnnouncementHoldScope.All)
            {
                active |= this._holds.GetValueOrDefault(new(workspaceId, scope, string.Empty));

                if (normalizedChannel.Length > 0)
                {
                    active |= this._holds.GetValueOrDefault(new(workspaceId, scope, normalizedChannel));
                }
            }

            return ValueTask.FromResult(active);
        }
    }

    /// <summary>
    /// Normalizes a channel name for case-insensitive hold key lookup.
    /// </summary>
    /// <param name="channelName">Optional channel name.</param>
    /// <returns>The trimmed, lowercased channel name, or an empty string for workspace-wide holds.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes channel names to lowercase invariant.")]
    private static string NormalizeChannelName(string? channelName) =>
        string.IsNullOrWhiteSpace(channelName)
            ? string.Empty
            : channelName.Trim().ToLowerInvariant();

    /// <summary>
    /// Composite dictionary key identifying a workspace, announcement hold scope, and normalized channel name.
    /// </summary>
    /// <param name="WorkspaceId">The workspace identifier.</param>
    /// <param name="Scope">The announcement hold scope.</param>
    /// <param name="ChannelName">The normalized channel name, or <see cref="string.Empty"/> for workspace-wide holds.</param>
    private readonly record struct HoldKey(Guid WorkspaceId, AnnouncementHoldScope Scope, string ChannelName);
}
