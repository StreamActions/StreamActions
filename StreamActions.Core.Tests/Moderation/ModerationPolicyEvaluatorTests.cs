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
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Moderation;
using Xunit;

namespace StreamActions.Core.Tests.Moderation;

/// <summary>
/// Unit tests for <see cref="ModerationPolicyEvaluator"/>, <see cref="ModerationPunishmentPolicy"/>, and <see cref="ModerationEnforcementExecutor"/>.
/// </summary>
public sealed class ModerationPolicyEvaluatorTests
{
    #region Evaluate

    [Fact]
    [Trait("Member", "Evaluate")]
    public void EvaluateStaticModeReturnsStaticStepWithoutIncrementingStrikes()
    {
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        ModerationPolicyEvaluator evaluator = new(timeProvider);
        ModerationPunishmentPolicy policy = ModerationPunishmentPolicy.CreateStatic(
            actionType: ModerationActionType.Timeout,
            durationSeconds: 120,
            sendWarning: true,
            warningTemplate: "No links allowed");

        UserModerationRecord existing = new()
        {
            StrikeCount = 3,
            LastOffenseAtUtc = timeProvider.GetUtcNow().AddMinutes(-5),
        };

        ModerationPolicyDecision decision = evaluator.Evaluate(
            policy,
            WarningDeliveryMode.PlatformNativeWarningWithChatFallback,
            existing);

        _ = decision.ActionType.Should().Be(ModerationActionType.Timeout);
        _ = decision.DurationSeconds.Should().Be(120);
        _ = decision.SendWarning.Should().BeTrue();
        _ = decision.WarningTemplate.Should().Be("No links allowed");
        _ = decision.ShouldIncrementStrikes.Should().BeFalse();
        _ = decision.NewStrikeCount.Should().Be(3);
        _ = decision.StrikesDecayed.Should().BeFalse();
    }

    [Theory]
    [InlineData(0, 1, ModerationActionType.WarnOnly, null)]
    [InlineData(1, 2, ModerationActionType.DeleteAndWarn, null)]
    [InlineData(2, 3, ModerationActionType.Timeout, 300)]
    [InlineData(3, 4, ModerationActionType.PermanentBan, null)]
    [InlineData(10, 11, ModerationActionType.PermanentBan, null)]
    [Trait("Member", "Evaluate")]
    public void EvaluateEscalatingLadderSelectsAndClampsSteps(
        int existingStrikes,
        int expectedNewStrikes,
        ModerationActionType expectedAction,
        int? expectedDuration)
    {
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        ModerationPolicyEvaluator evaluator = new(timeProvider);
        ModerationPunishmentPolicy policy = ModerationPunishmentPolicy.CreateEscalating(
        [
            new() { ActionType = ModerationActionType.WarnOnly, SendWarning = true },
            new() { ActionType = ModerationActionType.DeleteAndWarn, SendWarning = true },
            new() { ActionType = ModerationActionType.Timeout, DurationSeconds = 300, SendWarning = true },
            new() { ActionType = ModerationActionType.PermanentBan, SendWarning = false },
        ]);

        UserModerationRecord? existing = existingStrikes > 0
            ? new()
            {
                StrikeCount = existingStrikes,
                LastOffenseAtUtc = timeProvider.GetUtcNow().AddMinutes(-10),
            }
            : null;

        ModerationPolicyDecision decision = evaluator.Evaluate(
            policy,
            WarningDeliveryMode.ChatMessageOnly,
            existing);

        _ = decision.NewStrikeCount.Should().Be(expectedNewStrikes);
        _ = decision.ShouldIncrementStrikes.Should().BeTrue();
        _ = decision.StrikesDecayed.Should().BeFalse();
        _ = decision.ActionType.Should().Be(expectedAction);
        _ = decision.DurationSeconds.Should().Be(expectedDuration);
    }

    [Fact]
    [Trait("Member", "Evaluate")]
    public void EvaluateEscalatingStrikeDecayWindowExpiredResetsStrikesToOne()
    {
        DateTimeOffset start = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(start);
        ModerationPolicyEvaluator evaluator = new(timeProvider);
        ModerationPunishmentPolicy policy = ModerationPunishmentPolicy.CreateEscalating(
            [
                new() { ActionType = ModerationActionType.WarnOnly, SendWarning = true },
                new() { ActionType = ModerationActionType.Timeout, DurationSeconds = 600, SendWarning = true },
            ],
            strikeDecayWindowSeconds: 3600);

        UserModerationRecord existing = new()
        {
            StrikeCount = 2,
            LastOffenseAtUtc = start,
        };

        timeProvider.Advance(TimeSpan.FromSeconds(3600));
        ModerationPolicyDecision beforeExpiry = evaluator.Evaluate(
            policy,
            WarningDeliveryMode.ChatMessageOnly,
            existing);

        _ = beforeExpiry.StrikesDecayed.Should().BeFalse();
        _ = beforeExpiry.NewStrikeCount.Should().Be(3);

        timeProvider.Advance(TimeSpan.FromSeconds(1));
        ModerationPolicyDecision afterExpiry = evaluator.Evaluate(
            policy,
            WarningDeliveryMode.ChatMessageOnly,
            existing);

        _ = afterExpiry.StrikesDecayed.Should().BeTrue();
        _ = afterExpiry.NewStrikeCount.Should().Be(1);
        _ = afterExpiry.ActionType.Should().Be(ModerationActionType.WarnOnly);
    }

    [Fact]
    [Trait("Member", "Evaluate")]
    public void EvaluateWarningDeliveryModePrecedenceUsesStepThenPolicyThenWorkspaceDefault()
    {
        ModerationPolicyEvaluator evaluator = new(new FakeTimeProvider());

        ModerationPunishmentPolicy stepOverridePolicy = ModerationPunishmentPolicy.CreateEscalating(
            [
                new()
                {
                    ActionType = ModerationActionType.DeleteAndWarn,
                    SendWarning = true,
                    WarningDeliveryModeOverride = WarningDeliveryMode.Silent,
                },
            ],
            warningDeliveryMode: WarningDeliveryMode.ChatMessageOnly);

        ModerationPolicyDecision stepDecision = evaluator.Evaluate(
            stepOverridePolicy,
            WarningDeliveryMode.PlatformNativeWarningOnly);

        _ = stepDecision.EffectiveWarningDeliveryMode.Should().Be(WarningDeliveryMode.Silent);
        _ = stepDecision.SendWarning.Should().BeFalse();

        ModerationPunishmentPolicy policyOverride = ModerationPunishmentPolicy.CreateStatic(
            warningDeliveryMode: WarningDeliveryMode.ChatMessageOnly);

        ModerationPolicyDecision policyDecision = evaluator.Evaluate(
            policyOverride,
            WarningDeliveryMode.PlatformNativeWarningOnly);

        _ = policyDecision.EffectiveWarningDeliveryMode.Should().Be(WarningDeliveryMode.ChatMessageOnly);
        _ = policyDecision.SendWarning.Should().BeTrue();

        ModerationPunishmentPolicy defaultPolicy = ModerationPunishmentPolicy.CreateDefault();
        ModerationPolicyDecision workspaceDecision = evaluator.Evaluate(
            defaultPolicy,
            WarningDeliveryMode.PlatformNativeWarningOnly);

        _ = workspaceDecision.EffectiveWarningDeliveryMode.Should().Be(WarningDeliveryMode.PlatformNativeWarningOnly);
    }

    [Fact]
    [Trait("Member", "Evaluate")]
    public void ModerationPunishmentPolicyJsonRoundTripPreservesModeStepsAndCategoryMap()
    {
        ModerationPunishmentPolicy policy = ModerationPunishmentPolicy.CreateEscalating(
            [
                new() { ActionType = ModerationActionType.DeleteAndWarn, SendWarning = true, WarningTemplate = "Strike 1" },
                new() { ActionType = ModerationActionType.Timeout, DurationSeconds = 300, SendWarning = false },
            ],
            strikeDecayWindowSeconds: 7200,
            warningDeliveryMode: WarningDeliveryMode.PlatformNativeWarningWithChatFallback);

        string json = policy.ToJson();
        ModerationPunishmentPolicy? deserialized = ModerationPunishmentPolicy.FromJson(json);

        _ = deserialized.Should().BeEquivalentTo(policy);

        Dictionary<ModerationFilterCategory, ModerationPunishmentPolicy> map = new()
        {
            [ModerationFilterCategory.Links] = policy,
        };

        string mapJson = ModerationPunishmentPolicy.SerializeCategoryPolicies(map);
        Dictionary<ModerationFilterCategory, ModerationPunishmentPolicy> restoredMap =
            ModerationPunishmentPolicy.DeserializeCategoryPolicies(mapJson);

        _ = restoredMap.Should().ContainKey(ModerationFilterCategory.Links);
        _ = restoredMap[ModerationFilterCategory.Links].Should().BeEquivalentTo(policy);
    }

    #endregion

    #region ExecuteAsync

    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task ExecuteAsyncNativeWarningWithChatFallbackUsesNativeWhenSupportedAndSucceeds()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        StubChatPlatform platform = new(supportsNativeWarnings: true, warnResult: true);
        RecordingOutboundDispatcher dispatcher = new();
        ModerationEnforcementExecutor executor = new(dispatcher);
        IChatMessage message = CreateMessage();

        ModerationEnforcementResult result = await executor.ExecuteAsync(
            platform,
            message,
            ModerationActionType.DeleteAndWarn,
            timeoutDurationSeconds: null,
            WarningDeliveryMode.PlatformNativeWarningWithChatFallback,
            sendWarning: true,
            warningMessage: "Stop posting links",
            reason: "Links disabled",
            ct);

        _ = result.ActionExecuted.Should().BeTrue();
        _ = result.NativeWarningAttempted.Should().BeTrue();
        _ = result.NativeWarningSucceeded.Should().BeTrue();
        _ = result.ChatWarningDispatched.Should().BeFalse();
        _ = platform.DeletedMessageIds.Should().Equal("msg-1");
        _ = platform.WarnedReasons.Should().Equal("Stop posting links");
        _ = dispatcher.Enqueued.Should().BeEmpty();
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, false, false)]
    [Trait("Member", "ExecuteAsync")]
    public async Task ExecuteAsyncNativeWarningWithChatFallbackFallsBackToChatWhenNativeUnsupportedFailsOrThrows(
        bool supportsNative,
        bool warnResult,
        bool throwOnWarn)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        StubChatPlatform platform = new(supportsNative, warnResult, throwOnWarn);
        RecordingOutboundDispatcher dispatcher = new();
        ModerationEnforcementExecutor executor = new(dispatcher);
        IChatMessage message = CreateMessage();

        ModerationEnforcementResult result = await executor.ExecuteAsync(
            platform,
            message,
            ModerationActionType.DeleteAndWarn,
            timeoutDurationSeconds: null,
            WarningDeliveryMode.PlatformNativeWarningWithChatFallback,
            sendWarning: true,
            warningMessage: "No links permitted",
            reason: null,
            ct);

        _ = result.NativeWarningAttempted.Should().Be(supportsNative);
        _ = result.NativeWarningSucceeded.Should().BeFalse();
        _ = result.ChatWarningDispatched.Should().BeTrue();
        _ = dispatcher.Enqueued.Should().ContainSingle();
        _ = dispatcher.Enqueued[0].Priority.Should().Be(OutboundChatPriority.ModerationImmediate);
        _ = dispatcher.Enqueued[0].ReplyToMessageId.Should().Be("msg-1");
        _ = dispatcher.Enqueued[0].Message.Should().Be("No links permitted");
    }

    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task ExecuteAsyncChatMessageOnlySkipsNativeWarningEvenWhenSupported()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        StubChatPlatform platform = new(supportsNativeWarnings: true, warnResult: true);
        RecordingOutboundDispatcher dispatcher = new();
        ModerationEnforcementExecutor executor = new(dispatcher);
        IChatMessage message = CreateMessage();

        ModerationEnforcementResult result = await executor.ExecuteAsync(
            platform,
            message,
            ModerationActionType.WarnOnly,
            timeoutDurationSeconds: null,
            WarningDeliveryMode.ChatMessageOnly,
            sendWarning: true,
            warningMessage: "Please slow down",
            reason: null,
            ct);

        _ = result.NativeWarningAttempted.Should().BeFalse();
        _ = result.ChatWarningDispatched.Should().BeTrue();
        _ = platform.WarnedReasons.Should().BeEmpty();
        _ = platform.DeletedMessageIds.Should().BeEmpty();
        _ = dispatcher.Enqueued.Should().ContainSingle();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [Trait("Member", "ExecuteAsync")]
    public async Task ExecuteAsyncPlatformNativeWarningOnlySuppressesChatFallbackWhenUnsupportedOrFailed(
        bool supportsNative,
        bool warnResult)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        StubChatPlatform platform = new(supportsNative, warnResult);
        RecordingOutboundDispatcher dispatcher = new();
        ModerationEnforcementExecutor executor = new(dispatcher);
        IChatMessage message = CreateMessage();

        ModerationEnforcementResult result = await executor.ExecuteAsync(
            platform,
            message,
            ModerationActionType.DeleteAndWarn,
            timeoutDurationSeconds: null,
            WarningDeliveryMode.PlatformNativeWarningOnly,
            sendWarning: true,
            warningMessage: "Filtered phrase",
            reason: null,
            ct);

        _ = result.NativeWarningAttempted.Should().Be(supportsNative);
        _ = result.NativeWarningSucceeded.Should().BeFalse();
        _ = result.ChatWarningDispatched.Should().BeFalse();
        _ = dispatcher.Enqueued.Should().BeEmpty();
    }

    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task ExecuteAsyncSilentModeExecutesTimeoutWithoutSendingAnyWarning()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        StubChatPlatform platform = new(supportsNativeWarnings: true, warnResult: true);
        RecordingOutboundDispatcher dispatcher = new();
        ModerationEnforcementExecutor executor = new(dispatcher);
        IChatMessage message = CreateMessage();

        ModerationEnforcementResult result = await executor.ExecuteAsync(
            platform,
            message,
            ModerationActionType.Timeout,
            timeoutDurationSeconds: 180,
            WarningDeliveryMode.Silent,
            sendWarning: true,
            warningMessage: "Should not be sent",
            reason: "Excessive caps",
            ct);

        _ = result.ActionExecuted.Should().BeTrue();
        _ = result.NativeWarningAttempted.Should().BeFalse();
        _ = result.ChatWarningDispatched.Should().BeFalse();
        _ = platform.Timeouts.Should().ContainSingle(t => t.Duration == TimeSpan.FromSeconds(180) && t.Reason == "Excessive caps");
        _ = platform.WarnedReasons.Should().BeEmpty();
        _ = dispatcher.Enqueued.Should().BeEmpty();
    }

    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task ExecuteAsyncWarningLongerThan500CharactersClampsTo500Characters()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        StubChatPlatform nativePlatform = new(supportsNativeWarnings: true, warnResult: true);
        StubChatPlatform chatPlatform = new(supportsNativeWarnings: false, warnResult: false);
        RecordingOutboundDispatcher dispatcher = new();
        ModerationEnforcementExecutor executor = new(dispatcher);
        IChatMessage message = CreateMessage();
        string longWarning = new('x', 650);

        _ = await executor.ExecuteAsync(
            nativePlatform,
            message,
            ModerationActionType.WarnOnly,
            timeoutDurationSeconds: null,
            WarningDeliveryMode.PlatformNativeWarningOnly,
            sendWarning: true,
            warningMessage: longWarning,
            reason: null,
            ct);

        _ = await executor.ExecuteAsync(
            chatPlatform,
            message,
            ModerationActionType.WarnOnly,
            timeoutDurationSeconds: null,
            WarningDeliveryMode.PlatformNativeWarningWithChatFallback,
            sendWarning: true,
            warningMessage: longWarning,
            reason: null,
            ct);

        _ = nativePlatform.WarnedReasons.Should().ContainSingle();
        _ = nativePlatform.WarnedReasons[0].Length.Should().Be(500);
        _ = dispatcher.Enqueued.Should().ContainSingle();
        _ = dispatcher.Enqueued[0].Message.Length.Should().Be(500);
    }

    #endregion

    /// <summary>
    /// Creates a sample <see cref="IChatMessage"/> for enforcement executor tests.
    /// </summary>
    /// <returns>A configured <see cref="ChatMessage"/> instance.</returns>
    private static ChatMessage CreateMessage()
    {
        Guid workspaceId = Guid.NewGuid();
        ChatUser sender = new("twitch", "user-42", "viewer42", "Viewer42");
        ChatChannel channel = new(workspaceId, "twitch", "chan-1", "streamer");
        return new(
            workspaceId,
            "twitch",
            "msg-1",
            sender,
            channel,
            "check out badlink.com",
            new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
    }

    /// <summary>
    /// Minimal <see cref="IChatPlatform"/> stub recording moderation API calls.
    /// </summary>
    /// <remarks>
    /// Initializes a new instance of the <see cref="StubChatPlatform"/> class.
    /// </remarks>
    /// <param name="supportsNativeWarnings">Whether native warnings are supported.</param>
    /// <param name="warnResult">Return value for <see cref="WarnUserAsync"/>.</param>
    /// <param name="throwOnWarn">Whether <see cref="WarnUserAsync"/> throws an exception.</param>
    private sealed class StubChatPlatform(bool supportsNativeWarnings, bool warnResult, bool throwOnWarn = false) : IChatPlatform
    {
        /// <summary>
        /// Configured native warning return value.
        /// </summary>
        private readonly bool _warnResult = warnResult;

        /// <summary>
        /// Whether <see cref="WarnUserAsync"/> should throw an exception.
        /// </summary>
        private readonly bool _throwOnWarn = throwOnWarn;

        /// <inheritdoc />
        public string PlatformId => "twitch";

        /// <inheritdoc />
        public string DisplayName => "Twitch";

        /// <inheritdoc />
        public PlatformCapabilities Capabilities => PlatformCapabilities.Chat | PlatformCapabilities.Moderation;

        /// <inheritdoc />
        public bool SupportsNativeWarnings { get; } = supportsNativeWarnings;

        /// <summary>
        /// Gets the deleted message identifiers recorded during the test.
        /// </summary>
        public List<string> DeletedMessageIds { get; } = [];

        /// <summary>
        /// Gets the warning reasons passed to <see cref="WarnUserAsync"/>.
        /// </summary>
        public List<string> WarnedReasons { get; } = [];

        /// <summary>
        /// Gets the timeouts recorded during the test.
        /// </summary>
        public List<(TimeSpan Duration, string? Reason)> Timeouts { get; } = [];

        /// <inheritdoc />
        public ValueTask ConnectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask DisconnectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask SendMessageAsync(
            Guid workspaceId,
            string channelId,
            string message,
            string? replyToMessageId = null,
            CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<bool> WarnUserAsync(
            Guid workspaceId,
            string channelId,
            string platformUserId,
            string reason,
            CancellationToken cancellationToken = default)
        {
            if (this._throwOnWarn)
            {
                throw new InvalidOperationException("Simulated native warning failure.");
            }

            this.WarnedReasons.Add(reason);
            return ValueTask.FromResult(this._warnResult);
        }

        /// <inheritdoc />
        public ValueTask DeleteMessageAsync(
            Guid workspaceId,
            string channelId,
            string messageId,
            CancellationToken cancellationToken = default)
        {
            this.DeletedMessageIds.Add(messageId);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        public ValueTask TimeoutUserAsync(
            Guid workspaceId,
            string channelId,
            string platformUserId,
            TimeSpan duration,
            string? reason = null,
            CancellationToken cancellationToken = default)
        {
            this.Timeouts.Add((duration, reason));
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// Minimal <see cref="IOutboundChatDispatcher"/> recording enqueued outbound warning messages.
    /// </summary>
    private sealed class RecordingOutboundDispatcher : IOutboundChatDispatcher
    {
        /// <summary>
        /// Gets the outbound messages enqueued during the test.
        /// </summary>
        public List<OutboundChatMessage> Enqueued { get; } = [];

        /// <inheritdoc />
        public ValueTask EnqueueAsync(OutboundChatMessage message, CancellationToken cancellationToken = default)
        {
            this.Enqueued.Add(message);
            return ValueTask.CompletedTask;
        }
    }
}
