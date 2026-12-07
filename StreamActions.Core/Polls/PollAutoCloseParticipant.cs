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

namespace StreamActions.Core.Polls;

/// <summary>
/// <see cref="IEngagementAutoCloseParticipant"/> sending one-time <see cref="WorkspacePoll.WarningBeforeCloseSeconds"/>
/// warnings and closing expired <see cref="EngagementInstanceStatus.Open"/> polls with result summaries via <see cref="IEngagementAnnouncementDispatcher"/>.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="PollAutoCloseParticipant"/> class.
/// </para>
/// </remarks>
/// <param name="pollStore">Optional poll store.</param>
/// <param name="pollService">Optional poll service used to close expired polls.</param>
/// <param name="announcementDispatcher">Optional engagement announcement dispatcher.</param>
[method: ActivatorUtilitiesConstructor]
public sealed class PollAutoCloseParticipant(
    IPollStore? pollStore = null,
    IPollService? pollService = null,
    IEngagementAnnouncementDispatcher? announcementDispatcher = null) : IEngagementAutoCloseParticipant
{
    /// <summary>
    /// Optional poll persistence store.
    /// </summary>
    private readonly IPollStore? _pollStore = pollStore;

    /// <summary>
    /// Optional poll service used to close expired polls.
    /// </summary>
    private readonly IPollService? _pollService = pollService;

    /// <summary>
    /// Optional announcement dispatcher scoped to <see cref="EngagementEligibilityRules.AllowedPlatformIds"/>.
    /// </summary>
    private readonly IEngagementAnnouncementDispatcher? _announcementDispatcher = announcementDispatcher;

    /// <inheritdoc/>
    public async ValueTask<int> ProcessTimersAsync(
        DateTimeOffset utcNow,
        CancellationToken cancellationToken = default)
    {
        if (this._pollStore is null)
        {
            return 0;
        }

        IReadOnlyList<WorkspacePoll> candidates = await this._pollStore
            .GetOpenPollsWithDueTimersAsync(utcNow, cancellationToken)
            .ConfigureAwait(false);

        int processed = 0;

        foreach (WorkspacePoll poll in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (poll.Status != EngagementInstanceStatus.Open || !poll.ClosesAtUtc.HasValue)
            {
                continue;
            }

            EngagementEligibilityRules rules = EngagementEligibilityRules.FromJsonOrDefault(poll.EligibilityRulesJson);
            DateTimeOffset closesAtUtc = poll.ClosesAtUtc.Value;

            if (closesAtUtc <= utcNow)
            {
                WorkspacePoll closedPoll;
                if (this._pollService is not null)
                {
                    closedPoll = await this._pollService
                        .CloseAsync(poll.WorkspaceId, poll.Id, cancellationToken)
                        .ConfigureAwait(false);
                }
                else
                {
                    poll.Status = EngagementInstanceStatus.Closed;
                    poll.IsPrimary = false;
                    poll.ClosesAtUtc = null;
                    poll.PausedRemainingSeconds = null;
                    poll.ClosedAtUtc = utcNow;
                    poll.UpdatedAtUtc = utcNow;
                    closedPoll = await this._pollStore.UpsertPollAsync(poll, replaceOptions: false, cancellationToken).ConfigureAwait(false);
                }

                if (poll.AnnounceOnAutoClose && this._announcementDispatcher is not null)
                {
                    string summaryMessage = FormatClosedSummaryMessage(closedPoll);
                    _ = await this._announcementDispatcher
                        .DispatchClosedAsync(
                            poll.WorkspaceId,
                            EngagementFeatureType.Poll,
                            poll.Title,
                            rules.AllowedPlatformIds,
                            messageOverride: summaryMessage,
                            cancellationToken: cancellationToken)
                        .ConfigureAwait(false);
                }

                processed++;
                continue;
            }

            if (poll.WarningBeforeCloseSeconds is > 0 && !poll.CloseWarningSentAtUtc.HasValue)
            {
                TimeSpan remaining = closesAtUtc - utcNow;
                if (remaining > TimeSpan.Zero && remaining <= TimeSpan.FromSeconds(poll.WarningBeforeCloseSeconds.Value))
                {
                    poll.CloseWarningSentAtUtc = utcNow;
                    poll.UpdatedAtUtc = utcNow;
                    _ = await this._pollStore.UpsertPollAsync(poll, replaceOptions: false, cancellationToken).ConfigureAwait(false);

                    if (this._announcementDispatcher is not null)
                    {
                        _ = await this._announcementDispatcher
                            .DispatchAutoCloseWarningAsync(
                                poll.WorkspaceId,
                                EngagementFeatureType.Poll,
                                poll.Title,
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
    /// Formats a chat summary announcement for a closed poll including option counts and percentages.
    /// </summary>
    /// <param name="poll">The closed poll with options and votes.</param>
    /// <returns>The formatted summary string.</returns>
    private static string FormatClosedSummaryMessage(WorkspacePoll poll)
    {
        PollResultsSnapshot snapshot = PollService.BuildResultsSnapshot(
            poll,
            resultsVisible: true,
            viewerHasVoted: false,
            viewerVotedOptionIds: []);

        string safeTitle = string.IsNullOrWhiteSpace(poll.Title) ? "Poll" : poll.Title.Trim();
        if (snapshot.TotalVotes == 0 || snapshot.Options.Count == 0)
        {
            return $"Poll \"{safeTitle}\" is now closed! No votes were cast.";
        }

        string breakdown = string.Join(
            ", ",
            snapshot.Options.Select(static o => string.Create(
                CultureInfo.InvariantCulture,
                $"#{o.OptionNumber} {o.Label} ({o.VoteCount}, {o.VotePercent:0.#}%)")));

        return string.Create(
            CultureInfo.InvariantCulture,
            $"Poll \"{safeTitle}\" is now closed! Results ({snapshot.TotalVotes} votes): {breakdown}");
    }
}
