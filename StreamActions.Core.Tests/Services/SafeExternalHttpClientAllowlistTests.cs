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
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Http;
using StreamActions.Core.Security;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Text.Json;
using Xunit;

namespace StreamActions.Core.Tests.Services;

/// <summary>
/// Unit tests for <see cref="ExternalHttpAllowlistValidator"/> and private-endpoint allowlist enforcement in <see cref="SafeExternalHttpClient"/>.
/// </summary>
public sealed class SafeExternalHttpClientAllowlistTests
{
    #region ValidateAndNormalize

    /// <summary>
    /// Verifies that <see cref="ExternalHttpAllowlistValidator.ValidateAndNormalize"/> normalizes default ports and canonical host names.
    /// </summary>
    [Fact]
    [Trait("Member", "ValidateAndNormalize")]
    public void ValidateAndNormalizeWhenValidWithoutExplicitPortNormalizesDefaultPort()
    {
        Guid wsId = Guid.NewGuid();
        ExternalHttpAllowlistEntry entry = new()
        {
            Label = "  Local OBS Bridge  ",
            Scheme = "HTTP",
            Authority = "OBS-Host.Local",
            AbsolutePath = "/api/v1/trigger",
            AuthorizedWorkspaceIdsJson = JsonSerializer.Serialize(new[] { wsId, wsId }),
            AllowSecrets = false,
            IsEnabled = true,
        };

        ExternalHttpAllowlistEntry normalized = ExternalHttpAllowlistValidator.ValidateAndNormalize(entry);

        _ = normalized.Label.Should().Be("Local OBS Bridge");
        _ = normalized.Scheme.Should().Be("http");
        _ = normalized.Authority.Should().Be("obs-host.local:80");
        _ = normalized.AbsolutePath.Should().Be("/api/v1/trigger");
        _ = normalized.AuthorizedWorkspaceIdsJson.Should().Be(JsonSerializer.Serialize(new[] { wsId }));
    }

    /// <summary>
    /// Verifies that <see cref="ExternalHttpAllowlistValidator.ValidateAndNormalize"/> normalizes HTTPS default port 443 and IPv6 bracketed authorities.
    /// </summary>
    [Fact]
    [Trait("Member", "ValidateAndNormalize")]
    public void ValidateAndNormalizeWhenHttpsIpv6NormalizesPort443()
    {
        ExternalHttpAllowlistEntry entry = new()
        {
            Label = "IPv6 Loopback",
            Scheme = "https",
            Authority = "[::1]",
            AbsolutePath = "/webhook",
            AuthorizedWorkspaceIdsJson = "[]",
        };

        ExternalHttpAllowlistEntry normalized = ExternalHttpAllowlistValidator.ValidateAndNormalize(entry);

        _ = normalized.Scheme.Should().Be("https");
        _ = normalized.Authority.Should().Be("[::1]:443");
    }

    /// <summary>
    /// Verifies that non-HTTP(S) schemes, wildcards, regex metacharacters, userinfo, and invalid authorities are rejected.
    /// </summary>
    /// <param name="scheme">The test scheme.</param>
    /// <param name="authority">The test authority.</param>
    /// <param name="path">The test path.</param>
    [Theory]
    [Trait("Member", "ValidateAndNormalize")]
    [InlineData("ftp", "192.168.1.10:21", "/hook")]
    [InlineData("file", "localhost:80", "/etc/passwd")]
    [InlineData("http", "192.168.1.*:8080", "/hook")]
    [InlineData("http", "192.168.1.?:8080", "/hook")]
    [InlineData("http", "user@192.168.1.10:8080", "/hook")]
    [InlineData("http", "host(1).local:8080", "/hook")]
    [InlineData("http", "host+1.local:8080", "/hook")]
    [InlineData("http", "192.168.1.10:99999", "/hook")]
    [InlineData("http", "192.168.1.10:8080", "api/no-leading-slash")]
    [InlineData("http", "192.168.1.10:8080", "/api/*")]
    [InlineData("http", "192.168.1.10:8080", "/api/test?query=1")]
    [InlineData("http", "192.168.1.10:8080", "/api/test#frag")]
    [InlineData("http", "192.168.1.10:8080", "/api/../secret")]
    [InlineData("http", "192.168.1.10:8080", "/api/%2e%2e/secret")]
    [InlineData("http", "192.168.1.10:8080", "/api/%2f/secret")]
    [InlineData("http", "192.168.1.10:8080", "/api/%5c/secret")]
    [InlineData("http", "192.168.1.10:8080", "/api\\secret")]
    public void ValidateAndNormalizeWhenInvalidInputThrowsArgumentException(string scheme, string authority, string path)
    {
        ExternalHttpAllowlistEntry entry = new()
        {
            Label = "Invalid",
            Scheme = scheme,
            Authority = authority,
            AbsolutePath = path,
            AuthorizedWorkspaceIdsJson = "[]",
        };

        Action act = () => _ = ExternalHttpAllowlistValidator.ValidateAndNormalize(entry);

        _ = act.Should().Throw<ArgumentException>();
    }

    #endregion

    #region SendAsync

    /// <summary>
    /// Verifies that an allowlisted private-IP endpoint succeeds with exact scheme, authority, and path while allowing dynamic query strings.
    /// </summary>
    [Fact]
    [Trait("Member", "SendAsync")]
    public async Task SendAsyncWhenAllowlistMatchesExactPathWithDynamicQueryAllowsPrivateIpRequest()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        string? observedQuery = null;

        EphemeralKestrelServer server = await EphemeralKestrelServer.StartAsync(
            app => _ = app.MapGet("/webhook/notify", (HttpContext ctx) =>
            {
                observedQuery = ctx.Request.QueryString.Value;
                return Results.Text("accepted");
            }),
            ct).ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            InMemoryAllowlistService allowlist = new();
            _ = await allowlist.UpsertAsync(
                new ExternalHttpAllowlistEntry
                {
                    Label = "Internal Webhook",
                    Scheme = "http",
                    Authority = $"10.20.30.40:{server.Port}",
                    AbsolutePath = "/webhook/notify",
                    AuthorizedWorkspaceIdsJson = JsonSerializer.Serialize(new[] { workspaceId }),
                    AllowSecrets = false,
                    IsEnabled = true,
                },
                ct);

            using SafeExternalHttpClient client = new(
                new SecretRedactor(),
                TimeProvider.System,
                NullLogger<SafeExternalHttpClient>.Instance,
                secretVault: null,
                resolveHostAddressesAsync: null,
                rewriteTestEndPoint: _ => new IPEndPoint(IPAddress.Loopback, server.Port),
                allowlistService: allowlist,
                hostBoundPortsProvider: EmptyHostBoundPortsProvider.Instance);

            SafeExternalHttpResponse response = await client.SendAsync(
                new SafeExternalHttpRequest($"http://10.20.30.40:{server.Port}/webhook/notify?event=sub&user=alice", WorkspaceId: workspaceId),
                ct);

            _ = response.StatusCode.Should().Be(200);
            _ = response.Body.Should().Be("accepted");
            _ = observedQuery.Should().Be("?event=sub&user=alice");
        }
    }

    /// <summary>
    /// Verifies that path-prefix mismatches, unauthorized workspaces, and raw/percent-encoded path traversal attempts are blocked.
    /// </summary>
    /// <param name="urlPathAndQuery">The path and query portion to test.</param>
    /// <param name="useAuthorizedWorkspace">Whether to use the authorized workspace ID.</param>
    [Theory]
    [Trait("Member", "SendAsync")]
    [SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "Testing raw path traversal strings before Uri normalization.")]
    [InlineData("/webhook/notify/extra", true)]
    [InlineData("/webhook/notify2", true)]
    [InlineData("/webhook/../webhook/notify", true)]
    [InlineData("/webhook/%2e/notify", true)]
    [InlineData("/webhook/%2E%2E/webhook/notify", true)]
    [InlineData("/webhook/notify%2f", true)]
    [InlineData("/webhook/notify%5c", true)]
    [InlineData("/webhook\\notify", true)]
    [InlineData("/webhook/notify", false)]
    public async Task SendAsyncWhenPathMismatchTraversalOrUnauthorizedWorkspaceThrowsBlockedIpAddress(
        string urlPathAndQuery,
        bool useAuthorizedWorkspace)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid authorizedWorkspaceId = Guid.NewGuid();
        Guid otherWorkspaceId = Guid.NewGuid();

        InMemoryAllowlistService allowlist = new();
        _ = await allowlist.UpsertAsync(
            new ExternalHttpAllowlistEntry
            {
                Label = "Strict Endpoint",
                Scheme = "http",
                Authority = "192.168.50.10:8080",
                AbsolutePath = "/webhook/notify",
                AuthorizedWorkspaceIdsJson = JsonSerializer.Serialize(new[] { authorizedWorkspaceId }),
                AllowSecrets = false,
                IsEnabled = true,
            },
            ct);

        using SafeExternalHttpClient client = new(
            new SecretRedactor(),
            TimeProvider.System,
            NullLogger<SafeExternalHttpClient>.Instance,
            secretVault: null,
            resolveHostAddressesAsync: null,
            rewriteTestEndPoint: static ep => ep,
            allowlistService: allowlist,
            hostBoundPortsProvider: EmptyHostBoundPortsProvider.Instance);

        Guid requestWorkspaceId = useAuthorizedWorkspace ? authorizedWorkspaceId : otherWorkspaceId;
        Func<Task> act = async () => _ = await client
            .SendAsync(new SafeExternalHttpRequest($"http://192.168.50.10:8080{urlPathAndQuery}", WorkspaceId: requestWorkspaceId), ct)
            .ConfigureAwait(false);

        SafeExternalHttpException ex = (await act.Should().ThrowAsync<SafeExternalHttpException>()).Which;
        _ = ex.Reason.Should().Be(SafeExternalHttpFailureReason.BlockedIpAddress);
    }

    /// <summary>
    /// Verifies that the self-loopback guard blocks requests to loopback IP + host-bound Kestrel port EVEN when allowlisted.
    /// </summary>
    [Fact]
    [Trait("Member", "SendAsync")]
    public async Task SendAsyncWhenAllowlistedLoopbackTargetsHostBoundPortAlwaysThrowsBlockedIpAddress()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        int requestCount = 0;

        EphemeralKestrelServer server = await EphemeralKestrelServer.StartAsync(
            app => _ = app.MapGet("/internal/health", () =>
            {
                _ = Interlocked.Increment(ref requestCount);
                return Results.Ok();
            }),
            ct).ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            InMemoryAllowlistService allowlist = new();
            _ = await allowlist.UpsertAsync(
                new ExternalHttpAllowlistEntry
                {
                    Label = "Loopback Same Port",
                    Scheme = "http",
                    Authority = $"127.0.0.1:{server.Port}",
                    AbsolutePath = "/internal/health",
                    AuthorizedWorkspaceIdsJson = JsonSerializer.Serialize(new[] { workspaceId }),
                    AllowSecrets = false,
                    IsEnabled = true,
                },
                ct);

            using SafeExternalHttpClient client = new(
                new SecretRedactor(),
                TimeProvider.System,
                NullLogger<SafeExternalHttpClient>.Instance,
                secretVault: null,
                resolveHostAddressesAsync: null,
                rewriteTestEndPoint: null,
                allowlistService: allowlist,
                hostBoundPortsProvider: new StubHostBoundPortsProvider([server.Port]));

            Func<Task> act = async () => _ = await client
                .SendAsync(new SafeExternalHttpRequest($"http://127.0.0.1:{server.Port}/internal/health", WorkspaceId: workspaceId), ct)
                .ConfigureAwait(false);

            SafeExternalHttpException ex = (await act.Should().ThrowAsync<SafeExternalHttpException>()).Which;
            _ = ex.Reason.Should().Be(SafeExternalHttpFailureReason.BlockedIpAddress);
            _ = requestCount.Should().Be(0);
        }
    }

    /// <summary>
    /// Verifies that DNS-resolved loopback targeting a host-bound port is also blocked even when allowlisted.
    /// </summary>
    [Fact]
    [Trait("Member", "SendAsync")]
    public async Task SendAsyncWhenAllowlistedHostnameResolvesToLoopbackOnHostBoundPortThrowsBlockedIpAddress()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        const int boundPort = 5000;

        InMemoryAllowlistService allowlist = new();
        _ = await allowlist.UpsertAsync(
            new ExternalHttpAllowlistEntry
            {
                Label = "Localhost Alias",
                Scheme = "http",
                Authority = $"local-panel.internal:{boundPort}",
                AbsolutePath = "/api/action",
                AuthorizedWorkspaceIdsJson = JsonSerializer.Serialize(new[] { workspaceId }),
                AllowSecrets = false,
                IsEnabled = true,
            },
            ct);

        using SafeExternalHttpClient client = new(
            new SecretRedactor(),
            TimeProvider.System,
            NullLogger<SafeExternalHttpClient>.Instance,
            secretVault: null,
            resolveHostAddressesAsync: (_, _) => ValueTask.FromResult(new[] { IPAddress.IPv6Loopback }),
            rewriteTestEndPoint: static ep => ep,
            allowlistService: allowlist,
            hostBoundPortsProvider: new StubHostBoundPortsProvider([boundPort]));

        Func<Task> act = async () => _ = await client
            .SendAsync(new SafeExternalHttpRequest($"http://local-panel.internal:{boundPort}/api/action", WorkspaceId: workspaceId), ct)
            .ConfigureAwait(false);

        SafeExternalHttpException ex = (await act.Should().ThrowAsync<SafeExternalHttpException>()).Which;
        _ = ex.Reason.Should().Be(SafeExternalHttpFailureReason.BlockedIpAddress);
    }

    /// <summary>
    /// Verifies that per-entry <see cref="ExternalHttpAllowlistEntry.AllowSecrets"/> enforces secret denial when false
    /// and enforces <see cref="ISecretVault"/> host pattern validation when true.
    /// </summary>
    [Fact]
    [Trait("Member", "SendAsync")]
    public async Task SendAsyncAllowSecretsPolicyEnforcesPerEntryAndVaultHostPatterns()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        string? observedToken = null;

        EphemeralKestrelServer server = await EphemeralKestrelServer.StartAsync(
            app => _ = app.MapGet("/hook", (HttpContext ctx) =>
            {
                observedToken = ctx.Request.Headers["X-Api-Key"].ToString();
                return Results.Text("ok");
            }),
            ct).ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            StubSecretVault vault = new();
            await vault.SetSecretAsync(workspaceId, "obs_token", "secret-val-123", ["10.0.0.50"], cancellationToken: ct);

            InMemoryAllowlistService allowlist = new();
            ExternalHttpAllowlistEntry entry = await allowlist.UpsertAsync(
                new ExternalHttpAllowlistEntry
                {
                    Label = "OBS Bridge",
                    Scheme = "http",
                    Authority = $"10.0.0.50:{server.Port}",
                    AbsolutePath = "/hook",
                    AuthorizedWorkspaceIdsJson = JsonSerializer.Serialize(new[] { workspaceId }),
                    AllowSecrets = false,
                    IsEnabled = true,
                },
                ct);

            using SafeExternalHttpClient client = new(
                new SecretRedactor(),
                TimeProvider.System,
                NullLogger<SafeExternalHttpClient>.Instance,
                secretVault: vault,
                resolveHostAddressesAsync: null,
                rewriteTestEndPoint: _ => new IPEndPoint(IPAddress.Loopback, server.Port),
                allowlistService: allowlist,
                hostBoundPortsProvider: EmptyHostBoundPortsProvider.Instance);

            Dictionary<string, string> secretHeaders = new(StringComparer.OrdinalIgnoreCase)
            {
                ["X-Api-Key"] = "$secret.obs_token",
            };

            // 1. AllowSecrets == false must reject even if AllowedHostPatterns allows 10.0.0.50.
            Func<Task> actDenied = async () => _ = await client
                .SendAsync(new SafeExternalHttpRequest($"http://10.0.0.50:{server.Port}/hook", Headers: secretHeaders, WorkspaceId: workspaceId), ct)
                .ConfigureAwait(false);

            SafeExternalHttpException deniedEx = (await actDenied.Should().ThrowAsync<SafeExternalHttpException>()).Which;
            _ = deniedEx.Reason.Should().Be(SafeExternalHttpFailureReason.SecretHostNotAllowed);
            _ = observedToken.Should().BeNull();

            // 2. Enable AllowSecrets == true, but restrict vault AllowedHostPatterns to another host -> must still reject!
            await vault.SetSecretAsync(workspaceId, "obs_token", "secret-val-123", ["10.0.0.99"], cancellationToken: ct);
            entry.AllowSecrets = true;
            _ = await allowlist.UpsertAsync(entry, ct);

            Func<Task> actVaultMismatch = async () => _ = await client
                .SendAsync(new SafeExternalHttpRequest($"http://10.0.0.50:{server.Port}/hook", Headers: secretHeaders, WorkspaceId: workspaceId), ct)
                .ConfigureAwait(false);

            SafeExternalHttpException vaultEx = (await actVaultMismatch.Should().ThrowAsync<SafeExternalHttpException>()).Which;
            _ = vaultEx.Reason.Should().Be(SafeExternalHttpFailureReason.SecretHostNotAllowed);

            // 3. Both AllowSecrets == true AND AllowedHostPatterns matches -> succeeds!
            await vault.SetSecretAsync(workspaceId, "obs_token", "secret-val-123", ["10.0.0.50"], cancellationToken: ct);

            SafeExternalHttpResponse response = await client.SendAsync(
                new SafeExternalHttpRequest($"http://10.0.0.50:{server.Port}/hook", Headers: secretHeaders, WorkspaceId: workspaceId),
                ct);

            _ = response.StatusCode.Should().Be(200);
            _ = observedToken.Should().Be("secret-val-123");
        }
    }

    /// <summary>
    /// Verifies that redirects from an allowlisted private endpoint to a non-allowlisted private IP are blocked.
    /// </summary>
    [Fact]
    [Trait("Member", "SendAsync")]
    public async Task SendAsyncWhenAllowlistedEndpointRedirectsToNonAllowlistedPrivateIpThrowsBlockedIpAddress()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        int secretTargetHitCount = 0;

        EphemeralKestrelServer server = await EphemeralKestrelServer.StartAsync(
            app =>
            {
                _ = app.MapGet("/start", (HttpContext ctx) =>
                {
                    int port = ctx.Connection.LocalPort;
                    return Results.Redirect($"http://192.168.1.99:{port}/internal-admin");
                });
                _ = app.MapGet("/internal-admin", () =>
                {
                    _ = Interlocked.Increment(ref secretTargetHitCount);
                    return Results.Text("should-not-reach");
                });
            },
            ct).ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            InMemoryAllowlistService allowlist = new();
            _ = await allowlist.UpsertAsync(
                new ExternalHttpAllowlistEntry
                {
                    Label = "Allowlisted Start Only",
                    Scheme = "http",
                    Authority = $"10.0.0.5:{server.Port}",
                    AbsolutePath = "/start",
                    AuthorizedWorkspaceIdsJson = JsonSerializer.Serialize(new[] { workspaceId }),
                    AllowSecrets = false,
                    IsEnabled = true,
                },
                ct);

            using SafeExternalHttpClient client = new(
                new SecretRedactor(),
                TimeProvider.System,
                NullLogger<SafeExternalHttpClient>.Instance,
                secretVault: null,
                resolveHostAddressesAsync: null,
                rewriteTestEndPoint: _ => new IPEndPoint(IPAddress.Loopback, server.Port),
                allowlistService: allowlist,
                hostBoundPortsProvider: EmptyHostBoundPortsProvider.Instance);

            Func<Task> act = async () => _ = await client
                .SendAsync(new SafeExternalHttpRequest($"http://10.0.0.5:{server.Port}/start", WorkspaceId: workspaceId), ct)
                .ConfigureAwait(false);

            SafeExternalHttpException ex = (await act.Should().ThrowAsync<SafeExternalHttpException>()).Which;
            _ = ex.Reason.Should().Be(SafeExternalHttpFailureReason.BlockedIpAddress);
            _ = secretTargetHitCount.Should().Be(0);
        }
    }

    #endregion

    /// <summary>
    /// In-memory <see cref="IExternalHttpAllowlistService"/> implementation for Core unit tests.
    /// </summary>
    private sealed class InMemoryAllowlistService : IExternalHttpAllowlistService
    {
        /// <summary>
        /// Stored entries keyed by identifier.
        /// </summary>
        private readonly ConcurrentDictionary<Guid, ExternalHttpAllowlistEntry> _entries = new();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<ExternalHttpAllowlistEntry>> GetAllAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<ExternalHttpAllowlistEntry>>([.. this._entries.Values]);

        /// <inheritdoc/>
        public ValueTask<ExternalHttpAllowlistEntry?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._entries.TryGetValue(id, out ExternalHttpAllowlistEntry? entry) ? entry : null);

        /// <inheritdoc/>
        public ValueTask<ExternalHttpAllowlistEntry> UpsertAsync(ExternalHttpAllowlistEntry entry, CancellationToken cancellationToken = default)
        {
            ExternalHttpAllowlistEntry normalized = ExternalHttpAllowlistValidator.ValidateAndNormalize(entry);
            if (normalized.Id == Guid.Empty)
            {
                normalized.Id = Guid.CreateVersion7();
            }

            this._entries[normalized.Id] = normalized;
            return ValueTask.FromResult(normalized);
        }

        /// <inheritdoc/>
        public ValueTask<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._entries.TryRemove(id, out _));

        /// <inheritdoc/>
        public ValueTask<ExternalHttpAllowlistEntry?> FindMatchingEntryAsync(
            Guid workspaceId,
            Uri targetUri,
            string rawTargetUri,
            CancellationToken cancellationToken = default)
        {
            foreach (ExternalHttpAllowlistEntry entry in this._entries.Values)
            {
                if (ExternalHttpAllowlistValidator.IsExactMatch(entry, workspaceId, targetUri, rawTargetUri))
                {
                    return ValueTask.FromResult<ExternalHttpAllowlistEntry?>(entry);
                }
            }

            return ValueTask.FromResult<ExternalHttpAllowlistEntry?>(null);
        }
    }

    /// <summary>
    /// Stub <see cref="IHostBoundPortsProvider"/> returning fixed local bound ports.
    /// </summary>
    /// <param name="ports">The bound ports to report.</param>
    private sealed class StubHostBoundPortsProvider(IReadOnlyCollection<int> ports) : IHostBoundPortsProvider
    {
        /// <inheritdoc/>
        public IReadOnlyCollection<int> GetBoundPorts() => ports;
    }

    /// <summary>
    /// Minimal in-memory <see cref="ISecretVault"/> stub for allowlist secret policy tests.
    /// </summary>
    private sealed class StubSecretVault : ISecretVault
    {
        /// <summary>
        /// Stored stub secret entries keyed by workspace and secret name.
        /// </summary>
        private readonly ConcurrentDictionary<string, (string Plaintext, IReadOnlyList<string> Patterns)> _secrets = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Formats a composite lookup key.
        /// </summary>
        /// <param name="workspaceId">The workspace identifier.</param>
        /// <param name="secretName">The secret name.</param>
        /// <returns>The composite key string.</returns>
        private static string FormatKey(Guid workspaceId, string secretName) => $"{workspaceId:N}:{secretName.Trim()}";

        /// <inheritdoc/>
        public ValueTask<string?> GetSecretValueAsync(Guid workspaceId, string secretName, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._secrets.TryGetValue(FormatKey(workspaceId, secretName), out (string Plaintext, IReadOnlyList<string> Patterns) entry) ? entry.Plaintext : null);

        /// <inheritdoc/>
        public ValueTask SetSecretAsync(
            Guid workspaceId,
            string secretName,
            string plaintextValue,
            IReadOnlyCollection<string> allowedHostPatterns,
            DateTimeOffset? expiresAtUtc = null,
            CancellationToken cancellationToken = default)
        {
            List<string> normalized = [.. allowedHostPatterns.Select(HostPatternMatcher.NormalizeAndValidatePattern)];
            this._secrets[FormatKey(workspaceId, secretName)] = (plaintextValue, normalized);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<bool> DeleteSecretAsync(Guid workspaceId, string secretName, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._secrets.TryRemove(FormatKey(workspaceId, secretName), out _));

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceSecretMetadata>> GetSecretsMetadataAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceSecretMetadata>>([]);

        /// <inheritdoc/>
        public ValueTask UpdateSecretPolicyAsync(
            Guid workspaceId,
            string secretName,
            IReadOnlyCollection<string> allowedHostPatterns,
            DateTimeOffset? expiresAtUtc = null,
            string? newPlaintextValue = null,
            bool broadcasterConfirmed = false,
            CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<SecretResolutionResult> ResolveForHostAsync(
            Guid workspaceId,
            string secretName,
            Uri targetUri,
            CancellationToken cancellationToken = default) =>
            !this._secrets.TryGetValue(FormatKey(workspaceId, secretName), out (string Plaintext, IReadOnlyList<string> Patterns) entry)
                ? ValueTask.FromResult(new SecretResolutionResult(SecretResolutionStatus.NotFound))
                : !HostPatternMatcher.IsHostAllowed(entry.Patterns, targetUri.IdnHost)
                ? ValueTask.FromResult(new SecretResolutionResult(SecretResolutionStatus.HostNotAllowed, AllowedHostPatterns: entry.Patterns))
                : ValueTask.FromResult(new SecretResolutionResult(SecretResolutionStatus.Resolved, entry.Plaintext, entry.Patterns));
    }

    /// <summary>
    /// Self-hosted ephemeral Kestrel server bound to <c>http://127.0.0.1:0</c> for offline HTTP tests.
    /// </summary>
    private sealed class EphemeralKestrelServer : IAsyncDisposable
    {
        /// <summary>
        /// The running Kestrel web application.
        /// </summary>
        private readonly WebApplication _app;

        /// <summary>
        /// Initializes a new instance of the <see cref="EphemeralKestrelServer"/> class.
        /// </summary>
        /// <param name="app">The running web application.</param>
        /// <param name="port">The bound TCP port.</param>
        private EphemeralKestrelServer(WebApplication app, int port)
        {
            this._app = app;
            this.Port = port;
        }

        /// <summary>
        /// Gets the dynamically assigned loopback port.
        /// </summary>
        public int Port { get; }

        /// <summary>
        /// Configures and starts an ephemeral Kestrel test server.
        /// </summary>
        /// <param name="configureRoutes">Delegate registering test routes.</param>
        /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
        /// <returns>A running <see cref="EphemeralKestrelServer"/>.</returns>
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
            return new(app, boundUri.Port);
        }

        /// <inheritdoc/>
        public async ValueTask DisposeAsync()
        {
            await this._app.StopAsync().ConfigureAwait(false);
            await this._app.DisposeAsync().ConfigureAwait(false);
        }
    }
}
