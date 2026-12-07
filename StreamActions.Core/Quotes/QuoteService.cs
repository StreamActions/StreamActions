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
using StreamActions.Core.Entities.Features;
using System.Security.Cryptography;

namespace StreamActions.Core.Quotes;

/// <summary>
/// Default implementation of <see cref="IQuoteService"/> backed by <see cref="IQuoteStore"/>,
/// <see cref="IStreamStatusProvider"/>, and <see cref="TimeProvider"/>.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="QuoteService"/> class.
/// </para>
/// </remarks>
/// <param name="quoteStore">Optional quote persistence store.</param>
/// <param name="streamStatusProvider">Optional stream status provider for capturing active game/category metadata.</param>
/// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
[method: ActivatorUtilitiesConstructor]
public sealed class QuoteService(
    IQuoteStore? quoteStore = null,
    IStreamStatusProvider? streamStatusProvider = null,
    TimeProvider? timeProvider = null) : IQuoteService
{
    /// <summary>
    /// Optional persistence store for workspace quotes.
    /// </summary>
    private readonly IQuoteStore? _quoteStore = quoteStore;

    /// <summary>
    /// Optional stream status provider used to capture the live game/category on quote creation.
    /// </summary>
    private readonly IStreamStatusProvider? _streamStatusProvider = streamStatusProvider;

    /// <summary>
    /// Time provider supplying UTC creation timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <inheritdoc/>
    public async ValueTask<WorkspaceQuote> AddQuoteAsync(
        Guid workspaceId,
        string text,
        string authorDisplayName,
        string? platformId = null,
        string? gameCategoryOverride = null,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            throw new ArgumentException("WorkspaceId cannot be empty.", nameof(workspaceId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(text);

        IQuoteStore store = this.RequireStore();
        string trimmedText = text.Trim();
        string safeAuthor = string.IsNullOrWhiteSpace(authorDisplayName) ? "Unknown" : authorDisplayName.Trim();

        string? gameCategory = string.IsNullOrWhiteSpace(gameCategoryOverride)
            ? null
            : gameCategoryOverride.Trim();

        if (gameCategory is null && this._streamStatusProvider is not null)
        {
            string? liveGame = await this._streamStatusProvider
                .GetCurrentGameCategoryAsync(workspaceId, platformId, cancellationToken)
                .ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(liveGame))
            {
                gameCategory = liveGame.Trim();
            }
        }

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        return await store
            .AddQuoteAsync(workspaceId, trimmedText, safeAuthor, gameCategory, now, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public ValueTask<WorkspaceQuote?> GetByNumberAsync(
        Guid workspaceId,
        int quoteNumber,
        CancellationToken cancellationToken = default) => workspaceId == Guid.Empty || quoteNumber <= 0
            ? ValueTask.FromResult<WorkspaceQuote?>(null)
            : this.RequireStore().GetByNumberAsync(workspaceId, quoteNumber, cancellationToken);

    /// <inheritdoc/>
    public async ValueTask<WorkspaceQuote?> GetRandomAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            return null;
        }

        IReadOnlyList<WorkspaceQuote> quotes = await this.RequireStore()
            .ListAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);

        if (quotes.Count == 0)
        {
            return null;
        }

        if (quotes.Count == 1)
        {
            return quotes[0];
        }

        int index = RandomNumberGenerator.GetInt32(quotes.Count);
        return quotes[index];
    }

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<WorkspaceQuote>> SearchAsync(
        Guid workspaceId,
        string query,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            return ValueTask.FromResult<IReadOnlyList<WorkspaceQuote>>([]);
        }

        IQuoteStore store = this.RequireStore();
        return string.IsNullOrWhiteSpace(query)
            ? store.ListAsync(workspaceId, cancellationToken)
            : store.SearchAsync(workspaceId, query.Trim(), cancellationToken);
    }

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<WorkspaceQuote>> ListAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default) =>
        workspaceId == Guid.Empty
            ? ValueTask.FromResult<IReadOnlyList<WorkspaceQuote>>([])
            : this.RequireStore().ListAsync(workspaceId, cancellationToken);

    /// <inheritdoc/>
    public ValueTask<WorkspaceQuote?> EditQuoteAsync(
        Guid workspaceId,
        int quoteNumber,
        string newText,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            throw new ArgumentException("WorkspaceId cannot be empty.", nameof(workspaceId));
        }

        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(quoteNumber, 0);
        ArgumentException.ThrowIfNullOrWhiteSpace(newText);

        return this.RequireStore().EditQuoteAsync(workspaceId, quoteNumber, newText.Trim(), cancellationToken);
    }

    /// <inheritdoc/>
    public ValueTask<bool> DeleteQuoteAsync(
        Guid workspaceId,
        int quoteNumber,
        CancellationToken cancellationToken = default) =>
        workspaceId == Guid.Empty || quoteNumber <= 0
            ? ValueTask.FromResult(false)
            : this.RequireStore().DeleteQuoteAsync(workspaceId, quoteNumber, cancellationToken);

    /// <summary>
    /// Returns the configured <see cref="IQuoteStore"/> or throws <see cref="InvalidOperationException"/> when unconfigured.
    /// </summary>
    /// <returns>The non-null <see cref="IQuoteStore"/>.</returns>
    private IQuoteStore RequireStore() =>
        this._quoteStore ?? throw new InvalidOperationException("IQuoteStore is required for quote operations.");
}
