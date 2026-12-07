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
using System.Globalization;

namespace StreamActions.Core.Raffles;

/// <summary>
/// <see cref="IEngagementAutoCloseParticipant"/> sending one-time <see cref="WorkspaceRaffle.WarningBeforeCloseSeconds"/>
/// warnings and closing expired <see cref="EngagementInstanceStatus.Open"/> raffles with summary announcements
/// via <see cref="IEngagementAnnouncementDispatcher"/>.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="RaffleAutoCloseParticipant"/> class.
/// </para>
/// </remarks>
/// <param name="raffleStore">Optional raffle persistence store.</param>
/// <param name="raffleService">Optional raffle service used to close expired raffles.</param>
/// <param name="announcementDispatcher">Optional engagement announcement dispatcher.</param>
[method: ActivatorUtilitiesConstructor]
public sealed class RaffleAutoCloseParticipant(
    IRaffleStore? raffleStore = null,
    IRaffleService? raffleService = null,
    IEngagementAnnouncementDispatcher? announcementDispatcher = null) : IEngagementAutoCloseParticipant
{
    /// <summary>
    /// Optional raffle persistence store.
    /// </summary>
    private readonly IRaffleStore? _raffleStore = raffleStore;

    /// <summary>
    /// Optional raffle service used to close expired raffles.
    /// </summary>
    private readonly IRaffleService? _raffleService = raffleService;

    /// <summary>
    /// Optional announcement dispatcher scoped to <see cref="EngagementEligibilityRules.AllowedPlatformIds"/>.
    /// </summary>
    private readonly IEngagementAnnouncementDispatcher? _announcementDispatcher = announcementDispatcher;

    /// <inheritdoc/>
    public async ValueTask<int> ProcessTimersAsync(
        DateTimeOffset utcNow,
        CancellationToken cancellationToken = default)
    {
        if (this._raffleStore is null)
        {
            return 0;
        }

        IReadOnlyList<WorkspaceRaffle> candidates = await this._raffleStore
            .GetOpenRafflesWithDueTimersAsync(utcNow, cancellationToken)
            .ConfigureAwait(false);

        int processed = 0;

        foreach (WorkspaceRaffle raffle in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (raffle.Status != EngagementInstanceStatus.Open || !raffle.ClosesAtUtc.HasValue)
            {
                continue;
            }

            EngagementEligibilityRules rules = EngagementEligibilityRules.FromJsonOrDefault(raffle.EligibilityRulesJson);
            DateTimeOffset closesAtUtc = raffle.ClosesAtUtc.Value;

            if (closesAtUtc <= utcNow)
            {
                WorkspaceRaffle closedRaffle;
                if (this._raffleService is not null)
                {
                    closedRaffle = await this._raffleService
                        .CloseAsync(raffle.WorkspaceId, raffle.Id, cancellationToken)
                        .ConfigureAwait(false);
                }
                else
                {
                    raffle.Status = EngagementInstanceStatus.Closed;
                    raffle.IsPrimary = false;
                    raffle.ClosesAtUtc = null;
                    raffle.PausedRemainingSeconds = null;
                    raffle.ClosedAtUtc = utcNow;
                    raffle.UpdatedAtUtc = utcNow;
                    closedRaffle = await this._raffleStore.UpsertRaffleAsync(raffle, cancellationToken).ConfigureAwait(false);
                }

                if (raffle.AnnounceOnAutoClose && this._announcementDispatcher is not null)
                {
                    string summaryMessage = FormatClosedSummaryMessage(closedRaffle);
                    _ = await this._announcementDispatcher
                        .DispatchClosedAsync(
                            raffle.WorkspaceId,
                            EngagementFeatureType.Raffle,
                            raffle.Title,
                            rules.AllowedPlatformIds,
                            messageOverride: summaryMessage,
                            cancellationToken: cancellationToken)
                        .ConfigureAwait(false);
                }

                processed++;
                continue;
            }

            if (raffle.WarningBeforeCloseSeconds is > 0 && !raffle.CloseWarningSentAtUtc.HasValue)
            {
                TimeSpan remaining = closesAtUtc - utcNow;
                if (remaining > TimeSpan.Zero && remaining <= TimeSpan.FromSeconds(raffle.WarningBeforeCloseSeconds.Value))
                {
                    raffle.CloseWarningSentAtUtc = utcNow;
                    raffle.UpdatedAtUtc = utcNow;
                    _ = await this._raffleStore.UpsertRaffleAsync(raffle, cancellationToken).ConfigureAwait(false);

                    if (this._announcementDispatcher is not null)
                    {
                        _ = await this._announcementDispatcher
                            .DispatchAutoCloseWarningAsync(
                                raffle.WorkspaceId,
                                EngagementFeatureType.Raffle,
                                raffle.Title,
                                remaining,
                                rules.AllowedPlatformIds,
                                cancellationToken: cancellationToken)
                            .ConfigureAwait(false);
                    }

                    processed++;
                }
            }
        }

        return processed;
    }

    /// <summary>
    /// Formats a chat summary announcement for an auto-closed raffle including entrant and ticket counts.
    /// </summary>
    /// <param name="raffle">The closed raffle.</param>
    /// <returns>The formatted summary string.</returns>
    private static string FormatClosedSummaryMessage(WorkspaceRaffle raffle)
    {
        string safeTitle = string.IsNullOrWhiteSpace(raffle.Title) ? "Raffle" : raffle.Title.Trim();
        int entrantCount = raffle.Entries.Count;
        int totalTickets = raffle.Entries.Sum(static e => e.EffectiveTickets);

        return string.Create(
            CultureInfo.InvariantCulture,
            $"Raffle \"{safeTitle}\" is now closed! ({entrantCount} entrants, {totalTickets} tickets)");
    }
}

