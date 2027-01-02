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
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Http;
using StreamActions.Core.Localization;
using StreamActions.Core.Security;
using StreamActions.Core.Workspaces;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Formats.Tar;
using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Xunit;
using CoreLocalizationOptions = StreamActions.Core.Configuration.LocalizationOptions;

namespace StreamActions.Core.Tests.Http;

/// <summary>
/// Additional coverage tests for <c>StreamActions.Core.Http</c> and <c>StreamActions.Core.Localization</c>.
/// </summary>
public sealed class HttpAndLocalizationCoverageTests : IDisposable
{
    /// <summary>
    /// Temporary root folder for isolated localization JSON catalogs.
    /// </summary>
    private readonly string _tempRoot;

    /// <summary>
    /// Locales directory inside <see cref="_tempRoot"/>.
    /// </summary>
    private readonly string _localesDir;

    /// <summary>
    /// Disposable service providers created during tests.
    /// </summary>
    private readonly List<ServiceProvider> _providers = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="HttpAndLocalizationCoverageTests"/> class.
    /// </summary>
    public HttpAndLocalizationCoverageTests()
    {
        this._tempRoot = Path.Combine(Path.GetTempPath(), $"sa-http-i18n-cov-{Guid.NewGuid():N}");
        this._localesDir = Path.Combine(this._tempRoot, "locales");
        _ = Directory.CreateDirectory(this._localesDir);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (ServiceProvider provider in this._providers)
        {
            provider.Dispose();
        }

        if (Directory.Exists(this._tempRoot))
        {
            Directory.Delete(this._tempRoot, recursive: true);
        }
    }

    #region BoundedReadStream

    /// <summary>
    /// Verifies synchronous <see cref="BoundedReadStream.Read(byte[], int, int)"/>, <see cref="BoundedReadStream.ReadByte"/>,
    /// <see cref="BoundedReadStream.ReadAsync(byte[], int, int, CancellationToken)"/>, and unsupported stream members.
    /// </summary>
    [Fact]
    [Trait("Member", "BoundedReadStream")]
    [SuppressMessage("Reliability", "CA1849:Call async methods when in an async method", Justification = "Explicitly verifies synchronous BoundedReadStream.Read and Dispose overloads.")]
    public async Task BoundedReadStreamWhenExercisingSyncAsyncAndUnsupportedMembersBehavesAsExpected()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        byte[] data = Encoding.UTF8.GetBytes("abcdef");

        using (MemoryStream inner = new(data))
        using (BoundedReadStream bounded = new(inner, maxBytes: 4, leaveOpen: true))
        {
            _ = bounded.CanRead.Should().BeTrue();
            _ = bounded.CanSeek.Should().BeFalse();
            _ = bounded.CanWrite.Should().BeFalse();
            _ = bounded.Position.Should().Be(0);

            Action lengthAct = () => _ = bounded.Length;
            Action setPosAct = () => bounded.Position = 1;
            Action flushAct = bounded.Flush;
            Action seekAct = () => _ = bounded.Seek(0, SeekOrigin.Begin);
            Action setLengthAct = () => bounded.SetLength(1);
            Action writeAct = () => bounded.Write(data, 0, 1);

            _ = lengthAct.Should().Throw<NotSupportedException>();
            _ = setPosAct.Should().Throw<NotSupportedException>();
            _ = flushAct.Should().Throw<NotSupportedException>();
            _ = seekAct.Should().Throw<NotSupportedException>();
            _ = setLengthAct.Should().Throw<NotSupportedException>();
            _ = writeAct.Should().Throw<NotSupportedException>();

            byte[] empty = [];
            _ = bounded.Read(empty, 0, 0).Should().Be(0);
            _ = (await bounded.ReadAsync(empty.AsMemory(0, 0), ct)).Should().Be(0);

            byte[] chunk = new byte[2];
            int firstRead = bounded.Read(chunk, 0, 2);
            _ = firstRead.Should().Be(2);
            _ = bounded.Position.Should().Be(2);

            int singleByte = bounded.ReadByte();
            _ = singleByte.Should().Be('c');

            int asyncRead = await bounded.ReadAsync(chunk.AsMemory(0, 1), ct);
            _ = asyncRead.Should().Be(1);

            Action overflowAct = () => _ = bounded.Read(chunk, 0, 2);
            SafeExternalHttpException ex = overflowAct.Should().Throw<SafeExternalHttpException>().Which;
            _ = ex.Reason.Should().Be(SafeExternalHttpFailureReason.ResponseTooLarge);
        }

        using MemoryStream small = new([42]);
        using BoundedReadStream exact = new(small, maxBytes: 4, leaveOpen: false);
        _ = exact.ReadByte().Should().Be(42);
        _ = exact.ReadByte().Should().Be(-1);
        _ = exact.Read(new byte[2], 0, 2).Should().Be(0);
        exact.Dispose();
    }

    #endregion

    #region HostPatternMatcher

    /// <summary>
    /// Verifies validation rejection paths in <see cref="HostPatternMatcher.NormalizeAndValidatePattern"/>.
    /// </summary>
    /// <param name="pattern">The invalid host pattern.</param>
    [Theory]
    [Trait("Member", "NormalizeAndValidatePattern")]
    [InlineData("*.foo.*.example.com")]
    [InlineData("*.")]
    [InlineData(".example.com")]
    [InlineData("example.com.")]
    [InlineData("*.127.0.0.1")]
    [InlineData("*.com")]
    [InlineData("bad_label.example.com")]
    public void NormalizeAndValidatePatternWhenInvalidPatternThrowsArgumentException(string pattern)
    {
        Action act = () => _ = HostPatternMatcher.NormalizeAndValidatePattern(pattern);
        _ = act.Should().Throw<ArgumentException>();
    }

    /// <summary>
    /// Verifies length limit and invalid IDN rejection in <see cref="HostPatternMatcher.NormalizeAndValidatePattern"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "NormalizeAndValidatePattern")]
    public void NormalizeAndValidatePatternWhenExceedsMaxLengthOrInvalidIdnThrowsArgumentException()
    {
        string tooLong = string.Concat(new string('a', 60), ".", new string('b', 60), ".", new string('c', 60), ".", new string('d', 60), ".", new string('e', 30));
        Action tooLongAct = () => _ = HostPatternMatcher.NormalizeAndValidatePattern(tooLong);
        _ = tooLongAct.Should().Throw<ArgumentException>();

        Action invalidIdnAct = () => _ = HostPatternMatcher.NormalizeAndValidatePattern("bad..example.com");
        _ = invalidIdnAct.Should().Throw<ArgumentException>();
    }

    /// <summary>
    /// Verifies <see cref="HostPatternMatcher.TryNormalizeHost"/>, <see cref="HostPatternMatcher.IsMatch"/>, and <see cref="HostPatternMatcher.IsHostAllowed"/> edge cases.
    /// </summary>
    [Fact]
    [Trait("Member", "TryNormalizeHost")]
    public void TryNormalizeHostWhenHandlingBracketsTrailingDotEmptyAndInvalidIdnReturnsExpectedResults()
    {
        _ = HostPatternMatcher.TryNormalizeHost(null, out _).Should().BeFalse();
        _ = HostPatternMatcher.TryNormalizeHost("   ", out _).Should().BeFalse();
        _ = HostPatternMatcher.TryNormalizeHost("[::1]", out string ipv6).Should().BeTrue();
        _ = ipv6.Should().Be("::1");
        _ = HostPatternMatcher.TryNormalizeHost("API.Example.COM.", out string trailing).Should().BeTrue();
        _ = trailing.Should().Be("api.example.com");
        _ = HostPatternMatcher.TryNormalizeHost("bad..example.com", out _).Should().BeFalse();

        _ = HostPatternMatcher.IsMatch("", "example.com").Should().BeFalse();
        _ = HostPatternMatcher.IsMatch("example.com", null).Should().BeFalse();
        _ = HostPatternMatcher.IsHostAllowed(["example.com"], null).Should().BeFalse();
    }

    /// <summary>
    /// Verifies <see cref="HostPatternMatcher.IsPatternCoveredBy"/> and <see cref="HostPatternMatcher.ArePatternsCoveredBy"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "ArePatternsCoveredBy")]
    public void ArePatternsCoveredByWhenEvaluatingExactAndWildcardPatternsReturnsExpectedCoverage()
    {
        _ = HostPatternMatcher.IsPatternCoveredBy("api.example.com", "api.example.com").Should().BeTrue();
        _ = HostPatternMatcher.IsPatternCoveredBy("sub.api.example.com", "api.example.com").Should().BeFalse();
        _ = HostPatternMatcher.IsPatternCoveredBy("*.sub.example.com", "*.example.com").Should().BeTrue();
        _ = HostPatternMatcher.IsPatternCoveredBy("api.example.com", "*.example.com").Should().BeTrue();
        _ = HostPatternMatcher.IsPatternCoveredBy("*.other.com", "*.example.com").Should().BeFalse();

        _ = HostPatternMatcher.ArePatternsCoveredBy(["api.example.com", "*.sub.example.com"], ["*.example.com"]).Should().BeTrue();
        _ = HostPatternMatcher.ArePatternsCoveredBy(["api.other.com"], ["*.example.com"]).Should().BeFalse();
    }

    #endregion

    #region SafeExternalIpAddressValidator

    /// <summary>
    /// Verifies null, scoped IPv6, NAT64, non-global, Teredo, benchmarking, ORCHID, and non-IP address families in <see cref="SafeExternalIpAddressValidator.IsAllowed"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "IsAllowed")]
    public void IsAllowedWhenGivenSpecialAndScopedAddressesRejectsDisallowedRanges()
    {
        _ = SafeExternalIpAddressValidator.IsAllowed(null).Should().BeFalse();

        IPAddress scopedLinkLocal = IPAddress.Parse("fe80::1");
        scopedLinkLocal.ScopeId = 1;
        _ = SafeExternalIpAddressValidator.IsAllowed(scopedLinkLocal).Should().BeFalse();

        _ = SafeExternalIpAddressValidator.IsAllowed(IPAddress.Parse("64:ff9b::93.184.216.34")).Should().BeFalse();
        _ = SafeExternalIpAddressValidator.IsAllowed(IPAddress.Parse("64:ff9b:1::1")).Should().BeFalse();
        _ = SafeExternalIpAddressValidator.IsAllowed(IPAddress.Parse("4000::1")).Should().BeFalse();
        _ = SafeExternalIpAddressValidator.IsAllowed(IPAddress.Parse("2001::1")).Should().BeFalse();
        _ = SafeExternalIpAddressValidator.IsAllowed(IPAddress.Parse("2001:2::1")).Should().BeFalse();
        _ = SafeExternalIpAddressValidator.IsAllowed(IPAddress.Parse("2001:10::1")).Should().BeFalse();
        _ = SafeExternalIpAddressValidator.IsAllowed(IPAddress.Parse("2001:20::1")).Should().BeFalse();
        _ = SafeExternalIpAddressValidator.IsAllowed(IPAddress.Parse("3fff::1")).Should().BeFalse();
        _ = SafeExternalIpAddressValidator.IsAllowed(IPAddress.Parse("2606:4700:4700::1111")).Should().BeTrue();
        _ = SafeExternalIpAddressValidator.IsAllowed(IPAddress.Parse("192.88.99.1")).Should().BeFalse();
    }

    #endregion

    #region ExternalHttpAllowlistValidator

    /// <summary>
    /// Verifies rejection paths in <see cref="ExternalHttpAllowlistValidator.NormalizeAndValidateAuthority"/> and <see cref="ExternalHttpAllowlistValidator.NormalizeAndValidateAbsolutePath"/>.
    /// </summary>
    /// <param name="authority">The invalid authority string.</param>
    [Theory]
    [Trait("Member", "NormalizeAndValidateAuthority")]
    [InlineData("host\tname")]
    [InlineData("[::1")]
    [InlineData("[::1%1]")]
    [InlineData("host]")]
    [InlineData("::1")]
    [InlineData(".example.com")]
    [InlineData("example.com.")]
    [InlineData("127.0.1")]
    [InlineData("bad_label.example.com")]
    [InlineData("example.com:")]
    [InlineData("example.com:abc")]
    [InlineData("example.com:70000")]
    [InlineData("[::1]80")]
    public void NormalizeAndValidateAuthorityWhenMalformedThrowsArgumentException(string authority)
    {
        Action act = () => _ = ExternalHttpAllowlistValidator.NormalizeAndValidateAuthority("https", authority);
        _ = act.Should().Throw<ArgumentException>();
    }

    /// <summary>
    /// Verifies workspace JSON, absolute path, path traversal, and exact match edge cases on <see cref="ExternalHttpAllowlistValidator"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "HasUnsafePathTraversal")]
    public void ExternalHttpAllowlistValidatorWhenCheckingEdgeCasesReturnsExpectedResults()
    {
        Action wsPathAct = () => _ = ExternalHttpAllowlistValidator.NormalizeAndValidateAbsolutePath("/bad path");
        _ = wsPathAct.Should().Throw<ArgumentException>();

        _ = ExternalHttpAllowlistValidator.NormalizeAndValidateWorkspaceIdsJson(null).Should().Be("[]");
        _ = ExternalHttpAllowlistValidator.NormalizeAndValidateWorkspaceIdsJson("null").Should().Be("[]");

        Action invalidJsonAct = () => _ = ExternalHttpAllowlistValidator.NormalizeAndValidateWorkspaceIdsJson("{not-json");
        _ = invalidJsonAct.Should().Throw<ArgumentException>();

        Action emptyGuidAct = () => _ = ExternalHttpAllowlistValidator.NormalizeAndValidateWorkspaceIdsJson($"[\"{Guid.Empty}\"]");
        _ = emptyGuidAct.Should().Throw<ArgumentException>();

        _ = ExternalHttpAllowlistValidator.ParseWorkspaceIds(null).Should().BeEmpty();
        _ = ExternalHttpAllowlistValidator.ParseWorkspaceIds("[]").Should().BeEmpty();
        _ = ExternalHttpAllowlistValidator.ParseWorkspaceIds("not-json").Should().BeEmpty();

        _ = ExternalHttpAllowlistValidator.HasUnsafePathTraversal(null).Should().BeTrue();
        _ = ExternalHttpAllowlistValidator.HasUnsafePathTraversal("relative-no-slash").Should().BeTrue();
        _ = ExternalHttpAllowlistValidator.HasUnsafePathTraversal("https://example.com").Should().BeFalse();
        _ = ExternalHttpAllowlistValidator.HasUnsafePathTraversal("https://example.com\\path").Should().BeTrue();
        _ = ExternalHttpAllowlistValidator.HasUnsafePathTraversal("https://example.com?a=1").Should().BeFalse();
        _ = ExternalHttpAllowlistValidator.HasUnsafePathTraversal("https://example.com/./item").Should().BeTrue();
        _ = ExternalHttpAllowlistValidator.HasUnsafePathTraversal("https://example.com/%2fadmin").Should().BeTrue();
        _ = ExternalHttpAllowlistValidator.HasUnsafePathTraversal("https://example.com/%00null").Should().BeTrue();

        Guid workspaceId = Guid.NewGuid();
        ExternalHttpAllowlistEntry entry = new()
        {
            Label = "Local",
            Scheme = "http",
            Authority = "example.com:80",
            AbsolutePath = "/hook",
            AuthorizedWorkspaceIdsJson = JsonSerializer.Serialize(new[] { workspaceId }),
            IsEnabled = true,
        };
        _ = ExternalHttpAllowlistValidator.IsExactMatch(entry, workspaceId, new Uri("http://example.com/other"), "http://example.com/other").Should().BeFalse();
    }

    #endregion

    #region SafeExternalHttpClient

    /// <summary>
    /// Verifies URI, header, malformed secret token, missing vault, and double-dispose paths on <see cref="SafeExternalHttpClient"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "SendAsync")]
    public async Task SafeExternalHttpClientWhenGivenInvalidRequestOrMissingSecretVaultThrowsExpectedExceptions()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using SafeExternalHttpClient client = new(
            new SecretRedactor(),
            new FakeTimeProvider(),
            NullLogger<SafeExternalHttpClient>.Instance,
            secretVault: null,
            resolveHostAddressesAsync: static (_, _) => ValueTask.FromResult<IPAddress[]>([IPAddress.Parse("93.184.216.34")]),
            rewriteTestEndPoint: null);

        Func<Task> emptyUrl = async () => await client.SendAsync(new(""), ct).ConfigureAwait(false);
        _ = (await emptyUrl.Should().ThrowAsync<SafeExternalHttpException>()).Which.Reason.Should().Be(SafeExternalHttpFailureReason.InvalidRequest);

        Func<Task> invalidUrl = async () => await client.SendAsync(new("not-a-uri"), ct).ConfigureAwait(false);
        _ = (await invalidUrl.Should().ThrowAsync<SafeExternalHttpException>()).Which.Reason.Should().Be(SafeExternalHttpFailureReason.InvalidRequest);

        Func<Task> badTimeout = async () => await client.SendAsync(new("https://example.com/", Timeout: TimeSpan.Zero), ct).ConfigureAwait(false);
        _ = (await badTimeout.Should().ThrowAsync<SafeExternalHttpException>()).Which.Reason.Should().Be(SafeExternalHttpFailureReason.InvalidRequest);

        Func<Task> malformedSecret = async () => await client.SendAsync(new("https://example.com/?k=$secret."), ct).ConfigureAwait(false);
        _ = (await malformedSecret.Should().ThrowAsync<SafeExternalHttpException>()).Which.Reason.Should().Be(SafeExternalHttpFailureReason.InvalidRequest);

        Func<Task> missingVault = async () => await client.SendAsync(new("https://example.com/?k=$secret.API_KEY"), ct).ConfigureAwait(false);
        _ = (await missingVault.Should().ThrowAsync<SafeExternalHttpException>()).Which.Reason.Should().Be(SafeExternalHttpFailureReason.SecretResolutionFailed);

        Func<Task> badHeaderName = async () => await client.SendAsync(new("https://example.com/", Headers: new Dictionary<string, string> { ["Bad\rName"] = "v" }), ct).ConfigureAwait(false);
        _ = (await badHeaderName.Should().ThrowAsync<SafeExternalHttpException>()).Which.Reason.Should().Be(SafeExternalHttpFailureReason.InvalidRequest);

        Func<Task> badHeaderVal = async () => await client.SendAsync(new("https://example.com/", Headers: new Dictionary<string, string> { ["X-Test"] = "a\nb" }), ct).ConfigureAwait(false);
        _ = (await badHeaderVal.Should().ThrowAsync<SafeExternalHttpException>()).Which.Reason.Should().Be(SafeExternalHttpFailureReason.InvalidRequest);

        Func<Task> badEtag = async () => await client.SendAsync(new("https://example.com/", IfNoneMatch: "\"a\rb\""), ct).ConfigureAwait(false);
        _ = (await badEtag.Should().ThrowAsync<SafeExternalHttpException>()).Which.Reason.Should().Be(SafeExternalHttpFailureReason.InvalidRequest);

        client.Dispose();
        client.Dispose();
    }

    /// <summary>
    /// Verifies DNS resolution failures (empty list and <see cref="SocketException"/>), IPv4-mapped loopback checks,
    /// Content-Length overflow, secret-bearing same-origin redirect into a no-secret allowlist entry, and user cancellation.
    /// </summary>
    [Fact]
    [Trait("Member", "SendAsync")]
    public async Task SafeExternalHttpClientWhenEncounteringDnsOverflowAllowlistRedirectAndCancellationHandlesCorrectly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();

        EphemeralKestrelServer server = await EphemeralKestrelServer.StartAsync(
            static app =>
            {
                _ = app.MapGet("/huge", static async ctx =>
                {
                    ctx.Response.ContentLength = SafeExternalHttpClient.MaxResponseBytes + 10;
                    await ctx.Response.WriteAsync("too-large").ConfigureAwait(false);
                });
                _ = app.MapPost("/body", static async ctx =>
                {
                    using StreamReader reader = new(ctx.Request.Body);
                    string body = await reader.ReadToEndAsync().ConfigureAwait(false);
                    await ctx.Response.WriteAsync(body).ConfigureAwait(false);
                });
                _ = app.MapGet("/start-secret", static ctx =>
                {
                    ctx.Response.StatusCode = StatusCodes.Status302Found;
                    ctx.Response.Headers.Location = "/no-secret-target";
                    return Task.CompletedTask;
                });
                _ = app.MapGet("/no-secret-target", static () => Results.Text("blocked"));
                _ = app.MapGet("/drop", static ctx =>
                {
                    ctx.Abort();
                    return Task.CompletedTask;
                });
            },
            ct);
        await using (server.ConfigureAwait(false))
        {

            using SafeExternalHttpClient emptyDnsClient = new(
                new SecretRedactor(),
                new FakeTimeProvider(),
                NullLogger<SafeExternalHttpClient>.Instance,
                secretVault: null,
                resolveHostAddressesAsync: static (_, _) => ValueTask.FromResult<IPAddress[]>([]),
                rewriteTestEndPoint: null);

            Func<Task> emptyDnsAct = async () => await emptyDnsClient.SendAsync(new("https://empty.example.com/"), ct).ConfigureAwait(false);
            _ = (await emptyDnsAct.Should().ThrowAsync<SafeExternalHttpException>()).Which.Reason.Should().Be(SafeExternalHttpFailureReason.DnsResolutionFailed);

            using SafeExternalHttpClient failingDnsClient = new(
                new SecretRedactor(),
                new FakeTimeProvider(),
                NullLogger<SafeExternalHttpClient>.Instance,
                secretVault: null,
                resolveHostAddressesAsync: static (_, _) => throw new SocketException((int)SocketError.HostNotFound),
                rewriteTestEndPoint: null);

            Func<Task> failingDnsAct = async () => await failingDnsClient.SendAsync(new("https://missing.example.com/"), ct).ConfigureAwait(false);
            _ = (await failingDnsAct.Should().ThrowAsync<SafeExternalHttpException>()).Which.Reason.Should().Be(SafeExternalHttpFailureReason.DnsResolutionFailed);

            using SafeExternalHttpClient mappedLoopbackClient = new(
                new SecretRedactor(),
                new FakeTimeProvider(),
                NullLogger<SafeExternalHttpClient>.Instance,
                secretVault: null,
                resolveHostAddressesAsync: static (_, _) => ValueTask.FromResult<IPAddress[]>([IPAddress.Loopback.MapToIPv6()]),
                rewriteTestEndPoint: null,
                hostBoundPortsProvider: new StaticPortsProvider([server.Port]));

            Func<Task> selfLoopbackAct = async () => await mappedLoopbackClient.SendAsync(new($"http://self.example.com:{server.Port}/"), ct).ConfigureAwait(false);
            _ = (await selfLoopbackAct.Should().ThrowAsync<SafeExternalHttpException>()).Which.Reason.Should().Be(SafeExternalHttpFailureReason.BlockedIpAddress);

            SimpleSecretVault vault = new();
            await vault.SetSecretAsync(workspaceId, "tok", "super-secret-value", ["redirect.example.com"], cancellationToken: ct);
            SimpleAllowlistService allowlist = new(
            [
                new ExternalHttpAllowlistEntry
            {
                Label = "AllowStart",
                Scheme = "http",
                Authority = $"redirect.example.com:{server.Port}",
                AbsolutePath = "/start-secret",
                AuthorizedWorkspaceIdsJson = JsonSerializer.Serialize(new[] { workspaceId }),
                AllowSecrets = true,
                IsEnabled = true,
            },
            new ExternalHttpAllowlistEntry
            {
                Label = "ForbidSecret",
                Scheme = "http",
                Authority = $"redirect.example.com:{server.Port}",
                AbsolutePath = "/no-secret-target",
                AuthorizedWorkspaceIdsJson = JsonSerializer.Serialize(new[] { workspaceId }),
                AllowSecrets = false,
                IsEnabled = true,
            },
        ]);

            using SafeExternalHttpClient client = new(
                new SecretRedactor(),
                new FakeTimeProvider(),
                NullLogger<SafeExternalHttpClient>.Instance,
                vault,
                static (_, _) => ValueTask.FromResult<IPAddress[]>([IPAddress.Parse("93.184.216.34")]),
                _ => new IPEndPoint(IPAddress.Loopback, server.Port),
                allowlist);

            Func<Task> hugeAct = async () => await client.SendAsync(new($"http://redirect.example.com:{server.Port}/huge"), ct).ConfigureAwait(false);
            _ = (await hugeAct.Should().ThrowAsync<SafeExternalHttpException>()).Which.Reason.Should().Be(SafeExternalHttpFailureReason.ResponseTooLarge);

            SafeExternalHttpResponse bodyResp = await client.SendAsync(
                new($"http://redirect.example.com:{server.Port}/body", HttpMethod.Post, Body: "hello", ContentType: null, Headers: new Dictionary<string, string> { ["Content-Type"] = "text/plain" }),
                ct);
            _ = bodyResp.Body.Should().Be("hello");

            Func<Task> redirectSecretAct = async () => await client.SendAsync(
                new(
                    $"http://redirect.example.com:{server.Port}/start-secret",
                    Headers: new Dictionary<string, string> { ["X-Key"] = "$secret.tok" },
                    WorkspaceId: workspaceId),
                ct).ConfigureAwait(false);
            _ = (await redirectSecretAct.Should().ThrowAsync<SafeExternalHttpException>()).Which.Reason.Should().Be(SafeExternalHttpFailureReason.SecretHostNotAllowed);

            Func<Task> abortedAct = async () => await client.SendAsync(new($"http://redirect.example.com:{server.Port}/drop"), ct).ConfigureAwait(false);
            _ = (await abortedAct.Should().ThrowAsync<SafeExternalHttpException>()).Which.Reason.Should().Be(SafeExternalHttpFailureReason.RequestFailed);

            using CancellationTokenSource canceled = new();
            await canceled.CancelAsync();
            Func<Task> canceledAct = async () => await client.SendAsync(new($"http://redirect.example.com:{server.Port}/body"), canceled.Token).ConfigureAwait(false);
            _ = await canceledAct.Should().ThrowAsync<OperationCanceledException>();
        }
    }

    #endregion

    #region StreamActionsLocalizer

    /// <summary>
    /// Verifies embedded plugin assembly resource discovery, slash/dot naming, merge behavior, invalid JSON handling,
    /// indexer edge cases, <see cref="StreamActionsLocalizer.GetAllStrings"/>, and unknown culture fallback chains.
    /// </summary>
    [Fact]
    [Trait("Member", "GetStringAsync")]
    public async Task StreamActionsLocalizerWhenLoadingEmbeddedAndDirectoryEdgeCasesResolvesAndHandlesErrors()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string badCultureDir = Path.Combine(this._localesDir, "bad..culture");
        _ = Directory.CreateDirectory(badCultureDir);

        string enDir = Path.Combine(this._localesDir, "en-US");
        _ = Directory.CreateDirectory(enDir);
        await File.WriteAllTextAsync(Path.Combine(enDir, "core.json"), """{"ui":{"title":"Title"},"responses":{"hi":"Hello"}}""", ct);
        await File.WriteAllTextAsync(Path.Combine(enDir, "broken.json"), "{invalid", ct);
        await File.WriteAllTextAsync(Path.Combine(enDir, "bad..mod.json"), "{}", ct);

        FakeLocaleAssembly pluginAssembly = new(
            new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["MyPlugin.locales.en_US.plugin.json"] = """{"ui":{"hello":"Embedded Hello"},"commands":{"ping":{"triggers":["!ping"]}}}""",
                ["locales.en_US.plugin.json"] = """{"ui":{"extra":"Merged Extra"}}""",
                ["custom/locales/fr-FR/plugin.json"] = """{"ui":{"hello":"Bonjour"}}""",
                ["custom/locales/bad..name/plugin.json"] = "{}",
                ["MyPlugin.locales..json"] = "{}",
                ["MyPlugin.locales.noDot.json"] = "{}",
                ["MyPlugin.locales.en_US.nullstream.json"] = null,
                ["MyPlugin.locales.en_US.badjson.json"] = "{broken",
                ["MyPlugin.other.txt"] = "ignored",
            });

        FakePluginManager pluginManager = new([new TestPluginFromAssembly()]);
        (StreamActionsLocalizer localizer, _, _) = this.CreateLocalizer(
            pluginLocaleAssemblies: [pluginAssembly],
            pluginManagerAccessor: () => pluginManager);

        string? merged = await localizer.GetStringAsync(Guid.NewGuid(), "plugin", "ui.hello", cultureOverride: "en-US", cancellationToken: ct);
        string? extra = await localizer.GetStringAsync(Guid.NewGuid(), "plugin", "ui.extra", cultureOverride: "en-US", cancellationToken: ct);
        string? frHello = await localizer.GetStringAsync(Guid.NewGuid(), "plugin", "ui.hello", cultureOverride: "fr-FR", cancellationToken: ct);
        string? unknownCulture = await localizer.GetStringAsync(Guid.NewGuid(), "core", "ui.title", cultureOverride: "zz-ZZ-FAKE", cancellationToken: ct);

        _ = merged.Should().Be("Embedded Hello");
        _ = extra.Should().Be("Merged Extra");
        _ = frHello.Should().Be("Bonjour");
        _ = unknownCulture.Should().Be("Title");

        CultureInfo previousUi = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            _ = localizer["   "].ResourceNotFound.Should().BeTrue();
            _ = localizer["core:ui.title"].Value.Should().Be("Title");
            _ = localizer["core:ui.title", "unused"].Value.Should().Be("Title");
            _ = localizer.GetAllStrings(includeParentCultures: false).Should().NotBeEmpty();
            _ = localizer.GetAllStrings(includeParentCultures: true).Should().NotBeEmpty();
            _ = localizer.GetCatalogModules("zz-ZZ-FAKE").Should().NotBeEmpty();
        }
        finally
        {
            CultureInfo.CurrentUICulture = previousUi;
        }

        Func<Task> badKey = async () => await localizer.GetStringAsync(Guid.NewGuid(), "   ", "ui.title", cancellationToken: ct).ConfigureAwait(false);
        _ = await badKey.Should().ThrowAsync<ArgumentException>();
        Func<Task> badCulture = async () => await localizer.GetStringAsync(Guid.NewGuid(), "core", "ui.title", cultureOverride: "../etc", cancellationToken: ct).ConfigureAwait(false);
        _ = await badCulture.Should().ThrowAsync<ArgumentException>();
    }

    #endregion

    #region WorkspaceLocalizationArchiveService

    /// <summary>
    /// Verifies flat JSON import warnings/errors, ZIP directory/symlink/invalid-JSON handling, and TAR.GZ directory/non-regular/empty-stream handling.
    /// </summary>
    [Fact]
    [Trait("Member", "ImportArchiveAsync")]
    public async Task WorkspaceLocalizationArchiveServiceWhenImportingMalformedAndComplexArchivesValidatesAndReportsWarnings()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        string enDir = Path.Combine(this._localesDir, "en-US");
        _ = Directory.CreateDirectory(enDir);
        await File.WriteAllTextAsync(Path.Combine(enDir, "core.json"), """{"ui":{"title":"Title"},"commands":{"cmd":{"triggers":["!cmd"],"description":"desc"}}}""", ct);

        (StreamActionsLocalizer localizer, _, FakeKvStore kvStore) = this.CreateLocalizer();
        WorkspaceLocalizationArchiveService service = new(localizer, localizer, kvStore, kvStore);

        Func<Task> emptyWs = async () => await service.ExportArchiveAsync(Guid.Empty, "en-US", LocalizationArchiveFormat.Zip, ct).ConfigureAwait(false);
        _ = await emptyWs.Should().ThrowAsync<ArgumentException>();

        Func<Task> badFormatExport = async () => await service.ExportArchiveAsync(workspaceId, "en-US", (LocalizationArchiveFormat)99, ct).ConfigureAwait(false);
        _ = await badFormatExport.Should().ThrowAsync<ArgumentOutOfRangeException>();

        await kvStore.SetAsync(workspaceId, StreamActionsLocalizer._i18nTableName, StreamActionsLocalizer._commandsOverrideSection, "customcmd", "{bad-json", ct);
        await kvStore.SetAsync(workspaceId, StreamActionsLocalizer._i18nTableName, "custommod", "nested.key", "Hello", ct);
        byte[] exported = await service.ExportArchiveAsync(workspaceId, "en-US", LocalizationArchiveFormat.Zip, ct);
        _ = exported.Should().NotBeEmpty();

        using MemoryStream badJsonFlat = new(Encoding.UTF8.GetBytes("{invalid"));
        Func<Task> badJsonFlatAct = async () => await service.ImportFlatJsonAsync(workspaceId, badJsonFlat, ct).ConfigureAwait(false);
        _ = await badJsonFlatAct.Should().ThrowAsync<InvalidDataException>();

        using MemoryStream arrayFlat = new(Encoding.UTF8.GetBytes("[]"));
        Func<Task> arrayFlatAct = async () => await service.ImportFlatJsonAsync(workspaceId, arrayFlat, ct).ConfigureAwait(false);
        _ = await arrayFlatAct.Should().ThrowAsync<InvalidDataException>();

        using MemoryStream badStringsFlat = new(Encoding.UTF8.GetBytes("""{"strings":[]}"""));
        Func<Task> badStringsAct = async () => await service.ImportFlatJsonAsync(workspaceId, badStringsFlat, ct).ConfigureAwait(false);
        _ = await badStringsAct.Should().ThrowAsync<InvalidDataException>();

        using MemoryStream badCommandsFlat = new(Encoding.UTF8.GetBytes("""{"commands":[]}"""));
        Func<Task> badCommandsAct = async () => await service.ImportFlatJsonAsync(workspaceId, badCommandsFlat, ct).ConfigureAwait(false);
        _ = await badCommandsAct.Should().ThrowAsync<InvalidDataException>();

        const string warningFlatJson = """
            {
              "strings": {
                "nocolon": "x",
                "bad..mod:k": "x",
                "core:num": 123,
                "core:ok": "Fine"
              },
              "commands": {
                " ": ["!skip"],
                "badcmd": "not-an-array",
                "goodcmd": {"triggers": ["!good", 42, "!good"]}
              }
            }
            """;
        using MemoryStream warningFlat = new(Encoding.UTF8.GetBytes(warningFlatJson));
        LocalizationImportResult flatResult = await service.ImportFlatJsonAsync(workspaceId, warningFlat, ct);
        _ = flatResult.Warnings.Should().HaveCount(4);

        using MemoryStream badZip = new(Encoding.UTF8.GetBytes("not-a-zip"));
        Func<Task> badZipAct = async () => await service.ImportArchiveAsync(workspaceId, badZip, LocalizationArchiveFormat.Zip, ct).ConfigureAwait(false);
        _ = await badZipAct.Should().ThrowAsync<InvalidDataException>();

        using MemoryStream badFormatImport = new();
        Func<Task> badFormatImportAct = async () => await service.ImportArchiveAsync(workspaceId, badFormatImport, (LocalizationArchiveFormat)99, ct).ConfigureAwait(false);
        _ = await badFormatImportAct.Should().ThrowAsync<ArgumentOutOfRangeException>();

        using MemoryStream zipWithDirs = new();
        using (ZipArchive zip = new(zipWithDirs, ZipArchiveMode.Create, leaveOpen: true))
        {
            _ = zip.CreateEntry("locales/");
            _ = zip.CreateEntry("locales/en-US/");
            ZipArchiveEntry valid = zip.CreateEntry("locales/en-US/core.json");
            Stream entryStream = await valid.OpenAsync(ct);
            await using (entryStream.ConfigureAwait(false))
            {
                await entryStream.WriteAsync(Encoding.UTF8.GetBytes("""{"ui":{"title":"Zip Title"},"commands":"not-obj","ignored":123}"""), ct);
            }
        }

        zipWithDirs.Position = 0;
        LocalizationImportResult zipResult = await service.ImportArchiveAsync(workspaceId, zipWithDirs, LocalizationArchiveFormat.Zip, ct);
        _ = zipResult.Warnings.Should().ContainSingle();

        using MemoryStream zipWithSymlink = new();
        using (ZipArchive zip = new(zipWithSymlink, ZipArchiveMode.Create, leaveOpen: true))
        {
            ZipArchiveEntry link = zip.CreateEntry("locales/en-US/core.json");
            link.ExternalAttributes = unchecked((int)0xA1FF0000u);
        }

        zipWithSymlink.Position = 0;
        Func<Task> symlinkAct = async () => await service.ImportArchiveAsync(workspaceId, zipWithSymlink, LocalizationArchiveFormat.Zip, ct).ConfigureAwait(false);
        _ = await symlinkAct.Should().ThrowAsync<InvalidDataException>();

        using MemoryStream zipBadDir = new();
        using (ZipArchive zip = new(zipBadDir, ZipArchiveMode.Create, leaveOpen: true))
        {
            _ = zip.CreateEntry("other/");
        }

        zipBadDir.Position = 0;
        Func<Task> badDirAct = async () => await service.ImportArchiveAsync(workspaceId, zipBadDir, LocalizationArchiveFormat.Zip, ct).ConfigureAwait(false);
        _ = await badDirAct.Should().ThrowAsync<InvalidDataException>();

        using MemoryStream zipBadCultureDir = new();
        using (ZipArchive zip = new(zipBadCultureDir, ZipArchiveMode.Create, leaveOpen: true))
        {
            _ = zip.CreateEntry("locales/bad_culture/");
        }

        zipBadCultureDir.Position = 0;
        Func<Task> badCultureDirAct = async () => await service.ImportArchiveAsync(workspaceId, zipBadCultureDir, LocalizationArchiveFormat.Zip, ct).ConfigureAwait(false);
        _ = await badCultureDirAct.Should().ThrowAsync<InvalidDataException>();

        using MemoryStream zipBadJson = new();
        using (ZipArchive zip = new(zipBadJson, ZipArchiveMode.Create, leaveOpen: true))
        {
            ZipArchiveEntry badEntry = zip.CreateEntry("locales/en-US/core.json");
            Stream s = await badEntry.OpenAsync(ct);
            await using (s.ConfigureAwait(false))
            {
                await s.WriteAsync(Encoding.UTF8.GetBytes("{bad"), ct);
            }
        }

        zipBadJson.Position = 0;
        Func<Task> zipBadJsonAct = async () => await service.ImportArchiveAsync(workspaceId, zipBadJson, LocalizationArchiveFormat.Zip, ct).ConfigureAwait(false);
        _ = await zipBadJsonAct.Should().ThrowAsync<InvalidDataException>();

        using MemoryStream zipArrayRoot = new();
        using (ZipArchive zip = new(zipArrayRoot, ZipArchiveMode.Create, leaveOpen: true))
        {
            ZipArchiveEntry arrEntry = zip.CreateEntry("locales/en-US/core.json");
            Stream s = await arrEntry.OpenAsync(ct);
            await using (s.ConfigureAwait(false))
            {
                await s.WriteAsync(Encoding.UTF8.GetBytes("[]"), ct);
            }
        }

        zipArrayRoot.Position = 0;
        Func<Task> zipArrayRootAct = async () => await service.ImportArchiveAsync(workspaceId, zipArrayRoot, LocalizationArchiveFormat.Zip, ct).ConfigureAwait(false);
        _ = await zipArrayRootAct.Should().ThrowAsync<InvalidDataException>();

        using MemoryStream tarStream = new();
        using (GZipStream gz = new(tarStream, CompressionLevel.Fastest, leaveOpen: true))
        using (TarWriter writer = new(gz, TarEntryFormat.Pax, leaveOpen: true))
        {
            await writer.WriteEntryAsync(new PaxTarEntry(TarEntryType.Directory, "locales/en-US/"), ct);
            PaxTarEntry emptyFile = new(TarEntryType.RegularFile, "locales/en-US/empty.json");
            await writer.WriteEntryAsync(emptyFile, ct);
        }

        tarStream.Position = 0;
        Func<Task> emptyTarJsonAct = async () => await service.ImportArchiveAsync(workspaceId, tarStream, LocalizationArchiveFormat.TarGz, ct).ConfigureAwait(false);
        _ = await emptyTarJsonAct.Should().ThrowAsync<InvalidDataException>();
    }

    #endregion

    /// <summary>
    /// Creates an isolated <see cref="StreamActionsLocalizer"/> instance for testing.
    /// </summary>
    /// <param name="pluginLocaleAssemblies">Optional plugin assemblies to scan for embedded locale JSON files.</param>
    /// <param name="pluginManagerAccessor">Optional accessor returning a fake <see cref="IPluginManager"/>.</param>
    /// <returns>The localizer and backing in-memory stores.</returns>
    private (StreamActionsLocalizer Localizer, FakeWorkspaceStore WorkspaceStore, FakeKvStore KvStore) CreateLocalizer(
        IReadOnlyList<Assembly>? pluginLocaleAssemblies = null,
        Func<IPluginManager?>? pluginManagerAccessor = null)
    {
        ServiceCollection services = new();
        _ = services.AddHybridCache();
        ServiceProvider provider = services.BuildServiceProvider();
        this._providers.Add(provider);

        CoreLocalizationOptions options = new()
        {
            LocalesDirectory = this._localesDir,
            DefaultCulture = "en-US",
        };
        if (pluginLocaleAssemblies is not null)
        {
            foreach (Assembly assembly in pluginLocaleAssemblies)
            {
                options.PluginLocaleAssemblies.Add(assembly);
            }
        }

        FakeWorkspaceStore wsStore = new();
        FakeKvStore kvStore = new();
        StreamActionsLocalizer localizer = new(
            provider.GetRequiredService<HybridCache>(),
            Options.Create(options),
            NullLogger<StreamActionsLocalizer>.Instance,
            wsStore,
            kvStore,
            pluginManagerAccessor: pluginManagerAccessor);

        return (localizer, wsStore, kvStore);
    }

    /// <summary>
    /// Static host-bound port provider used by self-loopback SSRF tests.
    /// </summary>
    /// <param name="ports">The ports treated as bound by the current host.</param>
    private sealed class StaticPortsProvider(IReadOnlyCollection<int> ports) : IHostBoundPortsProvider
    {
        /// <inheritdoc/>
        public IReadOnlyCollection<int> GetBoundPorts() => ports;
    }

    /// <summary>
    /// Minimal in-memory <see cref="ISecretVault"/> used by HTTP redirect tests.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes secret names to lowercase invariant.")]
    private sealed class SimpleSecretVault : ISecretVault
    {
        /// <summary>
        /// Stored secret entries keyed by workspace and normalized secret name.
        /// </summary>
        private readonly ConcurrentDictionary<(Guid, string), (string Plaintext, IReadOnlyList<string> Patterns)> _entries = new();

        /// <inheritdoc/>
        public ValueTask<string?> GetSecretValueAsync(Guid workspaceId, string secretName, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._entries.TryGetValue((workspaceId, secretName.ToLowerInvariant()), out (string Plaintext, IReadOnlyList<string> Patterns) entry) ? entry.Plaintext : null);

        /// <inheritdoc/>
        public ValueTask SetSecretAsync(Guid workspaceId, string secretName, string plaintextValue, IReadOnlyCollection<string> allowedHostPatterns, DateTimeOffset? expiresAtUtc = null, CancellationToken cancellationToken = default)
        {
            this._entries[(workspaceId, secretName.ToLowerInvariant())] = (plaintextValue, [.. allowedHostPatterns.Select(HostPatternMatcher.NormalizeAndValidatePattern)]);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<bool> DeleteSecretAsync(Guid workspaceId, string secretName, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._entries.TryRemove((workspaceId, secretName.ToLowerInvariant()), out _));

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceSecretMetadata>> GetSecretsMetadataAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceSecretMetadata>>([]);

        /// <inheritdoc/>
        public ValueTask UpdateSecretPolicyAsync(Guid workspaceId, string secretName, IReadOnlyCollection<string> allowedHostPatterns, DateTimeOffset? expiresAtUtc = null, string? newPlaintextValue = null, bool broadcasterConfirmed = false, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<SecretResolutionResult> ResolveForHostAsync(Guid workspaceId, string secretName, Uri targetUri, CancellationToken cancellationToken = default) =>
            !this._entries.TryGetValue((workspaceId, secretName.ToLowerInvariant()), out (string Plaintext, IReadOnlyList<string> Patterns) entry)
                ? ValueTask.FromResult(new SecretResolutionResult(SecretResolutionStatus.NotFound))
                : !HostPatternMatcher.IsHostAllowed(entry.Patterns, targetUri.IdnHost)
                ? ValueTask.FromResult(new SecretResolutionResult(SecretResolutionStatus.HostNotAllowed, AllowedHostPatterns: entry.Patterns))
                : ValueTask.FromResult(new SecretResolutionResult(SecretResolutionStatus.Resolved, entry.Plaintext, entry.Patterns));
    }

    /// <summary>
    /// Minimal in-memory <see cref="IExternalHttpAllowlistService"/> returning configured entries.
    /// </summary>
    /// <param name="entries">The configured allowlist entries.</param>
    private sealed class SimpleAllowlistService(IReadOnlyList<ExternalHttpAllowlistEntry> entries) : IExternalHttpAllowlistService
    {
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<ExternalHttpAllowlistEntry>> GetAllAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(entries);

        /// <inheritdoc/>
        public ValueTask<ExternalHttpAllowlistEntry?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(entries.FirstOrDefault(e => e.Id == id));

        /// <inheritdoc/>
        public ValueTask<ExternalHttpAllowlistEntry?> FindMatchingEntryAsync(Guid workspaceId, Uri targetUri, string rawTargetUri, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(entries.FirstOrDefault(e => ExternalHttpAllowlistValidator.IsExactMatch(e, workspaceId, targetUri, rawTargetUri)));

        /// <inheritdoc/>
        public ValueTask<ExternalHttpAllowlistEntry> UpsertAsync(ExternalHttpAllowlistEntry entry, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(entry);

        /// <inheritdoc/>
        public ValueTask<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }

    /// <summary>
    /// Self-hosted ephemeral Kestrel server bound to <c>http://127.0.0.1:0</c>.
    /// </summary>
    private sealed class EphemeralKestrelServer : IAsyncDisposable
    {
        /// <summary>
        /// The running web application instance.
        /// </summary>
        private readonly WebApplication _app;

        /// <summary>
        /// Initializes a new instance of the <see cref="EphemeralKestrelServer"/> class.
        /// </summary>
        /// <param name="app">The running web application.</param>
        /// <param name="port">The dynamically assigned loopback port.</param>
        private EphemeralKestrelServer(WebApplication app, int port)
        {
            this._app = app;
            this.Port = port;
        }

        /// <summary>
        /// Gets the bound TCP port.
        /// </summary>
        public int Port { get; }

        /// <summary>
        /// Starts a new ephemeral Kestrel server with the specified routes.
        /// </summary>
        /// <param name="configureRoutes">Delegate registering route handlers.</param>
        /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
        /// <returns>The started server instance.</returns>
        public static async Task<EphemeralKestrelServer> StartAsync(Action<WebApplication> configureRoutes, CancellationToken cancellationToken)
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            _ = builder.WebHost.UseUrls("http://127.0.0.1:0");
            WebApplication app = builder.Build();
            configureRoutes(app);

            await app.StartAsync(cancellationToken).ConfigureAwait(false);
            IServerAddressesFeature addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!;
            Uri boundUri = new(addresses.Addresses.Single(), UriKind.Absolute);
            return new(app, boundUri.Port);
        }

        /// <inheritdoc/>
        public async ValueTask DisposeAsync()
        {
            await this._app.StopAsync().ConfigureAwait(false);
            await this._app.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Fake <see cref="Assembly"/> exposing controlled embedded locale manifest resources.
    /// </summary>
    /// <param name="resources">Mapping from manifest resource name to JSON content or <see langword="null"/> for missing stream.</param>
    private sealed class FakeLocaleAssembly(IReadOnlyDictionary<string, string?> resources) : Assembly
    {
        /// <inheritdoc/>
        public override AssemblyName GetName() => new("FakeLocalePlugin");

        /// <inheritdoc/>
        public override string[] GetManifestResourceNames() => [.. resources.Keys];

        /// <inheritdoc/>
        public override Stream? GetManifestResourceStream(string name) =>
            resources.TryGetValue(name, out string? content) && content is not null
                ? new MemoryStream(Encoding.UTF8.GetBytes(content))
                : null;
    }

    /// <summary>
    /// Minimal <see cref="IPlugin"/> registered during plugin localization loading tests.
    /// </summary>
    private sealed class TestPluginFromAssembly : IPlugin
    {
        /// <inheritdoc/>
        public string Id => "fake.locale.plugin";

        /// <inheritdoc/>
        public string Name => "Fake Locale Plugin";

        /// <inheritdoc/>
        public Version Version { get; } = new(1, 0, 0);

        /// <inheritdoc/>
        public ValueTask InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask ShutdownAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Minimal <see cref="IPluginManager"/> exposing a fixed list of plugins.
    /// </summary>
    /// <param name="plugins">The plugins exposed by the manager.</param>
    private sealed class FakePluginManager(IReadOnlyList<IPlugin> plugins) : IPluginManager
    {
        /// <inheritdoc/>
        public IReadOnlyCollection<IPlugin> Plugins => plugins;

        /// <inheritdoc/>
        public ValueTask InitializeAllAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask ShutdownAllAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public IPlugin? GetPlugin(string pluginId) => plugins.FirstOrDefault(p => string.Equals(p.Id, pluginId, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Minimal in-memory <see cref="IWorkspaceStore"/>.
    /// </summary>
    private sealed class FakeWorkspaceStore : IWorkspaceStore
    {
        /// <summary>
        /// Gets the mutable dictionary of workspaces keyed by identifier.
        /// </summary>
        public Dictionary<Guid, Workspace> Workspaces { get; } = [];

        /// <inheritdoc/>
        public ValueTask<Workspace?> GetByIdAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Workspaces.GetValueOrDefault(workspaceId));

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Workspace>> GetByOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Workspace>>([]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Workspace>> GetAllAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Workspace>>([.. this.Workspaces.Values]);

        /// <inheritdoc/>
        public ValueTask<Workspace> CreateWorkspaceAsync(Workspace workspace, WorkspacePlatform? primaryPlatform = null, CancellationToken cancellationToken = default)
        {
            this.Workspaces[workspace.Id] = workspace;
            return ValueTask.FromResult(workspace);
        }

        /// <inheritdoc/>
        public ValueTask<Workspace> UpdateWorkspaceAsync(Workspace workspace, CancellationToken cancellationToken = default)
        {
            this.Workspaces[workspace.Id] = workspace;
            return ValueTask.FromResult(workspace);
        }

        /// <inheritdoc/>
        public ValueTask<bool> DeleteWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Workspaces.Remove(workspaceId));

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspacePlatform>> GetPlatformsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspacePlatform>>([]);

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform?> GetPlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspacePlatform?>(null);

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform> UpsertPlatformAsync(WorkspacePlatform platform, string? plaintextCustomClientSecret = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(platform);

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform> SetCustomOAuthAppAsync(Guid workspaceId, string platformId, string? clientId, string? clientSecret, Uri? redirectUri = null, bool clearClientSecret = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PlatformOAuthAppCredentials?> GetCustomOAuthAppAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<PlatformOAuthAppCredentials?>(null);

        /// <inheritdoc/>
        public ValueTask<bool> RemovePlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }

    /// <summary>
    /// Minimal in-memory <see cref="IWorkspaceKeyValueStore"/> and <see cref="IWorkspaceKeyValueExplorer"/>.
    /// </summary>
    private sealed class FakeKvStore : IWorkspaceKeyValueStore, IWorkspaceKeyValueExplorer
    {
        /// <summary>
        /// Backing dictionary keyed by workspace, table, section, and variable.
        /// </summary>
        private readonly ConcurrentDictionary<(Guid, string, string, string), string> _data = new();

        /// <inheritdoc/>
        public ValueTask<string?> GetStringAsync(Guid workspaceId, string table, string section, string variable, string? defaultValue = null, CancellationToken ct = default) =>
            ValueTask.FromResult(this._data.TryGetValue((workspaceId, table, section, variable), out string? val) ? val : defaultValue);

        /// <inheritdoc/>
        public ValueTask<bool> GetBoolAsync(Guid workspaceId, string table, string section, string variable, bool defaultValue = false, CancellationToken ct = default) =>
            ValueTask.FromResult(defaultValue);

        /// <inheritdoc/>
        public ValueTask<int> GetIntAsync(Guid workspaceId, string table, string section, string variable, int defaultValue = 0, CancellationToken ct = default) =>
            ValueTask.FromResult(defaultValue);

        /// <inheritdoc/>
        public ValueTask<long> GetLongAsync(Guid workspaceId, string table, string section, string variable, long defaultValue = 0L, CancellationToken ct = default) =>
            ValueTask.FromResult(defaultValue);

        /// <inheritdoc/>
        public ValueTask<float> GetFloatAsync(Guid workspaceId, string table, string section, string variable, float defaultValue = 0f, CancellationToken ct = default) =>
            ValueTask.FromResult(defaultValue);

        /// <inheritdoc/>
        public ValueTask<double> GetDoubleAsync(Guid workspaceId, string table, string section, string variable, double defaultValue = 0d, CancellationToken ct = default) =>
            ValueTask.FromResult(defaultValue);

        /// <inheritdoc/>
        public ValueTask SetAsync<T>(Guid workspaceId, string table, string section, string variable, T value, CancellationToken ct = default)
        {
            this._data[(workspaceId, table, section, variable)] = Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<long> IncrementLongAsync(Guid workspaceId, string table, string section, string variable, long delta = 1L, CancellationToken ct = default) =>
            ValueTask.FromResult(delta);

        /// <inheritdoc/>
        public ValueTask<bool> DeleteAsync(Guid workspaceId, string table, string section, string variable, CancellationToken ct = default) =>
            ValueTask.FromResult(this._data.TryRemove((workspaceId, table, section, variable), out _));

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<string>> GetKeysAsync(Guid workspaceId, string table, string section, CancellationToken ct = default) =>
            ValueTask.FromResult<IReadOnlyList<string>>([.. this._data.Keys
                .Where(k => (k.Item1 == workspaceId) && string.Equals(k.Item2, table, StringComparison.OrdinalIgnoreCase) && string.Equals(k.Item3, section, StringComparison.OrdinalIgnoreCase))
                .Select(k => k.Item4)]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceKeyValueItem>> ListEntriesAsync(Guid workspaceId, string? tableName = null, CancellationToken cancellationToken = default)
        {
            List<WorkspaceKeyValueItem> items = [];
            foreach (KeyValuePair<(Guid, string, string, string), string> kvp in this._data)
            {
                if ((kvp.Key.Item1 == workspaceId)
                    && ((tableName is null) || string.Equals(kvp.Key.Item2, tableName, StringComparison.OrdinalIgnoreCase)))
                {
                    items.Add(new(kvp.Key.Item2, kvp.Key.Item3, kvp.Key.Item4, kvp.Value));
                }
            }

            return ValueTask.FromResult<IReadOnlyList<WorkspaceKeyValueItem>>(items);
        }
    }
}
