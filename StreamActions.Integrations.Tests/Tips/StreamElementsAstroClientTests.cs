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
using StreamActions.Common.Attributes;
using StreamActions.Integrations.Tips.StreamElements;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace StreamActions.Integrations.Tests.Tips;

public sealed class StreamElementsAstroClientTests
{
    #region DocParserAttribute

    [Fact]
    [Trait("Member", "DocParserAttribute")]
    public void StreamElementsAstroClient_IsDecoratedWithExpectedDocParserAttributes()
    {
        DocParserAttribute[] attributes = [.. typeof(StreamElementsAstroClient)
            .GetCustomAttributes(typeof(DocParserAttribute), inherit: false)
            .Cast<DocParserAttribute>()];

        _ = attributes.Should().BeEquivalentTo(
        [
            new
            {
                FriendlyName = "StreamElements Astro WebSocket API",
                IssueId = 287,
                Uri = "https://docs.streamelements.com/websockets",
                Parser = "streamelements/StreamElementsParser"
            },
            new
            {
                FriendlyName = "StreamElements Astro Channel Activities Topic",
                IssueId = 287,
                Uri = "https://docs.streamelements.com/websockets/topics/channel-activities",
                Parser = "streamelements/StreamElementsParser"
            }
        ]);
    }

    #endregion DocParserAttribute

    #region BuildWebSocketUri

    [Fact]
    [Trait("Member", "BuildWebSocketUri")]
    public void BuildWebSocketUri_WithReconnectToken_AppendsQueryParameter()
    {
        Uri baseUri = new("wss://astro.streamelements.com/");

        Uri withoutToken = StreamElementsAstroClient.BuildWebSocketUri(baseUri);
        Uri withToken = StreamElementsAstroClient.BuildWebSocketUri(baseUri, "resume-tok-77");

        _ = withoutToken.Query.Should().BeEmpty();
        _ = withToken.Query.Should().Be("?reconnect_token=resume-tok-77");
    }

    #endregion BuildWebSocketUri

    #region ComputeRetryDelay

    [Fact]
    [Trait("Member", "ComputeRetryDelay")]
    public void ComputeRetryDelay_HonorsRetryAfterDeltaDateAndExponentialBackoff()
    {
        DateTimeOffset now = new(2026, 7, 10, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(now);

        using HttpResponseMessage deltaResponse = new(HttpStatusCode.TooManyRequests);
        deltaResponse.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(12));

        using HttpResponseMessage dateResponse = new(HttpStatusCode.TooManyRequests);
        dateResponse.Headers.RetryAfter = new RetryConditionHeaderValue(now.AddSeconds(25));

        TimeSpan deltaDelay = StreamElementsAstroClient.ComputeRetryDelay(deltaResponse, attempt: 0, timeProvider);
        TimeSpan dateDelay = StreamElementsAstroClient.ComputeRetryDelay(dateResponse, attempt: 0, timeProvider);
        TimeSpan backoffDelay = StreamElementsAstroClient.ComputeRetryDelay(response: null, attempt: 2, timeProvider);

        _ = deltaDelay.Should().Be(TimeSpan.FromSeconds(12));
        _ = dateDelay.Should().Be(TimeSpan.FromSeconds(25));
        _ = backoffDelay.Should().Be(TimeSpan.FromSeconds(4));
    }

    #endregion ComputeRetryDelay

    #region ConnectAndSubscribe

    [Theory]
    [InlineData(StreamElementsTokenType.Jwt, "jwt")]
    [InlineData(StreamElementsTokenType.ApiKey, "apikey")]
    [InlineData(StreamElementsTokenType.OAuth2, "oauth2")]
    [Trait("Member", "SubscribeAsync")]
    public async Task StreamElementsAstroClient_AgainstKestrelWebSocket_HandlesWelcomeSubscribeActivitiesAndReconnectToken(
        StreamElementsTokenType tokenType,
        string expectedTokenTypeJson)
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        ConcurrentQueue<string> observedQueries = new();
        ConcurrentQueue<string> receivedSubscribes = new();
        int connectionNumber = 0;

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:0");

        await using WebApplication app = builder.Build();
        _ = app.UseWebSockets();
        _ = app.Map("/", async context =>
        {
            if (!context.WebSockets.IsWebSocketRequest)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            int conn = Interlocked.Increment(ref connectionNumber);
            observedQueries.Enqueue(context.Request.QueryString.Value ?? string.Empty);

            using WebSocket webSocket = await context.WebSockets.AcceptWebSocketAsync();
            await SendTextAsync(
                webSocket,
                $"{{\"type\":\"welcome\",\"data\":{{\"connection_id\":\"conn-{conn}\",\"reconnect_token\":\"rtok-{conn}\"}}}}",
                cancellationToken);

            byte[] buffer = new byte[4096];
            while (webSocket.State == WebSocketState.Open && !cancellationToken.IsCancellationRequested)
            {
                ValueWebSocketReceiveResult result = await webSocket.ReceiveAsync(buffer.AsMemory(), cancellationToken);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    break;
                }

                string text = Encoding.UTF8.GetString(buffer.AsSpan(0, result.Count));
                receivedSubscribes.Enqueue(text);
                using JsonDocument doc = JsonDocument.Parse(text);
                string? nonce = doc.RootElement.TryGetProperty("nonce", out JsonElement nonceEl) ? nonceEl.GetString() : null;

                await SendTextAsync(
                    webSocket,
                    $"{{\"type\":\"response\",\"nonce\":\"{nonce}\",\"data\":{{\"topic\":\"channel.activities\",\"reconnect_token\":\"rtok-updated-{conn}\"}}}}",
                    cancellationToken);

                if (conn == 1)
                {
                    await SendTextAsync(
                        webSocket,
                        """
                        {"type":"message","topic":"channel.activities","data":{"_id":"act-tip","provider":"streamelements","channel":"chan-1","type":"tip","createdAt":"2026-07-10T14:00:00Z","isMock":false,"data":{"username":"alice","displayName":"Alice","amount":"19.99","currency":"USD","message":"Nice play!"}}}
                        """,
                        cancellationToken);

                    await SendTextAsync(
                        webSocket,
                        """
                        {"type":"message","topic":"channel.activities","data":{"_id":"act-merch","provider":"streamelements","channel":"chan-1","type":"merch","data":{"username":"bob","amount":45.0,"currency":"USD","items":[{"name":"Stream Mug"}]}}}
                        """,
                        cancellationToken);

                    await SendTextAsync(
                        webSocket,
                        """
                        {"type":"message","topic":"channel.activities","data":{"_id":"act-charity","provider":"streamelements","channel":"chan-1","type":"charityCampaignDonation","data":{"username":"carol","amount":100,"currency":"EUR","charityName":"Direct Relief","message":"Go team"}}}
                        """,
                        cancellationToken);

                    await SendTextAsync(
                        webSocket,
                        """
                        {"type":"message","topic":"channel.activities","data":{"_id":"act-twitch","provider":"twitch","channel":"chan-1","type":"subscriber","data":{"username":"subber"}}}
                        """,
                        cancellationToken);
                }
            }
        });

        await app.StartAsync(cancellationToken);
        Uri serverUri = GetLoopbackWebSocketUri(app, "/");

        await using StreamElementsAstroClient client = new(serverUri);
        TaskCompletionSource<StreamElementsWelcomeEventArgs> welcome1 = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<StreamElementsSubscribeResponseEventArgs> response1 = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ConcurrentQueue<StreamElementsActivity> activities = new();
        TaskCompletionSource allActivitiesReceived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int welcomeCount = 0;

        client.WelcomeReceived += (sender, args) =>
        {
            if (Interlocked.Increment(ref welcomeCount) == 1)
            {
                _ = welcome1.TrySetResult(args);
            }
        };

        client.SubscribeResponseReceived += (sender, args) => _ = response1.TrySetResult(args);

        client.ActivityReceived += (sender, args) =>
        {
            activities.Enqueue(args.Activity);
            if (activities.Count >= 4)
            {
                _ = allActivitiesReceived.TrySetResult();
            }
        };

        await client.ConnectAsync(cancellationToken: cancellationToken);
        StreamElementsWelcomeEventArgs welcomeArgs = await welcome1.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        _ = welcomeArgs.ConnectionId.Should().Be("conn-1");
        _ = welcomeArgs.ReconnectToken.Should().Be("rtok-1");
        _ = client.ReconnectToken.Should().Be("rtok-1");

        string nonce = await client.SubscribeAsync("tok-secret", tokenType, room: "room-42", nonce: "nonce-1", cancellationToken: cancellationToken);
        _ = nonce.Should().Be("nonce-1");

        StreamElementsSubscribeResponseEventArgs subResponse = await response1.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        _ = subResponse.Succeeded.Should().BeTrue();
        _ = subResponse.Nonce.Should().Be("nonce-1");
        _ = client.ReconnectToken.Should().Be("rtok-updated-1");

        await allActivitiesReceived.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);

        _ = receivedSubscribes.Should().ContainSingle();
        string sentSubscribe = receivedSubscribes.First();
        using (JsonDocument sentDoc = JsonDocument.Parse(sentSubscribe))
        {
            JsonElement data = sentDoc.RootElement.GetProperty("data");
            _ = sentDoc.RootElement.GetProperty("type").GetString().Should().Be("subscribe");
            _ = sentDoc.RootElement.GetProperty("nonce").GetString().Should().Be("nonce-1");
            _ = data.GetProperty("topic").GetString().Should().Be("channel.activities");
            _ = data.GetProperty("token").GetString().Should().Be("tok-secret");
            _ = data.GetProperty("token_type").GetString().Should().Be(expectedTokenTypeJson);
            _ = data.GetProperty("room").GetString().Should().Be("room-42");
        }

        StreamElementsActivity[] list = [.. activities];
        _ = list.Should().HaveCount(4);
        _ = list[0].Type.Should().Be("tip");
        _ = list[0].Provider.Should().Be("streamelements");
        _ = list[0].Amount.Should().Be(19.99m);
        _ = list[0].Currency.Should().Be("USD");
        _ = list[0].DisplayName.Should().Be("Alice");
        _ = list[0].Message.Should().Be("Nice play!");
        _ = list[0].IsTest.Should().BeFalse();

        _ = list[1].Type.Should().Be("merch");
        _ = list[1].ItemName.Should().Be("Stream Mug");
        _ = list[1].Amount.Should().Be(45.0m);

        _ = list[2].Type.Should().Be("charityCampaignDonation");
        _ = list[2].CharityName.Should().Be("Direct Relief");
        _ = list[2].Amount.Should().Be(100m);
        _ = list[2].Currency.Should().Be("EUR");

        _ = list[3].Provider.Should().Be("twitch");
        _ = list[3].Type.Should().Be("subscriber");

        // Resume using retained reconnect_token query parameter
        string resumeToken = client.ReconnectToken!;
        await client.DisconnectAsync(cancellationToken);
        await client.ConnectAsync(resumeToken, cancellationToken);
        await WaitUntilAsync(() => observedQueries.Count >= 2, TimeSpan.FromSeconds(5), cancellationToken);

        string[] queries = [.. observedQueries];
        _ = queries[0].Should().BeEmpty();
        _ = queries[1].Should().Be("?reconnect_token=rtok-updated-1");

        await client.DisconnectAsync(cancellationToken);
        await app.StopAsync(cancellationToken);
    }

    #endregion ConnectAndSubscribe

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
                throw new TimeoutException("Timed out waiting for expected Astro WebSocket state.");
            }

            await Task.Delay(TimeSpan.FromMilliseconds(15), cancellationToken);
        }
    }
}
