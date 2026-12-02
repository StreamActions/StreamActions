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

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Core.Entities.Features;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Moderation;

/// <summary>
/// Hosted service subscribing on <see cref="IEventBus"/> to platform unban/untimeout, follow burst, and suspicious-user chat events.
/// </summary>
public sealed partial class ModerationEventSubscriptionHostedService : IHostedService, IDisposable
{
    /// <summary>
    /// In-process event bus providing platform moderation and follow events.
    /// </summary>
    private readonly IEventBus _eventBus;

    /// <summary>
    /// Backing moderation store used to inspect workspace strike-forgiveness settings.
    /// </summary>
    private readonly IModerationStore _moderationStore;

    /// <summary>
    /// Moderation service invoked for strike forgiveness and suspicious-user message screening.
    /// </summary>
    private readonly IModerationService _moderationService;

    /// <summary>
    /// Raid and follow burst shield service notified of incoming follow events.
    /// </summary>
    private readonly IRaidBurstShieldService _raidBurstShieldService;

    /// <summary>
    /// Logger used for non-fatal event handler diagnostics.
    /// </summary>
    private readonly ILogger<ModerationEventSubscriptionHostedService> _logger;

    /// <summary>
    /// Synchronization lock protecting active event bus subscription tokens.
    /// </summary>
    private readonly Lock _lock = new();

    /// <summary>
    /// Active <see cref="IEventBus"/> subscription tokens disposed during shutdown.
    /// </summary>
    private readonly List<IDisposable> _subscriptions = [];

    /// <summary>
    /// Tracks whether this service has been disposed.
    /// </summary>
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="ModerationEventSubscriptionHostedService"/> class.
    /// </summary>
    /// <param name="eventBus">The event bus.</param>
    /// <param name="moderationStore">The moderation store.</param>
    /// <param name="moderationService">The moderation service.</param>
    /// <param name="raidBurstShieldService">The raid burst shield service.</param>
    /// <param name="logger">Optional logger instance.</param>
    public ModerationEventSubscriptionHostedService(
        IEventBus eventBus,
        IModerationStore moderationStore,
        IModerationService moderationService,
        IRaidBurstShieldService raidBurstShieldService,
        ILogger<ModerationEventSubscriptionHostedService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(eventBus);
        ArgumentNullException.ThrowIfNull(moderationStore);
        ArgumentNullException.ThrowIfNull(moderationService);
        ArgumentNullException.ThrowIfNull(raidBurstShieldService);

        this._eventBus = eventBus;
        this._moderationStore = moderationStore;
        this._moderationService = moderationService;
        this._raidBurstShieldService = raidBurstShieldService;
        this._logger = logger ?? NullLogger<ModerationEventSubscriptionHostedService>.Instance;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (this._lock)
        {
            ObjectDisposedException.ThrowIf(this._disposed, this);

            if (this._subscriptions.Count > 0)
            {
                return Task.CompletedTask;
            }

            this._subscriptions.Add(this._eventBus.Subscribe<PlatformUserUnbannedEvent>(this.HandleUserUnbannedAsync));
            this._subscriptions.Add(this._eventBus.Subscribe<PlatformFollowReceivedEvent>(this.HandleFollowReceivedAsync));
            this._subscriptions.Add(this._eventBus.Subscribe<PlatformSuspiciousUserMessageEvent>(this.HandleSuspiciousUserMessageAsync));
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken)
    {
        this.ClearSubscriptions();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (this._lock)
        {
            if (this._disposed)
            {
                return;
            }

            this._disposed = true;
            DisposeSubscriptionsLocked(this._subscriptions);
        }
    }

    /// <summary>
    /// Handles <see cref="PlatformUserUnbannedEvent"/> by forgiving strikes when manual unban forgiveness is enabled for the workspace.
    /// </summary>
    /// <param name="evt">The unban or untimeout event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Event bus handlers must log errors without crashing the dispatcher.")]
    private async ValueTask HandleUserUnbannedAsync(PlatformUserUnbannedEvent evt, CancellationToken cancellationToken)
    {
        if (!evt.IsManualUnbanOrUntimeout)
        {
            return;
        }

        try
        {
            WorkspaceModerationSettings settings = await this._moderationStore
                .GetOrCreateSettingsAsync(evt.WorkspaceId, cancellationToken)
                .ConfigureAwait(false);

            if (!settings.ClearStrikesOnManualUnbanOrUntimeout)
            {
                return;
            }

            _ = await this._moderationService.ResetUserStrikesAsync(
                evt.WorkspaceId,
                evt.PlatformId,
                evt.PlatformUserId,
                category: null,
                forgivenByUserId: evt.ModeratorUserId,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogEventHandlerFailed(this._logger, nameof(PlatformUserUnbannedEvent), evt.WorkspaceId, ex);
        }
    }

    /// <summary>
    /// Handles <see cref="PlatformFollowReceivedEvent"/> by recording the follow in <see cref="IRaidBurstShieldService"/>.
    /// </summary>
    /// <param name="evt">The follow event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Event bus handlers must log errors without crashing the dispatcher.")]
    private async ValueTask HandleFollowReceivedAsync(PlatformFollowReceivedEvent evt, CancellationToken cancellationToken)
    {
        try
        {
            _ = await this._raidBurstShieldService.RecordFollowAsync(
                evt.WorkspaceId,
                evt.PlatformId,
                evt.ChannelId,
                evt.PlatformUserId,
                evt.Username,
                evt.FollowedAtUtc,
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogEventHandlerFailed(this._logger, nameof(PlatformFollowReceivedEvent), evt.WorkspaceId, ex);
        }
    }

    /// <summary>
    /// Handles <see cref="PlatformSuspiciousUserMessageEvent"/> by evaluating the flagged message with <c>isSuspiciousUser: true</c>.
    /// </summary>
    /// <param name="evt">The suspicious user chat event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Event bus handlers must log errors without crashing the dispatcher.")]
    private async ValueTask HandleSuspiciousUserMessageAsync(PlatformSuspiciousUserMessageEvent evt, CancellationToken cancellationToken)
    {
        try
        {
            ChatChannel channel = new(evt.WorkspaceId, evt.PlatformId, evt.ChannelId, evt.ChannelId);
            ChatMessage message = new(
                evt.WorkspaceId,
                evt.PlatformId,
                evt.MessageId,
                evt.Sender,
                channel,
                evt.RawText,
                evt.ReceivedAtUtc);

            _ = await this._moderationService.EvaluateAndEnforceMessageAsync(
                message,
                currentGame: null,
                currentTitle: null,
                isSuspiciousUser: true,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogEventHandlerFailed(this._logger, nameof(PlatformSuspiciousUserMessageEvent), evt.WorkspaceId, ex);
        }
    }

    /// <summary>
    /// Unsubscribes and clears all active <see cref="IEventBus"/> subscription tokens.
    /// </summary>
    private void ClearSubscriptions()
    {
        lock (this._lock)
        {
            DisposeSubscriptionsLocked(this._subscriptions);
        }
    }

    /// <summary>
    /// Disposes and clears a locked list of subscription tokens.
    /// </summary>
    /// <param name="subscriptions">The subscription list to clear.</param>
    private static void DisposeSubscriptionsLocked(List<IDisposable> subscriptions)
    {
        foreach (IDisposable subscription in subscriptions)
        {
            subscription.Dispose();
        }

        subscriptions.Clear();
    }

    /// <summary>
    /// Logs a warning when a moderation event handler throws an unexpected exception.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="eventName">The handled event type name.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="exception">The thrown exception.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Moderation event handler failed for '{EventName}' in workspace {WorkspaceId}.")]
    private static partial void LogEventHandlerFailed(ILogger logger, string eventName, Guid workspaceId, Exception exception);
}
