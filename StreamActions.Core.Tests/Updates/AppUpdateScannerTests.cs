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
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Http;
using StreamActions.Core.Security;
using StreamActions.Core.Updates;
using StreamActions.Core.Workspaces;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Text.Json;
using Xunit;

namespace StreamActions.Core.Tests.Updates;

/// <summary>
/// Unit and Kestrel integration tests for <see cref="AppUpdateScanner"/>.
/// </summary>
[SuppressMessage("Naming", "CA1707:Identifiers should not contain underscores", Justification = "xUnit test method naming convention.")]
public sealed class AppUpdateScannerTests
{
    /// <summary>
    /// Shared camelCase JSON serializer options for mock release responses.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    #region IsNewerVersion

    /// <summary>
    /// Verifies SemVer 2.0.0 precedence ordering including prerelease tags, leading <c>v</c> prefixes, and build metadata stripping.
    /// </summary>
    /// <param name="candidateTag">The remote release tag.</param>
    /// <param name="currentVersion">The running version string.</param>
    /// <param name="expectedIsNewer">Whether the candidate should be considered strictly newer.</param>
    [Theory]
    [Trait("Member", "IsNewerVersion")]
    [InlineData("1.0.0", "1.0.0-rc.1", true)]
    [InlineData("v1.0.0", "1.0.0-rc.1+abc123def", true)]
    [InlineData("1.0.0-rc.1", "1.0.0", false)]
    [InlineData("1.0.0-alpha.2", "1.0.0-alpha.1", true)]
    [InlineData("1.0.0-beta.1", "1.0.0-alpha.9", true)]
    [InlineData("1.0.0-beta.11", "1.0.0-beta.2", true)]
    [InlineData("1.0.0-alpha.beta", "1.0.0-alpha.1", true)]
    [InlineData("v1.2.0", "1.1.9+deadbeef", true)]
    [InlineData("v1.2.0+build.9", "1.2.0+build.1", false)]
    [InlineData("v1.0.0", "1.0.0", false)]
    [InlineData("0.9.0", "1.0.0", false)]
    [InlineData("not-a-semver", "1.0.0", false)]
    [InlineData("", "1.0.0", false)]
    public void IsNewerVersion_EvaluatesSemVer2Precedence(
        string candidateTag,
        string currentVersion,
        bool expectedIsNewer)
    {
        bool actual = AppUpdateScanner.IsNewerVersion(candidateTag, currentVersion);
        _ = actual.Should().Be(expectedIsNewer);
    }

    #endregion

    #region ResolveCurrentVersion

    /// <summary>
    /// Verifies that <see cref="AppUpdateScanner.ResolveCurrentVersion"/> strips build metadata and never returns a commit SHA.
    /// </summary>
    [Fact]
    [Trait("Member", "ResolveCurrentVersion")]
    public void ResolveCurrentVersion_StripsBuildMetadataAndReturnsSemVer()
    {
        string resolved = AppUpdateScanner.ResolveCurrentVersion(typeof(AppUpdateScanner).Assembly);
        _ = resolved.Should().NotBeNullOrWhiteSpace()
            .And.NotContain("+");
        _ = AppUpdateScanner.NormalizeVersionTag("v2.3.4-rc.1+0123456789abcdef").Should().Be("2.3.4-rc.1");
    }

    #endregion

    #region ValidateReleaseUrl

    /// <summary>
    /// Verifies strict prefix and origin validation for GitHub Release links.
    /// </summary>
    /// <param name="rawUrl">The candidate release URL.</param>
    /// <param name="shouldBeAccepted">Whether the URL must be accepted.</param>
    [Theory]
    [Trait("Member", "ValidateReleaseUrl")]
    [InlineData("https://github.com/StreamActions/StreamActions/releases/tag/v1.2.0", true)]
    [InlineData("https://github.com/StreamActions/StreamActions/releases/latest", true)]
    [InlineData("http://github.com/StreamActions/StreamActions/releases/tag/v1.2.0", false)]
    [InlineData("https://evil.example/StreamActions/StreamActions/releases/tag/v1.2.0", false)]
    [InlineData("https://github.com/OtherOrg/StreamActions/releases/tag/v1.2.0", false)]
    [InlineData("https://github.com/StreamActions/StreamActions/releases/../issues", false)]
    [InlineData("https://user:pass@github.com/StreamActions/StreamActions/releases/tag/v1.2.0", false)]
    [InlineData("https://github.com:8443/StreamActions/StreamActions/releases/tag/v1.2.0", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("", false)]
    [SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "Theory validates raw malformed URL strings rejected before Uri construction.")]
    [SuppressMessage("Usage", "CA2234:Pass system uri objects instead of strings", Justification = "Test explicitly exercises the string overload against malformed inputs.")]
    public void ValidateReleaseUrl_EnforcesStrictGitHubReleasesPrefix(
        string rawUrl,
        bool shouldBeAccepted)
    {
        Uri? validated = AppUpdateScanner.ValidateReleaseUrl(rawUrl);
        _ = shouldBeAccepted ? validated.Should().NotBeNull() : validated.Should().BeNull();
    }

    #endregion

    #region ScanNowAsync

    /// <summary>
    /// Verifies request headers, SemVer detection, exclusion of release body HTML, and conditional <c>If-None-Match</c> <c>304</c> reuse.
    /// </summary>
    [Fact]
    [Trait("Member", "ScanNowAsync")]
    public async Task ScanNowAsync_SupportsETag304SendsHeadersAndExcludesReleaseBody()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero));
        const string etag = "\"rel-v1.5.0\"";
        const string releaseUrl = "https://github.com/StreamActions/StreamActions/releases/tag/v1.5.0";

        int requestCount = 0;
        string? observedUserAgent = null;
        string? observedIfNoneMatch = null;
        string? observedAccept = null;

        EphemeralKestrelServer server = await EphemeralKestrelServer.StartAsync(app =>
            _ = app.MapGet("/repos/StreamActions/StreamActions/releases/latest", async context =>
            {
                requestCount++;
                observedUserAgent = context.Request.Headers.UserAgent.ToString();
                observedAccept = context.Request.Headers.Accept.ToString();
                observedIfNoneMatch = context.Request.Headers.IfNoneMatch.ToString();

                if (string.Equals(observedIfNoneMatch, etag, StringComparison.Ordinal))
                {
                    context.Response.StatusCode = StatusCodes.Status304NotModified;
                    context.Response.Headers.ETag = etag;
                    return;
                }

                context.Response.Headers.ETag = etag;
                context.Response.ContentType = "application/json";
                byte[] payload = JsonSerializer.SerializeToUtf8Bytes(new
                {
                    tag_name = "v1.5.0",
                    html_url = releaseUrl,
                    draft = false,
                    prerelease = false,
                    body = "<script>alert('xss')</script>",
                    body_html = "<div>unsafe</div>",
                }, _jsonOptions);
                await context.Response.Body.WriteAsync(payload, context.RequestAborted).ConfigureAwait(false);
            }), ct).ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            using SafeExternalHttpClient httpClient = CreateTestHttpClient(server.Port, timeProvider);
            using AppUpdateScanner scanner = new(
                httpClient,
                timeProvider,
                NullLogger<AppUpdateScanner>.Instance,
                currentVersionOverride: "1.0.0-rc.1+deadbeef",
                latestReleaseUrlOverride: "http://api.github.example/repos/StreamActions/StreamActions/releases/latest");

            AppUpdateAvailabilitySnapshot first = await scanner.ScanNowAsync(ct);

            _ = requestCount.Should().Be(1);
            _ = observedUserAgent.Should().Be("StreamActions/1.0.0-rc.1");
            _ = observedAccept.Should().Be("application/vnd.github+json");
            _ = first.CurrentVersion.Should().Be("1.0.0-rc.1");
            _ = first.LatestVersionTag.Should().Be("v1.5.0");
            _ = first.ReleaseUrl.Should().Be(new Uri(releaseUrl));
            _ = first.IsUpdateAvailable.Should().BeTrue();
            _ = first.LastError.Should().BeNull();
            _ = first.LastCheckedAtUtc.Should().Be(timeProvider.GetUtcNow());
            _ = first.ToString().Should().NotContain("<script>").And.NotContain("unsafe");

            timeProvider.Advance(TimeSpan.FromHours(6));
            AppUpdateAvailabilitySnapshot second = await scanner.ScanNowAsync(ct);

            _ = requestCount.Should().Be(2);
            _ = observedIfNoneMatch.Should().Be(etag);
            _ = second.LatestVersionTag.Should().Be("v1.5.0");
            _ = second.ReleaseUrl.Should().Be(new Uri(releaseUrl));
            _ = second.IsUpdateAvailable.Should().BeTrue();
            _ = second.LastError.Should().BeNull();
            _ = second.LastCheckedAtUtc.Should().Be(timeProvider.GetUtcNow());
        }
    }

    /// <summary>
    /// Verifies that draft and prerelease payloads are ignored.
    /// </summary>
    /// <param name="isDraft">Whether the mocked payload is a draft.</param>
    /// <param name="isPrerelease">Whether the mocked payload is a prerelease.</param>
    [Theory]
    [Trait("Member", "ScanNowAsync")]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task ScanNowAsync_IgnoresDraftAndPrereleasePayloads(bool isDraft, bool isPrerelease)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero));

        EphemeralKestrelServer server = await EphemeralKestrelServer.StartAsync(app =>
            _ = app.MapGet("/repos/StreamActions/StreamActions/releases/latest", async context =>
            {
                context.Response.ContentType = "application/json";
                byte[] payload = JsonSerializer.SerializeToUtf8Bytes(new
                {
                    tag_name = "v2.0.0-beta.1",
                    html_url = "https://github.com/StreamActions/StreamActions/releases/tag/v2.0.0-beta.1",
                    draft = isDraft,
                    prerelease = isPrerelease,
                }, _jsonOptions);
                await context.Response.Body.WriteAsync(payload, context.RequestAborted).ConfigureAwait(false);
            }), ct).ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            using SafeExternalHttpClient httpClient = CreateTestHttpClient(server.Port, timeProvider);
            using AppUpdateScanner scanner = new(
                httpClient,
                timeProvider,
                NullLogger<AppUpdateScanner>.Instance,
                currentVersionOverride: "1.0.0",
                latestReleaseUrlOverride: "http://api.github.example/repos/StreamActions/StreamActions/releases/latest");

            AppUpdateAvailabilitySnapshot snapshot = await scanner.ScanNowAsync(ct);

            _ = snapshot.IsUpdateAvailable.Should().BeFalse();
            _ = snapshot.LatestVersionTag.Should().BeNull();
            _ = snapshot.ReleaseUrl.Should().BeNull();
            _ = snapshot.LastError.Should().BeNull();
        }
    }

    /// <summary>
    /// Verifies that an invalid <c>html_url</c> outside the allowed GitHub Releases prefix is rejected.
    /// </summary>
    [Fact]
    [Trait("Member", "ScanNowAsync")]
    public async Task ScanNowAsync_RejectsInvalidReleaseUrl()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero));

        EphemeralKestrelServer server = await EphemeralKestrelServer.StartAsync(app =>
            _ = app.MapGet("/repos/StreamActions/StreamActions/releases/latest", async context =>
            {
                context.Response.ContentType = "application/json";
                byte[] payload = JsonSerializer.SerializeToUtf8Bytes(new
                {
                    tag_name = "v9.9.9",
                    html_url = "https://malicious.example/StreamActions/StreamActions/releases/tag/v9.9.9",
                    draft = false,
                    prerelease = false,
                }, _jsonOptions);
                await context.Response.Body.WriteAsync(payload, context.RequestAborted).ConfigureAwait(false);
            }), ct).ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            using SafeExternalHttpClient httpClient = CreateTestHttpClient(server.Port, timeProvider);
            using AppUpdateScanner scanner = new(
                httpClient,
                timeProvider,
                NullLogger<AppUpdateScanner>.Instance,
                currentVersionOverride: "1.0.0",
                latestReleaseUrlOverride: "http://api.github.example/repos/StreamActions/StreamActions/releases/latest");

            AppUpdateAvailabilitySnapshot snapshot = await scanner.ScanNowAsync(ct);

            _ = snapshot.IsUpdateAvailable.Should().BeFalse();
            _ = snapshot.LatestVersionTag.Should().BeNull();
            _ = snapshot.ReleaseUrl.Should().BeNull();
            _ = snapshot.LastError.Should().NotBeNullOrWhiteSpace();
        }
    }

    /// <summary>
    /// Verifies that <c>Retry-After</c> delta seconds and <c>X-RateLimit-Reset</c> pause outbound checks until the backoff deadline expires.
    /// </summary>
    [Fact]
    [Trait("Member", "ScanNowAsync")]
    public async Task ScanNowAsync_HonorsRetryAfterAndRateLimitResetBackoff()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset start = new(2026, 7, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(start);
        int requestCount = 0;

        EphemeralKestrelServer server = await EphemeralKestrelServer.StartAsync(app =>
            _ = app.MapGet("/repos/StreamActions/StreamActions/releases/latest", async context =>
            {
                requestCount++;
                if (requestCount == 1)
                {
                    context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                    context.Response.Headers.RetryAfter = "120";
                    return;
                }

                if (requestCount == 2)
                {
                    long resetEpoch = timeProvider.GetUtcNow().AddMinutes(10).ToUnixTimeSeconds();
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    context.Response.Headers["X-RateLimit-Remaining"] = "0";
                    context.Response.Headers["X-RateLimit-Reset"] = resetEpoch.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    return;
                }

                context.Response.ContentType = "application/json";
                byte[] payload = JsonSerializer.SerializeToUtf8Bytes(new
                {
                    tag_name = "v2.0.0",
                    html_url = "https://github.com/StreamActions/StreamActions/releases/tag/v2.0.0",
                    draft = false,
                    prerelease = false,
                }, _jsonOptions);
                await context.Response.Body.WriteAsync(payload, context.RequestAborted).ConfigureAwait(false);
            }), ct).ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            using SafeExternalHttpClient httpClient = CreateTestHttpClient(server.Port, timeProvider);
            using AppUpdateScanner scanner = new(
                httpClient,
                timeProvider,
                NullLogger<AppUpdateScanner>.Instance,
                currentVersionOverride: "1.0.0",
                latestReleaseUrlOverride: "http://api.github.example/repos/StreamActions/StreamActions/releases/latest");

            AppUpdateAvailabilitySnapshot rateLimited = await scanner.ScanNowAsync(ct);
            _ = requestCount.Should().Be(1);
            _ = rateLimited.NextAllowedCheckAtUtc.Should().Be(start.AddSeconds(120));

            // Still inside Retry-After window: no outbound request is issued.
            timeProvider.Advance(TimeSpan.FromSeconds(60));
            _ = await scanner.ScanNowAsync(ct);
            _ = requestCount.Should().Be(1);

            // Advance past Retry-After to trigger X-RateLimit-Reset response.
            timeProvider.Advance(TimeSpan.FromSeconds(61));
            AppUpdateAvailabilitySnapshot forbidden = await scanner.ScanNowAsync(ct);
            _ = requestCount.Should().Be(2);
            _ = forbidden.NextAllowedCheckAtUtc.Should().Be(DateTimeOffset.FromUnixTimeSeconds(timeProvider.GetUtcNow().AddMinutes(10).ToUnixTimeSeconds()));

            timeProvider.Advance(TimeSpan.FromMinutes(5));
            _ = await scanner.ScanNowAsync(ct);
            _ = requestCount.Should().Be(2);

            timeProvider.Advance(TimeSpan.FromMinutes(6));
            AppUpdateAvailabilitySnapshot recovered = await scanner.ScanNowAsync(ct);
            _ = requestCount.Should().Be(3);
            _ = recovered.IsUpdateAvailable.Should().BeTrue();
            _ = recovered.LatestVersionTag.Should().Be("v2.0.0");
            _ = recovered.NextAllowedCheckAtUtc.Should().BeNull();
            _ = recovered.LastError.Should().BeNull();
        }
    }

    /// <summary>
    /// Verifies that offline or transport failures fail silently without throwing and record a sanitized error.
    /// </summary>
    [Fact]
    [Trait("Member", "ScanNowAsync")]
    public async Task ScanNowAsync_WhenOffline_FailsSilentlyWithoutThrowing()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero));
        FailingSafeExternalHttpClient failingClient = new();

        using AppUpdateScanner scanner = new(
            failingClient,
            timeProvider,
            NullLogger<AppUpdateScanner>.Instance,
            currentVersionOverride: "1.0.0");

        Func<Task<AppUpdateAvailabilitySnapshot>> act = async () => await scanner.ScanNowAsync(ct).ConfigureAwait(false);
        AppUpdateAvailabilitySnapshot snapshot = (await act.Should().NotThrowAsync()).Which;

        _ = snapshot.IsUpdateAvailable.Should().BeFalse();
        _ = snapshot.LastCheckedAtUtc.Should().Be(timeProvider.GetUtcNow());
        _ = snapshot.LastError.Should().NotBeNullOrWhiteSpace();
    }

    /// <summary>
    /// Verifies that concurrent <see cref="AppUpdateScanner.ScanNowAsync"/> calls are serialized by the internal semaphore.
    /// </summary>
    [Fact]
    [Trait("Member", "ScanNowAsync")]
    public async Task ScanNowAsync_SerializesConcurrentInvocations()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero));
        BlockingSafeExternalHttpClient blockingClient = new();

        using AppUpdateScanner scanner = new(
            blockingClient,
            timeProvider,
            NullLogger<AppUpdateScanner>.Instance,
            currentVersionOverride: "1.0.0");

        Task<AppUpdateAvailabilitySnapshot> firstTask = scanner.ScanNowAsync(ct).AsTask();
        await blockingClient.FirstCallEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

        Task<AppUpdateAvailabilitySnapshot> secondTask = scanner.ScanNowAsync(ct).AsTask();

        // Give the second task a moment to attempt gate entry while the first request is held open.
        await Task.Delay(50, ct);
        _ = blockingClient.MaxConcurrentCalls.Should().Be(1);

        blockingClient.ReleaseFirstCall.SetResult();
        AppUpdateAvailabilitySnapshot[] results = await Task.WhenAll(firstTask, secondTask);

        _ = blockingClient.MaxConcurrentCalls.Should().Be(1);
        _ = blockingClient.TotalCalls.Should().Be(2);
        _ = results.Should().OnlyContain(static r => r.IsUpdateAvailable && r.LatestVersionTag == "v1.4.0");
    }

    /// <summary>
    /// Verifies that the periodic timer loop honors <see cref="InstanceSettings.AppUpdateAutoScanEnabled"/> and interval updates.
    /// </summary>
    [Fact]
    [Trait("Member", "StartAsync")]
    public async Task PeriodicLoop_RespectsInstanceSettingsToggleAndInterval()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero));
        StubInstanceSettingsService settingsService = new(new InstanceSettings
        {
            AppUpdateAutoScanEnabled = true,
            AppUpdateScanIntervalMinutes = 15,
        });
        CountingSafeExternalHttpClient client = new();

        using AppUpdateScanner scanner = new(
            client,
            timeProvider,
            NullLogger<AppUpdateScanner>.Instance,
            settingsService,
            currentVersionOverride: "1.0.0");

        TaskCompletionSource scanCompleted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Action handler = () => _ = scanCompleted.TrySetResult();
        scanner.ScanCompletedForTests += handler;

        await scanner.StartAsync(ct);
        try
        {
            timeProvider.Advance(TimeSpan.FromMinutes(15));
            await scanCompleted.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            _ = client.CallCount.Should().Be(1);

            settingsService.SetCurrent(new InstanceSettings
            {
                AppUpdateAutoScanEnabled = false,
                AppUpdateScanIntervalMinutes = 15,
            });
            timeProvider.Advance(TimeSpan.FromMinutes(30));
            await Task.Delay(50, ct);
            _ = client.CallCount.Should().Be(1);
        }
        finally
        {
            scanner.ScanCompletedForTests -= handler;
            await scanner.StopAsync(ct);
        }
    }

    /// <summary>
    /// Verifies that <see cref="ServiceCollectionExtensions.AddStreamActionsCore"/> registers <see cref="IAppUpdateScanner"/>
    /// as a singleton and <see cref="IHostedService"/> sharing the same instance.
    /// </summary>
    [Fact]
    [Trait("Member", "AddStreamActionsCore")]
    public void ServiceCollectionExtensions_RegistersAppUpdateScannerAsSingletonAndHostedService()
    {
        ServiceCollection services = new();
        _ = services.AddLogging();
        IConfigurationRoot configuration = new ConfigurationBuilder().Build();
        _ = services.AddStreamActionsCore(configuration);

        using ServiceProvider provider = services.BuildServiceProvider();
        IAppUpdateScanner scanner = provider.GetRequiredService<IAppUpdateScanner>();
        IEnumerable<IHostedService> hostedServices = provider.GetServices<IHostedService>();

        _ = scanner.Should().BeOfType<AppUpdateScanner>();
        _ = hostedServices.Should().Contain(s => ReferenceEquals(s, scanner));
    }

    #endregion

    /// <summary>
    /// Creates a real <see cref="SafeExternalHttpClient"/> whose DNS and endpoint are routed to a local Kestrel port.
    /// </summary>
    /// <param name="kestrelPort">The ephemeral Kestrel port.</param>
    /// <param name="timeProvider">The time provider.</param>
    /// <returns>The configured <see cref="SafeExternalHttpClient"/>.</returns>
    private static SafeExternalHttpClient CreateTestHttpClient(int kestrelPort, TimeProvider timeProvider) =>
        new(
            new SecretRedactor(),
            timeProvider,
            NullLogger<SafeExternalHttpClient>.Instance,
            secretVault: null,
            resolveHostAddressesAsync: (_, _) => ValueTask.FromResult(new[] { IPAddress.Parse("93.184.216.34") }),
            rewriteTestEndPoint: _ => new IPEndPoint(IPAddress.Loopback, kestrelPort));

    /// <summary>
    /// Stub <see cref="ISafeExternalHttpClient"/> that always throws a transport failure.
    /// </summary>
    private sealed class FailingSafeExternalHttpClient : ISafeExternalHttpClient
    {
        /// <inheritdoc/>
        public ValueTask<SafeExternalHttpResponse> SendAsync(
            SafeExternalHttpRequest request,
            CancellationToken cancellationToken = default) =>
            throw new SafeExternalHttpException(SafeExternalHttpFailureReason.DnsResolutionFailed, "Network unreachable");
    }

    /// <summary>
    /// Stub <see cref="ISafeExternalHttpClient"/> tracking concurrency to confirm semaphore serialization.
    /// </summary>
    private sealed class BlockingSafeExternalHttpClient : ISafeExternalHttpClient
    {
        /// <summary>
        /// Active concurrent request count.
        /// </summary>
        private int _inFlight;

        /// <summary>
        /// Maximum observed concurrent request count.
        /// </summary>
        private int _maxInFlight;

        /// <summary>
        /// Total completed or entered calls.
        /// </summary>
        private int _totalCalls;

        /// <summary>
        /// Gets a signal set once the first HTTP call enters <see cref="SendAsync"/>.
        /// </summary>
        public TaskCompletionSource FirstCallEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>
        /// Gets a signal releasing the first blocked HTTP call.
        /// </summary>
        public TaskCompletionSource ReleaseFirstCall { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>
        /// Gets the highest concurrent call count observed.
        /// </summary>
        public int MaxConcurrentCalls => Volatile.Read(ref this._maxInFlight);

        /// <summary>
        /// Gets the total number of calls received.
        /// </summary>
        public int TotalCalls => Volatile.Read(ref this._totalCalls);

        /// <inheritdoc/>
        public async ValueTask<SafeExternalHttpResponse> SendAsync(
            SafeExternalHttpRequest request,
            CancellationToken cancellationToken = default)
        {
            int currentInFlight = Interlocked.Increment(ref this._inFlight);
            int callIndex = Interlocked.Increment(ref this._totalCalls);

            int observedMax;
            do
            {
                observedMax = Volatile.Read(ref this._maxInFlight);
            }
            while (currentInFlight > observedMax && Interlocked.CompareExchange(ref this._maxInFlight, currentInFlight, observedMax) != observedMax);

            try
            {
                if (callIndex == 1)
                {
                    _ = this.FirstCallEntered.TrySetResult();
                    await this.ReleaseFirstCall.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
                }

                string json = "{\"tag_name\":\"v1.4.0\",\"html_url\":\"https://github.com/StreamActions/StreamActions/releases/tag/v1.4.0\",\"draft\":false,\"prerelease\":false}";
                Dictionary<string, IReadOnlyList<string>> headers = new(StringComparer.OrdinalIgnoreCase);
                return new SafeExternalHttpResponse(200, json, headers, new Uri(request.Url, UriKind.Absolute));
            }
            finally
            {
                _ = Interlocked.Decrement(ref this._inFlight);
            }
        }
    }

    /// <summary>
    /// Stub <see cref="ISafeExternalHttpClient"/> counting outbound requests and returning a valid release payload.
    /// </summary>
    private sealed class CountingSafeExternalHttpClient : ISafeExternalHttpClient
    {
        /// <summary>
        /// Number of outbound calls made.
        /// </summary>
        private int _callCount;

        /// <summary>
        /// Gets the number of outbound calls made.
        /// </summary>
        public int CallCount => Volatile.Read(ref this._callCount);

        /// <inheritdoc/>
        public ValueTask<SafeExternalHttpResponse> SendAsync(
            SafeExternalHttpRequest request,
            CancellationToken cancellationToken = default)
        {
            _ = Interlocked.Increment(ref this._callCount);
            string json = "{\"tag_name\":\"v1.1.0\",\"html_url\":\"https://github.com/StreamActions/StreamActions/releases/tag/v1.1.0\",\"draft\":false,\"prerelease\":false}";
            Dictionary<string, IReadOnlyList<string>> headers = new(StringComparer.OrdinalIgnoreCase);
            return ValueTask.FromResult(new SafeExternalHttpResponse(200, json, headers, new Uri(request.Url, UriKind.Absolute)));
        }
    }

    /// <summary>
    /// In-memory stub <see cref="IInstanceSettingsService"/> for periodic timer loop tests.
    /// </summary>
    /// <param name="initial">The initial settings instance.</param>
    private sealed class StubInstanceSettingsService(InstanceSettings initial) : IInstanceSettingsService
    {
        /// <summary>
        /// Current settings snapshot.
        /// </summary>
        private InstanceSettings _current = initial;

        /// <inheritdoc/>
        public event EventHandler<InstanceSettingsChangedEventArgs>? SettingsChanged;

        /// <summary>
        /// Replaces the active settings snapshot.
        /// </summary>
        /// <param name="next">The updated settings snapshot.</param>
        public void SetCurrent(InstanceSettings next)
        {
            Volatile.Write(ref this._current, next);
            this.SettingsChanged?.Invoke(this, new InstanceSettingsChangedEventArgs(next));
        }

        /// <inheritdoc/>
        public ValueTask<InstanceSettings> GetAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Volatile.Read(ref this._current));

        /// <inheritdoc/>
        public ValueTask UpdateAsync(InstanceSettings settings, CancellationToken cancellationToken = default)
        {
            this.SetCurrent(settings);
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// Ephemeral local Kestrel HTTP server used for offline release endpoint integration tests.
    /// </summary>
    private sealed class EphemeralKestrelServer : IAsyncDisposable
    {
        /// <summary>
        /// Running web application host.
        /// </summary>
        private readonly WebApplication _app;

        /// <summary>
        /// Initializes a new instance of the <see cref="EphemeralKestrelServer"/> class.
        /// </summary>
        /// <param name="app">The started web application.</param>
        /// <param name="port">The bound loopback port.</param>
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
        /// Builds and starts a Kestrel server on an ephemeral loopback port.
        /// </summary>
        /// <param name="configureRoutes">Callback mapping HTTP endpoints.</param>
        /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
        /// <returns>The running <see cref="EphemeralKestrelServer"/> instance.</returns>
        public static async Task<EphemeralKestrelServer> StartAsync(
            Action<WebApplication> configureRoutes,
            CancellationToken cancellationToken)
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            _ = builder.WebHost.UseUrls("http://127.0.0.1:0");
            WebApplication app = builder.Build();
            configureRoutes(app);

            await app.StartAsync(cancellationToken).ConfigureAwait(false);
            IServerAddressesFeature addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!;
            Uri boundUri = new(addresses.Addresses.Single(), UriKind.Absolute);
            return new EphemeralKestrelServer(app, boundUri.Port);
        }

        /// <inheritdoc/>
        public async ValueTask DisposeAsync()
        {
            await this._app.StopAsync().ConfigureAwait(false);
            await this._app.DisposeAsync().ConfigureAwait(false);
        }
    }
}
