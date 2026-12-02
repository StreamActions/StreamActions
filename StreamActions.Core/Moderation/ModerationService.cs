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
using StreamActions.Core.Commands;
using StreamActions.Core.Entities.Features;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace StreamActions.Core.Moderation;

/// <summary>
/// Implements the automated chat moderation pipeline, dry-run simulation, zero-bypass alert payload screening, and strike forgiveness.
/// </summary>
public sealed partial class ModerationService : IModerationService
{
    /// <summary>
    /// Fallback English moderation warning template used when localization is unavailable.
    /// </summary>
    private const string _fallbackWarningTemplate = "{sender}, your message was removed by automated moderation ({1}).";

    /// <summary>
    /// Backing moderation persistence store.
    /// </summary>
    private readonly IModerationStore _moderationStore;

    /// <summary>
    /// Temporary user permit manager.
    /// </summary>
    private readonly IPermitService _permitService;

    /// <summary>
    /// Static and escalating punishment policy evaluator.
    /// </summary>
    private readonly ModerationPolicyEvaluator _policyEvaluator;

    /// <summary>
    /// Platform enforcement and warning delivery executor.
    /// </summary>
    private readonly ModerationEnforcementExecutor _enforcementExecutor;

    /// <summary>
    /// Linear-time URL and IANA TLD link filter.
    /// </summary>
    private readonly TldLinkFilter _linkFilter;

    /// <summary>
    /// Optional external/instance-wide blocklist subscription scanner.
    /// </summary>
    private readonly IBlocklistSubscriptionService? _blocklistService;

    /// <summary>
    /// Optional emergency lockdown service.
    /// </summary>
    private readonly ILockdownService? _lockdownService;

    /// <summary>
    /// Optional raid and new-account chat burst shield service.
    /// </summary>
    private readonly IRaidBurstShieldService? _raidBurstShieldService;

    /// <summary>
    /// Registered chat platforms keyed by normalized platform identifier.
    /// </summary>
    private readonly Dictionary<string, IChatPlatform> _platforms;

    /// <summary>
    /// Optional event bus for publishing <see cref="ModerationEvent"/> notifications.
    /// </summary>
    private readonly IEventBus? _eventBus;

    /// <summary>
    /// Optional stream status provider used to resolve current game/category when omitted.
    /// </summary>
    private readonly IStreamStatusProvider? _streamStatusProvider;

    /// <summary>
    /// Optional localizer for workspace warning templates.
    /// </summary>
    private readonly IStreamActionsLocalizer? _localizer;

    /// <summary>
    /// Optional DI scope factory used to resolve scoped <see cref="IPermissionService"/> instances.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Optional direct <see cref="IPermissionService"/> override for unit testing.
    /// </summary>
    private readonly IPermissionService? _permissionService;

    /// <summary>
    /// Time provider used for account age calculation and event timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger used for non-fatal moderation diagnostics.
    /// </summary>
    private readonly ILogger<ModerationService> _logger;

    /// <summary>
    /// Cached compiled per-workspace rule snapshots keyed by workspace identifier.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, CachedWorkspaceRules> _ruleCache = new();

    /// <summary>
    /// Cached parsed workspace settings policies and allowlists keyed by workspace identifier.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, CachedWorkspaceSettings> _settingsCache = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="ModerationService"/> class for dependency injection.
    /// </summary>
    /// <param name="moderationStore">The moderation persistence store.</param>
    /// <param name="permitService">The temporary permit service.</param>
    /// <param name="policyEvaluator">The punishment policy evaluator.</param>
    /// <param name="enforcementExecutor">The platform enforcement executor.</param>
    /// <param name="linkFilter">Optional link/TLD filter; defaults to <see cref="TldLinkFilter.Default"/>.</param>
    /// <param name="blocklistService">Optional blocklist subscription service.</param>
    /// <param name="lockdownService">Optional emergency lockdown service.</param>
    /// <param name="raidBurstShieldService">Optional raid burst shield service.</param>
    /// <param name="platforms">Optional registered chat platform adapters.</param>
    /// <param name="eventBus">Optional event bus.</param>
    /// <param name="streamStatusProvider">Optional stream status provider.</param>
    /// <param name="localizer">Optional localizer.</param>
    /// <param name="scopeFactory">Optional DI scope factory for resolving <see cref="IPermissionService"/>.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger instance.</param>
    [ActivatorUtilitiesConstructor]
    public ModerationService(
        IModerationStore moderationStore,
        IPermitService permitService,
        ModerationPolicyEvaluator policyEvaluator,
        ModerationEnforcementExecutor enforcementExecutor,
        TldLinkFilter? linkFilter = null,
        IBlocklistSubscriptionService? blocklistService = null,
        ILockdownService? lockdownService = null,
        IRaidBurstShieldService? raidBurstShieldService = null,
        IEnumerable<IChatPlatform>? platforms = null,
        IEventBus? eventBus = null,
        IStreamStatusProvider? streamStatusProvider = null,
        IStreamActionsLocalizer? localizer = null,
        IServiceScopeFactory? scopeFactory = null,
        TimeProvider? timeProvider = null,
        ILogger<ModerationService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(moderationStore);
        ArgumentNullException.ThrowIfNull(permitService);
        ArgumentNullException.ThrowIfNull(policyEvaluator);
        ArgumentNullException.ThrowIfNull(enforcementExecutor);

        this._moderationStore = moderationStore;
        this._permitService = permitService;
        this._policyEvaluator = policyEvaluator;
        this._enforcementExecutor = enforcementExecutor;
        this._linkFilter = linkFilter ?? TldLinkFilter.Default;
        this._blocklistService = blocklistService;
        this._lockdownService = lockdownService;
        this._raidBurstShieldService = raidBurstShieldService;
        this._platforms = BuildPlatformMap(platforms);
        this._eventBus = eventBus;
        this._streamStatusProvider = streamStatusProvider;
        this._localizer = localizer;
        this._scopeFactory = scopeFactory;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<ModerationService>.Instance;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ModerationService"/> class with an explicit <see cref="IPermissionService"/> for unit testing.
    /// </summary>
    /// <param name="moderationStore">The moderation persistence store.</param>
    /// <param name="permitService">The temporary permit service.</param>
    /// <param name="policyEvaluator">The punishment policy evaluator.</param>
    /// <param name="enforcementExecutor">The platform enforcement executor.</param>
    /// <param name="permissionService">Optional direct permission service override.</param>
    /// <param name="linkFilter">Optional link/TLD filter.</param>
    /// <param name="blocklistService">Optional blocklist subscription service.</param>
    /// <param name="lockdownService">Optional lockdown service.</param>
    /// <param name="raidBurstShieldService">Optional raid burst shield service.</param>
    /// <param name="platforms">Optional registered chat platforms.</param>
    /// <param name="eventBus">Optional event bus.</param>
    /// <param name="streamStatusProvider">Optional stream status provider.</param>
    /// <param name="localizer">Optional localizer.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="logger">Optional logger instance.</param>
    internal ModerationService(
        IModerationStore moderationStore,
        IPermitService permitService,
        ModerationPolicyEvaluator policyEvaluator,
        ModerationEnforcementExecutor enforcementExecutor,
        IPermissionService? permissionService,
        TldLinkFilter? linkFilter = null,
        IBlocklistSubscriptionService? blocklistService = null,
        ILockdownService? lockdownService = null,
        IRaidBurstShieldService? raidBurstShieldService = null,
        IEnumerable<IChatPlatform>? platforms = null,
        IEventBus? eventBus = null,
        IStreamStatusProvider? streamStatusProvider = null,
        IStreamActionsLocalizer? localizer = null,
        TimeProvider? timeProvider = null,
        ILogger<ModerationService>? logger = null)
        : this(
            moderationStore,
            permitService,
            policyEvaluator,
            enforcementExecutor,
            linkFilter,
            blocklistService,
            lockdownService,
            raidBurstShieldService,
            platforms,
            eventBus,
            streamStatusProvider,
            localizer,
            scopeFactory: null,
            timeProvider,
            logger) =>
        this._permissionService = permissionService;

    /// <inheritdoc />
    public async ValueTask<ModerationResult> EvaluateAndEnforceMessageAsync(
        IChatMessage message,
        string? currentGame = null,
        string? currentTitle = null,
        bool isSuspiciousUser = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        AsyncServiceScope? ownedScope = null;
        IPermissionService? permissionService = this._permissionService;
        if (permissionService is null && this._scopeFactory is not null)
        {
            ownedScope = this._scopeFactory.CreateAsyncScope();
            permissionService = ownedScope.Value.ServiceProvider.GetService<IPermissionService>();
        }

        try
        {
            PlatformUserIdentity actorIdentity = message.Sender.ToIdentity();

            if (permissionService is not null)
            {
                PlatformUserIdentity featureActor = actorIdentity.IsRoot || actorIdentity.IsGlobalAdmin
                    ? actorIdentity
                    : new PlatformUserIdentity(
                        message.PlatformId,
                        "__workspace__",
                        "workspace",
                        PlatformUserDesignations.Broadcaster);

                bool featureAllowed = await permissionService
                    .IsAllowedAsync(message.WorkspaceId, featureActor, BuiltInPermissionKeys.FeatureModeration, cancellationToken)
                    .ConfigureAwait(false);

                if (!featureAllowed)
                {
                    return new ModerationResult
                    {
                        IsAllowed = true,
                        RawText = message.RawText,
                        NormalizedText = message.RawText,
                        Reason = "Moderation feature is disabled for this workspace.",
                    };
                }
            }

            WorkspaceModerationSettings settings = await this._moderationStore
                .GetOrCreateSettingsAsync(message.WorkspaceId, cancellationToken)
                .ConfigureAwait(false);

            if (!settings.IsEnabled)
            {
                return new ModerationResult
                {
                    IsAllowed = true,
                    RawText = message.RawText,
                    NormalizedText = message.RawText,
                    Reason = "Moderation is disabled for this workspace.",
                };
            }

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            int? accountAgeDays = message.Sender.AccountCreatedAtUtc is DateTimeOffset createdAt
                ? Math.Max(0, (int)Math.Floor((now - createdAt).TotalDays))
                : null;

            if (this._raidBurstShieldService is not null && settings.BurstShieldEnabled)
            {
                _ = await this._raidBurstShieldService
                    .RecordChatMessageAsync(message, accountAgeDays, cancellationToken)
                    .ConfigureAwait(false);

                settings = await this._moderationStore
                    .GetOrCreateSettingsAsync(message.WorkspaceId, cancellationToken)
                    .ConfigureAwait(false);
            }

            string normalizedText = UnicodeHomoglyphNormalizer.Normalize(message.RawText);

            // 1. Emergency Lockdown check (handles auto-expiry when ILockdownService is present).
            LockdownStatus lockdownStatus = this._lockdownService is not null
                ? await this._lockdownService.GetStatusAsync(message.WorkspaceId, cancellationToken).ConfigureAwait(false)
                : GetInlineLockdownStatus(settings, now);

            if (lockdownStatus.IsActive)
            {
                bool exemptFromLockdown = this._lockdownService is not null
                    ? await this._lockdownService.IsExemptFromLockdownAsync(message, settings, cancellationToken).ConfigureAwait(false)
                    : await IsInlineExemptFromLockdownAsync(message, settings, permissionService, cancellationToken).ConfigureAwait(false);

                if (!exemptFromLockdown)
                {
                    ModerationActionType lockdownAction = lockdownStatus.Policy == LockdownPolicy.TimeoutAllNonExempt
                        ? ModerationActionType.Timeout
                        : ModerationActionType.DeleteOnly;
                    int? lockdownTimeout = lockdownAction == ModerationActionType.Timeout
                        ? Math.Max(1, lockdownStatus.TimeoutSeconds)
                        : null;
                    string lockdownReason = string.IsNullOrWhiteSpace(lockdownStatus.Reason)
                        ? $"Channel is in emergency lockdown ({lockdownStatus.Policy})."
                        : lockdownStatus.Reason;

                    if (this._platforms.TryGetValue(message.PlatformId, out IChatPlatform? lockdownPlatform))
                    {
                        _ = await this._enforcementExecutor.ExecuteAsync(
                            lockdownPlatform,
                            message,
                            lockdownAction,
                            lockdownTimeout,
                            WarningDeliveryMode.Silent,
                            sendWarning: false,
                            warningMessage: null,
                            reason: lockdownReason,
                            cancellationToken).ConfigureAwait(false);
                    }

                    await this.PublishModerationEventAsync(
                        message.WorkspaceId,
                        "message.blocked",
                        message.PlatformId,
                        message.Channel.ChannelId,
                        message.Sender.PlatformUserId,
                        message.Sender.Username,
                        ModerationFilterCategory.Lockdown,
                        matchedRuleId: null,
                        lockdownAction,
                        WarningDeliveryMode.Silent,
                        lockdownReason,
                        permitConsumed: false,
                        now,
                        cancellationToken).ConfigureAwait(false);

                    return new ModerationResult
                    {
                        IsAllowed = false,
                        FilterCategory = ModerationFilterCategory.Lockdown,
                        RecommendedAction = lockdownAction,
                        TimeoutDurationSeconds = lockdownTimeout,
                        WarningDeliveryMode = WarningDeliveryMode.Silent,
                        SendWarning = false,
                        RawText = message.RawText,
                        NormalizedText = normalizedText,
                        Reason = lockdownReason,
                    };
                }
            }

            // 2. Broadcaster / Moderator / granular moderation.bypass_* checks.
            PlatformUserDesignations designations = message.Sender.Designations;
            if (designations.HasFlag(PlatformUserDesignations.Broadcaster)
                || designations.HasFlag(PlatformUserDesignations.Moderator))
            {
                return new ModerationResult
                {
                    IsAllowed = true,
                    RawText = message.RawText,
                    NormalizedText = normalizedText,
                    Reason = "Sender bypassed moderation by platform role.",
                };
            }

            BypassFlags bypass = await ResolveBypassFlagsAsync(
                message.WorkspaceId,
                actorIdentity,
                permissionService,
                cancellationToken).ConfigureAwait(false);

            if (bypass is { BypassLinks: true, BypassCaps: true, BypassSpam: true })
            {
                return new ModerationResult
                {
                    IsAllowed = true,
                    RawText = message.RawText,
                    NormalizedText = normalizedText,
                    Reason = "Sender bypassed moderation via permissions.",
                };
            }

            // 3. Evaluate moderation filters.
            string? resolvedGame = currentGame;
            if (resolvedGame is null && this._streamStatusProvider is not null)
            {
                resolvedGame = await this._streamStatusProvider
                    .GetCurrentGameCategoryAsync(message.WorkspaceId, message.PlatformId, cancellationToken)
                    .ConfigureAwait(false);
            }

            FilterHit? hit = await this.EvaluateFiltersAsync(
                message.WorkspaceId,
                settings,
                normalizedText,
                resolvedGame,
                currentTitle,
                message.IsFirstMessage,
                accountAgeDays,
                isSuspiciousUser,
                bypass,
                applyUserContextRules: true,
                evaluateCapsAndSymbols: true,
                cancellationToken).ConfigureAwait(false);

            if (hit is null)
            {
                return new ModerationResult
                {
                    IsAllowed = true,
                    RawText = message.RawText,
                    NormalizedText = normalizedText,
                };
            }

            // 4. Temporary Permit check (consumes 1 use without incrementing strikes).
            bool permitConsumed = await this.TryConsumeUserPermitAsync(
                message.WorkspaceId,
                message.PlatformId,
                message.Sender.PlatformUserId,
                message.Sender.Username,
                hit.Category,
                cancellationToken).ConfigureAwait(false);

            if (permitConsumed)
            {
                const string permitReason = "Allowed by temporary moderation permit.";
                await this.PublishModerationEventAsync(
                    message.WorkspaceId,
                    "permit.consumed",
                    message.PlatformId,
                    message.Channel.ChannelId,
                    message.Sender.PlatformUserId,
                    message.Sender.Username,
                    hit.Category,
                    hit.Rule?.Id,
                    ModerationActionType.None,
                    warningDeliveryMode: null,
                    permitReason,
                    permitConsumed: true,
                    now,
                    cancellationToken).ConfigureAwait(false);

                return new ModerationResult
                {
                    IsAllowed = true,
                    MatchedRuleId = hit.Rule?.Id,
                    MatchedRuleName = hit.Rule?.Name,
                    FilterCategory = hit.Category,
                    RecommendedAction = ModerationActionType.None,
                    PermitConsumed = true,
                    RawText = message.RawText,
                    NormalizedText = normalizedText,
                    MatchedText = hit.MatchedText,
                    Reason = permitReason,
                };
            }

            // 5. Resolve Punishment Policy & Strike Escalation.
            CachedWorkspaceSettings parsedSettings = this.GetOrParseWorkspaceSettings(settings);
            ModerationPunishmentPolicy policy = ResolvePunishmentPolicy(hit.Rule, hit.Category, parsedSettings.CategoryPolicies);

            UserModerationRecord? existingRecord = policy.Mode == PunishmentMode.Escalating
                ? await this._moderationStore.GetUserRecordAsync(
                    message.WorkspaceId,
                    message.PlatformId,
                    message.Sender.PlatformUserId,
                    hit.Category,
                    cancellationToken).ConfigureAwait(false)
                : null;

            ModerationPolicyDecision decision = this._policyEvaluator.Evaluate(
                policy,
                settings.DefaultWarningDeliveryMode,
                existingRecord);

            if (decision.ShouldIncrementStrikes)
            {
                UserModerationRecord updatedRecord = new()
                {
                    Id = existingRecord?.Id ?? Guid.NewGuid(),
                    WorkspaceId = message.WorkspaceId,
                    PlatformId = message.PlatformId,
                    PlatformUserId = message.Sender.PlatformUserId,
                    Username = message.Sender.Username,
                    FilterCategory = hit.Category,
                    StrikeCount = decision.NewStrikeCount,
                    LastOffenseAtUtc = now,
                    LastActionType = decision.ActionType,
                    LastMatchedRuleId = hit.Rule?.Id,
                    UpdatedAtUtc = now,
                };

                _ = await this._moderationStore
                    .UpsertUserRecordAsync(updatedRecord, cancellationToken)
                    .ConfigureAwait(false);
            }

            string? warningMessage = null;
            if (decision.SendWarning && decision.ActionType != ModerationActionType.DeleteOnly)
            {
                warningMessage = await this.FormatWarningMessageAsync(
                    message.WorkspaceId,
                    message.Sender.DisplayName,
                    decision.WarningTemplate,
                    hit.Category,
                    hit.Reason,
                    cancellationToken).ConfigureAwait(false);
            }

            if (this._platforms.TryGetValue(message.PlatformId, out IChatPlatform? platform))
            {
                _ = await this._enforcementExecutor.ExecuteAsync(
                    platform,
                    message,
                    decision.ActionType,
                    decision.DurationSeconds,
                    decision.EffectiveWarningDeliveryMode,
                    decision.SendWarning,
                    warningMessage,
                    hit.Reason,
                    cancellationToken).ConfigureAwait(false);
            }

            await this.PublishModerationEventAsync(
                message.WorkspaceId,
                "message.blocked",
                message.PlatformId,
                message.Channel.ChannelId,
                message.Sender.PlatformUserId,
                message.Sender.Username,
                hit.Category,
                hit.Rule?.Id,
                decision.ActionType,
                decision.EffectiveWarningDeliveryMode,
                hit.Reason,
                permitConsumed: false,
                now,
                cancellationToken).ConfigureAwait(false);

            return new ModerationResult
            {
                IsAllowed = false,
                MatchedRuleId = hit.Rule?.Id,
                MatchedRuleName = hit.Rule?.Name,
                FilterCategory = hit.Category,
                RecommendedAction = decision.ActionType,
                TimeoutDurationSeconds = decision.DurationSeconds,
                WarningDeliveryMode = decision.EffectiveWarningDeliveryMode,
                SendWarning = decision.SendWarning,
                WarningMessage = warningMessage,
                PermitConsumed = false,
                CurrentStrikeCount = decision.NewStrikeCount,
                RawText = message.RawText,
                NormalizedText = normalizedText,
                MatchedText = hit.MatchedText,
                Reason = hit.Reason,
            };
        }
        finally
        {
            if (ownedScope.HasValue)
            {
                await ownedScope.Value.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask<ModerationSimulationResult> SimulateAsync(
        Guid workspaceId,
        string sampleText,
        string? currentGame = null,
        string? currentTitle = null,
        bool isFirstMessage = false,
        int? accountAgeDays = null,
        bool isSuspiciousUser = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sampleText);

        WorkspaceModerationSettings settings = await this._moderationStore
            .GetOrCreateSettingsAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);

        string normalizedText = UnicodeHomoglyphNormalizer.Normalize(sampleText);

        if (!settings.IsEnabled)
        {
            return new ModerationSimulationResult
            {
                IsAllowed = true,
                RawText = sampleText,
                NormalizedText = normalizedText,
                WouldApplyAction = ModerationActionType.None,
                WouldDeliveryMode = settings.DefaultWarningDeliveryMode,
                Reason = "Moderation is disabled for this workspace.",
            };
        }

        FilterHit? hit = await this.EvaluateFiltersAsync(
            workspaceId,
            settings,
            normalizedText,
            currentGame,
            currentTitle,
            isFirstMessage,
            accountAgeDays,
            isSuspiciousUser,
            BypassFlags.None,
            applyUserContextRules: true,
            evaluateCapsAndSymbols: true,
            cancellationToken).ConfigureAwait(false);

        if (hit is null)
        {
            return new ModerationSimulationResult
            {
                IsAllowed = true,
                RawText = sampleText,
                NormalizedText = normalizedText,
                WouldApplyAction = ModerationActionType.None,
                WouldDeliveryMode = settings.DefaultWarningDeliveryMode,
                Reason = "Sample text passed all moderation filters.",
            };
        }

        CachedWorkspaceSettings parsedSettings = this.GetOrParseWorkspaceSettings(settings);
        ModerationPunishmentPolicy policy = ResolvePunishmentPolicy(hit.Rule, hit.Category, parsedSettings.CategoryPolicies);
        ModerationPolicyDecision decision = this._policyEvaluator.Evaluate(
            policy,
            settings.DefaultWarningDeliveryMode,
            existingRecord: null);

        return new ModerationSimulationResult
        {
            IsAllowed = false,
            RawText = sampleText,
            NormalizedText = normalizedText,
            MatchedRuleId = hit.Rule?.Id,
            MatchedRuleName = hit.Rule?.Name,
            FilterCategory = hit.Category,
            MatchedText = hit.MatchedText,
            WouldApplyAction = decision.ActionType,
            WouldApplyDurationSeconds = decision.DurationSeconds,
            WouldDeliveryMode = decision.EffectiveWarningDeliveryMode,
            Reason = hit.Reason,
        };
    }

    /// <inheritdoc />
    public async ValueTask<AlertPayloadModerationResult> EvaluateAlertPayloadAsync(
        Guid workspaceId,
        string? actorDisplayName,
        string? viewerMessageText,
        string eventCategory,
        string? currentGame = null,
        string? currentTitle = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventCategory);

        WorkspaceModerationSettings settings = await this._moderationStore
            .GetOrCreateSettingsAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);

        if (!settings.IsEnabled)
        {
            return new AlertPayloadModerationResult
            {
                IsAllowed = true,
            };
        }

        string? resolvedGame = currentGame;
        if (resolvedGame is null && this._streamStatusProvider is not null)
        {
            resolvedGame = await this._streamStatusProvider
                .GetCurrentGameCategoryAsync(workspaceId, platformId: null, cancellationToken)
                .ConfigureAwait(false);
        }

        if (!string.IsNullOrWhiteSpace(actorDisplayName))
        {
            string normalizedActor = UnicodeHomoglyphNormalizer.Normalize(actorDisplayName);
            FilterHit? actorHit = await this.EvaluateFiltersAsync(
                workspaceId,
                settings,
                normalizedActor,
                resolvedGame,
                currentTitle,
                isFirstMessage: false,
                accountAgeDays: null,
                isSuspiciousUser: false,
                BypassFlags.None,
                applyUserContextRules: false,
                evaluateCapsAndSymbols: settings.ScreenAlertPayloadsForCapsAndSymbols,
                cancellationToken).ConfigureAwait(false);

            if (actorHit is not null)
            {
                await this.PublishAlertHeldEventAsync(
                    workspaceId,
                    actorDisplayName,
                    eventCategory,
                    "username",
                    actorHit,
                    cancellationToken).ConfigureAwait(false);

                return new AlertPayloadModerationResult
                {
                    IsAllowed = false,
                    MatchedRuleId = actorHit.Rule?.Id,
                    MatchedRuleName = actorHit.Rule?.Name,
                    FilterCategory = actorHit.Category,
                    Reason = actorHit.Reason,
                    NormalizedMatchedText = actorHit.MatchedText,
                    MatchedField = "username",
                };
            }
        }

        if (!string.IsNullOrWhiteSpace(viewerMessageText))
        {
            string normalizedMessage = UnicodeHomoglyphNormalizer.Normalize(viewerMessageText);
            FilterHit? messageHit = await this.EvaluateFiltersAsync(
                workspaceId,
                settings,
                normalizedMessage,
                resolvedGame,
                currentTitle,
                isFirstMessage: false,
                accountAgeDays: null,
                isSuspiciousUser: false,
                BypassFlags.None,
                applyUserContextRules: false,
                evaluateCapsAndSymbols: settings.ScreenAlertPayloadsForCapsAndSymbols,
                cancellationToken).ConfigureAwait(false);

            if (messageHit is not null)
            {
                await this.PublishAlertHeldEventAsync(
                    workspaceId,
                    actorDisplayName,
                    eventCategory,
                    "message",
                    messageHit,
                    cancellationToken).ConfigureAwait(false);

                return new AlertPayloadModerationResult
                {
                    IsAllowed = false,
                    MatchedRuleId = messageHit.Rule?.Id,
                    MatchedRuleName = messageHit.Rule?.Name,
                    FilterCategory = messageHit.Category,
                    Reason = messageHit.Reason,
                    NormalizedMatchedText = messageHit.MatchedText,
                    MatchedField = "message",
                };
            }
        }

        return new AlertPayloadModerationResult
        {
            IsAllowed = true,
        };
    }

    /// <inheritdoc />
    public async ValueTask<int> ResetUserStrikesAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        ModerationFilterCategory? category = null,
        string? forgivenByUserId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(platformUserId);

        int resetCount = await this._moderationStore
            .ResetUserStrikesAsync(workspaceId, platformId, platformUserId, category, cancellationToken)
            .ConfigureAwait(false);

        if (resetCount > 0 && this._eventBus is not null)
        {
            string reason = string.IsNullOrWhiteSpace(forgivenByUserId)
                ? "Moderation strikes forgiven."
                : $"Moderation strikes forgiven by {forgivenByUserId.Trim()}.";

            await this.PublishModerationEventAsync(
                workspaceId,
                "strikes.forgiven",
                platformId,
                channelId: null,
                platformUserId,
                username: null,
                category,
                matchedRuleId: null,
                actionType: null,
                warningDeliveryMode: null,
                reason,
                permitConsumed: false,
                this._timeProvider.GetUtcNow(),
                cancellationToken).ConfigureAwait(false);
        }

        return resetCount;
    }

    /// <inheritdoc />
    public FilterValidationResult ValidateFilterRule(ModerationFilterRule rule) =>
        FilterValidator.Validate(rule);

    /// <inheritdoc />
    public void InvalidateWorkspaceCache(Guid workspaceId)
    {
        _ = this._ruleCache.TryRemove(workspaceId, out _);
        _ = this._settingsCache.TryRemove(workspaceId, out _);
    }

    /// <summary>
    /// Evaluates blocklists, link/TLD filter, workspace filter rules, and optional caps/symbols filters against <paramref name="normalizedText"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="settings">The workspace moderation settings.</param>
    /// <param name="normalizedText">The Unicode-normalized text to evaluate.</param>
    /// <param name="currentGame">Optional active stream game or category.</param>
    /// <param name="currentTitle">Optional active stream title.</param>
    /// <param name="isFirstMessage">Whether the sender is a first-time chatter.</param>
    /// <param name="accountAgeDays">Optional sender account age in days.</param>
    /// <param name="isSuspiciousUser">Whether the sender is flagged as suspicious.</param>
    /// <param name="bypass">Granular bypass permission flags.</param>
    /// <param name="applyUserContextRules">Whether user-specific rules (first-time chatter, account age, suspicious user) should be evaluated.</param>
    /// <param name="evaluateCapsAndSymbols">Whether caps and symbols filters should be evaluated.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The first matching <see cref="FilterHit"/>, or <see langword="null"/> if clean.</returns>
    private async ValueTask<FilterHit?> EvaluateFiltersAsync(
        Guid workspaceId,
        WorkspaceModerationSettings settings,
        string normalizedText,
        string? currentGame,
        string? currentTitle,
        bool isFirstMessage,
        int? accountAgeDays,
        bool isSuspiciousUser,
        BypassFlags bypass,
        bool applyUserContextRules,
        bool evaluateCapsAndSymbols,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(normalizedText))
        {
            return null;
        }

        // 1. Blocklist Subscriptions (SearchValues<string>).
        if (!bypass.BypassSpam && this._blocklistService is not null)
        {
            BlocklistMatch? blocklistMatch = await this._blocklistService
                .FindMatchAsync(workspaceId, normalizedText, cancellationToken)
                .ConfigureAwait(false);

            if (blocklistMatch is not null)
            {
                return new FilterHit(
                    ModerationFilterCategory.Blocklist,
                    Rule: null,
                    blocklistMatch.MatchedEntry,
                    $"Matched blocklist subscription '{blocklistMatch.SubscriptionName}'.");
            }
        }

        CachedWorkspaceSettings parsedSettings = this.GetOrParseWorkspaceSettings(settings);

        // 2. Link / TLD Filter.
        if (settings.LinkFilterEnabled && !bypass.BypassLinks)
        {
            LinkFilterMatch? linkMatch = this._linkFilter.FindFirstDisallowedLink(
                normalizedText,
                parsedSettings.AllowedDomains,
                settings.LinkFilterMode);
            if (linkMatch is not null)
            {
                return new FilterHit(
                    ModerationFilterCategory.Links,
                    Rule: null,
                    linkMatch.MatchedText,
                    $"Unauthorized link detected ({linkMatch.Host}).");
            }
        }

        // 3. Workspace Filter Rules (SearchValues<string> phrase fast-path + NonBacktracking regex + contextual gates).
        FilterHit? ruleHit = await this.EvaluateWorkspaceRulesAsync(
            workspaceId,
            normalizedText,
            currentGame,
            currentTitle,
            isFirstMessage,
            accountAgeDays,
            isSuspiciousUser,
            bypass,
            applyUserContextRules,
            cancellationToken).ConfigureAwait(false);

        if (ruleHit is not null)
        {
            return ruleHit;
        }

        // 4. Caps & Symbols Filters.
        if (evaluateCapsAndSymbols && !bypass.BypassCaps)
        {
            FilterHit? capsOrSymbolsHit = EvaluateCapsAndSymbols(settings, normalizedText);
            if (capsOrSymbolsHit is not null)
            {
                return capsOrSymbolsHit;
            }
        }

        return null;
    }

    /// <summary>
    /// Evaluates enabled workspace <see cref="ModerationFilterRule"/> entries in priority order using cached compiled snapshots.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="normalizedText">The Unicode-normalized text to evaluate.</param>
    /// <param name="currentGame">Optional active stream game or category.</param>
    /// <param name="currentTitle">Optional active stream title.</param>
    /// <param name="isFirstMessage">Whether the sender is a first-time chatter.</param>
    /// <param name="accountAgeDays">Optional sender account age in days.</param>
    /// <param name="isSuspiciousUser">Whether the sender is flagged as suspicious.</param>
    /// <param name="bypass">Granular bypass permission flags.</param>
    /// <param name="applyUserContextRules">Whether user-specific rules should be evaluated.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The highest-priority matching <see cref="FilterHit"/>, or <see langword="null"/> if none matched.</returns>
    private async ValueTask<FilterHit?> EvaluateWorkspaceRulesAsync(
        Guid workspaceId,
        string normalizedText,
        string? currentGame,
        string? currentTitle,
        bool isFirstMessage,
        int? accountAgeDays,
        bool isSuspiciousUser,
        BypassFlags bypass,
        bool applyUserContextRules,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<ModerationFilterRule> rawRules = await this._moderationStore
            .GetFilterRulesAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);

        if (rawRules.Count == 0)
        {
            return null;
        }

        CachedWorkspaceRules compiled = this.GetOrCompileWorkspaceRules(workspaceId, rawRules);

        // Fast vectorized SearchValues<string> scan across all phrase-type rules.
        PhraseMatch<CompiledRule>? phraseHit = compiled.PhraseIndex.FindMatch(
            normalizedText,
            candidate => IsRuleEligible(
                candidate,
                currentGame,
                currentTitle,
                isFirstMessage,
                accountAgeDays,
                isSuspiciousUser,
                bypass,
                applyUserContextRules));

        CompiledRule? bestMatch = null;
        string? bestMatchedText = null;
        int bestPriority = int.MaxValue;
        int bestOrder = int.MaxValue;

        if (phraseHit is not null)
        {
            bestMatch = phraseHit.Metadata;
            bestMatchedText = phraseHit.MatchedPhrase;
            bestPriority = bestMatch.Rule.Priority;
            bestOrder = bestMatch.OrderIndex;
        }

        foreach (CompiledRule rule in compiled.NonPhraseAndWildcardRules)
        {
            if (rule.Rule.Priority > bestPriority
                || (rule.Rule.Priority == bestPriority && rule.OrderIndex >= bestOrder))
            {
                break;
            }

            if (!IsRuleEligible(
                rule,
                currentGame,
                currentTitle,
                isFirstMessage,
                accountAgeDays,
                isSuspiciousUser,
                bypass,
                applyUserContextRules))
            {
                continue;
            }

            if (TryMatchNonPhraseRule(rule, normalizedText, out string? matchedText))
            {
                bestMatch = rule;
                bestMatchedText = matchedText;
                break;
            }
        }

        if (bestMatch is null)
        {
            return null;
        }

        string reason = string.IsNullOrWhiteSpace(bestMatch.Rule.Name)
            ? $"Matched {bestMatch.Rule.Category} filter rule."
            : $"Matched filter rule '{bestMatch.Rule.Name}'.";

        return new FilterHit(bestMatch.Rule.Category, bestMatch.Rule, bestMatchedText, reason);
    }

    /// <summary>
    /// Evaluates whether a compiled rule is eligible under permission bypasses, user context, and stream title/game patterns.
    /// </summary>
    /// <param name="compiledRule">The compiled rule metadata.</param>
    /// <param name="currentGame">Optional active stream game or category.</param>
    /// <param name="currentTitle">Optional active stream title.</param>
    /// <param name="isFirstMessage">Whether the sender is a first-time chatter.</param>
    /// <param name="accountAgeDays">Optional sender account age in days.</param>
    /// <param name="isSuspiciousUser">Whether the sender is flagged as suspicious.</param>
    /// <param name="bypass">Granular bypass permission flags.</param>
    /// <param name="applyUserContextRules">Whether user-specific rules apply.</param>
    /// <returns><see langword="true"/> if the rule should be evaluated; otherwise, <see langword="false"/>.</returns>
    private static bool IsRuleEligible(
        CompiledRule compiledRule,
        string? currentGame,
        string? currentTitle,
        bool isFirstMessage,
        int? accountAgeDays,
        bool isSuspiciousUser,
        BypassFlags bypass,
        bool applyUserContextRules)
    {
        ModerationFilterRule rule = compiledRule.Rule;

        if (!rule.IsEnabled)
        {
            return false;
        }

        bool isLinkRule = rule.RuleType == ModerationFilterRuleType.Link || rule.Category == ModerationFilterCategory.Links;
        if (isLinkRule && bypass.BypassLinks)
        {
            return false;
        }

        if (!isLinkRule && bypass.BypassSpam)
        {
            return false;
        }

        if (rule.ApplyOnlyToFirstTimeChatters)
        {
            if (!applyUserContextRules || !isFirstMessage)
            {
                return false;
            }
        }

        if (rule.MinAccountAgeDays is > 0)
        {
            if (!applyUserContextRules || !accountAgeDays.HasValue || accountAgeDays.Value >= rule.MinAccountAgeDays.Value)
            {
                return false;
            }
        }

        if (rule.ApplyToSuspiciousUsersOnly)
        {
            if (!applyUserContextRules || !isSuspiciousUser)
            {
                return false;
            }
        }

        if (compiledRule.RequiredGameRegex is not null)
        {
            if (string.IsNullOrWhiteSpace(currentGame) || !IsRegexMatchSafe(compiledRule.RequiredGameRegex, currentGame))
            {
                return false;
            }
        }

        if (compiledRule.RequiredTitleRegex is not null)
        {
            if (string.IsNullOrWhiteSpace(currentTitle) || !IsRegexMatchSafe(compiledRule.RequiredTitleRegex, currentTitle))
            {
                return false;
            }
        }

        bool isExemptGame = compiledRule.ExemptGameRegex is not null
            && !string.IsNullOrWhiteSpace(currentGame)
            && IsRegexMatchSafe(compiledRule.ExemptGameRegex, currentGame);

        if (isExemptGame)
        {
            return false;
        }

        bool isExemptTitle = compiledRule.ExemptTitleRegex is not null
            && !string.IsNullOrWhiteSpace(currentTitle)
            && IsRegexMatchSafe(compiledRule.ExemptTitleRegex, currentTitle);

        return !isExemptTitle;
    }

    /// <summary>
    /// Evaluates a non-phrase or wildcard rule (<see cref="ModerationFilterRuleType.Regex"/>, <see cref="ModerationFilterRuleType.Link"/>, or <c>*</c> wildcard).
    /// </summary>
    /// <param name="compiledRule">The compiled rule.</param>
    /// <param name="normalizedText">The Unicode-normalized text to match against.</param>
    /// <param name="matchedText">When matched, contains the matched substring.</param>
    /// <returns><see langword="true"/> if matched; otherwise, <see langword="false"/>.</returns>
    private static bool TryMatchNonPhraseRule(
        CompiledRule compiledRule,
        string normalizedText,
        [NotNullWhen(true)] out string? matchedText)
    {
        if (compiledRule.IsWildcardAllMessages)
        {
            matchedText = normalizedText;
            return true;
        }

        if (compiledRule.PatternRegex is not null)
        {
            try
            {
                Match match = compiledRule.PatternRegex.Match(normalizedText);
                if (match.Success)
                {
                    matchedText = match.Value;
                    return true;
                }
            }
            catch (RegexMatchTimeoutException)
            {
                matchedText = null;
                return false;
            }

            matchedText = null;
            return false;
        }

        if (compiledRule.Rule.RuleType == ModerationFilterRuleType.Link && !string.IsNullOrEmpty(compiledRule.NormalizedPattern))
        {
            int index = normalizedText.IndexOf(compiledRule.NormalizedPattern, StringComparison.OrdinalIgnoreCase);
            if (index >= 0)
            {
                matchedText = normalizedText.Substring(index, compiledRule.NormalizedPattern.Length);
                return true;
            }
        }

        matchedText = null;
        return false;
    }

    /// <summary>
    /// Evaluates uppercase letter and symbol ratio thresholds configured on <paramref name="settings"/>.
    /// </summary>
    /// <param name="settings">The workspace moderation settings.</param>
    /// <param name="normalizedText">The Unicode-normalized text.</param>
    /// <returns>A <see cref="FilterHit"/> when caps or symbols thresholds are exceeded; otherwise, <see langword="null"/>.</returns>
    private static FilterHit? EvaluateCapsAndSymbols(WorkspaceModerationSettings settings, string normalizedText)
    {
        if (settings.CapsFilterEnabled)
        {
            int letterCount = 0;
            int upperCount = 0;

            foreach (char ch in normalizedText)
            {
                if (char.IsLetter(ch))
                {
                    letterCount++;
                    if (char.IsUpper(ch))
                    {
                        upperCount++;
                    }
                }
            }

            int minLetters = Math.Max(1, settings.CapsMinLength);
            if (letterCount >= minLetters)
            {
                double upperPercentage = upperCount * 100.0 / letterCount;
                if (upperPercentage > settings.CapsMaxPercentage)
                {
                    return new FilterHit(
                        ModerationFilterCategory.CapsOrSymbols,
                        Rule: null,
                        normalizedText,
                        $"Excessive uppercase letters ({Math.Round(upperPercentage, 1, MidpointRounding.AwayFromZero).ToString(CultureInfo.InvariantCulture)}%).");
                }
            }
        }

        if (settings.SymbolsFilterEnabled)
        {
            int nonWhitespaceCount = 0;
            int symbolCount = 0;

            foreach (char ch in normalizedText)
            {
                if (char.IsWhiteSpace(ch))
                {
                    continue;
                }

                nonWhitespaceCount++;
                if (!char.IsLetterOrDigit(ch))
                {
                    symbolCount++;
                }
            }

            int minLength = Math.Max(1, settings.SymbolsMinLength);
            if (nonWhitespaceCount >= minLength)
            {
                double symbolPercentage = symbolCount * 100.0 / nonWhitespaceCount;
                if (symbolPercentage > settings.SymbolsMaxPercentage)
                {
                    return new FilterHit(
                        ModerationFilterCategory.CapsOrSymbols,
                        Rule: null,
                        normalizedText,
                        $"Excessive symbols ({Math.Round(symbolPercentage, 1, MidpointRounding.AwayFromZero).ToString(CultureInfo.InvariantCulture)}%).");
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Attempts to consume an active temporary permit matching either the sender's platform user ID or username.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="platformUserId">The sender's platform user identifier.</param>
    /// <param name="username">The sender's login username.</param>
    /// <param name="category">The matched filter category.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if a permit was consumed; otherwise, <see langword="false"/>.</returns>
    private async ValueTask<bool> TryConsumeUserPermitAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        string username,
        ModerationFilterCategory category,
        CancellationToken cancellationToken) =>
        await this._permitService
            .TryConsumePermitAsync(workspaceId, platformId, platformUserId, category, cancellationToken)
            .ConfigureAwait(false)
        || (!string.IsNullOrWhiteSpace(username)
            && !string.Equals(username.Trim(), platformUserId.Trim(), StringComparison.OrdinalIgnoreCase)
            && await this._permitService
                .TryConsumePermitAsync(workspaceId, platformId, username, category, cancellationToken)
                .ConfigureAwait(false));

    /// <summary>
    /// Formats a localized moderation warning message for chat or native warning delivery.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="senderDisplayName">The sender's display name.</param>
    /// <param name="stepWarningTemplate">Optional step-specific warning template override.</param>
    /// <param name="category">The matched filter category.</param>
    /// <param name="reason">The human-readable match reason.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The formatted warning text.</returns>
    private async ValueTask<string> FormatWarningMessageAsync(
        Guid workspaceId,
        string senderDisplayName,
        string? stepWarningTemplate,
        ModerationFilterCategory category,
        string reason,
        CancellationToken cancellationToken)
    {
        string? template = !string.IsNullOrWhiteSpace(stepWarningTemplate)
            ? stepWarningTemplate
            : null;

        if (template is null && this._localizer is not null)
        {
            template = await this._localizer
                .GetResponseTemplateAsync(workspaceId, "moderation", "defaultWarning", cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }

        return CommandResponseFormatter.FormatTemplate(
            template ?? _fallbackWarningTemplate,
            senderDisplayName,
            [category.ToString(), reason]);
    }

    /// <summary>
    /// Publishes an <c>alert_payload.held</c> moderation event to <see cref="IEventBus"/> when configured.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="actorDisplayName">The alert actor's display name.</param>
    /// <param name="eventCategory">The alert event category.</param>
    /// <param name="matchedField">The payload field where the match occurred.</param>
    /// <param name="hit">The filter hit details.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous publish operation.</returns>
    private ValueTask PublishAlertHeldEventAsync(
        Guid workspaceId,
        string? actorDisplayName,
        string eventCategory,
        string matchedField,
        FilterHit hit,
        CancellationToken cancellationToken) =>
        this.PublishModerationEventAsync(
            workspaceId,
            "alert_payload.held",
            platformId: null,
            channelId: null,
            platformUserId: null,
            username: actorDisplayName,
            hit.Category,
            hit.Rule?.Id,
            actionType: null,
            warningDeliveryMode: null,
            reason: $"Alert '{eventCategory}' held on '{matchedField}': {hit.Reason}",
            permitConsumed: false,
            this._timeProvider.GetUtcNow(),
            cancellationToken);

    /// <summary>
    /// Publishes a <see cref="ModerationEvent"/> to <see cref="IEventBus"/> when an event bus is configured.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="eventType">The event type string.</param>
    /// <param name="platformId">Optional platform identifier.</param>
    /// <param name="channelId">Optional channel identifier.</param>
    /// <param name="platformUserId">Optional target user identifier.</param>
    /// <param name="username">Optional target username.</param>
    /// <param name="category">Optional matched filter category.</param>
    /// <param name="matchedRuleId">Optional matched rule identifier.</param>
    /// <param name="actionType">Optional executed action type.</param>
    /// <param name="warningDeliveryMode">Optional warning delivery mode.</param>
    /// <param name="reason">Optional reason string.</param>
    /// <param name="permitConsumed">Whether a permit was consumed.</param>
    /// <param name="occurredAtUtc">The event UTC timestamp.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous publish operation.</returns>
    private ValueTask PublishModerationEventAsync(
        Guid workspaceId,
        string eventType,
        string? platformId,
        string? channelId,
        string? platformUserId,
        string? username,
        ModerationFilterCategory? category,
        Guid? matchedRuleId,
        ModerationActionType? actionType,
        WarningDeliveryMode? warningDeliveryMode,
        string? reason,
        bool permitConsumed,
        DateTimeOffset occurredAtUtc,
        CancellationToken cancellationToken)
    {
        if (this._eventBus is null)
        {
            return ValueTask.CompletedTask;
        }

        ModerationEvent moderationEvent = new(
            workspaceId,
            eventType,
            platformId,
            channelId,
            platformUserId,
            username,
            category?.ToString(),
            matchedRuleId?.ToString(),
            actionType?.ToString(),
            warningDeliveryMode?.ToString(),
            reason,
            permitConsumed,
            occurredAtUtc);

        return this._eventBus.PublishAsync(moderationEvent, cancellationToken);
    }

    /// <summary>
    /// Returns cached or freshly compiled <see cref="CachedWorkspaceRules"/>, automatically refreshing if any stored rule changed.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="rawRules">The ordered rules returned by <see cref="IModerationStore"/>.</param>
    /// <returns>The compiled workspace rules snapshot.</returns>
    private CachedWorkspaceRules GetOrCompileWorkspaceRules(Guid workspaceId, IReadOnlyList<ModerationFilterRule> rawRules)
    {
        string fingerprint = ComputeRulesFingerprint(rawRules);

        if (this._ruleCache.TryGetValue(workspaceId, out CachedWorkspaceRules? existing)
            && string.Equals(existing.Fingerprint, fingerprint, StringComparison.Ordinal))
        {
            return existing;
        }

        List<ModerationFilterRule> ordered =
        [
            .. rawRules
                .Where(static r => r.IsEnabled)
                .OrderBy(static r => r.Priority)
                .ThenBy(static r => r.Id),
        ];

        List<(string Phrase, CompiledRule Metadata)> phraseItems = [];
        List<CompiledRule> nonPhraseAndWildcard = [];

        for (int i = 0; i < ordered.Count; i++)
        {
            ModerationFilterRule rule = ordered[i];
            CompiledRule compiled = this.CompileRule(rule, i);

            if (compiled.IsPhraseIndexed)
            {
                phraseItems.Add((compiled.NormalizedPattern, compiled));
            }
            else
            {
                nonPhraseAndWildcard.Add(compiled);
            }
        }

        PhraseSearchIndex<CompiledRule> phraseIndex = PhraseSearchIndex.Create(phraseItems);
        CachedWorkspaceRules snapshot = new(fingerprint, phraseIndex, nonPhraseAndWildcard.AsReadOnly());
        this._ruleCache[workspaceId] = snapshot;
        return snapshot;
    }

    /// <summary>
    /// Compiles an individual <see cref="ModerationFilterRule"/> including its pattern and optional context regexes.
    /// </summary>
    /// <param name="rule">The source rule entity.</param>
    /// <param name="orderIndex">The deterministic evaluation index.</param>
    /// <returns>A compiled rule descriptor.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Malformed persisted regexes log a warning and skip cleanly without crashing chat moderation.")]
    private CompiledRule CompileRule(ModerationFilterRule rule, int orderIndex)
    {
        Regex? requiredGameRegex = this.TryCompileOptionalRegex(rule.RequiredGamePattern, rule.Id);
        Regex? requiredTitleRegex = this.TryCompileOptionalRegex(rule.RequiredTitlePattern, rule.Id);
        Regex? exemptGameRegex = this.TryCompileOptionalRegex(rule.ExemptGamePattern, rule.Id);
        Regex? exemptTitleRegex = this.TryCompileOptionalRegex(rule.ExemptTitlePattern, rule.Id);

        string trimmedPattern = rule.Pattern.Trim();
        bool isWildcard = string.Equals(trimmedPattern, "*", StringComparison.Ordinal);

        if (rule.RuleType == ModerationFilterRuleType.Regex && !isWildcard)
        {
            Regex? patternRegex = null;
            try
            {
                patternRegex = FilterValidator.CompileNonBacktrackingRegex(trimmedPattern);
            }
            catch (Exception ex)
            {
                LogInvalidRuleRegex(this._logger, rule.Id, ex);
            }

            return new CompiledRule(
                rule,
                orderIndex,
                NormalizedPattern: trimmedPattern,
                PatternRegex: patternRegex,
                IsPhraseIndexed: false,
                IsWildcardAllMessages: false,
                requiredGameRegex,
                requiredTitleRegex,
                exemptGameRegex,
                exemptTitleRegex);
        }

        string normalizedPattern = UnicodeHomoglyphNormalizer.Normalize(trimmedPattern);
        bool usePhraseIndex = !isWildcard
            && rule.RuleType != ModerationFilterRuleType.Link
            && !string.IsNullOrWhiteSpace(normalizedPattern);

        return new CompiledRule(
            rule,
            orderIndex,
            normalizedPattern,
            PatternRegex: null,
            IsPhraseIndexed: usePhraseIndex,
            IsWildcardAllMessages: isWildcard,
            requiredGameRegex,
            requiredTitleRegex,
            exemptGameRegex,
            exemptTitleRegex);
    }

    /// <summary>
    /// Safely compiles an optional contextual game or title regular expression under <see cref="RegexOptions.NonBacktracking"/>.
    /// </summary>
    /// <param name="pattern">The optional regex pattern.</param>
    /// <param name="ruleId">The owning rule identifier for diagnostic logging.</param>
    /// <returns>The compiled <see cref="Regex"/>, or <see langword="null"/> if blank or invalid.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Invalid optional context regexes log a warning instead of crashing message evaluation.")]
    private Regex? TryCompileOptionalRegex(string? pattern, Guid ruleId)
    {
        if (string.IsNullOrWhiteSpace(pattern))
        {
            return null;
        }

        try
        {
            return FilterValidator.CompileNonBacktrackingRegex(pattern);
        }
        catch (Exception ex)
        {
            LogInvalidRuleRegex(this._logger, ruleId, ex);
            return null;
        }
    }

    /// <summary>
    /// Retrieves cached parsed allowlist domains and category policies for <paramref name="settings"/>.
    /// </summary>
    /// <param name="settings">The workspace moderation settings.</param>
    /// <returns>A cached <see cref="CachedWorkspaceSettings"/> snapshot.</returns>
    private CachedWorkspaceSettings GetOrParseWorkspaceSettings(WorkspaceModerationSettings settings)
    {
        if (this._settingsCache.TryGetValue(settings.WorkspaceId, out CachedWorkspaceSettings? existing)
            && string.Equals(existing.AllowedDomainsJson, settings.AllowedDomainsJson, StringComparison.Ordinal)
            && string.Equals(existing.CategoryPoliciesJson, settings.CategoryPoliciesJson, StringComparison.Ordinal))
        {
            return existing;
        }

        IReadOnlyList<string> allowedDomains = DeserializeAllowedDomains(settings.AllowedDomainsJson);
        IReadOnlyDictionary<ModerationFilterCategory, ModerationPunishmentPolicy> categoryPolicies =
            ModerationPunishmentPolicy.DeserializeCategoryPolicies(settings.CategoryPoliciesJson);

        CachedWorkspaceSettings parsed = new(
            settings.AllowedDomainsJson,
            settings.CategoryPoliciesJson,
            allowedDomains,
            categoryPolicies);

        this._settingsCache[settings.WorkspaceId] = parsed;
        return parsed;
    }

    /// <summary>
    /// Resolves the effective <see cref="ModerationPunishmentPolicy"/> following rule-override, category-policy, and default precedence.
    /// </summary>
    /// <param name="matchedRule">The matched filter rule, if any.</param>
    /// <param name="category">The matched filter category.</param>
    /// <param name="categoryPolicies">The workspace category policy map.</param>
    /// <returns>The resolved <see cref="ModerationPunishmentPolicy"/>.</returns>
    private static ModerationPunishmentPolicy ResolvePunishmentPolicy(
        ModerationFilterRule? matchedRule,
        ModerationFilterCategory category,
        IReadOnlyDictionary<ModerationFilterCategory, ModerationPunishmentPolicy> categoryPolicies)
    {
        if (matchedRule is not null && !string.IsNullOrWhiteSpace(matchedRule.PunishmentPolicyOverrideJson))
        {
            try
            {
                ModerationPunishmentPolicy? ruleOverride = ModerationPunishmentPolicy.FromJson(matchedRule.PunishmentPolicyOverrideJson);
                if (ruleOverride is not null)
                {
                    return ruleOverride;
                }
            }
            catch (JsonException)
            {
                // Fall back to category or default policy when override JSON is malformed.
            }
        }

        return categoryPolicies.TryGetValue(category, out ModerationPunishmentPolicy? categoryPolicy)
            ? categoryPolicy
            : ModerationPunishmentPolicy.CreateDefault();
    }

    /// <summary>
    /// Evaluates granular <c>moderation.bypass_*</c> permissions for <paramref name="actorIdentity"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="actorIdentity">The sender's permission identity.</param>
    /// <param name="permissionService">Optional permission service.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="BypassFlags"/> value indicating active bypass permissions.</returns>
    private static async ValueTask<BypassFlags> ResolveBypassFlagsAsync(
        Guid workspaceId,
        PlatformUserIdentity actorIdentity,
        IPermissionService? permissionService,
        CancellationToken cancellationToken)
    {
        if (permissionService is null)
        {
            return BypassFlags.None;
        }

        bool links = await permissionService
            .IsAllowedAsync(workspaceId, actorIdentity, BuiltInPermissionKeys.ModerationBypassLinks, cancellationToken)
            .ConfigureAwait(false);
        bool caps = await permissionService
            .IsAllowedAsync(workspaceId, actorIdentity, BuiltInPermissionKeys.ModerationBypassCaps, cancellationToken)
            .ConfigureAwait(false);
        bool spam = await permissionService
            .IsAllowedAsync(workspaceId, actorIdentity, BuiltInPermissionKeys.ModerationBypassSpam, cancellationToken)
            .ConfigureAwait(false);

        return new BypassFlags(links, caps, spam);
    }

    /// <summary>
    /// Evaluates a compiled <see cref="Regex"/> safely with timeout handling.
    /// </summary>
    /// <param name="regex">The compiled regex.</param>
    /// <param name="input">The text to evaluate.</param>
    /// <returns><see langword="true"/> if matched; <see langword="false"/> on non-match or timeout.</returns>
    private static bool IsRegexMatchSafe(Regex regex, string input)
    {
        try
        {
            return regex.IsMatch(input);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    /// <summary>
    /// Computes an inline lockdown status when no <see cref="ILockdownService"/> is injected.
    /// </summary>
    /// <param name="settings">The workspace moderation settings.</param>
    /// <param name="now">The current UTC timestamp.</param>
    /// <returns>A <see cref="LockdownStatus"/> snapshot.</returns>
    private static LockdownStatus GetInlineLockdownStatus(WorkspaceModerationSettings settings, DateTimeOffset now)
    {
        bool active = settings.LockdownActive
            && (!settings.LockdownExpiresAtUtc.HasValue || settings.LockdownExpiresAtUtc.Value > now);

        return new LockdownStatus(
            active,
            settings.LockdownPolicy,
            Math.Max(1, settings.LockdownTimeoutSeconds),
            settings.LockdownActivatedAtUtc,
            settings.LockdownExpiresAtUtc,
            settings.LockdownReason);
    }

    /// <summary>
    /// Evaluates inline lockdown exemptions when no <see cref="ILockdownService"/> is injected.
    /// </summary>
    /// <param name="message">The inbound chat message.</param>
    /// <param name="settings">The workspace moderation settings.</param>
    /// <param name="permissionService">Optional permission service.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if exempt; otherwise, <see langword="false"/>.</returns>
    private static async ValueTask<bool> IsInlineExemptFromLockdownAsync(
        IChatMessage message,
        WorkspaceModerationSettings settings,
        IPermissionService? permissionService,
        CancellationToken cancellationToken)
    {
        PlatformUserDesignations designations = message.Sender.Designations;
        if (designations.HasFlag(PlatformUserDesignations.Broadcaster)
            || designations.HasFlag(PlatformUserDesignations.Moderator))
        {
            return true;
        }

        BypassFlags bypass = await ResolveBypassFlagsAsync(
            message.WorkspaceId,
            message.Sender.ToIdentity(),
            permissionService,
            cancellationToken).ConfigureAwait(false);

        return bypass.BypassSpam || bypass.BypassLinks || bypass.BypassCaps || settings.LockdownPolicy switch
        {
            LockdownPolicy.FollowerOnly => designations.HasFlag(PlatformUserDesignations.Follower),
            LockdownPolicy.SubscriberOnly => designations.HasFlag(PlatformUserDesignations.Subscriber),
            LockdownPolicy.VipOrHigherOnly => designations.HasFlag(PlatformUserDesignations.Vip),
            LockdownPolicy.DeleteAllNonExempt => false,
            LockdownPolicy.TimeoutAllNonExempt => false,
            _ => false,
        };
    }

    /// <summary>
    /// Deserializes <see cref="WorkspaceModerationSettings.AllowedDomainsJson"/> safely.
    /// </summary>
    /// <param name="json">The serialized JSON array string.</param>
    /// <returns>The deserialized domain list.</returns>
    private static List<string> DeserializeAllowedDomains(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<string>>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>
    /// Builds a structural fingerprint string over workspace rules to detect rule changes without stale caches.
    /// </summary>
    /// <param name="rules">The rules returned by <see cref="IModerationStore"/>.</param>
    /// <returns>A deterministic fingerprint string.</returns>
    private static string ComputeRulesFingerprint(IReadOnlyList<ModerationFilterRule> rules)
    {
        System.Text.StringBuilder sb = new(rules.Count * 64);
        foreach (ModerationFilterRule rule in rules)
        {
            _ = sb.Append(rule.Id)
                .Append('|').Append(rule.IsEnabled ? '1' : '0')
                .Append('|').Append(rule.Priority)
                .Append('|').Append((int)rule.RuleType)
                .Append('|').Append((int)rule.Category)
                .Append('|').Append(rule.Pattern)
                .Append('|').Append(rule.RequiredGamePattern)
                .Append('|').Append(rule.RequiredTitlePattern)
                .Append('|').Append(rule.ExemptGamePattern)
                .Append('|').Append(rule.ExemptTitlePattern)
                .Append('|').Append(rule.ApplyOnlyToFirstTimeChatters ? '1' : '0')
                .Append('|').Append(rule.MinAccountAgeDays)
                .Append('|').Append(rule.ApplyToSuspiciousUsersOnly ? '1' : '0')
                .Append('|').Append(rule.UpdatedAtUtc.UtcTicks)
                .Append(';');
        }

        return sb.ToString();
    }

    /// <summary>
    /// Builds a case-insensitive lookup dictionary from registered <see cref="IChatPlatform"/> adapters.
    /// </summary>
    /// <param name="platforms">Optional platform collection.</param>
    /// <returns>A platform dictionary keyed by <see cref="IChatPlatform.PlatformId"/>.</returns>
    private static Dictionary<string, IChatPlatform> BuildPlatformMap(IEnumerable<IChatPlatform>? platforms)
    {
        Dictionary<string, IChatPlatform> map = new(StringComparer.OrdinalIgnoreCase);
        if (platforms is null)
        {
            return map;
        }

        foreach (IChatPlatform platform in platforms)
        {
            if (platform is not null && !string.IsNullOrWhiteSpace(platform.PlatformId))
            {
                map[platform.PlatformId.Trim()] = platform;
            }
        }

        return map;
    }

    /// <summary>
    /// Logs a warning when a persisted moderation rule contains an invalid regular expression.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="ruleId">The rule identifier.</param>
    /// <param name="exception">The compilation exception.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to compile regular expression for moderation rule {RuleId}.")]
    private static partial void LogInvalidRuleRegex(ILogger logger, Guid ruleId, Exception exception);

    /// <summary>
    /// Represents a matched filter category, optional rule, matched substring, and reason.
    /// </summary>
    /// <param name="Category">The matched filter category.</param>
    /// <param name="Rule">The matched workspace rule, if rule-driven.</param>
    /// <param name="MatchedText">The matched substring or token.</param>
    /// <param name="Reason">A human-readable explanation of the match.</param>
    private sealed record FilterHit(
        ModerationFilterCategory Category,
        ModerationFilterRule? Rule,
        string? MatchedText,
        string Reason);

    /// <summary>
    /// Granular permission bypass flags resolved for an inbound message sender.
    /// </summary>
    /// <param name="BypassLinks">Whether the sender can bypass link filters.</param>
    /// <param name="BypassCaps">Whether the sender can bypass caps and symbols filters.</param>
    /// <param name="BypassSpam">Whether the sender can bypass phrase, blocklist, regex, and contextual spam filters.</param>
    private readonly record struct BypassFlags(bool BypassLinks, bool BypassCaps, bool BypassSpam)
    {
        /// <summary>
        /// Represents zero bypass permissions.
        /// </summary>
        public static BypassFlags None { get; } = new(false, false, false);
    }

    /// <summary>
    /// Compiled representation of a single <see cref="ModerationFilterRule"/>.
    /// </summary>
    /// <param name="Rule">The source rule entity.</param>
    /// <param name="OrderIndex">The evaluation order index.</param>
    /// <param name="NormalizedPattern">The normalized pattern string.</param>
    /// <param name="PatternRegex">The compiled regex when <see cref="ModerationFilterRule.RuleType"/> is <see cref="ModerationFilterRuleType.Regex"/>.</param>
    /// <param name="IsPhraseIndexed">Whether the rule participates in the <see cref="PhraseSearchIndex{TMetadata}"/>.</param>
    /// <param name="IsWildcardAllMessages">Whether the pattern is <c>*</c> matching any message when context predicates match.</param>
    /// <param name="RequiredGameRegex">Optional compiled required-game regex.</param>
    /// <param name="RequiredTitleRegex">Optional compiled required-title regex.</param>
    /// <param name="ExemptGameRegex">Optional compiled exempt-game regex.</param>
    /// <param name="ExemptTitleRegex">Optional compiled exempt-title regex.</param>
    private sealed record CompiledRule(
        ModerationFilterRule Rule,
        int OrderIndex,
        string NormalizedPattern,
        Regex? PatternRegex,
        bool IsPhraseIndexed,
        bool IsWildcardAllMessages,
        Regex? RequiredGameRegex,
        Regex? RequiredTitleRegex,
        Regex? ExemptGameRegex,
        Regex? ExemptTitleRegex);

    /// <summary>
    /// Cached compiled workspace rule snapshot.
    /// </summary>
    /// <param name="Fingerprint">The structural rule fingerprint.</param>
    /// <param name="PhraseIndex">The vectorized <see cref="PhraseSearchIndex{TMetadata}"/> over phrase rules.</param>
    /// <param name="NonPhraseAndWildcardRules">Ordered regex, link, and wildcard rules.</param>
    private sealed record CachedWorkspaceRules(
        string Fingerprint,
        PhraseSearchIndex<CompiledRule> PhraseIndex,
        IReadOnlyList<CompiledRule> NonPhraseAndWildcardRules);

    /// <summary>
    /// Cached parsed allowlists and category policies from <see cref="WorkspaceModerationSettings"/>.
    /// </summary>
    /// <param name="AllowedDomainsJson">The raw allowed domains JSON string.</param>
    /// <param name="CategoryPoliciesJson">The raw category policies JSON string.</param>
    /// <param name="AllowedDomains">The parsed allowed domains list.</param>
    /// <param name="CategoryPolicies">The parsed category punishment policy map.</param>
    private sealed record CachedWorkspaceSettings(
        string AllowedDomainsJson,
        string CategoryPoliciesJson,
        IReadOnlyList<string> AllowedDomains,
        IReadOnlyDictionary<ModerationFilterCategory, ModerationPunishmentPolicy> CategoryPolicies);
}
