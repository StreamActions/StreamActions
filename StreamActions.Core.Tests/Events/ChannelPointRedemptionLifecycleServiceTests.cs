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
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Events;
using StreamActions.Core.Platforms;
using StreamActions.Core.Templates;
using System.Collections.Concurrent;
using Xunit;

namespace StreamActions.Core.Tests.Events;

/// <summary>
/// Unit tests for <see cref="ChannelPointRedemptionLifecycleService"/> covering auto-fulfill,
/// auto-refund on pre-check/cooldown/<c>{cancel}</c>/<c>{api}</c>/handler rejections/exceptions,
/// and <see cref="ChannelPointRedemptionContext"/> binding.
/// </summary>
public sealed class ChannelPointRedemptionLifecycleServiceTests
{
    #region ProcessRedemptionAsync

    [Fact]
    [Trait("Member", "ProcessRedemptionAsync")]
    public async Task ProcessRedemptionAsyncWhenRoutineAndHandlersSucceedFulfillsCaseInsensitivelyAndBindsContext()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        RecordingUpdater updater = new("Twitch");
        RecordingChatDispatcher chatDispatcher = new();
        TagRegistry registry = CreateRegistryWithCpTestTags();

        ChannelPointRedemptionLifecycleService service = new(
            updaters: [updater],
            handlers: [new StubHandler(new ChannelPointRedemptionHandlerResult(Handled: true, Succeeded: true))],
            tagRegistry: registry,
            outboundChatDispatcher: chatDispatcher,
            timeProvider: fakeTime);

        ChannelPointRedemptionRequestedEvent redemption = CreateRedemptionEvent(platformId: "twitch");
        ChannelPointRedemptionProcessingOptions options = new(
            Template: "{cp_user} redeemed {cp_title}: {cp_input}");

        ChannelPointRedemptionLifecycleResult result = await service.ProcessRedemptionAsync(redemption, options, ct);

        _ = result.Fulfilled.Should().BeTrue();
        _ = result.PlatformStatusUpdated.Should().BeTrue();
        _ = result.Outcome.Should().Be(ChannelPointRedemptionOutcome.Fulfilled);
        _ = result.RenderedReply.Should().Be("Alice redeemed Hydrate: Drink water!");
        _ = updater.Updates.Should().ContainSingle(static u => u.Fulfill);
        _ = chatDispatcher.Messages.Should().ContainSingle().Which.Message.Should().Be("Alice redeemed Hydrate: Drink water!");
    }

    [Fact]
    [Trait("Member", "ProcessRedemptionAsync")]
    public async Task ProcessRedemptionAsyncWhenPreCheckFailsAutoRefundsRedemption()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        RecordingUpdater updater = new("twitch");
        DefaultStreamStatusProvider statusProvider = new();

        ChannelPointRedemptionLifecycleService service = new(
            updaters: [updater],
            streamStatusProvider: statusProvider);

        ChannelPointRedemptionRequestedEvent redemption = CreateRedemptionEvent();
        statusProvider.SetPlatformStatus(redemption.WorkspaceId, "twitch", isLive: false);

        ChannelPointRedemptionLifecycleResult liveFailResult = await service.ProcessRedemptionAsync(
            redemption,
            new ChannelPointRedemptionProcessingOptions(RequireStreamLive: true),
            ct);

        _ = liveFailResult.Fulfilled.Should().BeFalse();
        _ = liveFailResult.PlatformStatusUpdated.Should().BeTrue();
        _ = liveFailResult.Outcome.Should().Be(ChannelPointRedemptionOutcome.CanceledPreCheckFailed);

        ChannelPointRedemptionLifecycleResult customFailResult = await service.ProcessRedemptionAsync(
            redemption,
            new ChannelPointRedemptionProcessingOptions(
                PreCheckAsync: static (_, _) => ValueTask.FromResult(false)),
            ct);

        _ = customFailResult.Fulfilled.Should().BeFalse();
        _ = customFailResult.Outcome.Should().Be(ChannelPointRedemptionOutcome.CanceledPreCheckFailed);
        _ = updater.Updates.Should().HaveCount(2);
        _ = updater.Updates.Should().OnlyContain(static u => !u.Fulfill);
    }

    [Fact]
    [Trait("Member", "ProcessRedemptionAsync")]
    public async Task ProcessRedemptionAsyncWhenOnCooldownAutoRefundsUntilCooldownExpires()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        RecordingUpdater updater = new("twitch");

        ChannelPointRedemptionLifecycleService service = new(
            updaters: [updater],
            timeProvider: fakeTime);

        ChannelPointRedemptionProcessingOptions options = new(GlobalCooldownSeconds: 60);
        string rewardId = Guid.CreateVersion7().ToString();

        ChannelPointRedemptionLifecycleResult first = await service.ProcessRedemptionAsync(CreateRedemptionEvent(rewardId: rewardId), options, ct);
        fakeTime.Advance(TimeSpan.FromSeconds(30));
        ChannelPointRedemptionLifecycleResult duringCooldown = await service.ProcessRedemptionAsync(CreateRedemptionEvent(rewardId: rewardId), options, ct);
        fakeTime.Advance(TimeSpan.FromSeconds(31));
        ChannelPointRedemptionLifecycleResult afterCooldown = await service.ProcessRedemptionAsync(CreateRedemptionEvent(rewardId: rewardId), options, ct);

        _ = first.Fulfilled.Should().BeTrue();
        _ = duringCooldown.Fulfilled.Should().BeFalse();
        _ = duringCooldown.Outcome.Should().Be(ChannelPointRedemptionOutcome.CanceledCooldownActive);
        _ = afterCooldown.Fulfilled.Should().BeTrue();
        _ = updater.Updates.Select(static u => u.Fulfill).Should().Equal(true, false, true);
    }

    [Fact]
    [Trait("Member", "ProcessRedemptionAsync")]
    public async Task ProcessRedemptionAsyncWhenCancelTagEvaluatedAutoRefundsAndSuppressesChatReply()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        RecordingUpdater updater = new("twitch");
        RecordingChatDispatcher chatDispatcher = new();

        ChannelPointRedemptionLifecycleService service = new(
            updaters: [updater],
            outboundChatDispatcher: chatDispatcher);

        ChannelPointRedemptionLifecycleResult result = await service.ProcessRedemptionAsync(
            CreateRedemptionEvent(),
            new ChannelPointRedemptionProcessingOptions(Template: "Starting {cancel \"Queue full\"}"),
            ct);

        _ = result.Fulfilled.Should().BeFalse();
        _ = result.PlatformStatusUpdated.Should().BeTrue();
        _ = result.Outcome.Should().Be(ChannelPointRedemptionOutcome.CanceledTemplateFailed);
        _ = result.Reason.Should().Be("Queue full");
        _ = chatDispatcher.Messages.Should().BeEmpty();
        _ = updater.Updates.Should().ContainSingle(static u => !u.Fulfill);
    }

    [Fact]
    [Trait("Member", "ProcessRedemptionAsync")]
    public async Task ProcessRedemptionAsyncWhenExternalApiFailsAutoRefundsRedemption()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        RecordingUpdater updater = new("twitch");
        FailingHttpClient failingHttp = new();

        ChannelPointRedemptionLifecycleService service = new(
            updaters: [updater],
            safeExternalHttpClient: failingHttp);

        ChannelPointRedemptionLifecycleResult result = await service.ProcessRedemptionAsync(
            CreateRedemptionEvent(),
            new ChannelPointRedemptionProcessingOptions(Template: "{api https://example.com/status}"),
            ct);

        _ = result.Fulfilled.Should().BeFalse();
        _ = result.PlatformStatusUpdated.Should().BeTrue();
        _ = result.Outcome.Should().Be(ChannelPointRedemptionOutcome.CanceledTemplateFailed);
        _ = updater.Updates.Should().ContainSingle(static u => !u.Fulfill);
    }

    [Fact]
    [Trait("Member", "ProcessRedemptionAsync")]
    public async Task ProcessRedemptionAsyncWhenHandlerRejectsOrThrowsAutoRefundsRedemption()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        RecordingUpdater rejectUpdater = new("twitch");
        ChannelPointRedemptionLifecycleService rejectingService = new(
            updaters: [rejectUpdater],
            handlers: [new StubHandler(new ChannelPointRedemptionHandlerResult(Handled: true, Succeeded: false, Reason: "Countdown cap reached"))]);

        ChannelPointRedemptionLifecycleResult rejected = await rejectingService.ProcessRedemptionAsync(CreateRedemptionEvent(), null, ct);

        _ = rejected.Fulfilled.Should().BeFalse();
        _ = rejected.Outcome.Should().Be(ChannelPointRedemptionOutcome.CanceledHandlerRejected);
        _ = rejected.Reason.Should().Be("Countdown cap reached");
        _ = rejectUpdater.Updates.Should().ContainSingle(static u => !u.Fulfill);

        RecordingUpdater throwUpdater = new("twitch");
        ChannelPointRedemptionLifecycleService throwingService = new(
            updaters: [throwUpdater],
            handlers: [new ThrowingHandler()]);

        ChannelPointRedemptionLifecycleResult faulted = await throwingService.ProcessRedemptionAsync(CreateRedemptionEvent(), null, ct);

        _ = faulted.Fulfilled.Should().BeFalse();
        _ = faulted.Outcome.Should().Be(ChannelPointRedemptionOutcome.CanceledException);
        _ = throwUpdater.Updates.Should().ContainSingle(static u => !u.Fulfill);
    }

    [Fact]
    [Trait("Member", "ProcessRedemptionAsync")]
    public async Task ProcessRedemptionAsyncWhenActionFlowFailsAutoRefundsRedemption()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        RecordingUpdater updater = new("twitch");
        StubActionFlowRunner failingRunner = new(succeeded: false, failureReason: "Action failed");

        ChannelPointRedemptionLifecycleService service = new(
            updaters: [updater],
            actionFlowRunner: failingRunner);

        ChannelPointRedemptionLifecycleResult result = await service.ProcessRedemptionAsync(
            CreateRedemptionEvent(),
            new ChannelPointRedemptionProcessingOptions(ActionTaskId: Guid.CreateVersion7()),
            ct);

        _ = result.Fulfilled.Should().BeFalse();
        _ = result.Outcome.Should().Be(ChannelPointRedemptionOutcome.CanceledActionFlowFailed);
        _ = result.Reason.Should().Be("Action failed");
        _ = updater.Updates.Should().ContainSingle(static u => !u.Fulfill);
    }

    #endregion

    private static ChannelPointRedemptionRequestedEvent CreateRedemptionEvent(string platformId = "twitch", string? rewardId = null) =>
        new(
            WorkspaceId: Guid.Parse("11111111-1111-1111-1111-111111111111"),
            PlatformId: platformId,
            ChannelId: "chan-1",
            RedemptionId: Guid.CreateVersion7().ToString(),
            RewardId: rewardId ?? Guid.CreateVersion7().ToString(),
            RewardTitle: "Hydrate",
            RewardCost: 500,
            RewardPrompt: "Remind me to hydrate",
            UserId: "u-1",
            UserLogin: "alice",
            UserDisplayName: "Alice",
            UserInput: "Drink water!",
            RedeemedAtUtc: new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));

    private static TagRegistry CreateRegistryWithCpTestTags()
    {
        List<ICommandTagHandler> handlers =
        [
            .. CoreTagRegistryFactory.CreateDefaultHandlers(),
            new CpPropertyTestTag("cp_user", static ctx => ctx.ChannelPointRedemption?.RedeemerDisplayName),
            new CpPropertyTestTag("cp_title", static ctx => ctx.ChannelPointRedemption?.RewardTitle),
            new CpPropertyTestTag("cp_input", static ctx => ctx.ChannelPointRedemption?.UserInput),
        ];
        return new TagRegistry(handlers);
    }

    private sealed class CpPropertyTestTag(string tagName, Func<ITagEvaluationContext, string?> selector) : ICommandTagHandler
    {
        public string TagName => tagName;

        public ValueTask<TagResult> EvaluateAsync(
            ITagEvaluationContext context,
            IReadOnlyList<TemplateNode> unevaluatedArgs,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(TagResult.FromNonEmpty(selector(context)));
    }

    private sealed class RecordingUpdater(string platformId) : IChannelPointRedemptionUpdater
    {
        public string PlatformId { get; } = platformId;
        public List<(Guid WorkspaceId, string ChannelId, Guid RewardId, Guid RedemptionId, bool Fulfill)> Updates { get; } = [];

        public ValueTask<bool> UpdateRedemptionStatusAsync(
            Guid workspaceId,
            string channelId,
            Guid rewardId,
            Guid redemptionId,
            bool fulfill,
            CancellationToken cancellationToken = default)
        {
            this.Updates.Add((workspaceId, channelId, rewardId, redemptionId, fulfill));
            return ValueTask.FromResult(true);
        }
    }

    private sealed class RecordingChatDispatcher : IOutboundChatDispatcher
    {
        public ConcurrentQueue<OutboundChatMessage> Messages { get; } = new();

        public ValueTask EnqueueAsync(OutboundChatMessage message, CancellationToken cancellationToken = default)
        {
            this.Messages.Enqueue(message);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class StubHandler(ChannelPointRedemptionHandlerResult result) : IChannelPointRedemptionHandler
    {
        public ValueTask<ChannelPointRedemptionHandlerResult> HandleAsync(
            ChannelPointRedemptionRequestedEvent redemption,
            CancellationToken cancellationToken = default) => ValueTask.FromResult(result);
    }

    private sealed class ThrowingHandler : IChannelPointRedemptionHandler
    {
        public ValueTask<ChannelPointRedemptionHandlerResult> HandleAsync(
            ChannelPointRedemptionRequestedEvent redemption,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Boom");
    }

    private sealed class FailingHttpClient : ISafeExternalHttpClient
    {
        public ValueTask<SafeExternalHttpResponse> SendAsync(
            SafeExternalHttpRequest request,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new SafeExternalHttpResponse(
                500,
                "Internal Server Error",
                new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase),
                new Uri("https://example.com/status")));
    }

    private sealed class StubActionFlowRunner(bool succeeded, string? failureReason = null) : IActionFlowRunner
    {
        public ValueTask<ActionExecutionTrace> ExecuteAsync(
            ActionExecutionRequest request,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new ActionExecutionTrace(
                Guid.CreateVersion7(),
                Succeeded: succeeded,
                TotalExecutedSteps: 1,
                TotalDuration: TimeSpan.Zero,
                Steps: [],
                FinalVariables: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                DryRunOutboundMessages: [],
                FailureReason: failureReason));
    }
}
