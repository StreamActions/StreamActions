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
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StreamActions.Core;
using StreamActions.Web.Endpoints;
using System.Net;
using System.Text;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Web.Tests.Endpoints;

/// <summary>
/// Unit tests for <see cref="PluginWebhookEndpointExtensions.MapPluginWebhookEndpoints"/>.
/// </summary>
public sealed class PluginWebhookEndpointExtensionsTests
{
    #region MapPluginWebhookEndpoints

    /// <summary>
    /// Verifies that valid plugin webhook mappers mount anonymously with antiforgery disabled under <c>/webhooks/{pluginId}/...</c>.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "MapPluginWebhookEndpoints")]
    public async Task MapPluginWebhookEndpoints_WhenPluginIdValid_RoutesAnonymouslyUnderWebhooksPrefix()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseTestServer();
        _ = builder.Services.AddRateLimiter(static options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            _ = options.AddFixedWindowLimiter(PluginWebhookEndpointExtensions.WebhookRateLimitPolicyName, static limiter =>
            {
                limiter.PermitLimit = 10;
                limiter.Window = TimeSpan.FromMinutes(1);
            });
        });
        _ = builder.Services.AddSingleton<IPluginWebhookEndpointMapper>(new EchoWebhookMapper("twitch-2"));

        await using WebApplication app = builder.Build();
        _ = app.UseRateLimiter();
        _ = app.MapPluginWebhookEndpoints();
        await app.StartAsync(ct);

        using HttpClient client = app.GetTestClient();
        using StringContent content = new("{\"ok\":true}", Encoding.UTF8, "application/json");
        HttpResponseMessage response = await client.PostAsync(new Uri("/webhooks/twitch-2/ping", UriKind.Relative), content, ct);

        _ = response.StatusCode.Should().Be(HttpStatusCode.OK);
        string body = await response.Content.ReadAsStringAsync(ct);
        _ = body.Should().Be("{\"ok\":true}");

        await app.StopAsync(ct);
    }

    /// <summary>
    /// Verifies that invalid plugin identifiers throw <see cref="InvalidOperationException"/> during endpoint mapping.
    /// </summary>
    /// <param name="invalidPluginId">The invalid plugin identifier to test.</param>
    [Theory]
    [Trait("Member", "MapPluginWebhookEndpoints")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Twitch")]
    [InlineData("-leading")]
    [InlineData("bad_id")]
    [InlineData("bad/id")]
    [InlineData("twitch\n")]
    public void MapPluginWebhookEndpoints_WhenPluginIdInvalid_ThrowsInvalidOperationException(string invalidPluginId)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseTestServer();
        _ = builder.Services.AddSingleton<IPluginWebhookEndpointMapper>(new EchoWebhookMapper(invalidPluginId));
        using WebApplication app = builder.Build();

        Action act = () => _ = app.MapPluginWebhookEndpoints();

        _ = act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Invalid webhook plugin identifier*");
    }

    /// <summary>
    /// Verifies that plugin identifiers exceeding 63 characters throw <see cref="InvalidOperationException"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "MapPluginWebhookEndpoints")]
    public void MapPluginWebhookEndpoints_WhenPluginIdExceeds63Characters_ThrowsInvalidOperationException()
    {
        string tooLongId = new('a', 64);
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseTestServer();
        _ = builder.Services.AddSingleton<IPluginWebhookEndpointMapper>(new EchoWebhookMapper(tooLongId));
        using WebApplication app = builder.Build();

        Action act = () => _ = app.MapPluginWebhookEndpoints();

        _ = act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Invalid webhook plugin identifier*");
    }

    /// <summary>
    /// Verifies that duplicate plugin identifiers (case-insensitive) throw <see cref="InvalidOperationException"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "MapPluginWebhookEndpoints")]
    public void MapPluginWebhookEndpoints_WhenPluginIdDuplicated_ThrowsInvalidOperationException()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseTestServer();
        _ = builder.Services.AddSingleton<IPluginWebhookEndpointMapper>(new EchoWebhookMapper("integrations"));
        _ = builder.Services.AddSingleton<IPluginWebhookEndpointMapper>(new EchoWebhookMapper("integrations"));
        using WebApplication app = builder.Build();

        Action act = () => _ = app.MapPluginWebhookEndpoints();

        _ = act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Duplicate webhook plugin identifier*");
    }

    /// <summary>
    /// Verifies that the 256 KiB request body limit filter accepts payloads up to 256 KiB and rejects larger bodies with <c>413</c> on Kestrel.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "MapPluginWebhookEndpoints")]
    public async Task MapPluginWebhookEndpoints_WhenBodyExceeds256KiB_Returns413PayloadTooLarge()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:0");
        _ = builder.Services.AddRateLimiter(static options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            _ = options.AddFixedWindowLimiter(PluginWebhookEndpointExtensions.WebhookRateLimitPolicyName, static limiter =>
            {
                limiter.PermitLimit = 20;
                limiter.Window = TimeSpan.FromMinutes(1);
            });
        });
        _ = builder.Services.AddSingleton<IPluginWebhookEndpointMapper>(new EchoWebhookMapper("hooks"));

        WebApplication app = builder.Build();
        _ = app.UseRateLimiter();
        _ = app.MapPluginWebhookEndpoints();
        await app.StartAsync(ct);

        try
        {
            Uri baseUri = new(app.Services.GetRequiredService<IServer>().Features
                .Get<IServerAddressesFeature>()!
                .Addresses
                .First());
            using HttpClient client = new() { BaseAddress = baseUri };

            byte[] exactLimitPayload = new byte[PluginWebhookEndpointExtensions.MaxWebhookRequestBodyBytes];
            Array.Fill(exactLimitPayload, (byte)'a');
            using ByteArrayContent okContent = new(exactLimitPayload);
            HttpResponseMessage okResponse = await client.PostAsync(new Uri("/webhooks/hooks/ping", UriKind.Relative), okContent, ct);
            _ = okResponse.StatusCode.Should().Be(HttpStatusCode.OK);

            byte[] oversizedPayload = new byte[PluginWebhookEndpointExtensions.MaxWebhookRequestBodyBytes + 1];
            Array.Fill(oversizedPayload, (byte)'b');
            using ByteArrayContent oversizedContent = new(oversizedPayload);
            HttpResponseMessage oversizedResponse = await client.PostAsync(new Uri("/webhooks/hooks/ping", UriKind.Relative), oversizedContent, ct);
            _ = oversizedResponse.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
        }
        finally
        {
            await app.StopAsync(ct);
            await app.DisposeAsync();
        }
    }

    /// <summary>
    /// Verifies that the dedicated webhook rate limiter rejects excess requests with <c>429 Too Many Requests</c>
    /// and that <see cref="WebServiceCollectionExtensions.AddStreamActionsWeb"/> registers the policy.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "MapPluginWebhookEndpoints")]
    public async Task MapPluginWebhookEndpoints_WhenRateLimitExceeded_Returns429TooManyRequests()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        IConfiguration configuration = new ConfigurationBuilder().Build();
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseTestServer();
        _ = builder.Services.AddStreamActionsCore(configuration);
        _ = builder.Services.AddStreamActionsWeb();
        _ = builder.Services.AddSingleton<IPluginWebhookEndpointMapper>(new EchoWebhookMapper("limited"));

        await using WebApplication app = builder.Build();
        _ = app.UseRateLimiter();
        _ = app.MapPluginWebhookEndpoints();
        await app.StartAsync(ct);

        using HttpClient client = app.GetTestClient();
        for (int i = 0; i < 120; i++)
        {
            using StringContent content = new("ok");
            using HttpResponseMessage allowedResponse = await client.PostAsync(new Uri("/webhooks/limited/ping", UriKind.Relative), content, ct);
            _ = allowedResponse.StatusCode.Should().Be(HttpStatusCode.OK, $"request {i + 1} of 120 should be allowed");
        }

        using StringContent excessContent = new("excess");
        using HttpResponseMessage rejectedResponse = await client.PostAsync(new Uri("/webhooks/limited/ping", UriKind.Relative), excessContent, ct);
        _ = rejectedResponse.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        _ = rejectedResponse.Headers.RetryAfter.Should().NotBeNull();

        await app.StopAsync(ct);
    }

    #endregion

    /// <summary>
    /// Minimal <see cref="IPluginWebhookEndpointMapper"/> echoing the incoming request body at <c>POST /ping</c>.
    /// </summary>
    /// <param name="pluginId">The plugin identifier to report.</param>
    private sealed class EchoWebhookMapper(string pluginId) : IPluginWebhookEndpointMapper
    {
        /// <inheritdoc/>
        public string PluginId => pluginId;

        /// <inheritdoc/>
        public void MapWebhookEndpoints(IEndpointRouteBuilder endpoints) =>
            _ = endpoints.MapPost("/ping", static async (HttpContext httpContext) =>
            {
                using StreamReader reader = new(httpContext.Request.Body, Encoding.UTF8);
                string body = await reader.ReadToEndAsync(httpContext.RequestAborted).ConfigureAwait(false);
                return Results.Text(body, "application/json");
            });
    }
}
