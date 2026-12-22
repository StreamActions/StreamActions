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

using System.Collections.Frozen;

namespace StreamActions.Core.Overlays;

/// <summary>
/// Aggregates registered <see cref="IEmoteProvider"/> catalogs with <c>HybridCache</c>,
/// <see cref="FrozenDictionary{TKey, TValue}"/> token lookup, operator filters, flood caps, and CSS validation.
/// </summary>
public interface IEmoteCatalogService
{
    /// <summary>
    /// Builds or retrieves the cached <see cref="FrozenDictionary{TKey, TValue}"/> of emotes indexed by code for a workspace channel.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="channelId">The target channel identifier.</param>
    /// <param name="enabledProviders">Optional list of provider identifiers to include; when <see langword="null"/>, all registered providers are queried.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="FrozenDictionary{TKey, TValue}"/> mapping exact emote codes to matching <see cref="EmoteDescriptor"/> records.</returns>
    ValueTask<FrozenDictionary<string, IReadOnlyList<EmoteDescriptor>>> GetChannelLookupAsync(
        Guid workspaceId,
        string channelId,
        IReadOnlyList<string>? enabledProviders = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Matches emotes from a chat message and optional native fragments, applying filters, flood caps, cooldowns, and CSS class validation.
    /// </summary>
    /// <param name="request">The match request parameters.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>An <see cref="EmoteMatchResult"/> containing matched particles and cooldown state.</returns>
    ValueTask<EmoteMatchResult> MatchEmotesAsync(
        EmoteMatchRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Validates whether a candidate custom CSS class name matches <c>^[a-zA-Z_-][a-zA-Z0-9_-]*$</c>.
    /// </summary>
    /// <param name="cssClass">The candidate CSS class name.</param>
    /// <returns>The trimmed CSS class name when valid; otherwise <see langword="null"/>.</returns>
    string? ValidateCssClassName(string? cssClass);

    /// <summary>
    /// Invalidates cached emote catalogs for the specified workspace and channel.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="channelId">The channel identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous invalidation.</returns>
    ValueTask InvalidateChannelCacheAsync(
        Guid workspaceId,
        string channelId,
        CancellationToken cancellationToken = default);
}
