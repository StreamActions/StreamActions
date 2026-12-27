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
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StreamActions.Core.Actions;
using StreamActions.Core.Commands;
using StreamActions.Core.Configuration;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Scripting;
using StreamActions.Core.Workspaces;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Scripting.Runtime;

/// <summary>
/// Manages per-workspace ClearScript V8 environments, host disable switch and Tier 1 permission enforcement,
/// and automatic stream-session / idle / persistent resident script unloading lifecycles.
/// </summary>
public sealed partial class ClearScriptRuntimeService : BackgroundService, IRunJsActionExecutor
{
    /// <summary>
    /// Feature-check actor identity for workspace-level ClearScript permissions.
    /// </summary>
    private static readonly PlatformUserIdentity _workspaceFeatureActor = new(
        "core",
        "workspace-scripting",
        "workspace-scripting",
        PlatformUserDesignations.Broadcaster);

    private readonly IWorkspaceScriptStore _scriptStore;
    private readonly IWorkspaceKeyValueStore _keyValueStore;
    private readonly IRuntimeExecutionTracker _executionTracker;
    private readonly IOptions<BootstrapOptions> _bootstrapOptions;
    private readonly IStreamStatusProvider? _streamStatusProvider;
    private readonly IInstanceSettingsService? _instanceSettingsService;
    private readonly ISafeExternalHttpClient? _safeExternalHttpClient;
    private readonly IOutboundChatDispatcher? _outboundChatDispatcher;
    private readonly ITwitchSessionLeaseProvider? _twitchSessionProvider;

    /// <summary>
    /// Optional YouTube script video provider.
    /// </summary>
    private readonly IYouTubeScriptVideoProvider? _youTubeScriptVideoProvider;
    private readonly IServiceScopeFactory? _scopeFactory;
    private readonly IWorkspaceStore? _workspaceStore;
    private readonly IPermissionService? _permissionServiceOverride;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ClearScriptRuntimeService>? _logger;

    /// <summary>
    /// Provider returning host process memory statistics for global cap and memory-pressure checks.
    /// </summary>
    private readonly Func<ProcessMemorySnapshot> _memorySnapshotProvider;

    private readonly ConcurrentDictionary<Guid, WorkspaceScriptEnvironment> _environments = new();
    private readonly ConcurrentDictionary<Guid, WorkspaceStreamTracker> _streamTrackers = new();
    private readonly SemaphoreSlim _processConcurrencyCap = new(16, 16);

    /// <summary>
    /// Cumulative count of isolates shed across all workspaces due to global cap or host memory pressure.
    /// </summary>
    private long _totalShedCount;

    /// <summary>
    /// Initializes a new instance of the <see cref="ClearScriptRuntimeService"/> class for dependency injection.
    /// </summary>
    [ActivatorUtilitiesConstructor]
    public ClearScriptRuntimeService(
        IWorkspaceScriptStore scriptStore,
        IWorkspaceKeyValueStore keyValueStore,
        IRuntimeExecutionTracker executionTracker,
        IOptions<BootstrapOptions> bootstrapOptions,
        IStreamStatusProvider? streamStatusProvider = null,
        IInstanceSettingsService? instanceSettingsService = null,
        ISafeExternalHttpClient? safeExternalHttpClient = null,
        IOutboundChatDispatcher? outboundChatDispatcher = null,
        ITwitchSessionLeaseProvider? twitchSessionProvider = null,
        IServiceScopeFactory? scopeFactory = null,
        TimeProvider? timeProvider = null,
        ILogger<ClearScriptRuntimeService>? logger = null,
        IYouTubeScriptVideoProvider? youTubeScriptVideoProvider = null,
        IWorkspaceStore? workspaceStore = null)
        : this(
            scriptStore,
            keyValueStore,
            executionTracker,
            bootstrapOptions,
            permissionServiceOverride: null,
            streamStatusProvider,
            instanceSettingsService,
            safeExternalHttpClient,
            outboundChatDispatcher,
            twitchSessionProvider,
            scopeFactory,
            timeProvider,
            logger,
            memorySnapshotProvider: null,
            youTubeScriptVideoProvider: youTubeScriptVideoProvider,
            workspaceStore: workspaceStore)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ClearScriptRuntimeService"/> class with explicit test overrides.
    /// </summary>
    internal ClearScriptRuntimeService(
        IWorkspaceScriptStore scriptStore,
        IWorkspaceKeyValueStore keyValueStore,
        IRuntimeExecutionTracker executionTracker,
        IOptions<BootstrapOptions> bootstrapOptions,
        IPermissionService? permissionServiceOverride,
        IStreamStatusProvider? streamStatusProvider = null,
        IInstanceSettingsService? instanceSettingsService = null,
        ISafeExternalHttpClient? safeExternalHttpClient = null,
        IOutboundChatDispatcher? outboundChatDispatcher = null,
        ITwitchSessionLeaseProvider? twitchSessionProvider = null,
        IServiceScopeFactory? scopeFactory = null,
        TimeProvider? timeProvider = null,
        ILogger<ClearScriptRuntimeService>? logger = null,
        Func<ProcessMemorySnapshot>? memorySnapshotProvider = null,
        IYouTubeScriptVideoProvider? youTubeScriptVideoProvider = null,
        IWorkspaceStore? workspaceStore = null)
    {
        ArgumentNullException.ThrowIfNull(scriptStore);
        ArgumentNullException.ThrowIfNull(keyValueStore);
        ArgumentNullException.ThrowIfNull(executionTracker);
        ArgumentNullException.ThrowIfNull(bootstrapOptions);

        this._scriptStore = scriptStore;
        this._keyValueStore = keyValueStore;
        this._executionTracker = executionTracker;
        this._bootstrapOptions = bootstrapOptions;
        this._permissionServiceOverride = permissionServiceOverride;
        this._streamStatusProvider = streamStatusProvider;
        this._instanceSettingsService = instanceSettingsService;
        this._safeExternalHttpClient = safeExternalHttpClient;
        this._outboundChatDispatcher = outboundChatDispatcher;
        this._twitchSessionProvider = twitchSessionProvider;
        this._youTubeScriptVideoProvider = youTubeScriptVideoProvider;
        this._scopeFactory = scopeFactory;
        this._workspaceStore = workspaceStore;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger;
        this._memorySnapshotProvider = memorySnapshotProvider ?? ProcessMemorySnapshot.CaptureFromGc;
    }

    /// <inheritdoc/>
    public async ValueTask<ScriptExecutionResult> ExecuteScriptAsync(
        ScriptExecutionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (this.IsClearScriptHostDisabled())
        {
            return new ScriptExecutionResult(false, ErrorMessage: "ClearScript execution is disabled by host security configuration (Security:DisableClearScript).");
        }

        AsyncServiceScope? ownedScope = this._scopeFactory?.CreateAsyncScope();
        try
        {
            IPermissionService? permissionService = this._permissionServiceOverride
                ?? ownedScope?.ServiceProvider.GetService<IPermissionService>();

            if (!await IsWorkspaceScriptingAllowedAsync(request.WorkspaceId, permissionService, cancellationToken).ConfigureAwait(false))
            {
                return new ScriptExecutionResult(false, ErrorMessage: "Workspace does not have permission 'feature.scripting.clearscript'.");
            }

            WorkspaceScript? script = await this._scriptStore
                .GetByIdAsync(request.WorkspaceId, request.ScriptId, cancellationToken)
                .ConfigureAwait(false);

            if (script is null || !script.IsEnabled)
            {
                return new ScriptExecutionResult(false, ErrorMessage: "Requested script was not found or is disabled.");
            }

            ScriptLifecycleMode lifecycleMode = await this.ResolveLifecycleModeAsync(
                request.WorkspaceId,
                script,
                permissionService,
                cancellationToken).ConfigureAwait(false);

            WorkspaceScriptEnvironment environment = await this.GetOrCreateEnvironmentAsync(
                request.WorkspaceId,
                permissionService,
                cancellationToken).ConfigureAwait(false);

            ScriptExecutionRequest effectiveRequest = await this.PopulateDefaultPlatformRouteAsync(
                request,
                ownedScope,
                cancellationToken).ConfigureAwait(false);

            await this._processConcurrencyCap.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                return await environment
                    .ExecuteScriptAsync(script, lifecycleMode, effectiveRequest, cancellationToken)
                    .ConfigureAwait(false);
            }
            finally
            {
                _ = this._processConcurrencyCap.Release();
            }
        }
        finally
        {
            if (ownedScope.HasValue)
            {
                await ownedScope.Value.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc/>
    public async ValueTask<int> DispatchEventAsync(
        ScriptEventDispatchRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (this.IsClearScriptHostDisabled())
        {
            return 0;
        }

        if (string.Equals(request.EventName, "streamOffline", StringComparison.OrdinalIgnoreCase))
        {
            this.RecordStreamStatusChange(request.WorkspaceId, isLive: false);
        }
        else if (string.Equals(request.EventName, "streamOnline", StringComparison.OrdinalIgnoreCase))
        {
            this.RecordStreamStatusChange(request.WorkspaceId, isLive: true);
        }

        AsyncServiceScope? ownedScope = this._scopeFactory?.CreateAsyncScope();
        try
        {
            IPermissionService? permissionService = this._permissionServiceOverride
                ?? ownedScope?.ServiceProvider.GetService<IPermissionService>();

            if (!await IsWorkspaceScriptingAllowedAsync(request.WorkspaceId, permissionService, cancellationToken).ConfigureAwait(false))
            {
                return 0;
            }

            WorkspaceScriptEnvironment environment = await this.GetOrCreateEnvironmentAsync(
                request.WorkspaceId,
                permissionService,
                cancellationToken).ConfigureAwait(false);

            if (request.TargetScriptId.HasValue)
            {
                WorkspaceScript? targetScript = await this._scriptStore
                    .GetByIdAsync(request.WorkspaceId, request.TargetScriptId.Value, cancellationToken)
                    .ConfigureAwait(false);

                if (targetScript is not null && targetScript.IsEnabled)
                {
                    ScriptLifecycleMode mode = await this.ResolveLifecycleModeAsync(
                        request.WorkspaceId,
                        targetScript,
                        permissionService,
                        cancellationToken).ConfigureAwait(false);

                    _ = await environment
                        .EnsureScriptLoadedAsync(targetScript, mode, cancellationToken: cancellationToken)
                        .ConfigureAwait(false);
                }
            }
            else
            {
                IReadOnlyList<WorkspaceScript> scripts = await this._scriptStore
                    .GetScriptsAsync(request.WorkspaceId, cancellationToken)
                    .ConfigureAwait(false);

                foreach (WorkspaceScript script in scripts)
                {
                    if (!script.IsEnabled || !script.IsPermanentlyLoaded)
                    {
                        continue;
                    }

                    ScriptLifecycleMode mode = await this.ResolveLifecycleModeAsync(
                        request.WorkspaceId,
                        script,
                        permissionService,
                        cancellationToken).ConfigureAwait(false);

                    if (mode == ScriptLifecycleMode.PermanentResident)
                    {
                        _ = await environment
                            .EnsureScriptLoadedAsync(script, mode, cancellationToken: cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
            }

            await this._processConcurrencyCap.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                return await environment.DispatchEventAsync(request, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _ = this._processConcurrencyCap.Release();
            }
        }
        finally
        {
            if (ownedScope.HasValue)
            {
                await ownedScope.Value.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc/>
    public async ValueTask<ScriptExecutionResult> DispatchCommandAsync(
        ICommandInvocation invocation,
        WorkspaceScript script,
        ScriptCommandRegistration registration,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(invocation);
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(registration);

        if (this.IsClearScriptHostDisabled())
        {
            return new ScriptExecutionResult(false, ErrorMessage: "ClearScript execution is disabled by host security configuration.");
        }

        AsyncServiceScope? ownedScope = this._scopeFactory?.CreateAsyncScope();
        try
        {
            IPermissionService? permissionService = this._permissionServiceOverride
                ?? ownedScope?.ServiceProvider.GetService<IPermissionService>();

            if (!await IsWorkspaceScriptingAllowedAsync(invocation.WorkspaceId, permissionService, cancellationToken).ConfigureAwait(false))
            {
                return new ScriptExecutionResult(false, ErrorMessage: "Workspace does not have permission 'feature.scripting.clearscript'.");
            }

            ScriptLifecycleMode lifecycleMode = await this.ResolveLifecycleModeAsync(
                invocation.WorkspaceId,
                script,
                permissionService,
                cancellationToken).ConfigureAwait(false);

            WorkspaceScriptEnvironment environment = await this.GetOrCreateEnvironmentAsync(
                invocation.WorkspaceId,
                permissionService,
                cancellationToken).ConfigureAwait(false);

            _ = await environment
                .EnsureScriptLoadedAsync(script, lifecycleMode, cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            string normalizedTrigger = BuiltInCommandRegistry.NormalizeTrigger(registration.Trigger);
            Dictionary<string, object?> payload = new(StringComparer.Ordinal)
            {
                ["command"] = normalizedTrigger,
                ["args"] = invocation.Arguments,
                ["rawArgs"] = invocation.RawArguments,
                ["sender"] = invocation.Sender.Username,
                ["senderDisplayName"] = invocation.Sender.DisplayName,
                ["senderId"] = invocation.Sender.PlatformUserId,
                ["platformId"] = invocation.PlatformId,
            };

            string channelId = (invocation as IChatMessage)?.Channel.ChannelId ?? string.Empty;
            int invoked = await environment.DispatchEventAsync(
                new ScriptEventDispatchRequest(
                    invocation.WorkspaceId,
                    "command",
                    payload,
                    invocation.PlatformId,
                    channelId,
                    TargetScriptId: script.Id,
                    ActorIdentity: invocation.Sender.ToIdentity()),
                cancellationToken).ConfigureAwait(false);

            return invoked > 0
                ? new ScriptExecutionResult(true)
                : new ScriptExecutionResult(false, ErrorMessage: $"Script '{script.Path}' did not bind a handler for command '!{normalizedTrigger}'.");
        }
        finally
        {
            if (ownedScope.HasValue)
            {
                await ownedScope.Value.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Records a stream online/offline transition for automatic Rule 1 post-stream script unloading.
    /// </summary>
    public void RecordStreamStatusChange(Guid workspaceId, bool isLive)
    {
        DateTimeOffset now = this._timeProvider.GetUtcNow();
        _ = this._streamTrackers.AddOrUpdate(
            workspaceId,
            _ => new WorkspaceStreamTracker(isLive, isLive ? null : now),
            (_, existing) => isLive
                ? new WorkspaceStreamTracker(true, null)
                : existing.LastKnownLive || existing.WentOfflineAtUtc is null
                    ? new WorkspaceStreamTracker(false, now)
                    : existing);
    }

    /// <summary>
    /// Preloads all permanently resident scripts (<see cref="WorkspaceScript.IsPermanentlyLoaded"/>) whose workspaces hold <c>feature.scripting.clearscript</c> and <c>feature.scripting.clearscript.persistent</c>.
    /// </summary>
    public async ValueTask PreloadPermanentScriptsAsync(CancellationToken cancellationToken = default)
    {
        if (this.IsClearScriptHostDisabled())
        {
            return;
        }

        IReadOnlyList<WorkspaceScript> permanentScripts = await this._scriptStore
            .GetPermanentlyLoadedScriptsAsync(cancellationToken)
            .ConfigureAwait(false);

        if (permanentScripts.Count == 0)
        {
            return;
        }

        AsyncServiceScope? ownedScope = this._scopeFactory?.CreateAsyncScope();
        try
        {
            IPermissionService? permissionService = this._permissionServiceOverride
                ?? ownedScope?.ServiceProvider.GetService<IPermissionService>();

            foreach (WorkspaceScript script in permanentScripts)
            {
                if (!script.IsEnabled || !script.IsPermanentlyLoaded)
                {
                    continue;
                }

                if (!await IsWorkspaceScriptingAllowedAsync(script.WorkspaceId, permissionService, cancellationToken).ConfigureAwait(false))
                {
                    continue;
                }

                ScriptLifecycleMode mode = await this.ResolveLifecycleModeAsync(
                    script.WorkspaceId,
                    script,
                    permissionService,
                    cancellationToken).ConfigureAwait(false);

                if (mode != ScriptLifecycleMode.PermanentResident)
                {
                    continue;
                }

                WorkspaceScriptEnvironment env = await this.GetOrCreateEnvironmentAsync(
                    script.WorkspaceId,
                    permissionService,
                    cancellationToken).ConfigureAwait(false);

                _ = await env
                    .EnsureScriptLoadedAsync(script, mode, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        finally
        {
            if (ownedScope.HasValue)
            {
                await ownedScope.Value.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Evaluates Rule 1 (post-stream grace period unload) and Rule 2 (off-stream idle TTL unload) across all loaded workspace environments.
    /// </summary>
    public async ValueTask<int> EvaluateLifecycleSweepAsync(CancellationToken cancellationToken = default)
    {
        DateTimeOffset nowUtc = this._timeProvider.GetUtcNow();
        int graceMinutes = 30;
        int idleMinutes = 3;

        if (this._instanceSettingsService is not null)
        {
            InstanceSettings settings = await this._instanceSettingsService.GetAsync(cancellationToken).ConfigureAwait(false);
            if (settings.PostStreamGracePeriodMinutes >= 0)
            {
                graceMinutes = settings.PostStreamGracePeriodMinutes;
            }

            if (settings.OffStreamScriptIdleTimeoutMinutes > 0)
            {
                idleMinutes = settings.OffStreamScriptIdleTimeoutMinutes;
            }
        }

        TimeSpan postStreamGrace = TimeSpan.FromMinutes(graceMinutes);
        TimeSpan offStreamIdle = TimeSpan.FromMinutes(idleMinutes);
        int unloadedCount = 0;

        foreach (KeyValuePair<Guid, WorkspaceScriptEnvironment> entry in this._environments)
        {
            Guid workspaceId = entry.Key;
            WorkspaceScriptEnvironment env = entry.Value;
            IReadOnlyList<ScriptIsolateInstance> isolates = env.GetLoadedIsolates();
            if (isolates.Count == 0)
            {
                continue;
            }

            bool isLive = await this.RefreshStreamStatusAsync(workspaceId, nowUtc, cancellationToken).ConfigureAwait(false);
            if (isLive)
            {
                continue;
            }

            bool withinGrace = this._streamTrackers.TryGetValue(workspaceId, out WorkspaceStreamTracker? tracker)
                && tracker.WentOfflineAtUtc.HasValue
                && (nowUtc - tracker.WentOfflineAtUtc.Value) <= postStreamGrace;

            foreach (ScriptIsolateInstance isolate in isolates)
            {
                if (isolate.LifecycleMode == ScriptLifecycleMode.PermanentResident)
                {
                    continue;
                }

                if (isolate.LifecycleMode == ScriptLifecycleMode.StreamSession && !withinGrace)
                {
                    await env.UnloadScriptAsync(isolate.ScriptId).ConfigureAwait(false);
                    unloadedCount++;
                    continue;
                }

                if (isolate.LifecycleMode == ScriptLifecycleMode.EventOnDemand
                    && !withinGrace
                    && (nowUtc - isolate.LastActivityAtUtc) >= offStreamIdle)
                {
                    await env.UnloadScriptAsync(isolate.ScriptId).ConfigureAwait(false);
                    unloadedCount++;
                }
            }
        }

        return unloadedCount;
    }

    /// <summary>
    /// Executes an aggregate workspace V8 memory audit across all loaded environments followed by global cap and host memory-pressure evaluation.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The total number of isolates evicted or shed during this pass.</returns>
    public async ValueTask<int> EvaluateMemoryAuditAndPressureAsync(CancellationToken cancellationToken = default)
    {
        int auditedEvictions = await this.EvaluateWorkspaceMemoryAuditsAsync(cancellationToken).ConfigureAwait(false);
        int shedCount = await this.EvaluateMemoryPressureAsync(cancellationToken).ConfigureAwait(false);
        return auditedEvictions + shedCount;
    }

    /// <summary>
    /// Runs aggregate RAM audits across every workspace environment.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The total number of over-quota isolates evicted across all workspaces.</returns>
    internal async ValueTask<int> EvaluateWorkspaceMemoryAuditsAsync(CancellationToken cancellationToken = default)
    {
        int evicted = 0;
        foreach (WorkspaceScriptEnvironment env in this._environments.Values)
        {
            evicted += await env.AuditWorkspaceMemoryAsync(cancellationToken).ConfigureAwait(false);
        }

        return evicted;
    }

    /// <summary>
    /// Evaluates global ClearScript RAM cap and host process memory-pressure high-watermark triggers,
    /// shedding isolates in deterministic priority order until below the safe low-watermark.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The number of isolates shed during this evaluation.</returns>
    internal async ValueTask<int> EvaluateMemoryPressureAsync(CancellationToken cancellationToken = default)
    {
        long? maxGlobalRamBytes = null;
        int maxGlobalRamPercent = 25;
        int highWatermarkPercent = 85;

        if (this._instanceSettingsService is not null)
        {
            InstanceSettings settings = await this._instanceSettingsService.GetAsync(cancellationToken).ConfigureAwait(false);
            if (settings.MaxGlobalClearScriptRamBytes is > 0)
            {
                maxGlobalRamBytes = settings.MaxGlobalClearScriptRamBytes;
            }

            if (settings.MaxGlobalClearScriptRamPercent > 0)
            {
                maxGlobalRamPercent = Math.Clamp(settings.MaxGlobalClearScriptRamPercent, 1, 90);
            }

            if (settings.ClearScriptMemoryPressureHighWatermarkPercent > 0)
            {
                highWatermarkPercent = Math.Clamp(settings.ClearScriptMemoryPressureHighWatermarkPercent, 50, 95);
            }
        }

        ProcessMemorySnapshot snapshot = this._memorySnapshotProvider();
        long globalCapBytes = maxGlobalRamBytes is > 0
            ? maxGlobalRamBytes.Value
            : snapshot.TotalAvailableMemoryBytes > 0
                ? (long)(snapshot.TotalAvailableMemoryBytes * (maxGlobalRamPercent / 100.0))
                : 0L;

        long percentPressureThreshold = snapshot.TotalAvailableMemoryBytes > 0
            ? (long)(snapshot.TotalAvailableMemoryBytes * (highWatermarkPercent / 100.0))
            : 0L;

        bool percentPressure = percentPressureThreshold > 0 && snapshot.MemoryLoadBytes >= percentPressureThreshold;
        bool gcPressure = snapshot.HighMemoryLoadThresholdBytes > 0 && snapshot.MemoryLoadBytes >= snapshot.HighMemoryLoadThresholdBytes;
        bool isProcessMemoryPressure = percentPressure || gcPressure;

        List<SheddingCandidate> candidates = [];
        long totalUsedHeapBytes = 0;
        foreach (WorkspaceScriptEnvironment env in this._environments.Values)
        {
            foreach (ScriptIsolateInstance isolate in env.GetLoadedIsolates())
            {
                if (isolate.IsDisposed)
                {
                    continue;
                }

                long used = isolate.GetUsedHeapBytes();
                totalUsedHeapBytes += used;
                int tier = isolate.IsExecuting
                    ? 3
                    : isolate.LifecycleMode == ScriptLifecycleMode.PermanentResident
                        ? 2
                        : 1;
                candidates.Add(new SheddingCandidate(env, isolate, used, tier));
            }
        }

        bool globalCapExceeded = globalCapBytes > 0 && totalUsedHeapBytes > globalCapBytes;
        bool isUnderPressure = globalCapExceeded || isProcessMemoryPressure;

        long safeGlobalLowWatermark = globalCapBytes > 0 ? (long)(globalCapBytes * 0.75) : 0L;
        long effectivePressureThreshold = (percentPressureThreshold, snapshot.HighMemoryLoadThresholdBytes) switch
        {
            ( > 0, > 0) => Math.Min(percentPressureThreshold, snapshot.HighMemoryLoadThresholdBytes),
            ( > 0, _) => percentPressureThreshold,
            (_, > 0) => snapshot.HighMemoryLoadThresholdBytes,
            _ => 0L,
        };
        long safePressureLowWatermark = effectivePressureThreshold > 0 ? (long)(effectivePressureThreshold * 0.75) : 0L;

        int shedNow = 0;
        if (isUnderPressure && candidates.Count > 0)
        {
            candidates.Sort(static (a, b) =>
            {
                int tierCmp = a.Tier.CompareTo(b.Tier);
                if (tierCmp != 0)
                {
                    return tierCmp;
                }

                int heapCmp = b.UsedHeapBytes.CompareTo(a.UsedHeapBytes);
                if (heapCmp != 0)
                {
                    return heapCmp;
                }

                int activityCmp = a.Isolate.LastActivityAtUtc.CompareTo(b.Isolate.LastActivityAtUtc);
                return activityCmp != 0 ? activityCmp : a.Isolate.ScriptId.CompareTo(b.Isolate.ScriptId);
            });

            string reason = globalCapExceeded && isProcessMemoryPressure
                ? "Global ClearScript RAM cap exceeded and host memory pressure high-watermark reached."
                : globalCapExceeded
                    ? "Global ClearScript RAM cap exceeded."
                    : "Host process memory-pressure high-watermark reached.";

            long remainingUsedHeap = totalUsedHeapBytes;
            long estimatedMemoryLoad = snapshot.MemoryLoadBytes;

            foreach (SheddingCandidate candidate in candidates)
            {
                bool aboveGlobal = globalCapExceeded && remainingUsedHeap > safeGlobalLowWatermark;
                bool abovePressure = isProcessMemoryPressure && estimatedMemoryLoad > safePressureLowWatermark;
                if (!aboveGlobal && !abovePressure)
                {
                    break;
                }

                candidate.Isolate.RecordMemoryPressureShed();
                this._executionTracker.RecordScriptMemoryPressureShed(
                    candidate.Isolate.WorkspaceId,
                    candidate.Isolate.ScriptId,
                    reason);
                _ = Interlocked.Increment(ref this._totalShedCount);

                if (this._logger is not null)
                {
                    LogMemoryPressureShed(
                        this._logger,
                        candidate.Isolate.WorkspaceId,
                        candidate.Isolate.ScriptId,
                        candidate.Isolate.ScriptPath,
                        candidate.Tier,
                        candidate.UsedHeapBytes,
                        reason);
                }

                await candidate.Env.UnloadScriptAsync(candidate.Isolate.ScriptId).ConfigureAwait(false);
                shedNow++;

                remainingUsedHeap = Math.Max(0L, remainingUsedHeap - candidate.UsedHeapBytes);
                estimatedMemoryLoad = Math.Max(0L, estimatedMemoryLoad - candidate.UsedHeapBytes);
                long latestLoad = this._memorySnapshotProvider().MemoryLoadBytes;
                if (latestLoad < estimatedMemoryLoad)
                {
                    estimatedMemoryLoad = latestLoad;
                }
            }
        }

        ProcessMemorySnapshot postSnapshot = this._memorySnapshotProvider();
        long postUsedHeap = 0;
        foreach (WorkspaceScriptEnvironment env in this._environments.Values)
        {
            foreach (ScriptIsolateInstance isolate in env.GetLoadedIsolates())
            {
                if (!isolate.IsDisposed)
                {
                    postUsedHeap += isolate.GetUsedHeapBytes();
                }
            }
        }

        this._executionTracker.UpdateGlobalClearScriptSummary(new GlobalClearScriptRuntimeSummary(
            TotalUsedHeapBytes: postUsedHeap,
            GlobalCapBytes: globalCapBytes,
            ProcessMemoryLoadBytes: postSnapshot.MemoryLoadBytes,
            TotalAvailableMemoryBytes: postSnapshot.TotalAvailableMemoryBytes,
            IsUnderMemoryPressure: isUnderPressure,
            TotalShedCount: Interlocked.Read(ref this._totalShedCount),
            LastEvaluatedAtUtc: this._timeProvider.GetUtcNow()));

        return shedNow;
    }

    /// <summary>
    /// Logs a warning when permanently resident ClearScript preload fails during host startup.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to preload permanently resident ClearScript scripts on startup.")]
    private static partial void LogPreloadWarning(ILogger logger, Exception exception);

    /// <summary>
    /// Logs an unexpected failure during the ClearScript lifecycle unload sweep.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Error, Message = "Error during ClearScript lifecycle unload sweep.")]
    private static partial void LogSweepError(ILogger logger, Exception exception);

    /// <summary>
    /// Logs an unexpected failure during periodic ClearScript memory audit or pressure evaluation.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Error, Message = "Error during ClearScript memory audit or pressure monitoring.")]
    private static partial void LogMemoryMonitorError(ILogger logger, Exception exception);

    /// <summary>
    /// Logs a structured warning when a ClearScript isolate is proactively shed due to memory pressure or global RAM cap exceedance.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Shed ClearScript isolate {ScriptId} ({ScriptPath}) in workspace {WorkspaceId} (Tier {Tier}, {UsedHeapBytes} bytes): {Reason}")]
    private static partial void LogMemoryPressureShed(ILogger logger, Guid workspaceId, Guid scriptId, string scriptPath, int tier, long usedHeapBytes, string reason);

    /// <inheritdoc/>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Background script lifecycle and memory monitors must survive transient exceptions.")]
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await this.PreloadPermanentScriptsAsync(stoppingToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            if (this._logger is not null)
            {
                LogPreloadWarning(this._logger, ex);
            }
        }

        Task auditLoop = this.RunPeriodicLoopAsync(
            TimeSpan.FromSeconds(2),
            this.EvaluateWorkspaceMemoryAuditsAsync,
            LogMemoryMonitorError,
            stoppingToken);

        Task pressureLoop = this.RunPeriodicLoopAsync(
            TimeSpan.FromSeconds(3),
            this.EvaluateMemoryPressureAsync,
            LogMemoryMonitorError,
            stoppingToken);

        Task lifecycleLoop = this.RunPeriodicLoopAsync(
            TimeSpan.FromSeconds(30),
            this.EvaluateLifecycleSweepAsync,
            LogSweepError,
            stoppingToken);

        await Task.WhenAll(auditLoop, pressureLoop, lifecycleLoop).ConfigureAwait(false);
    }

    /// <summary>
    /// Runs a periodic monitoring callback on the configured <see cref="TimeProvider"/> until <paramref name="stoppingToken"/> is cancelled.
    /// </summary>
    /// <param name="interval">The timer interval.</param>
    /// <param name="callback">The asynchronous work item invoked on each tick.</param>
    /// <param name="errorLogger">Logger action invoked if an unexpected exception occurs.</param>
    /// <param name="stoppingToken">Cancellation token stopping the loop cleanly on shutdown.</param>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Periodic runtime monitors must log and continue across transient errors.")]
    private async Task RunPeriodicLoopAsync(
        TimeSpan interval,
        Func<CancellationToken, ValueTask<int>> callback,
        Action<ILogger, Exception> errorLogger,
        CancellationToken stoppingToken)
    {
        using PeriodicTimer timer = new(interval, this._timeProvider);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                try
                {
                    _ = await callback(stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    if (this._logger is not null)
                    {
                        errorLogger(this._logger, ex);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Clean shutdown.
        }
    }

    /// <inheritdoc/>
    public override async void Dispose()
    {
        foreach (WorkspaceScriptEnvironment env in this._environments.Values)
        {
            await env.DisposeAsync().ConfigureAwait(false);
        }

        this._processConcurrencyCap.Dispose();
        base.Dispose();
    }

    private bool IsClearScriptHostDisabled() => this._bootstrapOptions.Value.Security.DisableClearScript;

    private static async ValueTask<bool> IsWorkspaceScriptingAllowedAsync(
        Guid workspaceId,
        IPermissionService? permissionService,
        CancellationToken cancellationToken) =>
        permissionService is null
        || await permissionService
            .IsAllowedAsync(workspaceId, _workspaceFeatureActor, BuiltInPermissionKeys.FeatureScriptingClearScript, cancellationToken)
            .ConfigureAwait(false);

    /// <summary>
    /// Populates <see cref="ScriptExecutionRequest.PlatformId"/> and <see cref="ScriptExecutionRequest.ChannelId"/> from the
    /// workspace's primary platform attachment when omitted by the caller.
    /// </summary>
    /// <param name="request">The incoming script execution request.</param>
    /// <param name="ownedScope">Optional service scope created for the request.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The original request if already populated, or a copy with workspace primary platform metadata.</returns>
    private async ValueTask<ScriptExecutionRequest> PopulateDefaultPlatformRouteAsync(
        ScriptExecutionRequest request,
        AsyncServiceScope? ownedScope,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(request.PlatformId))
        {
            return request;
        }

        IWorkspaceStore? workspaceStore = this._workspaceStore
            ?? ownedScope?.ServiceProvider.GetService<IWorkspaceStore>();
        if (workspaceStore is null || request.WorkspaceId == Guid.Empty)
        {
            return request;
        }

        Workspace? workspace = await workspaceStore.GetByIdAsync(request.WorkspaceId, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(workspace?.PrimaryPlatformId))
        {
            return request;
        }

        string primaryPlatformId = workspace.PrimaryPlatformId.Trim();
        string channelId = request.ChannelId;
        if (string.IsNullOrWhiteSpace(channelId))
        {
            WorkspacePlatform? attachment = await workspaceStore
                .GetPlatformAsync(request.WorkspaceId, primaryPlatformId, cancellationToken)
                .ConfigureAwait(false);
            channelId = attachment?.PlatformChannelId ?? string.Empty;
        }

        return new ScriptExecutionRequest
        {
            WorkspaceId = request.WorkspaceId,
            ScriptId = request.ScriptId,
            EntryFunction = request.EntryFunction,
            Arguments = request.Arguments,
            PlatformId = primaryPlatformId,
            ChannelId = channelId,
            ActorIdentity = request.ActorIdentity,
            GetFlowVariable = request.GetFlowVariable,
            SetFlowVariable = request.SetFlowVariable,
            SendChatAsync = request.SendChatAsync,
        };
    }

    private async ValueTask<ScriptLifecycleMode> ResolveLifecycleModeAsync(
        Guid workspaceId,
        WorkspaceScript script,
        IPermissionService? permissionService,
        CancellationToken cancellationToken)
    {
        if (script.IsPermanentlyLoaded && permissionService is not null)
        {
            bool persistentAllowed = await permissionService
                .IsAllowedAsync(workspaceId, _workspaceFeatureActor, BuiltInPermissionKeys.FeatureScriptingClearScriptPersistent, cancellationToken)
                .ConfigureAwait(false);

            if (persistentAllowed)
            {
                return ScriptLifecycleMode.PermanentResident;
            }
        }
        else if (script.IsPermanentlyLoaded && permissionService is null)
        {
            return ScriptLifecycleMode.PermanentResident;
        }

        bool isLive = await this.RefreshStreamStatusAsync(workspaceId, this._timeProvider.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        return isLive ? ScriptLifecycleMode.StreamSession : ScriptLifecycleMode.EventOnDemand;
    }

    private async ValueTask<bool> RefreshStreamStatusAsync(Guid workspaceId, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        bool isLive = this._streamStatusProvider is not null
            && await this._streamStatusProvider.IsStreamLiveAsync(workspaceId, platformId: null, cancellationToken).ConfigureAwait(false);

        if (isLive)
        {
            this._streamTrackers[workspaceId] = new WorkspaceStreamTracker(true, null);
            return true;
        }

        _ = this._streamTrackers.AddOrUpdate(
            workspaceId,
            _ => new WorkspaceStreamTracker(false, null),
            (_, existing) => existing.LastKnownLive
                ? new WorkspaceStreamTracker(false, nowUtc)
                : existing);

        return false;
    }

    private async ValueTask<WorkspaceScriptEnvironment> GetOrCreateEnvironmentAsync(
        Guid workspaceId,
        IPermissionService? permissionService,
        CancellationToken cancellationToken)
    {
        WorkspaceResourceQuotas quotas = permissionService is not null
            ? await permissionService.GetEffectiveResourceQuotasAsync(workspaceId, cancellationToken).ConfigureAwait(false)
            : WorkspaceResourceQuotas.DefaultBaseline;

        int timeoutSeconds = 2;
        int maxConcurrency = 4;
        if (this._instanceSettingsService is not null)
        {
            InstanceSettings settings = await this._instanceSettingsService.GetAsync(cancellationToken).ConfigureAwait(false);
            if (settings.ClearScriptExecutionTimeoutSeconds > 0)
            {
                timeoutSeconds = settings.ClearScriptExecutionTimeoutSeconds;
            }

            if (settings.ClearScriptMaxConcurrencyPerWorkspace > 0)
            {
                maxConcurrency = settings.ClearScriptMaxConcurrencyPerWorkspace;
            }
        }

        long ramQuotaBytes = quotas.EffectiveMaxClearScriptTotalRamBytes;
        long burstQuotaBytes = quotas.EffectiveMaxClearScriptBurstRamBytes;
        TimeSpan execTimeout = TimeSpan.FromSeconds(timeoutSeconds);

        if (this._environments.TryGetValue(workspaceId, out WorkspaceScriptEnvironment? existing))
        {
            existing.UpdateLimits(ramQuotaBytes, execTimeout, burstQuotaBytes);
            return existing;
        }

        WorkspaceScriptEnvironment created = new(
            workspaceId,
            this._scriptStore,
            this._keyValueStore,
            this._executionTracker,
            ramQuotaBytes,
            execTimeout,
            maxConcurrency,
            this._safeExternalHttpClient,
            this._outboundChatDispatcher,
            this._twitchSessionProvider,
            this._timeProvider,
            this._logger,
            burstQuotaBytes,
            this._youTubeScriptVideoProvider);

        if (this._environments.TryAdd(workspaceId, created))
        {
            return created;
        }

        await created.DisposeAsync().ConfigureAwait(false);
        WorkspaceScriptEnvironment winner = this._environments[workspaceId];
        winner.UpdateLimits(ramQuotaBytes, execTimeout, burstQuotaBytes);
        return winner;
    }

    /// <summary>
    /// Tracks stream online/offline state for post-stream grace window enforcement.
    /// </summary>
    /// <param name="LastKnownLive">Whether the stream was live on the last check.</param>
    /// <param name="WentOfflineAtUtc">UTC timestamp when the stream transitioned offline.</param>
    private sealed record WorkspaceStreamTracker(bool LastKnownLive, DateTimeOffset? WentOfflineAtUtc);

    /// <summary>
    /// Candidate entry evaluated during proactive memory-pressure shedding.
    /// </summary>
    /// <param name="Env">Owning workspace script environment.</param>
    /// <param name="Isolate">Candidate script isolate instance.</param>
    /// <param name="UsedHeapBytes">Current V8 used heap size in bytes.</param>
    /// <param name="Tier">Shedding priority tier (1 = idle non-persistent, 2 = idle persistent, 3 = active executing).</param>
    private sealed record SheddingCandidate(
        WorkspaceScriptEnvironment Env,
        ScriptIsolateInstance Isolate,
        long UsedHeapBytes,
        int Tier);
}

/// <summary>
/// Snapshot of host process memory utilization used for global ClearScript cap and memory-pressure evaluation.
/// </summary>
/// <param name="MemoryLoadBytes">Observed process/system memory load in bytes.</param>
/// <param name="TotalAvailableMemoryBytes">Total memory available to the GC in bytes.</param>
/// <param name="HighMemoryLoadThresholdBytes">GC high memory load threshold in bytes.</param>
internal sealed record ProcessMemorySnapshot(
    long MemoryLoadBytes,
    long TotalAvailableMemoryBytes,
    long HighMemoryLoadThresholdBytes)
{
    /// <summary>
    /// Captures a live <see cref="ProcessMemorySnapshot"/> from <see cref="GC.GetGCMemoryInfo()"/>.
    /// </summary>
    /// <returns>The captured <see cref="ProcessMemorySnapshot"/>.</returns>
    public static ProcessMemorySnapshot CaptureFromGc()
    {
        GCMemoryInfo info = GC.GetGCMemoryInfo();
        return new ProcessMemorySnapshot(
            info.MemoryLoadBytes,
            info.TotalAvailableMemoryBytes,
            info.HighMemoryLoadThresholdBytes);
    }
}
