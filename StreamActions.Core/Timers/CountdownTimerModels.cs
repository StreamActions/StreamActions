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

using StreamActions.Core.Entities.Features;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Timers;

/// <summary>
/// Configures how an incoming numeric or monetary event (such as bits, tips, Super Chats, or stickers)
/// converts into countdown timer seconds.
/// </summary>
public sealed class CountdownTimerAmountRule
{
    /// <summary>
    /// Gets or sets a value indicating whether this rule is active.
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// Gets or sets the unit quantity required per <see cref="IncreaseSeconds"/> step (must be positive when enabled).
    /// </summary>
    public decimal UnitQuantity { get; set; } = 1m;

    /// <summary>
    /// Gets or sets the number of seconds added per <see cref="UnitQuantity"/>.
    /// </summary>
    public long IncreaseSeconds { get; set; }

    /// <summary>
    /// Gets or sets the minimum amount (in <see cref="TargetCurrency"/> when conversion is enabled) required to trigger.
    /// </summary>
    public decimal MinimumAmount { get; set; }

    /// <summary>
    /// Gets or sets the calculation mode (<see cref="CountdownTimerCalculationMode.PerEach"/> or <see cref="CountdownTimerCalculationMode.DivisionRounding"/>).
    /// </summary>
    public CountdownTimerCalculationMode CalculationMode { get; set; } = CountdownTimerCalculationMode.PerEach;

    /// <summary>
    /// Gets or sets the rounding mode applied when <see cref="CalculationMode"/> is <see cref="CountdownTimerCalculationMode.DivisionRounding"/>.
    /// </summary>
    public CountdownTimerRoundingMode RoundingMode { get; set; } = CountdownTimerRoundingMode.Floor;

    /// <summary>
    /// Gets or sets whether foreign currency amounts are converted to <see cref="TargetCurrency"/> before evaluation.
    /// </summary>
    public CountdownTimerCurrencyMode CurrencyMode { get; set; } = CountdownTimerCurrencyMode.ConvertToTargetCurrency;

    /// <summary>
    /// Gets or sets the target ISO currency code used when <see cref="CurrencyMode"/> is <see cref="CountdownTimerCurrencyMode.ConvertToTargetCurrency"/>.
    /// </summary>
    public string TargetCurrency { get; set; } = "USD";
}

/// <summary>
/// Configures how a specific channel point custom reward extends a countdown timer.
/// </summary>
public sealed class CountdownTimerChannelPointRewardRule
{
    /// <summary>
    /// Gets or sets the optional platform custom reward identifier to match.
    /// </summary>
    public string? RewardId { get; set; }

    /// <summary>
    /// Gets or sets the optional case-insensitive custom reward title to match when <see cref="RewardId"/> is omitted.
    /// </summary>
    public string? RewardTitle { get; set; }

    /// <summary>
    /// Gets or sets the positive duration in seconds added when this reward is redeemed.
    /// </summary>
    public long IncreaseSeconds { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this reward rule is active.
    /// </summary>
    public bool IsEnabled { get; set; } = true;
}

/// <summary>
/// Serialized per-platform or third-party trigger configuration matrix stored in <see cref="WorkspaceCountdownTimerPlatformTrigger.ConfigJson"/>.
/// </summary>
public sealed class CountdownTimerPlatformTriggerConfig
{
    /// <summary>
    /// Gets or sets the seconds added for direct subscriptions keyed by tier (for example, <c>1000</c>, <c>2000</c>, <c>3000</c>, <c>prime</c>).
    /// </summary>
    [SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "Mutable dictionary required for System.Text.Json serialization and Blazor UI binding.")]
    public Dictionary<string, long> DirectSubTierSeconds { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Gets or sets a value indicating whether gifted subscriptions use <see cref="GiftedSubTierSeconds"/> instead of <see cref="DirectSubTierSeconds"/>.
    /// </summary>
    public bool UseSeparateGiftedSubAmounts { get; set; }

    /// <summary>
    /// Gets or sets the seconds added per gifted subscription when <see cref="UseSeparateGiftedSubAmounts"/> is <see langword="true"/>.
    /// </summary>
    [SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "Mutable dictionary required for System.Text.Json serialization and Blazor UI binding.")]
    public Dictionary<string, long> GiftedSubTierSeconds { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Gets or sets the seconds added when a first-time channel follow occurs.
    /// </summary>
    public long FollowIncreaseSeconds { get; set; }

    /// <summary>
    /// Gets or sets the rule applied to cheer/bits events.
    /// </summary>
    public CountdownTimerAmountRule? BitsRule { get; set; }

    /// <summary>
    /// Gets or sets the rule applied to Super Chat events.
    /// </summary>
    public CountdownTimerAmountRule? SuperChatRule { get; set; }

    /// <summary>
    /// Gets or sets the rule applied to Super Sticker / sticker events.
    /// </summary>
    public CountdownTimerAmountRule? StickerRule { get; set; }

    /// <summary>
    /// Gets or sets the rule applied to monetary tip/donation events.
    /// </summary>
    public CountdownTimerAmountRule? TipRule { get; set; }

    /// <summary>
    /// Gets or sets the configured channel point custom reward rules for this platform.
    /// </summary>
    [SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "Mutable collection required for System.Text.Json serialization and Blazor UI binding.")]
    public Collection<CountdownTimerChannelPointRewardRule> ChannelPointRewards { get; set; } = [];
}

/// <summary>
/// Hydrated summary of a per-platform trigger rule paired with its deserialized <see cref="CountdownTimerPlatformTriggerConfig"/>.
/// </summary>
/// <param name="Entity">The persisted <see cref="WorkspaceCountdownTimerPlatformTrigger"/> entity.</param>
/// <param name="Config">The deserialized <see cref="CountdownTimerPlatformTriggerConfig"/>.</param>
public sealed record CountdownTimerPlatformTriggerSummary(
    WorkspaceCountdownTimerPlatformTrigger Entity,
    CountdownTimerPlatformTriggerConfig Config);

/// <summary>
/// Request payload for creating a new workspace countdown timer.
/// </summary>
/// <param name="WorkspaceId">The owning workspace identifier.</param>
/// <param name="Name">The human-readable timer name.</param>
/// <param name="TimerSlug">Optional custom timer slug; generated from <paramref name="Name"/> when omitted.</param>
/// <param name="InitialDurationSeconds">Initial base duration in seconds.</param>
/// <param name="MaxTotalDurationSeconds">Optional maximum cumulative duration cap in seconds.</param>
/// <param name="DisplayTemplate">Display template supporting <c>{timeleft}</c> and <c>{countdown}</c>.</param>
/// <param name="ZeroMode">Zero-crossing behavior mode.</param>
/// <param name="ZeroCustomText">Optional custom display text rendered when <see cref="CountdownTimerZeroMode.CustomTextOnZero"/> triggers.</param>
/// <param name="AllowIncreaseWhilePaused">Whether triggers are accepted while the timer is paused.</param>
/// <param name="DefaultExternalAppIncreaseSeconds">Default duration in seconds applied by external trigger API requests when omitted.</param>
public sealed record CreateCountdownTimerRequest(
    Guid WorkspaceId,
    string Name,
    string? TimerSlug = null,
    long InitialDurationSeconds = 3600,
    long? MaxTotalDurationSeconds = null,
    string? DisplayTemplate = "{timeleft}",
    CountdownTimerZeroMode ZeroMode = CountdownTimerZeroMode.StopOnZero,
    string? ZeroCustomText = null,
    bool AllowIncreaseWhilePaused = false,
    long DefaultExternalAppIncreaseSeconds = 60);

/// <summary>
/// Request payload for updating configuration properties of an existing countdown timer.
/// </summary>
/// <param name="WorkspaceId">The owning workspace identifier.</param>
/// <param name="TimerId">The countdown timer identifier.</param>
/// <param name="Name">Updated human-readable timer name.</param>
/// <param name="TimerSlug">Optional updated timer slug.</param>
/// <param name="InitialDurationSeconds">Updated initial base duration in seconds.</param>
/// <param name="MaxTotalDurationSeconds">Updated optional cumulative duration cap in seconds.</param>
/// <param name="DisplayTemplate">Updated display template string.</param>
/// <param name="ZeroMode">Updated zero-crossing behavior mode.</param>
/// <param name="ZeroCustomText">Updated custom text rendered at zero.</param>
/// <param name="AllowIncreaseWhilePaused">Updated paused-increase allowance flag.</param>
/// <param name="DefaultExternalAppIncreaseSeconds">Updated default external trigger duration in seconds.</param>
public sealed record UpdateCountdownTimerRequest(
    Guid WorkspaceId,
    Guid TimerId,
    string Name,
    string? TimerSlug = null,
    long InitialDurationSeconds = 3600,
    long? MaxTotalDurationSeconds = null,
    string? DisplayTemplate = "{timeleft}",
    CountdownTimerZeroMode ZeroMode = CountdownTimerZeroMode.StopOnZero,
    string? ZeroCustomText = null,
    bool AllowIncreaseWhilePaused = false,
    long DefaultExternalAppIncreaseSeconds = 60);

/// <summary>
/// Request payload for triggering a countdown timer from an authenticated external HTTP API client.
/// </summary>
/// <param name="WorkspaceId">The owning workspace identifier.</param>
/// <param name="TimerSlug">The target timer slug (or name).</param>
/// <param name="AppName">The external application name recorded in trigger history.</param>
/// <param name="ViewerName">Optional viewer display name recorded in trigger history.</param>
/// <param name="EventDescription">Optional event description recorded in trigger history.</param>
/// <param name="IncreaseSeconds">Optional explicit increase duration in seconds; falls back to timer default when <see langword="null"/>.</param>
public sealed record ExternalCountdownTimerTriggerRequest(
    Guid WorkspaceId,
    string TimerSlug,
    string? AppName = null,
    string? ViewerName = null,
    string? EventDescription = null,
    long? IncreaseSeconds = null);

/// <summary>
/// Normalized platform event input evaluated by <see cref="ICountdownTimerService.HandlePlatformEventAsync"/>.
/// </summary>
/// <param name="WorkspaceId">The owning workspace identifier.</param>
/// <param name="PlatformId">The originating platform or third-party integration identifier.</param>
/// <param name="EventType">The normalized event category (e.g., <c>follow</c>, <c>subscribe</c>, <c>resub</c>, <c>gift_sub</c>, <c>cheer</c>, <c>tip</c>, <c>superchat</c>, <c>supersticker</c>, <c>stream.online</c>, <c>stream.offline</c>).</param>
/// <param name="SubEventType">Optional event subtype (such as <c>superchat</c> or <c>sticker</c> within a <c>tip</c> event).</param>
/// <param name="ActorUserId">Optional platform user identifier of the initiating actor.</param>
/// <param name="ActorDisplayName">Optional display name of the initiating actor.</param>
/// <param name="TargetUserId">Optional platform user identifier of the recipient user.</param>
/// <param name="TargetDisplayName">Optional display name of the recipient user.</param>
/// <param name="Tier">Optional subscription tier string.</param>
/// <param name="GiftCount">Number of gifted subscriptions (defaults to <c>1</c>).</param>
/// <param name="Amount">Optional monetary or unit amount (bits, tip, Super Chat).</param>
/// <param name="Currency">Optional ISO currency code associated with <paramref name="Amount"/>.</param>
/// <param name="AlreadyFollowedPreviously">Optional pre-resolved follow history flag; <see langword="null"/> falls back to <see cref="StreamActions.Core.Loyalty.IViewerProfileService"/> when available.</param>
/// <param name="OccurredAtUtc">Optional timestamp when the event occurred.</param>
public sealed record CountdownTimerPlatformEventRequest(
    Guid WorkspaceId,
    string PlatformId,
    string EventType,
    string? SubEventType = null,
    string? ActorUserId = null,
    string? ActorDisplayName = null,
    string? TargetUserId = null,
    string? TargetDisplayName = null,
    string? Tier = null,
    int GiftCount = 1,
    decimal? Amount = null,
    string? Currency = null,
    bool? AlreadyFollowedPreviously = null,
    DateTimeOffset OccurredAtUtc = default);

/// <summary>
/// Live computed view snapshot of a <see cref="WorkspaceCountdownTimer"/> evaluated at a specific instant.
/// </summary>
/// <param name="Timer">The underlying timer entity.</param>
/// <param name="RemainingSeconds">The computed remaining seconds at the evaluation instant (may be negative in <see cref="CountdownTimerZeroMode.AllowNegative"/>).</param>
/// <param name="FormattedRemaining">The formatted <c>HH:MM:SS</c> (or <c>-HH:MM:SS</c>) string.</param>
/// <param name="FormattedDisplayText">The rendered <see cref="WorkspaceCountdownTimer.DisplayTemplate"/> output honoring zero-crossing mode.</param>
/// <param name="CumulativeTotalDurationSeconds">The cumulative total duration (<c>InitialDurationSeconds + CumulativeNetIncreaseSeconds</c>).</param>
/// <param name="RemainingCapHeadroomSeconds">Optional remaining headroom before hitting <see cref="WorkspaceCountdownTimer.MaxTotalDurationSeconds"/>.</param>
/// <param name="BufferedTriggerCount">The number of pre-stream buffered triggers currently held for this timer session.</param>
public sealed record CountdownTimerSnapshot(
    WorkspaceCountdownTimer Timer,
    long RemainingSeconds,
    string FormattedRemaining,
    string FormattedDisplayText,
    long CumulativeTotalDurationSeconds,
    long? RemainingCapHeadroomSeconds,
    int BufferedTriggerCount);

/// <summary>
/// Represents the result of applying or rejecting a trigger against a single countdown timer.
/// </summary>
/// <param name="Accepted">Whether the trigger was accepted (applied or buffered).</param>
/// <param name="AppliedDeltaSeconds">The duration delta in seconds applied or buffered.</param>
/// <param name="WasBuffered">Whether the trigger was buffered in the pre-stream window.</param>
/// <param name="WasClamped">Whether the delta was clamped by <see cref="WorkspaceCountdownTimer.MaxTotalDurationSeconds"/>.</param>
/// <param name="WasDeduplicated">Whether the trigger was skipped due to follow or subscriber deduplication.</param>
/// <param name="Snapshot">Optional updated timer snapshot.</param>
/// <param name="Reason">Optional human-readable outcome or rejection reason.</param>
public sealed record CountdownTimerTriggerOutcome(
    bool Accepted,
    long AppliedDeltaSeconds = 0,
    bool WasBuffered = false,
    bool WasClamped = false,
    bool WasDeduplicated = false,
    CountdownTimerSnapshot? Snapshot = null,
    string? Reason = null);

/// <summary>
/// Aggregated outcome across all workspace timers evaluated for an inbound platform event.
/// </summary>
/// <param name="EvaluatedTimerCount">Number of workspace timers evaluated.</param>
/// <param name="AffectedTimerCount">Number of workspace timers modified, buffered, or transitioned.</param>
/// <param name="Outcomes">Individual per-timer trigger outcomes.</param>
public sealed record CountdownTimerPlatformEventBatchResult(
    int EvaluatedTimerCount,
    int AffectedTimerCount,
    IReadOnlyList<CountdownTimerTriggerOutcome> Outcomes);

/// <summary>
/// Event arguments emitted when a workspace countdown timer is created, updated, deleted, controlled, or triggered.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="CountdownTimerChangedEventArgs"/> class.
/// </remarks>
/// <param name="workspaceId">The owning workspace identifier.</param>
/// <param name="timerId">The affected countdown timer identifier.</param>
/// <param name="changeType">A short label describing the state change.</param>
public sealed class CountdownTimerChangedEventArgs(Guid workspaceId, Guid timerId, string changeType) : EventArgs
{

    /// <summary>
    /// Gets the owning workspace identifier.
    /// </summary>
    public Guid WorkspaceId { get; } = workspaceId;

    /// <summary>
    /// Gets the affected countdown timer identifier.
    /// </summary>
    public Guid TimerId { get; } = timerId;

    /// <summary>
    /// Gets a short label describing the state change.
    /// </summary>
    public string ChangeType { get; } = changeType;
}
