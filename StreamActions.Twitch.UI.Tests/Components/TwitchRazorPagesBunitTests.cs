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

using AngleSharp.Dom;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Core.Events;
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
using System.Globalization;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Twitch.UI.Tests.Components;

/// <summary>
/// bUnit component tests for all Twitch RCL management pages and dashboard widgets in <c>StreamActions.Twitch.UI</c>.
/// </summary>
public sealed class TwitchRazorPagesBunitTests
{
    #region TwitchRedemptions

    /// <summary>
    /// Verifies that <see cref="TwitchRedemptions"/> renders mobile companion cards with <c>.sa-touch-target</c>
    /// Complete (<see cref="ChannelPointsRedemption.RedemptionStatus.Fulfilled"/>) and Refund (<see cref="ChannelPointsRedemption.RedemptionStatus.Canceled"/>)
    /// buttons, updates statuses cleanly, receives live <see cref="IEventBus"/> pushes, and renders zero inline styles.
    /// </summary>
    [Fact]
    [Trait("Member", "TwitchRedemptions")]
    public async Task TwitchRedemptionsMobileCompanionCardsTouchTargetsAndLiveEventBusWorkWithoutInlineStyles()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid rewardId = Guid.NewGuid();
        Guid firstRedemptionId = Guid.NewGuid();
        Guid secondRedemptionId = Guid.NewGuid();
        Guid liveRedemptionId = Guid.NewGuid();

        using TwitchBunitHarness harness = new(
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
            Id = firstRedemptionId,
            UserName = "Alice",
            UserLogin = "alice",
            UserInput = "Play track 1",
            Status = ChannelPointsRedemption.RedemptionStatus.Unfulfilled,
            RedeemedAt = DateTime.UtcNow,
            Reward = new ChannelPointsReward { Id = rewardId, Title = "Song Request", Cost = 500 },
        });
        harness.Client.Redemptions.Add(new ChannelPointsRedemption
        {
            Id = secondRedemptionId,
            UserName = "Charlie",
            UserLogin = "charlie",
            UserInput = "Play track 2",
            Status = ChannelPointsRedemption.RedemptionStatus.Unfulfilled,
            RedeemedAt = DateTime.UtcNow,
            Reward = new ChannelPointsReward { Id = rewardId, Title = "Song Request", Cost = 500 },
        });

        IRenderedComponent<TwitchRedemptions> cut = harness.Bunit.Render<TwitchRedemptions>();

        _ = cut.FindAll("[style]").Should().BeEmpty();
        _ = cut.Find($"[data-twitch-redemption-row='{firstRedemptionId}']").TextContent.Should().Contain("Alice");

        IElement mobileCard = cut.Find($"[data-twitch-redemption-card='{firstRedemptionId}']");
        _ = mobileCard.ClassList.Should().Contain("sa-datatable-mobile-card");
        _ = mobileCard.TextContent.Should().Contain("Alice").And.Contain("Song Request");

        IElement mobileCompleteBtn = cut.Find($"[data-mobile-twitch-redemption-complete='{firstRedemptionId}']");
        IElement mobileRefundBtn = cut.Find($"[data-mobile-twitch-redemption-refund='{firstRedemptionId}']");
        _ = mobileCompleteBtn.ClassList.Should().Contain("sa-touch-target");
        _ = mobileRefundBtn.ClassList.Should().Contain("sa-touch-target");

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
                "Live request",
                DateTimeOffset.UtcNow),
            ct);

        cut.WaitForAssertion(
            () =>
            {
                _ = cut.Find($"[data-twitch-redemption-row='{liveRedemptionId}']").TextContent.Should().Contain("Bob");
                _ = cut.Find($"[data-twitch-redemption-card='{liveRedemptionId}']").TextContent.Should().Contain("Bob");
            },
            TimeSpan.FromSeconds(5));

        await cut.Find($"[data-mobile-twitch-redemption-complete='{firstRedemptionId}']").ClickAsync();
        _ = harness.Client.UpdatedRedemptions.Should().Contain((firstRedemptionId, true));
        _ = harness.Client.Redemptions.Single(r => r.Id == firstRedemptionId).Status
            .Should().Be(ChannelPointsRedemption.RedemptionStatus.Fulfilled);

        await cut.Find($"[data-mobile-twitch-redemption-refund='{secondRedemptionId}']").ClickAsync();
        _ = harness.Client.UpdatedRedemptions.Should().Contain((secondRedemptionId, false));
        _ = harness.Client.Redemptions.Single(r => r.Id == secondRedemptionId).Status
            .Should().Be(ChannelPointsRedemption.RedemptionStatus.Canceled);
    }

    /// <summary>
    /// Verifies that <see cref="TwitchRedemptions"/> enforces view and manage permissions, hiding mutation actions
    /// for view-only users and showing an unauthorized banner when no redemption permission is granted.
    /// </summary>
    [Fact]
    [Trait("Member", "TwitchRedemptions")]
    public void TwitchRedemptionsPermissionGatingEnforcesViewAndManagePermissions()
    {
        using TwitchBunitHarness unauthorizedHarness = new([]);
        IRenderedComponent<TwitchRedemptions> unauthorizedCut = unauthorizedHarness.Bunit.Render<TwitchRedemptions>();
        _ = unauthorizedCut.FindAll("[style]").Should().BeEmpty();
        _ = unauthorizedCut.Find("[data-twitch-redemptions-unauthorized='true']").Should().NotBeNull();

        Guid rewardId = Guid.NewGuid();
        Guid redemptionId = Guid.NewGuid();
        using TwitchBunitHarness viewOnlyHarness = new([TwitchUiPermissions.UiTwitchRedemptionsView]);
        viewOnlyHarness.Client.Rewards.Add(new ChannelPointsReward
        {
            Id = rewardId,
            Title = "Hydrate",
            Cost = 100,
            IsEnabled = true,
        });
        viewOnlyHarness.Client.Redemptions.Add(new ChannelPointsRedemption
        {
            Id = redemptionId,
            UserName = "ViewerOne",
            UserLogin = "viewer_one",
            Status = ChannelPointsRedemption.RedemptionStatus.Unfulfilled,
            RedeemedAt = DateTime.UtcNow,
            Reward = new ChannelPointsReward { Id = rewardId, Title = "Hydrate", Cost = 100 },
        });

        IRenderedComponent<TwitchRedemptions> viewOnlyCut = viewOnlyHarness.Bunit.Render<TwitchRedemptions>();
        _ = viewOnlyCut.FindAll("[style]").Should().BeEmpty();
        _ = viewOnlyCut.Find($"[data-twitch-redemption-card='{redemptionId}']").TextContent.Should().Contain("ViewerOne");
        _ = viewOnlyCut.FindAll($"[data-twitch-redemption-complete='{redemptionId}']").Should().BeEmpty();
        _ = viewOnlyCut.FindAll($"[data-mobile-twitch-redemption-complete='{redemptionId}']").Should().BeEmpty();
        _ = viewOnlyCut.FindAll($"[data-mobile-twitch-redemption-refund='{redemptionId}']").Should().BeEmpty();
    }

    #endregion

    #region TwitchEventSub

    /// <summary>
    /// Verifies that <see cref="TwitchEventSub"/> renders shard metrics, mobile cards, zero inline styles,
    /// confirmed disconnect behavior, and permission gating.
    /// </summary>
    [Fact]
    [Trait("Member", "TwitchEventSub")]
    public void TwitchEventSubShardsDisconnectAndPermissionGatingWorkWithoutInlineStyles()
    {
        using TwitchBunitHarness unauthorizedHarness = new([]);
        IRenderedComponent<TwitchEventSub> unauthorizedCut = unauthorizedHarness.Bunit.Render<TwitchEventSub>();
        _ = unauthorizedCut.FindAll("[style]").Should().BeEmpty();
        _ = unauthorizedCut.Find("[data-twitch-eventsub-unauthorized='true']").Should().NotBeNull();

        using TwitchBunitHarness harness = new([TwitchUiPermissions.UiTwitchEventSubView]);
        harness.Client.ConnectionSummary = new TwitchConnectionSummary(
            IsConnected: true,
            BroadcasterId: "1001",
            BroadcasterLogin: "streamer_one",
            Shards: [new EventSubShardSnapshot("sess-e2e", 14, 14, 30, true, 1)],
            ShardSplitThreshold: 90,
            MaxSubscriptionsPerShard: 100,
            MaxConnectionsPerCredentialPair: 3);

        IRenderedComponent<TwitchEventSub> cut = harness.Bunit.Render<TwitchEventSub>();

        _ = cut.FindAll("[style]").Should().BeEmpty();
        _ = cut.Find("[data-twitch-eventsub-connected='true']").TextContent.Trim().Should().Be("Connected");
        _ = cut.Find("[data-eventsub-shard-row='sess-e2e']").TextContent.Should().Contain("14 / 100");
        _ = cut.Find("[data-eventsub-shard-card='sess-e2e']").TextContent.Should().Contain("14 / 100");

        IElement disconnectBtn = cut.Find("[data-twitch-eventsub-disconnect='true']");
        _ = disconnectBtn.ClassList.Should().Contain("sa-touch-target");
        disconnectBtn.Click();

        _ = cut.Find("[data-twitch-eventsub-confirm-dialog='true']").Should().NotBeNull();
        cut.Find("[data-twitch-eventsub-confirm-disconnect='true']").Click();

        _ = harness.Client.DisconnectCalls.Should().Be(1);
        _ = cut.Find("[data-twitch-eventsub-empty='true']").Should().NotBeNull();
    }

    /// <summary>
    /// Verifies that <see cref="TwitchEventSub"/> displays transport mode badge, copyable Direct Webhook URL,
    /// custom-OAuth override selector, revocation banners, and Root/admin-gated Conduit shard diagnostics.
    /// </summary>
    [Fact]
    [Trait("Member", "TwitchEventSub")]
    public void TwitchEventSubDisplaysTransportWebhookUrlOverrideRevocationAndAdminOnlyConduitDiagnostics()
    {
        TwitchConduitDiagnostics conduit = new(
            ConduitId: "cond-1234",
            ScopeKey: "root-client",
            DesiredShardCount: 2,
            ActiveShardCount: 3,
            PreferredTransportKind: PlatformShardTransportKind.Webhook,
            ScaleDownCandidateSinceUtc: DateTimeOffset.UtcNow,
            Shards:
            [
                new TwitchConduitShardDiagnostics(0, "source-0", PlatformShardTransportKind.Webhook, "enabled", false, DateTimeOffset.UtcNow.AddMinutes(5)),
                new TwitchConduitShardDiagnostics(2, "source-1", PlatformShardTransportKind.WebSocket, "enabled", true, DateTimeOffset.UtcNow.AddMinutes(5)),
            ]);

        TwitchConnectionSummary webhookSummary = new(
            IsConnected: true,
            BroadcasterId: "1001",
            BroadcasterLogin: "streamer_one",
            Shards: [],
            ShardSplitThreshold: 90,
            MaxSubscriptionsPerShard: 100,
            MaxConnectionsPerCredentialPair: 3,
            TransportMode: TwitchEventSubTransportMode.Webhook,
            WebhookUrl: "https://panel.example.com/webhooks/twitch/eventsub/11111111-1111-1111-1111-111111111111",
            CanOverrideTransport: true,
            WorkspaceTransportOverride: "Webhook",
            RequiresReauthorization: true,
            PendingResubscribe: true,
            ConduitDiagnostics: conduit);

        using TwitchBunitHarness nonAdminHarness = new([TwitchUiPermissions.UiTwitchEventSubView]);
        nonAdminHarness.Client.ConnectionSummary = webhookSummary;
        IRenderedComponent<TwitchEventSub> nonAdminCut = nonAdminHarness.Bunit.Render<TwitchEventSub>();
        _ = nonAdminCut.FindAll("[style]").Should().BeEmpty();
        _ = nonAdminCut.Find("[data-twitch-eventsub-transport-mode='Webhook']").TextContent.Trim().Should().Be("Direct Webhook");
        _ = nonAdminCut.Find("[data-twitch-eventsub-webhook-url='true']").GetAttribute("value").Should().Be(webhookSummary.WebhookUrl);
        _ = nonAdminCut.Find("[data-twitch-eventsub-reauth-required='true']").Should().NotBeNull();
        _ = nonAdminCut.Find("[data-twitch-eventsub-resubscribe-pending='true']").Should().NotBeNull();
        _ = nonAdminCut.FindAll("[data-twitch-eventsub-conduit='true']").Should().BeEmpty();

        nonAdminCut.Find("[data-twitch-eventsub-transport-select='true']").Change("WebSocket");
        nonAdminCut.Find("[data-twitch-eventsub-transport-save='true']").Click();
        _ = nonAdminHarness.Client.SavedTransportOverrides.Should().ContainSingle().Which.Should().Be("WebSocket");

        using TwitchBunitHarness adminHarness = new([TwitchUiPermissions.UiTwitchEventSubView], isRootOrAdmin: true);
        adminHarness.Client.ConnectionSummary = webhookSummary;
        IRenderedComponent<TwitchEventSub> adminCut = adminHarness.Bunit.Render<TwitchEventSub>();
        _ = adminCut.FindAll("[style]").Should().BeEmpty();
        _ = adminCut.Find("[data-twitch-eventsub-conduit='true']").Should().NotBeNull();
        _ = adminCut.Find("[data-twitch-conduit-id='true']").TextContent.Should().Be("cond-1234");
        _ = adminCut.Find("[data-twitch-conduit-counts='true']").TextContent.Should().Be("2 / 3");
        _ = adminCut.Find("[data-twitch-conduit-shard-row='0']").TextContent.Should().Contain("source-0");
        _ = adminCut.Find("[data-twitch-conduit-handoff='2']").TextContent.Should().Contain("Handing off");
    }

    #endregion

    #region TwitchChannelPoints

    /// <summary>
    /// Verifies that <see cref="TwitchChannelPoints"/> renders rewards in both desktop rows and mobile cards,
    /// supports creation, pause/enable toggling, confirmed deletion, permission gating, and zero inline styles.
    /// </summary>
    [Fact]
    [Trait("Member", "TwitchChannelPoints")]
    public void TwitchChannelPointsRewardsCrudAndPermissionGatingWorkWithoutInlineStyles()
    {
        using TwitchBunitHarness unauthorizedHarness = new([]);
        IRenderedComponent<TwitchChannelPoints> unauthorizedCut = unauthorizedHarness.Bunit.Render<TwitchChannelPoints>();
        _ = unauthorizedCut.FindAll("[style]").Should().BeEmpty();
        _ = unauthorizedCut.Find("[data-twitch-rewards-unauthorized='true']").Should().NotBeNull();

        Guid rewardId = Guid.NewGuid();
        using TwitchBunitHarness viewOnlyHarness = new([TwitchUiPermissions.UiTwitchChannelPointsView]);
        viewOnlyHarness.Client.Rewards.Add(new ChannelPointsReward
        {
            Id = rewardId,
            Title = "Stretch",
            Cost = 250,
            IsEnabled = true,
            IsPaused = false,
            IsInStock = true,
        });

        IRenderedComponent<TwitchChannelPoints> viewOnlyCut = viewOnlyHarness.Bunit.Render<TwitchChannelPoints>();
        _ = viewOnlyCut.FindAll("[style]").Should().BeEmpty();
        _ = viewOnlyCut.FindAll("[data-twitch-reward-create-section='true']").Should().BeEmpty();
        _ = viewOnlyCut.FindAll($"[data-twitch-reward-delete='{rewardId}']").Should().BeEmpty();

        using TwitchBunitHarness manageHarness = new(
            [TwitchUiPermissions.UiTwitchChannelPointsView, TwitchUiPermissions.UiTwitchChannelPointsManage]);
        manageHarness.Client.Rewards.Add(new ChannelPointsReward
        {
            Id = rewardId,
            Title = "Stretch",
            Cost = 250,
            IsEnabled = true,
            IsPaused = false,
            IsInStock = true,
        });

        IRenderedComponent<TwitchChannelPoints> cut = manageHarness.Bunit.Render<TwitchChannelPoints>();

        _ = cut.FindAll("[style]").Should().BeEmpty();
        _ = cut.Find($"[data-twitch-reward-row='{rewardId}']").TextContent.Should().Contain("Stretch");
        _ = cut.Find($"[data-twitch-reward-card='{rewardId}']").TextContent.Should().Contain("250 pts");

        IElement mobilePauseBtn = cut.Find($"[data-mobile-twitch-reward-toggle-pause='{rewardId}']");
        _ = mobilePauseBtn.ClassList.Should().Contain("sa-touch-target");
        mobilePauseBtn.Click();
        _ = manageHarness.Client.Rewards.Single(r => r.Id == rewardId).IsPaused.Should().BeTrue();

        cut.Find("[data-twitch-reward-title='true']").Change("Hydrate");
        cut.Find("[data-twitch-reward-cost='true']").Change("100");
        cut.Find("[data-twitch-reward-create-submit='true']").Click();
        _ = manageHarness.Client.Rewards.Should().Contain(r => r.Title == "Hydrate" && r.Cost == 100);

        cut.Find($"[data-mobile-twitch-reward-delete='{rewardId}']").Click();
        _ = cut.Find("[data-twitch-reward-confirm-dialog='true']").Should().NotBeNull();
        cut.Find($"[data-twitch-reward-confirm-delete='{rewardId}']").Click();
        _ = manageHarness.Client.Rewards.Should().NotContain(r => r.Id == rewardId);
    }

    #endregion

    #region TwitchPredictions

    /// <summary>
    /// Verifies that <see cref="TwitchPredictions"/> renders outcomes, locks and resolves predictions,
    /// enforces view/manage/resolve permissions, and renders zero inline styles.
    /// </summary>
    [Fact]
    [Trait("Member", "TwitchPredictions")]
    public void TwitchPredictionsLifecycleAndPermissionGatingWorkWithoutInlineStyles()
    {
        using TwitchBunitHarness unauthorizedHarness = new([]);
        IRenderedComponent<TwitchPredictions> unauthorizedCut = unauthorizedHarness.Bunit.Render<TwitchPredictions>();
        _ = unauthorizedCut.FindAll("[style]").Should().BeEmpty();
        _ = unauthorizedCut.Find("[data-twitch-predictions-unauthorized='true']").Should().NotBeNull();

        Guid predictionId = Guid.NewGuid();
        Guid blueId = Guid.NewGuid();
        Guid pinkId = Guid.NewGuid();

        using TwitchBunitHarness harness = new(
            [
                TwitchUiPermissions.UiTwitchPredictionsView,
                TwitchUiPermissions.UiTwitchPredictionsManage,
                TwitchUiPermissions.UiTwitchPredictionsResolve,
            ]);
        harness.Client.Predictions.Add(new Prediction
        {
            Id = predictionId,
            Title = "Clutch this round?",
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
        _ = cut.Find($"[data-twitch-prediction-card='{predictionId}']").TextContent
            .Should().Contain("Clutch this round?").And.Contain("Blue").And.Contain("Pink");

        IElement lockBtn = cut.Find($"[data-twitch-prediction-lock='{predictionId}']");
        _ = lockBtn.ClassList.Should().Contain("sa-touch-target");
        lockBtn.Click();
        _ = harness.Client.Predictions.Single(p => p.Id == predictionId).Status.Should().Be(Prediction.PredictionStatus.Locked);

        IElement resolveBtn = cut.Find($"[data-twitch-prediction-resolve='{predictionId}:{blueId}']");
        _ = resolveBtn.ClassList.Should().Contain("sa-touch-target");
        resolveBtn.Click();

        Prediction resolved = harness.Client.Predictions.Single(p => p.Id == predictionId);
        _ = resolved.Status.Should().Be(Prediction.PredictionStatus.Resolved);
        _ = resolved.WinningOutcomeId.Should().Be(blueId);
        _ = cut.Find($"[data-twitch-prediction-winner='{blueId}']").Should().NotBeNull();
    }

    #endregion

    #region TwitchPolls

    /// <summary>
    /// Verifies that <see cref="TwitchPolls"/> renders pure SVG horizontal vote bars with invariant coordinates,
    /// Channel Points voting metadata, End Poll actions, permission gating, and zero inline styles.
    /// </summary>
    [Fact]
    [Trait("Member", "TwitchPolls")]
    public void TwitchPollsPureSvgBarsCultureInvarianceAndPermissionGatingWorkWithoutInlineStyles()
    {
        using TwitchBunitHarness unauthorizedHarness = new([]);
        IRenderedComponent<TwitchPolls> unauthorizedCut = unauthorizedHarness.Bunit.Render<TwitchPolls>();
        _ = unauthorizedCut.FindAll("[style]").Should().BeEmpty();
        _ = unauthorizedCut.Find("[data-twitch-polls-unauthorized='true']").Should().NotBeNull();

        using TwitchBunitHarness harness = new(
            [TwitchUiPermissions.UiTwitchPollsView, TwitchUiPermissions.UiTwitchPollsManage]);
        harness.Client.Polls.Add(new Poll
        {
            Id = "poll-bunit-1",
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
            _ = cut.Find("[data-twitch-poll-card='poll-bunit-1']").TextContent.Should().Contain("150 pts/vote").And.Contain("33.3%");

            IReadOnlyList<IElement> barSvgs = cut.FindAll("svg.sa-poll-chart-bar-svg");
            _ = barSvgs.Should().HaveCount(2);

            IReadOnlyList<IElement> filledRects = cut.FindAll("svg.sa-poll-chart-bar-svg rect[fill]");
            _ = filledRects.Should().HaveCount(2);
            _ = filledRects[0].GetAttribute("width").Should().Be("33.333");
            _ = filledRects[1].GetAttribute("width").Should().Be("66.667");

            IElement terminateBtn = cut.Find("[data-twitch-poll-terminate='poll-bunit-1']");
            _ = terminateBtn.ClassList.Should().Contain("sa-touch-target");
            terminateBtn.Click();

            _ = harness.Client.Polls.Single(static p => p.Id == "poll-bunit-1").Status.Should().Be(Poll.PollStatus.Terminated);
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
    /// Verifies that <see cref="TwitchStatusWidget"/> renders connection status, EventSub shard/subscription metrics,
    /// quick navigation links with <c>.sa-touch-target</c>, error states, and zero inline styles.
    /// </summary>
    [Fact]
    [Trait("Member", "TwitchStatusWidget")]
    public void TwitchStatusWidgetStatusMetricsQuickLinksAndErrorStateWorkWithoutInlineStyles()
    {
        using TwitchBunitHarness harness = new([TwitchUiPermissions.UiTwitchEventSubView]);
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
        _ = cut.Find("[data-twitch-status-widget='true']").TextContent.Should().Contain("@streamer_one");
        _ = cut.Find("[data-twitch-widget-connected='true']").TextContent.Trim().Should().Be("Connected");
        _ = cut.Find("[data-twitch-widget-metrics='true']").TextContent.Should().Contain("1 / 3").And.Contain("7");

        IReadOnlyList<IElement> links = cut.FindAll("nav a");
        _ = links.Should().HaveCount(5);
        foreach (IElement link in links)
        {
            _ = link.ClassList.Should().Contain("sa-touch-target");
        }

        IReadOnlyList<string?> hrefs = [.. links.Select(static a => a.GetAttribute("href"))];
        _ = hrefs.Should().BeEquivalentTo(
        [
            "/twitch/redemptions",
            "/twitch/channel-points",
            "/twitch/predictions",
            "/twitch/polls",
            "/twitch/eventsub",
        ]);

        using TwitchBunitHarness errorHarness = new([TwitchUiPermissions.UiTwitchEventSubView]);
        errorHarness.Client.ThrowOnGetSummary = true;
        IRenderedComponent<TwitchStatusWidget> errorCut = errorHarness.Bunit.Render<TwitchStatusWidget>();
        _ = errorCut.FindAll("[style]").Should().BeEmpty();
        _ = errorCut.Find("[role='alert']").TextContent.Should().Contain("Simulated summary failure");
    }

    #endregion

    #region TestDoubles

    /// <summary>
    /// Isolated bUnit test harness wiring a deterministic <see cref="StubTwitchManagementClient"/>,
    /// <see cref="StubPanelWorkspaceContext"/>, and <see cref="InMemoryEventBus"/>.
    /// </summary>
    private sealed class TwitchBunitHarness : IDisposable
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="TwitchBunitHarness"/> class.
        /// </summary>
        /// <param name="allowedPermissions">Permission keys granted to the active test user.</param>
        /// <param name="isRootOrAdmin">Whether the simulated authenticated user has Root privileges.</param>
        public TwitchBunitHarness(IEnumerable<string> allowedPermissions, bool isRootOrAdmin = false)
        {
            this.WorkspaceId = Guid.NewGuid();
            this.EventBus = new InMemoryEventBus(NullLogger<InMemoryEventBus>.Instance);
            this.Client = new StubTwitchManagementClient();
            this.WorkspaceContext = new StubPanelWorkspaceContext(this.WorkspaceId, allowedPermissions);

            this.Bunit = new BunitContext();
            _ = this.Bunit.Services.AddSingleton<IPanelWorkspaceContext>(this.WorkspaceContext);
            _ = this.Bunit.Services.AddSingleton<ITwitchManagementClient>(this.Client);
            _ = this.Bunit.Services.AddSingleton<IEventBus>(this.EventBus);
            _ = this.Bunit.Services.AddSingleton<Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider>(
                new StubAuthStateProvider(isRootOrAdmin));
        }

        /// <summary>
        /// Gets the active workspace identifier.
        /// </summary>
        public Guid WorkspaceId { get; }

        /// <summary>
        /// Gets the bUnit rendering context.
        /// </summary>
        public BunitContext Bunit { get; }

        /// <summary>
        /// Gets the in-memory event bus instance.
        /// </summary>
        public InMemoryEventBus EventBus { get; }

        /// <summary>
        /// Gets the deterministic stub management client.
        /// </summary>
        public StubTwitchManagementClient Client { get; }

        /// <summary>
        /// Gets the stub panel workspace context.
        /// </summary>
        public StubPanelWorkspaceContext WorkspaceContext { get; }

        /// <summary>
        /// Disposes the bUnit context and event bus.
        /// </summary>
        public void Dispose()
        {
            this.Bunit.Dispose();
            this.EventBus.Dispose();
        }
    }

    /// <summary>
    /// Deterministic <see cref="IPanelWorkspaceContext"/> stub for bUnit tests.
    /// </summary>
    /// <param name="workspaceId">The active workspace identifier.</param>
    /// <param name="allowedPermissions">The granted permission keys.</param>
    private sealed class StubPanelWorkspaceContext(Guid workspaceId, IEnumerable<string> allowedPermissions) : IPanelWorkspaceContext
    {
        /// <summary>
        /// Granted permission key set.
        /// </summary>
        private readonly HashSet<string> _allowed = new(allowedPermissions, StringComparer.OrdinalIgnoreCase);

        /// <inheritdoc />
        public Guid? ActiveWorkspaceId => workspaceId;

        /// <inheritdoc />
        public string? ActiveWorkspaceName => "Test Studio";

        /// <inheritdoc />
        public string? ActiveWorkspaceSlug => "test-studio";

        /// <inheritdoc />
        public string? PrimaryPlatformId => "twitch";

        /// <inheritdoc />
        public event EventHandler? WorkspaceChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc />
        public ValueTask InitializeAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<bool> IsPermissionAllowedAsync(string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._allowed.Contains(permissionKey));
    }

    /// <summary>
    /// In-memory <see cref="ITwitchManagementClient"/> test double for bUnit component verification.
    /// </summary>
    private sealed class StubTwitchManagementClient : ITwitchManagementClient
    {
        /// <summary>
        /// Gets or sets whether <see cref="GetConnectionSummaryAsync"/> throws an exception for error-state testing.
        /// </summary>
        public bool ThrowOnGetSummary { get; set; }

        /// <summary>
        /// Gets or sets the connection summary returned by <see cref="GetConnectionSummaryAsync"/>.
        /// </summary>
        public TwitchConnectionSummary ConnectionSummary { get; set; } = new(true, "1001", "streamer_one", [], 90, 100, 3);

        /// <summary>
        /// Gets the number of disconnect calls recorded.
        /// </summary>
        public int DisconnectCalls { get; private set; }

        /// <summary>
        /// Gets the saved workspace transport overrides recorded.
        /// </summary>
        public List<string> SavedTransportOverrides { get; } = [];

        /// <summary>
        /// Gets the mutable list of custom rewards.
        /// </summary>
        public List<ChannelPointsReward> Rewards { get; } = [];

        /// <summary>
        /// Gets the mutable list of redemptions.
        /// </summary>
        public List<ChannelPointsRedemption> Redemptions { get; } = [];

        /// <summary>
        /// Gets the recorded redemption status update invocations.
        /// </summary>
        public List<(Guid RedemptionId, bool Fulfill)> UpdatedRedemptions { get; } = [];

        /// <summary>
        /// Gets the mutable list of predictions.
        /// </summary>
        public List<Prediction> Predictions { get; } = [];

        /// <summary>
        /// Gets the mutable list of polls.
        /// </summary>
        public List<Poll> Polls { get; } = [];

        /// <inheritdoc />
        public ValueTask<TwitchConnectionSummary> GetConnectionSummaryAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            this.ThrowOnGetSummary
                ? ValueTask.FromException<TwitchConnectionSummary>(new InvalidOperationException("Simulated summary failure"))
                : ValueTask.FromResult(this.ConnectionSummary);

        /// <inheritdoc />
        public ValueTask DisconnectEventSubWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            this.DisconnectCalls++;
            this.ConnectionSummary = this.ConnectionSummary with { Shards = [] };
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        public ValueTask SetWorkspaceTransportOverrideAsync(Guid workspaceId, string transportMode, CancellationToken cancellationToken = default)
        {
            this.SavedTransportOverrides.Add(transportMode);
            this.ConnectionSummary = this.ConnectionSummary with { WorkspaceTransportOverride = transportMode };
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<ChannelPointsReward>> GetCustomRewardsAsync(Guid workspaceId, bool onlyManageable = false, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<ChannelPointsReward>>([.. this.Rewards]);

        /// <inheritdoc />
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

        /// <inheritdoc />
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

        /// <inheritdoc />
        public ValueTask<bool> DeleteCustomRewardAsync(Guid workspaceId, Guid rewardId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Rewards.RemoveAll(r => r.Id == rewardId) > 0);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<ChannelPointsRedemption>> GetRedemptionsAsync(Guid workspaceId, Guid rewardId, ChannelPointsRedemption.RedemptionStatus status = ChannelPointsRedemption.RedemptionStatus.Unfulfilled, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<ChannelPointsRedemption>>([.. this.Redemptions.Where(r => (r.Status ?? ChannelPointsRedemption.RedemptionStatus.Unfulfilled) == status)]);

        /// <inheritdoc />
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

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<Prediction>> GetPredictionsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Prediction>>([.. this.Predictions]);

        /// <inheritdoc />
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

        /// <inheritdoc />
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

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<Poll>> GetPollsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Poll>>([.. this.Polls]);

        /// <inheritdoc />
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

        /// <inheritdoc />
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

    /// <summary>
    /// Minimal <see cref="Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider"/> stub for Root/admin bUnit assertions.
    /// </summary>
    /// <param name="isRoot">Whether the user principal carries the <c>sa:is_root=true</c> claim.</param>
    private sealed class StubAuthStateProvider(bool isRoot) : Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider
    {
        /// <inheritdoc />
        public override Task<Microsoft.AspNetCore.Components.Authorization.AuthenticationState> GetAuthenticationStateAsync()
        {
            System.Security.Claims.ClaimsIdentity identity = new(
                isRoot ? [new System.Security.Claims.Claim("sa:is_root", "true")] : [],
                authenticationType: "Test");
            return Task.FromResult(new Microsoft.AspNetCore.Components.Authorization.AuthenticationState(new System.Security.Claims.ClaimsPrincipal(identity)));
        }
    }

    #endregion
}
