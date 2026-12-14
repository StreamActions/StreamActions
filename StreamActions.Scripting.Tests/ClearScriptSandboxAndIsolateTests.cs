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
using StreamActions.Core.Actions;
using StreamActions.Core.Scripting;
using StreamActions.Scripting.Runtime;
using Xunit;

namespace StreamActions.Scripting.Tests;

public sealed class ClearScriptSandboxAndIsolateTests
{
    #region OptionAIsolationAndRequire

    [Fact]
    [Trait("Member", "ExecuteScriptAsync")]
    public async Task ExecuteScriptAsync_IsolatesTopLevelVariablesWhileSharingDollarExportsViaRequire()
    {
        using ScriptingTestRig rig = new();
        rig.GrantClearScriptFeature(rig.WorkspaceId);

        _ = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "lib/helpers.js",
            Code = """
                const secretInternal = "only-in-lib";
                let loadCount = (typeof $.libLoadCount === "number" ? $.libLoadCount : 0) + 1;
                $.libLoadCount = loadCount;
                $.addNumbers = function(a, b) {
                    return Number(a) + Number(b);
                };
                """,
        }, TestContext.Current.CancellationToken);

        WorkspaceScript scriptA = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "scripts/a.js",
            Code = """
                require("lib/helpers.js");
                require("lib/helpers.js"); // second require is a no-op
                const localSecret = "alpha-only";
                function run() {
                    const leaksLib = (typeof secretInternal !== "undefined");
                    return `${$.addNumbers(4, 5)}:${$.libLoadCount}:${leaksLib}`;
                }
                """,
        }, TestContext.Current.CancellationToken);

        WorkspaceScript scriptB = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "scripts/b.js",
            Code = """
                require("lib/helpers.js");
                function run() {
                    return typeof localSecret;
                }
                """,
        }, TestContext.Current.CancellationToken);

        using ClearScriptRuntimeService runtime = rig.CreateRuntimeService();

        ScriptExecutionResult resA = await runtime.ExecuteScriptAsync(new ScriptExecutionRequest
        {
            WorkspaceId = rig.WorkspaceId,
            ScriptId = scriptA.Id,
            EntryFunction = "run",
        }, TestContext.Current.CancellationToken);

        ScriptExecutionResult resB = await runtime.ExecuteScriptAsync(new ScriptExecutionRequest
        {
            WorkspaceId = rig.WorkspaceId,
            ScriptId = scriptB.Id,
            EntryFunction = "run",
        }, TestContext.Current.CancellationToken);

        _ = resA.Succeeded.Should().BeTrue(resA.ErrorMessage);
        _ = resA.ReturnValue.Should().Be("9:1:false");
        _ = resB.Succeeded.Should().BeTrue(resB.ErrorMessage);
        _ = resB.ReturnValue.Should().Be("undefined");
    }

    #endregion

    #region SecurityAndResourceBoundaries

    [Fact]
    [Trait("Member", "ExecuteScriptAsync")]
    public async Task ExecuteScriptAsync_WhenInfiniteLoopRuns_AbortsWithinCpuTimeout()
    {
        using ScriptingTestRig rig = new();
        rig.GrantClearScriptFeature(rig.WorkspaceId);
        rig.InstanceSettingsService.Current.ClearScriptExecutionTimeoutSeconds = 1;

        WorkspaceScript infinite = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "scripts/infinite.js",
            Code = "while (true) {}",
        }, TestContext.Current.CancellationToken);

        using ClearScriptRuntimeService runtime = rig.CreateRuntimeService();

        ScriptExecutionResult result = await runtime.ExecuteScriptAsync(new ScriptExecutionRequest
        {
            WorkspaceId = rig.WorkspaceId,
            ScriptId = infinite.Id,
        }, TestContext.Current.CancellationToken);

        _ = result.Succeeded.Should().BeFalse();
        _ = result.ErrorMessage.Should().Contain("CPU execution timeout");

        // Top-level timeout unloads the failed isolate, while WorkspaceRuntimeSummary preserves TotalTimeoutCount.
        _ = rig.ExecutionTracker.GetLoadedScripts(rig.WorkspaceId).Should().BeEmpty();
        WorkspaceRuntimeSummary summary = rig.ExecutionTracker.GetWorkspaceSummaries().Should().ContainSingle().Subject;
        _ = summary.TotalTimeoutCount.Should().Be(1);
    }

    [Fact]
    [Trait("Member", "ExecuteScriptAsync")]
    public async Task ExecuteScriptAsync_WhenSpinWaitHitsCpuTimeout_ReportsHighCpuTimeoutTelemetryAndDecaysPastWindow()
    {
        using ScriptingTestRig rig = new();
        rig.GrantClearScriptFeature(rig.WorkspaceId, includePersistent: true);
        rig.InstanceSettingsService.Current.ClearScriptExecutionTimeoutSeconds = 1;

        WorkspaceScript spinScript = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "scripts/spin.js",
            IsPermanentlyLoaded = true,
            Code = """
                function spin() {
                    context.sendChat("spinning");
                    while (true) {}
                }
                """,
        }, TestContext.Current.CancellationToken);

        using ClearScriptRuntimeService runtime = rig.CreateRuntimeService();

        // Preload cleanly first so the isolate stays loaded when spin() hits cpuTimeout.
        ScriptExecutionResult preloadResult = await runtime.ExecuteScriptAsync(
            new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = spinScript.Id },
            TestContext.Current.CancellationToken);
        _ = preloadResult.Succeeded.Should().BeTrue(preloadResult.ErrorMessage);

        TaskCompletionSource spinStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<ScriptExecutionResult> spinTask = runtime.ExecuteScriptAsync(
            new ScriptExecutionRequest
            {
                WorkspaceId = rig.WorkspaceId,
                ScriptId = spinScript.Id,
                EntryFunction = "spin",
                SendChatAsync = (message, cancellationToken) =>
                {
                    _ = message;
                    _ = cancellationToken;
                    _ = spinStarted.TrySetResult();
                    return ValueTask.CompletedTask;
                },
            },
            TestContext.Current.CancellationToken).AsTask();

        await spinStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await Task.Delay(150, TestContext.Current.CancellationToken);

        LoadedScriptInstanceInfo duringSpin = rig.ExecutionTracker.GetLoadedScripts(rig.WorkspaceId).Should().ContainSingle().Subject;
        _ = duringSpin.RecentActiveCpuPercent.Should().BeGreaterThan(50.0);

        ScriptExecutionResult spinResult = await spinTask;
        _ = spinResult.Succeeded.Should().BeFalse();
        _ = spinResult.ErrorMessage.Should().Contain("CPU execution timeout");

        LoadedScriptInstanceInfo afterTimeout = rig.ExecutionTracker.GetLoadedScripts(rig.WorkspaceId).Should().ContainSingle().Subject;
        _ = afterTimeout.RecentActiveCpuPercent.Should().BeGreaterThan(50.0);
        _ = afterTimeout.TimeoutCount.Should().Be(1);
        _ = afterTimeout.LastTimeoutAtUtc.Should().Be(rig.FakeTime.GetUtcNow());

        WorkspaceRuntimeSummary summaryAfterTimeout = rig.ExecutionTracker.GetWorkspaceSummaries().Should().ContainSingle().Subject;
        _ = summaryAfterTimeout.AggregateActiveCpuPercent.Should().BeGreaterThan(50.0);
        _ = summaryAfterTimeout.TotalTimeoutCount.Should().Be(1);

        // Advancing FakeTimeProvider past the 15s rolling window decays active CPU back to 0% while retaining TimeoutCount.
        rig.FakeTime.Advance(TimeSpan.FromSeconds(16));

        LoadedScriptInstanceInfo afterDecay = rig.ExecutionTracker.GetLoadedScripts(rig.WorkspaceId).Should().ContainSingle().Subject;
        _ = afterDecay.RecentActiveCpuPercent.Should().Be(0.0);
        _ = afterDecay.TimeoutCount.Should().Be(1);

        WorkspaceRuntimeSummary summaryAfterDecay = rig.ExecutionTracker.GetWorkspaceSummaries().Should().ContainSingle().Subject;
        _ = summaryAfterDecay.AggregateActiveCpuPercent.Should().Be(0.0);
        _ = summaryAfterDecay.TotalTimeoutCount.Should().Be(1);
    }

    [Fact]
    [Trait("Member", "ExecuteScriptAsync")]
    public async Task ExecuteScriptAsync_WhenAwaitingAsyncHostCall_ReportsNearZeroActiveSliceCpuPercent()
    {
        using ScriptingTestRig rig = new();
        rig.GrantClearScriptFeature(rig.WorkspaceId, includePersistent: true);
        rig.InstanceSettingsService.Current.ClearScriptExecutionTimeoutSeconds = 10;

        WorkspaceScript asyncScript = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "scripts/async_wait.js",
            IsPermanentlyLoaded = true,
            Code = """
                async function waitForHost() {
                    await context.sendChat("waiting");
                    return "completed";
                }
                """,
        }, TestContext.Current.CancellationToken);

        using ClearScriptRuntimeService runtime = rig.CreateRuntimeService();

        ScriptExecutionResult preload = await runtime.ExecuteScriptAsync(
            new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = asyncScript.Id },
            TestContext.Current.CancellationToken);
        _ = preload.Succeeded.Should().BeTrue(preload.ErrorMessage);

        // Advance FakeTimeProvider by 2s so the brief initial load slice sits in a 2s window before async wait starts.
        rig.FakeTime.Advance(TimeSpan.FromSeconds(2));

        TaskCompletionSource enteredAsyncWait = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource releaseAsyncWait = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<ScriptExecutionResult> asyncTask = runtime.ExecuteScriptAsync(
            new ScriptExecutionRequest
            {
                WorkspaceId = rig.WorkspaceId,
                ScriptId = asyncScript.Id,
                EntryFunction = "waitForHost",
                SendChatAsync = async (message, ct) =>
                {
                    _ = message;
                    _ = enteredAsyncWait.TrySetResult();
                    using CancellationTokenRegistration reg = ct.Register(() => _ = releaseAsyncWait.TrySetCanceled(ct));
                    await releaseAsyncWait.Task.WaitAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
                },
            },
            TestContext.Current.CancellationToken).AsTask();

        await enteredAsyncWait.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await Task.Delay(150, TestContext.Current.CancellationToken);

        LoadedScriptInstanceInfo whileWaiting = rig.ExecutionTracker.GetLoadedScripts(rig.WorkspaceId).Should().ContainSingle().Subject;
        _ = whileWaiting.RecentActiveCpuPercent.Should().BeLessThan(15.0);
        _ = whileWaiting.TimeoutCount.Should().Be(0);

        WorkspaceRuntimeSummary summaryWhileWaiting = rig.ExecutionTracker.GetWorkspaceSummaries().Should().ContainSingle().Subject;
        _ = summaryWhileWaiting.AggregateActiveCpuPercent.Should().BeLessThan(15.0);

        _ = releaseAsyncWait.TrySetResult();
        ScriptExecutionResult finalResult = await asyncTask;
        _ = finalResult.Succeeded.Should().BeTrue(finalResult.ErrorMessage);
        _ = finalResult.ReturnValue.Should().Be("completed");
    }

    [Fact]
    [Trait("Member", "ExecuteScriptAsync")]
    public async Task ExecuteScriptAsync_IsolatesContextKvByWorkspaceAndRespectsHostAndPermissionGates()
    {
        using ScriptingTestRig rig = new();
        Guid workspaceB = Guid.CreateVersion7();
        rig.PermissionStore.SeedWorkspace(new Core.Entities.Workspaces.Workspace
        {
            Id = workspaceB,
            OwnerUserId = rig.OwnerUserId,
            Name = "Workspace B",
            Slug = "ws-b",
            PrimaryPlatformId = "twitch",
        });

        rig.GrantClearScriptFeature(rig.WorkspaceId);
        rig.GrantClearScriptFeature(workspaceB);

        WorkspaceScript scriptA = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "scripts/kv.js",
            Code = """
                async function run() {
                    await context.kv.set("t", "s", "k", "secret-A");
                    return await context.kv.getString("t", "s", "k", "none");
                }
                """,
        }, TestContext.Current.CancellationToken);

        WorkspaceScript scriptB = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = workspaceB,
            Path = "scripts/kv.js",
            Code = """
                async function run() {
                    return await context.kv.getString("t", "s", "k", "none");
                }
                """,
        }, TestContext.Current.CancellationToken);

        using ClearScriptRuntimeService runtime = rig.CreateRuntimeService();

        ScriptExecutionResult resA = await runtime.ExecuteScriptAsync(
            new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = scriptA.Id, EntryFunction = "run" },
            TestContext.Current.CancellationToken);

        ScriptExecutionResult resB = await runtime.ExecuteScriptAsync(
            new ScriptExecutionRequest { WorkspaceId = workspaceB, ScriptId = scriptB.Id, EntryFunction = "run" },
            TestContext.Current.CancellationToken);

        _ = resA.ReturnValue.Should().Be("secret-A");
        _ = resB.ReturnValue.Should().Be("none");

        // Host disable switch Security:DisableClearScript blocks execution immediately.
        rig.BootstrapOptions.Security.DisableClearScript = true;
        ScriptExecutionResult disabledResult = await runtime.ExecuteScriptAsync(
            new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = scriptA.Id, EntryFunction = "run" },
            TestContext.Current.CancellationToken);

        _ = disabledResult.Succeeded.Should().BeFalse();
        _ = disabledResult.ErrorMessage.Should().Contain("DisableClearScript");
    }

    [Fact]
    [Trait("Member", "ExecuteScriptAsync")]
    public async Task ExecuteScriptAsync_WhenMemoryExceedsTierOneMaxRamQuota_RejectsAllocation()
    {
        using ScriptingTestRig rig = new();
        // Set tight 128 KB Tier 1 RAM quota so loading/allocating exceeds MaxClearScriptTotalRamBytes.
        rig.GrantClearScriptFeature(rig.WorkspaceId, ramQuotaBytes: 128L * 1024L);

        WorkspaceScript hog = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "scripts/hog.js",
            Code = "const big = new Array(500000).fill('x');",
        }, TestContext.Current.CancellationToken);

        using ClearScriptRuntimeService runtime = rig.CreateRuntimeService();

        ScriptExecutionResult result = await runtime.ExecuteScriptAsync(
            new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = hog.Id },
            TestContext.Current.CancellationToken);

        _ = result.Succeeded.Should().BeFalse();
        _ = result.ErrorMessage.Should().Contain("MaxClearScriptTotalRamBytes");
    }

    [Fact]
    [Trait("Member", "ExecuteScriptAsync")]
    public async Task ExecuteScriptAsync_WhenRunawayRecursionOccurs_ThrowsCatchableStackExceptionWithoutCrashingHost()
    {
        using ScriptingTestRig rig = new();
        rig.GrantClearScriptFeature(rig.WorkspaceId);

        WorkspaceScript recursiveScript = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "scripts/recurse.js",
            Code = """
                function boom(n) {
                    return boom(n + 1) + 1;
                }
                function ok() {
                    return "healthy";
                }
                """,
        }, TestContext.Current.CancellationToken);

        using ClearScriptRuntimeService runtime = rig.CreateRuntimeService();

        ScriptExecutionResult failed = await runtime.ExecuteScriptAsync(
            new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = recursiveScript.Id, EntryFunction = "boom" },
            TestContext.Current.CancellationToken);

        _ = failed.Succeeded.Should().BeFalse();
        _ = failed.ErrorMessage.Should().NotBeNullOrWhiteSpace();

        ScriptExecutionResult healthy = await runtime.ExecuteScriptAsync(
            new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = recursiveScript.Id, EntryFunction = "ok" },
            TestContext.Current.CancellationToken);

        _ = healthy.Succeeded.Should().BeTrue(healthy.ErrorMessage);
        _ = healthy.ReturnValue.Should().Be("healthy");
    }

    [Fact]
    [Trait("Member", "DispatchEventAsync")]
    public async Task DispatchEventAsync_WhenOneIsolateHitsHeapQuota_UnloadsOnlyOffendingIsolateAndContinuesHealthySiblings()
    {
        using ScriptingTestRig rig = new();
        rig.GrantClearScriptFeature(
            rig.WorkspaceId,
            includePersistent: true,
            ramQuotaBytes: 8L * 1024L * 1024L,
            burstRamQuotaBytes: 1024L * 1024L);
        rig.InstanceSettingsService.Current.ClearScriptExecutionTimeoutSeconds = 15;

        WorkspaceScript offending = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "scripts/offending.js",
            IsPermanentlyLoaded = true,
            Code = """
                const retained = [];
                $.offendingExport = "still-here";
                $.on("boomEvent", function() {
                    while (retained.length < 256) {
                        retained.push(new Array(65536).fill("x"));
                    }
                    return retained.length;
                });
                """,
        }, TestContext.Current.CancellationToken);

        WorkspaceScript sibling = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "scripts/sibling.js",
            IsPermanentlyLoaded = true,
            Code = """
                $.on("boomEvent", async function(evt) {
                    await context.kv.set("events", "sibling", "marker", evt.tag);
                });
                function checkOffendingExport() {
                    return typeof $.offendingExport;
                }
                """,
        }, TestContext.Current.CancellationToken);

        using ClearScriptRuntimeService runtime = rig.CreateRuntimeService();

        // Preload offending first so its handler runs before sibling during DispatchEventAsync.
        ScriptExecutionResult preloadOffending = await runtime.ExecuteScriptAsync(
            new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = offending.Id },
            TestContext.Current.CancellationToken);
        _ = preloadOffending.Succeeded.Should().BeTrue(preloadOffending.ErrorMessage);

        ScriptExecutionResult preloadSibling = await runtime.ExecuteScriptAsync(
            new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = sibling.Id },
            TestContext.Current.CancellationToken);
        _ = preloadSibling.Succeeded.Should().BeTrue(preloadSibling.ErrorMessage);

        int invoked = await runtime.DispatchEventAsync(
            new ScriptEventDispatchRequest(
                rig.WorkspaceId,
                "boomEvent",
                new Dictionary<string, object?> { ["tag"] = "survived" }),
            TestContext.Current.CancellationToken);

        _ = invoked.Should().Be(1);
        string? siblingMarker = await rig.KeyValueStore.GetStringAsync(
            rig.WorkspaceId,
            "events",
            "sibling",
            "marker",
            null,
            TestContext.Current.CancellationToken);
        _ = siblingMarker.Should().Be("survived");

        _ = rig.ExecutionTracker.GetLoadedScripts(rig.WorkspaceId).Should().ContainSingle()
            .Which.ScriptId.Should().Be(sibling.Id);

        ScriptExecutionResult exportCheck = await runtime.ExecuteScriptAsync(
            new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = sibling.Id, EntryFunction = "checkOffendingExport" },
            TestContext.Current.CancellationToken);
        _ = exportCheck.Succeeded.Should().BeTrue(exportCheck.ErrorMessage);
        _ = exportCheck.ReturnValue.Should().Be("undefined");
    }

    /// <summary>
    /// Verifies that an event handler that retains heap above the workspace base quota and then hits the CPU execution timeout
    /// is audited and evicted immediately so subsequent healthy sibling handlers are not starved of heap headroom.
    /// </summary>
    [Fact]
    [Trait("Member", "DispatchEventAsync")]
    public async Task DispatchEventAsync_WhenOneIsolateAllocatesOverQuotaAndHitsCpuTimeout_AuditsOffenderAndContinuesHealthySibling()
    {
        using ScriptingTestRig rig = new();
        rig.GrantClearScriptFeature(
            rig.WorkspaceId,
            includePersistent: true,
            ramQuotaBytes: 4L * 1024L * 1024L,
            burstRamQuotaBytes: 1024L * 1024L);
        rig.InstanceSettingsService.Current.ClearScriptExecutionTimeoutSeconds = 1;

        WorkspaceScript offending = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "scripts/timeout_hog.js",
            IsPermanentlyLoaded = true,
            Code = """
                const retained = [];
                $.on("timeoutEvent", function() {
                    for (let i = 0; i < 10; i++) {
                        retained.push(new Array(100000).fill("t"));
                    }
                    while (true) {}
                });
                """,
        }, TestContext.Current.CancellationToken);

        WorkspaceScript sibling = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "scripts/healthy_sibling.js",
            IsPermanentlyLoaded = true,
            Code = """
                $.on("timeoutEvent", async function(evt) {
                    await context.kv.set("events", "sibling", "timeoutMarker", evt.tag);
                });
                """,
        }, TestContext.Current.CancellationToken);

        using ClearScriptRuntimeService runtime = rig.CreateRuntimeService();

        ScriptExecutionResult preloadOffending = await runtime.ExecuteScriptAsync(
            new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = offending.Id },
            TestContext.Current.CancellationToken);
        _ = preloadOffending.Succeeded.Should().BeTrue(preloadOffending.ErrorMessage);

        ScriptExecutionResult preloadSibling = await runtime.ExecuteScriptAsync(
            new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = sibling.Id },
            TestContext.Current.CancellationToken);
        _ = preloadSibling.Succeeded.Should().BeTrue(preloadSibling.ErrorMessage);

        int invoked = await runtime.DispatchEventAsync(
            new ScriptEventDispatchRequest(
                rig.WorkspaceId,
                "timeoutEvent",
                new Dictionary<string, object?> { ["tag"] = "isolated" }),
            TestContext.Current.CancellationToken);

        _ = invoked.Should().Be(1);
        string? siblingMarker = await rig.KeyValueStore.GetStringAsync(
            rig.WorkspaceId,
            "events",
            "sibling",
            "timeoutMarker",
            null,
            TestContext.Current.CancellationToken);
        _ = siblingMarker.Should().Be("isolated");

        _ = rig.ExecutionTracker.GetLoadedScripts(rig.WorkspaceId).Should().ContainSingle()
            .Which.ScriptId.Should().Be(sibling.Id);
    }

    [Fact]
    [Trait("Member", "InvokeCrossIsolateExport")]
    public async Task ExecuteScriptAsync_WhenCrossIsolateExportHitsHeapQuota_UnloadsOnlyLibraryIsolate()
    {
        using ScriptingTestRig rig = new();
        rig.GrantClearScriptFeature(
            rig.WorkspaceId,
            ramQuotaBytes: 8L * 1024L * 1024L,
            burstRamQuotaBytes: 1024L * 1024L);
        rig.InstanceSettingsService.Current.ClearScriptExecutionTimeoutSeconds = 15;

        WorkspaceScript badLib = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "lib/leaky.js",
            Code = """
                const retained = [];
                $.leakyOp = function() {
                    while (retained.length < 256) {
                        retained.push(new Array(65536).fill("z"));
                    }
                    return retained.length;
                };
                """,
        }, TestContext.Current.CancellationToken);

        WorkspaceScript caller = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "scripts/caller.js",
            Code = """
                require("lib/leaky.js");
                function callLeaky() {
                    try {
                        $.leakyOp();
                        return "unexpected";
                    } catch (e) {
                        return "caught:" + typeof $.leakyOp;
                    }
                }
                """,
        }, TestContext.Current.CancellationToken);

        using ClearScriptRuntimeService runtime = rig.CreateRuntimeService();

        ScriptExecutionResult result = await runtime.ExecuteScriptAsync(
            new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = caller.Id, EntryFunction = "callLeaky" },
            TestContext.Current.CancellationToken);

        _ = result.Succeeded.Should().BeTrue(result.ErrorMessage);
        _ = result.ReturnValue.Should().Be("caught:undefined");
        _ = rig.ExecutionTracker.GetLoadedScripts(rig.WorkspaceId).Should().ContainSingle()
            .Which.ScriptId.Should().Be(caller.Id);
        _ = badLib.Id.Should().NotBe(caller.Id);
    }

    /// <summary>
    /// Verifies that asynchronous cross-isolate exports resolve non-blockingly as Promises and that a library export
    /// retaining heap beyond the active ceiling is evicted by post-call audit without unloading the calling isolate.
    /// </summary>
    [Fact]
    [Trait("Member", "InvokeCrossIsolateExport")]
    public async Task ExecuteScriptAsync_WhenCrossIsolateExportIsAsyncOrRetainsOverQuota_AwaitsNonBlockingAndEvictsOnlyLeakyLibrary()
    {
        using ScriptingTestRig rig = new();
        rig.GrantClearScriptFeature(
            rig.WorkspaceId,
            ramQuotaBytes: 4L * 1024L * 1024L,
            burstRamQuotaBytes: 1024L * 1024L);
        rig.InstanceSettingsService.Current.ClearScriptExecutionTimeoutSeconds = 15;

        WorkspaceScript asyncLib = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "lib/async_and_leaky.js",
            Code = """
                const retained = [];
                $.asyncEcho = async function(value) {
                    await context.kv.set("cross", "async", "last", value);
                    return "echo:" + await context.kv.getString("cross", "async", "last", "none");
                };
                $.retainOverActiveCeiling = function() {
                    for (let i = 0; i < 10; i++) {
                        retained.push(new Array(100000).fill("r"));
                    }
                    return retained.length;
                };
                """,
        }, TestContext.Current.CancellationToken);

        WorkspaceScript caller = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "scripts/async_caller.js",
            Code = """
                require("lib/async_and_leaky.js");
                async function runBoth() {
                    const echoed = await $.asyncEcho("ok");
                    try {
                        $.retainOverActiveCeiling();
                        return echoed + "|unexpected";
                    } catch (e) {
                        return echoed + "|evicted:" + typeof $.retainOverActiveCeiling;
                    }
                }
                """,
        }, TestContext.Current.CancellationToken);

        using ClearScriptRuntimeService runtime = rig.CreateRuntimeService();

        ScriptExecutionResult result = await runtime.ExecuteScriptAsync(
            new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = caller.Id, EntryFunction = "runBoth" },
            TestContext.Current.CancellationToken);

        _ = result.Succeeded.Should().BeTrue(result.ErrorMessage);
        _ = result.ReturnValue.Should().Be("echo:ok|evicted:undefined");
        _ = rig.ExecutionTracker.GetLoadedScripts(rig.WorkspaceId).Should().ContainSingle()
            .Which.ScriptId.Should().Be(caller.Id);
        _ = asyncLib.Id.Should().NotBe(caller.Id);
    }

    #endregion
}
