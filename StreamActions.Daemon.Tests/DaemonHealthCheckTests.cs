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
using Microsoft.Extensions.DependencyInjection;
using StreamActions.Daemon.Cli;
using System.Net;
using System.Net.Sockets;
using Xunit;

namespace StreamActions.Daemon.Tests;

/// <summary>
/// Unit and offline loopback Kestrel integration tests for the daemon <c>--healthcheck</c> CLI probe.
/// </summary>
public sealed class DaemonHealthCheckTests
{
    #region Parse

    /// <summary>
    /// Verifies that <see cref="DaemonCliParser.Parse"/> sets <see cref="DaemonCliOptions.HealthCheck"/> when <c>--healthcheck</c> is provided and preserves <c>--urls</c> in <see cref="DaemonCliOptions.RemainingArgs"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "Parse")]
    public void Parse_WhenHealthCheckFlagProvided_SetsHealthCheckAndPreservesUrls()
    {
        DaemonCliOptions parsed = DaemonCliParser.Parse(["--healthcheck", "--urls=http://+:9091"]);

        _ = parsed.HealthCheck.Should().BeTrue();
        _ = parsed.RemainingArgs.Should().Equal("--urls=http://+:9091");
    }

    #endregion

    #region ResolveHealthCheckUri

    /// <summary>
    /// Verifies that <see cref="Program.ResolveHealthCheckUri"/> resolves the loopback probe URI from <c>--urls</c>, <c>ASPNETCORE_URLS</c>, <c>ASPNETCORE_HTTP_PORTS</c>, or default port <c>8080</c>.
    /// </summary>
    /// <param name="cliArgs">Remaining CLI arguments passed to the resolver.</param>
    /// <param name="aspNetCoreUrls">Value returned for <c>ASPNETCORE_URLS</c>.</param>
    /// <param name="aspNetCoreHttpPorts">Value returned for <c>ASPNETCORE_HTTP_PORTS</c>.</param>
    /// <param name="expectedAddress">Expected resolved probe URI text.</param>
    [Theory]
    [Trait("Member", "ResolveHealthCheckUri")]
    [InlineData(new string[0], null, null, "http://127.0.0.1:8080/healthz")]
    [InlineData(new string[0], "http://+:5050", null, "http://127.0.0.1:5050/healthz")]
    [InlineData(new string[0], "https://+:8443;http://*:5051", null, "http://127.0.0.1:5051/healthz")]
    [InlineData(new string[0], null, "6060;6061", "http://127.0.0.1:6060/healthz")]
    [InlineData(new[] { "--urls=http://0.0.0.0:7070" }, "http://+:5050", "6060", "http://127.0.0.1:7070/healthz")]
    [InlineData(new[] { "--urls", "http://127.0.0.1:7071" }, null, "6060", "http://127.0.0.1:7071/healthz")]
    [InlineData(new string[0], "https://+:8443", "6062", "http://127.0.0.1:6062/healthz")]
    public void ResolveHealthCheckUri_WhenConfiguredViaArgsOrEnv_ReturnsExpectedLoopbackHealthzUri(
        string[] cliArgs,
        string? aspNetCoreUrls,
        string? aspNetCoreHttpPorts,
        string expectedAddress)
    {
        Uri resolved = Program.ResolveHealthCheckUri(
            cliArgs,
            name => name switch
            {
                "ASPNETCORE_URLS" => aspNetCoreUrls,
                "ASPNETCORE_HTTP_PORTS" => aspNetCoreHttpPorts,
                _ => null,
            });

        _ = resolved.Should().Be(new Uri(expectedAddress));
    }

    #endregion

    #region RunHealthCheckAsync

    /// <summary>
    /// Verifies that <see cref="Program.RunHealthCheckAsync"/> returns exit code <c>0</c> for HTTP <c>200 OK</c> and <c>1</c> for non-200 responses.
    /// </summary>
    /// <param name="statusCode">HTTP status code returned by the loopback Kestrel <c>/healthz</c> endpoint.</param>
    /// <param name="expectedExitCode">Expected process exit code.</param>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Theory]
    [Trait("Member", "RunHealthCheckAsync")]
    [InlineData(StatusCodes.Status200OK, 0)]
    [InlineData(StatusCodes.Status503ServiceUnavailable, 1)]
    public async Task RunHealthCheckAsync_WhenHealthEndpointResponds_ReturnsExpectedExitCode(
        int statusCode,
        int expectedExitCode)
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseKestrel(static options => options.Listen(IPAddress.Loopback, 0));

        WebApplication app = builder.Build();
        _ = app.MapGet("/healthz", () => Results.StatusCode(statusCode));

        await app.StartAsync(cancellationToken);
        try
        {
            IServerAddressesFeature addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!;
            string baseAddress = addresses.Addresses.First();
            Uri baseUri = new(baseAddress);

            int exitCode = await Program.RunHealthCheckAsync(new($"http://127.0.0.1:{baseUri.Port}/healthz"), cancellationToken);

            _ = exitCode.Should().Be(expectedExitCode);
        }
        finally
        {
            await app.StopAsync(cancellationToken);
            await app.DisposeAsync();
        }
    }

    /// <summary>
    /// Verifies that <see cref="Program.RunHealthCheckAsync"/> returns exit code <c>1</c> when the target loopback port is unreachable.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "RunHealthCheckAsync")]
    public async Task RunHealthCheckAsync_WhenPortIsUnreachable_ReturnsExitCodeOne()
    {
        using TcpListener probeListener = new(IPAddress.Loopback, 0);
        probeListener.Start();
        int closedPort = ((IPEndPoint)probeListener.LocalEndpoint).Port;
        probeListener.Stop();

        int exitCode = await Program.RunHealthCheckAsync(
            new($"http://127.0.0.1:{closedPort}/healthz"),
            TestContext.Current.CancellationToken);

        _ = exitCode.Should().Be(1);
    }

    #endregion
}
