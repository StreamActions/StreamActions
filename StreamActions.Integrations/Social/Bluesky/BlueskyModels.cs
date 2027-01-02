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
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StreamActions.Integrations.Social.Bluesky;

/// <summary>
/// Represents an ATProto OAuth 2.1 <c>client-metadata.json</c> document.
/// </summary>
public sealed record BlueskyOAuthClientMetadata
{
    /// <summary>
    /// Gets the HTTPS URL identifying the OAuth client metadata document itself.
    /// </summary>
    [JsonPropertyName("client_id")]
    public Uri? ClientId { get; init; }

    /// <summary>
    /// Gets the human-readable client name.
    /// </summary>
    [JsonPropertyName("client_name")]
    public string? ClientName { get; init; }

    /// <summary>
    /// Gets the public homepage URI for the client application.
    /// </summary>
    [JsonPropertyName("client_uri")]
    public Uri? ClientUri { get; init; }

    /// <summary>
    /// Gets the registered redirect URIs permitted for authorization responses.
    /// </summary>
    [JsonPropertyName("redirect_uris")]
    public IReadOnlyList<Uri>? RedirectUris { get; init; }

    /// <summary>
    /// Gets the space-delimited OAuth scopes requested by the client.
    /// </summary>
    [JsonPropertyName("scope")]
    public string? Scope { get; init; }

    /// <summary>
    /// Gets the supported OAuth grant types.
    /// </summary>
    [JsonPropertyName("grant_types")]
    public IReadOnlyList<string>? GrantTypes { get; init; }

    /// <summary>
    /// Gets the supported OAuth response types.
    /// </summary>
    [JsonPropertyName("response_types")]
    public IReadOnlyList<string>? ResponseTypes { get; init; }

    /// <summary>
    /// Gets the client authentication method used at the token endpoint (<c>none</c> for public clients).
    /// </summary>
    [JsonPropertyName("token_endpoint_auth_method")]
    public string? TokenEndpointAuthMethod { get; init; }

    /// <summary>
    /// Gets the OAuth application type (<c>web</c> or <c>native</c>).
    /// </summary>
    [JsonPropertyName("application_type")]
    public string? ApplicationType { get; init; }

    /// <summary>
    /// Gets a value indicating whether access tokens are sender-constrained via DPoP.
    /// </summary>
    [JsonPropertyName("dpop_bound_access_tokens")]
    public bool? DpopBoundAccessTokens { get; init; }
}

/// <summary>
/// Represents OAuth protected resource metadata returned by <c>GET /.well-known/oauth-protected-resource</c> on a PDS.
/// </summary>
public sealed record BlueskyProtectedResourceMetadata
{
    /// <summary>
    /// Gets the protected resource identifier URI.
    /// </summary>
    [JsonPropertyName("resource")]
    public Uri? Resource { get; init; }

    /// <summary>
    /// Gets the list of authorization server issuer URIs protecting this PDS.
    /// </summary>
    [JsonPropertyName("authorization_servers")]
    public IReadOnlyList<Uri>? AuthorizationServers { get; init; }
}

/// <summary>
/// Represents OAuth 2.1 authorization server metadata returned by <c>GET /.well-known/oauth-authorization-server</c>.
/// </summary>
public sealed record BlueskyAuthorizationServerMetadata
{
    /// <summary>
    /// Gets the issuer identifier URI.
    /// </summary>
    [JsonPropertyName("issuer")]
    public Uri? Issuer { get; init; }

    /// <summary>
    /// Gets the authorization endpoint URI.
    /// </summary>
    [JsonPropertyName("authorization_endpoint")]
    public Uri? AuthorizationEndpoint { get; init; }

    /// <summary>
    /// Gets the token endpoint URI.
    /// </summary>
    [JsonPropertyName("token_endpoint")]
    public Uri? TokenEndpoint { get; init; }

    /// <summary>
    /// Gets the RFC 9126 Pushed Authorization Request (PAR) endpoint URI.
    /// </summary>
    [JsonPropertyName("pushed_authorization_request_endpoint")]
    public Uri? PushedAuthorizationRequestEndpoint { get; init; }

    /// <summary>
    /// Gets the token revocation endpoint URI, if advertised.
    /// </summary>
    [JsonPropertyName("revocation_endpoint")]
    public Uri? RevocationEndpoint { get; init; }

    /// <summary>
    /// Gets a value indicating whether PAR is mandatory on this authorization server.
    /// </summary>
    [JsonPropertyName("require_pushed_authorization_requests")]
    public bool? RequirePushedAuthorizationRequests { get; init; }

    /// <summary>
    /// Gets the supported DPoP JWS signing algorithms (for example, <c>ES256</c>).
    /// </summary>
    [JsonPropertyName("dpop_signing_alg_values_supported")]
    public IReadOnlyList<string>? DpopSigningAlgValuesSupported { get; init; }

    /// <summary>
    /// Gets the supported PKCE code challenge methods (for example, <c>S256</c>).
    /// </summary>
    [JsonPropertyName("code_challenge_methods_supported")]
    public IReadOnlyList<string>? CodeChallengeMethodsSupported { get; init; }

    /// <summary>
    /// Gets the OAuth scopes advertised by the authorization server.
    /// </summary>
    [JsonPropertyName("scopes_supported")]
    public IReadOnlyList<string>? ScopesSupported { get; init; }
}

/// <summary>
/// Represents a minimal ATProto DID document containing PDS service entries.
/// </summary>
public sealed record BlueskyDidDocument
{
    /// <summary>
    /// Gets the decentralized identifier (DID) described by the document.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>
    /// Gets the service endpoints declared in the DID document.
    /// </summary>
    [JsonPropertyName("service")]
    public IReadOnlyList<BlueskyDidService>? Service { get; init; }
}

/// <summary>
/// Represents a service entry inside a <see cref="BlueskyDidDocument"/>.
/// </summary>
public sealed record BlueskyDidService
{
    /// <summary>
    /// Gets the service fragment identifier (for example, <c>#atproto_pds</c>).
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>
    /// Gets the service type (for example, <c>AtprotoPersonalDataServer</c>).
    /// </summary>
    [JsonPropertyName("type")]
    public string? Type { get; init; }

    /// <summary>
    /// Gets the service endpoint URI.
    /// </summary>
    [JsonPropertyName("serviceEndpoint")]
    public Uri? ServiceEndpoint { get; init; }
}

/// <summary>
/// Represents a PKCE <c>S256</c> verifier and challenge pair for ATProto OAuth 2.1.
/// </summary>
/// <param name="CodeVerifier">The Base64URL-encoded code verifier.</param>
/// <param name="CodeChallenge">The Base64URL-encoded SHA-256 hash sent as <c>code_challenge</c>.</param>
/// <param name="CodeChallengeMethod">The PKCE transformation method (<c>"S256"</c>).</param>
public sealed record BlueskyPkceChallenge(
    string CodeVerifier,
    string CodeChallenge,
    string CodeChallengeMethod);

/// <summary>
/// Represents the response returned by an RFC 9126 Pushed Authorization Request endpoint.
/// </summary>
public sealed record BlueskyParResponse
{
    /// <summary>
    /// Gets the opaque <c>request_uri</c> token (typically prefixed with <c>urn:ietf:params:oauth:request_uri:</c>).
    /// </summary>
    [JsonPropertyName("request_uri")]
    [SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "OAuth PAR request_uri values are opaque URN tokens such as urn:ietf:params:oauth:request_uri:...")]
    public string? RequestUri { get; init; }

    /// <summary>
    /// Gets the lifetime of <see cref="RequestUri"/> in seconds.
    /// </summary>
    [JsonPropertyName("expires_in")]
    public long? ExpiresInSeconds { get; init; }

    /// <summary>
    /// Gets the lifetime of <see cref="RequestUri"/> as a <see cref="TimeSpan"/>, if reported.
    /// </summary>
    [JsonIgnore]
    public TimeSpan? ExpiresIn => this.ExpiresInSeconds is > 0 ? TimeSpan.FromSeconds(this.ExpiresInSeconds.Value) : null;
}

/// <summary>
/// Represents an OAuth 2.1 token response issued by an ATProto authorization server.
/// </summary>
public sealed record BlueskyOAuthTokenResponse
{
    /// <summary>
    /// Gets the DPoP-bound access token.
    /// </summary>
    [JsonPropertyName("access_token")]
    public string? AccessToken { get; init; }

    /// <summary>
    /// Gets the refresh token, if issued.
    /// </summary>
    [JsonPropertyName("refresh_token")]
    public string? RefreshToken { get; init; }

    /// <summary>
    /// Gets the token type (typically <c>DPoP</c>).
    /// </summary>
    [JsonPropertyName("token_type")]
    public string? TokenType { get; init; }

    /// <summary>
    /// Gets the access token lifetime in seconds.
    /// </summary>
    [JsonPropertyName("expires_in")]
    public long? ExpiresInSeconds { get; init; }

    /// <summary>
    /// Gets the granted OAuth scopes.
    /// </summary>
    [JsonPropertyName("scope")]
    public string? Scope { get; init; }

    /// <summary>
    /// Gets the authorized account's decentralized identifier (DID).
    /// </summary>
    [JsonPropertyName("sub")]
    public string? Sub { get; init; }

    /// <summary>
    /// Gets the access token lifetime as a <see cref="TimeSpan"/>, if reported.
    /// </summary>
    [JsonIgnore]
    public TimeSpan? ExpiresIn => this.ExpiresInSeconds is > 0 ? TimeSpan.FromSeconds(this.ExpiresInSeconds.Value) : null;
}

/// <summary>
/// Represents an app-password session response returned by <c>com.atproto.server.createSession</c> or <c>refreshSession</c>.
/// </summary>
public sealed record BlueskySessionResponse
{
    /// <summary>
    /// Gets the short-lived bearer access JWT.
    /// </summary>
    [JsonPropertyName("accessJwt")]
    public string? AccessJwt { get; init; }

    /// <summary>
    /// Gets the refresh JWT used to renew the session.
    /// </summary>
    [JsonPropertyName("refreshJwt")]
    public string? RefreshJwt { get; init; }

    /// <summary>
    /// Gets the account decentralized identifier (DID).
    /// </summary>
    [JsonPropertyName("did")]
    public string? Did { get; init; }

    /// <summary>
    /// Gets the account handle.
    /// </summary>
    [JsonPropertyName("handle")]
    public string? Handle { get; init; }

    /// <summary>
    /// Gets the optional account email address.
    /// </summary>
    [JsonPropertyName("email")]
    public string? Email { get; init; }
}

/// <summary>
/// Represents an <c>app.bsky.richtext.facet</c> annotation with UTF-8 byte offsets.
/// </summary>
public sealed record BlueskyRichTextFacet
{
    /// <summary>
    /// Gets the UTF-8 byte range spanned by this facet.
    /// </summary>
    [JsonPropertyName("index")]
    public BlueskyFacetIndex? Index { get; init; }

    /// <summary>
    /// Gets the facet feature descriptors (<c>#link</c>, <c>#mention</c>, or <c>#tag</c>).
    /// </summary>
    [JsonPropertyName("features")]
    public IReadOnlyList<BlueskyFacetFeature>? Features { get; init; }
}

/// <summary>
/// Represents the UTF-8 byte slice index of a <see cref="BlueskyRichTextFacet"/>.
/// </summary>
public sealed record BlueskyFacetIndex
{
    /// <summary>
    /// Gets the inclusive starting UTF-8 byte offset.
    /// </summary>
    [JsonPropertyName("byteStart")]
    public int? ByteStart { get; init; }

    /// <summary>
    /// Gets the exclusive ending UTF-8 byte offset.
    /// </summary>
    [JsonPropertyName("byteEnd")]
    public int? ByteEnd { get; init; }
}

/// <summary>
/// Represents a single feature entry inside <see cref="BlueskyRichTextFacet.Features"/>.
/// </summary>
public sealed record BlueskyFacetFeature
{
    /// <summary>
    /// Gets the ATProto lexicon type identifier (<c>#link</c>, <c>#mention</c>, or <c>#tag</c>).
    /// </summary>
    [JsonPropertyName("$type")]
    public string? Type { get; init; }

    /// <summary>
    /// Gets the destination URI when <see cref="Type"/> is <c>app.bsky.richtext.facet#link</c>.
    /// </summary>
    [JsonPropertyName("uri")]
    public Uri? Uri { get; init; }

    /// <summary>
    /// Gets the resolved DID when <see cref="Type"/> is <c>app.bsky.richtext.facet#mention</c>.
    /// </summary>
    [JsonPropertyName("did")]
    public string? Did { get; init; }

    /// <summary>
    /// Gets the hashtag text without the leading <c>#</c> when <see cref="Type"/> is <c>app.bsky.richtext.facet#tag</c>.
    /// </summary>
    [JsonPropertyName("tag")]
    public string? Tag { get; init; }
}

/// <summary>
/// Represents an ATProto blob reference returned by <c>com.atproto.repo.uploadBlob</c>.
/// </summary>
public sealed record BlueskyBlobRef
{
    /// <summary>
    /// Gets the ATProto object type identifier (<c>blob</c>).
    /// </summary>
    [JsonPropertyName("$type")]
    public string? Type { get; init; }

    /// <summary>
    /// Gets the content identifier link wrapper.
    /// </summary>
    [JsonPropertyName("ref")]
    public BlueskyBlobLink? Ref { get; init; }

    /// <summary>
    /// Gets the MIME content type of the uploaded blob.
    /// </summary>
    [JsonPropertyName("mimeType")]
    public string? MimeType { get; init; }

    /// <summary>
    /// Gets the size of the uploaded blob in bytes.
    /// </summary>
    [JsonPropertyName("size")]
    public long? Size { get; init; }
}

/// <summary>
/// Wraps the CID string reference inside <see cref="BlueskyBlobRef"/>.
/// </summary>
public sealed record BlueskyBlobLink
{
    /// <summary>
    /// Gets the content identifier (CID) string.
    /// </summary>
    [JsonPropertyName("$link")]
    public string? Link { get; init; }
}

/// <summary>
/// Represents the wrapper payload returned by <c>com.atproto.repo.uploadBlob</c>.
/// </summary>
public sealed record BlueskyUploadBlobResponse
{
    /// <summary>
    /// Gets the uploaded blob reference.
    /// </summary>
    [JsonPropertyName("blob")]
    public BlueskyBlobRef? Blob { get; init; }
}

/// <summary>
/// Represents an <c>app.bsky.embed.external</c> link card embed attached to a Bluesky post.
/// </summary>
public sealed record BlueskyExternalEmbed
{
    /// <summary>
    /// Gets the lexicon type identifier (<c>app.bsky.embed.external</c>).
    /// </summary>
    [JsonPropertyName("$type")]
    public string? Type { get; init; }

    /// <summary>
    /// Gets the external link card metadata.
    /// </summary>
    [JsonPropertyName("external")]
    public BlueskyExternalEmbedContent? External { get; init; }
}

/// <summary>
/// Represents the metadata payload inside <see cref="BlueskyExternalEmbed"/>.
/// </summary>
public sealed record BlueskyExternalEmbedContent
{
    /// <summary>
    /// Gets the destination link URI.
    /// </summary>
    [JsonPropertyName("uri")]
    public Uri? Uri { get; init; }

    /// <summary>
    /// Gets the link preview title.
    /// </summary>
    [JsonPropertyName("title")]
    public string? Title { get; init; }

    /// <summary>
    /// Gets the link preview description.
    /// </summary>
    [JsonPropertyName("description")]
    public string? Description { get; init; }

    /// <summary>
    /// Gets the optional uploaded thumbnail blob reference.
    /// </summary>
    [JsonPropertyName("thumb")]
    public BlueskyBlobRef? Thumb { get; init; }
}

/// <summary>
/// Represents an <c>app.bsky.embed.images</c> embed containing one or more images with alt-text.
/// </summary>
public sealed record BlueskyImagesEmbed
{
    /// <summary>
    /// Gets the lexicon type identifier (<c>app.bsky.embed.images</c>).
    /// </summary>
    [JsonPropertyName("$type")]
    public string? Type { get; init; }

    /// <summary>
    /// Gets the attached image items.
    /// </summary>
    [JsonPropertyName("images")]
    public IReadOnlyList<BlueskyImageEmbedItem>? Images { get; init; }
}

/// <summary>
/// Represents a single image attachment inside <see cref="BlueskyImagesEmbed"/>.
/// </summary>
public sealed record BlueskyImageEmbedItem
{
    /// <summary>
    /// Gets the uploaded image blob reference.
    /// </summary>
    [JsonPropertyName("image")]
    public BlueskyBlobRef? Image { get; init; }

    /// <summary>
    /// Gets the accessibility alt-text description for the image.
    /// </summary>
    [JsonPropertyName("alt")]
    public string? Alt { get; init; }

    /// <summary>
    /// Gets the optional image aspect ratio hint.
    /// </summary>
    [JsonPropertyName("aspectRatio")]
    public BlueskyAspectRatio? AspectRatio { get; init; }
}

/// <summary>
/// Represents an image aspect ratio hint in ATProto image embeds.
/// </summary>
public sealed record BlueskyAspectRatio
{
    /// <summary>
    /// Gets the relative image width.
    /// </summary>
    [JsonPropertyName("width")]
    public int? Width { get; init; }

    /// <summary>
    /// Gets the relative image height.
    /// </summary>
    [JsonPropertyName("height")]
    public int? Height { get; init; }
}

/// <summary>
/// Represents an <c>app.bsky.feed.post</c> record written via <c>com.atproto.repo.createRecord</c>
/// or read back inside feed views.
/// </summary>
public sealed record BlueskyPostRecord
{
    /// <summary>
    /// Gets the lexicon type identifier (<c>app.bsky.feed.post</c>).
    /// </summary>
    [JsonPropertyName("$type")]
    public string? Type { get; init; }

    /// <summary>
    /// Gets the plain-text body of the post.
    /// </summary>
    [JsonPropertyName("text")]
    public string? Text { get; init; }

    /// <summary>
    /// Gets the UTC creation timestamp of the post.
    /// </summary>
    [JsonPropertyName("createdAt")]
    public DateTimeOffset? CreatedAt { get; init; }

    /// <summary>
    /// Gets the optional rich-text facets with UTF-8 byte offsets.
    /// </summary>
    [JsonPropertyName("facets")]
    public IReadOnlyList<BlueskyRichTextFacet>? Facets { get; init; }

    /// <summary>
    /// Gets the optional embed object (<see cref="BlueskyExternalEmbed"/> or <see cref="BlueskyImagesEmbed"/>).
    /// </summary>
    [JsonPropertyName("embed")]
    public object? Embed { get; init; }

    /// <summary>
    /// Gets optional BCP-47 language tags declared for the post.
    /// </summary>
    [JsonPropertyName("langs")]
    public IReadOnlyList<string>? Langs { get; init; }
}

/// <summary>
/// Represents the response returned by <c>com.atproto.repo.createRecord</c>.
/// </summary>
public sealed record BlueskyCreateRecordResponse
{
    /// <summary>
    /// Gets the ATProto <c>at://</c> identifier of the created record.
    /// </summary>
    [JsonPropertyName("uri")]
    [SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "ATProto at:// identifiers embed DID colons that are incompatible with System.Uri host parsing.")]
    public string? Uri { get; init; }

    /// <summary>
    /// Gets the content identifier (CID) of the created record.
    /// </summary>
    [JsonPropertyName("cid")]
    public string? Cid { get; init; }
}

/// <summary>
/// Represents the response returned by <c>app.bsky.feed.getAuthorFeed</c>.
/// </summary>
public sealed record BlueskyAuthorFeedResponse
{
    /// <summary>
    /// Gets the feed entries returned for this page.
    /// </summary>
    [JsonPropertyName("feed")]
    public IReadOnlyList<BlueskyFeedViewPost>? Feed { get; init; }

    /// <summary>
    /// Gets the opaque pagination cursor, if more items remain.
    /// </summary>
    [JsonPropertyName("cursor")]
    public string? Cursor { get; init; }
}

/// <summary>
/// Represents a single entry in an ATProto author feed response.
/// </summary>
public sealed record BlueskyFeedViewPost
{
    /// <summary>
    /// Gets the post view payload (which may be a <c>#notFoundPost</c> or <c>#blockedPost</c> tombstone).
    /// </summary>
    [JsonPropertyName("post")]
    public BlueskyPostView? Post { get; init; }

    /// <summary>
    /// Gets the optional reason wrapper (for example, <c>reasonRepost</c> or <c>reasonPin</c>).
    /// </summary>
    [JsonPropertyName("reason")]
    public BlueskyFeedReason? Reason { get; init; }
}

/// <summary>
/// Represents the <c>reason</c> object attached to reposted or pinned entries in a Bluesky feed.
/// </summary>
public sealed record BlueskyFeedReason
{
    /// <summary>
    /// Gets the reason type identifier (for example, <c>app.bsky.feed.defs#reasonRepost</c> or <c>app.bsky.feed.defs#reasonPin</c>).
    /// </summary>
    [JsonPropertyName("$type")]
    public string? Type { get; init; }
}

/// <summary>
/// Represents a post view object or tombstone returned by feed and post batch endpoints.
/// </summary>
public sealed record BlueskyPostView
{
    /// <summary>
    /// Gets the optional lexicon type discriminator (populated on <c>#notFoundPost</c> or <c>#blockedPost</c> tombstones).
    /// </summary>
    [JsonPropertyName("$type")]
    public string? Type { get; init; }

    /// <summary>
    /// Gets the ATProto <c>at://</c> identifier of the post.
    /// </summary>
    [JsonPropertyName("uri")]
    [SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "ATProto at:// identifiers embed DID colons that are incompatible with System.Uri host parsing.")]
    public string? Uri { get; init; }

    /// <summary>
    /// Gets the content identifier (CID) of the post.
    /// </summary>
    [JsonPropertyName("cid")]
    public string? Cid { get; init; }

    /// <summary>
    /// Gets the author profile summary.
    /// </summary>
    [JsonPropertyName("author")]
    public BlueskyActorProfile? Author { get; init; }

    /// <summary>
    /// Gets the raw post record JSON payload.
    /// </summary>
    [JsonPropertyName("record")]
    public JsonElement? Record { get; init; }

    /// <summary>
    /// Gets the optional rendered embed view JSON payload.
    /// </summary>
    [JsonPropertyName("embed")]
    public JsonElement? Embed { get; init; }

    /// <summary>
    /// Gets the server-indexed timestamp of the post.
    /// </summary>
    [JsonPropertyName("indexedAt")]
    public DateTimeOffset? IndexedAt { get; init; }
}

/// <summary>
/// Represents a Bluesky actor profile summary returned inside posts, notifications, and repost lists.
/// </summary>
public sealed record BlueskyActorProfile
{
    /// <summary>
    /// Gets the actor's decentralized identifier (DID).
    /// </summary>
    [JsonPropertyName("did")]
    public string? Did { get; init; }

    /// <summary>
    /// Gets the actor's domain handle.
    /// </summary>
    [JsonPropertyName("handle")]
    public string? Handle { get; init; }

    /// <summary>
    /// Gets the actor's display name, if configured.
    /// </summary>
    [JsonPropertyName("displayName")]
    public string? DisplayName { get; init; }

    /// <summary>
    /// Gets the actor's avatar image URI, if configured.
    /// </summary>
    [JsonPropertyName("avatar")]
    public Uri? Avatar { get; init; }
}

/// <summary>
/// Represents the response returned by <c>app.bsky.notification.listNotifications</c>.
/// </summary>
public sealed record BlueskyNotificationsResponse
{
    /// <summary>
    /// Gets the notifications returned for this page.
    /// </summary>
    [JsonPropertyName("notifications")]
    public IReadOnlyList<BlueskyNotification>? Notifications { get; init; }

    /// <summary>
    /// Gets the opaque pagination cursor, if more items remain.
    /// </summary>
    [JsonPropertyName("cursor")]
    public string? Cursor { get; init; }
}

/// <summary>
/// Represents a single notification item returned by <c>app.bsky.notification.listNotifications</c>.
/// </summary>
public sealed record BlueskyNotification
{
    /// <summary>
    /// Gets the ATProto <c>at://</c> identifier of the notification subject or creating record.
    /// </summary>
    [JsonPropertyName("uri")]
    [SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "ATProto at:// identifiers embed DID colons that are incompatible with System.Uri host parsing.")]
    public string? Uri { get; init; }

    /// <summary>
    /// Gets the content identifier (CID) associated with the notification.
    /// </summary>
    [JsonPropertyName("cid")]
    public string? Cid { get; init; }

    /// <summary>
    /// Gets the author who triggered the notification.
    /// </summary>
    [JsonPropertyName("author")]
    public BlueskyActorProfile? Author { get; init; }

    /// <summary>
    /// Gets the notification reason (for example, <c>mention</c>, <c>reply</c>, <c>quote</c>, or <c>repost</c>).
    /// </summary>
    [JsonPropertyName("reason")]
    public string? Reason { get; init; }

    /// <summary>
    /// Gets the optional <c>at://</c> identifier of the subject post referenced by the notification.
    /// </summary>
    [JsonPropertyName("reasonSubject")]
    public string? ReasonSubject { get; init; }

    /// <summary>
    /// Gets the raw notification record JSON payload.
    /// </summary>
    [JsonPropertyName("record")]
    public JsonElement? Record { get; init; }

    /// <summary>
    /// Gets the server-indexed timestamp of the notification.
    /// </summary>
    [JsonPropertyName("indexedAt")]
    public DateTimeOffset? IndexedAt { get; init; }
}

/// <summary>
/// Represents the response returned by <c>app.bsky.feed.getPosts</c>.
/// </summary>
public sealed record BlueskyGetPostsResponse
{
    /// <summary>
    /// Gets the resolved post views for the requested URIs.
    /// </summary>
    [JsonPropertyName("posts")]
    public IReadOnlyList<BlueskyPostView>? Posts { get; init; }
}

/// <summary>
/// Represents the response returned by <c>app.bsky.feed.getRepostedBy</c>.
/// </summary>
public sealed record BlueskyGetRepostedByResponse
{
    /// <summary>
    /// Gets the ATProto <c>at://</c> identifier of the inspected post.
    /// </summary>
    [JsonPropertyName("uri")]
    [SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "ATProto at:// identifiers embed DID colons that are incompatible with System.Uri host parsing.")]
    public string? Uri { get; init; }

    /// <summary>
    /// Gets the actors who reposted the post.
    /// </summary>
    [JsonPropertyName("repostedBy")]
    public IReadOnlyList<BlueskyActorProfile>? RepostedBy { get; init; }

    /// <summary>
    /// Gets the opaque pagination cursor, if more items remain.
    /// </summary>
    [JsonPropertyName("cursor")]
    public string? Cursor { get; init; }
}

/// <summary>
/// Represents the response returned by <c>com.atproto.identity.resolveHandle</c>.
/// </summary>
public sealed record BlueskyResolveHandleResponse
{
    /// <summary>
    /// Gets the resolved decentralized identifier (DID).
    /// </summary>
    [JsonPropertyName("did")]
    public string? Did { get; init; }
}

/// <summary>
/// Represents configuration options for <see cref="BlueskySocialPlatform"/>.
/// </summary>
public sealed record BlueskyPlatformOptions
{
    /// <summary>
    /// Gets the connected account's PDS service URI.
    /// </summary>
    public Uri? ServiceUri { get; init; }

    /// <summary>
    /// Gets the connected account's decentralized identifier (DID).
    /// </summary>
    public string? Did { get; init; }

    /// <summary>
    /// Gets the connected account's handle.
    /// </summary>
    public string? Handle { get; init; }

    /// <summary>
    /// Gets the active access token (DPoP-bound OAuth token or app-password access JWT).
    /// </summary>
    public string? AccessToken { get; init; }

    /// <summary>
    /// Gets a value indicating whether requests should send DPoP proofs (<c>Authorization: DPoP</c>).
    /// </summary>
    public bool? UseDpop { get; init; }

    /// <summary>
    /// Gets optional default BCP-47 language tags applied to newly published posts.
    /// </summary>
    public IReadOnlyList<string>? Langs { get; init; }
}
