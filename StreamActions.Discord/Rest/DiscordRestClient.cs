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
using StreamActions.Discord.Exceptions;
using StreamActions.Discord.Models;
using StreamActions.Discord.RateLimiting;
using System.Collections.Specialized;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace StreamActions.Discord.Rest;

/// <summary>
/// Provides authenticated HTTP REST operations against the Discord v10 API with per-route, global, and workspace-isolated rate limiting.
/// </summary>
public sealed class DiscordRestClient : IDisposable
{
    #region Private Fields

    /// <summary>
    /// The authorization scheme applied to authenticated requests.
    /// </summary>
    private readonly DiscordAuthTypes _authType;

    /// <summary>
    /// The base API URI ending with a trailing slash.
    /// </summary>
    private readonly Uri _baseUri;

    /// <summary>
    /// The HTTP client used to issue REST requests.
    /// </summary>
    private readonly HttpClient _httpClient;

    /// <summary>
    /// Indicates whether <see cref="_httpClient"/> was created internally and should be disposed with this client.
    /// </summary>
    private readonly bool _ownsHttpClient;

    /// <summary>
    /// The rate limiter coordinating per-route, global bot, and per-workspace quotas.
    /// </summary>
    private readonly DiscordRateLimiter _rateLimiter;

    /// <summary>
    /// The time provider used for <c>429 Retry-After</c> delays and rate limiting.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// The raw bot or OAuth2 bearer token, if configured.
    /// </summary>
    private readonly string? _token;

    /// <summary>
    /// The stable non-secret scope key derived from <see cref="_token"/> for global rate-limit tracking.
    /// </summary>
    private readonly string? _tokenScopeKey;

    /// <summary>
    /// The <c>User-Agent</c> header applied to outbound requests.
    /// </summary>
    private readonly string _userAgent;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordRestClient"/> class.
    /// </summary>
    /// <param name="options">Optional configuration for token, authorization type, base URI, HTTP client, and rate limiter.</param>
    public DiscordRestClient(DiscordRestClientOptions? options = null)
    {
        DiscordRestClientOptions resolved = options ?? new DiscordRestClientOptions();
        this._authType = resolved.AuthType ?? DiscordAuthTypes.Bot;
        this._token = string.IsNullOrWhiteSpace(resolved.Token) ? null : resolved.Token;
        this._tokenScopeKey = ComputeTokenScopeKey(this._authType, this._token);
        this._timeProvider = resolved.TimeProvider ?? TimeProvider.System;
        this._rateLimiter = resolved.RateLimiter ?? new DiscordRateLimiter(new DiscordRateLimitOptions
        {
            TimeProvider = this._timeProvider
        });
        this._userAgent = string.IsNullOrWhiteSpace(resolved.UserAgent)
            ? DiscordApiConstants.DefaultUserAgent
            : resolved.UserAgent;

        Uri rawBaseUri = resolved.BaseUri ?? new Uri(DiscordApiConstants.DefaultApiBaseAddress);
        string baseUriString = rawBaseUri.AbsoluteUri.EndsWith('/') ? rawBaseUri.AbsoluteUri : $"{rawBaseUri.AbsoluteUri}/";
        this._baseUri = new Uri(baseUriString, UriKind.Absolute);

        if (resolved.HttpClient is not null)
        {
            this._httpClient = resolved.HttpClient;
            this._ownsHttpClient = false;
        }
        else
        {
            this._httpClient = CreatePooledHttpClient();
            this._ownsHttpClient = true;
        }
    }

    #endregion Public Constructors

    #region Public Properties

    /// <summary>
    /// Gets the configured base URI for Discord REST API calls.
    /// </summary>
    public Uri BaseUri => this._baseUri;

    /// <summary>
    /// Gets the <see cref="DiscordRateLimiter"/> used by this client.
    /// </summary>
    public DiscordRateLimiter RateLimiter => this._rateLimiter;

    #endregion Public Properties

    #region Public Methods - Messages

    /// <summary>
    /// Deletes multiple messages (2 to 100) in a single channel request.
    /// </summary>
    /// <param name="channelId">The target channel snowflake ID.</param>
    /// <param name="messageIds">The snowflake IDs of 2 to 100 messages to delete.</param>
    /// <param name="auditLogReason">Optional audit log reason attached via <c>X-Audit-Log-Reason</c>.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>204 No Content</c>, <c>400 Bad Request</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="channelId"/> or <paramref name="messageIds"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="messageIds"/> contains fewer than 2 or more than 100 IDs.</exception>
    /// <exception cref="DiscordApiException">Discord returned a non-success HTTP status code.</exception>
    public Task BulkDeleteMessagesAsync(
        string channelId,
        IReadOnlyList<string> messageIds,
        string? auditLogReason = null,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(channelId, nameof(channelId));
        ArgumentNullException.ThrowIfNull(messageIds);
        if (messageIds.Count is < 2 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(messageIds), messageIds.Count, "Bulk delete requires between 2 and 100 message IDs.");
        }

        object payload = new { messages = messageIds };
        return this.SendNoContentAsync(
            HttpMethod.Post,
            $"POST:/channels/{channelId}/messages/bulk-delete",
            $"channels/{channelId}/messages/bulk-delete",
            payload,
            auditLogReason,
            includeAuth: true,
            workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Adds a reaction emoji to a message as the current bot user.
    /// </summary>
    /// <param name="channelId">The channel snowflake ID.</param>
    /// <param name="messageId">The message snowflake ID.</param>
    /// <param name="emoji">The URL-safe or raw Unicode / <c>name:id</c> emoji identifier.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>204 No Content</c>, <c>400 Bad Request</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task CreateReactionAsync(
        string channelId,
        string messageId,
        string emoji,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(channelId, nameof(channelId));
        _ = DiscordSnowflake.Validate(messageId, nameof(messageId));
        if (string.IsNullOrWhiteSpace(emoji))
        {
            throw new ArgumentNullException(nameof(emoji));
        }

        string encodedEmoji = Uri.EscapeDataString(emoji);
        return this.SendNoContentAsync(
            HttpMethod.Put,
            $"PUT:/channels/{channelId}/messages/reactions/@me",
            $"channels/{channelId}/messages/{messageId}/reactions/{encodedEmoji}/@me",
            body: null,
            auditLogReason: null,
            includeAuth: true,
            workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Deletes a message from a channel.
    /// </summary>
    /// <param name="channelId">The channel snowflake ID.</param>
    /// <param name="messageId">The message snowflake ID.</param>
    /// <param name="auditLogReason">Optional audit log reason attached via <c>X-Audit-Log-Reason</c>.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>204 No Content</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task DeleteMessageAsync(
        string channelId,
        string messageId,
        string? auditLogReason = null,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(channelId, nameof(channelId));
        _ = DiscordSnowflake.Validate(messageId, nameof(messageId));

        return this.SendNoContentAsync(
            HttpMethod.Delete,
            $"DELETE:/channels/{channelId}/messages",
            $"channels/{channelId}/messages/{messageId}",
            body: null,
            auditLogReason,
            includeAuth: true,
            workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Deletes the current bot user's reaction emoji from a message.
    /// </summary>
    /// <param name="channelId">The channel snowflake ID.</param>
    /// <param name="messageId">The message snowflake ID.</param>
    /// <param name="emoji">The Unicode emoji or <c>name:id</c> custom emoji identifier.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>204 No Content</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task DeleteOwnReactionAsync(
        string channelId,
        string messageId,
        string emoji,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(channelId, nameof(channelId));
        _ = DiscordSnowflake.Validate(messageId, nameof(messageId));
        if (string.IsNullOrWhiteSpace(emoji))
        {
            throw new ArgumentNullException(nameof(emoji));
        }

        string encodedEmoji = Uri.EscapeDataString(emoji);
        return this.SendNoContentAsync(
            HttpMethod.Delete,
            $"DELETE:/channels/{channelId}/messages/reactions/@me",
            $"channels/{channelId}/messages/{messageId}/reactions/{encodedEmoji}/@me",
            body: null,
            auditLogReason: null,
            includeAuth: true,
            workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Deletes another user's reaction emoji from a message.
    /// </summary>
    /// <param name="channelId">The channel snowflake ID.</param>
    /// <param name="messageId">The message snowflake ID.</param>
    /// <param name="emoji">The Unicode emoji or <c>name:id</c> custom emoji identifier.</param>
    /// <param name="userId">The reacting user's snowflake ID.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>204 No Content</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task DeleteUserReactionAsync(
        string channelId,
        string messageId,
        string emoji,
        string userId,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(channelId, nameof(channelId));
        _ = DiscordSnowflake.Validate(messageId, nameof(messageId));
        _ = DiscordSnowflake.Validate(userId, nameof(userId));
        if (string.IsNullOrWhiteSpace(emoji))
        {
            throw new ArgumentNullException(nameof(emoji));
        }

        string encodedEmoji = Uri.EscapeDataString(emoji);
        return this.SendNoContentAsync(
            HttpMethod.Delete,
            $"DELETE:/channels/{channelId}/messages/reactions/user",
            $"channels/{channelId}/messages/{messageId}/reactions/{encodedEmoji}/{userId}",
            body: null,
            auditLogReason: null,
            includeAuth: true,
            workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Edits a previously sent message in a channel.
    /// </summary>
    /// <param name="channelId">The channel snowflake ID.</param>
    /// <param name="messageId">The message snowflake ID.</param>
    /// <param name="request">The message edit payload.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>The updated <see cref="DiscordMessage"/>.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>200 OK</c>, <c>400 Bad Request</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task<DiscordMessage> EditMessageAsync(
        string channelId,
        string messageId,
        DiscordEditMessageRequest request,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(channelId, nameof(channelId));
        _ = DiscordSnowflake.Validate(messageId, nameof(messageId));
        ArgumentNullException.ThrowIfNull(request);

        return this.SendRequiredAsync<DiscordMessage>(
            HttpMethod.Patch,
            $"PATCH:/channels/{channelId}/messages",
            $"channels/{channelId}/messages/{messageId}",
            request,
            auditLogReason: null,
            includeAuth: true,
            workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Retrieves a specific message from a channel.
    /// </summary>
    /// <param name="channelId">The channel snowflake ID.</param>
    /// <param name="messageId">The message snowflake ID.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>The retrieved <see cref="DiscordMessage"/>.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>200 OK</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task<DiscordMessage> GetMessageAsync(
        string channelId,
        string messageId,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(channelId, nameof(channelId));
        _ = DiscordSnowflake.Validate(messageId, nameof(messageId));

        return this.SendRequiredAsync<DiscordMessage>(
            HttpMethod.Get,
            $"GET:/channels/{channelId}/messages",
            $"channels/{channelId}/messages/{messageId}",
            body: null,
            auditLogReason: null,
            includeAuth: true,
            workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Pins a message in a channel.
    /// </summary>
    /// <param name="channelId">The channel snowflake ID.</param>
    /// <param name="messageId">The message snowflake ID.</param>
    /// <param name="auditLogReason">Optional audit log reason attached via <c>X-Audit-Log-Reason</c>.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>204 No Content</c>, <c>400 Bad Request</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task PinMessageAsync(
        string channelId,
        string messageId,
        string? auditLogReason = null,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(channelId, nameof(channelId));
        _ = DiscordSnowflake.Validate(messageId, nameof(messageId));

        return this.SendNoContentAsync(
            HttpMethod.Put,
            $"PUT:/channels/{channelId}/pins",
            $"channels/{channelId}/pins/{messageId}",
            body: null,
            auditLogReason,
            includeAuth: true,
            workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Posts a message to a Discord guild text, announcement, or thread channel.
    /// </summary>
    /// <param name="channelId">The target channel snowflake ID.</param>
    /// <param name="request">The message creation payload.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>The created <see cref="DiscordMessage"/>.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>200 OK</c>, <c>400 Bad Request</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task<DiscordMessage> SendMessageAsync(
        string channelId,
        DiscordCreateMessageRequest request,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(channelId, nameof(channelId));
        ArgumentNullException.ThrowIfNull(request);

        return this.SendRequiredAsync<DiscordMessage>(
            HttpMethod.Post,
            $"POST:/channels/{channelId}/messages",
            $"channels/{channelId}/messages",
            request,
            auditLogReason: null,
            includeAuth: true,
            workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Unpins a message in a channel.
    /// </summary>
    /// <param name="channelId">The channel snowflake ID.</param>
    /// <param name="messageId">The message snowflake ID.</param>
    /// <param name="auditLogReason">Optional audit log reason attached via <c>X-Audit-Log-Reason</c>.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>204 No Content</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task UnpinMessageAsync(
        string channelId,
        string messageId,
        string? auditLogReason = null,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(channelId, nameof(channelId));
        _ = DiscordSnowflake.Validate(messageId, nameof(messageId));

        return this.SendNoContentAsync(
            HttpMethod.Delete,
            $"DELETE:/channels/{channelId}/pins",
            $"channels/{channelId}/pins/{messageId}",
            body: null,
            auditLogReason,
            includeAuth: true,
            workspaceKey,
            cancellationToken);
    }

    #endregion Public Methods - Messages

    #region Public Methods - Channels

    /// <summary>
    /// Retrieves a channel or thread object by snowflake ID.
    /// </summary>
    /// <param name="channelId">The channel snowflake ID.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>The <see cref="DiscordChannel"/>.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>200 OK</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task<DiscordChannel> GetChannelAsync(
        string channelId,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(channelId, nameof(channelId));

        return this.SendRequiredAsync<DiscordChannel>(
            HttpMethod.Get,
            $"GET:/channels/{channelId}",
            $"channels/{channelId}",
            body: null,
            auditLogReason: null,
            includeAuth: true,
            workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Lists all channels belonging to a guild.
    /// </summary>
    /// <param name="guildId">The guild snowflake ID.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>The guild's <see cref="DiscordChannel"/> list.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>200 OK</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task<IReadOnlyList<DiscordChannel>> GetGuildChannelsAsync(
        string guildId,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(guildId, nameof(guildId));

        return this.SendRequiredAsync<IReadOnlyList<DiscordChannel>>(
            HttpMethod.Get,
            $"GET:/guilds/{guildId}/channels",
            $"guilds/{guildId}/channels",
            body: null,
            auditLogReason: null,
            includeAuth: true,
            workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Updates a channel's settings (name, topic, slowmode, thread lock/archive, and related properties).
    /// </summary>
    /// <param name="channelId">The channel snowflake ID.</param>
    /// <param name="request">The channel modification payload.</param>
    /// <param name="auditLogReason">Optional audit log reason attached via <c>X-Audit-Log-Reason</c>.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>The updated <see cref="DiscordChannel"/>.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>200 OK</c>, <c>400 Bad Request</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task<DiscordChannel> ModifyChannelAsync(
        string channelId,
        DiscordModifyChannelRequest request,
        string? auditLogReason = null,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(channelId, nameof(channelId));
        ArgumentNullException.ThrowIfNull(request);

        return this.SendRequiredAsync<DiscordChannel>(
            HttpMethod.Patch,
            $"PATCH:/channels/{channelId}",
            $"channels/{channelId}",
            request,
            auditLogReason,
            includeAuth: true,
            workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Sets per-user slowmode delay on a channel (<c>0</c> to <c>21600</c> seconds).
    /// </summary>
    /// <param name="channelId">The channel snowflake ID.</param>
    /// <param name="rateLimitPerUserSeconds">The slowmode delay in seconds (<c>0</c> disables slowmode; maximum <c>21600</c>).</param>
    /// <param name="auditLogReason">Optional audit log reason attached via <c>X-Audit-Log-Reason</c>.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>The updated <see cref="DiscordChannel"/>.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>200 OK</c>, <c>400 Bad Request</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="rateLimitPerUserSeconds"/> is outside <c>[0, 21600]</c>.</exception>
    public Task<DiscordChannel> SetChannelSlowmodeAsync(
        string channelId,
        int rateLimitPerUserSeconds,
        string? auditLogReason = null,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        if (rateLimitPerUserSeconds is < 0 or > 21600)
        {
            throw new ArgumentOutOfRangeException(nameof(rateLimitPerUserSeconds), rateLimitPerUserSeconds, "Slowmode delay must be between 0 and 21600 seconds.");
        }

        return this.ModifyChannelAsync(
            channelId,
            new DiscordModifyChannelRequest { RateLimitPerUser = rateLimitPerUserSeconds },
            auditLogReason,
            workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Starts a new thread attached to an existing message.
    /// </summary>
    /// <param name="channelId">The parent channel snowflake ID.</param>
    /// <param name="messageId">The starter message snowflake ID.</param>
    /// <param name="request">The thread creation payload.</param>
    /// <param name="auditLogReason">Optional audit log reason attached via <c>X-Audit-Log-Reason</c>.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>The created thread <see cref="DiscordChannel"/>.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>201 Created</c>, <c>400 Bad Request</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task<DiscordChannel> StartThreadFromMessageAsync(
        string channelId,
        string messageId,
        DiscordStartThreadRequest request,
        string? auditLogReason = null,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(channelId, nameof(channelId));
        _ = DiscordSnowflake.Validate(messageId, nameof(messageId));
        ArgumentNullException.ThrowIfNull(request);

        return this.SendRequiredAsync<DiscordChannel>(
            HttpMethod.Post,
            $"POST:/channels/{channelId}/messages/threads",
            $"channels/{channelId}/messages/{messageId}/threads",
            request,
            auditLogReason,
            includeAuth: true,
            workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Starts a new thread without an existing starter message.
    /// </summary>
    /// <param name="channelId">The parent channel snowflake ID.</param>
    /// <param name="request">The thread creation payload.</param>
    /// <param name="auditLogReason">Optional audit log reason attached via <c>X-Audit-Log-Reason</c>.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>The created thread <see cref="DiscordChannel"/>.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>201 Created</c>, <c>400 Bad Request</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task<DiscordChannel> StartThreadWithoutMessageAsync(
        string channelId,
        DiscordStartThreadRequest request,
        string? auditLogReason = null,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(channelId, nameof(channelId));
        ArgumentNullException.ThrowIfNull(request);

        return this.SendRequiredAsync<DiscordChannel>(
            HttpMethod.Post,
            $"POST:/channels/{channelId}/threads",
            $"channels/{channelId}/threads",
            request,
            auditLogReason,
            includeAuth: true,
            workspaceKey,
            cancellationToken);
    }

    #endregion Public Methods - Channels

    #region Public Methods - Guilds

    /// <summary>
    /// Assigns a role to a guild member.
    /// </summary>
    /// <param name="guildId">The guild snowflake ID.</param>
    /// <param name="userId">The user snowflake ID.</param>
    /// <param name="roleId">The role snowflake ID.</param>
    /// <param name="auditLogReason">Optional audit log reason attached via <c>X-Audit-Log-Reason</c>.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>204 No Content</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task AddGuildMemberRoleAsync(
        string guildId,
        string userId,
        string roleId,
        string? auditLogReason = null,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(guildId, nameof(guildId));
        _ = DiscordSnowflake.Validate(userId, nameof(userId));
        _ = DiscordSnowflake.Validate(roleId, nameof(roleId));

        return this.SendNoContentAsync(
            HttpMethod.Put,
            $"PUT:/guilds/{guildId}/members/roles",
            $"guilds/{guildId}/members/{userId}/roles/{roleId}",
            body: null,
            auditLogReason,
            includeAuth: true,
            workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Bans a member from a guild and optionally deletes recent messages.
    /// </summary>
    /// <param name="guildId">The guild snowflake ID.</param>
    /// <param name="userId">The user snowflake ID.</param>
    /// <param name="deleteMessageSeconds">Optional number of seconds of recent messages to delete (<c>0</c> to <c>604800</c>).</param>
    /// <param name="auditLogReason">Optional audit log reason attached via <c>X-Audit-Log-Reason</c>.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>204 No Content</c>, <c>400 Bad Request</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task BanGuildMemberAsync(
        string guildId,
        string userId,
        int? deleteMessageSeconds = null,
        string? auditLogReason = null,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(guildId, nameof(guildId));
        _ = DiscordSnowflake.Validate(userId, nameof(userId));
        if (deleteMessageSeconds is < 0 or > 604800)
        {
            throw new ArgumentOutOfRangeException(nameof(deleteMessageSeconds), deleteMessageSeconds, "Delete message seconds must be between 0 and 604800.");
        }

        object? payload = deleteMessageSeconds.HasValue
            ? new { delete_message_seconds = deleteMessageSeconds.Value }
            : null;

        return this.SendNoContentAsync(
            HttpMethod.Put,
            $"PUT:/guilds/{guildId}/bans",
            $"guilds/{guildId}/bans/{userId}",
            payload,
            auditLogReason,
            includeAuth: true,
            workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Retrieves a guild object by snowflake ID.
    /// </summary>
    /// <param name="guildId">The guild snowflake ID.</param>
    /// <param name="withCounts">Whether to include approximate member and presence counts.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>The <see cref="DiscordGuild"/>.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>200 OK</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task<DiscordGuild> GetGuildAsync(
        string guildId,
        bool withCounts = false,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(guildId, nameof(guildId));

        NameValueCollection query = [];
        if (withCounts)
        {
            query.Add("with_counts", "true");
        }

        string path = BuildRelativePath($"guilds/{guildId}", query);
        return this.SendRequiredAsync<DiscordGuild>(
            HttpMethod.Get,
            $"GET:/guilds/{guildId}",
            path,
            body: null,
            auditLogReason: null,
            includeAuth: true,
            workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Retrieves a single member of a guild.
    /// </summary>
    /// <param name="guildId">The guild snowflake ID.</param>
    /// <param name="userId">The user snowflake ID.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>The <see cref="DiscordGuildMember"/>.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>200 OK</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task<DiscordGuildMember> GetGuildMemberAsync(
        string guildId,
        string userId,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(guildId, nameof(guildId));
        _ = DiscordSnowflake.Validate(userId, nameof(userId));

        return this.SendRequiredAsync<DiscordGuildMember>(
            HttpMethod.Get,
            $"GET:/guilds/{guildId}/members",
            $"guilds/{guildId}/members/{userId}",
            body: null,
            auditLogReason: null,
            includeAuth: true,
            workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Retrieves all roles defined in a guild.
    /// </summary>
    /// <param name="guildId">The guild snowflake ID.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>The list of <see cref="DiscordRole"/> entries.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>200 OK</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task<IReadOnlyList<DiscordRole>> GetGuildRolesAsync(
        string guildId,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(guildId, nameof(guildId));

        return this.SendRequiredAsync<IReadOnlyList<DiscordRole>>(
            HttpMethod.Get,
            $"GET:/guilds/{guildId}/roles",
            $"guilds/{guildId}/roles",
            body: null,
            auditLogReason: null,
            includeAuth: true,
            workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Kicks (removes) a member from a guild.
    /// </summary>
    /// <param name="guildId">The guild snowflake ID.</param>
    /// <param name="userId">The user snowflake ID.</param>
    /// <param name="auditLogReason">Optional audit log reason attached via <c>X-Audit-Log-Reason</c>.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>204 No Content</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task KickGuildMemberAsync(
        string guildId,
        string userId,
        string? auditLogReason = null,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(guildId, nameof(guildId));
        _ = DiscordSnowflake.Validate(userId, nameof(userId));

        return this.SendNoContentAsync(
            HttpMethod.Delete,
            $"DELETE:/guilds/{guildId}/members",
            $"guilds/{guildId}/members/{userId}",
            body: null,
            auditLogReason,
            includeAuth: true,
            workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Lists a page of guild members using cursor pagination instead of full-guild Gateway chunking.
    /// </summary>
    /// <param name="guildId">The guild snowflake ID.</param>
    /// <param name="limit">Maximum number of members to return (<c>1</c> to <c>1000</c>).</param>
    /// <param name="after">Return members with user IDs after this snowflake ID.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>A list of <see cref="DiscordGuildMember"/> objects.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>200 OK</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task<IReadOnlyList<DiscordGuildMember>> ListGuildMembersAsync(
        string guildId,
        int? limit = null,
        string? after = null,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(guildId, nameof(guildId));
        if (limit is < 1 or > 1000)
        {
            throw new ArgumentOutOfRangeException(nameof(limit), limit, "Member list limit must be between 1 and 1000.");
        }

        NameValueCollection query = [];
        if (limit.HasValue)
        {
            query.Add("limit", limit.Value.ToString(CultureInfo.InvariantCulture));
        }

        if (!string.IsNullOrWhiteSpace(after))
        {
            _ = DiscordSnowflake.Validate(after, nameof(after));
            query.Add("after", after);
        }

        string path = BuildRelativePath($"guilds/{guildId}/members", query);
        return this.SendRequiredAsync<IReadOnlyList<DiscordGuildMember>>(
            HttpMethod.Get,
            $"GET:/guilds/{guildId}/members/list",
            path,
            body: null,
            auditLogReason: null,
            includeAuth: true,
            workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Removes a role from a guild member.
    /// </summary>
    /// <param name="guildId">The guild snowflake ID.</param>
    /// <param name="userId">The user snowflake ID.</param>
    /// <param name="roleId">The role snowflake ID.</param>
    /// <param name="auditLogReason">Optional audit log reason attached via <c>X-Audit-Log-Reason</c>.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>204 No Content</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task RemoveGuildMemberRoleAsync(
        string guildId,
        string userId,
        string roleId,
        string? auditLogReason = null,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(guildId, nameof(guildId));
        _ = DiscordSnowflake.Validate(userId, nameof(userId));
        _ = DiscordSnowflake.Validate(roleId, nameof(roleId));

        return this.SendNoContentAsync(
            HttpMethod.Delete,
            $"DELETE:/guilds/{guildId}/members/roles",
            $"guilds/{guildId}/members/{userId}/roles/{roleId}",
            body: null,
            auditLogReason,
            includeAuth: true,
            workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Times out or clears a timeout for a guild member by setting <c>communication_disabled_until</c>.
    /// </summary>
    /// <param name="guildId">The guild snowflake ID.</param>
    /// <param name="userId">The user snowflake ID.</param>
    /// <param name="communicationDisabledUntil">The UTC timestamp until which communication is disabled, or <see langword="null"/> to remove an active timeout.</param>
    /// <param name="auditLogReason">Optional audit log reason attached via <c>X-Audit-Log-Reason</c>.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>The updated <see cref="DiscordGuildMember"/>.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>200 OK</c>, <c>400 Bad Request</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task<DiscordGuildMember> TimeoutGuildMemberAsync(
        string guildId,
        string userId,
        DateTimeOffset? communicationDisabledUntil,
        string? auditLogReason = null,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(guildId, nameof(guildId));
        _ = DiscordSnowflake.Validate(userId, nameof(userId));

        Dictionary<string, object?> payload = new(StringComparer.Ordinal)
        {
            ["communication_disabled_until"] = communicationDisabledUntil?.UtcDateTime.ToString("O", CultureInfo.InvariantCulture)
        };

        return this.SendRequiredAsync<DiscordGuildMember>(
            HttpMethod.Patch,
            $"PATCH:/guilds/{guildId}/members",
            $"guilds/{guildId}/members/{userId}",
            payload,
            auditLogReason,
            includeAuth: true,
            workspaceKey,
            cancellationToken,
            omitNullValues: false);
    }

    /// <summary>
    /// Removes a ban for a user from a guild.
    /// </summary>
    /// <param name="guildId">The guild snowflake ID.</param>
    /// <param name="userId">The user snowflake ID.</param>
    /// <param name="auditLogReason">Optional audit log reason attached via <c>X-Audit-Log-Reason</c>.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>204 No Content</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task UnbanGuildMemberAsync(
        string guildId,
        string userId,
        string? auditLogReason = null,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(guildId, nameof(guildId));
        _ = DiscordSnowflake.Validate(userId, nameof(userId));

        return this.SendNoContentAsync(
            HttpMethod.Delete,
            $"DELETE:/guilds/{guildId}/bans",
            $"guilds/{guildId}/bans/{userId}",
            body: null,
            auditLogReason,
            includeAuth: true,
            workspaceKey,
            cancellationToken);
    }

    #endregion Public Methods - Guilds

    #region Public Methods - Audit Log & AutoMod

    /// <summary>
    /// Retrieves filtered audit log entries for a guild.
    /// </summary>
    /// <param name="guildId">The guild snowflake ID.</param>
    /// <param name="userId">Optional filter for entries performed by this actor user ID.</param>
    /// <param name="actionType">Optional Discord audit log action type integer filter.</param>
    /// <param name="before">Optional cursor returning entries before this entry ID.</param>
    /// <param name="after">Optional cursor returning entries after this entry ID.</param>
    /// <param name="limit">Optional maximum entry count (<c>1</c> to <c>100</c>).</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>The <see cref="DiscordAuditLog"/> payload.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>200 OK</c>, <c>400 Bad Request</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task<DiscordAuditLog> GetGuildAuditLogAsync(
        string guildId,
        string? userId = null,
        int? actionType = null,
        string? before = null,
        string? after = null,
        int? limit = null,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(guildId, nameof(guildId));
        if (limit is < 1 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(limit), limit, "Audit log limit must be between 1 and 100.");
        }

        NameValueCollection query = [];
        if (!string.IsNullOrWhiteSpace(userId))
        {
            _ = DiscordSnowflake.Validate(userId, nameof(userId));
            query.Add("user_id", userId);
        }

        if (actionType.HasValue)
        {
            query.Add("action_type", actionType.Value.ToString(CultureInfo.InvariantCulture));
        }

        if (!string.IsNullOrWhiteSpace(before))
        {
            _ = DiscordSnowflake.Validate(before, nameof(before));
            query.Add("before", before);
        }

        if (!string.IsNullOrWhiteSpace(after))
        {
            _ = DiscordSnowflake.Validate(after, nameof(after));
            query.Add("after", after);
        }

        if (limit.HasValue)
        {
            query.Add("limit", limit.Value.ToString(CultureInfo.InvariantCulture));
        }

        string path = BuildRelativePath($"guilds/{guildId}/audit-logs", query);
        return this.SendRequiredAsync<DiscordAuditLog>(
            HttpMethod.Get,
            $"GET:/guilds/{guildId}/audit-logs",
            path,
            body: null,
            auditLogReason: null,
            includeAuth: true,
            workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Retrieves a single Auto Moderation rule for a guild.
    /// </summary>
    /// <param name="guildId">The guild snowflake ID.</param>
    /// <param name="ruleId">The Auto Moderation rule snowflake ID.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>The <see cref="DiscordAutoModerationRule"/>.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>200 OK</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task<DiscordAutoModerationRule> GetAutoModerationRuleAsync(
        string guildId,
        string ruleId,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(guildId, nameof(guildId));
        _ = DiscordSnowflake.Validate(ruleId, nameof(ruleId));

        return this.SendRequiredAsync<DiscordAutoModerationRule>(
            HttpMethod.Get,
            $"GET:/guilds/{guildId}/auto-moderation/rules",
            $"guilds/{guildId}/auto-moderation/rules/{ruleId}",
            body: null,
            auditLogReason: null,
            includeAuth: true,
            workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Lists all Auto Moderation rules configured for a guild.
    /// </summary>
    /// <param name="guildId">The guild snowflake ID.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>The guild's <see cref="DiscordAutoModerationRule"/> list.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>200 OK</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task<IReadOnlyList<DiscordAutoModerationRule>> ListAutoModerationRulesAsync(
        string guildId,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(guildId, nameof(guildId));

        return this.SendRequiredAsync<IReadOnlyList<DiscordAutoModerationRule>>(
            HttpMethod.Get,
            $"GET:/guilds/{guildId}/auto-moderation/rules",
            $"guilds/{guildId}/auto-moderation/rules",
            body: null,
            auditLogReason: null,
            includeAuth: true,
            workspaceKey,
            cancellationToken);
    }

    #endregion Public Methods - Audit Log & AutoMod

    #region Public Methods - Guild-Scoped Webhooks

    /// <summary>
    /// Creates an incoming webhook in a guild channel.
    /// </summary>
    /// <param name="channelId">The target channel snowflake ID.</param>
    /// <param name="request">The webhook creation payload.</param>
    /// <param name="auditLogReason">Optional audit log reason attached via <c>X-Audit-Log-Reason</c>.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>The newly created <see cref="DiscordWebhook"/> including its execution token.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>200 OK</c>, <c>400 Bad Request</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task<DiscordWebhook> CreateWebhookAsync(
        string channelId,
        DiscordCreateWebhookRequest request,
        string? auditLogReason = null,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(channelId, nameof(channelId));
        ArgumentNullException.ThrowIfNull(request);

        return this.SendRequiredAsync<DiscordWebhook>(
            HttpMethod.Post,
            $"POST:/channels/{channelId}/webhooks",
            $"channels/{channelId}/webhooks",
            request,
            auditLogReason,
            includeAuth: true,
            workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Deletes a webhook permanently using bot authentication.
    /// </summary>
    /// <param name="webhookId">The webhook snowflake ID.</param>
    /// <param name="auditLogReason">Optional audit log reason attached via <c>X-Audit-Log-Reason</c>.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>204 No Content</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task DeleteWebhookAsync(
        string webhookId,
        string? auditLogReason = null,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(webhookId, nameof(webhookId));

        return this.SendNoContentAsync(
            HttpMethod.Delete,
            $"DELETE:/webhooks/{webhookId}",
            $"webhooks/{webhookId}",
            body: null,
            auditLogReason,
            includeAuth: true,
            workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Deletes a message previously sent by a webhook.
    /// </summary>
    /// <param name="webhookId">The webhook snowflake ID.</param>
    /// <param name="webhookToken">The webhook execution token.</param>
    /// <param name="messageId">The message snowflake ID.</param>
    /// <param name="threadId">Optional thread ID if the message is inside a thread.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>204 No Content</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task DeleteWebhookMessageAsync(
        string webhookId,
        string webhookToken,
        string messageId,
        string? threadId = null,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(webhookId, nameof(webhookId));
        if (string.IsNullOrWhiteSpace(webhookToken))
        {
            throw new ArgumentNullException(nameof(webhookToken));
        }

        _ = DiscordSnowflake.Validate(messageId, nameof(messageId));

        NameValueCollection query = [];
        if (!string.IsNullOrWhiteSpace(threadId))
        {
            _ = DiscordSnowflake.Validate(threadId, nameof(threadId));
            query.Add("thread_id", threadId);
        }

        string path = BuildRelativePath($"webhooks/{webhookId}/{Uri.EscapeDataString(webhookToken)}/messages/{messageId}", query);
        return this.SendNoContentAsync(
            HttpMethod.Delete,
            $"DELETE:/webhooks/{webhookId}/messages",
            path,
            body: null,
            auditLogReason: null,
            includeAuth: false,
            workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Edits a message previously sent by a webhook.
    /// </summary>
    /// <param name="webhookId">The webhook snowflake ID.</param>
    /// <param name="webhookToken">The webhook execution token.</param>
    /// <param name="messageId">The message snowflake ID.</param>
    /// <param name="request">The updated message payload.</param>
    /// <param name="threadId">Optional thread ID if the message is inside a thread.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>The updated <see cref="DiscordMessage"/>.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>200 OK</c>, <c>400 Bad Request</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task<DiscordMessage> EditWebhookMessageAsync(
        string webhookId,
        string webhookToken,
        string messageId,
        DiscordEditWebhookMessageRequest request,
        string? threadId = null,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(webhookId, nameof(webhookId));
        if (string.IsNullOrWhiteSpace(webhookToken))
        {
            throw new ArgumentNullException(nameof(webhookToken));
        }

        _ = DiscordSnowflake.Validate(messageId, nameof(messageId));
        ArgumentNullException.ThrowIfNull(request);

        NameValueCollection query = [];
        if (!string.IsNullOrWhiteSpace(threadId))
        {
            _ = DiscordSnowflake.Validate(threadId, nameof(threadId));
            query.Add("thread_id", threadId);
        }

        string path = BuildRelativePath($"webhooks/{webhookId}/{Uri.EscapeDataString(webhookToken)}/messages/{messageId}", query);
        return this.SendRequiredAsync<DiscordMessage>(
            HttpMethod.Patch,
            $"PATCH:/webhooks/{webhookId}/messages",
            path,
            request,
            auditLogReason: null,
            includeAuth: false,
            workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Executes an incoming webhook using its secret token.
    /// </summary>
    /// <param name="webhookId">The webhook snowflake ID.</param>
    /// <param name="webhookToken">The webhook execution token.</param>
    /// <param name="request">The webhook execution payload.</param>
    /// <param name="wait">When <see langword="true"/>, Discord waits for server confirmation and returns the created <see cref="DiscordMessage"/>.</param>
    /// <param name="threadId">Optional thread ID to target instead of the webhook's parent channel.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>The created <see cref="DiscordMessage"/> when <paramref name="wait"/> is <see langword="true"/>, or <see langword="null"/> on <c>204 No Content</c>.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>200 OK</c>, <c>204 No Content</c>, <c>400 Bad Request</c>, <c>401 Unauthorized</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task<DiscordMessage?> ExecuteWebhookAsync(
        string webhookId,
        string webhookToken,
        DiscordExecuteWebhookRequest request,
        bool wait = false,
        string? threadId = null,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(webhookId, nameof(webhookId));
        if (string.IsNullOrWhiteSpace(webhookToken))
        {
            throw new ArgumentNullException(nameof(webhookToken));
        }

        ArgumentNullException.ThrowIfNull(request);

        NameValueCollection query = [];
        if (wait)
        {
            query.Add("wait", "true");
        }

        if (!string.IsNullOrWhiteSpace(threadId))
        {
            _ = DiscordSnowflake.Validate(threadId, nameof(threadId));
            query.Add("thread_id", threadId);
        }

        string path = BuildRelativePath($"webhooks/{webhookId}/{Uri.EscapeDataString(webhookToken)}", query);
        return this.SendOptionalAsync<DiscordMessage>(
            HttpMethod.Post,
            $"POST:/webhooks/{webhookId}",
            path,
            request,
            auditLogReason: null,
            includeAuth: false,
            workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Lists all webhooks configured for a specific channel.
    /// </summary>
    /// <param name="channelId">The channel snowflake ID.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>The channel's <see cref="DiscordWebhook"/> list.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>200 OK</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task<IReadOnlyList<DiscordWebhook>> GetChannelWebhooksAsync(
        string channelId,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(channelId, nameof(channelId));

        return this.SendRequiredAsync<IReadOnlyList<DiscordWebhook>>(
            HttpMethod.Get,
            $"GET:/channels/{channelId}/webhooks",
            $"channels/{channelId}/webhooks",
            body: null,
            auditLogReason: null,
            includeAuth: true,
            workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Lists all guild-scoped webhooks across a guild.
    /// </summary>
    /// <param name="guildId">The guild snowflake ID.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>The guild's <see cref="DiscordWebhook"/> list.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>200 OK</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task<IReadOnlyList<DiscordWebhook>> GetGuildWebhooksAsync(
        string guildId,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(guildId, nameof(guildId));

        return this.SendRequiredAsync<IReadOnlyList<DiscordWebhook>>(
            HttpMethod.Get,
            $"GET:/guilds/{guildId}/webhooks",
            $"guilds/{guildId}/webhooks",
            body: null,
            auditLogReason: null,
            includeAuth: true,
            workspaceKey,
            cancellationToken);
    }

    #endregion Public Methods - Guild-Scoped Webhooks

    #region Public Methods - Users & Gateway

    /// <summary>
    /// Retrieves the currently authenticated bot or OAuth2 user object.
    /// </summary>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>The current <see cref="DiscordUser"/>.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>200 OK</c>, <c>401 Unauthorized</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task<DiscordUser> GetCurrentUserAsync(
        string? workspaceKey = null,
        CancellationToken cancellationToken = default) =>
        this.SendRequiredAsync<DiscordUser>(
            HttpMethod.Get,
            "GET:/users/@me",
            "users/@me",
            body: null,
            auditLogReason: null,
            includeAuth: true,
            workspaceKey,
            cancellationToken);

    /// <summary>
    /// Lists partial guild objects the current user or bot is a member of.
    /// </summary>
    /// <param name="before">Return guilds before this guild snowflake ID.</param>
    /// <param name="after">Return guilds after this guild snowflake ID.</param>
    /// <param name="limit">Maximum number of guilds to return (<c>1</c> to <c>200</c>).</param>
    /// <param name="withCounts">Whether to include approximate member and presence counts.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>The list of partial <see cref="DiscordGuild"/> entries.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>200 OK</c>, <c>400 Bad Request</c>, <c>401 Unauthorized</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task<IReadOnlyList<DiscordGuild>> GetCurrentUserGuildsAsync(
        string? before = null,
        string? after = null,
        int? limit = null,
        bool? withCounts = null,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        if (limit is < 1 or > 200)
        {
            throw new ArgumentOutOfRangeException(nameof(limit), limit, "User guilds limit must be between 1 and 200.");
        }

        NameValueCollection query = [];
        if (!string.IsNullOrWhiteSpace(before))
        {
            _ = DiscordSnowflake.Validate(before, nameof(before));
            query.Add("before", before);
        }

        if (!string.IsNullOrWhiteSpace(after))
        {
            _ = DiscordSnowflake.Validate(after, nameof(after));
            query.Add("after", after);
        }

        if (limit.HasValue)
        {
            query.Add("limit", limit.Value.ToString(CultureInfo.InvariantCulture));
        }

        if (withCounts == true)
        {
            query.Add("with_counts", "true");
        }

        string path = BuildRelativePath("users/@me/guilds", query);
        return this.SendRequiredAsync<IReadOnlyList<DiscordGuild>>(
            HttpMethod.Get,
            "GET:/users/@me/guilds",
            path,
            body: null,
            auditLogReason: null,
            includeAuth: true,
            workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Retrieves the Gateway WSS URL, recommended shard count, and session start limits for the bot.
    /// </summary>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>The <see cref="DiscordGatewayBotInfo"/> response.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>200 OK</c>, <c>401 Unauthorized</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task<DiscordGatewayBotInfo> GetGatewayBotAsync(
        string? workspaceKey = null,
        CancellationToken cancellationToken = default) =>
        this.SendRequiredAsync<DiscordGatewayBotInfo>(
            HttpMethod.Get,
            "GET:/gateway/bot",
            "gateway/bot",
            body: null,
            auditLogReason: null,
            includeAuth: true,
            workspaceKey,
            cancellationToken);

    #endregion Public Methods - Users & Gateway

    #region Public Methods - Disposal

    /// <summary>
    /// Releases the internally created <see cref="HttpClient"/>, if owned by this instance.
    /// </summary>
    public void Dispose()
    {
        if (this._ownsHttpClient)
        {
            this._httpClient.Dispose();
        }
    }

    #endregion Public Methods - Disposal

    #region Internal Methods

    /// <summary>
    /// Sends an HTTP request that expects a non-null JSON body response.
    /// </summary>
    /// <typeparam name="T">The response model type.</typeparam>
    /// <param name="method">The HTTP method.</param>
    /// <param name="routeKey">The normalized Discord rate-limit route key.</param>
    /// <param name="relativePath">The relative API path and query string.</param>
    /// <param name="body">Optional JSON request payload.</param>
    /// <param name="auditLogReason">Optional audit log reason header value.</param>
    /// <param name="includeAuth">Whether to include the configured <c>Authorization</c> header.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <param name="omitNullValues">Whether to omit <see langword="null"/> properties when serializing <paramref name="body"/>.</param>
    /// <returns>The deserialized <typeparamref name="T"/> response.</returns>
    internal async Task<T> SendRequiredAsync<T>(
        HttpMethod method,
        string routeKey,
        string relativePath,
        object? body,
        string? auditLogReason,
        bool includeAuth,
        string? workspaceKey,
        CancellationToken cancellationToken,
        bool omitNullValues = true)
    {
        T? result = await this.SendOptionalAsync<T>(
            method,
            routeKey,
            relativePath,
            body,
            auditLogReason,
            includeAuth,
            workspaceKey,
            cancellationToken,
            omitNullValues).ConfigureAwait(false);

        return result ?? throw new DiscordApiException(
            HttpStatusCode.InternalServerError,
            null,
            $"Discord returned an empty response body for {method.Method} {relativePath}.");
    }

    /// <summary>
    /// Sends an HTTP request that may return <c>204 No Content</c> or a JSON payload.
    /// </summary>
    /// <typeparam name="T">The response model type.</typeparam>
    /// <param name="method">The HTTP method.</param>
    /// <param name="routeKey">The normalized Discord rate-limit route key.</param>
    /// <param name="relativePath">The relative API path and query string.</param>
    /// <param name="body">Optional JSON request payload.</param>
    /// <param name="auditLogReason">Optional audit log reason header value.</param>
    /// <param name="includeAuth">Whether to include the configured <c>Authorization</c> header.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <param name="omitNullValues">Whether to omit <see langword="null"/> properties when serializing <paramref name="body"/>.</param>
    /// <returns>The deserialized <typeparamref name="T"/> response, or <see langword="default"/> on <c>204 No Content</c>.</returns>
    internal async Task<T?> SendOptionalAsync<T>(
        HttpMethod method,
        string routeKey,
        string relativePath,
        object? body,
        string? auditLogReason,
        bool includeAuth,
        string? workspaceKey,
        CancellationToken cancellationToken,
        bool omitNullValues = true)
    {
        string? responseBody = await this.ExecuteWithRateLimitAsync(
            method,
            routeKey,
            relativePath,
            body,
            auditLogReason,
            includeAuth,
            workspaceKey,
            omitNullValues,
            cancellationToken).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(responseBody))
        {
            return default;
        }

        return JsonSerializer.Deserialize<T>(responseBody, DiscordApiConstants.SerializerOptions);
    }

    /// <summary>
    /// Sends an HTTP request that expects no response content (such as <c>204 No Content</c>).
    /// </summary>
    /// <param name="method">The HTTP method.</param>
    /// <param name="routeKey">The normalized Discord rate-limit route key.</param>
    /// <param name="relativePath">The relative API path and query string.</param>
    /// <param name="body">Optional JSON request payload.</param>
    /// <param name="auditLogReason">Optional audit log reason header value.</param>
    /// <param name="includeAuth">Whether to include the configured <c>Authorization</c> header.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    internal async Task SendNoContentAsync(
        HttpMethod method,
        string routeKey,
        string relativePath,
        object? body,
        string? auditLogReason,
        bool includeAuth,
        string? workspaceKey,
        CancellationToken cancellationToken) =>
        _ = await this.ExecuteWithRateLimitAsync(
            method,
            routeKey,
            relativePath,
            body,
            auditLogReason,
            includeAuth,
            workspaceKey,
            omitNullValues: true,
            cancellationToken).ConfigureAwait(false);

    #endregion Internal Methods

    #region Private Methods

    /// <summary>
    /// Executes an HTTP request through <see cref="DiscordRateLimiter"/> with automatic <c>429</c> backoff retries.
    /// </summary>
    /// <param name="method">The HTTP method.</param>
    /// <param name="routeKey">The normalized Discord rate-limit route key.</param>
    /// <param name="relativePath">The relative API path and query string.</param>
    /// <param name="body">Optional JSON request payload.</param>
    /// <param name="auditLogReason">Optional audit log reason header value.</param>
    /// <param name="includeAuth">Whether to include the configured <c>Authorization</c> header.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <param name="omitNullValues">Whether to omit <see langword="null"/> properties when serializing <paramref name="body"/>.</param>
    /// <returns>The response body text, or <see langword="null"/> if empty.</returns>
    private async Task<string?> ExecuteWithRateLimitAsync(
        HttpMethod method,
        string routeKey,
        string relativePath,
        object? body,
        string? auditLogReason,
        bool includeAuth,
        string? workspaceKey,
        bool omitNullValues,
        CancellationToken cancellationToken)
    {
        string? tokenScopeKey = includeAuth ? this._tokenScopeKey : null;
        int maxAttempts = this._rateLimiter.MaxRateLimitRetries + 1;
        string? serializedBody = SerializeBody(body, omitNullValues);

        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            await this._rateLimiter.WaitAsync(routeKey, tokenScopeKey, workspaceKey, cancellationToken).ConfigureAwait(false);

            using HttpRequestMessage request = this.BuildHttpRequest(method, relativePath, serializedBody, auditLogReason, includeAuth);
            using HttpResponseMessage response = await this._httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);

            string? responseText = response.Content is null
                ? null
                : await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

            (double? bodyRetryAfter, bool? bodyIsGlobal, int? discordCode, string? errorMessage) = ParseErrorMetadata(responseText);
            this._rateLimiter.UpdateFromResponse(routeKey, tokenScopeKey, response, bodyRetryAfter, bodyIsGlobal);

            if ((int)response.StatusCode == 429 && attempt < maxAttempts)
            {
                TimeSpan retryDelay = DiscordRateLimiter.GetRetryDelay(response, bodyRetryAfter);
                await Task.Delay(retryDelay, this._timeProvider, cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new DiscordApiException(
                    response.StatusCode,
                    discordCode,
                    errorMessage ?? $"Discord REST request failed with HTTP {(int)response.StatusCode} ({response.StatusCode}).",
                    responseText);
            }

            return responseText;
        }

        throw new DiscordApiException(HttpStatusCode.TooManyRequests, null, "Discord REST request exceeded maximum rate-limit retries.");
    }

    /// <summary>
    /// Creates a pooled <see cref="HttpClient"/> configured with a 2-minute <see cref="SocketsHttpHandler.PooledConnectionLifetime"/>.
    /// </summary>
    /// <returns>A newly created <see cref="HttpClient"/>.</returns>
    private static HttpClient CreatePooledHttpClient()
    {
        SocketsHttpHandler? handler = new()
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(2)
        };

        try
        {
            HttpClient client = new(handler, disposeHandler: true);
            handler = null;
            return client;
        }
        finally
        {
            handler?.Dispose();
        }
    }

    /// <summary>
    /// Builds an outbound <see cref="HttpRequestMessage"/> with authorization, user-agent, audit-log, and JSON content headers.
    /// </summary>
    /// <param name="method">The HTTP method.</param>
    /// <param name="relativePath">The relative API path and query string.</param>
    /// <param name="serializedBody">The pre-serialized JSON body string, if any.</param>
    /// <param name="auditLogReason">Optional audit log reason header value.</param>
    /// <param name="includeAuth">Whether to include the configured <c>Authorization</c> header.</param>
    /// <returns>The constructed <see cref="HttpRequestMessage"/>.</returns>
    private HttpRequestMessage BuildHttpRequest(
        HttpMethod method,
        string relativePath,
        string? serializedBody,
        string? auditLogReason,
        bool includeAuth)
    {
        Uri requestUri = new(this._baseUri, relativePath.TrimStart('/'));
        HttpRequestMessage request = new(method, requestUri);
        request.Headers.TryAddWithoutValidation("User-Agent", this._userAgent);

        if (includeAuth && !string.IsNullOrWhiteSpace(this._token))
        {
            string scheme = this._authType == DiscordAuthTypes.Bearer ? "Bearer" : "Bot";
            request.Headers.Authorization = new AuthenticationHeaderValue(scheme, this._token);
        }

        if (!string.IsNullOrWhiteSpace(auditLogReason))
        {
            request.Headers.TryAddWithoutValidation(DiscordApiConstants.AuditLogReasonHeader, Uri.EscapeDataString(auditLogReason));
        }

        if (serializedBody is not null)
        {
            request.Content = new StringContent(serializedBody, Encoding.UTF8, "application/json");
        }

        return request;
    }

    /// <summary>
    /// Builds a relative API path with query parameters appended via <see cref="Util.BuildUri"/>.
    /// </summary>
    /// <param name="relativePath">The base relative path without leading slash.</param>
    /// <param name="query">The query parameters collection.</param>
    /// <returns>The combined relative path and escaped query string.</returns>
    private static string BuildRelativePath(string relativePath, NameValueCollection query)
    {
        if (!query.HasKeys())
        {
            return relativePath;
        }

        Uri built = Util.BuildUri(new Uri(relativePath, UriKind.Relative), query);
        return built.OriginalString;
    }

    /// <summary>
    /// Computes a stable non-secret scope key for tracking per-bot global rate limits.
    /// </summary>
    /// <param name="authType">The authorization type.</param>
    /// <param name="token">The raw token.</param>
    /// <returns>A hashed scope identifier, or <see langword="null"/> if <paramref name="token"/> is empty.</returns>
    private static string? ComputeTokenScopeKey(DiscordAuthTypes authType, string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        return $"{authType}:{Convert.ToHexString(hash.AsSpan(0, 8))}";
    }

    /// <summary>
    /// Serializes an optional request payload to JSON.
    /// </summary>
    /// <param name="body">The payload object.</param>
    /// <param name="omitNullValues">Whether to omit <see langword="null"/> properties.</param>
    /// <returns>The serialized JSON string, or <see langword="null"/>.</returns>
    private static string? SerializeBody(object? body, bool omitNullValues)
    {
        if (body is null)
        {
            return null;
        }

        if (omitNullValues)
        {
            return JsonSerializer.Serialize(body, DiscordApiConstants.SerializerOptions);
        }

        return JsonSerializer.Serialize(body, _includeNullsSerializerOptions);
    }

    /// <summary>
    /// Extracts rate-limit and error code fields from a Discord JSON error body, if present.
    /// </summary>
    /// <param name="responseText">The raw HTTP response text.</param>
    /// <returns>Parsed <c>retry_after</c>, <c>global</c>, <c>code</c>, and <c>message</c> values.</returns>
    private static (double? RetryAfter, bool? IsGlobal, int? DiscordCode, string? Message) ParseErrorMetadata(string? responseText)
    {
        if (string.IsNullOrWhiteSpace(responseText))
        {
            return (null, null, null, null);
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(responseText);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return (null, null, null, null);
            }

            double? retryAfter = root.TryGetProperty("retry_after", out JsonElement retryProp) && retryProp.TryGetDouble(out double parsedRetry)
                ? parsedRetry
                : null;

            bool? isGlobal = root.TryGetProperty("global", out JsonElement globalProp) && globalProp.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? globalProp.GetBoolean()
                : null;

            int? code = root.TryGetProperty("code", out JsonElement codeProp) && codeProp.TryGetInt32(out int parsedCode)
                ? parsedCode
                : null;

            string? message = root.TryGetProperty("message", out JsonElement messageProp) && messageProp.ValueKind == JsonValueKind.String
                ? messageProp.GetString()
                : null;

            return (retryAfter, isGlobal, code, message);
        }
        catch (JsonException)
        {
            return (null, null, null, null);
        }
    }

    /// <summary>
    /// Cached serializer options preserving explicit JSON <see langword="null"/> values (for clearing fields such as member timeouts).
    /// </summary>
    private static readonly JsonSerializerOptions _includeNullsSerializerOptions = new(DiscordApiConstants.SerializerOptions)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.Never
    };

    #endregion Private Methods
}
