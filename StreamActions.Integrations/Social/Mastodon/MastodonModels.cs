/*
 * This file is part of StreamActions.
 * Copyright © 2019-2027 StreamActions Team (streamactions.github.io)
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

using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Text.Json.Serialization;

namespace StreamActions.Integrations.Social.Mastodon;

/// <summary>
/// Identifies the supported visibility levels for Mastodon statuses.
/// </summary>
public enum MastodonVisibilities
{
    /// <summary>
    /// Visible to everyone and eligible for public timelines.
    /// </summary>
    Public = 0,

    /// <summary>
    /// Visible to everyone via direct link or profile, omitted from public timelines.
    /// </summary>
    Unlisted = 1,

    /// <summary>
    /// Visible to followers only; never exposed by public social polling.
    /// </summary>
    Private = 2,

    /// <summary>
    /// Direct message visible only to mentioned accounts; never exposed by public social polling.
    /// </summary>
    Direct = 3
}

/// <summary>
/// Represents a parsed snapshot of Mastodon HTTP rate-limit headers (default window: 300 requests per 5 minutes).
/// </summary>
/// <param name="Limit">The maximum number of requests allowed in the current window, if reported.</param>
/// <param name="Remaining">The number of requests remaining in the current window, if reported.</param>
/// <param name="ResetAtUtc">The UTC timestamp when the rate-limit window resets, if reported.</param>
public sealed record MastodonRateLimitInfo(
    int? Limit,
    int? Remaining,
    DateTimeOffset? ResetAtUtc);

/// <summary>
/// Wraps a deserialized Mastodon API response together with its HTTP status code and rate-limit snapshot.
/// </summary>
/// <typeparam name="T">The deserialized payload type.</typeparam>
/// <param name="Data">The deserialized response payload.</param>
/// <param name="StatusCode">The HTTP status code returned by the Mastodon instance.</param>
/// <param name="RateLimit">The parsed <see cref="MastodonRateLimitInfo"/> snapshot from the response headers.</param>
public sealed record MastodonApiResponse<T>(
    T Data,
    HttpStatusCode StatusCode,
    MastodonRateLimitInfo RateLimit);

/// <summary>
/// Represents OAuth 2.0 authorization server metadata returned by <c>GET /.well-known/oauth-authorization-server</c>.
/// </summary>
public sealed record MastodonOAuthMetadata
{
    /// <summary>
    /// Gets the authorization server issuer URI.
    /// </summary>
    [JsonPropertyName("issuer")]
    public Uri? Issuer { get; init; }

    /// <summary>
    /// Gets the OAuth authorization endpoint URI.
    /// </summary>
    [JsonPropertyName("authorization_endpoint")]
    public Uri? AuthorizationEndpoint { get; init; }

    /// <summary>
    /// Gets the OAuth token endpoint URI.
    /// </summary>
    [JsonPropertyName("token_endpoint")]
    public Uri? TokenEndpoint { get; init; }

    /// <summary>
    /// Gets the OAuth token revocation endpoint URI.
    /// </summary>
    [JsonPropertyName("revocation_endpoint")]
    public Uri? RevocationEndpoint { get; init; }

    /// <summary>
    /// Gets the list of OAuth scopes advertised by the instance.
    /// </summary>
    [JsonPropertyName("scopes_supported")]
    public IReadOnlyList<string>? ScopesSupported { get; init; }
}

/// <summary>
/// Represents parameters sent to <c>POST /api/v1/apps</c> for dynamic Mastodon OAuth application registration.
/// </summary>
public sealed record MastodonAppRegistrationRequest
{
    /// <summary>
    /// Gets the human-readable application name displayed to users during authorization.
    /// </summary>
    [JsonPropertyName("client_name")]
    public string? ClientName { get; init; }

    /// <summary>
    /// Gets the registered redirect URI or newline-delimited list of redirect URIs.
    /// </summary>
    [JsonPropertyName("redirect_uris")]
    public string? RedirectUris { get; init; }

    /// <summary>
    /// Gets the space-delimited OAuth scopes requested for the application.
    /// </summary>
    [JsonPropertyName("scopes")]
    public string? Scopes { get; init; }

    /// <summary>
    /// Gets the optional application website URI.
    /// </summary>
    [JsonPropertyName("website")]
    public Uri? Website { get; init; }
}

/// <summary>
/// Represents the OAuth application credentials returned by <c>POST /api/v1/apps</c>.
/// </summary>
public sealed record MastodonAppRegistration
{
    /// <summary>
    /// Gets the Mastodon-assigned application identifier.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>
    /// Gets the registered application name.
    /// </summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    /// <summary>
    /// Gets the OAuth client identifier.
    /// </summary>
    [JsonPropertyName("client_id")]
    public string? ClientId { get; init; }

    /// <summary>
    /// Gets the OAuth client secret.
    /// </summary>
    [JsonPropertyName("client_secret")]
    public string? ClientSecret { get; init; }

    /// <summary>
    /// Gets the optional registered website URI.
    /// </summary>
    [JsonPropertyName("website")]
    public Uri? Website { get; init; }

    /// <summary>
    /// Gets the registered redirect URI.
    /// </summary>
    [JsonPropertyName("redirect_uri")]
    [SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "Mastodon returns redirect_uri values such as urn:ietf:wg:oauth:2.0:oob or newline-separated URIs.")]
    public string? RedirectUri { get; init; }
}

/// <summary>
/// Represents instance metadata returned by <c>GET /api/v2/instance</c>.
/// </summary>
public sealed record MastodonInstanceInfo
{
    /// <summary>
    /// Gets the canonical domain name of the instance.
    /// </summary>
    [JsonPropertyName("domain")]
    public string? Domain { get; init; }

    /// <summary>
    /// Gets the display title of the instance.
    /// </summary>
    [JsonPropertyName("title")]
    public string? Title { get; init; }

    /// <summary>
    /// Gets the Mastodon server version string.
    /// </summary>
    [JsonPropertyName("version")]
    public string? Version { get; init; }

    /// <summary>
    /// Gets the nested instance configuration limits.
    /// </summary>
    [JsonPropertyName("configuration")]
    public MastodonInstanceConfiguration? Configuration { get; init; }
}

/// <summary>
/// Represents the <c>configuration</c> section of a Mastodon <c>/api/v2/instance</c> response.
/// </summary>
public sealed record MastodonInstanceConfiguration
{
    /// <summary>
    /// Gets the status posting limits advertised by the instance.
    /// </summary>
    [JsonPropertyName("statuses")]
    public MastodonStatusesConfiguration? Statuses { get; init; }
}

/// <summary>
/// Represents the <c>configuration.statuses</c> limits advertised by a Mastodon instance.
/// </summary>
public sealed record MastodonStatusesConfiguration
{
    /// <summary>
    /// Gets the maximum number of characters permitted in a single status (defaults to <c>500</c>).
    /// </summary>
    [JsonPropertyName("max_characters")]
    public int? MaxCharacters { get; init; }

    /// <summary>
    /// Gets the maximum number of media attachments permitted per status.
    /// </summary>
    [JsonPropertyName("max_media_attachments")]
    public int? MaxMediaAttachments { get; init; }
}

/// <summary>
/// Represents a media attachment object returned by Mastodon media and status endpoints.
/// </summary>
public sealed record MastodonMediaAttachment
{
    /// <summary>
    /// Gets the attachment identifier.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>
    /// Gets the attachment type (for example, <c>image</c>, <c>gifv</c>, or <c>video</c>).
    /// </summary>
    [JsonPropertyName("type")]
    public string? Type { get; init; }

    /// <summary>
    /// Gets the full media URI once processing finishes.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This value may be <see langword="null"/> when <c>POST /api/v2/media</c> returns <c>202 Accepted</c> and processing is still in progress.
    /// </para>
    /// </remarks>
    [JsonPropertyName("url")]
    public Uri? Url { get; init; }

    /// <summary>
    /// Gets the preview thumbnail URI, if available.
    /// </summary>
    [JsonPropertyName("preview_url")]
    public Uri? PreviewUrl { get; init; }

    /// <summary>
    /// Gets the alt-text description associated with the attachment.
    /// </summary>
    [JsonPropertyName("description")]
    public string? Description { get; init; }
}

/// <summary>
/// Represents the outcome of uploading media via <c>POST /api/v2/media</c>.
/// </summary>
/// <param name="Attachment">The returned media attachment metadata.</param>
/// <param name="IsProcessing">Whether the server returned <c>202 Accepted</c> and is still processing the upload asynchronously.</param>
/// <param name="RateLimit">The parsed rate-limit snapshot from the upload response.</param>
public sealed record MastodonMediaUploadResult(
    MastodonMediaAttachment? Attachment,
    bool IsProcessing,
    MastodonRateLimitInfo RateLimit);

/// <summary>
/// Represents a Mastodon account object returned by lookup, status, notification, and reblog endpoints.
/// </summary>
public sealed record MastodonAccount
{
    /// <summary>
    /// Gets the numeric string account identifier.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>
    /// Gets the account username without the instance domain.
    /// </summary>
    [JsonPropertyName("username")]
    public string? Username { get; init; }

    /// <summary>
    /// Gets the WebFinger account handle (<c>username</c> for local accounts or <c>user@domain</c> for remote accounts).
    /// </summary>
    [JsonPropertyName("acct")]
    public string? Acct { get; init; }

    /// <summary>
    /// Gets the account display name.
    /// </summary>
    [JsonPropertyName("display_name")]
    public string? DisplayName { get; init; }

    /// <summary>
    /// Gets the web profile URI for the account.
    /// </summary>
    [JsonPropertyName("url")]
    public Uri? Url { get; init; }
}

/// <summary>
/// Represents a Mastodon status object returned by timeline, notification, and publish endpoints.
/// </summary>
public sealed record MastodonStatus
{
    /// <summary>
    /// Gets the status identifier.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>
    /// Gets the ActivityPub URI identifying the status.
    /// </summary>
    [JsonPropertyName("uri")]
    public Uri? Uri { get; init; }

    /// <summary>
    /// Gets the web URI where the status can be viewed.
    /// </summary>
    [JsonPropertyName("url")]
    public Uri? Url { get; init; }

    /// <summary>
    /// Gets the UTC creation timestamp of the status.
    /// </summary>
    [JsonPropertyName("created_at")]
    public DateTimeOffset? CreatedAt { get; init; }

    /// <summary>
    /// Gets the UTC timestamp of the most recent edit, or <see langword="null"/> if the status has never been edited.
    /// </summary>
    [JsonPropertyName("edited_at")]
    public DateTimeOffset? EditedAt { get; init; }

    /// <summary>
    /// Gets the visibility string (<c>public</c>, <c>unlisted</c>, <c>private</c>, or <c>direct</c>).
    /// </summary>
    [JsonPropertyName("visibility")]
    public string? Visibility { get; init; }

    /// <summary>
    /// Gets a value indicating whether the status is marked as sensitive.
    /// </summary>
    [JsonPropertyName("sensitive")]
    public bool? Sensitive { get; init; }

    /// <summary>
    /// Gets the optional content warning or spoiler text.
    /// </summary>
    [JsonPropertyName("spoiler_text")]
    public string? SpoilerText { get; init; }

    /// <summary>
    /// Gets the HTML-formatted body content of the status.
    /// </summary>
    [JsonPropertyName("content")]
    public string? Content { get; init; }

    /// <summary>
    /// Gets the author account details.
    /// </summary>
    [JsonPropertyName("account")]
    public MastodonAccount? Account { get; init; }

    /// <summary>
    /// Gets the boosted status when this status is a reblog.
    /// </summary>
    [JsonPropertyName("reblog")]
    public MastodonStatus? Reblog { get; init; }

    /// <summary>
    /// Gets the identifier of the parent status when this status is a reply.
    /// </summary>
    [JsonPropertyName("in_reply_to_id")]
    public string? InReplyToId { get; init; }

    /// <summary>
    /// Gets the media attachments associated with the status.
    /// </summary>
    [JsonPropertyName("media_attachments")]
    public IReadOnlyList<MastodonMediaAttachment>? MediaAttachments { get; init; }
}

/// <summary>
/// Represents a Mastodon notification object returned by <c>GET /api/v1/notifications</c>.
/// </summary>
public sealed record MastodonNotification
{
    /// <summary>
    /// Gets the notification identifier.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>
    /// Gets the notification type (for example, <c>mention</c>, <c>reblog</c>, or <c>quote</c>).
    /// </summary>
    [JsonPropertyName("type")]
    public string? Type { get; init; }

    /// <summary>
    /// Gets the UTC timestamp when the notification was created.
    /// </summary>
    [JsonPropertyName("created_at")]
    public DateTimeOffset? CreatedAt { get; init; }

    /// <summary>
    /// Gets the account that triggered the notification.
    /// </summary>
    [JsonPropertyName("account")]
    public MastodonAccount? Account { get; init; }

    /// <summary>
    /// Gets the associated status object, if applicable.
    /// </summary>
    [JsonPropertyName("status")]
    public MastodonStatus? Status { get; init; }
}

/// <summary>
/// Represents parameters for publishing a new status via <c>POST /api/v1/statuses</c>.
/// </summary>
public sealed record MastodonCreateStatusRequest
{
    /// <summary>
    /// Gets the plain-text status body to publish.
    /// </summary>
    public string? Status { get; init; }

    /// <summary>
    /// Gets the target visibility (<c>public</c>, <c>unlisted</c>, <c>private</c>, or <c>direct</c>).
    /// </summary>
    public string? Visibility { get; init; }

    /// <summary>
    /// Gets the optional content warning or spoiler text.
    /// </summary>
    public string? SpoilerText { get; init; }

    /// <summary>
    /// Gets a value indicating whether attached media or content should be flagged sensitive.
    /// </summary>
    public bool? Sensitive { get; init; }

    /// <summary>
    /// Gets optional uploaded media attachment identifiers.
    /// </summary>
    public IReadOnlyList<string>? MediaIds { get; init; }

    /// <summary>
    /// Gets an optional idempotency key sent in the <c>Idempotency-Key</c> header.
    /// </summary>
    public string? IdempotencyKey { get; init; }

    /// <summary>
    /// Gets the optional ISO-639-1 language code for the status.
    /// </summary>
    public string? Language { get; init; }

    /// <summary>
    /// Gets the optional parent status identifier when replying.
    /// </summary>
    public string? InReplyToId { get; init; }
}

/// <summary>
/// Represents configuration options for <see cref="MastodonSocialPlatform"/>.
/// </summary>
public sealed record MastodonPlatformOptions
{
    /// <summary>
    /// Gets the HTTPS base URI of the Mastodon instance.
    /// </summary>
    public Uri? InstanceUri { get; init; }

    /// <summary>
    /// Gets the OAuth bearer access token for the connected account.
    /// </summary>
    public string? AccessToken { get; init; }

    /// <summary>
    /// Gets the Mastodon account identifier of the connected user.
    /// </summary>
    public string? AccountId { get; init; }

    /// <summary>
    /// Gets the Mastodon handle (username or WebFinger address) of the connected user.
    /// </summary>
    public string? AccountHandle { get; init; }

    /// <summary>
    /// Gets an optional override for the instance maximum status character limit.
    /// </summary>
    public int? MaxCharacters { get; init; }

    /// <summary>
    /// Gets the default visibility used when publishing statuses (defaults to <c>public</c>).
    /// </summary>
    public string? DefaultVisibility { get; init; }

    /// <summary>
    /// Gets an optional hint indicating whether the instance supports the <c>quote</c> notification type.
    /// </summary>
    public bool? QuoteNotificationsSupported { get; init; }
}
