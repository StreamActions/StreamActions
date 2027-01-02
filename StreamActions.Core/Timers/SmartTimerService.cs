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

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Core.Commands;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Platforms;
using StreamActions.Core.Templates;
using StreamActions.Core.Workspaces;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace StreamActions.Core.Timers;

/// <summary>
/// Thread-safe smart timer scheduler supporting <see cref="TimerSelectionMode.Sequential"/> rotation,
/// <see cref="TimerSelectionMode.RandomShuffle"/> shuffle-bag selection, chat line thresholds, stream/game gating,
/// universal <c>{tag}</c> evaluation, and simulcast broadcast targeting.
/// </summary>
public sealed partial class SmartTimerService : ISmartTimerService
{
    /// <summary>
    /// Optional timer repository.
    /// </summary>
    private readonly ITimerRepository? _timerRepository;

    /// <summary>
    /// Optional workspace store used to enumerate workspaces and resolve origin platform channels.
    /// </summary>
    private readonly IWorkspaceStore? _workspaceStore;

    /// <summary>
    /// Optional stream status provider for online/offline, active platforms, and game/category checks.
    /// </summary>
    private readonly IStreamStatusProvider? _streamStatusProvider;

    /// <summary>
    /// Optional outbound chat dispatcher.
    /// </summary>
    private readonly IOutboundChatDispatcher? _outboundDispatcher;

    /// <summary>
    /// Universal tag registry for template parsing and evaluation.
    /// </summary>
    private readonly ITagRegistry _tagRegistry;

    /// <summary>
    /// Time provider driving deterministic interval checks and template tags.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Optional counter store for template evaluation.
    /// </summary>
    private readonly ICounterStore? _counterStore;

    /// <summary>
    /// Optional viewer loyalty store for template evaluation.
    /// </summary>
    private readonly IViewerLoyaltyStore? _loyaltyStore;

    /// <summary>
    /// Optional workspace key-value store for template evaluation.
    /// </summary>
    private readonly IWorkspaceKeyValueStore? _keyValueStore;

    /// <summary>
    /// Optional localizer for template evaluation.
    /// </summary>
    private readonly IStreamActionsLocalizer? _localizer;

    /// <summary>
    /// Optional SSRF-hardened external HTTP client for template evaluation.
    /// </summary>
    private readonly ISafeExternalHttpClient? _safeExternalHttpClient;

    /// <summary>
    /// Optional service provider passed to <see cref="TagEvaluationContext"/>.
    /// </summary>
    private readonly IServiceProvider? _serviceProvider;

    /// <summary>
    /// Logger used for timer evaluation diagnostics.
    /// </summary>
    private readonly ILogger<SmartTimerService> _logger;

    /// <summary>
    /// Optional registered chat platform adapters used to inspect streaming capability flags.
    /// </summary>
    private readonly IEnumerable<IChatPlatform>? _platforms;

    /// <summary>
    /// Baseline timestamp captured at service construction for initial interval checks.
    /// </summary>
    private readonly DateTimeOffset _serviceStartedAtUtc;

    /// <summary>
    /// Monotonic cumulative allowed chat line count per workspace.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, long> _workspaceChatLines = new();

    /// <summary>
    /// Known workspaces observed via <see cref="RecordChatLine"/> or explicit evaluation calls.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, byte> _knownWorkspaces = new();

    /// <summary>
    /// Synchronization lock protecting per-pool rotation, shuffle-bag, and last-fire state.
    /// </summary>
    private readonly Lock _poolLock = new();

    /// <summary>
    /// Mutable state keyed by <c>(WorkspaceId, PoolName)</c>.
    /// </summary>
    private readonly Dictionary<TimerPoolKey, TimerPoolState> _poolStates = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="SmartTimerService"/> class.
    /// </summary>
    /// <param name="tagRegistry">The universal tag registry.</param>
    /// <param name="timerRepository">Optional timer repository.</param>
    /// <param name="workspaceStore">Optional workspace store.</param>
    /// <param name="streamStatusProvider">Optional stream status provider.</param>
    /// <param name="outboundDispatcher">Optional outbound chat dispatcher.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="counterStore">Optional counter store.</param>
    /// <param name="loyaltyStore">Optional viewer loyalty store.</param>
    /// <param name="keyValueStore">Optional workspace key-value store.</param>
    /// <param name="localizer">Optional localizer.</param>
    /// <param name="safeExternalHttpClient">Optional safe external HTTP client.</param>
    /// <param name="serviceProvider">Optional service provider.</param>
    /// <param name="logger">Optional logger.</param>
    /// <param name="platforms">Optional registered chat platform adapters for streaming-capability inspection.</param>
    [ActivatorUtilitiesConstructor]
    public SmartTimerService(
        ITagRegistry tagRegistry,
        ITimerRepository? timerRepository = null,
        IWorkspaceStore? workspaceStore = null,
        IStreamStatusProvider? streamStatusProvider = null,
        IOutboundChatDispatcher? outboundDispatcher = null,
        TimeProvider? timeProvider = null,
        ICounterStore? counterStore = null,
        IViewerLoyaltyStore? loyaltyStore = null,
        IWorkspaceKeyValueStore? keyValueStore = null,
        IStreamActionsLocalizer? localizer = null,
        ISafeExternalHttpClient? safeExternalHttpClient = null,
        IServiceProvider? serviceProvider = null,
        ILogger<SmartTimerService>? logger = null,
        IEnumerable<IChatPlatform>? platforms = null)
    {
        ArgumentNullException.ThrowIfNull(tagRegistry);

        this._tagRegistry = tagRegistry;
        this._timerRepository = timerRepository;
        this._workspaceStore = workspaceStore;
        this._streamStatusProvider = streamStatusProvider;
        this._outboundDispatcher = outboundDispatcher;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._serviceStartedAtUtc = this._timeProvider.GetUtcNow();
        this._counterStore = counterStore;
        this._loyaltyStore = loyaltyStore;
        this._keyValueStore = keyValueStore;
        this._localizer = localizer;
        this._safeExternalHttpClient = safeExternalHttpClient;
        this._serviceProvider = serviceProvider;
        this._logger = logger ?? NullLogger<SmartTimerService>.Instance;
        this._platforms = platforms;
    }

    /// <inheritdoc/>
    public void RecordChatLine(Guid workspaceId)
    {
        if (workspaceId == Guid.Empty)
        {
            return;
        }

        this._knownWorkspaces[workspaceId] = 0;
        _ = this._workspaceChatLines.AddOrUpdate(workspaceId, 1L, static (_, current) => current + 1L);
    }

    /// <inheritdoc/>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Per-workspace timer evaluation failures must be isolated and logged so other workspaces continue ticking.")]
    public async ValueTask<int> EvaluateDueTimersAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (this._timerRepository is null)
        {
            return 0;
        }

        HashSet<Guid> workspaceIds = [.. this._knownWorkspaces.Keys];
        if (this._workspaceStore is not null)
        {
            IReadOnlyList<Workspace> workspaces = await this._workspaceStore
                .GetAllAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (Workspace workspace in workspaces)
            {
                _ = workspaceIds.Add(workspace.Id);
            }
        }

        int totalFired = 0;
        foreach (Guid workspaceId in workspaceIds)
        {
            try
            {
                totalFired += await this.EvaluateWorkspaceTimersAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                LogWorkspaceEvaluationFailed(this._logger, workspaceId, ex);
            }
        }

        return totalFired;
    }

    /// <inheritdoc/>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Timer routine execution failures must be isolated and logged per timer pool.")]
    public async ValueTask<int> EvaluateWorkspaceTimersAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (this._timerRepository is null || workspaceId == Guid.Empty)
        {
            return 0;
        }

        this._knownWorkspaces[workspaceId] = 0;

        IReadOnlyList<WorkspaceTimer> timers = await this._timerRepository
            .GetTimersAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);

        if (timers.Count == 0)
        {
            return 0;
        }

        Dictionary<string, List<WorkspaceTimer>> pools = new(StringComparer.OrdinalIgnoreCase);
        foreach (WorkspaceTimer timer in timers)
        {
            if (!timer.IsEnabled || string.IsNullOrWhiteSpace(timer.PoolName))
            {
                continue;
            }

            string poolName = timer.PoolName.Trim();
            if (!pools.TryGetValue(poolName, out List<WorkspaceTimer>? poolList))
            {
                poolList = [];
                pools[poolName] = poolList;
            }

            poolList.Add(timer);
        }

        if (pools.Count == 0)
        {
            return 0;
        }

        bool hasStreamingPlatform = await WorkspaceStreamingCapabilityHelper
            .HasStreamingCapablePlatformAsync(
                workspaceId,
                this._workspaceStore,
                this._platforms ?? this._serviceProvider?.GetServices<IChatPlatform>(),
                cancellationToken)
            .ConfigureAwait(false);

        bool isLive = this._streamStatusProvider is not null
            && await this._streamStatusProvider
                .IsStreamLiveAsync(workspaceId, platformId: null, cancellationToken)
                .ConfigureAwait(false);

        string? currentGame = this._streamStatusProvider is not null
            ? await this._streamStatusProvider
                .GetCurrentGameCategoryAsync(workspaceId, platformId: null, cancellationToken)
                .ConfigureAwait(false)
            : null;

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        long currentTotalLines = this._workspaceChatLines.GetValueOrDefault(workspaceId);

        int firedCount = 0;
        foreach (KeyValuePair<string, List<WorkspaceTimer>> poolEntry in pools.OrderBy(static p => p.Key, StringComparer.OrdinalIgnoreCase))
        {
            List<WorkspaceTimer> eligible = FilterAndSortEligibleTimers(poolEntry.Value, isLive, hasStreamingPlatform, currentGame);
            if (eligible.Count == 0)
            {
                continue;
            }

            WorkspaceTimer? selected = this.TrySelectAndCommitDueTimer(
                workspaceId,
                poolEntry.Key,
                eligible,
                now,
                currentTotalLines);

            if (selected is null)
            {
                continue;
            }

            try
            {
                await this.ExecuteTimerAsync(selected, currentGame, now, cancellationToken).ConfigureAwait(false);
                firedCount++;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                LogTimerExecutionFailed(this._logger, selected.Id, poolEntry.Key, workspaceId, ex);
            }
        }

        return firedCount;
    }

    /// <inheritdoc/>
    public async ValueTask MarkTimerSentFromCommandAsync(
        Guid workspaceId,
        Guid timerId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (this._timerRepository is null || workspaceId == Guid.Empty || timerId == Guid.Empty)
        {
            return;
        }

        WorkspaceTimer? timer = await this._timerRepository
            .GetByIdAsync(workspaceId, timerId, cancellationToken)
            .ConfigureAwait(false);

        if (timer is null || !timer.IsEnabled || string.IsNullOrWhiteSpace(timer.PoolName))
        {
            return;
        }

        string poolName = timer.PoolName.Trim();
        IReadOnlyList<WorkspaceTimer> allTimers = await this._timerRepository
            .GetTimersAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);

        List<WorkspaceTimer> poolTimers = [];
        foreach (WorkspaceTimer candidate in allTimers)
        {
            if (candidate.IsEnabled
                && !string.IsNullOrWhiteSpace(candidate.PoolName)
                && string.Equals(candidate.PoolName.Trim(), poolName, StringComparison.OrdinalIgnoreCase))
            {
                poolTimers.Add(candidate);
            }
        }

        if (poolTimers.Count == 0)
        {
            return;
        }

        bool hasStreamingPlatform = await WorkspaceStreamingCapabilityHelper
            .HasStreamingCapablePlatformAsync(
                workspaceId,
                this._workspaceStore,
                this._platforms ?? this._serviceProvider?.GetServices<IChatPlatform>(),
                cancellationToken)
            .ConfigureAwait(false);

        bool isLive = this._streamStatusProvider is not null
            && await this._streamStatusProvider
                .IsStreamLiveAsync(workspaceId, platformId: null, cancellationToken)
                .ConfigureAwait(false);

        string? currentGame = this._streamStatusProvider is not null
            ? await this._streamStatusProvider
                .GetCurrentGameCategoryAsync(workspaceId, platformId: null, cancellationToken)
                .ConfigureAwait(false)
            : null;

        List<WorkspaceTimer> eligible = FilterAndSortEligibleTimers(poolTimers, isLive, hasStreamingPlatform, currentGame);
        if (eligible.Count == 0 || !eligible.Any(t => t.Id == timer.Id))
        {
            return;
        }

        lock (this._poolLock)
        {
            TimerPoolKey poolKey = new(workspaceId, poolName);
            if (!this._poolStates.TryGetValue(poolKey, out TimerPoolState? state))
            {
                state = new TimerPoolState(this._serviceStartedAtUtc);
                this._poolStates[poolKey] = state;
            }

            TimerSelectionMode mode = eligible[0].SelectionMode;
            if (mode == TimerSelectionMode.RandomShuffle)
            {
                _ = PeekRandomShuffleCandidate(eligible, state);
                _ = state.ShuffleBag.Remove(timer.Id);
                state.LastFiredTimerId = timer.Id;
            }
            else
            {
                WorkspaceTimer nextCandidate = PeekSequentialCandidate(eligible, state);
                if (nextCandidate.Id == timer.Id)
                {
                    state.LastFiredTimerId = timer.Id;
                }
            }
        }
    }

    /// <summary>
    /// Parses the simulcast <see cref="OutboundTargetScope"/> from optional metadata inside <paramref name="routineJson"/>,
    /// defaulting to <see cref="OutboundTargetScope.OriginPlatform"/>.
    /// </summary>
    /// <param name="routineJson">The stored timer routine JSON.</param>
    /// <returns>The parsed <see cref="OutboundTargetScope"/>.</returns>
    internal static OutboundTargetScope ParseTargetScope(string? routineJson)
    {
        if (string.IsNullOrWhiteSpace(routineJson))
        {
            return OutboundTargetScope.OriginPlatform;
        }

        string trimmed = routineJson.Trim();
        if (!trimmed.StartsWith('{'))
        {
            return OutboundTargetScope.OriginPlatform;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(trimmed);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return OutboundTargetScope.OriginPlatform;
            }

            if (TryReadTargetScopeFromObject(doc.RootElement, out OutboundTargetScope scope))
            {
                return scope;
            }

            if (TryGetPropertyIgnoreCase(doc.RootElement, "metadata", out JsonElement metadataElement)
                && metadataElement.ValueKind == JsonValueKind.Object
                && TryReadTargetScopeFromObject(metadataElement, out OutboundTargetScope nestedScope))
            {
                return nestedScope;
            }
        }
        catch (JsonException)
        {
            // Plain-text or malformed JSON falls back to OriginPlatform.
        }

        return OutboundTargetScope.OriginPlatform;
    }

    /// <summary>
    /// Selects the next due timer in a pool when both elapsed interval and minimum chat line count are satisfied.
    /// </summary>
    private WorkspaceTimer? TrySelectAndCommitDueTimer(
        Guid workspaceId,
        string poolName,
        List<WorkspaceTimer> eligible,
        DateTimeOffset now,
        long currentTotalLines)
    {
        lock (this._poolLock)
        {
            TimerPoolKey poolKey = new(workspaceId, poolName);
            if (!this._poolStates.TryGetValue(poolKey, out TimerPoolState? state))
            {
                state = new TimerPoolState(this._serviceStartedAtUtc);
                this._poolStates[poolKey] = state;
            }

            TimerSelectionMode mode = eligible[0].SelectionMode;
            WorkspaceTimer candidate = mode == TimerSelectionMode.RandomShuffle
                ? PeekRandomShuffleCandidate(eligible, state)
                : PeekSequentialCandidate(eligible, state);

            if (candidate.IntervalSeconds <= 0)
            {
                return null;
            }

            TimeSpan requiredInterval = TimeSpan.FromSeconds(candidate.IntervalSeconds);
            if ((now - state.LastAnchorUtc) < requiredInterval)
            {
                return null;
            }

            long requiredLines = Math.Max(0, candidate.MinChatLinesThreshold);
            long linesSinceLastFire = currentTotalLines - state.LastChatLineCountSnapshot;
            if (linesSinceLastFire < requiredLines)
            {
                return null;
            }

            state.LastAnchorUtc = now;
            state.LastChatLineCountSnapshot = currentTotalLines;
            state.LastFiredTimerId = candidate.Id;
            if (mode == TimerSelectionMode.RandomShuffle)
            {
                _ = state.ShuffleBag.Remove(candidate.Id);
            }

            return candidate;
        }
    }

    /// <summary>
    /// Evaluates the selected timer's routine through the universal <c>{tag}</c> AST evaluator and dispatches chat output.
    /// </summary>
    private async ValueTask ExecuteTimerAsync(
        WorkspaceTimer timer,
        string? currentGameCategory,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        CommandRoutine routine = CommandRoutine.Parse(timer.RoutineJson);
        IReadOnlyList<string> messageTemplates = routine.GetChatMessages();
        if (messageTemplates.Count == 0)
        {
            return;
        }

        (string originPlatformId, string channelId, string channelName) = await this
            .ResolveOriginTargetAsync(timer.WorkspaceId, cancellationToken)
            .ConfigureAwait(false);

        OutboundTargetScope targetScope = ParseTargetScope(timer.RoutineJson);

        ChatUser systemUser = new(originPlatformId, "system", "system", "system", PlatformUserDesignations.Broadcaster);
        ChatChannel channel = new(timer.WorkspaceId, originPlatformId, channelId, channelName);
        ChatMessage syntheticMessage = new(
            timer.WorkspaceId,
            originPlatformId,
            $"timer:{timer.Id:N}:{now.UtcTicks}",
            systemUser,
            channel,
            string.Empty,
            now);

        TagEvaluationDependencies dependencies = new()
        {
            CounterStore = this._counterStore,
            Localizer = this._localizer,
            StreamStatusProvider = this._streamStatusProvider,
            KeyValueStore = this._keyValueStore,
            SafeExternalHttpClient = this._safeExternalHttpClient,
            ViewerLoyaltyStore = this._loyaltyStore,
            StreamSessionTracker = this._streamStatusProvider as IStreamSessionTracker
                ?? (this._serviceProvider?.GetService(typeof(IStreamSessionTracker)) as IStreamSessionTracker),
            WorkspaceEventSettingsStore = this._serviceProvider?.GetService(typeof(IWorkspaceEventSettingsStore)) as IWorkspaceEventSettingsStore,
            TimeProvider = this._timeProvider,
        };

        TagEvaluationContext evalContext = new(
            syntheticMessage,
            this._tagRegistry,
            channelName: channelName,
            currentGameCategory: currentGameCategory,
            actorIdentity: ((IChatUser)systemUser).ToIdentity(),
            serviceProvider: this._serviceProvider,
            dependencies: dependencies,
            timeProvider: this._timeProvider);

        List<string> renderedMessages = new(messageTemplates.Count);
        foreach (string template in messageTemplates)
        {
            TemplateParseResult parsed = TemplateParser.Parse(template, this._tagRegistry, originPlatformId);
            TagResult result = await TemplateEvaluator
                .EvaluateAsync(parsed.Root, evalContext, cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            if (evalContext.IsCanceled)
            {
                return;
            }

            if (!string.IsNullOrWhiteSpace(result.Value))
            {
                renderedMessages.Add(result.Value.Trim());
            }
        }

        if (this._outboundDispatcher is null || renderedMessages.Count == 0)
        {
            return;
        }

        foreach (string text in renderedMessages)
        {
            OutboundChatMessage outbound = new(
                timer.WorkspaceId,
                originPlatformId,
                channelId,
                text,
                OutboundChatPriority.Timer,
                targetScope,
                DuplicateMessagePolicy.PlatformDefault,
                Source: OutboundChatMessageSource.Timer);

            await this._outboundDispatcher.EnqueueAsync(outbound, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Resolves the origin platform identifier, channel identifier, and channel display name for a workspace timer broadcast.
    /// </summary>
    private async ValueTask<(string PlatformId, string ChannelId, string ChannelName)> ResolveOriginTargetAsync(
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        string platformId = string.Empty;
        string channelId = string.Empty;
        string channelName = string.Empty;

        if (this._workspaceStore is not null)
        {
            Workspace? workspace = await this._workspaceStore.GetByIdAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(workspace?.PrimaryPlatformId))
            {
                platformId = workspace.PrimaryPlatformId.Trim();
            }

            if (!string.IsNullOrWhiteSpace(workspace?.Name))
            {
                channelName = workspace.Name.Trim();
            }

            if (!string.IsNullOrWhiteSpace(platformId))
            {
                WorkspacePlatform? primaryPlatform = await this._workspaceStore
                    .GetPlatformAsync(workspaceId, platformId, cancellationToken)
                    .ConfigureAwait(false);

                if (primaryPlatform is not null)
                {
                    channelId = primaryPlatform.PlatformChannelId ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(channelName))
                    {
                        channelName = channelId;
                    }
                }
            }
        }

        if (string.IsNullOrWhiteSpace(channelId) && this._streamStatusProvider is not null)
        {
            IReadOnlyList<string> activePlatforms = await this._streamStatusProvider
                .GetActiveStreamPlatformIdsAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);
            if (activePlatforms.Count > 0 && (string.IsNullOrWhiteSpace(platformId) || string.IsNullOrWhiteSpace(channelName)))
            {
                platformId = activePlatforms[0];
                if (this._workspaceStore is not null)
                {
                    WorkspacePlatform? fallbackPlatform = await this._workspaceStore
                        .GetPlatformAsync(workspaceId, platformId, cancellationToken)
                        .ConfigureAwait(false);
                    if (fallbackPlatform is not null)
                    {
                        channelId = fallbackPlatform.PlatformChannelId ?? string.Empty;
                        if (string.IsNullOrWhiteSpace(channelName))
                        {
                            channelName = channelId;
                        }
                    }
                }
            }
        }

        return (platformId, channelId, channelName);
    }

    /// <summary>
    /// Filters timers in a pool by live stream status and game/category restriction, ordered deterministically by <see cref="WorkspaceTimer.Id"/>.
    /// </summary>
    private static List<WorkspaceTimer> FilterAndSortEligibleTimers(
        List<WorkspaceTimer> poolTimers,
        bool isLive,
        bool hasStreamingPlatform,
        string? currentGame)
    {
        List<WorkspaceTimer> eligible = new(poolTimers.Count);
        foreach (WorkspaceTimer timer in poolTimers)
        {
            if (timer.StreamStatusRequirement == StreamStatusRequirement.OnlineOnly && hasStreamingPlatform && !isLive)
            {
                continue;
            }

            if (timer.StreamStatusRequirement == StreamStatusRequirement.OfflineOnly && isLive)
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(timer.GameRestriction)
                && (string.IsNullOrWhiteSpace(currentGame)
                    || !string.Equals(currentGame.Trim(), timer.GameRestriction.Trim(), StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            eligible.Add(timer);
        }

        eligible.Sort(static (left, right) => left.Id.CompareTo(right.Id));
        return eligible;
    }

    /// <summary>
    /// Selects the next timer in deterministic sequential order after <see cref="TimerPoolState.LastFiredTimerId"/>.
    /// </summary>
    private static WorkspaceTimer PeekSequentialCandidate(List<WorkspaceTimer> eligible, TimerPoolState state)
    {
        if (state.LastFiredTimerId is Guid lastId)
        {
            for (int i = 0; i < eligible.Count; i++)
            {
                if (eligible[i].Id == lastId)
                {
                    return eligible[(i + 1) % eligible.Count];
                }
            }
        }

        return eligible[0];
    }

    /// <summary>
    /// Selects the next timer from the pool's shuffle-bag, refilling and shuffling once every eligible timer has fired.
    /// </summary>
    private static WorkspaceTimer PeekRandomShuffleCandidate(List<WorkspaceTimer> eligible, TimerPoolState state)
    {
        Dictionary<Guid, WorkspaceTimer> byId = new(eligible.Count);
        foreach (WorkspaceTimer timer in eligible)
        {
            byId[timer.Id] = timer;
        }

        _ = state.ShuffleBag.RemoveAll(id => !byId.ContainsKey(id));

        if (state.ShuffleBag.Count == 0)
        {
            foreach (WorkspaceTimer timer in eligible)
            {
                state.ShuffleBag.Add(timer.Id);
            }

            for (int i = state.ShuffleBag.Count - 1; i > 0; i--)
            {
                int swapIndex = RandomNumberGenerator.GetInt32(i + 1);
                (state.ShuffleBag[i], state.ShuffleBag[swapIndex]) = (state.ShuffleBag[swapIndex], state.ShuffleBag[i]);
            }

            if (state.ShuffleBag.Count > 1 && state.LastFiredTimerId is Guid lastId && state.ShuffleBag[0] == lastId)
            {
                int swapIndex = RandomNumberGenerator.GetInt32(1, state.ShuffleBag.Count);
                (state.ShuffleBag[0], state.ShuffleBag[swapIndex]) = (state.ShuffleBag[swapIndex], state.ShuffleBag[0]);
            }
        }

        return byId[state.ShuffleBag[0]];
    }

    /// <summary>
    /// Attempts to read <see cref="OutboundTargetScope"/> from a JSON object's <c>targetScope</c> or <c>simulcast</c> properties.
    /// </summary>
    private static bool TryReadTargetScopeFromObject(JsonElement element, out OutboundTargetScope targetScope)
    {
        if (TryGetPropertyIgnoreCase(element, "targetScope", out JsonElement scopeElement))
        {
            if (scopeElement.ValueKind == JsonValueKind.String)
            {
                string? raw = scopeElement.GetString();
                if (!string.IsNullOrWhiteSpace(raw)
                    && !int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out _)
                    && Enum.TryParse(raw.Trim(), ignoreCase: true, out OutboundTargetScope parsed))
                {
                    targetScope = parsed;
                    return true;
                }
            }
            else if (scopeElement.ValueKind == JsonValueKind.Number
                && scopeElement.TryGetInt32(out int numeric)
                && Enum.IsDefined(typeof(OutboundTargetScope), numeric))
            {
                targetScope = (OutboundTargetScope)numeric;
                return true;
            }
        }

        if (TryGetPropertyIgnoreCase(element, "simulcast", out JsonElement simulcastElement)
            && simulcastElement.ValueKind == JsonValueKind.True)
        {
            targetScope = OutboundTargetScope.AllActiveStreamPlatforms;
            return true;
        }

        targetScope = OutboundTargetScope.OriginPlatform;
        return false;
    }

    /// <summary>
    /// Attempts to look up a property on <paramref name="element"/> case-insensitively.
    /// </summary>
    private static bool TryGetPropertyIgnoreCase(JsonElement element, string propertyName, out JsonElement value)
    {
        if (element.TryGetProperty(propertyName, out value))
        {
            return true;
        }

        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, propertyName, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    /// <summary>
    /// Logs an unexpected failure while evaluating timers for a workspace.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed evaluating smart timers for workspace {WorkspaceId}.")]
    private static partial void LogWorkspaceEvaluationFailed(ILogger logger, Guid workspaceId, Exception exception);

    /// <summary>
    /// Logs an unexpected failure while executing a specific scheduled timer.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Smart timer {TimerId} in pool '{PoolName}' failed for workspace {WorkspaceId}.")]
    private static partial void LogTimerExecutionFailed(ILogger logger, Guid timerId, string poolName, Guid workspaceId, Exception exception);

    /// <summary>
    /// Case-insensitive key identifying a timer pool within a workspace.
    /// </summary>
    private readonly record struct TimerPoolKey(Guid WorkspaceId, string PoolName) : IEquatable<TimerPoolKey>
    {
        /// <inheritdoc/>
        public bool Equals(TimerPoolKey other) =>
            this.WorkspaceId == other.WorkspaceId
            && string.Equals(this.PoolName, other.PoolName, StringComparison.OrdinalIgnoreCase);

        /// <inheritdoc/>
        public override int GetHashCode() =>
            HashCode.Combine(this.WorkspaceId, StringComparer.OrdinalIgnoreCase.GetHashCode(this.PoolName));
    }

    /// <summary>
    /// Mutable rotation, shuffle-bag, and last-fire state for a single timer pool.
    /// </summary>
    private sealed class TimerPoolState(DateTimeOffset initialAnchorUtc)
    {
        /// <summary>Gets or sets the UTC timestamp when this pool last fired or was initialized.</summary>
        public DateTimeOffset LastAnchorUtc { get; set; } = initialAnchorUtc;

        /// <summary>Gets or sets the cumulative workspace chat line count recorded at the last fire.</summary>
        public long LastChatLineCountSnapshot { get; set; }

        /// <summary>Gets or sets the identifier of the timer most recently fired by this pool.</summary>
        public Guid? LastFiredTimerId { get; set; }

        /// <summary>Gets the remaining timer identifiers in the current shuffle-bag cycle.</summary>
        public List<Guid> ShuffleBag { get; } = [];
    }
}
