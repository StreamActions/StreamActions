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
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Events;
using StreamActions.Core.Platforms;
using StreamActions.Core.Templates;
using StreamActions.Core.Workspaces;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace StreamActions.Core.Commands;

/// <summary>
/// Evaluates enabled <see cref="WorkspaceKeyword"/> triggers against non-command chat messages with <c>@mention</c> filtering,
/// <see cref="RegexOptions.NonBacktracking"/> matching, stream/game gating, permission checks, cooldown tracking, and AST template evaluation.
/// </summary>
public sealed partial class KeywordListenerService : IKeywordListenerService, IDisposable
{
    /// <summary>
    /// Default match timeout applied to compiled keyword regular expressions.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Keyword regular expressions enforce <see cref="RegexOptions.NonBacktracking"/> for linear-time matching.
    /// A 5-second wall-clock bound preserves defense-in-depth timeout protection while avoiding spurious
    /// <see cref="RegexMatchTimeoutException"/> failures during cold JIT compilation, lazy DFA construction, or CPU contention.
    /// </para>
    /// </remarks>
    internal static TimeSpan DefaultMatchTimeout { get; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Optional keyword repository.
    /// </summary>
    private readonly IKeywordRepository? _keywordRepository;

    /// <summary>
    /// Cooldown tracker enforcing global and per-user keyword cooldowns.
    /// </summary>
    private readonly CommandCooldownTracker _cooldownTracker;

    /// <summary>
    /// Tag registry used to parse and evaluate keyword routines.
    /// </summary>
    private readonly ITagRegistry _tagRegistry;

    /// <summary>
    /// Time provider used for template evaluation and cooldown tracking.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger used for keyword execution diagnostics.
    /// </summary>
    private readonly ILogger<KeywordListenerService> _logger;

    /// <summary>
    /// Optional DI scope factory used to resolve scoped <see cref="IPermissionService"/>.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Optional direct <see cref="IPermissionService"/> override for unit tests.
    /// </summary>
    private readonly IPermissionService? _permissionServiceOverride;

    /// <summary>
    /// Optional service provider passed to <see cref="TagEvaluationContext"/>.
    /// </summary>
    private readonly IServiceProvider? _serviceProvider;

    /// <summary>
    /// Optional stream status provider for live status and game/category lookups.
    /// </summary>
    private readonly IStreamStatusProvider? _streamStatusProvider;

    /// <summary>
    /// Optional outbound chat dispatcher for keyword responses.
    /// </summary>
    private readonly IOutboundChatDispatcher? _outboundDispatcher;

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
    /// Optional SSRF-hardened HTTP client for template evaluation.
    /// </summary>
    private readonly ISafeExternalHttpClient? _safeExternalHttpClient;

    /// <summary>
    /// Optional workspace store used to check whether the workspace has any streaming-capable platform.
    /// </summary>
    private readonly IWorkspaceStore? _workspaceStore;

    /// <summary>
    /// Optional registered chat platform adapters used to inspect streaming capability flags.
    /// </summary>
    private readonly IEnumerable<IChatPlatform>? _platforms;

    /// <summary>
    /// Cached workspace keyword lists keyed by workspace identifier.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, IReadOnlyList<WorkspaceKeyword>> _keywordCache = new();

    /// <summary>
    /// Cached compiled linear-time regexes keyed by pattern and case sensitivity.
    /// </summary>
    private readonly ConcurrentDictionary<RegexCacheKey, Regex?> _regexCache = new();

    /// <summary>
    /// Cached pre-parsed routine AST steps keyed by keyword identifier and routine JSON text.
    /// </summary>
    private readonly ConcurrentDictionary<RoutineCacheKey, IReadOnlyList<CompiledRoutineStep>> _routineCache = new();

    /// <summary>
    /// Event bus subscription for <see cref="CommandsInvalidatedEvent"/>.
    /// </summary>
    private readonly IDisposable? _eventSubscription;

    /// <summary>
    /// Monotonic invalidation epoch preventing stale cache population across concurrent invalidations.
    /// </summary>
    private long _cacheEpoch;

    /// <summary>
    /// Disposal flag (<c>0</c> active, <c>1</c> disposed).
    /// </summary>
    private int _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="KeywordListenerService"/> class for dependency injection.
    /// </summary>
    /// <param name="cooldownTracker">The command/keyword cooldown tracker.</param>
    /// <param name="tagRegistry">The universal tag registry.</param>
    /// <param name="keywordRepository">Optional keyword repository.</param>
    /// <param name="streamStatusProvider">Optional stream status provider.</param>
    /// <param name="outboundDispatcher">Optional outbound chat dispatcher.</param>
    /// <param name="scopeFactory">Optional DI scope factory for resolving <see cref="IPermissionService"/>.</param>
    /// <param name="serviceProvider">Optional service provider.</param>
    /// <param name="eventBus">Optional event bus for invalidating cached keywords on <see cref="CommandsInvalidatedEvent"/>.</param>
    /// <param name="counterStore">Optional counter store.</param>
    /// <param name="loyaltyStore">Optional viewer loyalty store.</param>
    /// <param name="keyValueStore">Optional key-value store.</param>
    /// <param name="localizer">Optional localizer.</param>
    /// <param name="safeExternalHttpClient">Optional safe external HTTP client.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="logger">Optional logger.</param>
    /// <param name="workspaceStore">Optional workspace store for streaming-capability checks.</param>
    /// <param name="platforms">Optional registered chat platform adapters for streaming-capability checks.</param>
    [ActivatorUtilitiesConstructor]
    public KeywordListenerService(
        CommandCooldownTracker cooldownTracker,
        ITagRegistry tagRegistry,
        IKeywordRepository? keywordRepository = null,
        IStreamStatusProvider? streamStatusProvider = null,
        IOutboundChatDispatcher? outboundDispatcher = null,
        IServiceScopeFactory? scopeFactory = null,
        IServiceProvider? serviceProvider = null,
        IEventBus? eventBus = null,
        ICounterStore? counterStore = null,
        IViewerLoyaltyStore? loyaltyStore = null,
        IWorkspaceKeyValueStore? keyValueStore = null,
        IStreamActionsLocalizer? localizer = null,
        ISafeExternalHttpClient? safeExternalHttpClient = null,
        TimeProvider? timeProvider = null,
        ILogger<KeywordListenerService>? logger = null,
        IWorkspaceStore? workspaceStore = null,
        IEnumerable<IChatPlatform>? platforms = null)
    {
        ArgumentNullException.ThrowIfNull(cooldownTracker);
        ArgumentNullException.ThrowIfNull(tagRegistry);

        this._cooldownTracker = cooldownTracker;
        this._tagRegistry = tagRegistry;
        this._keywordRepository = keywordRepository;
        this._streamStatusProvider = streamStatusProvider;
        this._outboundDispatcher = outboundDispatcher;
        this._scopeFactory = scopeFactory;
        this._serviceProvider = serviceProvider;
        this._counterStore = counterStore;
        this._loyaltyStore = loyaltyStore;
        this._keyValueStore = keyValueStore;
        this._localizer = localizer;
        this._safeExternalHttpClient = safeExternalHttpClient;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<KeywordListenerService>.Instance;
        this._workspaceStore = workspaceStore ?? (serviceProvider?.GetService(typeof(IWorkspaceStore)) as IWorkspaceStore);
        this._platforms = platforms;
        this._eventSubscription = eventBus?.Subscribe<CommandsInvalidatedEvent>(this.OnCommandsInvalidatedAsync);
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="KeywordListenerService"/> class with an explicit <see cref="IPermissionService"/> for unit testing.
    /// </summary>
    /// <param name="cooldownTracker">The command/keyword cooldown tracker.</param>
    /// <param name="tagRegistry">The universal tag registry.</param>
    /// <param name="permissionService">The explicit permission service, or <see langword="null"/> to skip permission checks.</param>
    /// <param name="keywordRepository">Optional keyword repository.</param>
    /// <param name="streamStatusProvider">Optional stream status provider.</param>
    /// <param name="outboundDispatcher">Optional outbound chat dispatcher.</param>
    /// <param name="serviceProvider">Optional service provider.</param>
    /// <param name="eventBus">Optional event bus.</param>
    /// <param name="counterStore">Optional counter store.</param>
    /// <param name="loyaltyStore">Optional viewer loyalty store.</param>
    /// <param name="keyValueStore">Optional key-value store.</param>
    /// <param name="localizer">Optional localizer.</param>
    /// <param name="safeExternalHttpClient">Optional safe external HTTP client.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="logger">Optional logger.</param>
    /// <param name="workspaceStore">Optional workspace store for streaming-capability checks.</param>
    /// <param name="platforms">Optional registered chat platform adapters for streaming-capability checks.</param>
    internal KeywordListenerService(
        CommandCooldownTracker cooldownTracker,
        ITagRegistry tagRegistry,
        IPermissionService? permissionService,
        IKeywordRepository? keywordRepository = null,
        IStreamStatusProvider? streamStatusProvider = null,
        IOutboundChatDispatcher? outboundDispatcher = null,
        IServiceProvider? serviceProvider = null,
        IEventBus? eventBus = null,
        ICounterStore? counterStore = null,
        IViewerLoyaltyStore? loyaltyStore = null,
        IWorkspaceKeyValueStore? keyValueStore = null,
        IStreamActionsLocalizer? localizer = null,
        ISafeExternalHttpClient? safeExternalHttpClient = null,
        TimeProvider? timeProvider = null,
        ILogger<KeywordListenerService>? logger = null,
        IWorkspaceStore? workspaceStore = null,
        IEnumerable<IChatPlatform>? platforms = null)
        : this(
            cooldownTracker,
            tagRegistry,
            keywordRepository,
            streamStatusProvider,
            outboundDispatcher,
            scopeFactory: null,
            serviceProvider,
            eventBus,
            counterStore,
            loyaltyStore,
            keyValueStore,
            localizer,
            safeExternalHttpClient,
            timeProvider,
            logger,
            workspaceStore,
            platforms) => this._permissionServiceOverride = permissionService;

    /// <summary>
    /// Validates that a regular expression pattern compiles safely under <see cref="RegexOptions.NonBacktracking"/>.
    /// </summary>
    /// <param name="pattern">The regex pattern to validate.</param>
    /// <param name="isCaseSensitive">Whether matching is case-sensitive.</param>
    /// <param name="errorMessage">When validation fails, contains the diagnostic error message.</param>
    /// <returns><see langword="true"/> if valid; otherwise, <see langword="false"/>.</returns>
    public static bool TryValidateRegexPattern(
        string? pattern,
        bool isCaseSensitive,
        [NotNullWhen(false)] out string? errorMessage)
    {
        if (string.IsNullOrWhiteSpace(pattern))
        {
            errorMessage = "Keyword regex pattern cannot be empty or whitespace.";
            return false;
        }

        try
        {
            _ = CompileNonBacktrackingRegex(pattern, isCaseSensitive);
            errorMessage = null;
            return true;
        }
        catch (RegexParseException ex)
        {
            errorMessage = $"Invalid regular expression syntax: {ex.Message}";
            return false;
        }
        catch (NotSupportedException ex)
        {
            errorMessage = $"Unsupported backtracking regex construct: {ex.Message}";
            return false;
        }
        catch (ArgumentException ex)
        {
            errorMessage = $"Invalid regular expression: {ex.Message}";
            return false;
        }
    }

    /// <inheritdoc/>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Keyword listener failures must isolate per-keyword faults, restore cooldowns, and log diagnostics.")]
    public async ValueTask<KeywordEvaluationResult> EvaluateMessageAsync(
        IChatMessage message,
        string? currentGame = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();

        if (this._keywordRepository is null
            || string.IsNullOrWhiteSpace(message.RawText)
            || CommandMessageParser.IsChatCommand(message))
        {
            return KeywordEvaluationResult.Empty;
        }

        IReadOnlyList<WorkspaceKeyword> keywords = await this
            .GetCachedKeywordsAsync(message.WorkspaceId, cancellationToken)
            .ConfigureAwait(false);

        if (keywords.Count == 0)
        {
            return KeywordEvaluationResult.Empty;
        }

        string rawText = message.RawText;
        string? strippedMentionText = null;
        bool? isLive = null;
        string? resolvedGame = !string.IsNullOrWhiteSpace(currentGame) ? currentGame.Trim() : null;
        bool resolvedGameAttempted = resolvedGame is not null;

        AsyncServiceScope? ownedScope = null;
        IPermissionService? permissionService = this.ResolvePermissionService(ref ownedScope);
        PlatformUserIdentity actorIdentity = message.Sender.ToIdentity();

        try
        {
            List<KeywordMatchResult>? matches = null;
            int matchedCount = 0;
            int executedCount = 0;
            bool? actorExplicitlyDeniedRunCommand = null;
            bool? hasStreamingPlatform = null;

            foreach (WorkspaceKeyword keyword in keywords)
            {
                if (!keyword.IsEnabled || string.IsNullOrWhiteSpace(keyword.Pattern))
                {
                    continue;
                }

                string candidateText;
                if (keyword.IgnoreUserMentions)
                {
                    strippedMentionText ??= StripUserMentions(rawText);
                    candidateText = strippedMentionText;
                }
                else
                {
                    candidateText = rawText;
                }

                if (!this.IsPatternMatch(keyword, candidateText))
                {
                    continue;
                }

                matchedCount++;
                matches ??= [];

                if (keyword.StreamStatusRequirement != StreamStatusRequirement.Both)
                {
                    isLive ??= this._streamStatusProvider is not null
                        && await this._streamStatusProvider
                            .IsStreamLiveAsync(message.WorkspaceId, platformId: null, cancellationToken)
                            .ConfigureAwait(false);

                    if (keyword.StreamStatusRequirement == StreamStatusRequirement.OnlineOnly && !isLive.Value)
                    {
                        hasStreamingPlatform ??= await WorkspaceStreamingCapabilityHelper
                            .HasStreamingCapablePlatformAsync(
                                message.WorkspaceId,
                                this._workspaceStore,
                                this._platforms ?? this._serviceProvider?.GetServices<IChatPlatform>(),
                                cancellationToken)
                            .ConfigureAwait(false);

                        if (hasStreamingPlatform.Value)
                        {
                            matches.Add(new KeywordMatchResult(keyword.Id, keyword.Name, Matched: true, Executed: false, "Stream status requirement not met."));
                            continue;
                        }
                    }

                    if (keyword.StreamStatusRequirement == StreamStatusRequirement.OfflineOnly && isLive.Value)
                    {
                        matches.Add(new KeywordMatchResult(keyword.Id, keyword.Name, Matched: true, Executed: false, "Stream status requirement not met."));
                        continue;
                    }
                }

                if (!string.IsNullOrWhiteSpace(keyword.GameRestriction))
                {
                    if (!resolvedGameAttempted)
                    {
                        resolvedGameAttempted = true;
                        resolvedGame = await this.ResolveCurrentGameCategoryAsync(
                            message.WorkspaceId,
                            message.PlatformId,
                            cancellationToken).ConfigureAwait(false);
                    }

                    if (string.IsNullOrWhiteSpace(resolvedGame)
                        || !string.Equals(resolvedGame, keyword.GameRestriction.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        matches.Add(new KeywordMatchResult(keyword.Id, keyword.Name, Matched: true, Executed: false, "Game restriction mismatch."));
                        continue;
                    }
                }

                if (permissionService is not null)
                {
                    if (actorExplicitlyDeniedRunCommand is null)
                    {
                        PermissionEvaluationResult runPerm = await permissionService
                            .EvaluateAsync(message.WorkspaceId, actorIdentity, BuiltInPermissionKeys.ActionRunCommand, cancellationToken)
                            .ConfigureAwait(false);
                        actorExplicitlyDeniedRunCommand = runPerm.EffectiveState == PermissionState.Deny;
                    }

                    if (actorExplicitlyDeniedRunCommand.Value)
                    {
                        matches.Add(new KeywordMatchResult(keyword.Id, keyword.Name, Matched: true, Executed: false, "Actor is explicitly denied command/keyword execution."));
                        continue;
                    }

                    if (!string.IsNullOrWhiteSpace(keyword.RequiredPermissionKey))
                    {
                        PermissionEvaluationResult keywordPerm = await permissionService
                            .EvaluateAsync(message.WorkspaceId, actorIdentity, keyword.RequiredPermissionKey.Trim(), cancellationToken)
                            .ConfigureAwait(false);

                        if (!keywordPerm.IsAllowed)
                        {
                            matches.Add(new KeywordMatchResult(keyword.Id, keyword.Name, Matched: true, Executed: false, keywordPerm.Reason));
                            continue;
                        }
                    }
                }

                string bucketKey = keyword.Id != Guid.Empty
                    ? $"keyword:{keyword.Id:N}"
                    : $"keyword:name:{keyword.Name}";

                CooldownCheckResult cooldownCheck = this._cooldownTracker.CheckCooldown(
                    message.WorkspaceId,
                    bucketKey,
                    message.PlatformId,
                    message.Sender.PlatformUserId,
                    keyword.GlobalCooldownSeconds,
                    keyword.UserCooldownSeconds);

                if (!cooldownCheck.IsAllowed)
                {
                    matches.Add(new KeywordMatchResult(keyword.Id, keyword.Name, Matched: true, Executed: false, "Cooldown active."));
                    continue;
                }

                CooldownSnapshot snapshot = this._cooldownTracker.RecordExecution(
                    message.WorkspaceId,
                    bucketKey,
                    message.PlatformId,
                    message.Sender.PlatformUserId,
                    keyword.GlobalCooldownSeconds,
                    keyword.UserCooldownSeconds);

                bool completed = false;
                try
                {
                    if (!resolvedGameAttempted)
                    {
                        resolvedGameAttempted = true;
                        resolvedGame = await this.ResolveCurrentGameCategoryAsync(
                            message.WorkspaceId,
                            message.PlatformId,
                            cancellationToken).ConfigureAwait(false);
                    }

                    completed = await this.ExecuteKeywordRoutineAsync(
                        message,
                        keyword,
                        resolvedGame,
                        actorIdentity,
                        cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    LogKeywordExecutionFailed(this._logger, keyword.Name, message.WorkspaceId, ex);
                }
                finally
                {
                    if (!completed)
                    {
                        this._cooldownTracker.RestoreCooldown(snapshot);
                    }
                }

                if (completed)
                {
                    executedCount++;
                    matches.Add(new KeywordMatchResult(keyword.Id, keyword.Name, Matched: true, Executed: true));
                }
                else
                {
                    matches.Add(new KeywordMatchResult(keyword.Id, keyword.Name, Matched: true, Executed: false, "Routine canceled or failed."));
                }
            }

            return matches is null
                ? KeywordEvaluationResult.Empty
                : new KeywordEvaluationResult(matchedCount, executedCount, matches.AsReadOnly());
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
    /// Removes <c>@username</c> mention tokens from <paramref name="rawText"/> while preserving surrounding non-mention text.
    /// </summary>
    /// <param name="rawText">The raw inbound chat message text.</param>
    /// <returns>The message text with mention tokens stripped and whitespace normalized.</returns>
    internal static string StripUserMentions(string rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return string.Empty;
        }

        string withoutMentions = MentionTokenRegex().Replace(rawText, string.Empty);
        return MultiWhitespaceRegex().Replace(withoutMentions, " ").Trim();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        this._eventSubscription?.Dispose();
        this._keywordCache.Clear();
        this._regexCache.Clear();
        this._routineCache.Clear();
    }

    /// <summary>
    /// Evaluates whether <paramref name="candidateText"/> matches <paramref name="keyword"/>.
    /// </summary>
    private bool IsPatternMatch(WorkspaceKeyword keyword, string candidateText)
    {
        if (string.IsNullOrWhiteSpace(candidateText))
        {
            return false;
        }

        if (!keyword.IsRegex)
        {
            StringComparison comparison = keyword.IsCaseSensitive
                ? StringComparison.Ordinal
                : StringComparison.OrdinalIgnoreCase;
            return candidateText.Contains(keyword.Pattern, comparison);
        }

        Regex? compiled = this.GetOrCompileRegex(keyword.Pattern, keyword.IsCaseSensitive);
        if (compiled is null)
        {
            return false;
        }

        try
        {
            return compiled.IsMatch(candidateText);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    /// <summary>
    /// Executes the parsed <see cref="CommandRoutine"/> AST for a matched keyword and enqueues rendered chat outputs.
    /// </summary>
    private async ValueTask<bool> ExecuteKeywordRoutineAsync(
        IChatMessage message,
        WorkspaceKeyword keyword,
        string? currentGameCategory,
        PlatformUserIdentity actorIdentity,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<CompiledRoutineStep> steps = this.GetOrCompileRoutineSteps(keyword);
        if (steps.Count == 0)
        {
            return true;
        }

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
            message,
            this._tagRegistry,
            currentGameCategory: currentGameCategory,
            actorIdentity: actorIdentity,
            serviceProvider: this._serviceProvider,
            dependencies: dependencies,
            timeProvider: this._timeProvider);
        evalContext.SetVariable("matchedKeyword", keyword.Name);

        List<string> renderedMessages = new(steps.Count);
        foreach (CompiledRoutineStep step in steps)
        {
            TagResult result = await TemplateEvaluator
                .EvaluateAsync(step.ParseResult.Root, evalContext, cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            if (evalContext.IsCanceled)
            {
                return false;
            }

            if (!string.IsNullOrWhiteSpace(result.Value))
            {
                renderedMessages.Add(result.Value.Trim());
            }
        }

        if (this._outboundDispatcher is not null)
        {
            foreach (string text in renderedMessages)
            {
                OutboundChatMessage outbound = new(
                    message.WorkspaceId,
                    message.PlatformId,
                    message.Channel.ChannelId,
                    text,
                    OutboundChatPriority.CommandReply,
                    OutboundTargetScope.OriginPlatform,
                    DuplicateMessagePolicy.PlatformDefault);

                await this._outboundDispatcher.EnqueueAsync(outbound, cancellationToken).ConfigureAwait(false);
            }
        }

        return true;
    }

    /// <summary>
    /// Loads workspace keywords from the cache or repository.
    /// </summary>
    private async ValueTask<IReadOnlyList<WorkspaceKeyword>> GetCachedKeywordsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        if (this._keywordCache.TryGetValue(workspaceId, out IReadOnlyList<WorkspaceKeyword>? cached))
        {
            return cached;
        }

        if (this._keywordRepository is null)
        {
            return [];
        }

        long epochBeforeLoad = Interlocked.Read(ref this._cacheEpoch);
        IReadOnlyList<WorkspaceKeyword> loaded = await this._keywordRepository
            .GetKeywordsAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);

        if (Interlocked.Read(ref this._cacheEpoch) == epochBeforeLoad)
        {
            this._keywordCache[workspaceId] = loaded;
        }

        return loaded;
    }

    /// <summary>
    /// Retrieves or compiles a linear-time <see cref="RegexOptions.NonBacktracking"/> regex for a keyword rule.
    /// </summary>
    private Regex? GetOrCompileRegex(string pattern, bool isCaseSensitive)
    {
        RegexCacheKey key = new(pattern, isCaseSensitive);
        return this._regexCache.GetOrAdd(
            key,
            static cacheKey =>
            {
                try
                {
                    return CompileNonBacktrackingRegex(cacheKey.Pattern, cacheKey.IsCaseSensitive);
                }
                catch (RegexParseException)
                {
                    return null;
                }
                catch (NotSupportedException)
                {
                    return null;
                }
                catch (ArgumentException)
                {
                    return null;
                }
            });
    }

    /// <summary>
    /// Retrieves or parses the compiled AST steps for a keyword's <see cref="WorkspaceKeyword.RoutineJson"/>.
    /// </summary>
    private IReadOnlyList<CompiledRoutineStep> GetOrCompileRoutineSteps(WorkspaceKeyword keyword)
    {
        string routineJson = keyword.RoutineJson ?? string.Empty;
        RoutineCacheKey key = new(keyword.Id, routineJson);
        return this._routineCache.GetOrAdd(
            key,
            cacheKey =>
            {
                CommandRoutine routine = CommandRoutine.Parse(cacheKey.RoutineJson);
                IReadOnlyList<string> messages = routine.GetChatMessages();
                List<CompiledRoutineStep> compiled = new(messages.Count);
                foreach (string template in messages)
                {
                    compiled.Add(new CompiledRoutineStep(template, TemplateParser.Parse(template, this._tagRegistry)));
                }

                return compiled.AsReadOnly();
            });
    }

    /// <summary>
    /// Resolves the current stream game or category for <paramref name="workspaceId"/>.
    /// </summary>
    private async ValueTask<string?> ResolveCurrentGameCategoryAsync(
        Guid workspaceId,
        string platformId,
        CancellationToken cancellationToken)
    {
        if (this._streamStatusProvider is null)
        {
            return null;
        }

        string? category = await this._streamStatusProvider
            .GetCurrentGameCategoryAsync(workspaceId, platformId, cancellationToken)
            .ConfigureAwait(false);

        return category ?? await this._streamStatusProvider
            .GetCurrentGameCategoryAsync(workspaceId, platformId: null, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Resolves <see cref="IPermissionService"/> from the direct override, DI scope factory, or service provider.
    /// </summary>
    private IPermissionService? ResolvePermissionService(ref AsyncServiceScope? ownedScope)
    {
        if (this._permissionServiceOverride is not null)
        {
            return this._permissionServiceOverride;
        }

        if (this._scopeFactory is not null)
        {
            ownedScope = this._scopeFactory.CreateAsyncScope();
            return ownedScope.Value.ServiceProvider.GetService<IPermissionService>();
        }

        return this._serviceProvider?.GetService(typeof(IPermissionService)) as IPermissionService;
    }

    /// <summary>
    /// Invalidates cached keyword lists and compiled routines on <see cref="CommandsInvalidatedEvent"/>.
    /// </summary>
    private ValueTask OnCommandsInvalidatedAsync(CommandsInvalidatedEvent evt, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _ = Interlocked.Increment(ref this._cacheEpoch);

        if (evt.WorkspaceId is Guid workspaceId)
        {
            _ = this._keywordCache.TryRemove(workspaceId, out _);
        }
        else
        {
            this._keywordCache.Clear();
            this._routineCache.Clear();
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Compiles a keyword regular expression using <see cref="RegexOptions.NonBacktracking"/> and <see cref="DefaultMatchTimeout"/>.
    /// </summary>
    private static Regex CompileNonBacktrackingRegex(string pattern, bool isCaseSensitive)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pattern);
        RegexOptions options = RegexOptions.NonBacktracking | RegexOptions.CultureInvariant;
        if (!isCaseSensitive)
        {
            options |= RegexOptions.IgnoreCase;
        }

        return new(pattern, options, DefaultMatchTimeout);
    }

    /// <summary>
    /// Matches <c>@username</c> mention tokens anchored at start-of-string or preceded by whitespace.
    /// </summary>
    [GeneratedRegex(@"(?:^|(?<=\s))@[\w.-]+", RegexOptions.CultureInvariant)]
    private static partial Regex MentionTokenRegex();

    /// <summary>
    /// Collapses consecutive whitespace runs after mention token removal.
    /// </summary>
    [GeneratedRegex(@"\s{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex MultiWhitespaceRegex();

    /// <summary>
    /// Logs an unexpected failure while executing a keyword routine.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Keyword '{KeywordName}' execution failed in workspace {WorkspaceId}.")]
    private static partial void LogKeywordExecutionFailed(ILogger logger, string keywordName, Guid workspaceId, Exception exception);

    /// <summary>
    /// Cache key identifying a compiled keyword regex pattern.
    /// </summary>
    private readonly record struct RegexCacheKey(string Pattern, bool IsCaseSensitive) : IEquatable<RegexCacheKey>
    {
        /// <inheritdoc/>
        public bool Equals(RegexCacheKey other) =>
            this.IsCaseSensitive == other.IsCaseSensitive
            && string.Equals(this.Pattern, other.Pattern, StringComparison.Ordinal);

        /// <inheritdoc/>
        public override int GetHashCode() =>
            HashCode.Combine(this.IsCaseSensitive, StringComparer.Ordinal.GetHashCode(this.Pattern));
    }

    /// <summary>
    /// Cache key identifying a compiled keyword routine AST.
    /// </summary>
    private readonly record struct RoutineCacheKey(Guid KeywordId, string RoutineJson);
}
