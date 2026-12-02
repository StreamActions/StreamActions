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
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Moderation;

/// <summary>
/// Implements temporary moderation permit granting, consumption, querying, and revocation backed by <see cref="IModerationStore"/>.
/// </summary>
public sealed class PermitService : IPermitService
{
    /// <summary>
    /// Backing moderation persistence store.
    /// </summary>
    private readonly IModerationStore _moderationStore;

    /// <summary>
    /// Time provider used to calculate permit expiration and evaluate active permits.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="PermitService"/> class.
    /// </summary>
    /// <param name="moderationStore">The moderation store.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    public PermitService(IModerationStore moderationStore, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(moderationStore);
        this._moderationStore = moderationStore;
        this._timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public ValueTask<ModerationPermit> GrantPermitAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        string? username,
        ModerationFilterCategory category,
        TimeSpan duration,
        int uses = 1,
        string? grantedByUserId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(platformUserId);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(duration, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(uses, 0);

        DateTimeOffset now = this._timeProvider.GetUtcNow();

        ModerationPermit permit = new()
        {
            Id = Guid.NewGuid(),
            WorkspaceId = workspaceId,
            PlatformId = NormalizeIdentifier(platformId),
            PlatformUserId = NormalizeIdentifier(platformUserId),
            Username = string.IsNullOrWhiteSpace(username) ? null : username.Trim(),
            FilterCategory = category,
            RemainingUses = uses,
            ExpiresAtUtc = now.Add(duration),
            GrantedByUserId = string.IsNullOrWhiteSpace(grantedByUserId) ? null : grantedByUserId.Trim(),
            GrantedAtUtc = now,
        };

        return this._moderationStore.UpsertPermitAsync(permit, cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask<bool> TryConsumePermitAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        ModerationFilterCategory category,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(platformUserId);

        return this._moderationStore.TryConsumePermitAsync(
            workspaceId,
            NormalizeIdentifier(platformId),
            NormalizeIdentifier(platformUserId),
            category,
            this._timeProvider.GetUtcNow(),
            cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<ModerationPermit>> GetActivePermitsAsync(
        Guid workspaceId,
        string? platformId = null,
        string? platformUserId = null,
        CancellationToken cancellationToken = default)
    {
        string? normalizedPlatformId = string.IsNullOrWhiteSpace(platformId)
            ? null
            : NormalizeIdentifier(platformId);

        string? normalizedUserId = string.IsNullOrWhiteSpace(platformUserId)
            ? null
            : NormalizeIdentifier(platformUserId);

        return this._moderationStore.GetActivePermitsAsync(
            workspaceId,
            normalizedPlatformId,
            normalizedUserId,
            this._timeProvider.GetUtcNow(),
            cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask<bool> RevokePermitAsync(
        Guid workspaceId,
        Guid permitId,
        CancellationToken cancellationToken = default) =>
        this._moderationStore.RevokePermitAsync(workspaceId, permitId, cancellationToken);

    /// <summary>
    /// Normalizes a platform or user identifier by trimming whitespace and lowercasing with invariant culture.
    /// </summary>
    /// <param name="value">The raw identifier string.</param>
    /// <returns>The normalized identifier.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform and user identifiers to lowercase invariant.")]
    private static string NormalizeIdentifier(string value) => value.Trim().ToLowerInvariant();
}
