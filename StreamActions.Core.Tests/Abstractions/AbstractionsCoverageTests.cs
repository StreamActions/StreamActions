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
using System.Diagnostics.CodeAnalysis;
using Xunit;

namespace StreamActions.Core.Tests.Abstractions;

/// <summary>
/// Unit tests covering default interface implementations, template AST nodes, action blocks,
/// exception constructors, secret-redacting record formatting, and quota/context helpers in <c>StreamActions.Abstractions</c>.
/// </summary>
public sealed class AbstractionsCoverageTests
{
    #region SendBytesAsync

    [Fact]
    [Trait("Member", "SendBytesAsync")]
    public async Task SendBytesAsyncWhenRequestIsNullThrowsArgumentNullException()
    {
        ISafeExternalHttpClient client = new FakeSafeExternalHttpClient((_, _) =>
            throw new InvalidOperationException("Should not be invoked."));

        Func<Task> act = async () => _ = await client.SendBytesAsync(null!, 1024L, TestContext.Current.CancellationToken).ConfigureAwait(false);

        _ = await act.Should().ThrowAsync<ArgumentNullException>().WithParameterName("request");
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-5L)]
    [Trait("Member", "SendBytesAsync")]
    public async Task SendBytesAsyncWhenMaxResponseBytesIsNonPositiveThrowsArgumentOutOfRangeException(long maxBytes)
    {
        ISafeExternalHttpClient client = new FakeSafeExternalHttpClient((_, _) =>
            throw new InvalidOperationException("Should not be invoked."));
        SafeExternalHttpRequest request = new("https://example.com/data");

        Func<Task> act = async () => _ = await client.SendBytesAsync(request, maxBytes, TestContext.Current.CancellationToken).ConfigureAwait(false);

        _ = await act.Should().ThrowAsync<ArgumentOutOfRangeException>().WithParameterName("maxResponseBytes");
    }

    [Fact]
    [Trait("Member", "SendBytesAsync")]
    public async Task SendBytesAsyncWhenResponseIsOkWithMetadataReturnsBytesResponse()
    {
        Dictionary<string, IReadOnlyList<string>> headers = new(StringComparer.OrdinalIgnoreCase)
        {
            ["ETag"] = ["\"v1\""],
            ["Content-Type"] = ["application/json"],
        };
        ISafeExternalHttpClient client = new FakeSafeExternalHttpClient((_, _) =>
            ValueTask.FromResult(new SafeExternalHttpResponse(200, "{\"ok\":true}", headers, new Uri("https://example.com/data"))));

        SafeExternalHttpBytesResponse result = await client.SendBytesAsync(
            new SafeExternalHttpRequest("https://example.com/data"),
            64L,
            TestContext.Current.CancellationToken);

        _ = result.IsSuccessStatusCode.Should().BeTrue();
        _ = result.IsNotModified.Should().BeFalse();
        _ = result.ETag.Should().Be("\"v1\"");
        _ = result.ContentType.Should().Be("application/json");
        _ = result.ErrorMessage.Should().BeNull();
        _ = result.Content.Should().Equal("{\"ok\":true}"u8.ToArray());
    }

    [Fact]
    [Trait("Member", "SendBytesAsync")]
    public async Task SendBytesAsyncWhenResponseIsNotModifiedReturnsEmptyContentWithoutError()
    {
        Dictionary<string, IReadOnlyList<string>> headers = new(StringComparer.OrdinalIgnoreCase)
        {
            ["ETag"] = [],
            ["Content-Type"] = [],
        };
        ISafeExternalHttpClient client = new FakeSafeExternalHttpClient((_, _) =>
            ValueTask.FromResult(new SafeExternalHttpResponse(304, "ignored", headers, new Uri("https://example.com/data"))));

        SafeExternalHttpBytesResponse result = await client.SendBytesAsync(
            new SafeExternalHttpRequest("https://example.com/data"),
            4L,
            TestContext.Current.CancellationToken);

        _ = result.IsSuccessStatusCode.Should().BeFalse();
        _ = result.IsNotModified.Should().BeTrue();
        _ = result.Content.Should().BeEmpty();
        _ = result.ETag.Should().BeNull();
        _ = result.ContentType.Should().BeNull();
        _ = result.ErrorMessage.Should().BeNull();
    }

    [Fact]
    [Trait("Member", "SendBytesAsync")]
    public async Task SendBytesAsyncWhenResponseExceedsLimitThrowsSafeExternalHttpException()
    {
        ISafeExternalHttpClient client = new FakeSafeExternalHttpClient((_, _) =>
            ValueTask.FromResult(new SafeExternalHttpResponse(
                200,
                "0123456789",
                new Dictionary<string, IReadOnlyList<string>>(),
                new Uri("https://example.com/data"))));

        Func<Task> act = async () => _ = await client.SendBytesAsync(
            new SafeExternalHttpRequest("https://example.com/data"),
            4L,
            TestContext.Current.CancellationToken).ConfigureAwait(false);

        _ = (await act.Should().ThrowAsync<SafeExternalHttpException>())
            .Which.Reason.Should().Be(SafeExternalHttpFailureReason.ResponseTooLarge);
    }

    [Fact]
    [Trait("Member", "SendBytesAsync")]
    public async Task SendBytesAsyncWhenResponseIsErrorPopulatesHttpStatusErrorMessage()
    {
        ISafeExternalHttpClient client = new FakeSafeExternalHttpClient((_, _) =>
            ValueTask.FromResult(new SafeExternalHttpResponse(
                404,
                "not found",
                new Dictionary<string, IReadOnlyList<string>>(),
                new Uri("https://example.com/data"))));

        SafeExternalHttpBytesResponse result = await client.SendBytesAsync(
            new SafeExternalHttpRequest("https://example.com/data"),
            64L,
            TestContext.Current.CancellationToken);

        _ = result.IsSuccessStatusCode.Should().BeFalse();
        _ = result.IsNotModified.Should().BeFalse();
        _ = result.ETag.Should().BeNull();
        _ = result.ContentType.Should().BeNull();
        _ = result.ErrorMessage.Should().Be("HTTP 404");
    }

    #endregion

    #region EvaluateAsync

    [Fact]
    [Trait("Member", "EvaluateAsync")]
    public async Task PairedTagNodeEvaluateAsyncWhenContextCanceledOrBodyNullOrPresentBehavesAsExpected()
    {
        FakeTagEvaluationContext canceledCtx = new() { IsCanceled = true };
        PairedTagNode node = new("b", [], new LiteralNode("hello"));

        TagResult canceledResult = await node.EvaluateAsync(canceledCtx, TestContext.Current.CancellationToken);
        _ = canceledResult.Should().Be(TagResult.Incomplete);

        FakeTagEvaluationContext activeCtx = new();
        PairedTagNode nullBodyNode = new("b", [], null!);
        TagResult emptyResult = await nullBodyNode.EvaluateAsync(activeCtx, TestContext.Current.CancellationToken);
        _ = emptyResult.Should().Be(TagResult.Complete(string.Empty));
        _ = activeCtx.CurrentAstDepth.Should().Be(0);

        TagResult bodyResult = await node.EvaluateAsync(activeCtx, TestContext.Current.CancellationToken);
        _ = bodyResult.Should().Be(TagResult.Complete("hello"));
        _ = activeCtx.CurrentAstDepth.Should().Be(0);
    }

    [Fact]
    [Trait("Member", "EvaluateAsync")]
    public async Task LiteralNodeEvaluateAsyncWhenContextCanceledOrTextNullReturnsExpectedTagResult()
    {
        FakeTagEvaluationContext canceledCtx = new() { IsCanceled = true };
        LiteralNode literal = new("hi");
        _ = (await literal.EvaluateAsync(canceledCtx, TestContext.Current.CancellationToken)).Should().Be(TagResult.Incomplete);

        FakeTagEvaluationContext activeCtx = new();
        LiteralNode nullLiteral = new(null!);
        _ = (await nullLiteral.EvaluateAsync(activeCtx, TestContext.Current.CancellationToken)).Should().Be(TagResult.Complete(string.Empty));
    }

    [Fact]
    [Trait("Member", "EvaluateAsync")]
    public async Task CompositeNodeEvaluateAsyncCoversCanceledEmptyBufferExceededAndIncompleteBranches()
    {
        FakeTagEvaluationContext canceledCtx = new() { IsCanceled = true };
        CompositeNode sample = new([new LiteralNode("a")]);
        _ = (await sample.EvaluateAsync(canceledCtx, TestContext.Current.CancellationToken)).Should().Be(TagResult.Incomplete);

        FakeTagEvaluationContext activeCtx = new();
        CompositeNode empty = new([]);
        _ = (await empty.EvaluateAsync(activeCtx, TestContext.Current.CancellationToken)).Should().Be(TagResult.Complete(string.Empty));

        FakeTagRegistry registry = new();
        registry.Register(new DelegateTagHandler("cancelNow", (ctx, _, _) =>
        {
            ctx.Cancel("stop");
            return ValueTask.FromResult(TagResult.Complete("x"));
        }));
        FakeTagEvaluationContext cancelMidCtx = new(registry);
        CompositeNode cancelAfterFirst = new([new TagNode("cancelNow", []), new LiteralNode("after")]);
        _ = (await cancelAfterFirst.EvaluateAsync(cancelMidCtx, TestContext.Current.CancellationToken)).Should().Be(TagResult.Incomplete);

        FakeTagRegistry preCancelRegistry = new();
        FakeTagEvaluationContext preCancelCtx = new(preCancelRegistry);
        CompositeNode cancelBeforeChild = new([new CancelBeforeChildNode(), new LiteralNode("after")]);
        _ = (await cancelBeforeChild.EvaluateAsync(preCancelCtx, TestContext.Current.CancellationToken)).Should().Be(TagResult.Incomplete);

        FakeTagEvaluationContext tinyBufferCtx = new() { MaxEvaluationBufferChars = 3 };
        CompositeNode tooLarge = new([new LiteralNode("ab"), new LiteralNode("cd")]);
        Func<Task> act = async () => _ = await tooLarge.EvaluateAsync(tinyBufferCtx, TestContext.Current.CancellationToken).ConfigureAwait(false);
        _ = (await act.Should().ThrowAsync<TagEvaluationException>())
            .Which.Reason.Should().Be(TagEvaluationFailureReason.MaxEvaluationBufferExceeded);
    }

    [Fact]
    [Trait("Member", "EvaluateAsync")]
    public async Task TagNodeEvaluateAsyncWhenContextCanceledBeforeOrDuringHandlerReturnsIncomplete()
    {
        FakeTagEvaluationContext canceledCtx = new() { IsCanceled = true };
        TagNode tag = new("echo", []);
        _ = (await tag.EvaluateAsync(canceledCtx, TestContext.Current.CancellationToken)).Should().Be(TagResult.Incomplete);

        FakeTagRegistry registry = new();
        registry.Register(new DelegateTagHandler("echo", (ctx, _, _) =>
        {
            ctx.Cancel("during");
            return ValueTask.FromResult(TagResult.Complete("value"));
        }));
        FakeTagEvaluationContext activeCtx = new(registry);
        _ = (await tag.EvaluateAsync(activeCtx, TestContext.Current.CancellationToken)).Should().Be(TagResult.Incomplete);
        _ = activeCtx.CurrentAstDepth.Should().Be(0);
    }

    #endregion

    #region Complete

    [Fact]
    [Trait("Member", "Complete")]
    public void TagResultCompleteWhenValueIsNullNormalizesToEmptyString()
    {
        TagResult result = TagResult.Complete(null!);

        _ = result.Value.Should().BeEmpty();
        _ = result.IsComplete.Should().BeTrue();
    }

    #endregion

    #region GetGlobalEmotesAsync

    [Fact]
    [Trait("Member", "GetGlobalEmotesAsync")]
    public async Task IEmoteProviderGetGlobalEmotesAsyncDefaultReturnsEmptyList()
    {
        IEmoteProvider provider = new FakeEmoteProvider();

        IReadOnlyList<EmoteDescriptor> emotes = await provider.GetGlobalEmotesAsync(TestContext.Current.CancellationToken);

        _ = emotes.Should().BeEmpty();
    }

    #endregion

    #region ScanNowAsync

    [Fact]
    [Trait("Member", "ScanNowAsync")]
    public async Task IPluginRepositoryUpdateScannerScanNowAsyncDefaultDelegatesToGetLatestSnapshotAsync()
    {
        PluginUpdateAvailabilitySnapshot expected = new([new AvailablePluginUpdate("p1", "1.0.0", "1.1.0")]);
        IPluginRepositoryUpdateScanner scanner = new FakePluginUpdateScanner(expected);

        PluginUpdateAvailabilitySnapshot actual = await scanner.ScanNowAsync(TestContext.Current.CancellationToken);

        _ = actual.Should().Be(expected);
    }

    #endregion

    #region FromEnumerable

    [Fact]
    [Trait("Member", "FromEnumerable")]
    public void PagedResultFromEnumerableSupportsNonListAndListSources()
    {
        IEnumerable<string> deferred = Enumerable.Range(1, 5).Select(static i => $"item-{i}");

        PagedResult<string> fromDeferred = PagedResult.FromEnumerable(
            deferred,
            new PagedRequest(PageNumber: 2, PageSize: 2),
            static (item, query) => item.Contains(query, StringComparison.OrdinalIgnoreCase));

        _ = fromDeferred.TotalUnfilteredCount.Should().Be(5);
        _ = fromDeferred.TotalFilteredCount.Should().Be(5);
        _ = fromDeferred.Items.Should().Equal("item-3", "item-4");

        List<string> list = ["alpha", "beta", "gamma"];
        PagedResult<string> fromList = PagedResult.FromEnumerable(
            list,
            new PagedRequest(PageNumber: 1, PageSize: 10, SearchQuery: "be"),
            static (item, query) => item.Contains(query, StringComparison.OrdinalIgnoreCase));

        _ = fromList.Items.Should().ContainSingle().Which.Should().Be("beta");
    }

    #endregion

    #region AnnouncementQueueDefaults

    [Fact]
    [Trait("Member", "ApproveItemWithAuditAsync")]
    public async Task IAnnouncementQueueServiceDefaultInterfaceMethodsDelegateAndReturnDefaults()
    {
        FakeAnnouncementQueueService fake = new();
        IAnnouncementQueueService service = fake;
        Guid workspaceId = Guid.CreateVersion7();
        Guid itemId = Guid.CreateVersion7();

        _ = (await service.ApproveItemWithAuditAsync(workspaceId, itemId, stripViewerMessage: true, cancellationToken: TestContext.Current.CancellationToken)).Should().BeTrue();
        _ = fake.ApproveCalls.Should().Be(1);

        _ = (await service.RejectItemWithAuditAsync(workspaceId, itemId, cancellationToken: TestContext.Current.CancellationToken)).Should().BeTrue();
        _ = fake.RejectCalls.Should().Be(1);

        _ = (await service.AcknowledgePlaybackCompletedAsync(workspaceId, itemId, TestContext.Current.CancellationToken)).Should().BeFalse();
        _ = (await service.HandleMidPlaybackHiddenAsync(workspaceId, Guid.CreateVersion7(), TestContext.Current.CancellationToken)).Should().Be(0);

        await service.SetManualPauseUntilAsync(workspaceId, DateTimeOffset.UtcNow.AddMinutes(5), channelName: null, TestContext.Current.CancellationToken);
        await service.SetManualPauseUntilAsync(workspaceId, DateTimeOffset.UtcNow.AddMinutes(5), channelName: "main", TestContext.Current.CancellationToken);
        await service.SetManualPauseUntilAsync(workspaceId, resumeAtUtc: null, channelName: null, TestContext.Current.CancellationToken);
        await service.SetManualPauseUntilAsync(workspaceId, resumeAtUtc: null, channelName: "main", TestContext.Current.CancellationToken);

        _ = fake.HoldCalls.Should().Equal(
            ("set", AnnouncementHoldScope.All, null),
            ("set", AnnouncementHoldScope.Channel, "main"),
            ("clear", AnnouncementHoldScope.All, null),
            ("clear", AnnouncementHoldScope.Channel, "main"));

        IReadOnlyList<AnnouncementQueuePolicy> policies = await service.GetChannelPoliciesAsync(workspaceId, TestContext.Current.CancellationToken);
        _ = policies.Should().ContainSingle().Which.WorkspaceId.Should().Be(workspaceId);
    }

    #endregion

    #region PrintMembers

    [Fact]
    [Trait("Member", "PrintMembers")]
    public void SecretBearingRecordsToStringRedactSensitiveValues()
    {
        SafeExternalHttpRequest emptyReq = new("https://example.com/a");
        string emptyReqText = emptyReq.ToString();
        _ = emptyReqText.Should().Contain("HeaderCount = 0").And.Contain("HasBody = False").And.Contain("GET");

        SafeExternalHttpRequest secretReq = new(
            "https://example.com/b",
            HttpMethod.Post,
            new Dictionary<string, string> { ["Authorization"] = "Bearer top-secret-hdr" },
            Body: "super-secret-body",
            ContentType: "application/json",
            WorkspaceId: Guid.Empty,
            Timeout: TimeSpan.FromSeconds(2),
            IfNoneMatch: "\"e1\"");
        string secretReqText = secretReq.ToString();
        _ = secretReqText.Should().Contain("HeaderCount = 1").And.Contain("HasBody = True").And.NotContain("top-secret-hdr").And.NotContain("super-secret-body");

        PlatformTokenPayload emptyPayload = new(string.Empty);
        _ = emptyPayload.ToString().Should().Contain("AccessToken = [EMPTY]").And.Contain("RefreshToken = [EMPTY]");

        PlatformTokenPayload secretPayload = new("acc-secret-1", "ref-secret-2", DateTimeOffset.UnixEpoch, ["read"], "bearer", "u1", "user", "cid");
        _ = secretPayload.ToString().Should().Contain("AccessToken = [REDACTED]").And.Contain("RefreshToken = [REDACTED]").And.NotContain("acc-secret-1").And.NotContain("ref-secret-2");

        PlatformOAuthTokenResult emptyOAuth = new(string.Empty);
        _ = emptyOAuth.ToString().Should().Contain("AccessToken = [EMPTY]").And.Contain("RefreshToken = [EMPTY]").And.Contain("IdToken = [EMPTY]");

        PlatformOAuthTokenResult secretOAuth = new("oa-1", "or-2", DateTimeOffset.UnixEpoch, ["s"], "bearer", "oid-3", "u1", "user", "User One", "u@example.com");
        _ = secretOAuth.ToString().Should().Contain("AccessToken = [REDACTED]").And.Contain("RefreshToken = [REDACTED]").And.Contain("IdToken = [REDACTED]").And.NotContain("oa-1").And.NotContain("or-2").And.NotContain("oid-3");

        SecretResolutionResult emptySecret = new(SecretResolutionStatus.NotFound);
        _ = emptySecret.IsSuccess.Should().BeFalse();
        _ = emptySecret.ToString().Should().Contain("PlaintextValue = [EMPTY]");

        SecretResolutionResult resolvedSecret = new(SecretResolutionStatus.Resolved, "vault-secret-val", ["example.com"]);
        _ = resolvedSecret.IsSuccess.Should().BeTrue();
        _ = resolvedSecret.ToString().Should().Contain("PlaintextValue = [REDACTED]").And.NotContain("vault-secret-val");
    }

    #endregion

    #region ExceptionConstructors

    [Fact]
    [Trait("Member", ".ctor")]
    public void AbstractionsExceptionsStandardConstructorsPreserveMessageAndInnerException()
    {
        InvalidOperationException inner = new("root");

        SafeExternalHttpException httpDefault = new();
        SafeExternalHttpException httpMsg = new("http-msg");
        SafeExternalHttpException httpInner = new("http-inner", inner);
        _ = httpDefault.Reason.Should().Be(SafeExternalHttpFailureReason.RequestFailed);
        _ = httpMsg.Message.Should().Be("http-msg");
        _ = httpInner.InnerException.Should().BeSameAs(inner);

        TagEvaluationException tagDefault = new();
        TagEvaluationException tagMsg = new("tag-msg");
        TagEvaluationException tagInner = new("tag-inner", inner);
        _ = tagDefault.Reason.Should().Be(TagEvaluationFailureReason.EvaluationFailed);
        _ = tagMsg.Message.Should().Be("tag-msg");
        _ = tagInner.InnerException.Should().BeSameAs(inner);

        ActionFlowQuotaExceededException quotaDefault = new();
        ActionFlowQuotaExceededException quotaMsg = new("quota-msg");
        ActionFlowQuotaExceededException quotaInner = new("quota-inner", inner);
        _ = quotaDefault.Message.Should().NotBeNullOrWhiteSpace();
        _ = quotaMsg.Message.Should().Be("quota-msg");
        _ = quotaInner.InnerException.Should().BeSameAs(inner);

        ActionFlowRecursionLimitException recDefault = new();
        ActionFlowRecursionLimitException recMsg = new("rec-msg");
        ActionFlowRecursionLimitException recInner = new("rec-inner", inner);
        _ = recDefault.Message.Should().NotBeNullOrWhiteSpace();
        _ = recMsg.Message.Should().Be("rec-msg");
        _ = recInner.InnerException.Should().BeSameAs(inner);
    }

    #endregion

    #region ChatPlatformDefaults

    [Fact]
    [Trait("Member", "BanUserAsync")]
    public async Task IChatPlatformDefaultInterfaceMethodsCompleteWithExpectedDefaults()
    {
        IChatPlatform platform = new FakeChatPlatform();
        Guid workspaceId = Guid.CreateVersion7();

        _ = platform.MaxMessageLength.Should().Be(500);
        _ = platform.SupportsDuplicateMessagesAsNonModerator.Should().BeFalse();
        _ = platform.SupportsNativeWarnings.Should().BeFalse();
        _ = (await platform.IsBotModeratorOrVipAsync(workspaceId, "ch", TestContext.Current.CancellationToken)).Should().BeFalse();
        await platform.SendWhisperAsync(workspaceId, "u", "hi", TestContext.Current.CancellationToken);
        _ = (await platform.WarnUserAsync(workspaceId, "ch", "u", "reason", TestContext.Current.CancellationToken)).Should().BeFalse();
        await platform.DeleteMessageAsync(workspaceId, "ch", "m1", TestContext.Current.CancellationToken);
        await platform.TimeoutUserAsync(workspaceId, "ch", "u", TimeSpan.FromSeconds(30), "r", TestContext.Current.CancellationToken);
        await platform.BanUserAsync(workspaceId, "ch", "u", "r", TestContext.Current.CancellationToken);
        await platform.SetShieldModeAsync(workspaceId, "ch", isActive: true, TestContext.Current.CancellationToken);
    }

    #endregion

    #region INodeTopology

    [Theory]
    [InlineData(NodeMode.AllInOne, true, true, true, false)]
    [InlineData(NodeMode.Source, true, false, false, false)]
    [InlineData(NodeMode.Sink, false, true, false, false)]
    [InlineData(NodeMode.Web, false, false, true, false)]
    [InlineData(NodeMode.Hub, false, false, false, true)]
    [Trait("Member", "get_RunsWebFrontend")]
    public void INodeTopologyRoleFlagsMatchNodeMode(
        NodeMode mode,
        bool expectedSources,
        bool expectedSinks,
        bool expectedWeb,
        bool expectedHub)
    {
        INodeTopology topology = new FakeNodeTopology(mode);

        _ = topology.RunsPlatformSources.Should().Be(expectedSources);
        _ = topology.RunsProcessingSinks.Should().Be(expectedSinks);
        _ = topology.RunsWebFrontend.Should().Be(expectedWeb);
        _ = topology.HostsClusterHub.Should().Be(expectedHub);
    }

    #endregion

    #region ActionBlocks

    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task DelayActionBlockExecuteAsyncHandlesFixedTemplateAndZeroDurations()
    {
        FakeTimeProvider fakeTime = new();
        FakeActionExecutionContext context = new(fakeTime);

        await new DelayActionBlock(250).ExecuteAsync(context, TestContext.Current.CancellationToken);
        _ = context.RecordedDelays.Should().ContainSingle().Which.Should().Be(TimeSpan.FromMilliseconds(250));

        context.RecordedDelays.Clear();
        await new DelayActionBlock(0).ExecuteAsync(context, TestContext.Current.CancellationToken);
        _ = context.RecordedDelays.Should().BeEmpty();

        context.TemplateResult = " 120 ";
        await new DelayActionBlock(50, "{delay}").ExecuteAsync(context, TestContext.Current.CancellationToken);
        _ = context.RecordedDelays.Should().ContainSingle().Which.Should().Be(TimeSpan.FromMilliseconds(120));

        context.RecordedDelays.Clear();
        context.TemplateResult = "invalid";
        await new DelayActionBlock(40, "{delay}").ExecuteAsync(context, TestContext.Current.CancellationToken);
        _ = context.RecordedDelays.Should().ContainSingle().Which.Should().Be(TimeSpan.FromMilliseconds(40));

        context.RecordedDelays.Clear();
        context.TemplateResult = "0";
        await new DelayActionBlock(40, "{delay}").ExecuteAsync(context, TestContext.Current.CancellationToken);
        _ = context.RecordedDelays.Should().BeEmpty();
    }

    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task RunJsActionBlockExecuteAsyncInvokesScriptOnContext()
    {
        FakeActionExecutionContext context = new(new FakeTimeProvider());
        Guid scriptId = Guid.CreateVersion7();
        Dictionary<string, string> args = new() { ["k"] = "v" };
        RunJsActionBlock block = new(scriptId, "main", args, "outVar");

        await block.ExecuteAsync(context, TestContext.Current.CancellationToken);

        _ = context.InvokedScript.Should().Be((scriptId, "main", "outVar"));
    }

    [Fact]
    [Trait("Member", "CountTotalBlocks")]
    public void ActionBlockJsonCountTotalBlocksSkipsNullEntries()
    {
        ActionBlock?[] blocks = [new DelayActionBlock(10), null, new RunJsActionBlock(Guid.CreateVersion7())];

        _ = ActionBlockJson.CountTotalBlocks(blocks!).Should().Be(2);
    }

    #endregion

    #region WorkspaceResourceQuotas

    [Fact]
    [Trait("Member", "get_EffectiveMaxClearScriptTotalRamBytes")]
    public void WorkspaceResourceQuotasEffectivePropertiesReturnPositiveOverridesOrDefaults()
    {
        WorkspaceResourceQuotas empty = new();
        _ = empty.EffectiveMaxClearScriptTotalRamBytes.Should().Be(WorkspaceResourceQuotas.DefaultMaxClearScriptTotalRamBytes);
        _ = empty.EffectiveMaxClearScriptBurstRamBytes.Should().Be(WorkspaceResourceQuotas.DefaultMaxClearScriptBurstRamBytes);
        _ = empty.EffectiveMaxActionBlocksPerFlow.Should().Be(WorkspaceResourceQuotas.DefaultMaxActionBlocksPerFlow);
        _ = empty.EffectiveMaxActionBlockFlowRuntimeSeconds.Should().Be(WorkspaceResourceQuotas.DefaultMaxActionBlockFlowRuntimeSeconds);
        _ = empty.EffectiveMaxMediaFileSizeBytes.Should().Be(WorkspaceResourceQuotas.DefaultMaxMediaFileSizeBytes);
        _ = empty.EffectiveMaxWorkspaceMediaStorageBytes.Should().Be(WorkspaceResourceQuotas.DefaultMaxWorkspaceMediaStorageBytes);
        _ = empty.EffectiveMaxOverlaysPerWorkspace.Should().Be(WorkspaceResourceQuotas.DefaultMaxOverlaysPerWorkspace);
        _ = empty.EffectiveMaxComponentsPerOverlay.Should().Be(WorkspaceResourceQuotas.DefaultMaxComponentsPerOverlay);
        _ = empty.EffectiveMaxQueuedAnnouncementsPerWorkspace.Should().Be(WorkspaceResourceQuotas.DefaultMaxQueuedAnnouncementsPerWorkspace);
        _ = empty.EffectiveMaxDiscordRestRequestsPerMinute.Should().Be(WorkspaceResourceQuotas.DefaultMaxDiscordRestRequestsPerMinute);
        _ = empty.EffectiveMaxDiscordCachedMessages.Should().Be(WorkspaceResourceQuotas.DefaultMaxDiscordCachedMessages);
        _ = empty.EffectiveDiscordMessageCacheTtlSeconds.Should().Be(WorkspaceResourceQuotas.DefaultDiscordMessageCacheTtlSeconds);
        _ = empty.EffectiveWorkspaceBackupCooldownMinutes.Should().Be(WorkspaceResourceQuotas.DefaultWorkspaceBackupCooldownMinutes);
        _ = empty.EffectiveMaxReadyBackupsPerWorkspace.Should().Be(WorkspaceResourceQuotas.DefaultMaxReadyBackupsPerWorkspace);
        _ = empty.EffectiveMaxWorkspaceBackupStorageBytes.Should().Be(WorkspaceResourceQuotas.DefaultMaxWorkspaceBackupStorageBytes);
        _ = empty.EffectiveWorkspaceBackupRetentionHours.Should().Be(WorkspaceResourceQuotas.DefaultWorkspaceBackupRetentionHours);
        _ = empty.EffectiveMaxKeyValueEntries.Should().Be(WorkspaceResourceQuotas.DefaultMaxKeyValueEntries);
        _ = empty.EffectiveMaxKeyValueBytes.Should().Be(WorkspaceResourceQuotas.DefaultMaxKeyValueBytes);

        WorkspaceResourceQuotas custom = new(100, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18);
        _ = custom.EffectiveMaxClearScriptTotalRamBytes.Should().Be(100);
        _ = custom.EffectiveMaxActionBlocksPerFlow.Should().Be(2);
        _ = custom.EffectiveMaxActionBlockFlowRuntimeSeconds.Should().Be(3);
        _ = custom.EffectiveMaxClearScriptBurstRamBytes.Should().Be(4);
        _ = custom.EffectiveMaxMediaFileSizeBytes.Should().Be(5);
        _ = custom.EffectiveMaxWorkspaceMediaStorageBytes.Should().Be(6);
        _ = custom.EffectiveMaxOverlaysPerWorkspace.Should().Be(7);
        _ = custom.EffectiveMaxComponentsPerOverlay.Should().Be(8);
        _ = custom.EffectiveMaxQueuedAnnouncementsPerWorkspace.Should().Be(9);
        _ = custom.EffectiveMaxDiscordRestRequestsPerMinute.Should().Be(10);
        _ = custom.EffectiveMaxDiscordCachedMessages.Should().Be(11);
        _ = custom.EffectiveDiscordMessageCacheTtlSeconds.Should().Be(12);
        _ = custom.EffectiveWorkspaceBackupCooldownMinutes.Should().Be(13);
        _ = custom.EffectiveMaxReadyBackupsPerWorkspace.Should().Be(14);
        _ = custom.EffectiveMaxWorkspaceBackupStorageBytes.Should().Be(15);
        _ = custom.EffectiveWorkspaceBackupRetentionHours.Should().Be(16);
        _ = custom.EffectiveMaxKeyValueEntries.Should().Be(17);
        _ = custom.EffectiveMaxKeyValueBytes.Should().Be(18);

        WorkspaceResourceQuotas resolved = WorkspaceResourceQuotas.ResolveEffective([
            new WorkspaceResourceQuotas(
                WorkspaceBackupCooldownMinutes: 5,
                MaxReadyBackupsPerWorkspace: 2,
                MaxWorkspaceBackupStorageBytes: 1024,
                WorkspaceBackupRetentionHours: 12,
                MaxKeyValueEntries: 500,
                MaxKeyValueBytes: 1024),
            new WorkspaceResourceQuotas(
                WorkspaceBackupCooldownMinutes: 20,
                MaxReadyBackupsPerWorkspace: 8,
                MaxWorkspaceBackupStorageBytes: 4096,
                WorkspaceBackupRetentionHours: 72,
                MaxKeyValueEntries: 20_000,
                MaxKeyValueBytes: 512 * 1024),
        ]);
        _ = resolved.WorkspaceBackupCooldownMinutes.Should().Be(20);
        _ = resolved.MaxReadyBackupsPerWorkspace.Should().Be(8);
        _ = resolved.MaxWorkspaceBackupStorageBytes.Should().Be(4096);
        _ = resolved.WorkspaceBackupRetentionHours.Should().Be(72);
        _ = resolved.MaxKeyValueEntries.Should().Be(20_000);
        _ = resolved.MaxKeyValueBytes.Should().Be(512 * 1024);

        WorkspaceResourceQuotas compatPositional = new(100, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12);
        _ = compatPositional.EffectiveWorkspaceBackupCooldownMinutes.Should().Be(WorkspaceResourceQuotas.DefaultWorkspaceBackupCooldownMinutes);
        _ = compatPositional.EffectiveMaxKeyValueBytes.Should().Be(WorkspaceResourceQuotas.DefaultMaxKeyValueBytes);
    }

    #endregion

    #region SendReplyAsync

    [Fact]
    [Trait("Member", "SendReplyAsync")]
    public async Task BuiltInCommandContextSendReplyAsyncHandlesWhitespaceWhispersAndNullChannelResolution()
    {
        RecordingOutboundDispatcher dispatcher = new();
        FakeWhisperCommand whisper = new();
        BuiltInCommandContext whisperCtx = new(
            whisper,
            "ping",
            "ping",
            isSubCommandInvocation: false,
            arguments: [],
            rawArguments: null!,
            outboundDispatcher: dispatcher);

        _ = whisperCtx.RawArguments.Should().BeEmpty();
        await whisperCtx.SendReplyAsync("   ", TestContext.Current.CancellationToken);
        _ = whisperCtx.SentResponses.Should().BeEmpty();

        await whisperCtx.SendReplyAsync(" pong ", TestContext.Current.CancellationToken);
        _ = dispatcher.Messages.Should().ContainSingle().Which.IsWhisper.Should().BeTrue();
        _ = dispatcher.Messages[0].Message.Should().Be("pong");

        FakePlainCommand plain = new();
        BuiltInCommandContext resolvedNullCtx = new(
            plain,
            "ping",
            "ping",
            isSubCommandInvocation: false,
            arguments: [],
            rawArguments: string.Empty,
            outboundDispatcher: dispatcher,
            channelIdResolver: (_, _, _) => ValueTask.FromResult<string?>(null));

        await resolvedNullCtx.SendReplyAsync("hello", TestContext.Current.CancellationToken);
        _ = dispatcher.Messages.Should().HaveCount(2);
        _ = dispatcher.Messages[1].ChannelId.Should().BeEmpty();
    }

    #endregion

    /// <summary>
    /// Delegate-backed fake <see cref="ISafeExternalHttpClient"/> for testing default interface methods.
    /// </summary>
    private sealed class FakeSafeExternalHttpClient(
        Func<SafeExternalHttpRequest, CancellationToken, ValueTask<SafeExternalHttpResponse>> handler) : ISafeExternalHttpClient
    {
        /// <inheritdoc/>
        public ValueTask<SafeExternalHttpResponse> SendAsync(
            SafeExternalHttpRequest request,
            CancellationToken cancellationToken = default) => handler(request, cancellationToken);
    }

    /// <summary>
    /// Minimal fake <see cref="IEmoteProvider"/> exposing default <see cref="IEmoteProvider.GetGlobalEmotesAsync"/>.
    /// </summary>
    private sealed class FakeEmoteProvider : IEmoteProvider
    {
        /// <inheritdoc/>
        public string PlatformId => "fake";

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<EmoteDescriptor>> GetChannelEmotesAsync(
            Guid workspaceId,
            string channelId,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<EmoteDescriptor>>([]);
    }

    /// <summary>
    /// Minimal fake <see cref="IPluginRepositoryUpdateScanner"/> returning a preset snapshot.
    /// </summary>
    private sealed class FakePluginUpdateScanner(PluginUpdateAvailabilitySnapshot snapshot) : IPluginRepositoryUpdateScanner
    {
        /// <inheritdoc/>
        public ValueTask<PluginUpdateAvailabilitySnapshot> GetLatestSnapshotAsync(
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(snapshot);
    }

    /// <summary>
    /// Minimal fake <see cref="IAnnouncementQueueService"/> recording default method delegation.
    /// </summary>
    private sealed class FakeAnnouncementQueueService : IAnnouncementQueueService
    {
        /// <summary>Gets recorded hold and clear calls.</summary>
        public List<(string Action, AnnouncementHoldScope Scope, string? ChannelName)> HoldCalls { get; } = [];

        /// <summary>Gets the count of delegated approve calls.</summary>
        public int ApproveCalls { get; private set; }

        /// <summary>Gets the count of delegated reject calls.</summary>
        public int RejectCalls { get; private set; }

        /// <inheritdoc/>
        public ValueTask SetHoldReasonAsync(Guid workspaceId, QueuePauseReason reason, AnnouncementHoldScope scope = AnnouncementHoldScope.All, string? channelName = null, CancellationToken cancellationToken = default)
        {
            this.HoldCalls.Add(("set", scope, channelName));
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask ClearHoldReasonAsync(Guid workspaceId, QueuePauseReason reason, AnnouncementHoldScope scope = AnnouncementHoldScope.All, string? channelName = null, CancellationToken cancellationToken = default)
        {
            this.HoldCalls.Add(("clear", scope, channelName));
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<QueuePauseReason> GetActiveHoldReasonsAsync(Guid workspaceId, AnnouncementHoldScope scope = AnnouncementHoldScope.All, string? channelName = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(QueuePauseReason.None);

        /// <inheritdoc/>
        public ValueTask<AnnouncementEnqueueResult> EnqueueAsync(AnnouncementEnqueueRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new AnnouncementEnqueueResult(Guid.Empty, AnnouncementItemStatus.Queued, false, false));

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<AnnouncementQueueItem>> GetItemsAsync(Guid workspaceId, AnnouncementItemStatus? status = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<AnnouncementQueueItem>>([]);

        /// <inheritdoc/>
        public ValueTask ConfigureWorkspacePolicyAsync(AnnouncementQueuePolicy policy, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<AnnouncementQueuePolicy> GetWorkspacePolicyAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new AnnouncementQueuePolicy(workspaceId));

        /// <inheritdoc/>
        public ValueTask NotifyStreamOnlineAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask NotifyStreamOfflineAsync(Guid workspaceId, int postStreamGracePeriodMinutes = 30, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<int> ProcessDueItemsAsync(Guid? workspaceId = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(0);

        /// <inheritdoc/>
        public ValueTask<bool> ApproveItemAsync(Guid workspaceId, Guid itemId, bool stripViewerMessage = false, CancellationToken cancellationToken = default)
        {
            this.ApproveCalls++;
            return ValueTask.FromResult(true);
        }

        /// <inheritdoc/>
        public ValueTask<bool> RejectItemAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default)
        {
            this.RejectCalls++;
            return ValueTask.FromResult(true);
        }

        /// <inheritdoc/>
        public ValueTask<bool> IsTtsMutedAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask SetTtsMutedAsync(Guid workspaceId, bool isMuted, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<bool> SkipCurrentAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<int> ClearQueuedAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(0);

        /// <inheritdoc/>
        public ValueTask<bool> ReorderItemAsync(Guid workspaceId, Guid itemId, int newIndex, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<bool> PlayNextNowAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<bool> ReplayItemAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
    }

    /// <summary>
    /// Minimal fake <see cref="IChatPlatform"/> relying on all default interface methods.
    /// </summary>
    private sealed class FakeChatPlatform : IChatPlatform
    {
        /// <inheritdoc/>
        public string PlatformId => "fake";

        /// <inheritdoc/>
        public string DisplayName => "Fake";

        /// <inheritdoc/>
        public PlatformCapabilities Capabilities => PlatformCapabilities.None;

        /// <inheritdoc/>
        public ValueTask ConnectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask DisconnectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask SendMessageAsync(Guid workspaceId, string channelId, string message, string? replyToMessageId = null, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Minimal fake <see cref="INodeTopology"/> for testing default role flags.
    /// </summary>
    private sealed class FakeNodeTopology(NodeMode mode) : INodeTopology
    {
        /// <inheritdoc/>
        public string InstanceId => "node-1";

        /// <inheritdoc/>
        public NodeMode Mode => mode;

        /// <inheritdoc/>
        public int ShardId => 0;

        /// <inheritdoc/>
        public int TotalShards => 1;
    }

    /// <summary>
    /// Custom AST node that marks its evaluation context canceled before returning.
    /// </summary>
    private sealed record CancelBeforeChildNode : TemplateNode
    {
        /// <inheritdoc/>
        public override ValueTask<TagResult> EvaluateAsync(ITagEvaluationContext context, CancellationToken cancellationToken)
        {
            context.Cancel("before-child");
            return ValueTask.FromResult(TagResult.Complete(string.Empty));
        }
    }

    /// <summary>
    /// Delegate-backed fake <see cref="ICommandTagHandler"/>.
    /// </summary>
    private sealed class DelegateTagHandler(
        string tagName,
        Func<ITagEvaluationContext, IReadOnlyList<TemplateNode>, CancellationToken, ValueTask<TagResult>> evaluate) : ICommandTagHandler
    {
        /// <inheritdoc/>
        public string TagName => tagName;

        /// <inheritdoc/>
        public ValueTask<TagResult> EvaluateAsync(ITagEvaluationContext context, IReadOnlyList<TemplateNode> unevaluatedArgs, CancellationToken cancellationToken) =>
            evaluate(context, unevaluatedArgs, cancellationToken);
    }

    /// <summary>
    /// In-memory fake <see cref="ITagRegistry"/>.
    /// </summary>
    private sealed class FakeTagRegistry : ITagRegistry
    {
        /// <summary>Stored handlers by tag name.</summary>
        private readonly Dictionary<string, ICommandTagHandler> _handlers = new(StringComparer.OrdinalIgnoreCase);

        /// <inheritdoc/>
        public void Register(ICommandTagHandler handler) => this._handlers[handler.TagName] = handler;

        /// <inheritdoc/>
        public ICommandTagHandler? Resolve(string tagName, string? platformId = null) =>
            this._handlers.GetValueOrDefault(tagName);

        /// <inheritdoc/>
        public bool IsRegistered(string tagName, string? platformId = null) => this._handlers.ContainsKey(tagName);

        /// <inheritdoc/>
        public IReadOnlyCollection<string> GetRegisteredTagNames(string? platformId = null) => this._handlers.Keys;
    }

    /// <summary>
    /// Minimal fake <see cref="ITagEvaluationContext"/> for testing template AST nodes.
    /// </summary>
    private sealed class FakeTagEvaluationContext(ITagRegistry? registry = null) : ITagEvaluationContext
    {
        /// <summary>Stored variables.</summary>
        private readonly Dictionary<string, string> _variables = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Stored counter mutations.</summary>
        private readonly List<CounterMutationResult> _mutations = [];

        /// <inheritdoc/>
        public IMessageEnvelope Message { get; } = new FakePlainCommand();

        /// <inheritdoc/>
        public Guid WorkspaceId { get; } = Guid.Empty;

        /// <inheritdoc/>
        public string PlatformId => "twitch";

        /// <inheritdoc/>
        public string ChannelName => "channel";

        /// <inheritdoc/>
        public string? CurrentGameCategory => null;

        /// <inheritdoc/>
        public PlatformUserIdentity ActorIdentity { get; } = new("twitch", "u1", "user");

        /// <inheritdoc/>
        public ChannelPointRedemptionContext? ChannelPointRedemption => null;

        /// <inheritdoc/>
        public IReadOnlyList<string> Arguments => [];

        /// <inheritdoc/>
        public string RawArguments => string.Empty;

        /// <inheritdoc/>
        public string? BoundCounterName => null;

        /// <inheritdoc/>
        public CounterUsageBehavior CounterUsageBehavior => CounterUsageBehavior.None;

        /// <inheritdoc/>
        public CounterScopeMode? BoundCounterScopeMode => null;

        /// <inheritdoc/>
        public bool CanMutateBoundCounter => false;

        /// <inheritdoc/>
        public ITagRegistry TagRegistry { get; } = registry ?? new FakeTagRegistry();

        /// <inheritdoc/>
        public IServiceProvider? ServiceProvider => null;

        /// <inheritdoc/>
        public TimeProvider TimeProvider { get; } = new FakeTimeProvider();

        /// <inheritdoc/>
        public int ChainDepth => 0;

        /// <inheritdoc/>
        public IReadOnlySet<string> VisitedCommandTriggers { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <inheritdoc/>
        public bool IsCanceled { get; set; }

        /// <inheritdoc/>
        public string? CancelReason { get; private set; }

        /// <inheritdoc/>
        public IReadOnlyDictionary<string, string> Variables => this._variables;

        /// <inheritdoc/>
        public int EvaluationCount { get; private set; }

        /// <inheritdoc/>
        public int BufferChars { get; private set; }

        /// <inheritdoc/>
        public int CurrentAstDepth { get; private set; }

        /// <inheritdoc/>
        public int MaxTagEvaluationsPerExecution => 10;

        /// <inheritdoc/>
        public int MaxEvaluationBufferChars { get; set; } = 1000;

        /// <inheritdoc/>
        public int MaxAstNestingDepth => 10;

        /// <inheritdoc/>
        public int DelayedActionCount => 0;

        /// <inheritdoc/>
        public int MaxDelayedActionsPerExecution => 5;

        /// <inheritdoc/>
        public CounterMutationResult? LastCounterMutation => this._mutations.LastOrDefault();

        /// <inheritdoc/>
        public IReadOnlyList<CounterMutationResult> CounterMutations => this._mutations;

        /// <inheritdoc/>
        public T? GetService<T>() where T : class => null;

        /// <inheritdoc/>
        public void Cancel(string? reason = null)
        {
            this.IsCanceled = true;
            this.CancelReason = reason;
        }

        /// <inheritdoc/>
        public bool TryGetVariable(string name, [NotNullWhen(true)] out string? value) =>
            this._variables.TryGetValue(name, out value);

        /// <inheritdoc/>
        public void SetVariable(string name, string value) => this._variables[name] = value;

        /// <inheritdoc/>
        public ValueTask<T> GetOrComputeMemoizedAsync<T>(string key, Func<CancellationToken, ValueTask<T>> factory, CancellationToken cancellationToken = default) =>
            factory(cancellationToken);

        /// <inheritdoc/>
        public void IncrementEvaluationCount() => this.EvaluationCount++;

        /// <inheritdoc/>
        public void AddBufferChars(int charCount) => this.BufferChars += charCount;

        /// <inheritdoc/>
        public void EnterTagDepth() => this.CurrentAstDepth++;

        /// <inheritdoc/>
        public void ExitTagDepth() => this.CurrentAstDepth--;

        /// <inheritdoc/>
        public void RecordCounterMutation(CounterMutationResult mutation) => this._mutations.Add(mutation);

        /// <inheritdoc/>
        public bool TryReserveDelayedAction() => true;
    }

    /// <summary>
    /// Minimal fake <see cref="IActionExecutionContext"/> backed by <see cref="FakeTimeProvider"/>.
    /// </summary>
    private sealed class FakeActionExecutionContext(TimeProvider timeProvider) : IActionExecutionContext
    {
        /// <summary>Gets recorded delay requests.</summary>
        public List<TimeSpan> RecordedDelays { get; } = [];

        /// <summary>Gets or sets the string returned by <see cref="ResolveTemplateAsync"/>.</summary>
        public string TemplateResult { get; set; } = string.Empty;

        /// <summary>Gets the last invoked script metadata.</summary>
        public (Guid ScriptId, string? EntryFunction, string? OutputVariableName)? InvokedScript { get; private set; }

        /// <inheritdoc/>
        public Guid WorkspaceId { get; } = Guid.Empty;

        /// <inheritdoc/>
        public Guid ExecutionId { get; } = Guid.Empty;

        /// <inheritdoc/>
        public int CallDepth => 0;

        /// <inheritdoc/>
        public IReadOnlyList<Guid> ActiveTaskStack => [];

        /// <inheritdoc/>
        public string PlatformId => "twitch";

        /// <inheritdoc/>
        public string ChannelId => "123";

        /// <inheritdoc/>
        public bool DryRun => true;

        /// <inheritdoc/>
        public PlatformUserIdentity ActorIdentity { get; } = new("twitch", "u1", "user");

        /// <inheritdoc/>
        public TimeProvider TimeProvider => timeProvider;

        /// <inheritdoc/>
        public IServiceProvider? ServiceProvider => null;

        /// <inheritdoc/>
        public IReadOnlyDictionary<string, string> Variables { get; } = new Dictionary<string, string>();

        /// <inheritdoc/>
        public ValueTask<string> ResolveTemplateAsync(string? templateText, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.TemplateResult);

        /// <inheritdoc/>
        public void SetVariable(string name, string value)
        {
        }

        /// <inheritdoc/>
        public bool TryGetVariable(string name, out string? value)
        {
            value = null;
            return false;
        }

        /// <inheritdoc/>
        public ValueTask<bool> EvaluateConditionAsync(ActionBlockConditionGroup? condition, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask DelayAsync(TimeSpan duration, CancellationToken cancellationToken = default)
        {
            this.RecordedDelays.Add(duration);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask SendOutboundMessageAsync(string messageTemplate, string? platformId, string? channelId, OutboundTargetScope targetScope, CommandDeliveryMode deliveryMode, string? replyToMessageId, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask ExecuteIfAsync(ActionBlockConditionGroup condition, IReadOnlyList<ActionBlock> thenBlocks, IReadOnlyList<ActionBlock>? elseBlocks, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask PerformSubTaskAsync(Guid targetTaskId, IReadOnlyDictionary<string, string> arguments, string? resultVariablePrefix, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask SetProfileEnabledAsync(Guid targetProfileId, bool isEnabled, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask InvokePlatformActionAsync(string actionId, IReadOnlyDictionary<string, string> parameters, string? outputVariableName, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask InvokeScriptAsync(Guid scriptId, string? entryFunction, IReadOnlyDictionary<string, string>? arguments, string? outputVariableName, CancellationToken cancellationToken = default)
        {
            this.InvokedScript = (scriptId, entryFunction, outputVariableName);
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// Minimal fake <see cref="IChatUser"/>.
    /// </summary>
    private sealed class FakeChatUser : IChatUser
    {
        /// <inheritdoc/>
        public string PlatformId => "twitch";

        /// <inheritdoc/>
        public string PlatformUserId => "user-42";

        /// <inheritdoc/>
        public string Username => "viewer";

        /// <inheritdoc/>
        public string DisplayName => "Viewer";

        /// <inheritdoc/>
        public PlatformUserDesignations Designations => PlatformUserDesignations.None;
    }

    /// <summary>
    /// Minimal fake <see cref="IWhisperCommand"/>.
    /// </summary>
    private sealed class FakeWhisperCommand : IWhisperCommand
    {
        /// <inheritdoc/>
        public string? TargetPlatformUserId => "bot-1";

        /// <inheritdoc/>
        public string Prefix => "!";

        /// <inheritdoc/>
        public string Trigger => "ping";

        /// <inheritdoc/>
        public IReadOnlyList<string> Arguments => [];

        /// <inheritdoc/>
        public string RawArguments => string.Empty;

        /// <inheritdoc/>
        public Guid WorkspaceId { get; } = Guid.Empty;

        /// <inheritdoc/>
        public string PlatformId => "twitch";

        /// <inheritdoc/>
        public string MessageId => "msg-1";

        /// <inheritdoc/>
        public IChatUser Sender { get; } = new FakeChatUser();

        /// <inheritdoc/>
        public string RawText => "!ping";

        /// <inheritdoc/>
        public DateTimeOffset ReceivedAtUtc => DateTimeOffset.UnixEpoch;
    }

    /// <summary>
    /// Minimal fake <see cref="ICommandInvocation"/> that is neither a whisper nor a channel chat message.
    /// </summary>
    private sealed class FakePlainCommand : ICommandInvocation
    {
        /// <inheritdoc/>
        public string Prefix => "!";

        /// <inheritdoc/>
        public string Trigger => "ping";

        /// <inheritdoc/>
        public IReadOnlyList<string> Arguments => [];

        /// <inheritdoc/>
        public string RawArguments => string.Empty;

        /// <inheritdoc/>
        public Guid WorkspaceId { get; } = Guid.Empty;

        /// <inheritdoc/>
        public string PlatformId => "twitch";

        /// <inheritdoc/>
        public string MessageId => "msg-2";

        /// <inheritdoc/>
        public IChatUser Sender { get; } = new FakeChatUser();

        /// <inheritdoc/>
        public string RawText => "!ping";

        /// <inheritdoc/>
        public DateTimeOffset ReceivedAtUtc => DateTimeOffset.UnixEpoch;
    }

    /// <summary>
    /// Recording fake <see cref="IOutboundChatDispatcher"/>.
    /// </summary>
    private sealed class RecordingOutboundDispatcher : IOutboundChatDispatcher
    {
        /// <summary>Gets all enqueued outbound messages.</summary>
        public List<OutboundChatMessage> Messages { get; } = [];

        /// <inheritdoc/>
        public ValueTask EnqueueAsync(OutboundChatMessage message, CancellationToken cancellationToken = default)
        {
            this.Messages.Add(message);
            return ValueTask.CompletedTask;
        }
    }
}
