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
using StreamActions.Core.Actions;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Scripting;
using StreamActions.Scripting.Runtime;
using Xunit;

namespace StreamActions.Scripting.Tests;

public sealed class ScriptLifecycleAndTaskManagerTests
{
    #region EventBoundResidentScripts

    [Fact]
    [Trait("Member", "DispatchEventAsync")]
    public async Task DispatchEventAsync_SupportsMultiHandlerBindAndOnAndCommandDispatch()
    {
        using ScriptingTestRig rig = new();
        rig.GrantClearScriptFeature(rig.WorkspaceId, includePersistent: true);

        WorkspaceScript resident = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "scripts/resident.js",
            IsPermanentlyLoaded = true,
            RegisteredCommands = [new ScriptCommandRegistration("heist")],
            Code = """
                $.bind("command", async function(evt) {
                    if (evt.command === "heist") {
                        await context.sendChat(`${evt.sender} started a heist!`);
                    }
                });
                $.on("subscription", async function(evt) {
                    await context.kv.set("subs", "last", "user", evt.subscriber);
                });
                """,
        }, TestContext.Current.CancellationToken);

        using ClearScriptRuntimeService runtime = rig.CreateRuntimeService();

        ChatCommand cmd = new(
            rig.WorkspaceId,
            "twitch",
            "msg-1",
            new ChatUser("twitch", "u1", "alice", "Alice", PlatformUserDesignations.Subscriber),
            new ChatChannel(rig.WorkspaceId, "twitch", "c1", "streamer"),
            "!heist",
            rig.FakeTime.GetUtcNow(),
            "!",
            "heist",
            [],
            string.Empty);

        ScriptExecutionResult cmdResult = await runtime.DispatchCommandAsync(
            cmd,
            resident,
            resident.RegisteredCommands[0],
            TestContext.Current.CancellationToken);

        _ = cmdResult.Succeeded.Should().BeTrue();
        _ = rig.SentMessages.Should().ContainSingle().Which.Message.Should().Be("alice started a heist!");

        int subHandlers = await runtime.DispatchEventAsync(
            new ScriptEventDispatchRequest(
                rig.WorkspaceId,
                "subscription",
                new Dictionary<string, object?> { ["subscriber"] = "bob" }),
            TestContext.Current.CancellationToken);

        _ = subHandlers.Should().Be(1);
        string? lastSub = await rig.KeyValueStore.GetStringAsync(rig.WorkspaceId, "subs", "last", "user", null, TestContext.Current.CancellationToken);
        _ = lastSub.Should().Be("bob");
    }

    #endregion

    #region LifecycleAutoUnloading

    [Fact]
    [Trait("Member", "EvaluateLifecycleSweepAsync")]
    public async Task EvaluateLifecycleSweepAsync_EnforcesPostStreamGraceIdleTtlAndPersistentMode()
    {
        using ScriptingTestRig rig = new();
        rig.GrantClearScriptFeature(rig.WorkspaceId, includePersistent: true);

        rig.StreamStatusProvider.SetPlatformStatus(rig.WorkspaceId, "twitch", isLive: true);

        WorkspaceScript sessionScript = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "scripts/session.js",
            Code = "$.sessionVal = 1;",
        }, TestContext.Current.CancellationToken);

        WorkspaceScript persistentScript = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "scripts/permanent.js",
            IsPermanentlyLoaded = true,
            Code = "$.permVal = 1;",
        }, TestContext.Current.CancellationToken);

        using ClearScriptRuntimeService runtime = rig.CreateRuntimeService();

        ScriptExecutionResult sessionResult = await runtime.ExecuteScriptAsync(new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = sessionScript.Id }, TestContext.Current.CancellationToken);
        _ = sessionResult.Succeeded.Should().BeTrue(sessionResult.ErrorMessage);
        ScriptExecutionResult persistentResult = await runtime.ExecuteScriptAsync(new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = persistentScript.Id }, TestContext.Current.CancellationToken);
        _ = persistentResult.Succeeded.Should().BeTrue(persistentResult.ErrorMessage);
        _ = rig.ExecutionTracker.GetLoadedScripts(rig.WorkspaceId).Should().HaveCount(2);

        // Stream goes offline -> still within 30m grace window at +20m.
        rig.StreamStatusProvider.SetPlatformStatus(rig.WorkspaceId, "twitch", isLive: false);
        runtime.RecordStreamStatusChange(rig.WorkspaceId, isLive: false);
        rig.FakeTime.Advance(TimeSpan.FromMinutes(20));
        _ = (await runtime.EvaluateLifecycleSweepAsync(TestContext.Current.CancellationToken)).Should().Be(0);

        // Past 30m post-stream grace -> StreamSession script unloads, PermanentResident stays loaded.
        rig.FakeTime.Advance(TimeSpan.FromMinutes(11));
        _ = (await runtime.EvaluateLifecycleSweepAsync(TestContext.Current.CancellationToken)).Should().Be(1);
        _ = rig.ExecutionTracker.GetLoadedScripts(rig.WorkspaceId).Should().ContainSingle()
            .Which.ScriptId.Should().Be(persistentScript.Id);

        // Load an off-stream on-demand script -> unloads after 3m idle TTL.
        WorkspaceScript onDemandScript = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "scripts/ondemand.js",
            Code = "$.tmpVal = 1;",
        }, TestContext.Current.CancellationToken);

        ScriptExecutionResult onDemandResult = await runtime.ExecuteScriptAsync(new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = onDemandScript.Id }, TestContext.Current.CancellationToken);
        _ = onDemandResult.Succeeded.Should().BeTrue(onDemandResult.ErrorMessage);
        _ = rig.ExecutionTracker.GetLoadedScripts(rig.WorkspaceId).Should().HaveCount(2);

        rig.FakeTime.Advance(TimeSpan.FromMinutes(3).Add(TimeSpan.FromSeconds(1)));
        _ = (await runtime.EvaluateLifecycleSweepAsync(TestContext.Current.CancellationToken)).Should().Be(1);
        _ = rig.ExecutionTracker.GetLoadedScripts(rig.WorkspaceId).Should().ContainSingle()
            .Which.ScriptId.Should().Be(persistentScript.Id);
    }

    #endregion

    #region TaskManagerSurgicalTermination

    [Fact]
    [Trait("Member", "TerminateScriptAsync")]
    public async Task TerminateScriptAsync_RemovesExportsAndHandlersWithoutAffectingOtherScripts()
    {
        using ScriptingTestRig rig = new();
        rig.GrantClearScriptFeature(rig.WorkspaceId, includePersistent: true);

        WorkspaceScript scriptA = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "scripts/alpha.js",
            Code = """
                $.alphaExport = function() { return "alpha"; };
                $.bind("ping", function() {});
                """,
        }, TestContext.Current.CancellationToken);

        WorkspaceScript scriptB = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "scripts/beta.js",
            Code = """
                $.betaExport = function() { return "beta"; };
                function checkAlpha() { return typeof $.alphaExport; }
                """,
        }, TestContext.Current.CancellationToken);

        using ClearScriptRuntimeService runtime = rig.CreateRuntimeService();

        ScriptExecutionResult scriptAResult = await runtime.ExecuteScriptAsync(new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = scriptA.Id }, TestContext.Current.CancellationToken);
        _ = scriptAResult.Succeeded.Should().BeTrue(scriptAResult.ErrorMessage);
        ScriptExecutionResult scriptBResult = await runtime.ExecuteScriptAsync(new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = scriptB.Id }, TestContext.Current.CancellationToken);
        _ = scriptBResult.Succeeded.Should().BeTrue(scriptBResult.ErrorMessage);

        IReadOnlyList<LoadedScriptInstanceInfo> loadedBefore = rig.ExecutionTracker.GetLoadedScripts(rig.WorkspaceId);
        _ = loadedBefore.Should().HaveCount(2);
        LoadedScriptInstanceInfo alphaSnapshot = loadedBefore.Single(s => s.ScriptId == scriptA.Id);
        _ = alphaSnapshot.Exports.Should().Contain("alphaExport");
        _ = alphaSnapshot.BoundEvents.Should().Contain("ping");

        // Surgically terminate script A.
        bool terminated = await rig.ExecutionTracker.TerminateScriptAsync(rig.WorkspaceId, scriptA.Id, TestContext.Current.CancellationToken);
        _ = terminated.Should().BeTrue();
        _ = rig.ExecutionTracker.GetLoadedScripts(rig.WorkspaceId).Should().ContainSingle().Which.ScriptId.Should().Be(scriptB.Id);

        // Script B remains operational and Script A's $ export & event binding are gone.
        ScriptExecutionResult checkRes = await runtime.ExecuteScriptAsync(
            new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = scriptB.Id, EntryFunction = "checkAlpha" },
            TestContext.Current.CancellationToken);
        _ = checkRes.Succeeded.Should().BeTrue();
        _ = checkRes.ReturnValue.Should().Be("undefined");
        _ = (await runtime.DispatchEventAsync(new ScriptEventDispatchRequest(rig.WorkspaceId, "ping", new Dictionary<string, object?>()), TestContext.Current.CancellationToken)).Should().Be(0);

        // Root TerminateAllForWorkspaceAsync terminates remaining loaded scripts.
        int terminatedAll = await rig.ExecutionTracker.TerminateAllForWorkspaceAsync(rig.WorkspaceId, TestContext.Current.CancellationToken);
        _ = terminatedAll.Should().Be(1);
        _ = rig.ExecutionTracker.GetLoadedScripts(rig.WorkspaceId).Should().BeEmpty();
    }

    #endregion

    #region BurstRamEnforcement

    [Fact]
    [Trait("Member", "AuditWorkspaceMemoryAsync")]
    public async Task ExecuteScriptAsync_EnforcesBaseAdmissionBurstReclaimAndPostGcRetainedEviction()
    {
        using ScriptingTestRig rig = new();
        PermissionGroup group = new()
        {
            Id = Guid.CreateVersion7(),
            Name = "Burst Enforcement Plan",
            MaxClearScriptTotalRamBytes = 4L * 1024L * 1024L,
            MaxClearScriptBurstRamBytes = 12L * 1024L * 1024L,
        };
        rig.PermissionStore.SeedGlobalGroup(
            group,
            new PermissionGrant
            {
                Id = Guid.CreateVersion7(),
                GroupId = group.Id,
                PermissionKey = StreamActions.Abstractions.Permissions.BuiltInPermissionKeys.FeatureScriptingClearScript,
                State = StreamActions.Abstractions.Permissions.PermissionState.Allow,
            });
        rig.PermissionStore.AssignGlobalGroup(rig.WorkspaceId, group.Id);

        WorkspaceScript burstScript = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "scripts/burst.js",
            Code = """
                let retained = [];
                function transientBurst() {
                    const temp = [];
                    for (let i = 0; i < 6; i++) {
                        temp.push(new Array(100000).fill('t'));
                    }
                    return temp.length;
                }
                function retainBeyondBase() {
                    for (let i = 0; i < 8; i++) {
                        retained.push(new Array(100000).fill('r'));
                    }
                    return retained.length;
                }
                """,
        }, TestContext.Current.CancellationToken);

        WorkspaceScript secondScript = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "scripts/second.js",
            Code = "function ping() { return 'pong'; }",
        }, TestContext.Current.CancellationToken);

        using ClearScriptRuntimeService runtime = rig.CreateRuntimeService();

        // 1. Transient burst allocates beyond 4 MB base quota while inside 4+12 MB ceiling, then exhaustive GC reclaims it.
        ScriptExecutionResult burstRes = await runtime.ExecuteScriptAsync(
            new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = burstScript.Id, EntryFunction = "transientBurst" },
            TestContext.Current.CancellationToken);
        _ = burstRes.Succeeded.Should().BeTrue(burstRes.ErrorMessage);
        _ = burstRes.ReturnValue.Should().Be("6");

        LoadedScriptInstanceInfo afterBurst = rig.ExecutionTracker.GetLoadedScripts(rig.WorkspaceId).Should().ContainSingle().Subject;
        _ = afterBurst.BurstReclaimCount.Should().BeGreaterThanOrEqualTo(1);
        _ = rig.ExecutionTracker.GetWorkspaceSummaries().Should().ContainSingle()
            .Which.TotalBurstReclaimCount.Should().BeGreaterThanOrEqualTo(1);

        // 2. Admission check strictly uses base quota (never burst RAM):
        //    Loading a second isolate when only 64 KB of base headroom remains rejects the new isolate while keeping burstScript loaded.
        group.MaxClearScriptTotalRamBytes = afterBurst.UsedHeapBytes + (64L * 1024L);
        await rig.PermissionService.InvalidateWorkspaceAsync(rig.WorkspaceId, TestContext.Current.CancellationToken);

        ScriptExecutionResult rejectedAdmission = await runtime.ExecuteScriptAsync(
            new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = secondScript.Id, EntryFunction = "ping" },
            TestContext.Current.CancellationToken);
        _ = rejectedAdmission.Succeeded.Should().BeFalse();
        _ = rejectedAdmission.ErrorMessage.Should().Contain("MaxClearScriptTotalRamBytes");
        _ = rig.ExecutionTracker.GetLoadedScripts(rig.WorkspaceId).Should().ContainSingle()
            .Which.ScriptId.Should().Be(burstScript.Id);

        Action zeroHeadroomAdmission = () => WorkspaceV8MemoryGovernor.ComputeNextIsolateHeapLimit(
            [],
            baseQuotaBytes: 0L);
        _ = zeroHeadroomAdmission.Should().Throw<ScriptMemoryQuotaExceededException>();

        // 3. Restore 4 MB base quota and retain heap beyond base quota -> post-run exhaustive GC cannot reclaim, so isolate is evicted.
        group.MaxClearScriptTotalRamBytes = 4L * 1024L * 1024L;
        await rig.PermissionService.InvalidateWorkspaceAsync(rig.WorkspaceId, TestContext.Current.CancellationToken);

        ScriptExecutionResult retainedRes = await runtime.ExecuteScriptAsync(
            new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = burstScript.Id, EntryFunction = "retainBeyondBase" },
            TestContext.Current.CancellationToken);
        _ = retainedRes.Succeeded.Should().BeFalse();
        _ = retainedRes.ErrorMessage.Should().Contain("MaxClearScriptTotalRamBytes");
        _ = rig.ExecutionTracker.GetLoadedScripts(rig.WorkspaceId).Should().BeEmpty();
    }

    /// <summary>
    /// Verifies that an isolate holding less than <c>BaseRamQuotaBytes</c> of live <c>UsedHeapSize</c>
    /// while V8's committed <c>TotalHeapSize</c> exceeds <c>BaseRamQuotaBytes</c> is not falsely terminated
    /// when execution exceeds ClearScript's <c>75 ms</c> heap sample interval.
    /// </summary>
    [Fact]
    [Trait("Member", "AuditWorkspaceMemoryAsync")]
    public async Task ExecuteScriptAsync_WhenUsedHeapWithinBaseQuotaAndTotalHeapExceedsBaseOver100Ms_Succeeds()
    {
        using ScriptingTestRig rig = new();
        rig.GrantClearScriptFeature(
            rig.WorkspaceId,
            ramQuotaBytes: 4L * 1024L * 1024L,
            burstRamQuotaBytes: 0L);

        WorkspaceScript script = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "scripts/under-used-over-committed.js",
            Code = """
                function runSlowUnderBaseQuota() {
                    const live = [];
                    for (let i = 0; i < 4; i++) {
                        live.push(new Array(100000).fill('a'));
                    }
                    const end = Date.now() + 110;
                    while (Date.now() < end) {
                    }
                    return live.length;
                }
                """,
        }, TestContext.Current.CancellationToken);

        using ClearScriptRuntimeService runtime = rig.CreateRuntimeService();

        ScriptExecutionResult res = await runtime.ExecuteScriptAsync(
            new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = script.Id, EntryFunction = "runSlowUnderBaseQuota" },
            TestContext.Current.CancellationToken);

        _ = res.Succeeded.Should().BeTrue(res.ErrorMessage);
        _ = res.ReturnValue.Should().Be("4");

        LoadedScriptInstanceInfo loaded = rig.ExecutionTracker.GetLoadedScripts(rig.WorkspaceId).Should().ContainSingle().Subject;
        _ = loaded.UsedHeapBytes.Should().BeLessThan(4L * 1024L * 1024L);
    }

    /// <summary>
    /// Verifies that a transient burst held past ClearScript's <c>75 ms</c> sample interval succeeds,
    /// triggers burst reclaim post-run, and allows a subsequent zero-allocation call lasting <c>&gt; 100 ms</c>
    /// to succeed despite sticky V8 committed heap pages.
    /// </summary>
    [Fact]
    [Trait("Member", "AuditWorkspaceMemoryAsync")]
    public async Task ExecuteScriptAsync_WhenTransientBurstAndStickyPostGcCallsExceed100Ms_BothSucceed()
    {
        using ScriptingTestRig rig = new();
        PermissionGroup group = new()
        {
            Id = Guid.CreateVersion7(),
            Name = "Slow Burst Sticky Total Plan",
            MaxClearScriptTotalRamBytes = 4L * 1024L * 1024L,
            MaxClearScriptBurstRamBytes = 12L * 1024L * 1024L,
        };
        rig.PermissionStore.SeedGlobalGroup(
            group,
            new PermissionGrant
            {
                Id = Guid.CreateVersion7(),
                GroupId = group.Id,
                PermissionKey = StreamActions.Abstractions.Permissions.BuiltInPermissionKeys.FeatureScriptingClearScript,
                State = StreamActions.Abstractions.Permissions.PermissionState.Allow,
            });
        rig.PermissionStore.AssignGlobalGroup(rig.WorkspaceId, group.Id);

        WorkspaceScript script = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "scripts/slow-burst-sticky.js",
            Code = """
                function slowTransientBurst() {
                    const temp = [];
                    for (let i = 0; i < 6; i++) {
                        temp.push(new Array(100000).fill('t'));
                    }
                    const end = Date.now() + 110;
                    while (Date.now() < end) {
                    }
                    return temp.length;
                }
                function slowZeroAlloc() {
                    const end = Date.now() + 110;
                    while (Date.now() < end) {
                    }
                    return 'ok';
                }
                """,
        }, TestContext.Current.CancellationToken);

        using ClearScriptRuntimeService runtime = rig.CreateRuntimeService();

        ScriptExecutionResult burstRes = await runtime.ExecuteScriptAsync(
            new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = script.Id, EntryFunction = "slowTransientBurst" },
            TestContext.Current.CancellationToken);

        _ = burstRes.Succeeded.Should().BeTrue(burstRes.ErrorMessage);
        _ = burstRes.ReturnValue.Should().Be("6");

        LoadedScriptInstanceInfo afterBurst = rig.ExecutionTracker.GetLoadedScripts(rig.WorkspaceId).Should().ContainSingle().Subject;
        _ = afterBurst.BurstReclaimCount.Should().BeGreaterThanOrEqualTo(1);

        // Clamp burst down to zero so the subsequent >100 ms call runs strictly under the 4 MiB base ceiling with sticky TotalHeapSize.
        group.MaxClearScriptBurstRamBytes = 0L;
        await rig.PermissionService.InvalidateWorkspaceAsync(rig.WorkspaceId, TestContext.Current.CancellationToken);

        ScriptExecutionResult zeroAllocRes = await runtime.ExecuteScriptAsync(
            new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = script.Id, EntryFunction = "slowZeroAlloc" },
            TestContext.Current.CancellationToken);

        _ = zeroAllocRes.Succeeded.Should().BeTrue(zeroAllocRes.ErrorMessage);
        _ = zeroAllocRes.ReturnValue.Should().Be("ok");
    }

    #endregion

    #region ComputeClearScriptMaxRuntimeHeapBytes

    /// <summary>
    /// Verifies ClearScript <c>MaxRuntimeHeapSize</c> scaling, sticky <c>TotalHeapSize</c> flooring,
    /// and overflow-safe saturating arithmetic in <see cref="WorkspaceV8MemoryGovernor"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "ComputeClearScriptMaxRuntimeHeapBytes")]
    public void ComputeClearScriptMaxRuntimeHeapBytes_ScalesLogicalCeilingAppliesStickyFloorAndSaturates()
    {
        const long fourMiB = 4L * 1024L * 1024L;
        const long oneMiB = 1024L * 1024L;

        // 1. Initial load / non-sticky path scales logical ceiling by 3x.
        _ = WorkspaceV8MemoryGovernor
            .ComputeClearScriptMaxRuntimeHeapBytes(fourMiB, currentTotalHeapBytes: 0L, isolateWithinLogicalCeiling: false)
            .Should().Be(3L * fourMiB);

        // 2. When within logical ceiling and TotalHeapSize exceeds 3x, sticky floor grants currentTotal + 1 MiB.
        const long stickyTotal = 15L * oneMiB;
        _ = WorkspaceV8MemoryGovernor
            .ComputeClearScriptMaxRuntimeHeapBytes(fourMiB, stickyTotal, isolateWithinLogicalCeiling: true)
            .Should().Be(stickyTotal + oneMiB);

        // 3. Sticky margin is capped at the logical ceiling when logical ceiling < 1 MiB.
        const long smallLogical = 256L * 1024L;
        _ = WorkspaceV8MemoryGovernor
            .ComputeClearScriptMaxRuntimeHeapBytes(smallLogical, currentTotalHeapBytes: 5L * oneMiB, isolateWithinLogicalCeiling: true)
            .Should().Be((5L * oneMiB) + smallLogical);

        // 4. When outside logical ceiling, sticky floor is NOT applied.
        _ = WorkspaceV8MemoryGovernor
            .ComputeClearScriptMaxRuntimeHeapBytes(fourMiB, stickyTotal, isolateWithinLogicalCeiling: false)
            .Should().Be(3L * fourMiB);

        // 5. Overflow-safe saturating arithmetic near long.MaxValue.
        _ = WorkspaceV8MemoryGovernor
            .ComputeClearScriptMaxRuntimeHeapBytes(long.MaxValue, currentTotalHeapBytes: 0L, isolateWithinLogicalCeiling: false)
            .Should().Be(long.MaxValue);
        _ = WorkspaceV8MemoryGovernor
            .ComputeClearScriptMaxRuntimeHeapBytes(long.MaxValue / 2L, currentTotalHeapBytes: 0L, isolateWithinLogicalCeiling: false)
            .Should().Be(long.MaxValue);
        _ = WorkspaceV8MemoryGovernor
            .ComputeClearScriptMaxRuntimeHeapBytes(oneMiB, currentTotalHeapBytes: long.MaxValue - 100L, isolateWithinLogicalCeiling: true)
            .Should().Be(long.MaxValue);

        WorkspaceMemoryAuditResult saturatedAudit = WorkspaceV8MemoryGovernor.AuditWorkspaceQuota(
            [],
            baseQuotaBytes: long.MaxValue - 100L,
            burstQuotaBytes: oneMiB,
            hasActiveExecution: true);
        _ = saturatedAudit.EffectiveCeilingBytes.Should().Be(long.MaxValue);
    }

    #endregion

    #region ProactiveMemoryPressureShedding

    [Fact]
    [Trait("Member", "EvaluateMemoryAuditAndPressureAsync")]
    public async Task EvaluateMemoryAuditAndPressureAsync_ShedsInDeterministicTierOrderAndStopsAtSafeLowWatermark()
    {
        using ScriptingTestRig rig = new();
        rig.GrantClearScriptFeature(rig.WorkspaceId, includePersistent: true, ramQuotaBytes: 64L * 1024L * 1024L);
        rig.InstanceSettingsService.Current.ClearScriptExecutionTimeoutSeconds = 30;
        rig.InstanceSettingsService.Current.ClearScriptMemoryPressureHighWatermarkPercent = 85;

        ProcessMemorySnapshot currentSnapshot = new(
            MemoryLoadBytes: 200_000_000,
            TotalAvailableMemoryBytes: 1_000_000_000,
            HighMemoryLoadThresholdBytes: 0);

        List<Guid> shedOrder = [];
        HashSet<Guid> previouslyLoaded = [];

        using ClearScriptRuntimeService runtime = rig.CreateRuntimeService(
            memorySnapshotProvider: () =>
            {
                IReadOnlyList<LoadedScriptInstanceInfo> current = rig.ExecutionTracker.GetLoadedScripts(rig.WorkspaceId);
                HashSet<Guid> currentIds = [.. current.Select(static s => s.ScriptId)];
                foreach (Guid id in previouslyLoaded)
                {
                    if (!currentIds.Contains(id) && !shedOrder.Contains(id))
                    {
                        shedOrder.Add(id);
                    }
                }

                previouslyLoaded = currentIds;
                return currentSnapshot;
            });

        WorkspaceScript t1Small = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "scripts/t1_small.js",
            Code = "$.small = 1;",
        }, TestContext.Current.CancellationToken);

        WorkspaceScript t1Large = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "scripts/t1_large.js",
            Code = "const big = new Array(300000).fill('a'); $.large = big.length;",
        }, TestContext.Current.CancellationToken);

        WorkspaceScript t2Persistent = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "scripts/t2_persistent.js",
            IsPermanentlyLoaded = true,
            Code = "const bigP = new Array(250000).fill('b'); $.perm = bigP.length;",
        }, TestContext.Current.CancellationToken);

        WorkspaceScript t3Active = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "scripts/t3_active.js",
            IsPermanentlyLoaded = true,
            Code = """
                async function hold() {
                    await context.sendChat("holding");
                    return "done";
                }
                """,
        }, TestContext.Current.CancellationToken);

        ScriptExecutionResult t1SmallResult = await runtime.ExecuteScriptAsync(new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = t1Small.Id }, TestContext.Current.CancellationToken);
        _ = t1SmallResult.Succeeded.Should().BeTrue(t1SmallResult.ErrorMessage);
        ScriptExecutionResult t1LargeResult = await runtime.ExecuteScriptAsync(new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = t1Large.Id }, TestContext.Current.CancellationToken);
        _ = t1LargeResult.Succeeded.Should().BeTrue(t1LargeResult.ErrorMessage);
        ScriptExecutionResult t2PersistentResult = await runtime.ExecuteScriptAsync(new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = t2Persistent.Id }, TestContext.Current.CancellationToken);
        _ = t2PersistentResult.Succeeded.Should().BeTrue(t2PersistentResult.ErrorMessage);

        // Start active Tier 3 script and wait until it is executing inside context.sendChat.
        TaskCompletionSource activeEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource releaseActive = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<ScriptExecutionResult> activeTask = runtime.ExecuteScriptAsync(
            new ScriptExecutionRequest
            {
                WorkspaceId = rig.WorkspaceId,
                ScriptId = t3Active.Id,
                EntryFunction = "hold",
                SendChatAsync = async (message, ct) =>
                {
                    _ = message;
                    _ = activeEntered.TrySetResult();
                    using CancellationTokenRegistration reg = ct.Register(() => _ = releaseActive.TrySetCanceled(ct));
                    await releaseActive.Task.WaitAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
                },
            },
            TestContext.Current.CancellationToken).AsTask();

        await activeEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        IReadOnlyList<LoadedScriptInstanceInfo> loaded = rig.ExecutionTracker.GetLoadedScripts(rig.WorkspaceId);
        _ = loaded.Should().HaveCount(4);
        previouslyLoaded = [.. loaded.Select(static s => s.ScriptId)];

        long heapT1Large = loaded.Single(s => s.ScriptId == t1Large.Id).UsedHeapBytes;
        long heapT1Small = loaded.Single(s => s.ScriptId == t1Small.Id).UsedHeapBytes;
        long heapT2Persistent = loaded.Single(s => s.ScriptId == t2Persistent.Id).UsedHeapBytes;
        long heapT3Active = loaded.Single(s => s.ScriptId == t3Active.Id).UsedHeapBytes;
        long totalHeap = heapT1Large + heapT1Small + heapT2Persistent + heapT3Active;

        _ = heapT1Large.Should().BeGreaterThan(heapT1Small);

        // Step 1: Set global cap just below totalHeap so shedding t1Large (largest Tier 1) drops remaining below 75% low-watermark.
        long remainingAfterT1Large = totalHeap - heapT1Large;
        long capForOneShed = Math.Max(totalHeap - 1, (long)(remainingAfterT1Large / 0.74));
        if (capForOneShed >= totalHeap)
        {
            // If t1Large is smaller than 26% of totalHeap, pick a cap where t1Large alone crosses 75% or test two-step cap cleanly.
            capForOneShed = totalHeap - 1;
        }

        rig.InstanceSettingsService.Current.MaxGlobalClearScriptRamBytes = capForOneShed;
        int shedStep1 = await runtime.EvaluateMemoryAuditAndPressureAsync(TestContext.Current.CancellationToken);
        _ = shedStep1.Should().BeGreaterThanOrEqualTo(1);
        _ = shedOrder[0].Should().Be(t1Large.Id);

        // Step 2: Lower global cap to just above t3Active * 1.35 (so 75% low-watermark is > t3Active) -> remaining Tier 1/2 shed, Tier 3 active stays alive!
        rig.InstanceSettingsService.Current.MaxGlobalClearScriptRamBytes = (long)(heapT3Active / 0.70);
        if (rig.ExecutionTracker.GetLoadedScripts(rig.WorkspaceId).Count > 1)
        {
            _ = await runtime.EvaluateMemoryAuditAndPressureAsync(TestContext.Current.CancellationToken);
        }

        // Verify Tier 3 active isolate survived while Tier 1 & Tier 2 were shed ahead of it.
        _ = rig.ExecutionTracker.GetLoadedScripts(rig.WorkspaceId).Should().ContainSingle()
            .Which.ScriptId.Should().Be(t3Active.Id);
        _ = shedOrder.Should().ContainInOrder(t1Large.Id, t1Small.Id, t2Persistent.Id);

        // Step 3: Trigger host process memory-pressure high watermark (90% >= 85%) -> Tier 3 active isolate is interrupted & shed!
        currentSnapshot = new ProcessMemorySnapshot(
            MemoryLoadBytes: 900_000_000,
            TotalAvailableMemoryBytes: 1_000_000_000,
            HighMemoryLoadThresholdBytes: 0);

        int shedStep3 = await runtime.EvaluateMemoryAuditAndPressureAsync(TestContext.Current.CancellationToken);
        _ = shedStep3.Should().Be(1);
        _ = shedOrder.Should().ContainInOrder(t1Large.Id, t1Small.Id, t2Persistent.Id, t3Active.Id);
        _ = rig.ExecutionTracker.GetLoadedScripts(rig.WorkspaceId).Should().BeEmpty();

        _ = releaseActive.TrySetResult();
        ScriptExecutionResult activeResult = await activeTask;
        _ = activeResult.Succeeded.Should().BeFalse();

        GlobalClearScriptRuntimeSummary globalSummary = rig.ExecutionTracker.GetGlobalClearScriptSummary();
        _ = globalSummary.IsUnderMemoryPressure.Should().BeTrue();
        _ = globalSummary.TotalShedCount.Should().Be(4);
        _ = globalSummary.TotalUsedHeapBytes.Should().Be(0);
        _ = rig.ExecutionTracker.GetWorkspaceSummaries().Should().ContainSingle()
            .Which.TotalShedCount.Should().Be(4);
    }

    [Fact]
    [Trait("Member", "EvaluateMemoryAuditAndPressureAsync")]
    public async Task EvaluateMemoryAuditAndPressureAsync_StopsSheddingOnceGlobalUsageDropsBelow75PercentLowWatermark()
    {
        using ScriptingTestRig rig = new();
        rig.GrantClearScriptFeature(rig.WorkspaceId, ramQuotaBytes: 64L * 1024L * 1024L);

        ProcessMemorySnapshot healthyHost = new(
            MemoryLoadBytes: 100_000_000,
            TotalAvailableMemoryBytes: 1_000_000_000,
            HighMemoryLoadThresholdBytes: 0);

        using ClearScriptRuntimeService runtime = rig.CreateRuntimeService(memorySnapshotProvider: () => healthyHost);

        WorkspaceScript big = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "scripts/big.js",
            Code = "const big = new Array(500000).fill('m'); $.b = big.length;",
        }, TestContext.Current.CancellationToken);

        WorkspaceScript small = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "scripts/small.js",
            Code = "$.s = 1;",
        }, TestContext.Current.CancellationToken);

        ScriptExecutionResult bigResult = await runtime.ExecuteScriptAsync(new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = big.Id }, TestContext.Current.CancellationToken);
        _ = bigResult.Succeeded.Should().BeTrue(bigResult.ErrorMessage);
        ScriptExecutionResult smallResult = await runtime.ExecuteScriptAsync(new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = small.Id }, TestContext.Current.CancellationToken);
        _ = smallResult.Succeeded.Should().BeTrue(smallResult.ErrorMessage);

        IReadOnlyList<LoadedScriptInstanceInfo> loaded = rig.ExecutionTracker.GetLoadedScripts(rig.WorkspaceId);
        long bigHeap = loaded.Single(s => s.ScriptId == big.Id).UsedHeapBytes;
        long smallHeap = loaded.Single(s => s.ScriptId == small.Id).UsedHeapBytes;
        long totalHeap = bigHeap + smallHeap;

        // Choose globalCap just below totalHeap while ensuring smallHeap <= 75% of globalCap.
        long globalCap = totalHeap - 1;
        _ = smallHeap.Should().BeLessThanOrEqualTo((long)(globalCap * 0.75));
        rig.InstanceSettingsService.Current.MaxGlobalClearScriptRamBytes = globalCap;

        int shedCount = await runtime.EvaluateMemoryAuditAndPressureAsync(TestContext.Current.CancellationToken);
        _ = shedCount.Should().Be(1);
        _ = rig.ExecutionTracker.GetLoadedScripts(rig.WorkspaceId).Should().ContainSingle()
            .Which.ScriptId.Should().Be(small.Id);
    }

    #endregion

    #region ActiveSliceCpuTracker

    [Fact]
    [Trait("Member", "GetRecentActiveCpuPercent")]
    public void ActiveSliceCpuTracker_ComputesRollingWindowPartialOverlapAndDecayWithFakeTimeProvider()
    {
        DateTimeOffset loadedAt = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(loadedAt);
        ActiveSliceCpuTracker tracker = new(fakeTime, TimeSpan.FromSeconds(15), capacity: 8);

        // At loadedAt + 15s, window is [12:00:00, 12:00:15].
        // Slice 1: [11:59:58, 12:00:02] -> only [12:00:00, 12:00:02] (2s) overlaps window.
        // Slice 2: [12:00:05, 12:00:08] -> full 3s overlaps window.
        // Total = 5s / 15s = 33.333%.
        tracker.RecordSlice(loadedAt.AddSeconds(-2), loadedAt.AddSeconds(2));
        tracker.RecordSlice(loadedAt.AddSeconds(5), loadedAt.AddSeconds(8));
        fakeTime.Advance(TimeSpan.FromSeconds(15));

        double percentAt15s = tracker.GetRecentActiveCpuPercent(fakeTime.GetUtcNow(), loadedAt);
        _ = percentAt15s.Should().BeApproximately(100.0 / 3.0, 0.01);

        // Advance 7s more -> now = +22s, window = [12:00:07, 12:00:22].
        // Slice 1 is outside window; Slice 2 overlaps [12:00:07, 12:00:08] = 1s / 15s = 6.667%.
        fakeTime.Advance(TimeSpan.FromSeconds(7));
        double percentAt22s = tracker.GetRecentActiveCpuPercent(fakeTime.GetUtcNow(), loadedAt);
        _ = percentAt22s.Should().BeApproximately(100.0 / 15.0, 0.01);

        // Advance past window end -> decays smoothly to 0%.
        fakeTime.Advance(TimeSpan.FromSeconds(2));
        double percentAfterDecay = tracker.GetRecentActiveCpuPercent(fakeTime.GetUtcNow(), loadedAt);
        _ = percentAfterDecay.Should().Be(0.0);

        // Overlapping slices clamp to 100%.
        DateTimeOffset burstNow = fakeTime.GetUtcNow();
        tracker.RecordSlice(burstNow.AddSeconds(-15), burstNow);
        tracker.RecordSlice(burstNow.AddSeconds(-10), burstNow);
        _ = tracker.GetRecentActiveCpuPercent(burstNow, loadedAt).Should().Be(100.0);
    }

    [Fact]
    [Trait("Member", "BeginActiveSlice")]
    public void ActiveSliceCpuTracker_TracksInFlightNestedSlicesDeterministicallyAndDecaysAfterCompletion()
    {
        DateTimeOffset loadedAt = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(loadedAt);
        ActiveSliceCpuTracker tracker = new(fakeTime, TimeSpan.FromSeconds(15));

        // Newly loaded script spinning in-flight reports ~100% CPU as FakeTime advances.
        tracker.BeginActiveSlice();
        tracker.BeginActiveSlice(); // Re-entrant nested call should not close slice prematurely.
        fakeTime.Advance(TimeSpan.FromMilliseconds(250));
        tracker.EndActiveSlice(); // Inner depth ends; outer remains in-flight.

        double inFlightPercent = tracker.GetRecentActiveCpuPercent(fakeTime.GetUtcNow(), loadedAt);
        _ = inFlightPercent.Should().BeApproximately(100.0, 0.1);

        // Complete outer slice after another 250 ms -> 500 ms active over 500 ms window = 100%.
        fakeTime.Advance(TimeSpan.FromMilliseconds(250));
        tracker.EndActiveSlice();
        _ = tracker.GetRecentActiveCpuPercent(fakeTime.GetUtcNow(), loadedAt).Should().BeApproximately(100.0, 0.1);

        // Advance 1.5s more (total 2s since load, 0.5s active) -> 25%.
        fakeTime.Advance(TimeSpan.FromMilliseconds(1500));
        _ = tracker.GetRecentActiveCpuPercent(fakeTime.GetUtcNow(), loadedAt).Should().BeApproximately(25.0, 0.2);

        // Advance past full 15s window -> decays to 0%.
        fakeTime.Advance(TimeSpan.FromSeconds(16));
        _ = tracker.GetRecentActiveCpuPercent(fakeTime.GetUtcNow(), loadedAt).Should().Be(0.0);
    }

    /// <summary>
    /// Verifies that workspaces whose primary platform lacks streaming capability still strictly require
    /// <see cref="BuiltInPermissionKeys.FeatureScriptingClearScriptPersistent"/> to keep <see cref="WorkspaceScript.IsPermanentlyLoaded"/> scripts resident.
    /// </summary>
    [Fact]
    [Trait("Member", "PreloadPermanentScriptsAsync")]
    public async Task PreloadPermanentScriptsAsync_ForNonStreamingPrimaryWorkspace_StillEnforcesPersistentPermissionGate()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using ScriptingTestRig rig = new();
        rig.PermissionStore.SeedWorkspace(new StreamActions.Core.Entities.Workspaces.Workspace
        {
            Id = rig.WorkspaceId,
            OwnerUserId = rig.OwnerUserId,
            Name = "Standalone Chat Workspace",
            Slug = "standalone-chat",
            PrimaryPlatformId = "discord",
        });

        // Grant only baseline ClearScript execution, omitting FeatureScriptingClearScriptPersistent.
        rig.GrantClearScriptFeature(rig.WorkspaceId, includePersistent: false);

        WorkspaceScript resident = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "scripts/non_streaming_resident.js",
            IsPermanentlyLoaded = true,
            Code = """
                $.on("ping", async function(evt) {
                    await context.kv.set("nonstream", "state", "ok", "true");
                });
                """,
        }, ct);

        using ClearScriptRuntimeService runtime = rig.CreateRuntimeService();

        await runtime.PreloadPermanentScriptsAsync(ct);
        _ = rig.ExecutionTracker.GetLoadedScripts(rig.WorkspaceId).Should().BeEmpty();

        // Direct on-demand execution works, but lifecycle mode downgrades to EventOnDemand rather than PermanentResident.
        ScriptExecutionResult runResult = await runtime.ExecuteScriptAsync(
            new ScriptExecutionRequest { WorkspaceId = rig.WorkspaceId, ScriptId = resident.Id },
            ct);
        _ = runResult.Succeeded.Should().BeTrue(runResult.ErrorMessage);
        IReadOnlyList<LoadedScriptInstanceInfo> loadedWithoutPersistent = rig.ExecutionTracker.GetLoadedScripts(rig.WorkspaceId);
        _ = loadedWithoutPersistent.Should().ContainSingle().Which.LifecycleMode.Should().Be(ScriptLifecycleMode.EventOnDemand);

        // Once FeatureScriptingClearScriptPersistent is explicitly granted, preload loads it as PermanentResident.
        using ScriptingTestRig persistentRig = new();
        persistentRig.PermissionStore.SeedWorkspace(new StreamActions.Core.Entities.Workspaces.Workspace
        {
            Id = persistentRig.WorkspaceId,
            OwnerUserId = persistentRig.OwnerUserId,
            Name = "Standalone Chat Workspace",
            Slug = "standalone-chat",
            PrimaryPlatformId = "discord",
        });
        persistentRig.GrantClearScriptFeature(persistentRig.WorkspaceId, includePersistent: true);
        _ = await persistentRig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = persistentRig.WorkspaceId,
            Path = "scripts/non_streaming_resident.js",
            IsPermanentlyLoaded = true,
            Code = """
                $.on("ping", async function(evt) {
                    await context.kv.set("nonstream", "state", "ok", "true");
                });
                """,
        }, ct);

        using ClearScriptRuntimeService persistentRuntime = persistentRig.CreateRuntimeService();
        await persistentRuntime.PreloadPermanentScriptsAsync(ct);

        IReadOnlyList<LoadedScriptInstanceInfo> loadedWithPersistent = persistentRig.ExecutionTracker.GetLoadedScripts(persistentRig.WorkspaceId);
        _ = loadedWithPersistent.Should().ContainSingle().Which.LifecycleMode.Should().Be(ScriptLifecycleMode.PermanentResident);
    }

    #endregion
}
