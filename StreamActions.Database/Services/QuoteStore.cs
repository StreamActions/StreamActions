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
using Microsoft.EntityFrameworkCore.Storage;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Quotes;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Database.Services;

/// <summary>
/// Entity Framework Core implementation of <see cref="IQuoteStore"/> using
/// <see cref="WorkspaceEngagementSettings.NextQuoteNumber"/> for immutable monotonic quote numbering.
/// </summary>
public sealed class QuoteStore : IQuoteStore
{
    /// <summary>
    /// The database context factory.
    /// </summary>
    private readonly IDbContextFactory<StreamActionsDbContext> _dbContextFactory;

    /// <summary>
    /// Per-workspace semaphores serializing monotonic quote number allocation.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _workspaceLocks = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="QuoteStore"/> class.
    /// </summary>
    /// <param name="dbContextFactory">The database context factory.</param>
    public QuoteStore(IDbContextFactory<StreamActionsDbContext> dbContextFactory)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);

        this._dbContextFactory = dbContextFactory;
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceQuote> AddQuoteAsync(
        Guid workspaceId,
        string text,
        string authorDisplayName,
        string? gameCategory,
        DateTimeOffset createdAtUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);

        SemaphoreSlim gate = this._workspaceLocks.GetOrAdd(workspaceId, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                await using (transaction.ConfigureAwait(false))
                {
                    WorkspaceEngagementSettings? settings = await db.WorkspaceEngagementSettings
                        .AsTracking()
                        .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId, cancellationToken)
                        .ConfigureAwait(false);

                    int? maxExisting = await db.WorkspaceQuotes
                        .Where(x => x.WorkspaceId == workspaceId)
                        .MaxAsync(static x => (int?)x.QuoteNumber, cancellationToken)
                        .ConfigureAwait(false);

                    int nextCandidate = settings is null ? 1 : Math.Max(1, settings.NextQuoteNumber);
                    int assignedNumber = Math.Max(nextCandidate, (maxExisting ?? 0) + 1);

                    if (settings is null)
                    {
                        settings = new WorkspaceEngagementSettings
                        {
                            Id = Guid.CreateVersion7(),
                            WorkspaceId = workspaceId,
                            NextQuoteNumber = assignedNumber + 1,
                            UpdatedAtUtc = createdAtUtc,
                        };
                        _ = db.WorkspaceEngagementSettings.Add(settings);
                    }
                    else
                    {
                        settings.NextQuoteNumber = assignedNumber + 1;
                        settings.UpdatedAtUtc = createdAtUtc;
                    }

                    WorkspaceQuote entity = new()
                    {
                        Id = Guid.CreateVersion7(),
                        WorkspaceId = workspaceId,
                        QuoteNumber = assignedNumber,
                        Text = text.Trim(),
                        AuthorDisplayName = string.IsNullOrWhiteSpace(authorDisplayName) ? "Unknown" : authorDisplayName.Trim(),
                        GameCategory = string.IsNullOrWhiteSpace(gameCategory) ? null : gameCategory.Trim(),
                        CreatedAtUtc = createdAtUtc,
                    };

                    _ = db.WorkspaceQuotes.Add(entity);
                    _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

                    return CloneQuote(entity);
                }
            }
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceQuote?> GetByNumberAsync(
        Guid workspaceId,
        int quoteNumber,
        CancellationToken cancellationToken = default)
    {
        if (quoteNumber <= 0)
        {
            return null;
        }

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceQuote? entity = await db.WorkspaceQuotes
                .FirstOrDefaultAsync(
                    x => (x.WorkspaceId == workspaceId) && (x.QuoteNumber == quoteNumber),
                    cancellationToken)
                .ConfigureAwait(false);

            return entity is null ? null : CloneQuote(entity);
        }
    }

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1304:Specify CultureInfo", Justification = "EF Core translates string.ToLower() to SQL LOWER() across SQLite, PostgreSQL, MySQL, and SQL Server.")]
    [SuppressMessage("Globalization", "CA1311:Specify a culture or use an invariant version", Justification = "EF Core translates string.ToLower() to SQL LOWER() across SQLite, PostgreSQL, MySQL, and SQL Server.")]
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Query token is normalized to lowercase to match SQL LOWER() translation.")]
    [SuppressMessage("Performance", "CA1862:Use the 'StringComparison' method overloads to perform case-insensitive string comparisons", Justification = "EF Core cannot translate StringComparison overloads; string.ToLower().Contains(...) translates to SQL LOWER() across all supported providers.")]
    public async ValueTask<IReadOnlyList<WorkspaceQuote>> SearchAsync(
        Guid workspaceId,
        string query,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return await this.ListAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        }

        string normalizedQuery = query.Trim().ToLowerInvariant();

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<WorkspaceQuote> entities = await db.WorkspaceQuotes
                .Where(x => (x.WorkspaceId == workspaceId)
                    && (x.Text.ToLower().Contains(normalizedQuery)
                        || x.AuthorDisplayName.ToLower().Contains(normalizedQuery)
                        || (x.GameCategory != null && x.GameCategory.ToLower().Contains(normalizedQuery))))
                .OrderBy(static x => x.QuoteNumber)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return [.. entities.Select(CloneQuote)];
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<WorkspaceQuote>> ListAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<WorkspaceQuote> entities = await db.WorkspaceQuotes
                .Where(x => x.WorkspaceId == workspaceId)
                .OrderBy(static x => x.QuoteNumber)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return [.. entities.Select(CloneQuote)];
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceQuote?> EditQuoteAsync(
        Guid workspaceId,
        int quoteNumber,
        string newText,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(newText);

        if (quoteNumber <= 0)
        {
            return null;
        }

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceQuote? entity = await db.WorkspaceQuotes
                .AsTracking()
                .FirstOrDefaultAsync(
                    x => (x.WorkspaceId == workspaceId) && (x.QuoteNumber == quoteNumber),
                    cancellationToken)
                .ConfigureAwait(false);

            if (entity is null)
            {
                return null;
            }

            entity.Text = newText.Trim();
            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return CloneQuote(entity);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<bool> DeleteQuoteAsync(
        Guid workspaceId,
        int quoteNumber,
        CancellationToken cancellationToken = default)
    {
        if (quoteNumber <= 0)
        {
            return false;
        }

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceQuote? entity = await db.WorkspaceQuotes
                .AsTracking()
                .FirstOrDefaultAsync(
                    x => (x.WorkspaceId == workspaceId) && (x.QuoteNumber == quoteNumber),
                    cancellationToken)
                .ConfigureAwait(false);

            if (entity is null)
            {
                return false;
            }

            _ = db.WorkspaceQuotes.Remove(entity);
            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
    }

    /// <summary>
    /// Creates a detached clone of <paramref name="source"/>.
    /// </summary>
    /// <param name="source">The source quote entity.</param>
    /// <returns>A detached <see cref="WorkspaceQuote"/> copy.</returns>
    private static WorkspaceQuote CloneQuote(WorkspaceQuote source) => new()
    {
        Id = source.Id,
        WorkspaceId = source.WorkspaceId,
        QuoteNumber = source.QuoteNumber,
        Text = source.Text,
        AuthorDisplayName = source.AuthorDisplayName,
        GameCategory = source.GameCategory,
        CreatedAtUtc = source.CreatedAtUtc,
    };
}
