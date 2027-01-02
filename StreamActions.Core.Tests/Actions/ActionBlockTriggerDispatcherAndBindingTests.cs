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
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Actions;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Templates;
using StreamActions.Core.Tests.Commands;
using System.Globalization;
using Xunit;

namespace StreamActions.Core.Tests.Actions;

public sealed class ActionBlockTriggerDispatcherAndBindingTests
{
    #region DispatchEventTriggerAsync

    [Fact]
    [Trait("Member", "DispatchEventTriggerAsync")]
    public async Task DispatchEventTriggerAsyncWhenMultiPredicateProfileMatchesExecutesAttachedTaskWithMappedInputs()
    {
        using ActionBlockTestRig rig = new();
        Guid workspaceId = CommandTestHarness.DefaultWorkspaceId;

        rig.StreamStatusProvider.SetPlatformStatus(workspaceId, "twitch", isLive: true, gameCategory: "Minecraft");

        ActionBlockBindingResult bound = await rig.BindingService.CreateProfileWithNewTaskAsync(
            workspaceId,
            "Sub Online Minecraft",
            new ProfileTriggerDefinition { TriggerId = BuiltInTriggerIds.Subscription, PlatformId = "twitch" },
            "Sub Alert Task",
            predicates: new ActionBlockConditionGroup(
            [
                new("Stream.IsOnline", ActionBlockComparisonOperator.Equals, "true", ActionBlockLogicalCombinator.And),
                new("Stream.Game", ActionBlockComparisonOperator.Equals, "Minecraft"),
            ]),
            TestContext.Current.CancellationToken);

        _ = bound.Task.InputParameters.Select(static p => p.Name).Should().Contain(["subscriberLogin", "tier", "cumulativeMonths"]);

        bound.Task.Blocks = [new SendMessageActionBlock("Thanks {var subscriberDisplayName} for tier {var tier}!")];
        _ = await rig.ActionBlockStore.UpsertTaskAsync(bound.Task, TestContext.Current.CancellationToken);

        IReadOnlyList<ActionExecutionTrace> traces = await rig.TriggerDispatcher.DispatchEventTriggerAsync(
            new ActionBlockTriggerEvent(
                workspaceId,
                BuiltInTriggerIds.Subscription,
                "twitch",
                "chan-1",
                "streamer",
                new PlatformUserIdentity("twitch", "u-1", "alice", PlatformUserDesignations.Subscriber),
                Message: null,
                new Dictionary<string, string>
                {
                    ["subscriberLogin"] = "alice",
                    ["subscriberDisplayName"] = "Alice",
                    ["tier"] = "1000",
                    ["cumulativeMonths"] = "6",
                }),
            TestContext.Current.CancellationToken);

        _ = traces.Should().ContainSingle().Which.Succeeded.Should().BeTrue();
        _ = rig.SentOutboundMessages.Should().ContainSingle().Which.Message.Should().Be("Thanks Alice for tier 1000!");

        // Change game -> predicate should no longer match.
        rig.StreamStatusProvider.SetPlatformStatus(workspaceId, "twitch", isLive: true, gameCategory: "Valorant");
        IReadOnlyList<ActionExecutionTrace> secondTraces = await rig.TriggerDispatcher.DispatchEventTriggerAsync(
            new ActionBlockTriggerEvent(
                workspaceId,
                BuiltInTriggerIds.Subscription,
                "twitch",
                "chan-1",
                "streamer",
                ActorIdentity: null,
                Message: null,
                new Dictionary<string, string> { ["subscriberDisplayName"] = "Bob", ["tier"] = "1000" }),
            TestContext.Current.CancellationToken);

        _ = secondTraces.Should().BeEmpty();
    }

    [Fact]
    [Trait("Member", "DispatchEventTriggerAsync")]
    public async Task DispatchEventTriggerAsyncWhenProfileUsesScopedTagAndCustomPredicateResolvesWithSharedEvaluationCache()
    {
        ServiceCollection services = new();
        _ = services.AddScoped<ScopedTagTestState>(static _ => new ScopedTagTestState("emerald-tier"));
        using ServiceProvider serviceProvider = services.BuildServiceProvider();
        IServiceScopeFactory scopeFactory = serviceProvider.GetRequiredService<IServiceScopeFactory>();

        CountingPredicateProvider customProvider = new();
        ActionBlockCatalog catalog = new(
            CoreActionBlockCatalogFactory.CreateDefaultActions(),
            CoreActionBlockCatalogFactory.CreateDefaultTriggers(),
            [new CoreActionBlockPredicateProvider(), customProvider]);

        using ActionBlockTestRig rig = new();
        TagRegistry tagRegistry = new(
        [
            .. CoreTagRegistryFactory.CreateDefaultHandlers(),
            new ScopedTagHandler(),
        ]);

        using ActionBlockTriggerDispatcher dispatcher = new(
            rig.ActionBlockStore,
            rig.FlowRunner,
            tagRegistry,
            rig.PermissionService,
            rig.StreamStatusProvider,
            scopeFactory: scopeFactory,
            catalog: catalog);

        WorkspaceActionBlockTask task = await rig.ActionBlockStore.UpsertTaskAsync(new WorkspaceActionBlockTask
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = CommandTestHarness.DefaultWorkspaceId,
            Name = "Scoped Tag And Predicate Task",
            Blocks = [new SendMessageActionBlock("Matched!")],
        }, TestContext.Current.CancellationToken);

        _ = await rig.ActionBlockStore.UpsertProfileAsync(new WorkspaceActionBlockProfile
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = CommandTestHarness.DefaultWorkspaceId,
            Name = "Scoped And Memoized Profile",
            IsEnabled = true,
            AttachedTaskId = task.Id,
            Trigger = new ProfileTriggerDefinition { TriggerId = BuiltInTriggerIds.ChatMessage, PlatformId = "twitch" },
            Predicates = new ActionBlockConditionGroup(
            [
                new("Custom.Flag:alpha", ActionBlockComparisonOperator.Equals, "true", ActionBlockLogicalCombinator.And),
                new("Custom.Count:alpha", ActionBlockComparisonOperator.GreaterThanOrEqual, "1", ActionBlockLogicalCombinator.And),
                new("{scoped_tier}", ActionBlockComparisonOperator.Equals, "emerald-tier"),
            ]),
        }, TestContext.Current.CancellationToken);

        IReadOnlyList<ActionExecutionTrace> traces = await dispatcher.DispatchEventTriggerAsync(
            new ActionBlockTriggerEvent(
                CommandTestHarness.DefaultWorkspaceId,
                BuiltInTriggerIds.ChatMessage,
                "twitch",
                "chan-1",
                "streamer",
                new PlatformUserIdentity("twitch", "u-1", "alice"),
                Message: null,
                new Dictionary<string, string> { ["senderLogin"] = "alice" }),
            TestContext.Current.CancellationToken);

        _ = traces.Should().ContainSingle().Which.Succeeded.Should().BeTrue();
        _ = rig.SentOutboundMessages.Should().ContainSingle().Which.Message.Should().Be("Matched!");
        _ = customProvider.BackendFetchCount.Should().Be(1);
    }

    #endregion

    #region EvaluateDueSchedulesAsync

    [Fact]
    [Trait("Member", "EvaluateDueSchedulesAsync")]
    public async Task EvaluateDueSchedulesAsyncEnforcesThirtyMinutePostStreamGraceAndOfflineSchedulePermission()
    {
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        using ActionBlockTestRig rig = new(fakeTime);
        Guid workspaceId = CommandTestHarness.DefaultWorkspaceId;

        WorkspaceActionBlockTask timerTask = await rig.ActionBlockStore.UpsertTaskAsync(new WorkspaceActionBlockTask
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = "Reminder",
            Blocks = [new SendMessageActionBlock("Check out socials!")],
        }, TestContext.Current.CancellationToken);

        _ = await rig.ActionBlockStore.UpsertProfileAsync(new WorkspaceActionBlockProfile
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = "Every 5m",
            IsEnabled = true,
            AttachedTaskId = timerTask.Id,
            Trigger = new ProfileTriggerDefinition
            {
                TriggerId = BuiltInTriggerIds.TimerOrCron,
                ScheduleMode = ProfileTriggerScheduleMode.Interval,
                IntervalSeconds = 300,
            },
        }, TestContext.Current.CancellationToken);

        // 1. Live stream fires immediately.
        rig.StreamStatusProvider.SetPlatformStatus(workspaceId, "twitch", isLive: true);
        rig.TriggerDispatcher.RecordStreamStatusChange(workspaceId, isLive: true);
        _ = (await rig.TriggerDispatcher.EvaluateDueSchedulesAsync(TestContext.Current.CancellationToken)).Should().Be(1);

        // 2. Stream goes offline -> still fires inside 30-minute post-stream grace period.
        rig.StreamStatusProvider.SetPlatformStatus(workspaceId, "twitch", isLive: false);
        rig.TriggerDispatcher.RecordStreamStatusChange(workspaceId, isLive: false);
        fakeTime.Advance(TimeSpan.FromMinutes(15));
        _ = (await rig.TriggerDispatcher.EvaluateDueSchedulesAsync(TestContext.Current.CancellationToken)).Should().Be(1);

        // 3. Past 30-minute grace period -> paused by default without feature.action_blocks.offline_schedule.
        fakeTime.Advance(TimeSpan.FromMinutes(20));
        _ = (await rig.TriggerDispatcher.EvaluateDueSchedulesAsync(TestContext.Current.CancellationToken)).Should().Be(0);

        // 4. Grant feature.action_blocks.offline_schedule on Tier 1 Global Group -> fires off-stream.
        await rig.AddGlobalGroupForWorkspaceAsync(
            workspaceId,
            new PermissionGroup { Id = Guid.CreateVersion7(), Name = "Pro Plan" },
            new PermissionGrant
            {
                Id = Guid.CreateVersion7(),
                PermissionKey = BuiltInPermissionKeys.FeatureActionBlocksOfflineSchedule,
                State = PermissionState.Allow,
            });

        _ = (await rig.TriggerDispatcher.EvaluateDueSchedulesAsync(TestContext.Current.CancellationToken)).Should().Be(1);
    }

    [Fact]
    [Trait("Member", "EvaluateDueSchedulesAsync")]
    public async Task EvaluateDueSchedulesAsyncWhenOneShotScheduleFiresOncePersistsFiredStateAndSurvivesRestart()
    {
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        using ActionBlockTestRig rig = new(fakeTime);
        Guid workspaceId = CommandTestHarness.DefaultWorkspaceId;

        ITriggerDescriptor? descriptor = rig.Catalog.GetTrigger(BuiltInTriggerIds.OneShotSchedule);
        _ = descriptor.Should().NotBeNull();
        _ = descriptor!.CategoryPath.Should().Equal("Schedules");
        _ = descriptor.DisplayName.Should().Be("One-Shot Date / Time");
        _ = descriptor.SupportsSchedule.Should().BeTrue();
        _ = descriptor.OutputParameters.Select(static p => p.Name).Should().Contain(["scheduledAtUtc", "firedAtUtc", "isStreamLive"]);

        DateTimeOffset scheduledAt = new(2026, 6, 1, 12, 30, 0, TimeSpan.Zero);

        WorkspaceActionBlockTask oneShotTask = await rig.ActionBlockStore.UpsertTaskAsync(new WorkspaceActionBlockTask
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = "One-Shot Announcement",
            Blocks = [new SendMessageActionBlock("Scheduled {var scheduledAtUtc} fired {var firedAtUtc}")],
        }, TestContext.Current.CancellationToken);

        WorkspaceActionBlockProfile profile = await rig.ActionBlockStore.UpsertProfileAsync(new WorkspaceActionBlockProfile
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = "Special Event Reminder",
            IsEnabled = true,
            AttachedTaskId = oneShotTask.Id,
            Trigger = new ProfileTriggerDefinition
            {
                TriggerId = BuiltInTriggerIds.OneShotSchedule,
                ScheduleMode = ProfileTriggerScheduleMode.OneShot,
                ScheduledAtUtc = scheduledAt,
            },
        }, TestContext.Current.CancellationToken);

        rig.StreamStatusProvider.SetPlatformStatus(workspaceId, "twitch", isLive: true);
        rig.TriggerDispatcher.RecordStreamStatusChange(workspaceId, isLive: true);

        // Before ScheduledAtUtc -> does not fire.
        _ = (await rig.TriggerDispatcher.EvaluateDueSchedulesAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        fakeTime.Advance(TimeSpan.FromMinutes(29));
        _ = (await rig.TriggerDispatcher.EvaluateDueSchedulesAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        _ = rig.SentOutboundMessages.Should().BeEmpty();

        // At/after ScheduledAtUtc -> fires once with scheduledAtUtc + firedAtUtc populated.
        fakeTime.Advance(TimeSpan.FromSeconds(65));
        DateTimeOffset expectedFiredAt = fakeTime.GetUtcNow();
        _ = (await rig.TriggerDispatcher.EvaluateDueSchedulesAsync(TestContext.Current.CancellationToken)).Should().Be(1);
        _ = rig.SentOutboundMessages.Should().ContainSingle().Which.Message.Should().Be(
            $"Scheduled {scheduledAt.ToString("O", CultureInfo.InvariantCulture)} fired {expectedFiredAt.ToString("O", CultureInfo.InvariantCulture)}");

        WorkspaceActionBlockProfile? persisted = await rig.ActionBlockStore.GetProfileByIdAsync(workspaceId, profile.Id, TestContext.Current.CancellationToken);
        _ = persisted.Should().NotBeNull();
        _ = persisted!.IsEnabled.Should().BeFalse();
        _ = persisted.Trigger.OneShotFiredAtUtc.Should().Be(expectedFiredAt);

        // Subsequent ticks do not fire again.
        fakeTime.Advance(TimeSpan.FromMinutes(5));
        _ = (await rig.TriggerDispatcher.EvaluateDueSchedulesAsync(TestContext.Current.CancellationToken)).Should().Be(0);

        // Fresh ActionBlockTriggerDispatcher instance (simulating daemon restart) does not re-fire.
        using ActionBlockTriggerDispatcher restartedDispatcher = new(
            rig.ActionBlockStore,
            rig.FlowRunner,
            new TagRegistry(CoreTagRegistryFactory.CreateDefaultHandlers()),
            rig.PermissionService,
            rig.StreamStatusProvider,
            timeProvider: fakeTime);
        restartedDispatcher.RecordStreamStatusChange(workspaceId, isLive: true);
        _ = (await restartedDispatcher.EvaluateDueSchedulesAsync(TestContext.Current.CancellationToken)).Should().Be(0);

        // Even if re-enabled without clearing OneShotFiredAtUtc, it will not fire a second time.
        persisted.IsEnabled = true;
        _ = await rig.ActionBlockStore.UpsertProfileAsync(persisted, TestContext.Current.CancellationToken);
        _ = (await restartedDispatcher.EvaluateDueSchedulesAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        _ = rig.SentOutboundMessages.Should().ContainSingle();
    }

    [Fact]
    [Trait("Member", "EvaluateDueSchedulesAsync")]
    public async Task EvaluateDueSchedulesAsyncWhenOneShotScheduleIsOffStreamEnforcesOfflineSchedulePermission()
    {
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        using ActionBlockTestRig rig = new(fakeTime);
        Guid workspaceId = CommandTestHarness.DefaultWorkspaceId;

        WorkspaceActionBlockTask oneShotTask = await rig.ActionBlockStore.UpsertTaskAsync(new WorkspaceActionBlockTask
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = "Offline One-Shot",
            Blocks = [new SendMessageActionBlock("Off-stream one-shot!")],
        }, TestContext.Current.CancellationToken);

        WorkspaceActionBlockProfile profile = await rig.ActionBlockStore.UpsertProfileAsync(new WorkspaceActionBlockProfile
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = "Offline Announcement",
            IsEnabled = true,
            AttachedTaskId = oneShotTask.Id,
            Trigger = new ProfileTriggerDefinition
            {
                TriggerId = BuiltInTriggerIds.OneShotSchedule,
                ScheduleMode = ProfileTriggerScheduleMode.OneShot,
                ScheduledAtUtc = new DateTimeOffset(2026, 6, 1, 12, 5, 0, TimeSpan.Zero),
            },
        }, TestContext.Current.CancellationToken);

        rig.StreamStatusProvider.SetPlatformStatus(workspaceId, "twitch", isLive: false);
        fakeTime.Advance(TimeSpan.FromMinutes(10));

        // Off-stream without feature.action_blocks.offline_schedule -> blocked and remains armed.
        _ = (await rig.TriggerDispatcher.EvaluateDueSchedulesAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        _ = profile.IsEnabled.Should().BeTrue();
        _ = profile.Trigger.OneShotFiredAtUtc.Should().BeNull();

        // Grant feature.action_blocks.offline_schedule -> fires once and disables.
        await rig.AddGlobalGroupForWorkspaceAsync(
            workspaceId,
            new PermissionGroup { Id = Guid.CreateVersion7(), Name = "Pro Plan" },
            new PermissionGrant
            {
                Id = Guid.CreateVersion7(),
                PermissionKey = BuiltInPermissionKeys.FeatureActionBlocksOfflineSchedule,
                State = PermissionState.Allow,
            });

        _ = (await rig.TriggerDispatcher.EvaluateDueSchedulesAsync(TestContext.Current.CancellationToken)).Should().Be(1);
        _ = rig.SentOutboundMessages.Should().ContainSingle().Which.Message.Should().Be("Off-stream one-shot!");
        _ = profile.IsEnabled.Should().BeFalse();
        _ = profile.Trigger.OneShotFiredAtUtc.Should().Be(fakeTime.GetUtcNow());
    }

    [Fact]
    [Trait("Member", "EvaluateDueSchedulesAsync")]
    public async Task EvaluateDueSchedulesAsyncWhenCronUsesTriggerTimeZoneFiresAtLocalTimeAndPopulatesTimeZonePayload()
    {
        // 2026-06-01 06:00:00Z == 2026-06-01 15:00:00 Asia/Tokyo (+09:00)
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 6, 0, 0, TimeSpan.Zero));
        using ActionBlockTestRig rig = new(fakeTime);
        Guid workspaceId = CommandTestHarness.DefaultWorkspaceId;

        WorkspaceActionBlockTask cronTask = await rig.ActionBlockStore.UpsertTaskAsync(new WorkspaceActionBlockTask
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = "Tokyo Cron Task",
            Blocks = [new SendMessageActionBlock("JST 15:00 in {var timeZoneId}")],
        }, TestContext.Current.CancellationToken);

        _ = await rig.ActionBlockStore.UpsertProfileAsync(new WorkspaceActionBlockProfile
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = "Tokyo Daily 15:00",
            IsEnabled = true,
            AttachedTaskId = cronTask.Id,
            Trigger = new ProfileTriggerDefinition
            {
                TriggerId = BuiltInTriggerIds.TimerOrCron,
                ScheduleMode = ProfileTriggerScheduleMode.Cron,
                CronExpression = "0 15 * * *",
                TimeZoneId = "Asia/Tokyo",
            },
        }, TestContext.Current.CancellationToken);

        rig.StreamStatusProvider.SetPlatformStatus(workspaceId, "twitch", isLive: true);
        rig.TriggerDispatcher.RecordStreamStatusChange(workspaceId, isLive: true);

        _ = (await rig.TriggerDispatcher.EvaluateDueSchedulesAsync(TestContext.Current.CancellationToken)).Should().Be(1);
        _ = rig.SentOutboundMessages.Should().ContainSingle().Which.Message.Should().StartWith("JST 15:00 in ");

        // Same UTC minute does not double-fire.
        fakeTime.Advance(TimeSpan.FromSeconds(20));
        _ = (await rig.TriggerDispatcher.EvaluateDueSchedulesAsync(TestContext.Current.CancellationToken)).Should().Be(0);
    }

    [Fact]
    [Trait("Member", "EvaluateDueSchedulesAsync")]
    public async Task EvaluateDueSchedulesAsyncWhenTriggerTimeZoneIsNullInheritsWorkspaceTimeZoneAndHandlesDstTransitions()
    {
        // Start just before America/New_York spring-forward gap on 2026-03-08 (02:00 EST jumps to 03:00 EDT; 06:59Z -> 07:00Z).
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 3, 8, 6, 55, 0, TimeSpan.Zero));
        using ActionBlockTestRig rig = new(fakeTime);
        Guid workspaceId = CommandTestHarness.DefaultWorkspaceId;

        CommandTestHarness.InMemoryWorkspaceStore workspaceStore = new();
        workspaceStore.Workspaces[workspaceId] = new Workspace
        {
            Id = workspaceId,
            OwnerUserId = CommandTestHarness.DefaultOwnerUserId,
            Name = "NY Workspace",
            Slug = "ny-workspace",
            PrimaryPlatformId = "twitch",
            TimeZoneId = "America/New_York",
        };

        using ActionBlockTriggerDispatcher dispatcher = new(
            rig.ActionBlockStore,
            rig.FlowRunner,
            new TagRegistry(CoreTagRegistryFactory.CreateDefaultHandlers()),
            rig.PermissionService,
            rig.StreamStatusProvider,
            timeProvider: fakeTime,
            workspaceStore: workspaceStore);

        WorkspaceActionBlockTask gapTask = await rig.ActionBlockStore.UpsertTaskAsync(new WorkspaceActionBlockTask
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = "Spring Gap Task",
            Blocks = [new SendMessageActionBlock("Gap fire")],
        }, TestContext.Current.CancellationToken);

        WorkspaceActionBlockTask foldTask = await rig.ActionBlockStore.UpsertTaskAsync(new WorkspaceActionBlockTask
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = "Fall Fold Task",
            Blocks = [new SendMessageActionBlock("Fold fire")],
        }, TestContext.Current.CancellationToken);

        _ = await rig.ActionBlockStore.UpsertProfileAsync(new WorkspaceActionBlockProfile
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = "Spring Gap 02:30",
            IsEnabled = true,
            AttachedTaskId = gapTask.Id,
            Trigger = new ProfileTriggerDefinition
            {
                TriggerId = BuiltInTriggerIds.TimerOrCron,
                ScheduleMode = ProfileTriggerScheduleMode.Cron,
                CronExpression = "30 2 * * *",
                TimeZoneId = null,
            },
        }, TestContext.Current.CancellationToken);

        _ = await rig.ActionBlockStore.UpsertProfileAsync(new WorkspaceActionBlockProfile
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = "Fall Fold 01:30",
            IsEnabled = true,
            AttachedTaskId = foldTask.Id,
            Trigger = new ProfileTriggerDefinition
            {
                TriggerId = BuiltInTriggerIds.TimerOrCron,
                ScheduleMode = ProfileTriggerScheduleMode.Cron,
                CronExpression = "30 1 * * *",
                TimeZoneId = null,
            },
        }, TestContext.Current.CancellationToken);

        rig.StreamStatusProvider.SetPlatformStatus(workspaceId, "twitch", isLive: true);
        dispatcher.RecordStreamStatusChange(workspaceId, isLive: true);

        // Spring-forward gap: 02:30 local never exists on 2026-03-08 -> 0 fires across 06:55Z, 07:00Z, 07:30Z, 08:30Z.
        _ = (await dispatcher.EvaluateDueSchedulesAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        fakeTime.SetUtcNow(new DateTimeOffset(2026, 3, 8, 7, 0, 0, TimeSpan.Zero));
        _ = (await dispatcher.EvaluateDueSchedulesAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        fakeTime.SetUtcNow(new DateTimeOffset(2026, 3, 8, 7, 30, 0, TimeSpan.Zero));
        _ = (await dispatcher.EvaluateDueSchedulesAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        fakeTime.SetUtcNow(new DateTimeOffset(2026, 3, 8, 8, 30, 0, TimeSpan.Zero));
        _ = (await dispatcher.EvaluateDueSchedulesAsync(TestContext.Current.CancellationToken)).Should().Be(0);

        // Fall-back fold on 2026-11-01: 01:30 occurs twice (05:30Z EDT, then 06:30Z EST).
        fakeTime.SetUtcNow(new DateTimeOffset(2026, 11, 1, 5, 30, 0, TimeSpan.Zero));
        _ = (await dispatcher.EvaluateDueSchedulesAsync(TestContext.Current.CancellationToken)).Should().Be(1);

        // Same UTC minute -> deduplicated.
        fakeTime.SetUtcNow(new DateTimeOffset(2026, 11, 1, 5, 30, 30, TimeSpan.Zero));
        _ = (await dispatcher.EvaluateDueSchedulesAsync(TestContext.Current.CancellationToken)).Should().Be(0);

        // Second fold (01:30 EST = 06:30Z) -> must NOT fire again.
        fakeTime.SetUtcNow(new DateTimeOffset(2026, 11, 1, 6, 30, 0, TimeSpan.Zero));
        _ = (await dispatcher.EvaluateDueSchedulesAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        _ = rig.SentOutboundMessages.Should().ContainSingle().Which.Message.Should().Be("Fold fire");
    }

    #endregion

    #region CronScheduleExpression

    [Fact]
    [Trait("Member", "CronScheduleExpression")]
    public void CronScheduleExpressionMatchesAndFindsNextOccurrence()
    {
        bool parsed = CronScheduleExpression.TryParse("*/15 12 * * 1-5", out CronScheduleExpression? cron);

        _ = parsed.Should().BeTrue();
        _ = cron.Should().NotBeNull();
        _ = cron!.Matches(new DateTimeOffset(2026, 6, 1, 12, 30, 0, TimeSpan.Zero)).Should().BeTrue(); // Monday 12:30 UTC
        _ = cron.Matches(new DateTimeOffset(2026, 6, 1, 12, 31, 0, TimeSpan.Zero)).Should().BeFalse();

        DateTimeOffset? next = cron.GetNextOccurrenceUtc(new DateTimeOffset(2026, 6, 1, 12, 30, 0, TimeSpan.Zero));
        _ = next.Should().Be(new DateTimeOffset(2026, 6, 1, 12, 45, 0, TimeSpan.Zero));
    }

    [Theory]
    [InlineData("UTC", 2026, 6, 1, 9, 30)]
    [InlineData("America/New_York", 2026, 6, 1, 13, 30)]
    [InlineData("Europe/London", 2026, 6, 1, 8, 30)]
    [InlineData("Asia/Tokyo", 2026, 6, 1, 0, 30)]
    [Trait("Member", "CronScheduleExpression")]
    public void CronScheduleExpressionEvaluatesAcrossTimeZones(
        string timeZoneId,
        int expectedUtcYear,
        int expectedUtcMonth,
        int expectedUtcDay,
        int expectedUtcHour,
        int expectedUtcMinute)
    {
        _ = ScheduleTimeZoneHelper.TryResolveTimeZone(timeZoneId, out TimeZoneInfo tz).Should().BeTrue();
        _ = CronScheduleExpression.TryParse("30 9 * * 1", out CronScheduleExpression? cron).Should().BeTrue();

        DateTimeOffset expectedUtc = new(expectedUtcYear, expectedUtcMonth, expectedUtcDay, expectedUtcHour, expectedUtcMinute, 0, TimeSpan.Zero);
        _ = cron!.Matches(expectedUtc, tz).Should().BeTrue();

        DateTimeOffset? next = cron.GetNextOccurrenceUtc(expectedUtc.AddMinutes(-1), tz);
        _ = next.Should().Be(expectedUtc);
    }

    [Fact]
    [Trait("Member", "CronScheduleExpression")]
    public void CronScheduleExpressionDstSpringForwardGapSkipsNonexistentTimeWithoutThrowing()
    {
        _ = ScheduleTimeZoneHelper.TryResolveTimeZone("America/New_York", out TimeZoneInfo nyTz).Should().BeTrue();
        _ = CronScheduleExpression.TryParse("30 2 * * *", out CronScheduleExpression? cron).Should().BeTrue();

        // 2026-03-08 02:30 does not exist in America/New_York (01:59 EST -> 03:00 EDT).
        _ = cron!.Matches(new DateTimeOffset(2026, 3, 8, 6, 30, 0, TimeSpan.Zero), nyTz).Should().BeFalse();
        _ = cron.Matches(new DateTimeOffset(2026, 3, 8, 7, 0, 0, TimeSpan.Zero), nyTz).Should().BeFalse();
        _ = cron.Matches(new DateTimeOffset(2026, 3, 8, 7, 30, 0, TimeSpan.Zero), nyTz).Should().BeFalse();

        // Next occurrence from 2026-03-08 01:00 EST (06:00Z) skips 2026-03-08 and advances to 2026-03-09 02:30 EDT (06:30Z).
        DateTimeOffset? next = cron.GetNextOccurrenceUtc(new DateTimeOffset(2026, 3, 8, 6, 0, 0, TimeSpan.Zero), nyTz);
        _ = next.Should().Be(new DateTimeOffset(2026, 3, 9, 6, 30, 0, TimeSpan.Zero));
    }

    [Fact]
    [Trait("Member", "CronScheduleExpression")]
    public void CronScheduleExpressionDstFallBackFoldMatchesOnlyEarlierOccurrence()
    {
        _ = ScheduleTimeZoneHelper.TryResolveTimeZone("America/New_York", out TimeZoneInfo nyTz).Should().BeTrue();
        _ = CronScheduleExpression.TryParse("30 1 * * *", out CronScheduleExpression? cron).Should().BeTrue();

        // 2026-11-01 01:30 EDT (-04:00) == 05:30Z -> matches.
        DateTimeOffset firstOccurrenceUtc = new(2026, 11, 1, 5, 30, 0, TimeSpan.Zero);
        _ = cron!.Matches(firstOccurrenceUtc, nyTz).Should().BeTrue();

        // 2026-11-01 01:30 EST (-05:00) == 06:30Z -> does NOT match.
        DateTimeOffset secondOccurrenceUtc = new(2026, 11, 1, 6, 30, 0, TimeSpan.Zero);
        _ = cron.Matches(secondOccurrenceUtc, nyTz).Should().BeFalse();

        // GetNextOccurrenceUtc advances cleanly past the repeated hour to the next day (2026-11-02 01:30 EST == 06:30Z).
        DateTimeOffset? firstFromBefore = cron.GetNextOccurrenceUtc(new DateTimeOffset(2026, 11, 1, 5, 29, 0, TimeSpan.Zero), nyTz);
        _ = firstFromBefore.Should().Be(firstOccurrenceUtc);

        DateTimeOffset? nextAfterFirst = cron.GetNextOccurrenceUtc(firstOccurrenceUtc, nyTz);
        _ = nextAfterFirst.Should().Be(new DateTimeOffset(2026, 11, 2, 6, 30, 0, TimeSpan.Zero));
    }

    #endregion

    #region ScheduleTimeZoneHelper

    [Theory]
    [InlineData("UTC")]
    [InlineData("Etc/UTC")]
    [InlineData("Z")]
    [InlineData("America/New_York")]
    [InlineData("Eastern Standard Time")]
    [InlineData("Europe/London")]
    [InlineData("Asia/Tokyo")]
    [Trait("Member", "ScheduleTimeZoneHelper")]
    public void ScheduleTimeZoneHelperTryResolveTimeZoneResolvesKnownIanaAndWindowsIds(string timeZoneId)
    {
        bool resolved = ScheduleTimeZoneHelper.TryResolveTimeZone(timeZoneId, out TimeZoneInfo timeZone);

        _ = resolved.Should().BeTrue();
        _ = timeZone.Should().NotBeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Mars/Olympus_Mons")]
    [Trait("Member", "ScheduleTimeZoneHelper")]
    public void ScheduleTimeZoneHelperTryResolveTimeZoneRejectsMissingOrUnknownIds(string? timeZoneId)
    {
        bool resolved = ScheduleTimeZoneHelper.TryResolveTimeZone(timeZoneId, out TimeZoneInfo timeZone);

        _ = resolved.Should().BeFalse();
        _ = timeZone.Should().Be(TimeZoneInfo.Utc);
    }

    [Fact]
    [Trait("Member", "ScheduleTimeZoneHelper")]
    public void ScheduleTimeZoneHelperNormalizeOrThrowAndResolveEffectiveTimeZoneFollowInheritanceAndValidationRules()
    {
        _ = ScheduleTimeZoneHelper.NormalizeOrThrow(null, allowNullForInherit: true).Should().BeNull();
        _ = ScheduleTimeZoneHelper.NormalizeOrThrow("   ", allowNullForInherit: true).Should().BeNull();
        _ = ScheduleTimeZoneHelper.NormalizeOrThrow(null, allowNullForInherit: false).Should().Be("UTC");
        _ = ScheduleTimeZoneHelper.NormalizeOrThrow("   ", allowNullForInherit: false).Should().Be("UTC");
        _ = ScheduleTimeZoneHelper.NormalizeOrThrow("  America/New_York  ", allowNullForInherit: true).Should().Be("America/New_York");
        _ = ScheduleTimeZoneHelper.NormalizeOrThrow(" z ", allowNullForInherit: false).Should().Be("UTC");

        Action invalidAction = static () => _ = ScheduleTimeZoneHelper.NormalizeOrThrow("Invalid/Zone", allowNullForInherit: true);
        _ = invalidAction.Should().Throw<ArgumentException>();

        TimeZoneInfo fromTrigger = ScheduleTimeZoneHelper.ResolveEffectiveTimeZone("Asia/Tokyo", "America/New_York");
        _ = fromTrigger.BaseUtcOffset.Should().Be(TimeSpan.FromHours(9));

        TimeZoneInfo fromWorkspace = ScheduleTimeZoneHelper.ResolveEffectiveTimeZone(null, "America/New_York");
        _ = fromWorkspace.BaseUtcOffset.Should().Be(TimeSpan.FromHours(-5));

        TimeZoneInfo fallbackUtc = ScheduleTimeZoneHelper.ResolveEffectiveTimeZone(null, null);
        _ = fallbackUtc.Should().Be(TimeZoneInfo.Utc);
    }

    [Fact]
    [Trait("Member", "ScheduleTimeZoneHelper")]
    public void ScheduleTimeZoneHelperTryConvertOneShotLocalTimeToUtcHandlesNormalGapAndFoldDeterministically()
    {
        _ = ScheduleTimeZoneHelper.TryResolveTimeZone("America/New_York", out TimeZoneInfo nyTz).Should().BeTrue();
        _ = ScheduleTimeZoneHelper.TryResolveTimeZone("Europe/London", out TimeZoneInfo londonTz).Should().BeTrue();

        // 1. Normal summer local time (2026-06-01 12:00 EDT -> 16:00Z)
        bool normalOk = ScheduleTimeZoneHelper.TryConvertOneShotLocalTimeToUtc(
            new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Unspecified),
            nyTz,
            out DateTimeOffset normalUtc,
            out string? normalError);
        _ = normalOk.Should().BeTrue();
        _ = normalError.Should().BeNull();
        _ = normalUtc.Should().Be(new DateTimeOffset(2026, 6, 1, 16, 0, 0, TimeSpan.Zero));

        // 2. Spring-forward nonexistent gap (2026-03-08 02:30 in America/New_York) -> rejected with next valid instant
        bool gapOk = ScheduleTimeZoneHelper.TryConvertOneShotLocalTimeToUtc(
            new DateTime(2026, 3, 8, 2, 30, 0, DateTimeKind.Unspecified),
            nyTz,
            out DateTimeOffset gapUtc,
            out string? gapError);
        _ = gapOk.Should().BeFalse();
        _ = gapUtc.Should().Be(default);
        _ = gapError.Should().Contain("Daylight Saving Time transition");
        _ = gapError.Should().Contain("2026-03-08 03:00:00");

        // 3. Fall-back ambiguous fold in America/New_York (2026-11-01 01:30) -> resolves to earlier EDT (-04:00 = 05:30Z)
        bool nyFoldOk = ScheduleTimeZoneHelper.TryConvertOneShotLocalTimeToUtc(
            new DateTime(2026, 11, 1, 1, 30, 0, DateTimeKind.Unspecified),
            nyTz,
            out DateTimeOffset nyFoldUtc,
            out string? nyFoldError);
        _ = nyFoldOk.Should().BeTrue();
        _ = nyFoldError.Should().BeNull();
        _ = nyFoldUtc.Should().Be(new DateTimeOffset(2026, 11, 1, 5, 30, 0, TimeSpan.Zero));

        // 4. Fall-back ambiguous fold in Europe/London (2026-10-25 01:30) -> resolves to earlier BST (+01:00 = 00:30Z)
        bool londonFoldOk = ScheduleTimeZoneHelper.TryConvertOneShotLocalTimeToUtc(
            new DateTime(2026, 10, 25, 1, 30, 0, DateTimeKind.Local),
            londonTz,
            out DateTimeOffset londonFoldUtc,
            out string? londonFoldError);
        _ = londonFoldOk.Should().BeTrue();
        _ = londonFoldError.Should().BeNull();
        _ = londonFoldUtc.Should().Be(new DateTimeOffset(2026, 10, 25, 0, 30, 0, TimeSpan.Zero));
    }

    #endregion

    #region ActionBlockCatalogAndUpgrade

    [Fact]
    [Trait("Member", "BuildActionCategoryTree")]
    public async Task ActionBlockCatalogBuildsMultiLevelCategoryTreeAndUpgradeCommandWorks()
    {
        using ActionBlockTestRig rig = new();
        Guid workspaceId = CommandTestHarness.DefaultWorkspaceId;

        IReadOnlyList<ActionCategoryNode> tree = rig.Catalog.BuildActionCategoryTree();
        ActionCategoryNode coreNode = tree.Should().ContainSingle(static n => n.Name == "Core").Subject;
        ActionCategoryNode storageNode = coreNode.Children.Should().ContainSingle(static n => n.Name == "Storage").Subject;
        _ = storageNode.Children.Should().ContainSingle(static n => n.Name == "Key-Value")
            .Which.Actions.Should().Contain(static a => a.ActionId == "core.kv.set");

        _ = rig.Catalog.SearchActions("Key-Value").Should().Contain(static a => a.ActionId == "core.kv.set");

        CustomCommand legacyCmd = new()
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Trigger = "!shoutout",
            RoutineJson = "Go follow {1}!",
            IsEnabled = true,
        };

        ActionBlockBindingResult upgraded = await rig.BindingService.UpgradeCustomCommandToActionBlocksAsync(
            workspaceId,
            legacyCmd,
            disableOriginalCommand: true,
            TestContext.Current.CancellationToken);

        _ = upgraded.Profile.Trigger.TriggerId.Should().Be(BuiltInTriggerIds.ChatCommand);
        _ = upgraded.Profile.Trigger.CommandTrigger.Should().Be("shoutout");
        _ = upgraded.Task.Blocks.Should().ContainSingle()
            .Which.Should().BeOfType<SendMessageActionBlock>()
            .Which.Message.Should().Be("Go follow {1}!");
        _ = legacyCmd.IsEnabled.Should().BeFalse();
    }

    [Fact]
    [Trait("Member", "GetPredicates")]
    public async Task ActionBlockCatalogPredicateLookupSearchAndResolutionSupportExactAndParameterizedKeys()
    {
        CountingPredicateProvider customProvider = new();
        ActionBlockCatalog catalog = new(
            CoreActionBlockCatalogFactory.CreateDefaultActions(),
            CoreActionBlockCatalogFactory.CreateDefaultTriggers(),
            [new CoreActionBlockPredicateProvider(), customProvider]);

        IReadOnlyList<ActionBlockPredicateDescriptor> all = catalog.GetPredicates();
        _ = all.Select(static p => p.Key).Should().Contain(["Stream.IsOnline", "Stream.Game", "User.Designation", "User.Username", "Custom.Flag", "Custom.Count"]);

        _ = catalog.GetPredicate("Stream.IsOnline").Should().NotBeNull();
        _ = catalog.GetPredicate("Stream.IsOnline:ignored").Should().BeNull();

        ActionBlockPredicateDescriptor? parameterized = catalog.GetPredicate("Custom.Flag:alpha");
        _ = parameterized.Should().NotBeNull();
        _ = parameterized!.Key.Should().Be("Custom.Flag");
        _ = parameterized.SupportsKeyArgument.Should().BeTrue();

        _ = catalog.SearchPredicates("alpha-or-custom").Should().BeEmpty();
        _ = catalog.SearchPredicates("Custom").Select(static p => p.Key).Should().Equal("Custom.Count", "Custom.Flag");

        ActionBlockPredicateContext context = new()
        {
            WorkspaceId = CommandTestHarness.DefaultWorkspaceId,
            PlatformId = "twitch",
            ActorIdentity = new PlatformUserIdentity("twitch", "u-1", "alice", PlatformUserDesignations.Vip),
        };

        ActionBlockPredicateResolution userResult = await catalog.TryResolvePredicateAsync("User.Username", context, TestContext.Current.CancellationToken);
        _ = userResult.Handled.Should().BeTrue();
        _ = userResult.Value.Should().Be("alice");

        ActionBlockPredicateResolution flagResult = await catalog.TryResolvePredicateAsync("Custom.Flag:alpha", context, TestContext.Current.CancellationToken);
        _ = flagResult.Handled.Should().BeTrue();
        _ = flagResult.Value.Should().Be("true");

        ActionBlockPredicateResolution unknownResult = await catalog.TryResolvePredicateAsync("Does.Not.Exist", context, TestContext.Current.CancellationToken);
        _ = unknownResult.Handled.Should().BeFalse();
    }

    [Fact]
    [Trait("Member", "GetAllTriggers")]
    public void ActionBlockCatalogMergesTriggerProvidersAndPreservesBuiltInTriggers()
    {
        ActionBlockCatalog catalog = new(
            CoreActionBlockCatalogFactory.CreateDefaultActions(),
            CoreActionBlockCatalogFactory.CreateDefaultTriggers(),
            triggerProviders: [new TestTriggerProvider()]);

        _ = catalog.GetTrigger(BuiltInTriggerIds.ChatMessage).Should().NotBeNull();
        ITriggerDescriptor? pluginTrigger = catalog.GetTrigger("plugin.sample.event");
        _ = pluginTrigger.Should().NotBeNull();
        _ = pluginTrigger!.PlatformId.Should().Be("sample");
        _ = catalog.GetAllTriggers().Should().Contain(static t => t.TriggerId == "plugin.sample.event");
    }

    #endregion

    #region EvaluateConditionAsync

    [Fact]
    [Trait("Member", "EvaluateConditionAsync")]
    public async Task ActionFlowRunnerEvaluatesIfActionBlockAndInlineConditionUsingRegisteredPredicateProvider()
    {
        using ActionBlockTestRig rig = new();
        CountingPredicateProvider customProvider = new();
        ActionBlockCatalog catalog = new(
            CoreActionBlockCatalogFactory.CreateDefaultActions(),
            CoreActionBlockCatalogFactory.CreateDefaultTriggers(),
            [new CoreActionBlockPredicateProvider(rig.StreamStatusProvider), customProvider]);

        ActionFlowRunner runner = new(
            rig.ActionBlockStore,
            catalog,
            new TagRegistry(CoreTagRegistryFactory.CreateDefaultHandlers()),
            rig.ExecutionTracker,
            rig.PermissionService,
            rig.OutboundDispatcher,
            rig.StreamStatusProvider);

        WorkspaceActionBlockTask task = new()
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = CommandTestHarness.DefaultWorkspaceId,
            Name = "Predicate Flow Task",
            Blocks =
            [
                new IfActionBlock(
                    new ActionBlockConditionGroup(
                    [
                        new("Custom.Flag:beta", ActionBlockComparisonOperator.Equals, "true", ActionBlockLogicalCombinator.And),
                        new("Custom.Count:beta", ActionBlockComparisonOperator.Equals, "1"),
                    ]),
                    ThenBlocks:
                    [
                        new SendMessageActionBlock("If-Then executed")
                        {
                            InlineCondition = new ActionBlockConditionGroup(
                            [
                                new("Custom.Flag:beta", ActionBlockComparisonOperator.Equals, "true"),
                            ]),
                        },
                    ]),
            ],
        };

        ActionExecutionTrace trace = await runner.ExecuteAsync(
            new ActionExecutionRequest
            {
                WorkspaceId = CommandTestHarness.DefaultWorkspaceId,
                PlatformId = "twitch",
                TaskOverride = task,
            },
            TestContext.Current.CancellationToken);

        _ = trace.Succeeded.Should().BeTrue();
        _ = rig.SentOutboundMessages.Should().ContainSingle().Which.Message.Should().Be("If-Then executed");
        // One fetch for the IfActionBlock condition group (2 clauses shared cache) + one fetch for the InlineCondition group.
        _ = customProvider.BackendFetchCount.Should().Be(2);
    }

    #endregion

    #region PredicateTestHelpers

    /// <summary>
    /// Scoped test service consumed by <see cref="ScopedTagHandler"/>.
    /// </summary>
    /// <param name="Tier">The scoped tier value.</param>
    private sealed record ScopedTagTestState(string Tier);

    /// <summary>
    /// Test tag handler requiring <see cref="ScopedTagTestState"/> from <see cref="ITagEvaluationContext.GetService{T}"/>.
    /// </summary>
    private sealed class ScopedTagHandler : ICommandTagHandler
    {
        /// <inheritdoc/>
        public string TagName => "scoped_tier";

        /// <inheritdoc/>
        public string? PlatformId => null;

        /// <inheritdoc/>
        public ValueTask<TagResult> EvaluateAsync(
            ITagEvaluationContext context,
            IReadOnlyList<TemplateNode> unevaluatedArgs,
            CancellationToken cancellationToken)
        {
            ScopedTagTestState? state = context.GetService<ScopedTagTestState>();
            return ValueTask.FromResult(state is null ? TagResult.Incomplete : TagResult.Complete(state.Tier));
        }
    }

    /// <summary>
    /// Test <see cref="IActionBlockPredicateProvider"/> verifying parameterized keys and <see cref="ActionBlockPredicateContext.EvaluationCache"/> memoization.
    /// </summary>
    private sealed class CountingPredicateProvider : IActionBlockPredicateProvider
    {
        /// <summary>
        /// Gets the number of uncached backend fetches executed across evaluations.
        /// </summary>
        public int BackendFetchCount { get; private set; }

        /// <inheritdoc/>
        public IReadOnlyList<ActionBlockPredicateDescriptor> GetPredicates() =>
        [
            new("Custom.Flag", "Custom Flag", ["Custom"], ActionInputKind.Boolean, SupportsKeyArgument: true, ArgumentPlaceholder: "key"),
            new("Custom.Count", "Custom Count", ["Custom"], ActionInputKind.Integer, SupportsKeyArgument: true, ArgumentPlaceholder: "key"),
        ];

        /// <inheritdoc/>
        public ValueTask<ActionBlockPredicateResolution> TryResolveAsync(
            string key,
            ActionBlockPredicateContext context,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                return ValueTask.FromResult(ActionBlockPredicateResolution.NotHandled);
            }

            string trimmed = key.Trim();
            int colonIndex = trimmed.IndexOf(':', StringComparison.Ordinal);
            string baseKey = colonIndex >= 0 ? trimmed[..colonIndex].Trim() : trimmed;
            string arg = colonIndex >= 0 ? trimmed[(colonIndex + 1)..].Trim() : "default";

            bool isFlag = string.Equals(baseKey, "Custom.Flag", StringComparison.OrdinalIgnoreCase);
            bool isCount = string.Equals(baseKey, "Custom.Count", StringComparison.OrdinalIgnoreCase);
            if (!isFlag && !isCount)
            {
                return ValueTask.FromResult(ActionBlockPredicateResolution.NotHandled);
            }

            string cacheKey = $"custom:state:{arg}";
            if (!context.EvaluationCache.TryGetValue(cacheKey, out object? cached))
            {
                this.BackendFetchCount++;
                cached = 1;
                context.EvaluationCache[cacheKey] = cached;
            }

            int value = (int)cached!;
            return ValueTask.FromResult(
                ActionBlockPredicateResolution.Found(isFlag ? "true" : value.ToString(CultureInfo.InvariantCulture)));
        }
    }

    /// <summary>
    /// Test <see cref="IActionBlockTriggerProvider"/> supplying a sample plugin trigger descriptor.
    /// </summary>
    private sealed class TestTriggerProvider : IActionBlockTriggerProvider
    {
        /// <inheritdoc/>
        public IReadOnlyList<ITriggerDescriptor> GetTriggers() =>
        [
            new BuiltInTriggerDescriptor(
                "plugin.sample.event",
                "sample",
                ["Sample"],
                "On Sample Event",
                "Fires when a sample plugin event arrives.",
                [new("sample_id", "Sample ID", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "sample_id")]),
        ];
    }

    #endregion
}
