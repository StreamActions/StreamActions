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

using Microsoft.ClearScript;
using Microsoft.ClearScript.V8;
using Microsoft.Extensions.Logging;
using StreamActions.Core.Actions;
using StreamActions.Core.Scripting;
using StreamActions.Scripting.Proxies;
using StreamActions.Twitch.Api.Common;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Dynamic;
using System.Globalization;

namespace StreamActions.Scripting.Runtime;

/// <summary>
/// Cross-isolate callable wrapper registered on <c>$</c> by a library or resident script and invoked from any dependent script in the same workspace.
/// </summary>
internal sealed class DollarExportCallable(WorkspaceScriptEnvironment environment, Guid ownerScriptId, ScriptObject function) : DynamicObject
{
    private readonly WorkspaceScriptEnvironment _environment = environment;
    private readonly Guid _ownerScriptId = ownerScriptId;
    private readonly ScriptObject _function = function;

    /// <summary>
    /// Marshals invocation onto the owning script's <see cref="ScriptIsolateInstance"/>.
    /// </summary>
    public object? Invoke(params object?[] args) =>
        this._environment.InvokeCrossIsolateExport(this._ownerScriptId, this._function, args);

    /// <inheritdoc/>
    public override bool TryInvoke(InvokeBinder binder, object?[]? args, out object? result)
    {
        result = this.Invoke(args ?? []);
        return true;
    }
}

/// <summary>
/// Manages all isolated <see cref="ScriptIsolateInstance"/> runtimes, shared <c>$</c> namespace exports,
/// <c>require()</c> VFS library loading, <c>$.bind</c>/<c>$.on</c> event bindings, and concurrency/memory limits for a single workspace.
/// </summary>
public sealed partial class WorkspaceScriptEnvironment : IAsyncDisposable
{
    /// <summary>
    /// Tracks active <c>require()</c> recursion stack per async flow to detect circular library dependencies.
    /// </summary>
    private static readonly AsyncLocal<HashSet<string>?> _requireStack = new();

    private readonly Guid _workspaceId;
    private readonly IWorkspaceScriptStore _scriptStore;
    private readonly IWorkspaceKeyValueStore _keyValueStore;
    private readonly IRuntimeExecutionTracker _executionTracker;
    private readonly ISafeExternalHttpClient? _safeExternalHttpClient;
    private readonly IOutboundChatDispatcher? _outboundChatDispatcher;
    private readonly ITwitchSessionLeaseProvider? _twitchSessionProvider;

    /// <summary>
    /// Optional YouTube script video provider.
    /// </summary>
    private readonly IYouTubeScriptVideoProvider? _youTubeScriptVideoProvider;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger? _logger;

    private readonly SemaphoreSlim _loadLock = new(1, 1);
    private readonly SemaphoreSlim _executionConcurrencyGate;
    private readonly ConcurrentDictionary<Guid, ScriptIsolateInstance> _isolates = new();
    private readonly ConcurrentDictionary<string, Guid> _scriptIdsByPath = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, DollarRegistryEntry> _dollarExports = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, List<ScriptEventBinding>> _eventBindings = new(StringComparer.OrdinalIgnoreCase);
    private readonly AsyncLocal<TwitchSession?> _activeTwitchSession = new();
    private readonly Lock _bindingsLock = new();

    /// <summary>
    /// Synchronization lock serializing workspace V8 memory audits and evictions.
    /// </summary>
    private readonly Lock _memoryAuditLock = new();

    /// <summary>
    /// Number of in-flight execution reservations spanning ceiling application through JavaScript execution completion.
    /// </summary>
    private int _activeExecutionReservations;

    private long _workspaceRamQuotaBytes;

    /// <summary>
    /// Workspace transient burst V8 heap allowance in bytes.
    /// </summary>
    private long _workspaceBurstRamQuotaBytes;

    private TimeSpan _executionTimeout;

    /// <summary>
    /// Initializes a new instance of the <see cref="WorkspaceScriptEnvironment"/> class.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="scriptStore">The workspace VFS script store.</param>
    /// <param name="keyValueStore">The workspace key-value store.</param>
    /// <param name="executionTracker">The runtime execution tracker.</param>
    /// <param name="workspaceRamQuotaBytes">Effective Tier 1 base V8 heap quota in bytes.</param>
    /// <param name="executionTimeout">Per-invocation CPU execution timeout.</param>
    /// <param name="maxConcurrency">Maximum concurrent executions per workspace.</param>
    /// <param name="safeExternalHttpClient">Optional safe external HTTP client.</param>
    /// <param name="outboundChatDispatcher">Optional outbound chat dispatcher.</param>
    /// <param name="twitchSessionProvider">Optional Twitch session lease provider.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="logger">Optional logger.</param>
    /// <param name="burstRamQuotaBytes">Effective Tier 1 transient burst RAM allowance in bytes.</param>
    /// <param name="youTubeScriptVideoProvider">Optional YouTube script video provider.</param>
    public WorkspaceScriptEnvironment(
        Guid workspaceId,
        IWorkspaceScriptStore scriptStore,
        IWorkspaceKeyValueStore keyValueStore,
        IRuntimeExecutionTracker executionTracker,
        long workspaceRamQuotaBytes,
        TimeSpan executionTimeout,
        int maxConcurrency,
        ISafeExternalHttpClient? safeExternalHttpClient = null,
        IOutboundChatDispatcher? outboundChatDispatcher = null,
        ITwitchSessionLeaseProvider? twitchSessionProvider = null,
        TimeProvider? timeProvider = null,
        ILogger? logger = null,
        long burstRamQuotaBytes = WorkspaceResourceQuotas.DefaultMaxClearScriptBurstRamBytes,
        IYouTubeScriptVideoProvider? youTubeScriptVideoProvider = null)
    {
        ArgumentNullException.ThrowIfNull(scriptStore);
        ArgumentNullException.ThrowIfNull(keyValueStore);
        ArgumentNullException.ThrowIfNull(executionTracker);

        this._workspaceId = workspaceId;
        this._scriptStore = scriptStore;
        this._keyValueStore = keyValueStore;
        this._executionTracker = executionTracker;
        this._workspaceRamQuotaBytes = Math.Max(1L, workspaceRamQuotaBytes);
        this._workspaceBurstRamQuotaBytes = Math.Max(0L, burstRamQuotaBytes);
        this._executionTimeout = executionTimeout > TimeSpan.Zero ? executionTimeout : TimeSpan.FromSeconds(2);
        this._executionConcurrencyGate = new SemaphoreSlim(Math.Max(1, maxConcurrency), Math.Max(1, maxConcurrency));
        this._safeExternalHttpClient = safeExternalHttpClient;
        this._outboundChatDispatcher = outboundChatDispatcher;
        this._twitchSessionProvider = twitchSessionProvider;
        this._youTubeScriptVideoProvider = youTubeScriptVideoProvider;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger;
    }

    /// <summary>Gets the workspace base V8 RAM quota in bytes.</summary>
    internal long BaseRamQuotaBytes => Volatile.Read(ref this._workspaceRamQuotaBytes);

    /// <summary>Gets the workspace transient burst V8 RAM allowance in bytes.</summary>
    internal long BurstRamQuotaBytes => Volatile.Read(ref this._workspaceBurstRamQuotaBytes);

    /// <summary>Gets a value indicating whether any loaded isolate in this workspace is currently executing or reserved for execution.</summary>
    internal bool HasActiveExecution =>
        Volatile.Read(ref this._activeExecutionReservations) > 0
        || this._isolates.Values.Any(static i => !i.IsDisposed && i.IsExecuting);

    /// <summary>
    /// Updates the workspace RAM quotas and execution timeout resolved from Tier 1 groups and instance settings.
    /// </summary>
    /// <param name="workspaceRamQuotaBytes">Updated Tier 1 base RAM quota in bytes.</param>
    /// <param name="executionTimeout">Updated per-invocation CPU timeout.</param>
    /// <param name="burstRamQuotaBytes">Optional updated Tier 1 transient burst RAM allowance in bytes.</param>
    public void UpdateLimits(long workspaceRamQuotaBytes, TimeSpan executionTimeout, long? burstRamQuotaBytes = null)
    {
        Volatile.Write(ref this._workspaceRamQuotaBytes, Math.Max(1L, workspaceRamQuotaBytes));
        if (burstRamQuotaBytes.HasValue)
        {
            Volatile.Write(ref this._workspaceBurstRamQuotaBytes, Math.Max(0L, burstRamQuotaBytes.Value));
        }

        if (executionTimeout > TimeSpan.Zero)
        {
            this._executionTimeout = executionTimeout;
        }

        _ = this.AuditWorkspaceMemoryCore(offendingScriptId: null);
    }

    /// <summary>
    /// Audits aggregate V8 heap usage across all loaded isolates in this workspace, running exhaustive garbage collection
    /// and evicting retained over-quota isolates as required.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The number of isolates evicted during this audit.</returns>
    public ValueTask<int> AuditWorkspaceMemoryAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        (_, int evictedCount) = this.AuditWorkspaceMemoryCore(offendingScriptId: null);
        return ValueTask.FromResult(evictedCount);
    }

    /// <summary>
    /// Ensures <paramref name="script"/> is loaded into its own Option A <see cref="V8ScriptEngine"/> isolate.
    /// Subsequent calls when already loaded are a fast no-op.
    /// </summary>
    internal async ValueTask<ScriptIsolateInstance> EnsureScriptLoadedAsync(
        WorkspaceScript script,
        ScriptLifecycleMode lifecycleMode,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(script);

        if (this._isolates.TryGetValue(script.Id, out ScriptIsolateInstance? existing) && !existing.IsDisposed)
        {
            existing.LifecycleMode = lifecycleMode;
            return existing;
        }

        await this._loadLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (this._isolates.TryGetValue(script.Id, out existing) && !existing.IsDisposed)
            {
                existing.LifecycleMode = lifecycleMode;
                return existing;
            }

            return await this.LoadScriptCoreUnlockedAsync(script, lifecycleMode, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _ = this._loadLock.Release();
        }
    }

    /// <summary>
    /// Executes an action-block script request under the per-workspace concurrency semaphore and CPU timeout.
    /// </summary>
    public async ValueTask<ScriptExecutionResult> ExecuteScriptAsync(
        WorkspaceScript script,
        ScriptLifecycleMode lifecycleMode,
        ScriptExecutionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(request);

        await this._executionConcurrencyGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        ITwitchSessionLease? sessionLease = null;
        TwitchSession? prevSession = this._activeTwitchSession.Value;
        Guid activeTargetScriptId = script.Id;
        try
        {
            if (this._twitchSessionProvider is not null)
            {
                sessionLease = await this._twitchSessionProvider.AcquireSessionAsync(this._workspaceId, cancellationToken).ConfigureAwait(false);
                this._activeTwitchSession.Value = sessionLease?.Session;
            }

            ScriptIsolateInstance isolate = await this.EnsureScriptLoadedAsync(
                script,
                lifecycleMode,
                cancellationToken).ConfigureAwait(false);

            using IDisposable scope = isolate.ContextObject.PushInvocationScope(
                request.PlatformId,
                request.ChannelId,
                request.GetFlowVariable,
                request.SetFlowVariable,
                request.SendChatAsync);

            object? returnValue = null;
            _ = Interlocked.Increment(ref this._activeExecutionReservations);
            try
            {
                this.ApplyActiveExecutionCeiling();

                if (!string.IsNullOrWhiteSpace(request.EntryFunction))
                {
                    string fnName = request.EntryFunction.Trim();
                    object payload = isolate.ToScriptValue(request.Arguments ?? new Dictionary<string, string>());

                    if (this._dollarExports.TryGetValue(fnName, out DollarRegistryEntry? entry)
                        && entry.RawValue is ScriptObject exportedFn
                        && this._isolates.TryGetValue(entry.OwnerScriptId, out ScriptIsolateInstance? ownerIsolate))
                    {
                        activeTargetScriptId = ownerIsolate.ScriptId;
                        returnValue = await ownerIsolate
                            .InvokeScriptObjectAsync(exportedFn, [payload], this._executionTimeout, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    else
                    {
                        (bool found, object? localResult) = await isolate
                            .TryInvokeLocalEntryAsync(fnName, payload, this._executionTimeout, cancellationToken)
                            .ConfigureAwait(false);
                        if (found)
                        {
                            returnValue = localResult;
                        }
                    }
                }
            }
            finally
            {
                _ = Interlocked.Decrement(ref this._activeExecutionReservations);
            }

            (bool offendingEvicted, _) = this.AuditWorkspaceMemoryCore(offendingScriptId: activeTargetScriptId);
            if (offendingEvicted)
            {
                return new ScriptExecutionResult(
                    false,
                    ErrorMessage: $"Workspace ClearScript RAM usage exceeded Tier 1 MaxClearScriptTotalRamBytes ({this.BaseRamQuotaBytes} bytes) after garbage collection.");
            }

            string? stringResult = returnValue is null or Undefined
                ? null
                : Convert.ToString(returnValue, CultureInfo.InvariantCulture);

            return new ScriptExecutionResult(true, stringResult);
        }
        catch (Exception ex) when (IsMemoryOrHeapException(ex))
        {
            if (this._logger is not null)
            {
                LogMemoryFailureWarning(this._logger, this._workspaceId, activeTargetScriptId, script.Path, ex);
            }

            this.UnloadScriptCore(activeTargetScriptId);
            _ = this.AuditWorkspaceMemoryCore(offendingScriptId: null);
            string message = ex is ScriptMemoryQuotaExceededException
                ? ex.Message
                : $"Workspace ClearScript RAM usage exceeded Tier 1 MaxClearScriptTotalRamBytes ({this.BaseRamQuotaBytes} bytes): {ex.Message}";
            return new ScriptExecutionResult(false, ErrorMessage: message);
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException or ScriptEngineException or InvalidOperationException or UnauthorizedAccessException)
        {
            _ = this.AuditWorkspaceMemoryCore(offendingScriptId: activeTargetScriptId);
            return new ScriptExecutionResult(false, ErrorMessage: ex.Message);
        }
        finally
        {
            this._activeTwitchSession.Value = prevSession;
            if (sessionLease is not null)
            {
                await sessionLease.DisposeAsync().ConfigureAwait(false);
            }

            _ = this._executionConcurrencyGate.Release();
        }
    }

    /// <summary>
    /// Dispatches an event to all matching <c>$.bind</c> / <c>$.on</c> handlers registered in this workspace.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Isolate handler failures must not crash event dispatch across remaining handlers.")]
    public async ValueTask<int> DispatchEventAsync(
        ScriptEventDispatchRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        List<ScriptEventBinding> matchingBindings;
        lock (this._bindingsLock)
        {
            if (!this._eventBindings.TryGetValue(request.EventName.Trim(), out List<ScriptEventBinding>? bindings) || bindings.Count == 0)
            {
                return 0;
            }

            matchingBindings = [.. bindings];
        }

        int invoked = 0;
        await this._executionConcurrencyGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        ITwitchSessionLease? sessionLease = null;
        TwitchSession? prevSession = this._activeTwitchSession.Value;
        try
        {
            if (this._twitchSessionProvider is not null)
            {
                sessionLease = await this._twitchSessionProvider.AcquireSessionAsync(this._workspaceId, cancellationToken).ConfigureAwait(false);
                this._activeTwitchSession.Value = sessionLease?.Session;
            }

            foreach (ScriptEventBinding binding in matchingBindings)
            {
                if (request.TargetScriptId.HasValue && binding.OwnerScriptId != request.TargetScriptId.Value)
                {
                    continue;
                }

                if (!this._isolates.TryGetValue(binding.OwnerScriptId, out ScriptIsolateInstance? isolate) || isolate.IsDisposed)
                {
                    continue;
                }

                try
                {
                    _ = Interlocked.Increment(ref this._activeExecutionReservations);
                    try
                    {
                        this.ApplyActiveExecutionCeiling();
                        await this.InvokeBindingAsync(isolate, binding.Handler, request, cancellationToken).ConfigureAwait(false);
                    }
                    finally
                    {
                        _ = Interlocked.Decrement(ref this._activeExecutionReservations);
                    }

                    (bool offendingEvicted, _) = this.AuditWorkspaceMemoryCore(offendingScriptId: binding.OwnerScriptId);
                    if (!offendingEvicted)
                    {
                        invoked++;
                    }
                }
                catch (Exception ex) when (IsMemoryOrHeapException(ex))
                {
                    if (this._logger is not null)
                    {
                        LogMemoryFailureWarning(this._logger, this._workspaceId, binding.OwnerScriptId, isolate.ScriptPath, ex);
                    }

                    this.UnloadScriptCore(binding.OwnerScriptId);
                    _ = this.AuditWorkspaceMemoryCore(offendingScriptId: null);
                }
                catch (Exception ex) when (ex is TimeoutException or ScriptEngineException or InvalidOperationException or UnauthorizedAccessException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
                {
                    if (this._logger is not null)
                    {
                        LogEventHandlerFailureWarning(this._logger, this._workspaceId, binding.OwnerScriptId, request.EventName, ex);
                    }

                    _ = this.AuditWorkspaceMemoryCore(offendingScriptId: binding.OwnerScriptId);
                }
            }
        }
        finally
        {
            this._activeTwitchSession.Value = prevSession;
            if (sessionLease is not null)
            {
                await sessionLease.DisposeAsync().ConfigureAwait(false);
            }

            _ = this._executionConcurrencyGate.Release();
        }

        return invoked;
    }

    /// <summary>
    /// Executes a single bound event handler inside its owning isolate scope.
    /// </summary>
    private async ValueTask InvokeBindingAsync(
        ScriptIsolateInstance isolate,
        ScriptObject handler,
        ScriptEventDispatchRequest request,
        CancellationToken cancellationToken)
    {
        using IDisposable scope = isolate.ContextObject.PushInvocationScope(
            request.PlatformId,
            request.ChannelId,
            getVar: null,
            setVar: null,
            sendChat: null);

        object payload = isolate.ToScriptValue(request.Payload);
        _ = await isolate
            .InvokeScriptObjectAsync(handler, [payload], this._executionTimeout, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Registers an export onto <c>$</c> tagged with <paramref name="ownerScriptId"/>.
    /// </summary>
    internal void SetDollarExport(Guid ownerScriptId, string name, object? value)
    {
        object? storedValue = value is ScriptObject scriptObj && IsCallableScriptObject(scriptObj)
            ? new DollarExportCallable(this, ownerScriptId, scriptObj)
            : value;

        this._dollarExports[name] = new DollarRegistryEntry(ownerScriptId, storedValue, value);
    }

    /// <summary>
    /// Attempts to retrieve an exported property or cross-isolate callable from <c>$</c>.
    /// </summary>
    internal bool TryGetDollarExport(string name, out object? value)
    {
        if (this._dollarExports.TryGetValue(name, out DollarRegistryEntry? entry))
        {
            value = entry.ExposedValue;
            return true;
        }

        value = null;
        return false;
    }

    /// <summary>
    /// Registers a <c>$.bind</c> / <c>$.on</c> event subscription tagged with <paramref name="ownerScriptId"/>.
    /// </summary>
    internal void RegisterEventBinding(Guid ownerScriptId, string eventName, object? handler)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventName);
        if (handler is not ScriptObject scriptHandler)
        {
            throw new ArgumentException("Event handler passed to $.bind/$.on must be a JavaScript function.", nameof(handler));
        }

        string normalizedEvent = eventName.Trim();
        lock (this._bindingsLock)
        {
            if (!this._eventBindings.TryGetValue(normalizedEvent, out List<ScriptEventBinding>? list))
            {
                list = [];
                this._eventBindings[normalizedEvent] = list;
            }

            list.Add(new ScriptEventBinding(ownerScriptId, normalizedEvent, scriptHandler));
        }
    }

    /// <summary>
    /// Marshals a cross-isolate call to an exported <c>$</c> function on the owning script's <see cref="ScriptIsolateInstance"/>.
    /// Synchronous exports return their value directly; pending asynchronous exports return a <see cref="Task{TResult}"/>
    /// converted into a native JavaScript <c>Promise</c> without blocking a thread-pool thread.
    /// </summary>
    /// <param name="ownerScriptId">The owning script identifier.</param>
    /// <param name="function">The exported JavaScript function.</param>
    /// <param name="args">Arguments marshaled into the owning isolate.</param>
    /// <returns>The invocation return value, or a <see cref="Task{TResult}"/> for pending asynchronous exports.</returns>
    internal object? InvokeCrossIsolateExport(Guid ownerScriptId, ScriptObject function, object?[] args)
    {
        if (!this._isolates.TryGetValue(ownerScriptId, out ScriptIsolateInstance? ownerIsolate) || ownerIsolate.IsDisposed)
        {
            throw new InvalidOperationException("Target library script isolate is no longer loaded.");
        }

        object?[] marshaledArgs = new object?[args.Length];
        for (int i = 0; i < args.Length; i++)
        {
            marshaledArgs[i] = MarshalValueForIsolate(args[i], ownerIsolate);
        }

        object? result;
        _ = Interlocked.Increment(ref this._activeExecutionReservations);
        bool reservationOwnedByCaller = true;
        try
        {
            this.ApplyActiveExecutionCeiling();
            Task<object?> task = ownerIsolate.InvokeScriptObjectAsync(function, marshaledArgs, this._executionTimeout, CancellationToken.None);
            if (!task.IsCompleted)
            {
                reservationOwnedByCaller = false;
                return this.CompleteCrossIsolateExportAsync(ownerScriptId, ownerIsolate, task);
            }

            result = task.GetAwaiter().GetResult();
        }
        catch (Exception ex) when (IsMemoryOrHeapException(ex))
        {
            if (reservationOwnedByCaller)
            {
                _ = Interlocked.Decrement(ref this._activeExecutionReservations);
                reservationOwnedByCaller = false;
            }

            throw this.HandleCrossIsolateMemoryFailure(ownerScriptId, ownerIsolate, ex);
        }
        catch
        {
            if (reservationOwnedByCaller)
            {
                _ = Interlocked.Decrement(ref this._activeExecutionReservations);
                reservationOwnedByCaller = false;
            }

            _ = this.AuditWorkspaceMemoryCore(offendingScriptId: ownerScriptId);
            throw;
        }
        finally
        {
            if (reservationOwnedByCaller)
            {
                _ = Interlocked.Decrement(ref this._activeExecutionReservations);
            }
        }

        this.AuditCrossIsolateCompletion(ownerScriptId);
        return result;
    }

    /// <summary>
    /// Completes a pending asynchronous cross-isolate export call, releasing its active execution reservation,
    /// enforcing memory quota eviction on failure or retained over-quota heap, and propagating the resolved value.
    /// </summary>
    /// <param name="ownerScriptId">The owning library script identifier.</param>
    /// <param name="ownerIsolate">The owning library script isolate.</param>
    /// <param name="invocationTask">The in-flight cross-isolate invocation task.</param>
    /// <returns>The resolved JavaScript value once the cross-isolate Promise settles.</returns>
    private async Task<object?> CompleteCrossIsolateExportAsync(
        Guid ownerScriptId,
        ScriptIsolateInstance ownerIsolate,
        Task<object?> invocationTask)
    {
        object? result;
        bool reservationReleased = false;
        try
        {
            result = await invocationTask.ConfigureAwait(false);
        }
        catch (Exception ex) when (IsMemoryOrHeapException(ex))
        {
            _ = Interlocked.Decrement(ref this._activeExecutionReservations);
            reservationReleased = true;
            throw this.HandleCrossIsolateMemoryFailure(ownerScriptId, ownerIsolate, ex);
        }
        catch
        {
            _ = Interlocked.Decrement(ref this._activeExecutionReservations);
            reservationReleased = true;
            _ = this.AuditWorkspaceMemoryCore(offendingScriptId: ownerScriptId);
            throw;
        }
        finally
        {
            if (!reservationReleased)
            {
                _ = Interlocked.Decrement(ref this._activeExecutionReservations);
            }
        }

        this.AuditCrossIsolateCompletion(ownerScriptId);
        return result;
    }

    /// <summary>
    /// Audits workspace memory after a cross-isolate call returns and throws <see cref="ScriptMemoryQuotaExceededException"/>
    /// if the library isolate retained heap beyond the active ceiling and was evicted.
    /// </summary>
    /// <param name="ownerScriptId">The library script identifier prioritized for eviction if over quota.</param>
    private void AuditCrossIsolateCompletion(Guid ownerScriptId)
    {
        (bool offendingEvicted, _) = this.AuditWorkspaceMemoryCore(offendingScriptId: ownerScriptId);
        if (offendingEvicted)
        {
            throw new ScriptMemoryQuotaExceededException(
                $"Cross-isolate ClearScript RAM usage exceeded Tier 1 MaxClearScriptTotalRamBytes ({this.BaseRamQuotaBytes} bytes) after garbage collection.");
        }
    }

    /// <summary>
    /// Logs and unloads a library isolate that failed due to a V8 heap or memory quota violation and returns the quota exception to throw.
    /// </summary>
    /// <param name="ownerScriptId">The offending library script identifier.</param>
    /// <param name="ownerIsolate">The offending library script isolate.</param>
    /// <param name="exception">The caught memory or V8 heap exception.</param>
    /// <returns>The <see cref="ScriptMemoryQuotaExceededException"/> to throw to the caller.</returns>
    private ScriptMemoryQuotaExceededException HandleCrossIsolateMemoryFailure(
        Guid ownerScriptId,
        ScriptIsolateInstance ownerIsolate,
        Exception exception)
    {
        if (this._logger is not null)
        {
            LogMemoryFailureWarning(this._logger, this._workspaceId, ownerScriptId, ownerIsolate.ScriptPath, exception);
        }

        this.UnloadScriptCore(ownerScriptId);
        _ = this.AuditWorkspaceMemoryCore(offendingScriptId: null);

        return exception is ScriptMemoryQuotaExceededException quotaException
            ? quotaException
            : new ScriptMemoryQuotaExceededException(
                $"Cross-isolate ClearScript RAM usage exceeded Tier 1 MaxClearScriptTotalRamBytes ({this.BaseRamQuotaBytes} bytes): {exception.Message}",
                exception);
    }

    /// <summary>
    /// Unloads a specific script isolate, removing all <c>$</c> exports and <c>$.bind</c>/<c>$.on</c> handlers it owns.
    /// </summary>
    /// <param name="scriptId">The script identifier to unload.</param>
    /// <returns>A completed <see cref="ValueTask"/>.</returns>
    public ValueTask UnloadScriptAsync(Guid scriptId)
    {
        this.UnloadScriptCore(scriptId);
        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Synchronously unregisters, disposes, and detaches <c>$</c> exports and event bindings for <paramref name="scriptId"/>.
    /// </summary>
    /// <param name="scriptId">The script identifier to unload.</param>
    private void UnloadScriptCore(Guid scriptId)
    {
        this._executionTracker.UnregisterScriptIsolate(this._workspaceId, scriptId);

        if (this._isolates.TryRemove(scriptId, out ScriptIsolateInstance? isolate))
        {
            _ = this._scriptIdsByPath.TryRemove(isolate.ScriptPath, out _);
            isolate.Dispose();
        }

        foreach (KeyValuePair<string, DollarRegistryEntry> kvp in this._dollarExports)
        {
            if (kvp.Value.OwnerScriptId == scriptId)
            {
                _ = this._dollarExports.TryRemove(kvp.Key, out _);
            }
        }

        lock (this._bindingsLock)
        {
            foreach (List<ScriptEventBinding> list in this._eventBindings.Values)
            {
                _ = list.RemoveAll(b => b.OwnerScriptId == scriptId);
            }
        }
    }

    /// <summary>
    /// Returns snapshots of all currently loaded isolates in this workspace.
    /// </summary>
    internal IReadOnlyList<ScriptIsolateInstance> GetLoadedIsolates() => [.. this._isolates.Values];

    /// <summary>
    /// Unloads and disposes all loaded script isolates in this workspace.
    /// </summary>
    public async ValueTask UnloadAllAsync()
    {
        List<Guid> ids = [.. this._isolates.Keys];
        foreach (Guid id in ids)
        {
            await this.UnloadScriptAsync(id).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await this.UnloadAllAsync().ConfigureAwait(false);
        this._loadLock.Dispose();
        this._executionConcurrencyGate.Dispose();
    }

    /// <summary>
    /// Loads a script into its own isolated <see cref="ScriptIsolateInstance"/> while holding <see cref="_loadLock"/> (or re-entrantly from <c>require</c>).
    /// </summary>
    private async ValueTask<ScriptIsolateInstance> LoadScriptCoreUnlockedAsync(
        WorkspaceScript script,
        ScriptLifecycleMode lifecycleMode,
        CancellationToken cancellationToken)
    {
        long baseQuota = this.BaseRamQuotaBytes;
        long burstQuota = Math.Max(0L, this.BurstRamQuotaBytes);
        nuint baseRemaining = WorkspaceV8MemoryGovernor.ComputeNextIsolateHeapLimit(this._isolates.Values, baseQuota);
        long logicalInitialCeiling = WorkspaceV8MemoryGovernor.SaturatingAdd((long)baseRemaining, burstQuota);
        long clearScriptInitialMaxHeap = WorkspaceV8MemoryGovernor.ComputeClearScriptMaxRuntimeHeapBytes(
            logicalInitialCeiling,
            currentTotalHeapBytes: 0L,
            isolateWithinLogicalCeiling: false);
        nuint initialMaxHeap = (nuint)Math.Max(1L, clearScriptInitialMaxHeap);

        ScopedDollarProxy dollarProxy = new(this, script.Id);
        ScriptContextObject contextObject = new(
            this._workspaceId,
            this._keyValueStore,
            this._safeExternalHttpClient,
            this._outboundChatDispatcher,
            this._logger);

        BoundNamespaceProxy? twitchProxy = this._twitchSessionProvider is not null
            ? new BoundNamespaceProxy(() => this.AcquireSessionSync(cancellationToken))
            : null;

        YouTubeNamespaceProxy? youTubeProxy = this._youTubeScriptVideoProvider is not null
            ? new YouTubeNamespaceProxy(this._workspaceId, this._youTubeScriptVideoProvider)
            : null;

        object? RequireSync(string rawPath) => this.RequireLibrarySync(rawPath, lifecycleMode, cancellationToken);
        Task<object?> ImportAsync(string rawPath) => Task.FromResult<object?>(this.RequireLibrarySync(rawPath, lifecycleMode, cancellationToken));

        ScriptIsolateInstance isolate = new(
            this._workspaceId,
            script,
            lifecycleMode,
            baseQuota,
            initialMaxHeap,
            dollarProxy,
            contextObject,
            twitchProxy,
            RequireSync,
            ImportAsync,
            this._timeProvider,
            burstQuota,
            onTimeout: occurredAtUtc => this._executionTracker.RecordScriptTimeout(this._workspaceId, script.Id, occurredAtUtc),
            youTubeProxy: youTubeProxy);

        this._isolates[script.Id] = isolate;
        this._scriptIdsByPath[script.Path] = script.Id;

        this._executionTracker.RegisterScriptIsolate(
            this._workspaceId,
            script.Id,
            () => isolate.IsDisposed
                ? null
                : isolate.ToSnapshot(this.GetExportsForScript(script.Id), this.GetBoundEventsForScript(script.Id)),
            _ => this.UnloadScriptAsync(script.Id));

        try
        {
            _ = Interlocked.Increment(ref this._activeExecutionReservations);
            try
            {
                this.ApplyActiveExecutionCeiling();
                await isolate
                    .ExecuteInitialLoadAsync(script.Code, this._executionTimeout, cancellationToken)
                    .ConfigureAwait(false);
            }
            finally
            {
                _ = Interlocked.Decrement(ref this._activeExecutionReservations);
            }

            (bool offendingEvicted, _) = this.AuditWorkspaceMemoryCore(offendingScriptId: script.Id);
            return offendingEvicted || !this._isolates.ContainsKey(script.Id)
                ? throw new ScriptMemoryQuotaExceededException(
                    $"Workspace ClearScript RAM usage exceeded Tier 1 MaxClearScriptTotalRamBytes ({baseQuota} bytes) after garbage collection.")
                : isolate;
        }
        catch (Exception ex) when (IsMemoryOrHeapException(ex))
        {
            if (this._logger is not null)
            {
                LogMemoryFailureWarning(this._logger, this._workspaceId, script.Id, script.Path, ex);
            }

            this.UnloadScriptCore(script.Id);
            if (ex is ScriptMemoryQuotaExceededException)
            {
                throw;
            }

            throw new ScriptMemoryQuotaExceededException(
                $"Workspace ClearScript RAM usage exceeded Tier 1 MaxClearScriptTotalRamBytes ({baseQuota} bytes): {ex.Message}",
                ex);
        }
        catch
        {
            this.UnloadScriptCore(script.Id);
            throw;
        }
    }

    /// <summary>
    /// Implements secure VFS <c>require("lib/myLibrary.js")</c> / <c>importScript(...)</c>, loading each library once into its own isolate.
    /// </summary>
    private ScopedDollarProxy RequireLibrarySync(string rawPath, ScriptLifecycleMode defaultMode, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawPath);

        string normalized = NormalizePath(rawPath);
        if (this._scriptIdsByPath.TryGetValue(normalized, out Guid loadedId)
            && this._isolates.TryGetValue(loadedId, out ScriptIsolateInstance? alreadyLoaded)
            && !alreadyLoaded.IsDisposed)
        {
            return new ScopedDollarProxy(this, loadedId);
        }

        HashSet<string> activeStack = _requireStack.Value ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!activeStack.Add(normalized))
        {
            throw new InvalidOperationException($"Circular require() dependency detected for '{normalized}'.");
        }

        HashSet<string>? prevStack = _requireStack.Value;
        _requireStack.Value = activeStack;
        try
        {
            WorkspaceScript library = this._scriptStore
                .GetByPathAsync(this._workspaceId, normalized, cancellationToken)
                .AsTask()
                .GetAwaiter()
                .GetResult()
                ?? throw new FileNotFoundException($"Workspace VFS script '{normalized}' was not found.", normalized);

            if (!library.IsEnabled)
            {
                throw new InvalidOperationException($"Workspace VFS script '{normalized}' is disabled.");
            }

            ScriptIsolateInstance loaded = this.LoadScriptCoreUnlockedAsync(
                library,
                library.IsPermanentlyLoaded ? ScriptLifecycleMode.PermanentResident : defaultMode,
                cancellationToken).AsTask().GetAwaiter().GetResult();

            return new ScopedDollarProxy(this, loaded.ScriptId);
        }
        finally
        {
            _ = activeStack.Remove(normalized);
            _requireStack.Value = prevStack;
        }
    }

    /// <summary>
    /// Acquires a <see cref="TwitchSession"/> for <see cref="BoundNamespaceProxy"/> using the active scoped lease when available.
    /// </summary>
    private TwitchSession AcquireSessionSync(CancellationToken cancellationToken)
    {
        if (this._activeTwitchSession.Value is TwitchSession active)
        {
            return active;
        }

        if (this._twitchSessionProvider is null)
        {
            return TwitchSession.Empty;
        }

        ITwitchSessionLease? lease = this._twitchSessionProvider
            .AcquireSessionAsync(this._workspaceId, cancellationToken)
            .AsTask()
            .GetAwaiter()
            .GetResult();

        return lease?.Session ?? TwitchSession.Empty;
    }

    private IReadOnlyList<string> GetExportsForScript(Guid scriptId) =>
        [.. this._dollarExports
            .Where(kvp => kvp.Value.OwnerScriptId == scriptId)
            .Select(static kvp => kvp.Key)
            .OrderBy(static k => k, StringComparer.Ordinal)];

    private IReadOnlyList<string> GetBoundEventsForScript(Guid scriptId)
    {
        lock (this._bindingsLock)
        {
            return [.. this._eventBindings
                .Where(kvp => kvp.Value.Any(b => b.OwnerScriptId == scriptId))
                .Select(static kvp => kvp.Key)
                .OrderBy(static k => k, StringComparer.OrdinalIgnoreCase)];
        }
    }

    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Workspace VFS paths are normalized to lowercase invariant.")]
    private static string NormalizePath(string rawPath)
    {
        string normalized = rawPath.Trim().Replace('\\', '/').TrimStart('/');
        string[] segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        foreach (string segment in segments)
        {
            if (segment is "." or "..")
            {
                throw new ArgumentException($"Script path '{rawPath}' contains disallowed traversal segments.", nameof(rawPath));
            }
        }

        return string.Join('/', segments).ToLowerInvariant();
    }

    /// <summary>
    /// Applies active execution heap ceiling (<c>base + burst</c>) across loaded isolates before running JavaScript.
    /// </summary>
    private void ApplyActiveExecutionCeiling()
    {
        lock (this._memoryAuditLock)
        {
            WorkspaceV8MemoryGovernor.ClampIsolateHeapLimits(
                this._isolates.Values,
                this.BaseRamQuotaBytes,
                this.BurstRamQuotaBytes,
                hasActiveExecution: true);
        }
    }

    /// <summary>
    /// Synchronously audits workspace V8 memory, triggers exhaustive GC on over-base usage, records burst reclaim telemetry,
    /// and unloads any isolates returned by <see cref="WorkspaceV8MemoryGovernor.AuditWorkspaceQuota"/>.
    /// </summary>
    /// <param name="offendingScriptId">Optional offending script identifier to prioritize if eviction is required.</param>
    /// <returns>A tuple indicating whether <paramref name="offendingScriptId"/> was evicted and the total number of evicted isolates.</returns>
    private (bool OffendingEvicted, int EvictedCount) AuditWorkspaceMemoryCore(Guid? offendingScriptId)
    {
        lock (this._memoryAuditLock)
        {
            bool hasActive = this.HasActiveExecution;
            WorkspaceMemoryAuditResult audit = WorkspaceV8MemoryGovernor.AuditWorkspaceQuota(
                this._isolates.Values,
                this.BaseRamQuotaBytes,
                this.BurstRamQuotaBytes,
                hasActive,
                offendingScriptId);

            if (audit.BurstReclaimed)
            {
                ScriptIsolateInstance? target = offendingScriptId.HasValue
                    && this._isolates.TryGetValue(offendingScriptId.Value, out ScriptIsolateInstance? offending)
                    && !offending.IsDisposed
                    ? offending
                    : this._isolates.Values
                        .Where(static i => !i.IsDisposed)
                        .OrderByDescending(static i => i.GetUsedHeapBytes())
                        .FirstOrDefault();
                if (target is not null)
                {
                    target.RecordBurstReclaim();
                    this._executionTracker.RecordScriptBurstReclaim(this._workspaceId, target.ScriptId);
                }
            }

            if (audit.IsolatesToEvict.Count == 0)
            {
                return (false, 0);
            }

            bool offendingEvicted = false;
            foreach (ScriptIsolateInstance candidate in audit.IsolatesToEvict)
            {
                if (offendingScriptId.HasValue && candidate.ScriptId == offendingScriptId.Value)
                {
                    offendingEvicted = true;
                }

                if (this._logger is not null)
                {
                    LogQuotaEvictionWarning(
                        this._logger,
                        this._workspaceId,
                        candidate.ScriptId,
                        candidate.ScriptPath,
                        audit.TotalUsedHeapBytes,
                        audit.EffectiveCeilingBytes);
                }

                this.UnloadScriptCore(candidate.ScriptId);
            }

            return (offendingEvicted, audit.IsolatesToEvict.Count);
        }
    }

    /// <summary>
    /// Determines whether <paramref name="ex"/> represents an out-of-memory or V8 heap-quota failure.
    /// </summary>
    /// <param name="ex">The caught exception.</param>
    /// <returns><see langword="true"/> if <paramref name="ex"/> indicates a memory or V8 heap limit failure.</returns>
    private static bool IsMemoryOrHeapException(Exception ex) =>
        ex is ScriptMemoryQuotaExceededException or OutOfMemoryException
        || (ex is ScriptEngineException scriptEx && IsHeapQuotaV8Exception(scriptEx));

    /// <summary>
    /// Determines whether a <see cref="ScriptEngineException"/> indicates V8 heap limit exhaustion.
    /// </summary>
    /// <param name="ex">The ClearScript exception.</param>
    /// <returns><see langword="true"/> when the exception indicates V8 heap or memory exhaustion.</returns>
    private static bool IsHeapQuotaV8Exception(ScriptEngineException ex) =>
        ex.InnerException is OutOfMemoryException
        || ContainsMemoryIndicator(ex.Message)
        || ContainsMemoryIndicator(ex.ErrorDetails);

    /// <summary>
    /// Checks a diagnostic string for V8 heap/memory exhaustion indicators.
    /// </summary>
    /// <param name="text">Diagnostic message or error details.</param>
    /// <returns><see langword="true"/> when memory/heap exhaustion markers are present.</returns>
    private static bool ContainsMemoryIndicator(string? text) =>
        !string.IsNullOrWhiteSpace(text)
        && (text.Contains("heap", StringComparison.OrdinalIgnoreCase)
            || text.Contains("memory", StringComparison.OrdinalIgnoreCase)
            || text.Contains("allocation failed", StringComparison.OrdinalIgnoreCase)
            || text.Contains("script exception is pending", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Logs a warning when a script isolate is unloaded due to an OOM or V8 heap-quota violation.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Unloaded ClearScript isolate {ScriptId} ({ScriptPath}) in workspace {WorkspaceId} after V8 heap/memory failure.")]
    private static partial void LogMemoryFailureWarning(ILogger logger, Guid workspaceId, Guid scriptId, string scriptPath, Exception exception);

    /// <summary>
    /// Logs a warning when a script isolate is evicted after retaining heap above the workspace quota post-GC.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Evicted ClearScript isolate {ScriptId} ({ScriptPath}) in workspace {WorkspaceId}: retained workspace heap ({UsedBytes} bytes) exceeded ceiling ({CeilingBytes} bytes) after exhaustive GC.")]
    private static partial void LogQuotaEvictionWarning(ILogger logger, Guid workspaceId, Guid scriptId, string scriptPath, long usedBytes, long ceilingBytes);

    /// <summary>
    /// Logs a warning when an event handler execution fails in one isolate while remaining isolates continue.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "ClearScript isolate {ScriptId} in workspace {WorkspaceId} failed handling event '{EventName}'.")]
    private static partial void LogEventHandlerFailureWarning(ILogger logger, Guid workspaceId, Guid scriptId, string eventName, Exception exception);

    private static bool IsCallableScriptObject(ScriptObject scriptObj)
    {
        try
        {
            return scriptObj.GetProperty("call") is ScriptObject;
        }
        catch (ScriptEngineException)
        {
            return false;
        }
    }

    private static object? MarshalValueForIsolate(object? value, ScriptIsolateInstance targetIsolate)
    {
        if (value is null or Undefined)
        {
            return null;
        }

        if (value is string or bool or int or long or float or double or decimal)
        {
            return value;
        }

        if (value is ScriptObject scriptObject)
        {
            Dictionary<string, object?> map = new(StringComparer.Ordinal);
            foreach (string prop in scriptObject.PropertyNames)
            {
                map[prop] = scriptObject.GetProperty(prop);
            }

            return targetIsolate.ToScriptValue(map);
        }

        return targetIsolate.ToScriptValue(value);
    }

    private sealed record DollarRegistryEntry(Guid OwnerScriptId, object? ExposedValue, object? RawValue);

    private sealed record ScriptEventBinding(Guid OwnerScriptId, string EventName, ScriptObject Handler);
}
