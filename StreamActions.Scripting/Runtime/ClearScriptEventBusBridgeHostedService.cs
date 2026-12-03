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
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Core.Scripting;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Scripting.Runtime;

/// <summary>
/// Hosted bridge subscribing to <see cref="StreamLifecycleChangedEvent"/> and <see cref="NormalizedPlatformEvent"/>
/// on <see cref="IEventBus"/> and forwarding them to <see cref="IRunJsActionExecutor.DispatchEventAsync"/>
/// so ClearScript scripts receive stream events and post-stream grace unloading triggers automatically.
/// </summary>
public sealed partial class ClearScriptEventBusBridgeHostedService : IHostedService, IDisposable
{
    /// <summary>
    /// In-process event bus publishing stream lifecycle and platform events.
    /// </summary>
    private readonly IEventBus _eventBus;

    /// <summary>
    /// ClearScript runtime executor receiving forwarded script events.
    /// </summary>
    private readonly IRunJsActionExecutor _scriptRuntime;

    /// <summary>
    /// Logger for bridge forwarding diagnostics.
    /// </summary>
    private readonly ILogger<ClearScriptEventBusBridgeHostedService> _logger;

    /// <summary>
    /// Synchronization lock protecting active <see cref="IEventBus"/> subscription tokens.
    /// </summary>
    private readonly Lock _lock = new();

    /// <summary>
    /// Active <see cref="IEventBus"/> subscription tokens disposed during shutdown.
    /// </summary>
    private readonly List<IDisposable> _subscriptions = [];

    /// <summary>
    /// Tracks whether this instance has been disposed.
    /// </summary>
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="ClearScriptEventBusBridgeHostedService"/> class.
    /// </summary>
    /// <param name="eventBus">The in-memory event bus.</param>
    /// <param name="scriptRuntime">The ClearScript runtime executor (typically <see cref="ClearScriptRuntimeService"/>).</param>
    /// <param name="logger">Optional logger instance.</param>
    [ActivatorUtilitiesConstructor]
    public ClearScriptEventBusBridgeHostedService(
        IEventBus eventBus,
        IRunJsActionExecutor scriptRuntime,
        ILogger<ClearScriptEventBusBridgeHostedService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(eventBus);
        ArgumentNullException.ThrowIfNull(scriptRuntime);

        this._eventBus = eventBus;
        this._scriptRuntime = scriptRuntime;
        this._logger = logger ?? NullLogger<ClearScriptEventBusBridgeHostedService>.Instance;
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

            this._subscriptions.Add(this._eventBus.Subscribe<StreamLifecycleChangedEvent>(this.HandleStreamLifecycleChangedAsync));
            this._subscriptions.Add(this._eventBus.Subscribe<NormalizedPlatformEvent>(this.HandleNormalizedPlatformEventAsync));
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
    /// Maps a normalized platform event type string to the canonical JavaScript <c>$.on</c> / <c>$.bind</c> event name,
    /// or <see langword="null"/> when not forwarded as a platform event.
    /// </summary>
    /// <param name="eventType">The inbound platform event type.</param>
    /// <returns>The mapped ClearScript event name, or <see langword="null"/>.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform event types are normalized lowercase before switch mapping.")]
    internal static string? MapNormalizedEventName(string? eventType) => string.IsNullOrWhiteSpace(eventType)
            ? null
            : eventType.Trim().ToLowerInvariant() switch
            {
                "follow" or "core.stream.follow" or "channel.follow" => "follow",
                "subscribe" or "subscription" or "core.stream.subscription" or "channel.subscribe" => "subscribe",
                "resub" or "resubscription" or "channel.subscription.message" => "resub",
                "gift_sub" or "giftsub" or "core.stream.gift_sub" or "channel.subscription.gift" => "giftSub",
                "cheer" or "bits" or "core.stream.cheer" or "channel.cheer" => "cheer",
                "tip" or "donation" or "core.stream.tip" => "tip",
                "raid" or "core.stream.raid" or "channel.raid" => "raid",
                "redemption" or "channel_point_redemption" or "core.stream.redemption" or "channel.channel_points_custom_reward_redemption.add" => "redemption",
                "first_chat_of_stream" or "firstchatofstream" or "core.chat.first_message" => "firstChatOfStream",
                "viewer_return_from_lurk" or "viewerreturnfromlurk" or "return_from_lurk" or "core.chat.return_from_lurk" => "viewerReturnFromLurk",
                "channel.update" or "channelupdate" or "core.stream.channel_update" => "channelUpdate",
                _ => null,
            };

    /// <summary>
    /// Forwards <see cref="StreamLifecycleChangedEvent"/> as <c>streamOnline</c> or <c>streamOffline</c> to ClearScript.
    /// </summary>
    /// <param name="evt">The stream lifecycle transition event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Event bus bridge handlers must isolate and log failures.")]
    private async ValueTask HandleStreamLifecycleChangedAsync(
        StreamLifecycleChangedEvent evt,
        CancellationToken cancellationToken)
    {
        string eventName = evt.IsOnline ? "streamOnline" : "streamOffline";
        Dictionary<string, object?> payload = new(StringComparer.Ordinal)
        {
            ["platformId"] = evt.PlatformId,
            ["channelId"] = evt.ChannelId,
            ["isOnline"] = evt.IsOnline,
            ["streamId"] = evt.StreamId,
            ["title"] = evt.Title,
            ["categoryId"] = evt.CategoryId,
            ["categoryName"] = evt.CategoryName,
            ["occurredAtUtc"] = evt.OccurredAtUtc,
        };

        try
        {
            _ = await this._scriptRuntime
                .DispatchEventAsync(
                    new ScriptEventDispatchRequest(
                        evt.WorkspaceId,
                        eventName,
                        payload,
                        evt.PlatformId,
                        evt.ChannelId),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogForwardFailed(this._logger, eventName, evt.WorkspaceId, ex);
        }
    }

    /// <summary>
    /// Forwards supported <see cref="NormalizedPlatformEvent"/> notifications to ClearScript using mapped JS event names.
    /// </summary>
    /// <param name="evt">The normalized platform event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Event bus bridge handlers must isolate and log failures.")]
    private async ValueTask HandleNormalizedPlatformEventAsync(
        NormalizedPlatformEvent evt,
        CancellationToken cancellationToken)
    {
        string? mappedEventName = MapNormalizedEventName(evt.EventType);
        if (mappedEventName is null)
        {
            return;
        }

        Dictionary<string, object?> payload = new(StringComparer.Ordinal);
        if (evt.Metadata is not null)
        {
            foreach (KeyValuePair<string, string> kvp in evt.Metadata)
            {
                payload[kvp.Key] = kvp.Value;
            }
        }

        payload["eventType"] = evt.EventType;
        payload["platformId"] = evt.PlatformId;
        payload["channelId"] = evt.ChannelId;
        payload["channelLogin"] = evt.ChannelLogin;
        payload["messageId"] = evt.MessageId;
        payload["actorUserId"] = evt.ActorUserId;
        payload["actorLogin"] = evt.ActorLogin;
        payload["actorDisplayName"] = evt.ActorDisplayName;
        payload["targetUserId"] = evt.TargetUserId;
        payload["targetLogin"] = evt.TargetLogin;
        payload["targetDisplayName"] = evt.TargetDisplayName;
        payload["message"] = evt.ViewerMessageText;
        payload["occurredAtUtc"] = evt.OccurredAtUtc;

        PlatformUserIdentity? actorIdentity = !string.IsNullOrWhiteSpace(evt.ActorUserId)
            ? new PlatformUserIdentity(
                evt.PlatformId,
                evt.ActorUserId,
                evt.ActorLogin ?? evt.ActorDisplayName ?? evt.ActorUserId)
            : null;

        try
        {
            _ = await this._scriptRuntime
                .DispatchEventAsync(
                    new ScriptEventDispatchRequest(
                        evt.WorkspaceId,
                        mappedEventName,
                        payload,
                        evt.PlatformId,
                        evt.ChannelId,
                        ActorIdentity: actorIdentity),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogForwardFailed(this._logger, mappedEventName, evt.WorkspaceId, ex);
        }
    }

    /// <summary>
    /// Clears and disposes active <see cref="IEventBus"/> subscription tokens.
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
    /// Logs a warning when forwarding an event from <see cref="IEventBus"/> to ClearScript fails.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to forward EventBus event '{EventName}' to ClearScript runtime for workspace {WorkspaceId}.")]
    private static partial void LogForwardFailed(ILogger logger, string eventName, Guid workspaceId, Exception exception);
}
