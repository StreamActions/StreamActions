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

using StreamActions.Discord.Rest;
using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace StreamActions.Discord.OAuth;

/// <summary>
/// Represents stored credential and expiration metadata for a Discord Bot or OAuth2 Bearer token.
/// </summary>
public sealed record DiscordToken
{
    #region Public Properties

    /// <summary>
    /// Gets the Discord bot or OAuth2 access token.
    /// </summary>
    public string? AccessToken { get; init; }

    /// <summary>
    /// Gets the authorization scheme (<see cref="DiscordAuthTypes.Bot"/> or <see cref="DiscordAuthTypes.Bearer"/>).
    /// </summary>
    public DiscordAuthTypes? AuthType { get; init; }

    /// <summary>
    /// Gets the UTC expiration timestamp for OAuth2 bearer tokens, if applicable.
    /// </summary>
    public DateTimeOffset? ExpiresAtUtc { get; init; }

    /// <summary>
    /// Gets the OAuth2 refresh token, if issued.
    /// </summary>
    public string? RefreshToken { get; init; }

    /// <summary>
    /// Gets the granted OAuth2 scopes.
    /// </summary>
    public IReadOnlyList<string>? Scopes { get; init; }

    /// <summary>
    /// Gets the token type string reported by Discord (for example, <c>Bearer</c> or <c>Bot</c>).
    /// </summary>
    public string? TokenType { get; init; }

    #endregion Public Properties

    #region Public Methods

    /// <summary>
    /// Creates a <see cref="DiscordToken"/> from an OAuth2 token endpoint response.
    /// </summary>
    /// <param name="response">The <see cref="DiscordOAuthTokenResponse"/> returned by Discord.</param>
    /// <param name="timeProvider">Optional <see cref="TimeProvider"/> used to compute <see cref="ExpiresAtUtc"/>.</param>
    /// <returns>A new <see cref="DiscordToken"/> instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="response"/> is <see langword="null"/>.</exception>
    public static DiscordToken FromOAuthResponse(DiscordOAuthTokenResponse response, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(response);

        TimeProvider clock = timeProvider ?? TimeProvider.System;
        DateTimeOffset? expiresAt = response.ExpiresInSeconds.HasValue
            ? clock.GetUtcNow().AddSeconds(response.ExpiresInSeconds.Value)
            : null;

        string[]? scopes = string.IsNullOrWhiteSpace(response.Scope)
            ? null
            : response.Scope.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        return new DiscordToken
        {
            AccessToken = response.AccessToken,
            RefreshToken = response.RefreshToken,
            TokenType = response.TokenType,
            AuthType = DiscordAuthTypes.Bearer,
            ExpiresAtUtc = expiresAt,
            Scopes = scopes
        };
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Formats record members into <paramref name="builder"/>, redacting sensitive token secrets.
    /// </summary>
    /// <param name="builder">The <see cref="StringBuilder"/> to append to.</param>
    /// <returns><see langword="true"/>.</returns>
    [SuppressMessage("CodeQuality", "IDE0051:Remove unused private members", Justification = "Called by compiler-generated record ToString().")]
    private bool PrintMembers(StringBuilder builder)
    {
        _ = builder.Append(nameof(this.AccessToken)).Append(" = ").Append(string.IsNullOrEmpty(this.AccessToken) ? "[EMPTY]" : "[REDACTED]");
        _ = builder.Append(", ").Append(nameof(this.RefreshToken)).Append(" = ").Append(string.IsNullOrEmpty(this.RefreshToken) ? "[EMPTY]" : "[REDACTED]");
        _ = builder.Append(", ").Append(nameof(this.AuthType)).Append(" = ").Append(this.AuthType);
        _ = builder.Append(", ").Append(nameof(this.TokenType)).Append(" = ").Append(this.TokenType);
        _ = builder.Append(", ").Append(nameof(this.ExpiresAtUtc)).Append(" = ").Append(this.ExpiresAtUtc);
        _ = builder.Append(", ").Append(nameof(this.Scopes)).Append(" = ").Append(this.Scopes is null ? "null" : string.Join(' ', this.Scopes));
        return true;
    }

    #endregion Private Methods
}
