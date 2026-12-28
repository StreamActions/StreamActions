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
using System.Collections.Specialized;
using System.Net.WebSockets;
using System.Text;

namespace StreamActions.Integrations.Tests.Common;

public sealed class EngineIoSocketIoTests
{
    #region BuildWebSocketUri

    [Fact]
    [Trait("Member", "BuildWebSocketUri")]
    public void BuildWebSocketUri_AppendsEngineIoV3ParametersAndExtraQueryValues()
    {
        NameValueCollection extra = new() { ["token"] = "abc" };

        Uri result = EngineIoV3Client.BuildWebSocketUri(new("wss://example.com/socket.io/?existing=1"), extra);

        _ = result.Should().HaveScheme("wss").And.HaveHost("example.com");
        _ = result.Query.Should().Contain("existing=1")
            .And.Contain("token=abc")
            .And.Contain("EIO=3")
            .And.Contain("transport=websocket");
    }

    #endregion

    #region TryParsePacket

    [Fact]
    [Trait("Member", "TryParsePacket")]
    public void TryParsePacket_WithOpenFrame_ParsesSessionMetadata()
    {
        const string frame = "0{\"sid\":\"session-42\",\"pingInterval\":25000,\"pingTimeout\":5000,\"upgrades\":[]}";

        bool parsed = EngineIoV3Client.TryParsePacket(frame, out EngineIoPacket? packet);

        _ = parsed.Should().BeTrue();
        _ = packet.Should().NotBeNull();
        _ = packet!.Type.Should().Be(EngineIoPacketType.Open);
        _ = packet.OpenPayload.Should().NotBeNull();
        _ = packet.OpenPayload!.Sid.Should().Be("session-42");
        _ = packet.OpenPayload.PingInterval.Should().Be(25000);
        _ = packet.OpenPayload.PingTimeout.Should().Be(5000);
        _ = packet.OpenPayload.Upgrades.Should().BeEmpty();
    }

    [Theory]
    [InlineData("1", EngineIoPacketType.Close, "")]
    [InlineData("2probe", EngineIoPacketType.Ping, "probe")]
    [InlineData("3probe", EngineIoPacketType.Pong, "probe")]
    [InlineData("40", EngineIoPacketType.Message, "0")]
    [Trait("Member", "TryParsePacket")]
    public void TryParsePacket_WithValidControlAndMessageFrames_ParsesExpectedType(
        string rawFrame,
        EngineIoPacketType expectedType,
        string expectedPayload)
    {
        bool parsed = EngineIoV3Client.TryParsePacket(rawFrame, out EngineIoPacket? packet);

        _ = parsed.Should().BeTrue();
        _ = packet.Should().NotBeNull();
        _ = packet!.Type.Should().Be(expectedType);
        _ = packet.Payload.Should().Be(expectedPayload);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("9invalid")]
    [InlineData("0not-json")]
    [InlineData("0null")]
    [Trait("Member", "TryParsePacket")]
    public void TryParsePacket_WithInvalidFrames_ReturnsFalse(string? rawFrame)
    {
        bool parsed = EngineIoV3Client.TryParsePacket(rawFrame, out EngineIoPacket? packet);

        _ = parsed.Should().BeFalse();
        _ = packet.Should().BeNull();
    }

    #endregion

    #region ComputeReconnectDelay

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 2)]
    [InlineData(2, 4)]
    [InlineData(10, 60)]
    [Trait("Member", "ComputeReconnectDelay")]
    public void ComputeReconnectDelay_AppliesExponentialBackoffWithCap(int attempt, int expectedSeconds)
    {
        TimeSpan delay = EngineIoV3Client.ComputeReconnectDelay(
            attempt,
            baseDelay: TimeSpan.FromSeconds(1),
            maxDelay: TimeSpan.FromSeconds(60));

        _ = delay.Should().Be(TimeSpan.FromSeconds(expectedSeconds));
    }

    [Fact]
    [Trait("Member", "ComputeReconnectDelay")]
    public void ComputeReconnectDelay_WhenAttemptIsNegative_ThrowsArgumentOutOfRangeException()
    {
        Action action = () => EngineIoV3Client.ComputeReconnectDelay(-1);

        _ = action.Should().Throw<ArgumentOutOfRangeException>()
            .WithParameterName("attempt");
    }

    #endregion

    #region TryParseMessage

    [Fact]
    [Trait("Member", "TryParseMessage")]
    public void TryParseMessage_WithEventPayload_ExtractsEventNameAndClonedJson()
    {
        bool parsed = SocketIoV2Client.TryParseMessage("2[\"donation\",{\"amount\":25,\"currency\":\"USD\"}]", out SocketIoPacket? packet);

        _ = parsed.Should().BeTrue();
        _ = packet.Should().NotBeNull();
        _ = packet!.Type.Should().Be(SocketIoPacketType.Event);
        _ = packet.EventName.Should().Be("donation");
        _ = packet.Payload.Should().NotBeNull();
        _ = packet.Payload!.Value.GetProperty("amount").GetInt32().Should().Be(25);
        _ = packet.Payload.Value.GetProperty("currency").GetString().Should().Be("USD");
    }

    [Fact]
    [Trait("Member", "TryParseMessage")]
    public void TryParseMessage_WithControlAndNamespacedFrames_ParsesExpectedFields()
    {
        _ = SocketIoV2Client.TryParseMessage("0", out SocketIoPacket? connect).Should().BeTrue();
        _ = connect!.Type.Should().Be(SocketIoPacketType.Connect);
        _ = connect.Namespace.Should().BeNull();

        _ = SocketIoV2Client.TryParseMessage("1/alerts,", out SocketIoPacket? disconnect).Should().BeTrue();
        _ = disconnect!.Type.Should().Be(SocketIoPacketType.Disconnect);
        _ = disconnect.Namespace.Should().Be("/alerts");

        _ = SocketIoV2Client.TryParseMessage("4\"auth_failed\"", out SocketIoPacket? error).Should().BeTrue();
        _ = error!.Type.Should().Be(SocketIoPacketType.Error);
        _ = error.RawPayload.Should().Be("\"auth_failed\"");

        _ = SocketIoV2Client.TryParseMessage("2/alerts,[\"ping\"]", out SocketIoPacket? eventPacket).Should().BeTrue();
        _ = eventPacket!.Namespace.Should().Be("/alerts");
        _ = eventPacket.EventName.Should().Be("ping");
        _ = eventPacket.Payload.Should().BeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("9")]
    [InlineData("2{}")]
    [InlineData("2[]")]
    [InlineData("2[123]")]
    [InlineData("2[\"\"]")]
    [InlineData("2not-json")]
    [Trait("Member", "TryParseMessage")]
    public void TryParseMessage_WithMalformedPayloads_ReturnsFalse(string? payload)
    {
        bool parsed = SocketIoV2Client.TryParseMessage(payload, out SocketIoPacket? packet);

        _ = parsed.Should().BeFalse();
        _ = packet.Should().BeNull();
    }

    #endregion

    #region FormatEventFrame

    [Fact]
    [Trait("Member", "FormatEventFrame")]
    public void FormatEventFrame_EncodesEngineIoAndSocketIoPrefixes()
    {
        string frame = SocketIoV2Client.FormatEventFrame("authenticate", new { token = "secret" });

        _ = frame.Should().Be("42[\"authenticate\",{\"token\":\"secret\"}]");
    }

    #endregion

    #region KestrelLoopback

    [Fact]
    [Trait("Member", "ConnectAsync")]
    public async Task SocketIoV2Client_AgainstKestrelWebSocket_CompletesHandshakePingsAndExchangesEvents()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        TaskCompletionSource<string> observedQueryTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<string> serverReceivedEmitTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<bool> serverReceivedPingTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:0");

        await using WebApplication app = builder.Build();
        _ = app.UseWebSockets();
        _ = app.Map("/socket.io", async context =>
        {
            if (!context.WebSockets.IsWebSocketRequest)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            _ = observedQueryTcs.TrySetResult(context.Request.QueryString.Value ?? string.Empty);

            using WebSocket webSocket = await context.WebSockets.AcceptWebSocketAsync();
            await SendTextAsync(webSocket, "0{\"sid\":\"kestrel-sid\",\"pingInterval\":80,\"pingTimeout\":2000,\"upgrades\":[]}", cancellationToken);
            await SendTextAsync(webSocket, "40", cancellationToken);
            await SendTextAsync(webSocket, "42[\"event\",{\"message\":\"hello\"}]", cancellationToken);

            byte[] receiveBuffer = new byte[4096];
            while (webSocket.State == WebSocketState.Open && !cancellationToken.IsCancellationRequested)
            {
                ValueWebSocketReceiveResult received = await webSocket.ReceiveAsync(receiveBuffer.AsMemory(), cancellationToken);
                if (received.MessageType == WebSocketMessageType.Close)
                {
                    break;
                }

                string text = Encoding.UTF8.GetString(receiveBuffer.AsSpan(0, received.Count));
                if (text == "2")
                {
                    _ = serverReceivedPingTcs.TrySetResult(true);
                    await SendTextAsync(webSocket, "3", cancellationToken);
                }
                else if (text.StartsWith("42[\"ack\"", StringComparison.Ordinal))
                {
                    _ = serverReceivedEmitTcs.TrySetResult(text);
                }
            }
        });

        await app.StartAsync(cancellationToken);
        Uri serverAddress = GetLoopbackWebSocketUri(app, "/socket.io");

        await using SocketIoV2Client client = new();
        TaskCompletionSource<bool> connectedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<SocketIoPacket> receivedEventTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        client.Connected += (sender, args) => _ = connectedTcs.TrySetResult(true);

        client.EventReceived += (sender, args) => _ = receivedEventTcs.TrySetResult(args.Packet);

        await client.ConnectAsync(serverAddress, cancellationToken: cancellationToken);
        await client.EmitAsync("ack", new { ok = true }, cancellationToken: cancellationToken);

        string query = await observedQueryTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        _ = await connectedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        SocketIoPacket inboundEvent = await receivedEventTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        string outboundEmit = await serverReceivedEmitTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        _ = await serverReceivedPingTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);

        await WaitUntilAsync(() => client.ReceivedPongCount >= 1, TimeSpan.FromSeconds(5), cancellationToken);

        _ = query.Should().Contain("EIO=3").And.Contain("transport=websocket");
        _ = client.SessionId.Should().Be("kestrel-sid");
        _ = client.SentPingCount.Should().BeGreaterThanOrEqualTo(1);
        _ = client.ReceivedPongCount.Should().BeGreaterThanOrEqualTo(1);
        _ = inboundEvent.EventName.Should().Be("event");
        _ = inboundEvent.Payload.Should().NotBeNull();
        _ = inboundEvent.Payload!.Value.GetProperty("message").GetString().Should().Be("hello");
        _ = outboundEmit.Should().Be("42[\"ack\",{\"ok\":true}]");

        await client.DisconnectAsync(cancellationToken);
        await app.StopAsync(cancellationToken);
    }

    [Fact]
    [Trait("Member", "ConnectAsync")]
    public async Task EngineIoV3Client_WhenServerSendsOversizedFrame_ClosesWithMessageTooBig()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        TaskCompletionSource<WebSocketCloseStatus?> serverObservedCloseStatusTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:0");

        await using WebApplication app = builder.Build();
        _ = app.UseWebSockets();
        _ = app.Map("/oversized", async context =>
        {
            if (!context.WebSockets.IsWebSocketRequest)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            using WebSocket webSocket = await context.WebSockets.AcceptWebSocketAsync();
            await SendTextAsync(webSocket, "0{\"sid\":\"big-test\",\"pingInterval\":60000,\"pingTimeout\":5000,\"upgrades\":[]}", cancellationToken);

            string oversizedPayload = "42[\"big\",\"" + new string('x', 512) + "\"]";
            await SendTextAsync(webSocket, oversizedPayload, cancellationToken);

            byte[] drainBuffer = new byte[256];
            while (webSocket.State is WebSocketState.Open or WebSocketState.CloseSent)
            {
                ValueWebSocketReceiveResult result = await webSocket.ReceiveAsync(drainBuffer.AsMemory(), cancellationToken);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    _ = serverObservedCloseStatusTcs.TrySetResult(webSocket.CloseStatus);
                    break;
                }
            }
        });

        await app.StartAsync(cancellationToken);
        Uri serverAddress = GetLoopbackWebSocketUri(app, "/oversized");

        await using EngineIoV3Client client = new(maxMessageBytes: 128, receiveBufferBytes: 64);
        TaskCompletionSource<WebSocketCloseStatus?> clientClosedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        client.Closed += (sender, args) => _ = clientClosedTcs.TrySetResult(args.CloseStatus);

        await client.ConnectAsync(serverAddress, cancellationToken: cancellationToken);

        WebSocketCloseStatus? clientStatus = await clientClosedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        WebSocketCloseStatus? serverStatus = await serverObservedCloseStatusTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);

        _ = clientStatus.Should().Be(WebSocketCloseStatus.MessageTooBig);
        _ = serverStatus.Should().Be(WebSocketCloseStatus.MessageTooBig);

        await app.StopAsync(cancellationToken);
    }

    #endregion

    #region DisposeAsync

    [Fact]
    [Trait("Member", "DisposeAsync")]
    public async Task DisposeAsync_AfterDisconnectAndReconnect_IsIdempotentAndRejectsSubsequentOperations()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        int connectionCount = 0;

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:0");

        await using WebApplication app = builder.Build();
        _ = app.UseWebSockets();
        _ = app.Map("/lifecycle", async context =>
        {
            if (!context.WebSockets.IsWebSocketRequest)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            int sessionNumber = Interlocked.Increment(ref connectionCount);
            using WebSocket webSocket = await context.WebSockets.AcceptWebSocketAsync();
            await SendTextAsync(webSocket, $"0{{\"sid\":\"lifecycle-{sessionNumber}\",\"pingInterval\":60000,\"pingTimeout\":5000,\"upgrades\":[]}}", cancellationToken);

            byte[] receiveBuffer = new byte[1024];
            while (webSocket.State == WebSocketState.Open && !cancellationToken.IsCancellationRequested)
            {
                ValueWebSocketReceiveResult result = await webSocket.ReceiveAsync(receiveBuffer.AsMemory(), cancellationToken);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    break;
                }
            }
        });

        await app.StartAsync(cancellationToken);
        Uri serverAddress = GetLoopbackWebSocketUri(app, "/lifecycle");

        await using EngineIoV3Client client = new();

        await client.ConnectAsync(serverAddress, cancellationToken: cancellationToken);
        _ = client.IsConnected.Should().BeTrue();
        _ = client.SessionId.Should().Be("lifecycle-1");

        await client.DisconnectAsync(cancellationToken);
        _ = client.IsConnected.Should().BeFalse();

        await client.ConnectAsync(serverAddress, cancellationToken: cancellationToken);
        _ = client.IsConnected.Should().BeTrue();
        _ = client.SessionId.Should().Be("lifecycle-2");

        await client.DisposeAsync();
        _ = client.IsConnected.Should().BeFalse();

        await client.DisposeAsync();

        Func<Task> connectAfterDispose = () => client.ConnectAsync(serverAddress, cancellationToken: cancellationToken);
        Func<Task> sendAfterDispose = () => client.SendRawAsync(EngineIoPacketType.Ping, cancellationToken: cancellationToken);

        _ = await connectAfterDispose.Should().ThrowAsync<ObjectDisposedException>();
        _ = await sendAfterDispose.Should().ThrowAsync<ObjectDisposedException>();

        await app.StopAsync(cancellationToken);
    }

    #endregion

    private static Uri GetLoopbackWebSocketUri(WebApplication app, string path)
    {
        IServerAddressesFeature addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!;
        Uri httpUri = new(addresses.Addresses.Single());
        return new($"ws://{httpUri.Host}:{httpUri.Port}{path}");
    }

    private static ValueTask SendTextAsync(WebSocket webSocket, string text, CancellationToken cancellationToken)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        return webSocket.SendAsync(bytes.AsMemory(), WebSocketMessageType.Text, endOfMessage: true, cancellationToken);
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout, CancellationToken cancellationToken)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow + timeout;
        while (!condition())
        {
            if (DateTimeOffset.UtcNow >= deadline)
            {
                throw new TimeoutException("Timed out waiting for expected WebSocket state.");
            }

            await Task.Delay(TimeSpan.FromMilliseconds(15), cancellationToken);
        }
    }
}
