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
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Configuration;
using StreamActions.Core.Overlays;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace StreamActions.Core.Tests.Overlays;

/// <summary>
/// Ephemeral Kestrel mock S3 server tests for <see cref="S3MediaBlobStore"/> and DI media provider selection.
/// </summary>
public sealed class S3MediaBlobStoreTests
{
    private const string _accessKey = "test-access-key";
    private const string _secretKey = "test-secret-key";
    private const string _region = "us-east-1";
    private const string _bucket = "streamactions-media";
    private const string _emptyPayloadSha256 = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";

    #region WriteIfMissingAsync

    [Fact]
    [Trait("Member", "WriteIfMissingAsync")]
    public async Task WriteIfMissingAsyncSignsRequestsWithSigV4AndIsIdempotent()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        MockS3Server server = await MockS3Server.StartAsync(ct);
        await using (server.ConfigureAwait(false))
        {
            DateTimeOffset fixedNow = new(2026, 12, 25, 4, 30, 0, TimeSpan.Zero);
            FakeTimeProvider timeProvider = new(fixedNow);
            using S3MediaBlobStore store = CreateStore(server.EndpointUrl, forcePathStyle: true, keyPrefix: "overlays/blobs", timeProvider: timeProvider);

            Guid workspaceId = Guid.Parse("11111111-2222-3333-4444-555555555555");
            byte[] contentBytes = Encoding.UTF8.GetBytes("hello-s3-blob-content");
            string sha256 = Convert.ToHexStringLower(SHA256.HashData(contentBytes));

            using (MemoryStream firstStream = new(contentBytes))
            {
                await store.WriteIfMissingAsync(workspaceId, sha256, firstStream, ct);
            }

            // Second call must hit HEAD -> 200 OK and skip PUT.
            using (MemoryStream secondStream = new(contentBytes))
            {
                await store.WriteIfMissingAsync(workspaceId, sha256, secondStream, ct);
            }

            _ = server.Requests.Should().HaveCount(3);
            _ = server.Requests.Select(static r => r.Method).Should().Equal("HEAD", "PUT", "HEAD");

            string expectedPath = $"/{_bucket}/overlays/blobs/{workspaceId:N}/{sha256}";
            foreach (RecordedS3Request recorded in server.Requests)
            {
                _ = recorded.Path.Should().Be(expectedPath);
                _ = recorded.AmzDate.Should().Be("20261225T043000Z");
                string expectedPayloadHash = recorded.Method == "PUT"
                    ? sha256
                    : _emptyPayloadSha256;
                _ = recorded.ContentSha256.Should().Be(expectedPayloadHash);
                _ = VerifySigV4Authorization(recorded, _accessKey, _secretKey, _region).Should().BeTrue();
            }
        }
    }

    [Theory]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.PreconditionFailed)]
    [Trait("Member", "WriteIfMissingAsync")]
    public async Task WriteIfMissingAsyncWhenServerReturns409Or412OnPutTreatsAsIdempotentSuccess(HttpStatusCode statusCode)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        MockS3Server server = await MockS3Server.StartAsync(ct);
        await using (server.ConfigureAwait(false))
        {
            server.OverridePutStatusCode = statusCode;

            using S3MediaBlobStore store = CreateStore(server.EndpointUrl, forcePathStyle: true);
            Guid workspaceId = Guid.NewGuid();
            byte[] contentBytes = Encoding.UTF8.GetBytes("concurrent-blob");
            string sha256 = Convert.ToHexStringLower(SHA256.HashData(contentBytes));

            using MemoryStream stream = new(contentBytes);
            await store.WriteIfMissingAsync(workspaceId, sha256, stream, ct);

            _ = server.Requests.Select(static r => r.Method).Should().Equal("HEAD", "PUT");
        }
    }

    #endregion

    #region OpenReadAsync

    [Fact]
    [Trait("Member", "OpenReadAsync")]
    public async Task OpenReadAsyncWhenPresentReturnsStreamAndWhenMissingReturnsNull()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        MockS3Server server = await MockS3Server.StartAsync(ct);
        await using (server.ConfigureAwait(false))
        {
            using S3MediaBlobStore store = CreateStore(server.EndpointUrl, forcePathStyle: true);

            Guid workspaceId = Guid.NewGuid();
            byte[] contentBytes = Encoding.UTF8.GetBytes("stream-payload-123");
            string sha256 = Convert.ToHexStringLower(SHA256.HashData(contentBytes));

            Stream? missing = await store.OpenReadAsync(workspaceId, sha256, ct);
            _ = missing.Should().BeNull();

            using (MemoryStream upload = new(contentBytes))
            {
                await store.WriteIfMissingAsync(workspaceId, sha256, upload, ct);
            }

            Stream? opened = await store.OpenReadAsync(workspaceId, sha256, ct);
            _ = opened.Should().NotBeNull();
            await using (opened!.ConfigureAwait(false))
            {
                using MemoryStream copy = new();
                await opened.CopyToAsync(copy, ct);
                _ = copy.ToArray().Should().Equal(contentBytes);
            }
        }
    }

    #endregion

    #region ExistsAsync

    [Fact]
    [Trait("Member", "ExistsAsync")]
    public async Task ExistsAsyncReturnsTrueWhenPresentAndFalseWhenMissing()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        MockS3Server server = await MockS3Server.StartAsync(ct);
        await using (server.ConfigureAwait(false))
        {
            using S3MediaBlobStore store = CreateStore(server.EndpointUrl, forcePathStyle: true);

            Guid workspaceId = Guid.NewGuid();
            byte[] contentBytes = Encoding.UTF8.GetBytes("exists-check");
            string sha256 = Convert.ToHexStringLower(SHA256.HashData(contentBytes));

            _ = (await store.ExistsAsync(workspaceId, sha256, ct)).Should().BeFalse();

            using (MemoryStream upload = new(contentBytes))
            {
                await store.WriteIfMissingAsync(workspaceId, sha256, upload, ct);
            }

            _ = (await store.ExistsAsync(workspaceId, sha256, ct)).Should().BeTrue();
        }
    }

    #endregion

    #region DeleteIfUnusedAsync

    [Fact]
    [Trait("Member", "DeleteIfUnusedAsync")]
    public async Task DeleteIfUnusedAsyncDeletesExistingBlobAndTreats404AsIdempotent()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        MockS3Server server = await MockS3Server.StartAsync(ct);
        await using (server.ConfigureAwait(false))
        {
            using S3MediaBlobStore store = CreateStore(server.EndpointUrl, forcePathStyle: true);

            Guid workspaceId = Guid.NewGuid();
            byte[] contentBytes = Encoding.UTF8.GetBytes("delete-me");
            string sha256 = Convert.ToHexStringLower(SHA256.HashData(contentBytes));

            // 404 on missing delete must return false without throwing.
            _ = (await store.DeleteIfUnusedAsync(workspaceId, sha256, ct)).Should().BeFalse();

            using (MemoryStream upload = new(contentBytes))
            {
                await store.WriteIfMissingAsync(workspaceId, sha256, upload, ct);
            }

            _ = (await store.DeleteIfUnusedAsync(workspaceId, sha256, ct)).Should().BeTrue();
            _ = (await store.ExistsAsync(workspaceId, sha256, ct)).Should().BeFalse();
            _ = (await store.DeleteIfUnusedAsync(workspaceId, sha256, ct)).Should().BeFalse();
        }
    }

    #endregion

    #region VirtualHostStyle

    [Fact]
    [Trait("Member", "BuildObjectUri")]
    public async Task VirtualHostStyleUsesBucketSubdomainHostAndVerifiesSigV4()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        MockS3Server server = await MockS3Server.StartAsync(ct);
        await using (server.ConfigureAwait(false))
        {
            using SocketsHttpHandler handler = new()
            {
                ConnectCallback = async (_, token) =>
                {
                    Socket socket = new(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                    await socket.ConnectAsync(IPAddress.Loopback, server.Port, token).ConfigureAwait(false);
                    return new NetworkStream(socket, ownsSocket: true);
                },
            };
            using HttpClient client = new(handler);
            DateTimeOffset fixedNow = new(2026, 12, 25, 5, 0, 0, TimeSpan.Zero);
            FakeTimeProvider timeProvider = new(fixedNow);

            string virtualEndpoint = $"http://s3.example.test:{server.Port}";
            using S3MediaBlobStore store = CreateStore(
                virtualEndpoint,
                forcePathStyle: false,
                keyPrefix: "tenant-a",
                httpClient: client,
                timeProvider: timeProvider);

            Guid workspaceId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
            byte[] contentBytes = Encoding.UTF8.GetBytes("vhost-payload");
            string sha256 = Convert.ToHexStringLower(SHA256.HashData(contentBytes));

            using (MemoryStream upload = new(contentBytes))
            {
                await store.WriteIfMissingAsync(workspaceId, sha256, upload, ct);
            }

            _ = (await store.ExistsAsync(workspaceId, sha256, ct)).Should().BeTrue();

            _ = server.Requests.Should().NotBeEmpty();
            foreach (RecordedS3Request recorded in server.Requests)
            {
                _ = recorded.Host.Should().Be($"{_bucket}.s3.example.test:{server.Port}");
                _ = recorded.Path.Should().Be($"/tenant-a/{workspaceId:N}/{sha256}");
                _ = VerifySigV4Authorization(recorded, _accessKey, _secretKey, _region).Should().BeTrue();
            }
        }
    }

    #endregion

    #region ValidationAndRegistration

    [Theory]
    [InlineData("")]
    [InlineData("not-hex")]
    [InlineData("ABCDABCDABCDABCDABCDABCDABCDABCDABCDABCDABCDABCDABCDABCDABCDABCD")]
    [InlineData("../escape")]
    [InlineData("0123456789abcdef")]
    [Trait("Member", "BuildObjectUri")]
    public void BuildObjectUriInvalidSha256ThrowsArgumentException(string invalidSha256)
    {
        using S3MediaBlobStore store = CreateStore("https://s3.example.test", forcePathStyle: true);
        Action act = () => store.BuildObjectUri(Guid.NewGuid(), invalidSha256);

        _ = act.Should().Throw<ArgumentException>()
            .WithParameterName("sha256");
    }

    [Fact]
    [Trait("Member", "BuildObjectUri")]
    public void BuildObjectUriEmptyWorkspaceIdThrowsArgumentException()
    {
        using S3MediaBlobStore store = CreateStore("https://s3.example.test", forcePathStyle: true);
        string validSha = new('a', 64);
        Action act = () => store.BuildObjectUri(Guid.Empty, validSha);

        _ = act.Should().Throw<ArgumentException>()
            .WithParameterName("workspaceId");
    }

    [Fact]
    [Trait("Member", "AddStreamActionsCore")]
    public async Task AddStreamActionsCoreResolvesLocalOrS3MediaBlobStoreFromBootstrapOptions()
    {
        IConfigurationRoot localConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Bootstrap:MediaStorage:Provider"] = "Local",
            })
            .Build();

        ServiceCollection localServices = new();
        _ = localServices.AddLogging();
        _ = localServices.AddStreamActionsCore(localConfig);
        await using (ServiceProvider localProvider = localServices.BuildServiceProvider())
        {
            _ = localProvider.GetRequiredService<IMediaBlobStore>().Should().BeOfType<LocalFileSystemMediaBlobStore>();
        }

        IConfigurationRoot s3Config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Bootstrap:MediaStorage:Provider"] = "S3",
                ["Bootstrap:MediaStorage:Endpoint"] = "http://127.0.0.1:9000",
                ["Bootstrap:MediaStorage:Bucket"] = _bucket,
                ["Bootstrap:MediaStorage:AccessKeyId"] = _accessKey,
                ["Bootstrap:MediaStorage:SecretAccessKey"] = _secretKey,
            })
            .Build();

        ServiceCollection s3Services = new();
        _ = s3Services.AddLogging();
        _ = s3Services.AddStreamActionsCore(s3Config);
        await using ServiceProvider s3Provider = s3Services.BuildServiceProvider();
        _ = s3Provider.GetRequiredService<IMediaBlobStore>().Should().BeOfType<S3MediaBlobStore>();
    }

    #endregion

    private static S3MediaBlobStore CreateStore(
        string endpoint,
        bool forcePathStyle,
        string? keyPrefix = null,
        HttpClient? httpClient = null,
        TimeProvider? timeProvider = null)
    {
        BootstrapOptions options = new()
        {
            MediaStorage = new MediaStorageBootstrapOptions
            {
                Provider = MediaStorageProvider.S3,
                Endpoint = endpoint,
                Bucket = _bucket,
                Region = _region,
                AccessKeyId = _accessKey,
                SecretAccessKey = _secretKey,
                KeyPrefix = keyPrefix,
                ForcePathStyle = forcePathStyle,
            },
        };

        return new S3MediaBlobStore(Options.Create(options), httpClient, timeProvider);
    }

    private static bool VerifySigV4Authorization(
        RecordedS3Request request,
        string accessKey,
        string secretKey,
        string region)
    {
        if (string.IsNullOrWhiteSpace(request.Authorization)
            || !request.Authorization.StartsWith("AWS4-HMAC-SHA256 ", StringComparison.Ordinal))
        {
            return false;
        }

        string dateStamp = request.AmzDate[..8];
        string credentialScope = $"{dateStamp}/{region}/s3/aws4_request";
        string canonicalHeaders =
            $"host:{request.Host}\n" +
            $"x-amz-content-sha256:{request.ContentSha256}\n" +
            $"x-amz-date:{request.AmzDate}\n";
        const string signedHeaders = "host;x-amz-content-sha256;x-amz-date";

        string payloadHash = Convert.ToHexStringLower(SHA256.HashData(request.Body));
        if (!string.Equals(payloadHash, request.ContentSha256, StringComparison.Ordinal))
        {
            return false;
        }

        string canonicalRequest =
            $"{request.Method}\n" +
            $"{request.Path}\n" +
            "\n" +
            $"{canonicalHeaders}\n" +
            $"{signedHeaders}\n" +
            $"{payloadHash}";

        string canonicalRequestHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalRequest)));
        string stringToSign =
            $"AWS4-HMAC-SHA256\n" +
            $"{request.AmzDate}\n" +
            $"{credentialScope}\n" +
            $"{canonicalRequestHash}";

        byte[] kDate = HMACSHA256.HashData(Encoding.UTF8.GetBytes("AWS4" + secretKey), Encoding.UTF8.GetBytes(dateStamp));
        byte[] kRegion = HMACSHA256.HashData(kDate, Encoding.UTF8.GetBytes(region));
        byte[] kService = HMACSHA256.HashData(kRegion, Encoding.UTF8.GetBytes("s3"));
        byte[] kSigning = HMACSHA256.HashData(kService, Encoding.UTF8.GetBytes("aws4_request"));
        string expectedSig = Convert.ToHexStringLower(HMACSHA256.HashData(kSigning, Encoding.UTF8.GetBytes(stringToSign)));
        string expectedAuth = $"AWS4-HMAC-SHA256 Credential={accessKey}/{credentialScope}, SignedHeaders={signedHeaders}, Signature={expectedSig}";

        return string.Equals(request.Authorization, expectedAuth, StringComparison.Ordinal);
    }

    private sealed record RecordedS3Request(
        string Method,
        string Path,
        string Host,
        string AmzDate,
        string ContentSha256,
        string Authorization,
        byte[] Body);

    private sealed class MockS3Server : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly ConcurrentDictionary<string, byte[]> _objects = new(StringComparer.Ordinal);

        private MockS3Server(WebApplication app, int port)
        {
            this._app = app;
            this.Port = port;
        }

        public int Port { get; }

        public string EndpointUrl => $"http://127.0.0.1:{this.Port}";

        public ConcurrentQueue<RecordedS3Request> Requests { get; } = new();

        public HttpStatusCode? OverridePutStatusCode { get; set; }

        public static async Task<MockS3Server> StartAsync(CancellationToken cancellationToken)
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            _ = builder.WebHost.UseKestrel(static options => options.Listen(IPAddress.Loopback, 0));

            WebApplication app = builder.Build();
            int port = 0;
            MockS3Server? serverRef = null;

            app.Run(async context =>
            {
                using MemoryStream bodyBuffer = new();
                await context.Request.Body.CopyToAsync(bodyBuffer, context.RequestAborted).ConfigureAwait(false);
                byte[] bodyBytes = bodyBuffer.ToArray();

                string path = context.Request.Path.Value ?? "/";
                string host = context.Request.Headers.Host.ToString();
                string amzDate = context.Request.Headers["x-amz-date"].ToString();
                string contentSha = context.Request.Headers["x-amz-content-sha256"].ToString();
                string authorization = context.Request.Headers.Authorization.ToString();

                serverRef!.Requests.Enqueue(new RecordedS3Request(
                    context.Request.Method,
                    path,
                    host,
                    amzDate,
                    contentSha,
                    authorization,
                    bodyBytes));

                string key = $"{host}{path}";
                switch (context.Request.Method)
                {
                    case "HEAD":
                        context.Response.StatusCode = serverRef._objects.ContainsKey(key)
                            ? StatusCodes.Status200OK
                            : StatusCodes.Status404NotFound;
                        break;

                    case "PUT":
                        if (serverRef.OverridePutStatusCode is HttpStatusCode overrideStatus)
                        {
                            context.Response.StatusCode = (int)overrideStatus;
                            break;
                        }

                        serverRef._objects[key] = bodyBytes;
                        context.Response.StatusCode = StatusCodes.Status200OK;
                        break;

                    case "GET":
                        if (serverRef._objects.TryGetValue(key, out byte[]? stored))
                        {
                            context.Response.StatusCode = StatusCodes.Status200OK;
                            await context.Response.Body.WriteAsync(stored, context.RequestAborted).ConfigureAwait(false);
                        }
                        else
                        {
                            context.Response.StatusCode = StatusCodes.Status404NotFound;
                        }

                        break;

                    case "DELETE":
                        context.Response.StatusCode = serverRef._objects.TryRemove(key, out _)
                            ? StatusCodes.Status204NoContent
                            : StatusCodes.Status404NotFound;
                        break;

                    default:
                        context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
                        break;
                }
            });

            await app.StartAsync(cancellationToken).ConfigureAwait(false);
            IServerAddressesFeature addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!;
            Uri boundUri = new(addresses.Addresses.First());
            port = boundUri.Port;

            serverRef = new MockS3Server(app, port);
            return serverRef;
        }

        public async ValueTask DisposeAsync()
        {
            await this._app.StopAsync().ConfigureAwait(false);
            await this._app.DisposeAsync().ConfigureAwait(false);
        }
    }
}
