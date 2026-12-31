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
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using StreamActions.Abstractions.Actions;
using StreamActions.Abstractions.Commands;
using StreamActions.Abstractions.Events;
using StreamActions.Abstractions.Messaging;
using StreamActions.Abstractions.Permissions;
using StreamActions.Abstractions.Platforms;
using StreamActions.Abstractions.Plugins;
using StreamActions.Abstractions.Storage;
using StreamActions.Abstractions.Templates;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace StreamActions.YouTube.UI.Tests.TestDoubles;

/// <summary>
/// Ephemeral Kestrel minimal HTTP server used to mock YouTube Data API v3 and Google OAuth endpoints in tests.
/// </summary>
internal sealed class KestrelMockServer : IAsyncDisposable
{
    private readonly WebApplication _app;

    private KestrelMockServer(WebApplication app, Uri baseUri)
    {
        this._app = app;
        this.BaseUri = baseUri;
    }

    public Uri BaseUri { get; }

    public List<RecordedHttpRequest> Requests { get; } = [];

    public static async Task<KestrelMockServer> StartAsync(
        Func<HttpContext, KestrelMockServer, Task> handler,
        CancellationToken cancellationToken = default)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:0");
        WebApplication app = builder.Build();
        KestrelMockServer? holder = null;

        app.Run(async context =>
        {
            if (holder is not null)
            {
                string body = string.Empty;
                if (context.Request.ContentLength is > 0 || context.Request.Method is "POST" or "PUT" or "PATCH")
                {
                    using StreamReader reader = new(context.Request.Body, leaveOpen: true);
                    body = await reader.ReadToEndAsync(context.RequestAborted).ConfigureAwait(false);
                }

                holder.Requests.Add(new RecordedHttpRequest(
                    context.Request.Method,
                    context.Request.Path.Value ?? "/",
                    context.Request.QueryString.Value ?? string.Empty,
                    context.Request.Headers.Authorization.ToString(),
                    body));

                await handler(context, holder).ConfigureAwait(false);
            }
        });

        await app.StartAsync(cancellationToken).ConfigureAwait(false);
        IServerAddressesFeature addresses = app.Services
            .GetRequiredService<IServer>()
            .Features
            .Get<IServerAddressesFeature>()!;
        Uri baseUri = new(addresses.Addresses.First().TrimEnd('/') + "/");
        holder = new KestrelMockServer(app, baseUri);
        return holder;
    }

    public async ValueTask DisposeAsync()
    {
        await this._app.StopAsync().ConfigureAwait(false);
        await this._app.DisposeAsync().ConfigureAwait(false);
    }
}

internal sealed record RecordedHttpRequest(
    string Method,
    string Path,
    string QueryString,
    string AuthorizationHeader,
    string Body);

/// <summary>
/// In-memory <see cref="IWorkspaceKeyValueStore"/> test double.
/// </summary>
internal sealed class InMemoryWorkspaceKeyValueStore : IWorkspaceKeyValueStore
{
    private readonly ConcurrentDictionary<(Guid WorkspaceId, string Table, string Section, string Variable), string> _entries = new();

    public ValueTask<string?> GetStringAsync(Guid workspaceId, string table, string section, string variable, string? defaultValue = null, CancellationToken ct = default) =>
        ValueTask.FromResult(this._entries.TryGetValue((workspaceId, table, section, variable), out string? val) ? val : defaultValue);

    public ValueTask<bool> GetBoolAsync(Guid workspaceId, string table, string section, string variable, bool defaultValue = false, CancellationToken ct = default) =>
        ValueTask.FromResult(this._entries.TryGetValue((workspaceId, table, section, variable), out string? raw)
            && bool.TryParse(raw, out bool parsed)
            ? parsed
            : defaultValue);

    public ValueTask<int> GetIntAsync(Guid workspaceId, string table, string section, string variable, int defaultValue = 0, CancellationToken ct = default) =>
        ValueTask.FromResult(this._entries.TryGetValue((workspaceId, table, section, variable), out string? raw)
            && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
            ? parsed
            : defaultValue);

    public ValueTask<long> GetLongAsync(Guid workspaceId, string table, string section, string variable, long defaultValue = 0L, CancellationToken ct = default) =>
        ValueTask.FromResult(this._entries.TryGetValue((workspaceId, table, section, variable), out string? raw)
            && long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed)
            ? parsed
            : defaultValue);

    public ValueTask<float> GetFloatAsync(Guid workspaceId, string table, string section, string variable, float defaultValue = 0f, CancellationToken ct = default) =>
        ValueTask.FromResult(this._entries.TryGetValue((workspaceId, table, section, variable), out string? raw)
            && float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed)
            ? parsed
            : defaultValue);

    public ValueTask<double> GetDoubleAsync(Guid workspaceId, string table, string section, string variable, double defaultValue = 0d, CancellationToken ct = default) =>
        ValueTask.FromResult(this._entries.TryGetValue((workspaceId, table, section, variable), out string? raw)
            && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed)
            ? parsed
            : defaultValue);

    public ValueTask SetAsync<T>(Guid workspaceId, string table, string section, string variable, T value, CancellationToken ct = default)
    {
        string formatted = value is IFormattable formattable
            ? formattable.ToString(null, CultureInfo.InvariantCulture)
            : value?.ToString() ?? string.Empty;
        this._entries[(workspaceId, table, section, variable)] = formatted;
        return ValueTask.CompletedTask;
    }

    public ValueTask<long> IncrementLongAsync(Guid workspaceId, string table, string section, string variable, long delta = 1L, CancellationToken ct = default)
    {
        long updated = 0;
        _ = this._entries.AddOrUpdate(
            (workspaceId, table, section, variable),
            _ =>
            {
                updated = delta;
                return updated.ToString(CultureInfo.InvariantCulture);
            },
            (_, current) =>
            {
                long existing = long.TryParse(current, NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed) ? parsed : 0;
                updated = existing + delta;
                return updated.ToString(CultureInfo.InvariantCulture);
            });
        return ValueTask.FromResult(updated);
    }

    public ValueTask<bool> DeleteAsync(Guid workspaceId, string table, string section, string variable, CancellationToken ct = default) =>
        ValueTask.FromResult(this._entries.TryRemove((workspaceId, table, section, variable), out _));

    public ValueTask<IReadOnlyList<string>> GetKeysAsync(Guid workspaceId, string table, string section, CancellationToken ct = default) =>
        ValueTask.FromResult<IReadOnlyList<string>>([.. this._entries.Keys
            .Where(k => k.WorkspaceId == workspaceId && k.Table == table && k.Section == section)
            .Select(static k => k.Variable)]);
}

/// <summary>
/// Configurable <see cref="IPlatformSessionCredentialProvider"/> test double.
/// </summary>
internal sealed class StubPlatformSessionCredentialProvider : IPlatformSessionCredentialProvider
{
    public ConcurrentDictionary<Guid, PlatformWorkspaceSessionCredentials> CredentialsByWorkspace { get; } = new();

    public Func<Guid?, string, TokenRole, CancellationToken, ValueTask<PlatformTokenPayload?>>? OnRefresh { get; set; }

    public int RefreshCallCount { get; private set; }

    public ValueTask<PlatformWorkspaceSessionCredentials?> GetSessionCredentialsAsync(
        Guid workspaceId,
        string platformId,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(this.CredentialsByWorkspace.TryGetValue(workspaceId, out PlatformWorkspaceSessionCredentials? creds)
            ? creds
            : null);

    public async ValueTask<PlatformTokenPayload?> RefreshTokenAsync(
        Guid? scopeWorkspaceId,
        string platformId,
        TokenRole role,
        CancellationToken cancellationToken = default)
    {
        this.RefreshCallCount++;
        return this.OnRefresh is not null
            ? await this.OnRefresh(scopeWorkspaceId, platformId, role, cancellationToken).ConfigureAwait(false)
            : null;
    }
}

internal sealed class RecordingInboundChatIngress : IInboundChatMessageIngress
{
    public List<(IChatMessage Message, string? CurrentGame, string? CurrentTitle)> Messages { get; } = [];

    public ValueTask ProcessInboundMessageAsync(
        IChatMessage message,
        string? currentGame = null,
        string? currentTitle = null,
        CancellationToken cancellationToken = default)
    {
        this.Messages.Add((message, currentGame, currentTitle));
        return ValueTask.CompletedTask;
    }
}

internal sealed class RecordingPlatformEventCoordinator : IPlatformEventCoordinator
{
    public List<NormalizedPlatformEvent> Events { get; } = [];

    public ValueTask<PlatformEventProcessingResult> ProcessEventAsync(
        NormalizedPlatformEvent platformEvent,
        CancellationToken cancellationToken = default)
    {
        this.Events.Add(platformEvent);
        return ValueTask.FromResult(new PlatformEventProcessingResult(Accepted: true));
    }
}

internal sealed class StubPermissionService(Func<Guid, PlatformUserIdentity, string, bool> evaluator) : IPermissionService
{
    private static PermissionAuditBreakdown CreateEmptyAudit(string permissionKey) =>
        new(
            new PermissionDescriptor(permissionKey, "youtube", permissionKey, permissionKey),
            false,
            PermissionState.Inherit,
            PermissionDeterminingTier.DefaultState,
            "Default State",
            "Stub",
            PermissionState.Inherit,
            "Implicit Deny (Overridable Deny)",
            []);

    public ValueTask<PermissionEvaluationResult> EvaluateAsync(
        Guid workspaceId,
        PlatformUserIdentity actor,
        string permissionKey,
        CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        bool allowed = evaluator(workspaceId, actor, permissionKey);
        return ValueTask.FromResult(new PermissionEvaluationResult(
            allowed,
            allowed ? PermissionState.Allow : PermissionState.Deny,
            allowed ? "Allowed" : "Denied"));
    }

    public ValueTask<IReadOnlyDictionary<string, PermissionEvaluationResult>> EvaluateBatchAsync(
        Guid workspaceId,
        PlatformUserIdentity actor,
        IEnumerable<string> permissionKeys,
        CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        Dictionary<string, PermissionEvaluationResult> results = [];
        foreach (string key in permissionKeys)
        {
            bool allowed = evaluator(workspaceId, actor, key);
            results[key] = new PermissionEvaluationResult(
                allowed,
                allowed ? PermissionState.Allow : PermissionState.Deny,
                allowed ? "Allowed" : "Denied");
        }

        return ValueTask.FromResult<IReadOnlyDictionary<string, PermissionEvaluationResult>>(results);
    }

    public ValueTask<bool> IsAllowedAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        return ValueTask.FromResult(evaluator(workspaceId, actor, permissionKey));
    }

    public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;

    public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;

    public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(
        Guid workspaceId,
        string permissionKey,
        bool viewerIsRootOrGlobalAdmin = true,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(CreateEmptyAudit(permissionKey));

    public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(
        Guid workspaceId,
        bool viewerIsRootOrGlobalAdmin = true,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<IReadOnlyList<PermissionAuditBreakdown>>([]);

    public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(
        Guid workspaceId,
        PlatformUserIdentity actor,
        string permissionKey,
        bool viewerIsRootOrGlobalAdmin = false,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(CreateEmptyAudit(permissionKey));

    public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(
        Guid workspaceId,
        PlatformUserIdentity actor,
        bool viewerIsRootOrGlobalAdmin = false,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<IReadOnlyList<PermissionAuditBreakdown>>([]);

    public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(WorkspaceResourceQuotas.DefaultBaseline);
}

internal sealed class TestNodeTopology(NodeMode mode, int shardId = 0, int totalShards = 1) : INodeTopology
{
    public string InstanceId => "test-node-1";
    public NodeMode Mode => mode;
    public int ShardId => shardId;
    public int TotalShards => totalShards;
}

internal sealed class TestWorkspaceShardRouter(Func<Guid, bool> ownsWorkspace) : IWorkspaceShardRouter
{
    public bool IsWorkspaceOwnedByCurrentNode(Guid workspaceId) => ownsWorkspace(workspaceId);
    public int GetShardForWorkspace(Guid workspaceId) => 0;
}

/// <summary>
/// Mutable <see cref="IPartitionLeaseCoordinator"/> test double tracking event subscribers and raising <see cref="OwnershipChanged"/> on bucket transitions.
/// </summary>
internal sealed class MutablePartitionLeaseCoordinator(
    ShardAssignmentMode assignmentMode = ShardAssignmentMode.DynamicLease,
    int virtualBucketCount = 16) : IPartitionLeaseCoordinator
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, HashSet<int>> _ownedByRole = new(StringComparer.OrdinalIgnoreCase);
    private EventHandler<PartitionOwnershipChangedEventArgs>? _ownershipChanged;
    private int _subscriberCount;

    /// <inheritdoc/>
    public ShardAssignmentMode AssignmentMode { get; } = assignmentMode;

    /// <inheritdoc/>
    public int VirtualBucketCount { get; } = virtualBucketCount;

    /// <summary>
    /// Gets the current number of active subscribers attached to <see cref="OwnershipChanged"/>.
    /// </summary>
    public int SubscriberCount => Volatile.Read(ref this._subscriberCount);

    /// <inheritdoc/>
    public event EventHandler<PartitionOwnershipChangedEventArgs>? OwnershipChanged
    {
        add
        {
            if (value is null)
            {
                return;
            }

            lock (this._lock)
            {
                this._ownershipChanged += value;
                this._subscriberCount++;
            }
        }
        remove
        {
            if (value is null)
            {
                return;
            }

            lock (this._lock)
            {
                int before = this._ownershipChanged?.GetInvocationList().Length ?? 0;
                this._ownershipChanged -= value;
                int after = this._ownershipChanged?.GetInvocationList().Length ?? 0;
                if (after < before)
                {
                    this._subscriberCount--;
                }
            }
        }
    }

    /// <inheritdoc/>
    public IReadOnlyCollection<int> GetOwnedBuckets(string role)
    {
        lock (this._lock)
        {
            return this._ownedByRole.TryGetValue(role, out HashSet<int>? buckets)
                ? [.. buckets.Order()]
                : [];
        }
    }

    /// <inheritdoc/>
    public bool IsBucketOwned(string role, int bucketId)
    {
        lock (this._lock)
        {
            return this._ownedByRole.TryGetValue(role, out HashSet<int>? buckets) && buckets.Contains(bucketId);
        }
    }

    /// <inheritdoc/>
    public long? GetFencingToken(string role, int bucketId) =>
        this.IsBucketOwned(role, bucketId) ? 1L : null;

    /// <inheritdoc/>
    public ValueTask TriggerRebalanceAsync(CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;

    /// <summary>
    /// Replaces owned buckets for <paramref name="role"/> and raises <see cref="OwnershipChanged"/> with acquired and released deltas.
    /// </summary>
    public void SetOwnedBuckets(string role, IReadOnlyCollection<int> ownedBuckets)
    {
        int[] owned;
        int[] acquired;
        int[] released;
        EventHandler<PartitionOwnershipChangedEventArgs>? handler;

        lock (this._lock)
        {
            HashSet<int> previous = this._ownedByRole.TryGetValue(role, out HashSet<int>? existing)
                ? [.. existing]
                : [];
            HashSet<int> next = [.. ownedBuckets];
            this._ownedByRole[role] = next;

            owned = [.. next.Order()];
            acquired = [.. next.Except(previous).Order()];
            released = [.. previous.Except(next).Order()];
            handler = this._ownershipChanged;
        }

        handler?.Invoke(this, new PartitionOwnershipChangedEventArgs(role, owned, acquired, released));
    }
}

/// <summary>
/// <see cref="IWorkspaceShardRouter"/> test double mapping workspaces to explicit virtual bucket identifiers backed by an <see cref="IPartitionLeaseCoordinator"/>.
/// </summary>
internal sealed class BucketWorkspaceShardRouter(
    IPartitionLeaseCoordinator leaseCoordinator,
    Func<Guid, int> bucketSelector,
    string role = "source") : IWorkspaceShardRouter
{
    /// <inheritdoc/>
    public bool IsWorkspaceOwnedByCurrentNode(Guid workspaceId) =>
        leaseCoordinator.IsBucketOwned(role, bucketSelector(workspaceId));

    /// <inheritdoc/>
    public int GetShardForWorkspace(Guid workspaceId) => bucketSelector(workspaceId);
}

internal sealed class StubActionExecutionContext(
    Guid workspaceId,
    IServiceProvider? serviceProvider,
    string channelId = "UC-broadcaster") : IActionExecutionContext
{
    private readonly Dictionary<string, string> _variables = new(StringComparer.OrdinalIgnoreCase);

    public Guid WorkspaceId => workspaceId;
    public Guid ExecutionId { get; } = Guid.NewGuid();
    public int CallDepth => 0;
    public IReadOnlyList<Guid> ActiveTaskStack => [];
    public string PlatformId => "youtube";
    public string ChannelId => channelId;
    public bool DryRun => false;
    public PlatformUserIdentity ActorIdentity => new("youtube", "UC-actor", "actor", PlatformUserDesignations.Broadcaster);
    public TimeProvider TimeProvider => TimeProvider.System;
    public IServiceProvider? ServiceProvider => serviceProvider;
    public IReadOnlyDictionary<string, string> Variables => this._variables;

    public ValueTask<string> ResolveTemplateAsync(string? templateText, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(templateText ?? string.Empty);

    public void SetVariable(string name, string value) => this._variables[name] = value;
    public bool TryGetVariable(string name, out string? value) => this._variables.TryGetValue(name, out value);
    public ValueTask<bool> EvaluateConditionAsync(ActionBlockConditionGroup? condition, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);
    public ValueTask DelayAsync(TimeSpan duration, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    public ValueTask SendOutboundMessageAsync(string messageTemplate, string? platformId, string? channelId1, OutboundTargetScope targetScope, CommandDeliveryMode deliveryMode, string? replyToMessageId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    public ValueTask ExecuteIfAsync(ActionBlockConditionGroup condition, IReadOnlyList<ActionBlock> thenBlocks, IReadOnlyList<ActionBlock>? elseBlocks, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    public ValueTask PerformSubTaskAsync(Guid targetTaskId, IReadOnlyDictionary<string, string> arguments, string? resultVariablePrefix, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    public ValueTask SetProfileEnabledAsync(Guid targetProfileId, bool isEnabled, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    public ValueTask InvokePlatformActionAsync(string actionId, IReadOnlyDictionary<string, string> parameters, string? outputVariableName, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    public ValueTask InvokeScriptAsync(Guid scriptId, string? entryFunction, IReadOnlyDictionary<string, string>? arguments, string? outputVariableName, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
}

internal sealed class StubTagEvaluationContext(
    Guid workspaceId,
    IServiceProvider? serviceProvider) : ITagEvaluationContext
{
    private readonly Dictionary<string, object?> _memo = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _vars = new(StringComparer.OrdinalIgnoreCase);

    public IMessageEnvelope Message { get; } = new ChatMessage(
        workspaceId,
        "youtube",
        "msg-1",
        new ChatUser("youtube", "UC-user", "@user", "User", PlatformUserDesignations.Broadcaster),
        new ChatChannel(workspaceId, "youtube", "UC-channel", "@channel"),
        "!test",
        DateTimeOffset.UtcNow);

    public Guid WorkspaceId => workspaceId;
    public string PlatformId => "youtube";
    public string ChannelName => "@channel";
    public string? CurrentGameCategory => null;
    public PlatformUserIdentity ActorIdentity => this.Message.Sender.ToIdentity();
    public ChannelPointRedemptionContext? ChannelPointRedemption => null;
    public IReadOnlyList<string> Arguments => [];
    public string RawArguments => string.Empty;
    public string? BoundCounterName => null;
    public CounterUsageBehavior CounterUsageBehavior => CounterUsageBehavior.None;
    public CounterScopeMode? BoundCounterScopeMode => null;
    public bool CanMutateBoundCounter => false;
    public ITagRegistry TagRegistry => throw new NotSupportedException();
    public IServiceProvider? ServiceProvider => serviceProvider;
    public TimeProvider TimeProvider => TimeProvider.System;
    public int ChainDepth => 0;
    public IReadOnlySet<string> VisitedCommandTriggers { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public bool IsCanceled => false;
    public string? CancelReason => null;
    public IReadOnlyDictionary<string, string> Variables => this._vars;
    public int EvaluationCount => 0;
    public int BufferChars => 0;
    public int CurrentAstDepth => 0;
    public int MaxTagEvaluationsPerExecution => 100;
    public int MaxEvaluationBufferChars => 4000;
    public int MaxAstNestingDepth => 10;
    public int DelayedActionCount => 0;
    public int MaxDelayedActionsPerExecution => 10;
    public CounterMutationResult? LastCounterMutation => null;
    public IReadOnlyList<CounterMutationResult> CounterMutations => [];

    public T? GetService<T>() where T : class => this.ServiceProvider?.GetService<T>();
    public void Cancel(string? reason = null) { }
    public bool TryGetVariable(string name, [NotNullWhen(true)] out string? value) => this._vars.TryGetValue(name, out value);
    public void SetVariable(string name, string value) => this._vars[name] = value;

    public async ValueTask<T> GetOrComputeMemoizedAsync<T>(string key, Func<CancellationToken, ValueTask<T>> factory, CancellationToken cancellationToken = default)
    {
        if (this._memo.TryGetValue(key, out object? existing) && existing is T typed)
        {
            return typed;
        }

        T created = await factory(cancellationToken).ConfigureAwait(false);
        this._memo[key] = created;
        return created;
    }

    public void IncrementEvaluationCount() { }
    public void AddBufferChars(int charCount) { }
    public void EnterTagDepth() { }
    public void ExitTagDepth() { }
    public void RecordCounterMutation(CounterMutationResult mutation) { }
    public bool TryReserveDelayedAction() => true;
}
