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

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StreamActions.Integrations.Social.Threads;

/// <summary>
/// Represents an OAuth 2.0 token response returned by <c>th_exchange_token</c> or <c>th_refresh_token</c>.
/// </summary>
public sealed record ThreadsTokenResponse
{
    /// <summary>
    /// Gets the issued long-lived Threads access token.
    /// </summary>
    [JsonPropertyName("access_token")]
    public string? AccessToken { get; init; }

    /// <summary>
    /// Gets the token type (typically <c>bearer</c>).
    /// </summary>
    [JsonPropertyName("token_type")]
    public string? TokenType { get; init; }

    /// <summary>
    /// Gets the token lifetime in seconds (up to 60 days for long-lived tokens).
    /// </summary>
    [JsonPropertyName("expires_in")]
    public long? ExpiresInSeconds { get; init; }

    /// <summary>
    /// Gets the token lifetime as a <see cref="TimeSpan"/>, if reported.
    /// </summary>
    [JsonIgnore]
    public TimeSpan? ExpiresIn => this.ExpiresInSeconds is > 0 ? TimeSpan.FromSeconds(this.ExpiresInSeconds.Value) : null;
}

/// <summary>
/// Tracks 60-day long-lived token expiration and 90-day private-profile manual re-authorization health.
/// </summary>
/// <param name="TokenExpiresAtUtc">The UTC timestamp when the long-lived token expires.</param>
/// <param name="PermissionGrantExpiresAtUtc">The UTC timestamp when the 90-day private-profile permission grant expires.</param>
/// <param name="IsPrivateProfile">Whether the connected Threads account is configured as a private profile.</param>
/// <param name="NeedsTokenRefresh">Whether the token should be proactively refreshed via <c>th_refresh_token</c>.</param>
/// <param name="NeedsManualPrivateProfileReauth">Whether a private profile is approaching or past the 90-day manual re-authorization deadline.</param>
public sealed record ThreadsTokenHealthSnapshot(
    DateTimeOffset? TokenExpiresAtUtc,
    DateTimeOffset? PermissionGrantExpiresAtUtc,
    bool IsPrivateProfile,
    bool NeedsTokenRefresh,
    bool NeedsManualPrivateProfileReauth);

/// <summary>
/// Represents a rolling 24-hour Threads publishing and general API call quota snapshot.
/// </summary>
/// <param name="PostsUsedLast24h">The number of published posts recorded within the trailing 24 hours.</param>
/// <param name="PostsLimitPer24h">The maximum allowed API posts per 24 hours (<c>250</c>).</param>
/// <param name="ApiCallsUsedLast24h">The number of API calls recorded within the trailing 24 hours.</param>
/// <param name="ApiCallsLimitPer24h">The dynamic 24-hour API call ceiling (<c>max(48,000, 4,800 * user_impressions)</c>).</param>
/// <param name="UserImpressions">The latest reported user impressions figure used for ceiling calculation.</param>
/// <param name="CanPublishPost">Whether another post may be published within the rolling 24-hour window.</param>
/// <param name="CanMakeApiCall">Whether another general API call fits within the rolling 24-hour window.</param>
public sealed record ThreadsQuotaSnapshot(
    int PostsUsedLast24h,
    int PostsLimitPer24h,
    int ApiCallsUsedLast24h,
    int ApiCallsLimitPer24h,
    int UserImpressions,
    bool CanPublishPost,
    bool CanMakeApiCall);

/// <summary>
/// Represents parameters submitted to <c>POST /v1.0/{user-id}/threads</c> to create a publishing container.
/// </summary>
public sealed record ThreadsCreateContainerRequest
{
    /// <summary>
    /// Gets the container media type (<c>TEXT</c>, <c>IMAGE</c>, <c>VIDEO</c>, or <c>CAROUSEL</c>).
    /// </summary>
    public string? MediaType { get; init; }

    /// <summary>
    /// Gets the post text body (capped at 500 characters and 500 UTF-8 bytes).
    /// </summary>
    public string? Text { get; init; }

    /// <summary>
    /// Gets the optional link attachment URI for text posts.
    /// </summary>
    public Uri? LinkAttachment { get; init; }

    /// <summary>
    /// Gets the optional topic tag label.
    /// </summary>
    public string? TopicTag { get; init; }

    /// <summary>
    /// Gets the optional publicly reachable image URI for <c>IMAGE</c> containers.
    /// </summary>
    public Uri? ImageUrl { get; init; }

    /// <summary>
    /// Gets the optional publicly reachable video URI for <c>VIDEO</c> containers.
    /// </summary>
    public Uri? VideoUrl { get; init; }

    /// <summary>
    /// Gets the optional accessibility alt text for media containers.
    /// </summary>
    public string? AltText { get; init; }

    /// <summary>
    /// Gets the optional parent media ID when creating a reply.
    /// </summary>
    public string? ReplyToId { get; init; }
}

/// <summary>
/// Represents the container identifier returned by <c>POST /v1.0/{user-id}/threads</c>.
/// </summary>
public sealed record ThreadsContainerResponse
{
    /// <summary>
    /// Gets the created container identifier passed to readiness polling and <c>threads_publish</c>.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }
}

/// <summary>
/// Represents container readiness metadata returned by <c>GET /v1.0/{container-id}?fields=id,status,error_message</c>.
/// </summary>
public sealed record ThreadsContainerStatusResponse
{
    /// <summary>
    /// Gets the container identifier.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>
    /// Gets the processing status (<c>EXPIRED</c>, <c>ERROR</c>, <c>FINISHED</c>, <c>IN_PROGRESS</c>, or <c>PUBLISHED</c>).
    /// </summary>
    [JsonPropertyName("status")]
    public string? Status { get; init; }

    /// <summary>
    /// Gets the failure description when <see cref="Status"/> is <c>ERROR</c>.
    /// </summary>
    [JsonPropertyName("error_message")]
    public string? ErrorMessage { get; init; }
}

/// <summary>
/// Represents the published post identifier returned by <c>POST /v1.0/{user-id}/threads_publish</c>.
/// </summary>
public sealed record ThreadsPublishResponse
{
    /// <summary>
    /// Gets the published Threads media identifier.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }
}

/// <summary>
/// Represents a Threads post, reply, quote, mention, or repost facade returned by Graph endpoints.
/// </summary>
public sealed record ThreadsMediaItem
{
    /// <summary>
    /// Gets the Threads media identifier.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>
    /// Gets the product type (for example, <c>THREADS</c>).
    /// </summary>
    [JsonPropertyName("media_product_type")]
    public string? MediaProductType { get; init; }

    /// <summary>
    /// Gets the media type (for example, <c>TEXT_POST</c>, <c>IMAGE</c>, <c>VIDEO</c>, <c>CAROUSEL_ALBUM</c>, or <c>REPOST_FACADE</c>).
    /// </summary>
    [JsonPropertyName("media_type")]
    public string? MediaType { get; init; }

    /// <summary>
    /// Gets the plain-text body content of the post.
    /// </summary>
    [JsonPropertyName("text")]
    public string? Text { get; init; }

    /// <summary>
    /// Gets the UTC publication timestamp.
    /// </summary>
    [JsonPropertyName("timestamp")]
    [JsonConverter(typeof(ThreadsTimestampConverter))]
    public DateTimeOffset? Timestamp { get; init; }

    /// <summary>
    /// Gets the canonical web permalink URI.
    /// </summary>
    [JsonPropertyName("permalink")]
    public Uri? Permalink { get; init; }

    /// <summary>
    /// Gets the author username when returned by reply, conversation, or mention endpoints.
    /// </summary>
    [JsonPropertyName("username")]
    public string? Username { get; init; }

    /// <summary>
    /// Gets a value indicating whether this item quotes another post.
    /// </summary>
    [JsonPropertyName("is_quote_post")]
    public bool? IsQuotePost { get; init; }

    /// <summary>
    /// Gets the referenced quoted post wrapper, if present.
    /// </summary>
    [JsonPropertyName("quoted_post")]
    public ThreadsReferencedPost? QuotedPost { get; init; }

    /// <summary>
    /// Gets the referenced reposted post wrapper, if present.
    /// </summary>
    [JsonPropertyName("reposted_post")]
    public ThreadsReferencedPost? RepostedPost { get; init; }

    /// <summary>
    /// Gets the optional media URL attached to the item.
    /// </summary>
    [JsonPropertyName("media_url")]
    public Uri? MediaUrl { get; init; }

    /// <summary>
    /// Gets the optional thumbnail URL attached to the item.
    /// </summary>
    [JsonPropertyName("thumbnail_url")]
    public Uri? ThumbnailUrl { get; init; }
}

/// <summary>
/// Represents a minimal referenced post wrapper inside <see cref="ThreadsMediaItem"/>.
/// </summary>
public sealed record ThreadsReferencedPost
{
    /// <summary>
    /// Gets the referenced Threads media identifier.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }
}

/// <summary>
/// Represents the paging envelope returned by Threads collection endpoints.
/// </summary>
public sealed record ThreadsPaging
{
    /// <summary>
    /// Gets the <c>before</c> and <c>after</c> pagination cursors.
    /// </summary>
    [JsonPropertyName("cursors")]
    public ThreadsPagingCursors? Cursors { get; init; }
}

/// <summary>
/// Represents mutually exclusive cursor tokens returned by Threads Graph endpoints.
/// </summary>
public sealed record ThreadsPagingCursors
{
    /// <summary>
    /// Gets the cursor referencing items newer than or preceding the current page.
    /// </summary>
    [JsonPropertyName("before")]
    public string? Before { get; init; }

    /// <summary>
    /// Gets the cursor referencing items older than or following the current page.
    /// </summary>
    [JsonPropertyName("after")]
    public string? After { get; init; }
}

/// <summary>
/// Represents a paged list of <see cref="ThreadsMediaItem"/> objects returned by Graph endpoints.
/// </summary>
public sealed record ThreadsMediaListResponse
{
    /// <summary>
    /// Gets the media items returned in the current page.
    /// </summary>
    [JsonPropertyName("data")]
    public IReadOnlyList<ThreadsMediaItem>? Data { get; init; }

    /// <summary>
    /// Gets optional pagination metadata.
    /// </summary>
    [JsonPropertyName("paging")]
    public ThreadsPaging? Paging { get; init; }
}

/// <summary>
/// Represents basic profile fields returned by <c>GET /v1.0/{user-id}</c>.
/// </summary>
public sealed record ThreadsUserProfile
{
    /// <summary>
    /// Gets the Threads user identifier.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>
    /// Gets the account username.
    /// </summary>
    [JsonPropertyName("username")]
    public string? Username { get; init; }

    /// <summary>
    /// Gets the account display name.
    /// </summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    /// <summary>
    /// Gets the profile picture URI.
    /// </summary>
    [JsonPropertyName("threads_profile_picture_url")]
    public Uri? ThreadsProfilePictureUrl { get; init; }

    /// <summary>
    /// Gets the profile biography text.
    /// </summary>
    [JsonPropertyName("threads_biography")]
    public string? ThreadsBiography { get; init; }
}

/// <summary>
/// Represents configuration options for <see cref="ThreadsSocialPlatform"/>.
/// </summary>
public sealed record ThreadsPlatformOptions
{
    /// <summary>
    /// Gets the Threads user identifier for the connected account.
    /// </summary>
    public string? UserId { get; init; }

    /// <summary>
    /// Gets the Threads username without a leading <c>@</c>.
    /// </summary>
    public string? Username { get; init; }

    /// <summary>
    /// Gets the long-lived OAuth 2.0 bearer access token.
    /// </summary>
    public string? AccessToken { get; init; }

    /// <summary>
    /// Gets the UTC expiration timestamp of the 60-day long-lived token.
    /// </summary>
    public DateTimeOffset? TokenExpiresAtUtc { get; init; }

    /// <summary>
    /// Gets the UTC expiration timestamp of the 90-day private-profile permission grant.
    /// </summary>
    public DateTimeOffset? PermissionGrantExpiresAtUtc { get; init; }

    /// <summary>
    /// Gets a value indicating whether the connected account is a private profile requiring manual 90-day re-authorization.
    /// </summary>
    public bool? IsPrivateProfile { get; init; }

    /// <summary>
    /// Gets the latest reported user impressions figure used to compute the 24-hour API call ceiling.
    /// </summary>
    public int? UserImpressions { get; init; }
}

/// <summary>
/// Parses Threads Graph API timestamps including Meta's compact <c>+0000</c> UTC offset format alongside standard ISO-8601.
/// </summary>
internal sealed class ThreadsTimestampConverter : JsonConverter<DateTimeOffset?>
{
    /// <summary>
    /// Supported exact timestamp formats accepted from Meta Threads API responses.
    /// </summary>
    private static readonly string[] _supportedFormats =
    [
        "yyyy-MM-ddTHH:mm:ssK",
        "yyyy-MM-ddTHH:mm:sszzz",
        "yyyy-MM-ddTHH:mm:sszz",
        "yyyy-MM-ddTHH:mm:ss+0000",
        "yyyy-MM-ddTHH:mm:ss.fffK",
        "yyyy-MM-ddTHH:mm:ss.fffzzz"
    ];

    /// <inheritdoc />
    public override DateTimeOffset? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return null;
        }

        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException($"Expected string or null timestamp token, found {reader.TokenType}.");
        }

        string? raw = reader.GetString();
        return string.IsNullOrWhiteSpace(raw)
            ? null
            : DateTimeOffset.TryParse(
                raw,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out DateTimeOffset parsed)
            ? parsed
            : DateTimeOffset.TryParseExact(
                raw,
                _supportedFormats,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out parsed)
            ? (DateTimeOffset?)parsed
            : throw new JsonException($"Unable to parse Threads timestamp '{raw}'.");
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, DateTimeOffset? value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        if (value.HasValue)
        {
            writer.WriteStringValue(value.Value.ToUniversalTime());
        }
        else
        {
            writer.WriteNullValue();
        }
    }
}
