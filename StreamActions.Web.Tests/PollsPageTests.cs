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

using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Commands;
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Polls;
using StreamActions.Core.Workspaces;
using StreamActions.Web.Components;
using StreamActions.Web.Components.Pages;
using StreamActions.Web.Hubs;
using StreamActions.Web.Security;
using System.Text.Json;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Web.Tests;

/// <summary>
/// bUnit UI tests for <see cref="Polls"/>, <see cref="DataTableGrid{TItem}.MobileCardTemplate"/>,
/// <see cref="EngagementHub"/>, and <see cref="EngagementHubEventBridge"/>.
/// </summary>
public sealed class PollsPageTests
{
    #region Polls

    /// <summary>
    /// Verifies that <see cref="Polls"/> gates creation and mutation controls on <c>ui.polls.manage</c>
    /// while permitting read-only access when only <c>ui.polls.view</c> is granted, and denies access when neither is granted.
    /// </summary>
    [Fact]
    [Trait("Member", "Polls")]
    public async Task Polls_PermissionGating_EnforcesViewAndManagePermissions()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;

        using (TestPollsHarness deniedHarness = new(allowView: false, allowManage: false))
        {
            IRenderedComponent<Polls> denied = deniedHarness.Context.Render<Polls>();
            _ = denied.Find("[data-polls-unauthorized='true']").Should().NotBeNull();
            _ = denied.FindAll("[data-poll-draft-section='true']").Should().BeEmpty();
        }

        using TestPollsHarness viewOnlyHarness = new(allowView: true, allowManage: false);
        WorkspacePoll p = await viewOnlyHarness.PollService.CreateDraftAsync(
            new PollDraft(viewOnlyHarness.WorkspaceId, "Read Only Poll", Options: ["Yes", "No"]), ct);
        _ = await viewOnlyHarness.PollService.OpenAsync(viewOnlyHarness.WorkspaceId, p.Id, cancellationToken: ct);

        IRenderedComponent<Polls> viewOnly = viewOnlyHarness.Context.Render<Polls>();
        _ = viewOnly.Find("[data-polls-list-section='true']").TextContent.Should().Contain("Read Only Poll");
        _ = viewOnly.FindAll("[data-poll-draft-section='true']").Should().BeEmpty();
        _ = viewOnly.FindAll($"[data-poll-lock='{p.Id}']").Should().BeEmpty();
        _ = viewOnly.FindAll($"[data-poll-clone='{p.Id}']").Should().BeEmpty();
        _ = viewOnly.FindAll($"[data-poll-delete='{p.Id}']").Should().BeEmpty();
    }

    /// <summary>
    /// Verifies the full <see cref="Polls"/> lifecycle in bUnit: Create Draft with display settings,
    /// custom command collision feedback, Open, Lock, Unlock, live <see cref="PollUpdatedEvent"/> updates,
    /// <see cref="DataTableGrid{TItem}.MobileCardTemplate"/> for poll instances and option breakdowns,
    /// touch-friendly (<c>min-width: 44px; min-height: 44px;</c>) controls, unsaved-Draft Clone (zero DB writes),
    /// Reset Votes, Close, and Delete.
    /// </summary>
    [Fact]
    [Trait("Member", "Polls")]
    public async Task Polls_FullLifecycleDisplaySettingsCollisionAndClone_WorksEndToEnd()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestPollsHarness harness = new(allowView: true, allowManage: true);
        IRenderedComponent<Polls> component = harness.Context.Render<Polls>();

        // Touch-friendly 44x44 minimum size via CSS design system and zero inline styles.
        AngleSharp.Dom.IElement saveButton = component.Find("[data-poll-create-save='true']");
        _ = saveButton.ClassList.Should().Contain("sa-touch-target");
        _ = component.FindAll("[style]").Should().BeEmpty();

        // Live draft preview embeds shared <PollChart> SVG and updates with DisplayType and options.
        AngleSharp.Dom.IElement draftPreview = component.Find("[data-poll-draft-preview='true']");
        _ = draftPreview.QuerySelector("[data-poll-chart='true']").Should().NotBeNull();
        _ = draftPreview.QuerySelectorAll("svg").Should().NotBeEmpty();

        // Custom command collision feedback when typing built-in trigger "vote".
        await component.ChangeElementAsync("[data-poll-custom-command='true']", "!vote");
        _ = component.Find("[data-poll-command-collision='true']").TextContent.Should().Contain("BuiltIn");

        // Enter valid poll configuration including display settings.
        await component.ChangeElementAsync("[data-poll-title='true']", "Best Boss Fight");
        await component.ChangeElementAsync("[data-poll-custom-command='true']", "boss");
        await component.ChangeElementAsync("[data-poll-option-input='0']", "Malenia");
        await component.ChangeElementAsync("[data-poll-option-input='1']", "Radahn");
        await component.ChangeElementAsync("[data-poll-results-visibility='true']", nameof(PollResultsVisibility.AfterVoting));
        await component.ChangeElementAsync("[data-poll-display-type='true']", nameof(PollDisplayType.DonutChart));
        await component.ChangeElementAsync("[data-poll-show-vote-count='true']", true);
        await component.ChangeElementAsync("[data-poll-show-vote-percent='true']", true);

        // Live draft preview reflects DonutChart SVG and updated option labels.
        AngleSharp.Dom.IElement updatedPreview = component.Find("[data-poll-draft-preview='true']");
        _ = updatedPreview.QuerySelector("[data-poll-chart-type='donut']").Should().NotBeNull();
        _ = updatedPreview.QuerySelectorAll("svg.sa-poll-chart-svg path.sa-poll-chart-slice-path").Should().HaveCount(2);
        _ = updatedPreview.TextContent.Should().Contain("Malenia").And.Contain("Radahn");

        // Structured workspace platform checkbox & public portal toggle stay synced with allowed-platforms text.
        await component.ChangeElementAsync("[data-poll-platform-checkbox='twitch']", true);
        _ = component.Find("[data-poll-allowed-platforms='true']").GetAttribute("value").Should().Contain("twitch").And.Contain("portal");
        await component.ChangeElementAsync("[data-poll-portal-participate='true']", false);
        _ = component.Find("[data-poll-allowed-platforms='true']").GetAttribute("value").Should().Be("twitch");
        await component.ChangeElementAsync("[data-poll-allowed-platforms='true']", string.Empty);

        await component.ClickElementAsync("[data-poll-create-save='true']");

        IReadOnlyList<WorkspacePoll> afterCreate = await harness.PollService.ListByWorkspaceAsync(harness.WorkspaceId, cancellationToken: ct);
        WorkspacePoll created = afterCreate.Should().ContainSingle(static p => p.Title == "Best Boss Fight").Subject;
        _ = created.Status.Should().Be(EngagementInstanceStatus.Draft);
        _ = created.CustomVotingCommand.Should().Be("boss");
        _ = created.ResultsVisibility.Should().Be(PollResultsVisibility.AfterVoting);
        _ = created.DisplayType.Should().Be(PollDisplayType.DonutChart);

        // MobileCardTemplate rendered for poll instances and option breakdowns.
        _ = component.Find($"[data-mobile-poll-card='{created.Id}']").TextContent.Should().Contain("Best Boss Fight");
        _ = component.FindAll("[data-mobile-poll-option-card]").Should().HaveCount(2);

        // Open -> live vote via service updates UI via PollUpdatedEvent -> Lock -> Unlock.
        await component.ClickElementAsync($"[data-poll-open='{created.Id}']");
        _ = component.Find($"[data-poll-status='{created.Id}']").TextContent.Should().Be("Open");

        _ = await harness.PollService.CastVoteFromInputAsync(new PollVoteFromInputRequest(
            harness.WorkspaceId, created.Id, "1", "twitch", "u1", "Alice"), ct);

        component.WaitForState(
            () => component.FindAll("[data-poll-option-votes='1']") is [AngleSharp.Dom.IElement cell] && cell.TextContent == "1",
            BunitInteractionExtensions.DefaultWaitTimeout);
        _ = component.Find("[data-poll-option-percent='1']").TextContent.Should().Be("100%");
        _ = component.Find("[data-poll-results-chart='true'] [data-poll-chart-type='donut']").Should().NotBeNull();
        _ = component.Find("[data-poll-results-chart='true'] [data-poll-chart-total='true']").TextContent.Should().Be("1");
        _ = component.FindAll("[style]").Should().BeEmpty();

        await component.ClickElementAsync($"[data-poll-lock='{created.Id}']");
        _ = component.Find($"[data-poll-status='{created.Id}']").TextContent.Should().Be("Locked");

        await component.ClickElementAsync($"[data-poll-unlock='{created.Id}']");
        _ = component.Find($"[data-poll-status='{created.Id}']").TextContent.Should().Be("Open");

        // Unsaved-Draft Clone performs ZERO DB writes until Save Draft is clicked.
        int writesBeforeClone = harness.PollStore.WriteCount;
        await component.ClickElementAsync($"[data-poll-clone='{created.Id}']");

        _ = harness.PollStore.WriteCount.Should().Be(writesBeforeClone);
        _ = component.Find("[data-poll-unsaved-clone-banner='true']").Should().NotBeNull();
        _ = component.Find("[data-poll-title='true']").GetAttribute("value").Should().Be("Best Boss Fight (Copy)");
        _ = component.Find("[data-poll-slug='true']").GetAttribute("value").Should().Be("best-boss-fight-copy");
        _ = (await harness.PollService.ListByWorkspaceAsync(harness.WorkspaceId, cancellationToken: ct)).Should().ContainSingle();

        // Clear collision on cloned command ("boss" collides with original poll) and save clone draft.
        await component.ChangeElementAsync("[data-poll-custom-command='true']", "boss2");
        await component.ClickElementAsync("[data-poll-create-save='true']");
        _ = (await harness.PollService.ListByWorkspaceAsync(harness.WorkspaceId, cancellationToken: ct)).Should().HaveCount(2);

        // Reset Votes -> Close -> Delete original poll.
        await component.ClickElementAsync($"[data-poll-reset-votes='{created.Id}']");
        _ = (await harness.PollService.GetByIdAsync(harness.WorkspaceId, created.Id, cancellationToken: ct))!.Votes.Should().BeEmpty();

        await component.ClickElementAsync($"[data-poll-close='{created.Id}']");
        _ = component.Find($"[data-poll-status='{created.Id}']").TextContent.Should().Be("Closed");

        await component.ClickElementAsync($"[data-poll-delete='{created.Id}']");
        _ = (await harness.PollService.GetByIdAsync(harness.WorkspaceId, created.Id, cancellationToken: ct)).Should().BeNull();
    }

    #endregion

    #region EngagementHubEventBridge

    /// <summary>
    /// Verifies that <see cref="EngagementHubEventBridge"/> forwards <see cref="PollUpdatedEvent"/>
    /// as camelCase JSON to <see cref="IEngagementClient.OnPollUpdatedAsync"/> for the target workspace group.
    /// </summary>
    [Fact]
    [Trait("Member", "EngagementHubEventBridge")]
    public async Task EngagementHubEventBridge_WhenPollUpdated_BroadcastsCamelCaseJsonToWorkspaceGroup()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        Guid pollId = Guid.NewGuid();

        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        TrackingEngagementHubContext hubContext = new();
        using EngagementHubEventBridge bridge = new(eventBus, hubContext);

        TaskCompletionSource<(string GroupName, string EventJson)> receivedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        hubContext.ClientsAdapter.SetCallback((groupName, json) => _ = receivedTcs.TrySetResult((groupName, json)));

        await bridge.StartAsync(ct);
        try
        {
            await eventBus.PublishAsync(new PollUpdatedEvent(
                workspaceId,
                pollId,
                "Voted",
                EngagementInstanceStatus.Open,
                PollResultsVisibility.Live,
                PollDisplayType.BarChart,
                ShowVoteCount: true,
                ShowVotePercent: true,
                TotalVotes: 3,
                TotalVoters: 3,
                Options: [new PollOptionResult(Guid.NewGuid(), 1, "Alpha", 3, 100.0)],
                new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero)), ct);

            (string groupName, string eventJson) = await receivedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            _ = groupName.Should().Be(EngagementHub.WorkspaceGroupName(workspaceId));

            using JsonDocument doc = JsonDocument.Parse(eventJson);
            _ = doc.RootElement.GetProperty("workspaceId").GetGuid().Should().Be(workspaceId);
            _ = doc.RootElement.GetProperty("pollId").GetGuid().Should().Be(pollId);
            _ = doc.RootElement.GetProperty("eventType").GetString().Should().Be("Voted");
            _ = doc.RootElement.GetProperty("totalVotes").GetInt32().Should().Be(3);
        }
        finally
        {
            await bridge.StopAsync(ct);
        }
    }

    #endregion

    /// <summary>
    /// Self-contained bUnit test harness for <see cref="Polls"/>.
    /// </summary>
    private sealed class TestPollsHarness : IDisposable
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="TestPollsHarness"/> class.
        /// </summary>
        public TestPollsHarness(bool allowView, bool allowManage)
        {
            this.WorkspaceId = Guid.NewGuid();
            this.Workspace = new Workspace
            {
                Id = this.WorkspaceId,
                OwnerUserId = Guid.NewGuid(),
                Name = "Test Poll Channel",
                PrimaryPlatformId = "twitch",
            };

            this.TimeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero));
            this.EventBus = new InMemoryEventBus(NullLogger<InMemoryEventBus>.Instance);
            this.PollStore = new InMemoryPollStore();

            BuiltInCommandRegistry builtInRegistry = new([new VoteCommandHandler(), new PollCommandHandler()]);
            WorkspaceCommandCollisionChecker collisionChecker = new(
                builtInRegistry,
                additionalProviders: [new PollCustomCommandTriggerProvider(this.PollStore)]);

            this.PollService = new PollService(
                this.PollStore,
                collisionChecker: collisionChecker,
                eventBus: this.EventBus,
                timeProvider: this.TimeProvider);

            this.Context = new BunitContext();
            _ = this.Context.AddAuthorization().SetAuthorized("moderator").SetPolicies(AuthClaims.PanelAuthenticatedPolicy);
            _ = this.Context.Services.AddSingleton<IEventBus>(this.EventBus);
            _ = this.Context.Services.AddSingleton<IPollService>(this.PollService);
            _ = this.Context.Services.AddSingleton<IWorkspaceCommandCollisionChecker>(collisionChecker);
            _ = this.Context.Services.AddSingleton<IPermissionService>(new StubPermissionService(allowView, allowManage));
            _ = this.Context.Services.AddSingleton<IWorkspaceSessionContext>(
                new SingleWorkspaceSessionContext(new AccessibleWorkspace(this.Workspace, IsOwner: false, [])));
        }

        /// <summary>
        /// Gets the active workspace identifier.
        /// </summary>
        public Guid WorkspaceId { get; }

        /// <summary>
        /// Gets the active workspace entity.
        /// </summary>
        public Workspace Workspace { get; }

        /// <summary>
        /// Gets the bUnit context.
        /// </summary>
        public BunitContext Context { get; }

        /// <summary>
        /// Gets the fake time provider.
        /// </summary>
        public FakeTimeProvider TimeProvider { get; }

        /// <summary>
        /// Gets the in-memory event bus.
        /// </summary>
        public InMemoryEventBus EventBus { get; }

        /// <summary>
        /// Gets the in-memory poll store.
        /// </summary>
        public InMemoryPollStore PollStore { get; }

        /// <summary>
        /// Gets the poll service.
        /// </summary>
        public PollService PollService { get; }

        /// <inheritdoc/>
        public void Dispose()
        {
            this.Context.Dispose();
            this.EventBus.Dispose();
        }
    }

    /// <summary>
    /// In-memory <see cref="IPollStore"/> for bUnit tests.
    /// </summary>
    private sealed class InMemoryPollStore : IPollStore
    {
        /// <summary>
        /// Synchronization lock protecting concurrent reads from event bus refreshes and test writes.
        /// </summary>
        private readonly Lock _gate = new();

        /// <summary>
        /// Stored polls keyed by identifier.
        /// </summary>
        private readonly Dictionary<Guid, WorkspacePoll> _polls = [];

        /// <summary>
        /// Count of mutating persistence calls.
        /// </summary>
        private int _writeCount;

        /// <summary>
        /// Gets the count of mutating persistence calls.
        /// </summary>
        public int WriteCount
        {
            get
            {
                lock (this._gate)
                {
                    return this._writeCount;
                }
            }
        }

        /// <inheritdoc/>
        public ValueTask<WorkspacePoll?> GetByIdAsync(Guid workspaceId, Guid pollId, bool includeDetails = true, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                WorkspacePoll? p = this._polls.Values.FirstOrDefault(x => x.WorkspaceId == workspaceId && x.Id == pollId);
                return ValueTask.FromResult(p is null ? null : ClonePoll(p, includeDetails));
            }
        }

        /// <inheritdoc/>
        public ValueTask<WorkspacePoll?> GetBySlugAsync(Guid workspaceId, string slug, bool includeDetails = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspacePoll?>(null);

        /// <inheritdoc/>
        public ValueTask<WorkspacePoll?> GetPrimaryActiveAsync(Guid workspaceId, bool includeDetails = true, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                WorkspacePoll? p = this._polls.Values.FirstOrDefault(x => x.WorkspaceId == workspaceId && x.IsPrimary && (x.Status is EngagementInstanceStatus.Open or EngagementInstanceStatus.Locked));
                return ValueTask.FromResult(p is null ? null : ClonePoll(p, includeDetails));
            }
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspacePoll>> ListByWorkspaceAsync(Guid workspaceId, bool includeClosed = true, bool includeDetails = true, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                return ValueTask.FromResult<IReadOnlyList<WorkspacePoll>>([.. this._polls.Values.Where(x => x.WorkspaceId == workspaceId).Select(x => ClonePoll(x, includeDetails))]);
            }
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<string>> GetExistingSlugsAsync(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                return ValueTask.FromResult<IReadOnlyList<string>>([.. this._polls.Values.Where(x => x.WorkspaceId == workspaceId).Select(static x => x.Slug)]);
            }
        }

        /// <inheritdoc/>
        public ValueTask<int> CountActiveAsync(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                return ValueTask.FromResult(this._polls.Values.Count(x => x.WorkspaceId == workspaceId && (x.Status is EngagementInstanceStatus.Open or EngagementInstanceStatus.Locked)));
            }
        }

        /// <inheritdoc/>
        public ValueTask<WorkspacePoll> UpsertPollAsync(WorkspacePoll poll, bool replaceOptions = false, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                this._writeCount++;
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
        }

        /// <inheritdoc/>
        public ValueTask<WorkspacePoll?> SetPrimaryAsync(Guid workspaceId, Guid pollId, DateTimeOffset updatedAtUtc, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                this._writeCount++;
                if (!this._polls.TryGetValue(pollId, out WorkspacePoll? target))
                {
                    return ValueTask.FromResult<WorkspacePoll?>(null);
                }

                foreach (WorkspacePoll other in this._polls.Values.Where(x => x.WorkspaceId == workspaceId && x.Id != pollId))
                {
                    other.IsPrimary = false;
                }

                target.IsPrimary = true;
                return ValueTask.FromResult<WorkspacePoll?>(ClonePoll(target, includeDetails: true));
            }
        }

        /// <inheritdoc/>
        public ValueTask ReplaceViewerVotesAsync(Guid pollId, Guid viewerProfileId, string platformId, string platformUserId, IReadOnlyList<WorkspacePollVote> newVotes, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                this._writeCount++;
                WorkspacePoll poll = this._polls[pollId];
                foreach (WorkspacePollVote vote in newVotes)
                {
                    poll.Votes.Add(CloneVote(vote));
                }

                return ValueTask.CompletedTask;
            }
        }

        /// <inheritdoc/>
        public ValueTask<WorkspacePoll?> ResetVotesAsync(Guid workspaceId, Guid pollId, DateTimeOffset updatedAtUtc, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                this._writeCount++;
                if (!this._polls.TryGetValue(pollId, out WorkspacePoll? poll))
                {
                    return ValueTask.FromResult<WorkspacePoll?>(null);
                }

                poll.Votes.Clear();
                return ValueTask.FromResult<WorkspacePoll?>(ClonePoll(poll, includeDetails: true));
            }
        }

        /// <inheritdoc/>
        public ValueTask<bool> DeletePollAsync(Guid workspaceId, Guid pollId, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                this._writeCount++;
                return ValueTask.FromResult(this._polls.Remove(pollId));
            }
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspacePoll>> GetOpenPollsWithDueTimersAsync(DateTimeOffset utcNow, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspacePoll>>([]);

        /// <inheritdoc/>
        public ValueTask<bool> HasActiveVoteAsync(Guid workspaceId, Guid viewerProfileId, string? platformId = null, string? platformUserId = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        /// <summary>
        /// Clones a poll snapshot.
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
        /// Clones a poll option snapshot.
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
        /// Clones a poll vote snapshot.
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
    /// Stub workspace session context exposing a single active workspace.
    /// </summary>
    private sealed class SingleWorkspaceSessionContext(AccessibleWorkspace workspace) : IWorkspaceSessionContext
    {
        /// <inheritdoc/>
        public Guid? ActiveWorkspaceId => workspace.Workspace.Id;

        /// <inheritdoc/>
        public AccessibleWorkspace? ActiveWorkspace => workspace;

        /// <inheritdoc/>
        public IReadOnlyList<AccessibleWorkspace> AccessibleWorkspaces => [workspace];

        /// <inheritdoc/>
        public event EventHandler? WorkspaceChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc/>
        public ValueTask InitializeAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<bool> SelectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        /// <inheritdoc/>
        public ValueTask RefreshAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Stub permission service returning configured view/manage outcomes.
    /// </summary>
    private sealed class StubPermissionService(bool allowView, bool allowManage) : IPermissionService
    {
        /// <inheritdoc/>
        public ValueTask<PermissionEvaluationResult> EvaluateAsync(
            Guid workspaceId,
            PlatformUserIdentity actor,
            string permissionKey,
            CancellationToken cancellationToken = default)
        {
            bool allowed = permissionKey switch
            {
                PollsPlugin.UiPollsManagePermissionKey => allowManage,
                PollsPlugin.UiPollsViewPermissionKey => allowView,
                _ => false,
            };

            return ValueTask.FromResult(allowed
                ? new PermissionEvaluationResult(true, PermissionState.Allow, "Allowed in test.")
                : new PermissionEvaluationResult(false, PermissionState.Deny, "Denied in test."));
        }

        /// <inheritdoc/>
        public ValueTask<bool> IsAllowedAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(permissionKey switch
            {
                PollsPlugin.UiPollsManagePermissionKey => allowManage,
                PollsPlugin.UiPollsViewPermissionKey => allowView,
                _ => false,
            });

        /// <inheritdoc/>
        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(Guid workspaceId, string permissionKey, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(Guid workspaceId, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(Guid workspaceId, PlatformUserIdentity actor, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(WorkspaceResourceQuotas.DefaultBaseline);
    }

    /// <summary>
    /// Tracking <see cref="IGroupManager"/> stub.
    /// </summary>
    private sealed class TrackingGroupManager : IGroupManager
    {
        /// <inheritdoc/>
        public Task AddToGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default) => Task.CompletedTask;

        /// <inheritdoc/>
        public Task RemoveFromGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    /// <summary>
    /// Tracking <see cref="IHubContext{THub, T}"/> stub for <see cref="EngagementHub"/>.
    /// </summary>
    private sealed class TrackingEngagementHubContext : IHubContext<EngagementHub, IEngagementClient>
    {
        /// <summary>
        /// Gets the tracking client proxy adapter.
        /// </summary>
        public TrackingHubClients ClientsAdapter { get; } = new();

        /// <inheritdoc/>
        public IHubClients<IEngagementClient> Clients => this.ClientsAdapter;

        /// <inheritdoc/>
        public IGroupManager Groups { get; } = new TrackingGroupManager();
    }

    /// <summary>
    /// Tracking <see cref="IHubClients{T}"/> stub for <see cref="IEngagementClient"/>.
    /// </summary>
    private sealed class TrackingHubClients : IHubClients<IEngagementClient>
    {
        /// <summary>
        /// Optional callback invoked when a group receives a notification.
        /// </summary>
        private Action<string, string>? _callback;

        /// <summary>
        /// Sets the callback invoked when a group receives a notification.
        /// </summary>
        public void SetCallback(Action<string, string> callback) => this._callback = callback;

        /// <inheritdoc/>
        public IEngagementClient All => throw new NotSupportedException();

        /// <inheritdoc/>
        public IEngagementClient AllExcept(IReadOnlyList<string> excludedConnectionIds) => throw new NotSupportedException();

        /// <inheritdoc/>
        public IEngagementClient Client(string connectionId) => throw new NotSupportedException();

        /// <inheritdoc/>
        public IEngagementClient Clients(IReadOnlyList<string> connectionIds) => throw new NotSupportedException();

        /// <inheritdoc/>
        public IEngagementClient Group(string groupName) => new RecordingEngagementClient(json => this._callback?.Invoke(groupName, json));

        /// <inheritdoc/>
        public IEngagementClient GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => this.Group(groupName);

        /// <inheritdoc/>
        public IEngagementClient Groups(IReadOnlyList<string> groupNames) => throw new NotSupportedException();

        /// <inheritdoc/>
        public IEngagementClient User(string userId) => throw new NotSupportedException();

        /// <inheritdoc/>
        public IEngagementClient Users(IReadOnlyList<string> userIds) => throw new NotSupportedException();
    }

    /// <summary>
    /// Recording client proxy implementation of <see cref="IEngagementClient"/>.
    /// </summary>
    private sealed class RecordingEngagementClient(Action<string> onNotified) : IEngagementClient
    {
        /// <inheritdoc/>
        public Task OnViewerQueueUpdatedAsync(string eventJson)
        {
            onNotified(eventJson);
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public Task OnPollUpdatedAsync(string eventJson)
        {
            onNotified(eventJson);
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public Task OnSongQueueUpdatedAsync(string eventJson)
        {
            onNotified(eventJson);
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public Task OnRaffleUpdatedAsync(string eventJson)
        {
            onNotified(eventJson);
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public Task OnRaffleWinnerChatMessageAsync(string eventJson)
        {
            onNotified(eventJson);
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public Task OnBettingPoolUpdatedAsync(string eventJson)
        {
            onNotified(eventJson);
            return Task.CompletedTask;
        }
    }
}
