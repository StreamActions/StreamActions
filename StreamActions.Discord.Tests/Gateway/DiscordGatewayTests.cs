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

using Microsoft.Extensions.Time.Testing;
using StreamActions.Discord.Exceptions;
using StreamActions.Discord.Gateway.Events;
using StreamActions.Discord.Tests.Infrastructure;
using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;

namespace StreamActions.Discord.Tests.Gateway;

/// <summary>
/// Offline Kestrel WebSocket and unit tests for <see cref="DiscordGatewayShardClient"/>, <see cref="DiscordGatewayShardCoordinator"/>, <see cref="DiscordGatewayIntentValidator"/>, and <see cref="DiscordGatewayEventParser"/>.
/// </summary>
public sealed class DiscordGatewayTests : IClassFixture<DiscordKestrelServerFixture>
{
    #region Private Fields

    /// <summary>
    /// Expected shard tuple for READY tests.
    /// </summary>
    private static readonly int[] _readyShardTuple = [1, 4];

    /// <summary>
    /// Shared Kestrel loopback server fixture.
    /// </summary>
    private readonly DiscordKestrelServerFixture _server;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordGatewayTests"/> class.
    /// </summary>
    /// <param name="server">The Kestrel loopback server fixture.</param>
    public DiscordGatewayTests(DiscordKestrelServerFixture server)
    {
        this._server = server;
        this._server.Reset();
    }

    #endregion Public Constructors

    #region ValidateIntents

    [Fact]
    [Trait("Member", "Validate")]
    public void GatewayIntentValidator_RejectsGuildPresencesAndRequiresOptInForMessageContent()
    {
        Action presences = () => DiscordGatewayIntentValidator.Validate(DiscordGatewayIntents.Guilds | DiscordGatewayIntents.GuildPresences);
        presences.Should().Throw<DiscordGatewayException>().Where(e => e.CloseCode == (int)DiscordGatewayCloseCodes.DisallowedIntents);

        Action messageContentNoOptIn = () => DiscordGatewayIntentValidator.Validate(DiscordGatewayIntents.GuildMessages | DiscordGatewayIntents.MessageContent, allowMessageContentIntent: false);
        messageContentNoOptIn.Should().Throw<DiscordGatewayException>();

        DiscordGatewayIntents optIn = DiscordGatewayIntentValidator.Validate(
            DiscordGatewayIntents.Guilds | DiscordGatewayIntents.GuildMembers | DiscordGatewayIntents.GuildMessages | DiscordGatewayIntents.MessageContent,
            allowMessageContentIntent: true);
        optIn.HasFlag(DiscordGatewayIntents.GuildMembers).Should().BeTrue();
        optIn.HasFlag(DiscordGatewayIntents.MessageContent).Should().BeTrue();
    }

    #endregion ValidateIntents

    #region GatewayLifecycle

    [Fact]
    [Trait("Member", "StartAsync")]
    public async Task ShardClient_HandshakeFragmentedFramesHeartbeatsAndAllDispatchEvents_Succeeds()
    {
        FakeTimeProvider timeProvider = new();
        ConcurrentQueue<string> receivedClientPayloads = new();
        TaskCompletionSource heartbeatReceivedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource dispatchCompletedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        List<DiscordGatewayDispatchEvent> dispatches = [];

        this._server.EnqueueWebSocketHandler(async (socket, ctx) =>
        {
            await DiscordKestrelServerFixture.SendTextAsync(socket, "{\"op\":10,\"d\":{\"heartbeat_interval\":10000}}");

            string? identifyJson = await DiscordKestrelServerFixture.ReceiveTextAsync(socket);
            identifyJson.Should().NotBeNull();
            receivedClientPayloads.Enqueue(identifyJson!);

            // Send fragmented READY across small chunks to exercise ArrayPool multi-frame assembly.
            string readyJson = JsonSerializer.Serialize(new
            {
                op = 0,
                t = "READY",
                s = 1,
                d = new
                {
                    v = 10,
                    session_id = "sess-abc",
                    resume_gateway_url = this._server.GatewayResumeWsUri.AbsoluteUri,
                    shard = _readyShardTuple,
                    user = new { id = "999", username = "bot", bot = true },
                    guilds = new[] { new { id = "111", unavailable = true } },
                    application = new { id = "888", flags = 0 }
                }
            });
            await DiscordKestrelServerFixture.SendTextAsync(socket, readyJson, chunkSize: 32);

            // Send server-initiated heartbeat request (op 1) and wait for client heartbeat.
            await DiscordKestrelServerFixture.SendTextAsync(socket, "{\"op\":1,\"d\":null}");
            string? hb1 = await DiscordKestrelServerFixture.ReceiveTextAsync(socket);
            if (hb1 is not null)
            {
                receivedClientPayloads.Enqueue(hb1);
                _ = heartbeatReceivedTcs.TrySetResult();
            }

            await DiscordKestrelServerFixture.SendTextAsync(socket, "{\"op\":11}");

            // Dispatch MESSAGE_CREATE
            await DiscordKestrelServerFixture.SendTextAsync(socket, "{\"op\":0,\"t\":\"MESSAGE_CREATE\",\"s\":2,\"d\":{\"id\":\"501\",\"channel_id\":\"201\",\"guild_id\":\"111\",\"content\":\"hi\"}}");

            // Wait until test triggers stop or second heartbeat.
            while (socket.State == WebSocketState.Open)
            {
                string? next = await DiscordKestrelServerFixture.ReceiveTextAsync(socket);
                if (next is null)
                {
                    break;
                }

                receivedClientPayloads.Enqueue(next);
                await DiscordKestrelServerFixture.SendTextAsync(socket, "{\"op\":11}");
            }
        });

        await using DiscordGatewayShardClient shard = new(new DiscordGatewayShardOptions
        {
            GatewayUri = this._server.GatewayWsUri,
            Token = "bot-token-1",
            ShardId = 1,
            NumShards = 4,
            Intents = DiscordGatewayIntents.Guilds | DiscordGatewayIntents.GuildMembers | DiscordGatewayIntents.GuildMessages,
            ReceiveBufferBytes = 64,
            TimeProvider = timeProvider,
            OnDispatch = (evt, cancellationToken) =>
            {
                lock (dispatches)
                {
                    dispatches.Add(evt);
                    if (dispatches.Count >= 2)
                    {
                        _ = dispatchCompletedTcs.TrySetResult();
                    }
                }

                return ValueTask.CompletedTask;
            }
        });

        await shard.StartAsync();
        shard.IsConnected.Should().BeTrue();
        Func<Task> doubleStart = () => shard.StartAsync();
        await doubleStart.Should().ThrowAsync<InvalidOperationException>();

        await heartbeatReceivedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await dispatchCompletedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));

        shard.IdentifyCount.Should().Be(1);
        shard.SessionId.Should().Be("sess-abc");
        shard.ResumeGatewayUrl.Should().Be(this._server.GatewayResumeWsUri);
        shard.LastSequence.Should().Be(2);

        // Advance FakeTimeProvider to trigger scheduled TimeProvider heartbeat.
        long beforeHeartbeats = shard.HeartbeatCount;
        timeProvider.Advance(TimeSpan.FromSeconds(10.1));
        for (int spin = 0; spin < 50 && shard.HeartbeatCount == beforeHeartbeats; spin++)
        {
            await Task.Delay(10);
        }

        shard.HeartbeatCount.Should().BeGreaterThan(beforeHeartbeats);

        // Verify IDENTIFY contained [1, 4] and NO RequestGuildMembers was sent despite GuildMembers intent.
        string[] sentPayloads = [.. receivedClientPayloads];
        sentPayloads[0].Should().Contain("\"op\":2").And.Contain("\"shard\":[1,4]");
        sentPayloads.Should().NotContain(p => p.Contains("\"op\":8", StringComparison.Ordinal));

        dispatches[0].ParsedEvent.Should().BeOfType<DiscordReadyEvent>().Which.SessionId.Should().Be("sess-abc");
        dispatches[1].ParsedEvent.Should().BeOfType<DiscordMessage>().Which.Content.Should().Be("hi");

        await shard.StopAsync();
        shard.IsConnected.Should().BeFalse();
        Func<Task> sendDisconnected = () => shard.SendOpcodeAsync(DiscordGatewayOpcodes.Heartbeat, null);
        await sendDisconnected.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    [Trait("Member", "DiscordGatewayShardClient")]
    public async Task ShardClient_InvalidOptionsAndSynchronousDispose_BehaveCleanly()
    {
        Action nullOpts = () => _ = new DiscordGatewayShardClient(null!);
        nullOpts.Should().Throw<ArgumentNullException>();

        Action blankToken = () => _ = new DiscordGatewayShardClient(new DiscordGatewayShardOptions { GatewayUri = this._server.GatewayWsUri, Token = " " });
        blankToken.Should().Throw<ArgumentNullException>();

        Action badShardId = () => _ = new DiscordGatewayShardClient(new DiscordGatewayShardOptions { GatewayUri = this._server.GatewayWsUri, Token = "t", ShardId = 2, NumShards = 2 });
        badShardId.Should().Throw<ArgumentOutOfRangeException>();

        Action badJitter = () => _ = new DiscordGatewayShardClient(new DiscordGatewayShardOptions { GatewayUri = this._server.GatewayWsUri, Token = "t", InitialHeartbeatDelayFactor = 2.0 });
        badJitter.Should().Throw<ArgumentOutOfRangeException>();

        ExerciseSyncDispose(this._server.GatewayWsUri);

        static void ExerciseSyncDispose(Uri baseGatewayUri)
        {
            using DiscordGatewayShardClient syncDisposed = new(new DiscordGatewayShardOptions
            {
                GatewayUri = new Uri($"{baseGatewayUri.AbsoluteUri}?v=10&encoding=json"),
                Token = "t",
                Intents = DiscordGatewayIntents.Guilds
            });
            syncDisposed.IsConnected.Should().BeFalse();
            syncDisposed.Dispose();
        }

        // Also exercise zero-heartbeat-interval fallback and normal WebSocket close (1000).
        TaskCompletionSource reconnectedAfter1000Tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        this._server.EnqueueWebSocketHandler(async (socket, ctx) =>
        {
            await DiscordKestrelServerFixture.SendTextAsync(socket, "{\"op\":10,\"d\":{\"heartbeat_interval\":0}}");
            _ = await DiscordKestrelServerFixture.ReceiveTextAsync(socket);
            await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Normal close", CancellationToken.None);
        });
        this._server.EnqueueWebSocketHandler(async (socket, ctx) =>
        {
            await DiscordKestrelServerFixture.SendTextAsync(socket, "{\"op\":10,\"d\":{\"heartbeat_interval\":30000}}");
            _ = await DiscordKestrelServerFixture.ReceiveTextAsync(socket);
            _ = reconnectedAfter1000Tcs.TrySetResult();
            while (socket.State == WebSocketState.Open)
            {
                if (await DiscordKestrelServerFixture.ReceiveTextAsync(socket) is null)
                {
                    break;
                }
            }
        });

        using DiscordGatewayShardClient fallbackShard = new(new DiscordGatewayShardOptions
        {
            GatewayUri = new Uri($"{this._server.GatewayWsUri.AbsoluteUri}?v=10&encoding=json"),
            Token = "t",
            Intents = DiscordGatewayIntents.Guilds,
            ReconnectDelay = TimeSpan.Zero
        });
        await fallbackShard.StartAsync();
        await reconnectedAfter1000Tcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await fallbackShard.StopAsync();
    }

    [Fact]
    [Trait("Member", "StartAsync")]
    public async Task ShardClient_ZombieMissedHeartbeatAckAndReconnect_ResumesSession()
    {
        FakeTimeProvider timeProvider = new();
        TaskCompletionSource readyTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource resumedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource secondIdentifyTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource thirdIdentifyTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        // Connection 1: IDENTIFY -> READY -> 1st HB (no ACK!) -> 2nd HB tick detects zombie!
        this._server.EnqueueWebSocketHandler(async (socket, ctx) =>
        {
            await DiscordKestrelServerFixture.SendTextAsync(socket, "{\"op\":10,\"d\":{\"heartbeat_interval\":5000}}");
            _ = await DiscordKestrelServerFixture.ReceiveTextAsync(socket); // IDENTIFY
            await DiscordKestrelServerFixture.SendTextAsync(socket, JsonSerializer.Serialize(new
            {
                op = 0,
                t = "READY",
                s = 10,
                d = new
                {
                    session_id = "sess-zombie",
                    resume_gateway_url = this._server.GatewayResumeWsUri.AbsoluteUri
                }
            }));

            // Wait for 1st heartbeat, intentionally do NOT send HEARTBEAT_ACK so zombie detection fires.
            _ = await DiscordKestrelServerFixture.ReceiveTextAsync(socket);
            while (socket.State == WebSocketState.Open)
            {
                string? msg = await DiscordKestrelServerFixture.ReceiveTextAsync(socket);
                if (msg is null)
                {
                    break;
                }
            }
        });

        // Connection 2: expects RESUME (op 6), then sends RECONNECT (op 7).
        this._server.EnqueueWebSocketHandler(async (socket, context) =>
        {
            context.Request.Path.Value.Should().Be("/gateway-resume");
            await DiscordKestrelServerFixture.SendTextAsync(socket, "{\"op\":10,\"d\":{\"heartbeat_interval\":5000}}");
            string? resumeJson = await DiscordKestrelServerFixture.ReceiveTextAsync(socket);
            resumeJson.Should().NotBeNull();
            resumeJson!.Should().Contain("\"op\":6").And.Contain("sess-zombie").And.Contain("\"seq\":10");
            _ = resumedTcs.TrySetResult();

            await DiscordKestrelServerFixture.SendTextAsync(socket, "{\"op\":7}");
        });

        // Connection 3: expects RESUME, then sends resumable INVALID_SESSION (op 9, d: true).
        this._server.EnqueueWebSocketHandler(async (socket, ctx) =>
        {
            await DiscordKestrelServerFixture.SendTextAsync(socket, "{\"op\":10,\"d\":{\"heartbeat_interval\":5000}}");
            string? resume2 = await DiscordKestrelServerFixture.ReceiveTextAsync(socket);
            resume2!.Should().Contain("\"op\":6");
            await DiscordKestrelServerFixture.SendTextAsync(socket, "{\"op\":9,\"d\":true}");
        });

        // Connection 4: expects RESUME after d:true, then sends non-resumable INVALID_SESSION (op 9, d: false).
        this._server.EnqueueWebSocketHandler(async (socket, ctx) =>
        {
            await DiscordKestrelServerFixture.SendTextAsync(socket, "{\"op\":10,\"d\":{\"heartbeat_interval\":5000}}");
            string? resume3 = await DiscordKestrelServerFixture.ReceiveTextAsync(socket);
            resume3!.Should().Contain("\"op\":6");
            await DiscordKestrelServerFixture.SendTextAsync(socket, "{\"op\":9,\"d\":false}");
        });

        // Connection 5: after non-resumable INVALID_SESSION, expects fresh IDENTIFY (op 2), then closes with 4009 (SessionTimedOut) to verify clearSession branch.
        this._server.EnqueueWebSocketHandler(async (socket, ctx) =>
        {
            await DiscordKestrelServerFixture.SendTextAsync(socket, "{\"op\":10,\"d\":{\"heartbeat_interval\":5000}}");
            string? freshIdentify = await DiscordKestrelServerFixture.ReceiveTextAsync(socket);
            if (freshIdentify is not null && freshIdentify.Contains("\"op\":2", StringComparison.Ordinal))
            {
                _ = secondIdentifyTcs.TrySetResult();
            }

            await socket.CloseAsync((WebSocketCloseStatus)4009, "Session timed out", CancellationToken.None);
        });

        // Connection 6: reconnects cleanly after 4009 with fresh IDENTIFY.
        this._server.EnqueueWebSocketHandler(async (socket, ctx) =>
        {
            await DiscordKestrelServerFixture.SendTextAsync(socket, "{\"op\":10,\"d\":{\"heartbeat_interval\":5000}}");
            string? thirdIdentify = await DiscordKestrelServerFixture.ReceiveTextAsync(socket);
            if (thirdIdentify is not null && thirdIdentify.Contains("\"op\":2", StringComparison.Ordinal))
            {
                _ = thirdIdentifyTcs.TrySetResult();
            }

            while (socket.State == WebSocketState.Open)
            {
                if (await DiscordKestrelServerFixture.ReceiveTextAsync(socket) is null)
                {
                    break;
                }
            }
        });

        await using DiscordGatewayShardClient shard = new(new DiscordGatewayShardOptions
        {
            GatewayUri = this._server.GatewayWsUri,
            Token = "bot-token",
            Intents = DiscordGatewayIntents.Guilds,
            ReconnectDelay = TimeSpan.Zero,
            TimeProvider = timeProvider,
            OnDispatch = (evt, cancellationToken) =>
            {
                if (evt.EventName == "READY")
                {
                    _ = readyTcs.TrySetResult();
                }

                return ValueTask.CompletedTask;
            }
        });

        await shard.StartAsync();
        await readyTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // 1st tick sends HEARTBEAT without ACK; 2nd tick detects zombie and triggers RESUME.
        timeProvider.Advance(TimeSpan.FromSeconds(5.1));
        for (int spin = 0; spin < 50 && shard.HeartbeatCount < 1; spin++)
        {
            await Task.Delay(10);
        }

        timeProvider.Advance(TimeSpan.FromSeconds(5.1));
        await resumedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await secondIdentifyTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await thirdIdentifyTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));

        shard.ZombieDisconnectCount.Should().BeGreaterThanOrEqualTo(1);
        shard.ResumeCount.Should().BeGreaterThanOrEqualTo(3);
        shard.IdentifyCount.Should().Be(3);

        await shard.StopAsync();
    }

    [Fact]
    [Trait("Member", "StartAsync")]
    public async Task ShardClient_FatalCloseCodeAndMaxMessageCap_FaultAndStop()
    {
        TaskCompletionSource faultedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        this._server.EnqueueWebSocketHandler(async (socket, ctx) =>
            await socket.CloseAsync((WebSocketCloseStatus)4004, "Authentication failed", CancellationToken.None));

        await using DiscordGatewayShardClient authFailShard = new(new DiscordGatewayShardOptions
        {
            GatewayUri = this._server.GatewayWsUri,
            Token = "bad-token",
            Intents = DiscordGatewayIntents.Guilds,
            ReconnectDelay = TimeSpan.Zero
        });
        authFailShard.Faulted += (sender, args) => _ = faultedTcs.TrySetResult();

        await authFailShard.StartAsync();
        await faultedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        authFailShard.FatalException.Should().NotBeNull();
        authFailShard.FatalException!.CloseCode.Should().Be(4004);

        // MaxMessageBytes cap test
        TaskCompletionSource tooBigFaultTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        this._server.EnqueueWebSocketHandler(async (socket, ctx) =>
        {
            string oversized = new('a', 512);
            await DiscordKestrelServerFixture.SendTextAsync(socket, $"{{\"op\":0,\"d\":\"{oversized}\"}}");
        });

        await using DiscordGatewayShardClient capShard = new(new DiscordGatewayShardOptions
        {
            GatewayUri = this._server.GatewayWsUri,
            Token = "token",
            Intents = DiscordGatewayIntents.Guilds,
            MaxMessageBytes = 128,
            ReceiveBufferBytes = 64
        });
        capShard.Faulted += (sender, args) => _ = tooBigFaultTcs.TrySetResult();

        await capShard.StartAsync();
        await tooBigFaultTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        capShard.FatalException.Should().NotBeNull();
        capShard.FatalException!.CloseCode.Should().Be((int)WebSocketCloseStatus.MessageTooBig);
    }

    #endregion GatewayLifecycle

    #region ParseDispatch

    [Fact]
    [Trait("Member", "ParseDispatch")]
    public void GatewayEventParser_ParsesAll16SupportedEventsAndIgnoresUnknown()
    {
        (string EventName, string Json, Type ExpectedType)[] cases =
        [
            ("READY", "{\"v\":10,\"session_id\":\"s1\",\"guilds\":[]}", typeof(DiscordReadyEvent)),
            ("GUILD_CREATE", "{\"id\":\"1\",\"name\":\"Guild\",\"member_count\":10}", typeof(DiscordGuildCreateEvent)),
            ("INTERACTION_CREATE", "{\"id\":\"2\",\"application_id\":\"3\",\"type\":2,\"token\":\"t\"}", typeof(DiscordInteraction)),
            ("MESSAGE_CREATE", "{\"id\":\"4\",\"channel_id\":\"5\",\"content\":\"hello\"}", typeof(DiscordMessage)),
            ("MESSAGE_UPDATE", "{\"id\":\"4\",\"channel_id\":\"5\",\"content\":\"edited\"}", typeof(DiscordMessage)),
            ("MESSAGE_DELETE", "{\"id\":\"4\",\"channel_id\":\"5\",\"guild_id\":\"1\"}", typeof(DiscordMessageDeleteEvent)),
            ("MESSAGE_DELETE_BULK", "{\"ids\":[\"4\",\"6\"],\"channel_id\":\"5\",\"guild_id\":\"1\"}", typeof(DiscordMessageDeleteBulkEvent)),
            ("GUILD_MEMBER_ADD", "{\"guild_id\":\"1\",\"roles\":[\"10\"],\"user\":{\"id\":\"7\",\"username\":\"u\"}}", typeof(DiscordGuildMemberEvent)),
            ("GUILD_MEMBER_REMOVE", "{\"guild_id\":\"1\",\"user\":{\"id\":\"7\",\"username\":\"u\"}}", typeof(DiscordGuildMemberRemoveEvent)),
            ("GUILD_MEMBER_UPDATE", "{\"guild_id\":\"1\",\"nick\":\"NewNick\",\"roles\":[],\"user\":{\"id\":\"7\"}}", typeof(DiscordGuildMemberUpdateEvent)),
            ("MESSAGE_REACTION_ADD", "{\"user_id\":\"7\",\"channel_id\":\"5\",\"message_id\":\"4\",\"emoji\":{\"name\":\"🔥\"}}", typeof(DiscordMessageReactionAddEvent)),
            ("MESSAGE_REACTION_REMOVE", "{\"user_id\":\"7\",\"channel_id\":\"5\",\"message_id\":\"4\",\"emoji\":{\"name\":\"🔥\"}}", typeof(DiscordMessageReactionRemoveEvent)),
            ("THREAD_CREATE", "{\"id\":\"8\",\"type\":11,\"name\":\"thread\"}", typeof(DiscordChannel)),
            ("VOICE_STATE_UPDATE", "{\"guild_id\":\"1\",\"channel_id\":\"9\",\"user_id\":\"7\",\"session_id\":\"vs\"}", typeof(DiscordVoiceState)),
            ("GUILD_AUDIT_LOG_ENTRY_CREATE", "{\"id\":\"10\",\"guild_id\":\"1\",\"action_type\":20,\"reason\":\"test\"}", typeof(DiscordGuildAuditLogEntryCreateEvent)),
            ("AUTO_MODERATION_ACTION_EXECUTION", "{\"guild_id\":\"1\",\"rule_id\":\"11\",\"rule_trigger_type\":1,\"user_id\":\"7\",\"action\":{\"type\":1}}", typeof(DiscordAutoModerationActionExecutionEvent))
        ];

        foreach ((string eventName, string json, Type expectedType) in cases)
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            object? parsed = DiscordGatewayEventParser.ParseDispatch(eventName, doc.RootElement);
            parsed.Should().NotBeNull($"event {eventName} must parse cleanly");
            parsed.Should().BeOfType(expectedType);
        }

        using JsonDocument unknownDoc = JsonDocument.Parse("{\"foo\":1}");
        DiscordGatewayEventParser.ParseDispatch("TYPING_START", unknownDoc.RootElement).Should().BeNull();
        DiscordGatewayEventParser.ParseDispatch("MESSAGE_CREATE", null).Should().BeNull();
    }

    #endregion ParseDispatch

    #region Coordinator

    [Fact]
    [Trait("Member", "GetShardForGuild")]
    public async Task ShardCoordinator_ManagesMultipleShardsAndRoutesByGuildFormula()
    {
        ConcurrentBag<string> identifies = [];
        TaskCompletionSource allIdentified = new(TaskCreationOptions.RunContinuationsAsynchronously);

        for (int index = 0; index < 3; index++)
        {
            this._server.EnqueueWebSocketHandler(async (socket, ctx) =>
            {
                await DiscordKestrelServerFixture.SendTextAsync(socket, "{\"op\":10,\"d\":{\"heartbeat_interval\":30000}}");
                string? identify = await DiscordKestrelServerFixture.ReceiveTextAsync(socket);
                if (identify is not null)
                {
                    identifies.Add(identify);
                    if (identifies.Count == 3)
                    {
                        _ = allIdentified.TrySetResult();
                    }
                }

                while (socket.State == WebSocketState.Open)
                {
                    if (await DiscordKestrelServerFixture.ReceiveTextAsync(socket) is null)
                    {
                        break;
                    }
                }
            });
        }

        await using DiscordGatewayShardCoordinator coordinator = new(new DiscordGatewayShardOptions
        {
            GatewayUri = this._server.GatewayWsUri,
            Token = "coordinator-token",
            NumShards = 3,
            Intents = DiscordGatewayIntents.Guilds | DiscordGatewayIntents.GuildVoiceStates
        }, identifyDelay: TimeSpan.FromMilliseconds(1));

        List<DiscordGatewayDispatchEvent> coordEvents = [];
        coordinator.DispatchReceived += (sender, evt) => coordEvents.Add(evt);

        await coordinator.StartAllAsync();
        await allIdentified.Task.WaitAsync(TimeSpan.FromSeconds(5));

        coordinator.NumShards.Should().Be(3);
        coordinator.Shards.Should().HaveCount(3);
        identifies.Should().Contain(i => i.Contains("[0,3]", StringComparison.Ordinal));
        identifies.Should().Contain(i => i.Contains("[1,3]", StringComparison.Ordinal));
        identifies.Should().Contain(i => i.Contains("[2,3]", StringComparison.Ordinal));

        const ulong sampleGuildId = 175928847299117063UL;
        int expectedShard = (int)((sampleGuildId >> 22) % 3U);
        coordinator.GetShardForGuild(sampleGuildId).ShardId.Should().Be(expectedShard);
        coordinator.GetShardForGuild("175928847299117063").ShardId.Should().Be(expectedShard);
        coordinator.GetShard(expectedShard).ShardId.Should().Be(expectedShard);

        await coordinator.SendToGuildShardAsync(sampleGuildId, DiscordGatewayOpcodes.VoiceStateUpdate, new { guild_id = "175928847299117063", channel_id = (string?)null });

        Action outOfRange = () => coordinator.GetShard(9);
        outOfRange.Should().Throw<ArgumentOutOfRangeException>();

        await coordinator.StopAllAsync();

        using DiscordGatewayShardCoordinator syncDisposedCoord = new(new DiscordGatewayShardOptions
        {
            GatewayUri = this._server.GatewayWsUri,
            Token = "t",
            NumShards = 1,
            Intents = DiscordGatewayIntents.Guilds
        });
        syncDisposedCoord.NumShards.Should().Be(1);
    }

    #endregion Coordinator
}
