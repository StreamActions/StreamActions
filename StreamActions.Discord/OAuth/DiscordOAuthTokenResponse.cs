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

using StreamActions.Common.Net;
using StreamActions.Discord.Models;
using System.Text;
using System.Text.Json.Serialization;

namespace StreamActions.Discord.OAuth;

/// <summary>
/// Represents the JSON payload returned by Discord's OAuth2 token exchange and refresh endpoints.
/// </summary>
public sealed record DiscordOAuthTokenResponse : JsonApiResponse
{
    #region Public Properties

    /// <summary>
    /// Gets the OAuth2 bearer access token.
    /// </summary>
    [JsonPropertyName("access_token")]
    public string? AccessToken { get; init; }

    /// <summary>
    /// Gets the human-readable OAuth2 error description when a request fails.
    /// </summary>
    [JsonPropertyName("error_description")]
    public string? ErrorDescription { get; init; }

    /// <summary>
    /// Gets the access token lifetime in seconds.
    /// </summary>
    [JsonPropertyName("expires_in")]
    public int? ExpiresInSeconds { get; init; }

    /// <summary>
    /// Gets the authorized guild when the <c>bot</c> scope was included.
    /// </summary>
    [JsonPropertyName("guild")]
    public DiscordGuild? Guild { get; init; }

    /// <summary>
    /// Gets the OAuth2 refresh token.
    /// </summary>
    [JsonPropertyName("refresh_token")]
    public string? RefreshToken { get; init; }

    /// <summary>
    /// Gets the space-delimited list of granted OAuth2 scopes.
    /// </summary>
    [JsonPropertyName("scope")]
    public string? Scope { get; init; }

    /// <summary>
    /// Gets the OAuth2 token type (typically <c>Bearer</c>).
    /// </summary>
    [JsonPropertyName("token_type")]
    public string? TokenType { get; init; }

    /// <summary>
    /// Gets the created incoming webhook when the <c>webhook.incoming</c> scope was authorized.
    /// </summary>
    [JsonPropertyName("webhook")]
    public DiscordWebhook? Webhook { get; init; }

    #endregion Public Properties

    #region Protected Methods

    /// <summary>
    /// Formats record members into <paramref name="builder"/>, redacting sensitive OAuth tokens.
    /// </summary>
    /// <param name="builder">The <see cref="StringBuilder"/> to append to.</param>
    /// <returns><see langword="true"/>.</returns>
    protected override bool PrintMembers(StringBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        _ = builder.Append(nameof(this.Status)).Append(" = ").Append(this.Status);
        _ = builder.Append(", ").Append(nameof(this.TokenType)).Append(" = ").Append(this.TokenType);
        _ = builder.Append(", ").Append(nameof(this.ExpiresInSeconds)).Append(" = ").Append(this.ExpiresInSeconds);
        _ = builder.Append(", ").Append(nameof(this.Scope)).Append(" = ").Append(this.Scope);
        _ = builder.Append(", ").Append(nameof(this.AccessToken)).Append(" = ").Append(string.IsNullOrEmpty(this.AccessToken) ? "[EMPTY]" : "[REDACTED]");
        _ = builder.Append(", ").Append(nameof(this.RefreshToken)).Append(" = ").Append(string.IsNullOrEmpty(this.RefreshToken) ? "[EMPTY]" : "[REDACTED]");
        return true;
    }

    #endregion Protected Methods
}
