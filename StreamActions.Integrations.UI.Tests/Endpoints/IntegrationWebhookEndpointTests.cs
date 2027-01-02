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
using Microsoft.Extensions.DependencyInjection;
using StreamActions.Abstractions.Events;
using StreamActions.Integrations.Common;
using StreamActions.Integrations.UI.Endpoints;
using StreamActions.Integrations.UI.Services;
using StreamActions.Integrations.UI.Tests.TestDoubles;
using System.Net;
using System.Text;
using System.Threading.RateLimiting;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Integrations.UI.Tests.Endpoints;

/// <summary>
/// Offline Kestrel minimal-server integration tests for <see cref="IntegrationWebhookEndpointMapper"/>
/// and <see cref="IntegrationWebhookDispatcher"/>.
/// </summary>
public sealed class IntegrationWebhookEndpointTests
{
    #region HandleWebhookAsync

    /// <summary>
    /// Verifies that payloads exceeding <see cref="BoundedRequestBodyReader.DefaultMaxBytes"/> return <c>413 Payload Too Large</c>
    /// and never dispatch events to the coordinator.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "HandleWebhookAsync")]
    public async Task HandleWebhookAsync_WhenBodyExceeds256KiB_Returns413PayloadTooLarge()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        RecordingPlatformEventCoordinator coordinator = new();
        IntegrationWebhookDispatcher dispatcher = new(coordinator);
        StubIntegrationWebhookHandler handler = new(
            IntegrationProviderIds.KoFi,
            static (_, _) => ValueTask.FromResult(IntegrationWebhookValidationResult.Accepted([])));

        await using WebhookTestHost host = await WebhookTestHost.StartAsync([handler], dispatcher, ct);
        using StringContent oversizedBody = new(new string('x', BoundedRequestBodyReader.DefaultMaxBytes + 1), Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await host.Client.PostAsync(
            new Uri(host.BaseUri, $"/webhooks/integrations/{workspaceId}/{IntegrationProviderIds.KoFi}"),
            oversizedBody,
            ct);

        _ = response.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
        _ = handler.LastRequest.Should().BeNull();
        _ = coordinator.Events.Should().BeEmpty();
    }

    /// <summary>
    /// Verifies that requests targeting an unknown provider or empty workspace ID return <c>404 Not Found</c> and <c>400 Bad Request</c>.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "HandleWebhookAsync")]
    public async Task HandleWebhookAsync_WhenProviderUnknownOrWorkspaceEmpty_ReturnsExpectedStatusCode()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        RecordingPlatformEventCoordinator coordinator = new();
        IntegrationWebhookDispatcher dispatcher = new(coordinator);
        StubIntegrationWebhookHandler handler = new(
            IntegrationProviderIds.KoFi,
            static (_, _) => ValueTask.FromResult(IntegrationWebhookValidationResult.Accepted([])));

        await using WebhookTestHost host = await WebhookTestHost.StartAsync([handler], dispatcher, ct);

        using StringContent payload = new("{}", Encoding.UTF8, "application/json");
        using HttpResponseMessage unknownProviderResponse = await host.Client.PostAsync(
            new Uri(host.BaseUri, $"/webhooks/integrations/{Guid.NewGuid()}/unknown_provider"),
            payload,
            ct);

        using StringContent emptyWorkspacePayload = new("{}", Encoding.UTF8, "application/json");
        using HttpResponseMessage emptyWorkspaceResponse = await host.Client.PostAsync(
            new Uri(host.BaseUri, $"/webhooks/integrations/{Guid.Empty}/{IntegrationProviderIds.KoFi}"),
            emptyWorkspacePayload,
            ct);

        _ = unknownProviderResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);
        _ = emptyWorkspaceResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    /// <summary>
    /// Verifies that signature verification failures, expired replay timestamps, and malformed payloads map to <c>401</c> and <c>400</c>.
    /// </summary>
    /// <param name="rejectionReason">The handler rejection classification.</param>
    /// <param name="expectedStatusCode">The expected HTTP status code.</param>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Theory]
    [InlineData(IntegrationWebhookRejectionReason.InvalidSignature, HttpStatusCode.Unauthorized)]
    [InlineData(IntegrationWebhookRejectionReason.ExpiredTimestamp, HttpStatusCode.Unauthorized)]
    [InlineData(IntegrationWebhookRejectionReason.MalformedPayload, HttpStatusCode.BadRequest)]
    [Trait("Member", "HandleWebhookAsync")]
    public async Task HandleWebhookAsync_WhenHandlerRejectsRequest_ReturnsExpectedHttpStatus(
        IntegrationWebhookRejectionReason rejectionReason,
        HttpStatusCode expectedStatusCode)
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        RecordingPlatformEventCoordinator coordinator = new();
        IntegrationWebhookDispatcher dispatcher = new(coordinator);
        StubIntegrationWebhookHandler handler = new(
            IntegrationProviderIds.Tiltify,
            (_, _) => ValueTask.FromResult(
                rejectionReason == IntegrationWebhookRejectionReason.MalformedPayload
                    ? IntegrationWebhookValidationResult.BadRequest("bad payload")
                    : IntegrationWebhookValidationResult.Unauthorized(rejectionReason, "auth failed")));

        await using WebhookTestHost host = await WebhookTestHost.StartAsync([handler], dispatcher, ct);
        using StringContent payload = new("{\"bad\":true}", Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await host.Client.PostAsync(
            new Uri(host.BaseUri, $"/webhooks/integrations/{workspaceId}/{IntegrationProviderIds.Tiltify}"),
            payload,
            ct);

        _ = response.StatusCode.Should().Be(expectedStatusCode);
        _ = coordinator.Events.Should().BeEmpty();
    }

    /// <summary>
    /// Verifies that valid webhook deliveries return <c>202 Accepted</c> and asynchronously dispatch normalized events
    /// through <see cref="IntegrationWebhookDispatcher"/> to <see cref="IPlatformEventCoordinator.ProcessEventAsync"/>.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "HandleWebhookAsync")]
    public async Task HandleWebhookAsync_WhenPayloadValid_Returns202AndDispatchesEventAsynchronously()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        NormalizedPlatformEvent expectedEvent = new(
            workspaceId,
            IntegrationProviderIds.KoFi,
            PlatformEventOrigin.Primary,
            "chan",
            "chan",
            "kofi-evt-1",
            "tip",
            ActorDisplayName: "Supporter",
            OccurredAtUtc: new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero));

        RecordingPlatformEventCoordinator coordinator = new();
        IntegrationWebhookDispatcher dispatcher = new(coordinator);
        StubIntegrationWebhookHandler handler = new(
            IntegrationProviderIds.KoFi,
            (_, _) => ValueTask.FromResult(IntegrationWebhookValidationResult.Accepted([expectedEvent])));

        await using WebhookTestHost host = await WebhookTestHost.StartAsync([handler], dispatcher, ct);
        using StringContent payload = new("{\"event\":\"tip\"}", Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await host.Client.PostAsync(
            new Uri(host.BaseUri, $"/webhooks/integrations/{workspaceId}/{IntegrationProviderIds.KoFi}"),
            payload,
            ct);

        _ = response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        NormalizedPlatformEvent dispatched = await coordinator.FirstEventTask.WaitAsync(TimeSpan.FromSeconds(5), ct);
        _ = dispatched.Should().Be(expectedEvent);
    }

    /// <summary>
    /// Verifies that <see cref="IntegrationWebhookEndpointMapper"/> returns <c>503 Service Unavailable</c>
    /// when the bounded dispatch channel is full.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "HandleWebhookAsync")]
    public async Task HandleWebhookAsync_WhenDispatchQueueFull_Returns503ServiceUnavailable()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        NormalizedPlatformEvent evt = new(
            workspaceId,
            IntegrationProviderIds.KoFi,
            PlatformEventOrigin.Primary,
            "chan",
            "chan",
            "evt-1",
            "tip");

        RecordingPlatformEventCoordinator coordinator = new();
        using IntegrationWebhookDispatcher dispatcher = new(coordinator, capacity: 1);
        _ = dispatcher.TryEnqueue(evt).Should().BeTrue("the single slot in the bounded queue is initially empty");

        StubIntegrationWebhookHandler handler = new(
            IntegrationProviderIds.KoFi,
            (_, _) => ValueTask.FromResult(IntegrationWebhookValidationResult.Accepted([evt])));

        await using WebhookTestHost host = await WebhookTestHost.StartAsync([handler], dispatcher, ct, startDispatcher: false);
        using StringContent payload = new("{\"event\":\"tip\"}", Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await host.Client.PostAsync(
            new Uri(host.BaseUri, $"/webhooks/integrations/{workspaceId}/{IntegrationProviderIds.KoFi}"),
            payload,
            ct);

        _ = response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
    }

    #endregion HandleWebhookAsync

    /// <summary>
    /// Ephemeral Kestrel host hosting <see cref="IntegrationWebhookEndpointMapper"/> for offline HTTP tests.
    /// </summary>
    private sealed class WebhookTestHost : IAsyncDisposable
    {
        /// <summary>
        /// Backing ASP.NET Core web application.
        /// </summary>
        private readonly WebApplication _app;

        /// <summary>
        /// Optional dispatcher instance started and stopped with the host.
        /// </summary>
        private readonly IntegrationWebhookDispatcher? _managedDispatcher;

        /// <summary>
        /// Initializes a new instance of the <see cref="WebhookTestHost"/> class.
        /// </summary>
        /// <param name="app">The running Kestrel web application.</param>
        /// <param name="baseUri">The dynamically bound loopback base URI.</param>
        /// <param name="managedDispatcher">Optional dispatcher started with the host.</param>
        private WebhookTestHost(WebApplication app, Uri baseUri, IntegrationWebhookDispatcher? managedDispatcher)
        {
            this._app = app;
            this.BaseUri = baseUri;
            this._managedDispatcher = managedDispatcher;
            this.Client = new HttpClient();
        }

        /// <summary>
        /// Gets the dynamically bound loopback base URI.
        /// </summary>
        public Uri BaseUri { get; }

        /// <summary>
        /// Gets the HTTP client targeting <see cref="BaseUri"/>.
        /// </summary>
        public HttpClient Client { get; }

        /// <summary>
        /// Builds and starts an ephemeral Kestrel webhook host on <c>http://127.0.0.1:0</c>.
        /// </summary>
        /// <param name="handlers">The webhook handlers to register.</param>
        /// <param name="dispatcher">The bounded webhook dispatcher.</param>
        /// <param name="cancellationToken">A token to cancel host startup.</param>
        /// <param name="startDispatcher">Whether to start and stop <paramref name="dispatcher"/> automatically.</param>
        /// <returns>The started <see cref="WebhookTestHost"/>.</returns>
        public static async Task<WebhookTestHost> StartAsync(
            IEnumerable<IIntegrationWebhookHandler> handlers,
            IntegrationWebhookDispatcher dispatcher,
            CancellationToken cancellationToken,
            bool startDispatcher = true)
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            _ = builder.WebHost.UseUrls("http://127.0.0.1:0");
            _ = builder.Services.AddRateLimiter(static options =>
                _ = options.AddPolicy(IntegrationWebhookEndpointMapper.WebhookRateLimitPolicyName, static _ => RateLimitPartition.GetNoLimiter("test")));
            WebApplication app = builder.Build();
            _ = app.UseRateLimiter();

            IntegrationWebhookEndpointMapper mapper = new(handlers, dispatcher);
            mapper.MapWebhookEndpoints(app.MapGroup($"/webhooks/{mapper.PluginId}"));

            if (startDispatcher)
            {
                await dispatcher.StartAsync(cancellationToken).ConfigureAwait(false);
            }

            await app.StartAsync(cancellationToken).ConfigureAwait(false);
            IServerAddressesFeature addresses = app.Services
                .GetRequiredService<IServer>()
                .Features
                .Get<IServerAddressesFeature>()!;
            Uri baseUri = new(addresses.Addresses.First().TrimEnd('/') + "/");
            return new WebhookTestHost(app, baseUri, startDispatcher ? dispatcher : null);
        }

        /// <inheritdoc/>
        public async ValueTask DisposeAsync()
        {
            this.Client.Dispose();
            await this._app.StopAsync().ConfigureAwait(false);
            await this._app.DisposeAsync().ConfigureAwait(false);
            if (this._managedDispatcher is not null)
            {
                await this._managedDispatcher.StopAsync(CancellationToken.None).ConfigureAwait(false);
                this._managedDispatcher.Dispose();
            }
        }
    }
}
