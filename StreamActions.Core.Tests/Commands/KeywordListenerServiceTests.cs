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
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Core.Commands;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using System.Text.RegularExpressions;
using Xunit;

namespace StreamActions.Core.Tests.Commands;

/// <summary>
/// Unit tests for <see cref="KeywordListenerService"/> covering mention stripping, non-backtracking regex matching,
/// stream/game gating, permission/explicit-deny enforcement, cooldown tracking, and AST template evaluation.
/// </summary>
public sealed class KeywordListenerServiceTests
{
    #region DefaultMatchTimeout

    /// <summary>
    /// Verifies that <see cref="KeywordListenerService.DefaultMatchTimeout"/> uses a bounded finite timeout
    /// sufficient to prevent spurious <see cref="RegexMatchTimeoutException"/> failures under cold JIT and CPU contention.
    /// </summary>
    [Fact]
    [Trait("Member", "DefaultMatchTimeout")]
    public void DefaultMatchTimeoutIsBoundedAndFiveSeconds()
    {
        _ = KeywordListenerService.DefaultMatchTimeout.Should().Be(TimeSpan.FromSeconds(5));
        _ = KeywordListenerService.DefaultMatchTimeout.Should().BeGreaterThanOrEqualTo(TimeSpan.FromSeconds(2));
        _ = KeywordListenerService.DefaultMatchTimeout.Should().BeLessThanOrEqualTo(TimeSpan.FromSeconds(10));
    }

    #endregion

    #region TryValidateRegexPattern

    [Theory]
    [Trait("Member", "TryValidateRegexPattern")]
    [InlineData(@"\bdiscord\b", false, true)]
    [InlineData(@"^gg\s+wp$", true, true)]
    [InlineData(@"(a+)\1", false, false)]
    [InlineData("[unclosed", false, false)]
    [InlineData("   ", false, false)]
    public void TryValidateRegexPatternValidatesNonBacktrackingAndSyntax(string pattern, bool isCaseSensitive, bool expectedValid)
    {
        bool isValid = KeywordListenerService.TryValidateRegexPattern(pattern, isCaseSensitive, out string? errorMessage);

        _ = isValid.Should().Be(expectedValid);
        _ = expectedValid ? errorMessage.Should().BeNull() : errorMessage.Should().NotBeNullOrWhiteSpace();
    }

    #endregion

    #region EvaluateMessageAsync

    [Fact]
    [Trait("Member", "EvaluateMessageAsync")]
    public async Task EvaluateMessageAsyncWhenIgnoreUserMentionsEnabledOrDisabledFiltersMentionsAccordingly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using CommandTestHarness.DispatcherTestRig rig = CommandTestHarness.CreateRig();
        InMemoryKeywordRepository keywordRepo = new();
        using KeywordListenerService service = CreateService(rig, keywordRepo);

        _ = await keywordRepo.UpsertAsync(
            new WorkspaceKeyword
            {
                WorkspaceId = CommandTestHarness.DefaultWorkspaceId,
                Name = "MentionIgnored",
                Pattern = "discord",
                IgnoreUserMentions = true,
                RoutineJson = new CommandRoutine([new ChatSendActionStep("Join our Discord!")]).ToJson(),
                IsEnabled = true,
            },
            ct);

        ChatMessage mentionOnly = CreateChatMessage("@discord_mod hello there!");
        KeywordEvaluationResult skippedMention = await service.EvaluateMessageAsync(mentionOnly, cancellationToken: ct);
        _ = skippedMention.MatchedCount.Should().Be(0);
        _ = rig.OutboundDispatcher.Messages.Should().BeEmpty();

        ChatMessage actualKeyword = CreateChatMessage("@alice where is the discord link?");
        KeywordEvaluationResult matchedKeyword = await service.EvaluateMessageAsync(actualKeyword, cancellationToken: ct);
        _ = matchedKeyword.ExecutedCount.Should().Be(1);
        _ = rig.OutboundDispatcher.Messages.Should().ContainSingle(static m => m.Message == "Join our Discord!");

        keywordRepo.Clear();
        _ = await keywordRepo.UpsertAsync(
            new WorkspaceKeyword
            {
                WorkspaceId = CommandTestHarness.DefaultWorkspaceId,
                Name = "MentionIncluded",
                Pattern = "@discord_mod",
                IgnoreUserMentions = false,
                RoutineJson = new CommandRoutine([new ChatSendActionStep("Pinged!")]).ToJson(),
                IsEnabled = true,
            },
            ct);
        await rig.EventBus.PublishAsync(new CommandsInvalidatedEvent(CommandTestHarness.DefaultWorkspaceId), ct);

        KeywordEvaluationResult matchedWithMentions = KeywordEvaluationResult.Empty;
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (DateTimeOffset.UtcNow < deadline)
        {
            matchedWithMentions = await service.EvaluateMessageAsync(mentionOnly, cancellationToken: ct);
            if (matchedWithMentions.ExecutedCount == 1)
            {
                break;
            }

            await Task.Delay(10, ct);
        }

        _ = matchedWithMentions.ExecutedCount.Should().Be(1);
        _ = rig.OutboundDispatcher.Messages.Last().Message.Should().Be("Pinged!");
    }

    [Fact]
    [Trait("Member", "EvaluateMessageAsync")]
    public async Task EvaluateMessageAsyncEnforcesStreamStatusGameRestrictionPermissionsCooldownsAndTagEvaluation()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using CommandTestHarness.DispatcherTestRig rig = CommandTestHarness.CreateRig();
        InMemoryKeywordRepository keywordRepo = new();
        using KeywordListenerService service = CreateService(rig, keywordRepo);

        await rig.PermissionStore.SetGrantAsync(rig.ModeratorGroupId, "keyword.vip", PermissionState.Allow, ct);

        _ = await keywordRepo.UpsertAsync(
            new WorkspaceKeyword
            {
                WorkspaceId = CommandTestHarness.DefaultWorkspaceId,
                Name = "LootPick",
                Pattern = @"\b(loot|chest)\b",
                IsRegex = true,
                IsCaseSensitive = false,
                IgnoreUserMentions = true,
                StreamStatusRequirement = StreamStatusRequirement.OnlineOnly,
                GameRestriction = "Diablo IV",
                RequiredPermissionKey = "keyword.vip",
                GlobalCooldownSeconds = 10,
                UserCooldownSeconds = 25,
                RoutineJson = new CommandRoutine([new ChatSendActionStep("{sender} found {random_choice \"Gold\" \"Gems\"}!")]).ToJson(),
                IsEnabled = true,
            },
            ct);

        // Command messages are skipped by keyword listener.
        KeywordEvaluationResult commandSkipped = await service.EvaluateMessageAsync(CreateChatMessage("!loot"), cancellationToken: ct);
        _ = commandSkipped.MatchedCount.Should().Be(0);

        // Offline stream fails OnlineOnly requirement.
        KeywordEvaluationResult offlineResult = await service.EvaluateMessageAsync(CreateChatMessage("nice loot!"), cancellationToken: ct);
        _ = offlineResult.MatchedCount.Should().Be(1);
        _ = offlineResult.ExecutedCount.Should().Be(0);
        _ = offlineResult.Matches[0].SkipReason.Should().Contain("Stream status");

        // Online with wrong game fails GameRestriction.
        rig.StreamStatusProvider.SetPlatformStatus(CommandTestHarness.DefaultWorkspaceId, "twitch", isLive: true, gameCategory: "Just Chatting");
        KeywordEvaluationResult wrongGameResult = await service.EvaluateMessageAsync(CreateChatMessage("nice loot!"), cancellationToken: ct);
        _ = wrongGameResult.MatchedCount.Should().Be(1);
        _ = wrongGameResult.ExecutedCount.Should().Be(0);
        _ = wrongGameResult.Matches[0].SkipReason.Should().Contain("Game restriction");

        // Matching game, non-mod denied by RequiredPermissionKey.
        rig.StreamStatusProvider.SetPlatformStatus(CommandTestHarness.DefaultWorkspaceId, "twitch", isLive: true, gameCategory: "Diablo IV");
        KeywordEvaluationResult deniedResult = await service.EvaluateMessageAsync(CreateChatMessage("nice chest!"), cancellationToken: ct);
        _ = deniedResult.ExecutedCount.Should().Be(0);

        // Explicit ActionRunCommand Deny blocks even a moderator.
        rig.PermissionStore.UserOverrides.Add(new UserPermissionOverride
        {
            Id = Guid.NewGuid(),
            WorkspaceId = CommandTestHarness.DefaultWorkspaceId,
            PlatformId = "twitch",
            PlatformUserId = "mod-denied",
            PermissionKey = BuiltInPermissionKeys.ActionRunCommand,
            State = PermissionState.Deny,
        });
        await rig.EventBus.PublishAsync(new PermissionsInvalidatedEvent(CommandTestHarness.DefaultWorkspaceId), ct);

        DateTimeOffset permDeadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (DateTimeOffset.UtcNow < permDeadline)
        {
            PermissionEvaluationResult eval = await rig.PermissionService.EvaluateAsync(
                CommandTestHarness.DefaultWorkspaceId,
                new PlatformUserIdentity("twitch", "mod-denied", "moddenied", PlatformUserDesignations.Moderator),
                BuiltInPermissionKeys.ActionRunCommand,
                ct);
            if (eval.EffectiveState == PermissionState.Deny)
            {
                break;
            }

            await Task.Delay(10, ct);
        }

        KeywordEvaluationResult explicitDenyResult = await service.EvaluateMessageAsync(
            CreateChatMessage("nice chest!", userId: "mod-denied", username: "moddenied", displayName: "ModDenied", designations: PlatformUserDesignations.Moderator),
            cancellationToken: ct);
        _ = explicitDenyResult.ExecutedCount.Should().Be(0);
        _ = explicitDenyResult.Matches[0].SkipReason.Should().Contain("explicitly denied");

        // Permitted moderator succeeds and evaluates {random_choice}.
        KeywordEvaluationResult executedResult = await service.EvaluateMessageAsync(
            CreateChatMessage("found a CHEST!", userId: "mod-1", username: "mod1", displayName: "ModOne", designations: PlatformUserDesignations.Moderator),
            cancellationToken: ct);
        _ = executedResult.ExecutedCount.Should().Be(1);
        _ = rig.OutboundDispatcher.Messages.Should().ContainSingle();
        _ = rig.OutboundDispatcher.Messages[0].Message.Should().MatchRegex(@"^ModOne found (Gold|Gems)!$");

        // Global cooldown blocks second mod at +5s, then passes at +11s while user cooldown still blocks mod-1 until +25s.
        rig.TimeProvider.Advance(TimeSpan.FromSeconds(5));
        KeywordEvaluationResult globalCooldown = await service.EvaluateMessageAsync(
            CreateChatMessage("loot!", userId: "mod-2", username: "mod2", displayName: "ModTwo", designations: PlatformUserDesignations.Moderator),
            cancellationToken: ct);
        _ = globalCooldown.ExecutedCount.Should().Be(0);
        _ = globalCooldown.Matches[0].SkipReason.Should().Contain("Cooldown");

        rig.TimeProvider.Advance(TimeSpan.FromSeconds(6));
        KeywordEvaluationResult userCooldown = await service.EvaluateMessageAsync(
            CreateChatMessage("loot!", userId: "mod-1", username: "mod1", displayName: "ModOne", designations: PlatformUserDesignations.Moderator),
            cancellationToken: ct);
        _ = userCooldown.ExecutedCount.Should().Be(0);

        KeywordEvaluationResult secondModAllowed = await service.EvaluateMessageAsync(
            CreateChatMessage("loot!", userId: "mod-2", username: "mod2", displayName: "ModTwo", designations: PlatformUserDesignations.Moderator),
            cancellationToken: ct);
        _ = secondModAllowed.ExecutedCount.Should().Be(1);
    }

    [Fact]
    [Trait("Member", "EvaluateMessageAsync")]
    public async Task EvaluateMessageAsyncWhenRoutineCancelsRestoresCooldown()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using CommandTestHarness.DispatcherTestRig rig = CommandTestHarness.CreateRig();
        InMemoryKeywordRepository keywordRepo = new();
        using KeywordListenerService service = CreateService(rig, keywordRepo);

        _ = await keywordRepo.UpsertAsync(
            new WorkspaceKeyword
            {
                WorkspaceId = CommandTestHarness.DefaultWorkspaceId,
                Name = "CancelTest",
                Pattern = "trigger",
                GlobalCooldownSeconds = 60,
                RoutineJson = new CommandRoutine([new ChatSendActionStep("{cancel}")]).ToJson(),
                IsEnabled = true,
            },
            ct);

        KeywordEvaluationResult first = await service.EvaluateMessageAsync(CreateChatMessage("trigger once"), cancellationToken: ct);
        _ = first.ExecutedCount.Should().Be(0);
        _ = first.Matches[0].SkipReason.Should().Contain("canceled");

        // Update routine without advancing time; cooldown must have been restored.
        keywordRepo.Clear();
        _ = await keywordRepo.UpsertAsync(
            new WorkspaceKeyword
            {
                WorkspaceId = CommandTestHarness.DefaultWorkspaceId,
                Name = "CancelTest",
                Pattern = "trigger",
                GlobalCooldownSeconds = 60,
                RoutineJson = new CommandRoutine([new ChatSendActionStep("Recovered!")]).ToJson(),
                IsEnabled = true,
            },
            ct);
        await rig.EventBus.PublishAsync(new CommandsInvalidatedEvent(CommandTestHarness.DefaultWorkspaceId), ct);

        KeywordEvaluationResult second = KeywordEvaluationResult.Empty;
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (DateTimeOffset.UtcNow < deadline)
        {
            second = await service.EvaluateMessageAsync(CreateChatMessage("trigger again"), cancellationToken: ct);
            if (second.ExecutedCount == 1)
            {
                break;
            }

            await Task.Delay(10, ct);
        }

        _ = second.ExecutedCount.Should().Be(1);
        _ = rig.OutboundDispatcher.Messages.Should().ContainSingle(static m => m.Message == "Recovered!");
    }

    #endregion

    /// <summary>
    /// Creates a <see cref="KeywordListenerService"/> wired to <paramref name="rig"/> and <paramref name="keywordRepo"/>.
    /// </summary>
    private static KeywordListenerService CreateService(
        CommandTestHarness.DispatcherTestRig rig,
        IKeywordRepository keywordRepo) =>
        new(
            rig.CooldownTracker,
            rig.TagRegistry,
            rig.PermissionService,
            keywordRepo,
            rig.StreamStatusProvider,
            rig.OutboundDispatcher,
            serviceProvider: null,
            rig.EventBus,
            rig.CounterStore,
            rig.LoyaltyStore,
            rig.KeyValueStore,
            rig.Localizer,
            timeProvider: rig.TimeProvider,
            logger: NullLogger<KeywordListenerService>.Instance);

    /// <summary>
    /// Creates an inbound <see cref="ChatMessage"/> for keyword evaluation tests.
    /// </summary>
    private static ChatMessage CreateChatMessage(
        string rawText,
        string userId = "viewer-1",
        string username = "alice",
        string displayName = "Alice",
        PlatformUserDesignations designations = PlatformUserDesignations.None) =>
        new(
            CommandTestHarness.DefaultWorkspaceId,
            "twitch",
            Guid.NewGuid().ToString("N"),
            new ChatUser("twitch", userId, username, displayName, designations),
            new ChatChannel(CommandTestHarness.DefaultWorkspaceId, "twitch", "chan-1", "streamer"),
            rawText,
            DateTimeOffset.UnixEpoch);

    /// <summary>
    /// In-memory <see cref="IKeywordRepository"/> test double.
    /// </summary>
    private sealed class InMemoryKeywordRepository : IKeywordRepository
    {
        /// <summary>
        /// Stored keywords keyed by identifier.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceKeyword> _keywords = [];

        /// <summary>
        /// Clears all stored keywords.
        /// </summary>
        public void Clear() => this._keywords.Clear();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceKeyword>> GetKeywordsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceKeyword>>([.. this._keywords.Values
                .Where(k => k.WorkspaceId == workspaceId)
                .OrderBy(static k => k.Name, StringComparer.OrdinalIgnoreCase)]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceKeyword?> GetByIdAsync(Guid workspaceId, Guid keywordId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._keywords.TryGetValue(keywordId, out WorkspaceKeyword? kw) && kw.WorkspaceId == workspaceId
                ? kw
                : null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceKeyword> UpsertAsync(WorkspaceKeyword keyword, CancellationToken cancellationToken = default)
        {
            if (keyword.Id == Guid.Empty)
            {
                keyword.Id = Guid.CreateVersion7();
            }

            this._keywords[keyword.Id] = keyword;
            return ValueTask.FromResult(keyword);
        }

        /// <inheritdoc/>
        public ValueTask DeleteAsync(Guid workspaceId, Guid keywordId, CancellationToken cancellationToken = default)
        {
            if (this._keywords.TryGetValue(keywordId, out WorkspaceKeyword? existing) && existing.WorkspaceId == workspaceId)
            {
                _ = this._keywords.Remove(keywordId);
            }

            return ValueTask.CompletedTask;
        }
    }
}
