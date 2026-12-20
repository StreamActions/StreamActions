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

using StreamActions.Core.Moderation;
using System.Text.Json.Serialization;

namespace StreamActions.Core.Triggers;

/// <summary>
/// Outcome status returned by <see cref="IExternalTriggerService.InvokeAsync"/>.
/// </summary>
public enum ExternalTriggerExecutionStatus
{
    /// <summary>
    /// The external trigger was validated and executed successfully.
    /// </summary>
    Succeeded = 0,

    /// <summary>
    /// No matching saved trigger (or referenced target entity) was found and no inline payload was supplied.
    /// </summary>
    NotFound = 1,

    /// <summary>
    /// The matching saved trigger exists but is currently disabled.
    /// </summary>
    Disabled = 2,

    /// <summary>
    /// One or more request parameters, durations, or action names were invalid.
    /// </summary>
    ValidationError = 3,

    /// <summary>
    /// A required downstream feature service is unavailable in dependency injection.
    /// </summary>
    ServiceUnavailable = 4,
}

/// <summary>
/// JSON-serializable configuration and request-override payload for saved and inline external triggers.
/// </summary>
public sealed record ExternalTriggerPayload
{
    /// <summary>
    /// Gets or sets the target action domain when invoking an inline trigger or overriding configuration.
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public ExternalTriggerActionType? ActionType { get; init; }

    /// <summary>
    /// Gets or sets the domain-specific operation (for example <c>increment</c>, <c>start</c>, <c>enable</c>, or <c>pause</c>).
    /// </summary>
    public string? Action { get; init; }

    /// <summary>
    /// Gets or sets the target Action Block task identifier.
    /// </summary>
    public Guid? TaskId { get; init; }

    /// <summary>
    /// Gets or sets the target Action Block task name resolved within the workspace.
    /// </summary>
    public string? TaskName { get; init; }

    /// <summary>
    /// Gets or sets the target workspace counter name.
    /// </summary>
    public string? CounterName { get; init; }

    /// <summary>
    /// Gets or sets the counter scope mode (<see cref="CounterScopeMode.Global"/> or <see cref="CounterScopeMode.PerGame"/>).
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public CounterScopeMode? ScopeMode { get; init; }

    /// <summary>
    /// Gets or sets the optional game or category name for per-game counters.
    /// </summary>
    public string? GameCategory { get; init; }

    /// <summary>
    /// Gets or sets the explicit counter value (for <c>set</c>) or fallback numeric delta.
    /// </summary>
    public long? Value { get; init; }

    /// <summary>
    /// Gets or sets the numeric delta applied by counter <c>increment</c> or <c>decrement</c>.
    /// </summary>
    public long? Delta { get; init; }

    /// <summary>
    /// Gets or sets the target countdown timer slug.
    /// </summary>
    public string? TimerSlug { get; init; }

    /// <summary>
    /// Gets or sets the target countdown timer identifier.
    /// </summary>
    public Guid? TimerId { get; init; }

    /// <summary>
    /// Gets or sets the positive duration in seconds for countdown timer <c>add</c> or <c>subtract</c> operations.
    /// </summary>
    public long? Seconds { get; init; }

    /// <summary>
    /// Gets or sets a duration string parsed via <see cref="StreamActions.Common.Util.DurationStringToTimeSpan"/>.
    /// </summary>
    public string? Duration { get; init; }

    /// <summary>
    /// Gets or sets the emergency lockdown policy applied by lockdown <c>enable</c> or <c>toggle</c>.
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public LockdownPolicy? Policy { get; init; }

    /// <summary>
    /// Gets or sets a human-readable reason or queue hold reason name.
    /// </summary>
    public string? Reason { get; init; }

    /// <summary>
    /// Gets or sets the timeout duration in seconds for <see cref="LockdownPolicy.TimeoutAllNonExempt"/>.
    /// </summary>
    public int? TimeoutSeconds { get; init; }

    /// <summary>
    /// Gets or sets the optional platform identifier passed to Action Block or lockdown dispatches.
    /// </summary>
    public string? PlatformId { get; init; }

    /// <summary>
    /// Gets or sets the optional platform channel identifier passed to Action Block or lockdown dispatches.
    /// </summary>
    public string? ChannelId { get; init; }

    /// <summary>
    /// Gets or sets the optional channel name used to scope alert queue holds to <see cref="AnnouncementHoldScope.Channel"/>.
    /// </summary>
    public string? Channel { get; init; }

    /// <summary>
    /// Gets or sets the explicit <see cref="QueuePauseReason"/> flag applied by alert queue pause/resume operations.
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public QueuePauseReason? PauseReason { get; init; }

    /// <summary>
    /// Gets or sets the optional announcement item identifier for <c>play_next</c>.
    /// </summary>
    public Guid? ItemId { get; init; }

    /// <summary>
    /// Gets or sets whether TTS should be muted (<see langword="true"/>) or unmuted (<see langword="false"/>) for queue <c>mute</c>.
    /// </summary>
    public bool? Muted { get; init; }

    /// <summary>
    /// Gets or sets an optional actor display name recorded on manual timer adjustments.
    /// </summary>
    public string? ActorName { get; init; }

    /// <summary>
    /// Gets or sets an optional event description recorded on manual timer adjustments.
    /// </summary>
    public string? EventDescription { get; init; }

    /// <summary>
    /// Gets or sets initial template variables forwarded to Action Block execution.
    /// </summary>
    public IReadOnlyDictionary<string, string>? Variables { get; init; }
}

/// <summary>
/// Request passed to <see cref="IExternalTriggerService.InvokeAsync"/>.
/// </summary>
/// <param name="WorkspaceId">The target workspace identifier.</param>
/// <param name="TriggerSlug">The saved or inline trigger slug.</param>
/// <param name="Payload">Optional inline trigger payload or parameter overrides.</param>
public sealed record ExternalTriggerInvokeRequest(
    Guid WorkspaceId,
    string TriggerSlug,
    ExternalTriggerPayload? Payload = null);

/// <summary>
/// Result returned by <see cref="IExternalTriggerService.InvokeAsync"/>.
/// </summary>
/// <param name="Status">The execution outcome status.</param>
/// <param name="TriggerSlug">The normalized trigger slug.</param>
/// <param name="ActionType">The resolved action domain, if known.</param>
/// <param name="Action">The resolved operation name, if applicable.</param>
/// <param name="ErrorCode">Machine-readable error code when <paramref name="Status"/> is not <see cref="ExternalTriggerExecutionStatus.Succeeded"/>.</param>
/// <param name="Message">Human-readable outcome or diagnostic message.</param>
/// <param name="Data">Structured result properties produced by the executed action.</param>
public sealed record ExternalTriggerExecutionResult(
    ExternalTriggerExecutionStatus Status,
    string TriggerSlug,
    ExternalTriggerActionType? ActionType = null,
    string? Action = null,
    string? ErrorCode = null,
    string? Message = null,
    IReadOnlyDictionary<string, object?>? Data = null)
{
    /// <summary>
    /// Gets a value indicating whether the trigger invocation succeeded.
    /// </summary>
    public bool Succeeded => this.Status == ExternalTriggerExecutionStatus.Succeeded;
}
