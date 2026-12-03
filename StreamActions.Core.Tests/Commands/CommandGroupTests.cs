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
using Xunit;

namespace StreamActions.Core.Tests.Commands;

/// <summary>
/// Unit tests for command group gating, inherited defaults, cache invalidation, and <see cref="GroupCmdCommandHandler"/>.
/// </summary>
public sealed class CommandGroupTests
{
    #region DispatchAsync

    [Fact]
    [Trait("Member", "DispatchAsync")]
    public async Task DispatchAsyncWhenGroupDisabledOrGameMismatchRejectsAndAllowsWhenGameMatches()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        InMemoryCommandGroupRepository groupRepo = new();
        await using CommandTestHarness.DispatcherTestRig rig = CommandTestHarness.CreateRig();
        using CommandDispatcher dispatcher = CreateDispatcherWithGroups(rig, groupRepo);

        Guid groupId = Guid.CreateVersion7();
        WorkspaceCommandGroup group = new()
        {
            Id = groupId,
            WorkspaceId = CommandTestHarness.DefaultWorkspaceId,
            Name = "Minecraft",
            GameRestriction = "Minecraft",
            IsEnabled = false,
        };
        _ = await groupRepo.UpsertAsync(group, ct);

        await rig.CommandRepository.UpsertAsync(
            CreateSayCommand(CommandTestHarness.DefaultWorkspaceId, "!seed", "Seed 123", groupId),
            ct);

        CommandDispatchResult disabledResult = await dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("seed"),
            ct);
        _ = disabledResult.Executed.Should().BeFalse();
        _ = disabledResult.Status.Should().Be(CommandDispatchStatus.Disabled);

        group.IsEnabled = true;
        _ = await groupRepo.UpsertAsync(group, ct);
        await rig.EventBus.PublishAsync(new CommandsInvalidatedEvent(CommandTestHarness.DefaultWorkspaceId), ct);

        rig.StreamStatusProvider.SetPlatformStatus(CommandTestHarness.DefaultWorkspaceId, "twitch", isLive: true, gameCategory: "Just Chatting");
        CommandDispatchResult wrongGameResult = CommandDispatchResult.NotFound();
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (DateTimeOffset.UtcNow < deadline)
        {
            wrongGameResult = await dispatcher.DispatchAsync(
                CommandTestHarness.CreateChatCommand("seed"),
                ct);
            if (wrongGameResult.FailureReason?.Contains("inactive for the current game", StringComparison.OrdinalIgnoreCase) == true)
            {
                break;
            }

            await Task.Delay(10, ct);
        }

        _ = wrongGameResult.Executed.Should().BeFalse();
        _ = wrongGameResult.Status.Should().Be(CommandDispatchStatus.Disabled);
        _ = wrongGameResult.FailureReason.Should().Contain("inactive for the current game");

        rig.StreamStatusProvider.SetPlatformStatus(CommandTestHarness.DefaultWorkspaceId, "twitch", isLive: true, gameCategory: "minecraft");
        CommandDispatchResult matchingGameResult = await dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("seed"),
            ct);
        _ = matchingGameResult.Executed.Should().BeTrue();
        _ = rig.OutboundDispatcher.Messages.Should().ContainSingle(static m => m.Message == "Seed 123");
    }

    [Fact]
    [Trait("Member", "DispatchAsync")]
    public async Task DispatchAsyncWhenCommandOmitsSettingsInheritsGroupPermissionCooldownsAndCostAndAllowsExplicitOverrides()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        InMemoryCommandGroupRepository groupRepo = new();
        await using CommandTestHarness.DispatcherTestRig rig = CommandTestHarness.CreateRig();
        using CommandDispatcher dispatcher = CreateDispatcherWithGroups(rig, groupRepo);

        await rig.PermissionStore.SetGrantAsync(rig.ModeratorGroupId, "group.modonly", PermissionState.Allow, ct);
        rig.LoyaltyStore.SetPoints(CommandTestHarness.DefaultWorkspaceId, "twitch", "mod-1", 100);
        rig.LoyaltyStore.SetPoints(CommandTestHarness.DefaultWorkspaceId, "twitch", "mod-2", 10);

        Guid groupId = Guid.CreateVersion7();
        _ = await groupRepo.UpsertAsync(
            new WorkspaceCommandGroup
            {
                Id = groupId,
                WorkspaceId = CommandTestHarness.DefaultWorkspaceId,
                Name = "ModTools",
                DefaultPermissionKey = "group.modonly",
                DefaultGlobalCooldownSeconds = 10,
                DefaultUserCooldownSeconds = 30,
                DefaultCostPoints = 25,
                IsEnabled = true,
            },
            ct);

        await rig.CommandRepository.UpsertAsync(
            CreateSayCommand(CommandTestHarness.DefaultWorkspaceId, "!inherited", "Inherited ok", groupId),
            ct);

        CustomCommand overriddenCmd = CreateSayCommand(CommandTestHarness.DefaultWorkspaceId, "!overridden", "Overridden ok", groupId);
        overriddenCmd.GlobalCooldownSeconds = 2;
        overriddenCmd.UserCooldownSeconds = 4;
        overriddenCmd.CostPoints = 5;
        await rig.CommandRepository.UpsertAsync(overriddenCmd, ct);

        await rig.PermissionStore.SetGrantAsync(rig.EveryoneGroupId, "command.overridden", PermissionState.Allow, ct);
        rig.LoyaltyStore.SetPoints(CommandTestHarness.DefaultWorkspaceId, "twitch", "viewer-1", 10);

        // Non-mod denied by inherited group DefaultPermissionKey.
        CommandDispatchResult viewerDenied = await dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("inherited", userId: "viewer-1"),
            ct);
        _ = viewerDenied.Executed.Should().BeFalse();
        _ = viewerDenied.Status.Should().Be(CommandDispatchStatus.PermissionDenied);

        // Mod with insufficient points rejected by inherited DefaultCostPoints.
        CommandDispatchResult modInsufficient = await dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("inherited", userId: "mod-2", username: "mod2", displayName: "Mod2", designations: PlatformUserDesignations.Moderator),
            ct);
        _ = modInsufficient.Executed.Should().BeFalse();
        _ = modInsufficient.Status.Should().Be(CommandDispatchStatus.InsufficientPoints);

        // Mod with sufficient points succeeds and spends 25 inherited cost points.
        CommandDispatchResult modAllowed = await dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("inherited", userId: "mod-1", username: "mod1", displayName: "Mod1", designations: PlatformUserDesignations.Moderator),
            ct);
        _ = modAllowed.Executed.Should().BeTrue();
        _ = rig.LoyaltyStore.GetPoints(CommandTestHarness.DefaultWorkspaceId, "twitch", "mod-1").Should().Be(75);

        // Inherited global cooldown (10s) blocks another mod after 5s, then allows after 10s; user cooldown (30s) still blocks mod-1 at 11s.
        rig.TimeProvider.Advance(TimeSpan.FromSeconds(5));
        CommandDispatchResult globalCooldownHit = await dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("inherited", userId: "mod-2", username: "mod2", displayName: "Mod2", designations: PlatformUserDesignations.Moderator),
            ct);
        _ = globalCooldownHit.Status.Should().Be(CommandDispatchStatus.OnGlobalCooldown);

        rig.TimeProvider.Advance(TimeSpan.FromSeconds(6));
        CommandDispatchResult userCooldownHit = await dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("inherited", userId: "mod-1", username: "mod1", displayName: "Mod1", designations: PlatformUserDesignations.Moderator),
            ct);
        _ = userCooldownHit.Status.Should().Be(CommandDispatchStatus.OnUserCooldown);

        // Command-level explicit overrides supersede group defaults.
        CommandDispatchResult overriddenOk = await dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("overridden", userId: "viewer-1"),
            ct);
        _ = overriddenOk.Executed.Should().BeTrue();
        _ = rig.LoyaltyStore.GetPoints(CommandTestHarness.DefaultWorkspaceId, "twitch", "viewer-1").Should().Be(5);

        rig.TimeProvider.Advance(TimeSpan.FromSeconds(5));
        CommandDispatchResult overriddenAgain = await dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("overridden", userId: "viewer-1"),
            ct);
        _ = overriddenAgain.Executed.Should().BeTrue();
    }

    #endregion

    #region ExecuteAsync

    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task GroupCmdCommandHandlerWhenInvokedViaBotOrTopLevelListsGroupCommandsAndStatusNotes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        InMemoryCommandGroupRepository groupRepo = new();
        await using CommandTestHarness.DispatcherTestRig rig = CommandTestHarness.CreateRig();
        GroupCmdCommandHandler handler = new(groupRepo, rig.CommandRepository, rig.StreamStatusProvider, rig.Localizer);
        rig.BuiltInRegistry.Register(handler);

        Guid rpgGroupId = Guid.CreateVersion7();
        Guid disabledGroupId = Guid.CreateVersion7();
        _ = await groupRepo.UpsertAsync(
            new WorkspaceCommandGroup
            {
                Id = rpgGroupId,
                WorkspaceId = CommandTestHarness.DefaultWorkspaceId,
                Name = "RPG",
                GameRestriction = "Elden Ring",
                IsEnabled = true,
            },
            ct);
        _ = await groupRepo.UpsertAsync(
            new WorkspaceCommandGroup
            {
                Id = disabledGroupId,
                WorkspaceId = CommandTestHarness.DefaultWorkspaceId,
                Name = "Retired",
                IsEnabled = false,
            },
            ct);

        await rig.CommandRepository.UpsertAsync(CreateSayCommand(CommandTestHarness.DefaultWorkspaceId, "!attack", "Slash!", rpgGroupId), ct);
        await rig.CommandRepository.UpsertAsync(CreateSayCommand(CommandTestHarness.DefaultWorkspaceId, "!heal", "Heal!", rpgGroupId), ct);
        CustomCommand disabledMember = CreateSayCommand(CommandTestHarness.DefaultWorkspaceId, "!secret", "Hidden", rpgGroupId);
        disabledMember.IsEnabled = false;
        await rig.CommandRepository.UpsertAsync(disabledMember, ct);

        // Missing args -> usage reply.
        _ = await rig.Dispatcher.DispatchAsync(CommandTestHarness.CreateChatCommand("bot", ["groupcmd"], "groupcmd"), ct);
        _ = rig.OutboundDispatcher.Messages.Last().Message.Should().Contain("usage: !bot groupcmd <group>");

        // Inactive game restriction -> lists enabled member commands with status note.
        rig.StreamStatusProvider.SetPlatformStatus(CommandTestHarness.DefaultWorkspaceId, "twitch", isLive: true, gameCategory: "Just Chatting");
        _ = await rig.Dispatcher.DispatchAsync(CommandTestHarness.CreateChatCommand("groupcmd", ["rpg"], "rpg"), ct);
        _ = rig.OutboundDispatcher.Messages.Last().Message.Should().Contain("!attack, !heal")
            .And.Contain("inactive for current game; requires 'Elden Ring'");

        // Matching game restriction -> lists enabled commands without inactive warning.
        rig.StreamStatusProvider.SetPlatformStatus(CommandTestHarness.DefaultWorkspaceId, "twitch", isLive: true, gameCategory: "Elden Ring");
        _ = await rig.Dispatcher.DispatchAsync(CommandTestHarness.CreateChatCommand("bot", ["groupcmd", "RPG"], "groupcmd RPG"), ct);
        _ = rig.OutboundDispatcher.Messages.Last().Message.Should().Be("Alice, commands in 'RPG': !attack, !heal");

        // Disabled empty group -> reports disabled status and no enabled commands.
        _ = await rig.Dispatcher.DispatchAsync(CommandTestHarness.CreateChatCommand("groupcmd", ["Retired"], "Retired"), ct);
        _ = rig.OutboundDispatcher.Messages.Last().Message.Should().Contain("(disabled)")
            .And.Contain("no enabled commands");

        // Unknown group -> not found message.
        _ = await rig.Dispatcher.DispatchAsync(CommandTestHarness.CreateChatCommand("groupcmd", ["Missing"], "Missing"), ct);
        _ = rig.OutboundDispatcher.Messages.Last().Message.Should().Contain("Missing").And.Contain("not found");
    }

    #endregion

    /// <summary>
    /// Builds a <see cref="CommandDispatcher"/> wired to <paramref name="groupRepo"/> and <paramref name="rig"/>.
    /// </summary>
    /// <param name="rig">The base dispatcher test rig.</param>
    /// <param name="groupRepo">The command group repository.</param>
    /// <returns>A configured <see cref="CommandDispatcher"/>.</returns>
    private static CommandDispatcher CreateDispatcherWithGroups(
        CommandTestHarness.DispatcherTestRig rig,
        ICommandGroupRepository groupRepo) =>
        new(
            rig.BuiltInRegistry,
            rig.AstCache,
            rig.CooldownTracker,
            rig.TagRegistry,
            rig.PermissionService,
            rig.TimeProvider,
            NullLogger<CommandDispatcher>.Instance,
            rig.CommandRepository,
            rig.CounterStore,
            rig.LoyaltyStore,
            rig.WorkspaceStore,
            rig.KeyValueStore,
            rig.StreamStatusProvider,
            rig.OutboundDispatcher,
            rig.Localizer,
            commandGroupRepository: groupRepo,
            eventBus: rig.EventBus);

    /// <summary>
    /// Creates an enabled chat-reply <see cref="CustomCommand"/> optionally assigned to <paramref name="groupId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="trigger">The command trigger.</param>
    /// <param name="message">The chat message text.</param>
    /// <param name="groupId">Optional command group identifier.</param>
    /// <returns>A populated <see cref="CustomCommand"/>.</returns>
    private static CustomCommand CreateSayCommand(Guid workspaceId, string trigger, string message, Guid? groupId = null) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            CommandGroupId = groupId,
            Trigger = trigger,
            AliasesJson = "[]",
            RoutineJson = new CommandRoutine([new ChatSendActionStep(message)]).ToJson(),
            IsEnabled = true,
        };

    /// <summary>
    /// In-memory <see cref="ICommandGroupRepository"/> test double.
    /// </summary>
    private sealed class InMemoryCommandGroupRepository : ICommandGroupRepository
    {
        /// <summary>
        /// Stored groups keyed by group identifier.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceCommandGroup> _groups = [];

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceCommandGroup>> GetGroupsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceCommandGroup>>([.. this._groups.Values
                .Where(g => g.WorkspaceId == workspaceId)
                .OrderBy(static g => g.SortOrder)
                .ThenBy(static g => g.Name, StringComparer.OrdinalIgnoreCase)]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceCommandGroup?> GetByIdAsync(Guid workspaceId, Guid groupId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._groups.TryGetValue(groupId, out WorkspaceCommandGroup? group) && group.WorkspaceId == workspaceId
                ? group
                : null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceCommandGroup> UpsertAsync(WorkspaceCommandGroup group, CancellationToken cancellationToken = default)
        {
            if (group.Id == Guid.Empty)
            {
                group.Id = Guid.CreateVersion7();
            }

            this._groups[group.Id] = group;
            return ValueTask.FromResult(group);
        }

        /// <inheritdoc/>
        public ValueTask DeleteAsync(Guid workspaceId, Guid groupId, CancellationToken cancellationToken = default)
        {
            if (this._groups.TryGetValue(groupId, out WorkspaceCommandGroup? existing) && existing.WorkspaceId == workspaceId)
            {
                _ = this._groups.Remove(groupId);
            }

            return ValueTask.CompletedTask;
        }
    }
}
