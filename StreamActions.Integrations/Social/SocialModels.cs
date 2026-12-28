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
/// Identifies the category of social activity requested during a polling pass.
/// </summary>
public enum SocialPollType
{
    /// <summary>
    /// Posts authored by the connected account.
    /// </summary>
    Posts = 0,

    /// <summary>
    /// Mentions or notifications directed at the connected account.
    /// </summary>
    Mentions = 1,

    /// <summary>
    /// Reposts, boosts, or shares of the connected account's content.
    /// </summary>
    Reposts = 2
}

/// <summary>
/// Identifies the normalized kind of social item returned by an <see cref="ISocialPlatform"/> implementation.
/// </summary>
public enum SocialItemType
{
    /// <summary>
    /// A standard authored post.
    /// </summary>
    Post = 0,

    /// <summary>
    /// A repost, boost, or share of another post.
    /// </summary>
    Repost = 1,

    /// <summary>
    /// A post mentioning the connected account.
    /// </summary>
    Mention = 2,

    /// <summary>
    /// A reply to another post.
    /// </summary>
    Reply = 3,

    /// <summary>
    /// A quote post embedding another post.
    /// </summary>
    Quote = 4
}

/// <summary>
/// Represents an optional rich link preview card attached to an outgoing or incoming social post.
/// </summary>
public sealed record SocialLinkCard
{
    /// <summary>
    /// Gets the destination link URI.
    /// </summary>
    public Uri? Url { get; init; }

    /// <summary>
    /// Gets the card title text.
    /// </summary>
    public string? Title { get; init; }

    /// <summary>
    /// Gets the card summary description.
    /// </summary>
    public string? Description { get; init; }

    /// <summary>
    /// Gets the optional thumbnail preview image URI.
    /// </summary>
    public Uri? ThumbnailUrl { get; init; }
}

/// <summary>
/// Represents a single normalized item fetched from a social media platform.
/// </summary>
public sealed record SocialItem
{
    /// <summary>
    /// Gets the platform-specific unique identifier of the item.
    /// </summary>
    public string? Id { get; init; }

    /// <summary>
    /// Gets the canonical integration provider identifier.
    /// </summary>
    public string? ProviderId { get; init; }

    /// <summary>
    /// Gets the normalized classification of the social item.
    /// </summary>
    public SocialItemType? ItemType { get; init; }

    /// <summary>
    /// Gets the platform-specific identifier of the item's author.
    /// </summary>
    public string? AuthorId { get; init; }

    /// <summary>
    /// Gets the author's handle or username.
    /// </summary>
    public string? AuthorHandle { get; init; }

    /// <summary>
    /// Gets the author's human-readable display name.
    /// </summary>
    public string? AuthorDisplayName { get; init; }

    /// <summary>
    /// Gets the plain-text body content of the item.
    /// </summary>
    public string? Text { get; init; }

    /// <summary>
    /// Gets the canonical web URI for viewing the item.
    /// </summary>
    public Uri? Url { get; init; }

    /// <summary>
    /// Gets the UTC publication timestamp of the item.
    /// </summary>
    public DateTimeOffset? PublishedAt { get; init; }

    /// <summary>
    /// Gets the identifier of the referenced parent or reposted item, when applicable.
    /// </summary>
    public string? ParentItemId { get; init; }

    /// <summary>
    /// Gets the optional link preview card attached to the item.
    /// </summary>
    public SocialLinkCard? LinkCard { get; init; }

    /// <summary>
    /// Gets the optional list of attached media URIs.
    /// </summary>
    public IReadOnlyList<Uri>? MediaUrls { get; init; }
}

/// <summary>
/// Represents the outcome of polling a single <see cref="SocialPollType"/> feed on an <see cref="ISocialPlatform"/>.
/// </summary>
public sealed record SocialFetchResult
{
    /// <summary>
    /// Gets the fetched social items for this page.
    /// </summary>
    public IReadOnlyList<SocialItem>? Items { get; init; }

    /// <summary>
    /// Gets the opaque pagination cursor to pass on the next fetch request, if available.
    /// </summary>
    public string? NextCursor { get; init; }

    /// <summary>
    /// Gets a value indicating whether the fetch succeeded.
    /// </summary>
    public bool Succeeded { get; init; }

    /// <summary>
    /// Gets the error description when <see cref="Succeeded"/> is <see langword="false"/>.
    /// </summary>
    public string? ErrorMessage { get; init; }
}

/// <summary>
/// Represents the outcome of publishing a post on an <see cref="ISocialPlatform"/>.
/// </summary>
public sealed record SocialPostResult
{
    /// <summary>
    /// Gets a value indicating whether the post was published successfully.
    /// </summary>
    public bool Succeeded { get; init; }

    /// <summary>
    /// Gets the platform-specific identifier of the newly created post when <see cref="Succeeded"/> is <see langword="true"/>.
    /// </summary>
    public string? PostId { get; init; }

    /// <summary>
    /// Gets the canonical web URI of the newly created post when available.
    /// </summary>
    public Uri? PostUrl { get; init; }

    /// <summary>
    /// Gets the error description when <see cref="Succeeded"/> is <see langword="false"/>.
    /// </summary>
    public string? ErrorMessage { get; init; }
}
