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
using StreamActions.YouTube.Api.LiveChatBans.Objects;
using StreamActions.YouTube.Api.LiveChatMessages.Objects;
using StreamActions.YouTube.OAuth;
using System.Collections.Specialized;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace StreamActions.YouTube.Api.LiveChatBans;

/// <summary>
/// Represents a YouTube live chat ban resource and provides <c>liveChatBans.insert</c> and <c>liveChatBans.delete</c> operations.
/// </summary>
public sealed record LiveChatBan : YouTubeApiResponse
{
    #region Public Properties

    /// <summary>
    /// The ETag of this live chat ban resource.
    /// </summary>
    [JsonPropertyName("etag")]
    public string? ETag { get; init; }

    /// <summary>
    /// The unique ID of the live chat ban (used when deleting/unbanning via <see cref="DeleteAsync"/>).
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>
    /// The resource kind identifier (<c>youtube#liveChatBan</c>).
    /// </summary>
    [JsonPropertyName("kind")]
    public string? Kind { get; init; }

    /// <summary>
    /// Details identifying the live chat, banned user, ban type, and optional duration.
    /// </summary>
    [JsonPropertyName("snippet")]
    public LiveChatBanSnippet? Snippet { get; init; }

    #endregion Public Properties

    #region Public Methods

    /// <summary>
    /// Bans or times out a user in a YouTube live chat via <c>liveChatBans.insert</c>.
    /// </summary>
    /// <param name="session">The <see cref="YouTubeSession"/> authorizing the moderation action.</param>
    /// <param name="liveChatId">The target live chat ID.</param>
    /// <param name="bannedChannelId">The YouTube channel ID of the user to ban or time out.</param>
    /// <param name="banType">The ban type (<see cref="LiveChatBanTypes.Temporary"/> or <see cref="LiveChatBanTypes.Permanent"/>).</param>
    /// <param name="banDurationSeconds">Timeout duration in seconds; required and positive when <paramref name="banType"/> is <see cref="LiveChatBanTypes.Temporary"/>, and must be <see langword="null"/> for permanent bans.</param>
    /// <param name="part">Comma-separated resource parts. Defaults to <c>snippet</c>.</param>
    /// <returns>The created <see cref="LiveChatBan"/> resource.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>, or <paramref name="liveChatId"/> or <paramref name="bannedChannelId"/> is <see langword="null"/> or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="banType"/> is invalid, or <paramref name="banDurationSeconds"/> is inconsistent with <paramref name="banType"/>.</exception>
    /// <exception cref="InvalidOperationException">No valid user OAuth token is configured on <paramref name="session"/>.</exception>
    /// <remarks>
    /// <para>
    /// Quota cost: 200 units (<see cref="YouTubeQuotaCosts.LiveChatBansInsert"/>).
    /// </para>
    /// <para>
    /// Response Codes:
    /// <list type="table">
    /// <item>
    /// <term>200 OK</term>
    /// <description>Successfully banned or timed out the user.</description>
    /// </item>
    /// <item>
    /// <term>403 Forbidden</term>
    /// <description>The authenticated user is not a moderator or owner, or attempted to ban a protected user.</description>
    /// </item>
    /// </list>
    /// </para>
    /// </remarks>
    public static async Task<LiveChatBan?> InsertAsync(
        YouTubeSession session,
        string liveChatId,
        string bannedChannelId,
        LiveChatBanTypes banType = LiveChatBanTypes.Permanent,
        ulong? banDurationSeconds = null,
        string? part = "snippet")
    {
        ArgumentNullException.ThrowIfNull(session);

        if (string.IsNullOrWhiteSpace(liveChatId))
        {
            throw new ArgumentNullException(nameof(liveChatId));
        }

        if (string.IsNullOrWhiteSpace(bannedChannelId))
        {
            throw new ArgumentNullException(nameof(bannedChannelId));
        }

        if (banType is not (LiveChatBanTypes.Permanent or LiveChatBanTypes.Temporary))
        {
            throw new ArgumentOutOfRangeException(nameof(banType), banType, "Ban type must be Permanent or Temporary.");
        }

        if (banType == LiveChatBanTypes.Temporary && (!banDurationSeconds.HasValue || banDurationSeconds.Value == 0))
        {
            throw new ArgumentOutOfRangeException(nameof(banDurationSeconds), banDurationSeconds, "banDurationSeconds must be a positive number of seconds for a temporary ban.");
        }

        if (banType == LiveChatBanTypes.Permanent && banDurationSeconds.HasValue)
        {
            throw new ArgumentOutOfRangeException(nameof(banDurationSeconds), banDurationSeconds, "banDurationSeconds cannot be set for a permanent ban.");
        }

        session.RequireUserToken(YouTubeScope.YouTube, YouTubeScope.YouTubeForceSsl);

        LiveChatBan payload = new()
        {
            Snippet = new LiveChatBanSnippet
            {
                LiveChatId = liveChatId,
                Type = banType,
                BanDurationSeconds = banDurationSeconds,
                BannedUserDetails = new YouTubeChannelProfileDetails
                {
                    ChannelId = bannedChannelId
                }
            }
        };

        NameValueCollection query = new()
        {
            { "part", string.IsNullOrWhiteSpace(part) ? "snippet" : part }
        };

        Uri requestUri = Util.BuildUri(new("liveChat/bans", UriKind.Relative), query);
        using JsonContent content = JsonContent.Create(payload, options: YouTubeApi.SerializerOptions);
        HttpResponseMessage response = await YouTubeApi.PerformHttpRequest(
            HttpMethod.Post,
            requestUri,
            session,
            content,
            quotaOperation: "liveChatBans.insert",
            quotaCost: YouTubeQuotaCosts.LiveChatBansInsert).ConfigureAwait(false);

        return await response.ReadFromJsonAsync<LiveChatBan>(YouTubeApi.SerializerOptions, session.CancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Removes a live chat ban (unbans a user) via <c>liveChatBans.delete</c>.
    /// </summary>
    /// <param name="session">The <see cref="YouTubeSession"/> authorizing the unban.</param>
    /// <param name="banId">The ID of the ban resource returned by <see cref="InsertAsync"/>.</param>
    /// <returns>A <see cref="JsonApiResponse"/> indicating the HTTP status of the deletion.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>, or <paramref name="banId"/> is <see langword="null"/> or whitespace.</exception>
    /// <exception cref="InvalidOperationException">No valid user OAuth token is configured on <paramref name="session"/>.</exception>
    /// <remarks>
    /// <para>
    /// Quota cost: 200 units (<see cref="YouTubeQuotaCosts.LiveChatBansDelete"/>).
    /// </para>
    /// <para>
    /// Response Codes:
    /// <list type="table">
    /// <item>
    /// <term>204 No Content</term>
    /// <description>Successfully removed the live chat ban.</description>
    /// </item>
    /// <item>
    /// <term>404 Not Found</term>
    /// <description>The specified ban ID does not exist.</description>
    /// </item>
    /// </list>
    /// </para>
    /// </remarks>
    public static async Task<JsonApiResponse?> DeleteAsync(YouTubeSession session, string banId)
    {
        ArgumentNullException.ThrowIfNull(session);

        if (string.IsNullOrWhiteSpace(banId))
        {
            throw new ArgumentNullException(nameof(banId));
        }

        session.RequireUserToken(YouTubeScope.YouTube, YouTubeScope.YouTubeForceSsl);

        NameValueCollection query = new() { { "id", banId } };
        Uri requestUri = Util.BuildUri(new("liveChat/bans", UriKind.Relative), query);

        HttpResponseMessage response = await YouTubeApi.PerformHttpRequest(
            HttpMethod.Delete,
            requestUri,
            session,
            quotaOperation: "liveChatBans.delete",
            quotaCost: YouTubeQuotaCosts.LiveChatBansDelete).ConfigureAwait(false);

        return await response.ReadFromJsonAsync<JsonApiResponse>(YouTubeApi.SerializerOptions, session.CancellationToken).ConfigureAwait(false);
    }

    #endregion Public Methods
}
