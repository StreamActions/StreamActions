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

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Abstractions.Commands;
using StreamActions.Abstractions.Events;
using StreamActions.Abstractions.Messaging;
using StreamActions.Abstractions.Overlays;
using StreamActions.Abstractions.Platforms;
using StreamActions.Abstractions.Plugins;
using StreamActions.Abstractions.Storage;
using StreamActions.Abstractions.Templates;
using StreamActions.Integrations.UI.Services;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace StreamActions.Integrations.UI.Tests.TestDoubles;

/// <summary>
/// Thread-safe in-memory <see cref="IWorkspaceKeyValueStore"/> test double with optional write notifications.
/// </summary>
internal sealed class InMemoryWorkspaceKeyValueStore : IWorkspaceKeyValueStore
{
    /// <summary>
    /// Stored string entries keyed by workspace, table, section, and variable.
    /// </summary>
    private readonly ConcurrentDictionary<(Guid WorkspaceId, string Table, string Section, string Variable), string> _entries = new();

    /// <summary>
    /// Gets or sets an optional callback invoked after a value is written.
    /// </summary>
    public Action<Guid, string, string, string, string>? OnSet { get; set; }

    /// <inheritdoc/>
    public ValueTask<string?> GetStringAsync(
        Guid workspaceId,
        string table,
        string section,
        string variable,
        string? defaultValue = null,
        CancellationToken ct = default) =>
        ValueTask.FromResult(
            this._entries.TryGetValue((workspaceId, table, section, variable), out string? val)
                ? val
                : defaultValue);

    /// <inheritdoc/>
    public ValueTask<bool> GetBoolAsync(
        Guid workspaceId,
        string table,
        string section,
        string variable,
        bool defaultValue = false,
        CancellationToken ct = default) =>
        ValueTask.FromResult(
            this._entries.TryGetValue((workspaceId, table, section, variable), out string? raw)
            && bool.TryParse(raw, out bool parsed)
                ? parsed
                : defaultValue);

    /// <inheritdoc/>
    public ValueTask<int> GetIntAsync(
        Guid workspaceId,
        string table,
        string section,
        string variable,
        int defaultValue = 0,
        CancellationToken ct = default) =>
        ValueTask.FromResult(
            this._entries.TryGetValue((workspaceId, table, section, variable), out string? raw)
            && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
                ? parsed
                : defaultValue);

    /// <inheritdoc/>
    public ValueTask<long> GetLongAsync(
        Guid workspaceId,
        string table,
        string section,
        string variable,
        long defaultValue = 0L,
        CancellationToken ct = default) =>
        ValueTask.FromResult(
            this._entries.TryGetValue((workspaceId, table, section, variable), out string? raw)
            && long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed)
                ? parsed
                : defaultValue);

    /// <inheritdoc/>
    public ValueTask<float> GetFloatAsync(
        Guid workspaceId,
        string table,
        string section,
        string variable,
        float defaultValue = 0f,
        CancellationToken ct = default) =>
        ValueTask.FromResult(
            this._entries.TryGetValue((workspaceId, table, section, variable), out string? raw)
            && float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed)
                ? parsed
                : defaultValue);

    /// <inheritdoc/>
    public ValueTask<double> GetDoubleAsync(
        Guid workspaceId,
        string table,
        string section,
        string variable,
        double defaultValue = 0d,
        CancellationToken ct = default) =>
        ValueTask.FromResult(
            this._entries.TryGetValue((workspaceId, table, section, variable), out string? raw)
            && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed)
                ? parsed
                : defaultValue);

    /// <inheritdoc/>
    public ValueTask SetAsync<T>(
        Guid workspaceId,
        string table,
        string section,
        string variable,
        T value,
        CancellationToken ct = default)
    {
        string formatted = value is IFormattable formattable
            ? formattable.ToString(null, CultureInfo.InvariantCulture)
            : value?.ToString() ?? string.Empty;
        this._entries[(workspaceId, table, section, variable)] = formatted;
        this.OnSet?.Invoke(workspaceId, table, section, variable, formatted);
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public ValueTask<long> IncrementLongAsync(
        Guid workspaceId,
        string table,
        string section,
        string variable,
        long delta = 1L,
        CancellationToken ct = default)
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

    /// <inheritdoc/>
    public ValueTask<bool> DeleteAsync(
        Guid workspaceId,
        string table,
        string section,
        string variable,
        CancellationToken ct = default) =>
        ValueTask.FromResult(this._entries.TryRemove((workspaceId, table, section, variable), out _));

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<string>> GetKeysAsync(
        Guid workspaceId,
        string table,
        string section,
        CancellationToken ct = default) =>
        ValueTask.FromResult<IReadOnlyList<string>>([.. this._entries.Keys
            .Where(k => k.WorkspaceId == workspaceId && k.Table == table && k.Section == section)
            .Select(static k => k.Variable)]);
}

/// <summary>
/// Minimal <see cref="IPluginContext"/> test double exposing DI services and an event bus.
/// </summary>
/// <param name="services">The service provider exposed to the plugin.</param>
/// <param name="eventBus">The event bus exposed to the plugin.</param>
internal sealed class TestPluginContext(IServiceProvider services, IEventBus eventBus) : IPluginContext
{
    /// <inheritdoc/>
    public IServiceProvider Services => services;

    /// <inheritdoc/>
    public IEventBus EventBus => eventBus;

    /// <inheritdoc/>
    public ILoggerFactory LoggerFactory => NullLoggerFactory.Instance;
}

/// <summary>
/// Recording <see cref="IPlatformEventCoordinator"/> test double supporting deterministic async arrival signaling.
/// </summary>
internal sealed class RecordingPlatformEventCoordinator : IPlatformEventCoordinator
{
    /// <summary>
    /// Thread-safe queue of processed normalized events.
    /// </summary>
    private readonly ConcurrentQueue<NormalizedPlatformEvent> _events = new();

    /// <summary>
    /// Optional completion source signaled when the first event arrives.
    /// </summary>
    private readonly TaskCompletionSource<NormalizedPlatformEvent> _firstEvent = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Gets the recorded events in arrival order.
    /// </summary>
    public IReadOnlyList<NormalizedPlatformEvent> Events => [.. this._events];

    /// <summary>
    /// Gets a task that completes with the first event delivered to <see cref="ProcessEventAsync"/>.
    /// </summary>
    public Task<NormalizedPlatformEvent> FirstEventTask => this._firstEvent.Task;

    /// <inheritdoc/>
    public ValueTask<PlatformEventProcessingResult> ProcessEventAsync(
        NormalizedPlatformEvent platformEvent,
        CancellationToken cancellationToken = default)
    {
        this._events.Enqueue(platformEvent);
        _ = this._firstEvent.TrySetResult(platformEvent);
        return ValueTask.FromResult(new PlatformEventProcessingResult(Accepted: true));
    }
}

/// <summary>
/// Recording <see cref="IOverlayCupService"/> test double capturing forwarded cup drop requests.
/// </summary>
internal sealed class RecordingOverlayCupService : IOverlayCupService
{
    /// <summary>
    /// Captured cup drop requests.
    /// </summary>
    public List<CupDropRequest> DropRequests { get; } = [];

    /// <inheritdoc/>
    public ValueTask<CupDropResult> DropTokensAsync(CupDropRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        this.DropRequests.Add(request);
        return ValueTask.FromResult(new CupDropResult(
            Accepted: true,
            CupId: Guid.NewGuid(),
            CupSlug: request.CupSlugOrId,
            DroppedCount: request.Tokens.Count,
            ActiveBodyCount: request.Tokens.Count,
            IsTest: request.IsTest));
    }

    /// <inheritdoc/>
    public ValueTask<CupStateSnapshot?> GetCupStateAsync(Guid workspaceId, string cupSlugOrId, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<CupStateSnapshot?>(null);

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<CupStateSnapshot>> ListCupsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<IReadOnlyList<CupStateSnapshot>>([]);

    /// <inheritdoc/>
    public ValueTask<CupStateSnapshot> ConfigureCupAsync(CupConfigureRequest request, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    /// <inheritdoc/>
    public ValueTask<CupStateSnapshot?> ClearCupAsync(Guid workspaceId, string cupSlugOrId, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<CupStateSnapshot?>(null);
}

/// <summary>
/// Configurable <see cref="IIntegrationWebhookHandler"/> test double.
/// </summary>
/// <param name="providerId">The canonical provider identifier.</param>
/// <param name="validator">Delegate producing the validation outcome for each request.</param>
internal sealed class StubIntegrationWebhookHandler(
    string providerId,
    Func<IntegrationWebhookRequest, CancellationToken, ValueTask<IntegrationWebhookValidationResult>> validator) : IIntegrationWebhookHandler
{
    /// <summary>
    /// Gets the last inbound webhook request passed to <see cref="ValidateAndParseAsync"/>.
    /// </summary>
    public IntegrationWebhookRequest? LastRequest { get; private set; }

    /// <inheritdoc/>
    public string ProviderId => providerId;

    /// <inheritdoc/>
    public ValueTask<IntegrationWebhookValidationResult> ValidateAndParseAsync(
        IntegrationWebhookRequest request,
        CancellationToken cancellationToken = default)
    {
        this.LastRequest = request;
        return validator(request, cancellationToken);
    }
}

/// <summary>
/// Minimal <see cref="ITagEvaluationContext"/> test double supporting DI service resolution and memoization.
/// </summary>
/// <param name="workspaceId">The active workspace identifier.</param>
/// <param name="serviceProvider">Optional service provider used by tag handlers.</param>
internal sealed class StubTagEvaluationContext(
    Guid workspaceId,
    IServiceProvider? serviceProvider) : ITagEvaluationContext
{
    /// <summary>
    /// Per-evaluation memoization dictionary.
    /// </summary>
    private readonly Dictionary<string, object?> _memo = new(StringComparer.Ordinal);

    /// <summary>
    /// Routine-scoped variable storage.
    /// </summary>
    private readonly Dictionary<string, string> _vars = new(StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public IMessageEnvelope Message { get; } = new ChatMessage(
        workspaceId,
        "twitch",
        "msg-1",
        new ChatUser("twitch", "user-1", "viewer", "Viewer", PlatformUserDesignations.Broadcaster),
        new ChatChannel(workspaceId, "twitch", "chan-1", "channel"),
        "!test",
        DateTimeOffset.UnixEpoch);

    /// <inheritdoc/>
    public Guid WorkspaceId => workspaceId;

    /// <inheritdoc/>
    public string PlatformId => "twitch";

    /// <inheritdoc/>
    public string ChannelName => "channel";

    /// <inheritdoc/>
    public string? CurrentGameCategory => null;

    /// <inheritdoc/>
    public PlatformUserIdentity ActorIdentity => this.Message.Sender.ToIdentity();

    /// <inheritdoc/>
    public ChannelPointRedemptionContext? ChannelPointRedemption => null;

    /// <inheritdoc/>
    public IReadOnlyList<string> Arguments => [];

    /// <inheritdoc/>
    public string RawArguments => string.Empty;

    /// <inheritdoc/>
    public string? BoundCounterName => null;

    /// <inheritdoc/>
    public CounterUsageBehavior CounterUsageBehavior => CounterUsageBehavior.None;

    /// <inheritdoc/>
    public CounterScopeMode? BoundCounterScopeMode => null;

    /// <inheritdoc/>
    public bool CanMutateBoundCounter => false;

    /// <inheritdoc/>
    public ITagRegistry TagRegistry => throw new NotSupportedException();

    /// <inheritdoc/>
    public IServiceProvider? ServiceProvider => serviceProvider;

    /// <inheritdoc/>
    public TimeProvider TimeProvider => TimeProvider.System;

    /// <inheritdoc/>
    public int ChainDepth => 0;

    /// <inheritdoc/>
    public IReadOnlySet<string> VisitedCommandTriggers { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public bool IsCanceled => false;

    /// <inheritdoc/>
    public string? CancelReason => null;

    /// <inheritdoc/>
    public IReadOnlyDictionary<string, string> Variables => this._vars;

    /// <inheritdoc/>
    public int EvaluationCount => 0;

    /// <inheritdoc/>
    public int BufferChars => 0;

    /// <inheritdoc/>
    public int CurrentAstDepth => 0;

    /// <inheritdoc/>
    public int MaxTagEvaluationsPerExecution => 100;

    /// <inheritdoc/>
    public int MaxEvaluationBufferChars => 4000;

    /// <inheritdoc/>
    public int MaxAstNestingDepth => 10;

    /// <inheritdoc/>
    public int DelayedActionCount => 0;

    /// <inheritdoc/>
    public int MaxDelayedActionsPerExecution => 10;

    /// <inheritdoc/>
    public CounterMutationResult? LastCounterMutation => null;

    /// <inheritdoc/>
    public IReadOnlyList<CounterMutationResult> CounterMutations => [];

    /// <inheritdoc/>
    public T? GetService<T>() where T : class => this.ServiceProvider?.GetService<T>();

    /// <inheritdoc/>
    public void Cancel(string? reason = null)
    {
    }

    /// <inheritdoc/>
    public bool TryGetVariable(string name, [NotNullWhen(true)] out string? value) => this._vars.TryGetValue(name, out value);

    /// <inheritdoc/>
    public void SetVariable(string name, string value) => this._vars[name] = value;

    /// <inheritdoc/>
    public async ValueTask<T> GetOrComputeMemoizedAsync<T>(
        string key,
        Func<CancellationToken, ValueTask<T>> factory,
        CancellationToken cancellationToken = default)
    {
        if (this._memo.TryGetValue(key, out object? existing) && existing is T typed)
        {
            return typed;
        }

        T created = await factory(cancellationToken).ConfigureAwait(false);
        this._memo[key] = created;
        return created;
    }

    /// <inheritdoc/>
    public void IncrementEvaluationCount()
    {
    }

    /// <inheritdoc/>
    public void AddBufferChars(int charCount)
    {
    }

    /// <inheritdoc/>
    public void EnterTagDepth()
    {
    }

    /// <inheritdoc/>
    public void ExitTagDepth()
    {
    }

    /// <inheritdoc/>
    public void RecordCounterMutation(CounterMutationResult mutation)
    {
    }

    /// <inheritdoc/>
    public bool TryReserveDelayedAction() => true;
}
