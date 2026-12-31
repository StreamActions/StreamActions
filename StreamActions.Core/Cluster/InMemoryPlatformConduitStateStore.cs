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

namespace StreamActions.Core.Cluster;

/// <summary>
/// Thread-safe in-memory implementation of <see cref="IPlatformConduitStateStore"/> for tests and non-database environments.
/// </summary>
public sealed class InMemoryPlatformConduitStateStore : IPlatformConduitStateStore
{
    /// <summary>
    /// Synchronization lock guarding access to <see cref="_states"/>.
    /// </summary>
    private readonly Lock _gate = new();

    /// <summary>
    /// Stored coordinator states keyed by normalized (<c>PlatformId</c>, <c>ScopeKey</c>).
    /// </summary>
    private readonly Dictionary<(string PlatformId, string ScopeKey), PlatformConduitState> _states = [];

    /// <inheritdoc/>
    public ValueTask<PlatformConduitState?> GetAsync(
        string platformId,
        string scopeKey,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(scopeKey);
        cancellationToken.ThrowIfCancellationRequested();

        string normalizedPlatformId = NormalizePlatformId(platformId);
        string normalizedScopeKey = scopeKey.Trim();

        lock (this._gate)
        {
            return this._states.TryGetValue((normalizedPlatformId, normalizedScopeKey), out PlatformConduitState? existing)
                ? ValueTask.FromResult<PlatformConduitState?>(existing)
                : ValueTask.FromResult<PlatformConduitState?>(null);
        }
    }

    /// <inheritdoc/>
    public ValueTask<PlatformConduitState?> GetByConduitIdAsync(
        string platformId,
        string conduitId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(conduitId);
        cancellationToken.ThrowIfCancellationRequested();

        string normalizedPlatformId = NormalizePlatformId(platformId);
        string normalizedConduitId = conduitId.Trim();

        lock (this._gate)
        {
            foreach (PlatformConduitState entry in this._states.Values)
            {
                if (string.Equals(entry.PlatformId, normalizedPlatformId, StringComparison.Ordinal)
                    && string.Equals(entry.ConduitId, normalizedConduitId, StringComparison.Ordinal))
                {
                    return ValueTask.FromResult<PlatformConduitState?>(entry);
                }
            }
        }

        return ValueTask.FromResult<PlatformConduitState?>(null);
    }

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<PlatformConduitState>> GetAllForPlatformAsync(
        string platformId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        cancellationToken.ThrowIfCancellationRequested();

        string normalizedPlatformId = NormalizePlatformId(platformId);
        List<PlatformConduitState> results = [];

        lock (this._gate)
        {
            foreach (PlatformConduitState entry in this._states.Values)
            {
                if (string.Equals(entry.PlatformId, normalizedPlatformId, StringComparison.Ordinal))
                {
                    results.Add(entry);
                }
            }
        }

        results.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.ScopeKey, b.ScopeKey));
        return ValueTask.FromResult<IReadOnlyList<PlatformConduitState>>(results);
    }

    /// <inheritdoc/>
    public ValueTask UpsertAsync(
        PlatformConduitState state,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentException.ThrowIfNullOrWhiteSpace(state.PlatformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(state.ScopeKey);
        cancellationToken.ThrowIfCancellationRequested();

        string normalizedPlatformId = NormalizePlatformId(state.PlatformId);
        string normalizedScopeKey = state.ScopeKey.Trim();
        string? normalizedConduitId = string.IsNullOrWhiteSpace(state.ConduitId) ? null : state.ConduitId.Trim();
        string? normalizedSecret = string.IsNullOrWhiteSpace(state.WebhookSecret) ? null : state.WebhookSecret;

        lock (this._gate)
        {
            (string PlatformId, string ScopeKey) key = (normalizedPlatformId, normalizedScopeKey);
            DateTimeOffset createdAtUtc = this._states.TryGetValue(key, out PlatformConduitState? existing)
                ? existing.CreatedAtUtc
                : state.CreatedAtUtc;

            this._states[key] = new PlatformConduitState(
                normalizedPlatformId,
                normalizedScopeKey,
                normalizedConduitId,
                state.DesiredShardCount,
                state.ActiveShardCount,
                state.PreferredTransportKind,
                normalizedSecret,
                state.ScaleDownCandidateSinceUtc,
                createdAtUtc,
                state.UpdatedAtUtc);
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public ValueTask DeleteAsync(
        string platformId,
        string scopeKey,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(scopeKey);
        cancellationToken.ThrowIfCancellationRequested();

        string normalizedPlatformId = NormalizePlatformId(platformId);
        string normalizedScopeKey = scopeKey.Trim();

        lock (this._gate)
        {
            _ = this._states.Remove((normalizedPlatformId, normalizedScopeKey));
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Normalizes a platform identifier to trimmed lowercase invariant form.
    /// </summary>
    /// <param name="platformId">The raw platform identifier.</param>
    /// <returns>The normalized platform identifier.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform identifiers to lowercase invariant.")]
    private static string NormalizePlatformId(string platformId) => platformId.Trim().ToLowerInvariant();
}
