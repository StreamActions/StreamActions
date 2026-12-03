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

using StreamActions.Common.Net;
using StreamActions.Twitch.Api.Common;
using StreamActions.Twitch.Api.EventSub;

namespace StreamActions.Twitch.UI.EventSub;

/// <summary>
/// Abstracts Twitch Helix EventSub subscription management calls for <see cref="EventSubConnectionPool"/>.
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
}

/// <summary>
/// Default <see cref="IEventSubSubscriptionApiClient"/> delegating to <see cref="EventSubSubscription"/>.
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
}
