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

using StreamActions.Discord.Models;
using StreamActions.Discord.Rest;

namespace StreamActions.Discord.Interactions;

/// <summary>
/// Manages Discord's 3-second interaction acknowledgement window, deferred responses, original edits, and follow-up messages.
/// </summary>
public sealed class DiscordInteractionLifecycle
{
    #region Public Constants

    /// <summary>
    /// Discord's maximum initial acknowledgement window before an interaction token expires.
    /// </summary>
    public static readonly TimeSpan DefaultAckWindow = TimeSpan.FromSeconds(3);

    #endregion Public Constants

    #region Private Fields

    /// <summary>
    /// The interactions REST client used to issue callback and follow-up requests.
    /// </summary>
    private readonly DiscordInteractionsClient _client;

    /// <summary>
    /// The application snowflake ID.
    /// </summary>
    private readonly string _applicationId;

    /// <summary>
    /// The interaction snowflake ID.
    /// </summary>
    private readonly string _interactionId;

    /// <summary>
    /// The interaction continuation token.
    /// </summary>
    private readonly string _interactionToken;

    /// <summary>
    /// Optional workspace key for isolated per-workspace rate limiting.
    /// </summary>
    private readonly string? _workspaceKey;

    /// <summary>
    /// The time provider used to evaluate the acknowledgement deadline.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Synchronization lock protecting acknowledgement state transitions.
    /// </summary>
    private readonly Lock _lock = new();

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordInteractionLifecycle"/> class.
    /// </summary>
    /// <param name="client">The <see cref="DiscordInteractionsClient"/>.</param>
    /// <param name="interaction">The received <see cref="DiscordInteraction"/>.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace rate limiting.</param>
    /// <param name="timeProvider">Optional <see cref="TimeProvider"/> for deadline evaluation.</param>
    /// <param name="ackWindow">Optional initial acknowledgement window; defaults to <see cref="DefaultAckWindow"/> (3 seconds).</param>
    /// <exception cref="ArgumentNullException"><paramref name="client"/> or <paramref name="interaction"/> is <see langword="null"/>, or required IDs/token are missing.</exception>
    public DiscordInteractionLifecycle(
        DiscordInteractionsClient client,
        DiscordInteraction interaction,
        string? workspaceKey = null,
        TimeProvider? timeProvider = null,
        TimeSpan? ackWindow = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(interaction);

        if (string.IsNullOrWhiteSpace(interaction.ApplicationId))
        {
            throw new ArgumentNullException(nameof(interaction), "Interaction ApplicationId cannot be null or whitespace.");
        }

        if (string.IsNullOrWhiteSpace(interaction.Id))
        {
            throw new ArgumentNullException(nameof(interaction), "Interaction Id cannot be null or whitespace.");
        }

        if (string.IsNullOrWhiteSpace(interaction.Token))
        {
            throw new ArgumentNullException(nameof(interaction), "Interaction Token cannot be null or whitespace.");
        }

        _ = DiscordSnowflake.Validate(interaction.ApplicationId, nameof(interaction));
        _ = DiscordSnowflake.Validate(interaction.Id, nameof(interaction));

        this._client = client;
        this._applicationId = interaction.ApplicationId;
        this._interactionId = interaction.Id;
        this._interactionToken = interaction.Token;
        this._workspaceKey = workspaceKey;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this.CreatedAtUtc = this._timeProvider.GetUtcNow();
        this.AckDeadlineUtc = this.CreatedAtUtc + (ackWindow ?? DefaultAckWindow);
    }

    #endregion Public Constructors

    #region Public Properties

    /// <summary>
    /// Gets the UTC deadline by which the initial interaction callback must be sent.
    /// </summary>
    public DateTimeOffset AckDeadlineUtc { get; }

    /// <summary>
    /// Gets the UTC timestamp when this lifecycle instance began tracking the interaction.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; }

    /// <summary>
    /// Gets a value indicating whether an initial callback acknowledgement has already been sent.
    /// </summary>
    public bool HasAcknowledged
    {
        get
        {
            lock (this._lock)
            {
                return field;
            }
        }

        private set
        {
            lock (this._lock)
            {
                field = value;
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether the 3-second initial acknowledgement deadline has elapsed without acknowledgement.
    /// </summary>
    public bool IsAckDeadlineExceeded => !this.HasAcknowledged && this._timeProvider.GetUtcNow() > this.AckDeadlineUtc;

    /// <summary>
    /// Gets a value indicating whether the interaction was acknowledged using a deferred callback.
    /// </summary>
    public bool IsDeferred
    {
        get
        {
            lock (this._lock)
            {
                return field;
            }
        }

        private set
        {
            lock (this._lock)
            {
                field = value;
            }
        }
    }

    #endregion Public Properties

    #region Public Methods

    /// <summary>
    /// Sends a <see cref="DiscordInteractionResponse.DiscordInteractionCallbackTypes.DeferredChannelMessageWithSource"/> acknowledgement within the 3-second window.
    /// </summary>
    /// <param name="ephemeral">Whether the subsequent response should only be visible to the invoking user.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <exception cref="InvalidOperationException">The interaction was already acknowledged or the 3-second acknowledgement deadline expired.</exception>
    public async Task DeferAsync(bool ephemeral = false, CancellationToken cancellationToken = default)
    {
        this.ReserveInitialAck();

        DiscordInteractionResponse response = new()
        {
            Type = DiscordInteractionResponse.DiscordInteractionCallbackTypes.DeferredChannelMessageWithSource,
            Data = ephemeral
                ? new DiscordInteractionCallbackData { Flags = DiscordMessageFlags.Ephemeral }
                : null
        };

        await this._client.CreateInteractionResponseAsync(
            this._interactionId,
            this._interactionToken,
            response,
            this._workspaceKey,
            cancellationToken).ConfigureAwait(false);

        this.IsDeferred = true;
    }

    /// <summary>
    /// Sends a <see cref="DiscordInteractionResponse.DiscordInteractionCallbackTypes.DeferredUpdateMessage"/> acknowledgement for a component interaction.
    /// </summary>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    public async Task DeferUpdateAsync(CancellationToken cancellationToken = default)
    {
        this.ReserveInitialAck();

        DiscordInteractionResponse response = new()
        {
            Type = DiscordInteractionResponse.DiscordInteractionCallbackTypes.DeferredUpdateMessage
        };

        await this._client.CreateInteractionResponseAsync(
            this._interactionId,
            this._interactionToken,
            response,
            this._workspaceKey,
            cancellationToken).ConfigureAwait(false);

        this.IsDeferred = true;
    }

    /// <summary>
    /// Deletes a follow-up message sent during this interaction.
    /// </summary>
    /// <param name="messageId">The follow-up message snowflake ID.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    public Task DeleteFollowupAsync(string messageId, CancellationToken cancellationToken = default) =>
        this._client.DeleteFollowupMessageAsync(
            this._applicationId,
            this._interactionToken,
            messageId,
            this._workspaceKey,
            cancellationToken);

    /// <summary>
    /// Deletes the initial interaction response (<c>@original</c>).
    /// </summary>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    public Task DeleteOriginalAsync(CancellationToken cancellationToken = default) =>
        this._client.DeleteOriginalInteractionResponseAsync(
            this._applicationId,
            this._interactionToken,
            this._workspaceKey,
            cancellationToken);

    /// <summary>
    /// Edits a follow-up message sent during this interaction.
    /// </summary>
    /// <param name="messageId">The follow-up message snowflake ID.</param>
    /// <param name="request">The updated message payload.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>The updated <see cref="DiscordMessage"/>.</returns>
    public Task<DiscordMessage> EditFollowupAsync(
        string messageId,
        DiscordEditWebhookMessageRequest request,
        CancellationToken cancellationToken = default) =>
        this._client.EditFollowupMessageAsync(
            this._applicationId,
            this._interactionToken,
            messageId,
            request,
            this._workspaceKey,
            cancellationToken);

    /// <summary>
    /// Edits the original interaction response (<c>@original</c>).
    /// </summary>
    /// <param name="request">The updated message payload.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>The updated <see cref="DiscordMessage"/>.</returns>
    public Task<DiscordMessage> EditOriginalAsync(
        DiscordEditWebhookMessageRequest request,
        CancellationToken cancellationToken = default) =>
        this._client.EditOriginalInteractionResponseAsync(
            this._applicationId,
            this._interactionToken,
            request,
            this._workspaceKey,
            cancellationToken);

    /// <summary>
    /// Immediately acknowledges the interaction with <see cref="DiscordInteractionResponse.DiscordInteractionCallbackTypes.DeferredChannelMessageWithSource"/>, runs <paramref name="work"/>, and delivers the final payload to <c>@original</c>.
    /// </summary>
    /// <param name="work">Asynchronous work producing the final edited message payload.</param>
    /// <param name="ephemeral">Whether the deferred and final response should be ephemeral.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>The final edited <see cref="DiscordMessage"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="work"/> is <see langword="null"/>.</exception>
    public async Task<DiscordMessage> ExecuteWithDeferredAckAsync(
        Func<CancellationToken, Task<DiscordEditWebhookMessageRequest>> work,
        bool ephemeral = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);

        await this.DeferAsync(ephemeral, cancellationToken).ConfigureAwait(false);
        DiscordEditWebhookMessageRequest payload = await work(cancellationToken).ConfigureAwait(false);
        return await this.EditOriginalAsync(payload, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Responds to an autocomplete interaction with <see cref="DiscordInteractionResponse.DiscordInteractionCallbackTypes.ApplicationCommandAutocompleteResult"/>.
    /// </summary>
    /// <param name="choices">The autocomplete suggestion choices (up to 25).</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    public Task RespondAutocompleteAsync(
        IReadOnlyList<DiscordApplicationCommandOptionChoice> choices,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(choices);
        this.ReserveInitialAck();

        DiscordInteractionResponse response = new()
        {
            Type = DiscordInteractionResponse.DiscordInteractionCallbackTypes.ApplicationCommandAutocompleteResult,
            Data = new DiscordInteractionCallbackData { Choices = choices }
        };

        return this._client.CreateInteractionResponseAsync(
            this._interactionId,
            this._interactionToken,
            response,
            this._workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Immediately responds to the interaction with a channel message (<see cref="DiscordInteractionResponse.DiscordInteractionCallbackTypes.ChannelMessageWithSource"/>).
    /// </summary>
    /// <param name="data">The callback response message data.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    public Task RespondImmediateAsync(
        DiscordInteractionCallbackData data,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(data);
        this.ReserveInitialAck();

        DiscordInteractionResponse response = new()
        {
            Type = DiscordInteractionResponse.DiscordInteractionCallbackTypes.ChannelMessageWithSource,
            Data = data
        };

        return this._client.CreateInteractionResponseAsync(
            this._interactionId,
            this._interactionToken,
            response,
            this._workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Sends a follow-up message after the initial acknowledgement.
    /// </summary>
    /// <param name="request">The follow-up message payload.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>The created follow-up <see cref="DiscordMessage"/>.</returns>
    /// <exception cref="InvalidOperationException">No initial acknowledgement has been sent yet.</exception>
    public Task<DiscordMessage> SendFollowupAsync(
        DiscordExecuteWebhookRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!this.HasAcknowledged)
        {
            throw new InvalidOperationException("Cannot send a follow-up message before sending an initial interaction response or deferred acknowledgement.");
        }

        return this._client.CreateFollowupMessageAsync(
            this._applicationId,
            this._interactionToken,
            request,
            this._workspaceKey,
            cancellationToken);
    }

    /// <summary>
    /// Immediately updates the component's parent message (<see cref="DiscordInteractionResponse.DiscordInteractionCallbackTypes.UpdateMessage"/>).
    /// </summary>
    /// <param name="data">The updated message payload data.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    public Task UpdateMessageAsync(
        DiscordInteractionCallbackData data,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(data);
        this.ReserveInitialAck();

        DiscordInteractionResponse response = new()
        {
            Type = DiscordInteractionResponse.DiscordInteractionCallbackTypes.UpdateMessage,
            Data = data
        };

        return this._client.CreateInteractionResponseAsync(
            this._interactionId,
            this._interactionToken,
            response,
            this._workspaceKey,
            cancellationToken);
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Atomically verifies the 3-second acknowledgement deadline and marks the interaction as acknowledged.
    /// </summary>
    /// <exception cref="InvalidOperationException">The interaction was already acknowledged or its 3-second deadline has elapsed.</exception>
    private void ReserveInitialAck()
    {
        lock (this._lock)
        {
            if (this.HasAcknowledged)
            {
                throw new InvalidOperationException("An initial callback acknowledgement has already been sent for this interaction.");
            }

            if (this._timeProvider.GetUtcNow() > this.AckDeadlineUtc)
            {
                throw new InvalidOperationException("The 3-second Discord interaction acknowledgement deadline has elapsed.");
            }

            this.HasAcknowledged = true;
        }
    }

    #endregion Private Methods
}
