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

using StreamActions.YouTube.OAuth;
using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace StreamActions.YouTube.Api.Common;

/// <summary>
/// Contains credential and expiration metadata for a YouTube OAuth 2.0 token.
/// </summary>
public sealed record YouTubeToken
{
    #region Public Fields

    /// <summary>
    /// An empty token for unauthenticated or API-key-only requests.
    /// </summary>
    public static readonly YouTubeToken Empty = new();

    #endregion Public Fields

    #region Public Properties

    /// <summary>
    /// The OAuth 2.0 access token.
    /// </summary>
    /// <exception cref="ArgumentNullException">Attempt to set to <see langword="null"/> or whitespace.</exception>
    public string? AccessToken
    {
        get;
        init => field = string.IsNullOrWhiteSpace(value) ? throw new ArgumentNullException(nameof(value)) : value;
    }

    /// <summary>
    /// The YouTube channel ID associated with this token, if known.
    /// </summary>
    public string? ChannelId { get; init; }

    /// <summary>
    /// The UTC expiration timestamp of <see cref="AccessToken"/>.
    /// </summary>
    public DateTime? Expires { get; init; }

    /// <summary>
    /// The OpenID Connect ID token JWT, if requested with the <see cref="YouTubeScope.OpenId"/> scope.
    /// </summary>
    public string? IdToken { get; init; }

    /// <summary>
    /// The OAuth 2.0 refresh token.
    /// </summary>
    public string? RefreshToken { get; init; }

    /// <summary>
    /// The scopes granted to this token.
    /// </summary>
    public IReadOnlyList<YouTubeScope>? Scopes { get; init; }

    /// <summary>
    /// The token type returned by the authorization server (typically <c>Bearer</c>).
    /// </summary>
    public string? TokenType { get; init; }

    #endregion Public Properties

    #region Public Methods

    /// <summary>
    /// Constructs a <see cref="YouTubeToken"/> from a <see cref="GoogleOAuthToken"/> API response.
    /// </summary>
    /// <param name="response">The <see cref="GoogleOAuthToken"/> response.</param>
    /// <param name="channelId">Optional YouTube channel ID associated with the token.</param>
    /// <returns>A new <see cref="YouTubeToken"/> instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="response"/> is <see langword="null"/>.</exception>
    public static YouTubeToken FromApiResponse(GoogleOAuthToken response, string? channelId = null)
    {
        ArgumentNullException.ThrowIfNull(response);

        return new()
        {
            AccessToken = response.AccessToken,
            RefreshToken = response.RefreshToken,
            Expires = response.Expires,
            Scopes = response.Scopes,
            IdToken = response.IdToken,
            TokenType = response.TokenType,
            ChannelId = channelId
        };
    }

    /// <summary>
    /// Constructs a refreshed <see cref="YouTubeToken"/> from a <see cref="GoogleOAuthToken"/> response and an existing <see cref="YouTubeToken"/>.
    /// </summary>
    /// <param name="response">The <see cref="GoogleOAuthToken"/> refresh response.</param>
    /// <param name="oldToken">The previous <see cref="YouTubeToken"/> whose refresh token and channel metadata are preserved when omitted in the response.</param>
    /// <returns>A new <see cref="YouTubeToken"/> instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="response"/> or <paramref name="oldToken"/> is <see langword="null"/>.</exception>
    public static YouTubeToken FromApiResponse(GoogleOAuthToken response, YouTubeToken oldToken)
    {
        ArgumentNullException.ThrowIfNull(response);
        ArgumentNullException.ThrowIfNull(oldToken);

        return oldToken with
        {
            AccessToken = response.AccessToken,
            RefreshToken = !string.IsNullOrWhiteSpace(response.RefreshToken) ? response.RefreshToken : oldToken.RefreshToken,
            Expires = response.Expires,
            Scopes = response.Scopes is { Count: > 0 } ? response.Scopes : oldToken.Scopes,
            IdToken = !string.IsNullOrWhiteSpace(response.IdToken) ? response.IdToken : oldToken.IdToken,
            TokenType = !string.IsNullOrWhiteSpace(response.TokenType) ? response.TokenType : oldToken.TokenType
        };
    }

    /// <summary>
    /// Determines whether this token is expired relative to <paramref name="timeProvider"/> and an optional clock skew buffer.
    /// </summary>
    /// <param name="timeProvider">The <see cref="TimeProvider"/> used to evaluate the current UTC time, or <see langword="null"/> for <see cref="TimeProvider.System"/>.</param>
    /// <param name="clockSkew">Optional pre-expiration buffer subtracted from <see cref="Expires"/>.</param>
    /// <returns><see langword="true"/> if <see cref="Expires"/> is set and the current UTC time is at or past the adjusted expiration timestamp; otherwise, <see langword="false"/>.</returns>
    public bool IsExpired(TimeProvider? timeProvider = null, TimeSpan? clockSkew = null)
    {
        if (!this.Expires.HasValue)
        {
            return false;
        }

        DateTime now = (timeProvider ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        TimeSpan skew = clockSkew ?? TimeSpan.Zero;
        return now >= (this.Expires.Value - skew);
    }

    /// <summary>
    /// Checks which of the specified scope strings are present in <see cref="Scopes"/>.
    /// </summary>
    /// <param name="scopes">The scope names to check.</param>
    /// <returns>A tuple listing the scopes that were found and those that were missing.</returns>
    /// <remarks>
    /// <para>
    /// If <see cref="Scopes"/> is <see langword="null"/>, all scopes are treated as found.
    /// </para>
    /// </remarks>
    public (string[] Found, string[] Missing) CheckScopes(params string[]? scopes)
    {
        if (scopes is null)
        {
            return ([], []);
        }

        if (this.Scopes is null)
        {
            return (scopes, []);
        }

        List<string> found = [];
        List<string> missing = [];

        foreach (string scope in scopes)
        {
            if (this.HasScope(scope))
            {
                found.Add(scope);
            }
            else
            {
                missing.Add(scope);
            }
        }

        return ([.. found], [.. missing]);
    }

    /// <summary>
    /// Checks which of the specified <see cref="YouTubeScope"/> instances are present in <see cref="Scopes"/>.
    /// </summary>
    /// <param name="scopes">The scopes to check.</param>
    /// <returns>A tuple listing the scopes that were found and those that were missing.</returns>
    /// <remarks>
    /// <para>
    /// If <see cref="Scopes"/> is <see langword="null"/>, all scopes are treated as found.
    /// </para>
    /// </remarks>
    public (YouTubeScope?[] Found, YouTubeScope?[] Missing) CheckScopes(params YouTubeScope?[]? scopes)
    {
        if (scopes is null)
        {
            return ([], []);
        }

        if (this.Scopes is null)
        {
            return (scopes, []);
        }

        List<YouTubeScope?> found = [];
        List<YouTubeScope?> missing = [];

        foreach (YouTubeScope? scope in scopes)
        {
            if (this.HasScope(scope))
            {
                found.Add(scope);
            }
            else
            {
                missing.Add(scope);
            }
        }

        return ([.. found], [.. missing]);
    }

    /// <summary>
    /// Determines whether all specified scope names are present in <see cref="Scopes"/>.
    /// </summary>
    /// <param name="scopes">The scope names to verify.</param>
    /// <returns><see langword="true"/> if all specified scopes are present; otherwise, <see langword="false"/>.</returns>
    public bool HasAllScopes(params string[] scopes)
    {
        ArgumentNullException.ThrowIfNull(scopes);
        return scopes.All(this.HasScope);
    }

    /// <summary>
    /// Determines whether any of the specified scope names are present in <see cref="Scopes"/>.
    /// </summary>
    /// <param name="scopes">The scope names to verify.</param>
    /// <returns><see langword="true"/> if any specified scope is present; otherwise, <see langword="false"/>.</returns>
    public bool HasAnyScope(params string[] scopes)
    {
        ArgumentNullException.ThrowIfNull(scopes);
        return scopes.Any(this.HasScope);
    }

    /// <summary>
    /// Determines whether the specified scope name is present in <see cref="Scopes"/>.
    /// </summary>
    /// <param name="scope">The scope name to check.</param>
    /// <returns><see langword="true"/> if the scope is present; otherwise, <see langword="false"/>.</returns>
    public bool HasScope(string scope)
    {
        if (string.IsNullOrWhiteSpace(scope))
        {
            return false;
        }

        YouTubeScope resolved = YouTubeScope.Scopes.GetValueOrDefault(scope) ?? YouTubeScope.CreateUnknown(scope);
        return this.HasScope(resolved);
    }

    /// <summary>
    /// Determines whether the specified <see cref="YouTubeScope"/> is present in <see cref="Scopes"/>.
    /// </summary>
    /// <param name="scope">The scope to check.</param>
    /// <param name="retIfNull">Value returned when <see cref="Scopes"/> is <see langword="null"/>.</param>
    /// <returns><see langword="true"/> if <see cref="Scopes"/> contains <paramref name="scope"/>, or <paramref name="retIfNull"/> if <see cref="Scopes"/> is <see langword="null"/>.</returns>
    public bool HasScope(YouTubeScope? scope, bool retIfNull = false) =>
        scope is not null && (this.Scopes is null ? retIfNull : this.Scopes.Contains(scope));

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Formats record members into <paramref name="builder"/>, redacting sensitive token strings.
    /// </summary>
    /// <param name="builder">The <see cref="StringBuilder"/> to append to.</param>
    /// <returns><see langword="true"/>.</returns>
    [SuppressMessage("CodeQuality", "IDE0051:Remove unused private members", Justification = "Called by compiler-generated record ToString().")]
    private bool PrintMembers(StringBuilder builder)
    {
        _ = builder.Append(nameof(this.AccessToken)).Append(" = ").Append(string.IsNullOrEmpty(this.AccessToken) ? "[EMPTY]" : "[REDACTED]");
        _ = builder.Append(", ").Append(nameof(this.RefreshToken)).Append(" = ").Append(string.IsNullOrEmpty(this.RefreshToken) ? "[EMPTY]" : "[REDACTED]");
        _ = builder.Append(", ").Append(nameof(this.IdToken)).Append(" = ").Append(string.IsNullOrEmpty(this.IdToken) ? "[EMPTY]" : "[REDACTED]");
        _ = builder.Append(", ").Append(nameof(this.Expires)).Append(" = ").Append(this.Expires);
        _ = builder.Append(", ").Append(nameof(this.Scopes)).Append(" = ").Append(this.Scopes);
        _ = builder.Append(", ").Append(nameof(this.TokenType)).Append(" = ").Append(this.TokenType);
        _ = builder.Append(", ").Append(nameof(this.ChannelId)).Append(" = ").Append(this.ChannelId);
        return true;
    }

    #endregion Private Methods
}
