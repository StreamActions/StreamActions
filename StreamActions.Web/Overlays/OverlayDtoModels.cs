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
using StreamActions.Core.Overlays;
using StreamActions.Core.Polls;
using StreamActions.Core.Timers;

namespace StreamActions.Web.Overlays;

/// <summary>
/// Full live state snapshot returned by <c>OverlayHub.JoinOverlayAsync</c> and <c>OverlayHub.GetOverlaySnapshotAsync</c>.
/// </summary>
/// <param name="OverlayId">The overlay identifier.</param>
/// <param name="WorkspaceId">The owning workspace identifier.</param>
/// <param name="Name">The overlay display name.</param>
/// <param name="Slug">The normalized overlay slug.</param>
/// <param name="Width">Canvas width in pixels.</param>
/// <param name="Height">Canvas height in pixels.</param>
/// <param name="ScalingMode">Browser-source viewport scaling mode.</param>
/// <param name="Revision">Optimistic concurrency revision counter.</param>
/// <param name="BotCulture">Workspace BCP-47 culture code (defaults to <c>en-US</c>).</param>
/// <param name="Direction">Document writing direction (<c>ltr</c> or <c>rtl</c>).</param>
/// <param name="TimeZoneId">Workspace IANA or Windows timezone identifier (defaults to <c>UTC</c>).</param>
/// <param name="SanitizedCanvasCss">Sanitized canvas-level custom CSS.</param>
/// <param name="ScopedComponentCss">Component-scoped sanitized CSS keyed by component identifier.</param>
/// <param name="ExternalFontUrls">Allowlisted external font URLs (populated only when <c>feature.overlays.external_fonts</c> is granted).</param>
/// <param name="Definition">The structured overlay canvas document.</param>
/// <param name="CountdownTimers">Initial workspace countdown timer snapshots.</param>
/// <param name="Counters">Initial workspace counter values.</param>
/// <param name="Polls">Initial active primary and pinned poll snapshots.</param>
/// <param name="Queues">Initial active viewer queue snapshots.</param>
/// <param name="Raffles">Initial active raffle snapshots.</param>
/// <param name="NowPlaying">Metadata-only currently playing song request snapshot, if any.</param>
/// <param name="Cups">Initial persisted overlay physics cup snapshots.</param>
public sealed record OverlaySnapshotDto(
    Guid OverlayId,
    Guid WorkspaceId,
    string Name,
    string Slug,
    int Width,
    int Height,
    OverlayScalingMode ScalingMode,
    int Revision,
    string BotCulture,
    string Direction,
    string TimeZoneId,
    string SanitizedCanvasCss,
    IReadOnlyDictionary<Guid, string> ScopedComponentCss,
    IReadOnlyList<string> ExternalFontUrls,
    OverlayDefinitionDocument Definition,
    IReadOnlyList<OverlayCountdownTimerDto> CountdownTimers,
    IReadOnlyList<OverlayCounterDto> Counters,
    IReadOnlyList<OverlayPollSnapshotDto> Polls,
    IReadOnlyList<OverlayViewerQueueSnapshotDto> Queues,
    IReadOnlyList<OverlayRaffleSnapshotDto> Raffles,
    OverlayNowPlayingDto? NowPlaying,
    IReadOnlyList<CupStateSnapshot>? Cups = null);

/// <summary>
/// Live countdown timer snapshot projected for browser-source overlay rendering.
/// </summary>
/// <param name="TimerId">The countdown timer identifier.</param>
/// <param name="Name">The timer display name.</param>
/// <param name="Slug">The normalized timer slug.</param>
/// <param name="RunStatus">The current timer run status.</param>
/// <param name="RemainingSeconds">Remaining duration in seconds at snapshot time.</param>
/// <param name="FormattedRemaining">Formatted <c>HH:MM:SS</c> string.</param>
/// <param name="FormattedDisplayText">Rendered display template text.</param>
/// <param name="TargetEndUtc">UTC deadline when running, or <see langword="null"/> when paused/stopped.</param>
public sealed record OverlayCountdownTimerDto(
    Guid TimerId,
    string Name,
    string Slug,
    CountdownTimerRunStatus RunStatus,
    long RemainingSeconds,
    string FormattedRemaining,
    string FormattedDisplayText,
    DateTimeOffset? TargetEndUtc);

/// <summary>
/// Live counter snapshot projected for browser-source overlay rendering.
/// </summary>
/// <param name="CounterId">The counter identifier.</param>
/// <param name="CounterName">The counter name.</param>
/// <param name="ScopeMode">The counter scope mode.</param>
/// <param name="GameCategory">The game or category name for per-game counters.</param>
/// <param name="CurrentValue">Current counter numeric value.</param>
public sealed record OverlayCounterDto(
    Guid CounterId,
    string CounterName,
    CounterScopeMode ScopeMode,
    string GameCategory,
    long CurrentValue);

/// <summary>
/// Individual poll option tally projected for overlay chart rendering.
/// </summary>
/// <param name="OptionId">The option identifier.</param>
/// <param name="OptionNumber">The 1-based option number.</param>
/// <param name="Label">The option display label.</param>
/// <param name="VoteCount">Total votes cast for this option (zeroed if results are hidden).</param>
/// <param name="VotePercent">Share of total votes (<c>0..100</c>, zeroed if results are hidden).</param>
public sealed record OverlayPollOptionDto(
    Guid OptionId,
    int OptionNumber,
    string Label,
    int VoteCount,
    double VotePercent);

/// <summary>
/// Live poll snapshot projected for browser-source SVG chart rendering.
/// </summary>
/// <param name="PollId">The poll identifier.</param>
/// <param name="Title">The poll question or title.</param>
/// <param name="Slug">The normalized poll slug.</param>
/// <param name="IsPrimary">Whether this poll is the active primary poll.</param>
/// <param name="Status">Current poll status (<c>Open</c>, <c>Locked</c>, <c>Closed</c>, etc.).</param>
/// <param name="DisplayType">Chart style (<see cref="PollDisplayType.BarChart"/>, <see cref="PollDisplayType.PieChart"/>, or <see cref="PollDisplayType.DonutChart"/>).</param>
/// <param name="ResultsVisibility">Configured results visibility rule.</param>
/// <param name="ShowVoteCount">Whether numeric vote counts should be rendered.</param>
/// <param name="ShowVotePercent">Whether vote percentages should be rendered.</param>
/// <param name="ResultsVisible">Whether numeric tallies are currently visible on the overlay.</param>
/// <param name="TotalVotes">Total votes cast.</param>
/// <param name="ClosesAtUtc">Optional UTC auto-close timestamp.</param>
/// <param name="PausedRemainingSeconds">Remaining seconds when locked.</param>
/// <param name="Options">Ordered option tallies.</param>
public sealed record OverlayPollSnapshotDto(
    Guid PollId,
    string Title,
    string Slug,
    bool IsPrimary,
    EngagementInstanceStatus Status,
    PollDisplayType DisplayType,
    PollResultsVisibility ResultsVisibility,
    bool ShowVoteCount,
    bool ShowVotePercent,
    bool ResultsVisible,
    int TotalVotes,
    DateTimeOffset? ClosesAtUtc,
    int? PausedRemainingSeconds,
    IReadOnlyList<OverlayPollOptionDto> Options);

/// <summary>
/// Individual viewer queue entry projected for overlay rendering.
/// </summary>
/// <param name="Position">1-based queue position.</param>
/// <param name="DisplayName">The entrant display name.</param>
public sealed record OverlayViewerQueueEntryDto(
    int Position,
    string DisplayName);

/// <summary>
/// Live viewer queue snapshot projected for overlay rendering.
/// </summary>
/// <param name="QueueId">The queue identifier.</param>
/// <param name="Title">The queue title.</param>
/// <param name="Slug">The normalized queue slug.</param>
/// <param name="IsPrimary">Whether this queue is the active primary queue.</param>
/// <param name="Status">Current queue lifecycle status.</param>
/// <param name="WaitingCount">Total waiting entrants.</param>
/// <param name="Entries">Ordered waiting entries.</param>
public sealed record OverlayViewerQueueSnapshotDto(
    Guid QueueId,
    string Title,
    string Slug,
    bool IsPrimary,
    EngagementInstanceStatus Status,
    int WaitingCount,
    IReadOnlyList<OverlayViewerQueueEntryDto> Entries);

/// <summary>
/// Live raffle/giveaway snapshot projected for overlay rendering.
/// </summary>
/// <param name="RaffleId">The raffle identifier.</param>
/// <param name="Title">The raffle title.</param>
/// <param name="Slug">The normalized raffle slug.</param>
/// <param name="IsPrimary">Whether this raffle is the active primary raffle.</param>
/// <param name="Status">Current raffle lifecycle status.</param>
/// <param name="Keyword">Optional chat entry keyword.</param>
/// <param name="EntryCount">Total entries recorded.</param>
/// <param name="LatestWinnerDisplayName">Most recently drawn winner display name, if any.</param>
public sealed record OverlayRaffleSnapshotDto(
    Guid RaffleId,
    string Title,
    string Slug,
    bool IsPrimary,
    EngagementInstanceStatus Status,
    string? Keyword,
    int EntryCount,
    string? LatestWinnerDisplayName);

/// <summary>
/// Metadata-only currently playing song request snapshot (never exposes video embed or player URLs).
/// </summary>
/// <param name="ItemId">The playing song queue item identifier.</param>
/// <param name="Title">Track display title.</param>
/// <param name="ChannelTitle">Artist or channel title.</param>
/// <param name="RequesterDisplayName">Requesting viewer display name.</param>
/// <param name="DurationSeconds">Track duration in seconds.</param>
/// <param name="QueuedCount">Number of remaining upcoming queued tracks.</param>
public sealed record OverlayNowPlayingDto(
    Guid ItemId,
    string Title,
    string ChannelTitle,
    string RequesterDisplayName,
    int DurationSeconds,
    int QueuedCount);

/// <summary>
/// Real-time media/visual alert payload pushed from <c>OverlayHub</c> to connected renderers.
/// </summary>
/// <param name="AlertId">The alert/queue item identifier.</param>
/// <param name="WorkspaceId">The owning workspace identifier.</param>
/// <param name="File">Optional media file key or Media VFS asset identifier.</param>
/// <param name="DurationSeconds">Alert display duration in seconds.</param>
/// <param name="Volume">Audio playback volume (<c>0..1</c>).</param>
/// <param name="Css">Optional sanitized custom CSS.</param>
/// <param name="Message">Optional alert message text.</param>
/// <param name="EventCategory">Optional normalized event category (for variation matching).</param>
/// <param name="ActorDisplayName">Optional triggering actor display name.</param>
/// <param name="Amount">Optional numeric event amount (bits, tip, viewers).</param>
/// <param name="IsTest">Whether this dispatch is an isolated synthetic test alert.</param>
public sealed record OverlayAlertDispatchDto(
    Guid AlertId,
    Guid WorkspaceId,
    string? File,
    double DurationSeconds,
    double Volume,
    string? Css,
    string? Message,
    string? EventCategory = null,
    string? ActorDisplayName = null,
    decimal? Amount = null,
    bool IsTest = false);

/// <summary>
/// Real-time text-only alert payload pushed from <c>OverlayHub</c> to connected renderers.
/// </summary>
/// <param name="AlertId">The alert/queue item identifier.</param>
/// <param name="WorkspaceId">The owning workspace identifier.</param>
/// <param name="Message">Alert message text.</param>
/// <param name="DurationSeconds">Alert display duration in seconds.</param>
/// <param name="Css">Optional sanitized custom CSS.</param>
/// <param name="IsTest">Whether this dispatch is an isolated synthetic test alert.</param>
public sealed record OverlayAlertTextDispatchDto(
    Guid AlertId,
    Guid WorkspaceId,
    string Message,
    double DurationSeconds,
    string? Css,
    bool IsTest = false);

/// <summary>
/// Real-time soundboard audio hook payload pushed from <c>OverlayHub</c> to connected renderers.
/// </summary>
/// <param name="SoundId">The dispatch identifier.</param>
/// <param name="WorkspaceId">The owning workspace identifier.</param>
/// <param name="Hook">Soundboard hook identifier or Media VFS asset identifier.</param>
/// <param name="Volume">Playback volume (<c>0..1</c>).</param>
/// <param name="IsTest">Whether this dispatch is an isolated synthetic test sound.</param>
public sealed record OverlaySoundDispatchDto(
    Guid SoundId,
    Guid WorkspaceId,
    string Hook,
    double Volume,
    bool IsTest = false);
