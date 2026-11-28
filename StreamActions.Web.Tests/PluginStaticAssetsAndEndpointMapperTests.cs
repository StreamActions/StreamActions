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
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using StreamActions.Daemon;
using StreamActions.Web.Endpoints;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Xunit;

namespace StreamActions.Web.Tests;

public sealed class PluginStaticAssetsAndEndpointMapperTests
{
    #region MapPluginStaticAssets

    [Fact]
    [Trait("Member", "MapPluginStaticAssets")]
    public async Task MapPluginStaticAssets_ServesReadOnlyAssetsWithNosniffAndRejectsWriteMethods()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TempPluginDirs dirs = new();
        string pluginWwwroot = Path.Combine(dirs.PluginsDir, "Sample.Plugin", "wwwroot");
        _ = Directory.CreateDirectory(pluginWwwroot);
        await File.WriteAllTextAsync(Path.Combine(pluginWwwroot, "app.js"), "console.log('plugin-ok');", ct);

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:0");
        WebApplication app = builder.Build();
        _ = app.MapPluginStaticAssets(dirs.PluginsDir);

        await app.StartAsync(ct);
        try
        {
            Uri baseUri = new(app.Services.GetRequiredService<IServer>().Features
                .Get<IServerAddressesFeature>()!
                .Addresses
                .First());

            using HttpClient client = new() { BaseAddress = baseUri };

            HttpResponseMessage getResponse = await client.GetAsync(new Uri("/_content/Sample.Plugin/app.js", UriKind.Relative), ct);
            _ = getResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            _ = getResponse.Headers.TryGetValues("X-Content-Type-Options", out IEnumerable<string>? nosniffValues).Should().BeTrue();
            _ = nosniffValues.Should().Contain("nosniff");
            _ = getResponse.Content.Headers.ContentType?.MediaType.Should().BeOneOf("text/javascript", "application/javascript");
            string body = await getResponse.Content.ReadAsStringAsync(ct);
            _ = body.Should().Be("console.log('plugin-ok');");

            using HttpRequestMessage headRequest = new(HttpMethod.Head, "/_content/Sample.Plugin/app.js");
            HttpResponseMessage headResponse = await client.SendAsync(headRequest, ct);
            _ = headResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            _ = headResponse.Headers.TryGetValues("X-Content-Type-Options", out IEnumerable<string>? headNosniff).Should().BeTrue();
            _ = headNosniff.Should().Contain("nosniff");
            byte[] headBody = await headResponse.Content.ReadAsByteArrayAsync(ct);
            _ = headBody.Should().BeEmpty();

            foreach (HttpMethod writeMethod in new[] { HttpMethod.Post, HttpMethod.Put, HttpMethod.Delete, HttpMethod.Patch })
            {
                using HttpRequestMessage writeRequest = new(writeMethod, "/_content/Sample.Plugin/app.js");
                HttpResponseMessage writeResponse = await client.SendAsync(writeRequest, ct);
                _ = writeResponse.StatusCode.Should().Be(HttpStatusCode.MethodNotAllowed);
            }
        }
        finally
        {
            await app.StopAsync(ct);
            await app.DisposeAsync();
        }
    }

    [Theory]
    [Trait("Member", "MapPluginStaticAssets")]
    [InlineData("/_content/Sample.Plugin/../secret.txt")]
    [InlineData("/_content/Sample.Plugin/sub/../secret.txt")]
    [InlineData("/_content/Sample.Plugin/%2e%2e%2fsecret.txt")]
    [InlineData("/_content/Sample.Plugin/%2E%2E/secret.txt")]
    [InlineData("/_content/Sample.Plugin/sub%2f..%2fsecret.txt")]
    [InlineData("/_content/Sample.Plugin/%5c..%5csecret.txt")]
    [InlineData("/_content/Sample.Plugin/sub\\..\\secret.txt")]
    [InlineData("/_content/Sample.Plugin/app.js%00.txt")]
    public async Task MapPluginStaticAssets_RejectsPathTraversalAndUnsafePayloads(string rawRequestPath)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TempPluginDirs dirs = new();
        string pluginDir = Path.Combine(dirs.PluginsDir, "Sample.Plugin");
        string pluginWwwroot = Path.Combine(pluginDir, "wwwroot");
        string subDir = Path.Combine(pluginWwwroot, "sub");
        _ = Directory.CreateDirectory(subDir);
        await File.WriteAllTextAsync(Path.Combine(pluginDir, "secret.txt"), "TOP_SECRET", ct);
        await File.WriteAllTextAsync(Path.Combine(pluginWwwroot, "secret.txt"), "WWWROOT_SECRET", ct);
        await File.WriteAllTextAsync(Path.Combine(dirs.PluginsDir, "secret.txt"), "PLUGINS_SECRET", ct);
        await File.WriteAllTextAsync(Path.Combine(pluginWwwroot, "app.js"), "ok", ct);

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:0");
        WebApplication app = builder.Build();
        _ = app.MapPluginStaticAssets(dirs.PluginsDir);

        await app.StartAsync(ct);
        try
        {
            Uri baseUri = new(app.Services.GetRequiredService<IServer>().Features
                .Get<IServerAddressesFeature>()!
                .Addresses
                .First());

            (int statusCode, string responseText) = await SendRawHttpGetAsync(baseUri.Host, baseUri.Port, rawRequestPath, ct);

            _ = statusCode.Should().BeOneOf(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound);
            _ = responseText.Should().NotContain("TOP_SECRET");
            _ = responseText.Should().NotContain("PLUGINS_SECRET");
        }
        finally
        {
            await app.StopAsync(ct);
            await app.DisposeAsync();
        }
    }

    #endregion

    #region MapStreamActionsWeb

    [Fact]
    [Trait("Member", "MapStreamActionsWeb")]
    public async Task MapStreamActionsWeb_MountsPluginStaticAssetsAndInvokesRegisteredPluginEndpointMappers()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TempPluginDirs dirs = new();
        string pluginWwwroot = Path.Combine(dirs.PluginsDir, "Custom.Plugin", "wwwroot");
        _ = Directory.CreateDirectory(pluginWwwroot);
        await File.WriteAllTextAsync(Path.Combine(pluginWwwroot, "style.css"), "body { color: #fff; }", ct);

        using PluginWebApplicationFactory factory = new(dirs);
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage pluginApiResponse = await client.GetAsync(new Uri("/api/plugins/sample/ping", UriKind.Relative), ct);
        _ = pluginApiResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        string pingBody = await pluginApiResponse.Content.ReadAsStringAsync(ct);
        _ = pingBody.Should().Be("pong");

        HttpResponseMessage assetResponse = await client.GetAsync(new Uri("/_content/Custom.Plugin/style.css", UriKind.Relative), ct);
        _ = assetResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        _ = assetResponse.Headers.TryGetValues("X-Content-Type-Options", out IEnumerable<string>? nosniff).Should().BeTrue();
        _ = nosniff.Should().Contain("nosniff");
        string cssBody = await assetResponse.Content.ReadAsStringAsync(ct);
        _ = cssBody.Should().Be("body { color: #fff; }");
    }

    #endregion

    private static async Task<(int StatusCode, string ResponseText)> SendRawHttpGetAsync(
        string host,
        int port,
        string rawRequestTarget,
        CancellationToken cancellationToken)
    {
        using TcpClient tcpClient = new();
        await tcpClient.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
        NetworkStream stream = tcpClient.GetStream();
        await using (stream.ConfigureAwait(false))
        {
            string rawRequest = $"GET {rawRequestTarget} HTTP/1.1\r\nHost: {host}:{port}\r\nConnection: close\r\n\r\n";
            byte[] requestBytes = Encoding.ASCII.GetBytes(rawRequest);
            await stream.WriteAsync(requestBytes, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);

            using MemoryStream ms = new();
            byte[] buffer = new byte[4096];
            int read;
            while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                await ms.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            }

            string rawResponse = Encoding.UTF8.GetString(ms.ToArray());
            int firstSpace = rawResponse.IndexOf(' ', StringComparison.Ordinal);
            int statusCode = 0;
            if (firstSpace >= 0 && rawResponse.Length >= firstSpace + 4)
            {
                _ = int.TryParse(rawResponse.AsSpan(firstSpace + 1, 3), out statusCode);
            }

            return (statusCode, rawResponse);
        }
    }

    private sealed class SamplePluginEndpointMapper : IPluginEndpointMapper
    {
        public void MapEndpoints(IEndpointRouteBuilder endpoints) =>
            _ = endpoints.MapGet("/api/plugins/sample/ping", static () => Results.Text("pong"));
    }

    private sealed class PluginWebApplicationFactory(TempPluginDirs dirs) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            _ = builder.UseEnvironment("Testing");
            _ = builder.UseSetting("NoWeb", "false");
            _ = builder.UseSetting("Bootstrap:Paths:ConfigDir", dirs.ConfigDir);
            _ = builder.UseSetting("Bootstrap:Paths:DataDir", dirs.DataDir);
            _ = builder.UseSetting("Bootstrap:Paths:LogDir", dirs.LogDir);
            _ = builder.UseSetting("Bootstrap:Paths:PluginsDir", dirs.PluginsDir);
            _ = builder.UseSetting("Bootstrap:Paths:BackupDir", dirs.BackupDir);
            _ = builder.UseSetting("Bootstrap:Node:InstanceId", $"web-plugin-test-{Guid.NewGuid():N}");
            _ = builder.UseSetting("Bootstrap:Sentry:Enabled", "false");
            _ = builder.ConfigureServices(static services =>
                _ = services.AddSingleton<IPluginEndpointMapper>(new SamplePluginEndpointMapper()));
        }
    }

    private sealed class TempPluginDirs : IDisposable
    {
        public TempPluginDirs()
        {
            this.Root = Path.Combine(Path.GetTempPath(), $"sa-web-plugin-test-{Guid.NewGuid():N}");
            this.ConfigDir = Path.Combine(this.Root, "config");
            this.DataDir = Path.Combine(this.Root, "data");
            this.LogDir = Path.Combine(this.Root, "logs");
            this.PluginsDir = Path.Combine(this.Root, "plugins");
            this.BackupDir = Path.Combine(this.Root, "backups");
        }

        public string Root { get; }

        public string ConfigDir { get; }

        public string DataDir { get; }

        public string LogDir { get; }

        public string PluginsDir { get; }

        public string BackupDir { get; }

        public void Dispose()
        {
            if (Directory.Exists(this.Root))
            {
                try
                {
                    Directory.Delete(this.Root, recursive: true);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
    }
}
