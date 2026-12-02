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
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Commands;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Events;
using StreamActions.Core.Messaging;
using StreamActions.Core.Moderation;
using StreamActions.Core.Plugins;
using StreamActions.Core.Tests.Commands;
using Xunit;

namespace StreamActions.Core.Tests.Moderation;

/// <summary>
/// Unit tests for built-in moderation commands (<c>!bot permit</c>, <c>!bot filter test</c>, <c>!bot forgive</c>, <c>!bot lockdown</c>), <see cref="ModerationPlugin"/>, and DI registration.
/// </summary>
public sealed class ModerationCommandsTests
{
    #region ModerationPlugin

    /// <summary>
    /// Verifies that <see cref="ModerationPlugin"/> exposes expected metadata and registers all four built-in moderation command handlers.
    /// </summary>
    [Fact]
    [Trait("Member", "ModerationPlugin")]
    public async Task ModerationPluginInitializeAsyncRegistersAllFourModerationHandlers()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        CommandHarness harness = new();
        await using (harness.ConfigureAwait(false))
        {
            ModerationPlugin plugin = new(
                harness.PermitHandler,
                harness.FilterHandler,
                harness.ForgiveHandler,
                harness.LockdownHandler);

            BuiltInCommandRegistry freshRegistry = new();
            ServiceCollection sc = new();
            _ = sc.AddSingleton<IBuiltInCommandRegistry>(freshRegistry);
            _ = sc.AddSingleton(harness.PermitHandler);
            _ = sc.AddSingleton(harness.FilterHandler);
            _ = sc.AddSingleton(harness.ForgiveHandler);
            _ = sc.AddSingleton(harness.LockdownHandler);
            ServiceProvider provider = sc.BuildServiceProvider();
            await using (provider.ConfigureAwait(false))
            using (InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance))
            {
                PluginManager pluginManager = new([plugin], provider, eventBus, NullLoggerFactory.Instance);
                await pluginManager.InitializeAllAsync(ct);

                _ = plugin.Id.Should().Be("core.moderation");
                _ = freshRegistry.ResolveByCommandId("bot.permit").Should().NotBeNull();
                _ = freshRegistry.ResolveByCommandId("bot.filter").Should().NotBeNull();
                _ = freshRegistry.ResolveByCommandId("bot.forgive").Should().NotBeNull();
                _ = freshRegistry.ResolveByCommandId("bot.lockdown").Should().NotBeNull();

                await pluginManager.ShutdownAllAsync(ct);
            }
        }
    }

    #endregion

    #region PermitCommandHandler

    /// <summary>
    /// Verifies that <c>!bot permit</c> and <c>!permit</c> grant temporary permits for moderators and honor custom command overrides when <c>AllowCustomOverride</c> is enabled.
    /// </summary>
    [Fact]
    [Trait("Member", "PermitCommandHandler")]
    public async Task PermitCommandGrantsPermitAndSupportsTopLevelAndCustomOverride()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        CommandHarness harness = new();
        await using (harness.ConfigureAwait(false))
        {
            ChatCommand subCmd = CommandTestHarness.CreateChatCommand(
                "bot",
                ["permit", "@alice", "120", "2"],
                "permit @alice 120 2",
                userId: "mod-1",
                username: "mod",
                designations: PlatformUserDesignations.Moderator,
                workspaceId: CommandHarness.WorkspaceId);

            CommandDispatchResult subResult = await harness.Dispatcher.DispatchAsync(subCmd, ct);

            _ = subResult.Executed.Should().BeTrue();
            _ = subResult.Trigger.Should().Be("permit");
            IReadOnlyList<ModerationPermit> permits = await harness.PermitService.GetActivePermitsAsync(CommandHarness.WorkspaceId, "twitch", "alice", ct);
            _ = permits.Should().ContainSingle();
            _ = permits[0].RemainingUses.Should().Be(2);
            _ = harness.Outbound.Messages.Should().ContainSingle(static m => m.Message.Contains("alice", StringComparison.OrdinalIgnoreCase));

            // Top-level !permit works by default
            ChatCommand topLevel = CommandTestHarness.CreateChatCommand(
                "permit",
                ["bob"],
                "bob",
                userId: "mod-1",
                username: "mod",
                designations: PlatformUserDesignations.Moderator,
                workspaceId: CommandHarness.WorkspaceId);

            CommandDispatchResult topResult = await harness.Dispatcher.DispatchAsync(topLevel, ct);
            _ = topResult.Executed.Should().BeTrue();
            _ = topResult.Trigger.Should().Be("permit");

            // Custom command with trigger "permit" overrides top-level !permit
            await harness.CommandRepo.UpsertAsync(new CustomCommand
            {
                Id = Guid.NewGuid(),
                WorkspaceId = CommandHarness.WorkspaceId,
                Trigger = "permit",
                RoutineJson = CommandRoutine.FromPlainText("Custom permit reply for {1}").ToJson(),
                IsEnabled = true,
            }, ct);

            CommandDispatchResult overrideResult = await harness.Dispatcher.DispatchAsync(topLevel, ct);
            _ = overrideResult.Executed.Should().BeTrue();
            _ = overrideResult.Trigger.Should().Be("permit");
            _ = harness.Outbound.Messages.Last().Message.Should().Be("Custom permit reply for bob");
        }
    }

    #endregion

    #region FilterCommandHandler

    /// <summary>
    /// Verifies that <c>!bot filter test</c> and <c>!filter test</c> run dry-run simulations via <see cref="IModerationService.SimulateAsync"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "FilterCommandHandler")]
    public async Task FilterCommandTestSubcommandSimulatesWithoutMutating()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        CommandHarness harness = new();
        await using (harness.ConfigureAwait(false))
        {
            _ = await harness.ModerationStore.UpsertFilterRuleAsync(new ModerationFilterRule
            {
                Id = Guid.NewGuid(),
                WorkspaceId = CommandHarness.WorkspaceId,
                Name = "No Spam",
                Category = ModerationFilterCategory.BannedPhrases,
                RuleType = ModerationFilterRuleType.Phrase,
                Pattern = "buy followers",
            }, ct);

            ChatCommand cleanCmd = CommandTestHarness.CreateChatCommand(
                "filter",
                ["test", "hello", "chat"],
                "test hello chat",
                userId: "mod-1",
                username: "mod",
                designations: PlatformUserDesignations.Moderator,
                workspaceId: CommandHarness.WorkspaceId);

            ChatCommand hitCmd = CommandTestHarness.CreateChatCommand(
                "bot",
                ["filter", "test", "free", "buy", "followers"],
                "filter test free buy followers",
                userId: "mod-1",
                username: "mod",
                designations: PlatformUserDesignations.Moderator,
                workspaceId: CommandHarness.WorkspaceId);

            _ = (await harness.Dispatcher.DispatchAsync(cleanCmd, ct)).Executed.Should().BeTrue();
            _ = (await harness.Dispatcher.DispatchAsync(hitCmd, ct)).Executed.Should().BeTrue();

            _ = harness.Outbound.Messages.Should().HaveCount(2);
            _ = harness.Outbound.Messages[0].Message.Should().Contain("passed");
            _ = harness.Outbound.Messages[1].Message.Should().Contain("BannedPhrases");
        }
    }

    /// <summary>
    /// Verifies that <c>!bot filter linkmode</c> and <c>!filter linkmode &lt;basic|moderate|strict&gt;</c> inspect and update workspace <see cref="LinkFilterMode"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "FilterCommandHandler")]
    public async Task FilterCommandLinkModeSubcommandInspectsAndUpdatesMode()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        CommandHarness harness = new();
        await using (harness.ConfigureAwait(false))
        {
            ChatCommand inspectCmd = CommandTestHarness.CreateChatCommand(
                "bot",
                ["filter", "linkmode"],
                "filter linkmode",
                userId: "mod-1",
                username: "mod",
                designations: PlatformUserDesignations.Moderator,
                workspaceId: CommandHarness.WorkspaceId);

            _ = (await harness.Dispatcher.DispatchAsync(inspectCmd, ct)).Executed.Should().BeTrue();
            _ = harness.Outbound.Messages.Last().Message.Should().Contain("Strict");

            ChatCommand setBasicCmd = CommandTestHarness.CreateChatCommand(
                "filter",
                ["linkmode", "basic"],
                "linkmode basic",
                userId: "mod-1",
                username: "mod",
                designations: PlatformUserDesignations.Moderator,
                workspaceId: CommandHarness.WorkspaceId);

            _ = (await harness.Dispatcher.DispatchAsync(setBasicCmd, ct)).Executed.Should().BeTrue();
            _ = harness.Outbound.Messages.Last().Message.Should().Contain("Basic");

            WorkspaceModerationSettings? updated = await harness.ModerationStore.GetSettingsAsync(CommandHarness.WorkspaceId, ct);
            _ = updated.Should().NotBeNull();
            _ = updated.LinkFilterMode.Should().Be(LinkFilterMode.Basic);

            ChatCommand testCmd = CommandTestHarness.CreateChatCommand(
                "filter",
                ["test", "foo.notatld"],
                "test foo.notatld",
                userId: "mod-1",
                username: "mod",
                designations: PlatformUserDesignations.Moderator,
                workspaceId: CommandHarness.WorkspaceId);

            _ = (await harness.Dispatcher.DispatchAsync(testCmd, ct)).Executed.Should().BeTrue();
            _ = harness.Outbound.Messages.Last().Message.Should().Contain("Links");
        }
    }

    #endregion

    #region ForgiveCommandHandler

    /// <summary>
    /// Verifies that <c>!bot forgive</c> clears accumulated strikes for a target user and reports when none are found.
    /// </summary>
    [Fact]
    [Trait("Member", "ForgiveCommandHandler")]
    public async Task ForgiveCommandClearsUserStrikesAndHandlesMissingRecords()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        CommandHarness harness = new();
        await using (harness.ConfigureAwait(false))
        {
            _ = await harness.ModerationStore.UpsertUserRecordAsync(new UserModerationRecord
            {
                Id = Guid.NewGuid(),
                WorkspaceId = CommandHarness.WorkspaceId,
                PlatformId = "twitch",
                PlatformUserId = "uid-77",
                Username = "troublemaker",
                FilterCategory = ModerationFilterCategory.Links,
                StrikeCount = 3,
            }, ct);

            ChatCommand forgiveCmd = CommandTestHarness.CreateChatCommand(
                "bot",
                ["forgive", "@troublemaker"],
                "forgive @troublemaker",
                userId: "mod-1",
                username: "mod",
                designations: PlatformUserDesignations.Moderator,
                workspaceId: CommandHarness.WorkspaceId);

            CommandDispatchResult result = await harness.Dispatcher.DispatchAsync(forgiveCmd, ct);

            _ = result.Executed.Should().BeTrue();
            _ = result.Trigger.Should().Be("forgive");

            UserModerationRecord? record = await harness.ModerationStore.GetUserRecordAsync(
                CommandHarness.WorkspaceId,
                "twitch",
                "uid-77",
                ModerationFilterCategory.Links,
                ct);
            _ = record!.StrikeCount.Should().Be(0);
            _ = harness.Outbound.Messages.Last().Message.Should().Contain("cleared 1");

            // Second forgive reports none found
            _ = await harness.Dispatcher.DispatchAsync(forgiveCmd, ct);
            _ = harness.Outbound.Messages.Last().Message.Should().Contain("no moderation strike records");
        }
    }

    #endregion

    #region LockdownCommandHandler

    /// <summary>
    /// Verifies that <c>!bot lockdown on|status|off</c> updates workspace lockdown state and denies non-moderators.
    /// </summary>
    [Fact]
    [Trait("Member", "LockdownCommandHandler")]
    public async Task LockdownCommandOnStatusOffAndPermissionDenialBehavesAsExpected()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        CommandHarness harness = new();
        await using (harness.ConfigureAwait(false))
        {
            ChatCommand deniedCmd = CommandTestHarness.CreateChatCommand(
                "lockdown",
                ["on"],
                "on",
                userId: "viewer-1",
                username: "viewer",
                designations: PlatformUserDesignations.None,
                workspaceId: CommandHarness.WorkspaceId);

            CommandDispatchResult denied = await harness.Dispatcher.DispatchAsync(deniedCmd, ct);
            _ = denied.Executed.Should().BeFalse();
            _ = denied.Status.Should().Be(CommandDispatchStatus.PermissionDenied);

            ChatCommand enableCmd = CommandTestHarness.CreateChatCommand(
                "bot",
                ["lockdown", "on", "SubscriberOnly", "5m"],
                "lockdown on SubscriberOnly 5m",
                userId: "mod-1",
                username: "mod",
                designations: PlatformUserDesignations.Moderator,
                workspaceId: CommandHarness.WorkspaceId);

            _ = (await harness.Dispatcher.DispatchAsync(enableCmd, ct)).Executed.Should().BeTrue();
            LockdownStatus enabledStatus = await harness.LockdownService.GetStatusAsync(CommandHarness.WorkspaceId, ct);
            _ = enabledStatus.IsActive.Should().BeTrue();
            _ = enabledStatus.Policy.Should().Be(LockdownPolicy.SubscriberOnly);

            ChatCommand statusCmd = CommandTestHarness.CreateChatCommand(
                "lockdown",
                ["status"],
                "status",
                userId: "mod-1",
                username: "mod",
                designations: PlatformUserDesignations.Moderator,
                workspaceId: CommandHarness.WorkspaceId);
            _ = (await harness.Dispatcher.DispatchAsync(statusCmd, ct)).Executed.Should().BeTrue();
            _ = harness.Outbound.Messages.Last().Message.Should().Contain("SubscriberOnly");

            ChatCommand disableCmd = CommandTestHarness.CreateChatCommand(
                "bot",
                ["lockdown", "off"],
                "lockdown off",
                userId: "mod-1",
                username: "mod",
                designations: PlatformUserDesignations.Moderator,
                workspaceId: CommandHarness.WorkspaceId);
            _ = (await harness.Dispatcher.DispatchAsync(disableCmd, ct)).Executed.Should().BeTrue();
            _ = (await harness.LockdownService.GetStatusAsync(CommandHarness.WorkspaceId, ct)).IsActive.Should().BeFalse();
        }
    }

    #endregion

    #region AddStreamActionsCore

    /// <summary>
    /// Verifies that <see cref="ServiceCollectionExtensions.AddStreamActionsCore"/> wires all moderation services, hosted services, and <see cref="ModerationPlugin"/> without captive dependencies.
    /// </summary>
    [Fact]
    [Trait("Member", "AddStreamActionsCore")]
    public void AddStreamActionsCoreRegistersModerationPipelineServicesWithoutCaptiveDependencies()
    {
        ServiceCollection services = new();
        IConfiguration configuration = new ConfigurationBuilder().Build();
        _ = services.AddLogging();
        _ = services.AddStreamActionsCore(configuration);

        using ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = false,
        });

        _ = provider.GetRequiredService<IModerationStore>().Should().BeOfType<InMemoryModerationStore>();
        _ = provider.GetRequiredService<IAnnouncementQueueService>().Should().NotBeNull();
        _ = provider.GetRequiredService<IPermitService>().Should().BeOfType<PermitService>();
        _ = provider.GetRequiredService<IBlocklistSubscriptionService>().Should().BeOfType<BlocklistSubscriptionService>();
        _ = provider.GetRequiredService<ILockdownService>().Should().BeOfType<LockdownService>();
        _ = provider.GetRequiredService<IRaidBurstShieldService>().Should().BeOfType<RaidBurstShieldService>();
        _ = provider.GetRequiredService<IModerationService>().Should().BeOfType<ModerationService>();
        _ = provider.GetRequiredService<IChatMessagePipeline>().Should().BeOfType<ChatMessagePipeline>();
        _ = provider.GetServices<IHostedService>().OfType<BlocklistSubscriptionService>().Should().ContainSingle();
        _ = provider.GetServices<IHostedService>().OfType<ModerationEventSubscriptionHostedService>().Should().ContainSingle();
        _ = provider.GetServices<IPlugin>().OfType<ModerationPlugin>().Should().ContainSingle();
    }

    #endregion

    /// <summary>
    /// Self-contained command pipeline test harness for moderation commands.
    /// </summary>
    private sealed class CommandHarness : IAsyncDisposable
    {
        /// <summary>
        /// Underlying command dispatcher test rig.
        /// </summary>
        private readonly CommandTestHarness.DispatcherTestRig _rig;

        /// <summary>
        /// In-memory event bus used by moderation services.
        /// </summary>
        private readonly InMemoryEventBus _eventBus;

        /// <summary>
        /// Gets the workspace identifier.
        /// </summary>
        public static Guid WorkspaceId => CommandTestHarness.DefaultWorkspaceId;

        /// <summary>
        /// Gets the fake time provider.
        /// </summary>
        public FakeTimeProvider TimeProvider => this._rig.TimeProvider;

        /// <summary>
        /// Gets the moderation store.
        /// </summary>
        public InMemoryModerationStore ModerationStore { get; }

        /// <summary>
        /// Gets the permit service.
        /// </summary>
        public PermitService PermitService { get; }

        /// <summary>
        /// Gets the lockdown service.
        /// </summary>
        public LockdownService LockdownService { get; }

        /// <summary>
        /// Gets the moderation service.
        /// </summary>
        public ModerationService ModerationService { get; }

        /// <summary>
        /// Gets the recording outbound dispatcher.
        /// </summary>
        public CommandTestHarness.RecordingOutboundChatDispatcher Outbound => this._rig.OutboundDispatcher;

        /// <summary>
        /// Gets the custom command repository.
        /// </summary>
        public CommandTestHarness.InMemoryCommandRepository CommandRepo => this._rig.CommandRepository;

        /// <summary>
        /// Gets the permit command handler.
        /// </summary>
        public PermitCommandHandler PermitHandler { get; }

        /// <summary>
        /// Gets the filter command handler.
        /// </summary>
        public FilterCommandHandler FilterHandler { get; }

        /// <summary>
        /// Gets the forgive command handler.
        /// </summary>
        public ForgiveCommandHandler ForgiveHandler { get; }

        /// <summary>
        /// Gets the lockdown command handler.
        /// </summary>
        public LockdownCommandHandler LockdownHandler { get; }

        /// <summary>
        /// Gets the command dispatcher.
        /// </summary>
        public CommandDispatcher Dispatcher => this._rig.Dispatcher;

        /// <summary>
        /// Initializes a new instance of the <see cref="CommandHarness"/> class.
        /// </summary>
        public CommandHarness()
        {
            FakeTimeProvider tempTime = new(new DateTimeOffset(2026, 12, 1, 14, 0, 0, TimeSpan.Zero));
            this.ModerationStore = new InMemoryModerationStore(tempTime);
            this.PermitService = new PermitService(this.ModerationStore, tempTime);
            this._eventBus = new InMemoryEventBus(NullLogger<InMemoryEventBus>.Instance);
            this.LockdownService = new LockdownService(this.ModerationStore, eventBus: this._eventBus, timeProvider: tempTime);
            this.ModerationService = new ModerationService(
                this.ModerationStore,
                this.PermitService,
                new ModerationPolicyEvaluator(tempTime),
                new ModerationEnforcementExecutor(new CommandTestHarness.RecordingOutboundChatDispatcher()),
                permissionService: null,
                TldLinkFilter.Default,
                lockdownService: this.LockdownService,
                eventBus: this._eventBus,
                timeProvider: tempTime);

            this.PermitHandler = new PermitCommandHandler(this.PermitService);
            this.FilterHandler = new FilterCommandHandler(this.ModerationService, moderationStore: this.ModerationStore);
            this.ForgiveHandler = new ForgiveCommandHandler(this.ModerationService, this.ModerationStore);
            this.LockdownHandler = new LockdownCommandHandler(this.LockdownService);

            this._rig = CommandTestHarness.CreateRig(
                [
                    this.PermitHandler,
                    this.FilterHandler,
                    this.ForgiveHandler,
                    this.LockdownHandler,
                ]);

            this._rig.PermissionStore.Grants.Add(new PermissionGrant
            {
                Id = Guid.NewGuid(),
                GroupId = this._rig.GlobalGroupId,
                PermissionKey = BuiltInPermissionKeys.FeatureModeration,
                State = PermissionState.Allow,
            });
            this._rig.PermissionStore.Grants.Add(new PermissionGrant
            {
                Id = Guid.NewGuid(),
                GroupId = this._rig.ModeratorGroupId,
                PermissionKey = BuiltInPermissionKeys.ModerationManageFilters,
                State = PermissionState.Allow,
            });
            this._rig.PermissionStore.Grants.Add(new PermissionGrant
            {
                Id = Guid.NewGuid(),
                GroupId = this._rig.ModeratorGroupId,
                PermissionKey = BuiltInPermissionKeys.ModerationUnban,
                State = PermissionState.Allow,
            });
        }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            await this._rig.DisposeAsync().ConfigureAwait(false);
            this._eventBus.Dispose();
        }
    }
}
