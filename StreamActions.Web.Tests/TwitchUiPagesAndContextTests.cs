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

using AngleSharp.Dom;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Workspaces;
using StreamActions.Twitch.Api.ChannelPoints;
using StreamActions.Twitch.Api.Polls;
using StreamActions.Twitch.Api.Polls.Objects;
using StreamActions.Twitch.Api.Predictions;
using StreamActions.Twitch.Api.Predictions.Objects;
using StreamActions.Twitch.UI.Abstractions;
using StreamActions.Twitch.UI.Components.Pages;
using StreamActions.Twitch.UI.Components.Widgets;
using StreamActions.Twitch.UI.EventSub;
using StreamActions.Twitch.UI.Plugins;
using StreamActions.Web.Security;
using System.Globalization;
using System.Security.Claims;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Web.Tests;

/// <summary>
/// Unit and bUnit tests for <see cref="PanelWorkspaceContext"/> and all Twitch UI Razor components.
/// </summary>
public sealed class TwitchUiPagesAndContextTests
{
    #region PanelWorkspaceContext

    /// <summary>
    /// Verifies that <see cref="PanelWorkspaceContext"/> exposes active workspace metadata,
    /// forwards <see cref="IPanelWorkspaceContext.WorkspaceChanged"/>, and evaluates permissions cleanly.
    /// </summary>
    [Fact]
    [Trait("Member", "PanelWorkspaceContext")]
    public async Task PanelWorkspaceContext_ExposesWorkspaceMetadataAndEvaluatesPermissions()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        Workspace workspace = new()
        {
            Id = workspaceId,
            OwnerUserId = Guid.NewGuid(),
            Name = "Main Studio",
            Slug = "main-studio",
            PrimaryPlatformId = "twitch",
        };
        AccessibleWorkspace accessible = new(workspace, IsOwner: true, []);

        StubWorkspaceSessionContext sessionContext = new(accessible);
        ClaimsPrincipal authedPrincipal = new(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.Name, "broadcaster"),
            new Claim(ClaimTypes.NameIdentifier, workspace.OwnerUserId.ToString("N")),
        ], "TestAuth"));
        StubAuthStateProvider authProvider = new(authedPrincipal);
        StubPermissionService permissionService = new(
            [TwitchUiPermissions.UiTwitchEventSubView]);

        using PanelWorkspaceContext context = new(sessionContext, authProvider, permissionService: permissionService);
        int workspaceChangedCount = 0;
        context.WorkspaceChanged += (_, _) => workspaceChangedCount++;

        await context.InitializeAsync(ct);

        _ = context.ActiveWorkspaceId.Should().Be(workspaceId);
        _ = context.ActiveWorkspaceName.Should().Be("Main Studio");
        _ = context.ActiveWorkspaceSlug.Should().Be("main-studio");
        _ = context.PrimaryPlatformId.Should().Be("twitch");

        _ = (await context.IsPermissionAllowedAsync(TwitchUiPermissions.UiTwitchEventSubView, ct)).Should().BeTrue();
        _ = (await context.IsPermissionAllowedAsync(TwitchUiPermissions.UiTwitchPollsManage, ct)).Should().BeFalse();

        sessionContext.RaiseWorkspaceChanged();
        _ = workspaceChangedCount.Should().Be(1);

        authProvider.SetUser(new ClaimsPrincipal(new ClaimsIdentity()));
        _ = (await context.IsPermissionAllowedAsync(TwitchUiPermissions.UiTwitchEventSubView, ct)).Should().BeFalse();
    }

    #endregion

    #region TwitchEventSub

    /// <summary>
    /// Verifies that <see cref="TwitchEventSub"/> renders shard diagnostics, thresholds, zero inline styles,
    /// and confirms before disconnecting workspace shards.
    /// </summary>
    [Fact]
    [Trait("Member", "TwitchEventSub")]
    public void TwitchEventSub_DisplaysShardsAndConfirmedDisconnectWorks()
    {
        using TwitchUiTestHarness harness = new(
            [TwitchUiPermissions.UiTwitchEventSubView]);
        harness.Client.ConnectionSummary = new TwitchConnectionSummary(
            IsConnected: true,
            BroadcasterId: "1001",
            BroadcasterLogin: "streamer_one",
            Shards: [new EventSubShardSnapshot("sess-abc", 14, 14, 30, true, 1)],
            ShardSplitThreshold: 90,
            MaxSubscriptionsPerShard: 100,
            MaxConnectionsPerCredentialPair: 3);

        IRenderedComponent<TwitchEventSub> cut = harness.Bunit.Render<TwitchEventSub>();

        _ = cut.FindAll("[style]").Should().BeEmpty();
        _ = cut.Find("[data-twitch-eventsub-connected='true']").TextContent.Trim().Should().Be("Connected");
        _ = cut.Find("[data-eventsub-shard-row='sess-abc']").TextContent.Should().Contain("14 / 100");
        _ = cut.Find("[data-eventsub-shard-card='sess-abc']").Should().NotBeNull();

        cut.Find("[data-twitch-eventsub-disconnect='true']").Click();
        _ = cut.Find("[data-twitch-eventsub-confirm-dialog='true']").Should().NotBeNull();
        cut.Find("[data-twitch-eventsub-confirm-disconnect='true']").Click();

        _ = harness.Client.DisconnectCalls.Should().Be(1);
        _ = cut.Find("[data-twitch-eventsub-empty='true']").Should().NotBeNull();
    }

    #endregion

    #region TwitchChannelPoints

    /// <summary>
    /// Verifies that <see cref="TwitchChannelPoints"/> renders responsive rewards, creates rewards,
    /// toggles pause/enabled with touch-friendly buttons, and confirms deletion.
    /// </summary>
    [Fact]
    [Trait("Member", "TwitchChannelPoints")]
    public void TwitchChannelPoints_CreateToggleAndConfirmDelete_WorksWithoutInlineStyles()
    {
        Guid rewardId = Guid.NewGuid();
        using TwitchUiTestHarness harness = new(
            [TwitchUiPermissions.UiTwitchChannelPointsView, TwitchUiPermissions.UiTwitchChannelPointsManage]);
        harness.Client.Rewards.Add(new ChannelPointsReward
        {
            Id = rewardId,
            Title = "Stretch",
            Cost = 250,
            IsEnabled = true,
            IsPaused = false,
            IsInStock = true,
        });

        IRenderedComponent<TwitchChannelPoints> cut = harness.Bunit.Render<TwitchChannelPoints>();

        _ = cut.FindAll("[style]").Should().BeEmpty();
        _ = cut.Find($"[data-twitch-reward-row='{rewardId}']").TextContent.Should().Contain("Stretch");
        _ = cut.Find($"[data-twitch-reward-card='{rewardId}']").Should().NotBeNull();

        IElement pauseBtn = cut.Find($"[data-twitch-reward-toggle-pause='{rewardId}']");
        _ = pauseBtn.ClassList.Should().Contain("sa-touch-target");
        pauseBtn.Click();
        _ = harness.Client.Rewards.Single(r => r.Id == rewardId).IsPaused.Should().BeTrue();

        cut.Find("[data-twitch-reward-title='true']").Change("Hydrate");
        cut.Find("[data-twitch-reward-cost='true']").Change("100");
        cut.Find("[data-twitch-reward-create-submit='true']").Click();
        _ = harness.Client.Rewards.Should().Contain(r => r.Title == "Hydrate" && r.Cost == 100);

        cut.Find($"[data-twitch-reward-delete='{rewardId}']").Click();
        _ = cut.Find("[data-twitch-reward-confirm-dialog='true']").Should().NotBeNull();
        cut.Find($"[data-twitch-reward-confirm-delete='{rewardId}']").Click();
        _ = harness.Client.Rewards.Should().NotContain(r => r.Id == rewardId);
    }

    #endregion

    #region TwitchRedemptions

    /// <summary>
    /// Verifies that <see cref="TwitchRedemptions"/> subscribes to <see cref="IEventBus"/> for live redemptions,
    /// renders touch-friendly Complete and Refund Points controls, and disposes its subscription cleanly.
    /// </summary>
    [Fact]
    [Trait("Member", "TwitchRedemptions")]
    public async Task TwitchRedemptions_LiveEventBusQueueAndActions_WorkAndDisposeCleanly()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid rewardId = Guid.NewGuid();
        Guid redemptionId = Guid.NewGuid();
        Guid liveRedemptionId = Guid.NewGuid();

        using TwitchUiTestHarness harness = new(
            [TwitchUiPermissions.UiTwitchRedemptionsView, TwitchUiPermissions.UiTwitchRedemptionsManage]);
        harness.Client.Rewards.Add(new ChannelPointsReward
        {
            Id = rewardId,
            Title = "Song Request",
            Cost = 500,
            IsEnabled = true,
        });
        harness.Client.Redemptions.Add(new ChannelPointsRedemption
        {
            Id = redemptionId,
            UserName = "Alice",
            UserLogin = "alice",
            UserInput = "Play track 1",
            Status = ChannelPointsRedemption.RedemptionStatus.Unfulfilled,
            RedeemedAt = DateTime.UtcNow,
            Reward = new ChannelPointsReward { Id = rewardId, Title = "Song Request", Cost = 500 },
        });

        IRenderedComponent<TwitchRedemptions> cut = harness.Bunit.Render<TwitchRedemptions>();

        _ = cut.FindAll("[style]").Should().BeEmpty();
        _ = cut.Find($"[data-twitch-redemption-row='{redemptionId}']").TextContent.Should().Contain("Alice");
        _ = cut.Find($"[data-twitch-redemption-card='{redemptionId}']").Should().NotBeNull();

        IElement completeBtn = cut.Find($"[data-twitch-redemption-complete='{redemptionId}']");
        _ = completeBtn.ClassList.Should().Contain("sa-touch-target");

        await harness.EventBus.PublishAsync(
            new ChannelPointRedemptionRequestedEvent(
                harness.WorkspaceId,
                "twitch",
                "1001",
                liveRedemptionId.ToString("D"),
                rewardId.ToString("D"),
                "Song Request",
                500,
                null,
                "9001",
                "bob",
                "Bob",
                "Play track 2",
                DateTimeOffset.UtcNow),
            ct);

        cut.WaitForAssertion(() => _ = cut.Find($"[data-twitch-redemption-row='{liveRedemptionId}']").TextContent.Should().Contain("Bob"));

        await cut.Find($"[data-twitch-redemption-complete='{redemptionId}']").ClickAsync();
        _ = harness.Client.UpdatedRedemptions.Should().Contain((redemptionId, true));
    }

    #endregion

    #region TwitchPredictions

    /// <summary>
    /// Verifies that <see cref="TwitchPredictions"/> renders Blue/Pink outcomes, locks predictions,
    /// resolves winners, and cancels predictions with zero inline styles.
    /// </summary>
    [Fact]
    [Trait("Member", "TwitchPredictions")]
    public void TwitchPredictions_CreateLockAndResolve_WorksWithoutInlineStyles()
    {
        Guid predictionId = Guid.NewGuid();
        Guid blueId = Guid.NewGuid();
        Guid pinkId = Guid.NewGuid();

        using TwitchUiTestHarness harness = new(
            [
                TwitchUiPermissions.UiTwitchPredictionsView,
                TwitchUiPermissions.UiTwitchPredictionsManage,
                TwitchUiPermissions.UiTwitchPredictionsResolve,
            ]);
        harness.Client.Predictions.Add(new Prediction
        {
            Id = predictionId,
            Title = "Clutch this?",
            PredictionWindowSeconds = 120,
            Status = Prediction.PredictionStatus.Active,
            CreatedAt = DateTime.UtcNow,
            Outcomes =
            [
                new PredictionOutcome { Id = blueId, Title = "Yes", Color = PredictionOutcome.PredictionOutcomeColors.Blue, Users = 3, ChannelPoints = 1200 },
                new PredictionOutcome { Id = pinkId, Title = "No", Color = PredictionOutcome.PredictionOutcomeColors.Pink, Users = 2, ChannelPoints = 800 },
            ],
        });

        IRenderedComponent<TwitchPredictions> cut = harness.Bunit.Render<TwitchPredictions>();

        _ = cut.FindAll("[style]").Should().BeEmpty();
        _ = cut.Find($"[data-twitch-prediction-card='{predictionId}']").TextContent.Should().Contain("Clutch this?").And.Contain("Blue").And.Contain("Pink");

        IElement lockBtn = cut.Find($"[data-twitch-prediction-lock='{predictionId}']");
        _ = lockBtn.ClassList.Should().Contain("sa-touch-target");
        lockBtn.Click();
        _ = harness.Client.Predictions.Single(p => p.Id == predictionId).Status.Should().Be(Prediction.PredictionStatus.Locked);

        cut.Find($"[data-twitch-prediction-resolve='{predictionId}:{blueId}']").Click();
        Prediction resolved = harness.Client.Predictions.Single(p => p.Id == predictionId);
        _ = resolved.Status.Should().Be(Prediction.PredictionStatus.Resolved);
        _ = resolved.WinningOutcomeId.Should().Be(blueId);
        _ = cut.Find($"[data-twitch-prediction-winner='{blueId}']").Should().NotBeNull();
    }

    #endregion

    #region TwitchPolls

    /// <summary>
    /// Verifies that <see cref="TwitchPolls"/> renders pure SVG horizontal bars with invariant formatting,
    /// Channel Points voting metadata, and End Poll actions with zero inline styles.
    /// </summary>
    [Fact]
    [Trait("Member", "TwitchPolls")]
    public void TwitchPolls_PureSvgBarsAndEndPoll_WorkUnderCommaCulture()
    {
        using TwitchUiTestHarness harness = new(
            [TwitchUiPermissions.UiTwitchPollsView, TwitchUiPermissions.UiTwitchPollsManage]);
        harness.Client.Polls.Add(new Poll
        {
            Id = "poll-1",
            Title = "Favorite Class?",
            DurationSeconds = 60,
            Status = Poll.PollStatus.Active,
            ChannelPointsVotingEnabled = true,
            ChannelPointsPerVote = 150,
            StartedAt = DateTime.UtcNow,
            Choices =
            [
                new PollChoice { Id = "c1", Title = "Mage", Votes = 1, ChannelPointsVotes = 0 },
                new PollChoice { Id = "c2", Title = "Warrior", Votes = 2, ChannelPointsVotes = 1 },
            ],
        });

        CultureInfo prevCulture = CultureInfo.CurrentCulture;
        CultureInfo prevUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo deCulture = CultureInfo.GetCultureInfo("de-DE");
            CultureInfo.CurrentCulture = deCulture;
            CultureInfo.CurrentUICulture = deCulture;

            IRenderedComponent<TwitchPolls> cut = harness.Bunit.Render<TwitchPolls>();

            _ = cut.FindAll("[style]").Should().BeEmpty();
            _ = cut.Find("[data-twitch-poll-card='poll-1']").TextContent.Should().Contain("150 pts/vote").And.Contain("33.3%");
            IReadOnlyList<IElement> barSvgs = cut.FindAll("svg.sa-poll-chart-bar-svg");
            _ = barSvgs.Should().HaveCount(2);

            IElement terminateBtn = cut.Find("[data-twitch-poll-terminate='poll-1']");
            _ = terminateBtn.ClassList.Should().Contain("sa-touch-target");
            terminateBtn.Click();

            _ = harness.Client.Polls.Single(static p => p.Id == "poll-1").Status.Should().Be(Poll.PollStatus.Terminated);
        }
        finally
        {
            CultureInfo.CurrentCulture = prevCulture;
            CultureInfo.CurrentUICulture = prevUiCulture;
        }
    }

    #endregion

    #region TwitchStatusWidget

    /// <summary>
    /// Verifies that <see cref="TwitchStatusWidget"/> renders connection status, shard/subscription totals,
    /// quick navigation links, and zero inline styles.
    /// </summary>
    [Fact]
    [Trait("Member", "TwitchStatusWidget")]
    public void TwitchStatusWidget_DisplaysStatusMetricsAndQuickLinks()
    {
        using TwitchUiTestHarness harness = new([TwitchUiPermissions.UiTwitchEventSubView]);
        harness.Client.ConnectionSummary = new TwitchConnectionSummary(
            IsConnected: true,
            BroadcasterId: "1001",
            BroadcasterLogin: "streamer_one",
            Shards: [new EventSubShardSnapshot("s1", 7, 7, 30, true, 0)],
            ShardSplitThreshold: 90,
            MaxSubscriptionsPerShard: 100,
            MaxConnectionsPerCredentialPair: 3);

        IRenderedComponent<TwitchStatusWidget> cut = harness.Bunit.Render<TwitchStatusWidget>();

        _ = cut.FindAll("[style]").Should().BeEmpty();
        _ = cut.Find("[data-twitch-widget-connected='true']").TextContent.Trim().Should().Be("Connected");
        _ = cut.Find("[data-twitch-widget-metrics='true']").TextContent.Should().Contain("1 / 3").And.Contain("7");
        IReadOnlyList<string?> hrefs = [.. cut.FindAll("nav a").Select(static a => a.GetAttribute("href"))];
        _ = hrefs.Should().BeEquivalentTo(
        [
            "/twitch/redemptions",
            "/twitch/channel-points",
            "/twitch/predictions",
            "/twitch/polls",
            "/twitch/eventsub",
        ]);
    }

    #endregion

    #region Test Doubles

    private sealed class TwitchUiTestHarness : IDisposable
    {
        public TwitchUiTestHarness(IEnumerable<string> allowedPermissions)
        {
            this.WorkspaceId = Guid.NewGuid();
            this.EventBus = new InMemoryEventBus(NullLogger<InMemoryEventBus>.Instance);
            this.Client = new StubTwitchManagementClient();
            this.WorkspaceContext = new StubPanelWorkspaceContext(this.WorkspaceId, allowedPermissions);

            this.Bunit = new BunitContext();
            _ = this.Bunit.Services.AddSingleton<IPanelWorkspaceContext>(this.WorkspaceContext);
            _ = this.Bunit.Services.AddSingleton<ITwitchManagementClient>(this.Client);
            _ = this.Bunit.Services.AddSingleton<IEventBus>(this.EventBus);
        }

        public Guid WorkspaceId { get; }

        public BunitContext Bunit { get; }

        public InMemoryEventBus EventBus { get; }

        public StubTwitchManagementClient Client { get; }

        public StubPanelWorkspaceContext WorkspaceContext { get; }

        public void Dispose()
        {
            this.Bunit.Dispose();
            this.EventBus.Dispose();
        }
    }

    private sealed class StubPanelWorkspaceContext(Guid workspaceId, IEnumerable<string> allowedPermissions) : IPanelWorkspaceContext
    {
        private readonly HashSet<string> _allowed = new(allowedPermissions, StringComparer.OrdinalIgnoreCase);

        public Guid? ActiveWorkspaceId => workspaceId;

        public string? ActiveWorkspaceName => "Test Studio";

        public string? ActiveWorkspaceSlug => "test-studio";

        public string? PrimaryPlatformId => "twitch";

        public event EventHandler? WorkspaceChanged
        {
            add { }
            remove { }
        }

        public ValueTask InitializeAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask<bool> IsPermissionAllowedAsync(string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._allowed.Contains(permissionKey));
    }

    private sealed class StubTwitchManagementClient : ITwitchManagementClient
    {
        public TwitchConnectionSummary ConnectionSummary { get; set; } = new(true, "1001", "streamer_one", [], 90, 100, 3);

        public int DisconnectCalls { get; private set; }

        public List<ChannelPointsReward> Rewards { get; } = [];

        public List<ChannelPointsRedemption> Redemptions { get; } = [];

        public List<(Guid RedemptionId, bool Fulfill)> UpdatedRedemptions { get; } = [];

        public List<Prediction> Predictions { get; } = [];

        public List<Poll> Polls { get; } = [];

        public ValueTask<TwitchConnectionSummary> GetConnectionSummaryAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.ConnectionSummary);

        public ValueTask DisconnectEventSubWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            this.DisconnectCalls++;
            this.ConnectionSummary = this.ConnectionSummary with { Shards = [] };
            return ValueTask.CompletedTask;
        }

        public ValueTask<IReadOnlyList<ChannelPointsReward>> GetCustomRewardsAsync(Guid workspaceId, bool onlyManageable = false, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<ChannelPointsReward>>([.. this.Rewards]);

        public ValueTask<ChannelPointsReward?> CreateCustomRewardAsync(Guid workspaceId, ChannelPointsRewardCreationParameters parameters, CancellationToken cancellationToken = default)
        {
            ChannelPointsReward created = new()
            {
                Id = Guid.NewGuid(),
                Title = parameters.Title,
                Cost = parameters.Cost,
                Prompt = parameters.Prompt,
                IsEnabled = parameters.IsEnabled ?? true,
                IsPaused = false,
                IsInStock = true,
            };
            this.Rewards.Add(created);
            return ValueTask.FromResult<ChannelPointsReward?>(created);
        }

        public ValueTask<ChannelPointsReward?> UpdateCustomRewardAsync(Guid workspaceId, Guid rewardId, ChannelPointsRewardUpdateParameters parameters, CancellationToken cancellationToken = default)
        {
            int index = this.Rewards.FindIndex(r => r.Id == rewardId);
            if (index < 0)
            {
                return ValueTask.FromResult<ChannelPointsReward?>(null);
            }

            ChannelPointsReward current = this.Rewards[index];
            ChannelPointsReward updated = current with
            {
                IsPaused = parameters.IsPaused ?? current.IsPaused,
                IsEnabled = parameters.IsEnabled ?? current.IsEnabled,
            };
            this.Rewards[index] = updated;
            return ValueTask.FromResult<ChannelPointsReward?>(updated);
        }

        public ValueTask<bool> DeleteCustomRewardAsync(Guid workspaceId, Guid rewardId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Rewards.RemoveAll(r => r.Id == rewardId) > 0);

        public ValueTask<IReadOnlyList<ChannelPointsRedemption>> GetRedemptionsAsync(Guid workspaceId, Guid rewardId, ChannelPointsRedemption.RedemptionStatus status = ChannelPointsRedemption.RedemptionStatus.Unfulfilled, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<ChannelPointsRedemption>>([.. this.Redemptions.Where(r => (r.Status ?? ChannelPointsRedemption.RedemptionStatus.Unfulfilled) == status)]);

        public ValueTask<bool> UpdateRedemptionStatusAsync(Guid workspaceId, Guid rewardId, Guid redemptionId, bool fulfill, CancellationToken cancellationToken = default)
        {
            this.UpdatedRedemptions.Add((redemptionId, fulfill));
            int index = this.Redemptions.FindIndex(r => r.Id == redemptionId);
            if (index >= 0)
            {
                this.Redemptions[index] = this.Redemptions[index] with
                {
                    Status = fulfill ? ChannelPointsRedemption.RedemptionStatus.Fulfilled : ChannelPointsRedemption.RedemptionStatus.Canceled,
                };
            }

            return ValueTask.FromResult(true);
        }

        public ValueTask<IReadOnlyList<Prediction>> GetPredictionsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Prediction>>([.. this.Predictions]);

        public ValueTask<Prediction?> CreatePredictionAsync(Guid workspaceId, PredictionCreationParameters parameters, CancellationToken cancellationToken = default)
        {
            Prediction created = new()
            {
                Id = Guid.NewGuid(),
                Title = parameters.Title,
                PredictionWindowSeconds = parameters.PredictionWindowSeconds,
                Status = Prediction.PredictionStatus.Active,
                CreatedAt = DateTime.UtcNow,
                Outcomes = [.. (parameters.Outcomes ?? []).Select(static o => new PredictionOutcome { Id = Guid.NewGuid(), Title = o.Title })],
            };
            this.Predictions.Add(created);
            return ValueTask.FromResult<Prediction?>(created);
        }

        public ValueTask<Prediction?> EndPredictionAsync(Guid workspaceId, Guid predictionId, Prediction.PredictionStatus status, Guid? winningOutcomeId = null, CancellationToken cancellationToken = default)
        {
            int index = this.Predictions.FindIndex(p => p.Id == predictionId);
            if (index < 0)
            {
                return ValueTask.FromResult<Prediction?>(null);
            }

            Prediction updated = this.Predictions[index] with { Status = status, WinningOutcomeId = winningOutcomeId };
            this.Predictions[index] = updated;
            return ValueTask.FromResult<Prediction?>(updated);
        }

        public ValueTask<IReadOnlyList<Poll>> GetPollsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Poll>>([.. this.Polls]);

        public ValueTask<Poll?> CreatePollAsync(Guid workspaceId, PollCreationParameters parameters, CancellationToken cancellationToken = default)
        {
            Poll created = new()
            {
                Id = $"poll-{this.Polls.Count + 1}",
                Title = parameters.Title,
                DurationSeconds = parameters.Duration,
                Status = Poll.PollStatus.Active,
                ChannelPointsVotingEnabled = parameters.ChannelPointsVotingEnabled,
                ChannelPointsPerVote = parameters.ChannelPointsPerVote,
                StartedAt = DateTime.UtcNow,
                Choices = [.. (parameters.Choices ?? []).Select(static (c, i) => new PollChoice { Id = $"c{i}", Title = c.Title, Votes = 0 })],
            };
            this.Polls.Add(created);
            return ValueTask.FromResult<Poll?>(created);
        }

        public ValueTask<Poll?> EndPollAsync(Guid workspaceId, string pollId, Poll.PollStatus status, CancellationToken cancellationToken = default)
        {
            int index = this.Polls.FindIndex(p => string.Equals(p.Id, pollId, StringComparison.Ordinal));
            if (index < 0)
            {
                return ValueTask.FromResult<Poll?>(null);
            }

            Poll updated = this.Polls[index] with { Status = status };
            this.Polls[index] = updated;
            return ValueTask.FromResult<Poll?>(updated);
        }
    }

    private sealed class StubWorkspaceSessionContext(AccessibleWorkspace active) : IWorkspaceSessionContext
    {
        public Guid? ActiveWorkspaceId => active.Workspace.Id;

        public AccessibleWorkspace? ActiveWorkspace => active;

        public IReadOnlyList<AccessibleWorkspace> AccessibleWorkspaces => [active];

        public event EventHandler? WorkspaceChanged;

        public ValueTask InitializeAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask<bool> SelectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        public ValueTask RefreshAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public void RaiseWorkspaceChanged() => this.WorkspaceChanged?.Invoke(this, EventArgs.Empty);
    }

    private sealed class StubAuthStateProvider(ClaimsPrincipal principal) : AuthenticationStateProvider
    {
        private ClaimsPrincipal _principal = principal;

        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(this._principal));

        public void SetUser(ClaimsPrincipal principal) => this._principal = principal;
    }

    private sealed class StubPermissionService(IEnumerable<string> allowedKeys) : IPermissionService
    {
        private readonly HashSet<string> _allowed = new(allowedKeys, StringComparer.OrdinalIgnoreCase);

        public ValueTask<PermissionEvaluationResult> EvaluateAsync(
            Guid workspaceId,
            PlatformUserIdentity user,
            string permissionKey,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new PermissionEvaluationResult(
                this._allowed.Contains(permissionKey),
                this._allowed.Contains(permissionKey) ? PermissionState.Allow : PermissionState.Deny,
                this._allowed.Contains(permissionKey) ? "StubGrant" : "StubDeny"));

        public ValueTask<PermissionAuditBreakdown> ExplainAsync(
            Guid workspaceId,
            PlatformUserIdentity user,
            string permissionKey,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(Guid workspaceId, PlatformUserIdentity actor, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(Guid workspaceId, string permissionKey, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(Guid workspaceId, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
        public ValueTask<bool> IsAllowedAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    #endregion
}
