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

using StreamActions.Common.Net;
using StreamActions.Twitch.Api.Common;
using StreamActions.Twitch.Api.EventSub;

namespace StreamActions.Twitch.UI.EventSub;

/// <summary>
/// Abstracts Twitch Helix EventSub subscription and Conduit management calls for EventSub transport pooling, synchronization, and Conduit coordination.
/// </summary>
internal interface IEventSubSubscriptionApiClient
{
    /// <summary>
    /// Creates an EventSub subscription via Twitch Helix.
    /// </summary>
    /// <param name="session">The authorized Twitch session.</param>
    /// <param name="parameters">The EventSub subscription creation parameters.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The Helix response containing the created <see cref="EventSubSubscription"/>, or <see langword="null"/> on failure.</returns>
    ValueTask<ResponseData<EventSubSubscription>?> CreateSubscriptionAsync(
        TwitchSession session,
        EventSubSubscriptionCreationParameters parameters,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes an EventSub subscription via Twitch Helix.
    /// </summary>
    /// <param name="session">The authorized Twitch session.</param>
    /// <param name="subscriptionId">The subscription identifier to delete.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="JsonApiResponse"/> describing the HTTP outcome.</returns>
    ValueTask<JsonApiResponse?> DeleteSubscriptionAsync(
        TwitchSession session,
        Guid subscriptionId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists EventSub subscriptions via Twitch Helix using at most one filter parameter.
    /// </summary>
    /// <param name="session">The authorized Twitch session.</param>
    /// <param name="status">Optional subscription status filter.</param>
    /// <param name="type">Optional subscription type filter.</param>
    /// <param name="userId">Optional user ID filter.</param>
    /// <param name="subscriptionId">Optional subscription ID filter.</param>
    /// <param name="conduitId">Optional conduit ID filter.</param>
    /// <param name="after">Optional pagination cursor.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The Helix response containing matching <see cref="EventSubSubscription"/> entries, or <see langword="null"/>.</returns>
    ValueTask<ResponseData<EventSubSubscription>?> GetSubscriptionsAsync(
        TwitchSession session,
        EventSubSubscription.SubscriptionStatus? status = null,
        string? type = null,
        string? userId = null,
        Guid? subscriptionId = null,
        Guid? conduitId = null,
        string? after = null,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<ResponseData<EventSubSubscription>?>(null);

    /// <summary>
    /// Lists Twitch EventSub conduits owned by the client in <paramref name="session"/>.
    /// </summary>
    /// <param name="session">The authorized App Access Token session.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The Helix response containing <see cref="Conduit"/> entries, or <see langword="null"/>.</returns>
    ValueTask<ResponseData<Conduit>?> GetConduitsAsync(
        TwitchSession session,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<ResponseData<Conduit>?>(null);

    /// <summary>
    /// Creates a new Twitch EventSub conduit.
    /// </summary>
    /// <param name="session">The authorized App Access Token session.</param>
    /// <param name="parameters">The conduit creation parameters.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The Helix response containing the created <see cref="Conduit"/>, or <see langword="null"/>.</returns>
    ValueTask<ResponseData<Conduit>?> CreateConduitAsync(
        TwitchSession session,
        ConduitCreationParameters parameters,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<ResponseData<Conduit>?>(null);

    /// <summary>
    /// Updates the shard count of an existing Twitch EventSub conduit.
    /// </summary>
    /// <param name="session">The authorized App Access Token session.</param>
    /// <param name="parameters">The conduit update parameters.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The Helix response containing the updated <see cref="Conduit"/>, or <see langword="null"/>.</returns>
    ValueTask<ResponseData<Conduit>?> UpdateConduitAsync(
        TwitchSession session,
        ConduitUpdateParameters parameters,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<ResponseData<Conduit>?>(null);

    /// <summary>
    /// Deletes an existing Twitch EventSub conduit.
    /// </summary>
    /// <param name="session">The authorized App Access Token session.</param>
    /// <param name="conduitId">The identifier of the conduit to delete.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="JsonApiResponse"/> describing the HTTP outcome.</returns>
    ValueTask<JsonApiResponse?> DeleteConduitAsync(
        TwitchSession session,
        Guid conduitId,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<JsonApiResponse?>(null);

    /// <summary>
    /// Retrieves shard status entries for the specified Twitch EventSub conduit.
    /// </summary>
    /// <param name="session">The authorized App Access Token session.</param>
    /// <param name="conduitId">The conduit identifier.</param>
    /// <param name="status">Optional shard status filter.</param>
    /// <param name="after">Optional pagination cursor.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The Helix response containing <see cref="ConduitShard"/> entries, or <see langword="null"/>.</returns>
    ValueTask<ResponseData<ConduitShard>?> GetConduitShardsAsync(
        TwitchSession session,
        Guid conduitId,
        ConduitShard.ShardStatus? status = null,
        string? after = null,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<ResponseData<ConduitShard>?>(null);

    /// <summary>
    /// Updates shard transports for the specified Twitch EventSub conduit.
    /// </summary>
    /// <param name="session">The authorized App Access Token session.</param>
    /// <param name="parameters">The shard transport update parameters.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The Helix <see cref="ConduitShardUpdateResponse"/>, or <see langword="null"/>.</returns>
    ValueTask<ConduitShardUpdateResponse?> UpdateConduitShardsAsync(
        TwitchSession session,
        ConduitShardUpdateParameters parameters,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<ConduitShardUpdateResponse?>(null);
}

/// <summary>
/// Default <see cref="IEventSubSubscriptionApiClient"/> delegating to <see cref="EventSubSubscription"/>, <see cref="Conduit"/>, and <see cref="ConduitShard"/>.
/// </summary>
internal sealed class DefaultEventSubSubscriptionApiClient : IEventSubSubscriptionApiClient
{
    /// <inheritdoc/>
    public async ValueTask<ResponseData<EventSubSubscription>?> CreateSubscriptionAsync(
        TwitchSession session,
        EventSubSubscriptionCreationParameters parameters,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return await EventSubSubscription.CreateEventSubSubscription(session, parameters).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask<JsonApiResponse?> DeleteSubscriptionAsync(
        TwitchSession session,
        Guid subscriptionId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return await EventSubSubscription.DeleteEventSubSubscription(session, subscriptionId).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask<ResponseData<EventSubSubscription>?> GetSubscriptionsAsync(
        TwitchSession session,
        EventSubSubscription.SubscriptionStatus? status = null,
        string? type = null,
        string? userId = null,
        Guid? subscriptionId = null,
        Guid? conduitId = null,
        string? after = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return await EventSubSubscription
            .GetEventSubSubscriptions(session, status, type, userId, subscriptionId, conduitId, after)
            .ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask<ResponseData<Conduit>?> GetConduitsAsync(
        TwitchSession session,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return await Conduit.GetConduits(session).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask<ResponseData<Conduit>?> CreateConduitAsync(
        TwitchSession session,
        ConduitCreationParameters parameters,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return await Conduit.CreateConduits(session, parameters).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask<ResponseData<Conduit>?> UpdateConduitAsync(
        TwitchSession session,
        ConduitUpdateParameters parameters,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return await Conduit.UpdateConduits(session, parameters).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask<JsonApiResponse?> DeleteConduitAsync(
        TwitchSession session,
        Guid conduitId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return await Conduit.DeleteConduit(session, conduitId).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask<ResponseData<ConduitShard>?> GetConduitShardsAsync(
        TwitchSession session,
        Guid conduitId,
        ConduitShard.ShardStatus? status = null,
        string? after = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return await ConduitShard.GetConduitShards(session, conduitId, status, after).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask<ConduitShardUpdateResponse?> UpdateConduitShardsAsync(
        TwitchSession session,
        ConduitShardUpdateParameters parameters,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return await ConduitShard.UpdateConduitShards(session, parameters).ConfigureAwait(false);
    }
}
