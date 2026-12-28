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
using StreamActions.Integrations.Tips.Streamlabs;
using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;

namespace StreamActions.Integrations.Tests.Tips;

public sealed class StreamlabsClientAndSocketTests
{
    #region DocParserAttribute

    [Fact]
    [Trait("Member", "DocParserAttribute")]
    public void StreamlabsClient_IsDecoratedWithExpectedDocParserAttributes()
    {
        DocParserAttribute[] attributes = [.. typeof(StreamlabsClient)
            .GetCustomAttributes(typeof(DocParserAttribute), inherit: false)
            .Cast<DocParserAttribute>()];

        _ = attributes.Should().BeEquivalentTo(
        [
            new
            {
                FriendlyName = "Streamlabs API",
                IssueId = 286,
                Uri = "https://dev.streamlabs.com/reference/donations.md",
                Parser = "streamlabs/StreamlabsParser"
            },
            new
            {
                FriendlyName = "Streamlabs API OAuth Authorize",
                IssueId = 286,
                Uri = "https://dev.streamlabs.com/reference/authorize.md",
                Parser = "streamlabs/StreamlabsParser"
            },
            new
            {
                FriendlyName = "Streamlabs API OAuth 2.0",
                IssueId = 286,
                Uri = "https://dev.streamlabs.com/docs/oauth-2.md",
                Parser = "streamlabs/StreamlabsParser"
            },
            new
            {
                FriendlyName = "Streamlabs API Socket Token",
                IssueId = 286,
                Uri = "https://dev.streamlabs.com/reference/sockettoken.md",
                Parser = "streamlabs/StreamlabsParser"
            }
        ]);
    }

    [Fact]
    [Trait("Member", "DocParserAttribute")]
    public void StreamlabsSocketClient_IsDecoratedWithExpectedDocParserAttribute()
    {
        DocParserAttribute attribute = typeof(StreamlabsSocketClient)
            .GetCustomAttributes(typeof(DocParserAttribute), inherit: false)
            .Should().ContainSingle()
            .Which.Should().BeOfType<DocParserAttribute>()
            .Subject;

        _ = attribute.FriendlyName.Should().Be("Streamlabs Socket API");
        _ = attribute.IssueId.Should().Be(286);
        _ = attribute.Uri.Should().Be("https://dev.streamlabs.com/docs/socket-api.md");
        _ = attribute.Parser.Should().Be("streamlabs/StreamlabsParser");
    }

    #endregion DocParserAttribute

    #region BuildAuthorizationUrl

    [Fact]
    [Trait("Member", "BuildAuthorizationUrl")]
    public void BuildAuthorizationUrl_WithDefaults_IncludesDonationsReadAndSocketTokenScopes()
    {
        using HttpClient httpClient = new();
        StreamlabsClient client = new(httpClient);

        Uri authorizeUrl = client.BuildAuthorizationUrl(new()
        {
            ClientId = "sl-client-id",
            RedirectUri = new("https://localhost/callback/streamlabs"),
            State = "csrf-123"
        });

        _ = authorizeUrl.Should().HaveScheme("https")
            .And.HaveHost("streamlabs.com");
        _ = authorizeUrl.AbsolutePath.Should().Be("/api/v2.0/authorize");
        _ = authorizeUrl.Query.Should().Contain("client_id=sl-client-id")
            .And.Contain("response_type=code")
            .And.Contain("state=csrf-123")
            .And.Contain("donations.read")
            .And.Contain("socket.token");
    }

    #endregion BuildAuthorizationUrl

    #region RestEndpoints

    [Fact]
    [Trait("Member", "ExchangeAuthorizationCodeAsync")]
    public async Task StreamlabsClient_AgainstKestrelHttp_ExchangesAndRefreshesTokens()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        ConcurrentQueue<string> capturedBodies = new();

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:0");

        await using WebApplication app = builder.Build();
        _ = app.MapPost("/api/v2.0/token", async context =>
        {
            using StreamReader reader = new(context.Request.Body, Encoding.UTF8);
            string body = await reader.ReadToEndAsync(cancellationToken);
            capturedBodies.Enqueue(body);
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(
                "{\"token_type\":\"Bearer\",\"expires_in\":3600,\"access_token\":\"sl-access\",\"refresh_token\":\"sl-refresh\"}",
                cancellationToken);
        });

        await app.StartAsync(cancellationToken);
        Uri baseHttp = GetLoopbackHttpUri(app);
        Uri tokenUri = new(baseHttp, "/api/v2.0/token");

        using HttpClient httpClient = new();
        StreamlabsClient client = new(httpClient, new(baseHttp, "/api/v2.0/"), tokenUri: tokenUri);

        StreamlabsOAuthTokenResponse exchange = await client.ExchangeAuthorizationCodeAsync(
            new()
            {
                ClientId = "cid",
                ClientSecret = "csec",
                RedirectUri = new("https://localhost/cb"),
                Code = "auth-code-1"
            },
            cancellationToken);

        StreamlabsOAuthTokenResponse refresh = await client.RefreshAccessTokenAsync(
            new()
            {
                ClientId = "cid",
                ClientSecret = "csec",
                RedirectUri = new("https://localhost/cb"),
                RefreshToken = "sl-refresh"
            },
            cancellationToken);

        _ = exchange.AccessToken.Should().Be("sl-access");
        _ = exchange.RefreshToken.Should().Be("sl-refresh");
        _ = exchange.ExpiresIn.Should().Be(TimeSpan.FromHours(1));
        _ = refresh.AccessToken.Should().Be("sl-access");

        string[] bodies = [.. capturedBodies];
        _ = bodies.Should().HaveCount(2);
        _ = bodies[0].Should().Contain("grant_type=authorization_code").And.Contain("code=auth-code-1");
        _ = bodies[1].Should().Contain("grant_type=refresh_token").And.Contain("refresh_token=sl-refresh");

        await app.StopAsync(cancellationToken);
    }

    [Theory]
    [InlineData("/api/v2.0/")]
    [InlineData("/api/v1.0/")]
    [Trait("Member", "GetSocketTokenAsync")]
    public async Task GetSocketTokenAsync_SupportsV1AndV2BaseUrisWithBearerHeader(string apiPath)
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        string? observedAuth = null;

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:0");

        await using WebApplication app = builder.Build();
        _ = app.MapGet($"{apiPath}socket/token", async context =>
        {
            observedAuth = context.Request.Headers.Authorization.ToString();
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync("{\"socket_token\":\"sock-tok-99\"}", cancellationToken);
        });

        await app.StartAsync(cancellationToken);
        Uri apiBaseUri = new(GetLoopbackHttpUri(app), apiPath);

        using HttpClient httpClient = new();
        StreamlabsClient client = new(httpClient, apiBaseUri);

        StreamlabsSocketTokenResponse response = await client.GetSocketTokenAsync("my-bearer", cancellationToken);

        _ = observedAuth.Should().Be("Bearer my-bearer");
        _ = response.SocketToken.Should().Be("sock-tok-99");

        await app.StopAsync(cancellationToken);
    }

    [Fact]
    [Trait("Member", "GetDonationsAsync")]
    public async Task GetDonationsAsync_SendsFiltersAndParsesStringAndNumericAmounts()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        string? observedQuery = null;

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:0");

        await using WebApplication app = builder.Build();
        _ = app.MapGet("/api/v2.0/donations", async context =>
        {
            observedQuery = context.Request.QueryString.Value;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(
                """
                {
                  "data": [
                    {
                      "donation_id": 101,
                      "name": "Alice",
                      "amount": "12.50",
                      "formatted_amount": "$12.50",
                      "currency": "USD",
                      "message": "String amount!",
                      "created_at": 1700000000
                    },
                    {
                      "id": "102",
                      "from": "Bob",
                      "amount": 25.75,
                      "formattedAmount": "€25.75",
                      "currency": "EUR",
                      "message": "Numeric amount!",
                      "isTest": true,
                      "created_at": "2026-07-10 12:30:00"
                    }
                  ]
                }
                """,
                cancellationToken);
        });

        await app.StartAsync(cancellationToken);
        Uri apiBaseUri = new(GetLoopbackHttpUri(app), "/api/v2.0/");

        using HttpClient httpClient = new();
        StreamlabsClient client = new(httpClient, apiBaseUri);

        IReadOnlyList<StreamlabsDonation> donations = await client.GetDonationsAsync(
            "token-abc",
            limit: 10,
            beforeId: 200,
            afterId: 50,
            currency: "usd",
            verified: true,
            cancellationToken: cancellationToken);

        _ = observedQuery.Should().Contain("limit=10")
            .And.Contain("before=200")
            .And.Contain("after=50")
            .And.Contain("currency=USD")
            .And.Contain("verified=1");

        _ = donations.Should().HaveCount(2);
        _ = donations[0].Id.Should().Be("101");
        _ = donations[0].Name.Should().Be("Alice");
        _ = donations[0].Amount.Should().Be(12.50m);
        _ = donations[0].FormattedAmount.Should().Be("$12.50");
        _ = donations[0].Currency.Should().Be("USD");
        _ = donations[0].CreatedAtUtc.Should().Be(DateTimeOffset.FromUnixTimeSeconds(1700000000));

        _ = donations[1].Id.Should().Be("102");
        _ = donations[1].Name.Should().Be("Bob");
        _ = donations[1].Amount.Should().Be(25.75m);
        _ = donations[1].FormattedAmount.Should().Be("€25.75");
        _ = donations[1].IsTest.Should().BeTrue();
        _ = donations[1].CreatedAtUtc.Should().Be(new DateTimeOffset(2026, 7, 10, 12, 30, 0, TimeSpan.Zero));

        await app.StopAsync(cancellationToken);
    }

    #endregion RestEndpoints

    #region StreamlabsSocketClient

    [Fact]
    [Trait("Member", "DonationReceived")]
    public async Task StreamlabsSocketClient_DiscriminatesDonationsCharityObjectsAndArraysAndRelayedEvents()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        TaskCompletionSource<string> observedQueryTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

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

            _ = observedQueryTcs.TrySetResult(context.Request.QueryString.Value ?? string.Empty);

            using WebSocket webSocket = await context.WebSockets.AcceptWebSocketAsync();
            await SendTextAsync(webSocket, "0{\"sid\":\"sl-sid\",\"pingInterval\":60000,\"pingTimeout\":5000,\"upgrades\":[]}", cancellationToken);
            await SendTextAsync(webSocket, "40", cancellationToken);

            // Standard donation (array payload with string amount and null 'for')
            await SendTextAsync(
                webSocket,
                "42[\"event\",{\"type\":\"donation\",\"message\":[{\"id\":\"d1\",\"name\":\"DonorOne\",\"amount\":\"15.25\",\"formatted_amount\":\"$15.25\",\"currency\":\"USD\",\"message\":\"hi\",\"isTest\":false}]}]",
                cancellationToken);

            // Standard donation (single-object fallback with numeric amount and for='streamlabs')
            await SendTextAsync(
                webSocket,
                "42[\"event\",{\"for\":\"streamlabs\",\"type\":\"donation\",\"message\":{\"id\":\"d2\",\"from\":\"DonorTwo\",\"amount\":42,\"formattedAmount\":\"$42.00\",\"currency\":\"USD\",\"isTest\":true}}]",
                cancellationToken);

            // Streamlabs Charity donation (SINGLE JSON object)
            await SendTextAsync(
                webSocket,
                "42[\"event\",{\"for\":\"streamlabscharity\",\"type\":\"streamlabscharitydonation\",\"message\":{\"charity_donation_id\":\"ch-1\",\"id\":\"rec-1\",\"from\":\"KindOne\",\"to_name\":\"Children's Hospital\",\"amount\":\"50.00\",\"formatted_amount\":\"$50.00\",\"currency\":\"USD\",\"message\":\"for the kids\",\"campaign_id\":999,\"user_id\":123,\"member_id\":456,\"isTest\":false}}]",
                cancellationToken);

            // Streamlabs Charity donation (JSON array)
            await SendTextAsync(
                webSocket,
                "42[\"event\",{\"for\":\"streamlabscharity\",\"type\":\"streamlabscharitydonation\",\"message\":[{\"charity_donation_id\":\"ch-2\",\"id\":\"rec-2\",\"from\":\"KindTwo\",\"to_name\":\"Wildlife Fund\",\"amount\":75.5,\"currency\":\"EUR\",\"campaign_id\":\"cmp-2\"}]}]",
                cancellationToken);

            // Relayed Twitch subscription
            await SendTextAsync(
                webSocket,
                "42[\"event\",{\"for\":\"twitch_account\",\"type\":\"subscription\",\"message\":[{\"name\":\"SubViewer\",\"months\":3}]}]",
                cancellationToken);

            // Relayed YouTube Super Chat
            await SendTextAsync(
                webSocket,
                "42[\"event\",{\"for\":\"youtube_account\",\"type\":\"superchat\",\"message\":[{\"name\":\"YtViewer\",\"amount\":10}]}]",
                cancellationToken);

            byte[] buffer = new byte[1024];
            while (webSocket.State == WebSocketState.Open && !cancellationToken.IsCancellationRequested)
            {
                ValueWebSocketReceiveResult result = await webSocket.ReceiveAsync(buffer.AsMemory(), cancellationToken);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    break;
                }
            }
        });

        await app.StartAsync(cancellationToken);
        Uri serverUri = GetLoopbackWebSocketUri(app, "/");

        await using StreamlabsSocketClient client = new(serverUri);
        ConcurrentQueue<StreamlabsDonation> donations = new();
        ConcurrentQueue<StreamlabsCharityDonation> charityDonations = new();
        ConcurrentQueue<StreamlabsRelayedEvent> relayedEvents = new();
        TaskCompletionSource allReceived = new(TaskCreationOptions.RunContinuationsAsynchronously);

        void CheckDone()
        {
            if (donations.Count >= 2 && charityDonations.Count >= 2 && relayedEvents.Count >= 2)
            {
                _ = allReceived.TrySetResult();
            }
        }

        client.DonationReceived += (sender, args) =>
        {
            donations.Enqueue(args.Donation);
            CheckDone();
        };

        client.CharityDonationReceived += (sender, args) =>
        {
            charityDonations.Enqueue(args.CharityDonation);
            CheckDone();
        };

        client.RelayedEventReceived += (sender, args) =>
        {
            relayedEvents.Enqueue(args.RelayedEvent);
            CheckDone();
        };

        await client.ConnectAsync("secret-socket-token", cancellationToken);
        string query = await observedQueryTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        await allReceived.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);

        _ = query.Should().Contain("token=secret-socket-token")
            .And.Contain("EIO=3")
            .And.Contain("transport=websocket");

        StreamlabsDonation[] donationList = [.. donations];
        _ = donationList.Should().HaveCount(2);
        _ = donationList[0].Id.Should().Be("d1");
        _ = donationList[0].Name.Should().Be("DonorOne");
        _ = donationList[0].Amount.Should().Be(15.25m);
        _ = donationList[1].Id.Should().Be("d2");
        _ = donationList[1].Name.Should().Be("DonorTwo");
        _ = donationList[1].Amount.Should().Be(42m);
        _ = donationList[1].FormattedAmount.Should().Be("$42.00");
        _ = donationList[1].IsTest.Should().BeTrue();

        StreamlabsCharityDonation[] charityList = [.. charityDonations];
        _ = charityList.Should().HaveCount(2);
        _ = charityList[0].CharityDonationId.Should().Be("ch-1");
        _ = charityList[0].Id.Should().Be("rec-1");
        _ = charityList[0].From.Should().Be("KindOne");
        _ = charityList[0].ToName.Should().Be("Children's Hospital");
        _ = charityList[0].Amount.Should().Be(50.00m);
        _ = charityList[0].CampaignId.Should().Be("999");
        _ = charityList[0].UserId.Should().Be("123");
        _ = charityList[0].MemberId.Should().Be("456");

        _ = charityList[1].CharityDonationId.Should().Be("ch-2");
        _ = charityList[1].From.Should().Be("KindTwo");
        _ = charityList[1].ToName.Should().Be("Wildlife Fund");
        _ = charityList[1].Amount.Should().Be(75.5m);
        _ = charityList[1].Currency.Should().Be("EUR");
        _ = charityList[1].CampaignId.Should().Be("cmp-2");

        StreamlabsRelayedEvent[] relayedList = [.. relayedEvents];
        _ = relayedList.Should().HaveCount(2);
        _ = relayedList[0].For.Should().Be("twitch_account");
        _ = relayedList[0].Type.Should().Be("subscription");
        _ = relayedList[0].RawMessageJson.Should().Contain("SubViewer");
        _ = relayedList[1].For.Should().Be("youtube_account");
        _ = relayedList[1].Type.Should().Be("superchat");
        _ = relayedList[1].RawMessageJson.Should().Contain("YtViewer");

        await client.DisconnectAsync(cancellationToken);
        await app.StopAsync(cancellationToken);
    }

    #endregion StreamlabsSocketClient

    private static Uri GetLoopbackHttpUri(WebApplication app)
    {
        IServerAddressesFeature addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!;
        return new(addresses.Addresses.Single());
    }

    private static Uri GetLoopbackWebSocketUri(WebApplication app, string path)
    {
        Uri httpUri = GetLoopbackHttpUri(app);
        return new($"ws://{httpUri.Host}:{httpUri.Port}{path}");
    }

    private static ValueTask SendTextAsync(WebSocket webSocket, string text, CancellationToken cancellationToken)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        return webSocket.SendAsync(bytes.AsMemory(), WebSocketMessageType.Text, endOfMessage: true, cancellationToken);
    }
}
