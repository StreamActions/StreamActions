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
using System.Text.Json;

namespace StreamActions.Core.Raffles;

/// <summary>
/// Controls how multiple matching <see cref="RaffleWeightRule"/> definitions are combined into bonus tickets.
/// </summary>
public enum RaffleWeightStackingMode
{
    /// <summary>
    /// Applies only the single highest bonus contribution among all matching weight rules.
    /// </summary>
    HighestMatch = 0,

    /// <summary>
    /// Sums the bonus contributions from every matching weight rule.
    /// </summary>
    Additive = 1,
}

/// <summary>
/// Identifies the audience attribute or role evaluated by a <see cref="RaffleWeightRule"/>.
/// </summary>
public enum RaffleWeightRuleKind
{
    /// <summary>
    /// Matches viewers holding the <see cref="PlatformUserDesignations.Follower"/> designation.
    /// </summary>
    Follower = 0,

    /// <summary>
    /// Matches viewers holding the <see cref="PlatformUserDesignations.Vip"/> designation.
    /// </summary>
    Vip = 1,

    /// <summary>
    /// Matches viewers holding the <see cref="PlatformUserDesignations.Moderator"/> designation.
    /// </summary>
    Moderator = 2,

    /// <summary>
    /// Matches viewers holding the <see cref="PlatformUserDesignations.Broadcaster"/> designation.
    /// </summary>
    Broadcaster = 3,

    /// <summary>
    /// Matches viewers with at least <see cref="RaffleWeightRule.MinimumSubscriptionTier"/>.
    /// </summary>
    SubscriptionTier = 4,

    /// <summary>
    /// Matches viewers holding <see cref="RaffleWeightRule.DiscordRoleId"/>.
    /// </summary>
    DiscordRole = 5,

    /// <summary>
    /// Matches viewers belonging to custom permission group <see cref="RaffleWeightRule.CustomGroupId"/>.
    /// </summary>
    CustomGroup = 6,

    /// <summary>
    /// Matches viewers entering from or linked to <see cref="RaffleWeightRule.PlatformId"/>.
    /// </summary>
    Platform = 7,
}

/// <summary>
/// Defines a zero-cost ticket weighting rule granting bonus entries and/or a ticket multiplier for matching tiers, roles, groups, or platforms.
/// </summary>
/// <param name="Kind">The viewer attribute evaluated by this rule.</param>
/// <param name="BonusEntries">Flat bonus tickets granted when matched (<c>&gt;= 0</c>).</param>
/// <param name="TicketMultiplier">Optional ticket multiplier applied to purchased entries (<c>1.0</c> = no multiplier).</param>
/// <param name="MinimumSubscriptionTier">Optional minimum subscription tier (<c>1</c>, <c>2</c>, or <c>3</c>) when <paramref name="Kind"/> is <see cref="RaffleWeightRuleKind.SubscriptionTier"/>.</param>
/// <param name="DiscordRoleId">Optional Discord role identifier when <paramref name="Kind"/> is <see cref="RaffleWeightRuleKind.DiscordRole"/>.</param>
/// <param name="CustomGroupId">Optional workspace custom permission group identifier when <paramref name="Kind"/> is <see cref="RaffleWeightRuleKind.CustomGroup"/>.</param>
/// <param name="PlatformId">Optional platform identifier when <paramref name="Kind"/> is <see cref="RaffleWeightRuleKind.Platform"/>.</param>
public sealed record RaffleWeightRule(
    RaffleWeightRuleKind Kind,
    int BonusEntries = 0,
    double TicketMultiplier = 1.0,
    int? MinimumSubscriptionTier = null,
    string? DiscordRoleId = null,
    Guid? CustomGroupId = null,
    string? PlatformId = null)
{
    /// <summary>
    /// Cached JSON serializer options used when serializing and deserializing <see cref="RaffleWeightRule"/> lists.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
    };

    /// <summary>
    /// Serializes a list of <see cref="RaffleWeightRule"/> definitions to a compact JSON array string.
    /// </summary>
    /// <param name="rules">The weight rules to serialize, or <see langword="null"/>.</param>
    /// <returns>The serialized JSON array string.</returns>
    public static string SerializeList(IReadOnlyList<RaffleWeightRule>? rules) =>
        rules is null || rules.Count == 0
            ? "[]"
            : JsonSerializer.Serialize(rules, _jsonOptions);

    /// <summary>
    /// Deserializes a list of <see cref="RaffleWeightRule"/> definitions from JSON, returning an empty list when blank or malformed.
    /// </summary>
    /// <param name="json">The serialized JSON string, or <see langword="null"/>.</param>
    /// <returns>The deserialized weight rule list.</returns>
    public static IReadOnlyList<RaffleWeightRule> ParseListOrEmpty(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<RaffleWeightRule>>(json, _jsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}

/// <summary>
/// Represents an editable or unsaved-Draft raffle payload used for creation, editing, and zero-write cloning.
/// </summary>
/// <param name="WorkspaceId">The parent workspace identifier.</param>
/// <param name="Title">The human-readable raffle or giveaway title.</param>
/// <param name="Slug">Optional requested slug; derived from <paramref name="Title"/> when blank.</param>
/// <param name="IsPrimary">Whether the raffle is marked primary.</param>
/// <param name="Status">The lifecycle status (always <see cref="EngagementInstanceStatus.Draft"/> for unsaved clone drafts).</param>
/// <param name="Keyword">Optional chat entry keyword.</param>
/// <param name="EligibilityRules">The parsed eligibility rules for entering this raffle.</param>
/// <param name="EntryCostPoints">Loyalty points charged per purchased entry (<c>0</c> for free).</param>
/// <param name="MaxEntriesPerViewer">Maximum purchased entries allowed per canonical viewer (<c>&gt;= 1</c>).</param>
/// <param name="MaxTotalTicketsPerViewer">Optional total ticket cap (purchased plus bonus) per canonical viewer.</param>
/// <param name="RefundOnCancelBeforeDraw">Whether purchased points are refunded when canceled before any winner is drawn.</param>
/// <param name="WeightStackingMode">How multiple matching weight rules combine.</param>
/// <param name="WeightRules">Zero-cost ticket weighting rules.</param>
/// <param name="RemoveWinnerOnRedraw">Whether a drawn winner's entry is removed from subsequent draws/rerolls.</param>
/// <param name="RepeatWinnerCooldownHours">Cross-raffle repeat-winner cooldown duration in hours.</param>
/// <param name="RepeatWinnerCooldownRaffles">Cross-raffle repeat-winner cooldown measured in prior raffles with winners.</param>
/// <param name="AllowRepeatWinnersOverride">Whether cross-raffle repeat-winner cooldowns are bypassed.</param>
/// <param name="WinnerClaimTimeoutSeconds">Live Winner Chat Catch window duration in seconds.</param>
/// <param name="AutoCloseDurationSeconds">Optional auto-close countdown duration in seconds.</param>
/// <param name="WarningBeforeCloseSeconds">Optional warning lead time in seconds prior to auto-close.</param>
/// <param name="AnnounceOnAutoClose">Whether to announce summary results in chat upon auto-close.</param>
/// <param name="ClosesAtUtc">Optional UTC auto-close timestamp (<see langword="null"/> for unsaved clone drafts).</param>
/// <param name="PausedRemainingSeconds">Optional paused remaining seconds (<see langword="null"/> for unsaved clone drafts).</param>
/// <param name="CloseWarningSentAtUtc">Optional UTC close warning sent timestamp (<see langword="null"/> for unsaved clone drafts).</param>
public sealed record RaffleDraft(
    Guid WorkspaceId,
    string Title,
    string Slug = "",
    bool IsPrimary = false,
    EngagementInstanceStatus Status = EngagementInstanceStatus.Draft,
    string? Keyword = null,
    EngagementEligibilityRules? EligibilityRules = null,
    long EntryCostPoints = 0,
    int MaxEntriesPerViewer = 1,
    int? MaxTotalTicketsPerViewer = null,
    bool RefundOnCancelBeforeDraw = true,
    RaffleWeightStackingMode WeightStackingMode = RaffleWeightStackingMode.HighestMatch,
    IReadOnlyList<RaffleWeightRule>? WeightRules = null,
    bool RemoveWinnerOnRedraw = true,
    int RepeatWinnerCooldownHours = 0,
    int RepeatWinnerCooldownRaffles = 0,
    bool AllowRepeatWinnersOverride = false,
    int WinnerClaimTimeoutSeconds = 60,
    int? AutoCloseDurationSeconds = null,
    int? WarningBeforeCloseSeconds = null,
    bool AnnounceOnAutoClose = true,
    DateTimeOffset? ClosesAtUtc = null,
    int? PausedRemainingSeconds = null,
    DateTimeOffset? CloseWarningSentAtUtc = null);

/// <summary>
/// Input parameters for entering a viewer into an open raffle.
/// </summary>
/// <param name="WorkspaceId">The workspace identifier.</param>
/// <param name="RaffleId">The target raffle identifier.</param>
/// <param name="PlatformId">The originating platform identifier.</param>
/// <param name="PlatformUserId">The originating platform-specific user identifier.</param>
/// <param name="DisplayName">The viewer's display name.</param>
/// <param name="RequestedEntries">The number of entries requested to purchase (<c>&gt;= 1</c>).</param>
/// <param name="IsNonChatChannel">Whether the entry originated outside chat (such as the Public Viewer Portal or Discord).</param>
/// <param name="ViewerProfileId">Optional pre-resolved canonical viewer profile identifier.</param>
/// <param name="Designations">Runtime platform designations observed for the viewer.</param>
/// <param name="SubscriptionTier">Optional runtime subscription tier observed for the viewer.</param>
/// <param name="DiscordRoleIds">Optional runtime Discord role identifiers held by the viewer.</param>
public sealed record RaffleEnterRequest(
    Guid WorkspaceId,
    Guid RaffleId,
    string PlatformId,
    string PlatformUserId,
    string DisplayName,
    int RequestedEntries = 1,
    bool IsNonChatChannel = false,
    Guid? ViewerProfileId = null,
    PlatformUserDesignations Designations = PlatformUserDesignations.None,
    int? SubscriptionTier = null,
    IReadOnlyCollection<string>? DiscordRoleIds = null);

/// <summary>
/// Outcome of attempting to enter a viewer into a raffle.
/// </summary>
/// <param name="Succeeded">Whether the entry was accepted and persisted.</param>
/// <param name="FailureReason">Normalized machine-readable failure code when <paramref name="Succeeded"/> is <see langword="false"/>.</param>
/// <param name="Entry">The created or updated <see cref="WorkspaceRaffleEntry"/> when succeeded.</param>
/// <param name="Raffle">The target <see cref="WorkspaceRaffle"/> snapshot.</param>
/// <param name="PointsCharged">Total canonical loyalty points deducted for this entry call.</param>
public sealed record RaffleEnterResult(
    bool Succeeded,
    string? FailureReason = null,
    WorkspaceRaffleEntry? Entry = null,
    WorkspaceRaffle? Raffle = null,
    long PointsCharged = 0);

/// <summary>
/// Outcome of attempting to draw or reroll a winner from a raffle.
/// </summary>
/// <param name="Succeeded">Whether a winner was selected and persisted.</param>
/// <param name="FailureReason">Normalized machine-readable failure code when <paramref name="Succeeded"/> is <see langword="false"/>.</param>
/// <param name="Winner">The drawn <see cref="WorkspaceRaffleWinner"/> when succeeded.</param>
/// <param name="Raffle">The target <see cref="WorkspaceRaffle"/> snapshot after the draw.</param>
public sealed record RaffleDrawResult(
    bool Succeeded,
    string? FailureReason = null,
    WorkspaceRaffleWinner? Winner = null,
    WorkspaceRaffle? Raffle = null);

/// <summary>
/// Outcome of canceling and clearing a raffle, including point refund totals.
/// </summary>
/// <param name="Raffle">The closed/canceled raffle snapshot.</param>
/// <param name="ClearedEntryCount">The number of entries cleared from the active pool.</param>
/// <param name="RefundedCount">The number of entrants whose <see cref="WorkspaceRaffleEntry.PointsPaid"/> were refunded.</param>
/// <param name="TotalPointsRefunded">The total loyalty points refunded across all refunded entrants.</param>
public sealed record RaffleCancelResult(
    WorkspaceRaffle Raffle,
    int ClearedEntryCount,
    int RefundedCount,
    long TotalPointsRefunded);

/// <summary>
/// Event published on <see cref="IEventBus"/> whenever a raffle, its entries, or its winners change.
/// </summary>
/// <param name="WorkspaceId">The workspace identifier.</param>
/// <param name="RaffleId">The affected raffle identifier.</param>
/// <param name="EventType">The change classification (for example, <c>Created</c>, <c>Updated</c>, <c>Opened</c>, <c>Locked</c>, <c>Unlocked</c>, <c>Closed</c>, <c>Canceled</c>, <c>Entered</c>, <c>EntriesAdded</c>, <c>WinnerDrawn</c>, <c>Rerolled</c>, <c>WinnerClaimed</c>, <c>Deleted</c>, or <c>PrimaryChanged</c>).</param>
/// <param name="Status">The raffle status after the change.</param>
/// <param name="IsPrimary">Whether this raffle is the active primary raffle.</param>
/// <param name="Title">The raffle title.</param>
/// <param name="Slug">The normalized raffle slug.</param>
/// <param name="EntryCount">The total number of distinct canonical entrants.</param>
/// <param name="TotalTickets">The total effective tickets currently in the pool.</param>
/// <param name="WinnerCount">The total number of drawn winners.</param>
/// <param name="OccurredAtUtc">The UTC timestamp when the change occurred.</param>
public sealed record RaffleUpdatedEvent(
    Guid WorkspaceId,
    Guid RaffleId,
    string EventType,
    EngagementInstanceStatus Status,
    bool IsPrimary,
    string Title,
    string Slug,
    int EntryCount,
    int TotalTickets,
    int WinnerCount,
    DateTimeOffset OccurredAtUtc);

/// <summary>
/// Event published on <see cref="IEventBus"/> when a raffle winner is drawn or rerolled.
/// </summary>
/// <param name="WorkspaceId">The workspace identifier.</param>
/// <param name="RaffleId">The raffle identifier.</param>
/// <param name="WinnerId">The persisted <see cref="WorkspaceRaffleWinner.Id"/>.</param>
/// <param name="ViewerProfileId">The winning viewer's canonical profile identifier.</param>
/// <param name="DisplayName">The winning viewer's display name.</param>
/// <param name="PlatformId">The platform identifier on which the winning entry was submitted.</param>
/// <param name="PlatformUserId">The platform-specific user identifier on which the winning entry was submitted.</param>
/// <param name="DrawSequence">The 1-based draw sequence number.</param>
/// <param name="IsReroll">Whether this draw was a reroll.</param>
/// <param name="ClaimDeadlineUtc">The UTC deadline for the Live Winner Chat Catch window.</param>
/// <param name="DrawnAtUtc">The UTC timestamp when the winner was drawn.</param>
public sealed record RaffleWinnerDrawnEvent(
    Guid WorkspaceId,
    Guid RaffleId,
    Guid WinnerId,
    Guid ViewerProfileId,
    string DisplayName,
    string PlatformId,
    string PlatformUserId,
    int DrawSequence,
    bool IsReroll,
    DateTimeOffset? ClaimDeadlineUtc,
    DateTimeOffset DrawnAtUtc);

/// <summary>
/// Event published on <see cref="IEventBus"/> for every chat message sent by an active raffle winner during the Live Winner Chat Catch window across any linked platform.
/// </summary>
/// <param name="WorkspaceId">The workspace identifier.</param>
/// <param name="RaffleId">The raffle identifier.</param>
/// <param name="WinnerId">The winner record identifier.</param>
/// <param name="ViewerProfileId">The winning viewer's canonical profile identifier.</param>
/// <param name="WinnerDisplayName">The winner's recorded display name.</param>
/// <param name="PlatformId">The normalized platform identifier where this chat message originated.</param>
/// <param name="PlatformUserId">The platform-specific user identifier that sent this message.</param>
/// <param name="SenderDisplayName">The sender's display name on <paramref name="PlatformId"/>.</param>
/// <param name="Message">The chat message text sent by the winner.</param>
/// <param name="IsFirstClaimMessage"><see langword="true"/> if this message recorded the initial claim metadata; otherwise, <see langword="false"/>.</param>
/// <param name="ClaimedAtUtc">The UTC timestamp when the winner first claimed.</param>
/// <param name="ClaimDeadlineUtc">The UTC expiration timestamp of the catch window.</param>
/// <param name="SentAtUtc">The UTC timestamp when this chat message was observed.</param>
public sealed record RaffleWinnerChatMessageEvent(
    Guid WorkspaceId,
    Guid RaffleId,
    Guid WinnerId,
    Guid ViewerProfileId,
    string WinnerDisplayName,
    string PlatformId,
    string PlatformUserId,
    string SenderDisplayName,
    string Message,
    bool IsFirstClaimMessage,
    DateTimeOffset ClaimedAtUtc,
    DateTimeOffset? ClaimDeadlineUtc,
    DateTimeOffset SentAtUtc);

