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

using Microsoft.Extensions.DependencyInjection;
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Messaging;

namespace StreamActions.Core.Raffles;

/// <summary>
/// <see cref="IBareChatMessageInterceptor"/> accepting exact chat messages matching an
/// <see cref="EngagementInstanceStatus.Open"/> raffle's configured <see cref="WorkspaceRaffle.Keyword"/>.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="RaffleKeywordEntryInterceptor"/> class.
/// </para>
/// </remarks>
/// <param name="raffleService">Optional raffle service.</param>
[method: ActivatorUtilitiesConstructor]
public sealed class RaffleKeywordEntryInterceptor(
    IRaffleService? raffleService = null) : IBareChatMessageInterceptor
{
    /// <summary>
    /// Optional raffle service.
    /// </summary>
    private readonly IRaffleService? _raffleService = raffleService;

    /// <inheritdoc/>
    public int Order => 60;

    /// <inheritdoc/>
    public bool ReceiveCommandMessages => true;

    /// <inheritdoc/>
    public async ValueTask<bool> TryInterceptAsync(
        IChatMessage message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (this._raffleService is null || string.IsNullOrWhiteSpace(message.RawText))
        {
            return false;
        }

        string trimmed = message.RawText.Trim();
        if (trimmed.StartsWith("!raffle", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("!ticket", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        IReadOnlyList<WorkspaceRaffle> activeRaffles = await this._raffleService
            .ListByWorkspaceAsync(message.WorkspaceId, includeClosed: false, includeDetails: false, cancellationToken)
            .ConfigureAwait(false);

        WorkspaceRaffle? matchingRaffle = activeRaffles
            .OrderByDescending(static r => r.IsPrimary)
            .FirstOrDefault(r =>
                r.Status == EngagementInstanceStatus.Open
                && !string.IsNullOrWhiteSpace(r.Keyword)
                && string.Equals(r.Keyword.Trim(), trimmed, StringComparison.OrdinalIgnoreCase));

        if (matchingRaffle is null)
        {
            return false;
        }

        string senderId = !string.IsNullOrWhiteSpace(message.Sender.PlatformUserId)
            ? message.Sender.PlatformUserId.Trim()
            : message.Sender.Username.Trim();

        _ = await this._raffleService.EnterAsync(
            new RaffleEnterRequest(
                WorkspaceId: message.WorkspaceId,
                RaffleId: matchingRaffle.Id,
                PlatformId: message.PlatformId,
                PlatformUserId: senderId,
                DisplayName: message.Sender.DisplayName,
                RequestedEntries: 1,
                IsNonChatChannel: false,
                Designations: message.Sender.Designations),
            cancellationToken).ConfigureAwait(false);

        return true;
    }
}

