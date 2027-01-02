/*
 * This file is part of StreamActions.
 * Copyright © 2019-2027 StreamActions Team (streamactions.github.io)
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

using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Actions;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Obs;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Xunit;

namespace StreamActions.Core.Tests.Obs;

/// <summary>
/// Additional unit and ephemeral loopback WebSocket tests covering exception constructors,
/// Action Block handlers, protocol edge cases, source-name resolution, and reconnect/hosted lifecycle
/// in <c>StreamActions.Core.Obs</c>.
/// </summary>
[SuppressMessage("Naming", "CA1707:Identifiers should not contain underscores", Justification = "xUnit test method naming convention.")]
public sealed class ObsCoverageTests
{
    #region ObsWebSocketRequestException

    /// <summary>
    /// Verifies all <see cref="ObsWebSocketRequestException"/> constructors and properties.
    /// </summary>
    [Fact]
    [Trait("Member", "ObsWebSocketRequestException")]
    public void ObsWebSocketRequestException_AllConstructors_SetExpectedPropertiesAndMessages()
    {
        ObsWebSocketRequestException def = new();
        _ = def.Message.Should().NotBeNullOrWhiteSpace();

        ObsWebSocketRequestException withMsg = new("boom");
        _ = withMsg.Message.Should().Be("boom");

        InvalidOperationException inner = new("inner");
        ObsWebSocketRequestException withInner = new("outer", inner);
        _ = withInner.InnerException.Should().BeSameAs(inner);

        ObsWebSocketRequestException noComment = new("GetSceneItemId", 600, null);
        _ = noComment.RequestType.Should().Be("GetSceneItemId");
        _ = noComment.StatusCode.Should().Be(600);
        _ = noComment.Comment.Should().BeNull();
        _ = noComment.Message.Should().Be("OBS WebSocket request 'GetSceneItemId' failed with status code 600.");

        ObsWebSocketRequestException withComment = new("SetCurrentProgramScene", 601, "Missing scene");
        _ = withComment.Comment.Should().Be("Missing scene");
        _ = withComment.Message.Should().Be("OBS WebSocket request 'SetCurrentProgramScene' failed with status code 601: Missing scene");
    }

    #endregion

    #region ObsActionHandlers

    /// <summary>
    /// Verifies validation errors, dry-run behavior, missing service errors, and metadata properties
    /// across all four OBS Action Block handlers.
    /// </summary>
    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task ObsActionHandlers_ValidationDryRunAndMissingService_BehaveAsExpected()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        StubActionContext dryRunCtx = new(workspaceId, dryRun: true, serviceProvider: null);
        StubActionContext liveNoSvcCtx = new(workspaceId, dryRun: false, serviceProvider: null);

        ObsSwitchSceneActionHandler switchHandler = new();
        _ = switchHandler.ActionId.Should().Be("obs.switch_scene");
        _ = switchHandler.PlatformId.Should().Be("obs");
        _ = switchHandler.CategoryPath.Should().Equal("OBS", "Scenes");
        _ = switchHandler.Parameters.Should().ContainSingle();
        Func<Task> switchMissingParam = async () => _ = await switchHandler.ExecuteAsync(dryRunCtx, new Dictionary<string, string>(), ct).ConfigureAwait(false);
        _ = await switchMissingParam.Should().ThrowAsync<ArgumentException>();
        _ = (await switchHandler.ExecuteAsync(dryRunCtx, new Dictionary<string, string> { ["sceneName"] = " BRB " }, ct)).Should().Be("BRB");
        Func<Task> switchNoSvc = async () => _ = await switchHandler.ExecuteAsync(liveNoSvcCtx, new Dictionary<string, string> { ["sceneName"] = "BRB" }, ct).ConfigureAwait(false);
        _ = await switchNoSvc.Should().ThrowAsync<InvalidOperationException>();

        ObsToggleSourceActionHandler toggleHandler = new();
        _ = toggleHandler.DefaultOutputVariableName.Should().Be("obsSourceEnabled");
        _ = toggleHandler.CategoryPath.Should().Equal("OBS", "Sources");
        Func<Task> toggleNoScene = async () => _ = await toggleHandler.ExecuteAsync(dryRunCtx, new Dictionary<string, string> { ["sourceName"] = "Cam" }, ct).ConfigureAwait(false);
        _ = await toggleNoScene.Should().ThrowAsync<ArgumentException>();
        Func<Task> toggleNoSource = async () => _ = await toggleHandler.ExecuteAsync(dryRunCtx, new Dictionary<string, string> { ["sceneName"] = "Main" }, ct).ConfigureAwait(false);
        _ = await toggleNoSource.Should().ThrowAsync<ArgumentException>();
        Func<Task> toggleBadEnabled = async () => _ = await toggleHandler.ExecuteAsync(dryRunCtx, new Dictionary<string, string> { ["sceneName"] = "Main", ["sourceName"] = "Cam", ["enabled"] = "maybe" }, ct).ConfigureAwait(false);
        _ = await toggleBadEnabled.Should().ThrowAsync<ArgumentOutOfRangeException>();
        _ = (await toggleHandler.ExecuteAsync(dryRunCtx, new Dictionary<string, string> { ["sceneName"] = "Main", ["sourceName"] = "Cam", ["enabled"] = "true" }, ct)).Should().Be("true");
        _ = (await toggleHandler.ExecuteAsync(dryRunCtx, new Dictionary<string, string> { ["sceneName"] = "Main", ["sourceName"] = "Cam", ["enabled"] = "false" }, ct)).Should().Be("false");
        _ = (await toggleHandler.ExecuteAsync(dryRunCtx, new Dictionary<string, string> { ["sceneName"] = "Main", ["sourceName"] = "Cam", ["enabled"] = "" }, ct)).Should().Be("toggle");
        Func<Task> toggleNoSvc = async () => _ = await toggleHandler.ExecuteAsync(liveNoSvcCtx, new Dictionary<string, string> { ["sceneName"] = "Main", ["sourceName"] = "Cam", ["enabled"] = "true" }, ct).ConfigureAwait(false);
        _ = await toggleNoSvc.Should().ThrowAsync<InvalidOperationException>();

        ObsTriggerHotkeyActionHandler hotkeyHandler = new();
        _ = hotkeyHandler.CategoryPath.Should().Equal("OBS", "Hotkeys");
        Func<Task> hotkeyMissing = async () => _ = await hotkeyHandler.ExecuteAsync(dryRunCtx, new Dictionary<string, string>(), ct).ConfigureAwait(false);
        _ = await hotkeyMissing.Should().ThrowAsync<ArgumentException>();
        _ = (await hotkeyHandler.ExecuteAsync(dryRunCtx, new Dictionary<string, string> { ["hotkeyName"] = " HK " }, ct)).Should().Be("HK");
        Func<Task> hotkeyNoSvc = async () => _ = await hotkeyHandler.ExecuteAsync(liveNoSvcCtx, new Dictionary<string, string> { ["hotkeyName"] = "HK" }, ct).ConfigureAwait(false);
        _ = await hotkeyNoSvc.Should().ThrowAsync<InvalidOperationException>();

        ObsSetTextGdiActionHandler textHandler = new();
        _ = textHandler.CategoryPath.Should().Equal("OBS", "Sources");
        Func<Task> textMissing = async () => _ = await textHandler.ExecuteAsync(dryRunCtx, new Dictionary<string, string>(), ct).ConfigureAwait(false);
        _ = await textMissing.Should().ThrowAsync<ArgumentException>();
        _ = (await textHandler.ExecuteAsync(dryRunCtx, new Dictionary<string, string> { ["inputName"] = "Lbl" }, ct)).Should().BeEmpty();
        Func<Task> textNoSvc = async () => _ = await textHandler.ExecuteAsync(liveNoSvcCtx, new Dictionary<string, string> { ["inputName"] = "Lbl", ["text"] = "Hi" }, ct).ConfigureAwait(false);
        _ = await textNoSvc.Should().ThrowAsync<InvalidOperationException>();
    }

    #endregion

    #region ObsWebSocketClient

    /// <summary>
    /// Verifies <see cref="ObsWebSocketClient"/> URI building, disconnected guards, malformed frames/events,
    /// request failures, case-insensitive JSON parsing, scene-item source resolution, and double disposal.
    /// </summary>
    [Fact]
    [Trait("Member", "TryResolveSceneItemSourceNameAsync")]
    public async Task ObsWebSocketClient_CoversProtocolEdgeCasesErrorsAndSourceResolution()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        _ = ObsWebSocketClient.BuildWebSocketUri("localhost", 4455, useTls: true).Scheme.Should().Be("wss");

        ObsWebSocketClient disconnected = new();
        await using (disconnected.ConfigureAwait(false))
        {
            Func<Task> sendWhileOff = () => disconnected.SwitchSceneAsync("Main", ct);
            _ = await sendWhileOff.Should().ThrowAsync<InvalidOperationException>();
            _ = (await disconnected.TryResolveSceneItemSourceNameAsync("Main", 1, ct)).Should().BeNull();
        }

        await disconnected.DisposeAsync();

        EdgeObsServer server = await EdgeObsServer.StartAsync(ct);
        await using (server.ConfigureAwait(false))
        {
            ObsWebSocketClient client = new();
            await using (client.ConfigureAwait(false))
            {
                List<ObsSourceVisibilityChangedEventArgs> visEvents = [];
                TaskCompletionSource visTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
                client.SourceVisibilityChanged += (_, evt) =>
                {
                    visEvents.Add(evt);
                    if (visEvents.Count >= 1)
                    {
                        _ = visTcs.TrySetResult();
                    }
                };

                await client.ConnectAsync(ObsWebSocketClient.BuildWebSocketUri("127.0.0.1", server.Port, useTls: false), password: null, ct);

                // Non-text frame, malformed JSON, unknown op, malformed events, and unknown response ID are safely ignored.
                await server.SendRawBinaryAsync([1, 2, 3], ct);
                await server.SendRawTextAsync("[]", ct);
                await server.SendRawTextAsync("""{"op":99,"d":{}}""", ct);
                await server.SendRawTextAsync("""{"op":5,"d":{}}""", ct);
                await server.SendRawTextAsync("""{"op":5,"d":{"eventType":"  ","eventData":{}}}""", ct);
                await server.SendRawTextAsync("""{"op":5,"d":{"eventType":"CurrentProgramSceneChanged","eventData":"bad"}}""", ct);
                await server.SendRawTextAsync("""{"op":5,"d":{"eventType":"CurrentProgramSceneChanged","eventData":{"sceneName":""}}}""", ct);
                await server.SendRawTextAsync("""{"op":7,"d":{}}""", ct);
                await server.SendRawTextAsync("""{"op":7,"d":{"requestId":"unknown"}}""", ct);

                // Scene item source resolution populates cache from GetSceneItemList and reuses it.
                _ = (await client.TryResolveSceneItemSourceNameAsync("Main", 10, ct)).Should().Be("OverlayCam");
                _ = (await client.TryResolveSceneItemSourceNameAsync("Main", 10, ct)).Should().Be("OverlayCam");
                _ = (await client.TryResolveSceneItemSourceNameAsync("NoList", 1, ct)).Should().BeNull();
                _ = (await client.TryResolveSceneItemSourceNameAsync("", 1, ct)).Should().BeNull();

                // SceneItemEnableStateChanged without sourceName pulls "OverlayCam" from cache.
                await server.SendRawTextAsync("""{"op":5,"d":{"eventType":"SceneItemEnableStateChanged","eventData":{"sceneName":"Main","sceneItemId":10,"sceneItemEnabled":true}}}""", ct);
                await visTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
                _ = visEvents.Should().ContainSingle().Which.SourceName.Should().Be("OverlayCam");

                // Failed Op 7 RequestResponse throws ObsWebSocketRequestException with code and comment.
                Func<Task> failSwitch = () => client.SwitchSceneAsync("FAIL_SCENE", ct);
                ObsWebSocketRequestException thrown = (await failSwitch.Should().ThrowAsync<ObsWebSocketRequestException>()).Which;
                _ = thrown.StatusCode.Should().Be(600);
                _ = thrown.Comment.Should().Be("Scene missing");

                // Missing sceneItemId / sceneItemEnabled throw ObsWebSocketRequestException.
                Func<Task> badItemId = () => client.SetSourceVisibilityAsync("BAD_ID_SCENE", "Cam", true, ct);
                _ = await badItemId.Should().ThrowAsync<ObsWebSocketRequestException>();
                Func<Task> badEnabled = () => client.SetSourceVisibilityAsync("BAD_ENABLED_SCENE", "Cam", null, ct);
                _ = await badEnabled.Should().ThrowAsync<ObsWebSocketRequestException>();

                await client.CloseAsync(ct);
            }
        }
    }

    /// <summary>
    /// Verifies that an abrupt server disconnect faults pending request waiters via <c>FailPendingWaiters</c>.
    /// </summary>
    [Fact]
    [Trait("Member", "CloseAsync")]
    public async Task ObsWebSocketClient_WhenServerClosesMidRequest_FaultsPendingWaiter()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        EdgeObsServer server = await EdgeObsServer.StartAsync(ct, closeOnRequestType: "SetCurrentProgramScene");
        await using (server.ConfigureAwait(false))
        {
            ObsWebSocketClient client = new();
            await using (client.ConfigureAwait(false))
            {
                TaskCompletionSource disconnectedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
                client.Disconnected += (_, _) => _ = disconnectedTcs.TrySetResult();

                await client.ConnectAsync(ObsWebSocketClient.BuildWebSocketUri("127.0.0.1", server.Port, useTls: false), password: null, ct);

                Func<Task> request = () => client.SwitchSceneAsync("DropMe", ct);
                _ = await request.Should().ThrowAsync<WebSocketException>();
                await disconnectedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            }
        }
    }

    #endregion

    #region ObsWebSocketConnectionManager

    /// <summary>
    /// Verifies <see cref="ObsWebSocketConnectionManager"/> guard paths, hosted startup failure/reconnect backoff,
    /// source-name enrichment when missing, trigger dispatch error isolation, and clean stop/disposal.
    /// </summary>
    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task ObsWebSocketConnectionManager_CoversGuardsHostedStartupReconnectAndEventEnrichment()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();

        ObsWebSocketConnectionManager noStore = new();
        _ = noStore.GetStatus(workspaceId).State.Should().Be(ObsConnectionState.Disconnected);
        Func<Task> connectNoStore = () => noStore.ConnectWorkspaceAsync(workspaceId, ct);
        _ = await connectNoStore.Should().ThrowAsync<InvalidOperationException>();
        await noStore.DisconnectWorkspaceAsync(workspaceId, ct);
        Func<Task> switchOff = () => noStore.SwitchSceneAsync(workspaceId, "Main", ct);
        _ = await switchOff.Should().ThrowAsync<InvalidOperationException>();
        Func<Task> visOff = () => noStore.SetSourceVisibilityAsync(workspaceId, "Main", "Cam", true, ct);
        _ = await visOff.Should().ThrowAsync<InvalidOperationException>();
        Func<Task> hkOff = () => noStore.TriggerHotkeyAsync(workspaceId, "HK", ct);
        _ = await hkOff.Should().ThrowAsync<InvalidOperationException>();
        Func<Task> txtOff = () => noStore.SetTextGdiAsync(workspaceId, "Lbl", "hi", ct);
        _ = await txtOff.Should().ThrowAsync<InvalidOperationException>();
        noStore.Dispose();
        noStore.Dispose();

        InMemoryObsConnectionStore emptyStore = new();
        using ObsWebSocketConnectionManager missingCfg = new(emptyStore);
        Func<Task> connectMissing = () => missingCfg.ConnectWorkspaceAsync(workspaceId, ct);
        _ = await connectMissing.Should().ThrowAsync<InvalidOperationException>();

        // Hosted startup with an unreachable connection (AutoReconnect=true) logs and schedules reconnect, then stops cleanly.
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero));
        InMemoryObsConnectionStore failingStore = new();
        _ = await failingStore.UpsertAsync(new WorkspaceObsConnection
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Host = "127.0.0.1",
            Port = 1,
            UseTls = false,
            IsEnabled = true,
            AutoReconnect = true,
        }, cancellationToken: ct);

        using ObsWebSocketConnectionManager hostedFail = new(failingStore, triggerDispatcher: null, fakeTime, NullLogger<ObsWebSocketConnectionManager>.Instance);
        await hostedFail.StartAsync(ct);
        fakeTime.Advance(TimeSpan.FromSeconds(1));
        await Task.Delay(50, ct);
        await hostedFail.StopAsync(ct);

        // Connected manager exercising null triggerDispatcher, source-name enrichment via GetSceneItemList, and unexpected disconnect -> reconnect.
        EdgeObsServer server = await EdgeObsServer.StartAsync(ct);
        await using (server.ConfigureAwait(false))
        {
            InMemoryObsConnectionStore connStore = new();
            _ = await connStore.UpsertAsync(new WorkspaceObsConnection
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                Host = "127.0.0.1",
                Port = server.Port,
                UseTls = false,
                IsEnabled = true,
                AutoReconnect = true,
            }, cancellationToken: ct);

            TaskCompletionSource<ActionBlockTriggerEvent> enrichedVis = new(TaskCreationOptions.RunContinuationsAsynchronously);
            ThrowingTriggerDispatcher dispatcher = new(evt =>
            {
                if (evt.TriggerId == BuiltInTriggerIds.ObsSourceVisibilityChanged)
                {
                    _ = enrichedVis.TrySetResult(evt);
                }
            });

            using ObsWebSocketConnectionManager manager = new(connStore, dispatcher, fakeTime, NullLogger<ObsWebSocketConnectionManager>.Instance);
            await manager.ConnectWorkspaceAsync(workspaceId, ct);

            await server.SendRawTextAsync("""{"op":5,"d":{"eventType":"CurrentProgramSceneChanged","eventData":{"sceneName":"Main"}}}""", ct);
            await server.SendRawTextAsync("""{"op":5,"d":{"eventType":"SceneItemEnableStateChanged","eventData":{"sceneName":"Main","sceneItemId":10,"sceneItemEnabled":false}}}""", ct);

            ActionBlockTriggerEvent visEvt = await enrichedVis.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            _ = visEvt.Payload["source_name"].Should().Be("OverlayCam");

            await server.CloseActiveSocketAsync(ct);
            await WaitForStateAsync(manager, workspaceId, ObsConnectionState.Reconnecting, ct);
            fakeTime.Advance(TimeSpan.FromSeconds(1));
            await WaitForStateAsync(manager, workspaceId, ObsConnectionState.Connected, ct);

            await manager.StopAsync(ct);
        }

        // Null triggerDispatcher ignores events cleanly.
        EdgeObsServer silentServer = await EdgeObsServer.StartAsync(ct);
        await using (silentServer.ConfigureAwait(false))
        {
            InMemoryObsConnectionStore connStore = new();
            _ = await connStore.UpsertAsync(new WorkspaceObsConnection
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                Host = "127.0.0.1",
                Port = silentServer.Port,
                UseTls = false,
                IsEnabled = true,
                AutoReconnect = false,
            }, cancellationToken: ct);

            using ObsWebSocketConnectionManager noDispatch = new(connStore, triggerDispatcher: null, fakeTime);
            await noDispatch.ConnectWorkspaceAsync(workspaceId, ct);
            await silentServer.SendRawTextAsync("""{"op":5,"d":{"eventType":"CurrentProgramSceneChanged","eventData":{"sceneName":"Silent"}}}""", ct);
            await silentServer.SendRawTextAsync("""{"op":5,"d":{"eventType":"SceneItemEnableStateChanged","eventData":{"sceneName":"Silent","sceneItemId":1,"sceneItemEnabled":true}}}""", ct);
            await WaitForSceneNameAsync(noDispatch, workspaceId, "Silent", ct);
            await silentServer.CloseActiveSocketAsync(ct);
            await WaitForStateAsync(noDispatch, workspaceId, ObsConnectionState.Disconnected, ct);
        }
    }

    #endregion

    /// <summary>
    /// Waits deterministically until the manager status reaches <paramref name="expectedState"/>.
    /// </summary>
    private static async Task WaitForStateAsync(ObsWebSocketConnectionManager manager, Guid workspaceId, ObsConnectionState expectedState, CancellationToken ct)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (manager.GetStatus(workspaceId).State == expectedState)
            {
                return;
            }

            await Task.Delay(15, ct).ConfigureAwait(false);
        }

        _ = manager.GetStatus(workspaceId).State.Should().Be(expectedState);
    }

    /// <summary>
    /// Waits deterministically until the manager observes <paramref name="expectedScene"/>.
    /// </summary>
    private static async Task WaitForSceneNameAsync(ObsWebSocketConnectionManager manager, Guid workspaceId, string expectedScene, CancellationToken ct)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (manager.GetStatus(workspaceId).CurrentSceneName == expectedScene)
            {
                return;
            }

            await Task.Delay(15, ct).ConfigureAwait(false);
        }

        _ = manager.GetStatus(workspaceId).CurrentSceneName.Should().Be(expectedScene);
    }

    /// <summary>
    /// Stub <see cref="IActionExecutionContext"/> for testing OBS action handlers.
    /// </summary>
    private sealed class StubActionContext(Guid workspaceId, bool dryRun, IServiceProvider? serviceProvider) : IActionExecutionContext
    {
        /// <summary>
        /// Mutable flow variable store.
        /// </summary>
        private readonly Dictionary<string, string> _variables = new(StringComparer.OrdinalIgnoreCase);

        /// <inheritdoc/>
        public Guid WorkspaceId { get; } = workspaceId;

        /// <inheritdoc/>
        public Guid ExecutionId { get; } = Guid.CreateVersion7();

        /// <inheritdoc/>
        public int CallDepth => 0;

        /// <inheritdoc/>
        public IReadOnlyList<Guid> ActiveTaskStack => [];

        /// <inheritdoc/>
        public string PlatformId => "twitch";

        /// <inheritdoc/>
        public string ChannelId => "c1";

        /// <inheritdoc/>
        public bool DryRun { get; } = dryRun;

        /// <inheritdoc/>
        public PlatformUserIdentity ActorIdentity { get; } = new("twitch", "user-1", "User 1", PlatformUserDesignations.None);

        /// <inheritdoc/>
        public TimeProvider TimeProvider => TimeProvider.System;

        /// <inheritdoc/>
        public IServiceProvider? ServiceProvider { get; } = serviceProvider;

        /// <inheritdoc/>
        public IReadOnlyDictionary<string, string> Variables => this._variables;

        /// <inheritdoc/>
        public ValueTask<string> ResolveTemplateAsync(string? templateText, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(templateText ?? string.Empty);

        /// <inheritdoc/>
        public void SetVariable(string name, string value) =>
            this._variables[name] = value;

        /// <inheritdoc/>
        public bool TryGetVariable(string name, out string? value) =>
            this._variables.TryGetValue(name, out value);

        /// <inheritdoc/>
        public ValueTask<bool> EvaluateConditionAsync(ActionBlockConditionGroup? condition, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask DelayAsync(TimeSpan duration, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask SendOutboundMessageAsync(string messageTemplate, string? platformId, string? channelId, OutboundTargetScope targetScope, CommandDeliveryMode deliveryMode, string? replyToMessageId, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask ExecuteIfAsync(ActionBlockConditionGroup condition, IReadOnlyList<ActionBlock> thenBlocks, IReadOnlyList<ActionBlock>? elseBlocks, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask PerformSubTaskAsync(Guid targetTaskId, IReadOnlyDictionary<string, string> arguments, string? resultVariablePrefix, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask SetProfileEnabledAsync(Guid targetProfileId, bool isEnabled, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask InvokePlatformActionAsync(string actionId, IReadOnlyDictionary<string, string> parameters, string? outputVariableName, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask InvokeScriptAsync(Guid scriptId, string? entryFunction, IReadOnlyDictionary<string, string>? arguments, string? outputVariableName, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }

    /// <summary>
    /// Trigger dispatcher invoking a callback and throwing to verify exception isolation.
    /// </summary>
    private sealed class ThrowingTriggerDispatcher(Action<ActionBlockTriggerEvent> onEvent) : IActionBlockTriggerDispatcher
    {
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<ActionExecutionTrace>> DispatchEventTriggerAsync(ActionBlockTriggerEvent triggerEvent, CancellationToken cancellationToken = default)
        {
            onEvent(triggerEvent);
            throw new InvalidOperationException("Simulated dispatch failure.");
        }

        /// <inheritdoc/>
        public void RecordStreamStatusChange(Guid workspaceId, bool isLive)
        {
        }

        /// <inheritdoc/>
        public ValueTask<int> EvaluateDueSchedulesAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(0);
    }

    /// <summary>
    /// In-memory <see cref="IObsConnectionStore"/>.
    /// </summary>
    private sealed class InMemoryObsConnectionStore : IObsConnectionStore
    {
        /// <summary>
        /// Stored connection tuples keyed by workspace ID.
        /// </summary>
        private readonly ConcurrentDictionary<Guid, (WorkspaceObsConnection Config, string? Password)> _entries = new();

        /// <inheritdoc/>
        public ValueTask<WorkspaceObsConnection?> GetByWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._entries.TryGetValue(workspaceId, out (WorkspaceObsConnection Config, string? Password) entry) ? entry.Config : null);
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceObsConnection>> GetAllEnabledAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceObsConnection>>([.. this._entries.Values.Where(static x => x.Config.IsEnabled).Select(static x => x.Config)]);
        /// <inheritdoc/>
        public ValueTask<string?> GetDecryptedPasswordAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._entries.TryGetValue(workspaceId, out (WorkspaceObsConnection Config, string? Password) entry) ? entry.Password : null);
        /// <inheritdoc/>
        public ValueTask<WorkspaceObsConnection> UpsertAsync(WorkspaceObsConnection connection, string? plaintextPassword = null, bool clearPassword = false, CancellationToken cancellationToken = default)
        {
            this._entries[connection.WorkspaceId] = (connection, clearPassword ? null : plaintextPassword);
            return ValueTask.FromResult(connection);
        }
        /// <inheritdoc/>
        public ValueTask<bool> DeleteByWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._entries.TryRemove(workspaceId, out _));
    }

    /// <summary>
    /// Ephemeral Kestrel WebSocket mock server exercising protocol edge cases.
    /// </summary>
    private sealed class EdgeObsServer : IAsyncDisposable
    {
        /// <summary>
        /// Underlying Kestrel host application.
        /// </summary>
        private readonly WebApplication _app;

        /// <summary>
        /// Optional request type causing an abrupt socket close.
        /// </summary>
        private readonly string? _closeOnRequestType;

        /// <summary>
        /// Most recently accepted client socket.
        /// </summary>
        private WebSocket? _activeSocket;

        /// <summary>
        /// Gets the bound loopback port.
        /// </summary>
        public int Port { get; }

        /// <summary>
        /// Initializes a new instance of the <see cref="EdgeObsServer"/> class.
        /// </summary>
        private EdgeObsServer(WebApplication app, int port, string? closeOnRequestType)
        {
            this._app = app;
            this.Port = port;
            this._closeOnRequestType = closeOnRequestType;
        }

        /// <summary>
        /// Starts the ephemeral loopback WebSocket server.
        /// </summary>
        public static async Task<EdgeObsServer> StartAsync(CancellationToken cancellationToken, string? closeOnRequestType = null)
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            _ = builder.WebHost.UseKestrel(static options => options.Listen(IPAddress.Loopback, 0));
            WebApplication app = builder.Build();
            _ = app.UseWebSockets();

            EdgeObsServer? holder = null;
            _ = app.Map("/", async context =>
            {
                if (!context.WebSockets.IsWebSocketRequest)
                {
                    context.Response.StatusCode = StatusCodes.Status400BadRequest;
                    return;
                }

                using WebSocket socket = await context.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
                await holder!.HandleClientAsync(socket, context.RequestAborted).ConfigureAwait(false);
            });

            await app.StartAsync(cancellationToken).ConfigureAwait(false);
            string address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            int port = new Uri(address).Port;
            holder = new EdgeObsServer(app, port, closeOnRequestType);
            return holder;
        }

        /// <summary>
        /// Sends a raw UTF-8 text frame to the active client socket.
        /// </summary>
        public async Task SendRawTextAsync(string json, CancellationToken cancellationToken)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(json);
            await this._activeSocket!.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Sends a raw binary frame to the active client socket.
        /// </summary>
        public async Task SendRawBinaryAsync(byte[] payload, CancellationToken cancellationToken) =>
            await this._activeSocket!.SendAsync(payload, WebSocketMessageType.Binary, endOfMessage: true, cancellationToken).ConfigureAwait(false);

        /// <summary>
        /// Closes the active client socket to simulate an unexpected disconnect.
        /// </summary>
        public async Task CloseActiveSocketAsync(CancellationToken cancellationToken)
        {
            if (this._activeSocket is { State: WebSocketState.Open } socket)
            {
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "Simulated drop", cancellationToken).ConfigureAwait(false);
            }
        }

        /// <inheritdoc/>
        public async ValueTask DisposeAsync() => await this._app.DisposeAsync().ConfigureAwait(false);

        /// <summary>
        /// Handles one connected WebSocket client session.
        /// </summary>
        private async Task HandleClientAsync(WebSocket socket, CancellationToken cancellationToken)
        {
            this._activeSocket = socket;
            await SendJsonAsync(socket, new { op = 0, d = new { obsWebSocketVersion = "5.4.2", rpcVersion = 1, authentication = new { challenge = "", salt = "" } } }, cancellationToken).ConfigureAwait(false);

            byte[] buffer = new byte[4096];
            while (!cancellationToken.IsCancellationRequested && socket.State == WebSocketState.Open)
            {
                WebSocketReceiveResult result = await socket.ReceiveAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return;
                }

                using JsonDocument doc = JsonDocument.Parse(buffer.AsMemory(0, result.Count));
                JsonElement root = doc.RootElement;
                int op = root.GetProperty("op").GetInt32();
                JsonElement d = root.GetProperty("d");

                if (op == 1)
                {
                    await SendJsonAsync(socket, new { op = 2, d = new { negotiatedRpcVersion = 1 } }, cancellationToken).ConfigureAwait(false);
                }
                else if (op == 6)
                {
                    string requestType = d.GetProperty("requestType").GetString()!;
                    string requestId = d.GetProperty("requestId").GetString()!;
                    JsonElement requestData = d.TryGetProperty("requestData", out JsonElement rd) ? rd : default;

                    if (string.Equals(requestType, this._closeOnRequestType, StringComparison.Ordinal))
                    {
                        await socket.CloseOutputAsync(WebSocketCloseStatus.InternalServerError, "Dropped", cancellationToken).ConfigureAwait(false);
                        return;
                    }

                    string sceneName = requestData.ValueKind == JsonValueKind.Object && requestData.TryGetProperty("sceneName", out JsonElement sn)
                        ? sn.GetString() ?? string.Empty
                        : string.Empty;

                    if (requestType == "SetCurrentProgramScene" && sceneName == "FAIL_SCENE")
                    {
                        await SendJsonAsync(socket, new { op = 7, d = new { REQUESTID = requestId, REQUESTSTATUS = new { result = false, code = 600, comment = "Scene missing" } } }, cancellationToken).ConfigureAwait(false);
                        continue;
                    }

                    object? responseData = requestType switch
                    {
                        "GetSceneItemList" when sceneName == "Main" => new { sceneItems = new object[] { "bad-entry", new { sceneItemId = 10L, sourceName = "OverlayCam" } } },
                        "GetSceneItemList" => new { },
                        "GetSceneItemId" when sceneName == "BAD_ID_SCENE" => new { },
                        "GetSceneItemId" => new { sceneItemId = 10L },
                        "GetSceneItemEnabled" => new { },
                        _ => null,
                    };

                    await SendJsonAsync(socket, new { op = 7, d = new { requestType, requestId, requestStatus = new { result = true, code = 100 }, responseData } }, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        /// <summary>
        /// Serializes and sends a JSON object as a WebSocket text message.
        /// </summary>
        private static async Task SendJsonAsync(WebSocket socket, object payload, CancellationToken cancellationToken)
        {
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(payload);
            await socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, cancellationToken).ConfigureAwait(false);
        }
    }
}
