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

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using System.Collections.Specialized;
using System.Globalization;
using System.Net.WebSockets;
using System.Text;

namespace StreamActions.Integrations.Tests.Common;

public sealed class SocketClientsCoverageTests
{
    #region EventArgsConstructors

    [Fact]
    [Trait("Member", "EngineIoPacketEventArgs")]
    public void EngineIoPacketEventArgs_WhenConstructed_ExposesPacket()
    {
        EngineIoPacket packet = new() { Type = EngineIoPacketType.Ping, Payload = "probe" };

        EngineIoPacketEventArgs args = new(packet);

        _ = args.Packet.Should().BeSameAs(packet);
    }

    [Fact]
    [Trait("Member", "SocketIoErrorEventArgs")]
    public void SocketIoErrorEventArgs_WhenConstructed_ExposesRawPayload()
    {
        SocketIoErrorEventArgs args = new("auth failed");

        _ = args.RawPayload.Should().Be("auth failed");
    }

    #endregion EventArgsConstructors

    #region BuildWebSocketUri

    [Fact]
    [Trait("Member", "BuildWebSocketUri")]
    public void BuildWebSocketUri_WhenExtraParametersContainNullKeyOrNullValues_SkipsInvalidEntries()
    {
        NameValueCollection extra = new()
        {
            [null] = "ignored-key",
            ["valid"] = "yes"
        };
        extra.Add("empty", null);

        Uri uri = EngineIoV3Client.BuildWebSocketUri(new("wss://example.com/socket.io/"), extra);

        _ = uri.Query.Should().Contain("valid=yes")
            .And.Contain("EIO=3")
            .And.Contain("transport=websocket")
            .And.NotContain("ignored-key")
            .And.NotContain("empty=");
    }

    #endregion BuildWebSocketUri

    #region ComputeReconnectDelay

    [Theory]
    [InlineData(-0.1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [Trait("Member", "ComputeReconnectDelay")]
    public void ComputeReconnectDelay_WhenJitterRatioIsInvalid_ThrowsArgumentOutOfRangeException(double jitterRatio)
    {
        Action act = () => EngineIoV3Client.ComputeReconnectDelay(0, jitterRatio: jitterRatio);

        _ = act.Should().Throw<ArgumentOutOfRangeException>()
            .WithParameterName(nameof(jitterRatio));
    }

    [Fact]
    [Trait("Member", "ComputeReconnectDelay")]
    public void ComputeReconnectDelay_WhenDelaysAreNegative_ThrowsArgumentOutOfRangeException()
    {
        Action negativeBase = () => EngineIoV3Client.ComputeReconnectDelay(0, baseDelay: TimeSpan.FromSeconds(-1));
        Action negativeMax = () => EngineIoV3Client.ComputeReconnectDelay(0, maxDelay: TimeSpan.FromSeconds(-1));

        _ = negativeBase.Should().Throw<ArgumentOutOfRangeException>()
            .WithParameterName("baseDelay");
        _ = negativeMax.Should().Throw<ArgumentOutOfRangeException>()
            .WithParameterName("maxDelay");
    }

    [Fact]
    [Trait("Member", "ComputeReconnectDelay")]
    public void ComputeReconnectDelay_WhenJitterRatioIsPositive_ScalesDelayBeforeClamping()
    {
        TimeSpan delay = EngineIoV3Client.ComputeReconnectDelay(
            attempt: 1,
            baseDelay: TimeSpan.FromSeconds(2),
            maxDelay: TimeSpan.FromSeconds(10),
            jitterRatio: 0.25);

        _ = delay.Should().Be(TimeSpan.FromSeconds(5));
    }

    #endregion ComputeReconnectDelay

    #region EngineIoLifecycleAndPackets

    [Fact]
    [Trait("Member", "SendRawAsync")]
    public async Task SendRawAsync_WhenDisconnected_ThrowsInvalidOperationException()
    {
        await using EngineIoV3Client client = new();

        Func<Task> act = () => client.SendRawAsync(EngineIoPacketType.Ping, cancellationToken: TestContext.Current.CancellationToken);

        _ = await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    [Trait("Member", "ConnectAsync")]
    public async Task ConnectAsync_WhenServerClosesBeforeOpenHandshake_ThrowsInvalidOperationException()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        TaskCompletionSource readyToCloseTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using WebApplication app = await StartWebSocketServerAsync("/early-close", async context =>
        {
            using WebSocket webSocket = await context.WebSockets.AcceptWebSocketAsync();
            await webSocket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", cancellationToken);
            await readyToCloseTcs.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
        }, cancellationToken);

        await using EngineIoV3Client client = new();
        Uri uri = GetLoopbackWebSocketUri(app, "/early-close");

        Func<Task> act = () => client.ConnectAsync(uri, cancellationToken: cancellationToken);

        _ = await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*before sending*");
        _ = readyToCloseTcs.TrySetResult();
        await app.StopAsync(cancellationToken);
    }

    [Fact]
    [Trait("Member", "ConnectAsync")]
    public async Task ConnectAsync_WhenServerSendsNonOpenFirstFrame_ThrowsInvalidOperationException()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        await using WebApplication app = await StartWebSocketServerAsync("/bad-open", async context =>
        {
            using WebSocket webSocket = await context.WebSockets.AcceptWebSocketAsync();
            await SendTextAsync(webSocket, "40", cancellationToken);
            byte[] buffer = new byte[128];
            _ = await webSocket.ReceiveAsync(buffer.AsMemory(), cancellationToken);
        }, cancellationToken);

        await using EngineIoV3Client client = new();
        Uri uri = GetLoopbackWebSocketUri(app, "/bad-open");

        Func<Task> act = () => client.ConnectAsync(uri, cancellationToken: cancellationToken);

        _ = await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*valid Engine.IO v3 open handshake*");
        await app.StopAsync(cancellationToken);
    }

    [Fact]
    [Trait("Member", "ConnectAsync")]
    public async Task EngineIoV3Client_WhenAlreadyConnectedAndReceivingControlAndFragmentedPackets_HandlesAllBranches()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        TaskCompletionSource<string> pongReceivedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource readyToCloseTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        string fragmentedPayload = "42[\"frag\",\"" + new string('a', 70) + "\"]";

        await using WebApplication app = await StartWebSocketServerAsync("/full", async context =>
        {
            using WebSocket webSocket = await context.WebSockets.AcceptWebSocketAsync();
            await SendTextAsync(webSocket, "0{\"sid\":\"full-1\",\"pingInterval\":0,\"pingTimeout\":0,\"upgrades\":[]}", cancellationToken);

            // Binary frame and malformed Engine.IO packet should be ignored.
            await webSocket.SendAsync(new byte[] { 1, 2, 3 }.AsMemory(), WebSocketMessageType.Binary, endOfMessage: true, cancellationToken);
            await SendTextAsync(webSocket, "9invalid", cancellationToken);

            // Duplicate open frame should still fire PacketReceived.
            await SendTextAsync(webSocket, "0{\"sid\":\"dup\",\"pingInterval\":1000,\"pingTimeout\":1000,\"upgrades\":[]}", cancellationToken);

            // Ping from server must trigger Pong reply from client.
            await SendTextAsync(webSocket, "2probe", cancellationToken);

            // Multi-fragment message that grows assembledBuffer twice (initial 32 -> 48/64 -> larger).
            byte[] fragBytes = Encoding.UTF8.GetBytes(fragmentedPayload);
            await webSocket.SendAsync(fragBytes.AsMemory(0, 20), WebSocketMessageType.Text, endOfMessage: false, cancellationToken);
            await webSocket.SendAsync(fragBytes.AsMemory(20, 20), WebSocketMessageType.Text, endOfMessage: false, cancellationToken);
            await webSocket.SendAsync(fragBytes.AsMemory(40, 20), WebSocketMessageType.Text, endOfMessage: false, cancellationToken);
            await webSocket.SendAsync(fragBytes.AsMemory(60), WebSocketMessageType.Text, endOfMessage: true, cancellationToken);

            byte[] receiveBuffer = new byte[256];
            while (webSocket.State == WebSocketState.Open && !cancellationToken.IsCancellationRequested)
            {
                ValueWebSocketReceiveResult result = await webSocket.ReceiveAsync(receiveBuffer.AsMemory(), cancellationToken);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    break;
                }

                string text = Encoding.UTF8.GetString(receiveBuffer, 0, result.Count);
                if (text == "3probe")
                {
                    _ = pongReceivedTcs.TrySetResult(text);
                    await readyToCloseTcs.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
                    await SendTextAsync(webSocket, "1", cancellationToken);
                }
            }
        }, cancellationToken);

        await using EngineIoV3Client client = new(maxMessageBytes: 512, receiveBufferBytes: 20);
        TaskCompletionSource<EngineIoMessageEventArgs> fragMessageTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<EngineIoClosedEventArgs> closedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int openPacketsAfterHandshake = 0;

        client.PacketReceived += (sender, args) =>
        {
            if (args.Packet.Type == EngineIoPacketType.Open)
            {
                _ = Interlocked.Increment(ref openPacketsAfterHandshake);
            }
        };
        client.MessageReceived += (sender, args) => _ = fragMessageTcs.TrySetResult(args);
        client.Closed += (sender, args) => _ = closedTcs.TrySetResult(args);

        Uri uri = GetLoopbackWebSocketUri(app, "/full");
        await client.ConnectAsync(uri, cancellationToken: cancellationToken);

        Func<Task> doubleConnect = () => client.ConnectAsync(uri, cancellationToken: cancellationToken);
        _ = await doubleConnect.Should().ThrowAsync<InvalidOperationException>();

        string echoedPong = await pongReceivedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        EngineIoMessageEventArgs fragMessage = await fragMessageTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        _ = readyToCloseTcs.TrySetResult();
        EngineIoClosedEventArgs closedArgs = await closedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);

        _ = echoedPong.Should().Be("3probe");
        _ = fragMessage.Payload.Should().Be(fragmentedPayload[1..]);
        _ = openPacketsAfterHandshake.Should().BeGreaterThanOrEqualTo(1);
        _ = closedArgs.CloseStatus.Should().Be(WebSocketCloseStatus.NormalClosure);
        _ = closedArgs.CloseDescription.Should().Be("Server requested close.");
        _ = client.PingInterval.Should().BePositive();
        _ = client.PingTimeout.Should().BePositive();

        await app.StopAsync(cancellationToken);
    }

    [Fact]
    [Trait("Member", "ConnectAsync")]
    public async Task EngineIoV3Client_WhenBufferGrowsNearMaxMessageBytes_ClampsToMaxSize()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        string payload = "4" + new string('z', 95);
        TaskCompletionSource readyToCloseTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        await using WebApplication app = await StartWebSocketServerAsync("/clamp-grow", async context =>
        {
            using WebSocket webSocket = await context.WebSockets.AcceptWebSocketAsync();
            await SendTextAsync(webSocket, "0{\"sid\":\"grow\",\"pingInterval\":60000,\"pingTimeout\":5000,\"upgrades\":[]}", cancellationToken);

            byte[] bytes = Encoding.UTF8.GetBytes(payload);
            await webSocket.SendAsync(bytes.AsMemory(0, 32), WebSocketMessageType.Text, endOfMessage: false, cancellationToken);
            await webSocket.SendAsync(bytes.AsMemory(32, 32), WebSocketMessageType.Text, endOfMessage: false, cancellationToken);
            await webSocket.SendAsync(bytes.AsMemory(64), WebSocketMessageType.Text, endOfMessage: true, cancellationToken);

            await readyToCloseTcs.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
            await webSocket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "done", cancellationToken);
        }, cancellationToken);

        await using EngineIoV3Client client = new(maxMessageBytes: 96, receiveBufferBytes: 32);
        TaskCompletionSource<string> messageTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<EngineIoClosedEventArgs> closedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        client.MessageReceived += (sender, args) => _ = messageTcs.TrySetResult(args.Payload);
        client.Closed += (sender, args) => _ = closedTcs.TrySetResult(args);

        await client.ConnectAsync(GetLoopbackWebSocketUri(app, "/clamp-grow"), cancellationToken: cancellationToken);

        string received = await messageTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        _ = readyToCloseTcs.TrySetResult();
        EngineIoClosedEventArgs closed = await closedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);

        _ = received.Should().Be(payload[1..]);
        _ = closed.CloseStatus.Should().Be(WebSocketCloseStatus.NormalClosure);

        await app.StopAsync(cancellationToken);
    }

    [Fact]
    [Trait("Member", "ConnectAsync")]
    public async Task EngineIoV3Client_WhenHeartbeatPongTimesOut_ClosesWithEndpointUnavailable()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 7, 15, 12, 0, 0, TimeSpan.Zero));
        TaskCompletionSource<bool> pingSeenTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        await using WebApplication app = await StartWebSocketServerAsync("/ping-timeout", async context =>
        {
            using WebSocket webSocket = await context.WebSockets.AcceptWebSocketAsync();
            await SendTextAsync(webSocket, "0{\"sid\":\"hb-1\",\"pingInterval\":1000,\"pingTimeout\":500,\"upgrades\":[]}", cancellationToken);

            byte[] buffer = new byte[128];
            while (webSocket.State is WebSocketState.Open or WebSocketState.CloseSent && !cancellationToken.IsCancellationRequested)
            {
                ValueWebSocketReceiveResult result = await webSocket.ReceiveAsync(buffer.AsMemory(), cancellationToken);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    break;
                }

                string text = Encoding.UTF8.GetString(buffer, 0, result.Count);
                if (text == "2")
                {
                    _ = pingSeenTcs.TrySetResult(true);
                }
            }
        }, cancellationToken);

        await using EngineIoV3Client client = new(timeProvider);
        TaskCompletionSource<EngineIoClosedEventArgs> closedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        client.Closed += (sender, args) => _ = closedTcs.TrySetResult(args);

        await client.ConnectAsync(GetLoopbackWebSocketUri(app, "/ping-timeout"), cancellationToken: cancellationToken);

        await AdvanceUntilAsync(timeProvider, TimeSpan.FromMilliseconds(500), () => client.SentPingCount >= 1, cancellationToken);
        _ = await pingSeenTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);

        await AdvanceUntilAsync(timeProvider, TimeSpan.FromSeconds(1), () => closedTcs.Task.IsCompleted, cancellationToken);
        EngineIoClosedEventArgs closed = await closedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);

        _ = closed.CloseStatus.Should().Be(WebSocketCloseStatus.EndpointUnavailable);
        _ = closed.CloseDescription.Should().Be("Engine.IO ping timeout.");

        await app.StopAsync(cancellationToken);
    }

    [Fact]
    [Trait("Member", "ConnectAsync")]
    public async Task EngineIoV3Client_WhenServerAbortsConnection_RaisesClosedEvent()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        TaskCompletionSource<bool> clientConnectedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        await using WebApplication app = await StartWebSocketServerAsync("/abort", async context =>
        {
            using WebSocket webSocket = await context.WebSockets.AcceptWebSocketAsync();
            await SendTextAsync(webSocket, "0{\"sid\":\"ab-1\",\"pingInterval\":60000,\"pingTimeout\":5000,\"upgrades\":[]}", cancellationToken);
            _ = await clientConnectedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
            context.Abort();
        }, cancellationToken);

        await using EngineIoV3Client client = new();
        TaskCompletionSource<EngineIoClosedEventArgs> closedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        client.Closed += (sender, args) => _ = closedTcs.TrySetResult(args);

        await client.ConnectAsync(GetLoopbackWebSocketUri(app, "/abort"), cancellationToken: cancellationToken);
        _ = clientConnectedTcs.TrySetResult(true);

        EngineIoClosedEventArgs closed = await closedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);

        _ = closed.CloseDescription.Should().NotBeNullOrWhiteSpace();

        await app.StopAsync(cancellationToken);
    }

    #endregion EngineIoLifecycleAndPackets

    #region SocketIoV2ClientCoverage

    [Theory]
    [InlineData(null, "0")]
    [InlineData("", "0")]
    [InlineData("/alerts", "0/alerts,")]
    [Trait("Member", "FormatConnectMessage")]
    public void FormatConnectMessage_WithOptionalNamespace_FormatsExpectedPayload(string? socketNamespace, string expected)
    {
        string result = SocketIoV2Client.FormatConnectMessage(socketNamespace);

        _ = result.Should().Be(expected);
    }

    [Theory]
    [InlineData(null, "1")]
    [InlineData("/alerts", "1/alerts,")]
    [Trait("Member", "FormatDisconnectMessage")]
    public void FormatDisconnectMessage_WithOptionalNamespace_FormatsExpectedPayload(string? socketNamespace, string expected)
    {
        string result = SocketIoV2Client.FormatDisconnectMessage(socketNamespace);

        _ = result.Should().Be(expected);
    }

    [Fact]
    [Trait("Member", "FormatEventMessage")]
    public void FormatEventMessage_WithNullPayloadAndNamespace_FormatsExpectedPayload()
    {
        string root = SocketIoV2Client.FormatEventMessage("ping");
        string namespaced = SocketIoV2Client.FormatEventMessage("ping", new { id = 1 }, "/ns");

        _ = root.Should().Be("2[\"ping\"]");
        _ = namespaced.Should().Be("2/ns,[\"ping\",{\"id\":1}]");
    }

    [Theory]
    [InlineData("3/ns", SocketIoPacketType.Ack, "/ns", null)]
    [InlineData("4\"boom\"", SocketIoPacketType.Error, null, "\"boom\"")]
    [InlineData("0/admin", SocketIoPacketType.Connect, "/admin", null)]
    [Trait("Member", "TryParseMessage")]
    public void TryParseMessage_WithAckErrorAndNamespaceOnlyFrames_ParsesExpectedFields(
        string raw,
        SocketIoPacketType expectedType,
        string? expectedNamespace,
        string? expectedPayload)
    {
        bool parsed = SocketIoV2Client.TryParseMessage(raw, out SocketIoPacket? packet);

        _ = parsed.Should().BeTrue();
        _ = packet.Should().NotBeNull();
        _ = packet!.Type.Should().Be(expectedType);
        _ = packet.Namespace.Should().Be(expectedNamespace);
        _ = packet.RawPayload.Should().Be(expectedPayload);
    }

    [Theory]
    [InlineData("2")]
    [InlineData("2/ns,")]
    [Trait("Member", "TryParseMessage")]
    public void TryParseMessage_WhenEventPayloadIsEmpty_ReturnsFalse(string raw)
    {
        bool parsed = SocketIoV2Client.TryParseMessage(raw, out SocketIoPacket? packet);

        _ = parsed.Should().BeFalse();
        _ = packet.Should().BeNull();
    }

    [Fact]
    [Trait("Member", "SendNamespaceConnectAsync")]
    public async Task SocketIoV2Client_WhenConnected_HandlesNamespaceConnectDisconnectAckErrorInvalidAndClose()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        TaskCompletionSource<string> namespaceConnectTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource readyToCloseTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        await using WebApplication app = await StartWebSocketServerAsync("/sio", async context =>
        {
            using WebSocket webSocket = await context.WebSockets.AcceptWebSocketAsync();
            await SendTextAsync(webSocket, "0{\"sid\":\"sio-1\",\"pingInterval\":60000,\"pingTimeout\":5000,\"upgrades\":[]}", cancellationToken);
            await SendTextAsync(webSocket, "49bad", cancellationToken);
            await SendTextAsync(webSocket, "43[\"ack\"]", cancellationToken);
            await SendTextAsync(webSocket, "41/tips,", cancellationToken);
            await SendTextAsync(webSocket, "44\"rate_limited\"", cancellationToken);

            byte[] buffer = new byte[256];
            while (webSocket.State == WebSocketState.Open && !cancellationToken.IsCancellationRequested)
            {
                ValueWebSocketReceiveResult result = await webSocket.ReceiveAsync(buffer.AsMemory(), cancellationToken);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    break;
                }

                string text = Encoding.UTF8.GetString(buffer, 0, result.Count);
                if (text == "40/tips,")
                {
                    _ = namespaceConnectTcs.TrySetResult(text);
                    await readyToCloseTcs.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
                    await SendTextAsync(webSocket, "1", cancellationToken);
                }
            }
        }, cancellationToken);

        await using SocketIoV2Client client = new();
        TaskCompletionSource<string?> disconnectedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<string?> errorTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<EngineIoClosedEventArgs> closedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        client.Disconnected += (sender, args) => _ = disconnectedTcs.TrySetResult(args.Namespace);
        client.ErrorReceived += (sender, args) => _ = errorTcs.TrySetResult(args.RawPayload);
        client.Closed += (sender, args) => _ = closedTcs.TrySetResult(args);

        await client.ConnectAsync(GetLoopbackWebSocketUri(app, "/sio"), cancellationToken: cancellationToken);
        await client.SendNamespaceConnectAsync("/tips", cancellationToken);

        string sentConnect = await namespaceConnectTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        string? disconnectedNs = await disconnectedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        string? errorPayload = await errorTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        _ = readyToCloseTcs.TrySetResult();
        EngineIoClosedEventArgs closed = await closedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);

        _ = sentConnect.Should().Be("40/tips,");
        _ = disconnectedNs.Should().Be("/tips");
        _ = errorPayload.Should().Be("\"rate_limited\"");
        _ = closed.CloseStatus.Should().Be(WebSocketCloseStatus.NormalClosure);

        await client.DisconnectAsync(cancellationToken);
        await client.DisposeAsync();
        await client.DisposeAsync();

        await app.StopAsync(cancellationToken);
    }

    #endregion SocketIoV2ClientCoverage

    #region CurrencyAmountHelper

    [Fact]
    [Trait("Member", "FormatAmount")]
    public void FormatAmount_WhenCultureIsNeutralOrInvariant_FallsBackToIsoCodeSuffix()
    {
        string neutral = CurrencyAmountHelper.FormatAmount(12.5m, "EUR", new CultureInfo("fr"));
        string invariant = CurrencyAmountHelper.FormatAmount(12.5m, "USD", CultureInfo.InvariantCulture);

        _ = neutral.Should().EndWith(" EUR");
        _ = invariant.Should().Be("12.50 USD");
    }

    [Theory]
    [InlineData("BIF", 0)]
    [InlineData("CLP", 0)]
    [InlineData("DJF", 0)]
    [InlineData("GNF", 0)]
    [InlineData("ISK", 0)]
    [InlineData("JPY", 0)]
    [InlineData("KRW", 0)]
    [InlineData("KMF", 0)]
    [InlineData("PYG", 0)]
    [InlineData("RWF", 0)]
    [InlineData("UGX", 0)]
    [InlineData("UYI", 0)]
    [InlineData("VND", 0)]
    [InlineData("VUV", 0)]
    [InlineData("XAF", 0)]
    [InlineData("XOF", 0)]
    [InlineData("XPF", 0)]
    [InlineData("BHD", 3)]
    [InlineData("IQD", 3)]
    [InlineData("JOD", 3)]
    [InlineData("KWD", 3)]
    [InlineData("LYD", 3)]
    [InlineData("OMR", 3)]
    [InlineData("TND", 3)]
    [InlineData("USD", 2)]
    [Trait("Member", "GetMinorUnitDigits")]
    public void GetMinorUnitDigits_ForIsoCurrencyCodes_ReturnsExpectedScale(string currencyCode, int expectedDigits)
    {
        int digits = CurrencyAmountHelper.GetMinorUnitDigits(currencyCode);

        _ = digits.Should().Be(expectedDigits);
    }

    #endregion CurrencyAmountHelper

    #region Ed25519SignatureVerifier

    [Fact]
    [Trait("Member", "Verify")]
    public void Verify_WhenRPointExceedsFieldPrime_ReturnsFalse()
    {
        byte[] validPublicKey = Convert.FromHexString("d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a");
        byte[] invalidSignature = new byte[64];
        invalidSignature.AsSpan(0, 32).Fill(0xFF);

        bool verified = Ed25519SignatureVerifier.Verify(validPublicKey, "payload"u8, invalidSignature);

        _ = verified.Should().BeFalse();
    }

    [Fact]
    [Trait("Member", "VerifyTimestampedHex")]
    public void VerifyTimestampedHex_WithBlankOrWrongLengthInputs_ReturnsFalse()
    {
        string validKey = new('a', 64);
        string validSig = new('b', 128);

        _ = Ed25519SignatureVerifier.VerifyTimestampedHex("", "1700000000", "body"u8, validSig).Should().BeFalse();
        _ = Ed25519SignatureVerifier.VerifyTimestampedHex(validKey, " ", "body"u8, validSig).Should().BeFalse();
        _ = Ed25519SignatureVerifier.VerifyTimestampedHex(validKey, "1700000000", "body"u8, null).Should().BeFalse();
        _ = Ed25519SignatureVerifier.VerifyTimestampedHex("abcd", "1700000000", "body"u8, validSig).Should().BeFalse();
        _ = Ed25519SignatureVerifier.VerifyTimestampedHex(validKey, "1700000000", "body"u8, "abcd").Should().BeFalse();
    }

    #endregion Ed25519SignatureVerifier

    #region WebhookSignatureVerifier

    [Fact]
    [Trait("Member", "VerifyHmacMd5Hex")]
    public void VerifyHmacMd5Hex_WhenSecretOrSignatureIsMissing_ReturnsFalse()
    {
        _ = WebhookSignatureVerifier.VerifyHmacMd5Hex("body"u8, "", "deadbeef").Should().BeFalse();
        _ = WebhookSignatureVerifier.VerifyHmacMd5Hex("body"u8, "secret", " ").Should().BeFalse();
    }

    [Fact]
    [Trait("Member", "VerifyHmacSha256Base64")]
    public void VerifyHmacSha256Base64_WhenSecretOrSignatureIsMissing_ReturnsFalse()
    {
        _ = WebhookSignatureVerifier.VerifyHmacSha256Base64("body"u8, null, "YWJj").Should().BeFalse();
        _ = WebhookSignatureVerifier.VerifyHmacSha256Base64("body"u8, "secret", "").Should().BeFalse();
    }

    [Fact]
    [Trait("Member", "ValidateReplayTimestamp")]
    public void ValidateReplayTimestamp_NearDateTimeOffsetBounds_ClampsWindowWithoutOverflow()
    {
        FakeTimeProvider minClock = new(DateTimeOffset.MinValue.AddSeconds(10));
        FakeTimeProvider maxClock = new(DateTimeOffset.MaxValue.AddSeconds(-10));

        _ = WebhookSignatureVerifier.ValidateReplayTimestamp(DateTimeOffset.MinValue, minClock, TimeSpan.FromMinutes(5)).Should().BeTrue();
        _ = WebhookSignatureVerifier.ValidateReplayTimestamp(DateTimeOffset.MaxValue, maxClock, TimeSpan.FromMinutes(5)).Should().BeTrue();
    }

    [Theory]
    [InlineData("999999999999999")]
    [InlineData("-999999999999999")]
    [Trait("Member", "TryParseTimestamp")]
    public void TryParseTimestamp_WhenUnixSecondsAreOutOfRange_ReturnsFalse(string raw)
    {
        bool parsed = WebhookSignatureVerifier.TryParseTimestamp(raw, out _);

        _ = parsed.Should().BeFalse();
    }

    #endregion WebhookSignatureVerifier

    #region SocialTextSanitizer

    [Fact]
    [Trait("Member", "SanitizeForChat")]
    public void SanitizeForChat_WhenTruncationLandsOnSpacesOrHighSurrogate_TrimsCleanly()
    {
        string trimmedSpaces = SocialTextSanitizer.SanitizeForChat("hello world", maxLength: 6);
        string splitSurrogate = SocialTextSanitizer.SanitizeForChat("abcd\U0001F600ef", maxLength: 5);
        string allTrimmed = SocialTextSanitizer.SanitizeForChat("   ", maxLength: 5);

        _ = trimmedSpaces.Should().Be("hello");
        _ = splitSurrogate.Should().Be("abcd");
        _ = allTrimmed.Should().BeEmpty();
    }

    #endregion SocialTextSanitizer

    /// <summary>
    /// Starts an ephemeral loopback Kestrel WebSocket server bound to <c>127.0.0.1:0</c>.
    /// </summary>
    /// <param name="path">The route path accepting WebSocket upgrades.</param>
    /// <param name="handler">The request handler executed for incoming WebSocket connections.</param>
    /// <param name="cancellationToken">A token to cancel server startup.</param>
    /// <returns>The running <see cref="WebApplication"/> instance.</returns>
    private static async Task<WebApplication> StartWebSocketServerAsync(
        string path,
        Func<HttpContext, Task> handler,
        CancellationToken cancellationToken)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:0");

        WebApplication app = builder.Build();
        _ = app.UseWebSockets();
        _ = app.Map(path, async context =>
        {
            if (!context.WebSockets.IsWebSocketRequest)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            await handler(context);
        });

        await app.StartAsync(cancellationToken);
        return app;
    }

    /// <summary>
    /// Resolves the loopback WebSocket URI for the started Kestrel <paramref name="app"/>.
    /// </summary>
    /// <param name="app">The running Kestrel web application.</param>
    /// <param name="path">The mapped WebSocket route path.</param>
    /// <returns>The <c>ws://</c> endpoint URI.</returns>
    private static Uri GetLoopbackWebSocketUri(WebApplication app, string path)
    {
        IServerAddressesFeature addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!;
        Uri httpUri = new(addresses.Addresses.Single());
        return new($"ws://{httpUri.Host}:{httpUri.Port}{path}");
    }

    /// <summary>
    /// Sends a single UTF-8 WebSocket text frame.
    /// </summary>
    /// <param name="webSocket">The connected WebSocket.</param>
    /// <param name="text">The frame text payload.</param>
    /// <param name="cancellationToken">A token to cancel the send.</param>
    /// <returns>A <see cref="ValueTask"/> representing the send operation.</returns>
    private static ValueTask SendTextAsync(WebSocket webSocket, string text, CancellationToken cancellationToken)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        return webSocket.SendAsync(bytes.AsMemory(), WebSocketMessageType.Text, endOfMessage: true, cancellationToken);
    }

    /// <summary>
    /// Repeatedly advances <paramref name="timeProvider"/> until <paramref name="condition"/> becomes true or a 5-second wall timeout elapses.
    /// </summary>
    /// <param name="timeProvider">The fake clock controlling background delays.</param>
    /// <param name="step">The duration added on each tick.</param>
    /// <param name="condition">The completion predicate to satisfy.</param>
    /// <param name="cancellationToken">A token to cancel waiting.</param>
    /// <returns>A task that completes when <paramref name="condition"/> returns <see langword="true"/>.</returns>
    private static async Task AdvanceUntilAsync(
        FakeTimeProvider timeProvider,
        TimeSpan step,
        Func<bool> condition,
        CancellationToken cancellationToken)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(5);
        while (!condition())
        {
            if (DateTimeOffset.UtcNow >= deadline)
            {
                throw new TimeoutException("Timed out advancing fake clock for expected WebSocket condition.");
            }

            timeProvider.Advance(step);
            await Task.Delay(TimeSpan.FromMilliseconds(15), cancellationToken);
        }
    }
}
