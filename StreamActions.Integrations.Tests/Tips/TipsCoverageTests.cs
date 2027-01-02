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

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Integrations.Tips.BuyMeACoffee;
using StreamActions.Integrations.Tips.Fourthwall;
using StreamActions.Integrations.Tips.Kofi;
using StreamActions.Integrations.Tips.Patreon;
using StreamActions.Integrations.Tips.StreamElements;
using StreamActions.Integrations.Tips.Streamlabs;
using StreamActions.Integrations.Tips.Throne;
using StreamActions.Integrations.Tips.TipeeeStream;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace StreamActions.Integrations.Tests.Tips;

public sealed class TipsCoverageTests
{
    #region StreamElementsAstroClient

    [Fact]
    [Trait("Member", "StreamElementsClosedEventArgs")]
    public void StreamElementsClosedEventArgs_WhenConstructed_ExposesStatusAndDescription()
    {
        StreamElementsClosedEventArgs args = new(WebSocketCloseStatus.NormalClosure, "closed cleanly");

        _ = args.CloseStatus.Should().Be(WebSocketCloseStatus.NormalClosure);
        _ = args.CloseDescription.Should().Be("closed cleanly");
    }

    [Fact]
    [Trait("Member", "ComputeRetryDelay")]
    public async Task StreamElementsAstroClient_ComputeRetryDelayAndGetRetryDelay_HandlesCapsPastDateAndNegativeArgs()
    {
        DateTimeOffset now = new(2026, 7, 15, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(now);
        await using StreamElementsAstroClient client = new(timeProvider: timeProvider);

        Action negativeBase = () => StreamElementsAstroClient.ComputeRetryDelay(null, 0, baseDelay: TimeSpan.FromSeconds(-1));
        Action negativeMax = () => StreamElementsAstroClient.ComputeRetryDelay(null, 0, maxDelay: TimeSpan.FromSeconds(-1));

        _ = negativeBase.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("baseDelay");
        _ = negativeMax.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("maxDelay");

        using HttpResponseMessage cappedDelta = new(HttpStatusCode.ServiceUnavailable);
        cappedDelta.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromMinutes(5));

        using HttpResponseMessage pastDate = new(HttpStatusCode.TooManyRequests);
        pastDate.Headers.RetryAfter = new RetryConditionHeaderValue(now.AddSeconds(-30));

        using HttpResponseMessage futureCappedDate = new(HttpStatusCode.TooManyRequests);
        futureCappedDate.Headers.RetryAfter = new RetryConditionHeaderValue(now.AddMinutes(10));

        using HttpResponseMessage nonRetryable = new(HttpStatusCode.BadRequest);
        nonRetryable.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(15));

        _ = StreamElementsAstroClient.ComputeRetryDelay(cappedDelta, 0, timeProvider, maxDelay: TimeSpan.FromSeconds(30))
            .Should().Be(TimeSpan.FromSeconds(30));
        _ = StreamElementsAstroClient.ComputeRetryDelay(pastDate, 0, timeProvider)
            .Should().Be(TimeSpan.Zero);
        _ = StreamElementsAstroClient.ComputeRetryDelay(futureCappedDate, 0, timeProvider, maxDelay: TimeSpan.FromSeconds(45))
            .Should().Be(TimeSpan.FromSeconds(45));
        _ = client.GetRetryDelay(nonRetryable, attempt: 1)
            .Should().Be(TimeSpan.FromSeconds(2));
    }

    [Fact]
    [Trait("Member", "SubscribeAsync")]
    public async Task StreamElementsAstroClient_WhenNotConnected_ThrowsInvalidOperationException()
    {
        await using StreamElementsAstroClient client = new();

        Func<Task<string>> act = () => client.SubscribeAsync("tok-1", cancellationToken: TestContext.Current.CancellationToken);

        _ = await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    [Trait("Member", "ConnectAsync")]
    public async Task StreamElementsAstroClient_HandlesFragmentedFramesInvalidFramesErrorsAndClose()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        string bigMessage = "{\"type\":\"message\",\"topic\":\"channel.activities\",\"data\":{\"_id\":\"m1\",\"type\":\"tip\",\"amount\":\"12.50\",\"isMock\":1,\"items\":[{},\"Poster\"]}}";
        TaskCompletionSource readyToCloseTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        await using WebApplication app = await StartWebSocketServerAsync("/astro", async context =>
        {
            using WebSocket webSocket = await context.WebSockets.AcceptWebSocketAsync();

            // Non-text single frame and non-text fragmented frame.
            await webSocket.SendAsync(new byte[] { 1, 2 }.AsMemory(), WebSocketMessageType.Binary, endOfMessage: true, cancellationToken);
            await webSocket.SendAsync(new byte[] { 3, 4 }.AsMemory(), WebSocketMessageType.Binary, endOfMessage: false, cancellationToken);
            await webSocket.SendAsync(new byte[] { 5, 6 }.AsMemory(), WebSocketMessageType.Binary, endOfMessage: true, cancellationToken);

            // Ignored malformed/non-object/typeless/unknown frames.
            await SendTextAsync(webSocket, "{bad-json", cancellationToken);
            await SendTextAsync(webSocket, "[1,2,3]", cancellationToken);
            await SendTextAsync(webSocket, "{\"data\":{}}", cancellationToken);
            await SendTextAsync(webSocket, "{\"type\":\"unknown\"}", cancellationToken);

            // Welcome with uppercase property names to trigger case-insensitive fallback.
            await SendTextAsync(webSocket, "{\"type\":\"welcome\",\"CONNECTIONID\":\"cid-ci\",\"RECONNECTTOKEN\":\"rt-ci\"}", cancellationToken);

            // Response carrying error inside data object and another response with no data.
            await SendTextAsync(webSocket, "{\"type\":\"response\",\"nonce\":\"n1\",\"data\":{\"error\":\"bad_token\"}}", cancellationToken);
            await SendTextAsync(webSocket, "{\"type\":\"response\",\"nonce\":\"n2\"}", cancellationToken);

            // Message with non-object data (ignored).
            await SendTextAsync(webSocket, "{\"type\":\"message\",\"data\":\"oops\"}", cancellationToken);

            // Multi-fragment valid message forcing assembledBuffer growth.
            byte[] messageBytes = Encoding.UTF8.GetBytes(bigMessage);
            await webSocket.SendAsync(messageBytes.AsMemory(0, 24), WebSocketMessageType.Text, endOfMessage: false, cancellationToken);
            await webSocket.SendAsync(messageBytes.AsMemory(24, 24), WebSocketMessageType.Text, endOfMessage: false, cancellationToken);
            await webSocket.SendAsync(messageBytes.AsMemory(48, 24), WebSocketMessageType.Text, endOfMessage: false, cancellationToken);
            await webSocket.SendAsync(messageBytes.AsMemory(72), WebSocketMessageType.Text, endOfMessage: true, cancellationToken);

            await readyToCloseTcs.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
            await webSocket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "server-bye", cancellationToken);
        }, cancellationToken);

        await using StreamElementsAstroClient client = new(
            GetLoopbackWebSocketUri(app, "/astro"),
            maxMessageBytes: 512,
            receiveBufferBytes: 24);

        TaskCompletionSource<StreamElementsWelcomeEventArgs> welcomeTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<StreamElementsSubscribeResponseEventArgs> errorResponseTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<StreamElementsActivity> activityTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<StreamElementsClosedEventArgs> closedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        client.WelcomeReceived += (sender, args) => _ = welcomeTcs.TrySetResult(args);
        client.SubscribeResponseReceived += (sender, args) =>
        {
            if (args.Nonce == "n1")
            {
                _ = errorResponseTcs.TrySetResult(args);
            }
        };
        client.ActivityReceived += (sender, args) => _ = activityTcs.TrySetResult(args.Activity);
        client.Closed += (sender, args) => _ = closedTcs.TrySetResult(args);

        await client.ConnectAsync(cancellationToken: cancellationToken);

        Func<Task> doubleConnect = () => client.ConnectAsync(cancellationToken: cancellationToken);
        _ = await doubleConnect.Should().ThrowAsync<InvalidOperationException>();

        string autoNonce = await client.SubscribeAsync("tok-auto", cancellationToken: cancellationToken);
        _ = autoNonce.Should().NotBeNullOrWhiteSpace();

        StreamElementsWelcomeEventArgs welcome = await welcomeTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        StreamElementsSubscribeResponseEventArgs errResp = await errorResponseTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        StreamElementsActivity activity = await activityTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        _ = readyToCloseTcs.TrySetResult();
        StreamElementsClosedEventArgs closed = await closedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);

        _ = welcome.ConnectionId.Should().Be("cid-ci");
        _ = welcome.ReconnectToken.Should().Be("rt-ci");
        _ = errResp.Succeeded.Should().BeFalse();
        _ = errResp.Error.Should().Be("bad_token");
        _ = activity.Amount.Should().Be(12.50m);
        _ = activity.IsTest.Should().BeTrue();
        _ = activity.ItemName.Should().Be("Poster");
        _ = closed.CloseStatus.Should().Be(WebSocketCloseStatus.NormalClosure);

        await client.DisposeAsync();
        await client.DisposeAsync();
        await app.StopAsync(cancellationToken);
    }

    [Fact]
    [Trait("Member", "ConnectAsync")]
    public async Task StreamElementsAstroClient_WhenFrameExceedsMaxOrClampsGrowth_ClosesWithMessageTooBig()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        string oversized = "{\"type\":\"message\",\"data\":\"" + new string('x', 200) + "\"}";

        await using WebApplication app = await StartWebSocketServerAsync("/astro-big", async context =>
        {
            using WebSocket webSocket = await context.WebSockets.AcceptWebSocketAsync();
            await SendTextAsync(webSocket, oversized, cancellationToken);
            byte[] drain = new byte[128];
            while (webSocket.State is WebSocketState.Open or WebSocketState.CloseSent)
            {
                ValueWebSocketReceiveResult result = await webSocket.ReceiveAsync(drain.AsMemory(), cancellationToken);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    break;
                }
            }
        }, cancellationToken);

        await using StreamElementsAstroClient client = new(
            GetLoopbackWebSocketUri(app, "/astro-big"),
            maxMessageBytes: 64,
            receiveBufferBytes: 32);

        TaskCompletionSource<StreamElementsClosedEventArgs> closedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        client.Closed += (sender, args) => _ = closedTcs.TrySetResult(args);

        await client.ConnectAsync(cancellationToken: cancellationToken);
        StreamElementsClosedEventArgs closed = await closedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);

        _ = closed.CloseStatus.Should().Be(WebSocketCloseStatus.MessageTooBig);
        await app.StopAsync(cancellationToken);
    }

    [Fact]
    [Trait("Member", "ConnectAsync")]
    public async Task StreamElementsAstroClient_WhenGrowthClampsToMaxSizeAndServerAborts_RaisesClosed()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        const string exactText = "{\"type\":\"welcome\",\"connection_id\":\"cid-clamp-1\"}";
        TaskCompletionSource<StreamElementsWelcomeEventArgs> welcomeReceivedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        await using WebApplication app = await StartWebSocketServerAsync("/astro-clamp", async context =>
        {
            using WebSocket webSocket = await context.WebSockets.AcceptWebSocketAsync();
            byte[] bytes = Encoding.UTF8.GetBytes(exactText);
            await webSocket.SendAsync(bytes.AsMemory(0, 16), WebSocketMessageType.Text, endOfMessage: false, cancellationToken);
            await webSocket.SendAsync(bytes.AsMemory(16, 16), WebSocketMessageType.Text, endOfMessage: false, cancellationToken);
            await webSocket.SendAsync(bytes.AsMemory(32), WebSocketMessageType.Text, endOfMessage: true, cancellationToken);
            _ = await welcomeReceivedTcs.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
            context.Abort();
        }, cancellationToken);

        await using StreamElementsAstroClient client = new(
            GetLoopbackWebSocketUri(app, "/astro-clamp"),
            maxMessageBytes: 48,
            receiveBufferBytes: 16);

        TaskCompletionSource<StreamElementsClosedEventArgs> closedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        client.WelcomeReceived += (sender, args) => _ = welcomeReceivedTcs.TrySetResult(args);
        client.Closed += (sender, args) => _ = closedTcs.TrySetResult(args);

        await client.ConnectAsync(cancellationToken: cancellationToken);
        StreamElementsWelcomeEventArgs welcome = await welcomeReceivedTcs.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
        StreamElementsClosedEventArgs closed = await closedTcs.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);

        _ = Encoding.UTF8.GetByteCount(exactText).Should().Be(48);
        _ = welcome.ConnectionId.Should().Be("cid-clamp-1");
        _ = closed.CloseDescription.Should().NotBeNullOrWhiteSpace();
        await app.StopAsync(cancellationToken);
    }

    [Fact]
    [Trait("Member", "FromJsonElement")]
    public void StreamElementsActivity_FromJsonElement_CoversAllValueKindsAndFallbacks()
    {
        using JsonDocument doc = JsonDocument.Parse("""
            {
              "ID": 42,
              "createdAt": 1700000000,
              "isMock": "true",
              "amount": "bad-decimal",
              "data": {
                "currency": true,
                "message": false,
                "items": [123, {"title": "Cap"}]
              }
            }
            """);

        using JsonDocument badTimestampDoc = JsonDocument.Parse("""
            {
              "createdAt": 99999999999999,
              "amount": true,
              "isMock": "not-bool",
              "data": { "createdAt": "2026-07-01T10:00:00Z", "items": [] }
            }
            """);

        using JsonDocument arrayDoc = JsonDocument.Parse("[]");

        StreamElementsActivity? nullResult = StreamElementsActivity.FromJsonElement("topic", arrayDoc.RootElement);
        StreamElementsActivity? parsed = StreamElementsActivity.FromJsonElement(null, doc.RootElement);
        StreamElementsActivity? fallback = StreamElementsActivity.FromJsonElement("t", badTimestampDoc.RootElement);

        _ = nullResult.Should().BeNull();
        _ = parsed.Should().NotBeNull();
        _ = parsed!.Id.Should().Be("42");
        _ = parsed.Currency.Should().Be("true");
        _ = parsed.Message.Should().Be("false");
        _ = parsed.ItemName.Should().Be("Cap");
        _ = parsed.IsTest.Should().BeTrue();
        _ = parsed.TimestampUtc.Should().Be(DateTimeOffset.FromUnixTimeSeconds(1700000000));
        _ = parsed.Amount.Should().BeNull();

        _ = fallback.Should().NotBeNull();
        _ = fallback!.TimestampUtc.Should().Be(new DateTimeOffset(2026, 7, 1, 10, 0, 0, TimeSpan.Zero));
        _ = fallback.Amount.Should().BeNull();
        _ = fallback.IsTest.Should().BeNull();
    }

    #endregion StreamElementsAstroClient

    #region TipeeeStream

    [Theory]
    [InlineData(null, 443)]
    [InlineData(" ", 443)]
    [InlineData("sso.tipeeestream.com", null)]
    [InlineData("sso.tipeeestream.com", 0)]
    [Trait("Member", "ToWebSocketUri")]
    public void TipeeeStreamSocketEndpoint_ToWebSocketUri_WhenHostOrPortInvalid_ThrowsInvalidOperationException(string? host, int? port)
    {
        TipeeeStreamSocketEndpoint endpoint = new() { Host = host, Port = port };

        Action act = () => endpoint.ToWebSocketUri();

        _ = act.Should().Throw<InvalidOperationException>();
    }

    [Theory]
    [InlineData("https://sso.tipeeestream.com", 8443, true, "wss", 8443)]
    [InlineData("wss://sso.tipeeestream.com", 8443, false, "wss", 8443)]
    [InlineData("http://sso.tipeeestream.com", 8080, true, "ws", 8080)]
    [InlineData("ws://sso.tipeeestream.com", 8080, true, "ws", 8080)]
    [InlineData("ftp://sso.tipeeestream.com", 9000, true, "wss", 9000)]
    [InlineData("ftp://sso.tipeeestream.com", 9000, false, "ws", 9000)]
    [InlineData("sso.tipeeestream.com", 8081, false, "ws", 8081)]
    [Trait("Member", "ToWebSocketUri")]
    public void TipeeeStreamSocketEndpoint_ToWebSocketUri_MapsSchemesAndPortsCorrectly(
        string host,
        int port,
        bool useTls,
        string expectedScheme,
        int expectedPort)
    {
        TipeeeStreamSocketEndpoint endpoint = new() { Host = host, Port = port };

        Uri uri = endpoint.ToWebSocketUri(useTls);

        _ = uri.Should().HaveScheme(expectedScheme);
        _ = uri.Port.Should().Be(expectedPort);
    }

    [Fact]
    [Trait("Member", "TipeeeStreamClient")]
    public async Task TipeeeStreamClient_GetEventsAsync_CoversValidationFiltersTimestampsAndNonObjectRoot()
    {
        List<Uri> captured = [];
        using StubHttpMessageHandler handler = new((request, ct) =>
        {
            captured.Add(request.RequestUri!);
            string body = captured.Count == 1 ? "{\"events\":[]}" : "[]";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
        });
        using HttpClient httpClient = new(handler);

        TipeeeStreamClient client = new(httpClient, new("https://api.example.test/tipeee"));
        CancellationToken ct = TestContext.Current.CancellationToken;

        Func<Task<TipeeeStreamEventsResponse>> badLimit = () => client.GetEventsAsync("key", limit: 0, cancellationToken: ct);
        Func<Task<TipeeeStreamEventsResponse>> badPage = () => client.GetEventsAsync("key", page: 0, cancellationToken: ct);
        _ = await badLimit.Should().ThrowAsync<ArgumentOutOfRangeException>().WithParameterName("limit");
        _ = await badPage.Should().ThrowAsync<ArgumentOutOfRangeException>().WithParameterName("page");

        DateTimeOffset start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        DateTimeOffset end = new(2026, 1, 2, 0, 0, 0, TimeSpan.Zero);
        _ = await client.GetEventsAsync("key", types: ["donation", " ", "follow"], limit: 10, page: 2, start: start, end: end, cancellationToken: ct);
        TipeeeStreamEventsResponse nonObject = await client.GetEventsAsync("key", cancellationToken: ct);

        _ = captured[0].Query.Should().Contain("type%5B%5D=donation")
            .And.Contain("type%5B%5D=follow")
            .And.Contain("start=")
            .And.Contain("end=");
        _ = nonObject.Events.Should().BeEmpty();
    }

    [Fact]
    [Trait("Member", "TipeeeStreamSocketClient")]
    public async Task TipeeeStreamSocketClient_ForwardsErrorClosedIgnoresInvalidEventsAndValidatesReconnect()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        using StubHttpMessageHandler handler = new((request, ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"datas\":{\"host\":\"127.0.0.1\",\"port\":1}}", Encoding.UTF8, "application/json")
            }));
        using HttpClient httpClient = new(handler);
        TipeeeStreamClient apiClient = new(httpClient);
        TaskCompletionSource readyToCloseTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        await using WebApplication app = await StartWebSocketServerAsync("/tipeee-ws", async context =>
        {
            using WebSocket webSocket = await context.WebSockets.AcceptWebSocketAsync();
            await SendTextAsync(webSocket, "0{\"sid\":\"tp-1\",\"pingInterval\":60000,\"pingTimeout\":5000,\"upgrades\":[]}", cancellationToken);
            await SendTextAsync(webSocket, "42[\"other\",{}]", cancellationToken);
            await SendTextAsync(webSocket, "42[\"new-event\",{\"type\":\"follow\"}]", cancellationToken);
            await SendTextAsync(webSocket, "44\"socket-error\"", cancellationToken);
            await readyToCloseTcs.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
            await webSocket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", cancellationToken);
        }, cancellationToken);

        Uri wsUri = GetLoopbackWebSocketUri(app, "/tipeee-ws");
        await using TipeeeStreamSocketClient client = new(apiClient, endpointUriBuilder: _ => wsUri);

        Func<Task> reconnectBeforeConnect = () => client.ReconnectAsync(cancellationToken);
        _ = await reconnectBeforeConnect.Should().ThrowAsync<InvalidOperationException>();

        TaskCompletionSource<SocketIoErrorEventArgs> errorTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<EngineIoClosedEventArgs> closedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        client.ErrorReceived += (sender, args) => _ = errorTcs.TrySetResult(args);
        client.Closed += (sender, args) => _ = closedTcs.TrySetResult(args);

        await client.ConnectAsync("api-key-1", cancellationToken: cancellationToken);

        SocketIoErrorEventArgs error = await errorTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        _ = readyToCloseTcs.TrySetResult();
        EngineIoClosedEventArgs closed = await closedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);

        _ = error.RawPayload.Should().Be("\"socket-error\"");
        _ = closed.CloseStatus.Should().Be(WebSocketCloseStatus.NormalClosure);

        await client.DisposeAsync();
        await client.DisposeAsync();
        await app.StopAsync(cancellationToken);
    }

    [Fact]
    [Trait("Member", "FromJsonElement")]
    public void TipeeeStreamEvent_FromJsonElement_HandlesNonObjectPrimitivesAndTimestamps()
    {
        using JsonDocument arrayDoc = JsonDocument.Parse("[]");
        using JsonDocument doc = JsonDocument.Parse("""
            {
              "ID": 99,
              "type": true,
              "ref": false,
              "amount": true,
              "created_at": 1700000000
            }
            """);
        using JsonDocument badDateDoc = JsonDocument.Parse("""
            {
              "created_at": 99999999999999,
              "parameters": { "created_at": "invalid-date" }
            }
            """);

        _ = TipeeeStreamEvent.FromJsonElement(arrayDoc.RootElement).Should().BeNull();

        TipeeeStreamEvent? parsed = TipeeeStreamEvent.FromJsonElement(doc.RootElement);
        _ = parsed.Should().NotBeNull();
        _ = parsed!.Id.Should().Be("99");
        _ = parsed.Type.Should().Be("true");
        _ = parsed.Ref.Should().Be("false");
        _ = parsed.Amount.Should().BeNull();
        _ = parsed.CreatedAtUtc.Should().Be(DateTimeOffset.FromUnixTimeSeconds(1700000000));

        TipeeeStreamEvent? badDate = TipeeeStreamEvent.FromJsonElement(badDateDoc.RootElement);
        _ = badDate.Should().NotBeNull();
        _ = badDate!.CreatedAtUtc.Should().BeNull();
    }

    #endregion TipeeeStream

    #region BuyMeACoffee

    [Fact]
    [Trait("Member", "BuyMeACoffeeJsonParser")]
    public void BuyMeACoffeeJsonParser_CoversAllScalarTypesAndNullGuards()
    {
        using JsonDocument doc = JsonDocument.Parse("""
            {
              "STR_NUM": 123,
              "str_true": true,
              "str_false": false,
              "dec_bad_type": true,
              "bool_num_one": 1,
              "bool_num_zero": 0,
              "bool_str_true": "true",
              "bool_str_one": "1",
              "bool_str_zero": "0",
              "bool_str_bad": "maybe",
              "bool_arr": [],
              "ts_unix": 1700000000,
              "ts_unix_oob": 99999999999999,
              "ts_str_unix": "1700000060",
              "ts_str_unix_oob": "99999999999999",
              "ts_iso": "2026-07-02T08:00:00Z",
              "ts_blank": " ",
              "ts_bad_type": true,
              "uri_ftp": "ftp://example.com"
            }
            """);
        using JsonDocument arrayDoc = JsonDocument.Parse("[]");
        JsonElement root = doc.RootElement;

        _ = BuyMeACoffeeJsonParser.ReadString(root, "str_num").Should().Be("123");
        _ = BuyMeACoffeeJsonParser.ReadString(root, "str_true").Should().Be("true");
        _ = BuyMeACoffeeJsonParser.ReadString(root, "str_false").Should().Be("false");
        _ = BuyMeACoffeeJsonParser.ReadDecimal(root, "missing").Should().BeNull();
        _ = BuyMeACoffeeJsonParser.ReadDecimal(root, "dec_bad_type").Should().BeNull();
        _ = BuyMeACoffeeJsonParser.ReadBoolean(root, "bool_num_one").Should().BeTrue();
        _ = BuyMeACoffeeJsonParser.ReadBoolean(root, "bool_num_zero").Should().BeFalse();
        _ = BuyMeACoffeeJsonParser.ReadBoolean(root, "bool_str_true").Should().BeTrue();
        _ = BuyMeACoffeeJsonParser.ReadBoolean(root, "bool_str_one").Should().BeTrue();
        _ = BuyMeACoffeeJsonParser.ReadBoolean(root, "bool_str_zero").Should().BeFalse();
        _ = BuyMeACoffeeJsonParser.ReadBoolean(root, "bool_str_bad").Should().BeNull();
        _ = BuyMeACoffeeJsonParser.ReadBoolean(root, "bool_arr").Should().BeNull();
        _ = BuyMeACoffeeJsonParser.ReadTimestampUtc(root, "ts_unix").Should().Be(DateTimeOffset.FromUnixTimeSeconds(1700000000));
        _ = BuyMeACoffeeJsonParser.ReadTimestampUtc(root, "ts_unix_oob").Should().BeNull();
        _ = BuyMeACoffeeJsonParser.ReadTimestampUtc(root, "ts_str_unix").Should().Be(DateTimeOffset.FromUnixTimeSeconds(1700000060));
        _ = BuyMeACoffeeJsonParser.ReadTimestampUtc(root, "ts_str_unix_oob").Should().BeNull();
        _ = BuyMeACoffeeJsonParser.ReadTimestampUtc(root, "ts_iso").Should().Be(new DateTimeOffset(2026, 7, 2, 8, 0, 0, TimeSpan.Zero));
        _ = BuyMeACoffeeJsonParser.ReadTimestampUtc(root, "ts_blank").Should().BeNull();
        _ = BuyMeACoffeeJsonParser.ReadTimestampUtc(root, "ts_bad_type").Should().BeNull();
        _ = BuyMeACoffeeJsonParser.ReadUri(root, "uri_ftp").Should().BeNull();
        _ = BuyMeACoffeeJsonParser.ParsePagedResponse(arrayDoc.RootElement, BuyMeACoffeeSupporter.FromJsonElement).Data.Should().BeEmpty();
        _ = BuyMeACoffeeSupporter.FromJsonElement(arrayDoc.RootElement).Should().BeNull();
        _ = BuyMeACoffeeSubscription.FromJsonElement(arrayDoc.RootElement).Should().BeNull();
        _ = BuyMeACoffeeExtra.FromJsonElement(arrayDoc.RootElement).Should().BeNull();
    }

    [Fact]
    [Trait("Member", "ParseAndVerify")]
    public void BuyMeACoffeeWebhookParser_CoversMalformedBodiesExtrasSummaryAndCoffeePriceFallback()
    {
        const string secret = "bmc-secret";

        BuyMeACoffeeWebhookParseResult badJson = BuyMeACoffeeWebhookParser.ParseAndVerify(
            "{not-json"u8,
            secret,
            ComputeHmacSha256Hex("{not-json"u8, secret));
        _ = badJson.IsValid.Should().BeFalse();
        _ = badJson.Status.Should().Be(BuyMeACoffeeWebhookParseResult.BuyMeACoffeeWebhookParseStatuses.MalformedPayload);

        BuyMeACoffeeWebhookParseResult arrayJson = BuyMeACoffeeWebhookParser.ParseAndVerify(
            "[]"u8,
            secret,
            ComputeHmacSha256Hex("[]"u8, secret));
        _ = arrayJson.Status.Should().Be(BuyMeACoffeeWebhookParseResult.BuyMeACoffeeWebhookParseStatuses.MalformedPayload);

        const string extrasBody = """
            {
              "type": "extra_purchase.created",
              "event_id": "evt-1",
              "response": {
                "supporter_name": "Sam",
                "extras": [
                  "ignored",
                  { "title": "Sticker", "quantity": 2, "price": "3.50" },
                  { "title": "Wallpaper", "price": 5 }
                ]
              }
            }
            """;
        byte[] extrasBytes = Encoding.UTF8.GetBytes(extrasBody);
        BuyMeACoffeeWebhookParseResult extrasResult = BuyMeACoffeeWebhookParser.ParseAndVerify(
            extrasBytes,
            secret,
            ComputeHmacSha256Hex(extrasBytes, secret));

        _ = extrasResult.IsValid.Should().BeTrue();
        _ = extrasResult.Event!.ItemName.Should().Be("Sticker, Wallpaper");
        _ = extrasResult.Event.Quantity.Should().Be(2);
        _ = extrasResult.Event.Amount.Should().Be(12.00m);

        const string coffeeBody = """
            {
              "type": "donation.created",
              "support_id": "sup-9",
              "support_coffee_price": 4,
              "support_coffees": 3,
              "currency": "usd"
            }
            """;
        byte[] coffeeBytes = Encoding.UTF8.GetBytes(coffeeBody);
        BuyMeACoffeeWebhookParseResult coffeeResult = BuyMeACoffeeWebhookParser.ParseAndVerify(
            coffeeBytes,
            secret,
            ComputeHmacSha256Hex(coffeeBytes, secret));

        _ = coffeeResult.IsValid.Should().BeTrue();
        _ = coffeeResult.Event!.Amount.Should().Be(12m);
    }

    [Fact]
    [Trait("Member", "BuyMeACoffeeClient")]
    public async Task BuyMeACoffeeClient_WhenPageIsNonPositive_ThrowsArgumentOutOfRangeException()
    {
        using StubHttpMessageHandler handler = new((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
        using HttpClient httpClient = new(handler);
        BuyMeACoffeeClient client = new(httpClient, new("https://api.example.test/bmc"));

        Func<Task<BuyMeACoffeePagedResponse<BuyMeACoffeeSupporter>>> act =
            () => client.GetSupportersAsync("token", page: 0, cancellationToken: TestContext.Current.CancellationToken);

        _ = await act.Should().ThrowAsync<ArgumentOutOfRangeException>().WithParameterName("page");
    }

    #endregion BuyMeACoffee

    #region Throne

    [Fact]
    [Trait("Member", "ThroneJsonParser")]
    public void ThroneJsonParser_CoversAllScalarTypesAndTimestamps()
    {
        using JsonDocument doc = JsonDocument.Parse("""
            {
              "STR_NUM": 7,
              "str_true": true,
              "str_false": false,
              "bool_num_one": 1,
              "bool_num_zero": 0,
              "bool_str_true": "true",
              "bool_str_one": "1",
              "bool_str_zero": "0",
              "bool_str_bad": "nope",
              "bool_arr": [],
              "ts_unix": 1700000000,
              "ts_unix_oob": 99999999999999,
              "ts_iso": "2026-07-03T09:00:00Z",
              "ts_bad": "nope",
              "ts_type": true,
              "int64_str": "42",
              "int64_bad": "abc",
              "uri_http": "http://example.com/item",
              "uri_ftp": "ftp://example.com/item"
            }
            """);
        JsonElement root = doc.RootElement;

        _ = ThroneJsonParser.ReadString(root, "str_num").Should().Be("7");
        _ = ThroneJsonParser.ReadString(root, "str_true").Should().Be("true");
        _ = ThroneJsonParser.ReadString(root, "str_false").Should().Be("false");
        _ = ThroneJsonParser.ReadBoolean(root, "bool_num_one").Should().BeTrue();
        _ = ThroneJsonParser.ReadBoolean(root, "bool_num_zero").Should().BeFalse();
        _ = ThroneJsonParser.ReadBoolean(root, "bool_str_true").Should().BeTrue();
        _ = ThroneJsonParser.ReadBoolean(root, "bool_str_one").Should().BeTrue();
        _ = ThroneJsonParser.ReadBoolean(root, "bool_str_zero").Should().BeFalse();
        _ = ThroneJsonParser.ReadBoolean(root, "bool_str_bad").Should().BeNull();
        _ = ThroneJsonParser.ReadBoolean(root, "bool_arr").Should().BeNull();
        _ = ThroneJsonParser.ReadTimestampUtc(root, "ts_unix").Should().Be(DateTimeOffset.FromUnixTimeSeconds(1700000000));
        _ = ThroneJsonParser.ReadTimestampUtc(root, "ts_unix_oob").Should().BeNull();
        _ = ThroneJsonParser.ReadTimestampUtc(root, "ts_iso").Should().Be(new DateTimeOffset(2026, 7, 3, 9, 0, 0, TimeSpan.Zero));
        _ = ThroneJsonParser.ReadTimestampUtc(root, "ts_bad").Should().BeNull();
        _ = ThroneJsonParser.ReadTimestampUtc(root, "ts_type").Should().BeNull();
        _ = ThroneJsonParser.ReadInt64(root, "int64_str").Should().Be(42L);
        _ = ThroneJsonParser.ReadInt64(root, "int64_bad").Should().BeNull();
        _ = ThroneJsonParser.ReadUri(root, "uri_http").Should().Be(new Uri("http://example.com/item"));
        _ = ThroneJsonParser.ReadUri(root, "uri_ftp").Should().BeNull();
    }

    [Fact]
    [Trait("Member", "ParseAndVerify")]
    public void ThroneWebhookParser_CoversInvalidOverrideDefaultKeyInvalidTimestampAndSpkiPrefixMismatch()
    {
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 7, 15, 12, 0, 0, TimeSpan.Zero));

        ThroneWebhookParseResult badOverride = ThroneWebhookParser.ParseAndVerify(
            "{}"u8,
            new string('0', 128),
            "1700000000",
            timeProvider,
            publicKeyOverride: "not-a-valid-key!!");
        _ = badOverride.Status.Should().Be(ThroneWebhookParseResult.ThroneWebhookParseStatuses.InvalidSignature);

        ThroneWebhookParseResult badTimestamp = ThroneWebhookParser.ParseAndVerify(
            "{}"u8,
            new string('0', 128),
            "not-a-timestamp",
            timeProvider);
        _ = badTimestamp.Status.Should().Be(ThroneWebhookParseResult.ThroneWebhookParseStatuses.InvalidSignature);

        ThroneWebhookParseResult nonHexSig = ThroneWebhookParser.ParseAndVerify(
            "{}"u8,
            new string('z', 128),
            timeProvider.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
            timeProvider,
            publicKeyOverride: new string('a', 63) + "g");
        _ = nonHexSig.Status.Should().Be(ThroneWebhookParseResult.ThroneWebhookParseStatuses.InvalidSignature);

        byte[] wrongPrefixSpki = new byte[44];
        wrongPrefixSpki[0] = 0xAA;
        bool parsedSpki = ThroneWebhookParser.TryParsePublicKeyHex(Convert.ToBase64String(wrongPrefixSpki), out _);
        _ = parsedSpki.Should().BeFalse();
    }

    #endregion Throne

    #region Fourthwall

    [Fact]
    [Trait("Member", "FourthwallModels")]
    public void FourthwallModelsAndJsonParser_CoverExpiresInMoneyAndAllScalarKinds()
    {
        FourthwallOAuthTokenResponse withExpiry = new() { ExpiresInSeconds = 3600 };
        FourthwallOAuthTokenResponse withoutExpiry = new();
        _ = withExpiry.ExpiresIn.Should().Be(TimeSpan.FromSeconds(3600));
        _ = withoutExpiry.ExpiresIn.Should().BeNull();

        using JsonDocument doc = JsonDocument.Parse("""
            {
              "STR_NUM": 15,
              "str_true": true,
              "str_false": false,
              "dec_str": "19.95",
              "dec_bad": "abc",
              "dec_type": true,
              "bool_true": true,
              "bool_false": false,
              "bool_str": "true",
              "ts_unix": 1700000000,
              "ts_unix_oob": 99999999999999,
              "ts_iso": "2026-07-04T09:00:00Z",
              "ts_bad": "nope",
              "ts_type": true,
              "money_empty": {},
              "nested_scalar": 5
            }
            """);
        using JsonDocument arrayDoc = JsonDocument.Parse("[]");
        JsonElement root = doc.RootElement;

        _ = FourthwallMoney.FromJsonElement(arrayDoc.RootElement).Should().BeNull();
        _ = FourthwallMoney.FromJsonElement(root.GetProperty("money_empty")).Should().BeNull();
        _ = FourthwallJsonParser.ReadString(root, "str_num").Should().Be("15");
        _ = FourthwallJsonParser.ReadString(root, "str_true").Should().Be("true");
        _ = FourthwallJsonParser.ReadString(root, "str_false").Should().Be("false");
        _ = FourthwallJsonParser.ReadDecimal(root, "missing").Should().BeNull();
        _ = FourthwallJsonParser.ReadDecimal(root, "dec_str").Should().Be(19.95m);
        _ = FourthwallJsonParser.ReadDecimal(root, "dec_bad").Should().BeNull();
        _ = FourthwallJsonParser.ReadDecimal(root, "dec_type").Should().BeNull();
        _ = FourthwallJsonParser.ReadBoolean(root, "bool_true").Should().BeTrue();
        _ = FourthwallJsonParser.ReadBoolean(root, "bool_false").Should().BeFalse();
        _ = FourthwallJsonParser.ReadBoolean(root, "bool_str").Should().BeTrue();
        _ = FourthwallJsonParser.ReadTimestampUtc(root, "ts_unix").Should().Be(DateTimeOffset.FromUnixTimeSeconds(1700000000));
        _ = FourthwallJsonParser.ReadTimestampUtc(root, "ts_unix_oob").Should().BeNull();
        _ = FourthwallJsonParser.ReadTimestampUtc(root, "ts_iso").Should().Be(new DateTimeOffset(2026, 7, 4, 9, 0, 0, TimeSpan.Zero));
        _ = FourthwallJsonParser.ReadTimestampUtc(root, "ts_bad").Should().BeNull();
        _ = FourthwallJsonParser.ReadTimestampUtc(root, "ts_type").Should().BeNull();
        _ = FourthwallJsonParser.ReadNestedMoney(root, "nested_scalar", "total").Should().BeNull();
        _ = FourthwallJsonParser.ReadNestedString(root, "nested_scalar", "name").Should().BeNull();
    }

    [Fact]
    [Trait("Member", "ExchangePlatformTokenAsync")]
    public async Task FourthwallClient_CoversOptionalTokenFieldsEmptyResponsesAndMissingAllowedTypes()
    {
        int callIndex = 0;
        string? capturedForm = null;
        using StubHttpMessageHandler handler = new(async (request, ct) =>
        {
            callIndex++;
            if (callIndex == 1 && request.Content is not null)
            {
                capturedForm = await request.Content.ReadAsStringAsync(ct);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"access_token\":\"fw-tok\",\"expires_in\":3600}", Encoding.UTF8, "application/json")
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("null", Encoding.UTF8, "application/json")
            };
        });
        using HttpClient httpClient = new(handler);

        FourthwallClient client = new(httpClient, new("https://api.example.test/fw"));
        CancellationToken ct = TestContext.Current.CancellationToken;

        FourthwallOAuthTokenResponse token = await client.ExchangePlatformTokenAsync(new()
        {
            GrantType = "authorization_code",
            ClientId = "cid",
            ClientSecret = "csec",
            Code = "code-1",
            RefreshToken = "ref-1",
            RedirectUri = new("https://localhost/cb")
        }, ct);

        _ = token.AccessToken.Should().Be("fw-tok");
        _ = capturedForm.Should().Contain("code=code-1").And.Contain("refresh_token=ref-1").And.Contain("redirect_uri=");

        Func<Task<FourthwallOAuthTokenResponse>> nullToken = () => client.ExchangePlatformTokenAsync(new()
        {
            GrantType = "client_credentials",
            ClientId = "cid",
            ClientSecret = "csec"
        }, ct);
        _ = await nullToken.Should().ThrowAsync<InvalidOperationException>();

        Func<Task<FourthwallWebhookRegistrationResponse>> missingTypes = () => client.RegisterWebhookWithBearerTokenAsync(
            "tok",
            new() { Url = new("https://localhost/hook"), AllowedTypes = [" "] },
            ct);
        _ = await missingTypes.Should().ThrowAsync<ArgumentNullException>();

        Func<Task<FourthwallWebhookRegistrationResponse>> nullWebhook = () => client.RegisterWebhookWithBearerTokenAsync(
            "tok",
            new() { Url = new("https://localhost/hook"), AllowedTypes = ["DONATION"] },
            ct);
        _ = await nullWebhook.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    [Trait("Member", "ParseAndVerify")]
    public void FourthwallWebhookParser_CoversInvalidSignatureMalformedPayloadOffersAndCaseInsensitiveHeader()
    {
        const string secret = "fw-secret";

        _ = FourthwallWebhookParser.ParseAndVerify("{}"u8, secret, "bad-sig").IsValid.Should().BeFalse();

        byte[] invalidJson = "{bad"u8.ToArray();
        _ = FourthwallWebhookParser.ParseAndVerify(invalidJson, secret, ComputeHmacSha256Base64(invalidJson, secret))
            .Status.Should().Be(FourthwallWebhookParseResult.FourthwallWebhookParseStatuses.MalformedPayload);

        byte[] arrayJson = "[]"u8.ToArray();
        _ = FourthwallWebhookParser.ParseAndVerify(arrayJson, secret, ComputeHmacSha256Base64(arrayJson, secret))
            .Status.Should().Be(FourthwallWebhookParseResult.FourthwallWebhookParseStatuses.MalformedPayload);

        byte[] unsupported = "{\"type\":\"UNKNOWN\"}"u8.ToArray();
        _ = FourthwallWebhookParser.ParseAndVerify(unsupported, secret, ComputeHmacSha256Base64(unsupported, secret))
            .Status.Should().Be(FourthwallWebhookParseResult.FourthwallWebhookParseStatuses.MalformedPayload);

        const string offerBody = """
            {
              "type": "ORDER_PLACED",
              "data": {
                "offer": { "name": "Hoodie" }
              }
            }
            """;
        byte[] offerBytes = Encoding.UTF8.GetBytes(offerBody);
        Dictionary<string, string?> headers = new(StringComparer.Ordinal)
        {
            ["x-fourthwall-hmac-sha256"] = ComputeHmacSha256Base64(offerBytes, secret)
        };
        string? resolvedHeader = FourthwallWebhookParser.ResolveSignatureHeader(headers);
        FourthwallWebhookParseResult parsedOffer = FourthwallWebhookParser.ParseAndVerify(offerBytes, secret, resolvedHeader);
        _ = parsedOffer.IsValid.Should().BeTrue();
        _ = parsedOffer.Event!.ItemName.Should().Be("Hoodie");

        const string noOffersBody = "{\"type\":\"ORDER_PLACED\",\"data\":{}}";
        byte[] noOffersBytes = Encoding.UTF8.GetBytes(noOffersBody);
        FourthwallWebhookParseResult noOffers = FourthwallWebhookParser.ParseAndVerify(
            noOffersBytes,
            secret,
            ComputeHmacSha256Base64(noOffersBytes, secret));
        _ = noOffers.Event!.ItemName.Should().BeNull();

        const string mixedOffersBody = "{\"type\":\"ORDER_PLACED\",\"data\":{\"offers\":[\"skip\",{\"title\":\"Cap\"}]}}";
        byte[] mixedBytes = Encoding.UTF8.GetBytes(mixedOffersBody);
        FourthwallWebhookParseResult mixed = FourthwallWebhookParser.ParseAndVerify(
            mixedBytes,
            secret,
            ComputeHmacSha256Base64(mixedBytes, secret));
        _ = mixed.Event!.ItemName.Should().Be("Cap");
    }

    #endregion Fourthwall

    #region Patreon

    [Fact]
    [Trait("Member", "PatreonModels")]
    public void PatreonModelsAndResolver_CoverExpiresInFallbacksAndAllScalarKinds()
    {
        PatreonOAuthTokenResponse withExpiry = new() { ExpiresInSeconds = 7200 };
        PatreonOAuthTokenResponse withoutExpiry = new();
        _ = withExpiry.ExpiresIn.Should().Be(TimeSpan.FromSeconds(7200));
        _ = withoutExpiry.ExpiresIn.Should().BeNull();

        using JsonDocument doc = JsonDocument.Parse("""
            {
              "included": [
                "not-an-object",
                { "type": "user", "id": "u1", "attributes": { "vanity": "alice-vanity" } }
              ],
              "member": {
                "ID": 77,
                "attributes": { "will_pay_amount_cents": "500" },
                "relationships": {
                  "user": { "data": { "type": "user", "id": "u1" } },
                  "currently_entitled_tiers": {
                    "data": [
                      "skip",
                      { "type": "tier", "id": "" },
                      { "type": "tier", "id": "t-missing" }
                    ]
                  }
                }
              },
              "webhook": {
                "id": "wh-1",
                "attributes": {
                  "paused": "true",
                  "triggers": [123, " ", "members:create"],
                  "num_consecutive_times_failed": "3",
                  "last_attempted_at": "2026-07-05T10:00:00Z",
                  "uri": "ftp://invalid.example"
                }
              },
              "scalars": {
                "str_true": true,
                "str_false": false,
                "bool_false": false,
                "bool_bad": "invalid"
              }
            }
            """);
        using JsonDocument arrayDoc = JsonDocument.Parse("[]");
        JsonElement root = doc.RootElement;

        Dictionary<string, JsonElement> included = PatreonJsonApiResolver.BuildIncludedIndex(root, out int count);
        _ = count.Should().Be(1);

        _ = PatreonJsonApiResolver.ResolveMember(arrayDoc.RootElement, included).Should().BeNull();
        PatreonMember? member = PatreonJsonApiResolver.ResolveMember(root.GetProperty("member"), included);
        _ = member.Should().NotBeNull();
        _ = member!.Id.Should().Be("77");
        _ = member.FullName.Should().Be("alice-vanity");
        _ = member.PledgeAmountCents.Should().Be(500);
        _ = member.EntitledTiers.Should().ContainSingle().Which.Id.Should().Be("t-missing");

        _ = PatreonJsonApiResolver.ResolveCampaign(arrayDoc.RootElement).Should().BeNull();
        _ = PatreonJsonApiResolver.ResolveWebhook(arrayDoc.RootElement).Should().BeNull();
        PatreonWebhookRecord? webhook = PatreonJsonApiResolver.ResolveWebhook(root.GetProperty("webhook"));
        _ = webhook.Should().NotBeNull();
        _ = webhook!.Paused.Should().BeTrue();
        _ = webhook.Triggers.Should().ContainSingle().Which.Should().Be("members:create");
        _ = webhook.NumConsecutiveTimesFailed.Should().Be(3);
        _ = webhook.Uri.Should().BeNull();

        JsonElement scalars = root.GetProperty("scalars");
        _ = PatreonJsonApiResolver.ReadString(scalars, "str_true").Should().Be("true");
        _ = PatreonJsonApiResolver.ReadString(scalars, "str_false").Should().Be("false");
        _ = PatreonJsonApiResolver.ReadBoolean(scalars, "bool_false").Should().BeFalse();
        _ = PatreonJsonApiResolver.ReadBoolean(scalars, "bool_bad").Should().BeNull();
        _ = PatreonJsonApiResolver.ReadSingleRelationshipId(arrayDoc.RootElement, "user", out _, included).Should().BeNull();
    }

    [Fact]
    [Trait("Member", "PatreonClient")]
    public async Task PatreonClient_CoversRefreshTokenDefaultScopesValidationAndNonObjectResponses()
    {
        int callIndex = 0;
        using StubHttpMessageHandler handler = new((request, ct) =>
        {
            callIndex++;
            string body = callIndex switch
            {
                1 => "{\"access_token\":\"pt-new\",\"expires_in\":3600}",
                2 => "null",
                _ => "[]"
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
        });
        using HttpClient httpClient = new(handler);

        PatreonClient client = new(httpClient, new("https://api.example.test/patreon"));
        CancellationToken ct = TestContext.Current.CancellationToken;

        Uri authUrl = client.BuildAuthorizationUrl(new()
        {
            ClientId = "cid",
            RedirectUri = new("https://localhost/cb"),
            Scopes = [" "],
            State = "st-1"
        });
        _ = authUrl.Query.Should().Contain("state=st-1").And.Contain("scope=");

        PatreonOAuthTokenResponse refreshed = await client.RefreshAccessTokenAsync(new()
        {
            ClientId = "cid",
            ClientSecret = "csec",
            RefreshToken = "rt-1"
        }, ct);
        _ = refreshed.AccessToken.Should().Be("pt-new");

        Func<Task<PatreonOAuthTokenResponse>> nullRefresh = () => client.RefreshAccessTokenAsync(new()
        {
            ClientId = "cid",
            ClientSecret = "csec",
            RefreshToken = "rt-2"
        }, ct);
        _ = await nullRefresh.Should().ThrowAsync<InvalidOperationException>();

        Func<Task<PatreonWebhookRecord>> missingTriggers = () => client.RegisterWebhookAsync(
            "tok",
            new() { CampaignId = "camp-1", Uri = new("https://localhost/hook"), Triggers = [" "] },
            ct);
        _ = await missingTriggers.Should().ThrowAsync<ArgumentNullException>();

        Func<Task<PatreonMembersPage>> badPageSize = () => client.GetCampaignMembersAsync("tok", "camp-1", pageSize: 0, cancellationToken: ct);
        _ = await badPageSize.Should().ThrowAsync<ArgumentOutOfRangeException>().WithParameterName("pageSize");

        IReadOnlyList<PatreonCampaign> campaigns = await client.GetCampaignsAsync("tok", ct);
        PatreonMembersPage members = await client.GetCampaignMembersAsync("tok", "camp-1", cancellationToken: ct);
        _ = campaigns.Should().BeEmpty();
        _ = members.Members.Should().BeEmpty();
    }

    [Fact]
    [Trait("Member", "ParseAndVerify")]
    public void PatreonWebhookParser_CoversMalformedJsonMissingDataAndPostsPublish()
    {
        const string secret = "pt-secret";

        byte[] invalidJson = "{bad"u8.ToArray();
        PatreonWebhookParseResult badResult = PatreonWebhookParser.ParseAndVerify(
            invalidJson,
            secret,
            ComputeHmacMd5Hex(invalidJson, secret),
            "members:create");
        _ = badResult.IsValid.Should().BeFalse();
        _ = badResult.Status.Should().Be(PatreonWebhookParseResult.PatreonWebhookParseStatuses.MalformedPayload);

        byte[] missingData = "{\"meta\":{}}"u8.ToArray();
        _ = PatreonWebhookParser.ParseAndVerify(missingData, secret, ComputeHmacMd5Hex(missingData, secret), "members:create")
            .Status.Should().Be(PatreonWebhookParseResult.PatreonWebhookParseStatuses.MalformedPayload);

        byte[] postBody = "{\"data\":{\"id\":\"post-1\"}}"u8.ToArray();
        PatreonWebhookParseResult postResult = PatreonWebhookParser.ParseAndVerify(
            postBody,
            secret,
            ComputeHmacMd5Hex(postBody, secret),
            "posts:publish");
        _ = postResult.IsValid.Should().BeTrue();
        _ = postResult.Payload!.PostId.Should().Be("post-1");
    }

    #endregion Patreon

    #region Kofi

    [Fact]
    [Trait("Member", "KofiJsonParser")]
    public void KofiJsonParser_CoversAllScalarTypesAndNonObjectShopItem()
    {
        using JsonDocument doc = JsonDocument.Parse("""
            {
              "STR_NUM": 55,
              "str_true": true,
              "str_false": false,
              "dec_bad": true,
              "bool_num_one": 1,
              "bool_num_zero": 0,
              "bool_str_true": "true",
              "bool_str_one": "1",
              "bool_str_zero": "0",
              "bool_str_bad": "nope",
              "bool_arr": [],
              "ts_unix": 1700000000,
              "ts_unix_oob": 99999999999999,
              "ts_iso": "2026-07-06T09:00:00Z",
              "ts_bad": "nope",
              "ts_type": true,
              "uri_ftp": "ftp://example.com"
            }
            """);
        using JsonDocument arrayDoc = JsonDocument.Parse("[]");
        JsonElement root = doc.RootElement;

        _ = KofiShopItem.FromJsonElement(arrayDoc.RootElement).Should().BeNull();
        _ = KofiJsonParser.ReadString(root, "str_num").Should().Be("55");
        _ = KofiJsonParser.ReadString(root, "str_true").Should().Be("true");
        _ = KofiJsonParser.ReadString(root, "str_false").Should().Be("false");
        _ = KofiJsonParser.ReadDecimal(root, "missing").Should().BeNull();
        _ = KofiJsonParser.ReadDecimal(root, "dec_bad").Should().BeNull();
        _ = KofiJsonParser.ReadBoolean(root, "bool_num_one").Should().BeTrue();
        _ = KofiJsonParser.ReadBoolean(root, "bool_num_zero").Should().BeFalse();
        _ = KofiJsonParser.ReadBoolean(root, "bool_str_true").Should().BeTrue();
        _ = KofiJsonParser.ReadBoolean(root, "bool_str_one").Should().BeTrue();
        _ = KofiJsonParser.ReadBoolean(root, "bool_str_zero").Should().BeFalse();
        _ = KofiJsonParser.ReadBoolean(root, "bool_str_bad").Should().BeNull();
        _ = KofiJsonParser.ReadBoolean(root, "bool_arr").Should().BeNull();
        _ = KofiJsonParser.ReadTimestampUtc(root, "ts_unix").Should().Be(DateTimeOffset.FromUnixTimeSeconds(1700000000));
        _ = KofiJsonParser.ReadTimestampUtc(root, "ts_unix_oob").Should().BeNull();
        _ = KofiJsonParser.ReadTimestampUtc(root, "ts_iso").Should().Be(new DateTimeOffset(2026, 7, 6, 9, 0, 0, TimeSpan.Zero));
        _ = KofiJsonParser.ReadTimestampUtc(root, "ts_bad").Should().BeNull();
        _ = KofiJsonParser.ReadTimestampUtc(root, "ts_type").Should().BeNull();
        _ = KofiJsonParser.ReadUri(root, "uri_ftp").Should().BeNull();
    }

    [Fact]
    [Trait("Member", "TryExtractDataJson")]
    public void KofiWebhookParser_TryExtractDataJson_HandlesMalformedPairsAndCaseInsensitiveKey()
    {
        bool found = KofiWebhookParser.TryExtractDataJson("flagonly&bad=%ZZ&DATA=%7B%22a%22%3A1%7D", out string? dataJson);
        bool foundEmpty = KofiWebhookParser.TryExtractDataJson("DATA=%20", out string? emptyJson);

        _ = found.Should().BeTrue();
        _ = dataJson.Should().Be("{\"a\":1}");
        _ = foundEmpty.Should().BeFalse();
        _ = emptyJson.Should().BeNull();
    }

    #endregion Kofi

    #region Streamlabs

    [Fact]
    [Trait("Member", "StreamlabsJsonParser")]
    public void StreamlabsModelsAndJsonParser_CoverAllScalarTypesAndNullGuards()
    {
        StreamlabsOAuthTokenResponse withoutExpiry = new();
        _ = withoutExpiry.ExpiresIn.Should().BeNull();

        using JsonDocument doc = JsonDocument.Parse("""
            {
              "STR_NUM": 11,
              "str_true": true,
              "str_false": false,
              "dec_bad": true,
              "bool_num_one": 1,
              "bool_num_zero": 0,
              "bool_str_blank": " ",
              "bool_str_true": "true",
              "bool_str_one": "1",
              "bool_str_zero": "0",
              "bool_str_bad": "nope",
              "ts_unix_oob": 99999999999999,
              "ts_str_blank": " ",
              "ts_str_unix": "1700000120",
              "ts_str_unix_oob": "99999999999999",
              "ts_iso": "2026-07-07T09:00:00Z",
              "ts_type": true
            }
            """);
        using JsonDocument arrayDoc = JsonDocument.Parse("[]");
        JsonElement root = doc.RootElement;

        _ = StreamlabsDonation.FromJsonElement(arrayDoc.RootElement).Should().BeNull();
        _ = StreamlabsCharityDonation.FromJsonElement(arrayDoc.RootElement).Should().BeNull();
        _ = StreamlabsJsonParser.ReadString(root, "str_num").Should().Be("11");
        _ = StreamlabsJsonParser.ReadString(root, "str_true").Should().Be("true");
        _ = StreamlabsJsonParser.ReadString(root, "str_false").Should().Be("false");
        _ = StreamlabsJsonParser.ReadDecimal(root, "missing").Should().BeNull();
        _ = StreamlabsJsonParser.ReadDecimal(root, "dec_bad").Should().BeNull();
        _ = StreamlabsJsonParser.ReadBoolean(root, "bool_num_one").Should().BeTrue();
        _ = StreamlabsJsonParser.ReadBoolean(root, "bool_num_zero").Should().BeFalse();
        _ = StreamlabsJsonParser.ReadBoolean(root, "bool_str_blank").Should().BeNull();
        _ = StreamlabsJsonParser.ReadBoolean(root, "bool_str_true").Should().BeTrue();
        _ = StreamlabsJsonParser.ReadBoolean(root, "bool_str_one").Should().BeTrue();
        _ = StreamlabsJsonParser.ReadBoolean(root, "bool_str_zero").Should().BeFalse();
        _ = StreamlabsJsonParser.ReadBoolean(root, "bool_str_bad").Should().BeNull();
        _ = StreamlabsJsonParser.ReadTimestampUtc(root, "ts_unix_oob").Should().BeNull();
        _ = StreamlabsJsonParser.ReadTimestampUtc(root, "ts_str_blank").Should().BeNull();
        _ = StreamlabsJsonParser.ReadTimestampUtc(root, "ts_str_unix").Should().Be(DateTimeOffset.FromUnixTimeSeconds(1700000120));
        _ = StreamlabsJsonParser.ReadTimestampUtc(root, "ts_str_unix_oob").Should().BeNull();
        _ = StreamlabsJsonParser.ReadTimestampUtc(root, "ts_iso").Should().Be(new DateTimeOffset(2026, 7, 7, 9, 0, 0, TimeSpan.Zero));
        _ = StreamlabsJsonParser.ReadTimestampUtc(root, "ts_type").Should().BeNull();
    }

    [Fact]
    [Trait("Member", "StreamlabsClient")]
    public async Task StreamlabsClient_CoversDefaultScopesEmptyResponsesAndDonationRootShapes()
    {
        int callIndex = 0;
        using StubHttpMessageHandler handler = new((request, ct) =>
        {
            callIndex++;
            string body = callIndex switch
            {
                1 => "null",
                2 => "null",
                3 => "[{\"donation_id\":\"d1\",\"name\":\"Ada\",\"amount\":\"5.00\",\"currency\":\"USD\"}]",
                4 => "\"scalar\"",
                _ => "{\"data\":\"not-array\"}"
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
        });
        using HttpClient httpClient = new(handler);

        StreamlabsClient client = new(httpClient, new("https://api.example.test/sl"));
        CancellationToken ct = TestContext.Current.CancellationToken;

        Uri authUrl = client.BuildAuthorizationUrl(new()
        {
            ClientId = "cid",
            RedirectUri = new("https://localhost/cb"),
            Scopes = [" "],
            State = "st-2"
        });
        _ = authUrl.Query.Should().Contain("state=st-2");

        Func<Task<StreamlabsOAuthTokenResponse>> nullToken = () => client.RefreshAccessTokenAsync(new()
        {
            ClientId = "cid",
            ClientSecret = "csec",
            RedirectUri = new("https://localhost/cb"),
            RefreshToken = "rt-1"
        }, ct);
        _ = await nullToken.Should().ThrowAsync<InvalidOperationException>();

        Func<Task<StreamlabsSocketTokenResponse>> nullSocketToken = () => client.GetSocketTokenAsync("tok", ct);
        _ = await nullSocketToken.Should().ThrowAsync<InvalidOperationException>();

        Func<Task<IReadOnlyList<StreamlabsDonation>>> badLimit = () => client.GetDonationsAsync("tok", limit: 0, cancellationToken: ct);
        _ = await badLimit.Should().ThrowAsync<ArgumentOutOfRangeException>().WithParameterName("limit");

        IReadOnlyList<StreamlabsDonation> arrayRoot = await client.GetDonationsAsync("tok", verified: false, cancellationToken: ct);
        IReadOnlyList<StreamlabsDonation> scalarRoot = await client.GetDonationsAsync("tok", cancellationToken: ct);
        IReadOnlyList<StreamlabsDonation> badData = await client.GetDonationsAsync("tok", cancellationToken: ct);

        _ = arrayRoot.Should().ContainSingle().Which.Id.Should().Be("d1");
        _ = scalarRoot.Should().BeEmpty();
        _ = badData.Should().BeEmpty();
    }

    [Fact]
    [Trait("Member", "StreamlabsSocketClient")]
    public async Task StreamlabsSocketClient_ForwardsErrorClosedAndHandlesSingleAndArrayDonationPayloads()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        TaskCompletionSource readyToCloseTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        await using WebApplication app = await StartWebSocketServerAsync("/sl-ws", async context =>
        {
            using WebSocket webSocket = await context.WebSockets.AcceptWebSocketAsync();
            await SendTextAsync(webSocket, "0{\"sid\":\"sl-1\",\"pingInterval\":60000,\"pingTimeout\":5000,\"upgrades\":[]}", cancellationToken);
            await SendTextAsync(webSocket, "42[\"ignore\",{}]", cancellationToken);
            await SendTextAsync(webSocket, "42[\"event\",{\"for\":\"streamlabs\",\"type\":\"donation\",\"message\":{\"donation_id\":\"single-1\",\"amount\":5}}]", cancellationToken);
            await SendTextAsync(webSocket, "42[\"event\",{\"for\":\"streamlabscharity\",\"type\":\"streamlabscharitydonation\",\"message\":[{\"id\":\"ch-1\",\"amount\":10}]}]", cancellationToken);
            await SendTextAsync(webSocket, "42[\"event\",{\"for\":\"twitch\",\"type\":\"follow\"}]", cancellationToken);
            await SendTextAsync(webSocket, "44\"sl-error\"", cancellationToken);
            await readyToCloseTcs.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
            await webSocket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", cancellationToken);
        }, cancellationToken);

        await using StreamlabsSocketClient client = new(GetLoopbackWebSocketUri(app, "/sl-ws"));
        TaskCompletionSource<StreamlabsDonation> donationTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<StreamlabsCharityDonation> charityTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<StreamlabsRelayedEvent> relayedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<SocketIoErrorEventArgs> errorTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<EngineIoClosedEventArgs> closedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        client.DonationReceived += (sender, args) => _ = donationTcs.TrySetResult(args.Donation);
        client.CharityDonationReceived += (sender, args) => _ = charityTcs.TrySetResult(args.CharityDonation);
        client.RelayedEventReceived += (sender, args) => _ = relayedTcs.TrySetResult(args.RelayedEvent);
        client.ErrorReceived += (sender, args) => _ = errorTcs.TrySetResult(args);
        client.Closed += (sender, args) => _ = closedTcs.TrySetResult(args);

        await client.ConnectAsync("sock-tok", cancellationToken);

        StreamlabsDonation donation = await donationTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        StreamlabsCharityDonation charity = await charityTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        StreamlabsRelayedEvent relayed = await relayedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        SocketIoErrorEventArgs error = await errorTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        _ = readyToCloseTcs.TrySetResult();
        EngineIoClosedEventArgs closed = await closedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);

        _ = donation.Id.Should().Be("single-1");
        _ = charity.Id.Should().Be("ch-1");
        _ = relayed.RawMessageJson.Should().BeNull();
        _ = error.RawPayload.Should().Be("\"sl-error\"");
        _ = closed.CloseStatus.Should().Be(WebSocketCloseStatus.NormalClosure);

        await client.DisposeAsync();
        await client.DisposeAsync();
        await app.StopAsync(cancellationToken);
    }

    #endregion Streamlabs

    /// <summary>
    /// Computes a lowercase hexadecimal HMAC-SHA256 digest for webhook tests.
    /// </summary>
    /// <param name="body">The raw UTF-8 body bytes.</param>
    /// <param name="secret">The shared signing secret.</param>
    /// <returns>The lowercase hexadecimal digest string.</returns>
    private static string ComputeHmacSha256Hex(ReadOnlySpan<byte> body, string secret) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body));

    /// <summary>
    /// Computes a Base64-encoded HMAC-SHA256 digest for webhook tests.
    /// </summary>
    /// <param name="body">The raw UTF-8 body bytes.</param>
    /// <param name="secret">The shared signing secret.</param>
    /// <returns>The Base64 digest string.</returns>
    private static string ComputeHmacSha256Base64(ReadOnlySpan<byte> body, string secret) =>
        Convert.ToBase64String(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body));

    /// <summary>
    /// Computes a lowercase hexadecimal HMAC-MD5 digest for Patreon webhook tests.
    /// </summary>
    /// <param name="body">The raw UTF-8 body bytes.</param>
    /// <param name="secret">The shared signing secret.</param>
    /// <returns>The lowercase hexadecimal digest string.</returns>
    [SuppressMessage(
        "Security",
        "CA5351:Do Not Use Broken Cryptographic Algorithms",
        Justification = "Test helper mirrors Patreon's HMAC-MD5 webhook signature requirement.")]
    private static string ComputeHmacMd5Hex(ReadOnlySpan<byte> body, string secret) =>
        Convert.ToHexStringLower(HMACMD5.HashData(Encoding.UTF8.GetBytes(secret), body));

    /// <summary>
    /// Starts an ephemeral loopback Kestrel WebSocket server bound to <c>127.0.0.1:0</c>.
    /// </summary>
    /// <param name="path">The mapped WebSocket route path.</param>
    /// <param name="handler">The handler executed per WebSocket request.</param>
    /// <param name="cancellationToken">A token to cancel startup.</param>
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
    /// Deterministic offline <see cref="HttpMessageHandler"/> delegating responses to a caller-supplied callback.
    /// </summary>
    /// <param name="handler">The callback returning a mock <see cref="HttpResponseMessage"/>.</param>
    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        /// <summary>
        /// Invokes the supplied callback instead of performing network I/O.
        /// </summary>
        /// <param name="request">The outgoing HTTP request message.</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>The mocked <see cref="HttpResponseMessage"/>.</returns>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            handler(request, cancellationToken);
    }
}
