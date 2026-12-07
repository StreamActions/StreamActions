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
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Messaging;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Raffles;

/// <summary>
/// Passive <see cref="IBareChatMessageInterceptor"/> implementing cross-platform Live Winner Chat Catch:
/// resolves the sender's canonical <see cref="WorkspaceViewerProfile"/> across linked platforms, checks active
/// un-expired winner watches via <see cref="TimeProvider"/>, records claim metadata on the first post-draw
/// message, publishes <see cref="RaffleWinnerChatMessageEvent"/> on <see cref="IEventBus"/> for every message
/// during the catch window, and always returns <see langword="false"/> so normal chat/command processing continues.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="RaffleWinnerChatCatchInterceptor"/> class.
/// </para>
/// </remarks>
/// <param name="raffleStore">Optional raffle store for winner watch lookup and claim persistence.</param>
/// <param name="identityService">Optional viewer identity service for canonical profile resolution.</param>
/// <param name="profileStore">Optional fallback viewer profile store for profile resolution.</param>
/// <param name="eventBus">Optional event bus for publishing <see cref="RaffleWinnerChatMessageEvent"/>.</param>
/// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
[method: ActivatorUtilitiesConstructor]
public sealed class RaffleWinnerChatCatchInterceptor(
    IRaffleStore? raffleStore = null,
    IViewerIdentityService? identityService = null,
    IViewerProfileStore? profileStore = null,
    IEventBus? eventBus = null,
    TimeProvider? timeProvider = null) : IBareChatMessageInterceptor
{
    /// <summary>
    /// Maximum length stored for <see cref="WorkspaceRaffleWinner.ClaimedMessage"/>.
    /// </summary>
    private const int _maxClaimMessageLength = 500;

    /// <summary>
    /// Optional raffle persistence store.
    /// </summary>
    private readonly IRaffleStore? _raffleStore = raffleStore;

    /// <summary>
    /// Optional viewer identity service.
    /// </summary>
    private readonly IViewerIdentityService? _identityService = identityService;

    /// <summary>
    /// Optional fallback viewer profile store.
    /// </summary>
    private readonly IViewerProfileStore? _profileStore = profileStore;

    /// <summary>
    /// Optional event bus.
    /// </summary>
    private readonly IEventBus? _eventBus = eventBus;

    /// <summary>
    /// Time provider supplying UTC timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <inheritdoc/>
    public int Order => 50;

    /// <inheritdoc/>
    public bool ReceiveCommandMessages => true;

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform and user identifiers to lowercase invariant.")]
    public async ValueTask<bool> TryInterceptAsync(
        IChatMessage message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (this._raffleStore is null || message.WorkspaceId == Guid.Empty)
        {
            return false;
        }

        string normalizedPlatform = string.IsNullOrWhiteSpace(message.PlatformId)
            ? string.Empty
            : message.PlatformId.Trim().ToLowerInvariant();
        string rawSenderId = !string.IsNullOrWhiteSpace(message.Sender.PlatformUserId)
            ? message.Sender.PlatformUserId
            : message.Sender.Username;
        string normalizedUserId = string.IsNullOrWhiteSpace(rawSenderId)
            ? string.Empty
            : rawSenderId.Trim().ToLowerInvariant();

        if (string.IsNullOrEmpty(normalizedPlatform) || string.IsNullOrEmpty(normalizedUserId))
        {
            return false;
        }

        Guid? canonicalProfileId = null;
        if (this._identityService is not null)
        {
            canonicalProfileId = await this._identityService
                .ResolveProfileIdAsync(message.WorkspaceId, normalizedPlatform, normalizedUserId, cancellationToken)
                .ConfigureAwait(false);
        }

        if (!canonicalProfileId.HasValue && this._profileStore is not null)
        {
            canonicalProfileId = await this._profileStore
                .ResolveProfileIdAsync(message.WorkspaceId, normalizedPlatform, normalizedUserId, cancellationToken)
                .ConfigureAwait(false);
        }

        Guid viewerProfileId = canonicalProfileId
            ?? RaffleService.BuildDeterministicEntrantId(message.WorkspaceId, normalizedPlatform, normalizedUserId);

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        IReadOnlyList<WorkspaceRaffleWinner> activeWatches = await this._raffleStore
            .GetActiveWinnerWatchesAsync(message.WorkspaceId, viewerProfileId, now, cancellationToken)
            .ConfigureAwait(false);

        if (activeWatches.Count == 0)
        {
            return false;
        }

        string rawMessage = message.RawText ?? string.Empty;
        string boundedMessage = rawMessage.Length <= _maxClaimMessageLength
            ? rawMessage
            : rawMessage[.._maxClaimMessageLength];
        string senderDisplayName = string.IsNullOrWhiteSpace(message.Sender.DisplayName)
            ? normalizedUserId
            : message.Sender.DisplayName.Trim();

        foreach (WorkspaceRaffleWinner watch in activeWatches)
        {
            bool isFirstClaim = false;
            DateTimeOffset claimedAtUtc = watch.ClaimedAtUtc ?? now;

            if (!watch.ClaimedAtUtc.HasValue)
            {
                (bool updated, WorkspaceRaffleWinner? updatedWinner) = await this._raffleStore
                    .RecordWinnerClaimAsync(
                        message.WorkspaceId,
                        watch.Id,
                        now,
                        normalizedPlatform,
                        boundedMessage,
                        cancellationToken)
                    .ConfigureAwait(false);

                isFirstClaim = updated;
                claimedAtUtc = updatedWinner?.ClaimedAtUtc ?? now;

                if (isFirstClaim && this._eventBus is not null)
                {
                    WorkspaceRaffle? raffle = await this._raffleStore
                        .GetByIdAsync(message.WorkspaceId, watch.RaffleId, includeDetails: true, cancellationToken)
                        .ConfigureAwait(false);

                    if (raffle is not null)
                    {
                        int totalTickets = raffle.Entries
                            .Where(static e => !e.IsRemovedFromPool)
                            .Sum(static e => e.EffectiveTickets);

                        await this._eventBus.PublishAsync(
                            new RaffleUpdatedEvent(
                                WorkspaceId: raffle.WorkspaceId,
                                RaffleId: raffle.Id,
                                EventType: "WinnerClaimed",
                                Status: raffle.Status,
                                IsPrimary: raffle.IsPrimary,
                                Title: raffle.Title,
                                Slug: raffle.Slug,
                                EntryCount: raffle.Entries.Count,
                                TotalTickets: totalTickets,
                                WinnerCount: raffle.Winners.Count,
                                OccurredAtUtc: now),
                            cancellationToken).ConfigureAwait(false);
                    }
                }
            }

            if (this._eventBus is not null)
            {
                await this._eventBus.PublishAsync(
                    new RaffleWinnerChatMessageEvent(
                        WorkspaceId: message.WorkspaceId,
                        RaffleId: watch.RaffleId,
                        WinnerId: watch.Id,
                        ViewerProfileId: watch.ViewerProfileId,
                        WinnerDisplayName: watch.DisplayName,
                        PlatformId: normalizedPlatform,
                        PlatformUserId: normalizedUserId,
                        SenderDisplayName: senderDisplayName,
                        Message: rawMessage,
                        IsFirstClaimMessage: isFirstClaim,
                        ClaimedAtUtc: claimedAtUtc,
                        ClaimDeadlineUtc: watch.ClaimDeadlineUtc,
                        SentAtUtc: now),
                    cancellationToken).ConfigureAwait(false);
            }
        }

        // Passive observer: never consume the chat message.
        return false;
    }
}

