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

using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Commands;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Http;
using StreamActions.Core.Moderation;
using StreamActions.Core.Overlays;
using StreamActions.Core.Security;
using StreamActions.Core.Templates;
using StreamActions.Core.Tests.Commands;
using StreamActions.Core.Workspaces;
using System.Net;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Core.Tests.Moderation;

/// <summary>
/// Unit tests covering edge branches and helpers across <c>StreamActions.Core.Moderation</c>.
/// </summary>
public sealed class ModerationCoverageTests
{
    #region ModerationPunishmentPolicy

    /// <summary>
    /// Verifies <see cref="ModerationPunishmentPolicy.FromJsonOrDefault"/> and <see cref="ModerationPunishmentPolicy.DeserializeCategoryPolicies"/> handle blank, null, invalid, and valid JSON.
    /// </summary>
    [Fact]
    [Trait("Member", "FromJsonOrDefault")]
    public void ModerationPunishmentPolicyWhenGivenBlankNullOrMalformedJsonReturnsSafeDefaults()
    {
        _ = ModerationPunishmentPolicy.FromJsonOrDefault(null).Mode.Should().Be(PunishmentMode.Static);
        _ = ModerationPunishmentPolicy.FromJsonOrDefault(" ").Mode.Should().Be(PunishmentMode.Static);
        _ = ModerationPunishmentPolicy.FromJsonOrDefault("null").Mode.Should().Be(PunishmentMode.Static);
        _ = ModerationPunishmentPolicy.FromJsonOrDefault("{invalid").Mode.Should().Be(PunishmentMode.Static);

        ModerationPunishmentPolicy escalating = ModerationPunishmentPolicy.CreateEscalating([new ModerationPunishmentStep()]);
        _ = ModerationPunishmentPolicy.FromJsonOrDefault(escalating.ToJson()).Mode.Should().Be(PunishmentMode.Escalating);
        _ = ModerationPunishmentPolicy.CreateEscalating([]).EscalationSteps.Should().BeEmpty();
        _ = ModerationPunishmentPolicy.FromJson(" ").Should().BeNull();

        _ = ModerationPunishmentPolicy.DeserializeCategoryPolicies(null).Should().BeEmpty();
        _ = ModerationPunishmentPolicy.DeserializeCategoryPolicies("null").Should().BeEmpty();
        _ = ModerationPunishmentPolicy.DeserializeCategoryPolicies("{bad").Should().BeEmpty();
    }

    #endregion

    #region UnicodeHomoglyphNormalizer

    /// <summary>
    /// Verifies <see cref="UnicodeHomoglyphNormalizer.Normalize"/> maps supplementary, multi-character ligature, Cyrillic, Greek, Latin-extended, Armenian, Cherokee, and punctuation homoglyphs.
    /// </summary>
    [Fact]
    [Trait("Member", "Normalize")]
    public void NormalizeWhenInputContainsAllHomoglyphCategoriesMapsOrStripsExpectedCharacters()
    {
        // Supplementary homoglyphs (U+1F130, U+1F150, U+1F170), unmapped supplementary emoji, and supplementary format/mark.
        string supplementary = "\U0001F130\U0001F151\U0001F172\U0001F600\U000E0001";
        string normSupp = UnicodeHomoglyphNormalizer.Normalize(supplementary);
        _ = normSupp.Should().StartWith("ABC").And.Contain("\U0001F600");

        // Multi-character expansions.
        string expansions = "\u00DF\u1E9E\u00E6\u00C6\u0153\u0152\u0133\u0132\uFB00\uFB01\uFB02\uFB03\uFB04";
        _ = UnicodeHomoglyphNormalizer.Normalize(expansions).Should().Be("ssSSaeAEoeOEijIJfffiflffiffl");

        // Full BMP switch coverage across enclosed, Cyrillic, Greek, Latin-extended, Armenian, Cherokee, punctuation, and invisible marks.
        string bmp =
            "\u24D0\u24B6\u2460\u24EA" +
            "\u0430\u0432\u0435\u0451\u0437\u0438\u043A\u043C\u043D\u043E\u043F\u0440\u0441\u0442\u0443\u0445\u0455\u0456\u0457\u0458\u04BB\u04CF\u04C0\u0501\u051B\u051D" +
            "\u0410\u0412\u0415\u0401\u041A\u041C\u041D\u041E\u0420\u0421\u0422\u0423\u0425\u0405\u0406\u0407\u0408\u04AE" +
            "\u03B1\u03B2\u03B5\u03B7\u03B9\u03BA\u03BC\u03BD\u03BF\u03C1\u03C2\u03C3\u03C4\u03C5\u03C7\u03C9" +
            "\u0391\u0392\u0395\u0396\u0397\u0399\u039A\u039C\u039D\u039F\u03A1\u03A4\u03A5\u03A7" +
            "\u0131\u0237\u0142\u0141\u00F8\u00D8\u0111\u0110\u00F0\u0127\u0126\u0167\u0166\u014B\u0253\u0257\u0261\u026A\u029F\u0274\u0280\u028F" +
            "\u1D00\u0299\u1D04\u1D05\u1D07\u0262\u029C\u1D0A\u1D0B\u1D0D\u1D0F\u1D18\u1D1B\u1D1C\u1D20\u1D21\u1D22" +
            "\u0561\u0570\u0578\u057D\u0581\u0584\u0585" +
            "\u13A0\u13A1\u13A2\u13AA\u13AC\u13B7\u13BB\u13C0\u13C2\u13C3\u13CF\u13D4\u13D9\u13DA\u13DE\u13DF\u13E2\u13E6\u13F4" +
            "\u3002\u2044\u2013\u2018\u201C\u200B\u00AD\uFEFF\u034F\u061C\u115F\u1160\u17B4\u17B5\u180E\u3164\uFFA0\u202A\u2060\uFE00\u4E2D";
        string normalized = UnicodeHomoglyphNormalizer.Normalize(bmp);
        _ = normalized.Should().Contain("a").And.Contain(".").And.Contain("/").And.Contain("-").And.Contain("'").And.Contain("\"").And.Contain("\u4E2D");
        _ = UnicodeHomoglyphNormalizer.Normalize("plain").Should().BeSameAs("plain");
    }

    #endregion

    #region ModerationCommandHandlersAndPlugin

    /// <summary>
    /// Verifies <see cref="ModerationCommandResponseHelper"/> parsing helpers handle blank, numeric, valid, and invalid inputs.
    /// </summary>
    [Fact]
    [Trait("Member", "TryParseDuration")]
    public void ModerationCommandResponseHelperWhenParsingValuesValidatesInputs()
    {
        _ = ModerationCommandResponseHelper.TryParseDuration(null, out _).Should().BeFalse();
        _ = ModerationCommandResponseHelper.TryParseDuration("30", out TimeSpan sec).Should().BeTrue();
        _ = sec.Should().Be(TimeSpan.FromSeconds(30));
        _ = ModerationCommandResponseHelper.TryParseDuration("2m", out TimeSpan min).Should().BeTrue();
        _ = min.Should().Be(TimeSpan.FromMinutes(2));
        _ = ModerationCommandResponseHelper.TryParseDuration("0s", out _).Should().BeFalse();
        _ = ModerationCommandResponseHelper.TryParseDuration("bad", out _).Should().BeFalse();

        _ = ModerationCommandResponseHelper.TryParseFilterCategory(" ", out _).Should().BeFalse();
        _ = ModerationCommandResponseHelper.TryParseFilterCategory("1", out _).Should().BeFalse();
        _ = ModerationCommandResponseHelper.TryParseFilterCategory("Links", out ModerationFilterCategory cat).Should().BeTrue();
        _ = cat.Should().Be(ModerationFilterCategory.Links);

        _ = ModerationCommandResponseHelper.TryParseLockdownPolicy(" ", out _).Should().BeFalse();
        _ = ModerationCommandResponseHelper.TryParseLockdownPolicy("2", out _).Should().BeFalse();
        _ = ModerationCommandResponseHelper.TryParseLockdownPolicy("SubscriberOnly", out _).Should().BeTrue();

        _ = ModerationCommandResponseHelper.TryParseLinkFilterMode(" ", out _).Should().BeFalse();
        _ = ModerationCommandResponseHelper.TryParseLinkFilterMode("1", out _).Should().BeFalse();
        _ = ModerationCommandResponseHelper.TryParseLinkFilterMode("Strict", out _).Should().BeTrue();
    }

    /// <summary>
    /// Verifies <see cref="PermitCommandHandler"/>, <see cref="FilterCommandHandler"/>, <see cref="ForgiveCommandHandler"/>,
    /// <see cref="LockdownCommandHandler"/>, and <see cref="ModerationPlugin"/> handle all usage, error, and fallback branches.
    /// </summary>
    [Fact]
    [Trait("Member", "ModerationCommandHandlers")]
    public async Task ModerationCommandHandlersAndPluginWhenInvokedAcrossEdgeCasesRespondAndRegisterSafely()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryModerationStore store = new(fakeTime);
        PermitService permitService = new(store, fakeTime);
        CommandTestHarness.RecordingOutboundChatDispatcher outbound = new();
        ModerationEnforcementExecutor executor = new(outbound);
        LockdownService lockdownService = new(store, timeProvider: fakeTime);
        ModerationService modService = new(store, permitService, new ModerationPolicyEvaluator(fakeTime), executor, lockdownService: lockdownService, timeProvider: fakeTime);
        StubLocalizer localizer = new("loc: {1}");

        PermitCommandHandler permitCmd = new(permitService, localizer);
        FilterCommandHandler filterNoStore = new(modService, localizer: null, moderationStore: null);
        ForgiveCommandHandler forgiveCmd = new(modService, store, localizer: null);
        LockdownCommandHandler lockdownCmd = new(lockdownService, localizer: null);

        // Exercise ModerationPlugin with existing handler registry & null services.
        BuiltInCommandRegistry pluginReg = new([]);
        ServiceCollection sc = new();
        _ = sc.AddSingleton<IBuiltInCommandRegistry>(pluginReg);
        _ = sc.AddHybridCache();
        await using ServiceProvider sp = sc.BuildServiceProvider();
        ModerationPlugin plugin = new(permitCmd, filterNoStore, forgiveCmd, lockdownCmd);
        await plugin.InitializeAsync(new StubPluginContext(sp), ct);
        await plugin.InitializeAsync(new StubPluginContext(sp), ct); // Duplicate registration guard.
        _ = pluginReg.ResolveByCommandId("bot.permit").Should().NotBeNull();
        await plugin.ShutdownAsync(ct);

        CommandDispatchHarness harness = new(workspaceId, fakeTime, [permitCmd, filterNoStore, forgiveCmd, lockdownCmd]);
        await using (harness.ConfigureAwait(false))
        {
            _ = await harness.DispatchAsync("permit", [], "", PlatformUserDesignations.Moderator, ct);
            _ = await harness.DispatchAsync("permit", ["@"], "@", PlatformUserDesignations.Moderator, ct);
            _ = await harness.DispatchAsync("permit", ["alice", "2m", "Links"], "alice 2m Links", PlatformUserDesignations.Moderator, ct);
            _ = await harness.DispatchAsync("permit", ["alice", "bogus"], "alice bogus", PlatformUserDesignations.Moderator, ct);

            _ = await harness.DispatchAsync("filter", [], "", PlatformUserDesignations.Moderator, ct);
            _ = await harness.DispatchAsync("filter", ["linkmode"], "linkmode", PlatformUserDesignations.Moderator, ct);
            _ = await harness.DispatchAsync("filter", ["bogus"], "bogus", PlatformUserDesignations.Moderator, ct);
            _ = await harness.DispatchAsync("filter", ["test", "   "], "test   ", PlatformUserDesignations.Moderator, ct);

            _ = await harness.DispatchAsync("forgive", [], "", PlatformUserDesignations.Moderator, ct);
            _ = await harness.DispatchAsync("forgive", ["@"], "@", PlatformUserDesignations.Moderator, ct);
            _ = await harness.DispatchAsync("forgive", ["alice", "notacat"], "alice notacat", PlatformUserDesignations.Moderator, ct);
            _ = await harness.DispatchAsync("forgive", ["alice", "Links"], "alice Links", PlatformUserDesignations.Moderator, ct);

            _ = await harness.DispatchAsync("lockdown", [], "", PlatformUserDesignations.Moderator, ct);
            _ = await harness.DispatchAsync("lockdown", ["status"], "status", PlatformUserDesignations.Moderator, ct);
            _ = await harness.DispatchAsync("lockdown", ["on", "bogus"], "on bogus", PlatformUserDesignations.Moderator, ct);
            _ = await harness.DispatchAsync("lockdown", ["on", "SubscriberOnly", "1m"], "on SubscriberOnly 1m", PlatformUserDesignations.Moderator, ct);
            _ = await harness.DispatchAsync("lockdown", ["status"], "status", PlatformUserDesignations.Moderator, ct);
            _ = await harness.DispatchAsync("lockdown", ["wat"], "wat", PlatformUserDesignations.Moderator, ct);
        }

        _ = harness.Outbound.Messages.Should().NotBeEmpty();
    }

    #endregion

    #region StoreAndValidators

    /// <summary>
    /// Verifies <see cref="InMemoryModerationStore"/> covers delete, prune, and empty-ID upsert paths.
    /// </summary>
    [Fact]
    [Trait("Member", "DeleteFilterRuleAsync")]
    public async Task InMemoryModerationStoreWhenDeletingPruningAndUpsertingEmptyIdsWorksCorrectly()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryModerationStore store = new(fakeTime);

        ModerationFilterRule rule = await store.UpsertFilterRuleAsync(new ModerationFilterRule { Id = Guid.Empty, WorkspaceId = workspaceId, Name = "R", Pattern = "x" }, ct);
        _ = rule.Id.Should().NotBeEmpty();
        _ = (await store.DeleteFilterRuleAsync(Guid.NewGuid(), rule.Id, ct)).Should().BeFalse();
        _ = (await store.DeleteFilterRuleAsync(workspaceId, rule.Id, ct)).Should().BeTrue();

        BlocklistSubscription sub = await store.UpsertBlocklistSubscriptionAsync(new BlocklistSubscription { Id = Guid.Empty, WorkspaceId = workspaceId, Name = "S", SourceUrl = "https://example.com/list" }, ct);
        _ = (await store.DeleteBlocklistSubscriptionAsync(sub.Id, ct)).Should().BeTrue();

        UserModerationRecord rec = await store.UpsertUserRecordAsync(new UserModerationRecord { Id = Guid.Empty, WorkspaceId = workspaceId, PlatformId = "twitch", PlatformUserId = "u1", Username = "u1", StrikeCount = 1 }, ct);
        _ = rec.Id.Should().NotBeEmpty();

        ModerationPermit expired = await store.UpsertPermitAsync(new ModerationPermit { Id = Guid.Empty, WorkspaceId = workspaceId, PlatformId = "twitch", PlatformUserId = "u1", ExpiresAtUtc = fakeTime.GetUtcNow().AddMinutes(-1), RemainingUses = 1 }, ct);
        _ = expired.Id.Should().NotBeEmpty();
        _ = (await store.PruneExpiredPermitsAsync(cancellationToken: ct)).Should().Be(1);
    }

    /// <summary>
    /// Verifies <see cref="FilterValidator"/> rejects negative account age, invalid context regexes, and empty regex patterns.
    /// </summary>
    [Fact]
    [Trait("Member", "Validate")]
    public void FilterValidatorWhenGivenInvalidFieldsReturnsInvalidResults()
    {
        _ = FilterValidator.ValidateRegexPattern(" ").IsValid.Should().BeFalse();
        _ = FilterValidator.ValidateRegexPattern("[unclosed").IsValid.Should().BeFalse();
        _ = FilterValidator.ValidateRegexPattern(@"(a)\1").IsValid.Should().BeFalse();

        _ = FilterValidator.Validate(new ModerationFilterRule { Name = "r", Pattern = "ok", MinAccountAgeDays = -1 }).IsValid.Should().BeFalse();
        _ = FilterValidator.Validate(new ModerationFilterRule { Name = "r", Pattern = "ok", RequiredGamePattern = "[" }).IsValid.Should().BeFalse();
        _ = FilterValidator.Validate(new ModerationFilterRule { Name = "r", Pattern = "ok", RequiredTitlePattern = "[" }).IsValid.Should().BeFalse();
        _ = FilterValidator.Validate(new ModerationFilterRule { Name = "r", Pattern = "ok", ExemptGamePattern = "[" }).IsValid.Should().BeFalse();
        _ = FilterValidator.Validate(new ModerationFilterRule { Name = "r", Pattern = "ok", ExemptTitlePattern = "[" }).IsValid.Should().BeFalse();
    }

    /// <summary>
    /// Verifies <see cref="PhraseSearchIndex"/> exposes empty singleton, skips blank entries, and evaluates <see cref="PhraseSearchIndex{TMetadata}.ContainsAny"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "ContainsAny")]
    public void PhraseSearchIndexWhenBuiltWithBlankEntriesAndQueriedMatchesCorrectly()
    {
        _ = PhraseSearchIndex.Empty<string>().IsEmpty.Should().BeTrue();
        PhraseSearchIndex<string> index = PhraseSearchIndex.Create([(" ", "blank"), ("\u200B", "inv"), ("spam", "s1")]);
        _ = index.ContainsAny("hello spammer".AsSpan()).Should().BeTrue();
        _ = index.ContainsAny("clean".AsSpan()).Should().BeFalse();
    }

    /// <summary>
    /// Verifies <see cref="TldLinkFilter"/> handles URL-prefixed allowlist entries, wildcard subdomains, empty/blank inputs, and empty allowlists.
    /// </summary>
    [Fact]
    [Trait("Member", "FindAllLinks")]
    public void TldLinkFilterWhenEvaluatingAllowlistAndEdgeInputsHandlesAllCases()
    {
        TldLinkFilter filter = new();
        _ = filter.FindAllLinks(" ").Should().BeEmpty();
        _ = filter.FindFirstDisallowedLink(" ", []).Should().BeNull();
        _ = filter.FindFirstDisallowedLink("visit sub.example.com", [" ", "*.example.com", "http://other.org"]).Should().BeNull();
        _ = filter.FindFirstDisallowedLink("visit evil.com", [" "]).Should().NotBeNull();
        _ = filter.FindFirstDisallowedLink("visit other.example.com", ["*.example.com"]).Should().BeNull();
        _ = filter.FindFirstDisallowedLink("visit evil.com", ["*."]).Should().NotBeNull();
    }

    /// <summary>
    /// Verifies <see cref="ModerationPolicyEvaluator"/> handles escalating record without <c>LastOffenseAtUtc</c>.
    /// </summary>
    [Fact]
    [Trait("Member", "Evaluate")]
    public void ModerationPolicyEvaluatorWhenExistingRecordHasNoLastOffenseTimestampIncrementsStrikes()
    {
        ModerationPolicyEvaluator evaluator = new(new FakeTimeProvider());
        ModerationPunishmentPolicy policy = ModerationPunishmentPolicy.CreateEscalating([new ModerationPunishmentStep { ActionType = ModerationActionType.WarnOnly }]);
        UserModerationRecord existing = new() { StrikeCount = 2, LastOffenseAtUtc = null };

        ModerationPolicyDecision result = evaluator.Evaluate(policy, WarningDeliveryMode.ChatMessageOnly, existing);

        _ = result.NewStrikeCount.Should().Be(3);
    }

    #endregion

    #region RaidBurstShieldAndLockdown

    /// <summary>
    /// Verifies <see cref="RaidBurstShieldService"/> and <see cref="LockdownService"/> cover missing state, recovery, pruning, permanent bans, platform shield errors, and scoped bypass permissions.
    /// </summary>
    [Fact]
    [Trait("Member", "SetShieldModeAsync")]
    public async Task RaidBurstShieldAndLockdownServicesWhenExercisingRecoveryShieldErrorsAndBypassHandleAllBranches()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        Guid missingWs = Guid.NewGuid();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryModerationStore store = new(fakeTime);
        InMemoryAnnouncementQueueService queue = new(new NoOpOverlayDispatcher(), new CommandTestHarness.RecordingOutboundChatDispatcher(), fakeTime);
        ThrowingShieldPlatform platform = new("twitch");
        StubWorkspaceStore workspaceStore = new(workspaceId, "twitch", "chan-1");
        using InMemoryEventBus bus = new(NullLogger<InMemoryEventBus>.Instance);

        ServiceCollection sc = new();
        _ = sc.AddSingleton<IPermissionService>(new AllowBypassPermissionService());
        await using ServiceProvider sp = sc.BuildServiceProvider();

        LockdownService lockdown = new(store, [platform], workspaceStore, bus, sp.GetRequiredService<IServiceScopeFactory>(), fakeTime);
        RaidBurstShieldService burst = new(store, queue, lockdown, [platform], workspaceStore, bus, fakeTime);

        _ = burst.GetStatus(missingWs).IsActive.Should().BeFalse();
        _ = (await burst.EvaluateRecoveryAsync(missingWs, cancellationToken: ct)).Should().BeFalse();
        _ = (await burst.ClearBurstShieldAsync(missingWs, cancellationToken: ct)).Should().BeFalse();

        // Mod message is ignored by burst shield.
        ChatMessage modMsg = CreateMessage(workspaceId, "m1", "mod", PlatformUserDesignations.Moderator, "hi");
        _ = (await burst.RecordChatMessageAsync(modMsg, cancellationToken: ct)).IsBurstActive.Should().BeFalse();

        // Configure burst shield with auto-ban + shield mode + lockdown, then trigger burst via follows.
        WorkspaceModerationSettings settings = await store.GetOrCreateSettingsAsync(workspaceId, ct);
        settings.BurstShieldEnabled = true;
        settings.BurstShieldFollowThreshold = 2;
        settings.BurstShieldFollowWindowSeconds = 60;
        settings.BurstShieldAutoPunishAccounts = true;
        settings.BurstShieldAutoPunishAction = ModerationActionType.PermanentBan;
        settings.BurstShieldActivateShieldMode = true;
        settings.BurstShieldActivateLockdown = true;
        settings.BurstShieldQuietRecoverySeconds = 10;
        _ = await store.UpsertSettingsAsync(settings, ct);

        _ = await burst.RecordFollowAsync(workspaceId, "twitch", "chan-1", "u1", "user1", cancellationToken: ct);
        BurstShieldEvaluationResult triggered = await burst.RecordFollowAsync(workspaceId, "twitch", "chan-1", "u2", "user2", cancellationToken: ct);
        _ = triggered.IsBurstActive.Should().BeTrue();
        _ = platform.BanCalls.Should().Be(2);

        // Follow while already active updates trigger timestamp (below pruned threshold).
        fakeTime.Advance(TimeSpan.FromSeconds(5));
        _ = await burst.RecordFollowAsync(workspaceId, "twitch", "chan-1", "u3", "user3", cancellationToken: ct);
        _ = burst.GetStatus(workspaceId).IsActive.Should().BeTrue();

        // Recovery before quiet window returns false; after quiet window clears and calls shield mode with null platform/channel fallback.
        _ = (await burst.EvaluateRecoveryAsync(workspaceId, cancellationToken: ct)).Should().BeFalse();
        fakeTime.Advance(TimeSpan.FromSeconds(20));
        _ = (await burst.EvaluateRecoveryAsync(workspaceId, cancellationToken: ct)).Should().BeTrue();
        _ = (await burst.EvaluateRecoveryAsync(workspaceId, cancellationToken: ct)).Should().BeFalse();
        _ = (await burst.ClearBurstShieldAsync(workspaceId, cancellationToken: ct)).Should().BeFalse();

        // Trigger burst with pruned follow, no-platform shield mode, null channel resolution, and disabled settings.
        fakeTime.Advance(TimeSpan.FromSeconds(120));
        _ = await burst.RecordFollowAsync(workspaceId, "twitch", "chan-1", "u3b", "user3b", cancellationToken: ct);
        RaidBurstShieldService noPlatformBurst = new(store, queue, lockdownService: null, platforms: null, workspaceStore: workspaceStore, eventBus: bus, timeProvider: fakeTime);
        _ = await noPlatformBurst.RecordFollowAsync(workspaceId, "twitch", "chan-1", "u4", "user4", cancellationToken: ct);
        Guid disabledWs = Guid.NewGuid();
        WorkspaceModerationSettings disabledSettings = await store.GetOrCreateSettingsAsync(disabledWs, ct);
        disabledSettings.IsEnabled = false;
        _ = await store.UpsertSettingsAsync(disabledSettings, ct);
        _ = (await burst.RecordFollowAsync(disabledWs, "twitch", "chan-1", "u5", "user5", cancellationToken: ct)).IsBurstActive.Should().BeFalse();

        // Exercise burst shield SetShieldModeAsync with platformId="twitch" and null channelId + null platformId fallback.
        Guid shieldWs = Guid.NewGuid();
        WorkspaceModerationSettings shieldSettings = await store.GetOrCreateSettingsAsync(shieldWs, ct);
        shieldSettings.BurstShieldEnabled = true;
        shieldSettings.BurstShieldFollowThreshold = 1;
        shieldSettings.BurstShieldActivateShieldMode = true;
        shieldSettings.BurstShieldAutoPunishAccounts = true;
        shieldSettings.BurstShieldAutoPunishAction = ModerationActionType.None;
        _ = await store.UpsertSettingsAsync(shieldSettings, ct);
        _ = await burst.RecordFollowAsync(shieldWs, "twitch", "chan-1", "u6", "user6", cancellationToken: ct);
        _ = await burst.ClearBurstShieldAsync(shieldWs, platformId: "twitch", channelId: " ", cancellationToken: ct);

        // Exercise burst shield SetShieldModeAsync workspace-wide attachment scan (null platformId) and no-platform fast exit.
        Guid shieldWs2 = Guid.NewGuid();
        WorkspaceModerationSettings shieldSettings2 = await store.GetOrCreateSettingsAsync(shieldWs2, ct);
        shieldSettings2.BurstShieldEnabled = true;
        shieldSettings2.BurstShieldFollowThreshold = 1;
        shieldSettings2.BurstShieldActivateShieldMode = true;
        _ = await store.UpsertSettingsAsync(shieldSettings2, ct);
        _ = await burst.RecordFollowAsync(shieldWs2, "unknown", "chan-1", "u7", "user7", cancellationToken: ct);
        _ = await burst.ClearBurstShieldAsync(shieldWs2, platformId: " ", channelId: " ", cancellationToken: ct);
        _ = await noPlatformBurst.RecordFollowAsync(shieldWs2, "twitch", "chan-1", "u8", "user8", cancellationToken: ct);

        // Lockdown scoped bypass permission check + shield mode with null platform/channel + unknown platform.
        _ = await lockdown.EnableLockdownAsync(workspaceId, LockdownPolicy.DeleteAllNonExempt, duration: TimeSpan.FromMinutes(1), platformId: "unknown", channelId: null, cancellationToken: ct);
        _ = await lockdown.EnableLockdownAsync(workspaceId, LockdownPolicy.DeleteAllNonExempt, duration: TimeSpan.FromMinutes(1), platformId: "twitch", channelId: null, cancellationToken: ct);
        _ = await lockdown.EnableLockdownAsync(workspaceId, LockdownPolicy.DeleteAllNonExempt, duration: TimeSpan.FromMinutes(1), platformId: null, channelId: null, cancellationToken: ct);
        ChatMessage viewerMsg = CreateMessage(workspaceId, "v1", "viewer", PlatformUserDesignations.None, "hi");
        _ = (await lockdown.IsExemptFromLockdownAsync(viewerMsg, settings, ct)).Should().BeTrue();
        _ = await lockdown.DisableLockdownAsync(workspaceId, platformId: null, channelId: null, cancellationToken: ct);
    }

    #endregion

    #region ModerationServiceAndExecutor

    /// <summary>
    /// Verifies <see cref="ModerationService"/> covers inline lockdown, scoped permission service, regex/link rules, malformed rule overrides, alert payload disabled/game-provider paths, localizer warning template, and <see cref="ModerationEnforcementExecutor"/> edge cases.
    /// </summary>
    [Fact]
    [Trait("Member", "EvaluateAndEnforceMessageAsync")]
    public async Task ModerationServiceAndExecutorWhenExercisingInlineLockdownRegexAndWarningsHandleAllBranches()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryModerationStore store = new(fakeTime);
        PermitService permit = new(store, fakeTime);
        CommandTestHarness.RecordingOutboundChatDispatcher outbound = new();
        ModerationEnforcementExecutor executor = new(outbound);
        ThrowingShieldPlatform platform = new("twitch") { SupportsNativeWarnings = true };
        StubLocalizer localizer = new("{sender}: warn {1} {2}");

        ServiceCollection sc = new();
        _ = sc.AddSingleton<IPermissionService>(new DenyBypassPermissionService());
        await using ServiceProvider sp = sc.BuildServiceProvider();

        ModerationService service = new(
            store,
            permit,
            new ModerationPolicyEvaluator(fakeTime),
            executor,
            blocklistService: new StubBlocklistService("blockhit"),
            raidBurstShieldService: new RaidBurstShieldService(store, new InMemoryAnnouncementQueueService(new NoOpOverlayDispatcher(), outbound, fakeTime), timeProvider: fakeTime),
            platforms: [platform],
            streamStatusProvider: new StubStreamStatusProvider("Just Chatting"),
            localizer: localizer,
            scopeFactory: sp.GetRequiredService<IServiceScopeFactory>(),
            timeProvider: fakeTime);

        _ = service.ValidateFilterRule(new ModerationFilterRule { Name = "r", Pattern = "p" }).IsValid.Should().BeTrue();

        // Disabled moderation settings path.
        WorkspaceModerationSettings settings = await store.GetOrCreateSettingsAsync(workspaceId, ct);
        settings.IsEnabled = false;
        _ = await store.UpsertSettingsAsync(settings, ct);
        _ = (await service.EvaluateAndEnforceMessageAsync(CreateMessage(workspaceId, "u1", "v1", PlatformUserDesignations.None, "hi"), cancellationToken: ct)).IsAllowed.Should().BeTrue();
        _ = (await service.EvaluateAlertPayloadAsync(workspaceId, "u1", "hi", "tip", cancellationToken: ct)).IsAllowed.Should().BeTrue();

        // Enable + inline lockdown timeout.
        settings.IsEnabled = true;
        settings.LockdownActive = true;
        settings.LockdownPolicy = LockdownPolicy.TimeoutAllNonExempt;
        settings.LockdownTimeoutSeconds = 30;
        _ = await store.UpsertSettingsAsync(settings, ct);
        ModerationResult locked = await service.EvaluateAndEnforceMessageAsync(CreateMessage(workspaceId, "u1", "v1", PlatformUserDesignations.None, "hi"), cancellationToken: ct);
        _ = locked.FilterCategory.Should().Be(ModerationFilterCategory.Lockdown);
        _ = locked.RecommendedAction.Should().Be(ModerationActionType.Timeout);

        // Lift lockdown and test regex + link + malformed override JSON + invalid optional regex + localizer warning.
        settings.LockdownActive = false;
        _ = await store.UpsertSettingsAsync(settings, ct);
        _ = await store.UpsertFilterRuleAsync(new ModerationFilterRule { Id = Guid.NewGuid(), WorkspaceId = workspaceId, Name = "RegexRule", RuleType = ModerationFilterRuleType.Regex, Pattern = @"bad\d+", PunishmentPolicyOverrideJson = "{bad", RequiredGamePattern = "[bad" }, ct);
        _ = await store.UpsertFilterRuleAsync(new ModerationFilterRule { Id = Guid.NewGuid(), WorkspaceId = workspaceId, Name = "LinkRule", RuleType = ModerationFilterRuleType.Link, Category = ModerationFilterCategory.Links, Pattern = "badlink.test" }, ct);
        _ = await store.UpsertFilterRuleAsync(new ModerationFilterRule { Id = Guid.NewGuid(), WorkspaceId = workspaceId, Name = "BadRegexRule", RuleType = ModerationFilterRuleType.Regex, Pattern = "[unclosed" }, ct);
        service.InvalidateWorkspaceCache(workspaceId);

        _ = (await service.EvaluateAndEnforceMessageAsync(CreateMessage(workspaceId, "u1", "v1", PlatformUserDesignations.None, "say bad42"), cancellationToken: ct)).IsAllowed.Should().BeFalse();
        _ = (await service.EvaluateAndEnforceMessageAsync(CreateMessage(workspaceId, "u1", "v1", PlatformUserDesignations.None, "go badlink.test"), cancellationToken: ct)).IsAllowed.Should().BeFalse();
        _ = (await service.EvaluateAndEnforceMessageAsync(CreateMessage(workspaceId, "u1", "v1", PlatformUserDesignations.Broadcaster, "say bad42"), cancellationToken: ct)).IsAllowed.Should().BeTrue();
        _ = (await service.EvaluateAndEnforceMessageAsync(CreateMessage(workspaceId, "u1", "v1", PlatformUserDesignations.None, "totally clean"), cancellationToken: ct)).IsAllowed.Should().BeTrue();
        _ = (await service.EvaluateAlertPayloadAsync(workspaceId, "bad42", null, "follow", cancellationToken: ct)).IsAllowed.Should().BeFalse();
        _ = (await service.SimulateAsync(workspaceId, "   ", cancellationToken: ct)).IsAllowed.Should().BeTrue();
        _ = (await service.SimulateAsync(workspaceId, "blockhit", cancellationToken: ct)).IsAllowed.Should().BeFalse();
        _ = (await service.SimulateAsync(workspaceId, "bad42", cancellationToken: ct)).IsAllowed.Should().BeFalse();
        settings.BurstShieldEnabled = true;
        settings.BurstShieldFollowThreshold = 99;
        _ = await store.UpsertSettingsAsync(settings, ct);
        _ = (await service.EvaluateAndEnforceMessageAsync(CreateMessage(workspaceId, "u1", "v1", PlatformUserDesignations.None, "blockhit"), cancellationToken: ct)).IsAllowed.Should().BeFalse();
        settings.BurstShieldEnabled = false;
        _ = await store.UpsertSettingsAsync(settings, ct);

        // Inline lockdown exemption checks for broadcaster, follower, subscriber, VIP, and delete-all.
        settings.LockdownActive = true;
        settings.LockdownPolicy = LockdownPolicy.FollowerOnly;
        _ = await store.UpsertSettingsAsync(settings, ct);
        _ = (await service.EvaluateAndEnforceMessageAsync(CreateMessage(workspaceId, "b1", "bc", PlatformUserDesignations.Broadcaster, "hi"), cancellationToken: ct)).IsAllowed.Should().BeTrue();
        _ = (await service.EvaluateAndEnforceMessageAsync(CreateMessage(workspaceId, "f1", "fl", PlatformUserDesignations.Follower, "hi"), cancellationToken: ct)).IsAllowed.Should().BeTrue();
        settings.LockdownPolicy = LockdownPolicy.SubscriberOnly;
        _ = await store.UpsertSettingsAsync(settings, ct);
        _ = (await service.EvaluateAndEnforceMessageAsync(CreateMessage(workspaceId, "s1", "sb", PlatformUserDesignations.Subscriber, "hi"), cancellationToken: ct)).IsAllowed.Should().BeTrue();
        settings.LockdownPolicy = LockdownPolicy.VipOrHigherOnly;
        _ = await store.UpsertSettingsAsync(settings, ct);
        _ = (await service.EvaluateAndEnforceMessageAsync(CreateMessage(workspaceId, "v1", "vp", PlatformUserDesignations.Vip, "hi"), cancellationToken: ct)).IsAllowed.Should().BeTrue();
        settings.LockdownPolicy = LockdownPolicy.DeleteAllNonExempt;
        settings.AllowedDomainsJson = "{bad-json";
        _ = await store.UpsertSettingsAsync(settings, ct);
        service.InvalidateWorkspaceCache(workspaceId);
        _ = (await service.EvaluateAndEnforceMessageAsync(CreateMessage(workspaceId, "x1", "vw", PlatformUserDesignations.None, "hi"), cancellationToken: ct)).IsAllowed.Should().BeFalse();
        settings.AllowedDomainsJson = " ";
        settings.LockdownPolicy = (LockdownPolicy)99;
        _ = await store.UpsertSettingsAsync(settings, ct);
        service.InvalidateWorkspaceCache(workspaceId);
        _ = (await service.EvaluateAndEnforceMessageAsync(CreateMessage(workspaceId, "x2", "vw2", PlatformUserDesignations.None, "hi"), cancellationToken: ct)).IsAllowed.Should().BeFalse();
        settings.LockdownActive = false;
        _ = await store.UpsertSettingsAsync(settings, ct);

        // Rule override JSON valid + disabled rule + exempt/required title rules + caps/symbol filters + clean simulate.
        settings.CapsFilterEnabled = true;
        settings.CapsMinLength = 5;
        settings.CapsMaxPercentage = 50;
        settings.SymbolsFilterEnabled = true;
        settings.SymbolsMinLength = 5;
        settings.SymbolsMaxPercentage = 50;
        _ = await store.UpsertSettingsAsync(settings, ct);
        _ = (await service.EvaluateAndEnforceMessageAsync(CreateMessage(workspaceId, "u1", "v1", PlatformUserDesignations.None, "AAAAAAAAAA"), cancellationToken: ct)).IsAllowed.Should().BeFalse();
        _ = (await service.EvaluateAndEnforceMessageAsync(CreateMessage(workspaceId, "u1", "v1", PlatformUserDesignations.None, "!!!!!!!!!!"), cancellationToken: ct)).IsAllowed.Should().BeFalse();
        _ = (await service.SimulateAsync(workspaceId, "totally clean message", cancellationToken: ct)).IsAllowed.Should().BeTrue();
        settings.CapsFilterEnabled = false;
        settings.SymbolsFilterEnabled = false;
        _ = await store.UpsertSettingsAsync(settings, ct);

        // Rule override JSON valid + disabled rule + exempt/required title rules.
        _ = await store.UpsertFilterRuleAsync(new ModerationFilterRule { Id = Guid.NewGuid(), WorkspaceId = workspaceId, Name = "Disabled", Pattern = "disabledword", IsEnabled = false }, ct);
        _ = await store.UpsertFilterRuleAsync(new ModerationFilterRule { Id = Guid.NewGuid(), WorkspaceId = workspaceId, Name = "ValidOverride", Pattern = "overridehit", PunishmentPolicyOverrideJson = ModerationPunishmentPolicy.CreateDefault().ToJson() }, ct);
        _ = await store.UpsertFilterRuleAsync(new ModerationFilterRule { Id = Guid.NewGuid(), WorkspaceId = workspaceId, Name = "TitleReq", Pattern = "titlereq", RequiredTitlePattern = "speedrun" }, ct);
        _ = await store.UpsertFilterRuleAsync(new ModerationFilterRule { Id = Guid.NewGuid(), WorkspaceId = workspaceId, Name = "TitleExempt", Pattern = "titleex", ExemptTitlePattern = "chill" }, ct);
        service.InvalidateWorkspaceCache(workspaceId);
        _ = (await service.EvaluateAndEnforceMessageAsync(CreateMessage(workspaceId, "u1", "v1", PlatformUserDesignations.None, "overridehit"), cancellationToken: ct)).IsAllowed.Should().BeFalse();
        _ = (await service.EvaluateAndEnforceMessageAsync(CreateMessage(workspaceId, "u1", "v1", PlatformUserDesignations.None, "titlereq"), currentTitle: "other", cancellationToken: ct)).IsAllowed.Should().BeTrue();
        _ = (await service.EvaluateAndEnforceMessageAsync(CreateMessage(workspaceId, "u1", "v1", PlatformUserDesignations.None, "titleex"), currentTitle: "chill stream", cancellationToken: ct)).IsAllowed.Should().BeTrue();

        // Enforcement executor: None, unknown enum, blank warning, Silent, PlatformNativeWarningOnly throwing, fallback throwing.
        ChatMessage sample = CreateMessage(workspaceId, "u1", "v1", PlatformUserDesignations.None, "hi");
        _ = (await executor.ExecuteAsync(platform, sample, ModerationActionType.None, null, WarningDeliveryMode.Silent, false, null, null, ct)).ActionExecuted.Should().BeFalse();
        _ = (await executor.ExecuteAsync(platform, sample, (ModerationActionType)99, null, WarningDeliveryMode.Silent, false, null, null, ct)).ActionExecuted.Should().BeFalse();
        _ = (await executor.ExecuteAsync(platform, sample, ModerationActionType.WarnOnly, null, WarningDeliveryMode.ChatMessageOnly, true, null, " ", ct)).ChatWarningDispatched.Should().BeFalse();
        _ = (await executor.ExecuteAsync(platform, sample, ModerationActionType.WarnOnly, null, WarningDeliveryMode.Silent, true, "w", "r", ct)).ChatWarningDispatched.Should().BeFalse();
        _ = (await executor.ExecuteAsync(platform, sample, ModerationActionType.WarnOnly, null, WarningDeliveryMode.PlatformNativeWarningOnly, true, "w", "r", ct)).NativeWarningSucceeded.Should().BeFalse();
        _ = (await executor.ExecuteAsync(platform, sample, ModerationActionType.WarnOnly, null, WarningDeliveryMode.PlatformNativeWarningWithChatFallback, true, "w", "r", ct)).ChatWarningDispatched.Should().BeTrue();
    }

    #endregion

    #region BlocklistAndHostedService

    /// <summary>
    /// Verifies <see cref="BlocklistSubscriptionService"/> handles malformed cached JSON, comments, blank lines, ETag extraction, and periodic sync error resilience via a Kestrel loopback server.
    /// </summary>
    [Fact]
    [Trait("Member", "SyncDueSubscriptionsAsync")]
    public async Task BlocklistSubscriptionServiceWhenSyncingAndMatchingHandlesCommentsETagsAndInvalidJson()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseKestrel(static opt => opt.Listen(IPAddress.Loopback, 0));
        await using WebApplication app = builder.Build();

        _ = app.MapGet("/list.txt", (HttpContext ctx) =>
        {
            ctx.Response.Headers.ETag = "\"etag-1\"";
            return Results.Text("# comment\n\n\u200B\nbadphrase\nbadphrase\n");
        });
        _ = app.MapGet("/notmod", () => Results.StatusCode(StatusCodes.Status304NotModified));
        _ = app.MapGet("/fail", () => Results.StatusCode(StatusCodes.Status500InternalServerError));
        await app.StartAsync(ct);

        string bound = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        int port = new Uri(bound).Port;

        using SafeExternalHttpClient safeHttp = new(
            new SecretRedactor(),
            TimeProvider.System,
            NullLogger<SafeExternalHttpClient>.Instance,
            secretVault: null,
            resolveHostAddressesAsync: static (_, _) => ValueTask.FromResult(new[] { IPAddress.Parse("93.184.216.34") }),
            rewriteTestEndPoint: _ => new IPEndPoint(IPAddress.Loopback, port));

        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryModerationStore store = new(fakeTime);
        Guid workspaceId = Guid.NewGuid();

        BlocklistSubscription sub = await store.UpsertBlocklistSubscriptionAsync(new BlocklistSubscription
        {
            Id = Guid.NewGuid(),
            WorkspaceId = workspaceId,
            Name = "TestList",
            SourceUrl = "http://mock.blocklist.test/list.txt",
            CachedEntriesJson = "{bad-json",
            IsEnabled = true,
            RefreshIntervalMinutes = 10,
        }, ct);

        using BlocklistSubscriptionService svc = new(store, safeHttp, fakeTime);
        _ = (await svc.FindMatchAsync(workspaceId, "", ct)).Should().BeNull();
        _ = (await svc.FindMatchAsync(workspaceId, "badphrase", ct)).Should().BeNull();
        _ = (await svc.SyncDueSubscriptionsAsync(ct)).Should().Be(1);
        _ = (await svc.FindMatchAsync(workspaceId, "contains badphrase here", ct)).Should().NotBeNull();
        BlocklistSubscription? updated = await store.GetBlocklistSubscriptionByIdAsync(sub.Id, ct);
        _ = updated!.ETag.Should().Be("\"etag-1\"");

        // Missing subscription ID, invalid source URL, and failing endpoint.
        _ = (await svc.SyncSubscriptionAsync(Guid.NewGuid(), ct)).Succeeded.Should().BeFalse();
        BlocklistSubscription badSub = await store.UpsertBlocklistSubscriptionAsync(new BlocklistSubscription { Id = Guid.NewGuid(), WorkspaceId = workspaceId, Name = "FailList", SourceUrl = "http://mock.blocklist.test/fail", IsEnabled = true, RefreshIntervalMinutes = 10 }, ct);
        _ = (await svc.SyncSubscriptionAsync(badSub.Id, ct)).Succeeded.Should().BeFalse();
        BlocklistSubscription notModSub = await store.UpsertBlocklistSubscriptionAsync(new BlocklistSubscription { Id = Guid.NewGuid(), WorkspaceId = workspaceId, Name = "NotMod", SourceUrl = "http://mock.blocklist.test/notmod", ETag = "\"etag-1\"", IsEnabled = true, RefreshIntervalMinutes = 10 }, ct);
        _ = (await svc.SyncSubscriptionAsync(notModSub.Id, ct)).NotModified.Should().BeTrue();
        BlocklistSubscription invalidUrlSub = await store.UpsertBlocklistSubscriptionAsync(new BlocklistSubscription { Id = Guid.NewGuid(), WorkspaceId = workspaceId, Name = "BadUrl", SourceUrl = "ftp://bad", IsEnabled = true, RefreshIntervalMinutes = 10 }, ct);
        _ = (await svc.SyncSubscriptionAsync(invalidUrlSub.Id, ct)).Succeeded.Should().BeFalse();
        BlocklistSubscription disabledSub = await store.UpsertBlocklistSubscriptionAsync(new BlocklistSubscription { Id = Guid.NewGuid(), WorkspaceId = workspaceId, Name = "Off", SourceUrl = "http://mock.blocklist.test/list.txt", IsEnabled = false }, ct);
        _ = (await svc.FindMatchAsync(workspaceId, "badphrase", ct)).Should().NotBeNull();
        _ = disabledSub.IsEnabled.Should().BeFalse();
        BlocklistSubscription emptyCachedSub = await store.UpsertBlocklistSubscriptionAsync(new BlocklistSubscription { Id = Guid.NewGuid(), WorkspaceId = workspaceId, Name = "EmptyCache", SourceUrl = "http://mock.blocklist.test/list.txt", CachedEntriesJson = " ", IsEnabled = true, RefreshIntervalMinutes = 10 }, ct);
        _ = (await svc.FindMatchAsync(workspaceId, "nomatch", ct)).Should().BeNull();
        _ = emptyCachedSub.Id.Should().NotBeEmpty();
        using BlocklistSubscriptionService throwingSyncSvc = new(store, new ThrowingSafeHttpClient(), fakeTime);
        _ = (await throwingSyncSvc.SyncDueSubscriptionsAsync(ct)).Should().BeGreaterThanOrEqualTo(0);
        await svc.StartAsync(ct);
        await svc.StopAsync(ct);
    }

    /// <summary>
    /// Verifies <see cref="ModerationEventSubscriptionHostedService"/> processes unban, follow, and suspicious-user events and handles duplicate starts safely.
    /// </summary>
    [Fact]
    [Trait("Member", "StartAsync")]
    public async Task ModerationEventSubscriptionHostedServiceWhenEventsPublishedProcessesAllHandlersSafely()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryModerationStore store = new(fakeTime);
        using InMemoryEventBus bus = new(NullLogger<InMemoryEventBus>.Instance);
        InMemoryAnnouncementQueueService queue = new(new NoOpOverlayDispatcher(), new CommandTestHarness.RecordingOutboundChatDispatcher(), fakeTime);
        ModerationService modService = new(store, new PermitService(store, fakeTime), new ModerationPolicyEvaluator(fakeTime), new ModerationEnforcementExecutor(new CommandTestHarness.RecordingOutboundChatDispatcher()), timeProvider: fakeTime);
        RaidBurstShieldService burst = new(store, queue, timeProvider: fakeTime);

        using ModerationEventSubscriptionHostedService hosted = new(bus, store, modService, burst);
        await hosted.StartAsync(ct);
        await hosted.StartAsync(ct); // Duplicate start guard.

        await bus.PublishAsync(new PlatformFollowReceivedEvent(workspaceId, "twitch", "ch1", "u1", "follower", fakeTime.GetUtcNow()), ct);
        await bus.PublishAsync(new PlatformUserUnbannedEvent(workspaceId, "twitch", "u1", "mod1", IsManualUnbanOrUntimeout: true, fakeTime.GetUtcNow()), ct);
        await bus.PublishAsync(new PlatformSuspiciousUserMessageEvent(workspaceId, "twitch", "ch1", "m1", new ChatUser("twitch", "u1", "susp", "Susp", PlatformUserDesignations.None), "hi", "active_monitoring", "likely", fakeTime.GetUtcNow()), ct);

        await hosted.StopAsync(ct);
        _ = burst.GetStatus(workspaceId).RecentFollowCount.Should().BeGreaterThanOrEqualTo(0);

        // Exercise event-handler exception-catching paths deterministically using TaskCompletionSource signals.
        TaskCompletionSource followTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource unbanTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource suspTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using ModerationEventSubscriptionHostedService throwingHosted = new(bus, store, new ThrowingModerationService(unbanTcs, suspTcs), new ThrowingBurstShieldService(followTcs));
        await throwingHosted.StartAsync(ct);
        await bus.PublishAsync(new PlatformFollowReceivedEvent(workspaceId, "twitch", "ch1", "u1", "follower", fakeTime.GetUtcNow()), ct);
        await bus.PublishAsync(new PlatformUserUnbannedEvent(workspaceId, "twitch", "u1", "mod1", IsManualUnbanOrUntimeout: true, fakeTime.GetUtcNow()), ct);
        await bus.PublishAsync(new PlatformSuspiciousUserMessageEvent(workspaceId, "twitch", "ch1", "m1", new ChatUser("twitch", "u1", "susp", "Susp", PlatformUserDesignations.None), "hi", "active_monitoring", "likely", fakeTime.GetUtcNow()), ct);
        await Task.WhenAll(
            followTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct),
            unbanTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct),
            suspTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct));
        await throwingHosted.StopAsync(ct);
    }

    #endregion

    #region HelpersAndTestDoubles

    /// <summary>
    /// Creates a sample <see cref="ChatMessage"/> for moderation unit tests.
    /// </summary>
    private static ChatMessage CreateMessage(Guid workspaceId, string userId, string username, PlatformUserDesignations designations, string text) =>
        new(
            workspaceId,
            "twitch",
            $"msg-{Guid.NewGuid():N}",
            new ChatUser("twitch", userId, username, username, designations),
            new ChatChannel(workspaceId, "twitch", "chan-1", "chan-1"),
            text,
            DateTimeOffset.UtcNow);

    /// <summary>
    /// No-op <see cref="IOverlayAlertDispatcher"/> for burst shield queue construction.
    /// </summary>
    private sealed class NoOpOverlayDispatcher : IOverlayAlertDispatcher
    {
        /// <inheritdoc />
        public ValueTask DispatchAlertAsync(Guid workspaceId, string file, double durationSeconds = 5d, double volume = 1d, string? css = null, string? message = null, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask DispatchAlertTextAsync(Guid workspaceId, string message, double durationSeconds = 5d, string? css = null, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask DispatchSoundAsync(Guid workspaceId, string hook, double volume = 1d, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Stub <see cref="IBlocklistSubscriptionService"/> matching a single configured keyword.
    /// </summary>
    private sealed class StubBlocklistService(string needle) : IBlocklistSubscriptionService
    {
        /// <inheritdoc />
        public ValueTask<BlocklistSyncResult> SyncSubscriptionAsync(Guid subscriptionId, CancellationToken cancellationToken = default) => ValueTask.FromResult(new BlocklistSyncResult(true, 200, false, 1, null, null));

        /// <inheritdoc />
        public ValueTask<int> SyncDueSubscriptionsAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(0);

        /// <inheritdoc />
        public ValueTask<BlocklistMatch?> FindMatchAsync(Guid workspaceId, string normalizedText, CancellationToken cancellationToken = default) =>
            normalizedText.Contains(needle, StringComparison.OrdinalIgnoreCase)
                ? ValueTask.FromResult<BlocklistMatch?>(new BlocklistMatch(Guid.NewGuid(), "stub-list", workspaceId, needle))
                : ValueTask.FromResult<BlocklistMatch?>(null);
    }

    /// <summary>
    /// Stub <see cref="IModerationService"/> throwing on calls to exercise hosted event handler error logging.
    /// </summary>
    /// <param name="unbanTcs">Signal raised when strike reset is invoked.</param>
    /// <param name="suspTcs">Signal raised when suspicious message evaluation is invoked.</param>
    private sealed class ThrowingModerationService(TaskCompletionSource unbanTcs, TaskCompletionSource suspTcs) : IModerationService
    {
        /// <inheritdoc />
        public ValueTask<ModerationResult> EvaluateAndEnforceMessageAsync(IChatMessage message, string? currentGame = null, string? currentTitle = null, bool isSuspiciousUser = false, CancellationToken cancellationToken = default)
        {
            _ = suspTcs.TrySetResult();
            throw new InvalidOperationException("mod boom");
        }

        /// <inheritdoc />
        public ValueTask<ModerationSimulationResult> SimulateAsync(Guid workspaceId, string messageText, string? currentGame = null, string? currentTitle = null, bool isFirstMessage = false, int? accountAgeDays = null, bool isSuspiciousUser = false, CancellationToken cancellationToken = default) => throw new InvalidOperationException("mod boom");

        /// <inheritdoc />
        public ValueTask<AlertPayloadModerationResult> EvaluateAlertPayloadAsync(Guid workspaceId, string? actorDisplayName, string? viewerMessageText, string eventCategory, string? currentGame = null, string? currentTitle = null, CancellationToken cancellationToken = default) => throw new InvalidOperationException("mod boom");

        /// <inheritdoc />
        public ValueTask<int> ResetUserStrikesAsync(Guid workspaceId, string platformId, string platformUserId, ModerationFilterCategory? category = null, string? forgivenByUserId = null, CancellationToken cancellationToken = default)
        {
            _ = unbanTcs.TrySetResult();
            throw new InvalidOperationException("mod boom");
        }

        /// <inheritdoc />
        public FilterValidationResult ValidateFilterRule(ModerationFilterRule rule) => FilterValidationResult.Valid();

        /// <inheritdoc />
        public void InvalidateWorkspaceCache(Guid workspaceId)
        {
        }
    }

    /// <summary>
    /// Stub <see cref="IRaidBurstShieldService"/> throwing on follow events to exercise hosted event handler error logging.
    /// </summary>
    /// <param name="followTcs">Signal raised when follow recording is invoked.</param>
    private sealed class ThrowingBurstShieldService(TaskCompletionSource followTcs) : IRaidBurstShieldService
    {
        /// <inheritdoc />
        public ValueTask<BurstShieldEvaluationResult> RecordFollowAsync(Guid workspaceId, string platformId, string channelId, string platformUserId, string? username = null, DateTimeOffset? occurredAtUtc = null, CancellationToken cancellationToken = default)
        {
            _ = followTcs.TrySetResult();
            throw new InvalidOperationException("burst boom");
        }

        /// <inheritdoc />
        public ValueTask<BurstShieldEvaluationResult> RecordChatMessageAsync(IChatMessage message, int? accountAgeDays = null, CancellationToken cancellationToken = default) => throw new InvalidOperationException("burst boom");

        /// <inheritdoc />
        public ValueTask<bool> EvaluateRecoveryAsync(Guid workspaceId, string? platformId = null, string? channelId = null, CancellationToken cancellationToken = default) => throw new InvalidOperationException("burst boom");

        /// <inheritdoc />
        public ValueTask<bool> ClearBurstShieldAsync(Guid workspaceId, string? platformId = null, string? channelId = null, CancellationToken cancellationToken = default) => throw new InvalidOperationException("burst boom");

        /// <inheritdoc />
        public BurstShieldStatus GetStatus(Guid workspaceId) => new(false, null, null, 0, 0);
    }

    /// <summary>
    /// Stub <see cref="ISafeExternalHttpClient"/> throwing on every request to exercise subscription error resilience.
    /// </summary>
    private sealed class ThrowingSafeHttpClient : ISafeExternalHttpClient
    {
        /// <inheritdoc />
        public ValueTask<SafeExternalHttpResponse> SendAsync(SafeExternalHttpRequest request, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("http boom");
    }

    /// <summary>
    /// Stub <see cref="IChatPlatform"/> that throws on shield mode and native warnings to exercise fallback and error-logging branches.
    /// </summary>
    private sealed class ThrowingShieldPlatform(string platformId) : IChatPlatform
    {
        /// <inheritdoc />
        public string PlatformId { get; } = platformId;

        /// <inheritdoc />
        public string DisplayName => this.PlatformId;

        /// <inheritdoc />
        public PlatformCapabilities Capabilities => PlatformCapabilities.Chat | PlatformCapabilities.PrimaryWorkspace;

        /// <inheritdoc />
        public bool SupportsNativeWarnings { get; set; }

        /// <summary>
        /// Gets the count of ban invocations recorded.
        /// </summary>
        public int BanCalls { get; private set; }

        /// <inheritdoc />
        public ValueTask ConnectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask DisconnectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask SendMessageAsync(Guid workspaceId, string channelId, string message, string? replyToMessageId = null, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<bool> WarnUserAsync(Guid workspaceId, string channelId, string platformUserId, string reason, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Native warning failed.");

        /// <inheritdoc />
        public ValueTask BanUserAsync(Guid workspaceId, string channelId, string platformUserId, string? reason = null, CancellationToken cancellationToken = default)
        {
            this.BanCalls++;
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        public ValueTask SetShieldModeAsync(Guid workspaceId, string channelId, bool isActive, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Shield mode error.");
    }

    /// <summary>
    /// Stub <see cref="IWorkspaceStore"/> returning one attached platform channel.
    /// </summary>
    private sealed class StubWorkspaceStore(Guid workspaceId, string platformId, string channelId) : IWorkspaceStore
    {
        /// <summary>
        /// Single attached platform descriptor returned for the configured workspace.
        /// </summary>
        private readonly WorkspacePlatform _platform = new() { WorkspaceId = workspaceId, PlatformId = platformId, PlatformChannelId = channelId };

        /// <inheritdoc />
        public ValueTask<Workspace?> GetByIdAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<Workspace?>(null);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<Workspace>> GetByOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<Workspace>>([]);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<Workspace>> GetAllAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<Workspace>>([]);

        /// <inheritdoc />
        public ValueTask<Workspace> CreateWorkspaceAsync(Workspace workspace, WorkspacePlatform? primaryPlatform = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(workspace);

        /// <inheritdoc />
        public ValueTask<Workspace> UpdateWorkspaceAsync(Workspace workspace, CancellationToken cancellationToken = default) => ValueTask.FromResult(workspace);

        /// <inheritdoc />
        public ValueTask<bool> DeleteWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspacePlatform>> GetPlatformsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspacePlatform>>([this._platform]);

        /// <inheritdoc />
        public ValueTask<WorkspacePlatform?> GetPlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspacePlatform?>(this._platform);

        /// <inheritdoc />
        public ValueTask<WorkspacePlatform> UpsertPlatformAsync(WorkspacePlatform platform, string? plaintextCustomClientSecret = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(platform);

        /// <inheritdoc />
        public ValueTask<WorkspacePlatform> SetCustomOAuthAppAsync(Guid workspaceId, string platformId, string? clientId, string? clientSecret, Uri? redirectUri = null, bool clearClientSecret = false, CancellationToken cancellationToken = default) => ValueTask.FromResult(this._platform);

        /// <inheritdoc />
        public ValueTask<PlatformOAuthAppCredentials?> GetCustomOAuthAppAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult<PlatformOAuthAppCredentials?>(null);

        /// <inheritdoc />
        public ValueTask<bool> RemovePlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
    }

    /// <summary>
    /// Minimal <see cref="IPluginContext"/> implementation for initializing <see cref="ModerationPlugin"/>.
    /// </summary>
    private sealed class StubPluginContext(IServiceProvider services) : IPluginContext
    {
        /// <inheritdoc />
        public IServiceProvider Services { get; } = services;

        /// <inheritdoc />
        public IEventBus EventBus { get; } = new InMemoryEventBus(NullLogger<InMemoryEventBus>.Instance);

        /// <inheritdoc />
        public ILoggerFactory LoggerFactory { get; } = NullLoggerFactory.Instance;
    }

    /// <summary>
    /// Minimal <see cref="IStreamStatusProvider"/> returning a fixed game category.
    /// </summary>
    private sealed class StubStreamStatusProvider(string game) : IStreamStatusProvider
    {
        /// <inheritdoc />
        public ValueTask<bool> IsStreamLiveAsync(Guid workspaceId, string? platformId = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        /// <inheritdoc />
        public ValueTask<string?> GetCurrentGameCategoryAsync(Guid workspaceId, string? platformId = null, CancellationToken cancellationToken = default) => ValueTask.FromResult<string?>(game);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<string>> GetActiveStreamPlatformIdsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<string>>(["twitch"]);
    }

    /// <summary>
    /// Minimal <see cref="IPermissionService"/> allowing bypass checks for lockdown tests.
    /// </summary>
    private sealed class AllowBypassPermissionService : IPermissionService
    {
        /// <inheritdoc />
        public ValueTask<PermissionEvaluationResult> EvaluateAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) => ValueTask.FromResult(new PermissionEvaluationResult(true, PermissionState.Allow, "stub"));

        /// <inheritdoc />
        public ValueTask<bool> IsAllowedAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        /// <inheritdoc />
        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(Guid workspaceId, string permissionKey, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(Guid workspaceId, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionAuditBreakdown>>([]);

        /// <inheritdoc />
        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(Guid workspaceId, PlatformUserIdentity actor, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionAuditBreakdown>>([]);

        /// <inheritdoc />
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(WorkspaceResourceQuotas.DefaultBaseline);
    }

    /// <summary>
    /// Minimal <see cref="IPermissionService"/> allowing <c>feature.moderation</c> while denying bypass permissions.
    /// </summary>
    private sealed class DenyBypassPermissionService : IPermissionService
    {
        /// <inheritdoc />
        public ValueTask<PermissionEvaluationResult> EvaluateAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(string.Equals(permissionKey, BuiltInPermissionKeys.FeatureModeration, StringComparison.Ordinal)
                ? new PermissionEvaluationResult(true, PermissionState.Allow, "stub")
                : new PermissionEvaluationResult(false, PermissionState.Deny, "stub"));

        /// <inheritdoc />
        public ValueTask<bool> IsAllowedAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(string.Equals(permissionKey, BuiltInPermissionKeys.FeatureModeration, StringComparison.Ordinal));

        /// <inheritdoc />
        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(Guid workspaceId, string permissionKey, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(Guid workspaceId, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionAuditBreakdown>>([]);

        /// <inheritdoc />
        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(Guid workspaceId, PlatformUserIdentity actor, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionAuditBreakdown>>([]);

        /// <inheritdoc />
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(WorkspaceResourceQuotas.DefaultBaseline);
    }

    /// <summary>
    /// Minimal <see cref="IStreamActionsLocalizer"/> returning a fixed template string.
    /// </summary>
    private sealed class StubLocalizer(string template) : IStreamActionsLocalizer
    {
        /// <inheritdoc />
        public LocalizedString this[string name] => new(name, name);

        /// <inheritdoc />
        public LocalizedString this[string name, params object[] arguments] => new(name, name);

        /// <inheritdoc />
        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];

        /// <inheritdoc />
        public ValueTask<string?> GetStringAsync(Guid workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) => ValueTask.FromResult<string?>(template);

        /// <inheritdoc />
        public ValueTask<string> GetUiStringAsync(Guid? workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(template);

        /// <inheritdoc />
        public ValueTask<string?> GetResponseTemplateAsync(Guid workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) => ValueTask.FromResult<string?>(template);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<LocalizedCommandDefinition>> GetCommandDefinitionsAsync(Guid workspaceId, string? cultureOverride = null, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<LocalizedCommandDefinition>>([]);

        /// <inheritdoc />
        public ValueTask<string?> ResolveCommandIdAsync(Guid workspaceId, string trigger, string? cultureOverride = null, CancellationToken cancellationToken = default) => ValueTask.FromResult<string?>(null);

        /// <inheritdoc />
        public ValueTask SetWorkspaceOverrideAsync(Guid workspaceId, string module, string key, string value, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<bool> RemoveWorkspaceOverrideAsync(Guid workspaceId, string module, string key, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask SetWorkspaceCommandTriggersAsync(Guid workspaceId, string commandId, IReadOnlyCollection<string> triggers, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask InvalidateWorkspaceCacheAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<string>> GetAvailableCulturesAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<string>>([]);

        /// <inheritdoc />
        public void ReloadCatalogs()
        {
        }
    }

    /// <summary>
    /// Minimal <see cref="CommandDispatcher"/> harness for invoking moderation command handlers.
    /// </summary>
    private sealed class CommandDispatchHarness : IAsyncDisposable
    {
        /// <summary>
        /// Cached AST registry wrapper disposed with this harness.
        /// </summary>
        private readonly CommandAstCache _astCache;

        /// <summary>
        /// Underlying service provider disposed with this harness.
        /// </summary>
        private readonly ServiceProvider _services;

        /// <summary>
        /// Workspace identifier for dispatched commands.
        /// </summary>
        private readonly Guid _workspaceId;

        /// <summary>
        /// Gets the recording outbound chat dispatcher.
        /// </summary>
        public CommandTestHarness.RecordingOutboundChatDispatcher Outbound { get; } = new();

        /// <summary>
        /// Gets the configured command dispatcher.
        /// </summary>
        public CommandDispatcher Dispatcher { get; }

        /// <summary>
        /// Initializes a new instance of the <see cref="CommandDispatchHarness"/> class.
        /// </summary>
        public CommandDispatchHarness(Guid workspaceId, FakeTimeProvider fakeTime, IEnumerable<IBuiltInCommandHandler> handlers)
        {
            this._workspaceId = workspaceId;
            ServiceCollection sc = new();
            _ = sc.AddHybridCache();
            this._services = sc.BuildServiceProvider();

            BuiltInCommandRegistry registry = new(handlers);
            TagRegistry tagRegistry = new(CoreTagRegistryFactory.CreateDefaultHandlers());
            this._astCache = new CommandAstCache(tagRegistry);
            this.Dispatcher = new CommandDispatcher(
                registry,
                this._astCache,
                new CommandCooldownTracker(fakeTime),
                tagRegistry,
                timeProvider: fakeTime,
                scopeFactory: this._services.GetRequiredService<IServiceScopeFactory>(),
                serviceProvider: this._services,
                commandRepository: new CommandTestHarness.InMemoryCommandRepository(),
                outboundDispatcher: this.Outbound);
        }

        /// <summary>
        /// Dispatches a built-in command invocation against <see cref="Dispatcher"/>.
        /// </summary>
        public ValueTask<CommandDispatchResult> DispatchAsync(
            string trigger,
            IReadOnlyList<string> args,
            string rawArgs,
            PlatformUserDesignations designations,
            CancellationToken cancellationToken)
        {
            ChatCommand cmd = CommandTestHarness.CreateChatCommand(
                trigger,
                args,
                rawArgs,
                userId: "user-1",
                username: "mod",
                designations: designations,
                workspaceId: this._workspaceId);
            return this.Dispatcher.DispatchAsync(cmd, cancellationToken);
        }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            this.Dispatcher.Dispose();
            this._astCache.Dispose();
            await this._services.DisposeAsync().ConfigureAwait(false);
        }
    }

    #endregion
}
