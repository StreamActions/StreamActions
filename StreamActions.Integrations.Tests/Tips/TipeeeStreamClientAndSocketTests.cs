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
using StreamActions.Common.Attributes;
using StreamActions.Integrations.Tips.TipeeeStream;
using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;

namespace StreamActions.Integrations.Tests.Tips;

public sealed class TipeeeStreamClientAndSocketTests
{
    #region DocParserAttribute

    [Fact]
    [Trait("Member", "DocParserAttribute")]
    public void TipeeeStreamClient_IsDecoratedWithExpectedDocParserAttribute()
    {
        DocParserAttribute attribute = typeof(TipeeeStreamClient)
            .GetCustomAttributes(typeof(DocParserAttribute), inherit: false)
            .Should().ContainSingle()
            .Which.Should().BeOfType<DocParserAttribute>()
            .Subject;

        _ = attribute.FriendlyName.Should().Be("TipeeeStream API");
        _ = attribute.IssueId.Should().Be(288);
        _ = attribute.Uri.Should().Be("https://api.tipeeestream.com/api-doc/events");
        _ = attribute.Parser.Should().Be("tipeeestream/TipeeeStreamParser");
    }

    [Fact]
    [Trait("Member", "DocParserAttribute")]
    public void TipeeeStreamSocketClient_IsDecoratedWithExpectedDocParserAttribute()
    {
        DocParserAttribute attribute = typeof(TipeeeStreamSocketClient)
            .GetCustomAttributes(typeof(DocParserAttribute), inherit: false)
            .Should().ContainSingle()
            .Which.Should().BeOfType<DocParserAttribute>()
            .Subject;

        _ = attribute.FriendlyName.Should().Be("TipeeeStream Socket.IO API");
        _ = attribute.IssueId.Should().Be(288);
        _ = attribute.Uri.Should().Be("https://api.tipeeestream.com/api-doc/socketio");
        _ = attribute.Parser.Should().Be("tipeeestream/TipeeeStreamParser");
    }

    #endregion DocParserAttribute

    #region DiscoverSocketEndpointAsync

    [Fact]
    [Trait("Member", "DiscoverSocketEndpointAsync")]
    public async Task DiscoverSocketEndpointAsync_WhenPayloadInvalid_ThrowsInvalidOperationException()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:0");

        await using WebApplication app = builder.Build();
        _ = app.MapGet("/v2.0/site/socket", async context =>
        {
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync("{\"code\":200,\"message\":\"ok\",\"datas\":{\"host\":\"\",\"port\":0}}", cancellationToken);
        });

        await app.StartAsync(cancellationToken);
        Uri baseUri = GetLoopbackHttpUri(app);

        using HttpClient httpClient = new();
        TipeeeStreamClient client = new(httpClient, baseUri);

        Func<Task> action = () => client.DiscoverSocketEndpointAsync(cancellationToken);
        _ = await action.Should().ThrowAsync<InvalidOperationException>();

        await app.StopAsync(cancellationToken);
    }

    #endregion DiscoverSocketEndpointAsync

    #region GetEventsAsync

    [Fact]
    [Trait("Member", "GetEventsAsync")]
    public async Task GetEventsAsync_SendsApiKeyAndTypeFilterAndParsesEvents()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        string? observedQuery = null;

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:0");

        await using WebApplication app = builder.Build();
        _ = app.MapGet("/v1.0/events.json", async context =>
        {
            observedQuery = context.Request.QueryString.Value;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(
                """
                {
                  "message": "success",
                  "total_count": 1,
                  "events": [
                    {
                      "id": "evt-55",
                      "type": "donation",
                      "ref": "ref-55",
                      "formattedAmount": "€10.00",
                      "created_at": "2026-07-10T11:00:00Z",
                      "parameters": {
                        "username": "Jean",
                        "amount": "10.00",
                        "currency": "EUR",
                        "message": "Merci!"
                      }
                    }
                  ]
                }
                """,
                cancellationToken);
        });

        await app.StartAsync(cancellationToken);
        Uri baseUri = GetLoopbackHttpUri(app);

        using HttpClient httpClient = new();
        TipeeeStreamClient client = new(httpClient, baseUri);

        TipeeeStreamEventsResponse response = await client.GetEventsAsync(
            "ts-api-key",
            limit: 5,
            page: 2,
            cancellationToken: cancellationToken);

        _ = observedQuery.Should().Contain("apiKey=ts-api-key")
            .And.Contain("type%5B%5D=donation")
            .And.Contain("limit=5")
            .And.Contain("page=2");

        _ = response.Message.Should().Be("success");
        _ = response.TotalCount.Should().Be(1);
        _ = response.Events.Should().ContainSingle();
        TipeeeStreamEvent evt = response.Events![0];
        _ = evt.Id.Should().Be("evt-55");
        _ = evt.Type.Should().Be("donation");
        _ = evt.Ref.Should().Be("ref-55");
        _ = evt.Username.Should().Be("Jean");
        _ = evt.Amount.Should().Be(10.00m);
        _ = evt.Currency.Should().Be("EUR");
        _ = evt.FormattedAmount.Should().Be("€10.00");
        _ = evt.Message.Should().Be("Merci!");

        await app.StopAsync(cancellationToken);
    }

    #endregion GetEventsAsync

    #region TipeeeStreamSocketClient

    [Fact]
    [Trait("Member", "ReconnectAsync")]
    public async Task TipeeeStreamSocketClient_DiscoversEndpointEmitsJoinRoomOnConnectAndReconnectAndParsesDonations()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        int discoveryCalls = 0;
        int socketConnections = 0;
        ConcurrentQueue<string> observedQueries = new();
        ConcurrentQueue<string> joinRoomFrames = new();
        int serverPort = 0;

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:0");

        await using WebApplication app = builder.Build();
        _ = app.UseWebSockets();

        _ = app.MapGet("/v2.0/site/socket", async context =>
        {
            _ = Interlocked.Increment(ref discoveryCalls);
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(
                $"{{\"code\":200,\"message\":\"ok\",\"datas\":{{\"host\":\"127.0.0.1\",\"port\":{serverPort}}}}}",
                cancellationToken);
        });

        _ = app.Map("/", async context =>
        {
            if (!context.WebSockets.IsWebSocketRequest)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            int conn = Interlocked.Increment(ref socketConnections);
            observedQueries.Enqueue(context.Request.QueryString.Value ?? string.Empty);

            using WebSocket webSocket = await context.WebSockets.AcceptWebSocketAsync();
            await SendTextAsync(webSocket, $"0{{\"sid\":\"ts-sid-{conn}\",\"pingInterval\":60000,\"pingTimeout\":5000,\"upgrades\":[]}}", cancellationToken);
            await SendTextAsync(webSocket, "40", cancellationToken);

            if (conn == 1)
            {
                // Wrapped donation new-event
                await SendTextAsync(
                    webSocket,
                    "42[\"new-event\",{\"event\":{\"id\":\"d-10\",\"type\":\"donation\",\"ref\":\"r-10\",\"formattedAmount\":\"$7.50\",\"parameters\":{\"username\":\"Luc\",\"amount\":7.5,\"currency\":\"USD\",\"message\":\"Cheers\"}}}]",
                    cancellationToken);

                // Non-donation event (must not raise DonationReceived)
                await SendTextAsync(
                    webSocket,
                    "42[\"new-event\",{\"event\":{\"id\":\"f-1\",\"type\":\"follow\",\"parameters\":{\"username\":\"Follower\"}}}]",
                    cancellationToken);
            }

            byte[] buffer = new byte[4096];
            while (webSocket.State == WebSocketState.Open && !cancellationToken.IsCancellationRequested)
            {
                ValueWebSocketReceiveResult result = await webSocket.ReceiveAsync(buffer.AsMemory(), cancellationToken);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    break;
                }

                string text = Encoding.UTF8.GetString(buffer.AsSpan(0, result.Count));
                if (text.StartsWith("42[\"join-room\"", StringComparison.Ordinal))
                {
                    joinRoomFrames.Enqueue(text);
                }
            }
        });

        await app.StartAsync(cancellationToken);
        Uri baseHttpUri = GetLoopbackHttpUri(app);
        serverPort = baseHttpUri.Port;

        using HttpClient httpClient = new();
        TipeeeStreamClient apiClient = new(httpClient, baseHttpUri);
        await using TipeeeStreamSocketClient socketClient = new(apiClient);

        ConcurrentQueue<TipeeeStreamEvent> donations = new();
        TaskCompletionSource firstDonationTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        socketClient.DonationReceived += (sender, args) =>
        {
            donations.Enqueue(args.Donation);
            _ = firstDonationTcs.TrySetResult();
        };

        await socketClient.ConnectAsync("ts-key-123", "mychannel", cancellationToken);
        await firstDonationTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        await WaitUntilAsync(() => !joinRoomFrames.IsEmpty, TimeSpan.FromSeconds(5), cancellationToken);

        await socketClient.ReconnectAsync(cancellationToken);
        await WaitUntilAsync(() => joinRoomFrames.Count >= 2, TimeSpan.FromSeconds(5), cancellationToken);

        _ = discoveryCalls.Should().Be(2);
        _ = socketClient.JoinRoomEmitCount.Should().Be(2);
        _ = socketClient.DiscoveredEndpoint.Should().BeEquivalentTo(new TipeeeStreamSocketEndpoint
        {
            Host = "127.0.0.1",
            Port = serverPort
        });

        string[] joins = [.. joinRoomFrames];
        _ = joins.Should().HaveCount(2);
        _ = joins.Should().OnlyContain(frame => frame == "42[\"join-room\",{\"room\":\"ts-key-123\",\"username\":\"mychannel\"}]");

        string[] queries = [.. observedQueries];
        _ = queries.Should().HaveCount(2);
        _ = queries.Should().OnlyContain(q => q.Contains("access_token=ts-key-123", StringComparison.Ordinal)
            && q.Contains("EIO=3", StringComparison.Ordinal)
            && q.Contains("transport=websocket", StringComparison.Ordinal));

        TipeeeStreamEvent donation = donations.Should().ContainSingle().Subject;
        _ = donation.Id.Should().Be("d-10");
        _ = donation.Username.Should().Be("Luc");
        _ = donation.Amount.Should().Be(7.5m);
        _ = donation.Currency.Should().Be("USD");
        _ = donation.FormattedAmount.Should().Be("$7.50");
        _ = donation.Message.Should().Be("Cheers");

        await socketClient.DisconnectAsync(cancellationToken);
        await app.StopAsync(cancellationToken);
    }

    #endregion TipeeeStreamSocketClient

    private static Uri GetLoopbackHttpUri(WebApplication app)
    {
        IServerAddressesFeature addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!;
        return new(addresses.Addresses.Single());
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
                throw new TimeoutException("Timed out waiting for expected TipeeeStream WebSocket state.");
            }

            await Task.Delay(TimeSpan.FromMilliseconds(15), cancellationToken);
        }
    }
}
