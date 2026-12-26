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

using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Plugins;

/// <summary>
/// Thread-safe default in-memory <see cref="IPluginStateStore"/> used when no database store is registered.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="InMemoryPluginStateStore"/> class.
/// </remarks>
/// <param name="timeProvider">Optional time provider used for UTC timestamps.</param>
public sealed class InMemoryPluginStateStore(TimeProvider? timeProvider = null) : IPluginStateStore
{
    /// <summary>
    /// Time provider used for UTC timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <summary>
    /// Stored per-workspace plugin enablement states keyed by <c>(WorkspaceId, NormalizedPluginId)</c>.
    /// </summary>
    private readonly ConcurrentDictionary<PluginStateKey, PluginWorkspaceState> _states = new();

    /// <inheritdoc/>
    public ValueTask<PluginWorkspaceState?> GetStateAsync(
        Guid workspaceId,
        string pluginId,
        CancellationToken cancellationToken = default)
    {
        ValidateWorkspaceId(workspaceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        cancellationToken.ThrowIfCancellationRequested();

        PluginStateKey key = new(workspaceId, NormalizePluginId(pluginId));
        _ = this._states.TryGetValue(key, out PluginWorkspaceState? state);
        return ValueTask.FromResult(state);
    }

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<PluginWorkspaceState>> GetStatesForWorkspaceAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        ValidateWorkspaceId(workspaceId);
        cancellationToken.ThrowIfCancellationRequested();

        IReadOnlyList<PluginWorkspaceState> result =
        [
            .. this._states.Values
                .Where(s => s.WorkspaceId == workspaceId)
                .OrderBy(static s => s.PluginId, StringComparer.OrdinalIgnoreCase),
        ];

        return ValueTask.FromResult(result);
    }

    /// <inheritdoc/>
    public ValueTask SetEnabledAsync(
        Guid workspaceId,
        string pluginId,
        bool isEnabled,
        CancellationToken cancellationToken = default)
    {
        ValidateWorkspaceId(workspaceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        cancellationToken.ThrowIfCancellationRequested();

        string normalizedPluginId = NormalizePluginId(pluginId);
        PluginStateKey key = new(workspaceId, normalizedPluginId);
        this._states[key] = new PluginWorkspaceState(
            workspaceId,
            normalizedPluginId,
            isEnabled,
            this._timeProvider.GetUtcNow());

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public async ValueTask<bool> IsEnabledForWorkspaceAsync(
        Guid workspaceId,
        string pluginId,
        bool defaultEnabled = true,
        CancellationToken cancellationToken = default)
    {
        PluginWorkspaceState? state = await this.GetStateAsync(workspaceId, pluginId, cancellationToken).ConfigureAwait(false);
        return state?.IsEnabled ?? defaultEnabled;
    }

    /// <summary>
    /// Validates that <paramref name="workspaceId"/> is non-empty.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier to validate.</param>
    private static void ValidateWorkspaceId(Guid workspaceId)
    {
        if (workspaceId == Guid.Empty)
        {
            throw new ArgumentException("Workspace identifier must not be empty.", nameof(workspaceId));
        }
    }

    /// <summary>
    /// Normalizes a plugin identifier to trimmed lowercase invariant form.
    /// </summary>
    /// <param name="pluginId">The raw plugin identifier.</param>
    /// <returns>The normalized plugin identifier.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Plugin identifiers are canonically lowercase invariant.")]
    private static string NormalizePluginId(string pluginId) => pluginId.Trim().ToLowerInvariant();

    /// <summary>
    /// Composite lookup key for <see cref="InMemoryPluginStateStore"/>.
    /// </summary>
    /// <param name="WorkspaceId">The workspace identifier.</param>
    /// <param name="PluginId">The normalized lowercase plugin identifier.</param>
    private readonly record struct PluginStateKey(Guid WorkspaceId, string PluginId);
}
