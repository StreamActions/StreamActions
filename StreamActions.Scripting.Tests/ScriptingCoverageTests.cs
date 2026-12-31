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
using Microsoft.ClearScript;
using Microsoft.ClearScript.V8;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Scripting;
using StreamActions.Core.Workspaces;
using StreamActions.Scripting.Proxies;
using StreamActions.Scripting.Runtime;
using StreamActions.Twitch.Api.Common;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Dynamic;
using System.Globalization;
using System.Reflection;
using System.Text.Json.Serialization;
using Xunit;

namespace StreamActions.Scripting.Tests;

/// <summary>
/// Unit tests covering runtime services, proxies, memory governors, CPU tracking, and edge-case branches in <c>StreamActions.Scripting</c>.
/// </summary>
public sealed class ScriptingCoverageTests
{
    #region ScriptContextObject

    [Fact]
    [Trait("Member", "fetch")]
    public async Task ScriptContextObject_Fetch_HandlesMissingClientDefaultGetAndOptions()
    {
        Guid workspaceId = Guid.CreateVersion7();
        ScriptingTestRig.InMemoryKeyValueStore kv = new();
        ScriptContextObject withoutHttp = new(workspaceId, kv);

        Func<Task> missingAct = () => withoutHttp.fetch("https://example.com");
        _ = await missingAct.Should().ThrowAsync<InvalidOperationException>();

        RecordingSafeHttpClient httpClient = new();
        ListLogger logger = new();
        ScriptContextObject ctx = new(workspaceId, kv, httpClient, logger: logger);

        ScriptFetchResponse defaultResp = await ctx.fetch("https://example.com/default");
        _ = defaultResp.status.Should().Be(200);
        _ = defaultResp.ok.Should().BeTrue();
        _ = httpClient.LastRequest!.Method.Should().Be(HttpMethod.Get);

        using V8ScriptEngine engine = new();
        object options = engine.Evaluate("({ method: 'post', body: 'payload', contentType: 'application/json', headers: { 'X-One': 'val', 'Skip': 42 } })");
        ScriptFetchResponse postResp = await ctx.fetch("https://example.com/post", options);
        _ = postResp.body.Should().Be("ok");
        _ = httpClient.LastRequest.Method.Should().Be(HttpMethod.Post);
        _ = httpClient.LastRequest.Body.Should().Be("payload");
        _ = httpClient.LastRequest.ContentType.Should().Be("application/json");
        _ = httpClient.LastRequest.Headers.Should().ContainKey("X-One").WhoseValue.Should().Be("val");
        _ = httpClient.LastRequest.Headers.Should().NotContainKey("Skip");

        ctx.log("hello log");
        _ = logger.Messages.Should().ContainSingle().Which.Should().Contain("hello log");
        withoutHttp.log("ignored");
    }

    [Fact]
    [Trait("Member", "getVar")]
    public async Task ScriptContextObject_GetVarSetVarAndSendChat_CoverBlankAndScopedPaths()
    {
        Guid workspaceId = Guid.CreateVersion7();
        ScriptingTestRig.InMemoryKeyValueStore kv = new();
        ConcurrentQueue<OutboundChatMessage> sent = new();
        ScriptContextObject ctx = new(workspaceId, kv, outboundChatDispatcher: new ScriptingTestRig.RecordingOutboundDispatcher(sent));

        _ = ctx.getVar(" ").Should().BeNull();
        _ = ctx.getVar("missing").Should().BeNull();
        ctx.setVar("  ", "ignored");
        ctx.setVar("orphan", 1);
        await ctx.sendChat("   ");
        await ctx.sendChat("from-orphan");
        _ = sent.Should().ContainSingle().Which.PlatformId.Should().BeEmpty();

        Dictionary<string, string> store = new(StringComparer.Ordinal);
        using (ctx.PushInvocationScope("twitch", "ch1", k => store.GetValueOrDefault(k), (k, v) => store[k] = v, null))
        {
            ctx.setVar(" count ", 42);
            _ = ctx.getVar(" count ").Should().Be("42");
        }
    }

    #endregion

    #region ScopedKeyValueScriptApi

    [Fact]
    [Trait("Member", "getKeys")]
    public async Task ScopedKeyValueScriptApi_AllMethods_RoundTripValuesThroughStore()
    {
        Guid workspaceId = Guid.CreateVersion7();
        ScriptingTestRig.InMemoryKeyValueStore store = new();
        ScopedKeyValueScriptApi api = new(workspaceId, store);

        await api.set("t", "s", "str", "hello");
        await api.set("t", "s", "flag", "true");
        await api.set("t", "s", "num", "7");
        await api.set("t", "s", "flt", "1.5");
        await api.set("t", "s", "dbl", "2.25");

        _ = (await api.getString("t", "s", "str")).Should().Be("hello");
        _ = (await api.getBool("t", "s", "flag")).Should().BeTrue();
        _ = (await api.getInt("t", "s", "num")).Should().Be(7);
        _ = (await api.getLong("t", "s", "num")).Should().Be(7L);
        _ = (await api.getFloat("t", "s", "flt")).Should().BeApproximately(1.5f, 0.001f);
        _ = (await api.getDouble("t", "s", "dbl")).Should().BeApproximately(2.25d, 0.001d);
        _ = (await api.incrementLong("t", "s", "num", 3L)).Should().Be(10L);
        _ = (await api.getKeys("t", "s")).Should().Contain(["str", "flag", "num", "flt", "dbl"]);
        _ = (await api.delete("t", "s", "str")).Should().BeTrue();
        _ = (await api.delete("t", "s", "str")).Should().BeFalse();
    }

    #endregion

    #region YouTubeNamespaceProxy

    [Fact]
    [Trait("Member", "getLatestVideos")]
    public async Task YouTubeNamespaceProxy_GetLatestVideos_CoversNumericConversionsAndEmptyResults()
    {
        RecordingYouTubeProvider provider = new();
        YouTubeNamespaceProxy proxy = new(Guid.CreateVersion7(), provider);

        using V8ScriptEngine engine = new();
        ScriptObject opt = (ScriptObject)engine.Evaluate("({})");

        opt.SetProperty("maxResults", 10);
        opt.SetProperty("type", "   ");
        opt.SetProperty("titleQuery", "   ");
        opt.SetProperty("tag", "   ");
        opt.SetProperty("channelId", "   ");
        opt.SetProperty("excludeLive", "not-a-bool");
        _ = (await proxy.getLatestVideos(opt)).Should().BeEmpty();
        _ = provider.LastRequest!.MaxResults.Should().Be(10);
        _ = provider.LastRequest.Type.Should().Be("all");
        _ = provider.LastRequest.ExcludeLive.Should().BeTrue();

        object?[] maxCases =
        [
            6L,
            long.MaxValue,
            3.0d,
            double.NaN,
            double.PositiveInfinity,
            (double)long.MaxValue,
            4.0f,
            float.NaN,
            float.NegativeInfinity,
            5m,
            decimal.MaxValue,
            "invalid",
        ];

        int[] expected = [6, 5, 3, 5, 5, 5, 4, 5, 5, 5, 5, 5];
        for (int i = 0; i < maxCases.Length; i++)
        {
            opt.SetProperty("maxResults", maxCases[i]);
            _ = await proxy.getLatestVideos(opt);
            _ = provider.LastRequest.MaxResults.Should().Be(expected[i]);
        }

        // Exercise CLR-typed branches in TryConvertToInt32 that V8 normalizes to double when stored on a JS object.
        MethodInfo tryConvert = typeof(YouTubeNamespaceProxy).GetMethod("TryConvertToInt32", BindingFlags.NonPublic | BindingFlags.Static)!;
        (object? Input, bool Ok, int Value)[] directCases =
        [
            (7, true, 7),
            (8L, true, 8),
            (long.MaxValue, false, 0),
            (3.5d, true, 3),
            (double.NaN, false, 0),
            (double.PositiveInfinity, false, 0),
            ((double)long.MaxValue, false, 0),
            (4.2f, true, 4),
            (float.NaN, false, 0),
            (float.NegativeInfinity, false, 0),
            (9m, true, 9),
            (decimal.MaxValue, false, 0),
            ("bad", false, 0),
        ];

        foreach ((object? input, bool ok, int value) in directCases)
        {
            object?[] callArgs = [input, 0];
            bool result = (bool)tryConvert.Invoke(null, callArgs)!;
            _ = result.Should().Be(ok);
            _ = ((int)callArgs[1]!).Should().Be(value);
        }
    }

    #endregion

    #region BoundApiTypeProxy

    [Fact]
    [Trait("Member", "TryInvokeMember")]
    public void BoundApiTypeProxy_TryInvokeMemberAndConversions_CoverAllBranches()
    {
        using TwitchSession session = new();
        BoundApiTypeProxy proxy = new(session, typeof(FakeStaticApi));

        Action nullBinder = () => _ = proxy.TryInvokeMember(null!, [], out _);
        _ = nullBinder.Should().Throw<ArgumentNullException>();

        Action getTypeAct = () => _ = proxy.TryInvokeMember(new TestInvokeMemberBinder(nameof(object.GetType)), [], out _);
        _ = getTypeAct.Should().Throw<UnauthorizedAccessException>();

        _ = proxy.TryInvokeMember(new TestInvokeMemberBinder("Missing"), [], out object? missingResult).Should().BeFalse();
        _ = missingResult.Should().BeNull();

        _ = proxy.TryInvokeMember(new TestInvokeMemberBinder(nameof(FakeStaticApi.NoSession)), ["x"], out _).Should().BeFalse();
        _ = proxy.TryInvokeMember(new TestInvokeMemberBinder(nameof(FakeStaticApi.EchoPrimitives)), ["a", 1, 2, 3], out _).Should().BeFalse();

        Action innerThrow = () => _ = proxy.TryInvokeMember(new TestInvokeMemberBinder(nameof(FakeStaticApi.ThrowBoom)), [], out _);
        _ = innerThrow.Should().Throw<InvalidOperationException>().WithMessage("boom");

        using V8ScriptEngine engine = new();
        ScriptObject jsArray = (ScriptObject)engine.Evaluate("['a', 'b']");
        ScriptObject jsObjNoLen = (ScriptObject)engine.Evaluate("({ foo: 'bar' })");
        ScriptObject jsArrayWithUndef = (ScriptObject)engine.Evaluate("[undefined]");

        _ = proxy.TryInvokeMember(
            new TestInvokeMemberBinder(nameof(FakeStaticApi.EchoPrimitives)),
            ["txt", "42", 7.0d, 1.5f, 2.5d, true],
            out object? primResult).Should().BeTrue();
        _ = primResult.Should().Be("txt|42|7|1.5|2.5|True");

        _ = proxy.TryInvokeMember(
            new TestInvokeMemberBinder(nameof(FakeStaticApi.EchoPrimitives)),
            ["txt", "bad-int", 7, 1f, 2d, true],
            out _).Should().BeFalse();

        _ = proxy.TryInvokeMember(
            new TestInvokeMemberBinder(nameof(FakeStaticApi.EchoNullable)),
            [null, 3, Undefined.Value],
            out object? nullResult).Should().BeTrue();
        _ = nullResult.Should().Be("<null>|3|<null>");

        _ = proxy.TryInvokeMember(
            new TestInvokeMemberBinder(nameof(FakeStaticApi.EchoNullable)),
            ["s", null, 5],
            out _).Should().BeFalse();

        _ = proxy.TryInvokeMember(
            new TestInvokeMemberBinder(nameof(FakeStaticApi.EchoEnum)),
            ["monday"],
            out object? enumResult).Should().BeTrue();
        _ = enumResult.Should().Be(DayOfWeek.Monday);

        _ = proxy.TryInvokeMember(
            new TestInvokeMemberBinder(nameof(FakeStaticApi.EchoEnum)),
            ["not-a-day"],
            out _).Should().BeFalse();

        _ = proxy.TryInvokeMember(
            new TestInvokeMemberBinder(nameof(FakeStaticApi.EchoStrings)),
            ["solo"],
            out object? soloStrings).Should().BeTrue();
        _ = soloStrings.Should().Be("solo");

        _ = proxy.TryInvokeMember(
            new TestInvokeMemberBinder(nameof(FakeStaticApi.EchoStrings)),
            [jsArray],
            out object? arrayStrings).Should().BeTrue();
        _ = arrayStrings.Should().Be("a,b");

        _ = proxy.TryInvokeMember(
            new TestInvokeMemberBinder(nameof(FakeStaticApi.EchoStrings)),
            [new List<object?> { "x", null, 9 }],
            out object? listStrings).Should().BeTrue();
        _ = listStrings.Should().Be("x,9");

        _ = proxy.TryInvokeMember(
            new TestInvokeMemberBinder(nameof(FakeStaticApi.EchoStrings)),
            [42],
            out _).Should().BeFalse();

        _ = proxy.TryInvokeMember(
            new TestInvokeMemberBinder(nameof(FakeStaticApi.EchoUri)),
            ["https://example.com"],
            out _).Should().BeFalse();

        _ = proxy.TryInvokeMember(
            new TestInvokeMemberBinder(nameof(FakeStaticApi.EchoOptional)),
            [],
            out object? optDefault).Should().BeTrue();
        _ = optDefault.Should().Be("def");

        _ = proxy.InvokeMember(nameof(FakeStaticApi.EchoOptional), null).Should().Be("def");
        _ = proxy.InvokeMember(nameof(FakeStaticApi.EchoOptional), Undefined.Value).Should().Be("def");
        _ = proxy.InvokeMember(nameof(FakeStaticApi.EchoOptional), jsArrayWithUndef).Should().Be("<null>");
        _ = proxy.InvokeMember(nameof(FakeStaticApi.EchoOptional), jsObjNoLen).Should().Be(jsObjNoLen.ToString());
        _ = proxy.InvokeMember(nameof(FakeStaticApi.EchoOptional), "direct").Should().Be("direct");

        _ = proxy.TryInvokeMember(
            new TestInvokeMemberBinder(nameof(FakeStaticApi.EchoOptional)),
            [123],
            out object? convertedToString).Should().BeTrue();
        _ = convertedToString.Should().Be("123");
    }

    #endregion

    #region BoundNamespaceProxy

    [Fact]
    [Trait("Member", "TryGetMember")]
    public void BoundNamespaceProxy_TryGetMemberAndConstructors_CoverErrorAndLookupPaths()
    {
        Action nullSession = () => _ = new BoundNamespaceProxy((TwitchSession)null!);
        _ = nullSession.Should().Throw<ArgumentNullException>();

        using TwitchSession session = new();
        BoundNamespaceProxy root = new(session);

        _ = root.TryGetMember(new TestGetMemberBinder("Games"), out object? gamesNs).Should().BeTrue();
        _ = gamesNs.Should().BeOfType<BoundNamespaceProxy>();

        BoundNamespaceProxy gamesProxy = (BoundNamespaceProxy)gamesNs!;
        _ = gamesProxy.TryGetMember(new TestGetMemberBinder("Game"), out object? gameApi).Should().BeTrue();
        _ = gameApi.Should().BeOfType<BoundApiTypeProxy>();

        _ = root.TryGetMember(new TestGetMemberBinder("DoesNotExist"), out object? missing).Should().BeFalse();
        _ = missing.Should().BeNull();

        Action getTypeAct = () => _ = root.ResolveMember(nameof(object.GetType));
        _ = getTypeAct.Should().Throw<UnauthorizedAccessException>();
    }

    #endregion

    #region ClearScriptEventBusBridgeHostedService

    [Theory]
    [InlineData(null, null)]
    [InlineData("   ", null)]
    [InlineData("unknown.event", null)]
    [InlineData("follow", "follow")]
    [InlineData("core.stream.follow", "follow")]
    [InlineData("channel.follow", "follow")]
    [InlineData("subscribe", "subscribe")]
    [InlineData("subscription", "subscribe")]
    [InlineData("core.stream.subscription", "subscribe")]
    [InlineData("channel.subscribe", "subscribe")]
    [InlineData("resub", "resub")]
    [InlineData("resubscription", "resub")]
    [InlineData("channel.subscription.message", "resub")]
    [InlineData("gift_sub", "giftSub")]
    [InlineData("giftsub", "giftSub")]
    [InlineData("core.stream.gift_sub", "giftSub")]
    [InlineData("channel.subscription.gift", "giftSub")]
    [InlineData("cheer", "cheer")]
    [InlineData("bits", "cheer")]
    [InlineData("core.stream.cheer", "cheer")]
    [InlineData("channel.cheer", "cheer")]
    [InlineData("tip", "tip")]
    [InlineData("donation", "tip")]
    [InlineData("core.stream.tip", "tip")]
    [InlineData("raid", "raid")]
    [InlineData("core.stream.raid", "raid")]
    [InlineData("channel.raid", "raid")]
    [InlineData("redemption", "redemption")]
    [InlineData("channel_point_redemption", "redemption")]
    [InlineData("core.stream.redemption", "redemption")]
    [InlineData("channel.channel_points_custom_reward_redemption.add", "redemption")]
    [InlineData("first_chat_of_stream", "firstChatOfStream")]
    [InlineData("firstchatofstream", "firstChatOfStream")]
    [InlineData("core.chat.first_message", "firstChatOfStream")]
    [InlineData("viewer_return_from_lurk", "viewerReturnFromLurk")]
    [InlineData("viewerreturnfromlurk", "viewerReturnFromLurk")]
    [InlineData("return_from_lurk", "viewerReturnFromLurk")]
    [InlineData("core.chat.return_from_lurk", "viewerReturnFromLurk")]
    [InlineData("channel.update", "channelUpdate")]
    [InlineData("channelupdate", "channelUpdate")]
    [InlineData("core.stream.channel_update", "channelUpdate")]
    [Trait("Member", "MapNormalizedEventName")]
    public void ClearScriptEventBusBridge_MapNormalizedEventName_MapsKnownAndRejectsUnknown(string? input, string? expected) =>
        ClearScriptEventBusBridgeHostedService.MapNormalizedEventName(input).Should().Be(expected);

    [Fact]
    [Trait("Member", "StartAsync")]
    public async Task ClearScriptEventBusBridge_StartAndHandlers_CoverDuplicateStartMetadataAndFailures()
    {
        FakeEventBus eventBus = new();
        ThrowingScriptExecutor runtime = new();
        using ClearScriptEventBusBridgeHostedService bridge = new(eventBus, runtime);

        await bridge.StartAsync(TestContext.Current.CancellationToken);
        await bridge.StartAsync(TestContext.Current.CancellationToken);
        _ = eventBus.SubscriberCount.Should().Be(2);

        Guid workspaceId = Guid.CreateVersion7();

        // Unmapped event returns early without dispatching.
        await eventBus.PublishAsync(
            new NormalizedPlatformEvent(workspaceId, "twitch", PlatformEventOrigin.Primary, "ch", "login", "m1", "unmapped.evt", OccurredAtUtc: DateTimeOffset.UnixEpoch),
            TestContext.Current.CancellationToken);
        _ = runtime.DispatchCount.Should().Be(0);

        // Mapped event with metadata and null ActorUserId catches non-cancel exceptions.
        runtime.ExceptionToThrow = new InvalidOperationException("boom");
        await eventBus.PublishAsync(
            new NormalizedPlatformEvent(
                workspaceId,
                "twitch",
                PlatformEventOrigin.Primary,
                "ch",
                "login",
                "m2",
                "follow",
                OccurredAtUtc: DateTimeOffset.UnixEpoch,
                Metadata: new Dictionary<string, string> { ["tier"] = "1000" }),
            TestContext.Current.CancellationToken);
        _ = runtime.DispatchCount.Should().Be(1);

        // Stream lifecycle catches non-cancel exceptions.
        await eventBus.PublishAsync(
            new StreamLifecycleChangedEvent(workspaceId, "twitch", PlatformEventOrigin.Primary, "ch", true, "s1", "title", "cat", "Game", DateTimeOffset.UnixEpoch),
            TestContext.Current.CancellationToken);
        _ = runtime.DispatchCount.Should().Be(2);

        // OperationCanceledException rethrows when cancellationToken is canceled.
        using CancellationTokenSource canceledCts = new();
        await canceledCts.CancelAsync();
        runtime.ExceptionToThrow = new OperationCanceledException(canceledCts.Token);

        Func<Task> cancelPlatform = async () => await eventBus.PublishAsync(
            new NormalizedPlatformEvent(workspaceId, "twitch", PlatformEventOrigin.Primary, "ch", "login", "m3", "cheer", "u1", "user", "User", OccurredAtUtc: DateTimeOffset.UnixEpoch),
            canceledCts.Token);
        _ = await cancelPlatform.Should().ThrowAsync<OperationCanceledException>();

        Func<Task> cancelLifecycle = async () => await eventBus.PublishAsync(
            new StreamLifecycleChangedEvent(workspaceId, "twitch", PlatformEventOrigin.Primary, "ch", false, "s1", "title", "cat", "Game", DateTimeOffset.UnixEpoch),
            canceledCts.Token);
        _ = await cancelLifecycle.Should().ThrowAsync<OperationCanceledException>();

        await bridge.StopAsync(TestContext.Current.CancellationToken);
        bridge.Dispose();
        bridge.Dispose();
    }

    #endregion

    #region DollarProxies

    [Fact]
    [Trait("Member", "InvokeArray")]
    public async Task DollarExportDescriptorAndScopedDollarProxy_CoverGuardsAndArgUnpacking()
    {
        DollarExportDescriptor nonCallable = new("value");
        Action invokeNonCallable = () => _ = nonCallable.InvokeArray(Array.Empty<object?>());
        _ = invokeNonCallable.Should().Throw<InvalidOperationException>();

        using ScriptingTestRig rig = new();
        await using WorkspaceScriptEnvironment env = new(
            rig.WorkspaceId,
            rig.ScriptStore,
            rig.KeyValueStore,
            rig.ExecutionTracker,
            workspaceRamQuotaBytes: 16L * 1024L * 1024L,
            executionTimeout: TimeSpan.Zero,
            maxConcurrency: 2,
            timeProvider: null);

        Guid scriptId = Guid.CreateVersion7();
        ScopedDollarProxy dollar = new(env, scriptId);

        Action overwriteBind = () => dollar.SetExport("bind", 1);
        Action overwriteOn = () => dollar.SetExport("on", 1);
        Action setGetType = () => dollar.SetExport(nameof(object.GetType), 1);
        Action getGetType = () => _ = dollar.GetExport(nameof(object.GetType));

        _ = overwriteBind.Should().Throw<InvalidOperationException>();
        _ = overwriteOn.Should().Throw<InvalidOperationException>();
        _ = setGetType.Should().Throw<UnauthorizedAccessException>();
        _ = getGetType.Should().Throw<UnauthorizedAccessException>();

        using V8ScriptEngine engine = new();
        ScriptObject fn = (ScriptObject)engine.Evaluate("(function(a, b) { return String(a) + ':' + String(b); })");
        DollarExportCallable callable = new(env, scriptId, fn);
        DollarExportDescriptor callableDesc = new(callable);
        _ = callableDesc.IsCallable.Should().BeTrue();

        ScriptObject jsObjNoLen = (ScriptObject)engine.Evaluate("({ k: 1 })");
        ScriptObject jsArgsUndef = (ScriptObject)engine.Evaluate("[undefined, 'ok']");

        // Calls UnpackJsArgs branches and ensures Dispose/TryInvoke coverage.
        Action invokeNull = () => _ = callableDesc.InvokeArray(null);
        Action invokeUndef = () => _ = callableDesc.InvokeArray(Undefined.Value);
        Action invokeObj = () => _ = callableDesc.InvokeArray(jsObjNoLen);
        Action invokeArr = () => _ = callableDesc.InvokeArray(jsArgsUndef);
        Action invokeScalar = () => _ = callableDesc.InvokeArray("single");
        Action dynamicTryInvoke = () => _ = callable.TryInvoke(new TestInvokeBinder(), ["a", "b"], out _);

        // Owner isolate is not loaded in env, so Invoke throws InvalidOperationException after unpacking args.
        _ = invokeNull.Should().Throw<InvalidOperationException>();
        _ = invokeUndef.Should().Throw<InvalidOperationException>();
        _ = invokeObj.Should().Throw<InvalidOperationException>();
        _ = invokeArr.Should().Throw<InvalidOperationException>();
        _ = invokeScalar.Should().Throw<InvalidOperationException>();
        _ = dynamicTryInvoke.Should().Throw<InvalidOperationException>();
    }

    #endregion

    #region ScriptIsolateInstance

    [Fact]
    [Trait("Member", "Dispose")]
    public async Task ScriptIsolateInstance_DisposedAndAsyncUnwrap_CoverEdgeBranches()
    {
        using ScriptingTestRig rig = new();
        await using WorkspaceScriptEnvironment env = new(
            rig.WorkspaceId,
            rig.ScriptStore,
            rig.KeyValueStore,
            rig.ExecutionTracker,
            workspaceRamQuotaBytes: 16L * 1024L * 1024L,
            executionTimeout: TimeSpan.FromSeconds(5),
            maxConcurrency: 2,
            timeProvider: rig.FakeTime);
        WorkspaceScript script = new() { Id = Guid.CreateVersion7(), WorkspaceId = rig.WorkspaceId, Path = "test.js" };
        ScriptingTestRig.InMemoryKeyValueStore kv = new();
        ScriptContextObject ctxObj = new(rig.WorkspaceId, kv);

        using ScriptIsolateInstance isolate = new(
            rig.WorkspaceId,
            script,
            ScriptLifecycleMode.EventOnDemand,
            workspaceRamQuotaBytes: 16L * 1024L * 1024L,
            initialMaxHeapSize: (nuint)(16UL * 1024UL * 1024UL),
            dollarProxy: new ScopedDollarProxy(env, script.Id),
            contextObject: ctxObj,
            twitchProxy: new BoundNamespaceProxy(TwitchSession.Empty),
            requireDelegate: static _ => null,
            importScriptDelegate: static _ => Task.FromResult<object?>(null),
            timeProvider: rig.FakeTime);

        await isolate.ExecuteInitialLoadAsync(
            """
            function resolvedPromise() { return Promise.resolve('done'); }
            function rejectedPromise() { return Promise.reject('nope'); }
            function retUndef() { return undefined; }
            function runHostTask(t) { return t; }
            """,
            TimeSpan.FromSeconds(5),
            TestContext.Current.CancellationToken);

        _ = (await isolate.TryInvokeLocalEntryAsync("resolvedPromise", null, TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken)).Result.Should().Be("done");
        _ = (await isolate.TryInvokeLocalEntryAsync("retUndef", null, TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken)).Result.Should().BeNull();

        Func<Task> rejectedAct = () => isolate.TryInvokeLocalEntryAsync("rejectedPromise", null, TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        _ = await rejectedAct.Should().ThrowAsync<ScriptEngineException>().WithMessage("*nope*");

        _ = (await isolate.TryInvokeLocalEntryAsync("runHostTask", Task.FromResult("typed"), TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken)).Result.Should().Be("typed");
        _ = (await isolate.TryInvokeLocalEntryAsync("runHostTask", Task.CompletedTask, TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken)).Result.Should().Be(Undefined.Value);

        isolate.UpdateMaxRuntimeHeapSize((nuint)(32UL * 1024UL * 1024UL), workspaceQuotaBytes: null, workspaceBurstQuotaBytes: null);

        // Exercise WorkspaceV8MemoryGovernor active burst window and ClampIsolateHeapLimits(hasActiveExecution: true).
        long liveUsed = Math.Max(1L, isolate.GetUsedHeapBytes());
        WorkspaceV8MemoryGovernor.ClampIsolateHeapLimits([isolate], liveUsed + 1024L, 1024L, hasActiveExecution: true);
        WorkspaceMemoryAuditResult burstAudit = WorkspaceV8MemoryGovernor.AuditWorkspaceQuota(
            [isolate],
            Math.Max(1L, liveUsed - 1L),
            1024L * 1024L,
            hasActiveExecution: true);
        _ = burstAudit.IsolatesToEvict.Should().BeEmpty();

        isolate.Dispose();
        isolate.Dispose();
        isolate.CollectGarbage();
        isolate.UpdateMaxRuntimeHeapSize((nuint)(16UL * 1024UL * 1024UL));
        _ = isolate.GetUsedHeapBytes().Should().Be(0);
        _ = isolate.GetTotalHeapBytes().Should().Be(0);
    }

    #endregion

    #region MemoryGovernorAndExceptions

    [Fact]
    [Trait("Member", ".ctor")]
    public void ScriptMemoryQuotaExceededException_StandardConstructors_Work()
    {
        InvalidOperationException inner = new("oom");
        _ = new ScriptMemoryQuotaExceededException().Message.Should().NotBeNullOrWhiteSpace();
        _ = new ScriptMemoryQuotaExceededException("msg").Message.Should().Be("msg");
        _ = new ScriptMemoryQuotaExceededException("msg", inner).InnerException.Should().BeSameAs(inner);
    }

    [Fact]
    [Trait("Member", "ClampIsolateHeapLimits")]
    public void WorkspaceV8MemoryGovernor_EdgeCases_HandleEmptyListsAndSaturation()
    {
        WorkspaceV8MemoryGovernor.ClampIsolateHeapLimits([], 1000, 500, hasActiveExecution: false);
        _ = WorkspaceV8MemoryGovernor.SaturatingAdd(10, 0).Should().Be(10);
        _ = WorkspaceV8MemoryGovernor.SaturatingAdd(long.MaxValue - 1, 10).Should().Be(long.MaxValue);
        _ = WorkspaceV8MemoryGovernor.ComputeClearScriptMaxRuntimeHeapBytes(0, 0, isolateWithinLogicalCeiling: false).Should().Be(0);
        _ = WorkspaceV8MemoryGovernor.ComputeClearScriptMaxRuntimeHeapBytes(long.MaxValue, 0, isolateWithinLogicalCeiling: false).Should().Be(long.MaxValue);
    }

    #endregion

    #region ActiveSliceCpuTracker

    [Fact]
    [Trait("Member", "RecordSlice")]
    public void ActiveSliceCpuTracker_BoundaryConditions_AreSafeAndAccurate()
    {
        Action invalidWindow = () => _ = new ActiveSliceCpuTracker(windowDuration: TimeSpan.Zero);
        _ = invalidWindow.Should().Throw<ArgumentOutOfRangeException>();

        DateTimeOffset start = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(start);
        ActiveSliceCpuTracker tracker = new(fakeTime, TimeSpan.FromSeconds(10), capacity: 2);

        tracker.EndActiveSlice();
        tracker.RecordSlice(start, start);
        tracker.RecordSlice(start, start.AddSeconds(2));
        tracker.RecordSlice(start.AddSeconds(2), start.AddSeconds(4));
        tracker.RecordSlice(start.AddSeconds(4), start.AddSeconds(6));

        _ = tracker.GetRecentActiveCpuPercent(start.AddSeconds(6), start).Should().BeGreaterThan(0.0);

        tracker.BeginActiveSlice();
        fakeTime.Advance(TimeSpan.FromSeconds(1));
        _ = tracker.GetRecentActiveCpuPercent(fakeTime.GetUtcNow(), start).Should().BeGreaterThan(0.0);
        tracker.EndActiveSlice();
    }

    #endregion

    #region ClearScriptRuntimeService

    [Fact]
    [Trait("Member", "ExecuteScriptAsync")]
    public async Task ClearScriptRuntimeService_ExecuteAndDispatch_CoverGuardsPermissionsAndScopes()
    {
        using ScriptingTestRig rig = new();
        WorkspaceScript script = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "cmd/hello.js",
            Code = "function run() { return 'ok'; }",
        }, TestContext.Current.CancellationToken);

        rig.BootstrapOptions.Security.DisableClearScript = true;
        using ClearScriptRuntimeService disabledRuntime = rig.CreateRuntimeService();
        _ = (await disabledRuntime.ExecuteScriptAsync(new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = script.Id }, TestContext.Current.CancellationToken))
            .Succeeded.Should().BeFalse();
        _ = (await disabledRuntime.DispatchCommandAsync(new FakeCommand(rig.WorkspaceId), script, new ScriptCommandRegistration("hello"), TestContext.Current.CancellationToken))
            .Succeeded.Should().BeFalse();
        await disabledRuntime.PreloadPermanentScriptsAsync(TestContext.Current.CancellationToken);

        rig.BootstrapOptions.Security.DisableClearScript = false;
        ServiceCollection services = new();
        _ = services.AddSingleton<IWorkspaceStore>(new FakeWorkspaceStore(rig.WorkspaceId, "twitch", "chan-99"));
        await using ServiceProvider sp = services.BuildServiceProvider();

        using ClearScriptRuntimeService scopedRuntime = new(
            rig.ScriptStore,
            rig.KeyValueStore,
            rig.ExecutionTracker,
            Options.Create(rig.BootstrapOptions),
            rig.PermissionService,
            scopeFactory: sp.GetRequiredService<IServiceScopeFactory>(),
            timeProvider: rig.FakeTime,
            logger: new ListLogger<ClearScriptRuntimeService>());

        // Workspace lacks feature.scripting.clearscript (separate rig to avoid HybridCache Deny entry poisoning granted tests).
        using (ScriptingTestRig deniedRig = new())
        {
            WorkspaceScript deniedScript = await deniedRig.ScriptStore.UpsertAsync(new WorkspaceScript
            {
                WorkspaceId = deniedRig.WorkspaceId,
                Path = "cmd/denied.js",
                Code = "function run() { return 'ok'; }",
            }, TestContext.Current.CancellationToken);

            using ClearScriptRuntimeService deniedRuntime = deniedRig.CreateRuntimeService();
            _ = (await deniedRuntime.ExecuteScriptAsync(new ScriptExecutionRequest { WorkspaceId = deniedRig.WorkspaceId, ScriptId = deniedScript.Id }, TestContext.Current.CancellationToken))
                .ErrorMessage.Should().Contain("feature.scripting.clearscript");
            _ = (await deniedRuntime.DispatchCommandAsync(new FakeCommand(deniedRig.WorkspaceId), deniedScript, new ScriptCommandRegistration("hello"), TestContext.Current.CancellationToken))
                .ErrorMessage.Should().Contain("feature.scripting.clearscript");
        }

        rig.GrantClearScriptFeature(rig.WorkspaceId, includePersistent: false);

        // Missing script returns error.
        _ = (await scopedRuntime.ExecuteScriptAsync(new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = Guid.CreateVersion7() }, TestContext.Current.CancellationToken))
            .ErrorMessage.Should().Contain("not found");

        // Executes script populating default platform route from IWorkspaceStore in owned scope.
        ScriptExecutionResult runRes = await scopedRuntime.ExecuteScriptAsync(
            new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = script.Id, EntryFunction = "run" },
            TestContext.Current.CancellationToken);
        _ = runRes.Succeeded.Should().BeTrue(runRes.ErrorMessage);

        // DispatchCommandAsync with no bound handler returns descriptive error.
        ScriptExecutionResult cmdRes = await scopedRuntime.DispatchCommandAsync(
            new FakeCommand(rig.WorkspaceId),
            script,
            new ScriptCommandRegistration("hello"),
            TestContext.Current.CancellationToken);
        _ = cmdRes.Succeeded.Should().BeFalse();
        _ = cmdRes.ErrorMessage.Should().Contain("did not bind");

        // Preload skips disabled, non-permitted, and non-persistent scripts.
        _ = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = Guid.CreateVersion7(),
            Path = "perm/unpermitted.js",
            IsEnabled = true,
            IsPermanentlyLoaded = true,
            Code = "const a = 1;",
        }, TestContext.Current.CancellationToken);
        _ = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "perm/nopersist.js",
            IsEnabled = true,
            IsPermanentlyLoaded = true,
            Code = "const b = 2;",
        }, TestContext.Current.CancellationToken);
        await scopedRuntime.PreloadPermanentScriptsAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task ClearScriptRuntimeService_BackgroundLoop_LogsPreloadErrorsAndTicksCleanly()
    {
        TimerTrackingFakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero), expectedTimerCount: 3);
        using ScriptingTestRig rig = new(timeProvider: fakeTime);
        ListLogger<ClearScriptRuntimeService> logger = new();
        ThrowingPermanentScriptStore throwingStore = new();
        TaskCompletionSource tickTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using ClearScriptRuntimeService runtime = new(
            throwingStore,
            rig.KeyValueStore,
            rig.ExecutionTracker,
            Options.Create(rig.BootstrapOptions),
            rig.PermissionService,
            timeProvider: fakeTime,
            logger: logger,
            memorySnapshotProvider: () =>
            {
                _ = tickTcs.TrySetResult();
                throw new InvalidOperationException("mem-boom");
            });

        _ = ProcessMemorySnapshot.CaptureFromGc().Should().NotBeNull();

        await runtime.StartAsync(TestContext.Current.CancellationToken);
        await throwingStore.HitTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await fakeTime.TimersCreatedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        fakeTime.Advance(TimeSpan.FromSeconds(3));
        await tickTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await runtime.StopAsync(TestContext.Current.CancellationToken);

        _ = logger.Messages.Should().Contain(m => m.Contains("preload", StringComparison.OrdinalIgnoreCase) || m.Contains("Failed", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    [Trait("Member", "MarshalValueForIsolate")]
    public async Task WorkspaceScriptEnvironment_CrossIsolateMarshalingAndSession_CoverBranches()
    {
        using TwitchSession twitchSession = new();
        using ScriptingTestRig rig = new(twitchSessionProvider: new ScriptingTestRig.StubTwitchSessionLeaseProvider(twitchSession));
        rig.GrantClearScriptFeature(rig.WorkspaceId);

        WorkspaceScript lib = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "lib/marshal.js",
            Code = """
                $.echoObj = function(obj, n, und, nul, num, flg) {
                    return String(obj && obj.label) + '|' + String(n) + '|' + String(und) + '|' + String(nul) + '|' + String(num) + '|' + String(flg);
                };
                $.touchTwitch = function() {
                    const g = twitch.Games;
                    return g !== null && g !== undefined;
                };
                $.tryBadProxy = function() {
                    const bad = new Proxy({}, { get(_t, prop) { if (prop === 'call') { throw new Error('no-call'); } return undefined; } });
                    $.throwingObj = bad;
                    return true;
                };
                """,
        }, TestContext.Current.CancellationToken);

        WorkspaceScript caller = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "cmd/caller.js",
            Code = """
                require('lib/marshal.js');
                function run() {
                    const out = $.echoObj({ label: 'ok' }, 'str', undefined, null, 7, true);
                    const hasNs = $.touchTwitch();
                    const proxyOk = $.tryBadProxy();
                    return out + '|' + hasNs + '|' + proxyOk;
                }
                """,
        }, TestContext.Current.CancellationToken);

        using ClearScriptRuntimeService runtime = rig.CreateRuntimeService();
        ScriptExecutionResult res = await runtime.ExecuteScriptAsync(
            new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = caller.Id, EntryFunction = "run" },
            TestContext.Current.CancellationToken);

        _ = res.Succeeded.Should().BeTrue(res.ErrorMessage);
        _ = res.ReturnValue.Should().Be("ok|str|null|null|7|true|true|true");
        _ = lib.Id.Should().NotBeEmpty();

        // Cover HandleCrossIsolateMemoryFailure, AcquireSessionSync(null provider / null lease), and UpdateLimits edge branches.
        await using WorkspaceScriptEnvironment env = new(
            rig.WorkspaceId,
            rig.ScriptStore,
            rig.KeyValueStore,
            rig.ExecutionTracker,
            workspaceRamQuotaBytes: 16L * 1024L * 1024L,
            executionTimeout: TimeSpan.FromSeconds(5),
            maxConcurrency: 2,
            twitchSessionProvider: null,
            timeProvider: rig.FakeTime,
            logger: new ListLogger());

        env.UpdateLimits(16L * 1024L * 1024L, TimeSpan.Zero, burstRamQuotaBytes: null);

        MethodInfo acquireSync = typeof(WorkspaceScriptEnvironment).GetMethod("AcquireSessionSync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        _ = acquireSync.Invoke(env, [TestContext.Current.CancellationToken]).Should().BeSameAs(TwitchSession.Empty);

        await using WorkspaceScriptEnvironment nullLeaseEnv = new(
            rig.WorkspaceId,
            rig.ScriptStore,
            rig.KeyValueStore,
            rig.ExecutionTracker,
            workspaceRamQuotaBytes: 16L * 1024L * 1024L,
            executionTimeout: TimeSpan.FromSeconds(5),
            maxConcurrency: 2,
            twitchSessionProvider: new NullTwitchSessionLeaseProvider(),
            timeProvider: rig.FakeTime,
            logger: new ListLogger());
        _ = acquireSync.Invoke(nullLeaseEnv, [TestContext.Current.CancellationToken]).Should().BeSameAs(TwitchSession.Empty);

        using ScriptIsolateInstance dummyIsolate = new(
            rig.WorkspaceId,
            lib,
            ScriptLifecycleMode.EventOnDemand,
            workspaceRamQuotaBytes: 16L * 1024L * 1024L,
            initialMaxHeapSize: (nuint)(16UL * 1024UL * 1024UL),
            dollarProxy: new ScopedDollarProxy(env, lib.Id),
            contextObject: new ScriptContextObject(rig.WorkspaceId, rig.KeyValueStore),
            twitchProxy: null,
            requireDelegate: static _ => null,
            importScriptDelegate: static _ => Task.FromResult<object?>(null),
            timeProvider: rig.FakeTime);
        MethodInfo handleMemFail = typeof(WorkspaceScriptEnvironment).GetMethod("HandleCrossIsolateMemoryFailure", BindingFlags.NonPublic | BindingFlags.Instance)!;
        ScriptMemoryQuotaExceededException wrapped = (ScriptMemoryQuotaExceededException)handleMemFail.Invoke(
            env,
            [lib.Id, dummyIsolate, new InvalidOperationException("heap")])!;
        _ = wrapped.InnerException.Should().BeOfType<InvalidOperationException>();

        ScriptMemoryQuotaExceededException directQuota = new("direct");
        _ = handleMemFail.Invoke(env, [lib.Id, dummyIsolate, directQuota]).Should().BeSameAs(directQuota);
    }

    #endregion

    #region FollowUpCoverage

    /// <summary>
    /// Verifies <see cref="WorkspaceScriptEnvironment"/> dispatch, exported entry execution, cross-isolate sync/async failures,
    /// path normalization, circular/disabled requires, invalid event bindings, CLR marshaling, and logged memory eviction.
    /// </summary>
    [Fact]
    [Trait("Member", "DispatchEventAsync")]
    public async Task WorkspaceScriptEnvironment_FollowUpBranches_CoverDispatchErrorsRequireAndEviction()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TwitchSession twitchSession = new();
        using ScriptingTestRig rig = new(twitchSessionProvider: new ScriptingTestRig.StubTwitchSessionLeaseProvider(twitchSession));
        ListLogger envLogger = new();

        WorkspaceScript scriptA = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "evt/a.js",
            Code = """
                $.exportedEntry = function(args) { return 'exp:' + args.who; };
                $.syncThrow = function() { throw new Error('normal-sync-fail'); };
                $.asyncNormalFail = function() {
                    return new Promise((_ok, err) => { Promise.resolve().then(() => err('normal-async-fail')); });
                };
                $.asyncHeapFail = function() {
                    return new Promise((_ok, err) => { Promise.resolve().then(() => err('heap limit reached')); });
                };
                $.clrEcho = function(obj) { return obj.tag + ':' + obj.count; };
                $.on('ping', function() { throw new Error('handler-boom'); });
                $.on('memevt', function() { throw new Error('heap exhausted'); });
                """,
        }, ct);

        WorkspaceScript scriptB = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "evt/b.js",
            Code = """
                $.on('ping', function() { $.seenB = true; });
                """,
        }, ct);

        WorkspaceScript disabledLib = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "lib/disabled.js",
            IsEnabled = false,
            Code = "$.nope = 1;",
        }, ct);

        WorkspaceScript circA = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "lib/circ_a.js",
            Code = "require('lib/circ_b.js');",
        }, ct);
        _ = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "lib/circ_b.js",
            Code = "require('lib/circ_a.js');",
        }, ct);

        WorkspaceScript memFailScript = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "cmd/memfail.js",
            Code = "function boom() { throw new Error('out of memory heap'); }",
        }, ct);

        WorkspaceScript callerScript = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "cmd/cross_caller.js",
            Code = """
                function callSyncThrow() { return $.syncThrow(); }
                function callAsyncNormal() { return $.asyncNormalFail(); }
                function callAsyncHeap() { return $.asyncHeapFail(); }
                """,
        }, ct);

        await using WorkspaceScriptEnvironment env = new(
            rig.WorkspaceId,
            rig.ScriptStore,
            rig.KeyValueStore,
            rig.ExecutionTracker,
            workspaceRamQuotaBytes: 64L * 1024L * 1024L,
            executionTimeout: TimeSpan.FromSeconds(5),
            maxConcurrency: 2,
            twitchSessionProvider: rig.TwitchSessionProvider,
            timeProvider: rig.FakeTime,
            logger: envLogger);

        // No matching handlers returns 0 early even when twitchSessionProvider is set.
        _ = (await env.DispatchEventAsync(new ScriptEventDispatchRequest(rig.WorkspaceId, "no-such-event", new Dictionary<string, object?>()), ct))
            .Should().Be(0);

        // Load scripts A and B.
        _ = await env.EnsureScriptLoadedAsync(scriptA, ScriptLifecycleMode.EventOnDemand, ct);
        _ = await env.EnsureScriptLoadedAsync(scriptB, ScriptLifecycleMode.EventOnDemand, ct);

        // TargetScriptId filter runs only scriptA's throwing handler and logs warning.
        _ = (await env.DispatchEventAsync(new ScriptEventDispatchRequest(rig.WorkspaceId, "ping", new Dictionary<string, object?>(), TargetScriptId: scriptA.Id), ct))
            .Should().Be(0);
        _ = envLogger.Messages.Should().Contain(static m => m.Contains("ping", StringComparison.OrdinalIgnoreCase));

        // Dispatch without TargetScriptId invokes scriptB after scriptA throws.
        _ = (await env.DispatchEventAsync(new ScriptEventDispatchRequest(rig.WorkspaceId, "ping", new Dictionary<string, object?>()), ct))
            .Should().Be(1);

        // ExecuteScriptAsync invoking an exported $ function.
        ScriptExecutionResult expResult = await env.ExecuteScriptAsync(
            callerScript,
            ScriptLifecycleMode.EventOnDemand,
            new ScriptExecutionRequest
            {
                WorkspaceId = rig.WorkspaceId,
                ScriptId = callerScript.Id,
                EntryFunction = "exportedEntry",
                Arguments = new Dictionary<string, string> { ["who"] = "Ada" },
            },
            ct);
        _ = expResult.Succeeded.Should().BeTrue(expResult.ErrorMessage);
        _ = expResult.ReturnValue.Should().Be("exp:Ada");

        // Sync cross-isolate normal JS error.
        ScriptExecutionResult syncThrowRes = await env.ExecuteScriptAsync(
            callerScript,
            ScriptLifecycleMode.EventOnDemand,
            new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = callerScript.Id, EntryFunction = "callSyncThrow" },
            ct);
        _ = syncThrowRes.Succeeded.Should().BeFalse();
        _ = syncThrowRes.ErrorMessage.Should().Contain("normal-sync-fail");

        // Async cross-isolate Promise rejecting with normal error.
        ScriptExecutionResult asyncNormalRes = await env.ExecuteScriptAsync(
            callerScript,
            ScriptLifecycleMode.EventOnDemand,
            new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = callerScript.Id, EntryFunction = "callAsyncNormal" },
            ct);
        _ = asyncNormalRes.Succeeded.Should().BeFalse();
        _ = asyncNormalRes.ErrorMessage.Should().Contain("normal-async-fail");

        // Async cross-isolate Promise rejecting with heap/memory error unloads owner isolate and logs warning.
        ScriptExecutionResult asyncHeapRes = await env.ExecuteScriptAsync(
            callerScript,
            ScriptLifecycleMode.EventOnDemand,
            new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = callerScript.Id, EntryFunction = "callAsyncHeap" },
            ct);
        _ = asyncHeapRes.Succeeded.Should().BeFalse();
        _ = asyncHeapRes.ErrorMessage.Should().Contain("RAM");
        _ = envLogger.Messages.Should().Contain(static m => m.Contains("Unloaded ClearScript isolate", StringComparison.Ordinal));

        // ExecuteScriptAsync memory-quota failure with logger.
        ScriptExecutionResult memRes = await env.ExecuteScriptAsync(
            memFailScript,
            ScriptLifecycleMode.EventOnDemand,
            new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = memFailScript.Id, EntryFunction = "boom" },
            ct);
        _ = memRes.Succeeded.Should().BeFalse();
        _ = memRes.ErrorMessage.Should().Contain("RAM");

        // Reload scriptA to cover RegisterEventBinding (non-function), MarshalValueForIsolate (CLR object), and memevt dispatch.
        _ = await env.EnsureScriptLoadedAsync(scriptA, ScriptLifecycleMode.EventOnDemand, ct);
        Action badBinding = () => env.RegisterEventBinding(scriptA.Id, "evt", "not-a-function");
        _ = badBinding.Should().Throw<ArgumentException>().WithParameterName("handler");

        _ = env.TryGetDollarExport("clrEcho", out object? clrExport).Should().BeTrue();
        DollarExportCallable clrCallable = clrExport.Should().BeOfType<DollarExportCallable>().Which;
        _ = clrCallable.Invoke(new SampleClrPayload("badge", 9)).Should().Be("badge:9");

        // Dispatch memory-failure event handler with logger.
        _ = (await env.DispatchEventAsync(new ScriptEventDispatchRequest(rig.WorkspaceId, "memevt", new Dictionary<string, object?>()), ct))
            .Should().Be(0);

        // Also cover CompleteCrossIsolateExportAsync directly with genuinely pending tasks (normal error and memory error).
        MethodInfo completeCrossAsync = typeof(WorkspaceScriptEnvironment).GetMethod("CompleteCrossIsolateExportAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        ScriptIsolateInstance reloadedA = await env.EnsureScriptLoadedAsync(scriptA, ScriptLifecycleMode.EventOnDemand, ct);
        TaskCompletionSource<object?> pendingNormal = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<object?> normalPendingCall = (Task<object?>)completeCrossAsync.Invoke(env, [scriptA.Id, reloadedA, pendingNormal.Task])!;
        pendingNormal.SetException(new InvalidOperationException("pending-normal"));
        Func<Task> awaitNormalPending = () => normalPendingCall;
        _ = await awaitNormalPending.Should().ThrowAsync<InvalidOperationException>().WithMessage("pending-normal");

        TaskCompletionSource<object?> pendingMem = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<object?> memPendingCall = (Task<object?>)completeCrossAsync.Invoke(env, [scriptA.Id, reloadedA, pendingMem.Task])!;
        pendingMem.SetException(new ScriptEngineException("allocation failed heap limit"));
        Func<Task> awaitMemPending = () => memPendingCall;
        _ = await awaitMemPending.Should().ThrowAsync<ScriptMemoryQuotaExceededException>();

        // NormalizePath traversal, disabled require, and circular require.
        MethodInfo normalizePath = typeof(WorkspaceScriptEnvironment).GetMethod("NormalizePath", BindingFlags.NonPublic | BindingFlags.Static)!;
        Action traversalAct = () => _ = normalizePath.Invoke(null, ["lib/../secret.js"]);
        _ = traversalAct.Should().Throw<TargetInvocationException>().WithInnerException<ArgumentException>();

        MethodInfo requireSync = typeof(WorkspaceScriptEnvironment).GetMethod("RequireLibrarySync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        Action disabledReqAct = () => _ = requireSync.Invoke(env, [disabledLib.Path, ScriptLifecycleMode.EventOnDemand, ct]);
        _ = disabledReqAct.Should().Throw<TargetInvocationException>().WithInnerException<InvalidOperationException>().WithMessage("*disabled*");

        // Pre-seed the internal AsyncLocal require stack to deterministically trigger circular require() detection.
        FieldInfo requireStackField = typeof(WorkspaceScriptEnvironment).GetField("_requireStack", BindingFlags.NonPublic | BindingFlags.Static)!;
        AsyncLocal<HashSet<string>?> requireStack = (AsyncLocal<HashSet<string>?>)requireStackField.GetValue(null)!;
        requireStack.Value = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { circA.Path };
        try
        {
            Action circularReqAct = () => _ = requireSync.Invoke(env, [circA.Path, ScriptLifecycleMode.EventOnDemand, ct]);
            _ = circularReqAct.Should().Throw<TargetInvocationException>().WithInnerException<InvalidOperationException>().WithMessage("*Circular*");
        }
        finally
        {
            requireStack.Value = null;
        }

        // UpdateLimits triggers AuditWorkspaceMemoryCore and evicts over-quota isolates while logging warnings.
        env.UpdateLimits(workspaceRamQuotaBytes: 1L, executionTimeout: TimeSpan.FromSeconds(5), burstRamQuotaBytes: 0L);
        _ = (await env.AuditWorkspaceMemoryAsync(ct)).Should().Be(0);
        _ = envLogger.Messages.Should().Contain(static m => m.Contains("Evicted ClearScript isolate", StringComparison.Ordinal));
    }

    /// <summary>
    /// Verifies <see cref="ClearScriptRuntimeService"/> event dispatch guards, scope disposal, memory-pressure shedding
    /// with decreasing load, default platform routing edge cases, empty/disabled preload, and null-permission lifecycle resolution.
    /// </summary>
    [Fact]
    [Trait("Member", "EvaluateMemoryPressureAsync")]
    public async Task ClearScriptRuntimeService_FollowUpBranches_CoverDispatchPressureRoutingPreloadAndLifecycle()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using ScriptingTestRig rig = new();
        ListLogger<ClearScriptRuntimeService> logger = new();

        // Host disabled DispatchEventAsync.
        rig.BootstrapOptions.Security.DisableClearScript = true;
        using ClearScriptRuntimeService disabledRuntime = rig.CreateRuntimeService();
        _ = (await disabledRuntime.DispatchEventAsync(new ScriptEventDispatchRequest(rig.WorkspaceId, "follow", new Dictionary<string, object?>()), ct))
            .Should().Be(0);

        rig.BootstrapOptions.Security.DisableClearScript = false;

        // Permission denied DispatchEventAsync.
        using (ScriptingTestRig deniedRig = new())
        {
            using ClearScriptRuntimeService deniedRuntime = deniedRig.CreateRuntimeService();
            _ = (await deniedRuntime.DispatchEventAsync(new ScriptEventDispatchRequest(deniedRig.WorkspaceId, "follow", new Dictionary<string, object?>()), ct))
                .Should().Be(0);
        }

        // Empty permanent script preload returns early.
        using (ClearScriptRuntimeService emptyRuntime = rig.CreateRuntimeService())
        {
            await emptyRuntime.PreloadPermanentScriptsAsync(ct);
        }

        // Disabled permanent script is skipped during preload.
        WorkspaceScript disabledPerm = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "perm/disabled.js",
            IsEnabled = false,
            IsPermanentlyLoaded = true,
            Code = "const x = 1;",
        }, ct);
        WorkspaceScript activePerm = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "perm/active.js",
            IsEnabled = true,
            IsPermanentlyLoaded = true,
            Code = "$.on('streamOnline', function() { return 1; }); function run() { return 'ok'; }",
        }, ct);

        // Tracking scope factory verifies owned scope disposal in DispatchEventAsync.
        int disposedScopes = 0;
        ServiceCollection services = new();
        _ = services.AddSingleton<IWorkspaceStore>(new FakeWorkspaceStore(rig.WorkspaceId, "   ", "chan-1"));
        await using ServiceProvider baseProvider = services.BuildServiceProvider();
        TrackingScopeFactory scopeFactory = new(baseProvider.GetRequiredService<IServiceScopeFactory>(), () => Interlocked.Increment(ref disposedScopes));

        int snapshotCall = 0;
        ProcessMemorySnapshot SnapshotProvider()
        {
            int call = Interlocked.Increment(ref snapshotCall);
            return call == 1
                ? new ProcessMemorySnapshot(MemoryLoadBytes: 900_000_000L, TotalAvailableMemoryBytes: 1_000_000_000L, HighMemoryLoadThresholdBytes: 800_000_000L)
                : new ProcessMemorySnapshot(MemoryLoadBytes: 100_000_000L, TotalAvailableMemoryBytes: 1_000_000_000L, HighMemoryLoadThresholdBytes: 800_000_000L);
        }

        rig.GrantClearScriptFeature(rig.WorkspaceId, includePersistent: true);
        using ClearScriptRuntimeService runtime = new(
            rig.ScriptStore,
            rig.KeyValueStore,
            rig.ExecutionTracker,
            Options.Create(rig.BootstrapOptions),
            rig.PermissionService,
            scopeFactory: scopeFactory,
            timeProvider: rig.FakeTime,
            logger: logger,
            memorySnapshotProvider: SnapshotProvider);

        await runtime.PreloadPermanentScriptsAsync(ct);

        // DispatchEventAsync with streamOnline, streamOffline, and TargetScriptId exercises owned scope disposal.
        _ = (await runtime.DispatchEventAsync(new ScriptEventDispatchRequest(rig.WorkspaceId, "streamOnline", new Dictionary<string, object?>()), ct))
            .Should().Be(1);
        _ = (await runtime.DispatchEventAsync(new ScriptEventDispatchRequest(rig.WorkspaceId, "streamOffline", new Dictionary<string, object?>(), TargetScriptId: activePerm.Id), ct))
            .Should().Be(0);
        _ = disposedScopes.Should().BeGreaterThanOrEqualTo(2);

        // PopulateDefaultPlatformRouteAsync with pre-set PlatformId and blank PrimaryPlatformId.
        MethodInfo populateRoute = typeof(ClearScriptRuntimeService).GetMethod("PopulateDefaultPlatformRouteAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        ScriptExecutionRequest preSetReq = new() { WorkspaceId = rig.WorkspaceId, ScriptId = activePerm.Id, PlatformId = "youtube", ChannelId = "yc1" };
        ValueTask<ScriptExecutionRequest> preSetTask = (ValueTask<ScriptExecutionRequest>)populateRoute.Invoke(runtime, [preSetReq, null, ct])!;
        _ = (await preSetTask).Should().BeSameAs(preSetReq);

        ScriptExecutionRequest blankPrimaryReq = new() { WorkspaceId = rig.WorkspaceId, ScriptId = activePerm.Id };
        await using (AsyncServiceScope ownedScope = scopeFactory.CreateAsyncScope())
        {
            ValueTask<ScriptExecutionRequest> blankPrimaryTask = (ValueTask<ScriptExecutionRequest>)populateRoute.Invoke(runtime, [blankPrimaryReq, ownedScope, ct])!;
            _ = (await blankPrimaryTask).Should().BeSameAs(blankPrimaryReq);
        }

        // ResolveLifecycleModeAsync with null permission service and permanent script returns PermanentResident.
        MethodInfo resolveMode = typeof(ClearScriptRuntimeService).GetMethod("ResolveLifecycleModeAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        ValueTask<ScriptLifecycleMode> modeTask = (ValueTask<ScriptLifecycleMode>)resolveMode.Invoke(runtime, [rig.WorkspaceId, activePerm, null, ct])!;
        _ = (await modeTask).Should().Be(ScriptLifecycleMode.PermanentResident);
        _ = disabledPerm.IsEnabled.Should().BeFalse();

        // EvaluateMemoryPressureAsync sheds loaded isolate with logger and sees decreasing memory load snapshot.
        int shedCount = await runtime.EvaluateMemoryPressureAsync(ct);
        _ = shedCount.Should().BePositive();
        _ = logger.Messages.Should().Contain(static m => m.Contains("Shed ClearScript isolate", StringComparison.Ordinal));
    }

    /// <summary>
    /// Verifies <see cref="ScriptIsolateInstance"/> custom JS thenable unwrapping, direct <see cref="Task"/> unwrapping,
    /// invalid entry names, <see cref="ScriptIsolateInstance.ToScriptValue"/> primitives, and disposed/canceled execution guards.
    /// </summary>
    [Fact]
    [Trait("Member", "ToScriptValue")]
    public async Task ScriptIsolateInstance_FollowUpBranches_CoverThenablesTaskUnwrapInvalidEntriesAndGuards()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using ScriptingTestRig rig = new();
        await using WorkspaceScriptEnvironment env = new(
            rig.WorkspaceId,
            rig.ScriptStore,
            rig.KeyValueStore,
            rig.ExecutionTracker,
            workspaceRamQuotaBytes: 16L * 1024L * 1024L,
            executionTimeout: TimeSpan.FromSeconds(5),
            maxConcurrency: 2,
            timeProvider: rig.FakeTime);
        WorkspaceScript script = new() { Id = Guid.CreateVersion7(), WorkspaceId = rig.WorkspaceId, Path = "thenable.js" };
        using ScriptIsolateInstance isolate = new(
            rig.WorkspaceId,
            script,
            ScriptLifecycleMode.EventOnDemand,
            workspaceRamQuotaBytes: 16L * 1024L * 1024L,
            initialMaxHeapSize: (nuint)(16UL * 1024UL * 1024UL),
            dollarProxy: new ScopedDollarProxy(env, script.Id),
            contextObject: new ScriptContextObject(rig.WorkspaceId, rig.KeyValueStore),
            twitchProxy: null,
            requireDelegate: static _ => null,
            importScriptDelegate: static _ => Task.FromResult<object?>(null),
            timeProvider: rig.FakeTime);

        await isolate.ExecuteInitialLoadAsync(
            """
            function thenOk() { return { then(ok) { ok('v'); } }; }
            function thenErr() { return { then(_ok, err) { err('e'); } }; }
            """,
            TimeSpan.FromSeconds(5),
            ct);

        _ = (await isolate.TryInvokeLocalEntryAsync("thenOk", null, TimeSpan.FromSeconds(5), ct)).Result.Should().Be("v");

        Func<Task> thenErrAct = () => isolate.TryInvokeLocalEntryAsync("thenErr", null, TimeSpan.FromSeconds(5), ct);
        _ = await thenErrAct.Should().ThrowAsync<ScriptEngineException>().WithMessage("*e*");

        // Direct reflection calls cover Task<string>, Task.CompletedTask (Task<VoidTaskResult>), and non-generic Task branches.
        MethodInfo unwrap = typeof(ScriptIsolateInstance).GetMethod("UnwrapPotentialPromiseOrTaskAsync", BindingFlags.NonPublic | BindingFlags.Static)!;
        _ = (await (Task<object?>)unwrap.Invoke(null, [Task.FromResult("str-val"), ct])!).Should().Be("str-val");
        _ = (await (Task<object?>)unwrap.Invoke(null, [Task.CompletedTask, ct])!).Should().NotBeNull();
        _ = (await (Task<object?>)unwrap.Invoke(null, [Task.Run(static () => { }, ct), ct])!).Should().BeNull();

        // TryInvokeLocalEntryAsync blank name and invalid identifier.
        _ = (await isolate.TryInvokeLocalEntryAsync("   ", null, TimeSpan.FromSeconds(5), ct)).Found.Should().BeFalse();
        _ = (await isolate.TryInvokeLocalEntryAsync("123-bad!", null, TimeSpan.FromSeconds(5), ct)).Found.Should().BeFalse();

        // ToScriptValue null and primitive pass-through.
        _ = isolate.ToScriptValue(null).Should().Be(Undefined.Value);
        _ = isolate.ToScriptValue("hello").Should().Be("hello");
        _ = isolate.ToScriptValue(42).Should().Be(42);
        _ = isolate.ToScriptValue(true).Should().Be(true);

        // External cancellation guard before completion.
        using CancellationTokenSource canceledCts = new();
        await canceledCts.CancelAsync();
        Func<Task> canceledAct = () => isolate.TryInvokeLocalEntryAsync("thenOk", null, TimeSpan.FromSeconds(5), canceledCts.Token);
        _ = await canceledAct.Should().ThrowAsync<OperationCanceledException>();

        // Disposed isolate guard.
        isolate.Dispose();
        Func<Task> disposedAct = () => isolate.TryInvokeLocalEntryAsync("thenOk", null, TimeSpan.FromSeconds(5), ct);
        _ = await disposedAct.Should().ThrowAsync<OperationCanceledException>();
    }

    #endregion

    /// <summary>
    /// Simple CLR payload used to verify cross-isolate object marshaling.
    /// </summary>
    /// <param name="tag">String tag property.</param>
    /// <param name="count">Numeric count property.</param>
    private sealed class SampleClrPayload(string tag, int count)
    {
        /// <summary>Gets the payload tag.</summary>
        [JsonPropertyName("tag")]
        public string Tag { get; } = tag;

        /// <summary>Gets the payload count.</summary>
        [JsonPropertyName("count")]
        public int Count { get; } = count;
    }

    /// <summary>
    /// Decorating <see cref="IServiceScopeFactory"/> that invokes a callback whenever a created scope is disposed.
    /// </summary>
    /// <param name="inner">The underlying scope factory.</param>
    /// <param name="onDisposed">Callback invoked when a scope is disposed.</param>
    private sealed class TrackingScopeFactory(IServiceScopeFactory inner, Action onDisposed) : IServiceScopeFactory
    {
        /// <inheritdoc/>
        public IServiceScope CreateScope() => new TrackingScope(inner.CreateScope(), onDisposed);

        /// <summary>
        /// Scope wrapper notifying <paramref name="onDisposed"/> on synchronous or asynchronous disposal.
        /// </summary>
        /// <param name="innerScope">The wrapped scope.</param>
        /// <param name="onDisposed">Callback invoked once on disposal.</param>
        private sealed class TrackingScope(IServiceScope innerScope, Action onDisposed) : IServiceScope, IAsyncDisposable
        {
            /// <summary>Disposal guard.</summary>
            private int _disposed;

            /// <inheritdoc/>
            public IServiceProvider ServiceProvider => innerScope.ServiceProvider;

            /// <inheritdoc/>
            public void Dispose()
            {
                if (Interlocked.Exchange(ref this._disposed, 1) == 0)
                {
                    innerScope.Dispose();
                    onDisposed();
                }
            }

            /// <inheritdoc/>
            public async ValueTask DisposeAsync()
            {
                if (Interlocked.Exchange(ref this._disposed, 1) == 0)
                {
                    if (innerScope is IAsyncDisposable asyncDisposable)
                    {
                        await asyncDisposable.DisposeAsync().ConfigureAwait(false);
                    }
                    else
                    {
                        innerScope.Dispose();
                    }

                    onDisposed();
                }
            }
        }
    }

    /// <summary>
    /// Fake <see cref="ITwitchSessionLeaseProvider"/> that returns no active lease.
    /// </summary>
    private sealed class NullTwitchSessionLeaseProvider : ITwitchSessionLeaseProvider
    {
        /// <inheritdoc/>
        public ValueTask<ITwitchSessionLease?> AcquireSessionAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<ITwitchSessionLease?>(null);
    }

    /// <summary>
    /// Recording fake <see cref="ISafeExternalHttpClient"/>.
    /// </summary>
    private sealed class RecordingSafeHttpClient : ISafeExternalHttpClient
    {
        /// <summary>Gets the last captured request.</summary>
        public SafeExternalHttpRequest? LastRequest { get; private set; }

        /// <inheritdoc/>
        public ValueTask<SafeExternalHttpResponse> SendAsync(SafeExternalHttpRequest request, CancellationToken cancellationToken = default)
        {
            this.LastRequest = request;
            return ValueTask.FromResult(new SafeExternalHttpResponse(200, "ok", new Dictionary<string, IReadOnlyList<string>>(), new Uri(request.Url)));
        }
    }

    /// <summary>
    /// Recording fake <see cref="IYouTubeScriptVideoProvider"/>.
    /// </summary>
    private sealed class RecordingYouTubeProvider : IYouTubeScriptVideoProvider
    {
        /// <summary>Gets the last captured request.</summary>
        public YouTubeScriptLatestVideosRequest? LastRequest { get; private set; }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<YouTubeScriptVideoItem>> GetLatestVideosAsync(Guid workspaceId, YouTubeScriptLatestVideosRequest request, CancellationToken cancellationToken = default)
        {
            this.LastRequest = request;
            return ValueTask.FromResult<IReadOnlyList<YouTubeScriptVideoItem>>([]);
        }
    }

    /// <summary>
    /// Static helper record used to exercise <see cref="BoundApiTypeProxy"/> binding and conversion paths.
    /// </summary>
    [SuppressMessage("Style", "IDE0060:Remove unused parameter", Justification = "BoundApiTypeProxy requires TwitchSession as parameter 0.")]
    private static class FakeStaticApi
    {
        /// <summary>Method lacking a leading <see cref="TwitchSession"/> parameter.</summary>
        public static string NoSession(string x) => x;

        /// <summary>Method that throws to verify <see cref="System.Reflection.TargetInvocationException"/> unwrapping.</summary>
        public static string ThrowBoom(TwitchSession session) => throw new InvalidOperationException("boom");

        /// <summary>Method exercising primitive conversions.</summary>
        public static string EchoPrimitives(TwitchSession session, string s, int i, long l, float f, double d, bool b) =>
            $"{s}|{i}|{l}|{f}|{d}|{b}";

        /// <summary>Method exercising nullable and non-nullable null checks.</summary>
        public static string EchoNullable(TwitchSession session, string? s, int i, int? ni) =>
            $"{s ?? "<null>"}|{i}|{ni?.ToString(CultureInfo.InvariantCulture) ?? "<null>"}";

        /// <summary>Method exercising enum conversion.</summary>
        public static DayOfWeek EchoEnum(TwitchSession session, DayOfWeek day) => day;

        /// <summary>Method exercising string sequence conversion.</summary>
        public static string EchoStrings(TwitchSession session, IEnumerable<string> items) => string.Join(',', items);

        /// <summary>Method exercising unsupported target type fallback.</summary>
        public static Uri EchoUri(TwitchSession session, Uri uri) => uri;

        /// <summary>Method exercising optional default value fallback.</summary>
        public static string EchoOptional(TwitchSession session, string? text = "def") => text ?? "<null>";
    }

    /// <summary>
    /// Minimal <see cref="InvokeMemberBinder"/> for testing <see cref="BoundApiTypeProxy.TryInvokeMember"/>.
    /// </summary>
    private sealed class TestInvokeMemberBinder(string name) : InvokeMemberBinder(name, ignoreCase: false, new CallInfo(0))
    {
        /// <inheritdoc/>
        public override DynamicMetaObject FallbackInvokeMember(DynamicMetaObject target, DynamicMetaObject[] args, DynamicMetaObject? errorSuggestion) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public override DynamicMetaObject FallbackInvoke(DynamicMetaObject target, DynamicMetaObject[] args, DynamicMetaObject? errorSuggestion) =>
            throw new NotSupportedException();
    }

    /// <summary>
    /// Minimal <see cref="GetMemberBinder"/> for testing <see cref="BoundNamespaceProxy.TryGetMember"/>.
    /// </summary>
    private sealed class TestGetMemberBinder(string name) : GetMemberBinder(name, ignoreCase: false)
    {
        /// <inheritdoc/>
        public override DynamicMetaObject FallbackGetMember(DynamicMetaObject target, DynamicMetaObject? errorSuggestion) =>
            throw new NotSupportedException();
    }

    /// <summary>
    /// Minimal <see cref="InvokeBinder"/> for testing <see cref="DollarExportCallable.TryInvoke"/>.
    /// </summary>
    private sealed class TestInvokeBinder() : InvokeBinder(new CallInfo(0))
    {
        /// <inheritdoc/>
        public override DynamicMetaObject FallbackInvoke(DynamicMetaObject target, DynamicMetaObject[] args, DynamicMetaObject? errorSuggestion) =>
            throw new NotSupportedException();
    }

    /// <summary>
    /// Simple in-memory <see cref="ILogger"/> capturing formatted log messages.
    /// </summary>
    private sealed class ListLogger : ILogger
    {
        /// <summary>Gets captured log messages.</summary>
        public List<string> Messages { get; } = [];

        /// <inheritdoc/>
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        /// <inheritdoc/>
        public bool IsEnabled(LogLevel logLevel) => true;

        /// <inheritdoc/>
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            this.Messages.Add(formatter(state, exception));
    }

    /// <summary>
    /// Simple typed in-memory <see cref="ILogger{TCategoryName}"/> capturing formatted log messages.
    /// </summary>
    private sealed class ListLogger<T> : ILogger<T>
    {
        /// <summary>Gets captured log messages.</summary>
        public ConcurrentQueue<string> Messages { get; } = new();

        /// <inheritdoc/>
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        /// <inheritdoc/>
        public bool IsEnabled(LogLevel logLevel) => true;

        /// <inheritdoc/>
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            this.Messages.Enqueue(formatter(state, exception));
    }

    /// <summary>
    /// <see cref="FakeTimeProvider"/> subclass that signals once the expected number of periodic timers have been registered.
    /// </summary>
    /// <param name="startDateTime">Initial UTC timestamp for the fake clock.</param>
    /// <param name="expectedTimerCount">Number of timer registrations required before <see cref="TimersCreatedTcs"/> completes.</param>
    private sealed class TimerTrackingFakeTimeProvider(DateTimeOffset startDateTime, int expectedTimerCount) : FakeTimeProvider(startDateTime)
    {
        /// <summary>Number of timers registered so far.</summary>
        private int _createdTimerCount;

        /// <summary>Gets a completion source signaled after the expected number of timers are created.</summary>
        public TaskCompletionSource TimersCreatedTcs { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <inheritdoc/>
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            ITimer timer = base.CreateTimer(callback, state, dueTime, period);
            if (Interlocked.Increment(ref this._createdTimerCount) >= expectedTimerCount)
            {
                _ = this.TimersCreatedTcs.TrySetResult();
            }

            return timer;
        }
    }

    /// <summary>
    /// Synchronous fake <see cref="IEventBus"/> for deterministic bridge error and cancellation tests.
    /// </summary>
    private sealed class FakeEventBus : IEventBus
    {
        /// <summary>Registered handlers by event type.</summary>
        private readonly Dictionary<Type, List<Delegate>> _handlers = [];

        /// <summary>Gets total active subscriber count.</summary>
        public int SubscriberCount => this._handlers.Values.Sum(static l => l.Count);

        /// <inheritdoc/>
        public IDisposable Subscribe<TEvent>(Func<TEvent, CancellationToken, ValueTask> handler) where TEvent : class
        {
            if (!this._handlers.TryGetValue(typeof(TEvent), out List<Delegate>? list))
            {
                list = [];
                this._handlers[typeof(TEvent)] = list;
            }

            list.Add(handler);
            return new Subscription(() => list.Remove(handler));
        }

        /// <inheritdoc/>
        public async ValueTask PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken = default) where TEvent : class
        {
            if (!this._handlers.TryGetValue(typeof(TEvent), out List<Delegate>? list))
            {
                return;
            }

            foreach (Func<TEvent, CancellationToken, ValueTask> handler in list.ToArray().Cast<Func<TEvent, CancellationToken, ValueTask>>())
            {
                await handler(@event, cancellationToken);
            }
        }

        /// <summary>Subscription removal token.</summary>
        private sealed class Subscription(Action onDispose) : IDisposable
        {
            /// <inheritdoc/>
            public void Dispose() => onDispose();
        }
    }

    /// <summary>
    /// Fake <see cref="IRunJsActionExecutor"/> that throws a configured exception when dispatching events.
    /// </summary>
    private sealed class ThrowingScriptExecutor : IRunJsActionExecutor
    {
        /// <summary>Gets or sets the exception thrown on dispatch.</summary>
        public Exception? ExceptionToThrow { get; set; }

        /// <summary>Gets the count of dispatch calls.</summary>
        public int DispatchCount { get; private set; }

        /// <inheritdoc/>
        public ValueTask<ScriptExecutionResult> ExecuteScriptAsync(ScriptExecutionRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new ScriptExecutionResult(false));

        /// <inheritdoc/>
        public ValueTask<int> DispatchEventAsync(ScriptEventDispatchRequest request, CancellationToken cancellationToken = default)
        {
            this.DispatchCount++;
            return this.ExceptionToThrow is not null
                ? throw this.ExceptionToThrow
                : ValueTask.FromResult(0);
        }

        /// <inheritdoc/>
        public ValueTask<ScriptExecutionResult> DispatchCommandAsync(ICommandInvocation invocation, WorkspaceScript script, ScriptCommandRegistration registration, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    /// <summary>
    /// Minimal fake <see cref="ICommandInvocation"/>.
    /// </summary>
    private sealed class FakeCommand(Guid workspaceId) : ICommandInvocation
    {
        /// <inheritdoc/>
        public string Prefix => "!";

        /// <inheritdoc/>
        public string Trigger => "hello";

        /// <inheritdoc/>
        public IReadOnlyList<string> Arguments => [];

        /// <inheritdoc/>
        public string RawArguments => string.Empty;

        /// <inheritdoc/>
        public Guid WorkspaceId => workspaceId;

        /// <inheritdoc/>
        public string PlatformId => "twitch";

        /// <inheritdoc/>
        public string MessageId => "m1";

        /// <inheritdoc/>
        public IChatUser Sender { get; } = new FakeUser();

        /// <inheritdoc/>
        public string RawText => "!hello";

        /// <inheritdoc/>
        public DateTimeOffset ReceivedAtUtc => DateTimeOffset.UnixEpoch;
    }

    /// <summary>
    /// Minimal fake <see cref="IChatUser"/>.
    /// </summary>
    private sealed class FakeUser : IChatUser
    {
        /// <inheritdoc/>
        public string PlatformId => "twitch";

        /// <inheritdoc/>
        public string PlatformUserId => "u1";

        /// <inheritdoc/>
        public string Username => "viewer";

        /// <inheritdoc/>
        public string DisplayName => "Viewer";

        /// <inheritdoc/>
        public PlatformUserDesignations Designations => PlatformUserDesignations.None;
    }

    /// <summary>
    /// Minimal fake <see cref="IWorkspaceStore"/> returning one workspace and platform attachment.
    /// </summary>
    private sealed class FakeWorkspaceStore(Guid workspaceId, string primaryPlatformId, string channelId) : IWorkspaceStore
    {
        /// <inheritdoc/>
        public ValueTask<Workspace?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(id == workspaceId ? new Workspace { Id = workspaceId, PrimaryPlatformId = primaryPlatformId } : null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Workspace>> GetByOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Workspace>>([]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Workspace>> GetAllAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Workspace>>([]);

        /// <inheritdoc/>
        public ValueTask<Workspace> CreateWorkspaceAsync(Workspace workspace, WorkspacePlatform? primaryPlatform = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(workspace);

        /// <inheritdoc/>
        public ValueTask<Workspace> UpdateWorkspaceAsync(Workspace workspace, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(workspace);

        /// <inheritdoc/>
        public ValueTask<bool> DeleteWorkspaceAsync(Guid id, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspacePlatform>> GetPlatformsAsync(Guid id, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspacePlatform>>([]);

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform?> GetPlatformAsync(Guid id, string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspacePlatform?>(id == workspaceId ? new WorkspacePlatform { WorkspaceId = workspaceId, PlatformId = platformId, PlatformChannelId = channelId } : null);

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform> UpsertPlatformAsync(WorkspacePlatform platform, string? plaintextCustomClientSecret = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(platform);

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform> SetCustomOAuthAppAsync(Guid id, string platformId, string? clientId, string? clientSecret, Uri? redirectUri = null, bool clearClientSecret = false, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new WorkspacePlatform { WorkspaceId = id, PlatformId = platformId });

        /// <inheritdoc/>
        public ValueTask<PlatformOAuthAppCredentials?> GetCustomOAuthAppAsync(Guid id, string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<PlatformOAuthAppCredentials?>(null);

        /// <inheritdoc/>
        public ValueTask<bool> RemovePlatformAsync(Guid id, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
    }

    /// <summary>
    /// Fake <see cref="IWorkspaceScriptStore"/> that throws during permanent script preload to verify error logging.
    /// </summary>
    private sealed class ThrowingPermanentScriptStore : IWorkspaceScriptStore
    {
        /// <summary>Gets signaled once preload queries permanent scripts.</summary>
        public TaskCompletionSource HitTcs { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceScript>> GetScriptsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceScript>>([]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceScript>> GetPermanentlyLoadedScriptsAsync(CancellationToken cancellationToken = default)
        {
            _ = this.HitTcs.TrySetResult();
            throw new InvalidOperationException("preload-boom");
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceScript?> GetByIdAsync(Guid workspaceId, Guid scriptId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceScript?>(null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceScript?> GetByPathAsync(Guid workspaceId, string path, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceScript?>(null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceScript> UpsertAsync(WorkspaceScript script, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(script);

        /// <inheritdoc/>
        public ValueTask<bool> DeleteAsync(Guid workspaceId, Guid scriptId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }
}
