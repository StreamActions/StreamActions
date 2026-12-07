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
/// Manages workspace channel quotes with immutable monotonic integer identifiers and live stream category capture.
/// </summary>
public interface IQuoteService
{
    /// <summary>
    /// Adds a new quote, auto-capturing the current stream game/category when <paramref name="gameCategoryOverride"/> is omitted.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="text">The quote text.</param>
    /// <param name="authorDisplayName">The author or submitter display name.</param>
    /// <param name="platformId">Optional originating platform identifier for stream category lookup.</param>
    /// <param name="gameCategoryOverride">Optional explicit game/category override.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The created <see cref="WorkspaceQuote"/>.</returns>
    ValueTask<WorkspaceQuote> AddQuoteAsync(
        Guid workspaceId,
        string text,
        string authorDisplayName,
        string? platformId = null,
        string? gameCategoryOverride = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves a quote by its immutable integer <paramref name="quoteNumber"/>.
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
    /// Selects a random quote from the workspace using cryptographic randomness.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A randomly chosen <see cref="WorkspaceQuote"/>, or <see langword="null"/> if the workspace has no quotes.</returns>
    ValueTask<WorkspaceQuote?> GetRandomAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Searches workspace quotes matching <paramref name="query"/>, ordered by integer <see cref="WorkspaceQuote.QuoteNumber"/> ascending.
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
    /// Edits the text of an existing quote identified by <paramref name="quoteNumber"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="quoteNumber">The 1-based quote number.</param>
    /// <param name="newText">The replacement quote text.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated <see cref="WorkspaceQuote"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspaceQuote?> EditQuoteAsync(
        Guid workspaceId,
        int quoteNumber,
        string newText,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a quote identified by <paramref name="quoteNumber"/> without renumbering or reusing IDs.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="quoteNumber">The 1-based quote number.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if deleted; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> DeleteQuoteAsync(
        Guid workspaceId,
        int quoteNumber,
        CancellationToken cancellationToken = default);
}
