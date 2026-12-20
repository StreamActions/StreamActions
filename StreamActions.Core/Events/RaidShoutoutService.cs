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

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Templates;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace StreamActions.Core.Events;

/// <summary>
/// Thread-safe, <see cref="TimeProvider"/>-driven coordinator for chat shoutouts,
/// Twitch-compatible native shoutout rate-limit queues (2-minute global / 60-minute per-target cooldowns),
/// and overlay clip highlight triggers.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="RaidShoutoutService"/> class.
/// </remarks>
/// <param name="providers">Optional platform shoutout providers.</param>
/// <param name="tagRegistry">Optional tag registry; defaults to <see cref="CoreTagRegistryFactory.CreateDefaultRegistry"/>.</param>
/// <param name="eventSettingsStore">Optional workspace event settings store.</param>
/// <param name="outboundChatDispatcher">Optional outbound chat dispatcher.</param>
/// <param name="eventBus">Optional in-memory event bus.</param>
/// <param name="overlayAlertDispatcher">Optional overlay alert dispatcher.</param>
/// <param name="streamStatusProvider">Optional stream status provider.</param>
/// <param name="safeExternalHttpClient">Optional safe external HTTP client.</param>
/// <param name="serviceProvider">Optional service provider.</param>
/// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
/// <param name="logger">Optional logger instance.</param>
public sealed partial class RaidShoutoutService(
    IEnumerable<IRaidShoutoutPlatformProvider>? providers = null,
    ITagRegistry? tagRegistry = null,
    IWorkspaceEventSettingsStore? eventSettingsStore = null,
    IOutboundChatDispatcher? outboundChatDispatcher = null,
    IEventBus? eventBus = null,
    IOverlayAlertDispatcher? overlayAlertDispatcher = null,
    IStreamStatusProvider? streamStatusProvider = null,
    ISafeExternalHttpClient? safeExternalHttpClient = null,
    IServiceProvider? serviceProvider = null,
    TimeProvider? timeProvider = null,
    ILogger<RaidShoutoutService>? logger = null) : IRaidShoutoutService
{
    /// <summary>
    /// Global cooldown enforced between native shoutouts per workspace broadcaster channel (2 minutes).
    /// </summary>
    public static TimeSpan GlobalShoutoutCooldown { get; } = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Per-target cooldown enforced before shouting out the same broadcaster again (60 minutes).
    /// </summary>
    public static TimeSpan TargetShoutoutCooldown { get; } = TimeSpan.FromMinutes(60);

    /// <summary>
    /// Default chat shoutout template used when <see cref="WorkspaceEventSettings.AutoShoutoutMessageTemplate"/> is not configured.
    /// </summary>
    private const string _defaultShoutoutTemplate =
        "Go check out {var targetDisplayName} at {var url}! {if {or {game {1}} {var game}} \"They were last playing {or {game {1}} {var game}}!\"}";

    /// <summary>
    /// Registered platform shoutout providers resolved case-insensitively by <see cref="IRaidShoutoutPlatformProvider.PlatformId"/>.
    /// </summary>
    private readonly IReadOnlyList<IRaidShoutoutPlatformProvider> _providers = providers is not null ? [.. providers.Where(static p => p is not null)] : [];

    /// <summary>
    /// Tag registry used to evaluate customizable chat shoutout templates via the AST evaluator.
    /// </summary>
    private readonly ITagRegistry _tagRegistry = tagRegistry ?? CoreTagRegistryFactory.CreateDefaultRegistry();

    /// <summary>
    /// Optional workspace event settings store providing template and clip trigger preferences.
    /// </summary>
    private readonly IWorkspaceEventSettingsStore? _eventSettingsStore = eventSettingsStore;

    /// <summary>
    /// Optional outbound chat dispatcher for sending evaluated shoutout messages.
    /// </summary>
    private readonly IOutboundChatDispatcher? _outboundChatDispatcher = outboundChatDispatcher;

    /// <summary>
    /// Optional event bus for publishing <see cref="OverlayClipTriggerEvent"/> notifications.
    /// </summary>
    private readonly IEventBus? _eventBus = eventBus;

    /// <summary>
    /// Optional overlay alert dispatcher invoked when a featured clip is selected.
    /// </summary>
    private readonly IOverlayAlertDispatcher? _overlayAlertDispatcher = overlayAlertDispatcher;

    /// <summary>
    /// Optional stream status provider exposed to template tags.
    /// </summary>
    private readonly IStreamStatusProvider? _streamStatusProvider = streamStatusProvider;

    /// <summary>
    /// Optional SSRF-safe external HTTP client exposed to template tags.
    /// </summary>
    private readonly ISafeExternalHttpClient? _safeExternalHttpClient = safeExternalHttpClient;

    /// <summary>
    /// Optional service provider forwarded to <see cref="TagEvaluationContext"/>.
    /// </summary>
    private readonly IServiceProvider? _serviceProvider = serviceProvider;

    /// <summary>
    /// Time provider driving global/target cooldown windows and queue draining.
    /// </summary>
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <summary>
    /// Logger for shoutout execution and rate-limit diagnostics.
    /// </summary>
    private readonly ILogger<RaidShoutoutService> _logger = logger ?? NullLogger<RaidShoutoutService>.Instance;

    /// <summary>
    /// Synchronization lock protecting per-channel cooldown timestamps and FIFO queues.
    /// </summary>
    private readonly Lock _lock = new();

    /// <summary>
    /// Per-(workspace, platform, host broadcaster) rate-limit and FIFO queue states.
    /// </summary>
    private readonly Dictionary<GlobalChannelKey, ChannelQueueState> _channelStates = [];

    /// <summary>
    /// Per-(workspace, platform, host broadcaster, target broadcaster) expiration instants for the 60-minute per-target cooldown.
    /// </summary>
    private readonly Dictionary<TargetCooldownKey, DateTimeOffset> _targetCooldownExpirations = [];

    /// <inheritdoc />
    public ValueTask<RaidShoutoutExecutionResult> ExecuteRaidAutoShoutoutAsync(
        RaidAutoShoutoutRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.PlatformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.FromBroadcasterId);

        string cleanLogin = CleanHandle(request.TargetLogin);
        if (string.IsNullOrWhiteSpace(cleanLogin))
        {
            cleanLogin = CleanHandle(request.TargetDisplayName);
        }

        string displayName = !string.IsNullOrWhiteSpace(request.TargetDisplayName)
            ? request.TargetDisplayName.Trim()
            : cleanLogin;

        return this.ExecuteCombinedShoutoutAsync(
            request.WorkspaceId,
            request.PlatformId,
            request.FromBroadcasterId,
            request.ChannelName,
            targetBroadcasterId: request.ToBroadcasterId,
            targetLoginOrLookup: cleanLogin,
            targetDisplayName: displayName,
            requestedByDisplayName: displayName,
            viewerCount: request.ViewerCount,
            cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask<RaidShoutoutExecutionResult> ExecuteManualShoutoutAsync(
        ManualShoutoutRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.PlatformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.FromBroadcasterId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.TargetLoginOrId);

        string cleanTarget = CleanHandle(request.TargetLoginOrId);
        return this.ExecuteCombinedShoutoutAsync(
            request.WorkspaceId,
            request.PlatformId,
            request.FromBroadcasterId,
            request.ChannelName,
            targetBroadcasterId: null,
            targetLoginOrLookup: cleanTarget,
            targetDisplayName: cleanTarget,
            requestedByDisplayName: request.RequestedByDisplayName ?? cleanTarget,
            viewerCount: null,
            cancellationToken);
    }

    /// <inheritdoc />
    public async ValueTask<int> ProcessQueuedShoutoutsAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        List<GlobalChannelKey> channelKeys;
        lock (this._lock)
        {
            channelKeys = [.. this._channelStates.Keys];
        }

        int totalSent = 0;

        foreach (GlobalChannelKey channelKey in channelKeys)
        {
            cancellationToken.ThrowIfCancellationRequested();

            IRaidShoutoutPlatformProvider? provider = this.ResolveProvider(channelKey.PlatformId);
            if (provider is null)
            {
                continue;
            }

            while (!cancellationToken.IsCancellationRequested)
            {
                QueuedShoutoutItem? nextItem = null;
                DateTimeOffset now = this._timeProvider.GetUtcNow();

                lock (this._lock)
                {
                    if (!this._channelStates.TryGetValue(channelKey, out ChannelQueueState? state)
                        || state.IsDraining
                        || state.Queue.Count == 0
                        || state.NextGlobalEligibleUtc > now)
                    {
                        break;
                    }

                    while (state.Queue.Count > 0)
                    {
                        QueuedShoutoutItem candidate = state.Queue.First!.Value;
                        state.Queue.RemoveFirst();
                        _ = state.QueuedTargetIds.Remove(candidate.ToBroadcasterId);

                        if (this.IsTargetOnCooldownLocked(channelKey, candidate.ToBroadcasterId, now))
                        {
                            continue;
                        }

                        nextItem = candidate;
                        state.IsDraining = true;
                        break;
                    }
                }

                if (nextItem is null)
                {
                    break;
                }

                ShoutoutSendResult sendResult;
                try
                {
                    sendResult = await provider
                        .SendNativeShoutoutAsync(
                            nextItem.WorkspaceId,
                            nextItem.FromBroadcasterId,
                            nextItem.ToBroadcasterId,
                            cancellationToken)
                        .ConfigureAwait(false);
                }
                catch
                {
                    lock (this._lock)
                    {
                        if (this._channelStates.TryGetValue(channelKey, out ChannelQueueState? state))
                        {
                            state.IsDraining = false;
                        }
                    }

                    throw;
                }

                DateTimeOffset completedAt = this._timeProvider.GetUtcNow();
                bool continueLoop = false;

                lock (this._lock)
                {
                    if (this._channelStates.TryGetValue(channelKey, out ChannelQueueState? state))
                    {
                        state.IsDraining = false;

                        if (sendResult.Succeeded)
                        {
                            state.NextGlobalEligibleUtc = completedAt + GlobalShoutoutCooldown;
                            this.SetTargetCooldownLocked(channelKey, nextItem.ToBroadcasterId, completedAt);
                            totalSent++;
                        }
                        else if (sendResult.IsRateLimited)
                        {
                            int retrySeconds = sendResult.RetryAfterSeconds is > 0
                                ? sendResult.RetryAfterSeconds.Value
                                : (int)GlobalShoutoutCooldown.TotalSeconds;
                            state.NextGlobalEligibleUtc = completedAt + TimeSpan.FromSeconds(retrySeconds);
                            EnqueueFrontIfMissingLocked(state, nextItem);
                        }
                        else
                        {
                            continueLoop = state.Queue.Count > 0 && state.NextGlobalEligibleUtc <= completedAt;
                        }
                    }
                }

                if (!continueLoop)
                {
                    break;
                }
            }
        }

        return totalSent;
    }

    /// <inheritdoc />
    public int GetQueuedCount(Guid workspaceId, string platformId, string fromBroadcasterId)
    {
        if (string.IsNullOrWhiteSpace(platformId) || string.IsNullOrWhiteSpace(fromBroadcasterId))
        {
            return 0;
        }

        GlobalChannelKey key = new(workspaceId, NormalizeKey(platformId), fromBroadcasterId.Trim());
        lock (this._lock)
        {
            return this._channelStates.TryGetValue(key, out ChannelQueueState? state)
                ? state.Queue.Count
                : 0;
        }
    }

    /// <summary>
    /// Executes all three shoutout actions (chat template, native shoutout/queue, and clip overlay trigger).
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Failures in one shoutout action (for example, clip lookup or overlay dispatch) must not prevent remaining shoutout actions.")]
    private async ValueTask<RaidShoutoutExecutionResult> ExecuteCombinedShoutoutAsync(
        Guid workspaceId,
        string platformId,
        string fromBroadcasterId,
        string channelName,
        string? targetBroadcasterId,
        string targetLoginOrLookup,
        string targetDisplayName,
        string requestedByDisplayName,
        int? viewerCount,
        CancellationToken cancellationToken)
    {
        WorkspaceEventSettings settings = this._eventSettingsStore is not null
            ? await this._eventSettingsStore.GetAsync(workspaceId, cancellationToken).ConfigureAwait(false)
            : new WorkspaceEventSettings { WorkspaceId = workspaceId };

        IRaidShoutoutPlatformProvider? provider = this.ResolveProvider(platformId);
        PlatformChannelSummary? summary = null;
        if (provider is not null && !string.IsNullOrWhiteSpace(targetLoginOrLookup))
        {
            try
            {
                summary = await provider
                    .GetChannelSummaryAsync(workspaceId, targetLoginOrLookup, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                LogChannelSummaryFailed(this._logger, workspaceId, targetLoginOrLookup, ex);
            }
        }

        string resolvedTargetId = !string.IsNullOrWhiteSpace(summary?.BroadcasterId)
            ? summary.BroadcasterId.Trim()
            : !string.IsNullOrWhiteSpace(targetBroadcasterId)
                ? targetBroadcasterId.Trim()
                : string.Empty;
        string resolvedTargetLogin = !string.IsNullOrWhiteSpace(summary?.BroadcasterLogin)
            ? summary.BroadcasterLogin.Trim()
            : targetLoginOrLookup;
        string resolvedDisplayName = !string.IsNullOrWhiteSpace(summary?.BroadcasterDisplayName)
            ? summary.BroadcasterDisplayName.Trim()
            : !string.IsNullOrWhiteSpace(targetDisplayName)
                ? targetDisplayName
                : resolvedTargetLogin;

        // Action (a): Evaluate and dispatch chat shoutout template.
        (bool chatDispatched, string? renderedMessage) = await this.EvaluateAndDispatchChatShoutoutAsync(
            workspaceId,
            platformId,
            fromBroadcasterId,
            channelName,
            resolvedTargetId,
            resolvedTargetLogin,
            resolvedDisplayName,
            summary?.GameName,
            requestedByDisplayName,
            viewerCount,
            settings.AutoShoutoutMessageTemplate,
            cancellationToken).ConfigureAwait(false);

        // Action (b): Send or queue native shoutout honoring 2m global / 60m per-target cooldowns.
        (NativeShoutoutOutcome nativeOutcome, string? nativeError) = await this.SendOrQueueNativeShoutoutAsync(
            workspaceId,
            platformId,
            fromBroadcasterId.Trim(),
            resolvedTargetId,
            provider,
            cancellationToken).ConfigureAwait(false);

        // Action (c): Optionally fetch random recent clip, publish OverlayClipTriggerEvent, and notify IOverlayAlertDispatcher.
        (bool clipTriggered, PlatformClipInfo? clip) = await this.TryTriggerClipOverlayAsync(
            workspaceId,
            platformId,
            fromBroadcasterId.Trim(),
            resolvedTargetId,
            resolvedTargetLogin,
            resolvedDisplayName,
            settings.TriggerClipOnRaidShoutout,
            provider,
            cancellationToken).ConfigureAwait(false);

        return new RaidShoutoutExecutionResult(
            ChatDispatched: chatDispatched,
            RenderedChatMessage: renderedMessage,
            NativeStatus: nativeOutcome,
            ClipTriggered: clipTriggered,
            Clip: clip,
            ErrorMessage: nativeError);
    }

    /// <summary>
    /// Evaluates the configured or default chat shoutout template through the <c>{tag}</c> AST evaluator
    /// and dispatches it via <see cref="IOutboundChatDispatcher"/> when non-empty and not canceled.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Template evaluation failures should be logged without blocking native shoutout or clip triggers.")]
    private async ValueTask<(bool Dispatched, string? Message)> EvaluateAndDispatchChatShoutoutAsync(
        Guid workspaceId,
        string platformId,
        string channelId,
        string channelName,
        string targetId,
        string targetLogin,
        string targetDisplayName,
        string? summaryGameName,
        string requestedByDisplayName,
        int? viewerCount,
        string? customTemplate,
        CancellationToken cancellationToken)
    {
        string targetUrl = BuildTargetChannelUrl(platformId, targetLogin);
        string template = !string.IsNullOrWhiteSpace(customTemplate)
            ? customTemplate
            : _defaultShoutoutTemplate;

        string preparedTemplate = ReplaceFriendlyTokens(
            template,
            targetDisplayName,
            targetLogin,
            targetUrl,
            summaryGameName,
            viewerCount);

        try
        {
            ChatUser sender = new(
                platformId,
                channelId,
                targetLogin,
                requestedByDisplayName);
            ChatChannel channel = new(
                workspaceId,
                platformId,
                channelId,
                string.IsNullOrWhiteSpace(channelName) ? channelId : channelName);
            ChatCommand commandEnvelope = new(
                workspaceId,
                platformId,
                Guid.NewGuid().ToString("N"),
                sender,
                channel,
                $"!so {targetLogin}",
                this._timeProvider.GetUtcNow(),
                "!",
                "so",
                [targetLogin],
                targetLogin);

            string? currentGame = this._streamStatusProvider is not null
                ? await this._streamStatusProvider
                    .GetCurrentGameCategoryAsync(workspaceId, platformId, cancellationToken)
                    .ConfigureAwait(false)
                : null;

            TagEvaluationDependencies dependencies = new()
            {
                StreamStatusProvider = this._streamStatusProvider,
                SafeExternalHttpClient = this._safeExternalHttpClient,
                WorkspaceEventSettingsStore = this._eventSettingsStore,
                TimeProvider = this._timeProvider,
            };

            TagEvaluationContext evalContext = new(
                commandEnvelope,
                this._tagRegistry,
                channelName: channel.ChannelName,
                currentGameCategory: currentGame,
                actorIdentity: ((IChatUser)sender).ToIdentity(),
                serviceProvider: this._serviceProvider,
                dependencies: dependencies,
                timeProvider: this._timeProvider);

            evalContext.SetVariable("targetDisplayName", targetDisplayName);
            evalContext.SetVariable("targetLogin", targetLogin);
            evalContext.SetVariable("targetId", targetId);
            evalContext.SetVariable("url", targetUrl);
            evalContext.SetVariable("targetUrl", targetUrl);
            if (!string.IsNullOrWhiteSpace(summaryGameName))
            {
                evalContext.SetVariable("game", summaryGameName.Trim());
                evalContext.SetVariable("targetGame", summaryGameName.Trim());
            }

            if (viewerCount.HasValue)
            {
                evalContext.SetVariable("viewers", viewerCount.Value.ToString(CultureInfo.InvariantCulture));
            }

            TemplateParseResult parsed = TemplateParser.Parse(preparedTemplate, this._tagRegistry, platformId);
            TagResult result = await TemplateEvaluator
                .EvaluateAsync(parsed.Root, evalContext, cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            if (evalContext.IsCanceled || string.IsNullOrWhiteSpace(result.Value))
            {
                return (false, null);
            }

            string rendered = result.Value.Trim();
            if (this._outboundChatDispatcher is null)
            {
                return (false, rendered);
            }

            await this._outboundChatDispatcher.EnqueueAsync(
                new OutboundChatMessage(
                    workspaceId,
                    platformId,
                    channelId,
                    rendered,
                    OutboundChatPriority.CommandReply,
                    Source: OutboundChatMessageSource.EventAnnouncement),
                cancellationToken).ConfigureAwait(false);

            return (true, rendered);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogChatShoutoutFailed(this._logger, workspaceId, targetLogin, ex);
            return (false, null);
        }
    }

    /// <summary>
    /// Enforces global and per-target cooldowns and sends or queues a native platform shoutout.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Native shoutout errors must be captured in RaidShoutoutExecutionResult without breaking chat or clip actions.")]
    private async ValueTask<(NativeShoutoutOutcome Outcome, string? ErrorMessage)> SendOrQueueNativeShoutoutAsync(
        Guid workspaceId,
        string platformId,
        string fromBroadcasterId,
        string toBroadcasterId,
        IRaidShoutoutPlatformProvider? provider,
        CancellationToken cancellationToken)
    {
        if (provider is null || string.IsNullOrWhiteSpace(toBroadcasterId))
        {
            return (NativeShoutoutOutcome.SkippedUnavailable, null);
        }

        GlobalChannelKey channelKey = new(workspaceId, NormalizeKey(platformId), fromBroadcasterId);
        DateTimeOffset now = this._timeProvider.GetUtcNow();

        lock (this._lock)
        {
            if (this.IsTargetOnCooldownLocked(channelKey, toBroadcasterId, now))
            {
                return (NativeShoutoutOutcome.SkippedTargetCooldown, null);
            }

            ChannelQueueState state = this.GetOrCreateStateLocked(channelKey);
            if (state.QueuedTargetIds.Contains(toBroadcasterId))
            {
                return (NativeShoutoutOutcome.DeduplicatedAlreadyQueued, null);
            }

            if (state.NextGlobalEligibleUtc > now || state.Queue.Count > 0 || state.IsSendingImmediate)
            {
                QueuedShoutoutItem queuedItem = new(workspaceId, platformId, fromBroadcasterId, toBroadcasterId, now);
                _ = state.Queue.AddLast(queuedItem);
                _ = state.QueuedTargetIds.Add(toBroadcasterId);
                return (NativeShoutoutOutcome.QueuedGlobalCooldown, null);
            }

            state.IsSendingImmediate = true;
        }

        ShoutoutSendResult sendResult;
        try
        {
            sendResult = await provider
                .SendNativeShoutoutAsync(workspaceId, fromBroadcasterId, toBroadcasterId, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            lock (this._lock)
            {
                if (this._channelStates.TryGetValue(channelKey, out ChannelQueueState? state))
                {
                    state.IsSendingImmediate = false;
                }
            }

            throw;
        }
        catch (Exception ex)
        {
            lock (this._lock)
            {
                if (this._channelStates.TryGetValue(channelKey, out ChannelQueueState? state))
                {
                    state.IsSendingImmediate = false;
                }
            }

            LogNativeShoutoutFailed(this._logger, workspaceId, toBroadcasterId, ex);
            return (NativeShoutoutOutcome.Failed, ex.Message);
        }

        DateTimeOffset completedAt = this._timeProvider.GetUtcNow();
        lock (this._lock)
        {
            ChannelQueueState state = this.GetOrCreateStateLocked(channelKey);
            state.IsSendingImmediate = false;

            if (sendResult.Succeeded)
            {
                state.NextGlobalEligibleUtc = completedAt + GlobalShoutoutCooldown;
                this.SetTargetCooldownLocked(channelKey, toBroadcasterId, completedAt);
                return (NativeShoutoutOutcome.Sent, null);
            }

            if (sendResult.IsRateLimited)
            {
                int retrySeconds = sendResult.RetryAfterSeconds is > 0
                    ? sendResult.RetryAfterSeconds.Value
                    : (int)GlobalShoutoutCooldown.TotalSeconds;
                state.NextGlobalEligibleUtc = completedAt + TimeSpan.FromSeconds(retrySeconds);

                if (!state.QueuedTargetIds.Contains(toBroadcasterId))
                {
                    _ = state.Queue.AddLast(new QueuedShoutoutItem(workspaceId, platformId, fromBroadcasterId, toBroadcasterId, completedAt));
                    _ = state.QueuedTargetIds.Add(toBroadcasterId);
                }

                return (NativeShoutoutOutcome.RequeuedRateLimited, sendResult.ErrorMessage);
            }

            return (NativeShoutoutOutcome.Failed, sendResult.ErrorMessage);
        }
    }

    /// <summary>
    /// Fetches a random recent clip and publishes <see cref="OverlayClipTriggerEvent"/> plus an optional <see cref="IOverlayAlertDispatcher"/> alert.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Clip lookup and overlay dispatch errors must be isolated and logged.")]
    private async ValueTask<(bool Triggered, PlatformClipInfo? Clip)> TryTriggerClipOverlayAsync(
        Guid workspaceId,
        string platformId,
        string channelId,
        string targetBroadcasterId,
        string targetLogin,
        string targetDisplayName,
        bool triggerClipEnabled,
        IRaidShoutoutPlatformProvider? provider,
        CancellationToken cancellationToken)
    {
        if (!triggerClipEnabled || provider is null || string.IsNullOrWhiteSpace(targetBroadcasterId))
        {
            return (false, null);
        }

        try
        {
            PlatformClipInfo? clip = await provider
                .GetRandomRecentClipAsync(workspaceId, targetBroadcasterId, cancellationToken)
                .ConfigureAwait(false);

            if (clip is null)
            {
                return (false, null);
            }

            if (this._eventBus is not null)
            {
                await this._eventBus.PublishAsync(
                    new OverlayClipTriggerEvent(
                        workspaceId,
                        platformId,
                        channelId,
                        targetBroadcasterId,
                        targetLogin,
                        targetDisplayName,
                        clip.ClipId,
                        clip.Url,
                        clip.EmbedUrl,
                        clip.Title,
                        clip.DurationSeconds,
                        this._timeProvider.GetUtcNow()),
                    cancellationToken).ConfigureAwait(false);
            }

            if (this._overlayAlertDispatcher is not null)
            {
                string mediaUrl = (clip.EmbedUrl ?? clip.Url).AbsoluteUri;
                double duration = clip.DurationSeconds > 0 ? clip.DurationSeconds : 15d;
                string caption = string.IsNullOrWhiteSpace(clip.Title)
                    ? targetDisplayName
                    : $"{targetDisplayName}: {clip.Title}";

                await this._overlayAlertDispatcher
                    .DispatchAlertAsync(
                        workspaceId,
                        mediaUrl,
                        durationSeconds: duration,
                        message: caption,
                        cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }

            return (true, clip);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogClipOverlayFailed(this._logger, workspaceId, targetBroadcasterId, ex);
            return (false, null);
        }
    }

    /// <summary>
    /// Resolves the <see cref="IRaidShoutoutPlatformProvider"/> matching <paramref name="platformId"/> case-insensitively.
    /// </summary>
    private IRaidShoutoutPlatformProvider? ResolveProvider(string platformId)
    {
        foreach (IRaidShoutoutPlatformProvider provider in this._providers)
        {
            if (string.Equals(provider.PlatformId, platformId, StringComparison.OrdinalIgnoreCase))
            {
                return provider;
            }
        }

        return null;
    }

    /// <summary>
    /// Gets or creates the queue state for <paramref name="channelKey"/> while holding <see cref="_lock"/>.
    /// </summary>
    private ChannelQueueState GetOrCreateStateLocked(GlobalChannelKey channelKey)
    {
        if (!this._channelStates.TryGetValue(channelKey, out ChannelQueueState? state))
        {
            state = new ChannelQueueState();
            this._channelStates[channelKey] = state;
        }

        return state;
    }

    /// <summary>
    /// Checks whether the target broadcaster is currently within the 60-minute per-target cooldown while holding <see cref="_lock"/>.
    /// </summary>
    private bool IsTargetOnCooldownLocked(GlobalChannelKey channelKey, string toBroadcasterId, DateTimeOffset now)
    {
        TargetCooldownKey targetKey = new(
            channelKey.WorkspaceId,
            channelKey.PlatformId,
            channelKey.FromBroadcasterId,
            toBroadcasterId.Trim());

        if (!this._targetCooldownExpirations.TryGetValue(targetKey, out DateTimeOffset expiresAt))
        {
            return false;
        }

        if (expiresAt > now)
        {
            return true;
        }

        _ = this._targetCooldownExpirations.Remove(targetKey);
        return false;
    }

    /// <summary>
    /// Records the 60-minute per-target cooldown expiration while holding <see cref="_lock"/>.
    /// </summary>
    private void SetTargetCooldownLocked(GlobalChannelKey channelKey, string toBroadcasterId, DateTimeOffset sentAtUtc)
    {
        TargetCooldownKey targetKey = new(
            channelKey.WorkspaceId,
            channelKey.PlatformId,
            channelKey.FromBroadcasterId,
            toBroadcasterId.Trim());

        this._targetCooldownExpirations[targetKey] = sentAtUtc + TargetShoutoutCooldown;
    }

    /// <summary>
    /// Re-inserts a rate-limited item at the front of the FIFO queue while preserving deduplication.
    /// </summary>
    private static void EnqueueFrontIfMissingLocked(ChannelQueueState state, QueuedShoutoutItem item)
    {
        if (state.QueuedTargetIds.Add(item.ToBroadcasterId))
        {
            _ = state.Queue.AddFirst(item);
        }
    }

    /// <summary>
    /// Substitutes convenience placeholders (<c>{url}</c>, <c>{target_url}</c>, <c>{target_name}</c>, <c>{viewers}</c>)
    /// while preserving all <c>{tag}</c> expressions for AST evaluation.
    /// </summary>
    private static string ReplaceFriendlyTokens(
        string template,
        string targetDisplayName,
        string targetLogin,
        string targetUrl,
        string? summaryGameName,
        int? viewerCount)
    {
        StringBuilder sb = new(template.Length + 32);
        int index = 0;

        while (index < template.Length)
        {
            if (template[index] == '{')
            {
                int close = template.IndexOf('}', index + 1);
                if (close > index + 1)
                {
                    string token = template[(index + 1)..close];
                    if (string.Equals(token, "url", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(token, "target_url", StringComparison.OrdinalIgnoreCase))
                    {
                        _ = sb.Append(targetUrl);
                        index = close + 1;
                        continue;
                    }

                    if (string.Equals(token, "target_name", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(token, "targetDisplayName", StringComparison.OrdinalIgnoreCase))
                    {
                        _ = sb.Append(targetDisplayName);
                        index = close + 1;
                        continue;
                    }

                    if (string.Equals(token, "target_login", StringComparison.OrdinalIgnoreCase))
                    {
                        _ = sb.Append(targetLogin);
                        index = close + 1;
                        continue;
                    }

                    if (string.Equals(token, "viewers", StringComparison.OrdinalIgnoreCase) && viewerCount.HasValue)
                    {
                        _ = sb.Append(viewerCount.Value.ToString(CultureInfo.InvariantCulture));
                        index = close + 1;
                        continue;
                    }

                    if (string.Equals(token, "target_game", StringComparison.OrdinalIgnoreCase)
                        && !string.IsNullOrWhiteSpace(summaryGameName))
                    {
                        _ = sb.Append(summaryGameName.Trim());
                        index = close + 1;
                        continue;
                    }
                }
            }

            _ = sb.Append(template[index]);
            index++;
        }

        return sb.ToString();
    }

    /// <summary>
    /// Builds the public channel URL for the target broadcaster on the origin platform.
    /// </summary>
    private static string BuildTargetChannelUrl(string platformId, string targetLogin)
    {
        string normalizedLogin = CleanHandle(targetLogin);
        if (string.IsNullOrWhiteSpace(normalizedLogin))
        {
            return string.Empty;
        }

        string normalizedPlatform = NormalizeKey(platformId);
        return normalizedPlatform switch
        {
            "twitch" => $"https://twitch.tv/{normalizedLogin}",
            "kick" => $"https://kick.com/{normalizedLogin}",
            "youtube" => $"https://youtube.com/@{normalizedLogin}",
            _ => $"https://twitch.tv/{normalizedLogin}",
        };
    }

    /// <summary>
    /// Strips leading <c>@</c> prefixes and whitespace from a handle.
    /// </summary>
    private static string CleanHandle(string? rawHandle) =>
        string.IsNullOrWhiteSpace(rawHandle) ? string.Empty : rawHandle.Trim().TrimStart('@');

    /// <summary>
    /// Normalizes a platform identifier key to lowercase invariant.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform identifiers to lowercase invariant.")]
    private static string NormalizeKey(string value) => value.Trim().ToLowerInvariant();

    /// <summary>
    /// Logs a warning when retrieving target channel summary metadata fails.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to fetch channel summary for shoutout target '{Target}' in workspace {WorkspaceId}.")]
    private static partial void LogChannelSummaryFailed(ILogger logger, Guid workspaceId, string target, Exception exception);

    /// <summary>
    /// Logs a warning when evaluating or dispatching the chat shoutout template fails.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to evaluate or dispatch chat shoutout for '{Target}' in workspace {WorkspaceId}.")]
    private static partial void LogChatShoutoutFailed(ILogger logger, Guid workspaceId, string target, Exception exception);

    /// <summary>
    /// Logs a warning when sending a native platform shoutout throws an unexpected exception.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Native shoutout dispatch failed for target broadcaster '{TargetId}' in workspace {WorkspaceId}.")]
    private static partial void LogNativeShoutoutFailed(ILogger logger, Guid workspaceId, string targetId, Exception exception);

    /// <summary>
    /// Logs a warning when fetching or dispatching a shoutout clip overlay fails.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Clip overlay trigger failed for target broadcaster '{TargetId}' in workspace {WorkspaceId}.")]
    private static partial void LogClipOverlayFailed(ILogger logger, Guid workspaceId, string targetId, Exception exception);

    /// <summary>
    /// Composite key isolating global 2-minute shoutout cooldowns and FIFO queues by workspace, platform, and host broadcaster.
    /// </summary>
    /// <param name="WorkspaceId">The workspace identifier.</param>
    /// <param name="PlatformId">The normalized platform identifier.</param>
    /// <param name="FromBroadcasterId">The host broadcaster identifier.</param>
    private readonly record struct GlobalChannelKey(
        Guid WorkspaceId,
        string PlatformId,
        string FromBroadcasterId) : IEquatable<GlobalChannelKey>
    {
        /// <inheritdoc />
        public bool Equals(GlobalChannelKey other) =>
            this.WorkspaceId == other.WorkspaceId
            && string.Equals(this.PlatformId, other.PlatformId, StringComparison.OrdinalIgnoreCase)
            && string.Equals(this.FromBroadcasterId, other.FromBroadcasterId, StringComparison.OrdinalIgnoreCase);

        /// <inheritdoc />
        public override int GetHashCode() =>
            HashCode.Combine(
                this.WorkspaceId,
                StringComparer.OrdinalIgnoreCase.GetHashCode(this.PlatformId),
                StringComparer.OrdinalIgnoreCase.GetHashCode(this.FromBroadcasterId));
    }

    /// <summary>
    /// Composite key isolating 60-minute per-target cooldowns.
    /// </summary>
    /// <param name="WorkspaceId">The workspace identifier.</param>
    /// <param name="PlatformId">The normalized platform identifier.</param>
    /// <param name="FromBroadcasterId">The host broadcaster identifier.</param>
    /// <param name="ToBroadcasterId">The target broadcaster identifier.</param>
    private readonly record struct TargetCooldownKey(
        Guid WorkspaceId,
        string PlatformId,
        string FromBroadcasterId,
        string ToBroadcasterId) : IEquatable<TargetCooldownKey>
    {
        /// <inheritdoc />
        public bool Equals(TargetCooldownKey other) =>
            this.WorkspaceId == other.WorkspaceId
            && string.Equals(this.PlatformId, other.PlatformId, StringComparison.OrdinalIgnoreCase)
            && string.Equals(this.FromBroadcasterId, other.FromBroadcasterId, StringComparison.OrdinalIgnoreCase)
            && string.Equals(this.ToBroadcasterId, other.ToBroadcasterId, StringComparison.OrdinalIgnoreCase);

        /// <inheritdoc />
        public override int GetHashCode() =>
            HashCode.Combine(
                this.WorkspaceId,
                StringComparer.OrdinalIgnoreCase.GetHashCode(this.PlatformId),
                StringComparer.OrdinalIgnoreCase.GetHashCode(this.FromBroadcasterId),
                StringComparer.OrdinalIgnoreCase.GetHashCode(this.ToBroadcasterId));
    }

    /// <summary>
    /// Represents a queued native shoutout waiting for the 2-minute global window.
    /// </summary>
    /// <param name="WorkspaceId">The workspace identifier.</param>
    /// <param name="PlatformId">The platform identifier.</param>
    /// <param name="FromBroadcasterId">The host broadcaster identifier.</param>
    /// <param name="ToBroadcasterId">The target broadcaster identifier.</param>
    /// <param name="QueuedAtUtc">The UTC timestamp when queued.</param>
    private sealed record QueuedShoutoutItem(
        Guid WorkspaceId,
        string PlatformId,
        string FromBroadcasterId,
        string ToBroadcasterId,
        DateTimeOffset QueuedAtUtc);

    /// <summary>
    /// Mutable FIFO queue and global cooldown state for a workspace host channel.
    /// </summary>
    private sealed class ChannelQueueState
    {
        /// <summary>Gets or sets the UTC timestamp when the next native shoutout may fire.</summary>
        public DateTimeOffset NextGlobalEligibleUtc { get; set; } = DateTimeOffset.MinValue;

        /// <summary>Gets or sets a value indicating whether an immediate send is in flight.</summary>
        public bool IsSendingImmediate { get; set; }

        /// <summary>Gets or sets a value indicating whether a queue drain is in flight.</summary>
        public bool IsDraining { get; set; }

        /// <summary>Gets the ordered FIFO queue of pending native shoutout targets.</summary>
        public LinkedList<QueuedShoutoutItem> Queue { get; } = [];

        /// <summary>Gets the deduplication set of target broadcaster IDs currently queued.</summary>
        public HashSet<string> QueuedTargetIds { get; } = new(StringComparer.OrdinalIgnoreCase);
    }
}
