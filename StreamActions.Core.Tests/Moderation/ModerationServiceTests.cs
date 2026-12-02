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
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Messaging;
using StreamActions.Core.Moderation;
using StreamActions.Core.Overlays;
using System.Collections.Concurrent;
using Xunit;

namespace StreamActions.Core.Tests.Moderation;

/// <summary>
/// Unit tests for <see cref="ModerationService"/>, <see cref="PhraseSearchIndex"/>, <see cref="ChatMessagePipeline"/>, and <see cref="ModerationEventSubscriptionHostedService"/>.
/// </summary>
public sealed class ModerationServiceTests
{
    #region EvaluateAndEnforceMessageAsync

    /// <summary>
    /// Verifies that <see cref="PhraseSearchIndex"/> and <see cref="ModerationService"/> match normalized banned phrases via <see cref="System.Buffers.SearchValues{T}"/> including Unicode homoglyph evasion.
    /// </summary>
    [Fact]
    [Trait("Member", "EvaluateAndEnforceMessageAsync")]
    public async Task EvaluateAndEnforceMessageAsyncPhraseAndHomoglyphEvasionMatchesAndDeletes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ModerationHarness harness = new();

        ModerationFilterRule rule = await harness.Store.UpsertFilterRuleAsync(new ModerationFilterRule
        {
            Id = Guid.NewGuid(),
            WorkspaceId = harness.WorkspaceId,
            Name = "No Scam Phrase",
            Category = ModerationFilterCategory.BannedPhrases,
            RuleType = ModerationFilterRuleType.Phrase,
            Pattern = "free nitro",
            Priority = 1,
        }, ct);

        // Uses Cyrillic homoglyphs + zero-width space to evade naive ASCII checks.
        ChatMessage message = CreateMessage(
            harness.WorkspaceId,
            "user-1",
            "evader",
            PlatformUserDesignations.None,
            "claim fr\u0435\u0435\u200B n\u0456tr\u043E now!");

        ModerationResult result = await harness.Service.EvaluateAndEnforceMessageAsync(message, cancellationToken: ct);

        _ = result.IsAllowed.Should().BeFalse();
        _ = result.MatchedRuleId.Should().Be(rule.Id);
        _ = result.MatchedRuleName.Should().Be("No Scam Phrase");
        _ = result.FilterCategory.Should().Be(ModerationFilterCategory.BannedPhrases);
        _ = result.RecommendedAction.Should().Be(ModerationActionType.DeleteAndWarn);
        _ = harness.Platform.DeletedMessageIds.Should().Contain(message.MessageId);
        _ = harness.OutboundDispatcher.EnqueuedMessages.Should().ContainSingle();
    }

    /// <summary>
    /// Verifies that <c>feature.moderation</c> permission gating disables moderation when denied.
    /// </summary>
    [Fact]
    [Trait("Member", "EvaluateAndEnforceMessageAsync")]
    public async Task EvaluateAndEnforceMessageAsyncFeatureGateDisabledAllowsWithoutEvaluatingFilters()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        StubPermissionService permissions = new(deniedKeys: [BuiltInPermissionKeys.FeatureModeration]);
        ModerationHarness harness = new(permissions);

        _ = await harness.Store.UpsertFilterRuleAsync(new ModerationFilterRule
        {
            Id = Guid.NewGuid(),
            WorkspaceId = harness.WorkspaceId,
            Name = "Blocked",
            Category = ModerationFilterCategory.BannedPhrases,
            RuleType = ModerationFilterRuleType.Phrase,
            Pattern = "badword",
        }, ct);

        ChatMessage message = CreateMessage(harness.WorkspaceId, "user-1", "viewer", PlatformUserDesignations.None, "badword https://evil.com");
        ModerationResult result = await harness.Service.EvaluateAndEnforceMessageAsync(message, cancellationToken: ct);

        _ = result.IsAllowed.Should().BeTrue();
        _ = harness.Platform.DeletedMessageIds.Should().BeEmpty();
    }

    /// <summary>
    /// Verifies that contextual title/game rules enforce required game/title patterns and skip when exempt game/title patterns match.
    /// </summary>
    [Fact]
    [Trait("Member", "EvaluateAndEnforceMessageAsync")]
    public async Task EvaluateAndEnforceMessageAsyncTitleGameContextRulesEnforcesRequiredAndExemptPatterns()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ModerationHarness harness = new();

        _ = await harness.Store.UpsertFilterRuleAsync(new ModerationFilterRule
        {
            Id = Guid.NewGuid(),
            WorkspaceId = harness.WorkspaceId,
            Name = "No Spoilers During Story",
            Category = ModerationFilterCategory.TitleGameContext,
            RuleType = ModerationFilterRuleType.TitleGameContext,
            Pattern = "ending",
            RequiredGamePattern = "Elden Ring",
            RequiredTitlePattern = "blind|first playthrough",
            ExemptTitlePattern = "spoilers ok",
        }, ct);

        ChatMessage msg = CreateMessage(harness.WorkspaceId, "u-1", "viewer", PlatformUserDesignations.None, "the ending boss is hard");

        // Wrong game -> allowed
        _ = (await harness.Service.EvaluateAndEnforceMessageAsync(msg, "Just Chatting", "first playthrough", cancellationToken: ct)).IsAllowed.Should().BeTrue();
        // Exempt title -> allowed
        _ = (await harness.Service.EvaluateAndEnforceMessageAsync(msg, "Elden Ring", "first playthrough (spoilers ok)", cancellationToken: ct)).IsAllowed.Should().BeTrue();
        // Matching game + required title without exemption -> blocked
        ModerationResult blocked = await harness.Service.EvaluateAndEnforceMessageAsync(msg, "Elden Ring", "first playthrough!", cancellationToken: ct);
        _ = blocked.IsAllowed.Should().BeFalse();
        _ = blocked.FilterCategory.Should().Be(ModerationFilterCategory.TitleGameContext);
    }

    /// <summary>
    /// Verifies that first-time chatter, minimum account age, and suspicious user flags control contextual filter applicability.
    /// </summary>
    [Fact]
    [Trait("Member", "EvaluateAndEnforceMessageAsync")]
    public async Task EvaluateAndEnforceMessageAsyncFirstTimeChatterAccountAgeAndSuspiciousUserAppliesConditionally()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ModerationHarness harness = new();
        DateTimeOffset now = harness.TimeProvider.GetUtcNow();

        _ = await harness.Store.UpsertFilterRuleAsync(new ModerationFilterRule
        {
            Id = Guid.NewGuid(),
            WorkspaceId = harness.WorkspaceId,
            Name = "First Time Chatter Promo",
            Category = ModerationFilterCategory.FirstTimeChatter,
            RuleType = ModerationFilterRuleType.FirstTimeChatter,
            Pattern = "check my stream",
            ApplyOnlyToFirstTimeChatters = true,
            Priority = 1,
        }, ct);

        _ = await harness.Store.UpsertFilterRuleAsync(new ModerationFilterRule
        {
            Id = Guid.NewGuid(),
            WorkspaceId = harness.WorkspaceId,
            Name = "New Account Filter",
            Category = ModerationFilterCategory.FirstTimeChatter,
            RuleType = ModerationFilterRuleType.FirstTimeChatter,
            Pattern = "discord",
            MinAccountAgeDays = 7,
            Priority = 2,
        }, ct);

        _ = await harness.Store.UpsertFilterRuleAsync(new ModerationFilterRule
        {
            Id = Guid.NewGuid(),
            WorkspaceId = harness.WorkspaceId,
            Name = "Suspicious User Block",
            Category = ModerationFilterCategory.SuspiciousUser,
            RuleType = ModerationFilterRuleType.SuspiciousUser,
            Pattern = "*",
            ApplyToSuspiciousUsersOnly = true,
            Priority = 3,
        }, ct);

        // Repeat chatter saying "check my stream" -> allowed
        ChatMessage repeatChatter = CreateMessage(harness.WorkspaceId, "u-1", "regular", PlatformUserDesignations.None, "check my stream", isFirstMessage: false);
        _ = (await harness.Service.EvaluateAndEnforceMessageAsync(repeatChatter, cancellationToken: ct)).IsAllowed.Should().BeTrue();

        // First-time chatter -> blocked
        ChatMessage firstTime = CreateMessage(harness.WorkspaceId, "u-2", "newbie", PlatformUserDesignations.None, "check my stream", isFirstMessage: true);
        _ = (await harness.Service.EvaluateAndEnforceMessageAsync(firstTime, cancellationToken: ct)).FilterCategory.Should().Be(ModerationFilterCategory.FirstTimeChatter);

        // 30-day old account saying "discord" -> allowed; 2-day old account -> blocked
        ChatMessage oldAccount = CreateMessage(harness.WorkspaceId, "u-3", "vet", PlatformUserDesignations.None, "join discord", accountCreatedAtUtc: now.AddDays(-30));
        ChatMessage newAccount = CreateMessage(harness.WorkspaceId, "u-4", "fresh", PlatformUserDesignations.None, "join discord", accountCreatedAtUtc: now.AddDays(-2));
        _ = (await harness.Service.EvaluateAndEnforceMessageAsync(oldAccount, cancellationToken: ct)).IsAllowed.Should().BeTrue();
        _ = (await harness.Service.EvaluateAndEnforceMessageAsync(newAccount, cancellationToken: ct)).IsAllowed.Should().BeFalse();

        // Suspicious user -> blocked by wildcard suspicious rule
        ChatMessage suspicious = CreateMessage(harness.WorkspaceId, "u-5", "sus", PlatformUserDesignations.None, "innocent looking text");
        _ = (await harness.Service.EvaluateAndEnforceMessageAsync(suspicious, isSuspiciousUser: false, cancellationToken: ct)).IsAllowed.Should().BeTrue();
        ModerationResult susBlocked = await harness.Service.EvaluateAndEnforceMessageAsync(suspicious, isSuspiciousUser: true, cancellationToken: ct);
        _ = susBlocked.IsAllowed.Should().BeFalse();
        _ = susBlocked.FilterCategory.Should().Be(ModerationFilterCategory.SuspiciousUser);
    }

    /// <summary>
    /// Verifies that excessive uppercase and symbol percentage filters enforce configured thresholds.
    /// </summary>
    [Fact]
    [Trait("Member", "EvaluateAndEnforceMessageAsync")]
    public async Task EvaluateAndEnforceMessageAsyncCapsAndSymbolsFiltersEnforceThresholds()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ModerationHarness harness = new();

        _ = await harness.Store.UpsertSettingsAsync(new WorkspaceModerationSettings
        {
            WorkspaceId = harness.WorkspaceId,
            IsEnabled = true,
            LinkFilterEnabled = false,
            CapsFilterEnabled = true,
            CapsMinLength = 10,
            CapsMaxPercentage = 70,
            SymbolsFilterEnabled = true,
            SymbolsMinLength = 10,
            SymbolsMaxPercentage = 50,
        }, ct);

        ChatMessage capsMsg = CreateMessage(harness.WorkspaceId, "u-1", "shouter", PlatformUserDesignations.None, "THIS IS WAY TOO LOUD");
        ModerationResult capsResult = await harness.Service.EvaluateAndEnforceMessageAsync(capsMsg, cancellationToken: ct);
        _ = capsResult.IsAllowed.Should().BeFalse();
        _ = capsResult.FilterCategory.Should().Be(ModerationFilterCategory.CapsOrSymbols);

        ChatMessage symbolsMsg = CreateMessage(harness.WorkspaceId, "u-2", "spammer", PlatformUserDesignations.None, "!@#$%^&*()ab");
        ModerationResult symbolsResult = await harness.Service.EvaluateAndEnforceMessageAsync(symbolsMsg, cancellationToken: ct);
        _ = symbolsResult.IsAllowed.Should().BeFalse();
        _ = symbolsResult.FilterCategory.Should().Be(ModerationFilterCategory.CapsOrSymbols);
    }

    /// <summary>
    /// Verifies that an active temporary permit consumes one use and allows the message without recording strikes or executing actions.
    /// </summary>
    [Fact]
    [Trait("Member", "EvaluateAndEnforceMessageAsync")]
    public async Task EvaluateAndEnforceMessageAsyncActivePermitConsumesUseAndAllowsWithoutStrike()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ModerationHarness harness = new();

        _ = await harness.PermitService.GrantPermitAsync(
            harness.WorkspaceId,
            "twitch",
            "user-9",
            "viewer9",
            ModerationFilterCategory.Links,
            TimeSpan.FromMinutes(2),
            uses: 1,
            cancellationToken: ct);

        ChatMessage linkMsg = CreateMessage(harness.WorkspaceId, "user-9", "viewer9", PlatformUserDesignations.None, "Check https://example.com");

        ModerationResult first = await harness.Service.EvaluateAndEnforceMessageAsync(linkMsg, cancellationToken: ct);
        ModerationResult second = await harness.Service.EvaluateAndEnforceMessageAsync(linkMsg, cancellationToken: ct);

        _ = first.IsAllowed.Should().BeTrue();
        _ = first.PermitConsumed.Should().BeTrue();
        _ = first.CurrentStrikeCount.Should().Be(0);
        _ = second.IsAllowed.Should().BeFalse();
        _ = second.PermitConsumed.Should().BeFalse();
        _ = harness.Platform.DeletedMessageIds.Should().ContainSingle();
    }

    /// <summary>
    /// Verifies that escalating policies increment strikes, escalate punishments, and prefer native warnings before falling back to chat.
    /// </summary>
    [Fact]
    [Trait("Member", "EvaluateAndEnforceMessageAsync")]
    public async Task EvaluateAndEnforceMessageAsyncEscalatingPolicyAndNativeWarningFallbackEscalatesAcrossOffenses()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ModerationHarness harness = new(supportsNativeWarnings: true);

        ModerationPunishmentPolicy escalating = ModerationPunishmentPolicy.CreateEscalating(
        [
            new ModerationPunishmentStep { ActionType = ModerationActionType.WarnOnly, SendWarning = true },
            new ModerationPunishmentStep { ActionType = ModerationActionType.Timeout, DurationSeconds = 120, SendWarning = true },
            new ModerationPunishmentStep { ActionType = ModerationActionType.PermanentBan, SendWarning = false },
        ]);

        Dictionary<ModerationFilterCategory, ModerationPunishmentPolicy> categoryPolicies = new()
        {
            [ModerationFilterCategory.Links] = escalating,
        };

        _ = await harness.Store.UpsertSettingsAsync(new WorkspaceModerationSettings
        {
            WorkspaceId = harness.WorkspaceId,
            IsEnabled = true,
            LinkFilterEnabled = true,
            DefaultWarningDeliveryMode = WarningDeliveryMode.PlatformNativeWarningWithChatFallback,
            CategoryPoliciesJson = ModerationPunishmentPolicy.SerializeCategoryPolicies(categoryPolicies),
        }, ct);

        ChatMessage msg = CreateMessage(harness.WorkspaceId, "user-esc", "escalator", PlatformUserDesignations.None, "visit spam.com");

        ModerationResult first = await harness.Service.EvaluateAndEnforceMessageAsync(msg, cancellationToken: ct);
        _ = first.CurrentStrikeCount.Should().Be(1);
        _ = first.RecommendedAction.Should().Be(ModerationActionType.WarnOnly);
        _ = harness.Platform.NativeWarnings.Should().ContainSingle();

        // Native warning fails on second offense -> falls back to outbound chat warning.
        harness.Platform.FailNativeWarnings = true;
        ModerationResult second = await harness.Service.EvaluateAndEnforceMessageAsync(msg, cancellationToken: ct);
        ModerationResult third = await harness.Service.EvaluateAndEnforceMessageAsync(msg, cancellationToken: ct);

        _ = second.CurrentStrikeCount.Should().Be(2);
        _ = second.RecommendedAction.Should().Be(ModerationActionType.Timeout);
        _ = second.TimeoutDurationSeconds.Should().Be(120);
        _ = harness.Platform.Timeouts.Should().ContainSingle();
        _ = harness.OutboundDispatcher.EnqueuedMessages.Should().ContainSingle();

        _ = third.CurrentStrikeCount.Should().Be(3);
        _ = third.RecommendedAction.Should().Be(ModerationActionType.PermanentBan);
        _ = harness.Platform.BannedUserIds.Should().Contain("user-esc");
    }

    /// <summary>
    /// Verifies that <see cref="ModerationService.EvaluateAndEnforceMessageAsync"/> honors <see cref="WorkspaceModerationSettings.LinkFilterMode"/>.
    /// </summary>
    /// <param name="mode">The configured workspace link filter mode.</param>
    /// <param name="text">The message text.</param>
    /// <param name="expectedAllowed">Whether the message should be allowed.</param>
    [Theory]
    [Trait("Member", "EvaluateAndEnforceMessageAsync")]
    [InlineData(LinkFilterMode.Basic, "check foo.notatld", false)]
    [InlineData(LinkFilterMode.Moderate, "check foo.notatld", true)]
    [InlineData(LinkFilterMode.Strict, "check foo.notatld", true)]
    [InlineData(LinkFilterMode.Basic, "bypass example[.]com", true)]
    [InlineData(LinkFilterMode.Moderate, "bypass example[.]com", true)]
    [InlineData(LinkFilterMode.Strict, "bypass example[.]com", false)]
    [InlineData(LinkFilterMode.Basic, "visit example.com", false)]
    [InlineData(LinkFilterMode.Moderate, "visit example.com", false)]
    [InlineData(LinkFilterMode.Strict, "visit example.com", false)]
    public async Task EvaluateAndEnforceMessageAsyncHonorsLinkFilterMode(
        LinkFilterMode mode,
        string text,
        bool expectedAllowed)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ModerationHarness harness = new();

        _ = await harness.Store.UpsertSettingsAsync(new WorkspaceModerationSettings
        {
            WorkspaceId = harness.WorkspaceId,
            IsEnabled = true,
            LinkFilterEnabled = true,
            LinkFilterMode = mode,
        }, ct);

        ChatMessage message = CreateMessage(harness.WorkspaceId, "u-mode", "viewer", PlatformUserDesignations.None, text);
        ModerationResult result = await harness.Service.EvaluateAndEnforceMessageAsync(message, cancellationToken: ct);

        _ = result.IsAllowed.Should().Be(expectedAllowed);
        if (!expectedAllowed)
        {
            _ = result.FilterCategory.Should().Be(ModerationFilterCategory.Links);
        }
    }

    #endregion

    #region SimulateAsync

    /// <summary>
    /// Verifies that <see cref="ModerationService.SimulateAsync"/> performs a pure dry-run without mutating strikes, consuming permits, or executing platform actions.
    /// </summary>
    [Fact]
    [Trait("Member", "SimulateAsync")]
    public async Task SimulateAsyncDryRunDoesNotMutateStrikesPermitsOrExecuteActions()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ModerationHarness harness = new();

        _ = await harness.PermitService.GrantPermitAsync(
            harness.WorkspaceId,
            "twitch",
            "sim-user",
            "simuser",
            ModerationFilterCategory.Links,
            TimeSpan.FromMinutes(5),
            uses: 1,
            cancellationToken: ct);

        Dictionary<ModerationFilterCategory, ModerationPunishmentPolicy> policies = new()
        {
            [ModerationFilterCategory.Links] = ModerationPunishmentPolicy.CreateEscalating(
                [new ModerationPunishmentStep { ActionType = ModerationActionType.Timeout, DurationSeconds = 90 }]),
        };

        _ = await harness.Store.UpsertSettingsAsync(new WorkspaceModerationSettings
        {
            WorkspaceId = harness.WorkspaceId,
            IsEnabled = true,
            LinkFilterEnabled = true,
            CategoryPoliciesJson = ModerationPunishmentPolicy.SerializeCategoryPolicies(policies),
        }, ct);

        ModerationSimulationResult sim = await harness.Service.SimulateAsync(
            harness.WorkspaceId,
            "visit bad.com",
            cancellationToken: ct);

        _ = sim.IsAllowed.Should().BeFalse();
        _ = sim.FilterCategory.Should().Be(ModerationFilterCategory.Links);
        _ = sim.WouldApplyAction.Should().Be(ModerationActionType.Timeout);
        _ = sim.WouldApplyDurationSeconds.Should().Be(90);

        _ = (await harness.Store.GetUserRecordsAsync(harness.WorkspaceId, cancellationToken: ct)).Should().BeEmpty();
        _ = (await harness.PermitService.GetActivePermitsAsync(harness.WorkspaceId, cancellationToken: ct)).Should().ContainSingle();
        _ = harness.Platform.Timeouts.Should().BeEmpty();
        _ = harness.Platform.DeletedMessageIds.Should().BeEmpty();
        _ = harness.PublishedEvents.Should().BeEmpty();
    }

    /// <summary>
    /// Verifies that <see cref="ModerationService.SimulateAsync"/> honors <see cref="WorkspaceModerationSettings.LinkFilterMode"/> across <c>Basic</c>, <c>Moderate</c>, and <c>Strict</c>.
    /// </summary>
    /// <param name="mode">The configured workspace link filter mode.</param>
    /// <param name="sampleText">The sample text to simulate.</param>
    /// <param name="expectedAllowed">Whether the sample text should be allowed.</param>
    [Theory]
    [Trait("Member", "SimulateAsync")]
    [InlineData(LinkFilterMode.Basic, "check foo.notatld", false)]
    [InlineData(LinkFilterMode.Moderate, "check foo.notatld", true)]
    [InlineData(LinkFilterMode.Strict, "check foo.notatld", true)]
    [InlineData(LinkFilterMode.Basic, "bypass example[.]com", true)]
    [InlineData(LinkFilterMode.Moderate, "bypass example[.]com", true)]
    [InlineData(LinkFilterMode.Strict, "bypass example[.]com", false)]
    public async Task SimulateAsyncHonorsLinkFilterMode(
        LinkFilterMode mode,
        string sampleText,
        bool expectedAllowed)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ModerationHarness harness = new();

        _ = await harness.Store.UpsertSettingsAsync(new WorkspaceModerationSettings
        {
            WorkspaceId = harness.WorkspaceId,
            IsEnabled = true,
            LinkFilterEnabled = true,
            LinkFilterMode = mode,
        }, ct);

        ModerationSimulationResult sim = await harness.Service.SimulateAsync(
            harness.WorkspaceId,
            sampleText,
            cancellationToken: ct);

        _ = sim.IsAllowed.Should().Be(expectedAllowed);
        if (!expectedAllowed)
        {
            _ = sim.FilterCategory.Should().Be(ModerationFilterCategory.Links);
        }
    }

    #endregion

    #region EvaluateAlertPayloadAsync

    /// <summary>
    /// Verifies that <see cref="ModerationService.EvaluateAlertPayloadAsync"/> screens both actor display names and viewer messages, never allows role/permission bypasses, never executes punitive actions, and publishes <c>alert_payload.held</c>.
    /// </summary>
    [Fact]
    [Trait("Member", "EvaluateAlertPayloadAsync")]
    public async Task EvaluateAlertPayloadAsyncScreensActorAndMessageWithZeroBypassAndNonPunitiveVerdict()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        StubPermissionService allBypassPermissions = new(allowedKeys:
        [
            BuiltInPermissionKeys.FeatureModeration,
            BuiltInPermissionKeys.ModerationBypassLinks,
            BuiltInPermissionKeys.ModerationBypassCaps,
            BuiltInPermissionKeys.ModerationBypassSpam,
        ]);

        ModerationHarness harness = new(allBypassPermissions);

        _ = await harness.Store.UpsertSettingsAsync(new WorkspaceModerationSettings
        {
            WorkspaceId = harness.WorkspaceId,
            IsEnabled = true,
            LinkFilterEnabled = true,
            CapsFilterEnabled = true,
            CapsMinLength = 8,
            CapsMaxPercentage = 60,
            ScreenAlertPayloadsForCapsAndSymbols = true,
        }, ct);

        _ = await harness.Store.UpsertFilterRuleAsync(new ModerationFilterRule
        {
            Id = Guid.NewGuid(),
            WorkspaceId = harness.WorkspaceId,
            Name = "No Slur",
            Category = ModerationFilterCategory.BannedPhrases,
            RuleType = ModerationFilterRuleType.Phrase,
            Pattern = "badname",
        }, ct);

        // Actor display name caught via homoglyph normalization -> MatchedField = "username"
        AlertPayloadModerationResult actorBlocked = await harness.Service.EvaluateAlertPayloadAsync(
            harness.WorkspaceId,
            "b\u0430dn\u0430m\u0435",
            "thanks for the stream!",
            "resub",
            cancellationToken: ct);

        _ = actorBlocked.IsAllowed.Should().BeFalse();
        _ = actorBlocked.MatchedField.Should().Be("username");
        _ = actorBlocked.FilterCategory.Should().Be(ModerationFilterCategory.BannedPhrases);

        // Viewer message link caught -> MatchedField = "message"
        AlertPayloadModerationResult msgBlocked = await harness.Service.EvaluateAlertPayloadAsync(
            harness.WorkspaceId,
            "FriendlyViewer",
            "check out evil.com/promo",
            "cheer",
            cancellationToken: ct);

        _ = msgBlocked.IsAllowed.Should().BeFalse();
        _ = msgBlocked.MatchedField.Should().Be("message");
        _ = msgBlocked.FilterCategory.Should().Be(ModerationFilterCategory.Links);

        // Caps screened when ScreenAlertPayloadsForCapsAndSymbols is true
        AlertPayloadModerationResult capsBlocked = await harness.Service.EvaluateAlertPayloadAsync(
            harness.WorkspaceId,
            "FriendlyViewer",
            "SCREAMING ALERT TEXT",
            "tts",
            cancellationToken: ct);

        _ = capsBlocked.IsAllowed.Should().BeFalse();
        _ = capsBlocked.FilterCategory.Should().Be(ModerationFilterCategory.CapsOrSymbols);

        // Non-punitive: zero platform actions and zero strike records
        _ = harness.Platform.DeletedMessageIds.Should().BeEmpty();
        _ = harness.Platform.Timeouts.Should().BeEmpty();
        _ = harness.Platform.BannedUserIds.Should().BeEmpty();
        _ = (await harness.Store.GetUserRecordsAsync(harness.WorkspaceId, cancellationToken: ct)).Should().BeEmpty();
        _ = harness.PublishedEvents.Should().HaveCount(3);
        _ = harness.PublishedEvents.Should().OnlyContain(static e => e.EventType == "alert_payload.held");
    }

    /// <summary>
    /// Verifies that <see cref="ModerationService.EvaluateAlertPayloadAsync"/> honors <see cref="WorkspaceModerationSettings.LinkFilterMode"/> across <c>Basic</c>, <c>Moderate</c>, and <c>Strict</c>.
    /// </summary>
    /// <param name="mode">The configured workspace link filter mode.</param>
    /// <param name="viewerMessage">The viewer alert message.</param>
    /// <param name="expectedAllowed">Whether the alert payload should be allowed.</param>
    [Theory]
    [Trait("Member", "EvaluateAlertPayloadAsync")]
    [InlineData(LinkFilterMode.Basic, "check foo.notatld", false)]
    [InlineData(LinkFilterMode.Moderate, "check foo.notatld", true)]
    [InlineData(LinkFilterMode.Strict, "check foo.notatld", true)]
    [InlineData(LinkFilterMode.Basic, "bypass example[.]com", true)]
    [InlineData(LinkFilterMode.Moderate, "bypass example[.]com", true)]
    [InlineData(LinkFilterMode.Strict, "bypass example[.]com", false)]
    public async Task EvaluateAlertPayloadAsyncHonorsLinkFilterMode(
        LinkFilterMode mode,
        string viewerMessage,
        bool expectedAllowed)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ModerationHarness harness = new();

        _ = await harness.Store.UpsertSettingsAsync(new WorkspaceModerationSettings
        {
            WorkspaceId = harness.WorkspaceId,
            IsEnabled = true,
            LinkFilterEnabled = true,
            LinkFilterMode = mode,
        }, ct);

        AlertPayloadModerationResult result = await harness.Service.EvaluateAlertPayloadAsync(
            harness.WorkspaceId,
            "FriendlyViewer",
            viewerMessage,
            "cheer",
            cancellationToken: ct);

        _ = result.IsAllowed.Should().Be(expectedAllowed);
        if (!expectedAllowed)
        {
            _ = result.FilterCategory.Should().Be(ModerationFilterCategory.Links);
            _ = result.MatchedField.Should().Be("message");
        }
    }

    #endregion

    #region ModerationEventSubscriptionHostedService

    /// <summary>
    /// Verifies that <see cref="ModerationEventSubscriptionHostedService"/> resets strikes on manual unban only when <c>ClearStrikesOnManualUnbanOrUntimeout</c> is enabled.
    /// </summary>
    /// <param name="settingEnabled">The workspace <c>ClearStrikesOnManualUnbanOrUntimeout</c> flag.</param>
    /// <param name="isManualUnban">The event <c>IsManualUnbanOrUntimeout</c> flag.</param>
    /// <param name="expectedStrikesAfter">Expected remaining strike count.</param>
    [Theory]
    [Trait("Member", "StartAsync")]
    [InlineData(true, true, 0)]
    [InlineData(false, true, 2)]
    [InlineData(true, false, 2)]
    public async Task ModerationEventSubscriptionHostedServiceUnbanEventHonorsManualAndSettingFlags(
        bool settingEnabled,
        bool isManualUnban,
        int expectedStrikesAfter)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ModerationHarness harness = new();

        _ = await harness.Store.UpsertSettingsAsync(new WorkspaceModerationSettings
        {
            WorkspaceId = harness.WorkspaceId,
            ClearStrikesOnManualUnbanOrUntimeout = settingEnabled,
        }, ct);

        _ = await harness.Store.UpsertUserRecordAsync(new UserModerationRecord
        {
            Id = Guid.NewGuid(),
            WorkspaceId = harness.WorkspaceId,
            PlatformId = "twitch",
            PlatformUserId = "u-strike",
            Username = "striked",
            FilterCategory = ModerationFilterCategory.Links,
            StrikeCount = 2,
        }, ct);

        RaidBurstShieldService burstShield = new(harness.Store, new InMemoryAnnouncementQueueService(), timeProvider: harness.TimeProvider);
        using ModerationEventSubscriptionHostedService hostedService = new(
            harness.EventBus,
            harness.Store,
            harness.Service,
            burstShield);

        await hostedService.StartAsync(ct);
        try
        {
            TaskCompletionSource<bool> handledTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable watcher = harness.EventBus.Subscribe<ModerationEvent>((evt, token) =>
            {
                if (evt.EventType == "strikes.forgiven")
                {
                    _ = handledTcs.TrySetResult(true);
                }

                return ValueTask.CompletedTask;
            });

            await harness.EventBus.PublishAsync(new PlatformUserUnbannedEvent(
                harness.WorkspaceId,
                "twitch",
                "u-strike",
                "mod-1",
                isManualUnban,
                harness.TimeProvider.GetUtcNow()), ct);

            if (expectedStrikesAfter == 0)
            {
                _ = await handledTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            }
            else
            {
                _ = handledTcs.Task.IsCompleted.Should().BeFalse();
            }

            UserModerationRecord? record = await harness.Store.GetUserRecordAsync(
                harness.WorkspaceId,
                "twitch",
                "u-strike",
                ModerationFilterCategory.Links,
                ct);

            _ = record.Should().NotBeNull();
            _ = record.StrikeCount.Should().Be(expectedStrikesAfter);
        }
        finally
        {
            await hostedService.StopAsync(ct);
        }
    }

    /// <summary>
    /// Verifies that <see cref="ModerationEventSubscriptionHostedService"/> routes <see cref="PlatformSuspiciousUserMessageEvent"/> into <see cref="IModerationService.EvaluateAndEnforceMessageAsync"/> with <c>isSuspiciousUser: true</c>.
    /// </summary>
    [Fact]
    [Trait("Member", "StartAsync")]
    public async Task ModerationEventSubscriptionHostedServiceSuspiciousUserEventEvaluatesAndBlocks()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ModerationHarness harness = new();

        _ = await harness.Store.UpsertFilterRuleAsync(new ModerationFilterRule
        {
            Id = Guid.NewGuid(),
            WorkspaceId = harness.WorkspaceId,
            Name = "Suspicious Hold",
            Category = ModerationFilterCategory.SuspiciousUser,
            RuleType = ModerationFilterRuleType.SuspiciousUser,
            Pattern = "*",
            ApplyToSuspiciousUsersOnly = true,
        }, ct);

        RaidBurstShieldService burstShield = new(harness.Store, new InMemoryAnnouncementQueueService(), timeProvider: harness.TimeProvider);
        using ModerationEventSubscriptionHostedService hostedService = new(
            harness.EventBus,
            harness.Store,
            harness.Service,
            burstShield);

        TaskCompletionSource blockedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable watcher = harness.EventBus.Subscribe<ModerationEvent>((evt, token) =>
        {
            if (evt.EventType == "message.blocked")
            {
                _ = blockedTcs.TrySetResult();
            }

            return ValueTask.CompletedTask;
        });

        await hostedService.StartAsync(ct);
        try
        {
            ChatUser sender = new("twitch", "sus-user", "sususer", "SusUser");
            await harness.EventBus.PublishAsync(new PlatformSuspiciousUserMessageEvent(
                harness.WorkspaceId,
                "twitch",
                "chan-1",
                "msg-sus-1",
                sender,
                "hello chat",
                "DETECTED_BAN_EVADER",
                "POSSIBLE_EVADER",
                harness.TimeProvider.GetUtcNow()), ct);

            await blockedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            _ = harness.Platform.DeletedMessageIds.Should().Contain("msg-sus-1");
        }
        finally
        {
            await hostedService.StopAsync(ct);
        }
    }

    #endregion

    #region ProcessChatMessageAsync

    /// <summary>
    /// Verifies that <see cref="ChatMessagePipeline.ProcessChatMessageAsync"/> blocks offending messages before command dispatch while permitting clean and permitted messages to dispatch commands.
    /// </summary>
    [Fact]
    [Trait("Member", "ProcessChatMessageAsync")]
    public async Task ProcessChatMessageAsyncBlocksCommandsOnOffendingMessagesAndDispatchesCleanOrPermittedMessages()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ModerationHarness harness = new();
        RecordingCommandDispatcher dispatcher = new();
        ChatMessagePipeline pipeline = new(harness.Service, dispatcher);

        ChatMessage blockedCmd = CreateMessage(harness.WorkspaceId, "u-1", "baduser", PlatformUserDesignations.None, "!hello https://evil.com");
        ChatMessagePipelineResult blockedResult = await pipeline.ProcessChatMessageAsync(blockedCmd, cancellationToken: ct);

        _ = blockedResult.Moderation.IsAllowed.Should().BeFalse();
        _ = blockedResult.CommandDispatch.Should().BeNull();
        _ = dispatcher.DispatchedTriggers.Should().BeEmpty();

        _ = await harness.PermitService.GrantPermitAsync(
            harness.WorkspaceId,
            "twitch",
            "u-1",
            "baduser",
            ModerationFilterCategory.Links,
            TimeSpan.FromMinutes(2),
            uses: 1,
            cancellationToken: ct);

        ChatMessage permittedCmd = CreateMessage(harness.WorkspaceId, "u-1", "baduser", PlatformUserDesignations.None, "!hello https://evil.com");
        ChatMessagePipelineResult permittedResult = await pipeline.ProcessChatMessageAsync(permittedCmd, cancellationToken: ct);

        _ = permittedResult.Moderation.IsAllowed.Should().BeTrue();
        _ = permittedResult.Moderation.PermitConsumed.Should().BeTrue();
        _ = permittedResult.CommandDispatch.Should().NotBeNull();
        _ = dispatcher.DispatchedTriggers.Should().ContainSingle().Which.Should().Be("hello");
    }

    #endregion

    /// <summary>
    /// Creates an inbound <see cref="ChatMessage"/> for testing.
    /// </summary>
    private static ChatMessage CreateMessage(
        Guid workspaceId,
        string userId,
        string username,
        PlatformUserDesignations designations,
        string rawText,
        bool isFirstMessage = false,
        DateTimeOffset? accountCreatedAtUtc = null)
    {
        ChatUser sender = new("twitch", userId, username, username, designations)
        {
            AccountCreatedAtUtc = accountCreatedAtUtc,
        };
        ChatChannel channel = new(workspaceId, "twitch", "chan-1", "streamer");
        return new ChatMessage(workspaceId, "twitch", Guid.NewGuid().ToString("N"), sender, channel, rawText, DateTimeOffset.UnixEpoch)
        {
            IsFirstMessage = isFirstMessage,
        };
    }

    /// <summary>
    /// Self-contained test harness assembling <see cref="ModerationService"/> with in-memory doubles.
    /// </summary>
    private sealed class ModerationHarness
    {
        /// <summary>
        /// Gets the workspace identifier.
        /// </summary>
        public Guid WorkspaceId { get; } = Guid.NewGuid();

        /// <summary>
        /// Gets the fake time provider.
        /// </summary>
        public FakeTimeProvider TimeProvider { get; } = new(new DateTimeOffset(2026, 12, 1, 14, 0, 0, TimeSpan.Zero));

        /// <summary>
        /// Gets the in-memory moderation store.
        /// </summary>
        public InMemoryModerationStore Store { get; }

        /// <summary>
        /// Gets the temporary permit service.
        /// </summary>
        public PermitService PermitService { get; }

        /// <summary>
        /// Gets the recording chat platform double.
        /// </summary>
        public RecordingChatPlatform Platform { get; }

        /// <summary>
        /// Gets the recording outbound chat dispatcher double.
        /// </summary>
        public RecordingOutboundDispatcher OutboundDispatcher { get; } = new();

        /// <summary>
        /// Gets the synchronous recording event bus.
        /// </summary>
        public RecordingEventBus EventBus { get; } = new();

        /// <summary>
        /// Gets all <see cref="ModerationEvent"/> instances published on <see cref="EventBus"/>.
        /// </summary>
        public ConcurrentQueue<ModerationEvent> PublishedEvents => this.EventBus.ModerationEvents;

        /// <summary>
        /// Gets the <see cref="ModerationService"/> under test.
        /// </summary>
        public ModerationService Service { get; }

        /// <summary>
        /// Initializes a new instance of the <see cref="ModerationHarness"/> class.
        /// </summary>
        /// <param name="permissionService">Optional permission service override.</param>
        /// <param name="supportsNativeWarnings">Whether the platform supports native moderation warnings.</param>
        public ModerationHarness(IPermissionService? permissionService = null, bool supportsNativeWarnings = false)
        {
            this.Store = new InMemoryModerationStore(this.TimeProvider);
            this.PermitService = new PermitService(this.Store, this.TimeProvider);
            this.Platform = new RecordingChatPlatform("twitch", supportsNativeWarnings);

            this.Service = new ModerationService(
                this.Store,
                this.PermitService,
                new ModerationPolicyEvaluator(this.TimeProvider),
                new ModerationEnforcementExecutor(this.OutboundDispatcher),
                permissionService,
                TldLinkFilter.Default,
                blocklistService: null,
                lockdownService: new LockdownService(this.Store, [this.Platform], eventBus: this.EventBus, timeProvider: this.TimeProvider),
                raidBurstShieldService: null,
                [this.Platform],
                this.EventBus,
                streamStatusProvider: null,
                localizer: null,
                this.TimeProvider);
        }
    }

    /// <summary>
    /// Stub <see cref="IPermissionService"/> allowing or denying configured keys.
    /// </summary>
    private sealed class StubPermissionService(
        IEnumerable<string>? allowedKeys = null,
        IEnumerable<string>? deniedKeys = null) : IPermissionService
    {
        /// <summary>
        /// Explicit allowed permission keys.
        /// </summary>
        private readonly HashSet<string> _allowed = new(allowedKeys ?? [], StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Explicit denied permission keys.
        /// </summary>
        private readonly HashSet<string> _denied = new(deniedKeys ?? [], StringComparer.OrdinalIgnoreCase);

        /// <inheritdoc />
        public ValueTask<PermissionEvaluationResult> EvaluateAsync(
            Guid workspaceId,
            PlatformUserIdentity actor,
            string permissionKey,
            CancellationToken cancellationToken = default)
        {
            bool allowed = this.ComputeAllowed(permissionKey);
            return ValueTask.FromResult(allowed
                ? new PermissionEvaluationResult(true, PermissionState.Allow, "Stub allow")
                : new PermissionEvaluationResult(false, PermissionState.Deny, "Stub deny"));
        }

        /// <inheritdoc />
        public ValueTask<bool> IsAllowedAsync(
            Guid workspaceId,
            PlatformUserIdentity actor,
            string permissionKey,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.ComputeAllowed(permissionKey));

        /// <summary>
        /// Resolves allow/deny state for a key.
        /// </summary>
        private bool ComputeAllowed(string permissionKey) =>
            !this._denied.Contains(permissionKey)
            && (this._allowed.Contains(permissionKey)
                || string.Equals(permissionKey, BuiltInPermissionKeys.FeatureModeration, StringComparison.OrdinalIgnoreCase));

        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(Guid workspaceId, string permissionKey, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(Guid workspaceId, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(Guid workspaceId, PlatformUserIdentity actor, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    /// <summary>
    /// Recording <see cref="IChatPlatform"/> capturing moderation actions.
    /// </summary>
    private sealed class RecordingChatPlatform(string platformId, bool supportsNativeWarnings = false) : IChatPlatform
    {
        /// <summary>
        /// Gets or sets a value indicating whether native warning calls should return <see langword="false"/>.
        /// </summary>
        public bool FailNativeWarnings { get; set; }

        /// <summary>
        /// Gets the deleted message identifiers.
        /// </summary>
        public ConcurrentQueue<string> DeletedMessageIds { get; } = new();

        /// <summary>
        /// Gets the recorded timeouts.
        /// </summary>
        public ConcurrentQueue<(string UserId, TimeSpan Duration)> Timeouts { get; } = new();

        /// <summary>
        /// Gets the banned user identifiers.
        /// </summary>
        public ConcurrentQueue<string> BannedUserIds { get; } = new();

        /// <summary>
        /// Gets the native warnings issued.
        /// </summary>
        public ConcurrentQueue<(string UserId, string Reason)> NativeWarnings { get; } = new();

        /// <inheritdoc />
        public string PlatformId { get; } = platformId;

        /// <inheritdoc />
        public string DisplayName => this.PlatformId;

        /// <inheritdoc />
        public PlatformCapabilities Capabilities => PlatformCapabilities.Chat;

        /// <inheritdoc />
        public bool SupportsNativeWarnings { get; } = supportsNativeWarnings;

        /// <inheritdoc />
        public ValueTask ConnectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        /// <inheritdoc />
        public ValueTask DisconnectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        /// <inheritdoc />
        public ValueTask SendMessageAsync(Guid workspaceId, string channelId, string message, string? replyToMessageId = null, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<bool> WarnUserAsync(Guid workspaceId, string channelId, string platformUserId, string reason, CancellationToken cancellationToken = default)
        {
            if (this.FailNativeWarnings)
            {
                return ValueTask.FromResult(false);
            }

            this.NativeWarnings.Enqueue((platformUserId, reason));
            return ValueTask.FromResult(true);
        }

        /// <inheritdoc />
        public ValueTask DeleteMessageAsync(Guid workspaceId, string channelId, string messageId, CancellationToken cancellationToken = default)
        {
            this.DeletedMessageIds.Enqueue(messageId);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        public ValueTask TimeoutUserAsync(Guid workspaceId, string channelId, string platformUserId, TimeSpan duration, string? reason = null, CancellationToken cancellationToken = default)
        {
            this.Timeouts.Enqueue((platformUserId, duration));
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        public ValueTask BanUserAsync(Guid workspaceId, string channelId, string platformUserId, string? reason = null, CancellationToken cancellationToken = default)
        {
            this.BannedUserIds.Enqueue(platformUserId);
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// Recording <see cref="IOutboundChatDispatcher"/> capturing chat warnings.
    /// </summary>
    private sealed class RecordingOutboundDispatcher : IOutboundChatDispatcher
    {
        /// <summary>
        /// Gets the enqueued outbound messages.
        /// </summary>
        public ConcurrentQueue<OutboundChatMessage> EnqueuedMessages { get; } = new();

        /// <inheritdoc />
        public ValueTask EnqueueAsync(OutboundChatMessage message, CancellationToken cancellationToken = default)
        {
            this.EnqueuedMessages.Enqueue(message);
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// Recording <see cref="ICommandDispatcher"/> verifying whether commands are dispatched after moderation.
    /// </summary>
    private sealed class RecordingCommandDispatcher : ICommandDispatcher
    {
        /// <summary>
        /// Gets the dispatched command triggers.
        /// </summary>
        public List<string> DispatchedTriggers { get; } = [];

        /// <inheritdoc />
        public ValueTask<CommandDispatchResult> DispatchAsync(ICommandInvocation invocation, CancellationToken cancellationToken = default)
        {
            this.DispatchedTriggers.Add(invocation.Trigger);
            return ValueTask.FromResult(CommandDispatchResult.Success(invocation.Trigger));
        }
    }

    /// <summary>
    /// Synchronous <see cref="IEventBus"/> test double that records published events and awaits registered subscribers inline during <see cref="PublishAsync{TEvent}"/>.
    /// </summary>
    private sealed class RecordingEventBus : IEventBus
    {
        /// <summary>
        /// Synchronization gate protecting subscriber registration and enumeration.
        /// </summary>
        private readonly Lock _lock = new();

        /// <summary>
        /// Registered subscriber callbacks keyed by event payload type.
        /// </summary>
        private readonly Dictionary<Type, Dictionary<Guid, Func<object, CancellationToken, ValueTask>>> _subscribers = [];

        /// <summary>
        /// Gets all published <see cref="ModerationEvent"/> notifications in publication order.
        /// </summary>
        public ConcurrentQueue<ModerationEvent> ModerationEvents { get; } = new();

        /// <inheritdoc />
        public async ValueTask PublishAsync<TEvent>(TEvent eventData, CancellationToken cancellationToken = default)
            where TEvent : class
        {
            ArgumentNullException.ThrowIfNull(eventData);
            cancellationToken.ThrowIfCancellationRequested();

            if (eventData is ModerationEvent moderationEvent)
            {
                this.ModerationEvents.Enqueue(moderationEvent);
            }

            Func<object, CancellationToken, ValueTask>[] handlers;
            lock (this._lock)
            {
                if (!this._subscribers.TryGetValue(typeof(TEvent), out Dictionary<Guid, Func<object, CancellationToken, ValueTask>>? map)
                    || map.Count == 0)
                {
                    return;
                }

                handlers = [.. map.Values];
            }

            foreach (Func<object, CancellationToken, ValueTask> handler in handlers)
            {
                await handler(eventData, cancellationToken).ConfigureAwait(false);
            }
        }

        /// <inheritdoc />
        public IDisposable Subscribe<TEvent>(Func<TEvent, CancellationToken, ValueTask> handler)
            where TEvent : class
        {
            ArgumentNullException.ThrowIfNull(handler);

            Guid subscriptionId = Guid.NewGuid();
            Func<object, CancellationToken, ValueTask> wrapper = (evt, ct) => handler((TEvent)evt, ct);

            lock (this._lock)
            {
                if (!this._subscribers.TryGetValue(typeof(TEvent), out Dictionary<Guid, Func<object, CancellationToken, ValueTask>>? map))
                {
                    map = [];
                    this._subscribers[typeof(TEvent)] = map;
                }

                map[subscriptionId] = wrapper;
            }

            return new Subscription(this, typeof(TEvent), subscriptionId);
        }

        /// <summary>
        /// Removes a subscriber registration when its subscription token is disposed.
        /// </summary>
        /// <param name="eventType">The subscribed event payload type.</param>
        /// <param name="subscriptionId">The unique subscription identifier.</param>
        private void Unsubscribe(Type eventType, Guid subscriptionId)
        {
            lock (this._lock)
            {
                if (this._subscribers.TryGetValue(eventType, out Dictionary<Guid, Func<object, CancellationToken, ValueTask>>? map))
                {
                    _ = map.Remove(subscriptionId);
                }
            }
        }

        /// <summary>
        /// Disposable token unregistering an event subscriber.
        /// </summary>
        /// <param name="owner">The owning <see cref="RecordingEventBus"/> instance.</param>
        /// <param name="eventType">The subscribed event payload type.</param>
        /// <param name="subscriptionId">The unique subscription identifier.</param>
        private sealed class Subscription(RecordingEventBus owner, Type eventType, Guid subscriptionId) : IDisposable
        {
            /// <summary>
            /// Tracks whether this subscription has already been disposed.
            /// </summary>
            private int _disposed;

            /// <inheritdoc />
            public void Dispose()
            {
                if (Interlocked.Exchange(ref this._disposed, 1) == 0)
                {
                    owner.Unsubscribe(eventType, subscriptionId);
                }
            }
        }
    }
}
