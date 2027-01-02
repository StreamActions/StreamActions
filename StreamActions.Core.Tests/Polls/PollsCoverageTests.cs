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
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Commands;
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Permissions;
using StreamActions.Core.Polls;
using StreamActions.Core.Tests.Commands;
using StreamActions.Core.Workspaces;
using System.Diagnostics.CodeAnalysis;
using Xunit;

namespace StreamActions.Core.Tests.Polls;

/// <summary>
/// Additional unit tests covering command handlers, interceptors, plugin lifecycle, trigger providers,
/// auto-close fallbacks, validation, and vote edge cases in <c>StreamActions.Core.Polls</c>.
/// </summary>
[SuppressMessage("Naming", "CA1707:Identifiers should not contain underscores", Justification = "xUnit test method naming convention.")]
public sealed class PollsCoverageTests
{
    #region VoteCommandHandler

    /// <summary>
    /// Verifies <see cref="VoteCommandHandler.FormatVoteFailureReason"/> maps every known failure code.
    /// </summary>
    [Theory]
    [Trait("Member", "FormatVoteFailureReason")]
    [InlineData("poll_not_open", "the poll is not open")]
    [InlineData("already_voted", "you have already voted")]
    [InlineData("invalid_vote_option", "invalid option")]
    [InlineData("no_options_selected", "no options selected")]
    [InlineData("too_many_choices", "too many options selected")]
    [InlineData("platform_not_allowed", "this platform is not allowed for this poll")]
    [InlineData("linked_platform_required", "an eligible linked platform account is required")]
    [InlineData("follower_required", "followers only")]
    [InlineData("vip_required", "VIPs only")]
    [InlineData("subscription_tier_required", "required subscription tier not met")]
    [InlineData("discord_role_required", "required Discord role not held")]
    [InlineData("custom_group_required", "required permission group membership not met")]
    [InlineData("insufficient_points_balance", "minimum points balance not met")]
    [InlineData(null, "vote rejected")]
    [InlineData("custom_err", "custom_err")]
    public void FormatVoteFailureReason_ForAllCodes_ReturnsExpectedDescription(string? reason, string expected) =>
        VoteCommandHandler.FormatVoteFailureReason(reason).Should().Be(expected);

    /// <summary>
    /// Verifies <see cref="VoteCommandHandler.ExecuteAsync"/> handles unavailable services, usage errors,
    /// missing primary polls, vote changes, failures, username fallbacks, and localization overrides.
    /// </summary>
    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task VoteCommandHandler_ExecuteAsync_CoversUnavailableUsageChangeFailureAndLocalization()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        StubLocalizer customLoc = new(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["pollUnavailable"] = "POLLS OFFLINE {sender}",
        });

        VoteCommandHandler noService = new(localizer: customLoc);
        BuiltInCommandContext unavailCtx = CreateContext(workspaceId, "bot.vote", "vote", ["1"]);
        await noService.ExecuteAsync(unavailCtx, ct);
        _ = unavailCtx.SentResponses.Should().ContainSingle().Which.Should().Be("POLLS OFFLINE Alice");

        InMemoryPollStore store = new();
        PollService service = new(store);
        ServiceCollection sc = new();
        _ = sc.AddSingleton<IPollService>(service);
        using ServiceProvider sp = sc.BuildServiceProvider();
        VoteCommandHandler handler = new(localizer: new StubLocalizer(new Dictionary<string, string>(StringComparer.Ordinal)));

        BuiltInCommandContext emptyCtx = CreateContext(workspaceId, "bot.vote", "vote", [], rawArgs: "   ", services: sp);
        await handler.ExecuteAsync(emptyCtx, ct);
        _ = emptyCtx.SentResponses.Should().ContainSingle().Which.Should().Contain("usage:");

        BuiltInCommandContext noPrimaryCtx = CreateContext(workspaceId, "bot.vote", "vote", ["1"], services: sp);
        await handler.ExecuteAsync(noPrimaryCtx, ct);
        _ = noPrimaryCtx.SentResponses.Should().ContainSingle().Which.Should().Contain("no active primary poll");

        WorkspacePoll poll = await service.CreateDraftAsync(new PollDraft(workspaceId, "Snack", Slug: "snack", AllowVoteChange: true, Options: ["Chips", "Fruit"]), ct);
        _ = await service.OpenAsync(workspaceId, poll.Id, cancellationToken: ct);

        BuiltInCommandContext emptyAfterSlug = CreateContext(workspaceId, "bot.vote", "vote", ["snack", ""], rawArgs: "snack", services: sp);
        await handler.ExecuteAsync(emptyAfterSlug, ct);
        _ = emptyAfterSlug.SentResponses.Should().ContainSingle().Which.Should().Contain("usage:");

        BuiltInCommandContext firstVote = CreateContext(workspaceId, "bot.vote", "vote", ["1"], userId: "", services: sp);
        await handler.ExecuteAsync(firstVote, ct);
        _ = firstVote.SentResponses.Should().ContainSingle().Which.Should().Contain("recorded");

        BuiltInCommandContext changedVote = CreateContext(workspaceId, "bot.vote", "vote", ["2"], userId: "", services: sp);
        await handler.ExecuteAsync(changedVote, ct);
        _ = changedVote.SentResponses.Should().ContainSingle().Which.Should().Contain("updated to");

        BuiltInCommandContext invalidVote = CreateContext(workspaceId, "bot.vote", "vote", ["99"], userId: "", services: sp);
        await handler.ExecuteAsync(invalidVote, ct);
        _ = invalidVote.SentResponses.Should().ContainSingle().Which.Should().Contain("invalid option");
    }

    #endregion

    #region PollCommandHandler

    /// <summary>
    /// Verifies <see cref="PollCommandHandler.ExecuteAsync"/> covers unavailable services, missing primary polls,
    /// status summaries, usage errors, hidden/missing results, management actions, exception replies, and permissions.
    /// </summary>
    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task PollCommandHandler_ExecuteAsync_CoversStatusManagementErrorsAndPermissions()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();

        PollCommandHandler unavailable = new(localizer: new StubLocalizer(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["pollUnavailable"] = "NO POLLS {sender}",
        }));
        BuiltInCommandContext unavailCtx = CreateContext(workspaceId, "bot.poll", "poll", []);
        await unavailable.ExecuteAsync(unavailCtx, ct);
        _ = unavailCtx.SentResponses.Should().ContainSingle().Which.Should().Be("NO POLLS Alice");

        InMemoryPollStore store = new();
        PollService service = new(store);
        ServiceCollection sc = new();
        _ = sc.AddSingleton<IPollService>(service);
        using ServiceProvider sp = sc.BuildServiceProvider();

        PollCommandHandler handler = new(pollService: null, scopeFactory: null, localizer: new StubLocalizer(new Dictionary<string, string>(StringComparer.Ordinal)));

        BuiltInCommandContext noPrimaryEmpty = CreateContext(workspaceId, "bot.poll", "poll", [], services: sp);
        await handler.ExecuteAsync(noPrimaryEmpty, ct);
        _ = noPrimaryEmpty.SentResponses.Should().ContainSingle().Which.Should().Contain("no active primary poll");

        BuiltInCommandContext noPrimaryResults = CreateContext(workspaceId, "bot.poll", "poll", ["results"], services: sp);
        await handler.ExecuteAsync(noPrimaryResults, ct);
        _ = noPrimaryResults.SentResponses.Should().ContainSingle().Which.Should().Contain("no active primary poll");

        BuiltInCommandContext badAction = CreateContext(workspaceId, "bot.poll", "poll", ["s", "bogus"], services: sp);
        await handler.ExecuteAsync(badAction, ct);
        _ = badAction.SentResponses.Should().ContainSingle().Which.Should().Contain("usage:");

        BuiltInCommandContext notFound = CreateContext(workspaceId, "bot.poll", "poll", ["missing"], services: sp);
        await handler.ExecuteAsync(notFound, ct);
        _ = notFound.SentResponses.Should().ContainSingle().Which.Should().Contain("was not found");

        WorkspacePoll poll = await service.CreateDraftAsync(new PollDraft(
            workspaceId,
            "Color",
            Slug: "color",
            ResultsVisibility: PollResultsVisibility.AfterClose,
            Options: ["Red", "Blue"]), ct);

        BuiltInCommandContext slugStatus = CreateContext(workspaceId, "bot.poll", "poll", ["color"], services: sp);
        await handler.ExecuteAsync(slugStatus, ct);
        _ = slugStatus.SentResponses.Should().ContainSingle().Which.Should().Contain("Color");

        BuiltInCommandContext hiddenResults = CreateContext(workspaceId, "bot.poll", "poll", ["color", "results"], userId: "", services: sp);
        await handler.ExecuteAsync(hiddenResults, ct);
        _ = hiddenResults.SentResponses.Should().ContainSingle().Which.Should().Contain("currently hidden");

        ServiceCollection allowScope = new();
        _ = allowScope.AddScoped<IPermissionService>(_ => new StubPermissionService(allowed: true));
        using ServiceProvider allowSp = allowScope.BuildServiceProvider();

        ServiceCollection denyScope = new();
        _ = denyScope.AddScoped<IPermissionService>(_ => new StubPermissionService(allowed: false));
        using ServiceProvider denySp = denyScope.BuildServiceProvider();

        PollCommandHandler directAllow = new(service, scopeFactory: null, permissionService: new StubPermissionService(allowed: true));
        PollCommandHandler scopedAllow = new(service, allowSp.GetRequiredService<IServiceScopeFactory>(), permissionService: null);
        PollCommandHandler scopedDeny = new(service, denySp.GetRequiredService<IServiceScopeFactory>(), permissionService: null);

        BuiltInCommandContext denied = CreateContext(workspaceId, "bot.poll", "poll", ["color", "open"]);
        await scopedDeny.ExecuteAsync(denied, ct);
        _ = denied.Result!.Status.Should().Be(CommandDispatchStatus.PermissionDenied);

        BuiltInCommandContext lockFail = CreateContext(workspaceId, "bot.poll", "poll", ["color", "lock"], isRoot: true, services: sp);
        await handler.ExecuteAsync(lockFail, ct);
        _ = lockFail.SentResponses.Should().ContainSingle().Which.Should().Contain("Cannot");

        BuiltInCommandContext unlockFail = CreateContext(workspaceId, "bot.poll", "poll", ["color", "unlock"], isGlobalAdmin: true, services: sp);
        await handler.ExecuteAsync(unlockFail, ct);
        _ = unlockFail.SentResponses.Should().ContainSingle().Which.Should().Contain("must be Locked");

        BuiltInCommandContext closeFail = CreateContext(workspaceId, "bot.poll", "poll", ["color", "close"], designations: PlatformUserDesignations.Moderator, services: sp);
        await handler.ExecuteAsync(closeFail, ct);
        _ = closeFail.SentResponses.Should().ContainSingle().Which.Should().Contain("Cannot");

        BuiltInCommandContext primaryFail = CreateContext(workspaceId, "bot.poll", "poll", ["color", "primary"]);
        await directAllow.ExecuteAsync(primaryFail, ct);
        _ = primaryFail.SentResponses.Should().ContainSingle().Which.Should().Contain("Open or Locked");

        BuiltInCommandContext openOk = CreateContext(workspaceId, "bot.poll", "poll", ["open", "color"]);
        await scopedAllow.ExecuteAsync(openOk, ct);
        _ = openOk.SentResponses.Should().ContainSingle().Which.Should().Contain("now open");

        BuiltInCommandContext emptyPrimaryStatus = CreateContext(workspaceId, "bot.poll", "poll", [], services: sp);
        await handler.ExecuteAsync(emptyPrimaryStatus, ct);
        _ = emptyPrimaryStatus.SentResponses.Should().ContainSingle().Which.Should().Contain("Color");

        BuiltInCommandContext lockOk = CreateContext(workspaceId, "bot.poll", "poll", ["color", "lock"], designations: PlatformUserDesignations.Broadcaster, services: sp);
        await handler.ExecuteAsync(lockOk, ct);
        _ = lockOk.SentResponses.Should().ContainSingle().Which.Should().Contain("now locked");

        BuiltInCommandContext unlockOk = CreateContext(workspaceId, "bot.poll", "poll", ["color", "unlock"], designations: PlatformUserDesignations.Broadcaster, services: sp);
        await handler.ExecuteAsync(unlockOk, ct);
        _ = unlockOk.SentResponses.Should().ContainSingle().Which.Should().Contain("unlocked");

        BuiltInCommandContext primaryOk = CreateContext(workspaceId, "bot.poll", "poll", ["color", "primary"], designations: PlatformUserDesignations.Broadcaster, services: sp);
        await handler.ExecuteAsync(primaryOk, ct);
        _ = primaryOk.SentResponses.Should().ContainSingle().Which.Should().Contain("primary poll");

        BuiltInCommandContext closeOk = CreateContext(workspaceId, "bot.poll", "poll", ["color", "close"], designations: PlatformUserDesignations.Broadcaster, services: sp);
        await handler.ExecuteAsync(closeOk, ct);
        _ = closeOk.SentResponses.Should().ContainSingle().Which.Should().Contain("now closed");

        BuiltInCommandContext openClosedFail = CreateContext(workspaceId, "bot.poll", "poll", ["color", "open"], designations: PlatformUserDesignations.Broadcaster, services: sp);
        await handler.ExecuteAsync(openClosedFail, ct);
        _ = openClosedFail.SentResponses.Should().ContainSingle().Which.Should().Contain("Cannot");
    }

    #endregion

    #region PollsPlugin

    /// <summary>
    /// Verifies <see cref="PollsPlugin.InitializeAsync"/> handles empty containers, idempotent re-initialization,
    /// metadata properties, and <see cref="PollsPlugin.ShutdownAsync"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "InitializeAsync")]
    public async Task PollsPlugin_InitializeAndShutdown_HandleEmptyAndDuplicateRegistration()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using ServiceProvider emptySp = new ServiceCollection().BuildServiceProvider();
        PollsPlugin plugin = new();
        await plugin.InitializeAsync(new StubPluginContext(emptySp), ct);

        BuiltInCommandRegistry cmdReg = new([]);
        PermissionRegistry permReg = new();
        ServiceCollection sc = new();
        _ = sc.AddSingleton<IBuiltInCommandRegistry>(cmdReg);
        _ = sc.AddSingleton<IPermissionRegistry>(permReg);
        _ = sc.AddSingleton<VoteCommandHandler>();
        _ = sc.AddSingleton<PollCommandHandler>();
        using ServiceProvider sp = sc.BuildServiceProvider();

        await plugin.InitializeAsync(new StubPluginContext(sp), ct);
        await plugin.InitializeAsync(new StubPluginContext(sp), ct);
        await plugin.ShutdownAsync(ct);

        _ = plugin.Name.Should().Be("Polls");
        _ = plugin.Version.Should().Be(new Version(1, 0, 0));
        _ = cmdReg.ResolveByCommandId("bot.vote").Should().NotBeNull();
        _ = cmdReg.ResolveByCommandId("bot.poll").Should().NotBeNull();
    }

    #endregion

    #region InterceptorsAndContributors

    /// <summary>
    /// Verifies <see cref="PollBareChatVoteInterceptor.TryInterceptAsync"/> and
    /// <see cref="PollCustomCommandVoteInterceptor.TryInterceptAsync"/> guard branches, replies, and localization.
    /// </summary>
    [Fact]
    [Trait("Member", "TryInterceptAsync")]
    public async Task PollInterceptors_CoverGuardAndReplyBranches()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();

        PollBareChatVoteInterceptor bareNoService = new();
        _ = (await bareNoService.TryInterceptAsync(CreateChatMessage(workspaceId, "twitch", "u1", "u1", "U1", "1"), ct)).Should().BeFalse();

        PollCustomCommandVoteInterceptor customNoService = new();
        _ = (await customNoService.TryInterceptAsync(CreateChatMessage(workspaceId, "twitch", "u1", "u1", "U1", "!p1 1"), ct)).Should().BeFalse();

        InMemoryPollStore store = new();
        PollService service = new(store);

        PollBareChatVoteInterceptor bare = new(service);
        _ = (await bare.TryInterceptAsync(CreateChatMessage(workspaceId, "twitch", "u1", "u1", "U1", "   "), ct)).Should().BeFalse();
        _ = (await bare.TryInterceptAsync(CreateChatMessage(workspaceId, "twitch", "u1", "u1", "U1", "!1"), ct)).Should().BeFalse();
        _ = (await bare.TryInterceptAsync(CreateChatMessage(workspaceId, "twitch", "u1", "u1", "U1", "1"), ct)).Should().BeFalse();

        WorkspacePoll reqCmd = await service.CreateDraftAsync(new PollDraft(workspaceId, "CmdOnly", RequireCommandToVote: true, CustomVotingCommand: "voteit", AllowVoteChange: true, Options: ["A", "B"]), ct);
        _ = await service.OpenAsync(workspaceId, reqCmd.Id, cancellationToken: ct);
        _ = (await bare.TryInterceptAsync(CreateChatMessage(workspaceId, "twitch", "u1", "u1", "U1", "1"), ct)).Should().BeFalse();

        PollCustomCommandVoteInterceptor customNoOut = new(service);
        _ = (await customNoOut.TryInterceptAsync(CreateChatMessage(workspaceId, "twitch", "u1", "u1", "U1", "notcmd"), ct)).Should().BeFalse();
        _ = (await customNoOut.TryInterceptAsync(CreateChatMessage(workspaceId, "twitch", "u1", "u1", "U1", "!other 1"), ct)).Should().BeFalse();
        _ = (await customNoOut.TryInterceptAsync(CreateChatMessage(workspaceId, "twitch", "", "u1", "U1", "!voteit 1"), ct)).Should().BeTrue();

        CommandTestHarness.RecordingOutboundChatDispatcher outbound = new();
        PollCustomCommandVoteInterceptor customWithLoc = new(service, outbound, new StubLocalizer(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["voteChanged"] = "CHANGED {sender} -> {2}",
        }));
        _ = (await customWithLoc.TryInterceptAsync(CreateChatMessage(workspaceId, "twitch", "", "u1", "U1", "!voteit 2"), ct)).Should().BeTrue();
        _ = (await customWithLoc.TryInterceptAsync(CreateChatMessage(workspaceId, "twitch", "", "u1", "U1", "!voteit 99"), ct)).Should().BeTrue();
        _ = outbound.Messages.Should().Contain(static m => m.Message.StartsWith("CHANGED U1 ->", StringComparison.Ordinal));
        _ = outbound.Messages.Should().Contain(static m => m.Message.Contains("invalid option", StringComparison.Ordinal));
    }

    /// <summary>
    /// Verifies <see cref="PollActiveEngagementContributor"/>, <see cref="PollCustomCommandTriggerProvider"/>,
    /// and <see cref="PollAutoCloseParticipant"/> null-store, empty-workspace, and fallback branches.
    /// </summary>
    [Fact]
    [Trait("Member", "ProcessTimersAsync")]
    public async Task PollContributorsAndAutoClose_CoverNullStoreAndFallbackBranches()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

        _ = (await new PollActiveEngagementContributor().CheckActiveEngagementAsync(Guid.CreateVersion7(), Guid.CreateVersion7(), cancellationToken: ct)).IsBlocked.Should().BeFalse();
        _ = (await new PollActiveEngagementContributor(new InMemoryPollStore()).CheckActiveEngagementAsync(Guid.Empty, Guid.CreateVersion7(), cancellationToken: ct)).IsBlocked.Should().BeFalse();

        _ = (await new PollCustomCommandTriggerProvider().GetTriggersAsync(Guid.CreateVersion7(), ct)).Should().BeEmpty();
        _ = (await new PollCustomCommandTriggerProvider(new InMemoryPollStore()).GetTriggersAsync(Guid.Empty, ct)).Should().BeEmpty();

        _ = (await new PollAutoCloseParticipant().ProcessTimersAsync(now, ct)).Should().Be(0);

        InMemoryPollStore store = new();
        Guid workspaceId = Guid.CreateVersion7();
        WorkspacePoll draft = new() { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, Title = "Draft", Slug = "draft", Status = EngagementInstanceStatus.Draft, ClosesAtUtc = now.AddSeconds(-5) };
        WorkspacePoll dueZeroVotes = new() { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, Title = "  ", Slug = "due", Status = EngagementInstanceStatus.Open, ClosesAtUtc = now.AddSeconds(-1), AnnounceOnAutoClose = true };
        WorkspacePoll warn = new() { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, Title = "Warn", Slug = "warn", Status = EngagementInstanceStatus.Open, ClosesAtUtc = now.AddSeconds(10), WarningBeforeCloseSeconds = 30 };
        _ = await store.UpsertPollAsync(draft, replaceOptions: false, ct);
        _ = await store.UpsertPollAsync(dueZeroVotes, replaceOptions: false, ct);
        _ = await store.UpsertPollAsync(warn, replaceOptions: false, ct);

        InMemoryWorkspaceStore wsStore = new();
        wsStore.Platforms[workspaceId] = [new WorkspacePlatform { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, PlatformId = "twitch", PlatformChannelId = "c1", Role = PlatformRole.Primary }];
        CommandTestHarness.RecordingOutboundChatDispatcher outbound = new();
        EngagementAnnouncementDispatcher announcer = new(outbound, wsStore);

        PollAutoCloseParticipant participant = new(store, pollService: null, announcementDispatcher: announcer);
        _ = (await participant.ProcessTimersAsync(now, ct)).Should().Be(2);
        _ = (await store.GetByIdAsync(workspaceId, dueZeroVotes.Id, cancellationToken: ct))!.Status.Should().Be(EngagementInstanceStatus.Closed);
        _ = outbound.Messages.Should().Contain(static m => m.Message.Contains("No votes were cast.", StringComparison.Ordinal));
    }

    #endregion

    #region PollService

    /// <summary>
    /// Verifies <see cref="PollService"/> CRUD, validation, option synchronization, identity fallback,
    /// vote resolution edge cases, and missing-store error handling.
    /// </summary>
    [Fact]
    [Trait("Member", "UpdateAsync")]
    public async Task PollService_CrudValidationOptionsAndVotingEdgeCases_WorkAsExpected()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));

        PollService unconfigured = new();
        Func<Task> noStore = async () => _ = await unconfigured.GetByIdAsync(workspaceId, Guid.CreateVersion7(), cancellationToken: ct).ConfigureAwait(false);
        _ = await noStore.Should().ThrowAsync<InvalidOperationException>().WithMessage("*IPollStore*");

        InMemoryPollStore store = new();
        InMemoryViewerProfileStore profiles = new();
        _ = profiles.SeedViewer(workspaceId, "twitch", "u1");
        PollService service = new(store, identityService: new NullIdentityService(), profileStore: profiles, timeProvider: fakeTime);

        Func<Task> emptyWs = async () => _ = await service.CreateDraftAsync(new PollDraft(Guid.Empty, "Title"), ct).ConfigureAwait(false);
        _ = await emptyWs.Should().ThrowAsync<ArgumentException>();
        Func<Task> badAutoClose = async () => _ = await service.CreateDraftAsync(new PollDraft(workspaceId, "Title", AutoCloseDurationSeconds: 0), ct).ConfigureAwait(false);
        _ = await badAutoClose.Should().ThrowAsync<ArgumentOutOfRangeException>();
        Func<Task> badWarning = async () => _ = await service.CreateDraftAsync(new PollDraft(workspaceId, "Title", WarningBeforeCloseSeconds: -1), ct).ConfigureAwait(false);
        _ = await badWarning.Should().ThrowAsync<ArgumentOutOfRangeException>();

        _ = PollService.NormalizeCustomCommand("!").Should().BeNull();
        _ = PollService.NormalizeCustomCommand("   ").Should().BeNull();
        Action cmdWithSpace = () => _ = PollService.NormalizeCustomCommand("bad cmd");
        _ = cmdWithSpace.Should().Throw<ArgumentException>();
        Action cmdTooLong = () => _ = PollService.NormalizeCustomCommand(new string('x', 65));
        _ = cmdTooLong.Should().Throw<ArgumentOutOfRangeException>();

        WorkspacePoll oneOpt = await service.CreateDraftAsync(new PollDraft(workspaceId, "OneOpt", Options: null), ct);
        Func<Task> openTooFew = async () => _ = await service.OpenAsync(workspaceId, oneOpt.Id, cancellationToken: ct).ConfigureAwait(false);
        _ = await openTooFew.Should().ThrowAsync<InvalidOperationException>().WithMessage("*fewer than two*");

        WorkspacePoll poll = await service.CreateDraftAsync(new PollDraft(workspaceId, "Main", Options: ["A", "B"]), ct);
        _ = await service.OpenAsync(workspaceId, poll.Id, cancellationToken: ct);

        Func<Task> activeTooFew = async () => _ = await service.UpdateAsync(workspaceId, poll.Id, new PollDraft(workspaceId, "Main", Options: ["OnlyOne"]), ct).ConfigureAwait(false);
        _ = await activeTooFew.Should().ThrowAsync<InvalidOperationException>().WithMessage("*at least two*");
        Func<Task> activeBareMulti = async () => _ = await service.UpdateAsync(workspaceId, poll.Id, new PollDraft(workspaceId, "Main", RequireCommandToVote: false, MaxChoices: 2, Options: ["A", "B"]), ct).ConfigureAwait(false);
        _ = await activeBareMulti.Should().ThrowAsync<InvalidOperationException>().WithMessage("*primary single-choice*");

        // Adding option exercises SynchronizePollOptions add branch.
        WorkspacePoll expanded = await service.UpdateAsync(workspaceId, poll.Id, new PollDraft(workspaceId, "Main", Options: ["A", "B", "C"]), ct);
        _ = expanded.Options.Should().HaveCount(3);

        // Vote edge cases by option IDs and input text.
        _ = (await service.CastVoteByOptionIdsAsync(new PollVoteByOptionIdsRequest(workspaceId, Guid.CreateVersion7(), [], "twitch", "u1", "Alice"), ct))
            .FailureReason.Should().Be("poll_not_found");
        _ = (await service.CastVoteByOptionIdsAsync(new PollVoteByOptionIdsRequest(workspaceId, poll.Id, [Guid.Empty], "twitch", "u1", "Alice"), ct))
            .FailureReason.Should().Be("no_options_selected");
        _ = (await service.CastVoteByOptionIdsAsync(new PollVoteByOptionIdsRequest(workspaceId, poll.Id, [Guid.CreateVersion7()], "twitch", "u1", "Alice"), ct))
            .FailureReason.Should().Be("invalid_vote_option");
        List<WorkspacePollOption> expandedOptions = [.. expanded.Options];
        _ = (await service.CastVoteByOptionIdsAsync(new PollVoteByOptionIdsRequest(workspaceId, poll.Id, [expandedOptions[0].Id, expandedOptions[1].Id], "twitch", "u1", "Alice"), ct))
            .FailureReason.Should().Be("too_many_choices");

        _ = (await service.CastVoteFromInputAsync(new PollVoteFromInputRequest(workspaceId, oneOpt.Id, "1", "twitch", "u1", "Alice"), ct))
            .FailureReason.Should().Be("poll_not_open");

        _ = (await service.CastVoteFromInputAsync(new PollVoteFromInputRequest(workspaceId, poll.Id, "1", "twitch", "u1", ""), ct))
            .Succeeded.Should().BeTrue();

        Func<Task> shrinkAfterVotes = async () => _ = await service.UpdateAsync(workspaceId, poll.Id, new PollDraft(workspaceId, "Main", Options: ["A", "B"]), ct).ConfigureAwait(false);
        _ = await shrinkAfterVotes.Should().ThrowAsync<InvalidOperationException>().WithMessage("*remove options*");

        // ResolveOptionsFromInput bare-chat and multi-choice edge cases.
        _ = PollService.ResolveOptionsFromInput(expanded, "1", isBareChatMessage: true).FailureReason.Should().Be("command_required");
        expanded.RequireCommandToVote = false;
        expanded.IsPrimary = false;
        _ = PollService.ResolveOptionsFromInput(expanded, "1", isBareChatMessage: true).FailureReason.Should().Be("not_primary_poll");
        expanded.IsPrimary = true;
        _ = PollService.ResolveOptionsFromInput(expanded, "   ", isBareChatMessage: true).FailureReason.Should().Be("invalid_vote_option");
        _ = PollService.ResolveOptionsFromInput(expanded, "!1", isBareChatMessage: true).FailureReason.Should().Be("invalid_bare_vote");
        expanded.MaxChoices = 2;
        _ = PollService.ResolveOptionsFromInput(expanded, " , ", isBareChatMessage: false).FailureReason.Should().Be("invalid_vote_option");
        _ = PollService.ResolveOptionsFromInput(expanded, "1, unknown", isBareChatMessage: false).FailureReason.Should().Be("invalid_vote_option");
        expanded.MaxChoices = 1;

        // Results missing poll & undefined ResultsVisibility enum.
        _ = (await service.GetPollResultsAsync(workspaceId, Guid.CreateVersion7(), cancellationToken: ct)).Should().BeNull();
        poll.ResultsVisibility = (PollResultsVisibility)99;
        _ = (await service.GetPollResultsAsync(workspaceId, poll.Id, includeHiddenResults: false, cancellationToken: ct))!.ResultsVisible.Should().BeTrue();

        // Lock -> Open resumes timer; Unlock when open throws; ResetVotes missing throws; Delete missing returns false.
        _ = await service.LockAsync(workspaceId, poll.Id, ct);
        _ = await service.OpenAsync(workspaceId, poll.Id, cancellationToken: ct);
        Func<Task> unlockOpen = async () => _ = await service.UnlockAsync(workspaceId, poll.Id, ct).ConfigureAwait(false);
        _ = await unlockOpen.Should().ThrowAsync<InvalidOperationException>().WithMessage("*must be Locked*");

        Func<Task> resetMissing = async () => _ = await service.ResetVotesAsync(workspaceId, Guid.CreateVersion7(), ct).ConfigureAwait(false);
        _ = await resetMissing.Should().ThrowAsync<InvalidOperationException>();
        WorkspacePoll reset = await service.ResetVotesAsync(workspaceId, poll.Id, ct);
        _ = reset.Votes.Should().BeEmpty();

        _ = await service.SetPrimaryAsync(workspaceId, poll.Id, ct);
        _ = await service.CloseAsync(workspaceId, poll.Id, ct);
        Func<Task> updateClosed = async () => _ = await service.UpdateAsync(workspaceId, poll.Id, new PollDraft(workspaceId, "No"), ct).ConfigureAwait(false);
        _ = await updateClosed.Should().ThrowAsync<InvalidOperationException>().WithMessage("*closed*");

        _ = (await service.DeleteAsync(workspaceId, Guid.CreateVersion7(), ct)).Should().BeFalse();
        _ = (await service.DeleteAsync(workspaceId, poll.Id, ct)).Should().BeTrue();
    }

    #endregion

    /// <summary>
    /// Creates a <see cref="ChatMessage"/> for interceptor tests.
    /// </summary>
    private static ChatMessage CreateChatMessage(Guid workspaceId, string platformId, string userId, string username, string displayName, string text) =>
        new(
            workspaceId,
            platformId,
            "msg-" + Guid.NewGuid().ToString("N"),
            new ChatUser(platformId, userId, username, displayName, PlatformUserDesignations.None),
            new ChatChannel(workspaceId, platformId, "c1", "channel"),
            text,
            DateTimeOffset.UtcNow);

    /// <summary>
    /// Creates a <see cref="BuiltInCommandContext"/> for poll command handler tests.
    /// </summary>
    private static BuiltInCommandContext CreateContext(
        Guid workspaceId,
        string commandId,
        string trigger,
        IReadOnlyList<string> args,
        string? rawArgs = null,
        string userId = "u1",
        string displayName = "Alice",
        PlatformUserDesignations designations = PlatformUserDesignations.None,
        bool isRoot = false,
        bool isGlobalAdmin = false,
        IServiceProvider? services = null)
    {
        ChatCommand cmd = CommandTestHarness.CreateChatCommand(
            trigger,
            arguments: args,
            rawArguments: rawArgs,
            userId: userId,
            username: displayName.ToUpperInvariant(),
            displayName: displayName,
            designations: designations,
            workspaceId: workspaceId);
        PlatformUserIdentity actor = new("twitch", userId, displayName, designations, IsRoot: isRoot, IsGlobalAdmin: isGlobalAdmin);
        return new BuiltInCommandContext(cmd, commandId, trigger, false, args, rawArgs ?? cmd.RawArguments, actor, services: services);
    }

    /// <summary>
    /// Stub localizer returning configured response templates.
    /// </summary>
    private sealed class StubLocalizer(IReadOnlyDictionary<string, string> templates) : IStreamActionsLocalizer
    {
        /// <summary>
        /// Template dictionary.
        /// </summary>
        private readonly IReadOnlyDictionary<string, string> _templates = templates;

        /// <inheritdoc/>
        public LocalizedString this[string name] => new(name, name, resourceNotFound: true);

        /// <inheritdoc/>
        public LocalizedString this[string name, params object[] arguments] => new(name, name, resourceNotFound: true);

        /// <inheritdoc/>
        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];

        /// <inheritdoc/>
        public ValueTask<string?> GetStringAsync(Guid workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._templates.TryGetValue(key, out string? value) ? value : null);

        /// <inheritdoc/>
        public ValueTask<string> GetUiStringAsync(Guid? workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._templates.TryGetValue(key, out string? value) ? value : key);

        /// <inheritdoc/>
        public ValueTask<string?> GetResponseTemplateAsync(Guid workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._templates.TryGetValue(key, out string? value) ? value : null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<LocalizedCommandDefinition>> GetCommandDefinitionsAsync(Guid workspaceId, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<LocalizedCommandDefinition>>([]);

        /// <inheritdoc/>
        public ValueTask<string?> ResolveCommandIdAsync(Guid workspaceId, string trigger, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<string?>(null);

        /// <inheritdoc/>
        public ValueTask SetWorkspaceOverrideAsync(Guid workspaceId, string module, string key, string value, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<bool> RemoveWorkspaceOverrideAsync(Guid workspaceId, string module, string key, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask SetWorkspaceCommandTriggersAsync(Guid workspaceId, string commandId, IReadOnlyCollection<string> triggers, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask InvalidateWorkspaceCacheAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<string>> GetAvailableCulturesAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<string>>(["en-US"]);

        /// <inheritdoc/>
        public void ReloadCatalogs()
        {
        }
    }

    /// <summary>
    /// Stub permission service returning a fixed allow/deny decision.
    /// </summary>
    private sealed class StubPermissionService(bool allowed) : IPermissionService
    {
        /// <inheritdoc/>
        public ValueTask<PermissionEvaluationResult> EvaluateAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new PermissionEvaluationResult(allowed, allowed ? PermissionState.Allow : PermissionState.Deny, "stub"));

        /// <inheritdoc/>
        public ValueTask<bool> IsAllowedAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(allowed);

        /// <inheritdoc/>
        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(Guid workspaceId, string permissionKey, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(Guid workspaceId, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(Guid workspaceId, PlatformUserIdentity actor, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(WorkspaceResourceQuotas.DefaultBaseline);
    }

    /// <summary>
    /// Stub <see cref="IPluginContext"/> exposing a service provider.
    /// </summary>
    private sealed class StubPluginContext(IServiceProvider services) : IPluginContext
    {
        /// <inheritdoc/>
        public IServiceProvider Services { get; } = services;

        /// <inheritdoc/>
        public IEventBus EventBus => throw new NotSupportedException();

        /// <inheritdoc/>
        public ILoggerFactory LoggerFactory => NullLoggerFactory.Instance;
    }

    /// <summary>
    /// Identity service always returning null to cover profile store fallback.
    /// </summary>
    private sealed class NullIdentityService : IViewerIdentityService
    {
        /// <inheritdoc/>
        public ValueTask<Guid?> ResolveProfileIdAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<Guid?>(null);
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerIdentity>> GetIdentitiesAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspaceViewerIdentity>>([]);
        /// <inheritdoc/>
        public ValueTask<ViewerIdentityLinkResult> ConnectIdentityAsync(Guid workspaceId, Guid targetProfileId, string platformId, string platformUserId, string? login = null, string? displayName = null, Guid? actorUserId = null, string? actorDisplayName = null, AuditSource auditSource = AuditSource.WebUI, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<ViewerIdentityUnlinkResult> DisconnectIdentityAsync(Guid workspaceId, Guid viewerProfileId, string platformId, string platformUserId, Guid? actorUserId = null, string? actorDisplayName = null, AuditSource auditSource = AuditSource.WebUI, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    /// <summary>
    /// In-memory <see cref="IPollStore"/>.
    /// </summary>
    private sealed class InMemoryPollStore : IPollStore
    {
        /// <summary>
        /// Stored polls keyed by ID.
        /// </summary>
        private readonly Dictionary<Guid, WorkspacePoll> _polls = [];

        /// <inheritdoc/>
        public ValueTask<WorkspacePoll?> GetByIdAsync(Guid workspaceId, Guid pollId, bool includeDetails = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._polls.TryGetValue(pollId, out WorkspacePoll? p) && p.WorkspaceId == workspaceId ? p : null);
        /// <inheritdoc/>
        public ValueTask<WorkspacePoll?> GetBySlugAsync(Guid workspaceId, string normalizedSlug, bool includeDetails = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._polls.Values.FirstOrDefault(p => p.WorkspaceId == workspaceId && string.Equals(p.Slug, normalizedSlug, StringComparison.OrdinalIgnoreCase)));
        /// <inheritdoc/>
        public ValueTask<WorkspacePoll?> GetPrimaryActiveAsync(Guid workspaceId, bool includeDetails = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._polls.Values.FirstOrDefault(p => p.WorkspaceId == workspaceId && p.IsPrimary && p.Status is EngagementInstanceStatus.Open or EngagementInstanceStatus.Locked));
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspacePoll>> ListByWorkspaceAsync(Guid workspaceId, bool includeClosed = true, bool includeDetails = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspacePoll>>([.. this._polls.Values.Where(p => p.WorkspaceId == workspaceId && (includeClosed || p.Status != EngagementInstanceStatus.Closed))]);
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<string>> GetExistingSlugsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<string>>([.. this._polls.Values.Where(p => p.WorkspaceId == workspaceId).Select(static p => p.Slug)]);
        /// <inheritdoc/>
        public ValueTask<int> CountActiveAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._polls.Values.Count(p => p.WorkspaceId == workspaceId && p.Status is EngagementInstanceStatus.Open or EngagementInstanceStatus.Locked));
        /// <inheritdoc/>
        public ValueTask<WorkspacePoll> UpsertPollAsync(WorkspacePoll poll, bool replaceOptions = false, CancellationToken cancellationToken = default)
        {
            if (poll.IsPrimary && poll.Status is EngagementInstanceStatus.Open or EngagementInstanceStatus.Locked)
            {
                foreach (WorkspacePoll other in this._polls.Values.Where(p => p.WorkspaceId == poll.WorkspaceId && p.Id != poll.Id))
                {
                    other.IsPrimary = false;
                }
            }

            this._polls[poll.Id] = poll;
            return ValueTask.FromResult(poll);
        }
        /// <inheritdoc/>
        public ValueTask<WorkspacePoll?> SetPrimaryAsync(Guid workspaceId, Guid pollId, DateTimeOffset updatedAtUtc, CancellationToken cancellationToken = default)
        {
            if (!this._polls.TryGetValue(pollId, out WorkspacePoll? target) || target.WorkspaceId != workspaceId)
            {
                return ValueTask.FromResult<WorkspacePoll?>(null);
            }

            foreach (WorkspacePoll other in this._polls.Values.Where(p => p.WorkspaceId == workspaceId))
            {
                other.IsPrimary = other.Id == pollId;
            }

            target.UpdatedAtUtc = updatedAtUtc;
            return ValueTask.FromResult<WorkspacePoll?>(target);
        }
        /// <inheritdoc/>
        public ValueTask<WorkspacePoll?> ResetVotesAsync(Guid workspaceId, Guid pollId, DateTimeOffset updatedAtUtc, CancellationToken cancellationToken = default)
        {
            if (!this._polls.TryGetValue(pollId, out WorkspacePoll? target) || target.WorkspaceId != workspaceId)
            {
                return ValueTask.FromResult<WorkspacePoll?>(null);
            }

            target.Votes.Clear();
            target.UpdatedAtUtc = updatedAtUtc;
            return ValueTask.FromResult<WorkspacePoll?>(target);
        }
        /// <inheritdoc/>
        public ValueTask<bool> DeletePollAsync(Guid workspaceId, Guid pollId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._polls.TryGetValue(pollId, out WorkspacePoll? p) && p.WorkspaceId == workspaceId && this._polls.Remove(pollId));
        /// <inheritdoc/>
        public ValueTask ReplaceViewerVotesAsync(Guid pollId, Guid viewerProfileId, string platformId, string platformUserId, IReadOnlyList<WorkspacePollVote> newVotes, CancellationToken cancellationToken = default)
        {
            WorkspacePoll poll = this._polls[pollId];
            List<WorkspacePollVote> toRemove = [.. poll.Votes.Where(v => v.ViewerProfileId == viewerProfileId || (v.PlatformId == platformId && v.PlatformUserId == platformUserId))];
            foreach (WorkspacePollVote v in toRemove)
            {
                _ = poll.Votes.Remove(v);
            }

            foreach (WorkspacePollVote nv in newVotes)
            {
                poll.Votes.Add(nv);
            }

            return ValueTask.CompletedTask;
        }
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspacePoll>> GetOpenPollsWithDueTimersAsync(DateTimeOffset utcNow, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspacePoll>>([.. this._polls.Values.Where(p => p.ClosesAtUtc.HasValue)]);
        /// <inheritdoc/>
        public ValueTask<bool> HasActiveVoteAsync(Guid workspaceId, Guid viewerProfileId, string? platformId, string? platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }

    /// <summary>
    /// Minimal in-memory <see cref="IViewerProfileStore"/> for poll coverage tests.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform identifiers are normalized to lowercase invariant.")]
    private sealed class InMemoryViewerProfileStore : IViewerProfileStore
    {
        /// <summary>
        /// Identity lookup map.
        /// </summary>
        private readonly Dictionary<(Guid WorkspaceId, string PlatformId, string UserId), Guid> _identities = [];

        /// <summary>
        /// Seeds a viewer identity mapping.
        /// </summary>
        public Guid SeedViewer(Guid workspaceId, string platformId, string userId)
        {
            Guid id = Guid.CreateVersion7();
            this._identities[(workspaceId, platformId.Trim().ToLowerInvariant(), userId.Trim().ToLowerInvariant())] = id;
            return id;
        }

        /// <inheritdoc/>
        public ValueTask<Guid?> ResolveProfileIdAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._identities.TryGetValue((workspaceId, platformId.Trim().ToLowerInvariant(), platformUserId.Trim().ToLowerInvariant()), out Guid id) ? (Guid?)id : null);
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerIdentity>> GetIdentitiesAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspaceViewerIdentity>>([]);
        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerProfile?> GetCanonicalProfileAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceViewerProfile?>(null);
        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<ViewerLoyaltyProfile?>(null);
        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileByLoginAsync(Guid workspaceId, string platformId, string login, CancellationToken cancellationToken = default) => ValueTask.FromResult<ViewerLoyaltyProfile?>(null);
        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> GetOrCreateProfileAsync(Guid workspaceId, string platformId, string platformUserId, string login, string displayName, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<ViewerLoyaltyProfile>> GetTopByPointsAsync(Guid workspaceId, int count = 10, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<ViewerLoyaltyProfile>>([]);
        /// <inheritdoc/>
        public ValueTask AddWatchTimeAndXpAsync(Guid workspaceId, string platformId, string platformUserId, long watchTimeSecondsDelta, long chatXpDelta, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        /// <inheritdoc/>
        public ValueTask FlushIdentityUpdatesAsync(IReadOnlyList<ViewerIdentityFlushItem> items, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        /// <inheritdoc/>
        public ValueTask FlushTelemetryDeltasAsync(IReadOnlyList<ViewerTelemetryFlushItem> items, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        /// <inheritdoc/>
        public ValueTask<FollowRecordResult> RecordFollowAsync(Guid workspaceId, string platformId, string platformUserId, string? login, string? displayName, DateTimeOffset followedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<bool> HasEverFollowedAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
        /// <inheritdoc/>
        public ValueTask<bool> TrySpendPointsAsync(Guid workspaceId, string platformId, string platformUserId, long cost, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> AdjustPointsAsync(Guid workspaceId, string platformId, string platformUserId, long delta, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> SetPointsAsync(Guid workspaceId, string platformId, string platformUserId, long points, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<PointTransferResult> TryTransferPointsAsync(Guid workspaceId, string platformId, string fromPlatformUserId, string toPlatformUserId, long amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<PointTransferResult> TryTransferPointsAsync(Guid workspaceId, string fromPlatformId, string fromPlatformUserId, string toPlatformId, string toPlatformUserId, long amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<ViewerIdentityLinkResult> ConnectIdentityAsync(Guid workspaceId, Guid targetProfileId, string platformId, string platformUserId, string? login, string? displayName, DateTimeOffset linkedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<ViewerIdentityUnlinkResult> DisconnectIdentityAsync(Guid workspaceId, Guid viewerProfileId, string platformId, string platformUserId, DateTimeOffset unlinkedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<InactivityDecayResult> ApplyInactivityDecayAsync(Guid workspaceId, DateTimeOffset inactiveBeforeUtc, LoyaltyDecayMode mode, decimal decayValue, long floorPoints, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<ViewerProfileMergeResult> MergeProfilesAsync(Guid workspaceId, string sourcePlatformId, string sourcePlatformUserId, string targetPlatformId, string targetPlatformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<ViewerDataErasureResult> DeleteViewerDataAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    /// <summary>
    /// Minimal in-memory <see cref="IWorkspaceStore"/> supplying attached platforms.
    /// </summary>
    private sealed class InMemoryWorkspaceStore : IWorkspaceStore
    {
        /// <summary>
        /// Gets the platforms map keyed by workspace ID.
        /// </summary>
        public Dictionary<Guid, List<WorkspacePlatform>> Platforms { get; } = [];

        /// <inheritdoc/>
        public ValueTask<Workspace?> GetByIdAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<Workspace?>(null);
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Workspace>> GetByOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<Workspace>>([]);
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Workspace>> GetAllAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<Workspace>>([]);
        /// <inheritdoc/>
        public ValueTask<Workspace> CreateWorkspaceAsync(Workspace workspace, WorkspacePlatform? primaryPlatform = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(workspace);
        /// <inheritdoc/>
        public ValueTask<Workspace> UpdateWorkspaceAsync(Workspace workspace, CancellationToken cancellationToken = default) => ValueTask.FromResult(workspace);
        /// <inheritdoc/>
        public ValueTask<bool> DeleteWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspacePlatform>> GetPlatformsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspacePlatform>>(this.Platforms.TryGetValue(workspaceId, out List<WorkspacePlatform>? list) ? list : []);
        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform?> GetPlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspacePlatform?>(null);

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform> UpsertPlatformAsync(WorkspacePlatform platform, string? plaintextCustomClientSecret = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(platform);

        /// <inheritdoc/>
        public ValueTask<PlatformOAuthAppCredentials?> GetCustomOAuthAppAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult<PlatformOAuthAppCredentials?>(null);

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform> SetCustomOAuthAppAsync(Guid workspaceId, string platformId, string? clientId, string? clientSecret, Uri? redirectUri = null, bool clearClientSecret = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<bool> RemovePlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
    }
}
