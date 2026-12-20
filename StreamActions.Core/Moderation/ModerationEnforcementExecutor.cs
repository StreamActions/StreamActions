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
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Moderation;

/// <summary>
/// Executes resolved <see cref="ModerationActionType"/> punishments and <see cref="WarningDeliveryMode"/> notifications against <see cref="IChatPlatform"/> and <see cref="IOutboundChatDispatcher"/>.
/// </summary>
public sealed partial class ModerationEnforcementExecutor
{
    /// <summary>
    /// Maximum character length permitted for platform moderation warning reasons.
    /// </summary>
    private const int _maxWarningLength = 500;

    /// <summary>
    /// Default timeout duration in seconds when a timeout action omits an explicit duration.
    /// </summary>
    private const int _defaultTimeoutSeconds = 60;

    /// <summary>
    /// Outbound chat dispatcher used to deliver chat-based moderation warnings.
    /// </summary>
    private readonly IOutboundChatDispatcher _outboundChatDispatcher;

    /// <summary>
    /// Logger used for non-fatal native warning failures.
    /// </summary>
    private readonly ILogger<ModerationEnforcementExecutor> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="ModerationEnforcementExecutor"/> class.
    /// </summary>
    /// <param name="outboundChatDispatcher">The outbound chat dispatcher for chat warning delivery and fallback.</param>
    /// <param name="logger">Optional logger instance.</param>
    public ModerationEnforcementExecutor(
        IOutboundChatDispatcher outboundChatDispatcher,
        ILogger<ModerationEnforcementExecutor>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(outboundChatDispatcher);
        this._outboundChatDispatcher = outboundChatDispatcher;
        this._logger = logger ?? NullLogger<ModerationEnforcementExecutor>.Instance;
    }

    /// <summary>
    /// Executes the specified moderation action and warning delivery mode for an offending inbound chat message.
    /// </summary>
    /// <param name="platform">The chat platform on which the message arrived.</param>
    /// <param name="message">The offending inbound chat message.</param>
    /// <param name="actionType">The moderation action to execute.</param>
    /// <param name="timeoutDurationSeconds">Optional timeout duration in seconds for <see cref="ModerationActionType.Timeout"/>.</param>
    /// <param name="warningDeliveryMode">The warning delivery mode to apply.</param>
    /// <param name="sendWarning">Whether a warning should be sent.</param>
    /// <param name="warningMessage">Optional custom warning text; falls back to <paramref name="reason"/> when blank.</param>
    /// <param name="reason">Optional moderation reason passed to timeout/ban APIs or used as fallback warning text.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ModerationEnforcementResult"/> summarizing what actions and warning channels ran.</returns>
    public async ValueTask<ModerationEnforcementResult> ExecuteAsync(
        IChatPlatform platform,
        IChatMessage message,
        ModerationActionType actionType,
        int? timeoutDurationSeconds,
        WarningDeliveryMode warningDeliveryMode,
        bool sendWarning,
        string? warningMessage,
        string? reason,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(platform);
        ArgumentNullException.ThrowIfNull(message);

        if (actionType == ModerationActionType.None)
        {
            return new();
        }

        string? clampedReason = string.IsNullOrWhiteSpace(reason) ? null : ClampText(reason);
        bool actionExecuted = true;

        switch (actionType)
        {
            case ModerationActionType.WarnOnly:
                break;

            case ModerationActionType.DeleteOnly:
            case ModerationActionType.DeleteAndWarn:
                await platform.DeleteMessageAsync(
                    message.WorkspaceId,
                    message.Channel.ChannelId,
                    message.MessageId,
                    cancellationToken).ConfigureAwait(false);
                break;

            case ModerationActionType.Timeout:
                int seconds = Math.Max(1, timeoutDurationSeconds ?? _defaultTimeoutSeconds);
                await platform.TimeoutUserAsync(
                    message.WorkspaceId,
                    message.Channel.ChannelId,
                    message.Sender.PlatformUserId,
                    TimeSpan.FromSeconds(seconds),
                    clampedReason,
                    cancellationToken).ConfigureAwait(false);
                break;

            case ModerationActionType.PermanentBan:
                await platform.BanUserAsync(
                    message.WorkspaceId,
                    message.Channel.ChannelId,
                    message.Sender.PlatformUserId,
                    clampedReason,
                    cancellationToken).ConfigureAwait(false);
                break;
            case ModerationActionType.None:
                break;
            default:
                actionExecuted = false;
                break;
        }

        if (!sendWarning
            || actionType == ModerationActionType.DeleteOnly
            || warningDeliveryMode == WarningDeliveryMode.Silent)
        {
            return new()
            {
                ActionExecuted = actionExecuted,
            };
        }

        string? rawWarningText = !string.IsNullOrWhiteSpace(warningMessage)
            ? warningMessage
            : reason;

        if (string.IsNullOrWhiteSpace(rawWarningText))
        {
            return new()
            {
                ActionExecuted = actionExecuted,
            };
        }

        string clampedWarning = ClampText(rawWarningText);
        (bool nativeAttempted, bool nativeSucceeded, bool chatDispatched) = await this.DeliverWarningAsync(
            platform,
            message,
            warningDeliveryMode,
            clampedWarning,
            cancellationToken).ConfigureAwait(false);

        return new()
        {
            ActionExecuted = actionExecuted,
            NativeWarningAttempted = nativeAttempted,
            NativeWarningSucceeded = nativeSucceeded,
            ChatWarningDispatched = chatDispatched,
        };
    }

    /// <summary>
    /// Delivers a clamped warning message using the configured <see cref="WarningDeliveryMode"/>.
    /// </summary>
    /// <param name="platform">The target chat platform.</param>
    /// <param name="message">The offending inbound chat message.</param>
    /// <param name="warningDeliveryMode">The resolved warning delivery mode.</param>
    /// <param name="clampedWarning">The warning text already clamped to <c>500</c> characters.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A tuple indicating whether a native warning was attempted, succeeded, or fell back to chat dispatch.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Native platform warning failures must fall back gracefully to chat warnings without failing moderation.")]
    private async ValueTask<(bool NativeAttempted, bool NativeSucceeded, bool ChatDispatched)> DeliverWarningAsync(
        IChatPlatform platform,
        IChatMessage message,
        WarningDeliveryMode warningDeliveryMode,
        string clampedWarning,
        CancellationToken cancellationToken)
    {
        switch (warningDeliveryMode)
        {
            case WarningDeliveryMode.Silent:
                return (false, false, false);

            case WarningDeliveryMode.ChatMessageOnly:
                await this.EnqueueChatWarningAsync(message, clampedWarning, cancellationToken).ConfigureAwait(false);
                return (false, false, true);

            case WarningDeliveryMode.PlatformNativeWarningOnly:
                if (!platform.SupportsNativeWarnings)
                {
                    return (false, false, false);
                }

                try
                {
                    bool delivered = await platform.WarnUserAsync(
                        message.WorkspaceId,
                        message.Channel.ChannelId,
                        message.Sender.PlatformUserId,
                        clampedWarning,
                        cancellationToken).ConfigureAwait(false);

                    return (true, delivered, false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    LogNativeWarningSuppressed(this._logger, platform.PlatformId, message.WorkspaceId, ex);

                    return (true, false, false);
                }

            case WarningDeliveryMode.PlatformNativeWarningWithChatFallback:
            default:
                bool nativeAttempted = false;

                if (platform.SupportsNativeWarnings)
                {
                    nativeAttempted = true;

                    try
                    {
                        bool delivered = await platform.WarnUserAsync(
                            message.WorkspaceId,
                            message.Channel.ChannelId,
                            message.Sender.PlatformUserId,
                            clampedWarning,
                            cancellationToken).ConfigureAwait(false);

                        if (delivered)
                        {
                            return (true, true, false);
                        }
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        LogNativeWarningFallback(this._logger, platform.PlatformId, message.WorkspaceId, ex);
                    }
                }

                await this.EnqueueChatWarningAsync(message, clampedWarning, cancellationToken).ConfigureAwait(false);
                return (nativeAttempted, false, true);
        }
    }

    /// <summary>
    /// Enqueues a moderation warning reply through <see cref="IOutboundChatDispatcher"/> at <see cref="OutboundChatPriority.ModerationImmediate"/> priority.
    /// </summary>
    /// <param name="message">The offending inbound chat message.</param>
    /// <param name="clampedWarning">The warning text clamped to <c>500</c> characters.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous enqueue operation.</returns>
    private ValueTask EnqueueChatWarningAsync(
        IChatMessage message,
        string clampedWarning,
        CancellationToken cancellationToken)
    {
        OutboundChatMessage outbound = new(
            WorkspaceId: message.WorkspaceId,
            PlatformId: message.PlatformId,
            ChannelId: message.Channel.ChannelId,
            Message: clampedWarning,
            Priority: OutboundChatPriority.ModerationImmediate,
            TargetScope: OutboundTargetScope.OriginPlatform,
            DuplicatePolicy: DuplicateMessagePolicy.PlatformDefault,
            ReplyToMessageId: message.MessageId,
            Source: OutboundChatMessageSource.ModerationWarning);

        return this._outboundChatDispatcher.EnqueueAsync(outbound, cancellationToken);
    }

    /// <summary>
    /// Clamps a warning or moderation reason string to <c>500</c> characters.
    /// </summary>
    /// <param name="text">The input text.</param>
    /// <returns>A string whose length does not exceed <c>500</c> characters.</returns>
    private static string ClampText(string text) =>
        text.Length <= _maxWarningLength
            ? text
            : text[.._maxWarningLength];

    /// <summary>
    /// Logs a failed native warning attempt when chat fallback is suppressed.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="exception">The exception thrown by the platform.</param>
    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Native platform warning failed on {PlatformId} for workspace {WorkspaceId}; chat fallback is suppressed.")]
    private static partial void LogNativeWarningSuppressed(
        ILogger logger,
        string platformId,
        Guid workspaceId,
        Exception exception);

    /// <summary>
    /// Logs a failed native warning attempt before falling back to outbound chat warning delivery.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="exception">The exception thrown by the platform.</param>
    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Native platform warning failed on {PlatformId} for workspace {WorkspaceId}; falling back to outbound chat warning.")]
    private static partial void LogNativeWarningFallback(
        ILogger logger,
        string platformId,
        Guid workspaceId,
        Exception exception);
}

/// <summary>
/// Summarizes the platform and outbound chat operations performed by <see cref="ModerationEnforcementExecutor"/>.
/// </summary>
public sealed record ModerationEnforcementResult
{
    /// <summary>
    /// Gets a value indicating whether a non-empty moderation action was executed.
    /// </summary>
    public bool ActionExecuted { get; init; }

    /// <summary>
    /// Gets a value indicating whether <see cref="IChatPlatform.WarnUserAsync"/> was invoked.
    /// </summary>
    public bool NativeWarningAttempted { get; init; }

    /// <summary>
    /// Gets a value indicating whether <see cref="IChatPlatform.WarnUserAsync"/> succeeded.
    /// </summary>
    public bool NativeWarningSucceeded { get; init; }

    /// <summary>
    /// Gets a value indicating whether a warning was dispatched via <see cref="IOutboundChatDispatcher"/>.
    /// </summary>
    public bool ChatWarningDispatched { get; init; }
}
