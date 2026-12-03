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
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Core;
using StreamActions.Core.Events;
using StreamActions.Core.Scripting;
using StreamActions.Scripting.Runtime;
using System.Collections.Concurrent;
using Xunit;

namespace StreamActions.Scripting.Tests;

/// <summary>
/// Unit tests for <see cref="ClearScriptEventBusBridgeHostedService"/> and Scripting DI registration.
/// </summary>
public sealed class ClearScriptEventBusBridgeTests
{
    #region StartAsync

    [Fact]
    [Trait("Member", "StartAsync")]
    public async Task StartAsync_ForwardsStreamLifecycleTransitionsToTrigger30MinuteGraceUnloading()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using ScriptingTestRig rig = new();
        rig.GrantClearScriptFeature(rig.WorkspaceId);
        rig.StreamStatusProvider.SetPlatformStatus(rig.WorkspaceId, "twitch", isLive: true);

        WorkspaceScript sessionScript = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "scripts/session_bridge.js",
            Code = """
                $.on("follow", async function(evt) {
                    await context.kv.set("events", "last", "follower", evt.actorDisplayName);
                });
                $.on("streamOnline", function(evt) { $.onlineSeen = true; });
                $.on("streamOffline", function(evt) { $.offlineSeen = true; });
                """,
        }, ct);

        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        using ClearScriptRuntimeService runtime = rig.CreateRuntimeService();
        using ClearScriptEventBusBridgeHostedService bridge = new(eventBus, runtime);

        await bridge.StartAsync(ct);
        try
        {
            // Load the StreamSession script via an initial DispatchEventAsync targeting it.
            _ = await runtime.DispatchEventAsync(
                new ScriptEventDispatchRequest(
                    rig.WorkspaceId,
                    "follow",
                    new Dictionary<string, object?> { ["actorDisplayName"] = "Init" },
                    TargetScriptId: sessionScript.Id),
                ct);

            _ = rig.ExecutionTracker.GetLoadedScripts(rig.WorkspaceId).Should().ContainSingle(s => s.ScriptId == sessionScript.Id);

            // Publish streamOnline via EventBus -> forwarded as "streamOnline".
            await eventBus.PublishAsync(
                new StreamLifecycleChangedEvent(rig.WorkspaceId, "twitch", PlatformEventOrigin.Primary, "ch-1", IsOnline: true),
                ct);

            // Transition stream offline in status provider and publish StreamLifecycleChangedEvent(IsOnline: false)
            // so ClearScriptRuntimeService records the offline transition timestamp via "streamOffline".
            rig.StreamStatusProvider.SetPlatformStatus(rig.WorkspaceId, "twitch", isLive: false);
            await eventBus.PublishAsync(
                new StreamLifecycleChangedEvent(rig.WorkspaceId, "twitch", PlatformEventOrigin.Primary, "ch-1", IsOnline: false),
                ct);

            // Wait until the bridge has forwarded streamOffline and recorded the post-stream grace state.
            await WaitUntilAsync(async () =>
            {
                rig.FakeTime.Advance(TimeSpan.FromMinutes(31));
                int unloaded = await runtime.EvaluateLifecycleSweepAsync(ct);
                return unloaded == 1;
            }, ct);

            _ = rig.ExecutionTracker.GetLoadedScripts(rig.WorkspaceId).Should().BeEmpty();
        }
        finally
        {
            await bridge.StopAsync(ct);
        }
    }

    [Theory]
    [Trait("Member", "StartAsync")]
    [InlineData("follow", "follow")]
    [InlineData("subscribe", "subscribe")]
    [InlineData("resub", "resub")]
    [InlineData("gift_sub", "giftSub")]
    [InlineData("cheer", "cheer")]
    [InlineData("tip", "tip")]
    [InlineData("raid", "raid")]
    [InlineData("redemption", "redemption")]
    [InlineData("core.chat.first_message", "firstChatOfStream")]
    [InlineData("core.chat.return_from_lurk", "viewerReturnFromLurk")]
    [InlineData("channel.update", "channelUpdate")]
    public async Task StartAsync_ForwardsMappedNormalizedPlatformEventsToRuntime(string rawEventType, string expectedJsEventName)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        RecordingScriptExecutor executor = new();
        using ClearScriptEventBusBridgeHostedService bridge = new(eventBus, executor);

        await bridge.StartAsync(ct);
        try
        {
            await eventBus.PublishAsync(
                new NormalizedPlatformEvent(
                    Guid.CreateVersion7(),
                    "twitch",
                    PlatformEventOrigin.Primary,
                    "ch-1",
                    "streamer",
                    $"msg-{rawEventType}",
                    rawEventType,
                    ActorUserId: "u-1",
                    ActorLogin: "alice",
                    ActorDisplayName: "Alice"),
                ct);

            ScriptEventDispatchRequest dispatched = await executor.NextEventTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            _ = dispatched.EventName.Should().Be(expectedJsEventName);
            _ = dispatched.Payload["actorDisplayName"].Should().Be("Alice");
        }
        finally
        {
            await bridge.StopAsync(ct);
        }
    }

    #endregion

    #region AddStreamActionsScripting

    [Fact]
    [Trait("Member", "AddStreamActionsScripting")]
    public void AddStreamActionsScripting_RegistersClearScriptEventBusBridgeHostedService()
    {
        ServiceCollection services = new();
        _ = services.AddLogging();
        _ = services.AddSingleton<IWorkspaceScriptStore, ScriptingTestRig.InMemoryWorkspaceScriptStore>();
        _ = services.AddSingleton<IWorkspaceKeyValueStore, ScriptingTestRig.InMemoryKeyValueStore>();
        IConfiguration configuration = new ConfigurationBuilder().Build();
        _ = services.AddStreamActionsCore(configuration);
        _ = services.AddStreamActionsScripting();

        using ServiceProvider provider = services.BuildServiceProvider();

        _ = provider.GetServices<IHostedService>().OfType<ClearScriptEventBusBridgeHostedService>().Should().ContainSingle();
    }

    #endregion

    private static async Task WaitUntilAsync(Func<Task<bool>> predicate, CancellationToken cancellationToken)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            if (await predicate().ConfigureAwait(false))
            {
                return;
            }

            await Task.Delay(25, cancellationToken).ConfigureAwait(false);
        }

        _ = (await predicate().ConfigureAwait(false)).Should().BeTrue();
    }

    private sealed class RecordingScriptExecutor : IRunJsActionExecutor
    {
        public ConcurrentQueue<ScriptEventDispatchRequest> Events { get; } = new();
        public TaskCompletionSource<ScriptEventDispatchRequest> NextEventTcs { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ValueTask<ScriptExecutionResult> ExecuteScriptAsync(ScriptExecutionRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new ScriptExecutionResult(true));

        public ValueTask<int> DispatchEventAsync(ScriptEventDispatchRequest request, CancellationToken cancellationToken = default)
        {
            this.Events.Enqueue(request);
            _ = this.NextEventTcs.TrySetResult(request);
            return ValueTask.FromResult(1);
        }

        public ValueTask<ScriptExecutionResult> DispatchCommandAsync(ICommandInvocation invocation, WorkspaceScript script, ScriptCommandRegistration registration, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new ScriptExecutionResult(true));
    }
}
