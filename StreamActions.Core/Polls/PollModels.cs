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
using StreamActions.Core.Entities.Features;

namespace StreamActions.Core.Polls;

/// <summary>
/// Controls when poll vote tallies become visible to viewers.
/// </summary>
public enum PollResultsVisibility
{
    /// <summary>
    /// Live vote tallies are visible to all viewers while the poll is open.
    /// </summary>
    Live = 0,

    /// <summary>
    /// Vote tallies are revealed to each viewer only after they have cast a vote (or after the poll closes).
    /// </summary>
    AfterVoting = 1,

    /// <summary>
    /// Vote tallies remain hidden from viewers until the poll is permanently closed.
    /// </summary>
    AfterClose = 2,
}

/// <summary>
/// Specifies the visual chart representation for poll results in the web panel and overlays.
/// </summary>
public enum PollDisplayType
{
    /// <summary>
    /// Horizontal or vertical bar chart.
    /// </summary>
    BarChart = 0,

    /// <summary>
    /// Solid circular pie chart.
    /// </summary>
    PieChart = 1,

    /// <summary>
    /// Ring-shaped donut chart.
    /// </summary>
    DonutChart = 2,
}

/// <summary>
/// Represents an editable or unsaved-Draft poll payload used for creation, editing, and zero-write cloning.
/// </summary>
/// <param name="WorkspaceId">The parent workspace identifier.</param>
/// <param name="Title">The human-readable poll question or title.</param>
/// <param name="Slug">Optional requested slug; derived from <paramref name="Title"/> when blank.</param>
/// <param name="IsPrimary">Whether the poll is marked primary.</param>
/// <param name="Status">The lifecycle status (always <see cref="EngagementInstanceStatus.Draft"/> for unsaved clone drafts).</param>
/// <param name="EligibilityRules">The parsed eligibility rules for voting in this poll.</param>
/// <param name="AllowVoteChange">Whether voters may replace their vote while the poll is open.</param>
/// <param name="RequireCommandToVote">Whether chat votes require <c>!vote</c> or a custom voting command.</param>
/// <param name="CustomVotingCommand">Optional workspace-unique custom voting command trigger without leading <c>!</c>.</param>
/// <param name="MaxChoices">Maximum number of distinct options a voter may select (<c>&gt;= 1</c>).</param>
/// <param name="AllowOptionTextVoting">Whether exact case-insensitive option label text matches are accepted.</param>
/// <param name="AutoCloseDurationSeconds">Optional auto-close countdown duration in seconds.</param>
/// <param name="WarningBeforeCloseSeconds">Optional warning lead time in seconds prior to auto-close.</param>
/// <param name="AnnounceOnAutoClose">Whether to announce summary results in chat upon auto-close.</param>
/// <param name="ResultsVisibility">When results become visible to viewers.</param>
/// <param name="DisplayType">Chart visualization style.</param>
/// <param name="ShowVoteCount">Whether to show raw vote counts.</param>
/// <param name="ShowVotePercent">Whether to show vote percentages.</param>
/// <param name="ClosesAtUtc">Optional UTC auto-close timestamp (<see langword="null"/> for unsaved clone drafts).</param>
/// <param name="PausedRemainingSeconds">Optional paused remaining seconds (<see langword="null"/> for unsaved clone drafts).</param>
/// <param name="CloseWarningSentAtUtc">Optional UTC close warning sent timestamp (<see langword="null"/> for unsaved clone drafts).</param>
/// <param name="Options">Ordered list of option labels.</param>
public sealed record PollDraft(
    Guid WorkspaceId,
    string Title,
    string Slug = "",
    bool IsPrimary = false,
    EngagementInstanceStatus Status = EngagementInstanceStatus.Draft,
    EngagementEligibilityRules? EligibilityRules = null,
    bool AllowVoteChange = false,
    bool RequireCommandToVote = true,
    string? CustomVotingCommand = null,
    int MaxChoices = 1,
    bool AllowOptionTextVoting = true,
    int? AutoCloseDurationSeconds = null,
    int? WarningBeforeCloseSeconds = null,
    bool AnnounceOnAutoClose = true,
    PollResultsVisibility ResultsVisibility = PollResultsVisibility.Live,
    PollDisplayType DisplayType = PollDisplayType.BarChart,
    bool ShowVoteCount = true,
    bool ShowVotePercent = true,
    DateTimeOffset? ClosesAtUtc = null,
    int? PausedRemainingSeconds = null,
    DateTimeOffset? CloseWarningSentAtUtc = null,
    IReadOnlyList<string>? Options = null);

/// <summary>
/// Input parameters for casting a vote using explicit <see cref="WorkspacePollOption.Id"/> selections (such as portal buttons).
/// </summary>
/// <param name="WorkspaceId">The workspace identifier.</param>
/// <param name="PollId">The target poll identifier.</param>
/// <param name="OptionIds">One or more selected option identifiers.</param>
/// <param name="PlatformId">The originating platform identifier.</param>
/// <param name="PlatformUserId">The originating platform user identifier.</param>
/// <param name="DisplayName">The voter's display name.</param>
/// <param name="IsNonChatChannel">Whether the vote originated outside chat (such as the Public Viewer Portal or Discord interactions).</param>
/// <param name="ViewerProfileId">Optional pre-resolved canonical viewer profile identifier.</param>
/// <param name="Designations">Runtime platform designations observed for the voter.</param>
/// <param name="SubscriptionTier">Optional runtime subscription tier observed for the voter.</param>
/// <param name="DiscordRoleIds">Optional runtime Discord role identifiers held by the voter.</param>
public sealed record PollVoteByOptionIdsRequest(
    Guid WorkspaceId,
    Guid PollId,
    IReadOnlyList<Guid> OptionIds,
    string PlatformId,
    string PlatformUserId,
    string DisplayName,
    bool IsNonChatChannel = true,
    Guid? ViewerProfileId = null,
    PlatformUserDesignations Designations = PlatformUserDesignations.None,
    int? SubscriptionTier = null,
    IReadOnlyCollection<string>? DiscordRoleIds = null);

/// <summary>
/// Input parameters for casting a vote from raw text input (such as <c>!vote</c>, a custom voting command, or bare chat).
/// </summary>
/// <param name="WorkspaceId">The workspace identifier.</param>
/// <param name="PollId">The target poll identifier.</param>
/// <param name="Input">The raw selection text supplied by the voter.</param>
/// <param name="PlatformId">The originating platform identifier.</param>
/// <param name="PlatformUserId">The originating platform user identifier.</param>
/// <param name="DisplayName">The voter's display name.</param>
/// <param name="IsBareChatMessage"><see langword="true"/> when evaluating an unprefixed bare chat message.</param>
/// <param name="IsNonChatChannel">Whether the vote originated outside chat.</param>
/// <param name="ViewerProfileId">Optional pre-resolved canonical viewer profile identifier.</param>
/// <param name="Designations">Runtime platform designations observed for the voter.</param>
/// <param name="SubscriptionTier">Optional runtime subscription tier observed for the voter.</param>
/// <param name="DiscordRoleIds">Optional runtime Discord role identifiers held by the voter.</param>
public sealed record PollVoteFromInputRequest(
    Guid WorkspaceId,
    Guid PollId,
    string Input,
    string PlatformId,
    string PlatformUserId,
    string DisplayName,
    bool IsBareChatMessage = false,
    bool IsNonChatChannel = false,
    Guid? ViewerProfileId = null,
    PlatformUserDesignations Designations = PlatformUserDesignations.None,
    int? SubscriptionTier = null,
    IReadOnlyCollection<string>? DiscordRoleIds = null);

/// <summary>
/// Outcome of attempting to cast or update a viewer's vote in a poll.
/// </summary>
/// <param name="Succeeded">Whether the vote was accepted and persisted.</param>
/// <param name="FailureReason">Normalized machine-readable failure code when <paramref name="Succeeded"/> is <see langword="false"/>.</param>
/// <param name="Poll">The target poll snapshot after the operation.</param>
/// <param name="SelectedOptions">The options selected by the vote when succeeded.</param>
/// <param name="ReplacedPreviousVote"><see langword="true"/> if this vote replaced a previous vote via <see cref="WorkspacePoll.AllowVoteChange"/>.</param>
public sealed record PollVoteResult(
    bool Succeeded,
    string? FailureReason = null,
    WorkspacePoll? Poll = null,
    IReadOnlyList<WorkspacePollOption>? SelectedOptions = null,
    bool ReplacedPreviousVote = false);

/// <summary>
/// Computed vote tally and percentage for a single <see cref="WorkspacePollOption"/>.
/// </summary>
/// <param name="OptionId">The option identifier.</param>
/// <param name="OptionNumber">The 1-based option number.</param>
/// <param name="Label">The option display label.</param>
/// <param name="VoteCount">The vote count (zeroed when results are hidden from the requesting viewer).</param>
/// <param name="VotePercent">The percentage of total votes (zeroed when results are hidden from the requesting viewer).</param>
public sealed record PollOptionResult(
    Guid OptionId,
    int OptionNumber,
    string Label,
    int VoteCount,
    double VotePercent);

/// <summary>
/// Computed poll results snapshot respecting <see cref="PollResultsVisibility"/> for viewer queries.
/// </summary>
/// <param name="PollId">The poll identifier.</param>
/// <param name="WorkspaceId">The workspace identifier.</param>
/// <param name="Title">The poll title.</param>
/// <param name="Slug">The normalized poll slug.</param>
/// <param name="Status">The current poll lifecycle status.</param>
/// <param name="ResultsVisibility">Configured visibility rule.</param>
/// <param name="DisplayType">Configured chart display type.</param>
/// <param name="ShowVoteCount">Whether vote counts should be displayed.</param>
/// <param name="ShowVotePercent">Whether vote percentages should be displayed.</param>
/// <param name="ResultsVisible">Whether numeric tallies are visible to the caller.</param>
/// <param name="ViewerHasVoted">Whether the requesting viewer has cast at least one vote in this poll.</param>
/// <param name="TotalVotes">Total option votes cast (zeroed when <paramref name="ResultsVisible"/> is <see langword="false"/>).</param>
/// <param name="TotalVoters">Distinct canonical voters (zeroed when <paramref name="ResultsVisible"/> is <see langword="false"/>).</param>
/// <param name="Options">Per-option breakdowns ordered by <see cref="PollOptionResult.OptionNumber"/>.</param>
/// <param name="ViewerVotedOptionIds">Option identifiers selected by the requesting viewer, if any.</param>
public sealed record PollResultsSnapshot(
    Guid PollId,
    Guid WorkspaceId,
    string Title,
    string Slug,
    EngagementInstanceStatus Status,
    PollResultsVisibility ResultsVisibility,
    PollDisplayType DisplayType,
    bool ShowVoteCount,
    bool ShowVotePercent,
    bool ResultsVisible,
    bool ViewerHasVoted,
    int TotalVotes,
    int TotalVoters,
    IReadOnlyList<PollOptionResult> Options,
    IReadOnlyList<Guid> ViewerVotedOptionIds);

/// <summary>
/// Event published on <see cref="IEventBus"/> whenever a poll or its votes change.
/// </summary>
/// <param name="WorkspaceId">The workspace identifier.</param>
/// <param name="PollId">The affected poll identifier.</param>
/// <param name="EventType">The change classification (for example, <c>Created</c>, <c>Updated</c>, <c>Opened</c>, <c>Locked</c>, <c>Unlocked</c>, <c>Closed</c>, <c>Voted</c>, <c>VotesReset</c>, <c>Deleted</c>, or <c>PrimaryChanged</c>).</param>
/// <param name="Status">The poll status after the change.</param>
/// <param name="ResultsVisibility">The poll's configured results visibility rule.</param>
/// <param name="DisplayType">The poll's configured display chart type.</param>
/// <param name="ShowVoteCount">Whether raw vote counts are displayed.</param>
/// <param name="ShowVotePercent">Whether vote percentages are displayed.</param>
/// <param name="TotalVotes">Total option votes cast.</param>
/// <param name="TotalVoters">Distinct canonical voters.</param>
/// <param name="Options">Per-option tallies ordered by option number.</param>
/// <param name="OccurredAtUtc">The UTC timestamp when the change occurred.</param>
public sealed record PollUpdatedEvent(
    Guid WorkspaceId,
    Guid PollId,
    string EventType,
    EngagementInstanceStatus Status,
    PollResultsVisibility ResultsVisibility,
    PollDisplayType DisplayType,
    bool ShowVoteCount,
    bool ShowVotePercent,
    int TotalVotes,
    int TotalVoters,
    IReadOnlyList<PollOptionResult> Options,
    DateTimeOffset OccurredAtUtc);
