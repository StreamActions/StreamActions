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

using StreamActions.Common;
using StreamActions.Common.Extensions;
using StreamActions.Common.Net;
using StreamActions.YouTube.Api.Common;
using StreamActions.YouTube.Api.LiveChatMessages.Objects;
using StreamActions.YouTube.OAuth;
using System.Collections.Specialized;
using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace StreamActions.YouTube.Api.LiveChatMessages;

/// <summary>
/// Represents a YouTube live chat message resource and provides REST <c>list</c>, <c>insert</c>, and <c>delete</c> operations.
/// </summary>
public sealed record LiveChatMessage : YouTubeApiResponse
{
    #region Public Properties

    /// <summary>
    /// Profile and role details of the message author.
    /// </summary>
    [JsonPropertyName("authorDetails")]
    public LiveChatMessageAuthorDetails? AuthorDetails { get; init; }

    /// <summary>
    /// The ETag of this live chat message resource.
    /// </summary>
    [JsonPropertyName("etag")]
    public string? ETag { get; init; }

    /// <summary>
    /// The unique YouTube live chat message ID.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>
    /// The resource kind identifier (<c>youtube#liveChatMessage</c>).
    /// </summary>
    [JsonPropertyName("kind")]
    public string? Kind { get; init; }

    /// <summary>
    /// Message metadata and event-type details.
    /// </summary>
    [JsonPropertyName("snippet")]
    public LiveChatMessageSnippet? Snippet { get; init; }

    #endregion Public Properties

    #region Public Methods

    /// <summary>
    /// Retrieves live chat messages via the REST <c>liveChatMessages.list</c> endpoint (used directly or as fallback when gRPC streaming encounters transient errors).
    /// </summary>
    /// <param name="session">The <see cref="YouTubeSession"/> authorizing the request.</param>
    /// <param name="liveChatId">The live chat ID to poll.</param>
    /// <param name="part">Comma-separated resource parts. Defaults to <c>id,snippet,authorDetails</c>.</param>
    /// <param name="hl">Optional BCP-47 localization language for system messages.</param>
    /// <param name="profileImageSize">Optional square avatar pixel dimension (16 to 720).</param>
    /// <param name="maxResults">Optional maximum items per page (200 to 2000).</param>
    /// <param name="pageToken">Optional pagination cursor from a previous <see cref="LiveChatMessageListResponse"/>.</param>
    /// <returns>A <see cref="LiveChatMessageListResponse"/> containing messages, polling interval, and next page token.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>, or <paramref name="liveChatId"/> is <see langword="null"/> or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxResults"/> is outside 200..2000 or <paramref name="profileImageSize"/> is outside 16..720.</exception>
    /// <exception cref="InvalidOperationException">Neither an API key nor a valid OAuth token is present on <paramref name="session"/>.</exception>
    /// <remarks>
    /// <para>
    /// Quota cost: 5 units (<see cref="YouTubeQuotaCosts.LiveChatMessagesList"/>).
    /// </para>
    /// <para>
    /// Response Codes:
    /// <list type="table">
    /// <item>
    /// <term>200 OK</term>
    /// <description>Successfully retrieved live chat messages.</description>
    /// </item>
    /// <item>
    /// <term>403 Forbidden</term>
    /// <description>Live chat is disabled, ended, or inaccessible.</description>
    /// </item>
    /// </list>
    /// </para>
    /// </remarks>
    public static async Task<LiveChatMessageListResponse?> GetAsync(
        YouTubeSession session,
        string liveChatId,
        string? part = "id,snippet,authorDetails",
        string? hl = null,
        int? profileImageSize = null,
        int? maxResults = null,
        string? pageToken = null)
    {
        ArgumentNullException.ThrowIfNull(session);

        if (string.IsNullOrWhiteSpace(liveChatId))
        {
            throw new ArgumentNullException(nameof(liveChatId));
        }

        if (maxResults is < 200 or > 2000)
        {
            throw new ArgumentOutOfRangeException(nameof(maxResults), maxResults, "maxResults must be between 200 and 2000.");
        }

        if (profileImageSize is < 16 or > 720)
        {
            throw new ArgumentOutOfRangeException(nameof(profileImageSize), profileImageSize, "profileImageSize must be between 16 and 720.");
        }

        session.RequireApiKeyOrUserToken();

        NameValueCollection query = new()
        {
            { "liveChatId", liveChatId },
            { "part", string.IsNullOrWhiteSpace(part) ? "id,snippet,authorDetails" : part }
        };

        if (!string.IsNullOrWhiteSpace(hl))
        {
            query.Add("hl", hl);
        }

        if (profileImageSize.HasValue)
        {
            query.Add("profileImageSize", profileImageSize.Value.ToString(CultureInfo.InvariantCulture));
        }

        if (maxResults.HasValue)
        {
            query.Add("maxResults", maxResults.Value.ToString(CultureInfo.InvariantCulture));
        }

        if (!string.IsNullOrWhiteSpace(pageToken))
        {
            query.Add("pageToken", pageToken);
        }

        Uri requestUri = Util.BuildUri(new("liveChat/messages", UriKind.Relative), query);
        HttpResponseMessage response = await YouTubeApi.PerformHttpRequest(
            HttpMethod.Get,
            requestUri,
            session,
            quotaOperation: "liveChatMessages.list",
            quotaCost: YouTubeQuotaCosts.LiveChatMessagesList,
            useApiKeyWhenNoToken: true).ConfigureAwait(false);

        return await response.ReadFromJsonAsync<LiveChatMessageListResponse>(YouTubeApi.SerializerOptions, session.CancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Posts a text message to a live chat via <c>liveChatMessages.insert</c>.
    /// </summary>
    /// <param name="session">The <see cref="YouTubeSession"/> authorizing the message post.</param>
    /// <param name="liveChatId">The target live chat ID.</param>
    /// <param name="messageText">The chat message text to send.</param>
    /// <param name="part">Comma-separated parts to include and return. Defaults to <c>snippet</c>.</param>
    /// <returns>The created <see cref="LiveChatMessage"/> resource.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>, or <paramref name="liveChatId"/> or <paramref name="messageText"/> is <see langword="null"/> or whitespace.</exception>
    /// <exception cref="InvalidOperationException">No valid user OAuth token is configured on <paramref name="session"/>.</exception>
    /// <remarks>
    /// <para>
    /// Quota cost: 20 units (<see cref="YouTubeQuotaCosts.LiveChatMessagesInsert"/>).
    /// </para>
    /// <para>
    /// Response Codes:
    /// <list type="table">
    /// <item>
    /// <term>200 OK</term>
    /// <description>Successfully posted the live chat message.</description>
    /// </item>
    /// <item>
    /// <term>403 Forbidden</term>
    /// <description>The user is banned, rate-limited, or lacks chat write permissions.</description>
    /// </item>
    /// </list>
    /// </para>
    /// </remarks>
    public static async Task<LiveChatMessage?> InsertAsync(
        YouTubeSession session,
        string liveChatId,
        string messageText,
        string? part = "snippet")
    {
        ArgumentNullException.ThrowIfNull(session);

        if (string.IsNullOrWhiteSpace(liveChatId))
        {
            throw new ArgumentNullException(nameof(liveChatId));
        }

        if (string.IsNullOrWhiteSpace(messageText))
        {
            throw new ArgumentNullException(nameof(messageText));
        }

        session.RequireUserToken(YouTubeScope.YouTube, YouTubeScope.YouTubeForceSsl);

        LiveChatMessageInsertRequest payload = new()
        {
            Snippet = new LiveChatMessageInsertSnippet
            {
                LiveChatId = liveChatId,
                Type = LiveChatMessageTypes.TextMessageEvent,
                TextMessageDetails = new LiveChatTextMessageDetails
                {
                    MessageText = messageText
                }
            }
        };

        NameValueCollection query = new()
        {
            { "part", string.IsNullOrWhiteSpace(part) ? "snippet" : part }
        };

        Uri requestUri = Util.BuildUri(new("liveChat/messages", UriKind.Relative), query);
        using JsonContent content = JsonContent.Create(payload, options: YouTubeApi.SerializerOptions);
        HttpResponseMessage response = await YouTubeApi.PerformHttpRequest(
            HttpMethod.Post,
            requestUri,
            session,
            content,
            quotaOperation: "liveChatMessages.insert",
            quotaCost: YouTubeQuotaCosts.LiveChatMessagesInsert).ConfigureAwait(false);

        return await response.ReadFromJsonAsync<LiveChatMessage>(YouTubeApi.SerializerOptions, session.CancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Deletes a live chat message via <c>liveChatMessages.delete</c>.
    /// </summary>
    /// <param name="session">The <see cref="YouTubeSession"/> authorizing the deletion.</param>
    /// <param name="messageId">The ID of the live chat message to delete.</param>
    /// <returns>A <see cref="JsonApiResponse"/> indicating the HTTP status of the deletion.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>, or <paramref name="messageId"/> is <see langword="null"/> or whitespace.</exception>
    /// <exception cref="InvalidOperationException">No valid user OAuth token is configured on <paramref name="session"/>.</exception>
    /// <remarks>
    /// <para>
    /// Quota cost: 20 units (<see cref="YouTubeQuotaCosts.LiveChatMessagesDelete"/>).
    /// </para>
    /// <para>
    /// Response Codes:
    /// <list type="table">
    /// <item>
    /// <term>204 No Content</term>
    /// <description>Successfully deleted the live chat message.</description>
    /// </item>
    /// <item>
    /// <term>403 Forbidden</term>
    /// <description>The authenticated user is not a moderator or owner of the chat.</description>
    /// </item>
    /// </list>
    /// </para>
    /// </remarks>
    public static async Task<JsonApiResponse?> DeleteAsync(YouTubeSession session, string messageId)
    {
        ArgumentNullException.ThrowIfNull(session);

        if (string.IsNullOrWhiteSpace(messageId))
        {
            throw new ArgumentNullException(nameof(messageId));
        }

        session.RequireUserToken(YouTubeScope.YouTube, YouTubeScope.YouTubeForceSsl);

        NameValueCollection query = new() { { "id", messageId } };
        Uri requestUri = Util.BuildUri(new("liveChat/messages", UriKind.Relative), query);

        HttpResponseMessage response = await YouTubeApi.PerformHttpRequest(
            HttpMethod.Delete,
            requestUri,
            session,
            quotaOperation: "liveChatMessages.delete",
            quotaCost: YouTubeQuotaCosts.LiveChatMessagesDelete).ConfigureAwait(false);

        return await response.ReadFromJsonAsync<JsonApiResponse>(YouTubeApi.SerializerOptions, session.CancellationToken).ConfigureAwait(false);
    }

    #endregion Public Methods
}
