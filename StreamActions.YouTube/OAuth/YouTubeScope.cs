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

using StreamActions.Common.Attributes;
using System.Collections.Frozen;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace StreamActions.YouTube.OAuth;

/// <summary>
/// Represents a YouTube or Google OpenID Connect OAuth 2.0 scope.
/// </summary>
[DocParser("YouTube API Authentication and Scopes", 281, "https://developers.google.com/youtube/data/guides/authentication", "youtube/YouTubeScopesParser")]
[JsonConverter(typeof(YouTubeScopeJsonConverter))]
public sealed record YouTubeScope
{
    #region Private Fields

    /// <summary>
    /// Backing dictionary populated during static field initialization for <see cref="Scopes"/>.
    /// </summary>
    private static Dictionary<string, YouTubeScope>? _scopes;

    #endregion Private Fields

    #region Public Scopes

    /// <summary>
    /// Manage your YouTube account.
    /// </summary>
    /// <value>https://www.googleapis.com/auth/youtube</value>
    public static readonly YouTubeScope YouTube = new("https://www.googleapis.com/auth/youtube", "Manage your YouTube account.");

    /// <summary>
    /// View your YouTube account.
    /// </summary>
    /// <value>https://www.googleapis.com/auth/youtube.readonly</value>
    public static readonly YouTubeScope YouTubeReadonly = new("https://www.googleapis.com/auth/youtube.readonly", "View your YouTube account.");

    /// <summary>
    /// See, edit, and permanently delete your YouTube videos, ratings, comments, and captions.
    /// </summary>
    /// <value>https://www.googleapis.com/auth/youtube.force-ssl</value>
    public static readonly YouTubeScope YouTubeForceSsl = new("https://www.googleapis.com/auth/youtube.force-ssl", "See, edit, and permanently delete your YouTube videos, ratings, comments, and captions.");

    /// <summary>
    /// Manage your YouTube videos.
    /// </summary>
    /// <value>https://www.googleapis.com/auth/youtube.upload</value>
    public static readonly YouTubeScope YouTubeUpload = new("https://www.googleapis.com/auth/youtube.upload", "Manage your YouTube videos.");

    /// <summary>
    /// See a list of your current active channel members, their current level, and when they became a member.
    /// </summary>
    /// <value>https://www.googleapis.com/auth/youtube.channel-memberships.creator</value>
    public static readonly YouTubeScope YouTubeChannelMembershipsCreator = new("https://www.googleapis.com/auth/youtube.channel-memberships.creator", "See a list of your current active channel members, their current level, and when they became a member.");

    /// <summary>
    /// View and manage your assets and associated content on YouTube.
    /// </summary>
    /// <value>https://www.googleapis.com/auth/youtubepartner</value>
    public static readonly YouTubeScope YouTubePartner = new("https://www.googleapis.com/auth/youtubepartner", "View and manage your assets and associated content on YouTube.");

    /// <summary>
    /// View private information of your YouTube channel relevant during the audit process with a YouTube partner.
    /// </summary>
    /// <value>https://www.googleapis.com/auth/youtubepartner-channel-audit</value>
    public static readonly YouTubeScope YouTubePartnerChannelAudit = new("https://www.googleapis.com/auth/youtubepartner-channel-audit", "View private information of your YouTube channel relevant during the audit process with a YouTube partner.");

    /// <summary>
    /// OpenID Connect authentication scope.
    /// </summary>
    /// <value>openid</value>
    public static readonly YouTubeScope OpenId = new("openid", "OpenID Connect authentication scope.");

    /// <summary>
    /// View your basic profile info.
    /// </summary>
    /// <value>profile</value>
    public static readonly YouTubeScope Profile = new("profile", "View your basic profile info.");

    /// <summary>
    /// View your email address.
    /// </summary>
    /// <value>email</value>
    public static readonly YouTubeScope Email = new("email", "View your email address.");

    #endregion Public Scopes

    #region Private Constructors

    /// <summary>
    /// Initializes a known <see cref="YouTubeScope"/> and registers it in <see cref="Scopes"/>.
    /// </summary>
    /// <param name="name">The scope identifier string used in OAuth requests and responses.</param>
    /// <param name="description">The description of the permissions granted by the scope.</param>
    private YouTubeScope(string name, string description)
    {
        this.Name = name;
        this.Description = description;

        _scopes ??= [];
        _scopes[name] = this;
    }

    /// <summary>
    /// Initializes an unrecognized <see cref="YouTubeScope"/> without registering it in <see cref="Scopes"/>.
    /// </summary>
    /// <param name="name">The unknown scope name.</param>
    private YouTubeScope(string name) => this.Name = name;

    #endregion Private Constructors

    #region Public Properties

    /// <summary>
    /// The description of the permissions provided by the scope.
    /// </summary>
    public string? Description { get; init; }

    /// <summary>
    /// The name of the scope, which is included in OAuth responses.
    /// </summary>
    public string? Name { get; init; }

    /// <summary>
    /// A <see cref="IReadOnlyDictionary{TKey, TValue}"/> mapping <see cref="Name"/> to a <see cref="YouTubeScope"/> object.
    /// </summary>
    public static IReadOnlyDictionary<string, YouTubeScope> Scopes => ScopeCache.FrozenScopes;

    #endregion Public Properties

    #region Internal Methods

    /// <summary>
    /// Creates a <see cref="YouTubeScope"/> instance for an unrecognized scope name without adding it to <see cref="Scopes"/>.
    /// </summary>
    /// <param name="name">The scope name.</param>
    /// <returns>A <see cref="YouTubeScope"/> representing <paramref name="name"/>.</returns>
    internal static YouTubeScope CreateUnknown(string name) => new(name);

    #endregion Internal Methods

    #region Private Nested Types

    /// <summary>
    /// Lazily initializes and caches the frozen dictionary of known <see cref="YouTubeScope"/> instances.
    /// </summary>
    private static class ScopeCache
    {
        /// <summary>
        /// Gets the cached <see cref="FrozenDictionary{TKey, TValue}"/> mapping scope names to <see cref="YouTubeScope"/> instances.
        /// </summary>
        internal static FrozenDictionary<string, YouTubeScope> FrozenScopes { get; } = BuildFrozenScopes();

        /// <summary>
        /// Ensures the <see cref="YouTubeScope"/> static constructor has executed and freezes the registered scopes.
        /// </summary>
        /// <returns>A <see cref="FrozenDictionary{TKey, TValue}"/> of all known scopes.</returns>
        private static FrozenDictionary<string, YouTubeScope> BuildFrozenScopes()
        {
            RuntimeHelpers.RunClassConstructor(typeof(YouTubeScope).TypeHandle);
            return (_scopes ?? []).ToFrozenDictionary(StringComparer.Ordinal);
        }
    }

    #endregion Private Nested Types
}
