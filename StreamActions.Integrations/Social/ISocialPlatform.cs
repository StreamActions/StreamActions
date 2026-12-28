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

namespace StreamActions.Integrations.Social;

/// <summary>
/// Defines the shared contract implemented by social media platform adapters supporting polling, publishing, and account lookup.
/// </summary>
public interface ISocialPlatform
{
    /// <summary>
    /// Gets the canonical integration provider identifier for this platform.
    /// </summary>
    string Id { get; }

    /// <summary>
    /// Gets the human-readable platform display name.
    /// </summary>
    string DisplayName { get; }

    /// <summary>
    /// Gets a value indicating whether credentials and account configuration are complete for API calls.
    /// </summary>
    bool IsConfigured { get; }

    /// <summary>
    /// Gets the connected account handle or name, if configured.
    /// </summary>
    string? AccountName { get; }

    /// <summary>
    /// Gets the canonical profile URI for the connected account, if known.
    /// </summary>
    Uri? ProfileUrl { get; }

    /// <summary>
    /// Gets the set of <see cref="SocialPollType"/> feeds supported by this platform.
    /// </summary>
    IReadOnlySet<SocialPollType> SupportedPollTypes { get; }

    /// <summary>
    /// Gets a value indicating whether this platform exposes repost activity suitable for repost rewards.
    /// </summary>
    bool SupportsRepostRewards { get; }

    /// <summary>
    /// Fetches a page of normalized social items for the requested <paramref name="pollType"/>.
    /// </summary>
    /// <param name="pollType">The activity feed category to fetch.</param>
    /// <param name="cursor">Optional opaque cursor returned by a previous call.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous request.</param>
    /// <returns>A <see cref="SocialFetchResult"/> describing the fetched page or failure details.</returns>
    Task<SocialFetchResult> FetchAsync(
        SocialPollType pollType,
        string? cursor = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Publishes a new text post, optionally accompanied by a <see cref="SocialLinkCard"/> preview.
    /// </summary>
    /// <param name="text">The post text content to publish.</param>
    /// <param name="linkCard">Optional link preview metadata.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous request.</param>
    /// <returns>A <see cref="SocialPostResult"/> containing the published post identifier and URI, or failure details.</returns>
    Task<SocialPostResult> CreatePostAsync(
        string text,
        SocialLinkCard? linkCard = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Resolves a platform-specific handle into its stable account identifier.
    /// </summary>
    /// <param name="handle">The user handle to look up.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous request.</param>
    /// <returns>The resolved stable account identifier, or <see langword="null"/> when not found.</returns>
    Task<string?> ResolveAccountIdAsync(
        string handle,
        CancellationToken cancellationToken = default);
}
