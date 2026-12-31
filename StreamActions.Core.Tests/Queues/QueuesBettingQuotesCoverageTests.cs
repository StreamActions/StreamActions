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
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Betting;
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Events;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Permissions;
using StreamActions.Core.Platforms;
using StreamActions.Core.Queues;
using StreamActions.Core.Quotes;
using StreamActions.Core.Workspaces;
using System.Diagnostics.CodeAnalysis;
using Xunit;

namespace StreamActions.Core.Tests.Queues;

/// <summary>
/// Additional coverage tests for <c>StreamActions.Core.Queues</c>, <c>StreamActions.Core.Betting</c>, and <c>StreamActions.Core.Quotes</c>.
/// </summary>
public sealed class QueuesBettingQuotesCoverageTests
{
    #region QuoteCommandHandlers

    /// <summary>
    /// Verifies <see cref="QuoteCommandHandler"/>, <see cref="AddQuoteCommandHandler"/>, <see cref="EditQuoteCommandHandler"/>,
    /// <see cref="DelQuoteCommandHandler"/>, and <see cref="QuoteCommandHelper"/> across success, missing, disabled, and permission branches.
    /// </summary>
    [Fact]
    [Trait("Member", "QuoteCommandHandler")]
    public async Task QuoteCommandHandlersWhenExercisingAllSubCommandsAndErrorBranchesProduceExpectedReplies()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));
        InMemoryQuoteStore quoteStore = new();
        DefaultStreamStatusProvider status = new();
        status.SetPlatformStatus(workspaceId, "twitch", isLive: true, gameCategory: "Hollow Knight");
        QuoteService quoteService = new(quoteStore, status, time);

        PlatformUserIdentity viewer = new("twitch", "u1", "Viewer", PlatformUserDesignations.None);
        PlatformUserIdentity mod = new("twitch", "m1", "Mod", PlatformUserDesignations.Moderator);
        PlatformUserIdentity broadcaster = new("twitch", "b1", "Host", PlatformUserDesignations.Broadcaster);

        // Helper utilities.
        _ = QuoteCommandHelper.TryParseQuoteNumber(null, out _).Should().BeFalse();
        _ = QuoteCommandHelper.TryParseQuoteNumber("#42", out int parsedQuote).Should().BeTrue();
        _ = parsedQuote.Should().Be(42);
        _ = QuoteCommandHelper.ExtractRemainderAfterFirstToken("   ").Should().BeEmpty();
        _ = QuoteCommandHelper.ExtractRemainderAfterFirstToken("onlyword").Should().BeEmpty();
        _ = QuoteCommandHelper.ExtractRemainderAfterFirstToken("add hello world").Should().Be("hello world");

        // Unavailable service paths for all 4 handlers.
        QuoteCommandHandler noSvcQuote = new();
        AddQuoteCommandHandler noSvcAdd = new();
        EditQuoteCommandHandler noSvcEdit = new();
        DelQuoteCommandHandler noSvcDel = new();

        BuiltInCommandContext ctxNoSvc = CreateContext(workspaceId, broadcaster, "bot.quote", "quote", [], isSub: false);
        await noSvcQuote.ExecuteAsync(ctxNoSvc, ct);
        await noSvcAdd.ExecuteAsync(ctxNoSvc, ct);
        await noSvcEdit.ExecuteAsync(ctxNoSvc, ct);
        await noSvcDel.ExecuteAsync(ctxNoSvc, ct);
        _ = ctxNoSvc.SentResponses.Should().HaveCount(4);

        // Feature disabled via direct permission service and via DI scope factory.
        StubPermissionService denyAll = new(allow: false);
        ServiceCollection deniedServices = new();
        _ = deniedServices.AddScoped<IPermissionService>(_ => denyAll);
        using ServiceProvider deniedProvider = deniedServices.BuildServiceProvider();
        IServiceScopeFactory deniedScopes = deniedProvider.GetRequiredService<IServiceScopeFactory>();

        QuoteCommandHandler disabledQuote = new(quoteService, scopeFactory: null, permissionService: denyAll);
        AddQuoteCommandHandler disabledAdd = new(quoteService, scopeFactory: deniedScopes);
        EditQuoteCommandHandler disabledEdit = new(quoteService, scopeFactory: null, permissionService: denyAll);
        DelQuoteCommandHandler disabledDel = new(quoteService, scopeFactory: null, permissionService: denyAll);

        BuiltInCommandContext disabledCtx = CreateContext(workspaceId, viewer, "bot.quote", "quote", [], isSub: false);
        await disabledQuote.ExecuteAsync(disabledCtx, ct);
        _ = disabledCtx.Result?.Status.Should().Be(CommandDispatchStatus.PermissionDenied);
        await disabledAdd.ExecuteAsync(disabledCtx, ct);
        await disabledEdit.ExecuteAsync(disabledCtx, ct);
        await disabledDel.ExecuteAsync(disabledCtx, ct);

        // Full lifecycle with scoped permission service granting access.
        StubPermissionService allowAll = new(allow: true);
        ServiceCollection allowServices = new();
        _ = allowServices.AddScoped<IPermissionService>(_ => allowAll);
        using ServiceProvider allowProvider = allowServices.BuildServiceProvider();
        IServiceScopeFactory allowScopes = allowProvider.GetRequiredService<IServiceScopeFactory>();

        QuoteCommandHandler handler = new(quoteService, allowScopes);
        AddQuoteCommandHandler addHandler = new(quoteService, allowScopes);
        EditQuoteCommandHandler editHandler = new(quoteService, allowScopes);
        DelQuoteCommandHandler delHandler = new(quoteService, allowScopes);

        // Empty random lookup.
        BuiltInCommandContext emptyCtx = CreateContext(workspaceId, viewer, "bot.quote", "quote", [], isSub: false);
        await handler.ExecuteAsync(emptyCtx, ct);
        _ = emptyCtx.SentResponses.Should().ContainSingle(static r => r.Contains("no quotes saved", StringComparison.OrdinalIgnoreCase));

        // Sub-command permission denied for viewer using direct deny service.
        QuoteCommandHandler subDeniedHandler = new(quoteService, scopeFactory: null, permissionService: denyAll);
        BuiltInCommandContext subDeniedCtx = CreateContext(workspaceId, viewer, "bot.quote", "quote", ["add", "nope"], isSub: true);
        await subDeniedHandler.ExecuteAsync(subDeniedCtx, ct);
        // Feature flag denied first because denyAll denies FeatureQuotes; test manage denial with selective permission service.
        StubPermissionService allowFeatureDenyManage = new(key => string.Equals(key, BuiltInPermissionKeys.FeatureQuotes, StringComparison.Ordinal));
        QuoteCommandHandler manageDeniedHandler = new(quoteService, scopeFactory: null, permissionService: allowFeatureDenyManage);
        BuiltInCommandContext manageDeniedCtx = CreateContext(workspaceId, viewer, "bot.quote", "quote", ["add", "nope"], isSub: true);
        await manageDeniedHandler.ExecuteAsync(manageDeniedCtx, ct);
        _ = manageDeniedCtx.Result?.Status.Should().Be(CommandDispatchStatus.PermissionDenied);

        // Sub-command add usage + add success (with game category).
        BuiltInCommandContext addUsageSub = CreateContext(workspaceId, mod, "bot.quote", "quote", ["add"], isSub: true);
        await handler.ExecuteAsync(addUsageSub, ct);
        _ = addUsageSub.SentResponses.Should().ContainSingle(static r => r.Contains("usage", StringComparison.OrdinalIgnoreCase));

        BuiltInCommandContext addSub = CreateContext(workspaceId, mod, "bot.quote", "quote", ["add", "First", "quote"], isSub: true);
        await handler.ExecuteAsync(addSub, ct);
        _ = addSub.SentResponses.Should().ContainSingle(static r => r.Contains("added quote #1", StringComparison.OrdinalIgnoreCase));

        // Lookup random, by id (found and not found), and by search (found and not found).
        BuiltInCommandContext randCtx = CreateContext(workspaceId, viewer, "bot.quote", "quote", [], isSub: false);
        await handler.ExecuteAsync(randCtx, ct);
        _ = randCtx.SentResponses.Should().ContainSingle(static r => r.Contains("Hollow Knight", StringComparison.Ordinal));

        BuiltInCommandContext byIdCtx = CreateContext(workspaceId, viewer, "bot.quote", "quote", ["#1"], isSub: false);
        await handler.ExecuteAsync(byIdCtx, ct);
        _ = byIdCtx.SentResponses.Should().ContainSingle(static r => r.Contains("Quote #1", StringComparison.Ordinal));

        BuiltInCommandContext missingIdCtx = CreateContext(workspaceId, viewer, "bot.quote", "quote", ["99"], isSub: false);
        await handler.ExecuteAsync(missingIdCtx, ct);
        _ = missingIdCtx.SentResponses.Should().ContainSingle(static r => r.Contains("not found", StringComparison.OrdinalIgnoreCase));

        BuiltInCommandContext searchMissCtx = CreateContext(workspaceId, viewer, "bot.quote", "quote", ["unmatched"], isSub: false);
        await handler.ExecuteAsync(searchMissCtx, ct);
        _ = searchMissCtx.SentResponses.Should().ContainSingle(static r => r.Contains("no quotes matched", StringComparison.OrdinalIgnoreCase));

        BuiltInCommandContext searchHitCtx = CreateContext(workspaceId, viewer, "bot.quote", "quote", ["First"], isSub: false);
        await handler.ExecuteAsync(searchHitCtx, ct);
        _ = searchHitCtx.SentResponses.Should().ContainSingle(static r => r.Contains("Quote #1", StringComparison.Ordinal));

        // Sub-command edit usage, missing id, and success.
        BuiltInCommandContext editUsageSub = CreateContext(workspaceId, broadcaster, "bot.quote", "quote", ["edit", "bad"], isSub: true);
        await handler.ExecuteAsync(editUsageSub, ct);
        BuiltInCommandContext editMissingSub = CreateContext(workspaceId, broadcaster, "bot.quote", "quote", ["edit", "77", "missing"], isSub: true);
        await handler.ExecuteAsync(editMissingSub, ct);
        BuiltInCommandContext editBlankSub = CreateContext(workspaceId, broadcaster, "bot.quote", "quote", ["edit", "1", "   "], isSub: true);
        await handler.ExecuteAsync(editBlankSub, ct);
        BuiltInCommandContext editOkSub = CreateContext(workspaceId, broadcaster, "bot.quote", "quote", ["edit", "1", "Updated", "quote"], isSub: true);
        await handler.ExecuteAsync(editOkSub, ct);
        _ = editOkSub.SentResponses.Should().ContainSingle(static r => r.Contains("Updated quote", StringComparison.Ordinal));

        // Sub-command del usage, missing id, and success.
        BuiltInCommandContext delUsageSub = CreateContext(workspaceId, broadcaster, "bot.quote", "quote", ["del"], isSub: true);
        await handler.ExecuteAsync(delUsageSub, ct);
        BuiltInCommandContext delMissingSub = CreateContext(workspaceId, broadcaster, "bot.quote", "quote", ["del", "77"], isSub: true);
        await handler.ExecuteAsync(delMissingSub, ct);
        BuiltInCommandContext delOkSub = CreateContext(workspaceId, broadcaster, "bot.quote", "quote", ["del", "1"], isSub: true);
        await handler.ExecuteAsync(delOkSub, ct);
        _ = delOkSub.SentResponses.Should().ContainSingle(static r => r.Contains("deleted quote #1", StringComparison.OrdinalIgnoreCase));

        // Standalone Add/Edit/Del handlers including empty usage and missing targets, plus quote without game category.
        status.SetPlatformStatus(workspaceId, "twitch", isLive: false, gameCategory: null);
        BuiltInCommandContext addUsage = CreateContext(workspaceId, mod, "bot.addquote", "addquote", [], isSub: false);
        await addHandler.ExecuteAsync(addUsage, ct);
        BuiltInCommandContext addOk = CreateContext(workspaceId, mod, "bot.addquote", "addquote", ["Standalone", "line"], isSub: false);
        await addHandler.ExecuteAsync(addOk, ct);
        BuiltInCommandContext editUsage = CreateContext(workspaceId, mod, "bot.editquote", "editquote", ["2"], isSub: false);
        await editHandler.ExecuteAsync(editUsage, ct);
        BuiltInCommandContext editBlank = CreateContext(workspaceId, mod, "bot.editquote", "editquote", ["2", "   "], isSub: false);
        await editHandler.ExecuteAsync(editBlank, ct);
        BuiltInCommandContext editMiss = CreateContext(workspaceId, mod, "bot.editquote", "editquote", ["99", "nope"], isSub: false);
        await editHandler.ExecuteAsync(editMiss, ct);
        BuiltInCommandContext editOk = CreateContext(workspaceId, mod, "bot.editquote", "editquote", ["2", "Revised"], isSub: false);
        await editHandler.ExecuteAsync(editOk, ct);
        BuiltInCommandContext noGameDisplay = CreateContext(workspaceId, viewer, "bot.quote", "quote", ["2"], isSub: false);
        await handler.ExecuteAsync(noGameDisplay, ct);
        _ = noGameDisplay.SentResponses.Should().ContainSingle(static r => r.Contains("Revised", StringComparison.Ordinal));

        BuiltInCommandContext delUsage = CreateContext(workspaceId, mod, "bot.delquote", "delquote", [], isSub: false);
        await delHandler.ExecuteAsync(delUsage, ct);
        BuiltInCommandContext delMiss = CreateContext(workspaceId, mod, "bot.delquote", "delquote", ["99"], isSub: false);
        await delHandler.ExecuteAsync(delMiss, ct);
        BuiltInCommandContext delOk = CreateContext(workspaceId, mod, "bot.delquote", "delquote", ["2"], isSub: false);
        await delHandler.ExecuteAsync(delOk, ct);

        // QuoteService direct edge cases + QuotesPlugin already-registered permission.
        _ = (await quoteService.SearchAsync(workspaceId, "   ", ct)).Should().BeEmpty();
        Func<Task> badAdd = async () => _ = await quoteService.AddQuoteAsync(workspaceId, "   ", "A", cancellationToken: ct).ConfigureAwait(false);
        _ = await badAdd.Should().ThrowAsync<ArgumentException>();
        Func<Task> badEdit = async () => _ = await quoteService.EditQuoteAsync(workspaceId, 1, "   ", ct).ConfigureAwait(false);
        _ = await badEdit.Should().ThrowAsync<ArgumentException>();

        ServiceCollection pluginServices = new();
        PermissionRegistry registry = new();
        registry.Register(new PermissionDescriptor(BuiltInPermissionKeys.UiQuotesManage, "Quotes", "Existing", "Existing"));
        _ = pluginServices.AddSingleton<IPermissionRegistry>(registry);
        using ServiceProvider pluginProvider = pluginServices.BuildServiceProvider();
        QuotesPlugin plugin = new();
        await plugin.InitializeAsync(new SimplePluginContext(pluginProvider), ct);
        await plugin.ShutdownAsync(ct);
    }

    #endregion

    #region BettingCoverage

    /// <summary>
    /// Verifies <see cref="BetCommandHandler"/> error/management/permission paths, <see cref="BettingService"/> validation/rollback/payout branches,
    /// <see cref="BettingAutoLockParticipant"/>, and <see cref="BettingPlugin"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "BetCommandHandler")]
    public async Task BettingCoverageWhenExercisingHandlerServiceAndParticipantEdgeCasesHandlesAllBranches()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 10, 13, 0, 0, TimeSpan.Zero));
        InMemoryBettingStore store = new();
        InMemoryProfileStore profiles = new();
        Guid richId = profiles.Seed(workspaceId, "twitch", "u1", "Rich", 500);
        _ = profiles.Seed(workspaceId, "twitch", "u2", "Poor", 0);

        BettingService service = new(store, profiles, timeProvider: time);

        // FormatFailureReason coverage.
        string[] codes =
        [
            "pool_not_found",
            "pool_not_open",
            "pool_already_finalized",
            "invalid_option",
            "invalid_amount",
            "insufficient_points",
            "bet_below_minimum",
            "bet_above_maximum",
            "already_bet",
            "loyalty_store_unavailable",
            "custom_error",
        ];
        foreach (string code in codes)
        {
            _ = BetCommandHandler.FormatFailureReason(code).Should().NotBeNullOrWhiteSpace();
        }

        _ = BetCommandHandler.FormatFailureReason(null).Should().Be("bet rejected");

        // ComputeWinningPayout and MatchOption edge cases.
        _ = BettingService.ComputeWinningPayout(0, BettingPayoutMode.Parimutuel, 100, 100, 2m).Should().Be(0);
        _ = BettingService.ComputeWinningPayout(10, BettingPayoutMode.Parimutuel, 0, 0, 2m).Should().Be(0);
        _ = BettingService.ComputeWinningPayout(10, BettingPayoutMode.FixedOdds, 0, 0, 2.5m).Should().Be(25);
        _ = BettingService.MatchOption([], "   ").Should().BeNull();
        _ = BettingService.BuildDeterministicViewerId(workspaceId, "twitch", "u1").Should().NotBeEmpty();

        // OpenPoolAsync validation errors.
        Func<Task> emptyWs = async () => _ = await service.OpenPoolAsync(new BettingPoolCreateRequest(Guid.Empty, "T", [new("A"), new("B")]), ct).ConfigureAwait(false);
        _ = await emptyWs.Should().ThrowAsync<ArgumentException>();
        Func<Task> badRange = async () => _ = await service.OpenPoolAsync(new BettingPoolCreateRequest(workspaceId, "T", [new("A"), new("B")], MinBetPoints: 50, MaxBetPoints: 10), ct).ConfigureAwait(false);
        _ = await badRange.Should().ThrowAsync<ArgumentOutOfRangeException>();
        Func<Task> badOdds = async () => _ = await service.OpenPoolAsync(new BettingPoolCreateRequest(workspaceId, "T", [new("A", 0m), new("B")]), ct).ConfigureAwait(false);
        _ = await badOdds.Should().ThrowAsync<ArgumentOutOfRangeException>();
        Func<Task> tooFewOpts = async () => _ = await service.OpenPoolAsync(new BettingPoolCreateRequest(workspaceId, "T", [new(" "), new("A"), new("a")]), ct).ConfigureAwait(false);
        _ = await tooFewOpts.Should().ThrowAsync<ArgumentException>();

        // BetCommandHandler unavailable service & missing pool branches.
        PlatformUserIdentity host = new("twitch", "h1", "Host", PlatformUserDesignations.Broadcaster);
        PlatformUserIdentity mod = new("twitch", "m1", "Mod", PlatformUserDesignations.Moderator);
        PlatformUserIdentity viewer = new("twitch", "u1", "Rich", PlatformUserDesignations.None);

        BetCommandHandler noSvc = new();
        BuiltInCommandContext noSvcCtx = CreateContext(workspaceId, host, "bot.bet", "bet", [], isSub: false);
        await noSvc.ExecuteAsync(noSvcCtx, ct);
        _ = noSvcCtx.SentResponses.Should().ContainSingle();

        BetCommandHandler handler = new(service);
        BuiltInCommandContext noPoolStatus = CreateContext(workspaceId, viewer, "bot.bet", "bet", ["status", "missing"], isSub: false);
        await handler.ExecuteAsync(noPoolStatus, ct);
        BuiltInCommandContext noPoolLock = CreateContext(workspaceId, host, "bot.bet", "bet", ["lock", "missing"], isSub: false);
        await handler.ExecuteAsync(noPoolLock, ct);
        BuiltInCommandContext noPoolWin = CreateContext(workspaceId, host, "bot.bet", "bet", ["win", "1"], isSub: false);
        await handler.ExecuteAsync(noPoolWin, ct);
        BuiltInCommandContext winUsage = CreateContext(workspaceId, host, "bot.bet", "bet", ["win"], isSub: false);
        await handler.ExecuteAsync(winUsage, ct);
        BuiltInCommandContext noPoolCancel = CreateContext(workspaceId, host, "bot.bet", "bet", ["cancel", "missing"], isSub: false);
        await handler.ExecuteAsync(noPoolCancel, ct);
        BuiltInCommandContext openUsage1 = CreateContext(workspaceId, host, "bot.bet", "bet", ["open"], isSub: false);
        await handler.ExecuteAsync(openUsage1, ct);
        BuiltInCommandContext openUsage2 = CreateContext(workspaceId, host, "bot.bet", "bet", ["open", "OnlyOne"], isSub: false);
        await handler.ExecuteAsync(openUsage2, ct);
        BuiltInCommandContext betUsage1 = CreateContext(workspaceId, viewer, "bot.bet", "bet", ["1"], isSub: false);
        await handler.ExecuteAsync(betUsage1, ct);
        BuiltInCommandContext betUsage2 = CreateContext(workspaceId, viewer, "bot.bet", "bet", ["1", "   "], isSub: false);
        await handler.ExecuteAsync(betUsage2, ct);

        // Permission check branches via direct service & scope factory.
        StubPermissionService denyPerms = new(allow: false);
        ServiceCollection scopeSvcs = new();
        _ = scopeSvcs.AddScoped<IPermissionService>(_ => denyPerms);
        using ServiceProvider scopeProvider = scopeSvcs.BuildServiceProvider();
        BetCommandHandler directPermHandler = new(service, scopeFactory: null, permissionService: denyPerms);
        BetCommandHandler scopedPermHandler = new(service, scopeFactory: scopeProvider.GetRequiredService<IServiceScopeFactory>());
        BuiltInCommandContext lockDenied = CreateContext(workspaceId, viewer, "bot.bet", "bet", ["lock"], isSub: false);
        await directPermHandler.ExecuteAsync(lockDenied, ct);
        _ = lockDenied.Result?.Status.Should().Be(CommandDispatchStatus.PermissionDenied);
        BuiltInCommandContext winDenied = CreateContext(workspaceId, viewer, "bot.bet", "bet", ["win", "1"], isSub: false);
        await scopedPermHandler.ExecuteAsync(winDenied, ct);
        BuiltInCommandContext cancelDenied = CreateContext(workspaceId, viewer, "bot.bet", "bet", ["cancel"], isSub: false);
        await handler.ExecuteAsync(cancelDenied, ct);

        // Pool queries, open with space-separated options, failures, cancel, and rollback on AddWagerAsync failure.
        WorkspaceBettingPool pool = await service.OpenPoolAsync(new BettingPoolCreateRequest(
            workspaceId,
            "Bounded Pool",
            [new("Alpha"), new("Beta")],
            MinBetPoints: 20,
            MaxBetPoints: 200,
            LockDurationSeconds: 60), ct);

        _ = (await service.ListPoolsAsync(workspaceId, cancellationToken: ct)).Should().ContainSingle();
        _ = (await service.GetPoolBySlugAsync(workspaceId, pool.Slug, cancellationToken: ct)).Should().NotBeNull();

        _ = (await service.PlaceBetAsync(new BettingPlaceBetRequest(workspaceId, " ", "50", "twitch", "u1", "Rich", pool.Id), ct)).FailureReason.Should().Be("invalid_option");
        _ = (await service.PlaceBetAsync(new BettingPlaceBetRequest(workspaceId, "Alpha", " ", "twitch", "u1", "Rich", pool.Id), ct)).FailureReason.Should().Be("invalid_amount");
        _ = (await service.PlaceBetAsync(new BettingPlaceBetRequest(workspaceId, "Unknown", "50", "twitch", "u1", "Rich", pool.Id), ct)).FailureReason.Should().Be("invalid_option");
        _ = (await service.PlaceBetAsync(new BettingPlaceBetRequest(workspaceId, "Alpha", "5", "twitch", "u1", "Rich", pool.Id), ct)).FailureReason.Should().Be("bet_below_minimum");
        _ = (await service.PlaceBetAsync(new BettingPlaceBetRequest(workspaceId, "Alpha", "300", "twitch", "u1", "Rich", pool.Id), ct)).FailureReason.Should().Be("bet_above_maximum");
        _ = (await service.PlaceBetAsync(new BettingPlaceBetRequest(workspaceId, "Alpha", "xyz", "twitch", "u1", "Rich", pool.Id), ct)).FailureReason.Should().Be("invalid_amount");
        _ = (await service.PlaceBetAsync(new BettingPlaceBetRequest(workspaceId, "Alpha", "all", "twitch", "u2", "Poor", pool.Id), ct)).FailureReason.Should().Be("insufficient_points");
        _ = (await service.PlaceBetAsync(new BettingPlaceBetRequest(workspaceId, "Alpha", "50", "twitch", "u1", "Rich", Guid.CreateVersion7()), ct)).FailureReason.Should().Be("pool_not_found");

        BettingService noProfilesSvc = new(store);
        _ = (await noProfilesSvc.PlaceBetAsync(new BettingPlaceBetRequest(workspaceId, "Alpha", "50%", "twitch", "u1", "Rich", pool.Id), ct)).FailureReason.Should().Be("loyalty_store_unavailable");
        _ = (await noProfilesSvc.PlaceBetAsync(new BettingPlaceBetRequest(workspaceId, "Alpha", "50", "twitch", "u1", "Rich", pool.Id), ct)).FailureReason.Should().Be("loyalty_store_unavailable");

        // Rollback refund when store.AddWagerAsync throws.
        store.ThrowOnAddWager = true;
        Func<Task> wagerThrow = async () => _ = await service.PlaceBetAsync(new BettingPlaceBetRequest(workspaceId, "Alpha", "50", "twitch", "u1", "Rich", pool.Id, ViewerProfileId: richId), ct).ConfigureAwait(false);
        _ = await wagerThrow.Should().ThrowAsync<InvalidOperationException>();
        store.ThrowOnAddWager = false;
        _ = (await profiles.GetProfileAsync(workspaceId, "twitch", "u1", ct))!.Points.Should().Be(500);

        // Bet command handler failure & invalid open/win/lock/cancel paths.
        BuiltInCommandContext betFailCtx = CreateContext(workspaceId, viewer, "bot.bet", "bet", ["Nope", "50"], isSub: false);
        await handler.ExecuteAsync(betFailCtx, ct);
        BuiltInCommandContext winInvalidCtx = CreateContext(workspaceId, mod, "bot.bet", "bet", ["win", "Nope"], isSub: false);
        await handler.ExecuteAsync(winInvalidCtx, ct);
        BuiltInCommandContext cancelOkCtx = CreateContext(workspaceId, mod, "bot.bet", "bet", ["cancel", pool.Slug], isSub: false);
        await handler.ExecuteAsync(cancelOkCtx, ct);
        _ = cancelOkCtx.SentResponses.Should().ContainSingle(static r => r.Contains("canceled", StringComparison.OrdinalIgnoreCase));

        // Double lock / double cancel / resolve finalized error paths.
        _ = (await service.ResolvePoolAsync(workspaceId, Guid.CreateVersion7(), Guid.CreateVersion7(), ct)).FailureReason.Should().Be("pool_not_found");
        _ = (await service.ResolvePoolAsync(workspaceId, pool.Id, Guid.CreateVersion7(), ct)).FailureReason.Should().Be("pool_already_finalized");
        Func<Task> lockCanceled = async () => _ = await service.LockPoolAsync(workspaceId, pool.Id, ct).ConfigureAwait(false);
        _ = await lockCanceled.Should().ThrowAsync<InvalidOperationException>();

        // Open pool via space-separated syntax & BettingAutoLockParticipant direct store fallback (no service).
        BuiltInCommandContext openSpaces = CreateContext(workspaceId, host, "bot.bet", "bet", ["open", "Match", "Red", "Blue"], isSub: false);
        await handler.ExecuteAsync(openSpaces, ct);
        WorkspaceBettingPool? active = await service.GetActivePoolAsync(workspaceId, cancellationToken: ct);
        active!.LocksAtUtc = time.GetUtcNow();
        _ = await store.UpsertPoolAsync(active, cancellationToken: ct);

        BettingAutoLockParticipant nullParticipant = new();
        _ = (await nullParticipant.ProcessTimersAsync(time.GetUtcNow(), ct)).Should().Be(0);
        BettingAutoLockParticipant directLockParticipant = new(store);
        _ = (await directLockParticipant.ProcessTimersAsync(time.GetUtcNow().AddMinutes(1), ct)).Should().Be(1);

        // Lock already locked pool through command handler.
        BuiltInCommandContext relockCtx = CreateContext(workspaceId, host, "bot.bet", "bet", ["lock", active.Slug], isSub: false);
        await handler.ExecuteAsync(relockCtx, ct);

        // BettingPlugin already-registered permission + ShutdownAsync.
        ServiceCollection betPluginSvcs = new();
        PermissionRegistry betRegistry = new();
        betRegistry.Register(new PermissionDescriptor(BettingPlugin.UiBettingManagePermissionKey, "Betting", "Existing", "Existing"));
        _ = betPluginSvcs.AddSingleton<IPermissionRegistry>(betRegistry);
        using ServiceProvider betPluginProvider = betPluginSvcs.BuildServiceProvider();
        BettingPlugin bettingPlugin = new();
        await bettingPlugin.InitializeAsync(new SimplePluginContext(betPluginProvider), ct);
        await bettingPlugin.ShutdownAsync(ct);
    }

    #endregion

    #region QueuesCoverage

    /// <summary>
    /// Verifies <see cref="QueueCommandHandler"/>, <see cref="ViewerQueueService"/>, <see cref="ViewerQueueAutoCloseParticipant"/>,
    /// <see cref="ViewerQueueCategoryWatcherHostedService"/>, <see cref="ViewerQueueActiveEngagementContributor"/>, and <see cref="QueuesPlugin"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "QueueCommandHandler")]
    public async Task QueuesCoverageWhenExercisingAllCommandsLifecycleAndWatchersHandlesAllBranches()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 10, 14, 0, 0, TimeSpan.Zero));
        InMemoryQueueStore queueStore = new();
        InMemoryProfileStore profiles = new();
        Guid p1 = profiles.Seed(workspaceId, "twitch", "u1", "Alice", 500);
        InMemoryIdentityService identitySvc = new(profiles);
        ViewerQueueService service = new(queueStore, identityService: identitySvc, profileStore: profiles, timeProvider: time);

        PlatformUserIdentity host = new("twitch", "h1", "Host", PlatformUserDesignations.Broadcaster);
        PlatformUserIdentity mod = new("twitch", "m1", "Mod", PlatformUserDesignations.Moderator);
        PlatformUserIdentity viewer = new("twitch", "u1", "Alice", PlatformUserDesignations.None);

        // Unavailable service & no primary.
        QueueCommandHandler noSvc = new();
        BuiltInCommandContext ctxNoSvc = CreateContext(workspaceId, host, "bot.queue", "queue", [], isSub: false);
        await noSvc.ExecuteAsync(ctxNoSvc, ct);

        QueueCommandHandler handler = new(service, identitySvc);
        BuiltInCommandContext noPrimary = CreateContext(workspaceId, viewer, "bot.queue", "queue", [], isSub: false);
        await handler.ExecuteAsync(noPrimary, ct);
        BuiltInCommandContext noPrimaryJoin = CreateContext(workspaceId, viewer, "bot.queue", "queue", ["join"], isSub: false);
        await handler.ExecuteAsync(noPrimaryJoin, ct);
        BuiltInCommandContext unknownSlug = CreateContext(workspaceId, viewer, "bot.queue", "queue", ["ghost"], isSub: false);
        await handler.ExecuteAsync(unknownSlug, ct);
        BuiltInCommandContext badAction = CreateContext(workspaceId, viewer, "bot.queue", "queue", ["ghost", "dance"], isSub: false);
        await handler.ExecuteAsync(badAction, ct);

        // Create, list, update, set primary validation.
        WorkspaceViewerQueue draft = await service.CreateDraftAsync(new ViewerQueueDraft(
            workspaceId,
            "Main Queue",
            EntryCostPoints: 50,
            RefundOnLeave: true,
            RefundOnCancel: true,
            BoundGameCategory: "Chess",
            AutoActivateOnCategoryMatch: true,
            PromoteToPrimaryOnAutoActivate: true,
            AutoCloseDurationSeconds: 120), ct);
        _ = (await service.ListByWorkspaceAsync(workspaceId, cancellationToken: ct)).Should().ContainSingle();

        WorkspaceViewerQueue updated = await service.UpdateAsync(
            workspaceId,
            draft.Id,
            new ViewerQueueDraft(workspaceId, "Main Queue", EntryCostPoints: 50, RefundOnLeave: true, RefundOnCancel: true, BoundGameCategory: "Chess", AutoActivateOnCategoryMatch: true, PromoteToPrimaryOnAutoActivate: true, AutoCloseDurationSeconds: 120),
            ct);
        _ = updated.Title.Should().Be("Main Queue");

        Func<Task> draftPrimary = async () => _ = await service.SetPrimaryAsync(workspaceId, draft.Id, ct).ConfigureAwait(false);
        _ = await draftPrimary.Should().ThrowAsync<InvalidOperationException>();

        // Open, set primary, status, lock/unlock/close failure branches, list empty & >10 entries, pick invalid/empty, join/leave/position.
        BuiltInCommandContext openCtx = CreateContext(workspaceId, mod, "bot.queue", "queue", ["open", draft.Slug], isSub: false);
        await handler.ExecuteAsync(openCtx, ct);
        _ = await service.SetPrimaryAsync(workspaceId, draft.Id, ct);

        BuiltInCommandContext slugStatus = CreateContext(workspaceId, viewer, "bot.queue", "queue", [draft.Slug], isSub: false);
        await handler.ExecuteAsync(slugStatus, ct);
        BuiltInCommandContext emptyList = CreateContext(workspaceId, viewer, "bot.queue", "queue", ["list"], isSub: false);
        await handler.ExecuteAsync(emptyList, ct);
        BuiltInCommandContext emptyPick = CreateContext(workspaceId, mod, "bot.queue", "queue", ["pick"], isSub: false);
        await handler.ExecuteAsync(emptyPick, ct);
        BuiltInCommandContext badPickCount = CreateContext(workspaceId, mod, "bot.queue", "queue", ["pick", "0"], isSub: false);
        await handler.ExecuteAsync(badPickCount, ct);
        BuiltInCommandContext leaveMissing = CreateContext(workspaceId, viewer, "bot.queue", "queue", ["leave"], isSub: false);
        await handler.ExecuteAsync(leaveMissing, ct);
        BuiltInCommandContext posMissing = CreateContext(workspaceId, viewer, "bot.queue", "queue", ["position"], isSub: false);
        await handler.ExecuteAsync(posMissing, ct);

        // Join, duplicate join failure, position, leave with refund, fill > 10 entries, list truncated, clear.
        BuiltInCommandContext joinOk = CreateContext(workspaceId, viewer, "bot.queue", "queue", ["join", "hi"], isSub: false);
        await handler.ExecuteAsync(joinOk, ct);
        BuiltInCommandContext joinDup = CreateContext(workspaceId, viewer, "bot.queue", "queue", ["join"], isSub: false);
        await handler.ExecuteAsync(joinDup, ct);
        BuiltInCommandContext posHit = CreateContext(workspaceId, viewer, "bot.queue", "queue", ["pos"], isSub: false);
        await handler.ExecuteAsync(posHit, ct);
        BuiltInCommandContext leaveRefund = CreateContext(workspaceId, viewer, "bot.queue", "queue", ["leave"], isSub: false);
        await handler.ExecuteAsync(leaveRefund, ct);
        _ = leaveRefund.SentResponses.Should().ContainSingle(static r => r.Contains("refunded", StringComparison.OrdinalIgnoreCase));

        for (int i = 0; i < 12; i++)
        {
            string uid = $"fill-{i}";
            _ = profiles.Seed(workspaceId, "twitch", uid, $"User{i}", 100);
            _ = await service.JoinAsync(new ViewerQueueJoinRequest(workspaceId, draft.Id, "twitch", uid, $"User{i}"), ct);
        }

        BuiltInCommandContext longList = CreateContext(workspaceId, viewer, "bot.queue", "queue", ["list"], isSub: false);
        await handler.ExecuteAsync(longList, ct);
        _ = longList.SentResponses.Should().ContainSingle(static r => r.Contains("(+2 more)", StringComparison.Ordinal));

        BuiltInCommandContext clearCtx = CreateContext(workspaceId, host, "bot.queue", "queue", ["clear"], isSub: false);
        await handler.ExecuteAsync(clearCtx, ct);

        // Manage permission denied via direct and scoped permission services.
        StubPermissionService denyPerms = new(allow: false);
        ServiceCollection scopeSvcs = new();
        _ = scopeSvcs.AddScoped<IPermissionService>(_ => denyPerms);
        using ServiceProvider scopeProvider = scopeSvcs.BuildServiceProvider();
        QueueCommandHandler directDeny = new(service, identitySvc, scopeFactory: null, permissionService: denyPerms);
        QueueCommandHandler scopedDeny = new(service, identitySvc, scopeFactory: scopeProvider.GetRequiredService<IServiceScopeFactory>());
        BuiltInCommandContext denyCtx1 = CreateContext(workspaceId, viewer, "bot.queue", "queue", ["lock"], isSub: false);
        await directDeny.ExecuteAsync(denyCtx1, ct);
        _ = denyCtx1.Result?.Status.Should().Be(CommandDispatchStatus.PermissionDenied);
        BuiltInCommandContext denyCtx2 = CreateContext(workspaceId, viewer, "bot.queue", "queue", ["unlock"], isSub: false);
        await scopedDeny.ExecuteAsync(denyCtx2, ct);

        // Invalid state transitions through handler.
        BuiltInCommandContext reopenCtx = CreateContext(workspaceId, host, "bot.queue", "queue", ["open", draft.Slug], isSub: false);
        await handler.ExecuteAsync(reopenCtx, ct);
        BuiltInCommandContext badUnlock = CreateContext(workspaceId, host, "bot.queue", "queue", ["unlock"], isSub: false);
        await handler.ExecuteAsync(badUnlock, ct);
        BuiltInCommandContext lockOk = CreateContext(workspaceId, host, "bot.queue", "queue", ["lock"], isSub: false);
        await handler.ExecuteAsync(lockOk, ct);
        BuiltInCommandContext relock = CreateContext(workspaceId, host, "bot.queue", "queue", ["lock"], isSub: false);
        await handler.ExecuteAsync(relock, ct);
        BuiltInCommandContext closeOk = CreateContext(workspaceId, host, "bot.queue", "queue", ["close"], isSub: false);
        await handler.ExecuteAsync(closeOk, ct);
        BuiltInCommandContext reclose = CreateContext(workspaceId, host, "bot.queue", "queue", [draft.Slug, "close"], isSub: false);
        await handler.ExecuteAsync(reclose, ct);

        Func<Task> updateClosed = async () => _ = await service.UpdateAsync(workspaceId, draft.Id, new ViewerQueueDraft(workspaceId, "Nope"), ct).ConfigureAwait(false);
        _ = await updateClosed.Should().ThrowAsync<InvalidOperationException>();

        // AutoCloseParticipant direct store fallback & null store.
        WorkspaceViewerQueue expQueue = await service.CreateDraftAsync(new ViewerQueueDraft(workspaceId, "Expire Direct", AutoCloseDurationSeconds: 10), ct);
        _ = await service.OpenAsync(workspaceId, expQueue.Id, cancellationToken: ct);
        expQueue = (await queueStore.GetByIdAsync(workspaceId, expQueue.Id, cancellationToken: ct))!;
        expQueue.ClosesAtUtc = time.GetUtcNow();
        _ = await queueStore.UpsertQueueAsync(expQueue, ct);

        _ = (await new ViewerQueueAutoCloseParticipant().ProcessTimersAsync(time.GetUtcNow(), ct)).Should().Be(0);
        _ = (await new ViewerQueueAutoCloseParticipant(queueStore).ProcessTimersAsync(time.GetUtcNow().AddSeconds(1), ct)).Should().Be(1);

        // ActiveEngagementContributor null store.
        _ = (await new ViewerQueueActiveEngagementContributor().CheckActiveEngagementAsync(workspaceId, p1, "twitch", "u1", ct)).IsBlocked.Should().BeFalse();

        // Category watcher edge cases (unrelated event, empty category, non-matching draft, failing OpenAsync).
        using InMemoryEventBus bus = new(NullLogger<InMemoryEventBus>.Instance);
        using ViewerQueueCategoryWatcherHostedService watcher = new(bus, queueStore, service, NullLogger<ViewerQueueCategoryWatcherHostedService>.Instance);
        await watcher.StartAsync(ct);
        await bus.PublishAsync(new NormalizedPlatformEvent(workspaceId, "twitch", PlatformEventOrigin.Primary, "c1", "chan", "m1", "chat.message", OccurredAtUtc: time.GetUtcNow(), Metadata: new Dictionary<string, string>()), ct);
        await bus.PublishAsync(new NormalizedPlatformEvent(workspaceId, "twitch", PlatformEventOrigin.Primary, "c1", "chan", "m2", "channel.update", OccurredAtUtc: time.GetUtcNow(), Metadata: new Dictionary<string, string>()), ct);
        await bus.PublishAsync(new NormalizedPlatformEvent(Guid.Empty, "twitch", PlatformEventOrigin.Primary, "c1", "chan", "m3", "channel.update", OccurredAtUtc: time.GetUtcNow(), Metadata: new Dictionary<string, string> { ["categoryName"] = "Chess" }), ct);
        await watcher.StopAsync(ct);

        // QueuesPlugin already-registered permission.
        ServiceCollection qPluginSvcs = new();
        PermissionRegistry qRegistry = new();
        qRegistry.Register(new PermissionDescriptor(QueuesPlugin.UiQueuesManagePermissionKey, "Queues", "Existing", "Existing"));
        _ = qPluginSvcs.AddSingleton<IPermissionRegistry>(qRegistry);
        using ServiceProvider qPluginProvider = qPluginSvcs.BuildServiceProvider();
        QueuesPlugin qPlugin = new();
        await qPlugin.InitializeAsync(new SimplePluginContext(qPluginProvider), ct);
        await qPlugin.ShutdownAsync(ct);
    }

    #endregion

    /// <summary>
    /// Creates a <see cref="BuiltInCommandContext"/> for testing command handlers.
    /// </summary>
    private static BuiltInCommandContext CreateContext(
        Guid workspaceId,
        PlatformUserIdentity actor,
        string commandId,
        string trigger,
        IReadOnlyList<string> args,
        bool isSub) =>
        new(
            new StubInvocation(workspaceId, actor, trigger, args),
            commandId,
            trigger,
            isSubCommandInvocation: isSub,
            args,
            string.Join(' ', args),
            actorIdentity: actor);

    /// <summary>
    /// Minimal <see cref="IPermissionService"/> driven by a predicate.
    /// </summary>
    /// <param name="predicate">Predicate determining whether a permission key is allowed.</param>
    private sealed class StubPermissionService(Func<string, bool> predicate) : IPermissionService
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="StubPermissionService"/> class with a fixed result.
        /// </summary>
        /// <param name="allow">Whether all checks return allowed.</param>
        public StubPermissionService(bool allow)
            : this(_ => allow)
        {
        }

        /// <inheritdoc/>
        public ValueTask<PermissionEvaluationResult> EvaluateAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(predicate(permissionKey)
                ? new PermissionEvaluationResult(true, PermissionState.Allow, "stub")
                : new PermissionEvaluationResult(false, PermissionState.Deny, "stub"));

        /// <inheritdoc/>
        public ValueTask<bool> IsAllowedAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(predicate(permissionKey));

        /// <inheritdoc/>
        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(Guid workspaceId, string permissionKey, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(Guid workspaceId, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(Guid workspaceId, PlatformUserIdentity actor, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(WorkspaceResourceQuotas.DefaultBaseline);
    }

    /// <summary>
    /// Minimal <see cref="IPluginContext"/> exposing a service provider.
    /// </summary>
    /// <param name="services">The backing service provider.</param>
    private sealed class SimplePluginContext(IServiceProvider services) : IPluginContext
    {
        /// <inheritdoc/>
        public IServiceProvider Services { get; } = services;

        /// <inheritdoc/>
        public IEventBus EventBus => throw new NotSupportedException();

        /// <inheritdoc/>
        public ILoggerFactory LoggerFactory => NullLoggerFactory.Instance;
    }

    /// <summary>
    /// Minimal <see cref="ICommandInvocation"/> stub.
    /// </summary>
    private sealed class StubInvocation(Guid workspaceId, PlatformUserIdentity actor, string trigger, IReadOnlyList<string> args) : ICommandInvocation
    {
        /// <inheritdoc/>
        public Guid WorkspaceId { get; } = workspaceId;

        /// <inheritdoc/>
        public string PlatformId => actor.PlatformId;

        /// <inheritdoc/>
        public IChatUser Sender { get; } = new StubUser(actor);

        /// <inheritdoc/>
        public string RawText => $"!{trigger} {this.RawArguments}".Trim();

        /// <inheritdoc/>
        public string MessageId => "msg-cov";

        /// <inheritdoc/>
        public DateTimeOffset ReceivedAtUtc => DateTimeOffset.UtcNow;

        /// <inheritdoc/>
        public string Prefix => "!";

        /// <inheritdoc/>
        public string Trigger => trigger;

        /// <inheritdoc/>
        public IReadOnlyList<string> Arguments { get; } = args;

        /// <inheritdoc/>
        public string RawArguments => string.Join(' ', this.Arguments);

        /// <inheritdoc/>
        public IReadOnlyDictionary<string, string> Metadata { get; } = new Dictionary<string, string>();
    }

    /// <summary>
    /// Minimal <see cref="IChatUser"/> stub.
    /// </summary>
    private sealed class StubUser(PlatformUserIdentity actor) : IChatUser
    {
        /// <inheritdoc/>
        public string PlatformId => actor.PlatformId;

        /// <inheritdoc/>
        public string PlatformUserId => actor.PlatformUserId;

        /// <inheritdoc/>
        public string Username => actor.Username;

        /// <inheritdoc/>
        public string DisplayName => actor.Username;

        /// <inheritdoc/>
        public PlatformUserDesignations Designations => actor.Designations;
    }

    /// <summary>
    /// In-memory <see cref="IQuoteStore"/>.
    /// </summary>
    private sealed class InMemoryQuoteStore : IQuoteStore
    {
        /// <summary>
        /// Stored quotes per workspace.
        /// </summary>
        private readonly Dictionary<Guid, List<WorkspaceQuote>> _data = [];

        /// <summary>
        /// Monotonic next quote number per workspace.
        /// </summary>
        private readonly Dictionary<Guid, int> _next = [];

        /// <inheritdoc/>
        public ValueTask<WorkspaceQuote> AddQuoteAsync(Guid workspaceId, string text, string authorDisplayName, string? gameCategory, DateTimeOffset createdAtUtc, CancellationToken cancellationToken = default)
        {
            int n = this._next.GetValueOrDefault(workspaceId, 1);
            this._next[workspaceId] = n + 1;
            WorkspaceQuote q = new() { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, QuoteNumber = n, Text = text, AuthorDisplayName = authorDisplayName, GameCategory = gameCategory, CreatedAtUtc = createdAtUtc };
            if (!this._data.TryGetValue(workspaceId, out List<WorkspaceQuote>? list))
            {
                list = [];
                this._data[workspaceId] = list;
            }

            list.Add(q);
            return ValueTask.FromResult(q);
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceQuote?> GetByNumberAsync(Guid workspaceId, int quoteNumber, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._data.GetValueOrDefault(workspaceId)?.FirstOrDefault(q => q.QuoteNumber == quoteNumber));

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceQuote>> SearchAsync(Guid workspaceId, string query, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceQuote>>([.. (this._data.GetValueOrDefault(workspaceId) ?? []).Where(q => q.Text.Contains(query, StringComparison.OrdinalIgnoreCase)).OrderBy(static q => q.QuoteNumber)]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceQuote>> ListAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceQuote>>([.. (this._data.GetValueOrDefault(workspaceId) ?? []).OrderBy(static q => q.QuoteNumber)]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceQuote?> EditQuoteAsync(Guid workspaceId, int quoteNumber, string newText, CancellationToken cancellationToken = default)
        {
            WorkspaceQuote? q = this._data.GetValueOrDefault(workspaceId)?.FirstOrDefault(x => x.QuoteNumber == quoteNumber);
            q?.Text = newText;

            return ValueTask.FromResult(q);
        }

        /// <inheritdoc/>
        public ValueTask<bool> DeleteQuoteAsync(Guid workspaceId, int quoteNumber, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._data.GetValueOrDefault(workspaceId)?.RemoveAll(x => x.QuoteNumber == quoteNumber) > 0);
    }

    /// <summary>
    /// In-memory <see cref="IBettingStore"/> with an optional fault injection flag on <see cref="AddWagerAsync"/>.
    /// </summary>
    private sealed class InMemoryBettingStore : IBettingStore
    {
        /// <summary>
        /// Stored pools keyed by identifier.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceBettingPool> _pools = [];

        /// <summary>
        /// Gets or sets a value indicating whether <see cref="AddWagerAsync"/> should throw to test rollback logic.
        /// </summary>
        public bool ThrowOnAddWager { get; set; }

        /// <inheritdoc/>
        public ValueTask<WorkspaceBettingPool?> GetByIdAsync(Guid workspaceId, Guid poolId, bool includeDetails = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._pools.TryGetValue(poolId, out WorkspaceBettingPool? p) && p.WorkspaceId == workspaceId ? p : null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceBettingPool?> GetBySlugAsync(Guid workspaceId, string slug, bool includeDetails = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._pools.Values.FirstOrDefault(p => p.WorkspaceId == workspaceId && string.Equals(p.Slug, slug, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc/>
        public ValueTask<WorkspaceBettingPool?> GetActivePoolAsync(Guid workspaceId, bool includeDetails = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._pools.Values.FirstOrDefault(p => p.WorkspaceId == workspaceId && p.Status is BettingPoolStatus.Open or BettingPoolStatus.Locked));

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceBettingPool>> ListPoolsAsync(Guid workspaceId, bool includeClosed = true, bool includeDetails = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceBettingPool>>([.. this._pools.Values.Where(p => p.WorkspaceId == workspaceId && (includeClosed || p.Status is BettingPoolStatus.Open or BettingPoolStatus.Locked))]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<string>> GetExistingSlugsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<string>>([.. this._pools.Values.Where(p => p.WorkspaceId == workspaceId).Select(static p => p.Slug)]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceBettingPool> UpsertPoolAsync(WorkspaceBettingPool pool, bool replaceOptions = false, CancellationToken cancellationToken = default)
        {
            this._pools[pool.Id] = pool;
            return ValueTask.FromResult(pool);
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceBettingWager> AddWagerAsync(WorkspaceBettingWager wager, CancellationToken cancellationToken = default)
        {
            if (this.ThrowOnAddWager)
            {
                throw new InvalidOperationException("Simulated wager persistence failure.");
            }

            this._pools[wager.PoolId].Wagers.Add(wager);
            return ValueTask.FromResult(wager);
        }

        /// <inheritdoc/>
        public ValueTask UpdateWagersAsync(IReadOnlyList<WorkspaceBettingWager> wagers, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceBettingPool>> GetOpenPoolsWithDueLocksAsync(DateTimeOffset utcNow, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceBettingPool>>([.. this._pools.Values.Where(p => p.Status == BettingPoolStatus.Open && p.LocksAtUtc.HasValue && p.LocksAtUtc.Value <= utcNow)]);

        /// <inheritdoc/>
        public ValueTask<bool> DeletePoolAsync(Guid workspaceId, Guid poolId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._pools.Remove(poolId));
    }

    /// <summary>
    /// In-memory <see cref="IViewerQueueStore"/>.
    /// </summary>
    private sealed class InMemoryQueueStore : IViewerQueueStore
    {
        /// <summary>
        /// Stored queues keyed by identifier.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceViewerQueue> _queues = [];

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueue?> GetByIdAsync(Guid workspaceId, Guid queueId, bool includeEntries = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._queues.TryGetValue(queueId, out WorkspaceViewerQueue? q) && q.WorkspaceId == workspaceId ? q : null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueue?> GetBySlugAsync(Guid workspaceId, string slug, bool includeEntries = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._queues.Values.FirstOrDefault(q => q.WorkspaceId == workspaceId && string.Equals(q.Slug, slug, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueue?> GetPrimaryActiveAsync(Guid workspaceId, bool includeEntries = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._queues.Values.FirstOrDefault(q => q.WorkspaceId == workspaceId && q.IsPrimary && q.Status is EngagementInstanceStatus.Open or EngagementInstanceStatus.Locked));

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerQueue>> ListByWorkspaceAsync(Guid workspaceId, bool includeClosed = true, bool includeEntries = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceViewerQueue>>([.. this._queues.Values.Where(q => q.WorkspaceId == workspaceId && (includeClosed || q.Status != EngagementInstanceStatus.Closed))]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<string>> GetExistingSlugsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<string>>([.. this._queues.Values.Where(q => q.WorkspaceId == workspaceId).Select(static q => q.Slug)]);

        /// <inheritdoc/>
        public ValueTask<int> CountActiveAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._queues.Values.Count(q => q.WorkspaceId == workspaceId && q.Status is EngagementInstanceStatus.Open or EngagementInstanceStatus.Locked));

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueue> UpsertQueueAsync(WorkspaceViewerQueue queue, CancellationToken cancellationToken = default)
        {
            if (queue.IsPrimary)
            {
                foreach (WorkspaceViewerQueue other in this._queues.Values.Where(q => q.WorkspaceId == queue.WorkspaceId && q.Id != queue.Id))
                {
                    other.IsPrimary = false;
                }
            }

            this._queues[queue.Id] = queue;
            return ValueTask.FromResult(queue);
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueue?> SetPrimaryAsync(Guid workspaceId, Guid queueId, DateTimeOffset updatedAtUtc, CancellationToken cancellationToken = default)
        {
            if (!this._queues.TryGetValue(queueId, out WorkspaceViewerQueue? target) || target.WorkspaceId != workspaceId)
            {
                return ValueTask.FromResult<WorkspaceViewerQueue?>(null);
            }

            foreach (WorkspaceViewerQueue other in this._queues.Values.Where(q => q.WorkspaceId == workspaceId))
            {
                other.IsPrimary = other.Id == queueId;
            }

            target.UpdatedAtUtc = updatedAtUtc;
            return ValueTask.FromResult<WorkspaceViewerQueue?>(target);
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueueEntry> AddEntryAsync(WorkspaceViewerQueueEntry entry, CancellationToken cancellationToken = default)
        {
            this._queues[entry.QueueId].Entries.Add(entry);
            return ValueTask.FromResult(entry);
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueueEntry> UpdateEntryAsync(WorkspaceViewerQueueEntry entry, CancellationToken cancellationToken = default) => ValueTask.FromResult(entry);

        /// <inheritdoc/>
        public ValueTask UpdateEntriesAsync(IReadOnlyList<WorkspaceViewerQueueEntry> entries, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerQueue>> GetOpenQueuesWithDueTimersAsync(DateTimeOffset utcNow, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceViewerQueue>>([.. this._queues.Values.Where(q => q.Status == EngagementInstanceStatus.Open && q.ClosesAtUtc.HasValue)]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerQueue>> GetAutoActivateCandidatesAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceViewerQueue>>([.. this._queues.Values.Where(q => q.WorkspaceId == workspaceId && q.Status == EngagementInstanceStatus.Draft && q.AutoActivateOnCategoryMatch)]);

        /// <inheritdoc/>
        public ValueTask<bool> HasActiveWaitingEntryAsync(Guid workspaceId, Guid viewerProfileId, string? platformId = null, string? platformUserId = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }

    /// <summary>
    /// Minimal in-memory <see cref="IViewerProfileStore"/>.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Tests normalize keys to lowercase invariant.")]
    private sealed class InMemoryProfileStore : IViewerProfileStore
    {
        /// <summary>
        /// Profiles keyed by canonical identifier.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceViewerProfile> _profiles = [];

        /// <summary>
        /// Lookup map from platform tuple to canonical profile identifier.
        /// </summary>
        private readonly Dictionary<(Guid, string, string), Guid> _map = [];

        /// <summary>
        /// Seeds a viewer profile with an initial points balance.
        /// </summary>
        public Guid Seed(Guid workspaceId, string platformId, string userId, string displayName, long points)
        {
            Guid id = Guid.CreateVersion7();
            string p = platformId.ToLowerInvariant();
            string u = userId.ToLowerInvariant();
            WorkspaceViewerProfile profile = new() { Id = id, WorkspaceId = workspaceId, LastKnownLogin = u, LastKnownDisplayName = displayName, Points = points, UpdatedAtUtc = DateTimeOffset.UtcNow };
            profile.Identities.Add(new WorkspaceViewerIdentity { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, ViewerProfileId = id, PlatformId = p, PlatformUserId = u, DisplayName = displayName, IsPrimary = true, LinkedAtUtc = DateTimeOffset.UtcNow });
            this._profiles[id] = profile;
            this._map[(workspaceId, p, u)] = id;
            return id;
        }

        /// <inheritdoc/>
        public ValueTask<Guid?> ResolveProfileIdAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._map.TryGetValue((workspaceId, platformId.ToLowerInvariant(), platformUserId.ToLowerInvariant()), out Guid id) ? (Guid?)id : null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerIdentity>> GetIdentitiesAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceViewerIdentity>>(this._profiles.TryGetValue(viewerProfileId, out WorkspaceViewerProfile? p) ? [.. p.Identities] : []);

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerProfile?> GetCanonicalProfileAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.GetValueOrDefault(viewerProfileId));

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            this._map.TryGetValue((workspaceId, platformId.ToLowerInvariant(), platformUserId.ToLowerInvariant()), out Guid id) && this._profiles.TryGetValue(id, out WorkspaceViewerProfile? p)
                ? ValueTask.FromResult<ViewerLoyaltyProfile?>(new ViewerLoyaltyProfile(p.Id, workspaceId, platformId, platformUserId, p.LastKnownLogin, p.LastKnownDisplayName, p.Points, 0L, 0L, p.UpdatedAtUtc))
                : ValueTask.FromResult<ViewerLoyaltyProfile?>(null);

        /// <inheritdoc/>
        public ValueTask<bool> TrySpendPointsAsync(Guid workspaceId, string platformId, string platformUserId, long cost, CancellationToken cancellationToken = default)
        {
            if (cost == 0L)
            {
                return ValueTask.FromResult(true);
            }

            if (!this._map.TryGetValue((workspaceId, platformId.ToLowerInvariant(), platformUserId.ToLowerInvariant()), out Guid id) || this._profiles[id].Points < cost)
            {
                return ValueTask.FromResult(false);
            }

            this._profiles[id].Points -= cost;
            return ValueTask.FromResult(true);
        }

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> AdjustPointsAsync(Guid workspaceId, string platformId, string platformUserId, long delta, CancellationToken cancellationToken = default)
        {
            Guid id = this._map[(workspaceId, platformId.ToLowerInvariant(), platformUserId.ToLowerInvariant())];
            WorkspaceViewerProfile p = this._profiles[id];
            p.Points += delta;
            return ValueTask.FromResult(new ViewerLoyaltyProfile(p.Id, workspaceId, platformId, platformUserId, p.LastKnownLogin, p.LastKnownDisplayName, p.Points, 0L, 0L, p.UpdatedAtUtc));
        }

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileByLoginAsync(Guid workspaceId, string platformId, string login, CancellationToken cancellationToken = default) => ValueTask.FromResult<ViewerLoyaltyProfile?>(null);

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> GetOrCreateProfileAsync(Guid workspaceId, string platformId, string platformUserId, string login, string displayName, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<ViewerLoyaltyProfile>> GetTopByPointsAsync(Guid workspaceId, int count = 10, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<ViewerLoyaltyProfile>>([]);

        /// <inheritdoc/>
        public ValueTask AddWatchTimeAndXpAsync(Guid workspaceId, string platformId, string platformUserId, long watchTimeSecondsDelta, long chatXpDelta, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask FlushIdentityUpdatesAsync(IReadOnlyList<ViewerIdentityFlushItem> items, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask FlushTelemetryDeltasAsync(IReadOnlyList<ViewerTelemetryFlushItem> items, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<FollowRecordResult> RecordFollowAsync(Guid workspaceId, string platformId, string platformUserId, string? login, string? displayName, DateTimeOffset followedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<bool> HasEverFollowedAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> SetPointsAsync(Guid workspaceId, string platformId, string platformUserId, long points, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PointTransferResult> TryTransferPointsAsync(Guid workspaceId, string platformId, string fromPlatformUserId, string toPlatformUserId, long amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PointTransferResult> TryTransferPointsAsync(Guid workspaceId, string fromPlatformId, string fromPlatformUserId, string toPlatformId, string toPlatformUserId, long amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerIdentityLinkResult> ConnectIdentityAsync(Guid workspaceId, Guid targetProfileId, string platformId, string platformUserId, string? login, string? displayName, DateTimeOffset linkedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerIdentityUnlinkResult> DisconnectIdentityAsync(Guid workspaceId, Guid viewerProfileId, string platformId, string platformUserId, DateTimeOffset unlinkedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<InactivityDecayResult> ApplyInactivityDecayAsync(Guid workspaceId, DateTimeOffset inactiveBeforeUtc, LoyaltyDecayMode mode, decimal decayValue, long floorPoints, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerProfileMergeResult> MergeProfilesAsync(Guid workspaceId, string sourcePlatformId, string sourcePlatformUserId, string targetPlatformId, string targetPlatformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerDataErasureResult> DeleteViewerDataAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    /// <summary>
    /// Minimal <see cref="IViewerIdentityService"/> delegating to <see cref="InMemoryProfileStore"/>.
    /// </summary>
    private sealed class InMemoryIdentityService(InMemoryProfileStore store) : IViewerIdentityService
    {
        /// <inheritdoc/>
        public ValueTask<ViewerIdentityLinkResult> ConnectIdentityAsync(Guid workspaceId, Guid targetProfileId, string platformId, string platformUserId, string? login = null, string? displayName = null, Guid? actorUserId = null, string? actorDisplayName = null, AuditSource auditSource = AuditSource.WebUI, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerIdentityUnlinkResult> DisconnectIdentityAsync(Guid workspaceId, Guid viewerProfileId, string platformId, string platformUserId, Guid? actorUserId = null, string? actorDisplayName = null, AuditSource auditSource = AuditSource.WebUI, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerIdentity>> GetIdentitiesAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            store.GetIdentitiesAsync(workspaceId, viewerProfileId, cancellationToken);

        /// <inheritdoc/>
        public ValueTask<Guid?> ResolveProfileIdAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            store.ResolveProfileIdAsync(workspaceId, platformId, platformUserId, cancellationToken);
    }
}
