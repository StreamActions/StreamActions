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

using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Polls;

namespace StreamActions.Core.Entities.Features;

/// <summary>
/// Represents a bot-managed multi-instance poll within a <see cref="Workspace"/>.
/// </summary>
public sealed class WorkspacePoll
{
    /// <summary>
    /// Gets or sets the unique poll identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the parent <see cref="Workspace"/> identifier.
    /// </summary>
    public Guid WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets the human-readable poll question or title.
    /// </summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the unique workspace-scoped normalized slug identifying this poll.
    /// </summary>
    public string Slug { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether this poll is the active primary poll for bare <c>!vote</c> and bare chat voting.
    /// </summary>
    public bool IsPrimary { get; set; }

    /// <summary>
    /// Gets or sets the lifecycle status of this poll instance.
    /// </summary>
    public EngagementInstanceStatus Status { get; set; } = EngagementInstanceStatus.Draft;

    /// <summary>
    /// Gets or sets the serialized <see cref="EngagementEligibilityRules"/> JSON payload.
    /// </summary>
    public string EligibilityRulesJson { get; set; } = "{}";

    /// <summary>
    /// Gets or sets a value indicating whether voters may change or replace their existing vote while the poll is open.
    /// </summary>
    public bool AllowVoteChange { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether viewers must use a command (such as <c>!vote</c> or <see cref="CustomVotingCommand"/>) to vote in chat.
    /// </summary>
    public bool RequireCommandToVote { get; set; } = true;

    /// <summary>
    /// Gets or sets an optional workspace-unique custom voting command trigger (normalized lowercase without leading <c>!</c>).
    /// </summary>
    public string? CustomVotingCommand { get; set; }

    /// <summary>
    /// Gets or sets the maximum number of options a single voter may select (<c>1</c> for single-choice, <c>&gt; 1</c> for multi-choice).
    /// </summary>
    public int MaxChoices { get; set; } = 1;

    /// <summary>
    /// Gets or sets a value indicating whether voters may cast votes by exact case-insensitive option label text in addition to option number.
    /// </summary>
    public bool AllowOptionTextVoting { get; set; } = true;

    /// <summary>
    /// Gets or sets the optional auto-close countdown duration in seconds applied when opened.
    /// </summary>
    public int? AutoCloseDurationSeconds { get; set; }

    /// <summary>
    /// Gets or sets the UTC deadline at which the open poll automatically closes, or <see langword="null"/> when paused or unconfigured.
    /// </summary>
    public DateTimeOffset? ClosesAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the remaining countdown seconds preserved while the poll is <see cref="EngagementInstanceStatus.Locked"/>.
    /// </summary>
    public int? PausedRemainingSeconds { get; set; }

    /// <summary>
    /// Gets or sets the optional number of seconds prior to <see cref="ClosesAtUtc"/> when a close warning announcement is dispatched.
    /// </summary>
    public int? WarningBeforeCloseSeconds { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the close warning announcement was sent, preventing duplicate warnings.
    /// </summary>
    public DateTimeOffset? CloseWarningSentAtUtc { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether a chat summary announcement is sent when this poll closes automatically.
    /// </summary>
    public bool AnnounceOnAutoClose { get; set; } = true;

    /// <summary>
    /// Gets or sets when poll results become visible to viewers.
    /// </summary>
    public PollResultsVisibility ResultsVisibility { get; set; } = PollResultsVisibility.Live;

    /// <summary>
    /// Gets or sets the visual chart style used to render poll results.
    /// </summary>
    public PollDisplayType DisplayType { get; set; } = PollDisplayType.BarChart;

    /// <summary>
    /// Gets or sets a value indicating whether raw vote counts are displayed alongside options.
    /// </summary>
    public bool ShowVoteCount { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether vote percentages are displayed alongside options.
    /// </summary>
    public bool ShowVotePercent { get; set; } = true;

    /// <summary>
    /// Gets or sets the UTC timestamp when the poll was created.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the poll was last updated.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the poll was closed, if closed.
    /// </summary>
    public DateTimeOffset? ClosedAtUtc { get; set; }

    /// <summary>
    /// Gets the configured voting options belonging to this poll.
    /// </summary>
    public ICollection<WorkspacePollOption> Options { get; } = [];

    /// <summary>
    /// Gets the cast viewer votes belonging to this poll.
    /// </summary>
    public ICollection<WorkspacePollVote> Votes { get; } = [];
}
