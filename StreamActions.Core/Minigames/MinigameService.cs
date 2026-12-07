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
using StreamActions.Core.Commands;
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Loyalty;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace StreamActions.Core.Minigames;

/// <summary>
/// Default implementation of <see cref="IMinigameService"/> supporting <c>!roll</c>, <c>!slot</c>, <c>!roulette</c>,
/// <c>!8ball</c>, and multiplayer <c>!adventure</c> lobbies with <see cref="TimeProvider"/>-driven cooldowns,
/// cryptographic randomness via <see cref="IMinigameRandomSource"/>, and localized responses/stories.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="MinigameService"/> class.
/// </para>
/// </remarks>
/// <param name="settingsStore">Optional minigame settings store.</param>
/// <param name="profileStore">Optional viewer profile store for atomic point spends and rewards.</param>
/// <param name="identityService">Optional viewer identity service for canonical cross-platform resolution.</param>
/// <param name="localizer">Optional localizer for 8-Ball responses and Adventure story templates.</param>
/// <param name="announcementDispatcher">Optional announcement dispatcher for Adventure resolution chat broadcasts.</param>
/// <param name="randomSource">Optional random source; defaults to <see cref="CryptoMinigameRandomSource.Instance"/>.</param>
/// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
[method: ActivatorUtilitiesConstructor]
public sealed class MinigameService(
    IMinigameSettingsStore? settingsStore = null,
    IViewerProfileStore? profileStore = null,
    IViewerIdentityService? identityService = null,
    IStreamActionsLocalizer? localizer = null,
    IEngagementAnnouncementDispatcher? announcementDispatcher = null,
    IMinigameRandomSource? randomSource = null,
    TimeProvider? timeProvider = null) : IMinigameService
{
    /// <summary>
    /// Localization module name for minigame responses and story templates.
    /// </summary>
    private const string _minigamesModuleName = "minigames";

    /// <summary>
    /// Slot reel symbol set.
    /// </summary>
    private static readonly string[] _slotSymbols = ["Cherry", "Lemon", "Bell", "Diamond", "Star", "777"];

    /// <summary>
    /// Canonical English fallback Magic 8-Ball responses.
    /// </summary>
    private static readonly string[] _fallbackEightBallResponses =
    [
        "It is certain.",
        "It is decidedly so.",
        "Without a doubt.",
        "Yes definitely.",
        "You may rely on it.",
        "As I see it, yes.",
        "Most likely.",
        "Outlook good.",
        "Yes.",
        "Signs point to yes.",
        "Reply hazy, try again.",
        "Ask again later.",
        "Better not tell you now.",
        "Cannot predict now.",
        "Concentrate and ask again.",
        "Don't count on it.",
        "My reply is no.",
        "My sources say no.",
        "Outlook not so good.",
        "Very doubtful.",
    ];

    /// <summary>
    /// Canonical English fallback Adventure victory story templates.
    /// </summary>
    private static readonly string[] _fallbackAdventureWinStories =
    [
        "The party ({1}) stormed the Dragon's Vault and escaped with {2} points in treasure across {3} adventurer(s)!",
        "Brave heroes ({1}) defeated the Shadow Guardian and claimed {2} points across {3} adventurer(s)!",
        "Victory! {1} discovered a hidden chest containing {2} points shared among {3} adventurer(s)!",
    ];

    /// <summary>
    /// Canonical English fallback Adventure defeat story templates.
    /// </summary>
    private static readonly string[] _fallbackAdventureLoseStories =
    [
        "Ambush! The party ({1}) fled empty-handed, losing {2} wagered points across {3} adventurer(s).",
        "A collapsed bridge forced {1} to retreat, costing {2} points across {3} adventurer(s).",
        "The dungeon claimed the loot! {1} lost {2} wagered points across {3} adventurer(s).",
    ];

    /// <summary>
    /// Optional minigame settings store.
    /// </summary>
    private readonly IMinigameSettingsStore? _settingsStore = settingsStore;

    /// <summary>
    /// Optional viewer profile store.
    /// </summary>
    private readonly IViewerProfileStore? _profileStore = profileStore;

    /// <summary>
    /// Optional viewer identity service.
    /// </summary>
    private readonly IViewerIdentityService? _identityService = identityService;

    /// <summary>
    /// Optional localizer.
    /// </summary>
    private readonly IStreamActionsLocalizer? _localizer = localizer;

    /// <summary>
    /// Optional announcement dispatcher.
    /// </summary>
    private readonly IEngagementAnnouncementDispatcher? _announcementDispatcher = announcementDispatcher;

    /// <summary>
    /// Random source generating minigame outcomes.
    /// </summary>
    private readonly IMinigameRandomSource _randomSource = randomSource ?? CryptoMinigameRandomSource.Instance;

    /// <summary>
    /// Time provider supplying UTC timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <summary>
    /// Per-viewer cooldown expiration timestamps keyed by <see cref="ViewerCooldownKey"/>.
    /// </summary>
    private readonly ConcurrentDictionary<ViewerCooldownKey, DateTimeOffset> _viewerCooldowns = new();

    /// <summary>
    /// Workspace-wide adventure cooldown expiration timestamps keyed by workspace identifier.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _adventureCooldowns = new();

    /// <summary>
    /// Active open multiplayer adventure lobbies keyed by workspace identifier.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, AdventureLobby> _activeAdventures = new();

    /// <summary>
    /// Per-workspace semaphores serializing cooldown checks, lobby joins, and adventure resolutions.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _workspaceLocks = new();

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform and user identifiers are normalized to lowercase invariant.")]
    public async ValueTask<MinigameRollResult> PlayRollAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        string displayName,
        CancellationToken cancellationToken = default)
    {
        ValidateActorArgs(workspaceId, platformId, platformUserId);
        string normalizedPlatform = platformId.Trim().ToLowerInvariant();
        string normalizedUserId = platformUserId.Trim().ToLowerInvariant();

        WorkspaceMinigameSettings settings = await this.GetSettingsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (!settings.IsEnabled)
        {
            return new MinigameRollResult(Succeeded: false, FailureReason: "minigames_disabled");
        }

        SemaphoreSlim gate = this.GetWorkspaceLock(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Guid? canonicalProfileId = await this.ResolveCanonicalProfileIdAsync(workspaceId, normalizedPlatform, normalizedUserId, cancellationToken).ConfigureAwait(false);
            Guid effectiveProfileId = canonicalProfileId ?? BuildDeterministicViewerId(workspaceId, normalizedPlatform, normalizedUserId);

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            if (this.TryGetViewerCooldownRemaining(workspaceId, "roll", effectiveProfileId, now, out int remainingSeconds))
            {
                return new MinigameRollResult(Succeeded: false, FailureReason: "cooldown_active", CooldownRemainingSeconds: remainingSeconds);
            }

            long cost = Math.Max(0L, settings.RollCostPoints);
            (string loyaltyPlatform, string loyaltyUserId) = canonicalProfileId.HasValue
                ? await this.ResolveLoyaltyTargetIdentityAsync(workspaceId, canonicalProfileId.Value, normalizedPlatform, normalizedUserId, cancellationToken).ConfigureAwait(false)
                : (normalizedPlatform, normalizedUserId);

            if (cost > 0L)
            {
                if (this._profileStore is null)
                {
                    return new MinigameRollResult(Succeeded: false, FailureReason: "loyalty_store_unavailable");
                }

                bool spent = await this._profileStore
                    .TrySpendPointsAsync(workspaceId, loyaltyPlatform, loyaltyUserId, cost, cancellationToken)
                    .ConfigureAwait(false);

                if (!spent)
                {
                    return new MinigameRollResult(Succeeded: false, FailureReason: "insufficient_points");
                }
            }

            int maxSides = Math.Max(2, settings.RollMaxSides);
            int die1 = this._randomSource.NextInt(1, maxSides + 1);
            int die2 = this._randomSource.NextInt(1, maxSides + 1);
            bool isDoubles = die1 == die2;
            long payout = isDoubles ? Math.Max(0L, settings.RollDoublesBonusPoints) : 0L;

            if (payout > 0L && this._profileStore is not null)
            {
                _ = await this._profileStore
                    .AdjustPointsAsync(workspaceId, loyaltyPlatform, loyaltyUserId, payout, cancellationToken)
                    .ConfigureAwait(false);
            }

            this.SetViewerCooldown(workspaceId, "roll", effectiveProfileId, now, settings.RollCooldownSeconds);

            return new MinigameRollResult(
                Succeeded: true,
                Die1: die1,
                Die2: die2,
                Total: die1 + die2,
                IsDoubles: isDoubles,
                CostPoints: cost,
                PayoutPoints: payout);
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform and user identifiers are normalized to lowercase invariant.")]
    public async ValueTask<MinigameSlotResult> PlaySlotAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        string displayName,
        CancellationToken cancellationToken = default)
    {
        ValidateActorArgs(workspaceId, platformId, platformUserId);
        string normalizedPlatform = platformId.Trim().ToLowerInvariant();
        string normalizedUserId = platformUserId.Trim().ToLowerInvariant();

        WorkspaceMinigameSettings settings = await this.GetSettingsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (!settings.IsEnabled)
        {
            return new MinigameSlotResult(Succeeded: false, FailureReason: "minigames_disabled");
        }

        SemaphoreSlim gate = this.GetWorkspaceLock(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Guid? canonicalProfileId = await this.ResolveCanonicalProfileIdAsync(workspaceId, normalizedPlatform, normalizedUserId, cancellationToken).ConfigureAwait(false);
            Guid effectiveProfileId = canonicalProfileId ?? BuildDeterministicViewerId(workspaceId, normalizedPlatform, normalizedUserId);

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            if (this.TryGetViewerCooldownRemaining(workspaceId, "slot", effectiveProfileId, now, out int remainingSeconds))
            {
                return new MinigameSlotResult(Succeeded: false, FailureReason: "cooldown_active", CooldownRemainingSeconds: remainingSeconds);
            }

            long cost = Math.Max(0L, settings.SlotCostPoints);
            (string loyaltyPlatform, string loyaltyUserId) = canonicalProfileId.HasValue
                ? await this.ResolveLoyaltyTargetIdentityAsync(workspaceId, canonicalProfileId.Value, normalizedPlatform, normalizedUserId, cancellationToken).ConfigureAwait(false)
                : (normalizedPlatform, normalizedUserId);

            if (cost > 0L)
            {
                if (this._profileStore is null)
                {
                    return new MinigameSlotResult(Succeeded: false, FailureReason: "loyalty_store_unavailable");
                }

                bool spent = await this._profileStore
                    .TrySpendPointsAsync(workspaceId, loyaltyPlatform, loyaltyUserId, cost, cancellationToken)
                    .ConfigureAwait(false);

                if (!spent)
                {
                    return new MinigameSlotResult(Succeeded: false, FailureReason: "insufficient_points");
                }
            }

            int r0 = this._randomSource.NextInt(0, _slotSymbols.Length);
            int r1 = this._randomSource.NextInt(0, _slotSymbols.Length);
            int r2 = this._randomSource.NextInt(0, _slotSymbols.Length);

            string[] reels = [_slotSymbols[r0], _slotSymbols[r1], _slotSymbols[r2]];
            bool isJackpot = r0 == r1 && r1 == r2;
            bool isPair = !isJackpot && (r0 == r1 || r1 == r2 || r0 == r2);

            long payout = 0L;
            if (isJackpot)
            {
                payout = cost * Math.Max(0, settings.SlotJackpotMultiplier);
            }
            else if (isPair)
            {
                payout = cost * Math.Max(0, settings.SlotPairMultiplier);
            }

            if (payout > 0L && this._profileStore is not null)
            {
                _ = await this._profileStore
                    .AdjustPointsAsync(workspaceId, loyaltyPlatform, loyaltyUserId, payout, cancellationToken)
                    .ConfigureAwait(false);
            }

            this.SetViewerCooldown(workspaceId, "slot", effectiveProfileId, now, settings.SlotCooldownSeconds);

            return new MinigameSlotResult(
                Succeeded: true,
                Reels: reels,
                IsJackpot: isJackpot,
                IsPair: isPair,
                CostPoints: cost,
                PayoutPoints: payout);
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform and user identifiers are normalized to lowercase invariant.")]
    public async ValueTask<MinigameRouletteResult> PlayRouletteAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        string displayName,
        CancellationToken cancellationToken = default)
    {
        ValidateActorArgs(workspaceId, platformId, platformUserId);
        string normalizedPlatform = platformId.Trim().ToLowerInvariant();
        string normalizedUserId = platformUserId.Trim().ToLowerInvariant();

        WorkspaceMinigameSettings settings = await this.GetSettingsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (!settings.IsEnabled)
        {
            return new MinigameRouletteResult(Succeeded: false, FailureReason: "minigames_disabled");
        }

        SemaphoreSlim gate = this.GetWorkspaceLock(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Guid? canonicalProfileId = await this.ResolveCanonicalProfileIdAsync(workspaceId, normalizedPlatform, normalizedUserId, cancellationToken).ConfigureAwait(false);
            Guid effectiveProfileId = canonicalProfileId ?? BuildDeterministicViewerId(workspaceId, normalizedPlatform, normalizedUserId);

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            if (this.TryGetViewerCooldownRemaining(workspaceId, "roulette", effectiveProfileId, now, out int remainingSeconds))
            {
                return new MinigameRouletteResult(Succeeded: false, FailureReason: "cooldown_active", CooldownRemainingSeconds: remainingSeconds);
            }

            int chambers = Math.Max(2, settings.RouletteChambers);
            int drawnChamber = this._randomSource.NextInt(0, chambers);
            bool eliminated = drawnChamber == 0;
            long reward = !eliminated ? Math.Max(0L, settings.RouletteSurvivalRewardPoints) : 0L;

            if (reward > 0L && this._profileStore is not null)
            {
                (string loyaltyPlatform, string loyaltyUserId) = canonicalProfileId.HasValue
                    ? await this.ResolveLoyaltyTargetIdentityAsync(workspaceId, canonicalProfileId.Value, normalizedPlatform, normalizedUserId, cancellationToken).ConfigureAwait(false)
                    : (normalizedPlatform, normalizedUserId);

                _ = await this._profileStore
                    .AdjustPointsAsync(workspaceId, loyaltyPlatform, loyaltyUserId, reward, cancellationToken)
                    .ConfigureAwait(false);
            }

            this.SetViewerCooldown(workspaceId, "roulette", effectiveProfileId, now, settings.RouletteCooldownSeconds);

            return new MinigameRouletteResult(
                Succeeded: true,
                Eliminated: eliminated,
                RewardPoints: reward);
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform and user identifiers are normalized to lowercase invariant.")]
    public async ValueTask<MinigameEightBallResult> PlayEightBallAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        string displayName,
        string question,
        CancellationToken cancellationToken = default)
    {
        ValidateActorArgs(workspaceId, platformId, platformUserId);
        if (string.IsNullOrWhiteSpace(question))
        {
            return new MinigameEightBallResult(Succeeded: false, FailureReason: "missing_question");
        }

        string normalizedPlatform = platformId.Trim().ToLowerInvariant();
        string normalizedUserId = platformUserId.Trim().ToLowerInvariant();

        WorkspaceMinigameSettings settings = await this.GetSettingsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (!settings.IsEnabled)
        {
            return new MinigameEightBallResult(Succeeded: false, FailureReason: "minigames_disabled");
        }

        SemaphoreSlim gate = this.GetWorkspaceLock(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Guid? canonicalProfileId = await this.ResolveCanonicalProfileIdAsync(workspaceId, normalizedPlatform, normalizedUserId, cancellationToken).ConfigureAwait(false);
            Guid effectiveProfileId = canonicalProfileId ?? BuildDeterministicViewerId(workspaceId, normalizedPlatform, normalizedUserId);

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            if (this.TryGetViewerCooldownRemaining(workspaceId, "8ball", effectiveProfileId, now, out int remainingSeconds))
            {
                return new MinigameEightBallResult(Succeeded: false, FailureReason: "cooldown_active", CooldownRemainingSeconds: remainingSeconds);
            }

            IReadOnlyList<string> responses = await this.LoadLocalizedTemplatesAsync(
                workspaceId,
                keyPrefix: "eightBall",
                maxProbeCount: 20,
                fallbackTemplates: _fallbackEightBallResponses,
                cancellationToken).ConfigureAwait(false);

            int index = responses.Count == 1 ? 0 : this._randomSource.NextInt(0, responses.Count);
            string answer = responses[index];

            this.SetViewerCooldown(workspaceId, "8ball", effectiveProfileId, now, settings.EightBallCooldownSeconds);

            return new MinigameEightBallResult(
                Succeeded: true,
                Question: question.Trim(),
                Answer: answer);
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform and user identifiers are normalized to lowercase invariant.")]
    public async ValueTask<MinigameAdventureJoinResult> JoinOrStartAdventureAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        string displayName,
        long wagerPoints,
        CancellationToken cancellationToken = default)
    {
        ValidateActorArgs(workspaceId, platformId, platformUserId);
        string normalizedPlatform = platformId.Trim().ToLowerInvariant();
        string normalizedUserId = platformUserId.Trim().ToLowerInvariant();

        WorkspaceMinigameSettings settings = await this.GetSettingsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (!settings.IsEnabled)
        {
            return new MinigameAdventureJoinResult(Succeeded: false, FailureReason: "minigames_disabled");
        }

        if (wagerPoints <= 0L || wagerPoints < settings.AdventureMinBetPoints)
        {
            return new MinigameAdventureJoinResult(Succeeded: false, FailureReason: "bet_below_minimum");
        }

        if (settings.AdventureMaxBetPoints > 0L && wagerPoints > settings.AdventureMaxBetPoints)
        {
            return new MinigameAdventureJoinResult(Succeeded: false, FailureReason: "bet_above_maximum");
        }

        SemaphoreSlim gate = this.GetWorkspaceLock(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            DateTimeOffset now = this._timeProvider.GetUtcNow();
            bool hasActiveLobby = this._activeAdventures.TryGetValue(workspaceId, out AdventureLobby? lobby);

            if (!hasActiveLobby
                && this._adventureCooldowns.TryGetValue(workspaceId, out DateTimeOffset cooldownUntil)
                && now < cooldownUntil)
            {
                int remaining = Math.Max(1, (int)Math.Ceiling((cooldownUntil - now).TotalSeconds));
                return new MinigameAdventureJoinResult(
                    Succeeded: false,
                    FailureReason: "cooldown_active",
                    CooldownRemainingSeconds: remaining);
            }

            Guid? canonicalProfileId = await this.ResolveCanonicalProfileIdAsync(workspaceId, normalizedPlatform, normalizedUserId, cancellationToken).ConfigureAwait(false);
            Guid effectiveProfileId = canonicalProfileId ?? BuildDeterministicViewerId(workspaceId, normalizedPlatform, normalizedUserId);

            if (hasActiveLobby && lobby is not null)
            {
                bool alreadyJoined = lobby.Participants.Any(p =>
                    p.ViewerProfileId == effectiveProfileId
                    || (string.Equals(p.PlatformId, normalizedPlatform, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(p.PlatformUserId, normalizedUserId, StringComparison.OrdinalIgnoreCase)));

                if (alreadyJoined)
                {
                    return new MinigameAdventureJoinResult(
                        Succeeded: false,
                        FailureReason: "already_joined",
                        ResolvesAtUtc: lobby.ResolvesAtUtc,
                        ParticipantCount: lobby.Participants.Count);
                }
            }

            if (this._profileStore is null)
            {
                return new MinigameAdventureJoinResult(Succeeded: false, FailureReason: "loyalty_store_unavailable");
            }

            (string loyaltyPlatform, string loyaltyUserId) = canonicalProfileId.HasValue
                ? await this.ResolveLoyaltyTargetIdentityAsync(workspaceId, canonicalProfileId.Value, normalizedPlatform, normalizedUserId, cancellationToken).ConfigureAwait(false)
                : (normalizedPlatform, normalizedUserId);

            bool spent = await this._profileStore
                .TrySpendPointsAsync(workspaceId, loyaltyPlatform, loyaltyUserId, wagerPoints, cancellationToken)
                .ConfigureAwait(false);

            if (!spent)
            {
                return new MinigameAdventureJoinResult(Succeeded: false, FailureReason: "insufficient_points");
            }

            bool startedNew = false;
            if (!hasActiveLobby || lobby is null)
            {
                int joinWindowSeconds = Math.Max(1, settings.AdventureJoinWindowSeconds);
                lobby = new AdventureLobby(workspaceId, now.AddSeconds(joinWindowSeconds));
                this._activeAdventures[workspaceId] = lobby;
                startedNew = true;
            }

            string safeDisplayName = string.IsNullOrWhiteSpace(displayName)
                ? normalizedUserId
                : displayName.Trim();

            lobby.Participants.Add(new AdventureParticipant(
                effectiveProfileId,
                normalizedPlatform,
                normalizedUserId,
                loyaltyPlatform,
                loyaltyUserId,
                safeDisplayName,
                wagerPoints));

            return new MinigameAdventureJoinResult(
                Succeeded: true,
                StartedNewLobby: startedNew,
                WagerPoints: wagerPoints,
                ResolvesAtUtc: lobby.ResolvesAtUtc,
                ParticipantCount: lobby.Participants.Count);
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<MinigameAdventureResolutionResult>> ResolveDueAdventuresAsync(
        DateTimeOffset utcNow,
        CancellationToken cancellationToken = default)
    {
        List<Guid> candidateWorkspaces = [.. this._activeAdventures
            .Where(pair => pair.Value.ResolvesAtUtc <= utcNow)
            .Select(static pair => pair.Key)];

        if (candidateWorkspaces.Count == 0)
        {
            return [];
        }

        List<MinigameAdventureResolutionResult> results = [];

        foreach (Guid workspaceId in candidateWorkspaces)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SemaphoreSlim gate = this.GetWorkspaceLock(workspaceId);
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (!this._activeAdventures.TryGetValue(workspaceId, out AdventureLobby? lobby)
                    || lobby.ResolvesAtUtc > utcNow)
                {
                    continue;
                }

                _ = this._activeAdventures.TryRemove(workspaceId, out _);
                if (lobby.Participants.Count == 0)
                {
                    continue;
                }

                WorkspaceMinigameSettings settings = await this.GetSettingsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
                int winChance = Math.Clamp(settings.AdventureWinChancePercent, 0, 100);
                int roll = this._randomSource.NextInt(0, 100);
                bool partySucceeded = roll < winChance;

                decimal multiplier = Math.Max(0m, settings.AdventurePayoutMultiplier);
                List<MinigameAdventureParticipantOutcome> outcomes = new(lobby.Participants.Count);
                long totalWagered = 0L;
                long totalPaidOut = 0L;

                foreach (AdventureParticipant participant in lobby.Participants)
                {
                    totalWagered += participant.WagerPoints;
                    long payout = 0L;

                    if (partySucceeded)
                    {
                        decimal rawPayout = Math.Floor(participant.WagerPoints * multiplier);
                        payout = rawPayout <= 0m ? 0L : rawPayout >= long.MaxValue ? long.MaxValue : (long)rawPayout;
                        if (payout > 0L && this._profileStore is not null)
                        {
                            _ = await this._profileStore
                                .AdjustPointsAsync(workspaceId, participant.LoyaltyPlatformId, participant.LoyaltyPlatformUserId, payout, cancellationToken)
                                .ConfigureAwait(false);
                        }

                        totalPaidOut += payout;
                    }

                    outcomes.Add(new MinigameAdventureParticipantOutcome(
                        participant.ViewerProfileId,
                        participant.PlatformId,
                        participant.PlatformUserId,
                        participant.DisplayName,
                        participant.WagerPoints,
                        Survived: partySucceeded,
                        PayoutPoints: payout));
                }

                IReadOnlyList<string> storyTemplates = await this.LoadLocalizedTemplatesAsync(
                    workspaceId,
                    keyPrefix: partySucceeded ? "adventure.win" : "adventure.lose",
                    maxProbeCount: 10,
                    fallbackTemplates: partySucceeded ? _fallbackAdventureWinStories : _fallbackAdventureLoseStories,
                    cancellationToken).ConfigureAwait(false);

                int storyIndex = storyTemplates.Count == 1 ? 0 : this._randomSource.NextInt(0, storyTemplates.Count);
                string storyTemplate = storyTemplates[storyIndex];
                string partyNames = string.Join(", ", lobby.Participants.Select(static p => p.DisplayName));
                long summaryPoints = partySucceeded ? totalPaidOut : totalWagered;

                string storyText = CommandResponseFormatter.FormatTemplate(
                    storyTemplate,
                    lobby.Participants[0].DisplayName,
                    [
                        partyNames,
                        summaryPoints.ToString(CultureInfo.InvariantCulture),
                        lobby.Participants.Count.ToString(CultureInfo.InvariantCulture),
                    ]);

                int cooldownSeconds = Math.Max(0, settings.AdventureCooldownSeconds);
                if (cooldownSeconds > 0)
                {
                    this._adventureCooldowns[workspaceId] = utcNow.AddSeconds(cooldownSeconds);
                }
                else
                {
                    _ = this._adventureCooldowns.TryRemove(workspaceId, out _);
                }

                if (this._announcementDispatcher is not null)
                {
                    _ = await this._announcementDispatcher
                        .DispatchClosedAsync(
                            workspaceId,
                            EngagementFeatureType.Minigames,
                            "Adventure",
                            allowedPlatformIds: null,
                            messageOverride: storyText,
                            cancellationToken: cancellationToken)
                        .ConfigureAwait(false);
                }

                results.Add(new MinigameAdventureResolutionResult(
                    workspaceId,
                    utcNow,
                    partySucceeded,
                    storyText,
                    totalWagered,
                    totalPaidOut,
                    outcomes));
            }
            finally
            {
                _ = gate.Release();
            }
        }

        return results;
    }

    /// <summary>
    /// Resolves localized template strings for keys <c>{keyPrefix}.1 .. {keyPrefix}.{maxProbeCount}</c> from <see cref="IStreamActionsLocalizer"/>,
    /// falling back to <paramref name="fallbackTemplates"/> when none are found.
    /// </summary>
    private async ValueTask<IReadOnlyList<string>> LoadLocalizedTemplatesAsync(
        Guid workspaceId,
        string keyPrefix,
        int maxProbeCount,
        IReadOnlyList<string> fallbackTemplates,
        CancellationToken cancellationToken)
    {
        if (this._localizer is null)
        {
            return fallbackTemplates;
        }

        List<string> resolved = [];
        for (int i = 1; i <= maxProbeCount; i++)
        {
            string? value = await this._localizer
                .GetResponseTemplateAsync(workspaceId, _minigamesModuleName, $"{keyPrefix}.{i}", cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            if (!string.IsNullOrWhiteSpace(value))
            {
                resolved.Add(value);
            }
        }

        return resolved.Count > 0 ? resolved : fallbackTemplates;
    }

    /// <summary>
    /// Checks whether a per-viewer minigame cooldown is currently active.
    /// </summary>
    private bool TryGetViewerCooldownRemaining(
        Guid workspaceId,
        string gameKey,
        Guid viewerProfileId,
        DateTimeOffset now,
        out int remainingSeconds)
    {
        ViewerCooldownKey key = new(workspaceId, gameKey, viewerProfileId);
        if (this._viewerCooldowns.TryGetValue(key, out DateTimeOffset expiresAt) && now < expiresAt)
        {
            remainingSeconds = Math.Max(1, (int)Math.Ceiling((expiresAt - now).TotalSeconds));
            return true;
        }

        remainingSeconds = 0;
        return false;
    }

    /// <summary>
    /// Updates or clears the per-viewer cooldown expiration timestamp.
    /// </summary>
    private void SetViewerCooldown(
        Guid workspaceId,
        string gameKey,
        Guid viewerProfileId,
        DateTimeOffset now,
        int cooldownSeconds)
    {
        ViewerCooldownKey key = new(workspaceId, gameKey, viewerProfileId);
        if (cooldownSeconds > 0)
        {
            this._viewerCooldowns[key] = now.AddSeconds(cooldownSeconds);
        }
        else
        {
            _ = this._viewerCooldowns.TryRemove(key, out _);
        }
    }

    /// <summary>
    /// Loads workspace minigame settings or returns defaults.
    /// </summary>
    private async ValueTask<WorkspaceMinigameSettings> GetSettingsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken) =>
        this._settingsStore is not null
            ? await this._settingsStore.GetOrDefaultAsync(workspaceId, cancellationToken).ConfigureAwait(false)
            : new WorkspaceMinigameSettings { WorkspaceId = workspaceId };

    /// <summary>
    /// Resolves the canonical <see cref="WorkspaceViewerProfile"/> identifier when available.
    /// </summary>
    private async ValueTask<Guid?> ResolveCanonicalProfileIdAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        CancellationToken cancellationToken)
    {
        if (this._identityService is not null)
        {
            Guid? id = await this._identityService
                .ResolveProfileIdAsync(workspaceId, platformId, platformUserId, cancellationToken)
                .ConfigureAwait(false);
            if (id.HasValue)
            {
                return id;
            }
        }

        return this._profileStore is not null
            ? await this._profileStore
                .ResolveProfileIdAsync(workspaceId, platformId, platformUserId, cancellationToken)
                .ConfigureAwait(false)
            : null;
    }

    /// <summary>
    /// Resolves the primary platform/user tuple for <see cref="IViewerLoyaltyStore"/> point charges and payouts.
    /// </summary>
    private async ValueTask<(string PlatformId, string PlatformUserId)> ResolveLoyaltyTargetIdentityAsync(
        Guid workspaceId,
        Guid canonicalProfileId,
        string fallbackPlatformId,
        string fallbackPlatformUserId,
        CancellationToken cancellationToken)
    {
        if (canonicalProfileId == Guid.Empty || this._profileStore is null)
        {
            return (fallbackPlatformId, fallbackPlatformUserId);
        }

        IReadOnlyList<WorkspaceViewerIdentity> identities = await this._profileStore
            .GetIdentitiesAsync(workspaceId, canonicalProfileId, cancellationToken)
            .ConfigureAwait(false);

        if (identities.Count == 0)
        {
            return (fallbackPlatformId, fallbackPlatformUserId);
        }

        WorkspaceViewerIdentity? exactMatch = identities.FirstOrDefault(i =>
            string.Equals(i.PlatformId, fallbackPlatformId, StringComparison.OrdinalIgnoreCase)
            && string.Equals(i.PlatformUserId, fallbackPlatformUserId, StringComparison.OrdinalIgnoreCase));

        if (exactMatch is not null)
        {
            return (exactMatch.PlatformId, exactMatch.PlatformUserId);
        }

        WorkspaceViewerIdentity target = identities.FirstOrDefault(static i => i.IsPrimary) ?? identities[0];
        return (target.PlatformId, target.PlatformUserId);
    }

    /// <summary>
    /// Derives a deterministic per-viewer <see cref="Guid"/> when no persisted canonical profile exists.
    /// </summary>
    private static Guid BuildDeterministicViewerId(
        Guid workspaceId,
        string normalizedPlatform,
        string normalizedUserId)
    {
        string input = $"minigame-viewer:{workspaceId:N}:{normalizedPlatform}:{normalizedUserId}";
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return new Guid(hash.AsSpan(0, 16));
    }

    /// <summary>
    /// Validates common actor parameters.
    /// </summary>
    private static void ValidateActorArgs(Guid workspaceId, string platformId, string platformUserId)
    {
        if (workspaceId == Guid.Empty)
        {
            throw new ArgumentException("WorkspaceId cannot be empty.", nameof(workspaceId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(platformUserId);
    }

    /// <summary>
    /// Gets or creates the workspace-scoped semaphore serializing minigame state mutations.
    /// </summary>
    private SemaphoreSlim GetWorkspaceLock(Guid workspaceId) =>
        this._workspaceLocks.GetOrAdd(workspaceId, static _ => new SemaphoreSlim(1, 1));

    /// <summary>
    /// Key identifying a per-viewer minigame cooldown entry.
    /// </summary>
    /// <param name="WorkspaceId">The workspace identifier.</param>
    /// <param name="GameKey">The minigame identifier (e.g., <c>roll</c>, <c>slot</c>, <c>roulette</c>, <c>8ball</c>).</param>
    /// <param name="ViewerProfileId">The canonical viewer profile identifier.</param>
    private readonly record struct ViewerCooldownKey(Guid WorkspaceId, string GameKey, Guid ViewerProfileId);

    /// <summary>
    /// In-memory active multiplayer adventure lobby state.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="resolvesAtUtc">The UTC timestamp when the join window closes.</param>
    private sealed class AdventureLobby(Guid workspaceId, DateTimeOffset resolvesAtUtc)
    {
        /// <summary>
        /// Gets the workspace identifier.
        /// </summary>
        public Guid WorkspaceId { get; } = workspaceId;

        /// <summary>
        /// Gets the UTC timestamp when the join window closes.
        /// </summary>
        public DateTimeOffset ResolvesAtUtc { get; } = resolvesAtUtc;

        /// <summary>
        /// Gets the participants who joined this lobby.
        /// </summary>
        public List<AdventureParticipant> Participants { get; } = [];
    }

    /// <summary>
    /// Participant record within an active <see cref="AdventureLobby"/>.
    /// </summary>
    /// <param name="ViewerProfileId">Canonical viewer profile identifier.</param>
    /// <param name="PlatformId">Originating normalized platform identifier.</param>
    /// <param name="PlatformUserId">Originating normalized platform user identifier.</param>
    /// <param name="LoyaltyPlatformId">Primary loyalty platform identifier.</param>
    /// <param name="LoyaltyPlatformUserId">Primary loyalty platform user identifier.</param>
    /// <param name="DisplayName">Participant display name.</param>
    /// <param name="WagerPoints">Wagered loyalty points.</param>
    private sealed record AdventureParticipant(
        Guid ViewerProfileId,
        string PlatformId,
        string PlatformUserId,
        string LoyaltyPlatformId,
        string LoyaltyPlatformUserId,
        string DisplayName,
        long WagerPoints);
}

