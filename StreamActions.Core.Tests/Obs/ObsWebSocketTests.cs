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

using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Actions;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Obs;
using StreamActions.Core.Overlays;
using StreamActions.Core.Permissions;
using StreamActions.Core.Templates;
using StreamActions.Core.Tests.Commands;
using StreamActions.Core.Triggers;
using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Xunit;

namespace StreamActions.Core.Tests.Obs;

/// <summary>
/// Ephemeral Kestrel WebSocket v5 mock server tests for <see cref="ObsWebSocketClient"/>,
/// <see cref="ObsWebSocketConnectionManager"/>, <c>obs.*</c> Action Blocks, inbound OBS triggers,
/// and <c>overlay.pause_queue</c> / <c>overlay.resume_queue</c>.
/// </summary>
public sealed class ObsWebSocketTests
{
    #region ConnectAsync

    [Fact]
    [Trait("Member", "ConnectAsync")]
    public async Task ConnectAsyncWithSha256AuthenticationCompletesHandshakeAndExecutesAllObsActionBlocks()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        const string password = "obs-super-secret-pass";

        MockObsServer server = await MockObsServer.StartAsync(
            requireAuth: true,
            expectedPassword: password,
            initialSourceEnabled: false,
            ct);
        await using (server.ConfigureAwait(false))
        {

            Guid workspaceId = CommandTestHarness.DefaultWorkspaceId;
            InMemoryObsConnectionStore connectionStore = new();
            _ = await connectionStore.UpsertAsync(new WorkspaceObsConnection
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                Host = "127.0.0.1",
                Port = server.Port,
                UseTls = false,
                IsEnabled = true,
                AutoReconnect = false,
            }, password, cancellationToken: ct);

            using ObsWebSocketConnectionManager manager = new(connectionStore);
            await manager.ConnectWorkspaceAsync(workspaceId, ct);

            ObsConnectionStatus status = manager.GetStatus(workspaceId);
            _ = status.State.Should().Be(ObsConnectionState.Connected);
            _ = status.Port.Should().Be(server.Port);
            _ = server.ReceivedEventSubscriptions.Should().Be((1 << 2) | (1 << 7));

            // Build DI-backed ActionFlowRunner with all obs.* handlers resolved via ServiceProvider.
            using ObsActionTestRig rig = new(manager);

            WorkspaceActionBlockTask obsTask = new()
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                Name = "OBS Automation Flow",
                Blocks =
                [
                    new PlatformActionBlock("obs.switch_scene", new Dictionary<string, string> { ["sceneName"] = "BRB" }),
                new PlatformActionBlock("obs.toggle_source", new Dictionary<string, string>
                {
                    ["sceneName"] = "BRB",
                    ["sourceName"] = "Webcam",
                    ["enabled"] = "toggle",
                }, OutputVariableName: "toggledState"),
                new PlatformActionBlock("obs.toggle_source", new Dictionary<string, string>
                {
                    ["sceneName"] = "BRB",
                    ["sourceName"] = "Webcam",
                    ["enabled"] = "false",
                }, OutputVariableName: "forcedOffState"),
                new PlatformActionBlock("obs.trigger_hotkey", new Dictionary<string, string> { ["hotkeyName"] = "OBSBasic.StartReplayBuffer" }),
                new PlatformActionBlock("obs.set_text_gdi", new Dictionary<string, string>
                {
                    ["inputName"] = "NowPlayingLabel",
                    ["text"] = "Synthwave Mix #4",
                }),
            ],
            };

            ActionExecutionTrace trace = await rig.FlowRunner.ExecuteAsync(
                new ActionExecutionRequest
                {
                    WorkspaceId = workspaceId,
                    PlatformId = "twitch",
                    TaskOverride = obsTask,
                },
                ct);

            _ = trace.Succeeded.Should().BeTrue();
            _ = trace.FinalVariables["toggledState"].Should().Be("true");
            _ = trace.FinalVariables["forcedOffState"].Should().Be("false");

            _ = server.RecordedRequests.Should().Contain(r => r.RequestType == "SetCurrentProgramScene" && r.DataJson.Contains("BRB", StringComparison.Ordinal));
            _ = server.RecordedRequests.Should().Contain(r => r.RequestType == "GetSceneItemId" && r.DataJson.Contains("Webcam", StringComparison.Ordinal));
            _ = server.RecordedRequests.Should().Contain(r => r.RequestType == "GetSceneItemEnabled");
            _ = server.RecordedRequests.Should().Contain(r => r.RequestType == "SetSceneItemEnabled" && r.DataJson.Contains("true", StringComparison.Ordinal));
            _ = server.RecordedRequests.Should().Contain(r => r.RequestType == "SetSceneItemEnabled" && r.DataJson.Contains("false", StringComparison.Ordinal));
            _ = server.RecordedRequests.Should().Contain(r => r.RequestType == "TriggerHotkeyByName" && r.DataJson.Contains("OBSBasic.StartReplayBuffer", StringComparison.Ordinal));
            _ = server.RecordedRequests.Should().Contain(r =>
                r.RequestType == "SetInputSettings"
                && r.DataJson.Contains("NowPlayingLabel", StringComparison.Ordinal)
                && r.DataJson.Contains("Synthwave Mix #4", StringComparison.Ordinal)
                && r.DataJson.Contains("\"overlay\":true", StringComparison.Ordinal));

            await manager.DisconnectWorkspaceAsync(workspaceId, ct);
            _ = manager.GetStatus(workspaceId).State.Should().Be(ObsConnectionState.Disconnected);
        }
    }

    [Fact]
    [Trait("Member", "ConnectAsync")]
    public async Task ConnectAsyncWithoutAuthenticationIdentifiesCleanly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        MockObsServer server = await MockObsServer.StartAsync(
            requireAuth: false,
            expectedPassword: null,
            initialSourceEnabled: true,
            ct);
        await using (server.ConfigureAwait(false))
        {
            ObsWebSocketClient client = new();
            await using (client.ConfigureAwait(false))
            {
                await client.ConnectAsync(ObsWebSocketClient.BuildWebSocketUri("127.0.0.1", server.Port, useTls: false), password: null, ct);

                _ = client.IsConnected.Should().BeTrue();
                await client.SwitchSceneAsync("Starting Soon", ct);
                _ = server.RecordedRequests.Should().ContainSingle(r => r.RequestType == "SetCurrentProgramScene");
            }
        }
    }

    [Fact]
    [Trait("Member", "ConnectAsync")]
    public async Task ConnectAsyncWithWrongPasswordThrowsAndMarksStatusFailed()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        MockObsServer server = await MockObsServer.StartAsync(
            requireAuth: true,
            expectedPassword: "correct-password",
            initialSourceEnabled: true,
            ct);
        await using (server.ConfigureAwait(false))
        {

            Guid workspaceId = CommandTestHarness.DefaultWorkspaceId;
            InMemoryObsConnectionStore connectionStore = new();
            _ = await connectionStore.UpsertAsync(new WorkspaceObsConnection
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                Host = "127.0.0.1",
                Port = server.Port,
                UseTls = false,
                IsEnabled = true,
                AutoReconnect = false,
            }, "wrong-password", cancellationToken: ct);

            using ObsWebSocketConnectionManager manager = new(connectionStore);

            Func<Task> connect = () => manager.ConnectWorkspaceAsync(workspaceId, ct);
            _ = await connect.Should().ThrowAsync<Exception>();

            ObsConnectionStatus status = manager.GetStatus(workspaceId);
            _ = status.State.Should().Be(ObsConnectionState.Failed);
            _ = status.LastError.Should().NotBeNullOrWhiteSpace();
        }
    }

    #endregion

    #region InboundEventsAndOverlayQueue

    [Fact]
    [Trait("Member", "DispatchEventTriggerAsync")]
    public async Task InboundObsEventsSceneChangedAndSourceVisibilityChangedFireProfilesTogglingOverlayQueueSceneRuleHold()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        MockObsServer server = await MockObsServer.StartAsync(
            requireAuth: false,
            expectedPassword: null,
            initialSourceEnabled: true,
            ct);
        await using (server.ConfigureAwait(false))
        {

            Guid workspaceId = CommandTestHarness.DefaultWorkspaceId;
            FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero));
            InMemoryAnnouncementQueueService queueService = new(timeProvider: fakeTime);
            using TimedAnnouncementQueueScheduler scheduler = new(queueService, fakeTime);

            InMemoryObsConnectionStore connectionStore = new();
            _ = await connectionStore.UpsertAsync(new WorkspaceObsConnection
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                Host = "127.0.0.1",
                Port = server.Port,
                IsEnabled = true,
                AutoReconnect = false,
            }, cancellationToken: ct);

            using ObsActionTestRig rig = new(obsService: null, queueService: queueService, queueScheduler: scheduler, fakeTime: fakeTime);

            // Create profiles:
            // 1. On obs.scene_changed when scene_name == "BRB" -> overlay.pause_queue (SceneRule)
            // 2. On obs.scene_changed when scene_name == "Gameplay" -> overlay.resume_queue (SceneRule)
            // 3. On obs.source_visibility_changed -> capture outputs in variable + pause channel "vip-alerts" for 5m
            WorkspaceActionBlockTask pauseTask = await rig.ActionBlockStore.UpsertTaskAsync(new WorkspaceActionBlockTask
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                Name = "Pause Queue on BRB",
                IsEnabled = true,
                Blocks =
                [
                    new PlatformActionBlock("overlay.pause_queue", new Dictionary<string, string> { ["reason"] = "SceneRule" }),
            ],
            }, ct);

            WorkspaceActionBlockTask resumeTask = await rig.ActionBlockStore.UpsertTaskAsync(new WorkspaceActionBlockTask
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                Name = "Resume Queue on Gameplay",
                IsEnabled = true,
                Blocks =
                [
                    new PlatformActionBlock("overlay.resume_queue", new Dictionary<string, string> { ["reason"] = "SceneRule" }),
            ],
            }, ct);

            WorkspaceActionBlockTask sourceVisTask = await rig.ActionBlockStore.UpsertTaskAsync(new WorkspaceActionBlockTask
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                Name = "Source Visibility Channel Pause",
                IsEnabled = true,
                Blocks =
                [
                    new PlatformActionBlock("overlay.pause_queue", new Dictionary<string, string>
                {
                    ["reason"] = "SceneRule",
                    ["channel"] = "vip-alerts",
                    ["duration"] = "5m",
                }),
            ],
            }, ct);

            _ = await rig.ActionBlockStore.UpsertProfileAsync(new WorkspaceActionBlockProfile
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                Name = "Pause On BRB Scene",
                IsEnabled = true,
                AttachedTaskId = pauseTask.Id,
                Trigger = new ProfileTriggerDefinition { TriggerId = BuiltInTriggerIds.ObsSceneChanged, PlatformId = "obs" },
                Predicates = new ActionBlockConditionGroup([new("scene_name", ActionBlockComparisonOperator.Equals, "BRB")]),
            }, ct);

            _ = await rig.ActionBlockStore.UpsertProfileAsync(new WorkspaceActionBlockProfile
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                Name = "Resume On Gameplay Scene",
                IsEnabled = true,
                AttachedTaskId = resumeTask.Id,
                Trigger = new ProfileTriggerDefinition { TriggerId = BuiltInTriggerIds.ObsSceneChanged, PlatformId = "obs" },
                Predicates = new ActionBlockConditionGroup([new("scene_name", ActionBlockComparisonOperator.Equals, "Gameplay")]),
            }, ct);

            _ = await rig.ActionBlockStore.UpsertProfileAsync(new WorkspaceActionBlockProfile
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                Name = "Source Visibility Trigger Profile",
                IsEnabled = true,
                AttachedTaskId = sourceVisTask.Id,
                Trigger = new ProfileTriggerDefinition { TriggerId = BuiltInTriggerIds.ObsSourceVisibilityChanged, PlatformId = "obs" },
                Predicates = new ActionBlockConditionGroup([new("source_name", ActionBlockComparisonOperator.Equals, "PrivacyScreen")]),
            }, ct);

            TaskCompletionSource<ActionBlockTriggerEvent> brbDispatched = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource<ActionBlockTriggerEvent> gameplayDispatched = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource<ActionBlockTriggerEvent> sourceVisDispatched = new(TaskCreationOptions.RunContinuationsAsynchronously);

            InterceptingTriggerDispatcher interceptingDispatcher = new(
                rig.TriggerDispatcher,
                evt =>
                {
                    if (evt.TriggerId == BuiltInTriggerIds.ObsSceneChanged && evt.Payload.GetValueOrDefault("scene_name") == "BRB")
                    {
                        _ = brbDispatched.TrySetResult(evt);
                    }
                    else if (evt.TriggerId == BuiltInTriggerIds.ObsSceneChanged && evt.Payload.GetValueOrDefault("scene_name") == "Gameplay")
                    {
                        _ = gameplayDispatched.TrySetResult(evt);
                    }
                    else if (evt.TriggerId == BuiltInTriggerIds.ObsSourceVisibilityChanged)
                    {
                        _ = sourceVisDispatched.TrySetResult(evt);
                    }
                });

            using ObsWebSocketConnectionManager manager = new(connectionStore, interceptingDispatcher, fakeTime);
            await manager.ConnectWorkspaceAsync(workspaceId, ct);

            // 1. Scene changes to BRB -> pauses SceneRule hold on global queue.
            await server.SendEventAsync("CurrentProgramSceneChanged", new { sceneName = "BRB" }, ct);
            ActionBlockTriggerEvent brbEvt = await brbDispatched.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            _ = brbEvt.Payload["previous_scene_name"].Should().BeEmpty();

            QueuePauseReason holdAfterBrb = await queueService.GetActiveHoldReasonsAsync(workspaceId, AnnouncementHoldScope.All, cancellationToken: ct);
            _ = holdAfterBrb.Should().HaveFlag(QueuePauseReason.SceneRule);

            // 2. Scene changes from BRB -> Gameplay -> previous_scene_name == "BRB", resumes SceneRule hold.
            await server.SendEventAsync("CurrentProgramSceneChanged", new { sceneName = "Gameplay" }, ct);
            ActionBlockTriggerEvent gameplayEvt = await gameplayDispatched.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            _ = gameplayEvt.Payload["previous_scene_name"].Should().Be("BRB");

            QueuePauseReason holdAfterGameplay = await queueService.GetActiveHoldReasonsAsync(workspaceId, AnnouncementHoldScope.All, cancellationToken: ct);
            _ = holdAfterGameplay.Should().Be(QueuePauseReason.None);

            // 3. SceneItemEnableStateChanged -> dispatches obs.source_visibility_changed with outputs & triggers 5m channel hold.
            await server.SendEventAsync(
                "SceneItemEnableStateChanged",
                new { sceneName = "Gameplay", sceneItemId = 42, sourceName = "PrivacyScreen", sceneItemEnabled = true },
                ct);
            ActionBlockTriggerEvent visEvt = await sourceVisDispatched.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            _ = visEvt.Payload["scene_name"].Should().Be("Gameplay");
            _ = visEvt.Payload["scene_item_id"].Should().Be("42");
            _ = visEvt.Payload["source_name"].Should().Be("PrivacyScreen");
            _ = visEvt.Payload["is_enabled"].Should().Be("true");

            QueuePauseReason channelHold = await queueService.GetActiveHoldReasonsAsync(workspaceId, AnnouncementHoldScope.Channel, "vip-alerts", ct);
            _ = channelHold.Should().HaveFlag(QueuePauseReason.SceneRule);

            QueuePauseReason otherChannelHold = await queueService.GetActiveHoldReasonsAsync(workspaceId, AnnouncementHoldScope.Channel, "main-alerts", ct);
            _ = otherChannelHold.Should().Be(QueuePauseReason.None);

            // Advance FakeTimeProvider by 5 minutes -> channel hold automatically clears!
            fakeTime.Advance(TimeSpan.FromMinutes(5));
            QueuePauseReason expiredChannelHold = await queueService.GetActiveHoldReasonsAsync(workspaceId, AnnouncementHoldScope.Channel, "vip-alerts", ct);
            _ = expiredChannelHold.Should().Be(QueuePauseReason.None);

            await manager.DisconnectWorkspaceAsync(workspaceId, ct);
        }
    }

    #endregion

    #region TestInfrastructure

    private sealed record RecordedObsRequest(string RequestType, string RequestId, string DataJson);

    private sealed class MockObsServer : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly bool _requireAuth;
        private readonly string? _expectedPassword;
        private readonly bool _initialSourceEnabled;
        private WebSocket? _activeSocket;

        public int Port { get; }
        public int? ReceivedEventSubscriptions { get; private set; }
        public ConcurrentQueue<RecordedObsRequest> RecordedRequests { get; } = new();

        private MockObsServer(WebApplication app, int port, bool requireAuth, string? expectedPassword, bool initialSourceEnabled)
        {
            this._app = app;
            this.Port = port;
            this._requireAuth = requireAuth;
            this._expectedPassword = expectedPassword;
            this._initialSourceEnabled = initialSourceEnabled;
        }

        public static async Task<MockObsServer> StartAsync(
            bool requireAuth,
            string? expectedPassword,
            bool initialSourceEnabled,
            CancellationToken cancellationToken)
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            _ = builder.WebHost.UseKestrel(static options => options.Listen(IPAddress.Loopback, 0));
            WebApplication app = builder.Build();
            _ = app.UseWebSockets();

            MockObsServer? holder = null;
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
            holder = new MockObsServer(app, port, requireAuth, expectedPassword, initialSourceEnabled);
            return holder;
        }

        public async Task SendEventAsync(string eventType, object eventData, CancellationToken cancellationToken)
        {
            if (this._activeSocket is not { State: WebSocketState.Open } socket)
            {
                throw new InvalidOperationException("No active mock OBS WebSocket client connected.");
            }

            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new
            {
                op = 5,
                d = new
                {
                    eventType,
                    eventData,
                },
            });
            await socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, cancellationToken).ConfigureAwait(false);
        }

        public async ValueTask DisposeAsync() => await this._app.DisposeAsync().ConfigureAwait(false);

        private async Task HandleClientAsync(WebSocket socket, CancellationToken cancellationToken)
        {
            this._activeSocket = socket;
            const string challenge = "mock-challenge-xyz";
            const string salt = "mock-salt-123";

            object helloPayload = this._requireAuth
                ? new
                {
                    op = 0,
                    d = new
                    {
                        obsWebSocketVersion = "5.4.2",
                        rpcVersion = 1,
                        authentication = new { challenge, salt },
                    },
                }
                : new
                {
                    op = 0,
                    d = new
                    {
                        obsWebSocketVersion = "5.4.2",
                        rpcVersion = 1,
                    },
                };

            await SendJsonAsync(socket, helloPayload, cancellationToken).ConfigureAwait(false);

            bool sourceEnabled = this._initialSourceEnabled;
            byte[] buffer = new byte[8192];
            using MemoryStream ms = new();

            while (!cancellationToken.IsCancellationRequested && socket.State == WebSocketState.Open)
            {
                ms.SetLength(0);
                WebSocketReceiveResult result;
                do
                {
                    result = await socket.ReceiveAsync(buffer, cancellationToken).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        return;
                    }

                    if (result.Count > 0)
                    {
                        await ms.WriteAsync(buffer.AsMemory(0, result.Count), cancellationToken).ConfigureAwait(false);
                    }
                }
                while (!result.EndOfMessage);

                using JsonDocument doc = JsonDocument.Parse(ms.GetBuffer().AsMemory(0, (int)ms.Length));
                JsonElement root = doc.RootElement;
                int op = root.GetProperty("op").GetInt32();
                JsonElement d = root.GetProperty("d");

                if (op == 1)
                {
                    if (d.TryGetProperty("eventSubscriptions", out JsonElement subElem))
                    {
                        this.ReceivedEventSubscriptions = subElem.GetInt32();
                    }

                    if (this._requireAuth)
                    {
                        string? clientAuth = d.TryGetProperty("authentication", out JsonElement authElem) ? authElem.GetString() : null;
                        string expectedAuth = ComputeExpectedAuth(this._expectedPassword ?? string.Empty, salt, challenge);
                        if (!string.Equals(clientAuth, expectedAuth, StringComparison.Ordinal))
                        {
                            await socket.CloseAsync((WebSocketCloseStatus)4009, "Authentication failed.", cancellationToken).ConfigureAwait(false);
                            return;
                        }
                    }

                    await SendJsonAsync(socket, new { op = 2, d = new { negotiatedRpcVersion = 1 } }, cancellationToken).ConfigureAwait(false);
                }
                else if (op == 6)
                {
                    string requestType = d.GetProperty("requestType").GetString()!;
                    string requestId = d.GetProperty("requestId").GetString()!;
                    JsonElement requestData = d.TryGetProperty("requestData", out JsonElement rd) ? rd : default;
                    string dataJson = requestData.ValueKind == JsonValueKind.Undefined ? "{}" : requestData.GetRawText();

                    this.RecordedRequests.Enqueue(new RecordedObsRequest(requestType, requestId, dataJson));

                    object? responseData = requestType switch
                    {
                        "GetSceneItemId" => new { sceneItemId = 77L },
                        "GetSceneItemEnabled" => new { sceneItemEnabled = sourceEnabled },
                        "SetSceneItemEnabled" => UpdateSourceEnabled(requestData, ref sourceEnabled),
                        _ => null,
                    };

                    await SendJsonAsync(
                        socket,
                        new
                        {
                            op = 7,
                            d = new
                            {
                                requestType,
                                requestId,
                                requestStatus = new { result = true, code = 100 },
                                responseData,
                            },
                        },
                        cancellationToken).ConfigureAwait(false);
                }
            }
        }

        private static object? UpdateSourceEnabled(JsonElement requestData, ref bool sourceEnabled)
        {
            if (requestData.ValueKind == JsonValueKind.Object
                && requestData.TryGetProperty("sceneItemEnabled", out JsonElement enabledElem))
            {
                sourceEnabled = enabledElem.GetBoolean();
            }

            return null;
        }

        private static string ComputeExpectedAuth(string password, string salt, string challenge)
        {
            byte[] secret = SHA256.HashData(Encoding.UTF8.GetBytes(password + salt));
            string secretB64 = Convert.ToBase64String(secret);
            byte[] auth = SHA256.HashData(Encoding.UTF8.GetBytes(secretB64 + challenge));
            return Convert.ToBase64String(auth);
        }

        private static async Task SendJsonAsync(WebSocket socket, object payload, CancellationToken cancellationToken)
        {
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(payload);
            await socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, cancellationToken).ConfigureAwait(false);
        }
    }

    private sealed class InMemoryObsConnectionStore : IObsConnectionStore
    {
        private readonly ConcurrentDictionary<Guid, (WorkspaceObsConnection Config, string? Password)> _entries = new();

        public ValueTask<WorkspaceObsConnection?> GetByWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._entries.TryGetValue(workspaceId, out (WorkspaceObsConnection Config, string? Password) entry) ? entry.Config : null);

        public ValueTask<IReadOnlyList<WorkspaceObsConnection>> GetAllEnabledAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceObsConnection>>([.. this._entries.Values.Where(static x => x.Config.IsEnabled).Select(static x => x.Config)]);

        public ValueTask<string?> GetDecryptedPasswordAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._entries.TryGetValue(workspaceId, out (WorkspaceObsConnection Config, string? Password) entry) ? entry.Password : null);

        public ValueTask<WorkspaceObsConnection> UpsertAsync(
            WorkspaceObsConnection connection,
            string? plaintextPassword = null,
            bool clearPassword = false,
            CancellationToken cancellationToken = default)
        {
            this._entries[connection.WorkspaceId] = (connection, clearPassword ? null : plaintextPassword);
            return ValueTask.FromResult(connection);
        }

        public ValueTask<bool> DeleteByWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._entries.TryRemove(workspaceId, out _));
    }

    private sealed class InterceptingTriggerDispatcher(
        IActionBlockTriggerDispatcher inner,
        Action<ActionBlockTriggerEvent> onAfterDispatch) : IActionBlockTriggerDispatcher
    {
        public async ValueTask<IReadOnlyList<ActionExecutionTrace>> DispatchEventTriggerAsync(
            ActionBlockTriggerEvent triggerEvent,
            CancellationToken cancellationToken = default)
        {
            IReadOnlyList<ActionExecutionTrace> traces = await inner.DispatchEventTriggerAsync(triggerEvent, cancellationToken).ConfigureAwait(false);
            onAfterDispatch(triggerEvent);
            return traces;
        }

        public void RecordStreamStatusChange(Guid workspaceId, bool isLive) => inner.RecordStreamStatusChange(workspaceId, isLive);

        public ValueTask<int> EvaluateDueSchedulesAsync(CancellationToken cancellationToken = default) => inner.EvaluateDueSchedulesAsync(cancellationToken);
    }

    private sealed class ObsActionTestRig : IDisposable
    {
        private readonly ServiceProvider _serviceProvider;
        private readonly InMemoryEventBus _eventBus;

        public ActionBlockStoreInMemory ActionBlockStore { get; } = new();
        public ActionFlowRunner FlowRunner { get; }
        public ActionBlockTriggerDispatcher TriggerDispatcher { get; }

        public ObsActionTestRig(
            IObsWebSocketService? obsService = null,
            IAnnouncementQueueService? queueService = null,
            ITimedAnnouncementQueueScheduler? queueScheduler = null,
            FakeTimeProvider? fakeTime = null)
        {
            TimeProvider effectiveTime = fakeTime ?? TimeProvider.System;
            ServiceCollection services = new();
            _ = services.AddHybridCache();
            if (obsService is not null)
            {
                _ = services.AddSingleton(obsService);
            }

            if (queueService is not null)
            {
                _ = services.AddSingleton(queueService);
            }

            if (queueScheduler is not null)
            {
                _ = services.AddSingleton(queueScheduler);
            }

            this._serviceProvider = services.BuildServiceProvider();
            HybridCache cache = this._serviceProvider.GetRequiredService<HybridCache>();
            this._eventBus = new InMemoryEventBus(NullLogger<InMemoryEventBus>.Instance);

            Workspace workspace = new()
            {
                Id = CommandTestHarness.DefaultWorkspaceId,
                OwnerUserId = Guid.NewGuid(),
                Name = "OBS Rig Workspace",
                PrimaryPlatformId = "twitch",
            };
            CommandTestHarness.InMemoryPermissionStore permStore = new();
            permStore.Workspaces[workspace.Id] = workspace;
            PermissionService permissionService = new(permStore, new PermissionRegistry(), cache, this._eventBus);
            TagRegistry tagRegistry = new(CoreTagRegistryFactory.CreateDefaultHandlers());
            ActionBlockCatalog catalog = new(
                CoreActionBlockCatalogFactory.CreateDefaultActions(),
                CoreActionBlockCatalogFactory.CreateDefaultTriggers(),
                [new CoreActionBlockPredicateProvider()]);
            RuntimeExecutionTracker tracker = new();
            CommandTestHarness.RecordingOutboundChatDispatcher outbound = new();

            this.FlowRunner = new ActionFlowRunner(
                this.ActionBlockStore,
                catalog,
                tagRegistry,
                tracker,
                permissionService,
                outbound,
                scopeFactory: this._serviceProvider.GetRequiredService<IServiceScopeFactory>(),
                timeProvider: effectiveTime);

            this.TriggerDispatcher = new ActionBlockTriggerDispatcher(
                this.ActionBlockStore,
                this.FlowRunner,
                tagRegistry,
                permissionService,
                scopeFactory: this._serviceProvider.GetRequiredService<IServiceScopeFactory>(),
                timeProvider: effectiveTime,
                catalog: catalog);
        }

        public void Dispose()
        {
            this.TriggerDispatcher.Dispose();
            this._eventBus.Dispose();
            this._serviceProvider.Dispose();
        }
    }

    private sealed class ActionBlockStoreInMemory : IActionBlockStore
    {
        private readonly ConcurrentDictionary<Guid, WorkspaceActionBlockTask> _tasks = new();
        private readonly ConcurrentDictionary<Guid, WorkspaceActionBlockProfile> _profiles = new();

        public ValueTask<IReadOnlyList<WorkspaceActionBlockTask>> GetTasksAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockTask>>([.. this._tasks.Values.Where(t => t.WorkspaceId == workspaceId)]);

        public ValueTask<WorkspaceActionBlockTask?> GetTaskByIdAsync(Guid workspaceId, Guid taskId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._tasks.TryGetValue(taskId, out WorkspaceActionBlockTask? t) && t.WorkspaceId == workspaceId ? t : null);

        public ValueTask<WorkspaceActionBlockTask> UpsertTaskAsync(WorkspaceActionBlockTask task, CancellationToken cancellationToken = default)
        {
            this._tasks[task.Id] = task;
            return ValueTask.FromResult(task);
        }

        public ValueTask<bool> DeleteTaskAsync(Guid workspaceId, Guid taskId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._tasks.TryRemove(taskId, out _));

        public ValueTask<IReadOnlyList<WorkspaceActionBlockProfile>> GetProfilesAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockProfile>>([.. this._profiles.Values.Where(p => p.WorkspaceId == workspaceId)]);

        public ValueTask<IReadOnlyList<WorkspaceActionBlockProfile>> GetAllProfilesAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockProfile>>([.. this._profiles.Values]);

        public ValueTask<WorkspaceActionBlockProfile?> GetProfileByIdAsync(Guid workspaceId, Guid profileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.TryGetValue(profileId, out WorkspaceActionBlockProfile? p) && p.WorkspaceId == workspaceId ? p : null);

        public ValueTask<WorkspaceActionBlockProfile> UpsertProfileAsync(WorkspaceActionBlockProfile profile, CancellationToken cancellationToken = default)
        {
            this._profiles[profile.Id] = profile;
            return ValueTask.FromResult(profile);
        }

        public ValueTask<bool> DeleteProfileAsync(Guid workspaceId, Guid profileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.TryRemove(profileId, out _));
        public ValueTask<WorkspaceActionBlockTask?> GetTaskByNameAsync(Guid workspaceId, string name, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public ValueTask<WorkspaceActionBlockProfile?> GetProfileByNameAsync(Guid workspaceId, string name, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public ValueTask<bool> SetProfileEnabledAsync(Guid workspaceId, Guid profileId, bool isEnabled, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    #endregion
}
