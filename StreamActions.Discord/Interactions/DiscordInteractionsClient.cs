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

using StreamActions.Common;
using StreamActions.Common.Attributes;
using StreamActions.Discord.Models;
using StreamActions.Discord.Rest;
using System.Collections.Specialized;

namespace StreamActions.Discord.Interactions;

/// <summary>
/// Provides Discord Guild Application Command CRUD and Interaction response/follow-up lifecycle REST operations.
/// </summary>
[DocParser("Discord Interactions Receiving and Responding", 284, "https://docs.discord.com/developers/interactions/receiving-and-responding", "discord/DiscordParser")]
public sealed class DiscordInteractionsClient
{
    #region Private Fields

    /// <summary>
    /// The underlying REST client used to dispatch rate-limited Discord API requests.
    /// </summary>
    private readonly DiscordRestClient _restClient;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordInteractionsClient"/> class.
    /// </summary>
    /// <param name="restClient">The configured <see cref="DiscordRestClient"/> instance.</param>
    /// <exception cref="ArgumentNullException"><paramref name="restClient"/> is <see langword="null"/>.</exception>
    public DiscordInteractionsClient(DiscordRestClient restClient)
    {
        ArgumentNullException.ThrowIfNull(restClient);
        this._restClient = restClient;
    }

    #endregion Public Constructors

    #region Public Methods - Guild Application Commands

    /// <summary>
    /// Replaces all registered guild Application Commands for an application in a single bulk overwrite call.
    /// </summary>
    /// <param name="applicationId">The application snowflake ID.</param>
    /// <param name="guildId">The target guild snowflake ID.</param>
    /// <param name="commands">The complete set of commands to register for the guild.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>The registered <see cref="DiscordApplicationCommand"/> list.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>200 OK</c>, <c>400 Bad Request</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task<IReadOnlyList<DiscordApplicationCommand>> BulkOverwriteGuildCommandsAsync(
        string applicationId,
        string guildId,
        IReadOnlyList<DiscordCreateApplicationCommandRequest> commands,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(applicationId, nameof(applicationId));
        _ = DiscordSnowflake.Validate(guildId, nameof(guildId));
        ArgumentNullException.ThrowIfNull(commands);

        return this._restClient.SendRequiredAsync<IReadOnlyList<DiscordApplicationCommand>>(
            HttpMethod.Put,
            $"PUT:/applications/{applicationId}/guilds/{guildId}/commands",
            $"applications/{applicationId}/guilds/{guildId}/commands",
            commands,
            auditLogReason: null,
            includeAuth: true,
            workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Creates or updates a single guild Application Command.
    /// </summary>
    /// <param name="applicationId">The application snowflake ID.</param>
    /// <param name="guildId">The target guild snowflake ID.</param>
    /// <param name="command">The command definition.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>The created or updated <see cref="DiscordApplicationCommand"/>.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>200 OK</c>, <c>201 Created</c>, <c>400 Bad Request</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task<DiscordApplicationCommand> CreateGuildCommandAsync(
        string applicationId,
        string guildId,
        DiscordCreateApplicationCommandRequest command,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(applicationId, nameof(applicationId));
        _ = DiscordSnowflake.Validate(guildId, nameof(guildId));
        ArgumentNullException.ThrowIfNull(command);

        return this._restClient.SendRequiredAsync<DiscordApplicationCommand>(
            HttpMethod.Post,
            $"POST:/applications/{applicationId}/guilds/{guildId}/commands",
            $"applications/{applicationId}/guilds/{guildId}/commands",
            command,
            auditLogReason: null,
            includeAuth: true,
            workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Deletes a guild Application Command by snowflake ID.
    /// </summary>
    /// <param name="applicationId">The application snowflake ID.</param>
    /// <param name="guildId">The target guild snowflake ID.</param>
    /// <param name="commandId">The command snowflake ID to delete.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>204 No Content</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task DeleteGuildCommandAsync(
        string applicationId,
        string guildId,
        string commandId,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(applicationId, nameof(applicationId));
        _ = DiscordSnowflake.Validate(guildId, nameof(guildId));
        _ = DiscordSnowflake.Validate(commandId, nameof(commandId));

        return this._restClient.SendNoContentAsync(
            HttpMethod.Delete,
            $"DELETE:/applications/{applicationId}/guilds/{guildId}/commands",
            $"applications/{applicationId}/guilds/{guildId}/commands/{commandId}",
            body: null,
            auditLogReason: null,
            includeAuth: true,
            workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Lists all Application Commands registered for a specific guild.
    /// </summary>
    /// <param name="applicationId">The application snowflake ID.</param>
    /// <param name="guildId">The target guild snowflake ID.</param>
    /// <param name="withLocalizations">Whether to include full localization dictionaries in the response.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>The list of <see cref="DiscordApplicationCommand"/> entries.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>200 OK</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task<IReadOnlyList<DiscordApplicationCommand>> GetGuildCommandsAsync(
        string applicationId,
        string guildId,
        bool withLocalizations = false,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(applicationId, nameof(applicationId));
        _ = DiscordSnowflake.Validate(guildId, nameof(guildId));

        NameValueCollection query = [];
        if (withLocalizations)
        {
            query.Add("with_localizations", "true");
        }

        string relativePath = query.HasKeys()
            ? Util.BuildUri(new Uri($"applications/{applicationId}/guilds/{guildId}/commands", UriKind.Relative), query).OriginalString
            : $"applications/{applicationId}/guilds/{guildId}/commands";

        return this._restClient.SendRequiredAsync<IReadOnlyList<DiscordApplicationCommand>>(
            HttpMethod.Get,
            $"GET:/applications/{applicationId}/guilds/{guildId}/commands",
            relativePath,
            body: null,
            auditLogReason: null,
            includeAuth: true,
            workspaceKey,
            cancellationToken);
    }

    #endregion Public Methods - Guild Application Commands

    #region Public Methods - Interaction Responses & Follow-ups

    /// <summary>
    /// Sends a follow-up message after an interaction has already been acknowledged.
    /// </summary>
    /// <param name="applicationId">The application snowflake ID.</param>
    /// <param name="interactionToken">The interaction continuation token.</param>
    /// <param name="request">The follow-up message payload.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>The created follow-up <see cref="DiscordMessage"/>.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>200 OK</c>, <c>400 Bad Request</c>, <c>401 Unauthorized</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task<DiscordMessage> CreateFollowupMessageAsync(
        string applicationId,
        string interactionToken,
        DiscordExecuteWebhookRequest request,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(applicationId, nameof(applicationId));
        if (string.IsNullOrWhiteSpace(interactionToken))
        {
            throw new ArgumentNullException(nameof(interactionToken));
        }

        ArgumentNullException.ThrowIfNull(request);

        return this._restClient.SendRequiredAsync<DiscordMessage>(
            HttpMethod.Post,
            $"POST:/webhooks/{applicationId}/followup",
            $"webhooks/{applicationId}/{Uri.EscapeDataString(interactionToken)}",
            request,
            auditLogReason: null,
            includeAuth: false,
            workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Sends the initial response or deferred acknowledgement for a Discord interaction within the 3-second deadline.
    /// </summary>
    /// <param name="interactionId">The interaction snowflake ID.</param>
    /// <param name="interactionToken">The interaction continuation token.</param>
    /// <param name="response">The callback response payload (for example, types 4, 5, 6, 7, or 8).</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>204 No Content</c>, <c>400 Bad Request</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task CreateInteractionResponseAsync(
        string interactionId,
        string interactionToken,
        DiscordInteractionResponse response,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(interactionId, nameof(interactionId));
        if (string.IsNullOrWhiteSpace(interactionToken))
        {
            throw new ArgumentNullException(nameof(interactionToken));
        }

        ArgumentNullException.ThrowIfNull(response);

        return this._restClient.SendNoContentAsync(
            HttpMethod.Post,
            "POST:/interactions/callback",
            $"interactions/{interactionId}/{Uri.EscapeDataString(interactionToken)}/callback",
            response,
            auditLogReason: null,
            includeAuth: false,
            workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Deletes a previously sent follow-up message for an interaction.
    /// </summary>
    /// <param name="applicationId">The application snowflake ID.</param>
    /// <param name="interactionToken">The interaction continuation token.</param>
    /// <param name="messageId">The follow-up message snowflake ID.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>204 No Content</c>, <c>401 Unauthorized</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task DeleteFollowupMessageAsync(
        string applicationId,
        string interactionToken,
        string messageId,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(applicationId, nameof(applicationId));
        if (string.IsNullOrWhiteSpace(interactionToken))
        {
            throw new ArgumentNullException(nameof(interactionToken));
        }

        _ = DiscordSnowflake.Validate(messageId, nameof(messageId));

        return this._restClient.SendNoContentAsync(
            HttpMethod.Delete,
            $"DELETE:/webhooks/{applicationId}/followup/messages",
            $"webhooks/{applicationId}/{Uri.EscapeDataString(interactionToken)}/messages/{messageId}",
            body: null,
            auditLogReason: null,
            includeAuth: false,
            workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Deletes the initial interaction response message (<c>@original</c>).
    /// </summary>
    /// <param name="applicationId">The application snowflake ID.</param>
    /// <param name="interactionToken">The interaction continuation token.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>204 No Content</c>, <c>401 Unauthorized</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task DeleteOriginalInteractionResponseAsync(
        string applicationId,
        string interactionToken,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(applicationId, nameof(applicationId));
        if (string.IsNullOrWhiteSpace(interactionToken))
        {
            throw new ArgumentNullException(nameof(interactionToken));
        }

        return this._restClient.SendNoContentAsync(
            HttpMethod.Delete,
            $"DELETE:/webhooks/{applicationId}/original",
            $"webhooks/{applicationId}/{Uri.EscapeDataString(interactionToken)}/messages/@original",
            body: null,
            auditLogReason: null,
            includeAuth: false,
            workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Edits a previously sent interaction follow-up message.
    /// </summary>
    /// <param name="applicationId">The application snowflake ID.</param>
    /// <param name="interactionToken">The interaction continuation token.</param>
    /// <param name="messageId">The follow-up message snowflake ID.</param>
    /// <param name="request">The updated message payload.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>The updated <see cref="DiscordMessage"/>.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>200 OK</c>, <c>400 Bad Request</c>, <c>401 Unauthorized</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task<DiscordMessage> EditFollowupMessageAsync(
        string applicationId,
        string interactionToken,
        string messageId,
        DiscordEditWebhookMessageRequest request,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(applicationId, nameof(applicationId));
        if (string.IsNullOrWhiteSpace(interactionToken))
        {
            throw new ArgumentNullException(nameof(interactionToken));
        }

        _ = DiscordSnowflake.Validate(messageId, nameof(messageId));
        ArgumentNullException.ThrowIfNull(request);

        return this._restClient.SendRequiredAsync<DiscordMessage>(
            HttpMethod.Patch,
            $"PATCH:/webhooks/{applicationId}/followup/messages",
            $"webhooks/{applicationId}/{Uri.EscapeDataString(interactionToken)}/messages/{messageId}",
            request,
            auditLogReason: null,
            includeAuth: false,
            workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Edits the initial interaction response message (<c>@original</c>), typically after deferring with type <c>5</c> or <c>6</c>.
    /// </summary>
    /// <param name="applicationId">The application snowflake ID.</param>
    /// <param name="interactionToken">The interaction continuation token.</param>
    /// <param name="request">The updated message payload.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>The updated <see cref="DiscordMessage"/>.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>200 OK</c>, <c>400 Bad Request</c>, <c>401 Unauthorized</c>, <c>404 Not Found</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task<DiscordMessage> EditOriginalInteractionResponseAsync(
        string applicationId,
        string interactionToken,
        DiscordEditWebhookMessageRequest request,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        _ = DiscordSnowflake.Validate(applicationId, nameof(applicationId));
        if (string.IsNullOrWhiteSpace(interactionToken))
        {
            throw new ArgumentNullException(nameof(interactionToken));
        }

        ArgumentNullException.ThrowIfNull(request);

        return this._restClient.SendRequiredAsync<DiscordMessage>(
            HttpMethod.Patch,
            $"PATCH:/webhooks/{applicationId}/original",
            $"webhooks/{applicationId}/{Uri.EscapeDataString(interactionToken)}/messages/@original",
            request,
            auditLogReason: null,
            includeAuth: false,
            workspaceKey,
            cancellationToken);
    }

    #endregion Public Methods - Interaction Responses & Follow-ups
}
