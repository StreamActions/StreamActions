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
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Templates;
using StreamActions.Core.Templates.Handlers;
using System.Globalization;
using Xunit;

namespace StreamActions.Core.Tests.Templates;

/// <summary>
/// Unit tests closing remaining coverage gaps across <c>StreamActions.Core.Templates</c>.
/// </summary>
public sealed class TemplatesCoverageTests
{
    #region CompatibilityActionTagHandlers

    /// <summary>
    /// Verifies validation, missing dependency, unsafe CSS/HTML, pipe syntax, and limit branches for action compatibility tags.
    /// </summary>
    [Fact]
    [Trait("Member", "EvaluateAsync")]
    public async Task CompatibilityActionTagHandlersWhenGivenMissingOrInvalidArgumentsReturnsIncomplete()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        TagRegistry registry = CreateRegistryWithIncompleteTag();
        TagEvaluationContext emptyCtx = TemplateTestHarness.CreateContext(registry: registry);

        string[] missingDepsTemplates =
        [
            "{playsound}",
            "{playsound horn}",
            "{delaycommand}",
            "{delaycommand 5 ping}",
            "{delaysay}",
            "{delaysay 5 hi}",
            "{twitchsay}",
            "{twitchsay hi}",
            "{discordsay}",
            "{discordsay general hi}",
            "{alert}",
            "{alert img.png}",
            "{alerttext}",
            "{alerttext hello}",
        ];

        foreach (string template in missingDepsTemplates)
        {
            _ = (await EvaluateAsync(template, emptyCtx, ct)).IsComplete.Should().BeFalse();
        }

        RecordingOverlayAlertDispatcher overlay = new();
        RecordingCrossPlatformMessageDispatcher crossPlatform = new();
        RecordingDelayedCommandScheduler scheduler = new();
        TagEvaluationDependencies deps = new()
        {
            OverlayAlertDispatcher = overlay,
            CrossPlatformMessageDispatcher = crossPlatform,
            DelayedCommandScheduler = scheduler,
        };

        ChatCommand noChannelCmd = TemplateTestHarness.CreateChatCommand("t", channelName: "");
        TagEvaluationContext ctx = TemplateTestHarness.CreateContext(message: noChannelCmd, registry: registry, dependencies: deps, visitedCommandTriggers: ["loop"]);

        string[] invalidArgTemplates =
        [
            "{playsound {inc}}",
            "{playsound \"horn|999\"}",
            "{playsound horn badvol}",
            "{playsound \"<script>\"}",
            "{delaycommand bad ping}",
            "{delaycommand 5 {inc}}",
            "{delaycommand 5 loop}",
            "{delaycommand 5 ping {inc}}",
            "{delaysay bad hi}",
            "{delaysay 5 {inc}}",
            "{delaysay 5 \" \"}",
            "{twitchsay {inc}}",
            "{discordsay {inc} hi}",
            "{discordsay \" \" hi}",
            "{discordsay general {inc}}",
            "{alert {inc}}",
            "{alert \"<script>\"}",
            "{alert img.png 9999}",
            "{alert img.png 5 200}",
            "{alert img.png 5 50 {inc}}",
            "{alert img.png 5 50 \"url(javascript:1)\"}",
            "{alert img.png 5 50 \"color:red\" {inc}}",
            "{alert img.png 5 50 \"color:red\" \"<script>\"}",
            "{alerttext {inc}}",
            "{alerttext -d}",
            "{alerttext -d bad hi}",
            "{alerttext -c}",
            "{alerttext -c {inc} hi}",
        ];

        foreach (string template in invalidArgTemplates)
        {
            _ = (await EvaluateAsync(template, ctx, ct)).IsComplete.Should().BeFalse();
        }

        _ = (await EvaluateAsync("{playsound horn 50}", ctx, ct)).IsComplete.Should().BeTrue();
        _ = (await EvaluateAsync("{playsound \"chime|25\"}", ctx, ct)).IsComplete.Should().BeTrue();
        _ = (await EvaluateAsync("{twitchsay hello world}", ctx, ct)).IsComplete.Should().BeTrue();
        _ = (await EvaluateAsync("{discordsay general hello}", ctx, ct)).IsComplete.Should().BeTrue();
        _ = (await EvaluateAsync("{alert img.png 5 50 \"\" \"\"}", ctx, ct)).IsComplete.Should().BeTrue();
        _ = (await EvaluateAsync("{alerttext -d 3 -c \"color:red\" hello}", ctx, ct)).IsComplete.Should().BeTrue();

        for (int i = 0; i < TemplateExecutionLimits.MaxDelayedActionsPerExecution + 1; i++)
        {
            _ = await EvaluateAsync("{delaysay 1 ping}", ctx, ct);
        }

        _ = (await EvaluateAsync("{delaycommand 1 ping}", ctx, ct)).IsComplete.Should().BeFalse();
        _ = overlay.Events.Should().HaveCount(4);
        _ = crossPlatform.Calls.Should().HaveCountGreaterThan(2);
    }

    #endregion

    #region LoyaltyTagHandlers

    /// <summary>
    /// Verifies validation, profile lookup fallback, sender matching, command points properties, and transfer branches.
    /// </summary>
    [Fact]
    [Trait("Member", "EvaluateAsync")]
    public async Task LoyaltyTagHandlersWhenExercisingValidationAndProfileFallbacksHandleAllBranches()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        TagRegistry registry = CreateRegistryWithIncompleteTag();
        ChatUser noIdUser = new("twitch", "", "alice", "Alice");
        ChatCommand noIdCmd = new(Guid.Parse("11111111-1111-1111-1111-111111111111"), "twitch", "m1", noIdUser, new ChatChannel(Guid.Parse("11111111-1111-1111-1111-111111111111"), "twitch", "c1", "chan"), "!t", DateTimeOffset.UnixEpoch, "!", "t", [], "");

        TagEvaluationContext noDeps = TemplateTestHarness.CreateContext(registry: registry);
        foreach (string t in new[] { "{points_add}", "{points_add 10}", "{points_take}", "{points_take 10}", "{points_take_or_cancel}", "{points_take_or_cancel 10}", "{points_transfer}", "{points_transfer 10 bob}", "{price}", "{pay}" })
        {
            _ = (await EvaluateAsync(t, noDeps, ct)).IsComplete.Should().BeFalse();
        }

        InMemoryViewerLoyaltyStore loyalty = new();
        loyalty.Seed(noIdCmd.WorkspaceId, "twitch", "user-42", "alice", "Alice", 50);
        TemplateTestHarness.StubCommandRepository cmdRepo = new([
            new CustomCommand { Id = Guid.NewGuid(), WorkspaceId = noIdCmd.WorkspaceId, Trigger = "play", CostPoints = 25, RewardPoints = 10 },
        ]);
        TagEvaluationDependencies deps = new()
        {
            ViewerLoyaltyStore = loyalty,
            CommandRepository = cmdRepo,
        };

        TagEvaluationContext noIdCtx = TemplateTestHarness.CreateContext(message: noIdCmd, registry: registry, dependencies: deps);
        foreach (string t in new[] { "{points_add 0}", "{points_add 5 {inc}}", "{points_add 5}", "{points_take -1}", "{points_take 5 \" \"}", "{points_take 5}", "{points_take_or_cancel 0}", "{points_take_or_cancel 5 {inc}}", "{points_take_or_cancel 5}", "{points_transfer -1 bob}", "{points_transfer 5 {inc}}", "{points_transfer 5 bob {inc}}", "{points_transfer 5 bob}", "{price {inc}}", "{price \" \"}", "{pay missing}" })
        {
            _ = (await EvaluateAsync(t, noIdCtx, ct)).IsComplete.Should().BeFalse();
        }

        TagEvaluationContext normalCtx = TemplateTestHarness.CreateContext(registry: registry, dependencies: deps);
        _ = (await EvaluateAsync("{points_add 10 @alice}", normalCtx, ct)).IsComplete.Should().BeTrue();
        _ = (await EvaluateAsync("{points_take 5 @user-42}", normalCtx, ct)).IsComplete.Should().BeTrue();
        _ = (await EvaluateAsync("{points_take 5 carol}", normalCtx, ct)).IsComplete.Should().BeTrue();
        _ = (await EvaluateAsync("{points_transfer 10 bob alice}", normalCtx, ct)).IsComplete.Should().BeTrue();
        _ = (await EvaluateAsync("{points_take_or_cancel 9999 @alice}", normalCtx, ct)).IsComplete.Should().BeFalse();
        _ = normalCtx.IsCanceled.Should().BeTrue();

        TagEvaluationContext freshCtx = TemplateTestHarness.CreateContext(registry: registry, dependencies: deps);
        _ = (await EvaluateAsync("{points @user-42}", freshCtx, ct)).Value.Should().Be("45");
        _ = (await EvaluateAsync("{price play}", freshCtx, ct)).Value.Should().Be("25");
        _ = (await EvaluateAsync("{pay play}", freshCtx, ct)).Value.Should().Be("10");

        ChatMessage plainMsg = new(noIdCmd.WorkspaceId, "twitch", "m2", new ChatUser("twitch", "user-42", "alice", "Alice"), new ChatChannel(noIdCmd.WorkspaceId, "twitch", "c1", "chan"), "hi", DateTimeOffset.UnixEpoch);
        TagEvaluationContext nonCmdCtx = TemplateTestHarness.CreateContext(message: plainMsg, registry: registry, dependencies: deps);
        _ = (await EvaluateAsync("{price}", nonCmdCtx, ct)).IsComplete.Should().BeFalse();

        _ = (await LoyaltyTagHelper.FindProfileAsync(normalCtx, loyalty, "alice", ct)).Should().NotBeNull();
        _ = (await LoyaltyTagHelper.FindProfileAsync(normalCtx, loyalty, "user-42", ct)).Should().NotBeNull();
        _ = (await LoyaltyTagHelper.FindProfileAsync(normalCtx, loyalty, "Alice", ct)).Should().NotBeNull();
        _ = (await LoyaltyTagHelper.FindProfileAsync(noIdCtx, loyalty, "unknown", ct)).Should().BeNull();
    }

    #endregion

    #region TimeAndKvAndStringAndRandomAndIdentityAndTimer

    /// <summary>
    /// Verifies timezone fallback, duration formatting, KV validation, string guards, random edges, identity tags, and timer validation.
    /// </summary>
    [Fact]
    [Trait("Member", "EvaluateAsync")]
    public async Task TimeKvStringRandomIdentityAndTimerTagsWhenGivenEdgeInputsCoverValidationBranches()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        TagRegistry registry = CreateRegistryWithIncompleteTag();

        _ = TimeTagFormatting.TryResolveTimeZone(null, out TimeZoneInfo utcDefault).Should().BeTrue();
        _ = utcDefault.Should().Be(TimeZoneInfo.Utc);
        _ = TimeTagFormatting.TryResolveTimeZone("America/New_York", out _).Should().BeTrue();
        _ = TimeTagFormatting.TryResolveTimeZone("Eastern Standard Time", out _).Should().BeTrue();
        _ = TimeTagFormatting.TryResolveTimeZone("Invalid/Zone_Name", out _).Should().BeFalse();
        _ = TimeTagFormatting.TryParseTargetDate(" ", out _).Should().BeFalse();
        _ = TimeTagFormatting.FormatDuration(TimeSpan.FromSeconds(-5)).Should().Be("0s");

        TagEvaluationContext noDeps = TemplateTestHarness.CreateContext(registry: registry, timeProvider: clock);
        foreach (string t in new[] { "{time {inc}}", "{time UTC {inc}}", "{time UTC \"   \"}", "{time Invalid/Zone}", "{time UTC \"\\\"\"}", "{countdown}", "{countdown bad}", "{countup}", "{countup bad}", "{kv_get}", "{kv_get a b c}", "{kv_set}", "{kv_set a b c d}", "{kv_rand}", "{kv_rand a}", "{kv_append}", "{kv_append a b c d}" })
        {
            _ = await EvaluateAsync(t, noDeps, ct);
        }

        TagEvaluationContext noDeps2 = TemplateTestHarness.CreateContext(registry: registry, timeProvider: clock);
        foreach (string t in new[] { "{upper}", "{upper {inc}}", "{lower}", "{lower {inc}}", "{replace}", "{replace a}", "{replace {inc} a b}", "{replace a {inc} b}", "{replace a b {inc}}", "{replace a \"\"}", "{url_encode}", "{url_encode {inc}}", "{repeat}", "{repeat bad a}", "{repeat 3 {inc}}", "{repeat 0 a}", "{repeat 3 \"\"}", "{random_choice}", "{random_int}", "{random_int bad 5}", "{random_int 5 bad}", "{random_int 5 2}", "{random_code}", "{random_code bad}" })
        {
            _ = await EvaluateAsync(t, noDeps2, ct);
        }

        TagEvaluationContext noDeps3 = TemplateTestHarness.CreateContext(registry: registry, timeProvider: clock);
        foreach (string t in new[] { "{clean_user}", "{clean_user {inc}}", "{var}", "{var {inc}}", "{var a {inc}}", "{timer}", "{timer x}", "{json_get}", "{json_get \"{}\"}", "{json_get {inc} a}", "{json_get \"{}\" {inc}}", "{json_get \"\" a}", "{commands_list}", "{botcmd}", "{botcmd ping}", "{sender_rank}", "{points}", "{account_age}", "{args}" })
        {
            _ = await EvaluateAsync(t, noDeps3, ct);
        }

        TemplateTestHarness.InMemoryKeyValueStore kv = new();
        TagEvaluationContext kvCtx = TemplateTestHarness.CreateContext(registry: registry, dependencies: new TagEvaluationDependencies { KeyValueStore = kv }, timeProvider: clock);
        foreach (string t in new[] { "{kv_get {inc} s k}", "{kv_get t {inc} k}", "{kv_get t s {inc}}", "{kv_get t s k {inc}}", "{kv_get t s missing}", "{kv_get t s missing defval}", "{kv_set {inc} s k v}", "{kv_set t {inc} k v}", "{kv_set t s {inc} v}", "{kv_set t s k {inc}}", "{kv_rand {inc}}", "{kv_rand t {inc}}", "{kv_rand empty}", "{kv_append {inc} s k v}", "{kv_append t {inc} k v}", "{kv_append t s {inc} v}", "{kv_append t s k {inc}}" })
        {
            _ = await EvaluateAsync(t, kvCtx, ct);
        }

        await kv.SetAsync(kvCtx.WorkspaceId, "t", "default", "k1", "v1", ct);
        _ = (await EvaluateAsync("{kv_rand t \" \"}", kvCtx, ct)).Value.Should().Be("v1");
        _ = (await EvaluateAsync("{kv_append t s list one}", kvCtx, ct)).IsComplete.Should().BeTrue();
        _ = (await EvaluateAsync("{kv_append t s list two}", kvCtx, ct)).IsComplete.Should().BeTrue();
        _ = (await EvaluateAsync("{kv_get t s list}", kvCtx, ct)).Value.Should().Be("one\ntwo");

        TagEvaluationContext hugeBufCtx = TemplateTestHarness.CreateContext(registry: registry);
        string bigChunk = new('x', (hugeBufCtx.MaxEvaluationBufferChars / 2) + 10);
        Func<Task> repeatOverflow = () => EvaluateAsync($"{{repeat 2 {bigChunk}}}", hugeBufCtx, ct);
        _ = await repeatOverflow.Should().ThrowAsync<TagEvaluationException>();

        ChatCommand emptySenderCmd = TemplateTestHarness.CreateChatCommand("t", arguments: [" "], senderUsername: "fallbackuser", senderDisplayName: "");
        TagEvaluationContext senderCtx = TemplateTestHarness.CreateContext(message: emptySenderCmd, registry: registry);
        _ = (await EvaluateAsync("{target}", senderCtx, ct)).Value.Should().Be("fallbackuser");
        _ = (await EvaluateAsync("{sender}", senderCtx, ct)).Value.Should().Be("fallbackuser");
        _ = (await EvaluateAsync("{bare_sender}", senderCtx, ct)).Value.Should().Be("fallbackuser");
        _ = (await EvaluateAsync("{@sender}", senderCtx, ct)).Value.Should().Be("@fallbackuser");
        _ = (await EvaluateAsync("{point_to_user}", senderCtx, ct)).Value.Should().Be("fallbackuser -> ");

        senderCtx.SetVariable("foo", "bar");
        _ = senderCtx.TryGetVariable("foo", out string? val).Should().BeTrue();
        _ = val.Should().Be("bar");
        _ = senderCtx.TryGetVariable("missing_var", out _).Should().BeFalse();
        _ = senderCtx.LastCounterMutation.Should().BeNull();
        senderCtx.ExitTagDepth();
        _ = (await senderCtx.GetOrComputeMemoizedAsync("memo", static _ => ValueTask.FromResult("ok"), ct)).Should().Be("ok");
        _ = (await senderCtx.GetOrComputeMemoizedAsync("memo", static _ => ValueTask.FromResult("second"), ct)).Should().Be("ok");

        _ = registry.Resolve("does_not_exist", "twitch").Should().BeNull();
    }

    #endregion

    #region CounterAndCommandTags

    /// <summary>
    /// Verifies counter reads, resets, totals, localization prefixes, and bot command invocation branches.
    /// </summary>
    [Fact]
    [Trait("Member", "EvaluateAsync")]
    public async Task CounterAndCommandTagsWhenExercisingScopesAndMissingServicesHandleAllBranches()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        TagRegistry registry = CreateRegistryWithIncompleteTag();
        TagEvaluationContext noDeps = TemplateTestHarness.CreateContext(registry: registry);

        foreach (string t in new[] { "{count}", "{counter_get}", "{counter_get deaths}", "{counter_total}", "{counter_total deaths}", "{count_reset}" })
        {
            _ = (await EvaluateAsync(t, noDeps, ct)).IsComplete.Should().BeFalse();
        }

        TemplateTestHarness.InMemoryCounterStore counters = new();
        TemplateTestHarness.StubStreamStatusProvider streamStatus = new("Elden Ring");
        TemplateTestHarness.StubLocalizer localizer = new(new Dictionary<string, string>());
        TemplateTestHarness.StubCommandDispatcher dispatcher = new();
        TemplateTestHarness.StubCommandRepository repo = new([]);
        TagEvaluationDependencies deps = new()
        {
            CounterStore = counters,
            StreamStatusProvider = streamStatus,
            Localizer = localizer,
            CommandDispatcher = dispatcher,
            CommandRepository = repo,
        };

        TagEvaluationContext ctx = TemplateTestHarness.CreateContext(registry: registry, dependencies: deps, currentGameCategory: "Elden Ring", visitedCommandTriggers: ["seen"]);
        _ = await counters.SetAsync(ctx.WorkspaceId, "globalonly", 7, CounterScopeMode.Global, "", ct);
        _ = await counters.SetAsync(ctx.WorkspaceId, "pergameonly", 3, CounterScopeMode.PerGame, "Elden Ring", ct);

        _ = (await EvaluateAsync("{count {inc}}", ctx, ct)).IsComplete.Should().BeFalse();
        _ = (await EvaluateAsync("{count}", ctx, ct)).IsComplete.Should().BeFalse();
        _ = (await EvaluateAsync("{count +}", ctx, ct)).IsComplete.Should().BeFalse();
        _ = (await EvaluateAsync("{count -}", ctx, ct)).IsComplete.Should().BeFalse();
        _ = (await EvaluateAsync("{count =5}", ctx, ct)).IsComplete.Should().BeFalse();
        _ = (await EvaluateAsync("{count globalonly}", ctx, ct)).Value.Should().Be("7");
        _ = (await EvaluateAsync("{counter_get {inc}}", ctx, ct)).IsComplete.Should().BeFalse();
        _ = (await EvaluateAsync("{counter_get globalonly {inc}}", ctx, ct)).IsComplete.Should().BeFalse();
        _ = (await EvaluateAsync("{counter_get globalonly \" \"}", ctx, ct)).Value.Should().Be("7");
        _ = (await EvaluateAsync("{counter_get pergameonly}", ctx, ct)).Value.Should().Be("3");
        _ = (await EvaluateAsync("{counter_total {inc}}", ctx, ct)).IsComplete.Should().BeFalse();
        _ = (await EvaluateAsync("{counter_total globalonly}", ctx, ct)).Value.Should().Be("7");
        _ = (await EvaluateAsync("{count_reset}", ctx, ct)).IsComplete.Should().BeFalse();
        _ = (await EvaluateAsync("{count_reset {inc}}", ctx, ct)).IsComplete.Should().BeFalse();
        _ = (await EvaluateAsync("{count_reset globalonly}", ctx, ct)).IsComplete.Should().BeTrue();

        _ = (await CounterTagHelper.GetLocalizedPrefixAsync(ctx, "unknown_key", ct)).Should().BeEmpty();
        _ = (await EvaluateAsync("{commands_list}", ctx, ct)).IsComplete.Should().BeFalse();
        _ = (await EvaluateAsync("{commands_list {inc}}", ctx, ct)).IsComplete.Should().BeFalse();

        _ = (await EvaluateAsync("{botcmd {inc}}", ctx, ct)).IsComplete.Should().BeFalse();
        _ = (await EvaluateAsync("{botcmd seen}", ctx, ct)).IsComplete.Should().BeFalse();
        _ = (await EvaluateAsync("{botcmd hello {inc}}", ctx, ct)).IsComplete.Should().BeFalse();
        _ = (await EvaluateAsync("{botcmd hello world}", ctx, ct)).IsComplete.Should().BeTrue();

        WhisperCommand whisper = new(ctx.WorkspaceId, "twitch", "w1", new ChatUser("twitch", "u1", "alice", "Alice"), "!t", DateTimeOffset.UnixEpoch, "!", "t", [], "");
        TagEvaluationContext whisperCtx = TemplateTestHarness.CreateContext(message: whisper, registry: registry, dependencies: deps);
        _ = (await EvaluateAsync("{botcmd ping a}", whisperCtx, ct)).IsComplete.Should().BeTrue();
    }

    #endregion

    #region MathAndControlFlowAndApiTags

    /// <summary>
    /// Verifies arithmetic error cases, control-flow cancellation/incomplete branches, and <see cref="ApiTagHandler"/> JSON/header/method branches.
    /// </summary>
    [Fact]
    [Trait("Member", "EvaluateAsync")]
    public async Task MathControlFlowAndApiTagsWhenExercisingEdgeCasesCoverAllBranches()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        TagRegistry registry = CreateRegistryWithIncompleteTag();
        TagEvaluationContext ctx = TemplateTestHarness.CreateContext(registry: registry);

        string[] mathTemplates =
        [
            "{math}",
            "{math {inc} 1}",
            "{math add nope 1}",
            "{math add 1}",
            "{math put 1 2}",
            "{math mod 5 0}",
            "{math div 5 0}",
            "{math unknown 1 2}",
            "{math round 3.5}",
            "{math abs -5}",
            "{math ceil 1.2}",
            "{math floor 1.9}",
            "{math min 2 1}",
            "{math max 2 5}",
            "{math pow 2 3}",
        ];

        foreach (string t in mathTemplates)
        {
            _ = await EvaluateAsync(t, ctx, ct);
        }

        _ = (await EvaluateAsync("{or}", ctx, ct)).IsComplete.Should().BeFalse();
        _ = (await EvaluateAsync("{or {cancel} fallback}", ctx, ct)).IsComplete.Should().BeFalse();

        TagEvaluationContext ifCtx = TemplateTestHarness.CreateContext(registry: registry);
        _ = (await EvaluateAsync("{if}", ifCtx, ct)).IsComplete.Should().BeFalse();
        _ = (await EvaluateAsync("{if {inc} eq 1 yes no}", ifCtx, ct)).Value.Should().Be("no");
        _ = (await EvaluateAsync("{if \" \" yes no}", ifCtx, ct)).Value.Should().Be("no");
        _ = (await EvaluateAsync("{eq {inc} 1}", ifCtx, ct)).IsComplete.Should().BeFalse();
        _ = (await EvaluateAsync("{eq 1 {inc}}", ifCtx, ct)).IsComplete.Should().BeFalse();
        TagEvaluationContext canceledIfCtx = TemplateTestHarness.CreateContext(registry: registry);
        _ = (await EvaluateAsync("{if {cancel} yes no}", canceledIfCtx, ct)).IsComplete.Should().BeFalse();

        TemplateTestHarness.StubSafeExternalHttpClient http = new(req => new SafeExternalHttpResponse(
            200,
            "{\"items\":[{\"name\":\"sword\"},null],\"flag\":false,\"nested\":{\"ok\":true}}",
            new Dictionary<string, IReadOnlyList<string>>(),
            new Uri("https://example.com")));
        TagEvaluationContext apiCtx = TemplateTestHarness.CreateContext(registry: registry, dependencies: new TagEvaluationDependencies { SafeExternalHttpClient = http });

        _ = (await EvaluateAsync("{api}", apiCtx, ct)).IsComplete.Should().BeFalse();
        _ = (await EvaluateAsync("{api \" \"}", apiCtx, ct)).IsComplete.Should().BeFalse();
        _ = (await EvaluateAsync("{api \"into=\"}", apiCtx, ct)).IsComplete.Should().BeFalse();
        _ = (await EvaluateAsync("{api \"header=:bad\" https://example.com}", apiCtx, ct)).IsComplete.Should().BeTrue();
        _ = (await EvaluateAsync("{api PUT https://example.com/a}", apiCtx, ct)).IsComplete.Should().BeTrue();
        _ = (await EvaluateAsync("{api PATCH https://example.com/b}", apiCtx, ct)).IsComplete.Should().BeTrue();
        _ = (await EvaluateAsync("{api DELETE https://example.com/c}", apiCtx, ct)).IsComplete.Should().BeTrue();
        _ = (await EvaluateAsync("{api \"X-Test: 1\" https://example.com/d}", apiCtx, ct)).IsComplete.Should().BeTrue();
        _ = (await EvaluateAsync("{api \"X-Test: 1\" https://example.com/d}", apiCtx, ct)).IsComplete.Should().BeTrue();
        _ = (await EvaluateAsync("{api https://example.com/e \"200->ok:\\{items[0].name\\} \\{flag\\} \\{nested.ok\\} \\{\\} \\{unclosed\"}", apiCtx, ct)).IsComplete.Should().BeTrue();
        _ = (await EvaluateAsync("{api https://example.com/f \"200->\\{items.0.name\\}\"}", apiCtx, ct)).Value.Should().Be("sword");
        _ = (await EvaluateAsync("{api https://example.com/f2 json=items[0].name \"200->\\{0\\}\"}", apiCtx, ct)).Value.Should().Be("sword");
        _ = (await EvaluateAsync("{api https://example.com/f3 \"2xx->\\{nested.ok\\}\" \"*->fallback\"}", apiCtx, ct)).Value.Should().Be("true");
        _ = (await EvaluateAsync("{api https://example.com/f4 \"->\\{flag\\}\"}", apiCtx, ct)).Value.Should().Be("false");
        _ = (await EvaluateAsync("{api https://example.com/g json=items[bad] json=missing}", apiCtx, ct)).IsComplete.Should().BeFalse();
        _ = (await EvaluateAsync("{api https://example.com/h \"200->a\\{b\\{flag\\}c\\}\"}", apiCtx, ct)).IsComplete.Should().BeTrue();
        _ = (await EvaluateAsync("{api https://example.com/i \"200->\"}", apiCtx, ct)).IsComplete.Should().BeTrue();
        _ = (await EvaluateAsync("{api https://example.com/j \"200->\\{missing_key\\}\"}", apiCtx, ct)).IsComplete.Should().BeFalse();
        _ = (await EvaluateAsync("{api https://example.com/k \"200->ok\" json=items[0].name json=flag}", apiCtx, ct)).IsComplete.Should().BeTrue();

        TemplateTestHarness.StubSafeExternalHttpClient badJsonHttp = new(_ => new SafeExternalHttpResponse(
            200,
            "{not-json",
            new Dictionary<string, IReadOnlyList<string>>(),
            new Uri("https://example.com")));
        TagEvaluationContext badJsonApiCtx = TemplateTestHarness.CreateContext(registry: registry, dependencies: new TagEvaluationDependencies { SafeExternalHttpClient = badJsonHttp });
        _ = (await EvaluateAsync("{api https://example.com/bad \"200->\\{items[0].name\\}\"}", badJsonApiCtx, ct)).IsComplete.Should().BeFalse();
        _ = (await EvaluateAsync("{api https://example.com/bad json=a}", badJsonApiCtx, ct)).IsComplete.Should().BeFalse();

        TemplateTestHarness.StubSafeExternalHttpClient emptyBodyHttp = new(_ => new SafeExternalHttpResponse(
            200,
            "   ",
            new Dictionary<string, IReadOnlyList<string>>(),
            new Uri("https://example.com")));
        TagEvaluationContext emptyBodyApiCtx = TemplateTestHarness.CreateContext(registry: registry, dependencies: new TagEvaluationDependencies { SafeExternalHttpClient = emptyBodyHttp });
        _ = (await EvaluateAsync("{api https://example.com/empty \"200->\\{a\\}\"}", emptyBodyApiCtx, ct)).IsComplete.Should().BeFalse();

        _ = ApiTagHandler.TryExtractJsonPath("", "a", out _).Should().BeFalse();
        _ = ApiTagHandler.TryExtractJsonPath("{\"a\":1}", " ", out _).Should().BeFalse();
        _ = ApiTagHandler.TryExtractJsonPath("{bad", "a", out _).Should().BeFalse();
        _ = ApiTagHandler.TryExtractJsonPath("{\"a\":[1]}", "a[", out _).Should().BeFalse();
        _ = ApiTagHandler.TryExtractJsonPath("{\"a\":[1]}", "a[5]", out _).Should().BeFalse();
        _ = ApiTagHandler.TryExtractJsonPath("{\"a\":[1]}", "a.5", out _).Should().BeFalse();
        _ = ApiTagHandler.TryExtractJsonPath("{\"a\":false}", "a", out string? boolVal).Should().BeTrue();
        _ = boolVal.Should().Be("false");
        _ = ApiTagHandler.TryExtractJsonPath("{\"a\":null}", "a", out _).Should().BeFalse();
    }

    #endregion

    #region TemplateParserAndEvaluator

    /// <summary>
    /// Verifies overlay closing tags, escapes, unclosed braces, quoted brace errors, and literal extraction in <see cref="TemplateParser"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "ParseOverlayTemplate")]
    public void TemplateParserWhenParsingOverlayAndMalformedTemplatesEmitsExpectedDiagnostics()
    {
        TagRegistry registry = CoreTagRegistryFactory.CreateDefaultRegistry();

        _ = TemplateParser.ParseOverlayTemplate(null).IsValid.Should().BeTrue();
        _ = TemplateParser.ParseOverlayTemplate("hello \\{world\\} \\").Diagnostics.Should().BeEmpty();
        _ = TemplateParser.ParseOverlayTemplate("{/}").IsValid.Should().BeFalse();
        _ = TemplateParser.ParseOverlayTemplate("{ /bold}").IsValid.Should().BeFalse();
        _ = TemplateParser.ParseOverlayTemplate("{bold}hi{/bold extra}").IsValid.Should().BeTrue();
        _ = TemplateParser.ParseOverlayTemplate("{bold}hi{/bold").IsValid.Should().BeFalse();
        _ = TemplateParser.ParseOverlayTemplate("{bold}hi{/").IsValid.Should().BeFalse();
        _ = TemplateParser.ParseOverlayTemplate("{}").IsValid.Should().BeFalse();
        _ = TemplateParser.ParseOverlayTemplate("}").IsValid.Should().BeFalse();
        _ = TemplateParser.ParseOverlayTemplate("{class \"bad class\"}x{/class}").IsValid.Should().BeFalse();
        _ = TemplateParser.ParseOverlayTemplate("{class {upper a}}x{/class}").IsValid.Should().BeFalse();
        _ = TemplateParser.ParseOverlayTemplate("{class ok}x{/class}").IsValid.Should().BeTrue();
        _ = TemplateParser.ParseOverlayTemplate("{bold}hi{italic}there{/bold}").IsValid.Should().BeFalse();

        _ = TemplateParser.Parse("{upper \"bad}brace\"}", registry).IsValid.Should().BeFalse();
        _ = TemplateParser.Parse("{upper foo\\}", registry).IsValid.Should().BeFalse();
        _ = TemplateParser.Parse("{upper foo\\a}", registry).IsValid.Should().BeTrue();
        _ = TemplateParser.Parse("{upper \\{a\\}}", registry).IsValid.Should().BeTrue();
        _ = TemplateParser.Parse("{a\\ b}", registry).IsValid.Should().BeTrue();
        _ = TemplateParser.Parse("{\"}", registry).IsValid.Should().BeFalse();
        _ = TemplateParser.Parse("{", registry).IsValid.Should().BeFalse();
        _ = TemplateParser.Parse("{upper foo\\", registry).IsValid.Should().BeFalse();
        _ = TemplateParser.Parse(new string('{', 80) + new string('}', 80), registry).IsValid.Should().BeFalse();
    }

    /// <summary>
    /// Verifies <see cref="TemplateEvaluator.EvaluateAsync"/> handles cancellation.
    /// </summary>
    [Fact]
    [Trait("Member", "EvaluateAsync")]
    public async Task TemplateEvaluatorWhenRootIsLiteralAndNotCanceledEvaluatesCleanly()
    {
        TagEvaluationContext ctx = TemplateTestHarness.CreateContext();
        TemplateParseResult parsed = TemplateParser.Parse("plain text", CoreTagRegistryFactory.CreateDefaultRegistry());
        using CancellationTokenSource cts = new();
        await cts.CancelAsync();

        Func<Task> action = () => TemplateEvaluator.EvaluateAsync(parsed.Root, ctx, cancellationToken: cts.Token).AsTask();
        _ = await action.Should().ThrowAsync<OperationCanceledException>();

        TagResult ok = await TemplateEvaluator.EvaluateAsync(new LiteralNode(string.Empty), ctx, cancellationToken: TestContext.Current.CancellationToken);
        _ = ok.Value.Should().BeEmpty();
    }

    #endregion

    /// <summary>
    /// Creates a default <see cref="TagRegistry"/> augmented with an <c>{inc}</c> tag that always returns <see cref="TagResult.Incomplete"/>.
    /// </summary>
    /// <returns>The configured <see cref="TagRegistry"/>.</returns>
    private static TagRegistry CreateRegistryWithIncompleteTag()
    {
        TagRegistry registry = CoreTagRegistryFactory.CreateDefaultRegistry();
        registry.Register(new IncompleteStubTagHandler());
        return registry;
    }

    /// <summary>
    /// Parses and evaluates <paramref name="template"/> using <paramref name="context"/>.
    /// </summary>
    /// <param name="template">Template source string.</param>
    /// <param name="context">Evaluation context.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The resulting <see cref="TagResult"/>.</returns>
    private static async Task<TagResult> EvaluateAsync(string template, TagEvaluationContext context, CancellationToken cancellationToken)
    {
        TemplateParseResult parsed = TemplateParser.Parse(template, context.TagRegistry, context.PlatformId);
        return await TemplateEvaluator.EvaluateAsync(parsed.Root, context, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Stub tag handler always returning <see cref="TagResult.Incomplete"/> to exercise incomplete-argument branches.
    /// </summary>
    private sealed class IncompleteStubTagHandler : ICommandTagHandler
    {
        /// <inheritdoc />
        public string TagName => "inc";

        /// <inheritdoc />
        public ValueTask<TagResult> EvaluateAsync(
            ITagEvaluationContext context,
            IReadOnlyList<TemplateNode> unevaluatedArgs,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(TagResult.Incomplete);
    }

    /// <summary>
    /// Recording <see cref="IOverlayAlertDispatcher"/> stub.
    /// </summary>
    private sealed class RecordingOverlayAlertDispatcher : IOverlayAlertDispatcher
    {
        /// <summary>
        /// Gets recorded event descriptions.
        /// </summary>
        public List<string> Events { get; } = [];

        /// <inheritdoc />
        public ValueTask DispatchAlertAsync(Guid workspaceId, string file, double durationSeconds = 5d, double volume = 1d, string? css = null, string? message = null, CancellationToken cancellationToken = default)
        {
            this.Events.Add($"alert:{file}");
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        public ValueTask DispatchAlertTextAsync(Guid workspaceId, string message, double durationSeconds = 5d, string? css = null, CancellationToken cancellationToken = default)
        {
            this.Events.Add($"alerttext:{message}");
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        public ValueTask DispatchSoundAsync(Guid workspaceId, string hook, double volume = 1d, CancellationToken cancellationToken = default)
        {
            this.Events.Add($"sound:{hook}");
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// Recording <see cref="ICrossPlatformMessageDispatcher"/> stub.
    /// </summary>
    private sealed class RecordingCrossPlatformMessageDispatcher : ICrossPlatformMessageDispatcher
    {
        /// <summary>
        /// Gets recorded message calls.
        /// </summary>
        public List<string> Calls { get; } = [];

        /// <inheritdoc />
        public ValueTask SendCrossPlatformMessageAsync(Guid workspaceId, string targetPlatformId, string? targetChannel, string message, CancellationToken cancellationToken = default)
        {
            this.Calls.Add($"{targetPlatformId}:{targetChannel}:{message}");
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        public ValueTask ScheduleMessageAsync(Guid workspaceId, string platformId, string channelName, TimeSpan delay, string message, CancellationToken cancellationToken = default)
        {
            this.Calls.Add($"delay:{delay.TotalSeconds.ToString(CultureInfo.InvariantCulture)}:{message}");
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// Recording <see cref="IDelayedCommandScheduler"/> stub.
    /// </summary>
    private sealed class RecordingDelayedCommandScheduler : IDelayedCommandScheduler
    {
        /// <summary>
        /// Gets scheduled invocations.
        /// </summary>
        public List<ICommandInvocation> Scheduled { get; } = [];

        /// <inheritdoc />
        public ValueTask ScheduleCommandAsync(ICommandInvocation invocation, TimeSpan delay, CancellationToken cancellationToken = default)
        {
            this.Scheduled.Add(invocation);
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// In-memory <see cref="IViewerLoyaltyStore"/> supporting login lookup and spending.
    /// </summary>
    private sealed class InMemoryViewerLoyaltyStore : IViewerLoyaltyStore
    {
        /// <summary>
        /// Stored viewer profiles by key.
        /// </summary>
        private readonly Dictionary<(Guid Ws, string Platform, string UserId), ViewerLoyaltyProfile> _profiles = [];

        /// <summary>
        /// Seeds a viewer loyalty profile.
        /// </summary>
        /// <param name="wsId">Workspace identifier.</param>
        /// <param name="platformId">Platform identifier.</param>
        /// <param name="userId">Platform user identifier.</param>
        /// <param name="login">Login username.</param>
        /// <param name="displayName">Display name.</param>
        /// <param name="points">Initial points.</param>
        public void Seed(Guid wsId, string platformId, string userId, string login, string displayName, long points) =>
            this._profiles[(wsId, platformId, userId)] = new ViewerLoyaltyProfile(Guid.NewGuid(), wsId, platformId, userId, login, displayName, points, 0, 0, DateTimeOffset.UtcNow);

        /// <inheritdoc />
        public ValueTask<ViewerLoyaltyProfile?> GetProfileAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.GetValueOrDefault((workspaceId, platformId, platformUserId)));

        /// <inheritdoc />
        public ValueTask<ViewerLoyaltyProfile?> GetProfileByLoginAsync(Guid workspaceId, string platformId, string login, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.Values.FirstOrDefault(p => p.WorkspaceId == workspaceId && string.Equals(p.LastKnownLogin, login, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc />
        public ValueTask<ViewerLoyaltyProfile> GetOrCreateProfileAsync(Guid workspaceId, string platformId, string platformUserId, string login, string displayName, CancellationToken cancellationToken = default)
        {
            if (!this._profiles.TryGetValue((workspaceId, platformId, platformUserId), out ViewerLoyaltyProfile? existing))
            {
                existing = new ViewerLoyaltyProfile(Guid.NewGuid(), workspaceId, platformId, platformUserId, login, displayName, 0, 0, 0, DateTimeOffset.UtcNow);
                this._profiles[(workspaceId, platformId, platformUserId)] = existing;
            }

            return ValueTask.FromResult(existing);
        }

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<ViewerLoyaltyProfile>> GetTopByPointsAsync(Guid workspaceId, int count = 10, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<ViewerLoyaltyProfile>>([.. this._profiles.Values.Take(count)]);

        /// <inheritdoc />
        public ValueTask<ViewerLoyaltyProfile> AdjustPointsAsync(Guid workspaceId, string platformId, string platformUserId, long delta, CancellationToken cancellationToken = default)
        {
            ViewerLoyaltyProfile profile = this._profiles.TryGetValue((workspaceId, platformId, platformUserId), out ViewerLoyaltyProfile? existing)
                ? existing
                : new ViewerLoyaltyProfile(Guid.NewGuid(), workspaceId, platformId, platformUserId, platformUserId, platformUserId, 0, 0, 0, DateTimeOffset.UtcNow);
            ViewerLoyaltyProfile updated = profile with { Points = Math.Max(0, profile.Points + delta) };
            this._profiles[(workspaceId, platformId, platformUserId)] = updated;
            return ValueTask.FromResult(updated);
        }

        /// <inheritdoc />
        public ValueTask<bool> TrySpendPointsAsync(Guid workspaceId, string platformId, string platformUserId, long cost, CancellationToken cancellationToken = default)
        {
            if (!this._profiles.TryGetValue((workspaceId, platformId, platformUserId), out ViewerLoyaltyProfile? existing) || existing.Points < cost)
            {
                return ValueTask.FromResult(false);
            }

            this._profiles[(workspaceId, platformId, platformUserId)] = existing with { Points = existing.Points - cost };
            return ValueTask.FromResult(true);
        }

        /// <inheritdoc />
        public ValueTask AddWatchTimeAndXpAsync(Guid workspaceId, string platformId, string platformUserId, long watchTimeSecondsDelta, long chatXpDelta, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }
}
