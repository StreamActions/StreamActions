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

using StreamActions.Core.Auth;
using StreamActions.Core.Betting;
using StreamActions.Core.Polls;
using StreamActions.Core.Queues;
using StreamActions.Core.Raffles;
using StreamActions.Core.SongRequests;
using StreamActions.Core.Workspaces;
using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StreamActions.Core.Events;

/// <summary>
/// Strict allowlist registry and JSON serializer for cluster-routable <see cref="IEventBus"/> events.
/// </summary>
public static class ClusterEventSerializer
{
    /// <summary>
    /// Shared JSON serializer options used for cluster event envelopes and payloads.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = CreateJsonOptions();

    /// <summary>
    /// Allowlisted event descriptors indexed by event type name.
    /// </summary>
    private static readonly FrozenDictionary<string, EventRegistration> _byName = CreateRegistrations()
        .ToFrozenDictionary(static r => r.EventTypeName, StringComparer.Ordinal);

    /// <summary>
    /// Allowlisted event descriptors indexed by CLR <see cref="Type"/>.
    /// </summary>
    private static readonly FrozenDictionary<Type, EventRegistration> _byType = CreateRegistrations()
        .ToFrozenDictionary(static r => r.ClrType);

    /// <summary>
    /// Gets the collection of CLR event types permitted for cluster serialization and routing.
    /// </summary>
    public static IReadOnlyCollection<Type> RegisteredEventTypes => _byType.Keys;

    /// <summary>
    /// Determines whether <paramref name="eventType"/> is registered in the strict cluster event allowlist.
    /// </summary>
    /// <param name="eventType">The short event type name.</param>
    /// <returns><see langword="true"/> if allowed; otherwise, <see langword="false"/>.</returns>
    public static bool IsAllowedEventType(string? eventType) =>
        !string.IsNullOrWhiteSpace(eventType) && _byName.ContainsKey(eventType);

    /// <summary>
    /// Determines whether <paramref name="eventType"/> is registered in the strict cluster event allowlist.
    /// </summary>
    /// <param name="eventType">The CLR event type.</param>
    /// <returns><see langword="true"/> if allowed; otherwise, <see langword="false"/>.</returns>
    public static bool IsAllowedEventType(Type? eventType) =>
        eventType is not null && _byType.ContainsKey(eventType);

    /// <summary>
    /// Returns the configured <see cref="ClusterRoutingTarget"/> for <typeparamref name="TEvent"/>.
    /// </summary>
    /// <typeparam name="TEvent">The allowlisted event type.</typeparam>
    /// <returns>The <see cref="ClusterRoutingTarget"/> assigned to <typeparamref name="TEvent"/>.</returns>
    public static ClusterRoutingTarget GetRoutingTarget<TEvent>()
        where TEvent : class =>
        GetRoutingTarget(typeof(TEvent));

    /// <summary>
    /// Returns the configured <see cref="ClusterRoutingTarget"/> for <paramref name="eventType"/>.
    /// </summary>
    /// <param name="eventType">The allowlisted CLR event type.</param>
    /// <returns>The <see cref="ClusterRoutingTarget"/> assigned to <paramref name="eventType"/>.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="eventType"/> is not allowlisted.</exception>
    public static ClusterRoutingTarget GetRoutingTarget(Type eventType)
    {
        ArgumentNullException.ThrowIfNull(eventType);

        return !_byType.TryGetValue(eventType, out EventRegistration? registration)
            ? throw new ArgumentException($"Event type '{eventType.FullName}' is not registered in the cluster event allowlist.", nameof(eventType))
            : registration.Target;
    }

    /// <summary>
    /// Serializes an allowlisted <typeparamref name="TEvent"/> into a <see cref="ClusterEventEnvelope"/>.
    /// </summary>
    /// <typeparam name="TEvent">The allowlisted event type.</typeparam>
    /// <param name="eventData">The event payload to serialize.</param>
    /// <param name="originInstanceId">The unique instance identifier of the originating node.</param>
    /// <param name="publishedAtUtc">The UTC timestamp when the event was published.</param>
    /// <returns>A <see cref="ClusterEventEnvelope"/> ready for cluster transport.</returns>
    /// <exception cref="ArgumentException">Thrown when <typeparamref name="TEvent"/> is not allowlisted or <paramref name="originInstanceId"/> is empty.</exception>
    public static ClusterEventEnvelope Serialize<TEvent>(
        TEvent eventData,
        string originInstanceId,
        DateTimeOffset publishedAtUtc)
        where TEvent : class
    {
        ArgumentNullException.ThrowIfNull(eventData);
        return Serialize((object)eventData, originInstanceId, publishedAtUtc);
    }

    /// <summary>
    /// Serializes an allowlisted event instance into a <see cref="ClusterEventEnvelope"/>.
    /// </summary>
    /// <param name="eventData">The event payload to serialize.</param>
    /// <param name="originInstanceId">The unique instance identifier of the originating node.</param>
    /// <param name="publishedAtUtc">The UTC timestamp when the event was published.</param>
    /// <returns>A <see cref="ClusterEventEnvelope"/> ready for cluster transport.</returns>
    /// <exception cref="ArgumentException">Thrown when the runtime type of <paramref name="eventData"/> is not allowlisted or <paramref name="originInstanceId"/> is empty.</exception>
    public static ClusterEventEnvelope Serialize(
        object eventData,
        string originInstanceId,
        DateTimeOffset publishedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        ArgumentException.ThrowIfNullOrWhiteSpace(originInstanceId);

        return !TrySerialize(eventData, originInstanceId, publishedAtUtc, out ClusterEventEnvelope? envelope)
            ? throw new ArgumentException($"Event type '{eventData.GetType().FullName}' is not registered in the cluster event allowlist.", nameof(eventData))
            : envelope;
    }

    /// <summary>
    /// Attempts to serialize <paramref name="eventData"/> into a <see cref="ClusterEventEnvelope"/> if its type is allowlisted.
    /// </summary>
    /// <param name="eventData">The event payload to serialize.</param>
    /// <param name="originInstanceId">The unique instance identifier of the originating node.</param>
    /// <param name="publishedAtUtc">The UTC timestamp when the event was published.</param>
    /// <param name="envelope">When this method returns <see langword="true"/>, contains the serialized envelope.</param>
    /// <returns><see langword="true"/> if <paramref name="eventData"/> is allowlisted and serialized; otherwise, <see langword="false"/>.</returns>
    public static bool TrySerialize(
        object eventData,
        string originInstanceId,
        DateTimeOffset publishedAtUtc,
        [NotNullWhen(true)] out ClusterEventEnvelope? envelope)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        ArgumentException.ThrowIfNullOrWhiteSpace(originInstanceId);

        if (!_byType.TryGetValue(eventData.GetType(), out EventRegistration? registration))
        {
            envelope = null;
            return false;
        }

        string payloadJson = JsonSerializer.Serialize(eventData, registration.ClrType, _jsonOptions);
        Guid? workspaceId = registration.ExtractWorkspaceId(eventData);
        envelope = new ClusterEventEnvelope(
            registration.EventTypeName,
            payloadJson,
            originInstanceId.Trim(),
            registration.Target,
            workspaceId,
            publishedAtUtc);
        return true;
    }

    /// <summary>
    /// Deserializes a <see cref="ClusterEventEnvelope"/> into its strongly typed event record using the strict allowlist.
    /// </summary>
    /// <param name="envelope">The wire envelope to deserialize.</param>
    /// <returns>The deserialized event object.</returns>
    /// <exception cref="ArgumentException">Thrown when <see cref="ClusterEventEnvelope.EventType"/> is not allowlisted or payload deserialization yields <see langword="null"/>.</exception>
    public static object Deserialize(ClusterEventEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        if (string.IsNullOrWhiteSpace(envelope.EventType)
            || !_byName.TryGetValue(envelope.EventType, out EventRegistration? registration))
        {
            throw new ArgumentException($"Event type '{envelope.EventType}' is not registered in the cluster event allowlist.", nameof(envelope));
        }

        object? deserialized = JsonSerializer.Deserialize(envelope.PayloadJson, registration.ClrType, _jsonOptions);
        return deserialized ?? throw new ArgumentException($"Payload for cluster event '{envelope.EventType}' deserialized to null.", nameof(envelope));
    }

    /// <summary>
    /// Attempts to deserialize a <see cref="ClusterEventEnvelope"/> into its strongly typed event record using the strict allowlist.
    /// </summary>
    /// <param name="envelope">The wire envelope to deserialize.</param>
    /// <param name="eventData">When this method returns <see langword="true"/>, contains the deserialized event object.</param>
    /// <returns><see langword="true"/> if the event type is allowlisted and payload deserialization succeeded; otherwise, <see langword="false"/>.</returns>
    public static bool TryDeserialize(
        ClusterEventEnvelope envelope,
        [NotNullWhen(true)] out object? eventData)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        if (string.IsNullOrWhiteSpace(envelope.EventType)
            || !_byName.TryGetValue(envelope.EventType, out EventRegistration? registration))
        {
            eventData = null;
            return false;
        }

        object? deserialized = JsonSerializer.Deserialize(envelope.PayloadJson, registration.ClrType, _jsonOptions);
        if (deserialized is null)
        {
            eventData = null;
            return false;
        }

        eventData = deserialized;
        return true;
    }

    /// <summary>
    /// Deserializes an allowlisted <paramref name="envelope"/> and publishes the typed event onto <paramref name="eventBus"/>.
    /// </summary>
    /// <param name="eventBus">The target local event bus.</param>
    /// <param name="envelope">The wire envelope to deserialize and publish.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the event type is allowlisted and published; otherwise, <see langword="false"/>.</returns>
    public static async ValueTask<bool> PublishToEventBusAsync(
        IEventBus eventBus,
        ClusterEventEnvelope envelope,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventBus);
        ArgumentNullException.ThrowIfNull(envelope);

        if (string.IsNullOrWhiteSpace(envelope.EventType)
            || !_byName.TryGetValue(envelope.EventType, out EventRegistration? registration))
        {
            return false;
        }

        object? deserialized = JsonSerializer.Deserialize(envelope.PayloadJson, registration.ClrType, _jsonOptions);
        if (deserialized is null)
        {
            return false;
        }

        await registration.PublishToBus(eventBus, deserialized, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Builds the complete allowlist of cluster-routable event registrations.
    /// </summary>
    /// <returns>The ordered list of allowlisted event registrations.</returns>
    private static List<EventRegistration> CreateRegistrations() =>
    [
        Register<CacheTagInvalidatedEvent>(ClusterRoutingTarget.BroadcastAll, static _ => null),
        Register<ClusterInboundChatMessageEvent>(ClusterRoutingTarget.OwningSinkShard, static e => e.WorkspaceId),
        Register<ClusterOutboundChatDispatchEvent>(ClusterRoutingTarget.OwningSourceShard, static e => e.Message.WorkspaceId),
        Register<ClusterOverlayAlertDispatchEvent>(ClusterRoutingTarget.BroadcastAll, static e => e.WorkspaceId),
        Register<ClusterOverlayVisibilityReportEvent>(ClusterRoutingTarget.BroadcastAll, static e => e.WorkspaceId),
        Register<ClusterAnnouncementQueueChangedEvent>(ClusterRoutingTarget.BroadcastAll, static e => e.WorkspaceId),
        Register<ClusterPartitionRebalanceEvent>(ClusterRoutingTarget.BroadcastAll, static _ => null),
        Register<NormalizedPlatformEvent>(ClusterRoutingTarget.OwningSinkShard, static e => e.WorkspaceId),
        Register<AnnouncementQueueUpdatedEvent>(ClusterRoutingTarget.BroadcastAll, static e => e.WorkspaceId),
        Register<CommandsInvalidatedEvent>(ClusterRoutingTarget.BroadcastAll, static e => e.WorkspaceId),
        Register<PermissionsInvalidatedEvent>(ClusterRoutingTarget.BroadcastAll, static e => e.WorkspaceId),
        Register<ModerationEvent>(ClusterRoutingTarget.BroadcastAll, static e => e.WorkspaceId),
        Register<OverlayClipTriggerEvent>(ClusterRoutingTarget.BroadcastAll, static e => e.WorkspaceId),
        Register<OverlayControlEvent>(ClusterRoutingTarget.BroadcastAll, static e => e.WorkspaceId),
        Register<OverlayCupUpdatedEvent>(ClusterRoutingTarget.BroadcastAll, static e => e.WorkspaceId),
        Register<OverlayEmoteBurstEvent>(ClusterRoutingTarget.BroadcastAll, static e => e.WorkspaceId),
        Register<OverlayGoalBarUpdatedEvent>(ClusterRoutingTarget.BroadcastAll, static e => e.WorkspaceId),
        Register<CounterUpdatedEvent>(ClusterRoutingTarget.BroadcastAll, static e => e.WorkspaceId),
        Register<PlatformFollowReceivedEvent>(ClusterRoutingTarget.OwningSinkShard, static e => e.WorkspaceId),
        Register<PlatformSuspiciousUserMessageEvent>(ClusterRoutingTarget.OwningSinkShard, static e => e.WorkspaceId),
        Register<PlatformUserUnbannedEvent>(ClusterRoutingTarget.OwningSinkShard, static e => e.WorkspaceId),
        Register<StreamLifecycleChangedEvent>(ClusterRoutingTarget.OwningSinkShard, static e => e.WorkspaceId),
        Register<ViewerLevelUpEvent>(ClusterRoutingTarget.BroadcastAll, static e => e.WorkspaceId),
        Register<ChannelPointRedemptionRequestedEvent>(ClusterRoutingTarget.OwningSinkShard, static e => e.WorkspaceId),
        Register<InstanceBroadcastUpdatedEvent>(ClusterRoutingTarget.BroadcastAll, static _ => null),
        Register<WorkspaceBackupUpdatedEvent>(ClusterRoutingTarget.AllWebNodes, static e => e.WorkspaceId),
        Register<UserSessionsRevokedEvent>(ClusterRoutingTarget.BroadcastAll, static _ => null),
        Register<BettingPoolUpdatedEvent>(ClusterRoutingTarget.BroadcastAll, static e => e.WorkspaceId),
        Register<PollUpdatedEvent>(ClusterRoutingTarget.BroadcastAll, static e => e.WorkspaceId),
        Register<ViewerQueueUpdatedEvent>(ClusterRoutingTarget.BroadcastAll, static e => e.WorkspaceId),
        Register<RaffleUpdatedEvent>(ClusterRoutingTarget.BroadcastAll, static e => e.WorkspaceId),
        Register<RaffleWinnerChatMessageEvent>(ClusterRoutingTarget.OwningSinkShard, static e => e.WorkspaceId),
        Register<SongQueueUpdatedEvent>(ClusterRoutingTarget.BroadcastAll, static e => e.WorkspaceId),
    ];

    /// <summary>
    /// Creates an allowlisted <see cref="EventRegistration"/> for <typeparamref name="TEvent"/>.
    /// </summary>
    /// <typeparam name="TEvent">The allowlisted event CLR type.</typeparam>
    /// <param name="target">The routing target assigned to <typeparamref name="TEvent"/>.</param>
    /// <param name="workspaceIdExtractor">Delegate extracting the optional workspace identifier from the event payload.</param>
    /// <returns>The constructed <see cref="EventRegistration"/>.</returns>
    private static EventRegistration Register<TEvent>(
        ClusterRoutingTarget target,
        Func<TEvent, Guid?> workspaceIdExtractor)
        where TEvent : class =>
        new(
            typeof(TEvent).Name,
            typeof(TEvent),
            target,
            evt => workspaceIdExtractor((TEvent)evt),
            (bus, evt, ct) => bus.PublishAsync((TEvent)evt, ct));

    /// <summary>
    /// Creates the shared <see cref="JsonSerializerOptions"/> including converters for interface-typed event properties.
    /// </summary>
    /// <returns>The configured <see cref="JsonSerializerOptions"/>.</returns>
    private static JsonSerializerOptions CreateJsonOptions()
    {
        JsonSerializerOptions options = new(JsonSerializerDefaults.Web);
        options.Converters.Add(new ChatUserJsonConverter());
        return options;
    }

    /// <summary>
    /// Serializes and deserializes <see cref="IChatUser"/> properties via concrete <see cref="ChatUser"/> DTOs.
    /// </summary>
    private sealed class ChatUserJsonConverter : JsonConverter<IChatUser>
    {
        /// <inheritdoc />
        public override IChatUser? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            JsonSerializer.Deserialize<ChatUser>(ref reader, options);

        /// <inheritdoc />
        public override void Write(Utf8JsonWriter writer, IChatUser value, JsonSerializerOptions options)
        {
            ChatUser dto = value as ChatUser ?? new ChatUser(
                value.PlatformId,
                value.PlatformUserId,
                value.Username,
                value.DisplayName,
                value.Designations)
            {
                AccountCreatedAtUtc = value.AccountCreatedAtUtc,
            };
            JsonSerializer.Serialize(writer, dto, options);
        }
    }

    /// <summary>
    /// Metadata descriptor for a single allowlisted cluster event type.
    /// </summary>
    /// <param name="EventTypeName">The short event type name.</param>
    /// <param name="ClrType">The concrete CLR type.</param>
    /// <param name="Target">The cluster routing target.</param>
    /// <param name="ExtractWorkspaceId">Delegate extracting the optional workspace identifier.</param>
    /// <param name="PublishToBus">Typed delegate publishing a deserialized instance onto <see cref="IEventBus"/>.</param>
    private sealed record EventRegistration(
        string EventTypeName,
        Type ClrType,
        ClusterRoutingTarget Target,
        Func<object, Guid?> ExtractWorkspaceId,
        Func<IEventBus, object, CancellationToken, ValueTask> PublishToBus);
}
