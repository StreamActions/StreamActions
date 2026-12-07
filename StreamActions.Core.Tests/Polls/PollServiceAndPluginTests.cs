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
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Commands;
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Messaging;
using StreamActions.Core.Moderation;
using StreamActions.Core.Permissions;
using StreamActions.Core.Polls;
using StreamActions.Core.Scripting;
using StreamActions.Core.Templates;
using StreamActions.Core.Workspaces;
using System.Diagnostics.CodeAnalysis;
using Xunit;

namespace StreamActions.Core.Tests.Polls;

/// <summary>
/// Comprehensive unit tests for <see cref="PollService"/>, <see cref="PollActiveEngagementContributor"/>,
/// <see cref="PollAutoCloseParticipant"/>, <see cref="PollCustomCommandTriggerProvider"/>,
/// <see cref="PollCustomCommandVoteInterceptor"/>, <see cref="PollBareChatVoteInterceptor"/>,
/// <see cref="VoteCommandHandler"/>, <see cref="PollCommandHandler"/>, and <see cref="PollsPlugin"/>.
/// </summary>
public sealed class PollServiceAndPluginTests
{
    #region OpenAsync

    /// <summary>
    /// Verifies that <see cref="PollService.OpenAsync"/> enforces <see cref="WorkspaceEngagementSettings.MaxActivePolls"/>,
    /// maintains at most one active primary poll per workspace, and restricts <c>RequireCommandToVote == false</c>
    /// to the active <c>IsPrimary</c> single-choice (<c>MaxChoices == 1</c>) poll.
    /// </summary>
    [Fact]
    [Trait("Member", "OpenAsync")]
    public async Task OpenAsyncWhenMultiplePollsOpenedEnforcesMaxActivePrimaryAndBareChatRestrictions()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        InMemoryPollStore pollStore = new();
        InMemoryEngagementSettingsStore settingsStore = new(new WorkspaceEngagementSettings
        {
            WorkspaceId = workspaceId,
            MaxActivePolls = 2,
        });
        PollService service = new(pollStore, settingsStore, timeProvider: fakeTime);

        WorkspacePoll p1 = await service.CreateDraftAsync(new PollDraft(
            workspaceId,
            "Poll One",
            RequireCommandToVote: false,
            Options: ["Yes", "No"]), ct);
        WorkspacePoll p2 = await service.CreateDraftAsync(new PollDraft(
            workspaceId,
            "Poll Two",
            RequireCommandToVote: false,
            Options: ["A", "B"]), ct);
        WorkspacePoll p3 = await service.CreateDraftAsync(new PollDraft(
            workspaceId,
            "Poll Three",
            Options: ["X", "Y"]), ct);
        WorkspacePoll multiBare = await service.CreateDraftAsync(new PollDraft(
            workspaceId,
            "Multi Bare",
            RequireCommandToVote: false,
            MaxChoices: 2,
            Options: ["1", "2", "3"]), ct);

        // First poll auto-promotes to primary so RequireCommandToVote == false is valid.
        WorkspacePoll opened1 = await service.OpenAsync(workspaceId, p1.Id, cancellationToken: ct);
        _ = opened1.IsPrimary.Should().BeTrue();
        _ = opened1.RequireCommandToVote.Should().BeFalse();

        // Non-primary poll cannot use RequireCommandToVote == false.
        Func<Task> openNonPrimaryBare = async () =>
            _ = await service.OpenAsync(workspaceId, p2.Id, setAsPrimary: false, cancellationToken: ct).ConfigureAwait(false);
        _ = await openNonPrimaryBare.Should().ThrowAsync<InvalidOperationException>().WithMessage("*primary single-choice*");

        // Multi-choice poll cannot use RequireCommandToVote == false even when promoted to primary.
        Func<Task> openMultiBare = async () =>
            _ = await service.OpenAsync(workspaceId, multiBare.Id, setAsPrimary: true, cancellationToken: ct).ConfigureAwait(false);
        _ = await openMultiBare.Should().ThrowAsync<InvalidOperationException>().WithMessage("*primary single-choice*");

        // Opening p2 as primary demotes p1 and resets p1.RequireCommandToVote = true.
        WorkspacePoll opened2 = await service.OpenAsync(workspaceId, p2.Id, setAsPrimary: true, cancellationToken: ct);
        _ = opened2.IsPrimary.Should().BeTrue();
        WorkspacePoll? reloaded1 = await service.GetByIdAsync(workspaceId, p1.Id, cancellationToken: ct);
        _ = reloaded1!.IsPrimary.Should().BeFalse();
        _ = reloaded1.RequireCommandToVote.Should().BeTrue();

        // Third active poll hits MaxActivePolls = 2.
        Func<Task> openThird = async () =>
            _ = await service.OpenAsync(workspaceId, p3.Id, cancellationToken: ct).ConfigureAwait(false);
        _ = await openThird.Should().ThrowAsync<InvalidOperationException>().WithMessage("*maximum of 2*");
    }

    #endregion

    #region CustomCommandCollision

    /// <summary>
    /// Verifies that <see cref="PollService"/> and <see cref="PollCustomCommandTriggerProvider"/> validate
    /// <see cref="WorkspacePoll.CustomVotingCommand"/> against built-in commands, custom commands and aliases,
    /// ClearScript registered commands, and other polls in the workspace.
    /// </summary>
    [Fact]
    [Trait("Member", "CreateDraftAsync")]
    public async Task CustomVotingCommandWhenCollidingWithBuiltInCustomScriptOrOtherPollThrowsInvalidOperationException()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        InMemoryPollStore pollStore = new();

        BuiltInCommandRegistry builtInRegistry = new([new VoteCommandHandler(), new PollCommandHandler()]);
        InMemoryCommandRepository customRepo = new(workspaceId,
        [
            new CustomCommand
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                Trigger = "!ping",
                AliasesJson = "[\"pong\"]",
                RoutineJson = "{}",
                IsEnabled = true,
            },
        ]);
        InMemoryScriptStore scriptStore = new(workspaceId,
        [
            new WorkspaceScript
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                Path = "/scripts/vote_ext.js",
                RegisteredCommands =
                {
                    new ScriptCommandRegistration("scriptvote"),
                },
            },
        ]);

        PollCustomCommandTriggerProvider triggerProvider = new(pollStore);
        WorkspaceCommandCollisionChecker collisionChecker = new(
            builtInRegistry,
            customRepo,
            scriptStore,
            [triggerProvider]);

        PollService service = new(pollStore, collisionChecker: collisionChecker);

        // Collides with built-in ("vote" and "bot").
        Func<Task> collideBuiltIn = async () => _ = await service.CreateDraftAsync(
            new PollDraft(workspaceId, "BuiltIn Collision", CustomVotingCommand: "!vote", Options: ["A", "B"]), ct).ConfigureAwait(false);
        _ = await collideBuiltIn.Should().ThrowAsync<InvalidOperationException>().WithMessage("*BuiltIn*");

        // Collides with custom command and alias ("!pong").
        Func<Task> collideCustom = async () => _ = await service.CreateDraftAsync(
            new PollDraft(workspaceId, "Custom Collision", CustomVotingCommand: "pong", Options: ["A", "B"]), ct).ConfigureAwait(false);
        _ = await collideCustom.Should().ThrowAsync<InvalidOperationException>().WithMessage("*CustomCommandAlias*");

        // Collides with ClearScript registered command ("scriptvote").
        Func<Task> collideScript = async () => _ = await service.CreateDraftAsync(
            new PollDraft(workspaceId, "Script Collision", CustomVotingCommand: "!ScriptVote", Options: ["A", "B"]), ct).ConfigureAwait(false);
        _ = await collideScript.Should().ThrowAsync<InvalidOperationException>().WithMessage("*Script*");

        // Valid unique custom command succeeds, normalizes to lowercase without '!'.
        WorkspacePoll first = await service.CreateDraftAsync(
            new PollDraft(workspaceId, "Poll One", CustomVotingCommand: "!Poll1", Options: ["A", "B"]), ct);
        _ = first.CustomVotingCommand.Should().Be("poll1");

        // Updating the same poll with its own command is permitted (excludeEntityId).
        WorkspacePoll updatedFirst = await service.UpdateAsync(
            workspaceId,
            first.Id,
            new PollDraft(workspaceId, "Poll One Updated", CustomVotingCommand: "poll1", Options: ["A", "B"]),
            ct);
        _ = updatedFirst.CustomVotingCommand.Should().Be("poll1");

        // Creating a second poll with "!poll1" collides with the first poll via PollCustomCommandTriggerProvider.
        Func<Task> collideOtherPoll = async () => _ = await service.CreateDraftAsync(
            new PollDraft(workspaceId, "Poll Two", CustomVotingCommand: "poll1", Options: ["C", "D"]), ct).ConfigureAwait(false);
        _ = await collideOtherPoll.Should().ThrowAsync<InvalidOperationException>().WithMessage("*Poll*");
    }

    #endregion

    #region CastVoteFromInputAsync

    /// <summary>
    /// Verifies that numeric option numbers strictly take priority over option text labels
    /// (for example, options <c>#1 - 2</c> and <c>#2 - 4</c>: voting <c>"2"</c> selects option <c>#2</c>, never <c>#1</c>).
    /// </summary>
    [Fact]
    [Trait("Member", "CastVoteFromInputAsync")]
    public async Task CastVoteFromInputAsyncWhenOptionLabelsAreNumbersPrioritizesOptionNumberOverOptionText()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        InMemoryPollStore pollStore = new();
        PollService service = new(pollStore);

        WorkspacePoll poll = await service.CreateDraftAsync(new PollDraft(
            workspaceId,
            "Numeric Label Priority",
            AllowOptionTextVoting: true,
            Options: ["2", "4"]), ct);
        _ = await service.OpenAsync(workspaceId, poll.Id, cancellationToken: ct);

        // Voting "2" MUST select option #2 ("4"), never option #1 ("2").
        PollVoteResult voteTwo = await service.CastVoteFromInputAsync(new PollVoteFromInputRequest(
            workspaceId, poll.Id, "2", "twitch", "u1", "UserOne"), ct);
        _ = voteTwo.Succeeded.Should().BeTrue();
        _ = voteTwo.SelectedOptions.Should().ContainSingle(static o => o.OptionNumber == 2 && o.Label == "4");

        // Voting "4" (not a valid option number) falls back to exact text match -> option #2 ("4").
        PollVoteResult voteFour = await service.CastVoteFromInputAsync(new PollVoteFromInputRequest(
            workspaceId, poll.Id, "4", "twitch", "u2", "UserTwo"), ct);
        _ = voteFour.Succeeded.Should().BeTrue();
        _ = voteFour.SelectedOptions.Should().ContainSingle(static o => o.OptionNumber == 2 && o.Label == "4");
    }

    /// <summary>
    /// Verifies multi-choice input splitting on spaces and commas, deduplicating repeated selections BEFORE
    /// enforcing <see cref="WorkspacePoll.MaxChoices"/>, disabling option-text matching when spaces are present,
    /// and rejecting bare chat votes for multi-choice polls.
    /// </summary>
    [Fact]
    [Trait("Member", "CastVoteFromInputAsync")]
    public async Task CastVoteFromInputAsyncWhenMultiChoiceSplitsDedupesBeforeLimitDisablesSpacedTextAndRejectsBareChat()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        InMemoryPollStore pollStore = new();
        PollService service = new(pollStore);

        WorkspacePoll poll = await service.CreateDraftAsync(new PollDraft(
            workspaceId,
            "Multi Choice Poll",
            MaxChoices: 2,
            AllowOptionTextVoting: true,
            AllowVoteChange: true,
            Options: ["Red Dead", "Mario Kart", "Halo"]), ct);
        _ = await service.OpenAsync(workspaceId, poll.Id, cancellationToken: ct);

        // Space-delimited "1 3".
        PollVoteResult spaceVote = await service.CastVoteFromInputAsync(new PollVoteFromInputRequest(
            workspaceId, poll.Id, "1 3", "twitch", "u1", "Alice"), ct);
        _ = spaceVote.Succeeded.Should().BeTrue();
        _ = spaceVote.SelectedOptions!.Select(static o => o.OptionNumber).Should().Equal(1, 3);

        // Comma-delimited "1,3" and "1, 3" with duplicate "1, 1, 2" (deduplicated to 2 <= MaxChoices).
        PollVoteResult dedupVote = await service.CastVoteFromInputAsync(new PollVoteFromInputRequest(
            workspaceId, poll.Id, "1, 1, 2", "twitch", "u1", "Alice"), ct);
        _ = dedupVote.Succeeded.Should().BeTrue();
        _ = dedupVote.ReplacedPreviousVote.Should().BeTrue();
        _ = dedupVote.SelectedOptions!.Select(static o => o.OptionNumber).Should().Equal(1, 2);

        // Exceeding MaxChoices after deduplication fails.
        PollVoteResult tooMany = await service.CastVoteFromInputAsync(new PollVoteFromInputRequest(
            workspaceId, poll.Id, "1, 2, 3", "twitch", "u2", "Bob"), ct);
        _ = tooMany.Succeeded.Should().BeFalse();
        _ = tooMany.FailureReason.Should().Be("too_many_choices");

        // Multi-choice chat input with spaces disables option-text matching ("Red Dead").
        PollVoteResult spacedText = await service.CastVoteFromInputAsync(new PollVoteFromInputRequest(
            workspaceId, poll.Id, "Red Dead", "twitch", "u3", "Carol"), ct);
        _ = spacedText.Succeeded.Should().BeFalse();
        _ = spacedText.FailureReason.Should().Be("invalid_vote_option");

        // Multi-choice poll always rejects bare chat votes.
        PollVoteResult bareMulti = await service.CastVoteFromInputAsync(new PollVoteFromInputRequest(
            workspaceId, poll.Id, "1", "twitch", "u3", "Carol", IsBareChatMessage: true), ct);
        _ = bareMulti.Succeeded.Should().BeFalse();
        _ = bareMulti.FailureReason.Should().Be("bare_chat_multi_choice_not_allowed");
    }

    /// <summary>
    /// Verifies <see cref="WorkspacePoll.AllowVoteChange"/> behavior (<c>false</c> rejects repeat vote with
    /// <c>already_voted</c>; <c>true</c> atomically replaces previous selections across single and multi-choice votes),
    /// cross-platform canonical deduplication, and <see cref="EngagementEligibilityRules.AllowedPlatformIds"/> enforcement
    /// across chat and non-chat channels.
    /// </summary>
    [Fact]
    [Trait("Member", "CastVoteByOptionIdsAsync")]
    public async Task CastVoteWhenAllowVoteChangeAndLinkedIdentitiesEnforcesVoteChangeAndSimulcastPlatformScopes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        DateTimeOffset t0 = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        InMemoryPollStore pollStore = new();
        InMemoryViewerProfileStore profileStore = new(fakeTime);
        InMemoryPermissionStore permissionStore = new();

        Guid linkedProfileId = Guid.CreateVersion7();
        profileStore.SeedCanonicalProfile(new WorkspaceViewerProfile
        {
            Id = linkedProfileId,
            WorkspaceId = workspaceId,
            LastKnownLogin = "linked",
            LastKnownDisplayName = "Linked",
            Points = 100,
            UpdatedAtUtc = t0,
            Identities =
            {
                new WorkspaceViewerIdentity { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, ViewerProfileId = linkedProfileId, PlatformId = "twitch", PlatformUserId = "tw-1", DisplayName = "Linked", IsPrimary = true, LinkedAtUtc = t0 },
                new WorkspaceViewerIdentity { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, ViewerProfileId = linkedProfileId, PlatformId = "discord", PlatformUserId = "dc-1", DisplayName = "Linked", IsPrimary = false, LinkedAtUtc = t0 },
            },
        });
        profileStore.SeedProfile(new ViewerLoyaltyProfile(Guid.CreateVersion7(), workspaceId, "youtube", "yt-only", "yt", "YtOnly", 50, 0, 0, t0));

        EngagementEligibilityEvaluator evaluator = new(permissionStore, viewerProfileStore: profileStore);
        PollService service = new(pollStore, eligibilityEvaluator: evaluator, profileStore: profileStore, timeProvider: fakeTime);

        WorkspacePoll lockedChangePoll = await service.CreateDraftAsync(new PollDraft(
            workspaceId,
            "No Vote Change + Twitch/Discord",
            AllowVoteChange: false,
            EligibilityRules: new EngagementEligibilityRules(AllowEveryone: true, AllowedPlatformIds: ["twitch", "discord"]),
            Options: ["Option A", "Option B"]), ct);
        _ = await service.OpenAsync(workspaceId, lockedChangePoll.Id, cancellationToken: ct);

        Guid optAId = lockedChangePoll.Options.First(static o => o.OptionNumber == 1).Id;
        Guid optBId = lockedChangePoll.Options.First(static o => o.OptionNumber == 2).Id;

        // Linked viewer votes on Twitch.
        PollVoteResult firstVote = await service.CastVoteFromInputAsync(new PollVoteFromInputRequest(
            workspaceId, lockedChangePoll.Id, "Option A", "twitch", "tw-1", "Linked"), ct);
        _ = firstVote.Succeeded.Should().BeTrue();

        // Same canonical viewer voting on linked Discord via portal fails with already_voted.
        PollVoteResult repeatLinked = await service.CastVoteByOptionIdsAsync(new PollVoteByOptionIdsRequest(
            workspaceId, lockedChangePoll.Id, [optBId], "discord", "dc-1", "Linked", IsNonChatChannel: true), ct);
        _ = repeatLinked.Succeeded.Should().BeFalse();
        _ = repeatLinked.FailureReason.Should().Be("already_voted");

        // YouTube chat user is blocked by AllowedPlatformIds.
        PollVoteResult ytChatBlocked = await service.CastVoteFromInputAsync(new PollVoteFromInputRequest(
            workspaceId, lockedChangePoll.Id, "1", "youtube", "yt-only", "YtOnly", IsNonChatChannel: false), ct);
        _ = ytChatBlocked.Succeeded.Should().BeFalse();
        _ = ytChatBlocked.FailureReason.Should().Be("platform_not_allowed");

        // Unlinked YouTube user via non-chat Portal lacks linked twitch/discord identity.
        PollVoteResult ytPortalBlocked = await service.CastVoteByOptionIdsAsync(new PollVoteByOptionIdsRequest(
            workspaceId, lockedChangePoll.Id, [optAId], "portal", "yt-only", "YtOnly", IsNonChatChannel: true,
            ViewerProfileId: await profileStore.ResolveProfileIdAsync(workspaceId, "youtube", "yt-only", ct)), ct);
        _ = ytPortalBlocked.Succeeded.Should().BeFalse();
        _ = ytPortalBlocked.FailureReason.Should().Be("linked_platform_required");

        // Linked Twitch+Discord user voting via Portal (IsNonChatChannel = true) succeeds when AllowVoteChange == true!
        WorkspacePoll changePoll = await service.CreateDraftAsync(new PollDraft(
            workspaceId,
            "Changeable Multi",
            AllowVoteChange: true,
            MaxChoices: 2,
            EligibilityRules: new EngagementEligibilityRules(AllowEveryone: true, AllowedPlatformIds: ["twitch", "discord"]),
            Options: ["One", "Two", "Three"]), ct);
        _ = await service.OpenAsync(workspaceId, changePoll.Id, setAsPrimary: false, cancellationToken: ct);
        Guid c1 = changePoll.Options.First(static o => o.OptionNumber == 1).Id;
        Guid c2 = changePoll.Options.First(static o => o.OptionNumber == 2).Id;
        Guid c3 = changePoll.Options.First(static o => o.OptionNumber == 3).Id;

        PollVoteResult portalInitial = await service.CastVoteByOptionIdsAsync(new PollVoteByOptionIdsRequest(
            workspaceId, changePoll.Id, [c1, c2], "portal", "portal-u1", "Linked", IsNonChatChannel: true, ViewerProfileId: linkedProfileId), ct);
        _ = portalInitial.Succeeded.Should().BeTrue();

        PollVoteResult portalReplaced = await service.CastVoteByOptionIdsAsync(new PollVoteByOptionIdsRequest(
            workspaceId, changePoll.Id, [c2, c3], "discord", "dc-1", "Linked", IsNonChatChannel: true), ct);
        _ = portalReplaced.Succeeded.Should().BeTrue();
        _ = portalReplaced.ReplacedPreviousVote.Should().BeTrue();

        PollResultsSnapshot? results = await service.GetPollResultsAsync(workspaceId, changePoll.Id, includeHiddenResults: true, cancellationToken: ct);
        _ = results!.TotalVotes.Should().Be(2);
        _ = results.TotalVoters.Should().Be(1);
        _ = results.Options.First(static o => o.OptionNumber == 1).VoteCount.Should().Be(0);
        _ = results.Options.First(static o => o.OptionNumber == 2).VoteCount.Should().Be(1);
        _ = results.Options.First(static o => o.OptionNumber == 3).VoteCount.Should().Be(1);
    }

    #endregion

    #region ResultsVisibilityAndClone

    /// <summary>
    /// Verifies <see cref="PollService.GetPollResultsAsync"/> visibility gating (<c>Live</c>, <c>AfterVoting</c>,
    /// <c>AfterClose</c>, and <c>includeHiddenResults: true</c> for moderators/overlays) plus
    /// <see cref="PollService.BuildCloneDraftAsync"/> zero-write unsaved Draft cloning.
    /// </summary>
    [Fact]
    [Trait("Member", "GetPollResultsAsync")]
    public async Task ResultsVisibilityAndBuildCloneDraftAsyncEnforcesViewerVisibilityAndZeroWriteClone()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 2, 14, 0, 0, TimeSpan.Zero));
        InMemoryPollStore pollStore = new();
        PollService service = new(pollStore, timeProvider: fakeTime);

        WorkspacePoll afterVotingPoll = await service.CreateDraftAsync(new PollDraft(
            workspaceId,
            "After Voting Poll",
            CustomVotingCommand: "vpoll",
            ResultsVisibility: PollResultsVisibility.AfterVoting,
            DisplayType: PollDisplayType.PieChart,
            ShowVoteCount: true,
            ShowVotePercent: false,
            AutoCloseDurationSeconds: 300,
            WarningBeforeCloseSeconds: 30,
            AnnounceOnAutoClose: true,
            Options: ["Cats", "Dogs"]), ct);
        _ = await service.OpenAsync(workspaceId, afterVotingPoll.Id, cancellationToken: ct);

        _ = await service.CastVoteFromInputAsync(new PollVoteFromInputRequest(
            workspaceId, afterVotingPoll.Id, "1", "twitch", "voter1", "Voter1"), ct);

        // Non-voter cannot see tallies while AfterVoting poll is Open.
        PollResultsSnapshot? nonVoterView = await service.GetPollResultsAsync(
            workspaceId, afterVotingPoll.Id, includeHiddenResults: false, platformId: "twitch", platformUserId: "nonvoter", cancellationToken: ct);
        _ = nonVoterView!.ResultsVisible.Should().BeFalse();
        _ = nonVoterView.ViewerHasVoted.Should().BeFalse();
        _ = nonVoterView.TotalVotes.Should().Be(0);
        _ = nonVoterView.Options.Should().OnlyContain(static o => o.VoteCount == 0);

        // Voter CAN see tallies under AfterVoting.
        PollResultsSnapshot? voterView = await service.GetPollResultsAsync(
            workspaceId, afterVotingPoll.Id, includeHiddenResults: false, platformId: "twitch", platformUserId: "voter1", cancellationToken: ct);
        _ = voterView!.ResultsVisible.Should().BeTrue();
        _ = voterView.ViewerHasVoted.Should().BeTrue();
        _ = voterView.TotalVotes.Should().Be(1);
        _ = voterView.Options.First(static o => o.OptionNumber == 1).VoteCount.Should().Be(1);

        // Moderator/Overlay query (includeHiddenResults: true) always sees full breakdown.
        PollResultsSnapshot? modView = await service.GetPollResultsAsync(
            workspaceId, afterVotingPoll.Id, includeHiddenResults: true, cancellationToken: ct);
        _ = modView!.ResultsVisible.Should().BeTrue();
        _ = modView.DisplayType.Should().Be(PollDisplayType.PieChart);
        _ = modView.ShowVotePercent.Should().BeFalse();

        // AfterClose hides results even from voters until CloseAsync!
        WorkspacePoll afterClosePoll = await service.CreateDraftAsync(new PollDraft(
            workspaceId,
            "After Close Poll",
            ResultsVisibility: PollResultsVisibility.AfterClose,
            DisplayType: PollDisplayType.DonutChart,
            Options: ["Red", "Blue"]), ct);
        _ = await service.OpenAsync(workspaceId, afterClosePoll.Id, setAsPrimary: false, cancellationToken: ct);
        _ = await service.CastVoteFromInputAsync(new PollVoteFromInputRequest(
            workspaceId, afterClosePoll.Id, "1", "twitch", "voter1", "Voter1"), ct);

        PollResultsSnapshot? voterBeforeClose = await service.GetPollResultsAsync(
            workspaceId, afterClosePoll.Id, includeHiddenResults: false, platformId: "twitch", platformUserId: "voter1", cancellationToken: ct);
        _ = voterBeforeClose!.ResultsVisible.Should().BeFalse();

        _ = await service.CloseAsync(workspaceId, afterClosePoll.Id, ct);
        PollResultsSnapshot? viewerAfterClose = await service.GetPollResultsAsync(
            workspaceId, afterClosePoll.Id, includeHiddenResults: false, platformId: "twitch", platformUserId: "nonvoter", cancellationToken: ct);
        _ = viewerAfterClose!.ResultsVisible.Should().BeTrue();
        _ = viewerAfterClose.TotalVotes.Should().Be(1);

        // BuildCloneDraftAsync performs ZERO writes and copies options/settings while clearing timers & votes.
        int writesBeforeClone = pollStore.WriteCount;
        PollDraft clone = await service.BuildCloneDraftAsync(workspaceId, afterVotingPoll.Id, ct);
        _ = pollStore.WriteCount.Should().Be(writesBeforeClone);
        _ = clone.Status.Should().Be(EngagementInstanceStatus.Draft);
        _ = clone.IsPrimary.Should().BeFalse();
        _ = clone.Title.Should().Be("After Voting Poll (Copy)");
        _ = clone.Slug.Should().Be("after-voting-poll-copy");
        _ = clone.Options.Should().Equal("Cats", "Dogs");
        _ = clone.CustomVotingCommand.Should().Be("vpoll");
        _ = clone.ResultsVisibility.Should().Be(PollResultsVisibility.AfterVoting);
        _ = clone.DisplayType.Should().Be(PollDisplayType.PieChart);
        _ = clone.ShowVoteCount.Should().BeTrue();
        _ = clone.ShowVotePercent.Should().BeFalse();
        _ = clone.AutoCloseDurationSeconds.Should().Be(300);
        _ = clone.WarningBeforeCloseSeconds.Should().Be(30);
        _ = clone.ClosesAtUtc.Should().BeNull();
        _ = clone.PausedRemainingSeconds.Should().BeNull();
        _ = clone.CloseWarningSentAtUtc.Should().BeNull();
    }

    #endregion

    #region LockUnlockAndAutoClose

    /// <summary>
    /// Verifies Lock/Unlock countdown pause/resume and <see cref="PollAutoCloseParticipant"/> one-time warning
    /// and auto-close summary announcements strictly scoped to <see cref="EngagementEligibilityRules.AllowedPlatformIds"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "PollAutoCloseParticipant")]
    public async Task LockUnlockAndAutoCloseParticipantPausesResumesAndScopesAnnouncementsToAllowedPlatforms()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        DateTimeOffset t0 = new(2026, 12, 2, 16, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        InMemoryPollStore pollStore = new();
        PollService service = new(pollStore, timeProvider: fakeTime);

        InMemoryWorkspaceStore workspaceStore = new();
        workspaceStore.Platforms[workspaceId] =
        [
            new WorkspacePlatform { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, PlatformId = "twitch", PlatformChannelId = "tw-chan", Role = PlatformRole.Primary },
            new WorkspacePlatform { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, PlatformId = "youtube", PlatformChannelId = "yt-chan", Role = PlatformRole.SimulcastPeer },
        ];

        RecordingOutboundChatDispatcher outbound = new();
        EngagementAnnouncementDispatcher dispatcher = new(outbound, workspaceStore);
        PollAutoCloseParticipant participant = new(pollStore, service, dispatcher);
        using EngagementTimerWorkerHostedService worker = new([participant], fakeTime);

        WorkspacePoll poll = await service.CreateDraftAsync(new PollDraft(
            workspaceId,
            "Scoped Timer Poll",
            AutoCloseDurationSeconds: 100,
            WarningBeforeCloseSeconds: 20,
            AnnounceOnAutoClose: true,
            EligibilityRules: new EngagementEligibilityRules(AllowEveryone: true, AllowedPlatformIds: ["twitch"]),
            Options: ["Pizza", "Tacos"]), ct);
        WorkspacePoll opened = await service.OpenAsync(workspaceId, poll.Id, cancellationToken: ct);
        _ = opened.ClosesAtUtc.Should().Be(t0.AddSeconds(100));

        _ = await service.CastVoteFromInputAsync(new PollVoteFromInputRequest(
            workspaceId, poll.Id, "1", "twitch", "u1", "Alice"), ct);

        // Lock at +30s -> 70s remaining paused.
        fakeTime.Advance(TimeSpan.FromSeconds(30));
        WorkspacePoll locked = await service.LockAsync(workspaceId, poll.Id, ct);
        _ = locked.Status.Should().Be(EngagementInstanceStatus.Locked);
        _ = locked.ClosesAtUtc.Should().BeNull();
        _ = locked.PausedRemainingSeconds.Should().Be(70);

        // Advance 10 minutes while locked; timer stays paused.
        fakeTime.Advance(TimeSpan.FromMinutes(10));
        _ = (await worker.RunTickAsync(ct)).Should().Be(0);

        // Unlock -> resumes 70s countdown.
        WorkspacePoll unlocked = await service.UnlockAsync(workspaceId, poll.Id, ct);
        _ = unlocked.ClosesAtUtc.Should().Be(fakeTime.GetUtcNow().AddSeconds(70));

        // Advance 55s (15s remaining <= 20s warning window) -> sends one-time warning to twitch only.
        fakeTime.Advance(TimeSpan.FromSeconds(55));
        _ = (await worker.RunTickAsync(ct)).Should().Be(1);
        _ = (await worker.RunTickAsync(ct)).Should().Be(0);
        _ = outbound.Messages.Should().ContainSingle(static m => m.PlatformId == "twitch" && m.Message.Contains("closing in", StringComparison.OrdinalIgnoreCase));
        _ = outbound.Messages.Should().NotContain(static m => m.PlatformId == "youtube");

        // Advance 15s -> expires and sends summary announcement to twitch only.
        fakeTime.Advance(TimeSpan.FromSeconds(15));
        _ = (await worker.RunTickAsync(ct)).Should().Be(1);

        WorkspacePoll? closed = await service.GetByIdAsync(workspaceId, poll.Id, cancellationToken: ct);
        _ = closed!.Status.Should().Be(EngagementInstanceStatus.Closed);
        _ = closed.IsPrimary.Should().BeFalse();
        _ = outbound.Messages.Should().Contain(static m =>
            m.PlatformId == "twitch"
            && m.Message.Contains("Pizza", StringComparison.Ordinal)
            && m.Message.Contains("100%", StringComparison.Ordinal));
        _ = outbound.Messages.Should().NotContain(static m => m.PlatformId == "youtube");
    }

    #endregion

    #region ActiveEngagementAndInterceptorsAndCommands

    /// <summary>
    /// Verifies <see cref="PollActiveEngagementContributor"/> blocks identity unlink while a viewer holds
    /// a vote in an <c>Open</c> or <c>Locked</c> poll and unblocks once closed.
    /// </summary>
    [Fact]
    [Trait("Member", "PollActiveEngagementContributor")]
    public async Task ActiveEngagementContributorWhenViewerHasActiveVoteBlocksUnlinkUntilPollClosed()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        Guid profileId = Guid.CreateVersion7();
        InMemoryPollStore pollStore = new();
        PollService service = new(pollStore);
        PollActiveEngagementContributor contributor = new(pollStore);
        ActiveEngagementGuard guard = new([contributor]);

        WorkspacePoll poll = await service.CreateDraftAsync(new PollDraft(workspaceId, "Unlink Guard Poll", Options: ["A", "B"]), ct);
        _ = await service.OpenAsync(workspaceId, poll.Id, cancellationToken: ct);
        _ = await service.CastVoteFromInputAsync(new PollVoteFromInputRequest(
            workspaceId, poll.Id, "1", "twitch", "tw-1", "Alice", ViewerProfileId: profileId), ct);

        ActiveEngagementCheckResult blockedOpen = await guard.EvaluateAsync(workspaceId, profileId, "twitch", "tw-1", ct);
        _ = blockedOpen.IsBlocked.Should().BeTrue();
        _ = blockedOpen.BlockingFeature.Should().Be("poll");

        _ = await service.LockAsync(workspaceId, poll.Id, ct);
        ActiveEngagementCheckResult blockedLocked = await guard.EvaluateAsync(workspaceId, profileId, "twitch", "tw-1", ct);
        _ = blockedLocked.IsBlocked.Should().BeTrue();

        _ = await service.CloseAsync(workspaceId, poll.Id, ct);
        ActiveEngagementCheckResult unblocked = await guard.EvaluateAsync(workspaceId, profileId, "twitch", "tw-1", ct);
        _ = unblocked.IsBlocked.Should().BeFalse();
    }

    /// <summary>
    /// Verifies <see cref="PollsPlugin"/> permission/command registration, <c>!vote</c> (primary and non-primary),
    /// <c>!poll</c> sub-commands, <c>!poll1</c> custom command interception, and bare-chat voting via <see cref="ChatMessagePipeline"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "PollsPlugin")]
    public async Task PollsPluginAndPipelineVotePollCustomCommandAndBareChatDispatchCorrectly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 3, 18, 0, 0, TimeSpan.Zero));
        InMemoryPollStore pollStore = new();
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        PollService service = new(pollStore, eventBus: eventBus, timeProvider: fakeTime);
        RecordingOutboundChatDispatcher outbound = new();

        PermissionRegistry permissionRegistry = new();
        BuiltInCommandRegistry commandRegistry = new();
        VoteCommandHandler voteHandler = new(service);
        PollCommandHandler pollHandler = new(service, scopeFactory: null, permissionService: null);
        PollsPlugin plugin = new(voteHandler, pollHandler);

        ServiceCollection services = new();
        _ = services.AddSingleton<IPollService>(service);
        _ = services.AddSingleton<IBuiltInCommandRegistry>(commandRegistry);
        _ = services.AddSingleton<IPermissionRegistry>(permissionRegistry);
        using ServiceProvider sp = services.BuildServiceProvider();

        await plugin.InitializeAsync(new TestPluginContext(sp), ct);

        _ = permissionRegistry.GetByKey(PollsPlugin.UiPollsViewPermissionKey).Should().NotBeNull();
        _ = permissionRegistry.GetByKey(PollsPlugin.UiPollsManagePermissionKey).Should().NotBeNull();
        _ = commandRegistry.ResolveByCommandId("bot.vote").Should().NotBeNull();
        _ = commandRegistry.ResolveByCommandId("bot.poll").Should().NotBeNull();

        // Create Primary bare-chat-enabled single-choice poll and Non-Primary custom-command poll "!poll1".
        WorkspacePoll primaryPoll = await service.CreateDraftAsync(new PollDraft(
            workspaceId,
            "Primary Bare Poll",
            Slug: "primary-bare",
            RequireCommandToVote: false,
            Options: ["Stay", "Go"]), ct);
        _ = await service.OpenAsync(workspaceId, primaryPoll.Id, setAsPrimary: true, cancellationToken: ct);

        WorkspacePoll secondaryPoll = await service.CreateDraftAsync(new PollDraft(
            workspaceId,
            "Secondary Poll",
            Slug: "secondary",
            CustomVotingCommand: "poll1",
            Options: ["Morning", "Evening"]), ct);
        _ = await service.OpenAsync(workspaceId, secondaryPoll.Id, setAsPrimary: false, cancellationToken: ct);

        TagRegistry tagRegistry = new();
        using CommandAstCache astCache = new(tagRegistry);
        using CommandDispatcher dispatcher = new(
            commandRegistry,
            astCache,
            new CommandCooldownTracker(fakeTime),
            tagRegistry,
            permissionService: null,
            timeProvider: fakeTime,
            outboundDispatcher: outbound,
            serviceProvider: sp);
        InMemoryModerationService allowAllModeration = new();
        RecordingKeywordService keywordService = new();

        ChatMessagePipeline pipeline = new(
            allowAllModeration,
            commandDispatcher: dispatcher,
            keywordListenerService: keywordService,
            outboundDispatcher: outbound,
            timeProvider: fakeTime,
            bareChatInterceptors:
            [
                new PollCustomCommandVoteInterceptor(service, outbound),
                new PollBareChatVoteInterceptor(service),
            ]);

        // 1. Bare chat exact match "2" votes on primaryPoll without hitting keyword listener.
        ChatMessagePipelineResult bareResult = await pipeline.ProcessChatMessageAsync(
            CreateChatMessage(workspaceId, "twitch", "u1", "Alice", "2", PlatformUserDesignations.None),
            cancellationToken: ct);
        _ = bareResult.ConsumedByInterceptor.Should().BeTrue();
        _ = keywordService.SeenMessages.Should().BeEmpty();

        // 2. Unrelated bare chat "hello" is NOT consumed by bare vote interceptor and reaches keyword listener.
        ChatMessagePipelineResult chatResult = await pipeline.ProcessChatMessageAsync(
            CreateChatMessage(workspaceId, "twitch", "u1", "Alice", "hello", PlatformUserDesignations.None),
            cancellationToken: ct);
        _ = chatResult.ConsumedByInterceptor.Should().BeFalse();
        _ = keywordService.SeenMessages.Should().ContainSingle(static m => m == "hello");

        // 3. Bare "!2" starting with '!' is NOT treated as a bare vote.
        ChatMessagePipelineResult bangResult = await pipeline.ProcessChatMessageAsync(
            CreateChatMessage(workspaceId, "twitch", "u2", "Bob", "!2", PlatformUserDesignations.None),
            cancellationToken: ct);
        _ = bangResult.ConsumedByInterceptor.Should().BeFalse();

        // 4. Standalone custom voting command "!poll1 2" intercepts and votes on secondaryPoll!
        ChatMessagePipelineResult customVoteResult = await pipeline.ProcessChatMessageAsync(
            CreateChatMessage(workspaceId, "twitch", "u2", "Bob", "!poll1 2", PlatformUserDesignations.None),
            cancellationToken: ct);
        _ = customVoteResult.ConsumedByInterceptor.Should().BeTrue();
        _ = outbound.Messages.Should().Contain(static m => m.Message.Contains("Evening", StringComparison.Ordinal));

        // 5. Built-in "!vote secondary 1" votes on non-primary secondaryPoll by slug!
        ChatMessagePipelineResult explicitVoteResult = await pipeline.ProcessChatMessageAsync(
            CreateChatMessage(workspaceId, "youtube", "u3", "Carol", "!vote secondary 1", PlatformUserDesignations.None),
            cancellationToken: ct);
        _ = explicitVoteResult.CommandDispatch!.Status.Should().Be(CommandDispatchStatus.Executed);

        // 6. Built-in "!vote Stay" votes on primaryPoll!
        ChatMessagePipelineResult primaryVoteResult = await pipeline.ProcessChatMessageAsync(
            CreateChatMessage(workspaceId, "twitch", "u4", "Dave", "!vote Stay", PlatformUserDesignations.None),
            cancellationToken: ct);
        _ = primaryVoteResult.CommandDispatch!.Status.Should().Be(CommandDispatchStatus.Executed);

        PollResultsSnapshot? primaryResults = await service.GetPollResultsAsync(workspaceId, primaryPoll.Id, includeHiddenResults: true, cancellationToken: ct);
        _ = primaryResults!.TotalVotes.Should().Be(2);
        _ = primaryResults.Options.First(static o => o.OptionNumber == 1).VoteCount.Should().Be(1);
        _ = primaryResults.Options.First(static o => o.OptionNumber == 2).VoteCount.Should().Be(1);

        PollResultsSnapshot? secondaryResults = await service.GetPollResultsAsync(workspaceId, secondaryPoll.Id, includeHiddenResults: true, cancellationToken: ct);
        _ = secondaryResults!.TotalVotes.Should().Be(2);

        // 7. "!poll results" and "!poll secondary close" (Broadcaster permitted, Viewer denied).
        ChatMessagePipelineResult deniedClose = await pipeline.ProcessChatMessageAsync(
            CreateChatMessage(workspaceId, "twitch", "u1", "Alice", "!poll secondary close", PlatformUserDesignations.None),
            cancellationToken: ct);
        _ = deniedClose.CommandDispatch!.Status.Should().Be(CommandDispatchStatus.PermissionDenied);

        ChatMessagePipelineResult modResults = await pipeline.ProcessChatMessageAsync(
            CreateChatMessage(workspaceId, "twitch", "mod1", "Mod", "!poll results", PlatformUserDesignations.Moderator),
            cancellationToken: ct);
        _ = modResults.CommandDispatch!.Status.Should().Be(CommandDispatchStatus.Executed);
        _ = outbound.Messages.Should().Contain(static m => m.Message.Contains("Primary Bare Poll", StringComparison.Ordinal));

        ChatMessagePipelineResult allowedClose = await pipeline.ProcessChatMessageAsync(
            CreateChatMessage(workspaceId, "twitch", "broadcaster", "Streamer", "!poll secondary close", PlatformUserDesignations.Broadcaster),
            cancellationToken: ct);
        _ = allowedClose.CommandDispatch!.Status.Should().Be(CommandDispatchStatus.Executed);
        _ = (await service.GetByIdAsync(workspaceId, secondaryPoll.Id, cancellationToken: ct))!.Status.Should().Be(EngagementInstanceStatus.Closed);
    }

    /// <summary>
    /// Verifies that <see cref="PollService"/> publishes <see cref="PollUpdatedEvent"/> containing display settings and option tallies.
    /// </summary>
    [Fact]
    [Trait("Member", "PollUpdatedEvent")]
    public async Task PollServiceWhenVotingPublishesPollUpdatedEventWithDisplayMetadataAndTallies()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        InMemoryPollStore pollStore = new();
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        PollService service = new(pollStore, eventBus: eventBus);

        TaskCompletionSource<PollUpdatedEvent> votedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable sub = eventBus.Subscribe<PollUpdatedEvent>((evt, cancellationToken) =>
        {
            if (string.Equals(evt.EventType, "Voted", StringComparison.Ordinal))
            {
                _ = votedTcs.TrySetResult(evt);
            }

            return ValueTask.CompletedTask;
        });

        WorkspacePoll poll = await service.CreateDraftAsync(new PollDraft(
            workspaceId,
            "Event Test Poll",
            ResultsVisibility: PollResultsVisibility.AfterVoting,
            DisplayType: PollDisplayType.DonutChart,
            ShowVoteCount: false,
            ShowVotePercent: true,
            Options: ["One", "Two"]), ct);
        _ = await service.OpenAsync(workspaceId, poll.Id, cancellationToken: ct);
        _ = await service.CastVoteFromInputAsync(new PollVoteFromInputRequest(
            workspaceId, poll.Id, "1", "twitch", "u1", "Alice"), ct);

        PollUpdatedEvent received = await votedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        _ = received.PollId.Should().Be(poll.Id);
        _ = received.ResultsVisibility.Should().Be(PollResultsVisibility.AfterVoting);
        _ = received.DisplayType.Should().Be(PollDisplayType.DonutChart);
        _ = received.ShowVoteCount.Should().BeFalse();
        _ = received.ShowVotePercent.Should().BeTrue();
        _ = received.TotalVotes.Should().Be(1);
        _ = received.Options.First(static o => o.OptionNumber == 1).VotePercent.Should().Be(100.0);
    }

    #endregion

    /// <summary>
    /// Creates an inbound test <see cref="IChatMessage"/>.
    /// </summary>
    private static StubChatMessage CreateChatMessage(
        Guid workspaceId,
        string platformId,
        string userId,
        string displayName,
        string rawText,
        PlatformUserDesignations designations) =>
        new(workspaceId, platformId, userId, displayName, rawText, designations);

    /// <summary>
    /// In-memory <see cref="IPollStore"/> test double with write counter.
    /// </summary>
    private sealed class InMemoryPollStore : IPollStore
    {
        /// <summary>
        /// Stored polls keyed by identifier.
        /// </summary>
        private readonly Dictionary<Guid, WorkspacePoll> _polls = [];

        /// <summary>
        /// Gets the count of mutating persistence calls.
        /// </summary>
        public int WriteCount { get; private set; }

        /// <inheritdoc/>
        public ValueTask<WorkspacePoll?> GetByIdAsync(Guid workspaceId, Guid pollId, bool includeDetails = true, CancellationToken cancellationToken = default)
        {
            WorkspacePoll? poll = this._polls.Values.FirstOrDefault(p => p.WorkspaceId == workspaceId && p.Id == pollId);
            return ValueTask.FromResult(poll is null ? null : ClonePoll(poll, includeDetails));
        }

        /// <inheritdoc/>
        public ValueTask<WorkspacePoll?> GetBySlugAsync(Guid workspaceId, string slug, bool includeDetails = true, CancellationToken cancellationToken = default)
        {
            string normalized = EngagementSlugHelper.NormalizeSlug(slug, "poll");
            WorkspacePoll? poll = this._polls.Values.FirstOrDefault(p => p.WorkspaceId == workspaceId && string.Equals(p.Slug, normalized, StringComparison.OrdinalIgnoreCase));
            return ValueTask.FromResult(poll is null ? null : ClonePoll(poll, includeDetails));
        }

        /// <inheritdoc/>
        public ValueTask<WorkspacePoll?> GetPrimaryActiveAsync(Guid workspaceId, bool includeDetails = true, CancellationToken cancellationToken = default)
        {
            WorkspacePoll? poll = this._polls.Values.FirstOrDefault(p =>
                p.WorkspaceId == workspaceId
                && p.IsPrimary
                && (p.Status is EngagementInstanceStatus.Open or EngagementInstanceStatus.Locked));
            return ValueTask.FromResult(poll is null ? null : ClonePoll(poll, includeDetails));
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspacePoll>> ListByWorkspaceAsync(Guid workspaceId, bool includeClosed = true, bool includeDetails = true, CancellationToken cancellationToken = default)
        {
            IReadOnlyList<WorkspacePoll> result = [.. this._polls.Values
                .Where(p => p.WorkspaceId == workspaceId && (includeClosed || p.Status != EngagementInstanceStatus.Closed))
                .OrderByDescending(static p => p.IsPrimary)
                .ThenBy(static p => p.Status)
                .ThenByDescending(static p => p.CreatedAtUtc)
                .Select(p => ClonePoll(p, includeDetails))];
            return ValueTask.FromResult(result);
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<string>> GetExistingSlugsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<string>>([.. this._polls.Values.Where(p => p.WorkspaceId == workspaceId).Select(static p => p.Slug)]);

        /// <inheritdoc/>
        public ValueTask<int> CountActiveAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._polls.Values.Count(p => p.WorkspaceId == workspaceId && (p.Status is EngagementInstanceStatus.Open or EngagementInstanceStatus.Locked)));

        /// <inheritdoc/>
        public ValueTask<WorkspacePoll> UpsertPollAsync(WorkspacePoll poll, bool replaceOptions = false, CancellationToken cancellationToken = default)
        {
            this.WriteCount++;
            if (poll.IsPrimary && (poll.Status is EngagementInstanceStatus.Open or EngagementInstanceStatus.Locked))
            {
                foreach (WorkspacePoll other in this._polls.Values.Where(p => p.WorkspaceId == poll.WorkspaceId && p.Id != poll.Id && p.IsPrimary && (p.Status is EngagementInstanceStatus.Open or EngagementInstanceStatus.Locked)))
                {
                    other.IsPrimary = false;
                    other.RequireCommandToVote = true;
                }
            }

            WorkspacePoll stored = ClonePoll(poll, includeDetails: false);
            if (this._polls.TryGetValue(poll.Id, out WorkspacePoll? existing))
            {
                if (replaceOptions)
                {
                    foreach (WorkspacePollOption o in poll.Options)
                    {
                        stored.Options.Add(CloneOption(o));
                    }
                }
                else
                {
                    foreach (WorkspacePollOption o in existing.Options)
                    {
                        stored.Options.Add(CloneOption(o));
                    }
                }

                foreach (WorkspacePollVote v in existing.Votes)
                {
                    stored.Votes.Add(CloneVote(v));
                }
            }
            else
            {
                foreach (WorkspacePollOption o in poll.Options)
                {
                    stored.Options.Add(CloneOption(o));
                }
            }

            this._polls[poll.Id] = stored;
            return ValueTask.FromResult(ClonePoll(stored, includeDetails: true));
        }

        /// <inheritdoc/>
        public ValueTask<WorkspacePoll?> SetPrimaryAsync(Guid workspaceId, Guid pollId, DateTimeOffset updatedAtUtc, CancellationToken cancellationToken = default)
        {
            this.WriteCount++;
            if (!this._polls.TryGetValue(pollId, out WorkspacePoll? target) || target.WorkspaceId != workspaceId)
            {
                return ValueTask.FromResult<WorkspacePoll?>(null);
            }

            foreach (WorkspacePoll other in this._polls.Values.Where(p => p.WorkspaceId == workspaceId && p.Id != pollId))
            {
                other.IsPrimary = false;
                other.RequireCommandToVote = true;
            }

            target.IsPrimary = true;
            target.UpdatedAtUtc = updatedAtUtc;
            return ValueTask.FromResult<WorkspacePoll?>(ClonePoll(target, includeDetails: true));
        }

        /// <inheritdoc/>
        public ValueTask ReplaceViewerVotesAsync(Guid pollId, Guid viewerProfileId, string platformId, string platformUserId, IReadOnlyList<WorkspacePollVote> newVotes, CancellationToken cancellationToken = default)
        {
            this.WriteCount++;
            WorkspacePoll poll = this._polls[pollId];
            List<WorkspacePollVote> toRemove = [.. poll.Votes.Where(v =>
                v.ViewerProfileId == viewerProfileId
                || (string.Equals(v.PlatformId, platformId, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(v.PlatformUserId, platformUserId, StringComparison.OrdinalIgnoreCase)))];
            foreach (WorkspacePollVote old in toRemove)
            {
                _ = poll.Votes.Remove(old);
            }

            foreach (WorkspacePollVote vote in newVotes)
            {
                poll.Votes.Add(CloneVote(vote));
            }

            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<WorkspacePoll?> ResetVotesAsync(Guid workspaceId, Guid pollId, DateTimeOffset updatedAtUtc, CancellationToken cancellationToken = default)
        {
            this.WriteCount++;
            if (!this._polls.TryGetValue(pollId, out WorkspacePoll? poll) || poll.WorkspaceId != workspaceId)
            {
                return ValueTask.FromResult<WorkspacePoll?>(null);
            }

            poll.Votes.Clear();
            poll.UpdatedAtUtc = updatedAtUtc;
            return ValueTask.FromResult<WorkspacePoll?>(ClonePoll(poll, includeDetails: true));
        }

        /// <inheritdoc/>
        public ValueTask<bool> DeletePollAsync(Guid workspaceId, Guid pollId, CancellationToken cancellationToken = default)
        {
            this.WriteCount++;
            return ValueTask.FromResult(this._polls.TryGetValue(pollId, out WorkspacePoll? p) && p.WorkspaceId == workspaceId && this._polls.Remove(pollId));
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspacePoll>> GetOpenPollsWithDueTimersAsync(DateTimeOffset utcNow, CancellationToken cancellationToken = default)
        {
            IReadOnlyList<WorkspacePoll> result = [.. this._polls.Values
                .Where(p => p.Status == EngagementInstanceStatus.Open
                    && p.ClosesAtUtc.HasValue
                    && (p.ClosesAtUtc.Value <= utcNow
                        || (p.WarningBeforeCloseSeconds is > 0
                            && !p.CloseWarningSentAtUtc.HasValue
                            && (p.ClosesAtUtc.Value - utcNow) <= TimeSpan.FromSeconds(p.WarningBeforeCloseSeconds.Value))))
                .Select(p => ClonePoll(p, includeDetails: true))];
            return ValueTask.FromResult(result);
        }

        /// <inheritdoc/>
        public ValueTask<bool> HasActiveVoteAsync(Guid workspaceId, Guid viewerProfileId, string? platformId = null, string? platformUserId = null, CancellationToken cancellationToken = default)
        {
            bool found = this._polls.Values
                .Where(p => p.WorkspaceId == workspaceId && (p.Status is EngagementInstanceStatus.Open or EngagementInstanceStatus.Locked))
                .SelectMany(static p => p.Votes)
                .Any(v =>
                    (viewerProfileId != Guid.Empty && v.ViewerProfileId == viewerProfileId)
                    || (!string.IsNullOrWhiteSpace(platformId)
                        && !string.IsNullOrWhiteSpace(platformUserId)
                        && string.Equals(v.PlatformId, platformId, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(v.PlatformUserId, platformUserId, StringComparison.OrdinalIgnoreCase)));
            return ValueTask.FromResult(found);
        }

        /// <summary>
        /// Clones a poll entity.
        /// </summary>
        private static WorkspacePoll ClonePoll(WorkspacePoll source, bool includeDetails)
        {
            WorkspacePoll clone = new()
            {
                Id = source.Id,
                WorkspaceId = source.WorkspaceId,
                Title = source.Title,
                Slug = source.Slug,
                IsPrimary = source.IsPrimary,
                Status = source.Status,
                EligibilityRulesJson = source.EligibilityRulesJson,
                AllowVoteChange = source.AllowVoteChange,
                RequireCommandToVote = source.RequireCommandToVote,
                CustomVotingCommand = source.CustomVotingCommand,
                MaxChoices = source.MaxChoices,
                AllowOptionTextVoting = source.AllowOptionTextVoting,
                AutoCloseDurationSeconds = source.AutoCloseDurationSeconds,
                ClosesAtUtc = source.ClosesAtUtc,
                PausedRemainingSeconds = source.PausedRemainingSeconds,
                WarningBeforeCloseSeconds = source.WarningBeforeCloseSeconds,
                CloseWarningSentAtUtc = source.CloseWarningSentAtUtc,
                AnnounceOnAutoClose = source.AnnounceOnAutoClose,
                ResultsVisibility = source.ResultsVisibility,
                DisplayType = source.DisplayType,
                ShowVoteCount = source.ShowVoteCount,
                ShowVotePercent = source.ShowVotePercent,
                CreatedAtUtc = source.CreatedAtUtc,
                UpdatedAtUtc = source.UpdatedAtUtc,
                ClosedAtUtc = source.ClosedAtUtc,
            };

            if (includeDetails)
            {
                foreach (WorkspacePollOption o in source.Options.OrderBy(static o => o.OptionNumber))
                {
                    clone.Options.Add(CloneOption(o));
                }

                foreach (WorkspacePollVote v in source.Votes)
                {
                    clone.Votes.Add(CloneVote(v));
                }
            }

            return clone;
        }

        /// <summary>
        /// Clones a poll option entity.
        /// </summary>
        private static WorkspacePollOption CloneOption(WorkspacePollOption o) => new()
        {
            Id = o.Id,
            WorkspaceId = o.WorkspaceId,
            PollId = o.PollId,
            OptionNumber = o.OptionNumber,
            Label = o.Label,
            NormalizedLabel = o.NormalizedLabel,
        };

        /// <summary>
        /// Clones a poll vote entity.
        /// </summary>
        private static WorkspacePollVote CloneVote(WorkspacePollVote v) => new()
        {
            Id = v.Id,
            WorkspaceId = v.WorkspaceId,
            PollId = v.PollId,
            OptionId = v.OptionId,
            ViewerProfileId = v.ViewerProfileId,
            PlatformId = v.PlatformId,
            PlatformUserId = v.PlatformUserId,
            DisplayName = v.DisplayName,
            VotedAtUtc = v.VotedAtUtc,
            UpdatedAtUtc = v.UpdatedAtUtc,
        };
    }

    /// <summary>
    /// In-memory <see cref="IEngagementSettingsStore"/> test double.
    /// </summary>
    private sealed class InMemoryEngagementSettingsStore(WorkspaceEngagementSettings initial) : IEngagementSettingsStore
    {
        /// <summary>
        /// Persisted settings value.
        /// </summary>
        private WorkspaceEngagementSettings _settings = initial;

        /// <inheritdoc/>
        public ValueTask<WorkspaceEngagementSettings?> GetAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceEngagementSettings?>(this._settings.WorkspaceId == workspaceId ? this._settings : null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceEngagementSettings> GetOrDefaultAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._settings.WorkspaceId == workspaceId ? this._settings : new WorkspaceEngagementSettings { WorkspaceId = workspaceId });

        /// <inheritdoc/>
        public ValueTask<WorkspaceEngagementSettings> UpsertAsync(WorkspaceEngagementSettings settings, CancellationToken cancellationToken = default)
        {
            this._settings = settings;
            return ValueTask.FromResult(settings);
        }
    }

    /// <summary>
    /// In-memory <see cref="ICommandRepository"/> returning seeded workspace custom commands.
    /// </summary>
    private sealed class InMemoryCommandRepository(Guid workspaceId, IReadOnlyList<CustomCommand> commands) : ICommandRepository
    {
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<CustomCommand>> GetCommandsAsync(Guid targetWorkspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<CustomCommand>>(targetWorkspaceId == workspaceId ? commands : []);

        /// <inheritdoc/>
        public ValueTask<CustomCommand?> GetByTriggerAsync(Guid targetWorkspaceId, string trigger, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<CustomCommand?>(null);

        /// <inheritdoc/>
        public ValueTask UpsertAsync(CustomCommand command, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask DeleteAsync(Guid targetWorkspaceId, Guid commandId, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }

    /// <summary>
    /// In-memory <see cref="IWorkspaceScriptStore"/> returning seeded scripts.
    /// </summary>
    private sealed class InMemoryScriptStore(Guid workspaceId, IReadOnlyList<WorkspaceScript> scripts) : IWorkspaceScriptStore
    {
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceScript>> GetScriptsAsync(Guid targetWorkspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceScript>>(targetWorkspaceId == workspaceId ? scripts : []);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceScript>> GetPermanentlyLoadedScriptsAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceScript>>([]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceScript?> GetByIdAsync(Guid targetWorkspaceId, Guid scriptId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceScript?>(null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceScript?> GetByPathAsync(Guid targetWorkspaceId, string path, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceScript?>(null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceScript> UpsertAsync(WorkspaceScript script, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(script);

        /// <inheritdoc/>
        public ValueTask<bool> DeleteAsync(Guid targetWorkspaceId, Guid scriptId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }

    /// <summary>
    /// In-memory <see cref="IViewerProfileStore"/> test double supporting canonical profiles.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform and user keys are normalized to lowercase invariant in tests.")]
    private sealed class InMemoryViewerProfileStore(TimeProvider timeProvider) : IViewerProfileStore
    {
        /// <summary>
        /// Canonical profiles keyed by profile ID.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceViewerProfile> _profiles = [];

        /// <summary>
        /// Identity lookup keyed by <c>(WorkspaceId, PlatformId, PlatformUserId)</c>.
        /// </summary>
        private readonly Dictionary<(Guid, string, string), Guid> _identityMap = [];

        /// <summary>
        /// Seeds a canonical profile with linked identities.
        /// </summary>
        public void SeedCanonicalProfile(WorkspaceViewerProfile profile)
        {
            this._profiles[profile.Id] = profile;
            foreach (WorkspaceViewerIdentity identity in profile.Identities)
            {
                this._identityMap[(profile.WorkspaceId, identity.PlatformId.ToLowerInvariant(), identity.PlatformUserId.ToLowerInvariant())] = profile.Id;
            }
        }

        /// <summary>
        /// Seeds a single-platform viewer profile.
        /// </summary>
        public void SeedProfile(ViewerLoyaltyProfile loyalty)
        {
            WorkspaceViewerProfile profile = new()
            {
                Id = loyalty.Id,
                WorkspaceId = loyalty.WorkspaceId,
                LastKnownLogin = loyalty.LastKnownLogin,
                LastKnownDisplayName = loyalty.LastKnownDisplayName,
                Points = loyalty.Points,
                UpdatedAtUtc = loyalty.UpdatedAtUtc,
                Identities =
                {
                    new WorkspaceViewerIdentity
                    {
                        Id = Guid.CreateVersion7(),
                        WorkspaceId = loyalty.WorkspaceId,
                        ViewerProfileId = loyalty.Id,
                        PlatformId = loyalty.PlatformId.ToLowerInvariant(),
                        PlatformUserId = loyalty.PlatformUserId.ToLowerInvariant(),
                        DisplayName = loyalty.LastKnownDisplayName,
                        IsPrimary = true,
                        LinkedAtUtc = loyalty.UpdatedAtUtc,
                    },
                },
            };
            this.SeedCanonicalProfile(profile);
        }

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            !this._identityMap.TryGetValue((workspaceId, platformId.ToLowerInvariant(), platformUserId.ToLowerInvariant()), out Guid id)
            || !this._profiles.TryGetValue(id, out WorkspaceViewerProfile? p)
                ? ValueTask.FromResult<ViewerLoyaltyProfile?>(null)
                : ValueTask.FromResult<ViewerLoyaltyProfile?>(new ViewerLoyaltyProfile(
                    p.Id, p.WorkspaceId, platformId, platformUserId, p.LastKnownLogin, p.LastKnownDisplayName, p.Points, p.WatchTimeSeconds, p.ChatXp, p.UpdatedAtUtc));

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileByLoginAsync(Guid workspaceId, string platformId, string login, CancellationToken cancellationToken = default) => ValueTask.FromResult<ViewerLoyaltyProfile?>(null);

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> GetOrCreateProfileAsync(Guid workspaceId, string platformId, string platformUserId, string login, string displayName, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<ViewerLoyaltyProfile>> GetTopByPointsAsync(Guid workspaceId, int count = 10, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<ViewerLoyaltyProfile>>([]);

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> AdjustPointsAsync(Guid workspaceId, string platformId, string platformUserId, long delta, CancellationToken cancellationToken = default)
        {
            Guid id = this._identityMap[(workspaceId, platformId.ToLowerInvariant(), platformUserId.ToLowerInvariant())];
            WorkspaceViewerProfile p = this._profiles[id];
            p.Points += delta;
            p.UpdatedAtUtc = timeProvider.GetUtcNow();
            return ValueTask.FromResult(new ViewerLoyaltyProfile(p.Id, p.WorkspaceId, platformId, platformUserId, p.LastKnownLogin, p.LastKnownDisplayName, p.Points, p.WatchTimeSeconds, p.ChatXp, p.UpdatedAtUtc));
        }

        /// <inheritdoc/>
        public ValueTask<bool> TrySpendPointsAsync(Guid workspaceId, string platformId, string platformUserId, long cost, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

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
        public ValueTask<ViewerLoyaltyProfile> SetPointsAsync(Guid workspaceId, string platformId, string platformUserId, long points, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PointTransferResult> TryTransferPointsAsync(Guid workspaceId, string platformId, string fromPlatformUserId, string toPlatformUserId, long amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PointTransferResult> TryTransferPointsAsync(Guid workspaceId, string fromPlatformId, string fromPlatformUserId, string toPlatformId, string toPlatformUserId, long amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<Guid?> ResolveProfileIdAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._identityMap.TryGetValue((workspaceId, platformId.ToLowerInvariant(), platformUserId.ToLowerInvariant()), out Guid id) ? (Guid?)id : null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerIdentity>> GetIdentitiesAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceViewerIdentity>>(this._profiles.TryGetValue(viewerProfileId, out WorkspaceViewerProfile? p) ? [.. p.Identities] : []);

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerProfile?> GetCanonicalProfileAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.GetValueOrDefault(viewerProfileId));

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
    /// Minimal <see cref="IPermissionStore"/> stub for eligibility evaluator tests.
    /// </summary>
    private sealed class InMemoryPermissionStore : IPermissionStore
    {
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGroup>> GetGroupsAsync(Guid? workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionGroup>>([]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGrant>> GetGrantsAsync(Guid groupId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionGrant>>([]);

        /// <inheritdoc/>
        public ValueTask<PermissionState> EvaluatePermissionAsync(Guid workspaceId, IReadOnlyCollection<Guid> groupIds, string permissionKey, CancellationToken cancellationToken = default) => ValueTask.FromResult(PermissionState.Inherit);

        /// <inheritdoc/>
        public ValueTask<Workspace?> GetWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<Workspace?>(null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGroup>> GetGlobalGroupsForWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionGroup>>([]);

        /// <inheritdoc/>
        public ValueTask AssignWorkspaceToGlobalGroupAsync(Guid workspaceId, Guid globalGroupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask RemoveWorkspaceFromGlobalGroupAsync(Guid workspaceId, Guid globalGroupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Guid>> GetUserGroupIdsAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<Guid>>([]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<UserPermissionOverride>> GetUserOverridesAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<UserPermissionOverride>>([]);

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatformRoleRoster?> GetPlatformRoleRosterAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspacePlatformRoleRoster?>(null);

        /// <inheritdoc/>
        public ValueTask<PermissionGroup> UpsertGroupAsync(PermissionGroup group, CancellationToken cancellationToken = default) => ValueTask.FromResult(group);

        /// <inheritdoc/>
        public ValueTask DeleteGroupAsync(Guid groupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask SetGrantAsync(Guid groupId, string permissionKey, PermissionState state, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask SetGrantsBatchAsync(Guid groupId, IReadOnlyDictionary<string, PermissionState> grants, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<PermissionGroup> SeedDefaultGlobalGroupAsync(IReadOnlyCollection<string>? enabledDangerousFeatureKeys = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGroupMember>> GetGroupMembersAsync(Guid groupId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionGroupMember>>([]);

        /// <inheritdoc/>
        public ValueTask AddGroupMemberAsync(PermissionGroupMember member, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask RemoveGroupMemberAsync(Guid groupId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask SetUserOverrideAsync(UserPermissionOverride userOverride, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask UpsertRoleRosterAsync(WorkspacePlatformRoleRoster entry, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask SeedBuiltInWorkspaceGroupsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Minimal <see cref="IPluginContext"/> exposing a service provider for unit testing.
    /// </summary>
    private sealed class TestPluginContext(IServiceProvider services) : IPluginContext
    {
        /// <inheritdoc/>
        public IServiceProvider Services { get; } = services;

        /// <inheritdoc/>
        public IEventBus EventBus => throw new NotSupportedException();

        /// <inheritdoc/>
        public ILoggerFactory LoggerFactory => NullLoggerFactory.Instance;
    }

    /// <summary>
    /// Recording <see cref="IOutboundChatDispatcher"/> for reply and announcement assertions.
    /// </summary>
    private sealed class RecordingOutboundChatDispatcher : IOutboundChatDispatcher
    {
        /// <summary>
        /// Gets the recorded outbound chat messages.
        /// </summary>
        public List<OutboundChatMessage> Messages { get; } = [];

        /// <inheritdoc/>
        public ValueTask EnqueueAsync(OutboundChatMessage message, CancellationToken cancellationToken = default)
        {
            this.Messages.Add(message);
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// Minimal <see cref="IWorkspaceStore"/> returning configured workspace platforms.
    /// </summary>
    private sealed class InMemoryWorkspaceStore : IWorkspaceStore
    {
        /// <summary>
        /// Platform lists keyed by workspace identifier.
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
            ValueTask.FromResult<IReadOnlyList<WorkspacePlatform>>(this.Platforms.GetValueOrDefault(workspaceId) ?? []);

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform?> GetPlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspacePlatform?>(null);

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform> UpsertPlatformAsync(WorkspacePlatform platform, string? plaintextCustomClientSecret = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(platform);

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform> SetCustomOAuthAppAsync(Guid workspaceId, string platformId, string? clientId, string? clientSecret, Uri? redirectUri = null, bool clearClientSecret = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PlatformOAuthAppCredentials?> GetCustomOAuthAppAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult<PlatformOAuthAppCredentials?>(null);

        /// <inheritdoc/>
        public ValueTask<bool> RemovePlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
    }

    /// <summary>
    /// Permissive <see cref="IModerationService"/> stub allowing all inbound chat messages.
    /// </summary>
    private sealed class InMemoryModerationService : IModerationService
    {
        /// <inheritdoc/>
        public ValueTask<ModerationResult> EvaluateAndEnforceMessageAsync(IChatMessage message, string? currentGame = null, string? currentTitle = null, bool isSuspiciousUser = false, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new ModerationResult { IsAllowed = true });

        /// <inheritdoc/>
        public ValueTask<ModerationSimulationResult> SimulateAsync(Guid workspaceId, string sampleText, string? currentGame = null, string? currentTitle = null, bool isFirstMessage = false, int? accountAgeDays = null, bool isSuspiciousUser = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<AlertPayloadModerationResult> EvaluateAlertPayloadAsync(Guid workspaceId, string? actorDisplayName, string? viewerMessageText, string eventCategory, string? currentGame = null, string? currentTitle = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<int> ResetUserStrikesAsync(Guid workspaceId, string platformId, string platformUserId, ModerationFilterCategory? category = null, string? forgivenByUserId = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(0);

        /// <inheritdoc/>
        public FilterValidationResult ValidateFilterRule(ModerationFilterRule rule) =>
            FilterValidationResult.Valid();

        /// <inheritdoc/>
        public void InvalidateWorkspaceCache(Guid workspaceId)
        {
        }
    }

    /// <summary>
    /// Recording <see cref="IKeywordListenerService"/> tracking non-consumed messages.
    /// </summary>
    private sealed class RecordingKeywordService : IKeywordListenerService
    {
        /// <summary>
        /// Gets the raw message texts evaluated by the keyword listener.
        /// </summary>
        public List<string> SeenMessages { get; } = [];

        /// <inheritdoc/>
        public ValueTask<KeywordEvaluationResult> EvaluateMessageAsync(IChatMessage message, string? currentGame = null, CancellationToken cancellationToken = default)
        {
            this.SeenMessages.Add(message.RawText);
            return ValueTask.FromResult(KeywordEvaluationResult.Empty);
        }
    }

    /// <summary>
    /// Stub <see cref="IChatMessage"/> for pipeline testing.
    /// </summary>
    private sealed class StubChatMessage(
        Guid workspaceId,
        string platformId,
        string userId,
        string displayName,
        string rawText,
        PlatformUserDesignations designations) : IChatMessage
    {
        /// <inheritdoc/>
        public Guid WorkspaceId { get; } = workspaceId;

        /// <inheritdoc/>
        public string PlatformId { get; } = platformId;

        /// <inheritdoc/>
        public string MessageId { get; } = Guid.CreateVersion7().ToString("N");

        /// <inheritdoc/>
        public IChatUser Sender { get; } = new StubChatUser(platformId, userId, displayName, designations);

        /// <inheritdoc/>
        public string RawText { get; } = rawText;

        /// <inheritdoc/>
        public DateTimeOffset ReceivedAtUtc { get; } = DateTimeOffset.UtcNow;

        /// <inheritdoc/>
        public IChatChannel Channel { get; } = new StubChatChannel(workspaceId, platformId);

        /// <inheritdoc/>
        public string? ReplyToMessageId => null;

        /// <inheritdoc/>
        public bool IsAction => false;

        /// <inheritdoc/>
        public IReadOnlyDictionary<string, string> Metadata { get; } = new Dictionary<string, string>();
    }

    /// <summary>
    /// Stub <see cref="IChatChannel"/>.
    /// </summary>
    private sealed class StubChatChannel(Guid workspaceId, string platformId) : IChatChannel
    {
        /// <inheritdoc/>
        public Guid WorkspaceId { get; } = workspaceId;

        /// <inheritdoc/>
        public string PlatformId { get; } = platformId;

        /// <inheritdoc/>
        public string ChannelId => "chan-1";

        /// <inheritdoc/>
        public string ChannelName => "testchannel";
    }

    /// <summary>
    /// Stub <see cref="IChatUser"/>.
    /// </summary>
    private sealed class StubChatUser(
        string platformId,
        string userId,
        string displayName,
        PlatformUserDesignations designations) : IChatUser
    {
        /// <inheritdoc/>
        public string PlatformId { get; } = platformId;

        /// <inheritdoc/>
        public string PlatformUserId { get; } = userId;

        /// <inheritdoc/>
        public string Username { get; } = displayName;

        /// <inheritdoc/>
        public string DisplayName { get; } = displayName;

        /// <inheritdoc/>
        public PlatformUserDesignations Designations { get; } = designations;
    }
}
