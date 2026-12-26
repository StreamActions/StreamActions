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
using StreamActions.YouTube.Api.LiveChatModerators.Objects;
using StreamActions.YouTube.OAuth;
using System.Collections.Specialized;
using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace StreamActions.YouTube.Api.LiveChatModerators;

/// <summary>
/// Represents a YouTube live chat moderator resource and provides <c>list</c>, <c>insert</c>, and <c>delete</c> operations.
/// </summary>
public sealed record LiveChatModerator : YouTubeApiResponse
{
    #region Public Properties

    /// <summary>
    /// The ETag of this live chat moderator resource.
    /// </summary>
    [JsonPropertyName("etag")]
    public string? ETag { get; init; }

    /// <summary>
    /// The unique ID assigned to this moderator assignment.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>
    /// The resource kind identifier (<c>youtube#liveChatModerator</c>).
    /// </summary>
    [JsonPropertyName("kind")]
    public string? Kind { get; init; }

    /// <summary>
    /// Details identifying the live chat and the moderator's YouTube channel.
    /// </summary>
    [JsonPropertyName("snippet")]
    public LiveChatModeratorSnippet? Snippet { get; init; }

    #endregion Public Properties

    #region Public Methods

    /// <summary>
    /// Lists moderators assigned to a live chat via <c>liveChatModerators.list</c>.
    /// </summary>
    /// <param name="session">The <see cref="YouTubeSession"/> authorizing the request.</param>
    /// <param name="liveChatId">The live chat ID.</param>
    /// <param name="part">Comma-separated resource parts. Defaults to <c>id,snippet</c>.</param>
    /// <param name="maxResults">Optional maximum results per page (1 to 50).</param>
    /// <param name="pageToken">Optional pagination token.</param>
    /// <returns>A <see cref="YouTubeListResponse{TItem}"/> containing matching <see cref="LiveChatModerator"/> records.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>, or <paramref name="liveChatId"/> is <see langword="null"/> or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxResults"/> is outside 1..50.</exception>
    /// <exception cref="InvalidOperationException">No valid user OAuth token is configured on <paramref name="session"/>.</exception>
    /// <remarks>
    /// <para>
    /// Quota cost: 50 units (<see cref="YouTubeQuotaCosts.LiveChatModeratorsList"/>).
    /// </para>
    /// <para>
    /// Response Codes:
    /// <list type="table">
    /// <item>
    /// <term>200 OK</term>
    /// <description>Successfully retrieved live chat moderators.</description>
    /// </item>
    /// <item>
    /// <term>403 Forbidden</term>
    /// <description>The authenticated user is not the live chat owner.</description>
    /// </item>
    /// </list>
    /// </para>
    /// </remarks>
    public static async Task<YouTubeListResponse<LiveChatModerator>?> GetAsync(
        YouTubeSession session,
        string liveChatId,
        string? part = "id,snippet",
        int? maxResults = null,
        string? pageToken = null)
    {
        ArgumentNullException.ThrowIfNull(session);

        if (string.IsNullOrWhiteSpace(liveChatId))
        {
            throw new ArgumentNullException(nameof(liveChatId));
        }

        if (maxResults is < 1 or > 50)
        {
            throw new ArgumentOutOfRangeException(nameof(maxResults), maxResults, "maxResults must be between 1 and 50.");
        }

        session.RequireUserToken(YouTubeScope.YouTubeReadonly, YouTubeScope.YouTube, YouTubeScope.YouTubeForceSsl);

        NameValueCollection query = new()
        {
            { "liveChatId", liveChatId },
            { "part", string.IsNullOrWhiteSpace(part) ? "id,snippet" : part }
        };

        if (maxResults.HasValue)
        {
            query.Add("maxResults", maxResults.Value.ToString(CultureInfo.InvariantCulture));
        }

        if (!string.IsNullOrWhiteSpace(pageToken))
        {
            query.Add("pageToken", pageToken);
        }

        Uri requestUri = Util.BuildUri(new("liveChat/moderators", UriKind.Relative), query);
        HttpResponseMessage response = await YouTubeApi.PerformHttpRequest(
            HttpMethod.Get,
            requestUri,
            session,
            quotaOperation: "liveChatModerators.list",
            quotaCost: YouTubeQuotaCosts.LiveChatModeratorsList).ConfigureAwait(false);

        return await response.ReadFromJsonAsync<YouTubeListResponse<LiveChatModerator>>(YouTubeApi.SerializerOptions, session.CancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Adds a moderator to a YouTube live chat via <c>liveChatModerators.insert</c>.
    /// </summary>
    /// <param name="session">The <see cref="YouTubeSession"/> authorizing the addition.</param>
    /// <param name="liveChatId">The target live chat ID.</param>
    /// <param name="moderatorChannelId">The YouTube channel ID of the user to promote to moderator.</param>
    /// <param name="part">Comma-separated resource parts. Defaults to <c>snippet</c>.</param>
    /// <returns>The created <see cref="LiveChatModerator"/> resource.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>, or <paramref name="liveChatId"/> or <paramref name="moderatorChannelId"/> is <see langword="null"/> or whitespace.</exception>
    /// <exception cref="InvalidOperationException">No valid user OAuth token is configured on <paramref name="session"/>.</exception>
    /// <remarks>
    /// <para>
    /// Quota cost: 200 units (<see cref="YouTubeQuotaCosts.LiveChatModeratorsInsert"/>).
    /// </para>
    /// <para>
    /// Response Codes:
    /// <list type="table">
    /// <item>
    /// <term>200 OK</term>
    /// <description>Successfully added the moderator.</description>
    /// </item>
    /// <item>
    /// <term>403 Forbidden</term>
    /// <description>The authenticated user is not the broadcast owner.</description>
    /// </item>
    /// </list>
    /// </para>
    /// </remarks>
    public static async Task<LiveChatModerator?> InsertAsync(
        YouTubeSession session,
        string liveChatId,
        string moderatorChannelId,
        string? part = "snippet")
    {
        ArgumentNullException.ThrowIfNull(session);

        if (string.IsNullOrWhiteSpace(liveChatId))
        {
            throw new ArgumentNullException(nameof(liveChatId));
        }

        if (string.IsNullOrWhiteSpace(moderatorChannelId))
        {
            throw new ArgumentNullException(nameof(moderatorChannelId));
        }

        session.RequireUserToken(YouTubeScope.YouTube, YouTubeScope.YouTubeForceSsl);

        LiveChatModerator payload = new()
        {
            Snippet = new LiveChatModeratorSnippet
            {
                LiveChatId = liveChatId,
                ModeratorDetails = new YouTubeChannelProfileDetails
                {
                    ChannelId = moderatorChannelId
                }
            }
        };

        NameValueCollection query = new()
        {
            { "part", string.IsNullOrWhiteSpace(part) ? "snippet" : part }
        };

        Uri requestUri = Util.BuildUri(new("liveChat/moderators", UriKind.Relative), query);
        using JsonContent content = JsonContent.Create(payload, options: YouTubeApi.SerializerOptions);
        HttpResponseMessage response = await YouTubeApi.PerformHttpRequest(
            HttpMethod.Post,
            requestUri,
            session,
            content,
            quotaOperation: "liveChatModerators.insert",
            quotaCost: YouTubeQuotaCosts.LiveChatModeratorsInsert).ConfigureAwait(false);

        return await response.ReadFromJsonAsync<LiveChatModerator>(YouTubeApi.SerializerOptions, session.CancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Removes a moderator from a YouTube live chat via <c>liveChatModerators.delete</c>.
    /// </summary>
    /// <param name="session">The <see cref="YouTubeSession"/> authorizing the removal.</param>
    /// <param name="moderatorId">The unique moderator assignment ID returned by <see cref="GetAsync"/> or <see cref="InsertAsync"/>.</param>
    /// <returns>A <see cref="JsonApiResponse"/> indicating the HTTP status of the deletion.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>, or <paramref name="moderatorId"/> is <see langword="null"/> or whitespace.</exception>
    /// <exception cref="InvalidOperationException">No valid user OAuth token is configured on <paramref name="session"/>.</exception>
    /// <remarks>
    /// <para>
    /// Quota cost: 200 units (<see cref="YouTubeQuotaCosts.LiveChatModeratorsDelete"/>).
    /// </para>
    /// <para>
    /// Response Codes:
    /// <list type="table">
    /// <item>
    /// <term>204 No Content</term>
    /// <description>Successfully removed the moderator.</description>
    /// </item>
    /// <item>
    /// <term>404 Not Found</term>
    /// <description>The specified moderator ID does not exist.</description>
    /// </item>
    /// </list>
    /// </para>
    /// </remarks>
    public static async Task<JsonApiResponse?> DeleteAsync(YouTubeSession session, string moderatorId)
    {
        ArgumentNullException.ThrowIfNull(session);

        if (string.IsNullOrWhiteSpace(moderatorId))
        {
            throw new ArgumentNullException(nameof(moderatorId));
        }

        session.RequireUserToken(YouTubeScope.YouTube, YouTubeScope.YouTubeForceSsl);

        NameValueCollection query = new() { { "id", moderatorId } };
        Uri requestUri = Util.BuildUri(new("liveChat/moderators", UriKind.Relative), query);

        HttpResponseMessage response = await YouTubeApi.PerformHttpRequest(
            HttpMethod.Delete,
            requestUri,
            session,
            quotaOperation: "liveChatModerators.delete",
            quotaCost: YouTubeQuotaCosts.LiveChatModeratorsDelete).ConfigureAwait(false);

        return await response.ReadFromJsonAsync<JsonApiResponse>(YouTubeApi.SerializerOptions, session.CancellationToken).ConfigureAwait(false);
    }

    #endregion Public Methods
}
