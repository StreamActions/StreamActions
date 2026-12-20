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

using StreamActions.Common;
using StreamActions.Core.Actions;
using StreamActions.Core.Counters;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Moderation;
using StreamActions.Core.Timers;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;

namespace StreamActions.Core.Triggers;

/// <summary>
/// Default implementation of <see cref="IExternalTriggerService"/> supporting Action Blocks, Counters,
/// Countdown Timers, Lockdown, and Alert Queue controls with <see cref="TimeProvider"/>-driven timed holds and mutes.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="ExternalTriggerService"/> class.
/// </remarks>
/// <param name="triggerStore">Optional external trigger store.</param>
/// <param name="flowRunner">Optional Action Block flow runner.</param>
/// <param name="triggerDispatcher">Optional Action Block trigger dispatcher.</param>
/// <param name="actionBlockStore">Optional Action Block store.</param>
/// <param name="counterService">Optional counter service.</param>
/// <param name="countdownTimerService">Optional countdown timer service.</param>
/// <param name="lockdownService">Optional lockdown service.</param>
/// <param name="announcementQueueService">Optional announcement queue service.</param>
/// <param name="queueScheduler">Optional timed announcement queue scheduler.</param>
public sealed class ExternalTriggerService(
    IExternalTriggerStore? triggerStore = null,
    IActionFlowRunner? flowRunner = null,
    IActionBlockTriggerDispatcher? triggerDispatcher = null,
    IActionBlockStore? actionBlockStore = null,
    ICounterService? counterService = null,
    ICountdownTimerService? countdownTimerService = null,
    ILockdownService? lockdownService = null,
    IAnnouncementQueueService? announcementQueueService = null,
    ITimedAnnouncementQueueScheduler? queueScheduler = null) : IExternalTriggerService
{
    /// <summary>
    /// JSON serializer options used for deserializing persisted <see cref="WorkspaceExternalTrigger.ConfigJson"/> payloads.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Optional external trigger persistence store.
    /// </summary>
    private readonly IExternalTriggerStore? _triggerStore = triggerStore;

    /// <summary>
    /// Optional Action Block flow runner.
    /// </summary>
    private readonly IActionFlowRunner? _flowRunner = flowRunner;

    /// <summary>
    /// Optional Action Block trigger dispatcher.
    /// </summary>
    private readonly IActionBlockTriggerDispatcher? _triggerDispatcher = triggerDispatcher;

    /// <summary>
    /// Optional Action Block persistence store for resolving tasks by name.
    /// </summary>
    private readonly IActionBlockStore? _actionBlockStore = actionBlockStore;

    /// <summary>
    /// Optional counter service.
    /// </summary>
    private readonly ICounterService? _counterService = counterService;

    /// <summary>
    /// Optional countdown timer service.
    /// </summary>
    private readonly ICountdownTimerService? _countdownTimerService = countdownTimerService;

    /// <summary>
    /// Optional emergency lockdown service.
    /// </summary>
    private readonly ILockdownService? _lockdownService = lockdownService;

    /// <summary>
    /// Optional announcement queue service.
    /// </summary>
    private readonly IAnnouncementQueueService? _announcementQueueService = announcementQueueService;

    /// <summary>
    /// Optional timed announcement queue hold/mute scheduler.
    /// </summary>
    private readonly ITimedAnnouncementQueueScheduler? _queueScheduler = queueScheduler;

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "External trigger slugs are normalized to lowercase.")]
    public async ValueTask<ExternalTriggerExecutionResult> InvokeAsync(
        ExternalTriggerInvokeRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.TriggerSlug))
        {
            return new ExternalTriggerExecutionResult(
                ExternalTriggerExecutionStatus.ValidationError,
                string.Empty,
                ErrorCode: "invalid_trigger_slug",
                Message: "Trigger slug is required.");
        }

        string normalizedSlug = request.TriggerSlug.Trim().ToLowerInvariant();
        WorkspaceExternalTrigger? saved = this._triggerStore is not null
            ? await this._triggerStore.GetBySlugAsync(request.WorkspaceId, normalizedSlug, cancellationToken).ConfigureAwait(false)
            : null;

        if (saved is not null && !saved.IsEnabled)
        {
            return new ExternalTriggerExecutionResult(
                ExternalTriggerExecutionStatus.Disabled,
                normalizedSlug,
                saved.ActionType,
                ErrorCode: "trigger_disabled",
                Message: $"External trigger '{normalizedSlug}' is disabled.");
        }

        ExternalTriggerPayload? savedPayload = null;
        if (saved is not null && !string.IsNullOrWhiteSpace(saved.ConfigJson))
        {
            try
            {
                savedPayload = JsonSerializer.Deserialize<ExternalTriggerPayload>(saved.ConfigJson, _jsonOptions);
            }
            catch (JsonException)
            {
                return new ExternalTriggerExecutionResult(
                    ExternalTriggerExecutionStatus.ValidationError,
                    normalizedSlug,
                    saved.ActionType,
                    ErrorCode: "invalid_trigger_config",
                    Message: $"Saved trigger '{normalizedSlug}' contains invalid ConfigJson.");
            }
        }

        ExternalTriggerActionType? effectiveActionType = request.Payload?.ActionType ?? saved?.ActionType ?? savedPayload?.ActionType;
        if (!effectiveActionType.HasValue)
        {
            return new ExternalTriggerExecutionResult(
                ExternalTriggerExecutionStatus.NotFound,
                normalizedSlug,
                ErrorCode: "trigger_not_found",
                Message: $"External trigger '{normalizedSlug}' was not found and no inline actionType was supplied.");
        }

        if (!Enum.IsDefined(effectiveActionType.Value))
        {
            return new ExternalTriggerExecutionResult(
                ExternalTriggerExecutionStatus.ValidationError,
                normalizedSlug,
                ErrorCode: "invalid_action_type",
                Message: $"Unsupported actionType '{effectiveActionType.Value}'.");
        }

        ExternalTriggerPayload merged = MergePayloads(savedPayload, request.Payload);
        string triggerDisplayName = saved?.Name ?? normalizedSlug;

        return effectiveActionType.Value switch
        {
            ExternalTriggerActionType.ActionBlock => await this.ExecuteActionBlockAsync(
                request.WorkspaceId,
                normalizedSlug,
                triggerDisplayName,
                merged,
                cancellationToken).ConfigureAwait(false),

            ExternalTriggerActionType.Counter => await this.ExecuteCounterAsync(
                request.WorkspaceId,
                normalizedSlug,
                merged,
                cancellationToken).ConfigureAwait(false),

            ExternalTriggerActionType.CountdownTimer => await this.ExecuteCountdownTimerAsync(
                request.WorkspaceId,
                normalizedSlug,
                merged,
                cancellationToken).ConfigureAwait(false),

            ExternalTriggerActionType.Lockdown => await this.ExecuteLockdownAsync(
                request.WorkspaceId,
                normalizedSlug,
                merged,
                cancellationToken).ConfigureAwait(false),

            ExternalTriggerActionType.AlertQueue => await this.ExecuteAlertQueueAsync(
                request.WorkspaceId,
                normalizedSlug,
                merged,
                cancellationToken).ConfigureAwait(false),

            _ => new ExternalTriggerExecutionResult(
                ExternalTriggerExecutionStatus.ValidationError,
                normalizedSlug,
                ErrorCode: "invalid_action_type",
                Message: $"Unsupported actionType '{effectiveActionType.Value}'."),
        };
    }

    /// <summary>
    /// Executes an <see cref="ExternalTriggerActionType.ActionBlock"/> trigger via <see cref="IActionFlowRunner"/>
    /// or <see cref="IActionBlockTriggerDispatcher"/> (<see cref="BuiltInTriggerIds.ExternalTriggerInvoked"/>).
    /// </summary>
    private async ValueTask<ExternalTriggerExecutionResult> ExecuteActionBlockAsync(
        Guid workspaceId,
        string triggerSlug,
        string triggerName,
        ExternalTriggerPayload payload,
        CancellationToken cancellationToken)
    {
        Dictionary<string, string> variables = new(StringComparer.OrdinalIgnoreCase)
        {
            ["trigger_slug"] = triggerSlug,
            ["trigger_name"] = triggerName,
            ["action_type"] = nameof(ExternalTriggerActionType.ActionBlock),
        };

        if (payload.Variables is not null)
        {
            foreach (KeyValuePair<string, string> kvp in payload.Variables)
            {
                if (!string.IsNullOrWhiteSpace(kvp.Key))
                {
                    variables[kvp.Key.Trim()] = kvp.Value ?? string.Empty;
                }
            }
        }

        string platformId = string.IsNullOrWhiteSpace(payload.PlatformId) ? "core" : payload.PlatformId.Trim();
        string channelId = payload.ChannelId?.Trim() ?? string.Empty;
        string channelName = payload.Channel?.Trim() ?? string.Empty;

        Guid? resolvedTaskId = payload.TaskId is Guid explicitTaskId && explicitTaskId != Guid.Empty
            ? explicitTaskId
            : null;

        if (!resolvedTaskId.HasValue && !string.IsNullOrWhiteSpace(payload.TaskName))
        {
            if (this._actionBlockStore is null)
            {
                return new ExternalTriggerExecutionResult(
                    ExternalTriggerExecutionStatus.ServiceUnavailable,
                    triggerSlug,
                    ExternalTriggerActionType.ActionBlock,
                    Action: "run_task",
                    ErrorCode: "service_unavailable",
                    Message: "Action Block store is unavailable to resolve taskName.");
            }

            IReadOnlyList<WorkspaceActionBlockTask> tasks = await this._actionBlockStore
                .GetTasksAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);
            WorkspaceActionBlockTask? match = tasks.FirstOrDefault(
                t => string.Equals(t.Name.Trim(), payload.TaskName.Trim(), StringComparison.OrdinalIgnoreCase));
            if (match is null)
            {
                return new ExternalTriggerExecutionResult(
                    ExternalTriggerExecutionStatus.NotFound,
                    triggerSlug,
                    ExternalTriggerActionType.ActionBlock,
                    Action: "run_task",
                    ErrorCode: "task_not_found",
                    Message: $"Action Block task '{payload.TaskName.Trim()}' was not found.");
            }

            resolvedTaskId = match.Id;
        }

        if (resolvedTaskId.HasValue)
        {
            if (this._flowRunner is null)
            {
                return new ExternalTriggerExecutionResult(
                    ExternalTriggerExecutionStatus.ServiceUnavailable,
                    triggerSlug,
                    ExternalTriggerActionType.ActionBlock,
                    Action: "run_task",
                    ErrorCode: "service_unavailable",
                    Message: "Action Block flow runner is unavailable.");
            }

            ActionExecutionTrace trace = await this._flowRunner.ExecuteAsync(
                new ActionExecutionRequest
                {
                    WorkspaceId = workspaceId,
                    TaskId = resolvedTaskId.Value,
                    TriggerId = BuiltInTriggerIds.ExternalTriggerInvoked,
                    PlatformId = platformId,
                    ChannelId = channelId,
                    ChannelName = channelName,
                    InitialVariables = variables,
                },
                cancellationToken).ConfigureAwait(false);

            return !trace.Succeeded
                ? new ExternalTriggerExecutionResult(
                    ExternalTriggerExecutionStatus.ValidationError,
                    triggerSlug,
                    ExternalTriggerActionType.ActionBlock,
                    Action: "run_task",
                    ErrorCode: "action_flow_failed",
                    Message: trace.FailureReason ?? "Action Block task execution failed.")
                : new ExternalTriggerExecutionResult(
                ExternalTriggerExecutionStatus.Succeeded,
                triggerSlug,
                ExternalTriggerActionType.ActionBlock,
                Action: "run_task",
                Message: "Action Block task executed.",
                Data: new Dictionary<string, object?>
                {
                    ["executionId"] = trace.ExecutionId,
                    ["taskId"] = resolvedTaskId.Value,
                    ["executedSteps"] = trace.TotalExecutedSteps,
                });
        }

        if (this._triggerDispatcher is null)
        {
            return new ExternalTriggerExecutionResult(
                ExternalTriggerExecutionStatus.ServiceUnavailable,
                triggerSlug,
                ExternalTriggerActionType.ActionBlock,
                Action: "dispatch_profile",
                ErrorCode: "service_unavailable",
                Message: "Action Block trigger dispatcher is unavailable.");
        }

        IReadOnlyList<ActionExecutionTrace> traces = await this._triggerDispatcher.DispatchEventTriggerAsync(
            new ActionBlockTriggerEvent(
                workspaceId,
                BuiltInTriggerIds.ExternalTriggerInvoked,
                platformId,
                channelId,
                channelName,
                ActorIdentity: null,
                Message: null,
                Payload: variables),
            cancellationToken).ConfigureAwait(false);

        return new ExternalTriggerExecutionResult(
            ExternalTriggerExecutionStatus.Succeeded,
            triggerSlug,
            ExternalTriggerActionType.ActionBlock,
            Action: "dispatch_profile",
            Message: $"Dispatched '{BuiltInTriggerIds.ExternalTriggerInvoked}' to {traces.Count} profile(s).",
            Data: new Dictionary<string, object?>
            {
                ["triggerId"] = BuiltInTriggerIds.ExternalTriggerInvoked,
                ["executedFlows"] = traces.Count,
            });
    }

    /// <summary>
    /// Executes an <see cref="ExternalTriggerActionType.Counter"/> trigger (<c>increment</c>, <c>decrement</c>, <c>set</c>, or <c>reset</c>).
    /// </summary>
    private async ValueTask<ExternalTriggerExecutionResult> ExecuteCounterAsync(
        Guid workspaceId,
        string triggerSlug,
        ExternalTriggerPayload payload,
        CancellationToken cancellationToken)
    {
        if (this._counterService is null)
        {
            return new ExternalTriggerExecutionResult(
                ExternalTriggerExecutionStatus.ServiceUnavailable,
                triggerSlug,
                ExternalTriggerActionType.Counter,
                ErrorCode: "service_unavailable",
                Message: "Counter service is unavailable.");
        }

        if (string.IsNullOrWhiteSpace(payload.CounterName))
        {
            return new ExternalTriggerExecutionResult(
                ExternalTriggerExecutionStatus.ValidationError,
                triggerSlug,
                ExternalTriggerActionType.Counter,
                ErrorCode: "invalid_counter_name",
                Message: "counterName is required for Counter triggers.");
        }

        string action = (payload.Action ?? string.Empty).Trim().ToUpperInvariant();
        string counterName = payload.CounterName.Trim();
        CounterScopeMode scopeMode = payload.ScopeMode ?? CounterScopeMode.Global;
        string? gameCategory = string.IsNullOrWhiteSpace(payload.GameCategory) ? null : payload.GameCategory.Trim();

        WorkspaceCounterInfo updated;
        switch (action)
        {
            case "INCREMENT":
                {
                    long delta = payload.Delta ?? payload.Value ?? 1;
                    if (delta < 0)
                    {
                        return new ExternalTriggerExecutionResult(
                            ExternalTriggerExecutionStatus.ValidationError,
                            triggerSlug,
                            ExternalTriggerActionType.Counter,
                            Action: "increment",
                            ErrorCode: "invalid_delta",
                            Message: "Counter increment delta must be non-negative.");
                    }

                    updated = await this._counterService
                        .IncrementAsync(workspaceId, counterName, delta, scopeMode, gameCategory, cancellationToken)
                        .ConfigureAwait(false);
                    break;
                }

            case "DECREMENT":
                {
                    long delta = payload.Delta ?? payload.Value ?? 1;
                    if (delta < 0)
                    {
                        return new ExternalTriggerExecutionResult(
                            ExternalTriggerExecutionStatus.ValidationError,
                            triggerSlug,
                            ExternalTriggerActionType.Counter,
                            Action: "decrement",
                            ErrorCode: "invalid_delta",
                            Message: "Counter decrement delta must be non-negative.");
                    }

                    updated = await this._counterService
                        .DecrementAsync(workspaceId, counterName, delta, scopeMode, gameCategory, cancellationToken)
                        .ConfigureAwait(false);
                    break;
                }

            case "SET":
                {
                    long? value = payload.Value ?? payload.Delta;
                    if (!value.HasValue)
                    {
                        return new ExternalTriggerExecutionResult(
                            ExternalTriggerExecutionStatus.ValidationError,
                            triggerSlug,
                            ExternalTriggerActionType.Counter,
                            Action: "set",
                            ErrorCode: "invalid_value",
                            Message: "value is required for Counter 'set' action.");
                    }

                    updated = await this._counterService
                        .SetAsync(workspaceId, counterName, value.Value, scopeMode, gameCategory, cancellationToken)
                        .ConfigureAwait(false);
                    break;
                }

            case "RESET":
                updated = await this._counterService
                    .ResetAsync(workspaceId, counterName, scopeMode, gameCategory, cancellationToken)
                    .ConfigureAwait(false);
                break;

            default:
                return new ExternalTriggerExecutionResult(
                    ExternalTriggerExecutionStatus.ValidationError,
                    triggerSlug,
                    ExternalTriggerActionType.Counter,
                    Action: payload.Action?.Trim(),
                    ErrorCode: "invalid_action",
                    Message: $"Unsupported Counter action '{payload.Action}'. Expected increment, decrement, set, or reset.");
        }

        string normalizedAction = action switch
        {
            "INCREMENT" => "increment",
            "DECREMENT" => "decrement",
            "SET" => "set",
            "RESET" => "reset",
            _ => action,
        };
        return new ExternalTriggerExecutionResult(
            ExternalTriggerExecutionStatus.Succeeded,
            triggerSlug,
            ExternalTriggerActionType.Counter,
            Action: normalizedAction,
            Message: $"Counter '{updated.CounterName}' updated to {updated.CurrentValue}.",
            Data: new Dictionary<string, object?>
            {
                ["counterName"] = updated.CounterName,
                ["currentValue"] = updated.CurrentValue,
                ["scopeMode"] = updated.ScopeMode.ToString(),
                ["gameCategory"] = updated.GameCategory,
            });
    }

    /// <summary>
    /// Executes an <see cref="ExternalTriggerActionType.CountdownTimer"/> trigger (<c>start</c>, <c>pause</c>, <c>reset</c>, <c>add</c>, or <c>subtract</c>).
    /// </summary>
    private async ValueTask<ExternalTriggerExecutionResult> ExecuteCountdownTimerAsync(
        Guid workspaceId,
        string triggerSlug,
        ExternalTriggerPayload payload,
        CancellationToken cancellationToken)
    {
        if (this._countdownTimerService is null)
        {
            return new ExternalTriggerExecutionResult(
                ExternalTriggerExecutionStatus.ServiceUnavailable,
                triggerSlug,
                ExternalTriggerActionType.CountdownTimer,
                ErrorCode: "service_unavailable",
                Message: "Countdown timer service is unavailable.");
        }

        string action = (payload.Action ?? string.Empty).Trim().ToUpperInvariant();
        if (action is not ("START" or "PAUSE" or "RESET" or "ADD" or "SUBTRACT"))
        {
            return new ExternalTriggerExecutionResult(
                ExternalTriggerExecutionStatus.ValidationError,
                triggerSlug,
                ExternalTriggerActionType.CountdownTimer,
                Action: payload.Action?.Trim(),
                ErrorCode: "invalid_action",
                Message: $"Unsupported CountdownTimer action '{payload.Action}'. Expected start, pause, reset, add, or subtract.");
        }

        string normalizedAction = action switch
        {
            "START" => "start",
            "PAUSE" => "pause",
            "RESET" => "reset",
            "ADD" => "add",
            "SUBTRACT" => "subtract",
            _ => action,
        };

        CountdownTimerSnapshot? target;
        if (payload.TimerId is Guid timerId && timerId != Guid.Empty)
        {
            target = await this._countdownTimerService.GetTimerByIdAsync(workspaceId, timerId, cancellationToken).ConfigureAwait(false);
        }
        else if (!string.IsNullOrWhiteSpace(payload.TimerSlug))
        {
            target = await this._countdownTimerService.GetTimerAsync(workspaceId, payload.TimerSlug.Trim(), cancellationToken).ConfigureAwait(false);
        }
        else
        {
            return new ExternalTriggerExecutionResult(
                ExternalTriggerExecutionStatus.ValidationError,
                triggerSlug,
                ExternalTriggerActionType.CountdownTimer,
                Action: normalizedAction,
                ErrorCode: "invalid_timer_target",
                Message: "timerSlug or timerId is required for CountdownTimer triggers.");
        }

        if (target is null)
        {
            return new ExternalTriggerExecutionResult(
                ExternalTriggerExecutionStatus.NotFound,
                triggerSlug,
                ExternalTriggerActionType.CountdownTimer,
                Action: normalizedAction,
                ErrorCode: "timer_not_found",
                Message: "Target countdown timer was not found.");
        }

        CountdownTimerSnapshot resultingSnapshot;
        long appliedDeltaSeconds = 0;

        switch (action)
        {
            case "START":
                resultingSnapshot = await this._countdownTimerService.StartAsync(workspaceId, target.Timer.Id, cancellationToken).ConfigureAwait(false);
                break;

            case "PAUSE":
                resultingSnapshot = await this._countdownTimerService.PauseAsync(workspaceId, target.Timer.Id, cancellationToken).ConfigureAwait(false);
                break;

            case "RESET":
                resultingSnapshot = await this._countdownTimerService.ResetAsync(workspaceId, target.Timer.Id, cancellationToken).ConfigureAwait(false);
                break;

            case "ADD":
            case "SUBTRACT":
                {
                    if (!TryResolvePositiveDurationSeconds(payload.Duration, payload.Seconds, out long positiveSeconds, out string? durationError))
                    {
                        return new ExternalTriggerExecutionResult(
                            ExternalTriggerExecutionStatus.ValidationError,
                            triggerSlug,
                            ExternalTriggerActionType.CountdownTimer,
                            Action: normalizedAction,
                            ErrorCode: "invalid_duration",
                            Message: durationError);
                    }

                    long signedDelta = string.Equals(action, "SUBTRACT", StringComparison.Ordinal) ? -positiveSeconds : positiveSeconds;
                    CountdownTimerTriggerOutcome outcome = await this._countdownTimerService
                        .AdjustManualDurationAsync(
                            workspaceId,
                            target.Timer.Id,
                            signedDelta,
                            payload.ActorName ?? "ExternalTrigger",
                            payload.EventDescription ?? $"External trigger '{triggerSlug}' ({normalizedAction})",
                            cancellationToken)
                        .ConfigureAwait(false);

                    appliedDeltaSeconds = outcome.AppliedDeltaSeconds;
                    resultingSnapshot = outcome.Snapshot ?? target;
                    break;
                }

            default:
                throw new InvalidOperationException("Unreachable countdown timer action.");
        }

        return new ExternalTriggerExecutionResult(
            ExternalTriggerExecutionStatus.Succeeded,
            triggerSlug,
            ExternalTriggerActionType.CountdownTimer,
            Action: normalizedAction,
            Message: $"Countdown timer '{resultingSnapshot.Timer.TimerSlug}' executed '{normalizedAction}'.",
            Data: new Dictionary<string, object?>
            {
                ["timerId"] = resultingSnapshot.Timer.Id,
                ["timerSlug"] = resultingSnapshot.Timer.TimerSlug,
                ["runStatus"] = resultingSnapshot.Timer.RunStatus.ToString(),
                ["remainingSeconds"] = resultingSnapshot.RemainingSeconds,
                ["formattedRemaining"] = resultingSnapshot.FormattedRemaining,
                ["appliedDeltaSeconds"] = appliedDeltaSeconds,
            });
    }

    /// <summary>
    /// Executes an <see cref="ExternalTriggerActionType.Lockdown"/> trigger (<c>enable</c>, <c>disable</c>, or <c>toggle</c>).
    /// </summary>
    private async ValueTask<ExternalTriggerExecutionResult> ExecuteLockdownAsync(
        Guid workspaceId,
        string triggerSlug,
        ExternalTriggerPayload payload,
        CancellationToken cancellationToken)
    {
        if (this._lockdownService is null)
        {
            return new ExternalTriggerExecutionResult(
                ExternalTriggerExecutionStatus.ServiceUnavailable,
                triggerSlug,
                ExternalTriggerActionType.Lockdown,
                ErrorCode: "service_unavailable",
                Message: "Lockdown service is unavailable.");
        }

        string action = (payload.Action ?? string.Empty).Trim().ToUpperInvariant();
        if (action is not ("ENABLE" or "DISABLE" or "TOGGLE"))
        {
            return new ExternalTriggerExecutionResult(
                ExternalTriggerExecutionStatus.ValidationError,
                triggerSlug,
                ExternalTriggerActionType.Lockdown,
                Action: payload.Action?.Trim(),
                ErrorCode: "invalid_action",
                Message: $"Unsupported Lockdown action '{payload.Action}'. Expected enable, disable, or toggle.");
        }

        string normalizedAction = action switch
        {
            "ENABLE" => "enable",
            "DISABLE" => "disable",
            "TOGGLE" => "toggle",
            _ => action,
        };

        if (!TryParseOptionalPositiveDuration(payload.Duration, out TimeSpan? duration, out string? durationError))
        {
            return new ExternalTriggerExecutionResult(
                ExternalTriggerExecutionStatus.ValidationError,
                triggerSlug,
                ExternalTriggerActionType.Lockdown,
                Action: normalizedAction,
                ErrorCode: "invalid_duration",
                Message: durationError);
        }

        LockdownStatus status;
        switch (action)
        {
            case "ENABLE":
                status = await this._lockdownService
                    .EnableLockdownAsync(
                        workspaceId,
                        payload.Policy ?? LockdownPolicy.DeleteAllNonExempt,
                        duration,
                        payload.Reason,
                        payload.TimeoutSeconds,
                        payload.PlatformId,
                        payload.ChannelId,
                        cancellationToken)
                    .ConfigureAwait(false);
                break;

            case "DISABLE":
                status = await this._lockdownService
                    .DisableLockdownAsync(workspaceId, payload.PlatformId, payload.ChannelId, cancellationToken)
                    .ConfigureAwait(false);
                break;

            case "TOGGLE":
                {
                    LockdownStatus current = await this._lockdownService.GetStatusAsync(workspaceId, cancellationToken).ConfigureAwait(false);
                    status = current.IsActive
                        ? await this._lockdownService
                            .DisableLockdownAsync(workspaceId, payload.PlatformId, payload.ChannelId, cancellationToken)
                            .ConfigureAwait(false)
                        : await this._lockdownService
                            .EnableLockdownAsync(
                                workspaceId,
                                payload.Policy ?? current.Policy,
                                duration,
                                payload.Reason,
                                payload.TimeoutSeconds,
                                payload.PlatformId,
                                payload.ChannelId,
                                cancellationToken)
                            .ConfigureAwait(false);
                    break;
                }

            default:
                throw new InvalidOperationException("Unreachable lockdown action.");
        }

        return new ExternalTriggerExecutionResult(
            ExternalTriggerExecutionStatus.Succeeded,
            triggerSlug,
            ExternalTriggerActionType.Lockdown,
            Action: normalizedAction,
            Message: status.IsActive ? "Emergency lockdown enabled." : "Emergency lockdown disabled.",
            Data: new Dictionary<string, object?>
            {
                ["isActive"] = status.IsActive,
                ["policy"] = status.Policy.ToString(),
                ["expiresAtUtc"] = status.ExpiresAtUtc,
            });
    }

    /// <summary>
    /// Executes an <see cref="ExternalTriggerActionType.AlertQueue"/> trigger (<c>skip</c>, <c>mute</c>, <c>pause</c>, <c>resume</c>, <c>toggle_pause</c>, <c>play_next</c>, or <c>clear_queue</c>).
    /// </summary>
    private async ValueTask<ExternalTriggerExecutionResult> ExecuteAlertQueueAsync(
        Guid workspaceId,
        string triggerSlug,
        ExternalTriggerPayload payload,
        CancellationToken cancellationToken)
    {
        if (this._announcementQueueService is null)
        {
            return new ExternalTriggerExecutionResult(
                ExternalTriggerExecutionStatus.ServiceUnavailable,
                triggerSlug,
                ExternalTriggerActionType.AlertQueue,
                ErrorCode: "service_unavailable",
                Message: "Announcement queue service is unavailable.");
        }

        string action = (payload.Action ?? string.Empty).Trim().ToUpperInvariant();
        if (action is not ("SKIP" or "MUTE" or "PAUSE" or "RESUME" or "TOGGLE_PAUSE" or "PLAY_NEXT" or "CLEAR_QUEUE"))
        {
            return new ExternalTriggerExecutionResult(
                ExternalTriggerExecutionStatus.ValidationError,
                triggerSlug,
                ExternalTriggerActionType.AlertQueue,
                Action: payload.Action?.Trim(),
                ErrorCode: "invalid_action",
                Message: $"Unsupported AlertQueue action '{payload.Action}'. Expected skip, mute, pause, resume, toggle_pause, play_next, or clear_queue.");
        }

        string normalizedAction = action switch
        {
            "SKIP" => "skip",
            "MUTE" => "mute",
            "PAUSE" => "pause",
            "RESUME" => "resume",
            "TOGGLE_PAUSE" => "toggle_pause",
            "PLAY_NEXT" => "play_next",
            "CLEAR_QUEUE" => "clear_queue",
            _ => action,
        };

        if (!TryParseOptionalPositiveDuration(payload.Duration, out TimeSpan? duration, out string? durationError))
        {
            return new ExternalTriggerExecutionResult(
                ExternalTriggerExecutionStatus.ValidationError,
                triggerSlug,
                ExternalTriggerActionType.AlertQueue,
                Action: normalizedAction,
                ErrorCode: "invalid_duration",
                Message: durationError);
        }

        if (!TryResolvePauseReason(payload, out QueuePauseReason pauseReason, out string? reasonError))
        {
            return new ExternalTriggerExecutionResult(
                ExternalTriggerExecutionStatus.ValidationError,
                triggerSlug,
                ExternalTriggerActionType.AlertQueue,
                Action: normalizedAction,
                ErrorCode: "invalid_pause_reason",
                Message: reasonError);
        }

        string? channel = string.IsNullOrWhiteSpace(payload.Channel) ? null : payload.Channel.Trim();
        AnnouncementHoldScope holdScope = channel is not null ? AnnouncementHoldScope.Channel : AnnouncementHoldScope.All;

        switch (action)
        {
            case "SKIP":
                {
                    bool skipped = await this._announcementQueueService
                        .SkipCurrentAsync(workspaceId, cancellationToken)
                        .ConfigureAwait(false);
                    return new ExternalTriggerExecutionResult(
                        ExternalTriggerExecutionStatus.Succeeded,
                        triggerSlug,
                        ExternalTriggerActionType.AlertQueue,
                        Action: normalizedAction,
                        Message: skipped ? "Skipped active announcement." : "No active announcement to skip.",
                        Data: new Dictionary<string, object?> { ["skipped"] = skipped });
                }

            case "MUTE":
                {
                    bool targetMuted = payload.Muted ?? true;
                    if (this._queueScheduler is not null)
                    {
                        await this._queueScheduler
                            .SetTtsMutedAsync(workspaceId, targetMuted, targetMuted ? duration : null, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    else
                    {
                        await this._announcementQueueService
                            .SetTtsMutedAsync(workspaceId, targetMuted, cancellationToken)
                            .ConfigureAwait(false);
                    }

                    return new ExternalTriggerExecutionResult(
                        ExternalTriggerExecutionStatus.Succeeded,
                        triggerSlug,
                        ExternalTriggerActionType.AlertQueue,
                        Action: normalizedAction,
                        Message: targetMuted ? "Announcement queue TTS muted." : "Announcement queue TTS unmuted.",
                        Data: new Dictionary<string, object?>
                        {
                            ["ttsMuted"] = targetMuted,
                            ["durationSeconds"] = duration?.TotalSeconds,
                        });
                }

            case "PAUSE":
                {
                    if (this._queueScheduler is not null)
                    {
                        await this._queueScheduler
                            .PauseQueueAsync(workspaceId, pauseReason, holdScope, channel, duration, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    else
                    {
                        await this._announcementQueueService
                            .SetHoldReasonAsync(workspaceId, pauseReason, holdScope, channel, cancellationToken)
                            .ConfigureAwait(false);
                    }

                    QueuePauseReason activeHolds = await this._announcementQueueService
                        .GetActiveHoldReasonsAsync(workspaceId, holdScope, channel, cancellationToken)
                        .ConfigureAwait(false);

                    return new ExternalTriggerExecutionResult(
                        ExternalTriggerExecutionStatus.Succeeded,
                        triggerSlug,
                        ExternalTriggerActionType.AlertQueue,
                        Action: normalizedAction,
                        Message: "Announcement queue paused.",
                        Data: new Dictionary<string, object?>
                        {
                            ["paused"] = true,
                            ["reason"] = pauseReason.ToString(),
                            ["scope"] = holdScope.ToString(),
                            ["channel"] = channel,
                            ["activeHoldReasons"] = activeHolds.ToString(),
                            ["durationSeconds"] = duration?.TotalSeconds,
                        });
                }

            case "RESUME":
                {
                    if (this._queueScheduler is not null)
                    {
                        await this._queueScheduler
                            .ResumeQueueAsync(workspaceId, pauseReason, holdScope, channel, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    else
                    {
                        await this._announcementQueueService
                            .ClearHoldReasonAsync(workspaceId, pauseReason, holdScope, channel, cancellationToken)
                            .ConfigureAwait(false);
                    }

                    QueuePauseReason activeHolds = await this._announcementQueueService
                        .GetActiveHoldReasonsAsync(workspaceId, holdScope, channel, cancellationToken)
                        .ConfigureAwait(false);

                    return new ExternalTriggerExecutionResult(
                        ExternalTriggerExecutionStatus.Succeeded,
                        triggerSlug,
                        ExternalTriggerActionType.AlertQueue,
                        Action: normalizedAction,
                        Message: "Announcement queue resumed.",
                        Data: new Dictionary<string, object?>
                        {
                            ["paused"] = activeHolds != QueuePauseReason.None,
                            ["reason"] = pauseReason.ToString(),
                            ["scope"] = holdScope.ToString(),
                            ["channel"] = channel,
                            ["activeHoldReasons"] = activeHolds.ToString(),
                        });
                }

            case "TOGGLE_PAUSE":
                {
                    bool isPaused;
                    if (this._queueScheduler is not null)
                    {
                        isPaused = await this._queueScheduler
                            .TogglePauseQueueAsync(workspaceId, pauseReason, holdScope, channel, duration, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    else
                    {
                        QueuePauseReason before = await this._announcementQueueService
                            .GetActiveHoldReasonsAsync(workspaceId, holdScope, channel, cancellationToken)
                            .ConfigureAwait(false);
                        if ((before & pauseReason) != 0)
                        {
                            await this._announcementQueueService
                                .ClearHoldReasonAsync(workspaceId, pauseReason, holdScope, channel, cancellationToken)
                                .ConfigureAwait(false);
                            isPaused = false;
                        }
                        else
                        {
                            await this._announcementQueueService
                                .SetHoldReasonAsync(workspaceId, pauseReason, holdScope, channel, cancellationToken)
                                .ConfigureAwait(false);
                            isPaused = true;
                        }
                    }

                    return new ExternalTriggerExecutionResult(
                        ExternalTriggerExecutionStatus.Succeeded,
                        triggerSlug,
                        ExternalTriggerActionType.AlertQueue,
                        Action: normalizedAction,
                        Message: isPaused ? "Announcement queue paused." : "Announcement queue resumed.",
                        Data: new Dictionary<string, object?>
                        {
                            ["paused"] = isPaused,
                            ["reason"] = pauseReason.ToString(),
                            ["scope"] = holdScope.ToString(),
                            ["channel"] = channel,
                            ["durationSeconds"] = isPaused ? duration?.TotalSeconds : null,
                        });
                }

            case "PLAY_NEXT":
                {
                    Guid? targetItemId = payload.ItemId;
                    if (!targetItemId.HasValue)
                    {
                        IReadOnlyList<AnnouncementQueueItem> queued = await this._announcementQueueService
                            .GetItemsAsync(workspaceId, AnnouncementItemStatus.Queued, cancellationToken)
                            .ConfigureAwait(false);
                        AnnouncementQueueItem? next = queued.Count > 0 ? queued[0] : null;
                        if (next is null)
                        {
                            IReadOnlyList<AnnouncementQueueItem> pending = await this._announcementQueueService
                                .GetItemsAsync(workspaceId, AnnouncementItemStatus.PendingReview, cancellationToken)
                                .ConfigureAwait(false);
                            next = pending.Count > 0 ? pending[0] : null;
                        }

                        targetItemId = next?.ItemId;
                    }

                    bool played = targetItemId.HasValue
                        && await this._announcementQueueService
                            .PlayNextNowAsync(workspaceId, targetItemId.Value, cancellationToken)
                            .ConfigureAwait(false);

                    return new ExternalTriggerExecutionResult(
                        ExternalTriggerExecutionStatus.Succeeded,
                        triggerSlug,
                        ExternalTriggerActionType.AlertQueue,
                        Action: normalizedAction,
                        Message: played ? "Played next queued announcement immediately." : "No playable queued announcement found.",
                        Data: new Dictionary<string, object?>
                        {
                            ["played"] = played,
                            ["itemId"] = targetItemId,
                        });
                }

            case "CLEAR_QUEUE":
                {
                    int clearedCount = await this._announcementQueueService
                        .ClearQueuedAsync(workspaceId, cancellationToken)
                        .ConfigureAwait(false);

                    return new ExternalTriggerExecutionResult(
                        ExternalTriggerExecutionStatus.Succeeded,
                        triggerSlug,
                        ExternalTriggerActionType.AlertQueue,
                        Action: normalizedAction,
                        Message: string.Format(CultureInfo.InvariantCulture, "Cleared {0} queued announcement(s).", clearedCount),
                        Data: new Dictionary<string, object?> { ["clearedCount"] = clearedCount });
                }

            default:
                throw new InvalidOperationException("Unreachable alert queue action.");
        }
    }

    /// <summary>
    /// Merges saved trigger configuration defaults with per-request overrides.
    /// </summary>
    private static ExternalTriggerPayload MergePayloads(
        ExternalTriggerPayload? saved,
        ExternalTriggerPayload? request)
    {
        if (saved is null)
        {
            return request ?? new ExternalTriggerPayload();
        }

        if (request is null)
        {
            return saved;
        }

        Dictionary<string, string>? mergedVars = null;
        if (saved.Variables is not null || request.Variables is not null)
        {
            mergedVars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (saved.Variables is not null)
            {
                foreach (KeyValuePair<string, string> kvp in saved.Variables)
                {
                    mergedVars[kvp.Key] = kvp.Value;
                }
            }

            if (request.Variables is not null)
            {
                foreach (KeyValuePair<string, string> kvp in request.Variables)
                {
                    mergedVars[kvp.Key] = kvp.Value;
                }
            }
        }

        return new ExternalTriggerPayload
        {
            ActionType = request.ActionType ?? saved.ActionType,
            Action = request.Action ?? saved.Action,
            TaskId = request.TaskId ?? saved.TaskId,
            TaskName = request.TaskName ?? saved.TaskName,
            CounterName = request.CounterName ?? saved.CounterName,
            ScopeMode = request.ScopeMode ?? saved.ScopeMode,
            GameCategory = request.GameCategory ?? saved.GameCategory,
            Value = request.Value ?? saved.Value,
            Delta = request.Delta ?? saved.Delta,
            TimerSlug = request.TimerSlug ?? saved.TimerSlug,
            TimerId = request.TimerId ?? saved.TimerId,
            Seconds = request.Seconds ?? saved.Seconds,
            Duration = request.Duration ?? saved.Duration,
            Policy = request.Policy ?? saved.Policy,
            Reason = request.Reason ?? saved.Reason,
            TimeoutSeconds = request.TimeoutSeconds ?? saved.TimeoutSeconds,
            PlatformId = request.PlatformId ?? saved.PlatformId,
            ChannelId = request.ChannelId ?? saved.ChannelId,
            Channel = request.Channel ?? saved.Channel,
            PauseReason = request.PauseReason ?? saved.PauseReason,
            ItemId = request.ItemId ?? saved.ItemId,
            Muted = request.Muted ?? saved.Muted,
            ActorName = request.ActorName ?? saved.ActorName,
            EventDescription = request.EventDescription ?? saved.EventDescription,
            Variables = mergedVars,
        };
    }

    /// <summary>
    /// Resolves a positive integer number of seconds from either <paramref name="durationString"/> or <paramref name="seconds"/>.
    /// </summary>
    private static bool TryResolvePositiveDurationSeconds(
        string? durationString,
        long? seconds,
        out long totalSeconds,
        out string? errorMessage)
    {
        if (!string.IsNullOrWhiteSpace(durationString))
        {
            try
            {
                TimeSpan parsed = Util.DurationStringToTimeSpan(durationString.Trim());
                long floorSeconds = (long)Math.Floor(parsed.TotalSeconds);
                if (parsed <= TimeSpan.Zero || floorSeconds <= 0)
                {
                    totalSeconds = 0;
                    errorMessage = "duration must evaluate to a positive number of seconds.";
                    return false;
                }

                totalSeconds = floorSeconds;
                errorMessage = null;
                return true;
            }
            catch (ArgumentOutOfRangeException ex)
            {
                totalSeconds = 0;
                errorMessage = ex.Message;
                return false;
            }
        }

        if (seconds is long explicitSeconds)
        {
            if (explicitSeconds <= 0)
            {
                totalSeconds = 0;
                errorMessage = "seconds must be positive.";
                return false;
            }

            totalSeconds = explicitSeconds;
            errorMessage = null;
            return true;
        }

        totalSeconds = 0;
        errorMessage = "A positive duration or seconds value is required.";
        return false;
    }

    /// <summary>
    /// Parses an optional positive <see cref="TimeSpan"/> via <see cref="Util.DurationStringToTimeSpan"/>.
    /// </summary>
    private static bool TryParseOptionalPositiveDuration(
        string? rawDuration,
        out TimeSpan? parsedDuration,
        out string? errorMessage)
    {
        if (string.IsNullOrWhiteSpace(rawDuration))
        {
            parsedDuration = null;
            errorMessage = null;
            return true;
        }

        try
        {
            TimeSpan parsed = Util.DurationStringToTimeSpan(rawDuration.Trim());
            if (parsed <= TimeSpan.Zero)
            {
                parsedDuration = null;
                errorMessage = "duration must be positive.";
                return false;
            }

            parsedDuration = parsed;
            errorMessage = null;
            return true;
        }
        catch (ArgumentOutOfRangeException ex)
        {
            parsedDuration = null;
            errorMessage = ex.Message;
            return false;
        }
    }

    /// <summary>
    /// Resolves the <see cref="QueuePauseReason"/> from <see cref="ExternalTriggerPayload.PauseReason"/> or <see cref="ExternalTriggerPayload.Reason"/>.
    /// </summary>
    private static bool TryResolvePauseReason(
        ExternalTriggerPayload payload,
        out QueuePauseReason reason,
        out string? errorMessage)
    {
        if (payload.PauseReason is QueuePauseReason explicitReason)
        {
            if (!Enum.IsDefined(explicitReason) || explicitReason == QueuePauseReason.None)
            {
                reason = QueuePauseReason.None;
                errorMessage = $"Invalid pauseReason '{explicitReason}'.";
                return false;
            }

            reason = explicitReason;
            errorMessage = null;
            return true;
        }

        if (!string.IsNullOrWhiteSpace(payload.Reason))
        {
            string trimmed = payload.Reason.Trim();
            if (!Enum.TryParse(trimmed, ignoreCase: true, out QueuePauseReason parsed)
                || !Enum.IsDefined(parsed)
                || parsed == QueuePauseReason.None)
            {
                reason = QueuePauseReason.None;
                errorMessage = $"Invalid pause reason '{trimmed}'.";
                return false;
            }

            reason = parsed;
            errorMessage = null;
            return true;
        }

        reason = QueuePauseReason.Manual;
        errorMessage = null;
        return true;
    }
}
