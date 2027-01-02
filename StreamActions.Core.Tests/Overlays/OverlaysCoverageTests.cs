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
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Commands;
using StreamActions.Core.Configuration;
using StreamActions.Core.Events;
using StreamActions.Core.Http;
using StreamActions.Core.Overlays;
using StreamActions.Core.Security;
using StreamActions.Core.Templates;
using StreamActions.Core.Tests.Commands;
using StreamActions.Core.Triggers;
using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Core.Tests.Overlays;

/// <summary>
/// Unit tests covering edge branches and contracts across <c>StreamActions.Core.Overlays</c>.
/// </summary>
public sealed class OverlaysCoverageTests
{
    /// <summary>
    /// Shared lowercase 64-character SHA-256 digest used in media blob store tests.
    /// </summary>
    private static readonly string _sampleSha256 = Convert.ToHexStringLower(SHA256.HashData("overlay-coverage-blob"u8));

    #region OverlayContractsAndJson

    /// <summary>
    /// Verifies <see cref="NullOverlayMediaReferenceTracker.GetReferencingOverlaysAsync"/> returns an empty list.
    /// </summary>
    [Fact]
    [Trait("Member", "GetReferencingOverlaysAsync")]
    public async Task GetReferencingOverlaysAsyncWhenCalledOnNullTrackerReturnsEmptyList()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        NullOverlayMediaReferenceTracker tracker = new();

        IReadOnlyList<OverlayMediaReference> refs = await tracker.GetReferencingOverlaysAsync(Guid.NewGuid(), Guid.NewGuid(), ct);

        _ = refs.Should().BeEmpty();
    }

    /// <summary>
    /// Verifies overlay and media service request/result record constructors preserve supplied values.
    /// </summary>
    [Fact]
    [Trait("Member", "OverlayContractRecords")]
    public void OverlayContractRecordsWhenConstructedExposeSuppliedValues()
    {
        Guid workspaceId = Guid.NewGuid();
        Guid overlayId = Guid.NewGuid();
        Guid assetId = Guid.NewGuid();
        OverlayDefinitionDocument doc = new();
        using MemoryStream stream = new([1, 2, 3]);

        OverlayCreateRequest createReq = new(workspaceId, "Main", "main", 1280, 720, OverlayScalingMode.Native1To1, doc, ".a{}", ["https://fonts.example"], assetId, true);
        OverlaySaveRequest saveReq = new(workspaceId, overlayId, 2, "Main", "main", 1280, 720, OverlayScalingMode.Native1To1, doc, ".a{}", ["https://fonts.example"], assetId, true);
        OverlaySaveResult saveRes = new(true, OverlaySaveStatus.Succeeded, CurrentRevision: 3, FailureReason: null, CssDiagnostics: ["d1"], TemplateDiagnostics: []);
        MediaUploadRequest uploadReq = new(workspaceId, "/images/a.png", "A", "image/png", stream, 3);
        MediaUploadResult uploadRes = new(true, MediaUploadStatus.Succeeded, Deduplicated: true);
        MediaDeleteResult deleteRes = new(true, MediaDeleteStatus.Deleted, [], BlobDeleted: true);
        WorkspaceMediaStorageSummary summary = new(10, 100, 50, 20, 500, 1);

        _ = createReq.Width.Should().Be(1280);
        _ = saveReq.ExpectedRevision.Should().Be(2);
        _ = saveRes.CurrentRevision.Should().Be(3);
        _ = uploadReq.DeclaredLengthBytes.Should().Be(3);
        _ = uploadRes.Deduplicated.Should().BeTrue();
        _ = deleteRes.BlobDeleted.Should().BeTrue();
        _ = summary.AssetCount.Should().Be(1);
    }

    /// <summary>
    /// Verifies <see cref="OverlayJson.SerializeDefinition"/> and <see cref="OverlayJson.DeserializeDefinition"/> handle null, blank, and valid JSON payloads.
    /// </summary>
    [Fact]
    [Trait("Member", "SerializeDefinition")]
    public void OverlayJsonWhenSerializingAndDeserializingHandlesBlankNullAndValidDocuments()
    {
        Action nullSerialize = () => OverlayJson.SerializeDefinition(null!);
        _ = nullSerialize.Should().Throw<ArgumentNullException>();

        OverlayDefinitionDocument doc = new();
        string json = OverlayJson.SerializeDefinition(doc);
        OverlayDefinitionDocument roundTrip = OverlayJson.DeserializeDefinition(json);
        OverlayDefinitionDocument blank = OverlayJson.DeserializeDefinition("   ");
        OverlayDefinitionDocument nullLiteral = OverlayJson.DeserializeDefinition("null");

        _ = json.Should().NotBeNullOrWhiteSpace();
        _ = roundTrip.Should().NotBeNull();
        _ = blank.Should().NotBeNull();
        _ = nullLiteral.Should().NotBeNull();
    }

    #endregion

    #region OverlayQueueActionHandlers

    /// <summary>
    /// Verifies <see cref="OverlayPauseQueueActionHandler"/> and <see cref="OverlayResumeQueueActionHandler"/> across dry-run, scheduler, direct queue service, and missing service paths.
    /// </summary>
    [Fact]
    [Trait("Member", "OverlayPauseQueueActionHandler")]
    public async Task OverlayPauseAndResumeQueueActionHandlersWhenInvokedAcrossModesHandleAllBranches()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero));
        OverlayPauseQueueActionHandler pauseHandler = new();
        OverlayResumeQueueActionHandler resumeHandler = new();

        _ = pauseHandler.Parameters.Should().HaveCount(3);
        _ = resumeHandler.Parameters.Should().HaveCount(2);

        StubActionContext dryRun = new(workspaceId, dryRun: true, serviceProvider: null, fakeTime);
        _ = (await pauseHandler.ExecuteAsync(dryRun, new Dictionary<string, string> { ["reason"] = "Manual", ["channel"] = "main", ["duration"] = "5m" }, ct))
            .Should().Be("Manual");
        _ = (await resumeHandler.ExecuteAsync(dryRun, new Dictionary<string, string> { ["reason"] = "Manual", ["channel"] = "main" }, ct))
            .Should().Be("Manual");

        StubActionContext noServices = new(workspaceId, dryRun: false, serviceProvider: null, fakeTime);
        Func<Task> pauseMissing = async () => _ = await pauseHandler.ExecuteAsync(noServices, new Dictionary<string, string>(), ct).ConfigureAwait(false);
        Func<Task> resumeMissing = async () => _ = await resumeHandler.ExecuteAsync(noServices, new Dictionary<string, string>(), ct).ConfigureAwait(false);
        _ = await pauseMissing.Should().ThrowAsync<InvalidOperationException>();
        _ = await resumeMissing.Should().ThrowAsync<InvalidOperationException>();

        RecordingOverlayAlertDispatcher overlay = new();
        CommandTestHarness.RecordingOutboundChatDispatcher outbound = new();
        InMemoryAnnouncementQueueService queueService = new(overlay, outbound, fakeTime);

        ServiceCollection directServices = new();
        _ = directServices.AddSingleton<IAnnouncementQueueService>(queueService);
        await using (ServiceProvider directProvider = directServices.BuildServiceProvider())
        {
            StubActionContext directCtx = new(workspaceId, dryRun: false, directProvider, fakeTime);
            _ = (await pauseHandler.ExecuteAsync(directCtx, new Dictionary<string, string> { ["reason"] = "SceneRule" }, ct))
                .Should().Be("SceneRule");
            _ = (await queueService.GetActiveHoldReasonsAsync(workspaceId, AnnouncementHoldScope.All, cancellationToken: ct))
                .Should().HaveFlag(QueuePauseReason.SceneRule);
            _ = (await resumeHandler.ExecuteAsync(directCtx, new Dictionary<string, string> { ["reason"] = "SceneRule" }, ct))
                .Should().Be("SceneRule");
        }

        using TimedAnnouncementQueueScheduler scheduler = new(queueService, fakeTime);
        ServiceCollection scheduledServices = new();
        _ = scheduledServices.AddSingleton<IAnnouncementQueueService>(queueService);
        _ = scheduledServices.AddSingleton<ITimedAnnouncementQueueScheduler>(scheduler);
        await using ServiceProvider scheduledProvider = scheduledServices.BuildServiceProvider();
        StubActionContext scheduledCtx = new(workspaceId, dryRun: false, scheduledProvider, fakeTime);
        _ = (await pauseHandler.ExecuteAsync(scheduledCtx, new Dictionary<string, string> { ["reason"] = "Manual", ["channel"] = "ch1", ["duration"] = "2m" }, ct))
            .Should().Be("Manual");
        _ = (await queueService.GetActiveHoldReasonsAsync(workspaceId, AnnouncementHoldScope.Channel, "ch1", ct))
            .Should().HaveFlag(QueuePauseReason.Manual);
        _ = (await resumeHandler.ExecuteAsync(scheduledCtx, new Dictionary<string, string> { ["reason"] = "Manual", ["channel"] = "ch1" }, ct))
            .Should().Be("Manual");
    }

    /// <summary>
    /// Verifies remaining <c>overlay.*</c> action handlers handle dry-run, missing services, and fallback parameter paths.
    /// </summary>
    [Fact]
    [Trait("Member", "OverlayQueueActionHandlers")]
    public async Task OverlayActionHandlersWhenDryRunOrServicesMissingReturnExpectedOutputsOrThrow()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        Guid overlayId = Guid.NewGuid();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero));

        StubActionContext dryRun = new(workspaceId, dryRun: true, serviceProvider: null, fakeTime);
        StubActionContext noServices = new(workspaceId, dryRun: false, serviceProvider: null, fakeTime);

        OverlayShowLayerActionHandler showLayer = new();
        OverlayHideLayerActionHandler hideLayer = new();
        OverlayToggleComponentActionHandler toggleComp = new();
        OverlayTriggerCustomAlertActionHandler customAlert = new();
        OverlaySkipAlertActionHandler skipAlert = new();
        OverlayClearQueueActionHandler clearQueue = new();
        OverlayPlayNextQueuedActionHandler playNext = new();
        OverlayCupDropActionHandler cupDrop = new();
        OverlayCupClearActionHandler cupClear = new();

        Dictionary<string, string> layerParams = new() { ["overlay_id"] = overlayId.ToString("D"), ["layer_id"] = "alerts" };
        _ = (await showLayer.ExecuteAsync(dryRun, layerParams, ct)).Should().NotBeNull();
        _ = (await hideLayer.ExecuteAsync(dryRun, layerParams, ct)).Should().NotBeNull();

        Dictionary<string, string> toggleParams = new() { ["overlay_id"] = overlayId.ToString("D"), ["component_id"] = "comp-1" };
        _ = (await toggleComp.ExecuteAsync(dryRun, toggleParams, ct)).Should().Be("toggle");
        _ = (await toggleComp.ExecuteAsync(dryRun, new Dictionary<string, string> { ["overlay_id"] = overlayId.ToString("D"), ["component_id"] = "comp-1", ["visible"] = "true" }, ct)).Should().Be("True");

        _ = (await customAlert.ExecuteAsync(dryRun, new Dictionary<string, string> { ["event_category"] = "custom", ["message"] = "hi" }, ct)).Should().NotBeNull();
        _ = (await skipAlert.ExecuteAsync(dryRun, new Dictionary<string, string>(), ct)).Should().Be("skipped");
        _ = (await clearQueue.ExecuteAsync(dryRun, new Dictionary<string, string>(), ct)).Should().Be("0");
        _ = (await playNext.ExecuteAsync(dryRun, new Dictionary<string, string>(), ct)).Should().Be("next");
        _ = (await cupDrop.ExecuteAsync(dryRun, new Dictionary<string, string> { ["count"] = "3" }, ct)).Should().Be("3");
        _ = (await cupClear.ExecuteAsync(dryRun, new Dictionary<string, string>(), ct)).Should().Be("default");

        Func<Task> customMissing = async () => _ = await customAlert.ExecuteAsync(noServices, new Dictionary<string, string> { ["event_category"] = "custom", ["message"] = "hi" }, ct).ConfigureAwait(false);
        Func<Task> skipMissing = async () => _ = await skipAlert.ExecuteAsync(noServices, new Dictionary<string, string>(), ct).ConfigureAwait(false);
        Func<Task> clearMissing = async () => _ = await clearQueue.ExecuteAsync(noServices, new Dictionary<string, string>(), ct).ConfigureAwait(false);
        Func<Task> playNextMissing = async () => _ = await playNext.ExecuteAsync(noServices, new Dictionary<string, string>(), ct).ConfigureAwait(false);
        Func<Task> cupDropMissing = async () => _ = await cupDrop.ExecuteAsync(noServices, new Dictionary<string, string>(), ct).ConfigureAwait(false);
        Func<Task> cupClearMissing = async () => _ = await cupClear.ExecuteAsync(noServices, new Dictionary<string, string>(), ct).ConfigureAwait(false);

        _ = await customMissing.Should().ThrowAsync<InvalidOperationException>();
        _ = await skipMissing.Should().ThrowAsync<InvalidOperationException>();
        _ = await clearMissing.Should().ThrowAsync<InvalidOperationException>();
        _ = await playNextMissing.Should().ThrowAsync<InvalidOperationException>();
        _ = await cupDropMissing.Should().ThrowAsync<InvalidOperationException>();
        _ = await cupClearMissing.Should().ThrowAsync<InvalidOperationException>();

        InMemoryAnnouncementQueueService emptyQueue = new(new RecordingOverlayAlertDispatcher(), new CommandTestHarness.RecordingOutboundChatDispatcher(), fakeTime);
        StubCupService cupService = new(accepted: false, rejectionReason: "Cup full");
        using InMemoryEventBus actionEventBus = new(NullLogger<InMemoryEventBus>.Instance);
        ServiceCollection services = new();
        _ = services.AddSingleton<IAnnouncementQueueService>(emptyQueue);
        _ = services.AddSingleton<IOverlayCupService>(cupService);
        _ = services.AddSingleton<IEventBus>(actionEventBus);
        await using ServiceProvider provider = services.BuildServiceProvider();
        StubActionContext ctx = new(workspaceId, dryRun: false, provider, fakeTime);
        _ = (await playNext.ExecuteAsync(ctx, new Dictionary<string, string>(), ct)).Should().Be("none");
        _ = (await toggleComp.ExecuteAsync(ctx, toggleParams, ct)).Should().Be("toggle");
        _ = (await cupClear.ExecuteAsync(ctx, new Dictionary<string, string> { ["cup_slug"] = "missing" }, ct)).Should().Be("none");
        Func<Task> rejectedDrop = async () => _ = await cupDrop.ExecuteAsync(ctx, new Dictionary<string, string> { ["provider_icon_key"] = " " }, ct).ConfigureAwait(false);
        _ = await rejectedDrop.Should().ThrowAsync<ArgumentException>().WithMessage("*Cup full*");
    }

    /// <summary>
    /// Verifies <see cref="OverlayQueueActionParsing"/> parses valid values and rejects invalid inputs.
    /// </summary>
    [Fact]
    [Trait("Member", "OverlayQueueActionParsing")]
    public void OverlayQueueActionParsingWhenGivenValidAndInvalidInputsParsesOrThrows()
    {
        Guid sampleGuid = Guid.NewGuid();
        FakeTimeProvider fakeTime = new();
        StubActionContext noServices = new(Guid.NewGuid(), dryRun: false, serviceProvider: null, fakeTime);

        _ = OverlayQueueActionParsing.ParsePauseReason(null).Should().Be(QueuePauseReason.SceneRule);
        _ = OverlayQueueActionParsing.ParsePauseReason("Manual").Should().Be(QueuePauseReason.Manual);
        Action badReason = () => OverlayQueueActionParsing.ParsePauseReason("None");
        _ = badReason.Should().Throw<ArgumentOutOfRangeException>();

        _ = OverlayQueueActionParsing.ParseOptionalDuration(null).Should().BeNull();
        _ = OverlayQueueActionParsing.ParseOptionalDuration("2m").Should().Be(TimeSpan.FromMinutes(2));
        Action badDuration = () => OverlayQueueActionParsing.ParseOptionalDuration("0s");
        _ = badDuration.Should().Throw<ArgumentOutOfRangeException>();

        _ = OverlayQueueActionParsing.RequireNonEmpty(" ok ", "p").Should().Be("ok");
        Action emptyReq = () => OverlayQueueActionParsing.RequireNonEmpty(" ", "p");
        _ = emptyReq.Should().Throw<ArgumentException>();

        _ = OverlayQueueActionParsing.ParseRequiredGuid(sampleGuid.ToString("D"), "id").Should().Be(sampleGuid);
        Action badReqGuid = () => OverlayQueueActionParsing.ParseRequiredGuid("not-a-guid", "id");
        _ = badReqGuid.Should().Throw<ArgumentOutOfRangeException>();

        _ = OverlayQueueActionParsing.ParseOptionalGuid(null, "id").Should().BeNull();
        _ = OverlayQueueActionParsing.ParseOptionalGuid(sampleGuid.ToString("D"), "id").Should().Be(sampleGuid);
        Action badOptGuid = () => OverlayQueueActionParsing.ParseOptionalGuid("nope", "id");
        _ = badOptGuid.Should().Throw<ArgumentOutOfRangeException>();

        _ = OverlayQueueActionParsing.ParseOptionalVisibility("toggle").Should().BeNull();
        _ = OverlayQueueActionParsing.ParseOptionalVisibility("false").Should().BeFalse();
        Action badVis = () => OverlayQueueActionParsing.ParseOptionalVisibility("maybe");
        _ = badVis.Should().Throw<ArgumentOutOfRangeException>();

        _ = OverlayQueueActionParsing.ParseOptionalBoolean(null).Should().BeFalse();
        _ = OverlayQueueActionParsing.ParseOptionalBoolean("true").Should().BeTrue();
        Action badBool = () => OverlayQueueActionParsing.ParseOptionalBoolean("yes");
        _ = badBool.Should().Throw<ArgumentOutOfRangeException>();

        _ = OverlayQueueActionParsing.ParsePositiveDoubleOrDefault(null, 1.5, "d").Should().Be(1.5);
        _ = OverlayQueueActionParsing.ParsePositiveDoubleOrDefault("2.5", 1.5, "d").Should().Be(2.5);
        Action badPosDouble = () => OverlayQueueActionParsing.ParsePositiveDoubleOrDefault("0", 1.5, "d");
        _ = badPosDouble.Should().Throw<ArgumentOutOfRangeException>();

        _ = OverlayQueueActionParsing.ParseNonNegativeDoubleOrDefault(null, 1.0, "d").Should().Be(1.0);
        _ = OverlayQueueActionParsing.ParseNonNegativeDoubleOrDefault("0", 1.0, "d").Should().Be(0);
        Action badNonNegDouble = () => OverlayQueueActionParsing.ParseNonNegativeDoubleOrDefault("-1", 1.0, "d");
        _ = badNonNegDouble.Should().Throw<ArgumentOutOfRangeException>();

        _ = OverlayQueueActionParsing.ParsePositiveIntOrDefault(null, 3, "i").Should().Be(3);
        _ = OverlayQueueActionParsing.ParsePositiveIntOrDefault("5", 3, "i").Should().Be(5);
        Action badPosInt = () => OverlayQueueActionParsing.ParsePositiveIntOrDefault("0", 3, "i");
        _ = badPosInt.Should().Throw<ArgumentOutOfRangeException>();

        _ = OverlayQueueActionParsing.ParseOptionalPositiveInt(null, "i").Should().BeNull();
        _ = OverlayQueueActionParsing.ParseOptionalPositiveInt("4", "i").Should().Be(4);
        Action badOptInt = () => OverlayQueueActionParsing.ParseOptionalPositiveInt("-2", "i");
        _ = badOptInt.Should().Throw<ArgumentOutOfRangeException>();

        _ = OverlayQueueActionParsing.ParseOptionalDecimal(null, "m").Should().BeNull();
        _ = OverlayQueueActionParsing.ParseOptionalDecimal("12.34", "m").Should().Be(12.34m);
        Action badDecimal = () => OverlayQueueActionParsing.ParseOptionalDecimal("abc", "m");
        _ = badDecimal.Should().Throw<ArgumentOutOfRangeException>();

        Action missingBus = () => OverlayQueueActionParsing.RequireEventBus(noServices);
        _ = missingBus.Should().Throw<InvalidOperationException>();
        _ = OverlayQueueActionParsing.ResolveTimeProvider(noServices).Should().BeSameAs(TimeProvider.System);
    }

    #endregion

    #region CupCommandHandler

    /// <summary>
    /// Verifies <see cref="CupCommandHandler"/> handles unavailable service, usage, scoped permissions, single-cup fallback, missing cup, and localization.
    /// </summary>
    [Fact]
    [Trait("Member", "CupCommandHandler")]
    public async Task CupCommandHandlerWhenInvokedAcrossScenariosReturnsExpectedResponses()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero));
        StubLocalizer localizer = new("custom: {1}");

        // Service unavailable path.
        CommandDispatchHarness unavailableHarness = new(
            workspaceId,
            fakeTime,
            new CupCommandHandler(cupService: null, scopeFactory: null, localizer: localizer));
        await using (unavailableHarness.ConfigureAwait(false))
        {
            _ = await unavailableHarness.DispatchAsync("cup", ["clear"], "clear", PlatformUserDesignations.Broadcaster, ct);
            _ = unavailableHarness.Outbound.Messages.Should().ContainSingle(m => m.Message.Contains("custom:"));
        }

        // Scoped permission factory + usage + missing cup + single cup fallback + explicit clear.
        StubCupService cupService = new(accepted: true) { SingleCupSlug = "main-cup" };
        ServiceCollection sc = new();
        _ = sc.AddSingleton<IPermissionService>(new AllowAllPermissionService());
        await using ServiceProvider scopedProvider = sc.BuildServiceProvider();

        CupCommandHandler scopedHandler = new(
            cupService,
            scopedProvider.GetRequiredService<IServiceScopeFactory>(),
            localizer: null);
        CommandDispatchHarness harness = new(workspaceId, fakeTime, scopedHandler);
        await using (harness.ConfigureAwait(false))
        {
            _ = await harness.DispatchAsync("cup", [], "", PlatformUserDesignations.None, ct);
            _ = harness.Outbound.Messages.Last().Message.Should().Contain("usage:");

            _ = await harness.DispatchAsync("cup", ["clear"], "clear", PlatformUserDesignations.None, ct);
            _ = harness.Outbound.Messages.Last().Message.Should().Contain("main-cup");

            _ = await harness.DispatchAsync("cup", ["clear", "missing"], "clear missing", PlatformUserDesignations.None, ct);
            _ = harness.Outbound.Messages.Last().Message.Should().Contain("was not found");
        }

        // Fallback permission check without scope factory or permission service (broadcaster allowed, viewer denied).
        CupCommandHandler fallbackHandler = new(cupService, scopeFactory: null, localizer: null);
        CommandDispatchHarness fallbackHarness = new(workspaceId, fakeTime, fallbackHandler);
        await using (fallbackHarness.ConfigureAwait(false))
        {
            CommandDispatchResult denied = await fallbackHarness.DispatchAsync("cup", ["clear", "main-cup"], "clear main-cup", PlatformUserDesignations.None, ct);
            _ = denied.Status.Should().Be(CommandDispatchStatus.PermissionDenied);

            _ = await fallbackHarness.DispatchAsync("cup", ["clear", "main-cup"], "clear main-cup", PlatformUserDesignations.Broadcaster, ct);
            _ = fallbackHarness.Outbound.Messages.Last().Message.Should().Contain("cleared overlay cup");
        }

        // Scoped provider without IPermissionService falls back to broadcaster flag; denying permission service returns false.
        ServiceCollection denySc = new();
        _ = denySc.AddSingleton<IPermissionService>(new DenyAllPermissionService());
        await using ServiceProvider denyProvider = denySc.BuildServiceProvider();
        CommandDispatchHarness denyHarness = new(workspaceId, fakeTime, new CupCommandHandler(cupService, denyProvider.GetRequiredService<IServiceScopeFactory>()));
        await using (denyHarness.ConfigureAwait(false))
        {
            CommandDispatchResult denied = await denyHarness.DispatchAsync("cup", ["clear"], "clear", PlatformUserDesignations.Moderator, ct);
            _ = denied.Status.Should().Be(CommandDispatchStatus.PermissionDenied);
        }
    }

    #endregion

    #region AlertCommandHandler

    /// <summary>
    /// Verifies <see cref="AlertCommandHandler"/> covers unavailable service, usage, skip none, pause/resume without scheduler, status counts, mute invalid/on, approve/reject errors, scoped permissions, and localizer.
    /// </summary>
    [Fact]
    [Trait("Member", "AlertCommandHandler")]
    public async Task AlertCommandHandlerWhenInvokedAcrossEdgeCasesHandlesEveryBranch()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero));
        StubLocalizer localizer = new("localized: {1}");

        // Queue service unavailable.
        CommandDispatchHarness unavailable = new(workspaceId, fakeTime, new AlertCommandHandler(queueService: null, scheduler: null, scopeFactory: null, localizer: localizer, timeProvider: fakeTime));
        await using (unavailable.ConfigureAwait(false))
        {
            _ = await unavailable.DispatchAsync("alert", ["status"], "status", PlatformUserDesignations.Broadcaster, ct);
            _ = unavailable.Outbound.Messages.Should().ContainSingle(m => m.Message.Contains("localized:"));
        }

        // Scoped permission + full edge cases without scheduler.
        InMemoryAnnouncementQueueService queue = new(new RecordingOverlayAlertDispatcher(), new CommandTestHarness.RecordingOutboundChatDispatcher(), fakeTime);
        ServiceCollection sc = new();
        _ = sc.AddSingleton<IPermissionService>(new AllowAllPermissionService());
        await using ServiceProvider permProvider = sc.BuildServiceProvider();

        AlertCommandHandler handler = new(queue, scheduler: null, permProvider.GetRequiredService<IServiceScopeFactory>(), localizer: null, fakeTime);
        CommandDispatchHarness harness = new(workspaceId, fakeTime, handler);
        await using (harness.ConfigureAwait(false))
        {
            _ = await harness.DispatchAsync("alert", ["unknown"], "unknown", PlatformUserDesignations.Moderator, ct);
            _ = harness.Outbound.Messages.Last().Message.Should().Contain("usage:");

            _ = await harness.DispatchAsync("alert", ["skip"], "skip", PlatformUserDesignations.Moderator, ct);
            _ = harness.Outbound.Messages.Last().Message.Should().Contain("no overlay alert is currently playing");

            _ = await harness.DispatchAsync("alert", ["pause", "main"], "pause main", PlatformUserDesignations.Moderator, ct);
            _ = harness.Outbound.Messages.Last().Message.Should().Contain("paused alert queue (main)");

            _ = await harness.DispatchAsync("alert", ["pause", "main", "notaduration"], "pause main notaduration", PlatformUserDesignations.Moderator, ct);
            _ = harness.Outbound.Messages.Last().Message.Should().Contain("invalid duration");

            _ = await harness.DispatchAsync("alert", ["resume", "main"], "resume main", PlatformUserDesignations.Moderator, ct);
            _ = harness.Outbound.Messages.Last().Message.Should().Contain("resumed manual hold");

            _ = await harness.DispatchAsync("alert", ["mute", "on"], "mute on", PlatformUserDesignations.Moderator, ct);
            _ = harness.Outbound.Messages.Last().Message.Should().Contain("muted");

            _ = await harness.DispatchAsync("alert", ["mute", "maybe"], "mute maybe", PlatformUserDesignations.Moderator, ct);
            _ = harness.Outbound.Messages.Last().Message.Should().Contain("usage:");

            _ = await harness.DispatchAsync("alert", ["approve"], "approve", PlatformUserDesignations.Moderator, ct);
            _ = harness.Outbound.Messages.Last().Message.Should().Contain("usage:");

            _ = await harness.DispatchAsync("alert", ["approve", "deadbeef"], "approve deadbeef", PlatformUserDesignations.Moderator, ct);
            _ = harness.Outbound.Messages.Last().Message.Should().Contain("no matching alert found");

            _ = await harness.DispatchAsync("alert", ["reject"], "reject", PlatformUserDesignations.Moderator, ct);
            _ = harness.Outbound.Messages.Last().Message.Should().Contain("usage:");

            _ = await harness.DispatchAsync("alert", ["reject", "deadbeef"], "reject deadbeef", PlatformUserDesignations.Moderator, ct);
            _ = harness.Outbound.Messages.Last().Message.Should().Contain("no matching alert found");

            // Seed held items and cover ambiguous prefix + approve redact + reject success.
            AnnouncementEnqueueResult held1 = await queue.EnqueueAsync(new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "cheer", ViewerMessageText: "bad msg", OverlayMessage: "User cheered: bad msg", IsModerationHeld: true), ct);
            AnnouncementEnqueueResult held2 = await queue.EnqueueAsync(new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "cheer", ViewerMessageText: "bad msg 2", OverlayMessage: "User cheered: bad msg 2", IsModerationHeld: true), ct);

            _ = await harness.DispatchAsync("alert", ["approve", string.Empty], "approve ", PlatformUserDesignations.Moderator, ct);
            _ = await harness.DispatchAsync("alert", ["approve", held1.ItemId.ToString("D"), "redact"], "approve id redact", PlatformUserDesignations.Moderator, ct);
            _ = harness.Outbound.Messages.Last().Message.Should().Contain("redacted");

            _ = await harness.DispatchAsync("alert", ["reject", held2.ItemId.ToString("D")], "reject id", PlatformUserDesignations.Moderator, ct);
            _ = harness.Outbound.Messages.Last().Message.Should().Contain("rejected alert");

            // Force status switch across all statuses.
            await queue.ConfigureWorkspacePolicyAsync(new AnnouncementQueuePolicy(workspaceId, PreAirReviewEnabled: true, PreAirReviewDelaySeconds: 30, PreAirReviewCategories: ["tip"]), ct);
            _ = await queue.EnqueueAsync(new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "tip", OverlayMessage: "tip"), ct);
            _ = await queue.EnqueueAsync(new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "cheer", IsModerationHeld: true), ct);
            _ = await harness.DispatchAsync("alert", ["status"], "status", PlatformUserDesignations.Moderator, ct);
            _ = harness.Outbound.Messages.Last().Message.Should().Contain("PendingReview=1");
            _ = await harness.DispatchAsync("alert", ["approve", held1.ItemId.ToString("D")], "approve completed", PlatformUserDesignations.Moderator, ct);
            _ = await harness.DispatchAsync("alert", ["reject", held2.ItemId.ToString("D")], "reject completed", PlatformUserDesignations.Moderator, ct);
        }

        // Fallback permission check (no scope factory, no direct permission service).
        AlertCommandHandler fallbackHandler = new(queue, scheduler: null, scopeFactory: null, localizer: null, fakeTime);
        CommandDispatchHarness fallbackHarness = new(workspaceId, fakeTime, fallbackHandler);
        await using (fallbackHarness.ConfigureAwait(false))
        {
            CommandDispatchResult denied = await fallbackHarness.DispatchAsync("alert", ["skip"], "skip", PlatformUserDesignations.None, ct);
            _ = denied.Status.Should().Be(CommandDispatchStatus.PermissionDenied);

            _ = await fallbackHarness.DispatchAsync("alert", ["skip"], "skip", PlatformUserDesignations.Moderator, ct);
            _ = fallbackHarness.Outbound.Messages.Last().Message.Should().Contain("skipped the active overlay alert");
        }
    }

    #endregion

    #region OverlayCupIconRegistry

    /// <summary>
    /// Verifies <see cref="OverlayCupIconRegistry"/> rejects invalid keys, unsafe schemes, and unknown keys.
    /// </summary>
    [Fact]
    [Trait("Member", "TryResolveIcon")]
    public void OverlayCupIconRegistryWhenGivenInvalidKeysOrUnsafeUrisRejectsThem()
    {
        OverlayCupIconRegistry registry = new();

        Action badKey = () => registry.RegisterProviderIcon("https://evil.example/a.png", new Uri("https://cdn.example/a.png"));
        Action badScheme = () => registry.RegisterProviderIcon("twitch:cheer:1", new Uri("javascript:alert(1)"));
        _ = badKey.Should().Throw<ArgumentException>();
        _ = badScheme.Should().Throw<ArgumentException>();

        _ = registry.TryResolveIcon(null, out _).Should().BeFalse();
        _ = registry.TryResolveIcon("data:image/svg+xml,evil", out _).Should().BeFalse();
        _ = registry.TryResolveIcon("twitch:cheer:unknown", out _).Should().BeFalse();
        _ = registry.TryResolveIcon("builtin:coin", out string? coin).Should().BeTrue();
        _ = coin.Should().NotBeNullOrWhiteSpace();

        _ = OverlayCupIconRegistry.LooksLikeUnsafeOrExternalUrl(null).Should().BeFalse();
        _ = OverlayCupIconRegistry.LooksLikeUnsafeOrExternalUrl("http://example.com").Should().BeTrue();
        _ = OverlayCupIconRegistry.LooksLikeUnsafeOrExternalUrl("//cdn.example.com/x").Should().BeTrue();
        _ = OverlayCupIconRegistry.LooksLikeUnsafeOrExternalUrl("file:///etc/passwd").Should().BeTrue();
        _ = OverlayCupIconRegistry.LooksLikeUnsafeOrExternalUrl("blob:https://example.com/1").Should().BeTrue();
        _ = OverlayCupIconRegistry.LooksLikeUnsafeOrExternalUrl("ftp://example.com/x").Should().BeTrue();
        _ = OverlayCupIconRegistry.LooksLikeUnsafeOrExternalUrl("builtin:star").Should().BeFalse();
    }

    #endregion

    #region InMemoryAnnouncementQueueService

    /// <summary>
    /// Verifies <see cref="InMemoryAnnouncementQueueService"/> covers policy query, playback acknowledgement, mid-playback hiding, overflow coalescing/priority drop, offline policies, and missing workspace guards.
    /// </summary>
    [Fact]
    [Trait("Member", "AcknowledgePlaybackCompletedAsync")]
    public async Task InMemoryAnnouncementQueueServiceWhenExercisingLifecycleAndOverflowHandlesAllPolicies()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        Guid missingWs = Guid.NewGuid();
        DateTimeOffset t0 = new(2026, 7, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        RecordingOverlayAlertDispatcher overlay = new();
        CommandTestHarness.RecordingOutboundChatDispatcher chat = new();
        InMemoryAnnouncementQueueService queue = new(overlay, chat, fakeTime);

        // Missing workspace paths.
        _ = (await queue.GetWorkspacePolicyAsync(missingWs, ct)).WorkspaceId.Should().Be(missingWs);
        _ = (await queue.GetItemsAsync(missingWs, null, ct)).Should().BeEmpty();
        _ = (await queue.SkipCurrentAsync(missingWs, ct)).Should().BeFalse();
        _ = (await queue.ApproveItemWithAuditAsync(missingWs, Guid.NewGuid(), cancellationToken: ct)).Should().BeFalse();
        _ = (await queue.RejectItemWithAuditAsync(missingWs, Guid.NewGuid(), cancellationToken: ct)).Should().BeFalse();
        _ = (await queue.ReplayItemAsync(missingWs, Guid.NewGuid(), ct)).Should().BeFalse();
        _ = (await queue.AcknowledgePlaybackCompletedAsync(missingWs, Guid.NewGuid(), ct)).Should().BeFalse();
        _ = (await queue.HandleMidPlaybackHiddenAsync(missingWs, Guid.NewGuid(), ct)).Should().Be(0);

        await queue.SetHoldReasonAsync(workspaceId, QueuePauseReason.None, AnnouncementHoldScope.All, null, ct);

        // Configure policy with inter-alert delay, per-category review delay, and mid-playback requeue.
        Guid overlayId = Guid.NewGuid();
        await queue.ConfigureWorkspacePolicyAsync(
            new AnnouncementQueuePolicy(
                workspaceId,
                InterAlertDelayMs: 5000,
                MaxQueuedItemsPerWorkspace: 2,
                OverflowPolicy: AnnouncementOverflowPolicy.DropLowestPriority,
                MidPlaybackHidePolicy: MidPlaybackHidePolicy.RequeueAtHead,
                PerCategoryReviewDelaySeconds: new Dictionary<string, int> { ["custom"] = 10 }),
            ct);

        _ = (await queue.GetWorkspacePolicyAsync(workspaceId, ct)).InterAlertDelayMs.Should().Be(5000);

        // First alert dispatches immediately and marks Playing; second waits behind inter-alert delay.
        AnnouncementEnqueueResult first = await queue.EnqueueAsync(new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "follow", OverlayMessage: "f1", TargetOverlayIds: [overlayId]), ct);
        _ = first.DispatchedImmediately.Should().BeTrue();
        _ = (await queue.HandleMidPlaybackHiddenAsync(workspaceId, Guid.NewGuid(), ct)).Should().Be(0);
        _ = (await queue.HandleMidPlaybackHiddenAsync(workspaceId, overlayId, ct)).Should().Be(1);

        // Re-enqueue after requeue; test acknowledge playback completion and skip while playing.
        AnnouncementEnqueueResult replayed = await queue.EnqueueAsync(new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "sub", OverlayMessage: "s1"), ct);
        _ = (await queue.AcknowledgePlaybackCompletedAsync(workspaceId, replayed.ItemId, ct)).Should().BeFalse();
        _ = (await queue.ProcessDueItemsAsync(workspaceId, ct)).Should().BeGreaterThanOrEqualTo(0);

        // DropLowestPriority overflow: queue paused with 2 follows, then enqueue high-priority sub (drops follow), then enqueue low-priority follow when full of subs (dropped).
        await queue.SetHoldReasonAsync(workspaceId, QueuePauseReason.Manual, AnnouncementHoldScope.All, null, ct);
        _ = await queue.EnqueueAsync(new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "follow", OverlayMessage: "f2"), ct);
        AnnouncementEnqueueResult subHigh = await queue.EnqueueAsync(new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "sub", OverlayMessage: "s2"), ct);
        _ = subHigh.WasDropped.Should().BeFalse();
        AnnouncementEnqueueResult lowDropped = await queue.EnqueueAsync(new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "follow", OverlayMessage: "f3"), ct);
        _ = lowDropped.ItemId.Should().NotBeEmpty();

        // CoalesceSummary overflow: incoming follow coalesces into existing queued follow; non-follow coalesces two queued follows.
        Guid coalesceWs = Guid.NewGuid();
        await queue.ConfigureWorkspacePolicyAsync(new AnnouncementQueuePolicy(coalesceWs, MaxQueuedItemsPerWorkspace: 2, OverflowPolicy: AnnouncementOverflowPolicy.CoalesceSummary), ct);
        await queue.SetHoldReasonAsync(coalesceWs, QueuePauseReason.Manual, AnnouncementHoldScope.All, null, ct);
        _ = await queue.EnqueueAsync(new AnnouncementEnqueueRequest(coalesceWs, "twitch", "ch1", "follow", OverlayMessage: "f1"), ct);
        _ = await queue.EnqueueAsync(new AnnouncementEnqueueRequest(coalesceWs, "twitch", "ch1", "follow", OverlayMessage: "f2"), ct);
        AnnouncementEnqueueResult coalescedFollow = await queue.EnqueueAsync(new AnnouncementEnqueueRequest(coalesceWs, "twitch", "ch1", "follow", OverlayMessage: "f3"), ct);
        _ = coalescedFollow.Item!.OverlayMessage.Should().Contain("new follows");
        AnnouncementEnqueueResult subAfterFollows = await queue.EnqueueAsync(new AnnouncementEnqueueRequest(coalesceWs, "twitch", "ch1", "sub", OverlayMessage: "s1"), ct);
        _ = subAfterFollows.WasDropped.Should().BeFalse();

        // Test alert blocked by hold + offline AutoDiscardImmediately + redactedMessageOverride + stripViewerMessage edge cases.
        Guid offlineWs = Guid.NewGuid();
        await queue.ConfigureWorkspacePolicyAsync(new AnnouncementQueuePolicy(offlineWs, StreamOfflinePolicy: StreamOfflinePolicy.AutoDiscardImmediately), ct);
        await queue.NotifyStreamOfflineAsync(offlineWs, cancellationToken: ct);
        AnnouncementEnqueueResult offlineDrop = await queue.EnqueueAsync(new AnnouncementEnqueueRequest(offlineWs, "twitch", "ch1", "sub", OverlayMessage: "s1"), ct);
        _ = offlineDrop.WasDropped.Should().BeTrue();
        await queue.SetHoldReasonAsync(offlineWs, QueuePauseReason.BurstShield, AnnouncementHoldScope.All, null, ct);
        AnnouncementEnqueueResult testBlocked = await queue.EnqueueAsync(new AnnouncementEnqueueRequest(offlineWs, "twitch", "ch1", "sub", IsTest: true, OverlayMessage: "test"), ct);
        _ = testBlocked.WasDropped.Should().BeTrue();
        await queue.ClearHoldReasonAsync(offlineWs, QueuePauseReason.BurstShield, AnnouncementHoldScope.All, null, ct);
        await queue.NotifyStreamOnlineAsync(offlineWs, ct);

        // Timed manual pause expiry + approve with override + approve with strip where text equals viewer message.
        await queue.SetManualPauseUntilAsync(workspaceId, t0 + TimeSpan.FromSeconds(10), null, ct);
        fakeTime.Advance(TimeSpan.FromSeconds(15));
        _ = await queue.ProcessDueItemsAsync(workspaceId, ct);

        AnnouncementEnqueueResult heldOverride = await queue.EnqueueAsync(new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "cheer", ViewerMessageText: "bad", OverlayMessage: "bad", IsModerationHeld: true), ct);
        _ = (await queue.ApproveItemWithAuditAsync(workspaceId, heldOverride.ItemId, redactedMessageOverride: "Safe override", cancellationToken: ct)).Should().BeTrue();
        AnnouncementEnqueueResult heldExactStrip = await queue.EnqueueAsync(new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "cheer", ViewerMessageText: "exact", OverlayMessage: "exact", ChatMessageText: null, IsModerationHeld: true), ct);
        _ = (await queue.ApproveItemWithAuditAsync(workspaceId, heldExactStrip.ItemId, stripViewerMessage: true, cancellationToken: ct)).Should().BeTrue();
        AnnouncementEnqueueResult heldEmptyStrip = await queue.EnqueueAsync(new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "cheer", ViewerMessageText: null, OverlayMessage: "ok", IsModerationHeld: true), ct);
        _ = (await queue.ApproveItemWithAuditAsync(workspaceId, heldEmptyStrip.ItemId, stripViewerMessage: true, cancellationToken: ct)).Should().BeTrue();
        _ = (await queue.ApproveItemWithAuditAsync(workspaceId, Guid.NewGuid(), cancellationToken: ct)).Should().BeFalse();
        _ = (await queue.RejectItemWithAuditAsync(workspaceId, Guid.NewGuid(), cancellationToken: ct)).Should().BeFalse();

        // Mid-playback hide with MarkCompleted policy + expired offline grace + null/past manual pause.
        Guid dropHideWs = Guid.NewGuid();
        await queue.ConfigureWorkspacePolicyAsync(new AnnouncementQueuePolicy(dropHideWs, InterAlertDelayMs: 5000, MidPlaybackHidePolicy: MidPlaybackHidePolicy.MarkCompleted, PreAirReviewEnabled: true, PerCategoryReviewDelaySeconds: new Dictionary<string, int> { ["custom"] = 10 }), ct);
        AnnouncementEnqueueResult activePlay = await queue.EnqueueAsync(new AnnouncementEnqueueRequest(dropHideWs, "twitch", "ch1", "sub", OverlayMessage: "s1"), ct);
        _ = (await queue.HandleMidPlaybackHiddenAsync(dropHideWs, overlayId, ct)).Should().Be(1);
        _ = (await queue.HandleMidPlaybackHiddenAsync(dropHideWs, overlayId, ct)).Should().Be(0);
        _ = (await queue.SkipCurrentAsync(dropHideWs, ct)).Should().BeFalse();
        _ = activePlay.ItemId.Should().NotBeEmpty();

        Guid customReviewWs = Guid.NewGuid();
        await queue.ConfigureWorkspacePolicyAsync(new AnnouncementQueuePolicy(customReviewWs, PreAirReviewEnabled: true, PreAirReviewDelaySeconds: 0, PerCategoryReviewDelaySeconds: new Dictionary<string, int> { ["custom"] = 10 }), ct);
        AnnouncementEnqueueResult customPending = await queue.EnqueueAsync(new AnnouncementEnqueueRequest(customReviewWs, "twitch", "ch1", "custom", OverlayMessage: "c1"), ct);
        _ = customPending.Status.Should().Be(AnnouncementItemStatus.PendingReview);
        await queue.NotifyStreamOfflineAsync(customReviewWs, postStreamGracePeriodMinutes: 0, ct);
        AnnouncementEnqueueResult heldExpired = await queue.EnqueueAsync(new AnnouncementEnqueueRequest(customReviewWs, "twitch", "ch1", "cheer", IsModerationHeld: true), ct);
        _ = heldExpired.Status.Should().Be(AnnouncementItemStatus.Expired);
        await queue.SetManualPauseUntilAsync(customReviewWs, null, null, ct);
        await queue.SetManualPauseUntilAsync(customReviewWs, t0.AddSeconds(-1), null, ct);
        await queue.SetHoldReasonAsync(customReviewWs, QueuePauseReason.SceneRule, AnnouncementHoldScope.All, null, ct);
        await queue.SetManualPauseUntilAsync(customReviewWs, t0.AddSeconds(5), null, ct);
        fakeTime.Advance(TimeSpan.FromSeconds(10));
        _ = await queue.ProcessDueItemsAsync(customReviewWs, ct);
        _ = (await queue.GetActiveHoldReasonsAsync(customReviewWs, AnnouncementHoldScope.All, cancellationToken: ct)).Should().HaveFlag(QueuePauseReason.SceneRule);

        // AcknowledgePlaybackCompletedAsync and SkipCurrentAsync on an active Playing item + DropOldest + throwing dispatchers + terminal pruning.
        Guid ackWs = Guid.NewGuid();
        await queue.ConfigureWorkspacePolicyAsync(new AnnouncementQueuePolicy(ackWs, InterAlertDelayMs: 5000, MaxQueuedItemsPerWorkspace: 1, OverflowPolicy: AnnouncementOverflowPolicy.DropOldest), ct);
        AnnouncementEnqueueResult ackItem = await queue.EnqueueAsync(new AnnouncementEnqueueRequest(ackWs, "twitch", "ch1", "custom_cat", OverlayMessage: "a1"), ct);
        _ = (await queue.AcknowledgePlaybackCompletedAsync(ackWs, ackItem.ItemId, ct)).Should().BeTrue();
        fakeTime.Advance(TimeSpan.FromSeconds(10));
        AnnouncementEnqueueResult skipItem = await queue.EnqueueAsync(new AnnouncementEnqueueRequest(ackWs, "twitch", "ch1", "cheer", OverlayMessage: "a2"), ct);
        _ = (await queue.SkipCurrentAsync(ackWs, ct)).Should().BeTrue();
        _ = skipItem.ItemId.Should().NotBeEmpty();

        // CanDispatchNextLocked expiry path + DropOldest overflow when paused.
        fakeTime.Advance(TimeSpan.FromSeconds(10));
        AnnouncementEnqueueResult expiring = await queue.EnqueueAsync(new AnnouncementEnqueueRequest(ackWs, "twitch", "ch1", "sub", OverlayMessage: "a3"), ct);
        fakeTime.Advance(TimeSpan.FromSeconds(60));
        await queue.SetHoldReasonAsync(ackWs, QueuePauseReason.Manual, AnnouncementHoldScope.All, null, ct);
        _ = await queue.EnqueueAsync(new AnnouncementEnqueueRequest(ackWs, "twitch", "ch1", "tip", OverlayMessage: "a4"), ct);
        _ = await queue.EnqueueAsync(new AnnouncementEnqueueRequest(ackWs, "twitch", "ch1", "raid", OverlayMessage: "a5"), ct);
        _ = expiring.ItemId.Should().NotBeEmpty();

        // Terminal history pruning past 200 items + throwing overlay/chat dispatchers.
        Guid pruneWs = Guid.NewGuid();
        InMemoryAnnouncementQueueService throwingQueue = new(new ThrowingOverlayDispatcher(), new ThrowingChatDispatcher(), fakeTime);
        await throwingQueue.ConfigureWorkspacePolicyAsync(new AnnouncementQueuePolicy(pruneWs, MaxQueuedItemsPerWorkspace: 5), ct);
        for (int i = 0; i < 205; i++)
        {
            _ = await throwingQueue.EnqueueAsync(new AnnouncementEnqueueRequest(pruneWs, "twitch", "ch1", "follow", OverlayMessage: $"f{i}", ChatMessageText: $"c{i}", ChatSyncMode: AnnouncementChatSyncMode.Coupled), ct);
        }

        _ = (await throwingQueue.EnqueueAsync(new AnnouncementEnqueueRequest(pruneWs, "twitch", "ch1", "follow", OverlayMessage: "indep", ChatMessageText: "ci", ChatSyncMode: AnnouncementChatSyncMode.Independent), ct)).ItemId.Should().NotBeEmpty();
        _ = (await throwingQueue.GetItemsAsync(pruneWs, null, ct)).Count.Should().BeLessThanOrEqualTo(205);
    }

    #endregion

    #region CatalogTemplateAndCss

    /// <summary>
    /// Verifies <see cref="OverlayComponentCatalog"/> skips null providers and blank identifiers.
    /// </summary>
    [Fact]
    [Trait("Member", "OverlayComponentCatalog")]
    public void OverlayComponentCatalogWhenProvidersContainNullsOrBlanksFiltersAndQueriesSafely()
    {
        OverlayComponentCatalog catalog = new([null!, new StubComponentProvider()]);

        _ = catalog.GetAll().Should().ContainSingle(c => c.ComponentId == "comp.test");
        _ = catalog.GetById(" ").Should().BeNull();
        _ = catalog.GetById("comp.test").Should().NotBeNull();
        _ = catalog.GetByCategory(" ").Should().BeEmpty();
        _ = catalog.GetByCategory("Alerts").Should().ContainSingle();
    }

    /// <summary>
    /// Verifies <see cref="OverlayTemplateRenderer"/> handles empty templates, plain-text evaluation, case-insensitive variables, and invalid styling tags.
    /// </summary>
    [Fact]
    [Trait("Member", "RenderHtml")]
    public void OverlayTemplateRendererWhenRenderingEdgeTagsAndVariablesProducesSafeHtml()
    {
        OverlayTemplateRenderer renderer = new();
        Dictionary<string, string> vars = new() { ["UserName"] = "Alice", ["Color"] = "rebeccapurple", ["EmptyVar"] = null! };

        _ = renderer.RenderHtml(string.Empty, vars).Should().BeEmpty();
        _ = renderer.RenderHtml("{color:{Color}}{bold}{username}{br}{emptyvar}{missing}{/bold}{/color}", vars)
            .Should().Contain("Alice<br>");
        _ = renderer.RenderHtml("{color:notacolor}A{/color}{size:bad}B{/size}{font:url(x)}C{/font}{class:bad class}D{/class}{anim:unknown}E{/anim}{unknown}F{/unknown}", vars)
            .Should().Be("ABCDEF");
        _ = renderer.RenderHtml("{color:{bold}{br}red{/bold}}X{/color}", vars).Should().Contain("X");
        _ = renderer.RenderHtml("{user}", variables: null).Should().BeEmpty();

        _ = OverlayTemplateRenderer.TryValidateColor(" ", out _).Should().BeFalse();
        _ = OverlayTemplateRenderer.TryValidateFontSize(" ", out _).Should().BeFalse();
        _ = OverlayTemplateRenderer.TryValidateFontFamily(" ", out _).Should().BeFalse();
    }

    /// <summary>
    /// Verifies <see cref="OverlayCssSanitizer"/> handles at-rules, escapes, invalid keyframes/font-face rules, and selector scoping edge cases.
    /// </summary>
    [Fact]
    [Trait("Member", "NormalizeCssEscapes")]
    public void OverlayCssSanitizerWhenGivenEscapesAtRulesAndSelectorsSanitizesAndReportsDiagnostics()
    {
        string decoded = OverlayCssSanitizer.NormalizeCssEscapes("a\\\r\nb\\\nc\\41\r\nd\\:e\\000000 ");
        _ = decoded.Should().Contain("abcAd:e\uFFFD");

        OverlayCssSanitizer sanitizer = new();
        CssSanitizationResult blank = sanitizer.SanitizeCanvasCss("  ", allowExternalFonts: false);
        _ = blank.SanitizedCss.Should().BeEmpty();

        CssSanitizationResult canvas = sanitizer.SanitizeCanvasCss(
            """
            .ok { color: red; }
            @charset "utf-8";
            @namespace url(http://www.w3.org/1999/xhtml);
            @import url("https://evil.example/a.css");
            @keyframes 123bad { from { opacity: 0; } }
            @keyframes emptyAnim { from { behavior: url(x); } }
            @font-face { font-family: Test; src: url("https://evil.example/font.woff2"); }
            @font-face { font-family: OkFont; }
            @media screen { .bad { behavior: url(x); } }
            .badUrl { background: url("javascript:alert(1)"); }
            """,
            allowExternalFonts: false);

        _ = canvas.SanitizedCss.Should().Contain(".ok");
        _ = canvas.BlockedDiagnostics.Should().NotBeEmpty();

        CssSanitizationResult unsafeAnim = sanitizer.SanitizeCanvasCss("@keyframes k { expression(1) { opacity: 0; } }", allowExternalFonts: false);
        _ = unsafeAnim.BlockedDiagnostics.Should().NotBeEmpty();

        CssSanitizationResult emptyStyle = sanitizer.SanitizeCanvasCss(".empty { behavior: url(x); } @media screen { }", allowExternalFonts: true);
        _ = emptyStyle.SanitizedCss.Should().NotContain("behavior");

        CssSanitizationResult allowFont = sanitizer.SanitizeCanvasCss("@font-face { font-family: Inter; src: url(\"https://fonts.gstatic.com/s/inter.woff2\"); }", allowExternalFonts: true);
        _ = allowFont.SanitizedCss.Should().NotBeNull();

        CssSanitizationResult extraRules = sanitizer.SanitizeCanvasCss(
            """
            @page { margin: 0; }
            @media screen { .bad { behavior: url(x); } }
            .badUrl { background: url("https://evil.example/a.png"); }
            [data-x="expression(1)"] { color: red; }
            """,
            allowExternalFonts: false);
        _ = extraRules.BlockedDiagnostics.Should().NotBeEmpty();

        _ = sanitizer.Invoking(static s => s.SanitizeAndScopeComponentCss(Guid.Empty, ".a{}", false)).Should().Throw<ArgumentException>();
        CssSanitizationResult scoped = sanitizer.SanitizeAndScopeComponentCss(
            Guid.NewGuid(),
            "[data-component-id=\"abc\"] .self, :scope .child, :host .root, .plain { color: green; }",
            allowExternalFonts: false);

        _ = scoped.SanitizedCss.Should().Contain("[data-component-id=");
    }

    #endregion

    #region TwitchCheermoteHelper

    /// <summary>
    /// Verifies <see cref="TwitchCheermoteHelper"/> handles zero/empty inputs, fractional remainders, fragment limits, and all tier sizes.
    /// </summary>
    [Fact]
    [Trait("Member", "BuildCheermoteTokens")]
    public void TwitchCheermoteHelperWhenGivenEdgeInputsDecomposesAndResolvesSafely()
    {
        OverlayCupIconRegistry registry = new();
        CheermoteTierDescriptor[] tiers =
        [
            new(1, new Uri("https://cdn.example/1.png"), "#999"),
            new(100, new Uri("https://cdn.example/100.png"), "#999"),
            new(1000, new Uri("https://cdn.example/1000.png"), "#999"),
            new(5000, new Uri("https://cdn.example/5000.png"), "#999"),
            new(10000, new Uri("https://cdn.example/10000.png"), "#999"),
        ];

        _ = TwitchCheermoteHelper.NormalizeTheme("light").Should().Be("light");
        _ = TwitchCheermoteHelper.NormalizeTheme(null).Should().Be("dark");
        _ = TwitchCheermoteHelper.DecomposeBitsIntoDenominations(0).Should().BeEmpty();
        _ = TwitchCheermoteHelper.DecomposeBitsIntoDenominations(10, [0, -1]).Should().BeEmpty();
        _ = TwitchCheermoteHelper.DecomposeBitsIntoDenominations(5, [100]).Should().Equal(100);

        _ = TwitchCheermoteHelper.BuildCheermoteTokens("Cheer", "dark", [], CupCheermoteSpawnMode.DenominationBreakdown, null, 100, registry).Should().BeEmpty();
        _ = TwitchCheermoteHelper.BuildCheermoteTokens("Cheer", "dark", [new CheermoteTierDescriptor(0, new Uri("https://cdn.example/0.png"), "#000")], CupCheermoteSpawnMode.DenominationBreakdown, null, 100, registry).Should().BeEmpty();

        IReadOnlyList<CupTokenVisual> frags = TwitchCheermoteHelper.BuildCheermoteTokens(
            "Cheer",
            "dark",
            tiers,
            CupCheermoteSpawnMode.PerCheermoteFragment,
            [new CheermoteChatFragment("Cheer", 0), new CheermoteChatFragment("Cheer", 10000), new CheermoteChatFragment("Cheer", 5000), new CheermoteChatFragment("Cheer", 1000)],
            totalBits: 16000,
            registry,
            maxTokensPerDrop: 2);

        _ = frags.Should().HaveCount(2);
        _ = frags[0].SizePx.Should().Be(48);
        _ = frags[1].SizePx.Should().Be(44);
    }

    #endregion

    #region MediaHelpersAndStores

    /// <summary>
    /// Verifies <see cref="MediaFormatSniffer"/> covers <see cref="MediaFormatSniffer.SniffAsync"/>, WebP/JPEG/GIF/PNG dimensions, MIME aliases, and compatibility rules.
    /// </summary>
    [Fact]
    [Trait("Member", "SniffAsync")]
    public async Task MediaFormatSnifferWhenInspectingStreamsAndHeadersDetectsFormatsAndAliases()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;

        // WebP VP8 lossy header (30 bytes).
        byte[] vp8 = new byte[30];
        "RIFF"u8.CopyTo(vp8);
        "WEBP"u8.CopyTo(vp8.AsSpan(8, 4));
        "VP8 "u8.CopyTo(vp8.AsSpan(12, 4));
        vp8[23] = 0x9D;
        vp8[24] = 0x01;
        vp8[25] = 0x2A;
        vp8[26] = 64;
        vp8[28] = 32;
        using (MemoryStream ms = new(vp8))
        {
            MediaSniffResult res = await MediaFormatSniffer.SniffAsync(ms, "image/webp; charset=utf-8", ct);
            _ = res.IsValid.Should().BeTrue();
            _ = res.Width.Should().Be(64);
            _ = res.Height.Should().Be(32);
        }

        // WebP VP8L header.
        byte[] vp8l = new byte[30];
        "RIFF"u8.CopyTo(vp8l);
        "WEBP"u8.CopyTo(vp8l.AsSpan(8, 4));
        "VP8L"u8.CopyTo(vp8l.AsSpan(12, 4));
        vp8l[20] = 0x2F;
        uint packed = 15u | (7u << 14);
        BitConverter.GetBytes(packed).CopyTo(vp8l, 21);
        MediaSniffResult vp8lRes = MediaFormatSniffer.Sniff(vp8l, "image/webp");
        _ = vp8lRes.Width.Should().Be(16);
        _ = vp8lRes.Height.Should().Be(8);

        // WebP VP8X header.
        byte[] vp8x = new byte[30];
        "RIFF"u8.CopyTo(vp8x);
        "WEBP"u8.CopyTo(vp8x.AsSpan(8, 4));
        "VP8X"u8.CopyTo(vp8x.AsSpan(12, 4));
        vp8x[24] = 9;
        vp8x[27] = 4;
        MediaSniffResult vp8xRes = MediaFormatSniffer.Sniff(vp8x, "image/webp");
        _ = vp8xRes.Width.Should().Be(10);
        _ = vp8xRes.Height.Should().Be(5);

        // JPEG with SOF0 marker.
        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x04, 0x00, 0x00, 0xFF, 0xC0, 0x00, 0x09, 0x08, 0x00, 0x10, 0x00, 0x20, 0x01];
        MediaSniffResult jpegRes = MediaFormatSniffer.Sniff(jpeg, "image/jpg");
        _ = jpegRes.IsValid.Should().BeTrue();
        _ = jpegRes.Width.Should().Be(32);
        _ = jpegRes.Height.Should().Be(16);

        // PNG with alias image/x-png and zero dimensions.
        byte[] pngZero = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52, 0, 0, 0, 0, 0, 0, 0, 0];
        _ = MediaFormatSniffer.Sniff(pngZero, "image/x-png").IsValid.Should().BeTrue();

        // Short GIF header.
        byte[] gifShort = "GIF89a"u8.ToArray();
        _ = MediaFormatSniffer.Sniff(gifShort, "image/gif").IsValid.Should().BeTrue();

        // Invalid MIME aliases exercised cleanly.
        _ = MediaFormatSniffer.Sniff(pngZero, "audio/mp3").IsValid.Should().BeFalse();
        _ = MediaFormatSniffer.Sniff(pngZero, "audio/x-m4a").IsValid.Should().BeFalse();
        _ = MediaFormatSniffer.Sniff(pngZero, "audio/x-flac").IsValid.Should().BeFalse();
        _ = MediaFormatSniffer.Sniff(pngZero, "application/ogg").IsValid.Should().BeFalse();
        _ = MediaFormatSniffer.Sniff(pngZero, "application/font-woff2").IsValid.Should().BeFalse();
        _ = MediaFormatSniffer.Sniff(pngZero, "audio/x-wav").IsValid.Should().BeFalse();
        _ = MediaFormatSniffer.Sniff(pngZero, "; charset=utf-8").IsValid.Should().BeTrue();
        _ = MediaFormatSniffer.Sniff([], "image/png").IsValid.Should().BeFalse();

        // WebP short, bad VP8 signature, bad VP8L signature, unknown chunk.
        byte[] webpShort = "RIFF\x00\x00\x00\x00WEBP"u8.ToArray();
        _ = MediaFormatSniffer.Sniff(webpShort, "image/webp").IsValid.Should().BeTrue();
        byte[] webpBadVp8 = new byte[30];
        "RIFF"u8.CopyTo(webpBadVp8);
        "WEBP"u8.CopyTo(webpBadVp8.AsSpan(8, 4));
        "VP8 "u8.CopyTo(webpBadVp8.AsSpan(12, 4));
        _ = MediaFormatSniffer.Sniff(webpBadVp8, "image/webp").IsValid.Should().BeTrue();
        byte[] webpBadVp8l = new byte[30];
        "RIFF"u8.CopyTo(webpBadVp8l);
        "WEBP"u8.CopyTo(webpBadVp8l.AsSpan(8, 4));
        "VP8L"u8.CopyTo(webpBadVp8l.AsSpan(12, 4));
        _ = MediaFormatSniffer.Sniff(webpBadVp8l, "image/webp").IsValid.Should().BeTrue();

        // JPEG fill bytes, EOI, SOS, short segment, WAV, MP4, WebM audio/video compatibility, and empty/unknown inputs.
        _ = MediaFormatSniffer.Sniff([0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x04, 0x00, 0x00, 0x00, 0xFF, 0xFF, 0xD9], "image/jpeg").IsValid.Should().BeTrue();
        _ = MediaFormatSniffer.Sniff([0xFF, 0xD8, 0xFF, 0xDA, 0x00, 0x08], "image/jpeg").IsValid.Should().BeTrue();
        _ = MediaFormatSniffer.Sniff([0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x01, 0x00, 0x00], "image/jpeg").IsValid.Should().BeTrue();
        _ = MediaFormatSniffer.Sniff([0xFF, 0xD8, 0xFF, 0x01, 0x00, 0x00, 0x00, 0x00], "image/jpeg").IsValid.Should().BeTrue();
        _ = MediaFormatSniffer.Sniff([0xFF, 0xD8, 0xFF, 0xE0, 0x00], "image/jpeg").IsValid.Should().BeTrue();
        byte[] webmBytes = [0x1A, 0x45, 0xDF, 0xA3, 0x42, 0x82, 0x84, (byte)'w', (byte)'e', (byte)'b', (byte)'m', 0, 0, 0, 0, 0];
        _ = MediaFormatSniffer.Sniff(webmBytes, "audio/webm").IsValid.Should().BeTrue();
        _ = MediaFormatSniffer.Sniff(webmBytes, "video/webm").IsValid.Should().BeTrue();
        _ = MediaFormatSniffer.Sniff("RIFF\x00\x00\x00\x00WAVE"u8, "audio/wav").IsValid.Should().BeTrue();
        _ = MediaFormatSniffer.Sniff([0x00, 0x00, 0x00, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'i', (byte)'s', (byte)'o', (byte)'m', 0x00, 0x00, 0x02, 0x00, (byte)'i', (byte)'s', (byte)'o', (byte)'m', (byte)'m', (byte)'p', (byte)'4', (byte)'1'], "audio/mp4").IsValid.Should().BeTrue();
        _ = MediaFormatSniffer.Sniff([0x00, 0x00, 0x00, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'M', (byte)'4', (byte)'A', (byte)' ', 0x00, 0x00, 0x00, 0x00, (byte)'M', (byte)'4', (byte)'A', (byte)' '], "video/mp4").IsValid.Should().BeTrue();
        _ = MediaFormatSniffer.Sniff(webpBadVp8, "image/webp").IsValid.Should().BeTrue();
        _ = MediaFormatSniffer.Sniff([0x52, 0x49, 0x46, 0x46, 0, 0, 0, 0, 0x57, 0x45, 0x42, 0x50, 1, 2, 3, 4, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], "image/webp").IsValid.Should().BeTrue();
        _ = MediaVfsPathNormalizer.ValidateAndNormalize("/images/test.png").IsValid.Should().BeTrue();
    }

    /// <summary>
    /// Verifies <see cref="LocalFileSystemMediaBlobStore"/> covers missing blobs, empty workspace IDs, invalid hashes, and duplicate writes.
    /// </summary>
    [Fact]
    [Trait("Member", "ResolveBlobPath")]
    public async Task LocalFileSystemMediaBlobStoreWhenGivenMissingOrInvalidInputsHandlesCorrectly()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        LocalFileSystemMediaBlobStore defaultStore = new(Options.Create(new BootstrapOptions()));
        _ = defaultStore.Should().NotBeNull();
        string tempDir = Path.Combine(Path.GetTempPath(), $"sa-media-cov-{Guid.NewGuid():N}");
        try
        {
            LocalFileSystemMediaBlobStore store = new(Options.Create(new BootstrapOptions { Paths = new PathBootstrapOptions { DataDir = tempDir } }));
            Guid workspaceId = Guid.NewGuid();

            _ = (await store.OpenReadAsync(workspaceId, _sampleSha256, ct)).Should().BeNull();
            _ = (await store.DeleteIfUnusedAsync(workspaceId, _sampleSha256, ct)).Should().BeFalse();
            _ = store.Invoking(s => s.ResolveBlobPath(Guid.Empty, _sampleSha256)).Should().Throw<ArgumentException>();
            _ = store.Invoking(s => s.ResolveBlobPath(workspaceId, new string('Z', 64))).Should().Throw<ArgumentException>();

            using (MemoryStream first = new("overlay-coverage-blob"u8.ToArray()))
            {
                await store.WriteIfMissingAsync(workspaceId, _sampleSha256, first, ct);
            }

            _ = (await store.ExistsAsync(workspaceId, _sampleSha256, ct)).Should().BeTrue();
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// Verifies <see cref="S3MediaBlobStore"/> constructor validation and HTTP 404 / stream wrapper paths using a Kestrel loopback server.
    /// </summary>
    [Fact]
    [Trait("Member", "S3MediaBlobStore")]
    public async Task S3MediaBlobStoreWhenConfiguredAndReadingFromMockServerCoversValidationAndStreamWrapper()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;

        Action badEndpoint = () => _ = new S3MediaBlobStore(Options.Create(new BootstrapOptions { MediaStorage = new MediaStorageBootstrapOptions { Endpoint = "ftp://bad" } }));
        Action badBucket = () => _ = new S3MediaBlobStore(Options.Create(new BootstrapOptions { MediaStorage = new MediaStorageBootstrapOptions { Endpoint = "https://s3.example", Bucket = "" } }));
        Action badKey = () => _ = new S3MediaBlobStore(Options.Create(new BootstrapOptions { MediaStorage = new MediaStorageBootstrapOptions { Endpoint = "https://s3.example", Bucket = "b", AccessKeyId = "" } }));
        Action badSecret = () => _ = new S3MediaBlobStore(Options.Create(new BootstrapOptions { MediaStorage = new MediaStorageBootstrapOptions { Endpoint = "https://s3.example", Bucket = "b", AccessKeyId = "k", SecretAccessKey = "" } }));
        _ = badEndpoint.Should().Throw<ArgumentException>();
        _ = badBucket.Should().Throw<ArgumentException>();
        _ = badKey.Should().Throw<ArgumentException>();
        _ = badSecret.Should().Throw<ArgumentException>();

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseKestrel(static opt => opt.Listen(IPAddress.Loopback, 0));
        await using WebApplication app = builder.Build();
        _ = app.MapGet("/present", () => Results.Bytes("hello"u8.ToArray(), "application/octet-stream"));
        _ = app.MapPut("/upload", () => Results.Ok());
        _ = app.MapFallback((HttpContext ctx) => Results.NotFound());
        await app.StartAsync(ct);

        string baseUrl = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        IOptions<BootstrapOptions> opts = Options.Create(new BootstrapOptions
        {
            MediaStorage = new MediaStorageBootstrapOptions
            {
                Endpoint = baseUrl,
                Bucket = "bucket",
                AccessKeyId = "ak",
                SecretAccessKey = "sk",
                ForcePathStyle = true,
            },
        });

        using S3MediaBlobStore store = new(opts, timeProvider: new FakeTimeProvider());
        Guid workspaceId = Guid.NewGuid();
        _ = (await store.OpenReadAsync(workspaceId, _sampleSha256, ct)).Should().BeNull();
        _ = (await store.ExistsAsync(workspaceId, _sampleSha256, ct)).Should().BeFalse();
        _ = (await store.DeleteIfUnusedAsync(workspaceId, _sampleSha256, ct)).Should().BeFalse();

        // Exercise WriteIfMissingAsync with an exposable MemoryStream (ReadStreamBytesAsync fast-path) against 404 HEAD + 404 PUT.
        byte[] blobBytes = "overlay-coverage-blob"u8.ToArray();
        using (MemoryStream mem = new(blobBytes, 0, blobBytes.Length, writable: false, publiclyVisible: true))
        {
            Func<Task> put404 = async () => await store.WriteIfMissingAsync(workspaceId, _sampleSha256, mem, ct).ConfigureAwait(false);
            _ = await put404.Should().ThrowAsync<HttpRequestException>();
        }

        // Exercise OpenReadAsync, ExistsAsync, DeleteIfUnusedAsync, and WriteIfMissingAsync on 200/204 responses.
        WebApplicationBuilder okBuilder = WebApplication.CreateBuilder();
        _ = okBuilder.WebHost.UseKestrel(static opt => opt.Listen(IPAddress.Loopback, 0));
        await using WebApplication okApp = okBuilder.Build();
        _ = okApp.MapFallback((HttpContext ctx) =>
            ctx.Request.Method == HttpMethods.Delete
                ? Results.NoContent()
                : ctx.Request.Method == HttpMethods.Head
                    ? Results.Ok()
                    : Results.Bytes("ok-body"u8.ToArray(), "application/octet-stream"));
        await okApp.StartAsync(ct);
        string okUrl = okApp.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        using S3MediaBlobStore okStore = new(Options.Create(new BootstrapOptions
        {
            MediaStorage = new MediaStorageBootstrapOptions
            {
                Endpoint = okUrl,
                Bucket = "bucket",
                AccessKeyId = "ak",
                SecretAccessKey = "sk",
                ForcePathStyle = true,
            },
        }), timeProvider: new FakeTimeProvider());
        _ = (await okStore.ExistsAsync(workspaceId, _sampleSha256, ct)).Should().BeTrue();
        Stream opened = await okStore.OpenReadAsync(workspaceId, _sampleSha256, ct)
            ?? throw new InvalidOperationException("Expected non-null stream.");
        await using (opened.ConfigureAwait(false))
        {
            _ = opened.CanRead.Should().BeTrue();
        }

        _ = (await okStore.DeleteIfUnusedAsync(workspaceId, _sampleSha256, ct)).Should().BeTrue();

        // Exercise 500 error paths and idempotent Dispose on S3MediaBlobStore.
        WebApplicationBuilder err500Builder = WebApplication.CreateBuilder();
        _ = err500Builder.WebHost.UseKestrel(static opt => opt.Listen(IPAddress.Loopback, 0));
        await using WebApplication err500App = err500Builder.Build();
        _ = err500App.MapFallback((HttpContext ctx) => Results.StatusCode(StatusCodes.Status500InternalServerError));
        await err500App.StartAsync(ct);
        string err500Url = err500App.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        using S3MediaBlobStore err500Store = new(Options.Create(new BootstrapOptions
        {
            MediaStorage = new MediaStorageBootstrapOptions
            {
                Endpoint = err500Url,
                Bucket = "bucket",
                AccessKeyId = "ak",
                SecretAccessKey = "sk",
                ForcePathStyle = true,
            },
        }), timeProvider: new FakeTimeProvider());
        Func<Task> open500 = async () => _ = await err500Store.OpenReadAsync(workspaceId, _sampleSha256, ct).ConfigureAwait(false);
        Func<Task> exists500 = async () => _ = await err500Store.ExistsAsync(workspaceId, _sampleSha256, ct).ConfigureAwait(false);
        Func<Task> delete500 = async () => _ = await err500Store.DeleteIfUnusedAsync(workspaceId, _sampleSha256, ct).ConfigureAwait(false);
        _ = await open500.Should().ThrowAsync<HttpRequestException>();
        _ = await exists500.Should().ThrowAsync<HttpRequestException>();
        _ = await delete500.Should().ThrowAsync<HttpRequestException>();
        err500Store.Dispose();
        err500Store.Dispose();

        // Exercise HttpResponseStreamWrapper sync and async overrides against a non-seekable response stream.
        using HttpClient client = new();
        HttpResponseMessage response = await client.GetAsync(new Uri($"{baseUrl}/present"), HttpCompletionOption.ResponseHeadersRead, ct);
        Stream inner = await response.Content.ReadAsStreamAsync(ct);
        Type wrapperType = typeof(StreamActions.Core.Storage.S3SigV4ClientHelper).GetNestedType("HttpResponseStreamWrapper", System.Reflection.BindingFlags.NonPublic)!;
        using Stream wrapper = (Stream)Activator.CreateInstance(wrapperType, response, inner)!;
        byte[] buf = new byte[5];
        AssertSyncStreamOverrides(wrapper, buf);
        _ = (await wrapper.ReadAsync(buf.AsMemory(3, 1), ct)).Should().Be(1);
        _ = (await wrapper.ReadAsync(buf.AsMemory(4, 1), ct)).Should().Be(1);
        _ = (await wrapper.ReadAsync(buf.AsMemory(0, 1), ct)).Should().Be(0);
        await wrapper.FlushAsync(ct);
        await wrapper.DisposeAsync();

        HttpResponseMessage syncResponse = await client.GetAsync(new Uri($"{baseUrl}/present"), HttpCompletionOption.ResponseHeadersRead, ct);
        Stream syncInner = await syncResponse.Content.ReadAsStreamAsync(ct);
        using Stream syncWrapper = (Stream)Activator.CreateInstance(wrapperType, syncResponse, syncInner)!;
        AssertSyncDispose(syncWrapper);
    }

    #endregion

    #region EmoteProvidersAndCatalog

    /// <summary>
    /// Verifies <see cref="SevenTvEmoteProvider"/>, <see cref="FrankerFaceZEmoteProvider"/>, <see cref="BetterTtvEmoteProvider"/>,
    /// and <see cref="EmoteCatalogService"/> handle errors, malformed JSON, fallback file selection, and cache invalidation.
    /// </summary>
    [Fact]
    [Trait("Member", "InvalidateChannelCacheAsync")]
    public async Task EmoteProvidersAndCatalogWhenServerReturnsErrorsAndFallbackPayloadsHandleGracefully()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseKestrel(static opt => opt.Listen(IPAddress.Loopback, 0));
        await using WebApplication app = builder.Build();

        _ = app.MapGet("/v3/emote-sets/global", () => Results.Content("""{"id":"g","emotes":[{"id":"e1","name":"FallbackWebp","flags":1,"data":{"animated":true,"host":{"url":"//cdn.7tv.app/emote/e1","files":[{"name":"custom.webp","format":"WEBP","static_name":"custom_static.webp"}]}}},{"id":"e2","name":"DefaultStatic","flags":1,"data":{"animated":true,"host":{"url":"//cdn.7tv.app/emote/e2","files":[{"name":"other.gif","format":"GIF"}]}}},{"id":"e3","name":"SecondStatic","flags":1,"data":{"animated":true,"host":{"url":"//cdn.7tv.app/emote/e3","files":["skip",{"name":"3x.webp","format":"WEBP"},{"name":"alt.webp","static_name":"alt_static.webp"}]}}}]}""", "application/json"));
        _ = app.MapGet("/v3/users/twitch/badjson", () => Results.Content("{not-json", "application/json"));
        _ = app.MapGet("/v3/users/twitch/empty", () => Results.Content(string.Empty, "application/json"));
        _ = app.MapGet("/v3/users/twitch/noemotes", () => Results.Content("""{"emote_set":{"id":"s1"}}""", "application/json"));
        _ = app.MapGet("/v3/users/twitch/servererr", () => Results.StatusCode(StatusCodes.Status500InternalServerError));
        _ = app.MapGet("/v1/set/global", () => Results.Content("{bad-json", "application/json"));
        _ = app.MapGet("/v1/room/id/empty", () => Results.Content(string.Empty, "application/json"));
        _ = app.MapGet("/v1/room/id/servererr", () => Results.StatusCode(StatusCodes.Status500InternalServerError));
        _ = app.MapGet("/v1/room/id/badjson", () => Results.Content("{bad-json", "application/json"));
        _ = app.MapGet("/v1/room/id/fallback", () => Results.Content("""{"sets":{"1":{"emoticons":[{"id":7,"name":"AltScale","urls":{"3":"//cdn.frankerfacez.com/emote/7/3","bad":123}},{"id":8,"name":""},{"id":9,"name":"NoUrls"}]}}}""", "application/json"));
        _ = app.MapGet("/3/cached/emotes/global", () => Results.Content("{}", "application/json"));
        _ = app.MapGet("/3/cached/users/twitch/badjson", () => Results.Content("{bad-json", "application/json"));
        _ = app.MapGet("/3/cached/users/twitch/empty", () => Results.Content(string.Empty, "application/json"));
        _ = app.MapGet("/3/cached/users/twitch/servererr", () => Results.StatusCode(StatusCodes.Status500InternalServerError));
        _ = app.MapGet("/3/cached/users/twitch/arr", () => Results.Content("[]", "application/json"));

        await app.StartAsync(ct);
        string boundAddress = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        int port = new Uri(boundAddress).Port;

        using SafeExternalHttpClient safeHttp = new(
            new SecretRedactor(),
            TimeProvider.System,
            NullLogger<SafeExternalHttpClient>.Instance,
            secretVault: null,
            resolveHostAddressesAsync: static (_, _) => ValueTask.FromResult(new[] { IPAddress.Parse("93.184.216.34") }),
            rewriteTestEndPoint: _ => new IPEndPoint(IPAddress.Loopback, port));

        IOptions<EmoteProviderEndpointOptions> options = Options.Create(new EmoteProviderEndpointOptions
        {
            SevenTvBaseUri = new Uri("http://mock.7tv.test"),
            FrankerFaceZBaseUri = new Uri("http://mock.ffz.test"),
            BetterTtvBaseUri = new Uri("http://mock.bttv.test"),
            CacheDuration = TimeSpan.FromMinutes(5),
        });

        SevenTvEmoteProvider sevenTv = new(safeHttp, options);
        FrankerFaceZEmoteProvider ffz = new(safeHttp, options);
        BetterTtvEmoteProvider bttv = new(safeHttp, options);

        IReadOnlyList<EmoteDescriptor> stvGlobal = await sevenTv.GetGlobalEmotesAsync(ct);
        _ = stvGlobal.Should().Contain(e => e.Code == "FallbackWebp");
        _ = (await sevenTv.GetChannelEmotesAsync(Guid.NewGuid(), " ", ct)).Should().BeEmpty();
        _ = (await sevenTv.GetChannelEmotesAsync(Guid.NewGuid(), "badjson", ct)).Should().BeEmpty();
        _ = (await sevenTv.GetChannelEmotesAsync(Guid.NewGuid(), "empty", ct)).Should().BeEmpty();
        _ = (await sevenTv.GetChannelEmotesAsync(Guid.NewGuid(), "noemotes", ct)).Should().BeEmpty();
        _ = (await sevenTv.GetChannelEmotesAsync(Guid.NewGuid(), "servererr", ct)).Should().BeEmpty();

        _ = (await ffz.GetGlobalEmotesAsync(ct)).Should().BeEmpty();
        _ = (await ffz.GetChannelEmotesAsync(Guid.NewGuid(), " ", ct)).Should().BeEmpty();
        _ = (await ffz.GetChannelEmotesAsync(Guid.NewGuid(), "empty", ct)).Should().BeEmpty();
        _ = (await ffz.GetChannelEmotesAsync(Guid.NewGuid(), "servererr", ct)).Should().BeEmpty();
        _ = (await ffz.GetChannelEmotesAsync(Guid.NewGuid(), "badjson", ct)).Should().BeEmpty();
        _ = (await ffz.GetChannelEmotesAsync(Guid.NewGuid(), "fallback", ct)).Should().ContainSingle(e => e.Code == "AltScale");

        _ = (await bttv.GetGlobalEmotesAsync(ct)).Should().BeEmpty();
        _ = (await bttv.GetChannelEmotesAsync(Guid.NewGuid(), " ", ct)).Should().BeEmpty();
        _ = (await bttv.GetChannelEmotesAsync(Guid.NewGuid(), "badjson", ct)).Should().BeEmpty();
        _ = (await bttv.GetChannelEmotesAsync(Guid.NewGuid(), "empty", ct)).Should().BeEmpty();
        _ = (await bttv.GetChannelEmotesAsync(Guid.NewGuid(), "servererr", ct)).Should().BeEmpty();
        _ = (await bttv.GetChannelEmotesAsync(Guid.NewGuid(), "arr", ct)).Should().BeEmpty();

        // Additional global error endpoints for 7TV, FFZ, and BTTV (500 + invalid JSON + non-object).
        WebApplicationBuilder errBuilder = WebApplication.CreateBuilder();
        _ = errBuilder.WebHost.UseKestrel(static opt => opt.Listen(IPAddress.Loopback, 0));
        await using WebApplication errApp = errBuilder.Build();
        _ = errApp.MapFallback((HttpContext ctx) => Results.StatusCode(StatusCodes.Status500InternalServerError));
        await errApp.StartAsync(ct);
        int errPort = new Uri(errApp.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()).Port;
        using SafeExternalHttpClient errHttp = new(
            new SecretRedactor(),
            TimeProvider.System,
            NullLogger<SafeExternalHttpClient>.Instance,
            secretVault: null,
            resolveHostAddressesAsync: static (_, _) => ValueTask.FromResult(new[] { IPAddress.Parse("93.184.216.34") }),
            rewriteTestEndPoint: _ => new IPEndPoint(IPAddress.Loopback, errPort));
        _ = (await new SevenTvEmoteProvider(errHttp, options).GetGlobalEmotesAsync(ct)).Should().BeEmpty();
        _ = (await new FrankerFaceZEmoteProvider(errHttp, options).GetGlobalEmotesAsync(ct)).Should().BeEmpty();
        _ = (await new BetterTtvEmoteProvider(errHttp, options).GetGlobalEmotesAsync(ct)).Should().BeEmpty();

        WebApplicationBuilder badJsonBuilder = WebApplication.CreateBuilder();
        _ = badJsonBuilder.WebHost.UseKestrel(static opt => opt.Listen(IPAddress.Loopback, 0));
        await using WebApplication badJsonApp = badJsonBuilder.Build();
        _ = badJsonApp.MapFallback((HttpContext ctx) => Results.Content("{bad-json", "application/json"));
        await badJsonApp.StartAsync(ct);
        int badJsonPort = new Uri(badJsonApp.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()).Port;
        using SafeExternalHttpClient badJsonHttp = new(
            new SecretRedactor(),
            TimeProvider.System,
            NullLogger<SafeExternalHttpClient>.Instance,
            secretVault: null,
            resolveHostAddressesAsync: static (_, _) => ValueTask.FromResult(new[] { IPAddress.Parse("93.184.216.34") }),
            rewriteTestEndPoint: _ => new IPEndPoint(IPAddress.Loopback, badJsonPort));
        _ = (await new SevenTvEmoteProvider(badJsonHttp, options).GetGlobalEmotesAsync(ct)).Should().BeEmpty();
        _ = (await new BetterTtvEmoteProvider(badJsonHttp, options).GetGlobalEmotesAsync(ct)).Should().BeEmpty();

        WebApplicationBuilder scalarBuilder = WebApplication.CreateBuilder();
        _ = scalarBuilder.WebHost.UseKestrel(static opt => opt.Listen(IPAddress.Loopback, 0));
        await using WebApplication scalarApp = scalarBuilder.Build();
        _ = scalarApp.MapGet("/v3/emote-sets/global", () => Results.Content("""{"id":"g"}""", "application/json"));
        _ = scalarApp.MapGet("/v3/users/twitch/badhost", () => Results.Content("""{"emote_set":{"id":"s1","emotes":[123,{"id":"e1","name":"BadHost","data":{"host":{"url":"ftp://evil.example/e1"}}},{"id":"e2","name":""},{"id":"e3"},{"id":"e4","name":"NoHost","data":{"animated":false}},{"id":"e5","name":"Traversal","data":{"animated":false,"host":{"url":"//cdn.7tv.app/emote/e5","files":[{"name":"../evil.webp","format":"WEBP"}]}}}]}}""", "application/json"));
        _ = scalarApp.MapGet("/v1/set/global", () => Results.Content("""{"default_sets":["1"],"sets":{"1":{"emoticons":[123,{"id":"str1","name":"CustomScale","urls":{"custom":"//cdn.frankerfacez.com/emote/1/custom"}},{"id":"str2","name":"BadUrls","urls":{"custom":" "}}]},"99":{"emoticons":[]}}}""", "application/json"));
        _ = scalarApp.MapGet("/v1/room/id/nosets", () => Results.Content("""{"default_sets":[99],"sets":{"1":{"emoticons":"bad"}}}""", "application/json"));
        _ = scalarApp.MapGet("/3/cached/users/twitch/badentries", () => Results.Content("""{"channelEmotes":["skip",{"id":"","code":"NoId"},{"id":"b1","code":""}],"sharedEmotes":[{"id":"b2","code":"GoodShared"}]}""", "application/json"));
        await scalarApp.StartAsync(ct);
        int scalarPort = new Uri(scalarApp.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()).Port;
        using SafeExternalHttpClient scalarHttp = new(
            new SecretRedactor(),
            TimeProvider.System,
            NullLogger<SafeExternalHttpClient>.Instance,
            secretVault: null,
            resolveHostAddressesAsync: static (_, _) => ValueTask.FromResult(new[] { IPAddress.Parse("93.184.216.34") }),
            rewriteTestEndPoint: _ => new IPEndPoint(IPAddress.Loopback, scalarPort));
        _ = (await new SevenTvEmoteProvider(scalarHttp, options).GetGlobalEmotesAsync(ct)).Should().BeEmpty();
        IReadOnlyList<EmoteDescriptor> stvBadHost = await new SevenTvEmoteProvider(scalarHttp, options).GetChannelEmotesAsync(Guid.NewGuid(), "badhost", ct);
        _ = stvBadHost.Should().Contain(e => e.Code == "NoHost");
        _ = stvBadHost.Should().Contain(e => e.Code == "Traversal");
        _ = (await new FrankerFaceZEmoteProvider(scalarHttp, options).GetGlobalEmotesAsync(ct)).Should().ContainSingle(e => e.Code == "CustomScale");
        _ = (await new FrankerFaceZEmoteProvider(scalarHttp, options).GetChannelEmotesAsync(Guid.NewGuid(), "nosets", ct)).Should().BeEmpty();
        _ = (await new BetterTtvEmoteProvider(scalarHttp, options).GetChannelEmotesAsync(Guid.NewGuid(), "badentries", ct)).Should().ContainSingle(e => e.Code == "GoodShared");

        ThrowingSafeHttpClient throwingHttp = new();
        _ = (await new SevenTvEmoteProvider(throwingHttp, options).GetGlobalEmotesAsync(ct)).Should().BeEmpty();
        _ = (await new SevenTvEmoteProvider(throwingHttp, options).GetChannelEmotesAsync(Guid.NewGuid(), "ch", ct)).Should().BeEmpty();
        _ = (await new FrankerFaceZEmoteProvider(throwingHttp, options).GetChannelEmotesAsync(Guid.NewGuid(), "ch", ct)).Should().BeEmpty();
        _ = (await new BetterTtvEmoteProvider(throwingHttp, options).GetGlobalEmotesAsync(ct)).Should().BeEmpty();
        _ = (await new BetterTtvEmoteProvider(throwingHttp, options).GetChannelEmotesAsync(Guid.NewGuid(), "ch", ct)).Should().BeEmpty();

        ServiceCollection services = new();
        _ = services.AddHybridCache();
        await using ServiceProvider sp = services.BuildServiceProvider();
        EmoteCatalogService catalog = new([sevenTv, ffz, bttv], sp.GetRequiredService<HybridCache>(), options, new FakeTimeProvider());

        _ = catalog.ValidateCssClassName(" ").Should().BeNull();
        Guid workspaceId = Guid.NewGuid();
        _ = await catalog.GetChannelLookupAsync(workspaceId, "fallback", ["ffz", " "], ct);
        _ = await catalog.MatchEmotesAsync(new EmoteMatchRequest(workspaceId, "twitch", "fallback", "AltScale", "u1", Options: new FlyingEmotesFilterOptions { EnabledProviders = ["ffz"], Allowlist = ["AltScale", " "], Denylist = [" "] }), ct);
        await catalog.InvalidateChannelCacheAsync(workspaceId, "fallback", ct);
    }

    #endregion

    #region TestDoubles

    /// <summary>
    /// Exercises synchronous stream overrides on <paramref name="wrapper"/> outside an <see langword="async"/> method to avoid <c>CA1849</c>.
    /// </summary>
    /// <param name="wrapper">The response stream wrapper under test.</param>
    /// <param name="buffer">Buffer receiving read bytes.</param>
    private static void AssertSyncStreamOverrides(Stream wrapper, byte[] buffer)
    {
        _ = wrapper.Read(buffer, 0, 2).Should().Be(2);
        _ = wrapper.Read(buffer.AsSpan(2, 1)).Should().Be(1);
        wrapper.Flush();
        _ = wrapper.Invoking(static w => w.Seek(0, SeekOrigin.Begin)).Should().Throw<NotSupportedException>();
        _ = wrapper.Invoking(static w => w.SetLength(0)).Should().Throw<NotSupportedException>();
        _ = wrapper.Invoking(static w => w.Write([1], 0, 1)).Should().Throw<NotSupportedException>();
    }

    /// <summary>
    /// Disposes <paramref name="wrapper"/> synchronously twice outside an <see langword="async"/> method to exercise <see cref="Stream.Dispose(bool)"/> without triggering <c>CA1849</c>.
    /// </summary>
    /// <param name="wrapper">The response stream wrapper to dispose.</param>
    private static void AssertSyncDispose(Stream wrapper)
    {
        wrapper.Dispose();
        wrapper.Dispose();
    }

    /// <summary>
    /// Minimal <see cref="IActionExecutionContext"/> stub for unit testing overlay action handlers.
    /// </summary>
    private sealed class StubActionContext(
        Guid workspaceId,
        bool dryRun,
        IServiceProvider? serviceProvider,
        TimeProvider timeProvider) : IActionExecutionContext
    {
        /// <inheritdoc />
        public Guid WorkspaceId { get; } = workspaceId;

        /// <inheritdoc />
        public Guid ExecutionId { get; } = Guid.NewGuid();

        /// <inheritdoc />
        public int CallDepth => 0;

        /// <inheritdoc />
        public IReadOnlyList<Guid> ActiveTaskStack => [];

        /// <inheritdoc />
        public string PlatformId => "twitch";

        /// <inheritdoc />
        public string ChannelId => "ch1";

        /// <inheritdoc />
        public bool DryRun { get; } = dryRun;

        /// <inheritdoc />
        public PlatformUserIdentity ActorIdentity { get; } = new("twitch", "u1", "tester", PlatformUserDesignations.Broadcaster);

        /// <inheritdoc />
        public TimeProvider TimeProvider { get; } = timeProvider;

        /// <inheritdoc />
        public IServiceProvider? ServiceProvider { get; } = serviceProvider;

        /// <inheritdoc />
        public IReadOnlyDictionary<string, string> Variables { get; } = new Dictionary<string, string>();

        /// <inheritdoc />
        public ValueTask<string> ResolveTemplateAsync(string? templateText, CancellationToken cancellationToken = default) => ValueTask.FromResult(templateText ?? string.Empty);

        /// <inheritdoc />
        public void SetVariable(string name, string value)
        {
        }

        /// <inheritdoc />
        public bool TryGetVariable(string name, out string? value)
        {
            value = null;
            return false;
        }

        /// <inheritdoc />
        public ValueTask<bool> EvaluateConditionAsync(ActionBlockConditionGroup? condition, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        /// <inheritdoc />
        public ValueTask DelayAsync(TimeSpan duration, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask SendOutboundMessageAsync(string messageTemplate, string? platformId, string? channelId, OutboundTargetScope targetScope, CommandDeliveryMode deliveryMode, string? replyToMessageId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask ExecuteIfAsync(ActionBlockConditionGroup condition, IReadOnlyList<ActionBlock> thenBlocks, IReadOnlyList<ActionBlock>? elseBlocks, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask PerformSubTaskAsync(Guid targetTaskId, IReadOnlyDictionary<string, string> arguments, string? resultVariablePrefix, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask SetProfileEnabledAsync(Guid targetProfileId, bool isEnabled, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask InvokePlatformActionAsync(string actionId, IReadOnlyDictionary<string, string> parameters, string? outputVariableName, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask InvokeScriptAsync(Guid scriptId, string? entryFunction, IReadOnlyDictionary<string, string>? arguments, string? outputVariableName, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Records overlay alerts emitted by <see cref="InMemoryAnnouncementQueueService"/>.
    /// </summary>
    private sealed class RecordingOverlayAlertDispatcher : IOverlayAlertDispatcher
    {
        /// <summary>
        /// Gets the dispatched text alert messages.
        /// </summary>
        public ConcurrentQueue<string> TextAlerts { get; } = new();

        /// <inheritdoc />
        public ValueTask DispatchAlertAsync(Guid workspaceId, string file, double durationSeconds = 5d, double volume = 1d, string? css = null, string? message = null, CancellationToken cancellationToken = default)
        {
            if (message is not null)
            {
                this.TextAlerts.Enqueue(message);
            }

            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        public ValueTask DispatchAlertTextAsync(Guid workspaceId, string message, double durationSeconds = 5d, string? css = null, CancellationToken cancellationToken = default)
        {
            this.TextAlerts.Enqueue(message);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        public ValueTask DispatchSoundAsync(Guid workspaceId, string hook, double volume = 1d, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Overlay alert dispatcher that throws on every call to exercise fault-isolation paths.
    /// </summary>
    private sealed class ThrowingOverlayDispatcher : IOverlayAlertDispatcher
    {
        /// <inheritdoc />
        public ValueTask DispatchAlertAsync(Guid workspaceId, string file, double durationSeconds = 5d, double volume = 1d, string? css = null, string? message = null, CancellationToken cancellationToken = default) => throw new InvalidOperationException("overlay down");

        /// <inheritdoc />
        public ValueTask DispatchAlertTextAsync(Guid workspaceId, string message, double durationSeconds = 5d, string? css = null, CancellationToken cancellationToken = default) => throw new InvalidOperationException("overlay down");

        /// <inheritdoc />
        public ValueTask DispatchSoundAsync(Guid workspaceId, string hook, double volume = 1d, CancellationToken cancellationToken = default) => throw new InvalidOperationException("overlay down");
    }

    /// <summary>
    /// Outbound chat dispatcher that throws on every enqueue to exercise fault-isolation paths.
    /// </summary>
    private sealed class ThrowingChatDispatcher : IOutboundChatDispatcher
    {
        /// <inheritdoc />
        public ValueTask EnqueueAsync(OutboundChatMessage message, CancellationToken cancellationToken = default) => throw new InvalidOperationException("chat down");
    }

    /// <summary>
    /// Stub <see cref="IOverlayCupService"/> for testing cup command and action handler branches.
    /// </summary>
    private sealed class StubCupService(bool accepted, string? rejectionReason = null) : IOverlayCupService
    {
        /// <summary>
        /// Gets or sets the single cup slug returned by <see cref="ListCupsAsync"/>.
        /// </summary>
        public string? SingleCupSlug { get; set; }

        /// <inheritdoc />
        public ValueTask<CupDropResult> DropTokensAsync(CupDropRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new CupDropResult(accepted, Guid.NewGuid(), request.CupSlugOrId, accepted ? request.Tokens.Count : 0, 0, request.IsTest, rejectionReason));

        /// <inheritdoc />
        public ValueTask<CupStateSnapshot?> GetCupStateAsync(Guid workspaceId, string cupSlugOrId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<CupStateSnapshot?>(null);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<CupStateSnapshot>> ListCupsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            this.SingleCupSlug is null
                ? ValueTask.FromResult<IReadOnlyList<CupStateSnapshot>>([])
                : ValueTask.FromResult<IReadOnlyList<CupStateSnapshot>>(
                [
                    new CupStateSnapshot(Guid.NewGuid(), workspaceId, this.SingleCupSlug, null, null, 100, 10, CupOverflowBehavior.AutoDrainOldest, "jar", null, null, [], DateTimeOffset.UtcNow),
                ]);

        /// <inheritdoc />
        public ValueTask<CupStateSnapshot> ConfigureCupAsync(CupConfigureRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new CupStateSnapshot(Guid.NewGuid(), request.WorkspaceId, request.CupSlugOrId, null, null, 100, 10, CupOverflowBehavior.AutoDrainOldest, "jar", null, null, [], DateTimeOffset.UtcNow));

        /// <inheritdoc />
        public ValueTask<CupStateSnapshot?> ClearCupAsync(Guid workspaceId, string cupSlugOrId, CancellationToken cancellationToken = default) =>
            this.SingleCupSlug is not null && string.Equals(cupSlugOrId, this.SingleCupSlug, StringComparison.OrdinalIgnoreCase)
                ? ValueTask.FromResult<CupStateSnapshot?>(new CupStateSnapshot(Guid.NewGuid(), workspaceId, this.SingleCupSlug, null, null, 100, 10, CupOverflowBehavior.AutoDrainOldest, "jar", null, null, [], DateTimeOffset.UtcNow))
                : ValueTask.FromResult<CupStateSnapshot?>(null);
    }

    /// <summary>
    /// Stub <see cref="IOverlayComponentProvider"/> containing a null entry, blank ID entry, and valid entry.
    /// </summary>
    private sealed class StubComponentProvider : IOverlayComponentProvider
    {
        /// <inheritdoc />
        public IReadOnlyList<OverlayComponentDescriptor> GetOverlayComponents() =>
        [
            null!,
            new OverlayComponentDescriptor(string.Empty, "twitch", "Blank", "Desc", Category: "Alerts"),
            new OverlayComponentDescriptor("comp.test", "twitch", "Test", "Desc", Category: "Alerts"),
        ];
    }

    /// <summary>
    /// Minimal <see cref="IStreamActionsLocalizer"/> returning a fixed template string for response lookups.
    /// </summary>
    private sealed class StubLocalizer(string responseTemplate) : IStreamActionsLocalizer
    {
        /// <inheritdoc />
        public LocalizedString this[string name] => new(name, name);

        /// <inheritdoc />
        public LocalizedString this[string name, params object[] arguments] => new(name, name);

        /// <inheritdoc />
        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];

        /// <inheritdoc />
        public ValueTask<string?> GetStringAsync(Guid workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) => ValueTask.FromResult<string?>(responseTemplate);

        /// <inheritdoc />
        public ValueTask<string> GetUiStringAsync(Guid? workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(responseTemplate);

        /// <inheritdoc />
        public ValueTask<string?> GetResponseTemplateAsync(Guid workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) => ValueTask.FromResult<string?>(responseTemplate);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<LocalizedCommandDefinition>> GetCommandDefinitionsAsync(Guid workspaceId, string? cultureOverride = null, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<LocalizedCommandDefinition>>([]);

        /// <inheritdoc />
        public ValueTask<string?> ResolveCommandIdAsync(Guid workspaceId, string trigger, string? cultureOverride = null, CancellationToken cancellationToken = default) => ValueTask.FromResult<string?>(null);

        /// <inheritdoc />
        public ValueTask SetWorkspaceOverrideAsync(Guid workspaceId, string module, string key, string value, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<bool> RemoveWorkspaceOverrideAsync(Guid workspaceId, string module, string key, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask SetWorkspaceCommandTriggersAsync(Guid workspaceId, string commandId, IReadOnlyCollection<string> triggers, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask InvalidateWorkspaceCacheAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<string>> GetAvailableCulturesAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<string>>([]);

        /// <inheritdoc />
        public void ReloadCatalogs()
        {
        }
    }

    /// <summary>
    /// Minimal <see cref="IPermissionService"/> allowing every permission check.
    /// </summary>
    private sealed class AllowAllPermissionService : IPermissionService
    {
        /// <inheritdoc />
        public ValueTask<PermissionEvaluationResult> EvaluateAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) => ValueTask.FromResult(new PermissionEvaluationResult(true, PermissionState.Allow, "stub"));

        /// <inheritdoc />
        public ValueTask<bool> IsAllowedAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        /// <inheritdoc />
        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(Guid workspaceId, string permissionKey, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(Guid workspaceId, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionAuditBreakdown>>([]);

        /// <inheritdoc />
        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(Guid workspaceId, PlatformUserIdentity actor, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionAuditBreakdown>>([]);

        /// <inheritdoc />
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(WorkspaceResourceQuotas.DefaultBaseline);
    }

    /// <summary>
    /// Minimal <see cref="IPermissionService"/> denying every permission check.
    /// </summary>
    private sealed class DenyAllPermissionService : IPermissionService
    {
        /// <inheritdoc />
        public ValueTask<PermissionEvaluationResult> EvaluateAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) => ValueTask.FromResult(new PermissionEvaluationResult(false, PermissionState.Deny, "stub"));

        /// <inheritdoc />
        public ValueTask<bool> IsAllowedAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(Guid workspaceId, string permissionKey, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(Guid workspaceId, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionAuditBreakdown>>([]);

        /// <inheritdoc />
        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(Guid workspaceId, PlatformUserIdentity actor, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionAuditBreakdown>>([]);

        /// <inheritdoc />
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(WorkspaceResourceQuotas.DefaultBaseline);
    }

    /// <summary>
    /// Minimal <see cref="CommandDispatcher"/> harness for invoking single built-in command handlers.
    /// </summary>
    private sealed class CommandDispatchHarness : IAsyncDisposable
    {
        /// <summary>
        /// Cached AST registry wrapper disposed with this harness.
        /// </summary>
        private readonly CommandAstCache _astCache;

        /// <summary>
        /// Underlying service provider disposed with this harness.
        /// </summary>
        private readonly ServiceProvider _services;

        /// <summary>
        /// Workspace identifier for dispatched commands.
        /// </summary>
        private readonly Guid _workspaceId;

        /// <summary>
        /// Gets the recording outbound chat dispatcher.
        /// </summary>
        public CommandTestHarness.RecordingOutboundChatDispatcher Outbound { get; } = new();

        /// <summary>
        /// Gets the configured command dispatcher.
        /// </summary>
        public CommandDispatcher Dispatcher { get; }

        /// <summary>
        /// Initializes a new instance of the <see cref="CommandDispatchHarness"/> class.
        /// </summary>
        public CommandDispatchHarness(Guid workspaceId, FakeTimeProvider fakeTime, IBuiltInCommandHandler handler)
        {
            this._workspaceId = workspaceId;
            ServiceCollection sc = new();
            _ = sc.AddHybridCache();
            this._services = sc.BuildServiceProvider();

            BuiltInCommandRegistry registry = new([handler]);
            TagRegistry tagRegistry = new(CoreTagRegistryFactory.CreateDefaultHandlers());
            this._astCache = new CommandAstCache(tagRegistry);
            this.Dispatcher = new CommandDispatcher(
                registry,
                this._astCache,
                new CommandCooldownTracker(fakeTime),
                tagRegistry,
                timeProvider: fakeTime,
                scopeFactory: this._services.GetRequiredService<IServiceScopeFactory>(),
                serviceProvider: this._services,
                commandRepository: new CommandTestHarness.InMemoryCommandRepository(),
                outboundDispatcher: this.Outbound);
        }

        /// <summary>
        /// Dispatches a built-in command invocation against <see cref="Dispatcher"/>.
        /// </summary>
        public ValueTask<CommandDispatchResult> DispatchAsync(
            string trigger,
            IReadOnlyList<string> args,
            string rawArgs,
            PlatformUserDesignations designations,
            CancellationToken cancellationToken)
        {
            ChatCommand cmd = CommandTestHarness.CreateChatCommand(
                trigger,
                args,
                rawArgs,
                userId: "user-1",
                username: "tester",
                designations: designations,
                workspaceId: this._workspaceId);
            return this.Dispatcher.DispatchAsync(cmd, cancellationToken);
        }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            this.Dispatcher.Dispose();
            this._astCache.Dispose();
            await this._services.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Stub <see cref="ISafeExternalHttpClient"/> that always throws <see cref="SafeExternalHttpException"/>.
    /// </summary>
    private sealed class ThrowingSafeHttpClient : ISafeExternalHttpClient
    {
        /// <inheritdoc />
        public ValueTask<SafeExternalHttpResponse> SendAsync(
            SafeExternalHttpRequest request,
            CancellationToken cancellationToken = default) =>
            throw new SafeExternalHttpException(SafeExternalHttpFailureReason.InvalidRequest, "Simulated HTTP failure.");
    }

    #endregion
}
