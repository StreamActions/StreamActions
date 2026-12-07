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

namespace StreamActions.Core.Quotes;

/// <summary>
/// Provides persistence operations for <see cref="WorkspaceQuote"/> records with monotonic workspace-scoped quote numbering.
/// </summary>
public interface IQuoteStore
{
    /// <summary>
    /// Creates and persists a new quote, atomically assigning the next monotonic integer <see cref="WorkspaceQuote.QuoteNumber"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="text">The quote text.</param>
    /// <param name="authorDisplayName">The author or submitter display name.</param>
    /// <param name="gameCategory">Optional active game or category captured at creation time.</param>
    /// <param name="createdAtUtc">The UTC creation timestamp.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="WorkspaceQuote"/>.</returns>
    ValueTask<WorkspaceQuote> AddQuoteAsync(
        Guid workspaceId,
        string text,
        string authorDisplayName,
        string? gameCategory,
        DateTimeOffset createdAtUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves a quote by its immutable workspace-scoped <paramref name="quoteNumber"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="quoteNumber">The 1-based quote number.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="WorkspaceQuote"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspaceQuote?> GetByNumberAsync(
        Guid workspaceId,
        int quoteNumber,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Searches workspace quotes matching <paramref name="query"/> in text, author, or game category, ordered by <see cref="WorkspaceQuote.QuoteNumber"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="query">The search query text.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>Matching quotes ordered by integer <see cref="WorkspaceQuote.QuoteNumber"/> ascending.</returns>
    ValueTask<IReadOnlyList<WorkspaceQuote>> SearchAsync(
        Guid workspaceId,
        string query,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists all quotes in <paramref name="workspaceId"/> ordered by integer <see cref="WorkspaceQuote.QuoteNumber"/> ascending.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>All quotes ordered by integer <see cref="WorkspaceQuote.QuoteNumber"/> ascending.</returns>
    ValueTask<IReadOnlyList<WorkspaceQuote>> ListAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates the text of an existing quote identified by <paramref name="quoteNumber"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="quoteNumber">The 1-based quote number.</param>
    /// <param name="newText">The updated quote text.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated <see cref="WorkspaceQuote"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspaceQuote?> EditQuoteAsync(
        Guid workspaceId,
        int quoteNumber,
        string newText,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a quote by its <paramref name="quoteNumber"/> without renumbering subsequent quotes or reusing the deleted number.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="quoteNumber">The 1-based quote number.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the quote existed and was deleted; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> DeleteQuoteAsync(
        Guid workspaceId,
        int quoteNumber,
        CancellationToken cancellationToken = default);
}
