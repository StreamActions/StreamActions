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
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Commands;
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Permissions;
using StreamActions.Core.Raffles;
using StreamActions.Core.Tests.Commands;
using StreamActions.Core.Workspaces;
using System.Diagnostics.CodeAnalysis;
using Xunit;

namespace StreamActions.Core.Tests.Raffles;

/// <summary>
/// Additional unit tests covering edge cases, command branches, interceptors, plugin registration,
/// weight stacking, and lifecycle guards across <c>StreamActions.Core.Raffles</c>.
/// </summary>
[SuppressMessage("Naming", "CA1707:Identifiers should not contain underscores", Justification = "xUnit test method naming convention.")]
public sealed class RafflesCoverageTests
{
    #region RaffleKeywordEntryInterceptor

    /// <summary>
    /// Verifies that <see cref="RaffleKeywordEntryInterceptor.TryInterceptAsync"/> returns <see langword="false"/>
    /// for missing services, blank messages, raffle/ticket command messages, and unmatched keywords.
    /// </summary>
    [Theory]
    [Trait("Member", "TryInterceptAsync")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("!raffle enter")]
    [InlineData("!ticket 2")]
    [InlineData("unmatched")]
    public async Task TryInterceptAsync_WhenServiceMissingOrMessageNotEligible_ReturnsFalse(string text)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        RaffleKeywordEntryInterceptor noService = new();
        ChatMessage msg = CreateChatMessage(workspaceId, "twitch", "u1", "alice", "Alice", text);

        _ = (await noService.TryInterceptAsync(msg, ct)).Should().BeFalse();

        InMemoryRaffleStore store = new();
        RaffleService service = new(store);
        WorkspaceRaffle raffle = await service.CreateDraftAsync(new RaffleDraft(workspaceId, "Keyword", Keyword: "enternow"), ct);
        _ = await service.OpenAsync(workspaceId, raffle.Id, cancellationToken: ct);

        RaffleKeywordEntryInterceptor interceptor = new(service);
        _ = interceptor.Order.Should().Be(60);
        _ = interceptor.ReceiveCommandMessages.Should().BeTrue();
        _ = (await interceptor.TryInterceptAsync(msg, ct)).Should().BeFalse();
    }

    /// <summary>
    /// Verifies that <see cref="RaffleKeywordEntryInterceptor.TryInterceptAsync"/> prefers the primary open raffle
    /// and falls back to username when platform user ID is blank.
    /// </summary>
    [Fact]
    [Trait("Member", "TryInterceptAsync")]
    public async Task TryInterceptAsync_WhenKeywordMatchesMultipleOpenRaffles_EntersPrimaryUsingUsernameFallback()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        InMemoryRaffleStore store = new();
        RaffleService service = new(store);

        WorkspaceRaffle nonPrimary = await service.CreateDraftAsync(new RaffleDraft(workspaceId, "Secondary", Keyword: "win"), ct);
        _ = await service.OpenAsync(workspaceId, nonPrimary.Id, setAsPrimary: false, cancellationToken: ct);
        WorkspaceRaffle primary = await service.CreateDraftAsync(new RaffleDraft(workspaceId, "Primary", Keyword: "win"), ct);
        _ = await service.OpenAsync(workspaceId, primary.Id, setAsPrimary: true, cancellationToken: ct);

        RaffleKeywordEntryInterceptor interceptor = new(service);
        ChatMessage msg = CreateChatMessage(workspaceId, "twitch", "", "FallbackUser", "Fallback", "  WIN  ");

        _ = (await interceptor.TryInterceptAsync(msg, ct)).Should().BeTrue();
        WorkspaceRaffle? reloadedPrimary = await service.GetByIdAsync(workspaceId, primary.Id, cancellationToken: ct);
        WorkspaceRaffle? reloadedSecondary = await service.GetByIdAsync(workspaceId, nonPrimary.Id, cancellationToken: ct);
        _ = reloadedPrimary!.Entries.Should().ContainSingle(static e => e.PlatformUserId == "fallbackuser");
        _ = reloadedSecondary!.Entries.Should().BeEmpty();
    }

    #endregion

    #region RaffleCommandHandler

    /// <summary>
    /// Verifies that <see cref="RaffleCommandHandler.FormatFailureReason"/> maps every known failure code
    /// and passes through unknown codes.
    /// </summary>
    [Theory]
    [Trait("Member", "FormatFailureReason")]
    [InlineData("raffle_not_open", "the raffle is not open")]
    [InlineData("raffle_not_drawable", "the raffle must be open or locked to draw")]
    [InlineData("no_eligible_entries", "there are no eligible entries remaining in the pool")]
    [InlineData("invalid_entry_count", "entry count must be at least 1")]
    [InlineData("max_entries_reached", "you have reached the maximum entries allowed")]
    [InlineData("already_won", "you have already won this raffle")]
    [InlineData("insufficient_points", "insufficient loyalty points")]
    [InlineData("insufficient_points_balance", "minimum points balance not met")]
    [InlineData("platform_not_allowed", "this platform is not allowed for this raffle")]
    [InlineData("linked_platform_required", "an eligible linked platform account is required")]
    [InlineData("follower_required", "followers only")]
    [InlineData("vip_required", "VIPs only")]
    [InlineData("subscription_tier_required", "required subscription tier not met")]
    [InlineData("discord_role_required", "required Discord role not held")]
    [InlineData("custom_group_required", "required permission group membership not met")]
    [InlineData(null, "action rejected")]
    [InlineData("custom_reason", "custom_reason")]
    public void FormatFailureReason_ForAllReasons_ReturnsExpectedDescription(string? reason, string expected) =>
        RaffleCommandHandler.FormatFailureReason(reason).Should().Be(expected);

    /// <summary>
    /// Verifies <see cref="RaffleCommandHandler.ExecuteAsync"/> handles unavailable services, missing primary raffles,
    /// invalid syntax, unknown slugs, DI-resolved services, and localized replies.
    /// </summary>
    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task RaffleCommandHandler_ExecuteAsync_HandlesUnavailableParsingErrorsAndLocalization()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();

        StubLocalizer localizer = new(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["raffleUnavailable"] = "CUSTOM UNAVAILABLE {sender}",
        });
        RaffleCommandHandler noServiceHandler = new(raffleService: null, scopeFactory: null, localizer: localizer);
        BuiltInCommandContext unavailableCtx = CreateContext(workspaceId, "bot.raffle", "raffle", []);
        await noServiceHandler.ExecuteAsync(unavailableCtx, ct);
        _ = unavailableCtx.SentResponses.Should().ContainSingle().Which.Should().Be("CUSTOM UNAVAILABLE Alice");

        InMemoryRaffleStore store = new();
        RaffleService service = new(store);
        ServiceCollection sc = new();
        _ = sc.AddSingleton<IRaffleService>(service);
        using ServiceProvider sp = sc.BuildServiceProvider();

        RaffleCommandHandler diHandler = new(raffleService: null, scopeFactory: null, localizer: new StubLocalizer(new Dictionary<string, string>(StringComparer.Ordinal)));

        BuiltInCommandContext noPrimaryEmpty = CreateContext(workspaceId, "bot.raffle", "raffle", [], services: sp);
        await diHandler.ExecuteAsync(noPrimaryEmpty, ct);
        _ = noPrimaryEmpty.SentResponses.Should().ContainSingle().Which.Should().Contain("no active primary raffle");

        BuiltInCommandContext noPrimaryAction = CreateContext(workspaceId, "bot.raffle", "raffle", ["status"], services: sp);
        await diHandler.ExecuteAsync(noPrimaryAction, ct);
        _ = noPrimaryAction.SentResponses.Should().ContainSingle().Which.Should().Contain("no active primary raffle");

        BuiltInCommandContext badSlugCount = CreateContext(workspaceId, "bot.raffle", "raffle", ["enter", "my-slug", "notanint"], services: sp);
        await diHandler.ExecuteAsync(badSlugCount, ct);
        _ = badSlugCount.SentResponses.Should().ContainSingle().Which.Should().Contain("usage:");

        BuiltInCommandContext badSecondAction = CreateContext(workspaceId, "bot.raffle", "raffle", ["my-slug", "bogus"], services: sp);
        await diHandler.ExecuteAsync(badSecondAction, ct);
        _ = badSecondAction.SentResponses.Should().ContainSingle().Which.Should().Contain("usage:");

        BuiltInCommandContext badSlugActionCount = CreateContext(workspaceId, "bot.raffle", "raffle", ["my-slug", "enter", "xyz"], services: sp);
        await diHandler.ExecuteAsync(badSlugActionCount, ct);
        _ = badSlugActionCount.SentResponses.Should().ContainSingle().Which.Should().Contain("usage:");

        BuiltInCommandContext notFoundCtx = CreateContext(workspaceId, "bot.raffle", "raffle", ["missing-slug"], services: sp);
        await diHandler.ExecuteAsync(notFoundCtx, ct);
        _ = notFoundCtx.SentResponses.Should().ContainSingle().Which.Should().Contain("was not found");

        WorkspaceRaffle draft = await service.CreateDraftAsync(new RaffleDraft(workspaceId, "Fun Raffle", Slug: "fun", MaxEntriesPerViewer: 3), ct);
        _ = await service.OpenAsync(workspaceId, draft.Id, cancellationToken: ct);

        BuiltInCommandContext statusEmpty = CreateContext(workspaceId, "bot.raffle", "raffle", [], services: sp);
        await diHandler.ExecuteAsync(statusEmpty, ct);
        _ = statusEmpty.SentResponses.Should().ContainSingle().Which.Should().Contain("Fun Raffle");

        BuiltInCommandContext enterCount = CreateContext(workspaceId, "bot.raffle", "raffle", ["enter", "2"], userId: "", services: sp);
        await diHandler.ExecuteAsync(enterCount, ct);
        _ = enterCount.SentResponses.Should().ContainSingle().Which.Should().Contain("2 ticket(s)");

        BuiltInCommandContext enterSlugCount = CreateContext(workspaceId, "bot.raffle", "raffle", ["enter", "fun", "1"], userId: "bob", displayName: "Bob", services: sp);
        await diHandler.ExecuteAsync(enterSlugCount, ct);
        _ = enterSlugCount.SentResponses.Should().ContainSingle().Which.Should().Contain("1 ticket(s)");

        BuiltInCommandContext slugFirstEnter = CreateContext(workspaceId, "bot.raffle", "raffle", ["fun", "enter", "1"], userId: "carol", displayName: "Carol", services: sp);
        await diHandler.ExecuteAsync(slugFirstEnter, ct);
        _ = slugFirstEnter.SentResponses.Should().ContainSingle().Which.Should().Contain("1 ticket(s)");

        BuiltInCommandContext enterTooMany = CreateContext(workspaceId, "bot.raffle", "raffle", ["enter", "fun", "5"], userId: "bob", displayName: "Bob", services: sp);
        await diHandler.ExecuteAsync(enterTooMany, ct);
        _ = enterTooMany.SentResponses.Should().ContainSingle().Which.Should().Contain("maximum entries");
    }

    /// <summary>
    /// Verifies <see cref="RaffleCommandHandler.ExecuteAsync"/> management action error paths, draw failures,
    /// non-refund cancel replies, and permission evaluation via direct and scoped <see cref="IPermissionService"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task RaffleCommandHandler_ExecuteAsync_HandlesManagementExceptionsAndPermissionPaths()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        InMemoryRaffleStore store = new();
        RaffleService service = new(store);
        WorkspaceRaffle draft = await service.CreateDraftAsync(new RaffleDraft(workspaceId, "Mgmt", Slug: "mgmt", RefundOnCancelBeforeDraw: false), ct);

        StubPermissionService allowService = new(allowed: true);
        StubPermissionService denyService = new(allowed: false);

        ServiceCollection allowScopeServices = new();
        _ = allowScopeServices.AddScoped<IPermissionService>(_ => allowService);
        using ServiceProvider allowSp = allowScopeServices.BuildServiceProvider();

        ServiceCollection denyScopeServices = new();
        _ = denyScopeServices.AddScoped<IPermissionService>(_ => denyService);
        using ServiceProvider denySp = denyScopeServices.BuildServiceProvider();

        RaffleCommandHandler directAllow = new(service, scopeFactory: null, permissionService: allowService);
        RaffleCommandHandler scopedAllow = new(service, allowSp.GetRequiredService<IServiceScopeFactory>(), permissionService: null);
        RaffleCommandHandler scopedDeny = new(service, denySp.GetRequiredService<IServiceScopeFactory>(), permissionService: null);
        RaffleCommandHandler fallbackMod = new(service, scopeFactory: null, permissionService: null);

        BuiltInCommandContext deniedCtx = CreateContext(workspaceId, "bot.raffle", "raffle", ["mgmt", "open"], designations: PlatformUserDesignations.None);
        await scopedDeny.ExecuteAsync(deniedCtx, ct);
        _ = deniedCtx.Result!.Status.Should().Be(CommandDispatchStatus.PermissionDenied);

        BuiltInCommandContext modLockFail = CreateContext(workspaceId, "bot.raffle", "raffle", ["mgmt", "lock"], designations: PlatformUserDesignations.Moderator);
        await fallbackMod.ExecuteAsync(modLockFail, ct);
        _ = modLockFail.SentResponses.Should().ContainSingle().Which.Should().Contain("Cannot");

        BuiltInCommandContext unlockFail = CreateContext(workspaceId, "bot.raffle", "raffle", ["mgmt", "unlock"], designations: PlatformUserDesignations.None);
        await scopedAllow.ExecuteAsync(unlockFail, ct);
        _ = unlockFail.SentResponses.Should().ContainSingle().Which.Should().Contain("must be Locked");

        BuiltInCommandContext closeFail = CreateContext(workspaceId, "bot.raffle", "raffle", ["mgmt", "close"], designations: PlatformUserDesignations.None);
        await directAllow.ExecuteAsync(closeFail, ct);
        _ = closeFail.SentResponses.Should().ContainSingle().Which.Should().Contain("Cannot");

        BuiltInCommandContext rootDrawFail = CreateContext(workspaceId, "bot.raffle", "raffle", ["mgmt", "draw"], isRoot: true);
        await fallbackMod.ExecuteAsync(rootDrawFail, ct);
        _ = rootDrawFail.SentResponses.Should().ContainSingle().Which.Should().Contain("could not draw");

        BuiltInCommandContext adminOpen = CreateContext(workspaceId, "bot.raffle", "raffle", ["mgmt", "open"], isGlobalAdmin: true);
        await fallbackMod.ExecuteAsync(adminOpen, ct);
        _ = adminOpen.SentResponses.Should().ContainSingle().Which.Should().Contain("now open");

        BuiltInCommandContext emptyDraw = CreateContext(workspaceId, "bot.raffle", "raffle", ["mgmt", "reroll"], designations: PlatformUserDesignations.Broadcaster);
        await fallbackMod.ExecuteAsync(emptyDraw, ct);
        _ = emptyDraw.SentResponses.Should().ContainSingle().Which.Should().Contain("no eligible entries");

        BuiltInCommandContext cancelNoRefund = CreateContext(workspaceId, "bot.raffle", "raffle", ["mgmt", "cancel"], designations: PlatformUserDesignations.Broadcaster);
        await fallbackMod.ExecuteAsync(cancelNoRefund, ct);
        _ = cancelNoRefund.SentResponses.Should().ContainSingle().Which.Should().Contain("was canceled");

        BuiltInCommandContext openClosedFail = CreateContext(workspaceId, "bot.raffle", "raffle", ["mgmt", "open"], designations: PlatformUserDesignations.Broadcaster);
        await fallbackMod.ExecuteAsync(openClosedFail, ct);
        _ = openClosedFail.SentResponses.Should().ContainSingle().Which.Should().Contain("Cannot");

        BuiltInCommandContext cancelAgainFail = CreateContext(workspaceId, "bot.raffle", "raffle", ["mgmt", "cancel"], designations: PlatformUserDesignations.Broadcaster);
        await fallbackMod.ExecuteAsync(cancelAgainFail, ct);
        _ = cancelAgainFail.SentResponses.Should().ContainSingle().Which.Should().Contain("already closed");
    }

    #endregion

    #region TicketCommandHandler

    /// <summary>
    /// Verifies <see cref="TicketCommandHandler.ExecuteAsync"/> handles unavailable services, usage errors,
    /// missing raffles, explicit slugs, positive counts, and localization.
    /// </summary>
    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task TicketCommandHandler_ExecuteAsync_HandlesAllArgumentAndServiceBranches()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();

        StubLocalizer localizer = new(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["raffleUnavailable"] = "NO RAFFLES {sender}",
        });
        TicketCommandHandler unavailable = new(raffleService: null, localizer: localizer);
        BuiltInCommandContext unavailCtx = CreateContext(workspaceId, "bot.ticket", "ticket", []);
        await unavailable.ExecuteAsync(unavailCtx, ct);
        _ = unavailCtx.SentResponses.Should().ContainSingle().Which.Should().Be("NO RAFFLES Alice");

        InMemoryRaffleStore store = new();
        RaffleService service = new(store);
        ServiceCollection sc = new();
        _ = sc.AddSingleton<IRaffleService>(service);
        using ServiceProvider sp = sc.BuildServiceProvider();
        TicketCommandHandler handler = new(raffleService: null, localizer: new StubLocalizer(new Dictionary<string, string>(StringComparer.Ordinal)));

        BuiltInCommandContext noPrimary = CreateContext(workspaceId, "bot.ticket", "ticket", [], services: sp);
        await handler.ExecuteAsync(noPrimary, ct);
        _ = noPrimary.SentResponses.Should().ContainSingle().Which.Should().Contain("no active primary raffle");

        BuiltInCommandContext zeroCount = CreateContext(workspaceId, "bot.ticket", "ticket", ["0"], services: sp);
        await handler.ExecuteAsync(zeroCount, ct);
        _ = zeroCount.SentResponses.Should().ContainSingle().Which.Should().Contain("usage:");

        BuiltInCommandContext badSlugCount = CreateContext(workspaceId, "bot.ticket", "ticket", ["vip", "0"], services: sp);
        await handler.ExecuteAsync(badSlugCount, ct);
        _ = badSlugCount.SentResponses.Should().ContainSingle().Which.Should().Contain("usage:");

        BuiltInCommandContext badSlugText = CreateContext(workspaceId, "bot.ticket", "ticket", ["vip", "abc"], services: sp);
        await handler.ExecuteAsync(badSlugText, ct);
        _ = badSlugText.SentResponses.Should().ContainSingle().Which.Should().Contain("usage:");

        BuiltInCommandContext missingSlug = CreateContext(workspaceId, "bot.ticket", "ticket", ["nope"], services: sp);
        await handler.ExecuteAsync(missingSlug, ct);
        _ = missingSlug.SentResponses.Should().ContainSingle().Which.Should().Contain("was not found");

        WorkspaceRaffle raffle = await service.CreateDraftAsync(new RaffleDraft(workspaceId, "Tickets", Slug: "vip", MaxEntriesPerViewer: 5), ct);
        _ = await service.OpenAsync(workspaceId, raffle.Id, cancellationToken: ct);

        BuiltInCommandContext slugWithCount = CreateContext(workspaceId, "bot.ticket", "ticket", ["vip", "2"], services: sp);
        await handler.ExecuteAsync(slugWithCount, ct);
        _ = slugWithCount.SentResponses.Should().ContainSingle().Which.Should().Contain("2 ticket(s)");

        BuiltInCommandContext countOnly = CreateContext(workspaceId, "bot.ticket", "ticket", ["1"], services: sp);
        await handler.ExecuteAsync(countOnly, ct);
        _ = countOnly.SentResponses.Should().ContainSingle().Which.Should().Contain("3 ticket(s)");
    }

    #endregion

    #region RafflesPlugin

    /// <summary>
    /// Verifies <see cref="RafflesPlugin.InitializeAsync"/> handles empty containers, idempotent re-initialization,
    /// DI-resolved handlers, and <see cref="RafflesPlugin.ShutdownAsync"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "InitializeAsync")]
    public async Task RafflesPlugin_InitializeAndShutdown_AreIdempotentAndHandleEmptyServices()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using ServiceProvider emptySp = new ServiceCollection().BuildServiceProvider();
        RafflesPlugin plugin = new();
        await plugin.InitializeAsync(new StubPluginContext(emptySp), ct);

        BuiltInCommandRegistry cmdReg = new([]);
        PermissionRegistry permReg = new();
        ServiceCollection sc = new();
        _ = sc.AddSingleton<IBuiltInCommandRegistry>(cmdReg);
        _ = sc.AddSingleton<IPermissionRegistry>(permReg);
        _ = sc.AddSingleton<RaffleCommandHandler>();
        _ = sc.AddSingleton<TicketCommandHandler>();
        using ServiceProvider sp = sc.BuildServiceProvider();

        await plugin.InitializeAsync(new StubPluginContext(sp), ct);
        await plugin.InitializeAsync(new StubPluginContext(sp), ct);
        await plugin.ShutdownAsync(ct);

        _ = plugin.Name.Should().Be("Raffles");
        _ = plugin.Version.Should().Be(new Version(1, 0, 0));
        _ = cmdReg.ResolveByCommandId("bot.raffle").Should().NotBeNull();
        _ = cmdReg.ResolveByCommandId("bot.ticket").Should().NotBeNull();
        _ = permReg.GetByKey(RafflesPlugin.UiRafflesViewPermissionKey).Should().NotBeNull();
    }

    #endregion

    #region InterceptorsAndContributors

    /// <summary>
    /// Verifies <see cref="RaffleWinnerChatCatchInterceptor.TryInterceptAsync"/> guard branches,
    /// <see cref="IViewerProfileStore"/> fallback, message truncation, and default constructor.
    /// </summary>
    [Fact]
    [Trait("Member", "TryInterceptAsync")]
    public async Task RaffleWinnerChatCatchInterceptor_HandlesGuardsProfileFallbackAndMessageTruncation()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();

        RaffleWinnerChatCatchInterceptor noStore = new();
        _ = (await noStore.TryInterceptAsync(CreateChatMessage(workspaceId, "twitch", "u1", "u1", "U1", "hi"), ct)).Should().BeFalse();

        InMemoryRaffleStore store = new();
        InMemoryViewerProfileStore profiles = new();
        _ = profiles.SeedViewer(workspaceId, "twitch", "w1", "Winner", points: 0);
        RaffleService service = new(store, profileStore: profiles);

        RaffleWinnerChatCatchInterceptor interceptor = new(store, identityService: null, profileStore: profiles, eventBus: null);
        _ = (await interceptor.TryInterceptAsync(CreateChatMessage(Guid.Empty, "twitch", "w1", "w1", "Winner", "hi"), ct)).Should().BeFalse();
        _ = (await interceptor.TryInterceptAsync(CreateChatMessage(workspaceId, "", "w1", "w1", "Winner", "hi"), ct)).Should().BeFalse();
        _ = (await interceptor.TryInterceptAsync(CreateChatMessage(workspaceId, "twitch", "", "", "Winner", "hi"), ct)).Should().BeFalse();

        WorkspaceRaffle raffle = await service.CreateDraftAsync(new RaffleDraft(workspaceId, "Truncate", WinnerClaimTimeoutSeconds: 60), ct);
        _ = await service.OpenAsync(workspaceId, raffle.Id, cancellationToken: ct);
        _ = await service.EnterAsync(new RaffleEnterRequest(workspaceId, raffle.Id, "twitch", "w1", "Winner"), ct);
        _ = await service.DrawWinnerAsync(workspaceId, raffle.Id, cancellationToken: ct);

        string longMessage = new('a', 600);
        _ = (await interceptor.TryInterceptAsync(CreateChatMessage(workspaceId, "twitch", "", "w1", "  ", longMessage), ct)).Should().BeFalse();

        WorkspaceRaffle? reloaded = await service.GetByIdAsync(workspaceId, raffle.Id, cancellationToken: ct);
        _ = reloaded!.Winners.Single().ClaimedMessage.Should().HaveLength(500);
    }

    /// <summary>
    /// Verifies <see cref="RaffleActiveEngagementContributor.CheckActiveEngagementAsync"/> returns unblocked
    /// when the store is absent or workspace ID is empty.
    /// </summary>
    [Fact]
    [Trait("Member", "CheckActiveEngagementAsync")]
    public async Task RaffleActiveEngagementContributor_WhenStoreMissingOrWorkspaceEmpty_ReturnsUnblocked()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        RaffleActiveEngagementContributor noStore = new();
        _ = (await noStore.CheckActiveEngagementAsync(Guid.CreateVersion7(), Guid.CreateVersion7(), cancellationToken: ct)).IsBlocked.Should().BeFalse();

        RaffleActiveEngagementContributor withStore = new(new InMemoryRaffleStore());
        _ = (await withStore.CheckActiveEngagementAsync(Guid.Empty, Guid.CreateVersion7(), cancellationToken: ct)).IsBlocked.Should().BeFalse();
    }

    /// <summary>
    /// Verifies <see cref="RaffleAutoCloseParticipant.ProcessTimersAsync"/> handles missing stores,
    /// non-open candidates, store-only closing fallback, blank titles, and suppressed announcements.
    /// </summary>
    [Fact]
    [Trait("Member", "ProcessTimersAsync")]
    public async Task RaffleAutoCloseParticipant_HandlesNullStoreInvalidCandidatesAndFallbackClose()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
        RaffleAutoCloseParticipant noStore = new();
        _ = (await noStore.ProcessTimersAsync(now, ct)).Should().Be(0);

        InMemoryRaffleStore store = new();
        Guid workspaceId = Guid.CreateVersion7();
        WorkspaceRaffle draft = new()
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Title = "Draft",
            Slug = "draft",
            Status = EngagementInstanceStatus.Draft,
            ClosesAtUtc = now.AddSeconds(-5),
        };
        WorkspaceRaffle dueOpen = new()
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Title = "   ",
            Slug = "open-due",
            Status = EngagementInstanceStatus.Open,
            ClosesAtUtc = now.AddSeconds(-1),
            AnnounceOnAutoClose = true,
        };
        WorkspaceRaffle warnOpen = new()
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Title = "Warn",
            Slug = "warn",
            Status = EngagementInstanceStatus.Open,
            ClosesAtUtc = now.AddSeconds(10),
            WarningBeforeCloseSeconds = 30,
        };
        _ = await store.UpsertRaffleAsync(draft, ct);
        _ = await store.UpsertRaffleAsync(dueOpen, ct);
        _ = await store.UpsertRaffleAsync(warnOpen, ct);

        RaffleAutoCloseParticipant participant = new(store, raffleService: null, announcementDispatcher: null);
        _ = (await participant.ProcessTimersAsync(now, ct)).Should().Be(2);
        _ = (await store.GetByIdAsync(workspaceId, dueOpen.Id, cancellationToken: ct))!.Status.Should().Be(EngagementInstanceStatus.Closed);
        _ = (await store.GetByIdAsync(workspaceId, warnOpen.Id, cancellationToken: ct))!.CloseWarningSentAtUtc.Should().Be(now);
    }

    #endregion

    #region RaffleWeightRule

    /// <summary>
    /// Verifies <see cref="RaffleWeightRule.ParseListOrEmpty"/> handles blank, malformed, and valid JSON payloads.
    /// </summary>
    [Fact]
    [Trait("Member", "ParseListOrEmpty")]
    public void RaffleWeightRule_ParseListOrEmpty_HandlesBlankMalformedAndValidJson()
    {
        _ = RaffleWeightRule.ParseListOrEmpty(null).Should().BeEmpty();
        _ = RaffleWeightRule.ParseListOrEmpty("   ").Should().BeEmpty();
        _ = RaffleWeightRule.ParseListOrEmpty("{bad-json").Should().BeEmpty();
        _ = RaffleWeightRule.ParseListOrEmpty(RaffleWeightRule.SerializeList([new RaffleWeightRule(RaffleWeightRuleKind.Vip, BonusEntries: 2)]))
            .Should().ContainSingle(static r => r.Kind == RaffleWeightRuleKind.Vip && r.BonusEntries == 2);
    }

    #endregion

    #region RaffleService

    /// <summary>
    /// Verifies <see cref="RaffleService"/> CRUD operations (<see cref="RaffleService.ListByWorkspaceAsync"/>,
    /// <see cref="RaffleService.UpdateAsync"/>, <see cref="RaffleService.SetPrimaryAsync"/>,
    /// <see cref="RaffleService.DeleteAsync"/>), input validation, and missing-store error handling.
    /// </summary>
    [Fact]
    [Trait("Member", "UpdateAsync")]
    public async Task RaffleService_CrudValidationAndMissingStore_BehaveAsExpected()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();

        RaffleService unconfigured = new();
        Func<Task> noStore = async () => _ = await unconfigured.GetByIdAsync(workspaceId, Guid.CreateVersion7(), cancellationToken: ct).ConfigureAwait(false);
        _ = await noStore.Should().ThrowAsync<InvalidOperationException>().WithMessage("*IRaffleStore*");

        InMemoryRaffleStore store = new();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));
        RaffleService service = new(store, timeProvider: fakeTime);

        Func<Task> emptyWs = async () => _ = await service.CreateDraftAsync(new RaffleDraft(Guid.Empty, "Title"), ct).ConfigureAwait(false);
        _ = await emptyWs.Should().ThrowAsync<ArgumentException>();
        Func<Task> badAutoClose = async () => _ = await service.CreateDraftAsync(new RaffleDraft(workspaceId, "Title", AutoCloseDurationSeconds: 0), ct).ConfigureAwait(false);
        _ = await badAutoClose.Should().ThrowAsync<ArgumentOutOfRangeException>();
        Func<Task> badWarning = async () => _ = await service.CreateDraftAsync(new RaffleDraft(workspaceId, "Title", WarningBeforeCloseSeconds: -1), ct).ConfigureAwait(false);
        _ = await badWarning.Should().ThrowAsync<ArgumentOutOfRangeException>();
        Func<Task> badTotalCap = async () => _ = await service.CreateDraftAsync(new RaffleDraft(workspaceId, "Title", MaxTotalTicketsPerViewer: 0), ct).ConfigureAwait(false);
        _ = await badTotalCap.Should().ThrowAsync<ArgumentOutOfRangeException>();

        WorkspaceRaffle created = await service.CreateDraftAsync(new RaffleDraft(workspaceId, "Initial Title"), ct);
        _ = (await service.ListByWorkspaceAsync(workspaceId, cancellationToken: ct)).Should().ContainSingle();

        WorkspaceRaffle updated = await service.UpdateAsync(
            workspaceId,
            created.Id,
            new RaffleDraft(workspaceId, "Updated Title", Slug: "updated", EntryCostPoints: 25, Keyword: "go"),
            ct);
        _ = updated.Title.Should().Be("Updated Title");
        _ = updated.Slug.Should().Be("updated");
        _ = updated.Keyword.Should().Be("go");

        Func<Task> setPrimaryDraft = async () => _ = await service.SetPrimaryAsync(workspaceId, created.Id, ct).ConfigureAwait(false);
        _ = await setPrimaryDraft.Should().ThrowAsync<InvalidOperationException>().WithMessage("*Open or Locked*");

        _ = await service.OpenAsync(workspaceId, created.Id, setAsPrimary: false, cancellationToken: ct);
        WorkspaceRaffle promoted = await service.SetPrimaryAsync(workspaceId, created.Id, ct);
        _ = promoted.IsPrimary.Should().BeTrue();

        _ = await service.LockAsync(workspaceId, created.Id, ct);
        WorkspaceRaffle reopened = await service.OpenAsync(workspaceId, created.Id, cancellationToken: ct);
        _ = reopened.Status.Should().Be(EngagementInstanceStatus.Open);

        Func<Task> unlockOpen = async () => _ = await service.UnlockAsync(workspaceId, created.Id, ct).ConfigureAwait(false);
        _ = await unlockOpen.Should().ThrowAsync<InvalidOperationException>().WithMessage("*must be Locked*");

        _ = await service.CloseAsync(workspaceId, created.Id, ct);
        Func<Task> updateClosed = async () => _ = await service.UpdateAsync(workspaceId, created.Id, new RaffleDraft(workspaceId, "Nope"), ct).ConfigureAwait(false);
        _ = await updateClosed.Should().ThrowAsync<InvalidOperationException>().WithMessage("*closed*");
        Func<Task> cancelClosed = async () => _ = await service.CancelAndClearAsync(workspaceId, created.Id, ct).ConfigureAwait(false);
        _ = await cancelClosed.Should().ThrowAsync<InvalidOperationException>().WithMessage("*already closed*");

        _ = (await service.DeleteAsync(workspaceId, Guid.CreateVersion7(), ct)).Should().BeFalse();
        _ = (await service.DeleteAsync(workspaceId, created.Id, ct)).Should().BeTrue();
        _ = (await service.ListByWorkspaceAsync(workspaceId, cancellationToken: ct)).Should().BeEmpty();
    }

    /// <summary>
    /// Verifies <see cref="RaffleService.EnterAsync"/> and <see cref="RaffleService.DrawWinnerAsync"/> error paths,
    /// point refund rollback on store failure, identity fallback paths, and all remaining weight rule kinds.
    /// </summary>
    [Fact]
    [Trait("Member", "EnterAsync")]
    public async Task RaffleService_EnterAndDraw_CoverFailureWeightsRefundRollbackAndIdentityFallbacks()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        InMemoryRaffleStore store = new();
        InMemoryViewerProfileStore profiles = new();
        InMemoryPermissionStore perms = new();

        Guid viewerId = profiles.SeedViewer(workspaceId, "twitch", "p1", "Primary", points: 100);
        profiles.LinkIdentity(workspaceId, viewerId, "discord", "d1", "Disc");
        profiles.LinkIdentity(workspaceId, viewerId, " ", " ", "Blank");
        perms.SetRoster(workspaceId, "twitch", "p1", PlatformUserDesignations.Subscriber | PlatformUserDesignations.Moderator | PlatformUserDesignations.Broadcaster);

        NullResolvingIdentityService nullIdentity = new(profiles);
        RaffleService service = new(store, identityService: nullIdentity, profileStore: profiles, permissionStore: perms);

        _ = (await service.EnterAsync(new RaffleEnterRequest(workspaceId, Guid.CreateVersion7(), "twitch", "u1", "U1", RequestedEntries: 0), ct))
            .FailureReason.Should().Be("invalid_entry_count");
        _ = (await service.EnterAsync(new RaffleEnterRequest(workspaceId, Guid.CreateVersion7(), "twitch", "u1", "U1"), ct))
            .FailureReason.Should().Be("raffle_not_found");
        _ = (await service.DrawWinnerAsync(workspaceId, Guid.CreateVersion7(), cancellationToken: ct))
            .FailureReason.Should().Be("raffle_not_found");

        WorkspaceRaffle draft = await service.CreateDraftAsync(new RaffleDraft(
            workspaceId,
            "Weights",
            EntryCostPoints: 50,
            EligibilityRules: new EngagementEligibilityRules(AllowedPlatformIds: ["twitch"]),
            WeightStackingMode: RaffleWeightStackingMode.Additive,
            WeightRules:
            [
                new RaffleWeightRule(RaffleWeightRuleKind.Moderator, BonusEntries: 2),
                new RaffleWeightRule(RaffleWeightRuleKind.Broadcaster, BonusEntries: 3),
                new RaffleWeightRule(RaffleWeightRuleKind.Platform, BonusEntries: 1, PlatformId: "twitch"),
                new RaffleWeightRule((RaffleWeightRuleKind)99, BonusEntries: 9),
            ],
            WinnerClaimTimeoutSeconds: 0), ct);

        _ = (await service.EnterAsync(new RaffleEnterRequest(workspaceId, draft.Id, "twitch", "p1", "Primary"), ct))
            .FailureReason.Should().Be("raffle_not_open");
        _ = (await service.DrawWinnerAsync(workspaceId, draft.Id, cancellationToken: ct))
            .FailureReason.Should().Be("raffle_not_drawable");

        _ = await service.OpenAsync(workspaceId, draft.Id, cancellationToken: ct);
        RaffleEnterResult entered = await service.EnterAsync(
            new RaffleEnterRequest(workspaceId, draft.Id, "discord", "d1", "Disc", IsNonChatChannel: true),
            ct);
        _ = entered.Succeeded.Should().BeTrue();
        _ = entered.Entry!.BonusEntries.Should().Be(6);
        _ = (await profiles.GetProfileAsync(workspaceId, "twitch", "p1", ct))!.Points.Should().Be(50);

        RaffleDrawResult drawn = await service.DrawWinnerAsync(workspaceId, draft.Id, cancellationToken: ct);
        _ = drawn.Succeeded.Should().BeTrue();
        _ = drawn.Winner!.ClaimDeadlineUtc.Should().BeNull();

        _ = (await service.EnterAsync(new RaffleEnterRequest(workspaceId, draft.Id, "discord", "d1", "Disc", IsNonChatChannel: true), ct))
            .FailureReason.Should().Be("already_won");

        WorkspaceRaffle paidNoProfile = await service.CreateDraftAsync(new RaffleDraft(workspaceId, "Paid", EntryCostPoints: 10), ct);
        _ = await service.OpenAsync(workspaceId, paidNoProfile.Id, cancellationToken: ct);
        RaffleService noLoyalty = new(store);
        _ = (await noLoyalty.EnterAsync(new RaffleEnterRequest(workspaceId, paidNoProfile.Id, "twitch", "p1", "Primary"), ct))
            .FailureReason.Should().Be("loyalty_unavailable");

        RaffleService withProfiles = new(store, profileStore: profiles);
        _ = profiles.SeedViewer(workspaceId, "twitch", "broke", "Broke", points: 0);
        _ = (await withProfiles.EnterAsync(new RaffleEnterRequest(workspaceId, paidNoProfile.Id, "twitch", "broke", "Broke"), ct))
            .FailureReason.Should().Be("insufficient_points");

        store.ThrowOnUpsertEntry = true;
        Func<Task> upsertFails = async () => _ = await service.EnterAsync(new RaffleEnterRequest(workspaceId, paidNoProfile.Id, "twitch", "p1", "Primary"), ct).ConfigureAwait(false);
        _ = await upsertFails.Should().ThrowAsync<InvalidOperationException>().WithMessage("Simulated entry write failure.");
        _ = (await profiles.GetProfileAsync(workspaceId, "twitch", "p1", ct))!.Points.Should().Be(50);
        store.ThrowOnUpsertEntry = false;

        // Exercise zero-ticket draw guard and cooldown with no prior winners.
        WorkspaceRaffle zeroTicket = await service.CreateDraftAsync(new RaffleDraft(workspaceId, "Zero", RepeatWinnerCooldownHours: 2), ct);
        _ = await service.OpenAsync(workspaceId, zeroTicket.Id, cancellationToken: ct);
        zeroTicket.Entries.Add(new WorkspaceRaffleEntry
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            RaffleId = zeroTicket.Id,
            ViewerProfileId = Guid.CreateVersion7(),
            PlatformId = "twitch",
            PlatformUserId = "z1",
            DisplayName = "Zero",
            EffectiveTickets = 0,
        });
        _ = (await service.DrawWinnerAsync(workspaceId, zeroTicket.Id, cancellationToken: ct)).FailureReason.Should().Be("no_eligible_entries");

        // Exercise GetLinkedIdentitiesAsync returning empty when no identity service or profile store is present,
        // plus ResolveLoyaltyTargetIdentityAsync when identities list is empty.
        RaffleService bareWeight = new(store);
        WorkspaceRaffle simpleCap = await bareWeight.CreateDraftAsync(new RaffleDraft(
            workspaceId,
            "Cap",
            MaxEntriesPerViewer: 5,
            MaxTotalTicketsPerViewer: 2), ct);
        _ = await bareWeight.OpenAsync(workspaceId, simpleCap.Id, cancellationToken: ct);
        RaffleEnterResult capped = await bareWeight.EnterAsync(
            new RaffleEnterRequest(workspaceId, simpleCap.Id, "twitch", "solo", "Solo", RequestedEntries: 4),
            ct);
        _ = capped.Entry!.EffectiveTickets.Should().Be(2);

        RaffleService withIdService = new(store, identityService: new DirectIdentityService(profiles), profileStore: profiles);
        WorkspaceRaffle idRaffle = await withIdService.CreateDraftAsync(new RaffleDraft(
            workspaceId,
            "IdRule",
            WeightRules: [new RaffleWeightRule(RaffleWeightRuleKind.Platform, BonusEntries: 1, PlatformId: "twitch")]), ct);
        _ = await withIdService.OpenAsync(workspaceId, idRaffle.Id, cancellationToken: ct);
        RaffleEnterResult idResult = await withIdService.EnterAsync(
            new RaffleEnterRequest(workspaceId, idRaffle.Id, "twitch", "p1", "Primary"),
            ct);
        _ = idResult.Entry!.BonusEntries.Should().Be(1);

        Guid emptyIdWorkspaceId = Guid.CreateVersion7();
        RaffleService emptyIdentitiesLoyalty = new(store, profileStore: new EmptyIdentityProfileStore(emptyIdWorkspaceId));
        WorkspaceRaffle paidEmpty = await emptyIdentitiesLoyalty.CreateDraftAsync(new RaffleDraft(emptyIdWorkspaceId, "PaidEmpty", EntryCostPoints: 5), ct);
        _ = await emptyIdentitiesLoyalty.OpenAsync(emptyIdWorkspaceId, paidEmpty.Id, cancellationToken: ct);
        RaffleEnterResult emptyIdRes = await emptyIdentitiesLoyalty.EnterAsync(
            new RaffleEnterRequest(emptyIdWorkspaceId, paidEmpty.Id, "twitch", "ghost", "Ghost", ViewerProfileId: Guid.CreateVersion7()),
            ct);
        _ = emptyIdRes.Succeeded.Should().BeTrue();
    }

    #endregion

    /// <summary>
    /// Creates a <see cref="ChatMessage"/> for interceptor tests.
    /// </summary>
    private static ChatMessage CreateChatMessage(
        Guid workspaceId,
        string platformId,
        string userId,
        string username,
        string displayName,
        string text) =>
        new(
            workspaceId,
            platformId,
            "msg-" + Guid.NewGuid().ToString("N"),
            new ChatUser(platformId, userId, username, displayName, PlatformUserDesignations.None),
            new ChatChannel(workspaceId, platformId, "ch-1", "channel"),
            text,
            DateTimeOffset.UtcNow);

    /// <summary>
    /// Creates a <see cref="BuiltInCommandContext"/> using <see cref="CommandTestHarness"/>.
    /// </summary>
    private static BuiltInCommandContext CreateContext(
        Guid workspaceId,
        string commandId,
        string trigger,
        IReadOnlyList<string> args,
        string userId = "u1",
        string displayName = "Alice",
        PlatformUserDesignations designations = PlatformUserDesignations.None,
        bool isRoot = false,
        bool isGlobalAdmin = false,
        IServiceProvider? services = null)
    {
        ChatCommand cmd = CommandTestHarness.CreateChatCommand(
            trigger,
            arguments: args,
            userId: userId,
            username: displayName.ToUpperInvariant(),
            displayName: displayName,
            designations: designations,
            workspaceId: workspaceId);
        PlatformUserIdentity actor = new("twitch", userId, displayName, designations, IsRoot: isRoot, IsGlobalAdmin: isGlobalAdmin);
        return new BuiltInCommandContext(cmd, commandId, trigger, false, args, cmd.RawArguments, actor, services: services);
    }

    /// <summary>
    /// Stub localizer returning configured response templates.
    /// </summary>
    private sealed class StubLocalizer(IReadOnlyDictionary<string, string> templates) : IStreamActionsLocalizer
    {
        /// <summary>
        /// Configured template lookup map.
        /// </summary>
        private readonly IReadOnlyDictionary<string, string> _templates = templates;

        /// <inheritdoc/>
        public LocalizedString this[string name] => new(name, name, resourceNotFound: true);

        /// <inheritdoc/>
        public LocalizedString this[string name, params object[] arguments] => new(name, name, resourceNotFound: true);

        /// <inheritdoc/>
        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];

        /// <inheritdoc/>
        public ValueTask<string?> GetStringAsync(Guid workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._templates.TryGetValue(key, out string? value) ? value : null);

        /// <inheritdoc/>
        public ValueTask<string> GetUiStringAsync(Guid? workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._templates.TryGetValue(key, out string? value) ? value : key);

        /// <inheritdoc/>
        public ValueTask<string?> GetResponseTemplateAsync(Guid workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._templates.TryGetValue(key, out string? value) ? value : null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<LocalizedCommandDefinition>> GetCommandDefinitionsAsync(Guid workspaceId, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<LocalizedCommandDefinition>>([]);

        /// <inheritdoc/>
        public ValueTask<string?> ResolveCommandIdAsync(Guid workspaceId, string trigger, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<string?>(null);

        /// <inheritdoc/>
        public ValueTask SetWorkspaceOverrideAsync(Guid workspaceId, string module, string key, string value, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<bool> RemoveWorkspaceOverrideAsync(Guid workspaceId, string module, string key, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask SetWorkspaceCommandTriggersAsync(Guid workspaceId, string commandId, IReadOnlyCollection<string> triggers, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask InvalidateWorkspaceCacheAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<string>> GetAvailableCulturesAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<string>>(["en-US"]);

        /// <inheritdoc/>
        public void ReloadCatalogs()
        {
        }
    }

    /// <summary>
    /// Stub permission service returning a fixed allow/deny decision.
    /// </summary>
    private sealed class StubPermissionService(bool allowed) : IPermissionService
    {
        /// <inheritdoc/>
        public ValueTask<PermissionEvaluationResult> EvaluateAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new PermissionEvaluationResult(allowed, allowed ? PermissionState.Allow : PermissionState.Deny, "stub"));

        /// <inheritdoc/>
        public ValueTask<bool> IsAllowedAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(allowed);

        /// <inheritdoc/>
        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(Guid workspaceId, string permissionKey, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(Guid workspaceId, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(Guid workspaceId, PlatformUserIdentity actor, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(WorkspaceResourceQuotas.DefaultBaseline);
    }

    /// <summary>
    /// Stub <see cref="IPluginContext"/> exposing a service provider.
    /// </summary>
    private sealed class StubPluginContext(IServiceProvider services) : IPluginContext
    {
        /// <inheritdoc/>
        public IServiceProvider Services { get; } = services;

        /// <inheritdoc/>
        public IEventBus EventBus => throw new NotSupportedException();

        /// <inheritdoc/>
        public ILoggerFactory LoggerFactory => NullLoggerFactory.Instance;
    }

    /// <summary>
    /// Identity service returning null to exercise <see cref="IViewerProfileStore"/> fallback.
    /// </summary>
    private sealed class NullResolvingIdentityService(InMemoryViewerProfileStore profileStore) : IViewerIdentityService
    {
        /// <inheritdoc/>
        public ValueTask<Guid?> ResolveProfileIdAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<Guid?>(null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerIdentity>> GetIdentitiesAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            profileStore.GetIdentitiesAsync(workspaceId, viewerProfileId, cancellationToken);

        /// <inheritdoc/>
        public ValueTask<ViewerIdentityLinkResult> ConnectIdentityAsync(Guid workspaceId, Guid targetProfileId, string platformId, string platformUserId, string? login = null, string? displayName = null, Guid? actorUserId = null, string? actorDisplayName = null, AuditSource auditSource = AuditSource.WebUI, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerIdentityUnlinkResult> DisconnectIdentityAsync(Guid workspaceId, Guid viewerProfileId, string platformId, string platformUserId, Guid? actorUserId = null, string? actorDisplayName = null, AuditSource auditSource = AuditSource.WebUI, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    /// <summary>
    /// Identity service delegating directly to <see cref="InMemoryViewerProfileStore"/>.
    /// </summary>
    private sealed class DirectIdentityService(InMemoryViewerProfileStore profileStore) : IViewerIdentityService
    {
        /// <inheritdoc/>
        public ValueTask<Guid?> ResolveProfileIdAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            profileStore.ResolveProfileIdAsync(workspaceId, platformId, platformUserId, cancellationToken);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerIdentity>> GetIdentitiesAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            profileStore.GetIdentitiesAsync(workspaceId, viewerProfileId, cancellationToken);

        /// <inheritdoc/>
        public ValueTask<ViewerIdentityLinkResult> ConnectIdentityAsync(Guid workspaceId, Guid targetProfileId, string platformId, string platformUserId, string? login = null, string? displayName = null, Guid? actorUserId = null, string? actorDisplayName = null, AuditSource auditSource = AuditSource.WebUI, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerIdentityUnlinkResult> DisconnectIdentityAsync(Guid workspaceId, Guid viewerProfileId, string platformId, string platformUserId, Guid? actorUserId = null, string? actorDisplayName = null, AuditSource auditSource = AuditSource.WebUI, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    /// <summary>
    /// Profile store that always returns empty identities and accepts spends.
    /// </summary>
    private sealed class EmptyIdentityProfileStore(Guid workspaceId) : IViewerProfileStore
    {
        /// <summary>
        /// Target workspace identifier for verification.
        /// </summary>
        private readonly Guid _workspaceId = workspaceId;

        /// <inheritdoc/>
        public ValueTask<Guid?> ResolveProfileIdAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<Guid?>(workspaceId == this._workspaceId ? null : null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerIdentity>> GetIdentitiesAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceViewerIdentity>>([]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerProfile?> GetCanonicalProfileAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceViewerProfile?>(null);

        /// <inheritdoc/>
        public ValueTask<bool> TrySpendPointsAsync(Guid workspaceId, string platformId, string platformUserId, long cost, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(true);

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> AdjustPointsAsync(Guid workspaceId, string platformId, string platformUserId, long delta, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<ViewerLoyaltyProfile?>(null);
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
    /// In-memory <see cref="IRaffleStore"/> supporting simulated entry write failures.
    /// </summary>
    private sealed class InMemoryRaffleStore : IRaffleStore
    {
        /// <summary>
        /// Persisted raffles keyed by ID.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceRaffle> _raffles = [];

        /// <summary>
        /// Gets or sets a value indicating whether <see cref="UpsertEntryAsync"/> should throw.
        /// </summary>
        public bool ThrowOnUpsertEntry { get; set; }

        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffle?> GetByIdAsync(Guid workspaceId, Guid raffleId, bool includeDetails = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._raffles.TryGetValue(raffleId, out WorkspaceRaffle? r) && r.WorkspaceId == workspaceId ? r : null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffle?> GetBySlugAsync(Guid workspaceId, string normalizedSlug, bool includeDetails = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._raffles.Values.FirstOrDefault(r => r.WorkspaceId == workspaceId && string.Equals(r.Slug, normalizedSlug, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffle?> GetPrimaryActiveAsync(Guid workspaceId, bool includeDetails = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._raffles.Values.FirstOrDefault(r => r.WorkspaceId == workspaceId && r.IsPrimary && r.Status is EngagementInstanceStatus.Open or EngagementInstanceStatus.Locked));

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceRaffle>> ListByWorkspaceAsync(Guid workspaceId, bool includeClosed = true, bool includeDetails = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceRaffle>>([.. this._raffles.Values.Where(r => r.WorkspaceId == workspaceId && (includeClosed || r.Status != EngagementInstanceStatus.Closed))]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<string>> GetExistingSlugsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<string>>([.. this._raffles.Values.Where(r => r.WorkspaceId == workspaceId).Select(static r => r.Slug)]);

        /// <inheritdoc/>
        public ValueTask<int> CountActiveAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._raffles.Values.Count(r => r.WorkspaceId == workspaceId && r.Status is EngagementInstanceStatus.Open or EngagementInstanceStatus.Locked));

        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffle> UpsertRaffleAsync(WorkspaceRaffle raffle, CancellationToken cancellationToken = default)
        {
            if (raffle.IsPrimary && raffle.Status is EngagementInstanceStatus.Open or EngagementInstanceStatus.Locked)
            {
                foreach (WorkspaceRaffle other in this._raffles.Values.Where(r => r.WorkspaceId == raffle.WorkspaceId && r.Id != raffle.Id))
                {
                    other.IsPrimary = false;
                }
            }

            this._raffles[raffle.Id] = raffle;
            return ValueTask.FromResult(raffle);
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffle?> SetPrimaryAsync(Guid workspaceId, Guid raffleId, DateTimeOffset updatedAtUtc, CancellationToken cancellationToken = default)
        {
            if (!this._raffles.TryGetValue(raffleId, out WorkspaceRaffle? target) || target.WorkspaceId != workspaceId)
            {
                return ValueTask.FromResult<WorkspaceRaffle?>(null);
            }

            foreach (WorkspaceRaffle other in this._raffles.Values.Where(r => r.WorkspaceId == workspaceId))
            {
                other.IsPrimary = other.Id == raffleId;
            }

            target.UpdatedAtUtc = updatedAtUtc;
            return ValueTask.FromResult<WorkspaceRaffle?>(target);
        }

        /// <inheritdoc/>
        public ValueTask<bool> DeleteRaffleAsync(Guid workspaceId, Guid raffleId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._raffles.TryGetValue(raffleId, out WorkspaceRaffle? r) && r.WorkspaceId == workspaceId && this._raffles.Remove(raffleId));

        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffleEntry> UpsertEntryAsync(WorkspaceRaffleEntry entry, CancellationToken cancellationToken = default)
        {
            if (this.ThrowOnUpsertEntry)
            {
                throw new InvalidOperationException("Simulated entry write failure.");
            }

            WorkspaceRaffle raffle = this._raffles[entry.RaffleId];
            WorkspaceRaffleEntry? existing = raffle.Entries.FirstOrDefault(e => e.Id == entry.Id);
            if (existing is not null)
            {
                _ = raffle.Entries.Remove(existing);
            }

            raffle.Entries.Add(entry);
            return ValueTask.FromResult(entry);
        }

        /// <inheritdoc/>
        public ValueTask UpdateEntriesAsync(IReadOnlyList<WorkspaceRaffleEntry> entries, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffleWinner> AddWinnerAsync(WorkspaceRaffleWinner winner, Guid? removeEntryIdFromPool = null, DateTimeOffset? updatedAtUtc = null, CancellationToken cancellationToken = default)
        {
            WorkspaceRaffle raffle = this._raffles[winner.RaffleId];
            raffle.Winners.Add(winner);
            if (removeEntryIdFromPool.HasValue)
            {
                WorkspaceRaffleEntry? entry = raffle.Entries.FirstOrDefault(e => e.Id == removeEntryIdFromPool.Value);
                entry?.IsRemovedFromPool = true;
            }

            if (updatedAtUtc.HasValue)
            {
                raffle.UpdatedAtUtc = updatedAtUtc.Value;
            }

            return ValueTask.FromResult(winner);
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceRaffleWinner>> ListWinnersByWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceRaffleWinner>>([.. this._raffles.Values.Where(r => r.WorkspaceId == workspaceId).SelectMany(static r => r.Winners)]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceRaffleWinner>> GetActiveWinnerWatchesAsync(Guid workspaceId, Guid viewerProfileId, DateTimeOffset utcNow, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceRaffleWinner>>([.. this._raffles.Values.Where(r => r.WorkspaceId == workspaceId).SelectMany(static r => r.Winners).Where(w => w.ViewerProfileId == viewerProfileId && w.ClaimDeadlineUtc.HasValue && w.ClaimDeadlineUtc.Value > utcNow)]);

        /// <inheritdoc/>
        public ValueTask<(bool Updated, WorkspaceRaffleWinner? Winner)> RecordWinnerClaimAsync(Guid workspaceId, Guid winnerId, DateTimeOffset claimedAtUtc, string platformId, string message, CancellationToken cancellationToken = default)
        {
            WorkspaceRaffleWinner? winner = this._raffles.Values.Where(r => r.WorkspaceId == workspaceId).SelectMany(static r => r.Winners).FirstOrDefault(w => w.Id == winnerId);
            if (winner is null || winner.ClaimedAtUtc.HasValue)
            {
                return ValueTask.FromResult<(bool, WorkspaceRaffleWinner?)>((false, winner));
            }

            winner.ClaimedAtUtc = claimedAtUtc;
            winner.ClaimedPlatformId = platformId;
            winner.ClaimedMessage = message;
            return ValueTask.FromResult<(bool, WorkspaceRaffleWinner?)>((true, winner));
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceRaffle>> GetOpenRafflesWithDueTimersAsync(DateTimeOffset utcNow, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceRaffle>>([.. this._raffles.Values.Where(r => r.ClosesAtUtc.HasValue)]);

        /// <inheritdoc/>
        public ValueTask<bool> HasActiveEntryAsync(Guid workspaceId, Guid viewerProfileId, string? platformId, string? platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }

    /// <summary>
    /// In-memory <see cref="IViewerProfileStore"/> for raffle coverage tests.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform identifiers are normalized to lowercase invariant.")]
    private sealed class InMemoryViewerProfileStore : IViewerProfileStore
    {
        /// <summary>
        /// Canonical profiles keyed by profile ID.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceViewerProfile> _profiles = [];

        /// <summary>
        /// Identity lookup keyed by workspace, platform, and user ID.
        /// </summary>
        private readonly Dictionary<(Guid WorkspaceId, string PlatformId, string UserId), Guid> _identities = [];

        /// <summary>
        /// Seeds a canonical viewer profile with a primary identity.
        /// </summary>
        public Guid SeedViewer(Guid workspaceId, string platformId, string userId, string displayName, long points)
        {
            Guid profileId = Guid.CreateVersion7();
            string normP = platformId.Trim().ToLowerInvariant();
            string normU = userId.Trim().ToLowerInvariant();
            WorkspaceViewerProfile profile = new()
            {
                Id = profileId,
                WorkspaceId = workspaceId,
                LastKnownLogin = normU,
                LastKnownDisplayName = displayName,
                Points = points,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            };
            profile.Identities.Add(new WorkspaceViewerIdentity
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                ViewerProfileId = profileId,
                PlatformId = normP,
                PlatformUserId = normU,
                DisplayName = displayName,
                IsPrimary = true,
                LinkedAtUtc = DateTimeOffset.UtcNow,
            });
            this._profiles[profileId] = profile;
            this._identities[(workspaceId, normP, normU)] = profileId;
            return profileId;
        }

        /// <summary>
        /// Links a secondary identity to an existing profile.
        /// </summary>
        public void LinkIdentity(Guid workspaceId, Guid profileId, string platformId, string userId, string displayName)
        {
            string normP = platformId.Trim().ToLowerInvariant();
            string normU = userId.Trim().ToLowerInvariant();
            this._profiles[profileId].Identities.Add(new WorkspaceViewerIdentity
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                ViewerProfileId = profileId,
                PlatformId = normP,
                PlatformUserId = normU,
                DisplayName = displayName,
                IsPrimary = false,
                LinkedAtUtc = DateTimeOffset.UtcNow,
            });
            this._identities[(workspaceId, normP, normU)] = profileId;
        }

        /// <inheritdoc/>
        public ValueTask<Guid?> ResolveProfileIdAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._identities.TryGetValue((workspaceId, platformId.Trim().ToLowerInvariant(), platformUserId.Trim().ToLowerInvariant()), out Guid id) ? (Guid?)id : null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerIdentity>> GetIdentitiesAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceViewerIdentity>>(this._profiles.TryGetValue(viewerProfileId, out WorkspaceViewerProfile? p) ? [.. p.Identities] : []);

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerProfile?> GetCanonicalProfileAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.GetValueOrDefault(viewerProfileId));

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            this._identities.TryGetValue((workspaceId, platformId.Trim().ToLowerInvariant(), platformUserId.Trim().ToLowerInvariant()), out Guid id)
            && this._profiles.TryGetValue(id, out WorkspaceViewerProfile? p)
                ? ValueTask.FromResult<ViewerLoyaltyProfile?>(new ViewerLoyaltyProfile(p.Id, workspaceId, platformId, platformUserId, p.LastKnownLogin, p.LastKnownDisplayName, p.Points, 0L, 0L, p.UpdatedAtUtc))
                : ValueTask.FromResult<ViewerLoyaltyProfile?>(null);

        /// <inheritdoc/>
        public ValueTask<bool> TrySpendPointsAsync(Guid workspaceId, string platformId, string platformUserId, long cost, CancellationToken cancellationToken = default)
        {
            if (!this._identities.TryGetValue((workspaceId, platformId.Trim().ToLowerInvariant(), platformUserId.Trim().ToLowerInvariant()), out Guid id)
                || !this._profiles.TryGetValue(id, out WorkspaceViewerProfile? p)
                || p.Points < cost)
            {
                return ValueTask.FromResult(false);
            }

            p.Points -= cost;
            return ValueTask.FromResult(true);
        }

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> AdjustPointsAsync(Guid workspaceId, string platformId, string platformUserId, long delta, CancellationToken cancellationToken = default)
        {
            Guid id = this._identities[(workspaceId, platformId.Trim().ToLowerInvariant(), platformUserId.Trim().ToLowerInvariant())];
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
    /// Minimal in-memory <see cref="IPermissionStore"/> supplying role rosters for weight rule evaluation.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform identifiers are normalized to lowercase invariant.")]
    private sealed class InMemoryPermissionStore : IPermissionStore
    {
        /// <summary>
        /// Stored platform role rosters keyed by workspace, platform, and user ID.
        /// </summary>
        private readonly Dictionary<(Guid WorkspaceId, string PlatformId, string UserId), PlatformUserDesignations> _rosters = [];

        /// <summary>
        /// Sets the role designations for a platform identity.
        /// </summary>
        public void SetRoster(Guid workspaceId, string platformId, string userId, PlatformUserDesignations designations) =>
            this._rosters[(workspaceId, platformId.Trim().ToLowerInvariant(), userId.Trim().ToLowerInvariant())] = designations;

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatformRoleRoster?> GetPlatformRoleRosterAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._rosters.TryGetValue((workspaceId, platformId.Trim().ToLowerInvariant(), platformUserId.Trim().ToLowerInvariant()), out PlatformUserDesignations d)
                ? new WorkspacePlatformRoleRoster { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, PlatformId = platformId, PlatformUserId = platformUserId, Designations = d }
                : null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Guid>> GetUserGroupIdsAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Guid>>([]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGroup>> GetGroupsAsync(Guid? workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionGroup>>([]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGrant>> GetGrantsAsync(Guid groupId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionGrant>>([]);

        /// <inheritdoc/>
        public ValueTask<PermissionState> EvaluatePermissionAsync(Guid workspaceId, IReadOnlyCollection<Guid> groupIds, string permissionKey, CancellationToken cancellationToken = default) => ValueTask.FromResult(PermissionState.Inherit);

        /// <inheritdoc/>
        public ValueTask<Workspace?> GetWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<Workspace?>(null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGroup>> GetGlobalGroupsForWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionGroup>>([]);

        /// <inheritdoc/>
        public ValueTask AssignWorkspaceToGlobalGroupAsync(Guid workspaceId, Guid globalGroupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask RemoveWorkspaceFromGlobalGroupAsync(Guid workspaceId, Guid globalGroupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<PermissionGroup> UpsertGroupAsync(PermissionGroup group, CancellationToken cancellationToken = default) => ValueTask.FromResult(group);

        /// <inheritdoc/>
        public ValueTask DeleteGroupAsync(Guid groupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask SetGrantAsync(Guid groupId, string permissionKey, PermissionState state, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask SetGrantsBatchAsync(Guid groupId, IReadOnlyDictionary<string, PermissionState> grants, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<PermissionGroup> SeedDefaultGlobalGroupAsync(IReadOnlyCollection<string>? enabledDangerousFeatureKeys = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGroupMember>> GetGroupMembersAsync(Guid groupId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionGroupMember>>([]);

        /// <inheritdoc/>
        public ValueTask AddGroupMemberAsync(PermissionGroupMember member, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask RemoveGroupMemberAsync(Guid groupId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<UserPermissionOverride>> GetUserOverridesAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<UserPermissionOverride>>([]);

        /// <inheritdoc/>
        public ValueTask SetUserOverrideAsync(UserPermissionOverride userOverride, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask UpsertRoleRosterAsync(WorkspacePlatformRoleRoster entry, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask SeedBuiltInWorkspaceGroupsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }
}
