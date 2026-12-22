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
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Core.Actions;
using StreamActions.Core.Commands;
using StreamActions.Core.Templates;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace StreamActions.Core.Events;

/// <summary>
/// Default lifecycle orchestrator evaluating channel point redemption pre-checks, cooldowns,
/// <see cref="IChannelPointRedemptionHandler"/> hooks, template/Action Block routines,
/// and invoking <see cref="IChannelPointRedemptionUpdater"/> to fulfill or auto-refund redemptions.
/// </summary>
public sealed partial class ChannelPointRedemptionLifecycleService : IChannelPointRedemptionLifecycleService
{
    /// <summary>
    /// Registered platform redemption updaters resolved case-insensitively by <see cref="IChannelPointRedemptionUpdater.PlatformId"/>.
    /// </summary>
    private readonly IReadOnlyList<IChannelPointRedemptionUpdater> _updaters;

    /// <summary>
    /// Registered channel point redemption extension handlers.
    /// </summary>
    private readonly IReadOnlyList<IChannelPointRedemptionHandler> _handlers;

    /// <summary>
    /// Layered tag registry used for optional template routines.
    /// </summary>
    private readonly ITagRegistry _tagRegistry;

    /// <summary>
    /// Cooldown tracker enforcing global and per-user reward cooldowns.
    /// </summary>
    private readonly CommandCooldownTracker _cooldownTracker;

    /// <summary>
    /// Optional Action Block flow runner for reward routines.
    /// </summary>
    private readonly IActionFlowRunner? _actionFlowRunner;

    /// <summary>
    /// Optional outbound chat dispatcher for template reply output.
    /// </summary>
    private readonly IOutboundChatDispatcher? _outboundChatDispatcher;

    /// <summary>
    /// Optional stream status provider for live-only pre-checks and template context.
    /// </summary>
    private readonly IStreamStatusProvider? _streamStatusProvider;

    /// <summary>
    /// Optional SSRF-safe HTTP client for <c>{api}</c> template tags.
    /// </summary>
    private readonly ISafeExternalHttpClient? _safeExternalHttpClient;

    /// <summary>
    /// Optional workspace key-value store for template evaluation.
    /// </summary>
    private readonly IWorkspaceKeyValueStore? _keyValueStore;

    /// <summary>
    /// Optional counter store for template evaluation.
    /// </summary>
    private readonly ICounterStore? _counterStore;

    /// <summary>
    /// Optional loyalty store for template evaluation.
    /// </summary>
    private readonly IViewerLoyaltyStore? _loyaltyStore;

    /// <summary>
    /// Optional overlay alert dispatcher for template evaluation.
    /// </summary>
    private readonly IOverlayAlertDispatcher? _overlayAlertDispatcher;

    /// <summary>
    /// Optional workspace event settings store for template evaluation.
    /// </summary>
    private readonly IWorkspaceEventSettingsStore? _eventSettingsStore;

    /// <summary>
    /// Optional DI scope factory for resolving scoped services such as <see cref="IPermissionService"/>.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Optional direct <see cref="IPermissionService"/> override for unit testing.
    /// </summary>
    private readonly IPermissionService? _permissionServiceOverride;

    /// <summary>
    /// Optional root service provider forwarded to <see cref="TagEvaluationContext"/>.
    /// </summary>
    private readonly IServiceProvider? _serviceProvider;

    /// <summary>
    /// Time provider driving cooldowns and template timeouts.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger for redemption lifecycle diagnostics.
    /// </summary>
    private readonly ILogger<ChannelPointRedemptionLifecycleService> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="ChannelPointRedemptionLifecycleService"/> class for dependency injection.
    /// </summary>
    /// <param name="updaters">Optional platform redemption updaters.</param>
    /// <param name="handlers">Optional channel point redemption handlers.</param>
    /// <param name="tagRegistry">Optional tag registry; defaults to <see cref="CoreTagRegistryFactory.CreateDefaultRegistry"/>.</param>
    /// <param name="cooldownTracker">Optional shared cooldown tracker.</param>
    /// <param name="actionFlowRunner">Optional Action Block flow runner.</param>
    /// <param name="outboundChatDispatcher">Optional outbound chat dispatcher.</param>
    /// <param name="streamStatusProvider">Optional stream status provider.</param>
    /// <param name="safeExternalHttpClient">Optional safe external HTTP client.</param>
    /// <param name="keyValueStore">Optional workspace key-value store.</param>
    /// <param name="counterStore">Optional counter store.</param>
    /// <param name="loyaltyStore">Optional viewer loyalty store.</param>
    /// <param name="overlayAlertDispatcher">Optional overlay alert dispatcher.</param>
    /// <param name="eventSettingsStore">Optional workspace event settings store.</param>
    /// <param name="scopeFactory">Optional DI scope factory for resolving scoped <see cref="IPermissionService"/> instances.</param>
    /// <param name="serviceProvider">Optional service provider.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger.</param>
    [ActivatorUtilitiesConstructor]
    public ChannelPointRedemptionLifecycleService(
        IEnumerable<IChannelPointRedemptionUpdater>? updaters = null,
        IEnumerable<IChannelPointRedemptionHandler>? handlers = null,
        ITagRegistry? tagRegistry = null,
        CommandCooldownTracker? cooldownTracker = null,
        IActionFlowRunner? actionFlowRunner = null,
        IOutboundChatDispatcher? outboundChatDispatcher = null,
        IStreamStatusProvider? streamStatusProvider = null,
        ISafeExternalHttpClient? safeExternalHttpClient = null,
        IWorkspaceKeyValueStore? keyValueStore = null,
        ICounterStore? counterStore = null,
        IViewerLoyaltyStore? loyaltyStore = null,
        IOverlayAlertDispatcher? overlayAlertDispatcher = null,
        IWorkspaceEventSettingsStore? eventSettingsStore = null,
        IServiceScopeFactory? scopeFactory = null,
        IServiceProvider? serviceProvider = null,
        TimeProvider? timeProvider = null,
        ILogger<ChannelPointRedemptionLifecycleService>? logger = null)
        : this(
            updaters,
            handlers,
            tagRegistry,
            cooldownTracker,
            actionFlowRunner,
            outboundChatDispatcher,
            streamStatusProvider,
            safeExternalHttpClient,
            keyValueStore,
            counterStore,
            loyaltyStore,
            overlayAlertDispatcher,
            eventSettingsStore,
            scopeFactory,
            permissionService: null,
            serviceProvider,
            timeProvider,
            logger)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ChannelPointRedemptionLifecycleService"/> class with an explicit <see cref="IPermissionService"/> override for testing.
    /// </summary>
    /// <param name="updaters">Optional platform redemption updaters.</param>
    /// <param name="handlers">Optional channel point redemption handlers.</param>
    /// <param name="tagRegistry">Optional tag registry.</param>
    /// <param name="cooldownTracker">Optional shared cooldown tracker.</param>
    /// <param name="actionFlowRunner">Optional Action Block flow runner.</param>
    /// <param name="outboundChatDispatcher">Optional outbound chat dispatcher.</param>
    /// <param name="streamStatusProvider">Optional stream status provider.</param>
    /// <param name="safeExternalHttpClient">Optional safe external HTTP client.</param>
    /// <param name="keyValueStore">Optional workspace key-value store.</param>
    /// <param name="counterStore">Optional counter store.</param>
    /// <param name="loyaltyStore">Optional viewer loyalty store.</param>
    /// <param name="overlayAlertDispatcher">Optional overlay alert dispatcher.</param>
    /// <param name="eventSettingsStore">Optional workspace event settings store.</param>
    /// <param name="scopeFactory">Optional DI scope factory.</param>
    /// <param name="permissionService">Optional direct <see cref="IPermissionService"/> override.</param>
    /// <param name="serviceProvider">Optional service provider.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger.</param>
    internal ChannelPointRedemptionLifecycleService(
        IEnumerable<IChannelPointRedemptionUpdater>? updaters,
        IEnumerable<IChannelPointRedemptionHandler>? handlers,
        ITagRegistry? tagRegistry,
        CommandCooldownTracker? cooldownTracker,
        IActionFlowRunner? actionFlowRunner,
        IOutboundChatDispatcher? outboundChatDispatcher,
        IStreamStatusProvider? streamStatusProvider,
        ISafeExternalHttpClient? safeExternalHttpClient,
        IWorkspaceKeyValueStore? keyValueStore,
        ICounterStore? counterStore,
        IViewerLoyaltyStore? loyaltyStore,
        IOverlayAlertDispatcher? overlayAlertDispatcher,
        IWorkspaceEventSettingsStore? eventSettingsStore,
        IServiceScopeFactory? scopeFactory,
        IPermissionService? permissionService,
        IServiceProvider? serviceProvider = null,
        TimeProvider? timeProvider = null,
        ILogger<ChannelPointRedemptionLifecycleService>? logger = null)
    {
        this._updaters = updaters is not null ? [.. updaters.Where(static u => u is not null)] : [];
        this._handlers = handlers is not null ? [.. handlers.Where(static h => h is not null)] : [];
        this._tagRegistry = tagRegistry ?? CoreTagRegistryFactory.CreateDefaultRegistry();
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._cooldownTracker = cooldownTracker ?? new CommandCooldownTracker(this._timeProvider);
        this._actionFlowRunner = actionFlowRunner;
        this._outboundChatDispatcher = outboundChatDispatcher;
        this._streamStatusProvider = streamStatusProvider;
        this._safeExternalHttpClient = safeExternalHttpClient;
        this._keyValueStore = keyValueStore;
        this._counterStore = counterStore;
        this._loyaltyStore = loyaltyStore;
        this._overlayAlertDispatcher = overlayAlertDispatcher;
        this._eventSettingsStore = eventSettingsStore;
        this._scopeFactory = scopeFactory;
        this._permissionServiceOverride = permissionService;
        this._serviceProvider = serviceProvider;
        this._logger = logger ?? NullLogger<ChannelPointRedemptionLifecycleService>.Instance;
    }

    /// <inheritdoc />
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Any unhandled exception during redemption processing must trigger automatic point refund and return a structured result.")]
    public async ValueTask<ChannelPointRedemptionLifecycleResult> ProcessRedemptionAsync(
        ChannelPointRedemptionRequestedEvent redemption,
        ChannelPointRedemptionProcessingOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(redemption);
        ArgumentException.ThrowIfNullOrWhiteSpace(redemption.PlatformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(redemption.ChannelId);
        cancellationToken.ThrowIfCancellationRequested();

        CooldownSnapshot? cooldownSnapshot = null;
        bool succeeded = false;
        string? renderedReply = null;

        try
        {
            // Step 1: Pre-checks (live requirement, permissions, custom predicate).
            (bool preChecksPassed, string? preCheckFailureReason) = await this
                .EvaluatePreChecksAsync(redemption, options, cancellationToken)
                .ConfigureAwait(false);

            if (!preChecksPassed)
            {
                bool refunded = await this
                    .UpdatePlatformStatusAsync(redemption, fulfill: false, cancellationToken)
                    .ConfigureAwait(false);

                return new ChannelPointRedemptionLifecycleResult(
                    Fulfilled: false,
                    PlatformStatusUpdated: refunded,
                    Outcome: ChannelPointRedemptionOutcome.CanceledPreCheckFailed,
                    Reason: preCheckFailureReason);
            }

            // Step 2: Global and per-user cooldowns.
            if (options is not null && (options.GlobalCooldownSeconds > 0 || options.UserCooldownSeconds > 0))
            {
                string bucketKey = !string.IsNullOrWhiteSpace(options.CooldownScopeKey)
                    ? options.CooldownScopeKey.Trim()
                    : $"cp_reward:{redemption.RewardId}";
                string userKey = !string.IsNullOrWhiteSpace(redemption.UserId)
                    ? redemption.UserId
                    : redemption.UserLogin;

                CooldownCheckResult cooldownCheck = this._cooldownTracker.CheckCooldown(
                    redemption.WorkspaceId,
                    bucketKey,
                    redemption.PlatformId,
                    userKey,
                    options.GlobalCooldownSeconds,
                    options.UserCooldownSeconds);

                if (!cooldownCheck.IsAllowed)
                {
                    bool refunded = await this
                        .UpdatePlatformStatusAsync(redemption, fulfill: false, cancellationToken)
                        .ConfigureAwait(false);

                    return new ChannelPointRedemptionLifecycleResult(
                        Fulfilled: false,
                        PlatformStatusUpdated: refunded,
                        Outcome: ChannelPointRedemptionOutcome.CanceledCooldownActive,
                        Reason: $"Cooldown active ({Math.Ceiling(cooldownCheck.Remaining.TotalSeconds)}s remaining).");
                }

                cooldownSnapshot = this._cooldownTracker.RecordExecution(
                    redemption.WorkspaceId,
                    bucketKey,
                    redemption.PlatformId,
                    userKey,
                    options.GlobalCooldownSeconds,
                    options.UserCooldownSeconds);
            }

            // Step 3: Registered extension handlers (for example, countdown-timer cap checks).
            foreach (IChannelPointRedemptionHandler handler in this._handlers)
            {
                ChannelPointRedemptionHandlerResult handlerResult = await handler
                    .HandleAsync(redemption, cancellationToken)
                    .ConfigureAwait(false);

                if (handlerResult.Handled && !handlerResult.Succeeded)
                {
                    this.RestoreCooldownIfNeeded(cooldownSnapshot);
                    bool refunded = await this
                        .UpdatePlatformStatusAsync(redemption, fulfill: false, cancellationToken)
                        .ConfigureAwait(false);

                    return new ChannelPointRedemptionLifecycleResult(
                        Fulfilled: false,
                        PlatformStatusUpdated: refunded,
                        Outcome: ChannelPointRedemptionOutcome.CanceledHandlerRejected,
                        Reason: handlerResult.Reason ?? "Redemption rejected by handler.");
                }
            }

            // Step 4: Optional template routine evaluation with ChannelPointRedemptionContext bound.
            if (options is not null && !string.IsNullOrWhiteSpace(options.Template))
            {
                (bool templateSucceeded, string? evaluatedText, string? failureReason) = await this
                    .EvaluateTemplateRoutineAsync(redemption, options.Template, cancellationToken)
                    .ConfigureAwait(false);

                if (!templateSucceeded)
                {
                    this.RestoreCooldownIfNeeded(cooldownSnapshot);
                    bool refunded = await this
                        .UpdatePlatformStatusAsync(redemption, fulfill: false, cancellationToken)
                        .ConfigureAwait(false);

                    return new ChannelPointRedemptionLifecycleResult(
                        Fulfilled: false,
                        PlatformStatusUpdated: refunded,
                        Outcome: ChannelPointRedemptionOutcome.CanceledTemplateFailed,
                        Reason: failureReason);
                }

                renderedReply = evaluatedText;
                if (options.DispatchTemplateReply
                    && !string.IsNullOrWhiteSpace(renderedReply)
                    && this._outboundChatDispatcher is not null)
                {
                    await this._outboundChatDispatcher.EnqueueAsync(
                        new OutboundChatMessage(
                            redemption.WorkspaceId,
                            redemption.PlatformId,
                            redemption.ChannelId,
                            renderedReply,
                            OutboundChatPriority.CommandReply,
                            Source: OutboundChatMessageSource.EventAnnouncement),
                        cancellationToken).ConfigureAwait(false);
                }
            }

            // Step 5: Optional Action Block routine execution.
            if (options is not null
                && (options.ActionTaskId.HasValue || options.ActionTaskOverride is not null)
                && this._actionFlowRunner is not null)
            {
                ActionExecutionTrace trace = await this
                    .ExecuteActionFlowAsync(redemption, options, cancellationToken)
                    .ConfigureAwait(false);

                if (!trace.Succeeded)
                {
                    this.RestoreCooldownIfNeeded(cooldownSnapshot);
                    bool refunded = await this
                        .UpdatePlatformStatusAsync(redemption, fulfill: false, cancellationToken)
                        .ConfigureAwait(false);

                    return new ChannelPointRedemptionLifecycleResult(
                        Fulfilled: false,
                        PlatformStatusUpdated: refunded,
                        Outcome: ChannelPointRedemptionOutcome.CanceledActionFlowFailed,
                        RenderedReply: renderedReply,
                        Reason: trace.FailureReason ?? "Action Block routine failed.");
                }
            }

            // Step 6: Fulfill on the origin platform.
            succeeded = true;
            bool fulfilled = await this
                .UpdatePlatformStatusAsync(redemption, fulfill: true, cancellationToken)
                .ConfigureAwait(false);

            return new ChannelPointRedemptionLifecycleResult(
                Fulfilled: true,
                PlatformStatusUpdated: fulfilled,
                Outcome: ChannelPointRedemptionOutcome.Fulfilled,
                RenderedReply: renderedReply);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            this.RestoreCooldownIfNeeded(cooldownSnapshot);
            throw;
        }
        catch (Exception ex)
        {
            LogRedemptionProcessingFailed(this._logger, redemption.WorkspaceId, redemption.RedemptionId, ex);
            if (!succeeded)
            {
                this.RestoreCooldownIfNeeded(cooldownSnapshot);
            }

            bool refunded = await this
                .UpdatePlatformStatusAsync(redemption, fulfill: false, cancellationToken)
                .ConfigureAwait(false);

            return new ChannelPointRedemptionLifecycleResult(
                Fulfilled: false,
                PlatformStatusUpdated: refunded,
                Outcome: ChannelPointRedemptionOutcome.CanceledException,
                RenderedReply: renderedReply,
                Reason: ex.Message);
        }
    }

    /// <summary>
    /// Evaluates configured live-stream, permission, and custom pre-checks before cooldowns or routines run.
    /// </summary>
    /// <param name="redemption">The redemption event.</param>
    /// <param name="options">Optional processing options.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A tuple indicating whether pre-checks passed and an optional failure reason.</returns>
    private async ValueTask<(bool Passed, string? FailureReason)> EvaluatePreChecksAsync(
        ChannelPointRedemptionRequestedEvent redemption,
        ChannelPointRedemptionProcessingOptions? options,
        CancellationToken cancellationToken)
    {
        if (options is null)
        {
            return (true, null);
        }

        if (options.RequireStreamLive && this._streamStatusProvider is not null)
        {
            bool isLive = await this._streamStatusProvider
                .IsStreamLiveAsync(redemption.WorkspaceId, redemption.PlatformId, cancellationToken)
                .ConfigureAwait(false);

            if (!isLive)
            {
                return (false, "Stream must be live to redeem this reward.");
            }
        }

        if (!string.IsNullOrWhiteSpace(options.RequiredPermissionKey))
        {
            PermissionEvaluationResult? permissionResult = await this
                .EvaluatePermissionAsync(redemption, options.RequiredPermissionKey.Trim(), cancellationToken)
                .ConfigureAwait(false);

            if (permissionResult is not null && !permissionResult.IsAllowed)
            {
                return (false, permissionResult.Reason ?? "Permission denied for reward redemption.");
            }
        }

        if (options.PreCheckAsync is not null)
        {
            bool customPassed = await options.PreCheckAsync(redemption, cancellationToken).ConfigureAwait(false);
            if (!customPassed)
            {
                return (false, "Redemption pre-check failed.");
            }
        }

        return (true, null);
    }

    /// <summary>
    /// Evaluates a permission key for the redeeming user via direct override or scoped DI resolution.
    /// </summary>
    /// <param name="redemption">The redemption event.</param>
    /// <param name="permissionKey">The permission key to evaluate.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The <see cref="PermissionEvaluationResult"/>, or <see langword="null"/> when no permission service is available.</returns>
    private async ValueTask<PermissionEvaluationResult?> EvaluatePermissionAsync(
        ChannelPointRedemptionRequestedEvent redemption,
        string permissionKey,
        CancellationToken cancellationToken)
    {
        string username = !string.IsNullOrWhiteSpace(redemption.UserLogin)
            ? redemption.UserLogin
            : redemption.UserDisplayName;
        PlatformUserIdentity actor = new(
            redemption.PlatformId,
            redemption.UserId,
            username);

        if (this._permissionServiceOverride is not null)
        {
            return await this._permissionServiceOverride
                .EvaluateAsync(redemption.WorkspaceId, actor, permissionKey, cancellationToken)
                .ConfigureAwait(false);
        }

        if (this._scopeFactory is null)
        {
            return null;
        }

        AsyncServiceScope scope = this._scopeFactory.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            IPermissionService? permissionService = scope.ServiceProvider.GetService<IPermissionService>();
            return permissionService is null
                ? null
                : await permissionService
                    .EvaluateAsync(redemption.WorkspaceId, actor, permissionKey, cancellationToken)
                    .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Evaluates the configured <see cref="ChannelPointRedemptionProcessingOptions.Template"/> with <see cref="ChannelPointRedemptionContext"/> bound.
    /// </summary>
    /// <param name="redemption">The redemption event.</param>
    /// <param name="template">The template text to evaluate.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A tuple of success flag, evaluated text, and optional cancellation/failure reason.</returns>
    private async ValueTask<(bool Succeeded, string? EvaluatedText, string? FailureReason)> EvaluateTemplateRoutineAsync(
        ChannelPointRedemptionRequestedEvent redemption,
        string template,
        CancellationToken cancellationToken)
    {
        ChannelPointRedemptionContext redemptionContext = new(
            redemption.RedemptionId,
            redemption.RewardId,
            redemption.RewardTitle,
            redemption.RewardCost,
            redemption.UserId,
            redemption.UserLogin,
            redemption.UserDisplayName,
            Status: "UNFULFILLED",
            RewardPrompt: redemption.RewardPrompt,
            UserInput: redemption.UserInput);

        string userLogin = !string.IsNullOrWhiteSpace(redemption.UserLogin)
            ? redemption.UserLogin
            : redemption.UserId;
        string displayName = !string.IsNullOrWhiteSpace(redemption.UserDisplayName)
            ? redemption.UserDisplayName
            : userLogin;

        ChatUser sender = new(
            redemption.PlatformId,
            redemption.UserId,
            userLogin,
            displayName);
        ChatChannel channel = new(
            redemption.WorkspaceId,
            redemption.PlatformId,
            redemption.ChannelId,
            redemption.ChannelId);
        ChatMessage envelope = new(
            redemption.WorkspaceId,
            redemption.PlatformId,
            redemption.RedemptionId,
            sender,
            channel,
            redemption.UserInput ?? string.Empty,
            redemption.RedeemedAtUtc == default ? this._timeProvider.GetUtcNow() : redemption.RedeemedAtUtc);

        string? currentGame = this._streamStatusProvider is not null
            ? await this._streamStatusProvider
                .GetCurrentGameCategoryAsync(redemption.WorkspaceId, redemption.PlatformId, cancellationToken)
                .ConfigureAwait(false)
            : null;

        TagEvaluationDependencies dependencies = new()
        {
            StreamStatusProvider = this._streamStatusProvider,
            SafeExternalHttpClient = this._safeExternalHttpClient,
            KeyValueStore = this._keyValueStore,
            CounterStore = this._counterStore,
            ViewerLoyaltyStore = this._loyaltyStore,
            OverlayAlertDispatcher = this._overlayAlertDispatcher,
            WorkspaceEventSettingsStore = this._eventSettingsStore,
            TimeProvider = this._timeProvider,
        };

        TagEvaluationContext evalContext = new(
            envelope,
            this._tagRegistry,
            currentGameCategory: currentGame,
            actorIdentity: ((IChatUser)sender).ToIdentity(),
            serviceProvider: this._serviceProvider,
            dependencies: dependencies,
            timeProvider: this._timeProvider,
            channelPointRedemption: redemptionContext);

        TemplateParseResult parsed = TemplateParser.Parse(template, this._tagRegistry, redemption.PlatformId);
        TagResult evalResult = await TemplateEvaluator
            .EvaluateAsync(parsed.Root, evalContext, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        if (evalContext.IsCanceled)
        {
            return (false, null, evalContext.CancelReason ?? "Template evaluation canceled.");
        }

        if (!evalResult.IsComplete)
        {
            return (false, null, "Template evaluation returned an incomplete result (for example, external API failure).");
        }

        string? rendered = string.IsNullOrWhiteSpace(evalResult.Value) ? null : evalResult.Value.Trim();
        return (true, rendered, null);
    }

    /// <summary>
    /// Executes an optional Action Block task bound to the redemption.
    /// </summary>
    /// <param name="redemption">The redemption event.</param>
    /// <param name="options">Processing options specifying the task.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The <see cref="ActionExecutionTrace"/> produced by <see cref="IActionFlowRunner"/>.</returns>
    private async ValueTask<ActionExecutionTrace> ExecuteActionFlowAsync(
        ChannelPointRedemptionRequestedEvent redemption,
        ChannelPointRedemptionProcessingOptions options,
        CancellationToken cancellationToken)
    {
        string username = !string.IsNullOrWhiteSpace(redemption.UserLogin)
            ? redemption.UserLogin
            : redemption.UserDisplayName;
        PlatformUserIdentity actorIdentity = new(redemption.PlatformId, redemption.UserId, username);

        Dictionary<string, string> variables = new(StringComparer.OrdinalIgnoreCase)
        {
            ["redemptionId"] = redemption.RedemptionId,
            ["rewardId"] = redemption.RewardId,
            ["rewardTitle"] = redemption.RewardTitle,
            ["rewardCost"] = redemption.RewardCost.ToString(CultureInfo.InvariantCulture),
            ["redeemerUserId"] = redemption.UserId,
            ["redeemerLogin"] = redemption.UserLogin,
            ["redeemerDisplayName"] = redemption.UserDisplayName,
        };

        if (redemption.RewardPrompt is not null)
        {
            variables["rewardPrompt"] = redemption.RewardPrompt;
        }

        if (redemption.UserInput is not null)
        {
            variables["userInput"] = redemption.UserInput;
        }

        ActionExecutionRequest request = new()
        {
            WorkspaceId = redemption.WorkspaceId,
            TaskId = options.ActionTaskId,
            TaskOverride = options.ActionTaskOverride,
            TriggerId = BuiltInTriggerIds.ChannelPointRedemption,
            PlatformId = redemption.PlatformId,
            ChannelId = redemption.ChannelId,
            ActorIdentity = actorIdentity,
            InitialVariables = variables,
        };

        return await this._actionFlowRunner!.ExecuteAsync(request, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Resolves the matching <see cref="IChannelPointRedemptionUpdater"/> by <see cref="ChannelPointRedemptionRequestedEvent.PlatformId"/>
    /// and updates the redemption status to fulfilled or canceled (auto-refund).
    /// </summary>
    /// <param name="redemption">The redemption event.</param>
    /// <param name="fulfill"><see langword="true"/> to fulfill; <see langword="false"/> to cancel and refund.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if an updater accepted the update; otherwise, <see langword="false"/>.</returns>
    private async ValueTask<bool> UpdatePlatformStatusAsync(
        ChannelPointRedemptionRequestedEvent redemption,
        bool fulfill,
        CancellationToken cancellationToken)
    {
        IChannelPointRedemptionUpdater? updater = this.ResolveUpdater(redemption.PlatformId);
        if (updater is null)
        {
            return false;
        }

        if (!Guid.TryParse(redemption.RewardId, out Guid rewardId)
            || rewardId == Guid.Empty
            || !Guid.TryParse(redemption.RedemptionId, out Guid redemptionId)
            || redemptionId == Guid.Empty)
        {
            LogInvalidRedemptionIdentifiers(this._logger, redemption.WorkspaceId, redemption.PlatformId, redemption.RewardId, redemption.RedemptionId);
            return false;
        }

        return await updater
            .UpdateRedemptionStatusAsync(
                redemption.WorkspaceId,
                redemption.ChannelId,
                rewardId,
                redemptionId,
                fulfill,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Finds a registered <see cref="IChannelPointRedemptionUpdater"/> matching <paramref name="platformId"/> case-insensitively.
    /// </summary>
    /// <param name="platformId">The platform identifier.</param>
    /// <returns>The matching updater, or <see langword="null"/> if not registered.</returns>
    private IChannelPointRedemptionUpdater? ResolveUpdater(string platformId)
    {
        foreach (IChannelPointRedemptionUpdater updater in this._updaters)
        {
            if (string.Equals(updater.PlatformId, platformId, StringComparison.OrdinalIgnoreCase))
            {
                return updater;
            }
        }

        return null;
    }

    /// <summary>
    /// Restores a previously recorded cooldown snapshot if redemption execution was canceled or failed.
    /// </summary>
    /// <param name="snapshot">The cooldown snapshot to restore, if any.</param>
    private void RestoreCooldownIfNeeded(CooldownSnapshot? snapshot)
    {
        if (snapshot is not null)
        {
            this._cooldownTracker.RestoreCooldown(snapshot);
        }
    }

    /// <summary>
    /// Logs an unexpected failure while processing a channel point redemption.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Channel point redemption processing failed for workspace {WorkspaceId}, redemption {RedemptionId}; auto-refunding.")]
    private static partial void LogRedemptionProcessingFailed(ILogger logger, Guid workspaceId, string redemptionId, Exception exception);

    /// <summary>
    /// Logs invalid reward or redemption GUID strings when attempting a platform status update.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Skipping platform redemption status update for workspace {WorkspaceId} ({PlatformId}) due to non-GUID reward '{RewardId}' or redemption '{RedemptionId}'.")]
    private static partial void LogInvalidRedemptionIdentifiers(ILogger logger, Guid workspaceId, string platformId, string rewardId, string redemptionId);
}
