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

using Bunit;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Abstractions.Actions;
using StreamActions.Abstractions.Commands;
using StreamActions.Abstractions.Events;
using StreamActions.Abstractions.Localization;
using StreamActions.Abstractions.Messaging;
using StreamActions.Abstractions.Permissions;
using StreamActions.Abstractions.Platforms;
using StreamActions.Abstractions.Plugins;
using StreamActions.Abstractions.Storage;
using StreamActions.Discord.UI.Abstractions;
using StreamActions.Web.Abstractions;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace StreamActions.Discord.UI.Tests.TestDoubles;

/// <summary>
/// Records an HTTP request received by <see cref="KestrelMockServer"/>.
/// </summary>
/// <param name="Method">The HTTP method.</param>
/// <param name="PathAndQuery">The path and query string.</param>
/// <param name="Headers">Captured request headers.</param>
/// <param name="Body">The request body text.</param>
internal sealed record CapturedMockRequest(
    string Method,
    string PathAndQuery,
    IReadOnlyDictionary<string, string> Headers,
    string Body);

/// <summary>
/// Lightweight in-process Kestrel HTTP + WebSocket mock server for testing Discord REST, OAuth, Webhook,
/// Interaction, and Gateway flows without mocking <see cref="HttpMessageHandler"/> internals.
/// </summary>
internal sealed class KestrelMockServer : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly ConcurrentQueue<CapturedMockRequest> _requests = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="KestrelMockServer"/> class.
    /// </summary>
    /// <param name="app">The running Kestrel <see cref="WebApplication"/>.</param>
    /// <param name="baseUri">The bound loopback base URI.</param>
    private KestrelMockServer(WebApplication app, Uri baseUri)
    {
        this._app = app;
        this.BaseUri = baseUri;
    }

    /// <summary>
    /// Gets the bound HTTP base URI.
    /// </summary>
    public Uri BaseUri { get; }

    /// <summary>
    /// Gets the corresponding <c>ws://</c> WebSocket base URI.
    /// </summary>
    public Uri WebSocketUri => new($"ws://{this.BaseUri.Host}:{this.BaseUri.Port}/gateway");

    /// <summary>
    /// Gets all captured HTTP requests in arrival order.
    /// </summary>
    public IReadOnlyList<CapturedMockRequest> Requests => [.. this._requests];

    /// <summary>
    /// Clears all captured HTTP requests.
    /// </summary>
    public void ClearRequests()
    {
        ConcurrentQueue<CapturedMockRequest> target = this._externalRequests ?? this._requests;
        while (target.TryDequeue(out _))
        {
        }
    }

    /// <summary>
    /// Starts an ephemeral Kestrel HTTP server on <c>127.0.0.1:0</c>.
    /// </summary>
    /// <param name="handler">HTTP request handler.</param>
    /// <param name="webSocketHandler">Optional WebSocket handler for Gateway tests.</param>
    /// <returns>The started <see cref="KestrelMockServer"/>.</returns>
    public static async Task<KestrelMockServer> StartAsync(
        Func<HttpContext, Task> handler,
        Func<WebSocket, HttpContext, Task>? webSocketHandler = null)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:0");
        WebApplication app = builder.Build();
        _ = app.UseWebSockets();

        ConcurrentQueue<CapturedMockRequest> requests = new();
        app.Run(async context =>
        {
            if (context.WebSockets.IsWebSocketRequest && webSocketHandler is not null)
            {
                using WebSocket socket = await context.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
                await webSocketHandler(socket, context).ConfigureAwait(false);
                return;
            }

            string body = string.Empty;
            if (context.Request.Body.CanRead)
            {
                using StreamReader reader = new(context.Request.Body, Encoding.UTF8, leaveOpen: true);
                body = await reader.ReadToEndAsync().ConfigureAwait(false);
            }

            Dictionary<string, string> headers = new(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, Microsoft.Extensions.Primitives.StringValues> pair in context.Request.Headers)
            {
                headers[pair.Key] = pair.Value.ToString();
            }

            requests.Enqueue(new CapturedMockRequest(
                context.Request.Method,
                context.Request.Path + context.Request.QueryString,
                headers,
                body));

            context.Items["CapturedBody"] = body;
            await handler(context).ConfigureAwait(false);
        });

        await app.StartAsync().ConfigureAwait(false);
        IServerAddressesFeature? addressFeature = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>();
        string address = addressFeature?.Addresses.FirstOrDefault() ?? "http://127.0.0.1:5000";

        KestrelMockServer server = new(app, new Uri(address));
        server.CopyRequestsFrom(requests);
        return server;
    }

    private ConcurrentQueue<CapturedMockRequest>? _externalRequests;

    private void CopyRequestsFrom(ConcurrentQueue<CapturedMockRequest> queue) =>
        this._externalRequests = queue;

    /// <summary>
    /// Gets the live queue of captured HTTP requests.
    /// </summary>
    public IReadOnlyList<CapturedMockRequest> CapturedRequests =>
        this._externalRequests is not null ? [.. this._externalRequests] : [.. this._requests];

    /// <summary>
    /// Writes a JSON response to <paramref name="context"/>.
    /// </summary>
    /// <param name="context">The HTTP context.</param>
    /// <param name="statusCode">HTTP status code.</param>
    /// <param name="payload">JSON object payload.</param>
    /// <returns>A task representing the response write.</returns>
    public static Task WriteJsonAsync(HttpContext context, int statusCode, object payload)
    {
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/json";
        return context.Response.WriteAsync(JsonSerializer.Serialize(payload));
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await this._app.StopAsync().ConfigureAwait(false);
        await this._app.DisposeAsync().ConfigureAwait(false);
    }
}

/// <summary>
/// Thread-safe in-memory <see cref="IWorkspaceKeyValueStore"/> implementation for offline tests.
/// </summary>
internal sealed class InMemoryWorkspaceKeyValueStore : IWorkspaceKeyValueStore
{
    private readonly ConcurrentDictionary<(Guid WorkspaceId, string Table, string Section, string Variable), string> _store = new();

    /// <inheritdoc/>
    public ValueTask<string?> GetStringAsync(
        Guid workspaceId,
        string table,
        string section,
        string variable,
        string? defaultValue = null,
        CancellationToken ct = default) =>
        ValueTask.FromResult(
            this._store.TryGetValue((workspaceId, table, section, variable), out string? value)
                ? value
                : defaultValue);

    /// <inheritdoc/>
    public ValueTask<bool> GetBoolAsync(Guid workspaceId, string table, string section, string variable, bool defaultValue = false, CancellationToken ct = default)
    {
        string? raw = this._store.TryGetValue((workspaceId, table, section, variable), out string? v) ? v : null;
        return ValueTask.FromResult(bool.TryParse(raw, out bool parsed) ? parsed : defaultValue);
    }

    /// <inheritdoc/>
    public ValueTask<int> GetIntAsync(Guid workspaceId, string table, string section, string variable, int defaultValue = 0, CancellationToken ct = default)
    {
        string? raw = this._store.TryGetValue((workspaceId, table, section, variable), out string? v) ? v : null;
        return ValueTask.FromResult(int.TryParse(raw, CultureInfo.InvariantCulture, out int parsed) ? parsed : defaultValue);
    }

    /// <inheritdoc/>
    public ValueTask<long> GetLongAsync(Guid workspaceId, string table, string section, string variable, long defaultValue = 0L, CancellationToken ct = default)
    {
        string? raw = this._store.TryGetValue((workspaceId, table, section, variable), out string? v) ? v : null;
        return ValueTask.FromResult(long.TryParse(raw, CultureInfo.InvariantCulture, out long parsed) ? parsed : defaultValue);
    }

    /// <inheritdoc/>
    public ValueTask<float> GetFloatAsync(Guid workspaceId, string table, string section, string variable, float defaultValue = 0f, CancellationToken ct = default)
    {
        string? raw = this._store.TryGetValue((workspaceId, table, section, variable), out string? v) ? v : null;
        return ValueTask.FromResult(float.TryParse(raw, CultureInfo.InvariantCulture, out float parsed) ? parsed : defaultValue);
    }

    /// <inheritdoc/>
    public ValueTask<double> GetDoubleAsync(Guid workspaceId, string table, string section, string variable, double defaultValue = 0d, CancellationToken ct = default)
    {
        string? raw = this._store.TryGetValue((workspaceId, table, section, variable), out string? v) ? v : null;
        return ValueTask.FromResult(double.TryParse(raw, CultureInfo.InvariantCulture, out double parsed) ? parsed : defaultValue);
    }

    /// <inheritdoc/>
    public ValueTask SetAsync<T>(Guid workspaceId, string table, string section, string variable, T value, CancellationToken ct = default)
    {
        string serialized = value is IFormattable formattable
            ? formattable.ToString(null, CultureInfo.InvariantCulture)
            : value?.ToString() ?? string.Empty;
        this._store[(workspaceId, table, section, variable)] = serialized;
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public ValueTask<long> IncrementLongAsync(Guid workspaceId, string table, string section, string variable, long delta = 1L, CancellationToken ct = default)
    {
        string updated = this._store.AddOrUpdate(
            (workspaceId, table, section, variable),
            _ => delta.ToString(CultureInfo.InvariantCulture),
            (_, existing) =>
            {
                long current = long.TryParse(existing, CultureInfo.InvariantCulture, out long parsed) ? parsed : 0L;
                return (current + delta).ToString(CultureInfo.InvariantCulture);
            });

        return ValueTask.FromResult(long.Parse(updated, CultureInfo.InvariantCulture));
    }

    /// <inheritdoc/>
    public ValueTask<bool> DeleteAsync(Guid workspaceId, string table, string section, string variable, CancellationToken ct = default) =>
        ValueTask.FromResult(this._store.TryRemove((workspaceId, table, section, variable), out _));

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<string>> GetKeysAsync(Guid workspaceId, string table, string section, CancellationToken ct = default)
    {
        List<string> keys = [.. this._store.Keys
            .Where(k => k.WorkspaceId == workspaceId
                && string.Equals(k.Table, table, StringComparison.Ordinal)
                && string.Equals(k.Section, section, StringComparison.Ordinal))
            .Select(k => k.Variable)
            .OrderBy(k => k, StringComparer.Ordinal)];
        return ValueTask.FromResult<IReadOnlyList<string>>(keys);
    }
}

/// <summary>
/// Thread-safe in-memory <see cref="IWorkspacePlatformRegistry"/> implementation.
/// </summary>
internal sealed class InMemoryWorkspacePlatformRegistry : IWorkspacePlatformRegistry
{
    private readonly ConcurrentDictionary<(Guid WorkspaceId, string PlatformId), WorkspacePlatformAttachment> _attachments = new();

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<WorkspacePlatformAttachment>> GetAttachmentsForPlatformAsync(
        string platformId,
        CancellationToken cancellationToken = default)
    {
        List<WorkspacePlatformAttachment> list = [.. this._attachments.Values
            .Where(a => string.Equals(a.PlatformId, platformId, StringComparison.OrdinalIgnoreCase))];
        return ValueTask.FromResult<IReadOnlyList<WorkspacePlatformAttachment>>(list);
    }

    /// <inheritdoc/>
    public ValueTask<WorkspacePlatformAttachment?> FindWorkspaceByChannelAsync(
        string platformId,
        string platformChannelId,
        CancellationToken cancellationToken = default)
    {
        WorkspacePlatformAttachment? match = this._attachments.Values.FirstOrDefault(a =>
            string.Equals(a.PlatformId, platformId, StringComparison.OrdinalIgnoreCase)
            && string.Equals(a.PlatformChannelId, platformChannelId, StringComparison.OrdinalIgnoreCase));
        return ValueTask.FromResult(match);
    }

    /// <inheritdoc/>
    public ValueTask UpsertPlatformAttachmentAsync(
        Guid workspaceId,
        string platformId,
        PlatformRole role,
        string platformChannelId,
        IReadOnlyDictionary<string, string>? extraSettings = null,
        CancellationToken cancellationToken = default)
    {
        string keyPlatform = platformId.Trim().ToUpperInvariant();
        string storedPlatform = platformId.Trim();
        _ = this._attachments.AddOrUpdate(
            (workspaceId, keyPlatform),
            _ => new WorkspacePlatformAttachment(
                workspaceId,
                storedPlatform,
                role,
                platformChannelId,
                extraSettings is not null ? new Dictionary<string, string>(extraSettings, StringComparer.OrdinalIgnoreCase) : null),
            (_, existing) =>
            {
                Dictionary<string, string> merged = new(
                    existing.ExtraSettings ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                    StringComparer.OrdinalIgnoreCase);
                if (extraSettings is not null)
                {
                    foreach (KeyValuePair<string, string> kvp in extraSettings)
                    {
                        merged[kvp.Key] = kvp.Value;
                    }
                }

                return new WorkspacePlatformAttachment(workspaceId, storedPlatform, role, platformChannelId, merged);
            });

        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// Thread-safe in-memory <see cref="IPlatformRoleRosterSync"/> implementation.
/// </summary>
internal sealed class InMemoryPlatformRoleRosterSync : IPlatformRoleRosterSync
{
    private readonly ConcurrentDictionary<(Guid WorkspaceId, string PlatformId, string UserId), PlatformRoleRosterEntry> _entries = new();

    /// <inheritdoc/>
    public ValueTask UpsertRosterEntryAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        string? username,
        PlatformUserDesignations designations,
        CancellationToken cancellationToken = default)
    {
        string keyPlatform = platformId.Trim().ToUpperInvariant();
        string storedPlatform = platformId.Trim();
        this._entries[(workspaceId, keyPlatform, platformUserId)] = new PlatformRoleRosterEntry(
            workspaceId,
            storedPlatform,
            platformUserId,
            username,
            designations,
            DateTimeOffset.UtcNow);
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<PlatformRoleRosterEntry>> GetRosterAsync(
        Guid workspaceId,
        string platformId,
        CancellationToken cancellationToken = default)
    {
        string trimmedPlatform = platformId.Trim();
        List<PlatformRoleRosterEntry> list = [.. this._entries.Values
            .Where(e => e.WorkspaceId == workspaceId && string.Equals(e.PlatformId, trimmedPlatform, StringComparison.OrdinalIgnoreCase))];
        return ValueTask.FromResult<IReadOnlyList<PlatformRoleRosterEntry>>(list);
    }
}

/// <summary>
/// Configurable stub <see cref="IPermissionService"/> allowing fine-grained control over permission grants and quotas.
/// </summary>
internal sealed class StubPermissionService : IPermissionService
{
    private readonly ConcurrentDictionary<string, bool> _globalPermissions = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<(Guid WorkspaceId, string UserId, string PermissionKey), bool> _actorPermissions = new();

    /// <summary>
    /// Gets or sets the default evaluation result when no specific rule matches.
    /// </summary>
    public bool DefaultAllow { get; set; } = true;

    /// <summary>
    /// Gets or sets the <see cref="WorkspaceResourceQuotas"/> returned by <see cref="GetEffectiveResourceQuotasAsync"/>.
    /// </summary>
    public WorkspaceResourceQuotas Quotas { get; set; } = WorkspaceResourceQuotas.DefaultBaseline;

    /// <summary>
    /// Configures a workspace/key permission allowance regardless of user ID.
    /// </summary>
    public void SetPermission(string permissionKey, bool allowed) =>
        this._globalPermissions[permissionKey] = allowed;

    /// <summary>
    /// Configures an actor-specific permission override.
    /// </summary>
    public void SetActorPermission(Guid workspaceId, string platformUserId, string permissionKey, bool allowed) =>
        this._actorPermissions[(workspaceId, platformUserId, permissionKey)] = allowed;

    /// <inheritdoc/>
    public ValueTask<PermissionEvaluationResult> EvaluateAsync(
        Guid workspaceId,
        PlatformUserIdentity actor,
        string permissionKey,
        CancellationToken cancellationToken = default)
    {
        bool allowed = this.Resolve(workspaceId, actor, permissionKey);
        return ValueTask.FromResult(new PermissionEvaluationResult(
            IsAllowed: allowed,
            EffectiveState: allowed ? PermissionState.Allow : PermissionState.Deny,
            Reason: allowed ? "Allowed by test stub." : $"Denied '{permissionKey}' by test stub."));
    }

    /// <inheritdoc/>
    public ValueTask<bool> IsAllowedAsync(
        Guid workspaceId,
        PlatformUserIdentity actor,
        string permissionKey,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(this.Resolve(workspaceId, actor, permissionKey));

    /// <inheritdoc/>
    public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

    /// <inheritdoc/>
    public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

    /// <inheritdoc/>
    public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(
        Guid workspaceId,
        string permissionKey,
        bool viewerIsRootOrGlobalAdmin = true,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(new PermissionAuditBreakdown(
            new PermissionDescriptor(permissionKey, "Test", permissionKey, "Test"),
            IsAllowed: true,
            PermissionState.Allow,
            PermissionDeterminingTier.WorkspaceTier2,
            "Workspace Permissions (Tier 2)",
            "Allowed",
            PermissionState.Inherit,
            "Implicit Deny",
            []));

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(
        Guid workspaceId,
        bool viewerIsRootOrGlobalAdmin = true,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<IReadOnlyList<PermissionAuditBreakdown>>([]);

    /// <inheritdoc/>
    public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(
        Guid workspaceId,
        PlatformUserIdentity actor,
        string permissionKey,
        bool viewerIsRootOrGlobalAdmin = false,
        CancellationToken cancellationToken = default) =>
        this.ExplainWorkspacePermissionAsync(workspaceId, permissionKey, viewerIsRootOrGlobalAdmin, cancellationToken);

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(
        Guid workspaceId,
        PlatformUserIdentity actor,
        bool viewerIsRootOrGlobalAdmin = false,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<IReadOnlyList<PermissionAuditBreakdown>>([]);

    /// <inheritdoc/>
    public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(this.Quotas);

    private bool Resolve(Guid workspaceId, PlatformUserIdentity actor, string permissionKey) =>
        this._actorPermissions.TryGetValue((workspaceId, actor.PlatformUserId, permissionKey), out bool actorAllowed)
            ? actorAllowed
            : this._globalPermissions.TryGetValue(permissionKey, out bool globalAllowed) ? globalAllowed : this.DefaultAllow;
}

/// <summary>
/// Configurable stub <see cref="IPlatformSessionCredentialProvider"/> for Discord bot and workspace credential resolution.
/// </summary>
internal sealed class StubPlatformSessionCredentialProvider : IPlatformSessionCredentialProvider
{
    private readonly ConcurrentDictionary<(Guid WorkspaceId, string PlatformId), PlatformWorkspaceSessionCredentials> _credentials = new();

    /// <summary>
    /// Registers workspace session credentials for tests.
    /// </summary>
    public void SetCredentials(Guid workspaceId, PlatformWorkspaceSessionCredentials credentials, string platformId = "discord") =>
        this._credentials[(workspaceId, platformId)] = credentials;

    /// <summary>
    /// Registers standard Discord bot session credentials for <paramref name="workspaceId"/>.
    /// </summary>
    public void SetDiscordBotCredentials(
        Guid workspaceId,
        string guildId = "111111111111111111",
        string botToken = "bot-tok",
        string applicationId = "999000111222333444",
        Guid? scopeWorkspaceId = null,
        TokenRole resolvedRole = TokenRole.BotChat) =>
        this._credentials[(workspaceId, "discord")] = new PlatformWorkspaceSessionCredentials(
            BroadcasterId: guildId,
            BroadcasterLogin: "Guild",
            ExtraSettings: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            ScopeWorkspaceId: scopeWorkspaceId,
            ResolvedRole: resolvedRole,
            Payload: new PlatformTokenPayload(
                AccessToken: botToken,
                Scopes: ["bot"],
                PlatformUserId: applicationId,
                PlatformUsername: "TestBot",
                ClientId: applicationId),
            ClientId: applicationId,
            ClientSecret: null);

    /// <inheritdoc/>
    public ValueTask<PlatformWorkspaceSessionCredentials?> GetSessionCredentialsAsync(
        Guid workspaceId,
        string platformId,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(this._credentials.TryGetValue((workspaceId, platformId), out PlatformWorkspaceSessionCredentials? value) ? value : null);

    /// <inheritdoc/>
    public ValueTask<PlatformTokenPayload?> RefreshTokenAsync(
        Guid? scopeWorkspaceId,
        string platformId,
        TokenRole role,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<PlatformTokenPayload?>(null);
}

/// <summary>
/// Recording stub <see cref="IOutboundChatDispatcher"/>.
/// </summary>
internal sealed class RecordingOutboundChatDispatcher : IOutboundChatDispatcher
{
    private readonly ConcurrentQueue<OutboundChatMessage> _messages = new();

    /// <summary>
    /// Gets all enqueued outbound messages.
    /// </summary>
    public IReadOnlyList<OutboundChatMessage> Messages => [.. this._messages];

    /// <inheritdoc/>
    public ValueTask EnqueueAsync(OutboundChatMessage message, CancellationToken cancellationToken = default)
    {
        this._messages.Enqueue(message);
        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// Recording stub <see cref="IInboundChatMessageIngress"/>.
/// </summary>
internal sealed class RecordingInboundChatIngress : IInboundChatMessageIngress
{
    private readonly ConcurrentQueue<IChatMessage> _messages = new();

    /// <summary>
    /// Gets all ingested chat messages.
    /// </summary>
    public IReadOnlyList<IChatMessage> Messages => [.. this._messages];

    /// <inheritdoc/>
    public ValueTask ProcessInboundMessageAsync(
        IChatMessage message,
        string? currentGame = null,
        string? currentTitle = null,
        CancellationToken cancellationToken = default)
    {
        this._messages.Enqueue(message);
        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// Recording stub <see cref="IPlatformEventCoordinator"/>.
/// </summary>
internal sealed class RecordingPlatformEventCoordinator : IPlatformEventCoordinator
{
    private readonly ConcurrentQueue<NormalizedPlatformEvent> _events = new();

    /// <summary>
    /// Gets all recorded normalized platform events.
    /// </summary>
    public IReadOnlyList<NormalizedPlatformEvent> Events => [.. this._events];

    /// <inheritdoc/>
    public ValueTask<PlatformEventProcessingResult> ProcessEventAsync(
        NormalizedPlatformEvent platformEvent,
        CancellationToken cancellationToken = default)
    {
        this._events.Enqueue(platformEvent);
        return ValueTask.FromResult(new PlatformEventProcessingResult(Accepted: true));
    }
}

/// <summary>
/// Configurable stub <see cref="IPlatformEngagementBridge"/> for slash command sync and component engagement tests.
/// </summary>
internal sealed class StubPlatformEngagementBridge : IPlatformEngagementBridge
{
    /// <summary>
    /// Gets or sets the resolved viewer profile ID returned by <see cref="ResolveViewerProfileIdAsync"/>.
    /// </summary>
    public Guid? ResolvedViewerProfileId { get; set; } = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");

    /// <summary>
    /// Gets or sets the exposed custom commands returned by <see cref="GetDiscordSlashCommandsAsync"/>.
    /// </summary>
    public IReadOnlyList<PlatformSlashCommandDescriptor> Commands { get; set; } = [];

    /// <summary>
    /// Gets the recorded engagement method calls.
    /// </summary>
    public List<string> Calls { get; } = [];

    /// <inheritdoc/>
    public ValueTask<Guid?> ResolveViewerProfileIdAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(this.ResolvedViewerProfileId);

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<PlatformSlashCommandDescriptor>> GetDiscordSlashCommandsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(this.Commands);

    /// <inheritdoc/>
    public ValueTask<PlatformEngagementActionResult> JoinQueueAsync(Guid workspaceId, string platformId, string platformUserId, string displayName, Guid? queueId = null, string? note = null, PlatformUserDesignations designations = PlatformUserDesignations.None, IReadOnlyCollection<string>? discordRoleIds = null, CancellationToken cancellationToken = default)
    {
        this.Calls.Add($"JoinQueue:{platformUserId}");
        return ValueTask.FromResult(new PlatformEngagementActionResult(true, Message: "Joined queue."));
    }

    /// <inheritdoc/>
    public ValueTask<PlatformEngagementActionResult> LeaveQueueAsync(Guid workspaceId, string platformId, string platformUserId, Guid? queueId = null, CancellationToken cancellationToken = default)
    {
        this.Calls.Add($"LeaveQueue:{platformUserId}");
        return ValueTask.FromResult(new PlatformEngagementActionResult(true, Message: "Left queue."));
    }

    /// <inheritdoc/>
    public ValueTask<PlatformEngagementActionResult> EnterRaffleAsync(Guid workspaceId, string platformId, string platformUserId, string displayName, Guid? raffleId = null, int requestedEntries = 1, PlatformUserDesignations designations = PlatformUserDesignations.None, IReadOnlyCollection<string>? discordRoleIds = null, CancellationToken cancellationToken = default)
    {
        this.Calls.Add($"EnterRaffle:{platformUserId}:{raffleId}");
        return ValueTask.FromResult(new PlatformEngagementActionResult(true, Message: "Entered raffle."));
    }

    /// <inheritdoc/>
    public ValueTask<PlatformEngagementActionResult> CastPollVoteAsync(Guid workspaceId, string platformId, string platformUserId, string displayName, Guid? pollId = null, IReadOnlyList<Guid>? optionIds = null, string? input = null, PlatformUserDesignations designations = PlatformUserDesignations.None, IReadOnlyCollection<string>? discordRoleIds = null, CancellationToken cancellationToken = default)
    {
        this.Calls.Add($"CastPollVote:{platformUserId}:{pollId}");
        return ValueTask.FromResult(new PlatformEngagementActionResult(true, Message: "Vote recorded."));
    }

    /// <inheritdoc/>
    public ValueTask<PlatformEngagementActionResult> RedeemLoyaltyStoreItemAsync(Guid workspaceId, string platformId, string platformUserId, string username, string displayName, string itemSlug, string? userInput = null, string? channelId = null, string? channelName = null, PlatformUserDesignations designations = PlatformUserDesignations.None, CancellationToken cancellationToken = default)
    {
        this.Calls.Add($"Redeem:{platformUserId}:{itemSlug}");
        return ValueTask.FromResult(new PlatformEngagementActionResult(true, Message: $"Redeemed {itemSlug}."));
    }
}

/// <summary>
/// Configurable stub <see cref="IPlatformModerationEvaluator"/>.
/// </summary>
internal sealed class StubModerationEvaluator : IPlatformModerationEvaluator
{
    /// <summary>
    /// Gets or sets the evaluation predicate returning <c>(IsFlagged, Reason)</c>.
    /// </summary>
    public Func<string, (bool IsFlagged, string? Reason)> Evaluator { get; set; } =
        msg => msg.Contains("badword", StringComparison.OrdinalIgnoreCase)
            ? (true, "Blocked term detected")
            : (false, null);

    /// <inheritdoc/>
    public ValueTask<(bool IsFlagged, string? Reason)> EvaluateMessageAsync(
        Guid workspaceId,
        string platformId,
        string channelId,
        string userId,
        string username,
        string message,
        PlatformUserDesignations designations = PlatformUserDesignations.None,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(this.Evaluator(message));
}

/// <summary>
/// Configurable stub <see cref="ILoyaltyRankProvider"/>.
/// </summary>
internal sealed class StubLoyaltyRankProvider : ILoyaltyRankProvider
{
    private readonly ConcurrentDictionary<(Guid WorkspaceId, string PlatformId, string User), string> _ranks = new();

    /// <summary>
    /// Assigns a rank title for a viewer.
    /// </summary>
    public void SetRank(Guid workspaceId, string platformId, string user, string rank) =>
        this._ranks[(workspaceId, platformId, user)] = rank;

    /// <inheritdoc/>
    public ValueTask<string?> GetRankTitleAsync(
        Guid workspaceId,
        string platformId,
        string platformUserIdOrLogin,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(this._ranks.TryGetValue((workspaceId, platformId, platformUserIdOrLogin), out string? rank) ? rank : null);
}

/// <summary>
/// Configurable stub <see cref="IPlatformContentFeedProvider"/>.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="StubPlatformContentFeedProvider"/> class.
/// </remarks>
/// <param name="platformId">Platform ID (<c>twitch</c> or <c>youtube</c>).</param>
internal sealed class StubPlatformContentFeedProvider(string platformId) : IPlatformContentFeedProvider
{

    /// <inheritdoc/>
    public string PlatformId { get; } = platformId;

    /// <summary>
    /// Gets or sets the items returned by <see cref="GetLatestItemsAsync"/>.
    /// </summary>
    public IReadOnlyList<PlatformContentFeedItem> Items { get; set; } = [];

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<PlatformContentFeedItem>> GetLatestItemsAsync(Guid workspaceId, int maxResults = 5, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(this.Items);
}

/// <summary>
/// Recording stub <see cref="ICommandDispatcher"/>.
/// </summary>
internal sealed class TestCommandDispatcher : ICommandDispatcher
{
    /// <summary>
    /// Gets all dispatched command invocations.
    /// </summary>
    public List<ICommandInvocation> Invocations { get; } = [];

    /// <summary>
    /// Gets or sets the result returned by <see cref="DispatchAsync"/>.
    /// </summary>
    public CommandDispatchResult NextResult { get; set; } = CommandDispatchResult.Success("test");

    /// <inheritdoc/>
    public ValueTask<CommandDispatchResult> DispatchAsync(ICommandInvocation invocation, CancellationToken cancellationToken = default)
    {
        this.Invocations.Add(invocation);
        return ValueTask.FromResult(this.NextResult);
    }
}

/// <summary>
/// Recording in-memory <see cref="IEventBus"/> implementation.
/// </summary>
internal sealed class TestEventBus : IEventBus
{
    private readonly ConcurrentDictionary<Type, List<Delegate>> _handlers = new();
    private readonly ConcurrentQueue<object> _published = new();

    /// <summary>
    /// Gets all published events.
    /// </summary>
    public IReadOnlyList<object> PublishedEvents => [.. this._published];

    /// <inheritdoc/>
    public async ValueTask PublishAsync<TEvent>(TEvent eventData, CancellationToken cancellationToken = default) where TEvent : class
    {
        this._published.Enqueue(eventData);
        if (this._handlers.TryGetValue(typeof(TEvent), out List<Delegate>? list))
        {
            foreach (Func<TEvent, CancellationToken, ValueTask> handler in list.OfType<Func<TEvent, CancellationToken, ValueTask>>())
            {
                await handler(eventData, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc/>
    public IDisposable Subscribe<TEvent>(Func<TEvent, CancellationToken, ValueTask> handler) where TEvent : class
    {
        List<Delegate> list = this._handlers.GetOrAdd(typeof(TEvent), static _ => []);
        list.Add(handler);
        return new Subscription(() => list.Remove(handler));
    }

    private sealed class Subscription(Action onDispose) : IDisposable
    {
        private readonly Action _onDispose = onDispose;

        public void Dispose() => this._onDispose();
    }
}

/// <summary>
/// Stub <see cref="INodeTopology"/> for cluster shard tests.
/// </summary>
internal sealed class TestNodeTopology : INodeTopology
{
    /// <inheritdoc/>
    public string InstanceId { get; set; } = "node-0";

    /// <inheritdoc/>
    public NodeMode Mode { get; set; } = NodeMode.AllInOne;

    /// <inheritdoc/>
    public int ShardId { get; set; }

    /// <inheritdoc/>
    public int TotalShards { get; set; } = 1;
}

/// <summary>
/// Stub <see cref="IWorkspaceShardRouter"/> for cluster shard routing tests.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="TestWorkspaceShardRouter"/> class.
/// </remarks>
internal sealed class TestWorkspaceShardRouter(Func<Guid, bool>? ownershipPredicate = null) : IWorkspaceShardRouter
{
    private readonly Func<Guid, bool> _ownershipPredicate = ownershipPredicate ?? (_ => true);

    /// <summary>
    /// Gets or sets the fixed shard index returned by <see cref="GetShardForWorkspace"/>.
    /// </summary>
    public int FixedShard { get; set; }

    /// <inheritdoc/>
    public bool IsWorkspaceOwnedByCurrentNode(Guid workspaceId) => this._ownershipPredicate(workspaceId);

    /// <inheritdoc/>
    public int GetShardForWorkspace(Guid workspaceId) => this.FixedShard;
}

/// <summary>
/// Thread-safe shared in-memory backing store exposing per-node <see cref="IPlatformShardLeaseStore"/> views for multi-node tests.
/// </summary>
/// <param name="timeProvider">Optional time provider supplying lease timestamps.</param>
internal sealed class InMemorySharedPlatformShardLeaseStore(TimeProvider? timeProvider = null)
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly Lock _gate = new();
    private readonly List<ActiveSourceNodeInfo> _activeNodes = [];
    private readonly Dictionary<(string PlatformId, string ScopeKey, int ShardIndex), PlatformShardLease> _leases = [];

    /// <summary>
    /// Gets or sets the lease duration applied when acquiring or renewing shards.
    /// </summary>
    public TimeSpan LeaseDuration { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Replaces the active source node snapshot returned to all node-scoped store views.
    /// </summary>
    /// <param name="nodes">The active source nodes.</param>
    public void SetActiveSourceNodes(IReadOnlyList<ActiveSourceNodeInfo> nodes)
    {
        lock (this._gate)
        {
            this._activeNodes.Clear();
            this._activeNodes.AddRange(nodes);
        }
    }

    /// <summary>
    /// Creates a node-scoped <see cref="IPlatformShardLeaseStore"/> bound to <paramref name="instanceId"/>.
    /// </summary>
    /// <param name="instanceId">The source node instance identifier.</param>
    /// <returns>A node-scoped <see cref="IPlatformShardLeaseStore"/> sharing this backing store.</returns>
    public IPlatformShardLeaseStore CreateNodeStore(string instanceId) =>
        new NodeScopedLeaseStore(this, instanceId);

    /// <summary>
    /// Returns a sorted snapshot of stored leases for <paramref name="platformId"/> and <paramref name="scopeKey"/>.
    /// </summary>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="scopeKey">The shard scope key.</param>
    /// <returns>A read-only list of shard leases ordered by <see cref="PlatformShardLease.ShardIndex"/>.</returns>
    public IReadOnlyList<PlatformShardLease> GetLeases(string platformId, string scopeKey)
    {
        lock (this._gate)
        {
            return [.. this._leases.Values
                .Where(lease => string.Equals(lease.PlatformId, platformId, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(lease.ScopeKey, scopeKey, StringComparison.Ordinal))
                .OrderBy(static lease => lease.ShardIndex)];
        }
    }

    /// <summary>
    /// Node-scoped <see cref="IPlatformShardLeaseStore"/> delegating atomic transitions to <see cref="InMemorySharedPlatformShardLeaseStore"/>.
    /// </summary>
    /// <param name="parent">The shared backing store.</param>
    /// <param name="instanceId">The local source node instance identifier.</param>
    private sealed class NodeScopedLeaseStore(InMemorySharedPlatformShardLeaseStore parent, string instanceId) : IPlatformShardLeaseStore
    {
        private readonly InMemorySharedPlatformShardLeaseStore _parent = parent;
        private readonly string _instanceId = instanceId;

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<ActiveSourceNodeInfo>> GetActiveSourceNodesAsync(CancellationToken cancellationToken = default)
        {
            lock (this._parent._gate)
            {
                return ValueTask.FromResult<IReadOnlyList<ActiveSourceNodeInfo>>(
                    [.. this._parent._activeNodes.OrderBy(static node => node.InstanceId, StringComparer.Ordinal)]);
            }
        }

        /// <inheritdoc/>
        public ValueTask<bool> IsSourceLeaderAsync(CancellationToken cancellationToken = default)
        {
            lock (this._parent._gate)
            {
                string? leader = this._parent._activeNodes
                    .Where(static node => !node.IsDraining)
                    .OrderBy(static node => node.InstanceId, StringComparer.Ordinal)
                    .Select(static node => node.InstanceId)
                    .FirstOrDefault();

                return ValueTask.FromResult(string.Equals(leader, this._instanceId, StringComparison.Ordinal));
            }
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PlatformShardLease>> GetShardLeasesAsync(
            string platformId,
            string scopeKey,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._parent.GetLeases(platformId, scopeKey));

        /// <inheritdoc/>
        public ValueTask EnsureShardSlotsAsync(
            string platformId,
            string scopeKey,
            string? externalCoordinatorId,
            int desiredShardCount,
            CancellationToken cancellationToken = default)
        {
            string storedPlatform = platformId.Trim();
            string normalizedPlatform = storedPlatform.ToUpperInvariant();
            string normalizedScope = scopeKey.Trim();
            DateTimeOffset now = this._parent._timeProvider.GetUtcNow();

            lock (this._parent._gate)
            {
                for (int index = 0; index < desiredShardCount; index++)
                {
                    (string PlatformId, string ScopeKey, int ShardIndex) key = (normalizedPlatform, normalizedScope, index);
                    if (!this._parent._leases.ContainsKey(key))
                    {
                        this._parent._leases[key] = new PlatformShardLease(
                            storedPlatform,
                            normalizedScope,
                            externalCoordinatorId,
                            index,
                            OwnerInstanceId: null,
                            FencingToken: 0,
                            PlatformShardTransportKind.WebSocket,
                            ShardStatus: null,
                            IsHandingOff: false,
                            PendingOwnerInstanceId: null,
                            LeaseAcquiredAtUtc: now,
                            LeaseExpiresAtUtc: now,
                            UpdatedAtUtc: now);
                    }
                }
            }

            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<int> PruneReleasedShardSlotsAboveAsync(
            string platformId,
            string scopeKey,
            int targetShardCount,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(0);

        /// <inheritdoc/>
        public ValueTask<long?> TryAcquireShardLeaseAsync(
            string platformId,
            string scopeKey,
            int shardIndex,
            long expectedFencingToken,
            PlatformShardTransportKind transportKind,
            CancellationToken cancellationToken = default)
        {
            string normalizedPlatform = platformId.Trim().ToUpperInvariant();
            string normalizedScope = scopeKey.Trim();
            DateTimeOffset now = this._parent._timeProvider.GetUtcNow();
            DateTimeOffset expiresAt = now + this._parent.LeaseDuration;

            lock (this._parent._gate)
            {
                (string PlatformId, string ScopeKey, int ShardIndex) key = (normalizedPlatform, normalizedScope, shardIndex);
                if (!this._parent._leases.TryGetValue(key, out PlatformShardLease? existing)
                    || existing.FencingToken != expectedFencingToken)
                {
                    return ValueTask.FromResult<long?>(null);
                }

                bool acquirable = existing.OwnerInstanceId is null
                    || string.Equals(existing.OwnerInstanceId, this._instanceId, StringComparison.Ordinal)
                    || existing.LeaseExpiresAtUtc <= now
                    || existing.IsHandingOff;
                if (!acquirable)
                {
                    return ValueTask.FromResult<long?>(null);
                }

                long nextToken = expectedFencingToken + 1;
                this._parent._leases[key] = existing with
                {
                    OwnerInstanceId = this._instanceId,
                    FencingToken = nextToken,
                    TransportKind = transportKind,
                    IsHandingOff = false,
                    PendingOwnerInstanceId = null,
                    LeaseAcquiredAtUtc = now,
                    LeaseExpiresAtUtc = expiresAt,
                    UpdatedAtUtc = now,
                };

                return ValueTask.FromResult<long?>(nextToken);
            }
        }

        /// <inheritdoc/>
        public ValueTask<bool> TryRenewShardLeaseAsync(
            string platformId,
            string scopeKey,
            int shardIndex,
            long fencingToken,
            string? shardStatus = null,
            CancellationToken cancellationToken = default)
        {
            string normalizedPlatform = platformId.Trim().ToUpperInvariant();
            string normalizedScope = scopeKey.Trim();
            DateTimeOffset now = this._parent._timeProvider.GetUtcNow();
            DateTimeOffset expiresAt = now + this._parent.LeaseDuration;

            lock (this._parent._gate)
            {
                (string PlatformId, string ScopeKey, int ShardIndex) key = (normalizedPlatform, normalizedScope, shardIndex);
                if (!this._parent._leases.TryGetValue(key, out PlatformShardLease? existing)
                    || !string.Equals(existing.OwnerInstanceId, this._instanceId, StringComparison.Ordinal)
                    || existing.FencingToken != fencingToken
                    || existing.IsHandingOff)
                {
                    return ValueTask.FromResult(false);
                }

                this._parent._leases[key] = existing with
                {
                    ShardStatus = shardStatus ?? existing.ShardStatus,
                    LeaseExpiresAtUtc = expiresAt,
                    UpdatedAtUtc = now,
                };

                return ValueTask.FromResult(true);
            }
        }

        /// <inheritdoc/>
        public ValueTask<bool> MarkShardHandingOffAsync(
            string platformId,
            string scopeKey,
            int shardIndex,
            string? pendingOwnerInstanceId = null,
            CancellationToken cancellationToken = default)
        {
            string normalizedPlatform = platformId.Trim().ToUpperInvariant();
            string normalizedScope = scopeKey.Trim();
            DateTimeOffset now = this._parent._timeProvider.GetUtcNow();

            lock (this._parent._gate)
            {
                (string PlatformId, string ScopeKey, int ShardIndex) key = (normalizedPlatform, normalizedScope, shardIndex);
                if (!this._parent._leases.TryGetValue(key, out PlatformShardLease? existing)
                    || !string.Equals(existing.OwnerInstanceId, this._instanceId, StringComparison.Ordinal))
                {
                    return ValueTask.FromResult(false);
                }

                this._parent._leases[key] = existing with
                {
                    IsHandingOff = true,
                    PendingOwnerInstanceId = string.IsNullOrWhiteSpace(pendingOwnerInstanceId) ? null : pendingOwnerInstanceId.Trim(),
                    UpdatedAtUtc = now,
                };

                return ValueTask.FromResult(true);
            }
        }

        /// <inheritdoc/>
        public ValueTask ReleaseShardLeaseAsync(
            string platformId,
            string scopeKey,
            int shardIndex,
            CancellationToken cancellationToken = default)
        {
            string normalizedPlatform = platformId.Trim().ToUpperInvariant();
            string normalizedScope = scopeKey.Trim();
            DateTimeOffset now = this._parent._timeProvider.GetUtcNow();

            lock (this._parent._gate)
            {
                (string PlatformId, string ScopeKey, int ShardIndex) key = (normalizedPlatform, normalizedScope, shardIndex);
                if (this._parent._leases.TryGetValue(key, out PlatformShardLease? existing)
                    && string.Equals(existing.OwnerInstanceId, this._instanceId, StringComparison.Ordinal))
                {
                    this._parent._leases[key] = existing with
                    {
                        OwnerInstanceId = null,
                        IsHandingOff = false,
                        PendingOwnerInstanceId = null,
                        UpdatedAtUtc = now,
                    };
                }
            }

            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask ReleaseAllOwnedShardLeasesAsync(CancellationToken cancellationToken = default)
        {
            DateTimeOffset now = this._parent._timeProvider.GetUtcNow();

            lock (this._parent._gate)
            {
                foreach ((string PlatformId, string ScopeKey, int ShardIndex) key in this._parent._leases.Keys.ToArray())
                {
                    PlatformShardLease existing = this._parent._leases[key];
                    if (string.Equals(existing.OwnerInstanceId, this._instanceId, StringComparison.Ordinal))
                    {
                        this._parent._leases[key] = existing with
                        {
                            OwnerInstanceId = null,
                            IsHandingOff = false,
                            PendingOwnerInstanceId = null,
                            UpdatedAtUtc = now,
                        };
                    }
                }
            }

            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>
/// Configurable stub <see cref="IPartitionLeaseCoordinator"/> tracking active <see cref="OwnershipChanged"/> subscribers for tests.
/// </summary>
/// <param name="assignmentMode">The active shard assignment mode.</param>
/// <param name="virtualBucketCount">Total configured virtual bucket count.</param>
internal sealed class StubPartitionLeaseCoordinator(
    ShardAssignmentMode assignmentMode = ShardAssignmentMode.DynamicLease,
    int virtualBucketCount = 8) : IPartitionLeaseCoordinator
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, HashSet<int>> _ownedBucketsByRole = new(StringComparer.OrdinalIgnoreCase);
    private EventHandler<PartitionOwnershipChangedEventArgs>? _ownershipChanged;

    /// <inheritdoc/>
    public ShardAssignmentMode AssignmentMode { get; } = assignmentMode;

    /// <inheritdoc/>
    public int VirtualBucketCount { get; } = virtualBucketCount;

    /// <summary>
    /// Gets the number of active subscribers attached to <see cref="OwnershipChanged"/>.
    /// </summary>
    public int SubscriberCount
    {
        get
        {
            lock (this._gate)
            {
                return this._ownershipChanged?.GetInvocationList().Length ?? 0;
            }
        }
    }

    /// <inheritdoc/>
    public event EventHandler<PartitionOwnershipChangedEventArgs>? OwnershipChanged
    {
        add
        {
            lock (this._gate)
            {
                this._ownershipChanged += value;
            }
        }
        remove
        {
            lock (this._gate)
            {
                this._ownershipChanged -= value;
            }
        }
    }

    /// <inheritdoc/>
    public IReadOnlyCollection<int> GetOwnedBuckets(string role)
    {
        lock (this._gate)
        {
            return this._ownedBucketsByRole.TryGetValue(role, out HashSet<int>? buckets)
                ? [.. buckets.Order()]
                : [];
        }
    }

    /// <inheritdoc/>
    public bool IsBucketOwned(string role, int bucketId)
    {
        lock (this._gate)
        {
            return this._ownedBucketsByRole.TryGetValue(role, out HashSet<int>? buckets) && buckets.Contains(bucketId);
        }
    }

    /// <inheritdoc/>
    public long? GetFencingToken(string role, int bucketId) =>
        this.IsBucketOwned(role, bucketId) ? 1L : null;

    /// <inheritdoc/>
    public ValueTask TriggerRebalanceAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

    /// <summary>
    /// Updates the owned bucket set for <paramref name="role"/> and raises <see cref="OwnershipChanged"/>.
    /// </summary>
    /// <param name="role">The partition role name.</param>
    /// <param name="ownedBuckets">The updated set of owned buckets.</param>
    /// <param name="acquiredBuckets">Buckets acquired during this transition.</param>
    /// <param name="releasedBuckets">Buckets released during this transition.</param>
    public void RaiseOwnershipChanged(
        string role,
        IReadOnlyCollection<int> ownedBuckets,
        IReadOnlyCollection<int> acquiredBuckets,
        IReadOnlyCollection<int> releasedBuckets)
    {
        EventHandler<PartitionOwnershipChangedEventArgs>? handler;
        lock (this._gate)
        {
            this._ownedBucketsByRole[role] = [.. ownedBuckets];
            handler = this._ownershipChanged;
        }

        handler?.Invoke(this, new PartitionOwnershipChangedEventArgs(role, ownedBuckets, acquiredBuckets, releasedBuckets));
    }
}

/// <summary>
/// Stub <see cref="IActionExecutionContext"/> for testing all 13 Discord <see cref="IPlatformActionHandler"/>s.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="StubActionExecutionContext"/> class.
/// </remarks>
internal sealed class StubActionExecutionContext(
    Guid workspaceId,
    bool dryRun = false,
    IServiceProvider? serviceProvider = null,
    TimeProvider? timeProvider = null) : IActionExecutionContext
{
    private readonly Dictionary<string, string> _variables = new(StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public Guid ExecutionId { get; } = Guid.NewGuid();

    /// <inheritdoc/>
    public Guid WorkspaceId { get; } = workspaceId;

    /// <inheritdoc/>
    public int CallDepth { get; set; }

    /// <inheritdoc/>
    public IReadOnlyList<Guid> ActiveTaskStack { get; } = [];

    /// <inheritdoc/>
    public string PlatformId { get; set; } = "discord";

    /// <inheritdoc/>
    public string ChannelId { get; set; } = "222222222222222222";

    /// <inheritdoc/>
    public bool DryRun { get; set; } = dryRun;

    /// <inheritdoc/>
    public PlatformUserIdentity ActorIdentity { get; set; } = new(
        "discord",
        "333333333333333333",
        "actoruser",
        PlatformUserDesignations.Broadcaster);

    /// <inheritdoc/>
    public TimeProvider TimeProvider { get; } = timeProvider ?? TimeProvider.System;

    /// <inheritdoc/>
    public IServiceProvider? ServiceProvider { get; set; } = serviceProvider;

    /// <inheritdoc/>
    public IReadOnlyDictionary<string, string> Variables => this._variables;

    /// <inheritdoc/>
    public ValueTask<string> ResolveTemplateAsync(string? templateText, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(templateText))
        {
            return ValueTask.FromResult(string.Empty);
        }

        string resolved = templateText;
        foreach (KeyValuePair<string, string> pair in this._variables)
        {
            resolved = resolved.Replace($"{{{pair.Key}}}", pair.Value, StringComparison.OrdinalIgnoreCase);
        }

        return ValueTask.FromResult(resolved);
    }

    /// <inheritdoc/>
    public void SetVariable(string name, string value) => this._variables[name] = value;

    /// <inheritdoc/>
    public bool TryGetVariable(string name, out string? value) => this._variables.TryGetValue(name, out value);

    /// <inheritdoc/>
    public ValueTask<bool> EvaluateConditionAsync(ActionBlockConditionGroup? condition, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

    /// <inheritdoc/>
    public ValueTask DelayAsync(TimeSpan duration, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

    /// <inheritdoc/>
    public ValueTask SendOutboundMessageAsync(string messageTemplate, string? platformId, string? channelId, OutboundTargetScope targetScope, CommandDeliveryMode deliveryMode, string? replyToMessageId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

    /// <inheritdoc/>
    public ValueTask ExecuteIfAsync(ActionBlockConditionGroup condition, IReadOnlyList<ActionBlock> thenBlocks, IReadOnlyList<ActionBlock>? elseBlocks, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

    /// <inheritdoc/>
    public ValueTask PerformSubTaskAsync(Guid targetTaskId, IReadOnlyDictionary<string, string> arguments, string? resultVariablePrefix, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

    /// <inheritdoc/>
    public ValueTask SetProfileEnabledAsync(Guid targetProfileId, bool isEnabled, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

    /// <inheritdoc/>
    public ValueTask InvokePlatformActionAsync(string actionId, IReadOnlyDictionary<string, string> parameters, string? outputVariableName, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

    /// <inheritdoc/>
    public ValueTask InvokeScriptAsync(Guid scriptId, string? entryFunction, IReadOnlyDictionary<string, string>? arguments, string? outputVariableName, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
}

/// <summary>
/// Test <see cref="IStreamActionsLocalizer"/> returning formatted keys for deterministic localization checks.
/// </summary>
internal sealed class TestStreamActionsLocalizer : IStreamActionsLocalizer
{
    /// <inheritdoc/>
    public LocalizedString this[string name] => new(name, name, resourceNotFound: false);

    /// <inheritdoc/>
    public LocalizedString this[string name, params object[] arguments] =>
        new(name, string.Format(CultureInfo.InvariantCulture, name, arguments), resourceNotFound: false);

    /// <inheritdoc/>
    public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];

    /// <inheritdoc/>
    public ValueTask<string?> GetStringAsync(Guid workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<string?>($"{module}.{key}");

    /// <inheritdoc/>
    public ValueTask<string> GetUiStringAsync(Guid? workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult($"{module}.{key}");

    /// <inheritdoc/>
    public ValueTask<string?> GetResponseTemplateAsync(Guid workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<string?>($"{module}.{key}");

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<LocalizedCommandDefinition>> GetCommandDefinitionsAsync(Guid workspaceId, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<IReadOnlyList<LocalizedCommandDefinition>>([]);

    /// <inheritdoc/>
    public ValueTask<string?> ResolveCommandIdAsync(Guid workspaceId, string trigger, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<string?>(null);

    /// <inheritdoc/>
    public ValueTask SetWorkspaceOverrideAsync(Guid workspaceId, string module, string key, string value, CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;

    /// <inheritdoc/>
    public ValueTask<bool> RemoveWorkspaceOverrideAsync(Guid workspaceId, string module, string key, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(true);

    /// <inheritdoc/>
    public ValueTask SetWorkspaceCommandTriggersAsync(Guid workspaceId, string commandId, IReadOnlyCollection<string> triggers, CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;

    /// <inheritdoc/>
    public ValueTask InvalidateWorkspaceCacheAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<string>> GetAvailableCulturesAsync(CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<IReadOnlyList<string>>(["en-US", "de-DE"]);

    /// <inheritdoc/>
    public void ReloadCatalogs()
    {
    }
}

/// <summary>
/// Configurable stub <see cref="IDiscordManagementService"/> for bUnit component tests.
/// </summary>
internal sealed class StubDiscordManagementService : IDiscordManagementService
{
    /// <summary>
    /// Gets or sets the workspace summary returned by <see cref="GetSummaryAsync"/>.
    /// </summary>
    public DiscordWorkspaceSummary Summary { get; set; } = new(
        IsConnected: true,
        ActiveRole: PlatformRole.Primary,
        GuildId: "111111111111111111",
        GuildName: "StreamActions Guild",
        BotConnected: true,
        IsCustomBot: false,
        CachedMessageCount: 5,
        RoleMappings: new DiscordRoleMappingConfig([]),
        SlashCommands: [],
        RolePanels: [],
        Moderation: new DiscordModerationConfig(),
        WelcomeLeave: new DiscordWelcomeLeaveConfig(),
        StickyMessages: [],
        AuditLog: new DiscordAuditLogConfig(),
        RoleSync: new DiscordRoleSyncConfig(),
        LiveAnnouncement: new DiscordLiveAnnouncementConfig(),
        ContentFeed: new DiscordContentFeedConfig(),
        ChatRelay: new DiscordChatRelayConfig());

    /// <summary>
    /// Gets the list of recorded management actions performed via UI interactions.
    /// </summary>
    public List<string> Actions { get; } = [];

    /// <inheritdoc/>
    public ValueTask<DiscordWorkspaceSummary> GetSummaryAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(this.Summary);

    /// <inheritdoc/>
    public ValueTask<DiscordGuildOnboardingResult> BindGuildAsync(Guid workspaceId, PlatformRole role, string guildId, string? guildName = null, CancellationToken cancellationToken = default)
    {
        this.Actions.Add($"BindGuild:{role}:{guildId}");
        this.Summary = this.Summary with { GuildId = guildId, GuildName = guildName, ActiveRole = role };
        WorkspacePlatformAttachment attachment = new(workspaceId, "discord", role, guildId);
        return ValueTask.FromResult(new DiscordGuildOnboardingResult(true, Attachment: attachment));
    }

    /// <inheritdoc/>
    public ValueTask SaveRoleMappingsAsync(Guid workspaceId, DiscordRoleMappingConfig config, CancellationToken cancellationToken = default)
    {
        this.Actions.Add("SaveRoleMappings");
        this.Summary = this.Summary with { RoleMappings = config };
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<Discord.Interactions.DiscordApplicationCommand>> SaveAndSyncSlashCommandsAsync(Guid workspaceId, IReadOnlyList<DiscordSlashCommandDefinition> commands, CancellationToken cancellationToken = default)
    {
        this.Actions.Add($"SyncCommands:{commands.Count}");
        this.Summary = this.Summary with { SlashCommands = commands };
        return ValueTask.FromResult<IReadOnlyList<Discord.Interactions.DiscordApplicationCommand>>([]);
    }

    /// <inheritdoc/>
    public ValueTask<DiscordRolePanelConfig> SaveAndPublishRolePanelAsync(Guid workspaceId, DiscordRolePanelConfig panel, CancellationToken cancellationToken = default)
    {
        this.Actions.Add($"PublishPanel:{panel.PanelId}");
        DiscordRolePanelConfig updated = panel with { MessageId = "999999999999999999" };
        this.Summary = this.Summary with { RolePanels = [.. this.Summary.RolePanels.Where(p => p.PanelId != panel.PanelId), updated] };
        return ValueTask.FromResult(updated);
    }

    /// <inheritdoc/>
    public ValueTask SaveCommunitySettingsAsync(Guid workspaceId, DiscordModerationConfig moderation, DiscordWelcomeLeaveConfig welcomeLeave, IReadOnlyList<DiscordStickyMessageConfig> stickyMessages, DiscordAuditLogConfig auditLog, CancellationToken cancellationToken = default)
    {
        this.Actions.Add("SaveCommunity");
        this.Summary = this.Summary with { Moderation = moderation, WelcomeLeave = welcomeLeave, StickyMessages = stickyMessages, AuditLog = auditLog };
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public ValueTask SaveAddonSettingsAsync(Guid workspaceId, DiscordRoleSyncConfig roleSync, DiscordLiveAnnouncementConfig liveAnnouncement, DiscordContentFeedConfig contentFeed, DiscordChatRelayConfig chatRelay, CancellationToken cancellationToken = default)
    {
        this.Actions.Add("SaveAddon");
        this.Summary = this.Summary with { RoleSync = roleSync, LiveAnnouncement = liveAnnouncement, ContentFeed = contentFeed, ChatRelay = chatRelay };
        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// Configurable stub <see cref="IPanelWorkspaceContext"/> for bUnit Razor tests.
/// </summary>
internal sealed class StubPanelWorkspaceContext : IPanelWorkspaceContext
{
    /// <inheritdoc/>
    public Guid? ActiveWorkspaceId { get; set; } = Guid.Parse("11111111-1111-1111-1111-111111111111");

    /// <inheritdoc/>
    public string? ActiveWorkspaceName { get; set; } = "Test Workspace";

    /// <inheritdoc/>
    public string? ActiveWorkspaceSlug { get; set; } = "test-workspace";

    /// <inheritdoc/>
    public string? PrimaryPlatformId { get; set; } = "discord";

    /// <summary>
    /// Gets or sets the set of allowed permissions returned by <see cref="IsPermissionAllowedAsync"/>.
    /// </summary>
    public HashSet<string> AllowedPermissions { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Gets or sets whether permissions not explicitly added are allowed by default.
    /// </summary>
    public bool DefaultAllow { get; set; } = true;

    /// <inheritdoc/>
    public event EventHandler? WorkspaceChanged;

    /// <inheritdoc/>
    public ValueTask InitializeAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

    /// <inheritdoc/>
    public ValueTask<bool> IsPermissionAllowedAsync(string permissionKey, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(this.AllowedPermissions.Contains(permissionKey) || this.DefaultAllow);

    /// <summary>
    /// Raises <see cref="WorkspaceChanged"/> for testing reactive UI refresh.
    /// </summary>
    public void RaiseWorkspaceChanged() => this.WorkspaceChanged?.Invoke(this, EventArgs.Empty);
}

/// <summary>
/// Configurable bUnit test context pre-wired with Discord plugin UI services and <c>de-DE</c> localization support.
/// </summary>
internal sealed class DiscordBunitHarness : BunitContext
{
    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordBunitHarness"/> class.
    /// </summary>
    public DiscordBunitHarness(
        StubDiscordManagementService? management = null,
        StubPermissionService? permissions = null,
        StubPanelWorkspaceContext? workspaceContext = null)
    {
        this.Management = management ?? new StubDiscordManagementService();
        this.Permissions = permissions ?? new StubPermissionService();
        this.WorkspaceContext = workspaceContext ?? new StubPanelWorkspaceContext();
        this.Localizer = new TestStreamActionsLocalizer();

        _ = this.Services.AddSingleton<IDiscordManagementService>(this.Management);
        _ = this.Services.AddSingleton<IPermissionService>(this.Permissions);
        _ = this.Services.AddSingleton<IPanelWorkspaceContext>(this.WorkspaceContext);
        _ = this.Services.AddSingleton<IStreamActionsLocalizer>(this.Localizer);
        _ = this.Services.AddSingleton<TimeProvider>(new FakeTimeProvider(new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero)));
    }

    /// <summary>
    /// Gets the management service stub.
    /// </summary>
    public StubDiscordManagementService Management { get; }

    /// <summary>
    /// Gets the permission service stub.
    /// </summary>
    public StubPermissionService Permissions { get; }

    /// <summary>
    /// Gets the panel workspace context stub.
    /// </summary>
    public StubPanelWorkspaceContext WorkspaceContext { get; }

    /// <summary>
    /// Gets the localizer stub.
    /// </summary>
    public TestStreamActionsLocalizer Localizer { get; }
}
