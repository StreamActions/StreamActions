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

using Microsoft.EntityFrameworkCore;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Events;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Database.Services;

/// <summary>
/// Entity Framework Core implementation of <see cref="IEventReplayDeduplicationStore"/> for durable event replay suppression.
/// </summary>
public sealed class EventReplayDeduplicationStore : IEventReplayDeduplicationStore
{
    /// <summary>
    /// The database context factory.
    /// </summary>
    private readonly IDbContextFactory<StreamActionsDbContext> _dbContextFactory;

    /// <summary>
    /// Initializes a new instance of the <see cref="EventReplayDeduplicationStore"/> class.
    /// </summary>
    /// <param name="dbContextFactory">The database context factory.</param>
    public EventReplayDeduplicationStore(IDbContextFactory<StreamActionsDbContext> dbContextFactory)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        this._dbContextFactory = dbContextFactory;
    }

    /// <inheritdoc/>
    public async ValueTask<bool> TryRecordAsync(
        Guid workspaceId,
        string platformId,
        string messageId,
        string eventType,
        DateTimeOffset processedAtUtc,
        DateTimeOffset expiresAtUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(messageId);
        ArgumentException.ThrowIfNullOrWhiteSpace(eventType);

        string normalizedPlatform = NormalizePlatformId(platformId);
        string normalizedMessageId = messageId.Trim();
        string normalizedEventType = eventType.Trim();

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            ProcessedPlatformEvent? existing = await db.ProcessedPlatformEvents
                .AsTracking()
                .FirstOrDefaultAsync(
                    x => x.WorkspaceId == workspaceId
                        && x.PlatformId == normalizedPlatform
                        && x.MessageId == normalizedMessageId,
                    cancellationToken)
                .ConfigureAwait(false);

            if (existing is not null)
            {
                if (existing.ExpiresAtUtc > processedAtUtc)
                {
                    return false;
                }

                existing.EventType = normalizedEventType;
                existing.ProcessedAtUtc = processedAtUtc;
                existing.ExpiresAtUtc = expiresAtUtc;
                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return true;
            }

            _ = db.ProcessedPlatformEvents.Add(new ProcessedPlatformEvent
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                PlatformId = normalizedPlatform,
                MessageId = normalizedMessageId,
                EventType = normalizedEventType,
                ProcessedAtUtc = processedAtUtc,
                ExpiresAtUtc = expiresAtUtc,
            });

            try
            {
                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return true;
            }
            catch (DbUpdateException)
            {
                StreamActionsDbContext checkDb = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
                await using (checkDb.ConfigureAwait(false))
                {
                    ProcessedPlatformEvent? raced = await checkDb.ProcessedPlatformEvents
                        .FirstOrDefaultAsync(
                            x => x.WorkspaceId == workspaceId
                                && x.PlatformId == normalizedPlatform
                                && x.MessageId == normalizedMessageId,
                            cancellationToken)
                        .ConfigureAwait(false);

                    if (raced is not null && raced.ExpiresAtUtc > processedAtUtc)
                    {
                        return false;
                    }
                }

                throw;
            }
        }
    }

    /// <inheritdoc/>
    public async ValueTask<int> PurgeExpiredAsync(DateTimeOffset utcNow, CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            if (db.Database.IsSqlite())
            {
                List<ExpiryCandidate> candidates = await db.ProcessedPlatformEvents
                    .Select(static x => new ExpiryCandidate(x.Id, x.ExpiresAtUtc))
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                List<Guid> expiredIds = [.. candidates.Where(x => x.ExpiresAtUtc <= utcNow).Select(static x => x.Id)];
                if (expiredIds.Count == 0)
                {
                    return 0;
                }

                int removed = 0;
                foreach (Guid[] chunk in expiredIds.Chunk(500))
                {
                    removed += await db.ProcessedPlatformEvents
                        .Where(x => chunk.Contains(x.Id))
                        .ExecuteDeleteAsync(cancellationToken)
                        .ConfigureAwait(false);
                }

                return removed;
            }

            return await db.ProcessedPlatformEvents
                .Where(x => x.ExpiresAtUtc <= utcNow)
                .ExecuteDeleteAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Normalizes a platform identifier to lowercase invariant.
    /// </summary>
    /// <param name="platformId">The raw platform identifier.</param>
    /// <returns>The normalized platform identifier.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform identifiers to lowercase invariant.")]
    private static string NormalizePlatformId(string platformId) => platformId.Trim().ToLowerInvariant();

    /// <summary>
    /// Lightweight projection used for SQLite-compatible client-side <see cref="DateTimeOffset"/> expiry filtering.
    /// </summary>
    /// <param name="Id">The event row identifier.</param>
    /// <param name="ExpiresAtUtc">The UTC expiration timestamp.</param>
    private readonly record struct ExpiryCandidate(Guid Id, DateTimeOffset ExpiresAtUtc);
}
