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
using StreamActions.Core.Actions;
using StreamActions.Core.Commands;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Events;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Moderation;
using StreamActions.Core.Timers;

namespace StreamActions.Core.Messaging;

/// <summary>
/// Processes inbound chat messages through <see cref="IModerationService"/> before updating timer/session tracking,
/// auto-ending lurk state, evaluating keyword listeners, or parsing and dispatching chat commands.
/// </summary>
public sealed class ChatMessagePipeline : IChatMessagePipeline, IInboundChatMessageIngress
{
    /// <summary>
    /// Automated chat moderation service evaluated first for every inbound message.
    /// </summary>
    private readonly IModerationService _moderationService;

    /// <summary>
    /// Optional command dispatcher invoked only when moderation allows the message and a command is parsed.
    /// </summary>
    private readonly ICommandDispatcher? _commandDispatcher;

    /// <summary>
    /// Optional keyword listener service evaluated for allowed non-command chat messages.
    /// </summary>
    private readonly IKeywordListenerService? _keywordListenerService;

    /// <summary>
    /// Optional smart timer service tracking allowed chat lines per workspace.
    /// </summary>
    private readonly ISmartTimerService? _smartTimerService;

    /// <summary>
    /// Optional stream session tracker used for first-chat walk-on detection and lurk tracking.
    /// </summary>
    private readonly IStreamSessionTracker? _sessionTracker;

    /// <summary>
    /// Optional Action Block trigger dispatcher for <see cref="BuiltInTriggerIds.FirstChatOfStream"/> and <see cref="BuiltInTriggerIds.ViewerReturnFromLurk"/>.
    /// </summary>
    private readonly IActionBlockTriggerDispatcher? _triggerDispatcher;

    /// <summary>
    /// Optional outbound chat dispatcher for sending welcome-back messages when lurk automatically ends.
    /// </summary>
    private readonly IOutboundChatDispatcher? _outboundDispatcher;

    /// <summary>
    /// Optional workspace event settings store for lurk templates and mention suppression.
    /// </summary>
    private readonly IWorkspaceEventSettingsStore? _eventSettingsStore;

    /// <summary>
    /// Optional localizer for localized welcome-back responses.
    /// </summary>
    private readonly IStreamActionsLocalizer? _localizer;

    /// <summary>
    /// Optional tag registry for evaluating custom welcome-back templates.
    /// </summary>
    private readonly ITagRegistry? _tagRegistry;

    /// <summary>
    /// Time provider used during welcome-back template evaluation.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Optional viewer profile service observing chat activity and accruing chat XP.
    /// </summary>
    private readonly IViewerProfileService? _viewerProfileService;

    /// <summary>
    /// Ordered bare chat message interceptors evaluated after moderation.
    /// </summary>
    private readonly IReadOnlyList<IBareChatMessageInterceptor> _bareChatInterceptors;

    /// <summary>
    /// Optional active node topology for source-to-sink forwarding.
    /// </summary>
    private readonly INodeTopology? _nodeTopology;

    /// <summary>
    /// Optional event bus used on <see cref="NodeMode.Source"/> nodes to forward inbound messages to owning sink shards.
    /// </summary>
    private readonly IEventBus? _eventBus;

    /// <summary>
    /// Initializes a new instance of the <see cref="ChatMessagePipeline"/> class.
    /// </summary>
    /// <param name="moderationService">The moderation service.</param>
    /// <param name="commandDispatcher">Optional command dispatcher.</param>
    /// <param name="keywordListenerService">Optional keyword listener service.</param>
    /// <param name="smartTimerService">Optional smart timer service.</param>
    /// <param name="sessionTracker">Optional stream session tracker.</param>
    /// <param name="triggerDispatcher">Optional Action Block trigger dispatcher.</param>
    /// <param name="outboundDispatcher">Optional outbound chat dispatcher.</param>
    /// <param name="eventSettingsStore">Optional workspace event settings store.</param>
    /// <param name="localizer">Optional localizer.</param>
    /// <param name="tagRegistry">Optional tag registry.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="viewerProfileService">Optional viewer profile service.</param>
    /// <param name="bareChatInterceptors">Optional bare chat message interceptors.</param>
    /// <param name="nodeTopology">Optional node topology for distributed source/sink routing.</param>
    /// <param name="eventBus">Optional event bus for distributed source/sink forwarding.</param>
    [ActivatorUtilitiesConstructor]
    public ChatMessagePipeline(
        IModerationService moderationService,
        ICommandDispatcher? commandDispatcher = null,
        IKeywordListenerService? keywordListenerService = null,
        ISmartTimerService? smartTimerService = null,
        IStreamSessionTracker? sessionTracker = null,
        IActionBlockTriggerDispatcher? triggerDispatcher = null,
        IOutboundChatDispatcher? outboundDispatcher = null,
        IWorkspaceEventSettingsStore? eventSettingsStore = null,
        IStreamActionsLocalizer? localizer = null,
        ITagRegistry? tagRegistry = null,
        TimeProvider? timeProvider = null,
        IViewerProfileService? viewerProfileService = null,
        IEnumerable<IBareChatMessageInterceptor>? bareChatInterceptors = null,
        INodeTopology? nodeTopology = null,
        IEventBus? eventBus = null)
    {
        ArgumentNullException.ThrowIfNull(moderationService);
        this._moderationService = moderationService;
        this._commandDispatcher = commandDispatcher;
        this._keywordListenerService = keywordListenerService;
        this._smartTimerService = smartTimerService;
        this._sessionTracker = sessionTracker;
        this._triggerDispatcher = triggerDispatcher;
        this._outboundDispatcher = outboundDispatcher;
        this._eventSettingsStore = eventSettingsStore;
        this._localizer = localizer;
        this._tagRegistry = tagRegistry;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._viewerProfileService = viewerProfileService;
        this._bareChatInterceptors = bareChatInterceptors is null
            ? []
            : [.. bareChatInterceptors.Where(static i => i is not null).OrderBy(static i => i.Order)];
        this._nodeTopology = nodeTopology;
        this._eventBus = eventBus;
    }

    /// <inheritdoc />
    public async ValueTask ProcessInboundMessageAsync(
        IChatMessage message,
        string? currentGame = null,
        string? currentTitle = null,
        CancellationToken cancellationToken = default) =>
        _ = await this.ProcessChatMessageAsync(message, currentGame, currentTitle, cancellationToken)
            .ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<ChatMessagePipelineResult> ProcessChatMessageAsync(
        IChatMessage message,
        string? currentGame = null,
        string? currentTitle = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (this._nodeTopology?.Mode == NodeMode.Source && this._eventBus is not null)
        {
            ClusterInboundChatMessageEvent clusterEvent = new(
                WorkspaceId: message.WorkspaceId,
                PlatformId: message.PlatformId,
                MessageId: message.MessageId,
                SenderUserId: message.Sender.PlatformUserId,
                SenderUsername: message.Sender.Username,
                SenderDisplayName: message.Sender.DisplayName,
                SenderRoles: ExtractSenderRoles(message.Sender.Designations),
                ChannelId: message.Channel.ChannelId,
                ChannelName: message.Channel.ChannelName,
                RawText: message.RawText,
                ReceivedAtUtc: message.ReceivedAtUtc,
                ReplyToMessageId: message.ReplyToMessageId,
                IsAction: message.IsAction,
                IsFirstMessage: message.IsFirstMessage,
                Metadata: message.Metadata.Count > 0 ? message.Metadata : null,
                OriginInstanceId: this._nodeTopology.InstanceId);

            await this._eventBus.PublishAsync(clusterEvent, cancellationToken).ConfigureAwait(false);
            return new ChatMessagePipelineResult(
                new ModerationResult { IsAllowed = true, RecommendedAction = ModerationActionType.None },
                CommandDispatch: null);
        }

        ModerationResult moderation = await this._moderationService
            .EvaluateAndEnforceMessageAsync(
                message,
                currentGame,
                currentTitle,
                isSuspiciousUser: false,
                cancellationToken)
            .ConfigureAwait(false);

        if (!moderation.IsAllowed)
        {
            return new ChatMessagePipelineResult(moderation, CommandDispatch: null);
        }

        if (this._viewerProfileService is not null && !string.IsNullOrWhiteSpace(message.Sender.PlatformUserId))
        {
            await this._viewerProfileService
                .ObserveChatMessageAsync(
                    message.WorkspaceId,
                    message.PlatformId,
                    message.Sender.PlatformUserId,
                    message.Sender.Username,
                    message.Sender.DisplayName,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        this._smartTimerService?.RecordChatLine(message.WorkspaceId);

        bool isCommand = CommandMessageParser.TryParseChatCommand(message, out IChatCommand? command);
        string userId = !string.IsNullOrWhiteSpace(message.Sender.PlatformUserId)
            ? message.Sender.PlatformUserId
            : message.Sender.Username;

        bool triggeredFirstChat = await this.TryDispatchFirstChatOfStreamAsync(message, userId, cancellationToken)
            .ConfigureAwait(false);

        bool skipAutoUnlurk = isCommand
            && command is not null
            && (LurkResponseHelper.IsLurkCommand(command)
                || (this._commandDispatcher is not null && LurkResponseHelper.IsUnlurkCommand(command)));

        bool autoEndedLurk = false;
        if (!skipAutoUnlurk)
        {
            autoEndedLurk = await this.TryAutoEndLurkAsync(message, userId, cancellationToken).ConfigureAwait(false);
        }

        if (isCommand && command is not null)
        {
            if (await this.TryRunBareChatInterceptorsAsync(message, isCommandMessage: true, cancellationToken).ConfigureAwait(false))
            {
                return new ChatMessagePipelineResult(
                    moderation,
                    CommandDispatch: null,
                    KeywordEvaluation: null,
                    TriggeredFirstChatOfStream: triggeredFirstChat,
                    AutoEndedLurk: autoEndedLurk,
                    ConsumedByInterceptor: true);
            }

            CommandDispatchResult? dispatchResult = this._commandDispatcher is not null
                ? await this._commandDispatcher.DispatchAsync(command, cancellationToken).ConfigureAwait(false)
                : null;

            return new ChatMessagePipelineResult(
                moderation,
                dispatchResult,
                KeywordEvaluation: null,
                TriggeredFirstChatOfStream: triggeredFirstChat,
                AutoEndedLurk: autoEndedLurk);
        }

        if (await this.TryRunBareChatInterceptorsAsync(message, isCommandMessage: false, cancellationToken).ConfigureAwait(false))
        {
            return new ChatMessagePipelineResult(
                moderation,
                CommandDispatch: null,
                KeywordEvaluation: null,
                TriggeredFirstChatOfStream: triggeredFirstChat,
                AutoEndedLurk: autoEndedLurk,
                ConsumedByInterceptor: true);
        }

        KeywordEvaluationResult? keywordEvaluation = this._keywordListenerService is not null
            ? await this._keywordListenerService
                .EvaluateMessageAsync(message, currentGame, cancellationToken)
                .ConfigureAwait(false)
            : null;

        return new ChatMessagePipelineResult(
            moderation,
            CommandDispatch: null,
            KeywordEvaluation: keywordEvaluation,
            TriggeredFirstChatOfStream: triggeredFirstChat,
            AutoEndedLurk: autoEndedLurk);
    }

    /// <summary>
    /// Executes ordered <see cref="IBareChatMessageInterceptor"/> instances applicable to <paramref name="isCommandMessage"/>.
    /// </summary>
    /// <param name="message">The moderated inbound chat message.</param>
    /// <param name="isCommandMessage">Whether the message was parsed as a chat command.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if an interceptor consumed the message; otherwise, <see langword="false"/>.</returns>
    private async ValueTask<bool> TryRunBareChatInterceptorsAsync(
        IChatMessage message,
        bool isCommandMessage,
        CancellationToken cancellationToken)
    {
        if (this._bareChatInterceptors.Count == 0)
        {
            return false;
        }

        foreach (IBareChatMessageInterceptor interceptor in this._bareChatInterceptors)
        {
            if (isCommandMessage && !interceptor.ReceiveCommandMessages)
            {
                continue;
            }

            if (await interceptor.TryInterceptAsync(message, cancellationToken).ConfigureAwait(false))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Records the viewer's chat message for walk-on tracking and fires <see cref="BuiltInTriggerIds.FirstChatOfStream"/> on their first message of the live stream.
    /// </summary>
    /// <param name="message">The allowed inbound chat message.</param>
    /// <param name="userId">The resolved platform user identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if this message was the viewer's first chat of the active live stream; otherwise, <see langword="false"/>.</returns>
    private async ValueTask<bool> TryDispatchFirstChatOfStreamAsync(
        IChatMessage message,
        string userId,
        CancellationToken cancellationToken)
    {
        if (this._sessionTracker is null
            || !this._sessionTracker.TryRecordFirstChatOfStream(message.WorkspaceId, message.PlatformId, userId))
        {
            return false;
        }

        if (this._triggerDispatcher is not null)
        {
            Dictionary<string, string> payload = new(StringComparer.OrdinalIgnoreCase)
            {
                ["senderLogin"] = message.Sender.Username,
                ["senderDisplayName"] = message.Sender.DisplayName,
                ["platformId"] = message.PlatformId,
                ["message"] = message.RawText,
            };

            ActionBlockTriggerEvent triggerEvent = new(
                message.WorkspaceId,
                BuiltInTriggerIds.FirstChatOfStream,
                message.PlatformId,
                message.Channel.ChannelId,
                message.Channel.ChannelName,
                message.Sender.ToIdentity(),
                message,
                payload,
                MessageText: message.RawText);

            _ = await this._triggerDispatcher.DispatchEventTriggerAsync(triggerEvent, cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>
    /// Automatically ends an active lurk state when a lurking viewer sends a non-<c>!lurk</c> chat message,
    /// dispatching <see cref="BuiltInTriggerIds.ViewerReturnFromLurk"/> and a welcome-back chat reply.
    /// </summary>
    /// <param name="message">The allowed inbound chat message.</param>
    /// <param name="userId">The resolved platform user identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if an active lurk state was ended; otherwise, <see langword="false"/>.</returns>
    private async ValueTask<bool> TryAutoEndLurkAsync(
        IChatMessage message,
        string userId,
        CancellationToken cancellationToken)
    {
        if (this._sessionTracker is null
            || !this._sessionTracker.TryEndLurk(message.WorkspaceId, message.PlatformId, userId, out TimeSpan lurkDuration))
        {
            return false;
        }

        await LurkResponseHelper.DispatchReturnFromLurkTriggerAsync(
            this._triggerDispatcher,
            message,
            lurkDuration,
            cancellationToken).ConfigureAwait(false);

        if (this._outboundDispatcher is not null)
        {
            WorkspaceEventSettings? settings = await LurkResponseHelper
                .GetSettingsAsync(this._eventSettingsStore, message.WorkspaceId, cancellationToken)
                .ConfigureAwait(false);

            string welcomeBack = await LurkResponseHelper.FormatUnlurkMessageAsync(
                message,
                lurkDuration,
                settings,
                this._localizer,
                this._tagRegistry,
                this._timeProvider,
                cancellationToken).ConfigureAwait(false);

            if (!string.IsNullOrWhiteSpace(welcomeBack))
            {
                OutboundChatMessage outbound = new(
                    message.WorkspaceId,
                    message.PlatformId,
                    message.Channel.ChannelId,
                    welcomeBack,
                    OutboundChatPriority.EventAnnouncement,
                    OutboundTargetScope.OriginPlatform,
                    DuplicateMessagePolicy.PlatformDefault);

                await this._outboundDispatcher.EnqueueAsync(outbound, cancellationToken).ConfigureAwait(false);
            }
        }

        return true;
    }

    /// <summary>
    /// Converts <see cref="PlatformUserDesignations"/> flags into serialized role strings for cluster envelopes.
    /// </summary>
    /// <param name="designations">The user's platform role designations.</param>
    /// <returns>The list of active role names.</returns>
    private static List<string> ExtractSenderRoles(PlatformUserDesignations designations)
    {
        if (designations == PlatformUserDesignations.None)
        {
            return [];
        }

        List<string> roles = [];
        foreach (PlatformUserDesignations flag in Enum.GetValues<PlatformUserDesignations>())
        {
            if (flag != PlatformUserDesignations.None && designations.HasFlag(flag))
            {
                roles.Add(flag.ToString());
            }
        }

        return roles;
    }
}
