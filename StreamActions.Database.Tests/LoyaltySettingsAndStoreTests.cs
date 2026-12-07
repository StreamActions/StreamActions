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
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core;
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Workspaces;
using StreamActions.Database.Services;
using Xunit;

namespace StreamActions.Database.Tests;

public sealed class LoyaltySettingsAndStoreTests
{
    #region LoyaltySettingsStore
    [Fact]
    [Trait("Member", "UpsertAsync")]
    public async Task LoyaltySettingsStore_CrudAndEnabledWorkspaceQuery_WorkCorrectly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid wsEnabled) = await factory.SeedWorkspaceAsync(ct);
        (_, Guid wsDisabled) = await factory.SeedWorkspaceAsync(ct);
        DateTimeOffset t0 = new(2026, 6, 12, 10, 0, 0, TimeSpan.Zero);
        LoyaltySettingsStore store = new(factory, new FakeTimeProvider(t0));

        _ = (await store.GetAsync(wsEnabled, ct)).Should().BeNull();
        WorkspaceLoyaltySettings defaults = await store.GetOrDefaultAsync(wsEnabled, ct);
        _ = defaults.CurrencySingularName.Should().Be("point");
        _ = defaults.CurrencyPluralName.Should().Be("points");
        _ = defaults.ViewerIdentityLinkCooldownHours.Should().Be(24);
        _ = defaults.AllowPointTransfers.Should().BeTrue();
        _ = defaults.AllowPortalPointTransfers.Should().BeTrue();
        _ = defaults.MinPointTransferAmount.Should().Be(1);
        _ = defaults.MaxPointTransferAmount.Should().Be(0);
        _ = defaults.PointTransferCooldownSeconds.Should().Be(0);

        _ = await store.UpsertAsync(new WorkspaceLoyaltySettings
        {
            WorkspaceId = wsEnabled,
            IsLoyaltyEnabled = true,
            CurrencySingularName = "star",
            CurrencyPluralName = "stars",
            Tier1Multiplier = 1.75m,
            ViewerIdentityLinkCooldownHours = 48,
            AllowPointTransfers = true,
            AllowPortalPointTransfers = false,
            MinPointTransferAmount = 5,
            MaxPointTransferAmount = 500,
            PointTransferCooldownSeconds = 120,
        }, ct);

        _ = await store.UpsertAsync(new WorkspaceLoyaltySettings
        {
            WorkspaceId = wsDisabled,
            IsLoyaltyEnabled = false,
        }, ct);

        WorkspaceLoyaltySettings? loaded = await store.GetAsync(wsEnabled, ct);
        _ = loaded.Should().NotBeNull();
        _ = loaded!.CurrencySingularName.Should().Be("star");
        _ = loaded.Tier1Multiplier.Should().Be(1.75m);
        _ = loaded.ViewerIdentityLinkCooldownHours.Should().Be(48);
        _ = loaded.AllowPointTransfers.Should().BeTrue();
        _ = loaded.AllowPortalPointTransfers.Should().BeFalse();
        _ = loaded.MinPointTransferAmount.Should().Be(5);
        _ = loaded.MaxPointTransferAmount.Should().Be(500);
        _ = loaded.PointTransferCooldownSeconds.Should().Be(120);

        IReadOnlyList<Guid> enabledIds = await store.GetAllEnabledWorkspaceIdsAsync(ct);
        _ = enabledIds.Should().ContainSingle().Which.Should().Be(wsEnabled);
    }
    #endregion

    #region LoyaltyStoreRepository
    [Fact]
    [Trait("Member", "TryTransitionRedemptionStatusAsync")]
    public async Task LoyaltyStoreRepository_ItemCrudRedemptionCountingAndAtomicTransition_WorkCorrectly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (Guid panelUserId, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        DateTimeOffset t0 = new(2026, 6, 13, 10, 0, 0, TimeSpan.Zero);
        LoyaltyStoreRepository repo = new(factory, new FakeTimeProvider(t0));

        WorkspaceLoyaltyStoreItem item = await repo.UpsertItemAsync(new WorkspaceLoyaltyStoreItem
        {
            WorkspaceId = workspaceId,
            Slug = "  Extend-Timer ",
            Title = "Extend Timer",
            Description = "Adds 60s",
            ItemType = LoyaltyStoreItemType.CountdownTimerIncrease,
            CostPoints = 100,
            CountdownTimerSlug = "subathon",
            CountdownTimerIncreaseSeconds = 60,
            RequireStreamLive = true,
            IsEnabled = true,
        }, ct);

        _ = item.Slug.Should().Be("extend-timer");
        _ = (await repo.GetItemBySlugAsync(workspaceId, "EXTEND-TIMER", ct)).Should().NotBeNull();
        _ = (await repo.GetItemsAsync(workspaceId, enabledOnly: true, ct)).Should().ContainSingle();

        Guid sessionId = Guid.CreateVersion7();
        WorkspaceLoyaltyRedemption r1 = await repo.CreateRedemptionAsync(new WorkspaceLoyaltyRedemption
        {
            WorkspaceId = workspaceId,
            StoreItemId = item.Id,
            ItemSlug = item.Slug,
            ItemTitle = item.Title,
            PlatformId = "twitch",
            PlatformUserId = "u1",
            RedeemerLogin = "alice",
            RedeemerDisplayName = "Alice",
            CostPoints = 100,
            StreamSessionId = sessionId,
            Status = LoyaltyRedemptionStatus.Pending,
        }, ct);

        WorkspaceLoyaltyRedemption r2 = await repo.CreateRedemptionAsync(new WorkspaceLoyaltyRedemption
        {
            WorkspaceId = workspaceId,
            StoreItemId = item.Id,
            ItemSlug = item.Slug,
            ItemTitle = item.Title,
            PlatformId = "twitch",
            PlatformUserId = "u2",
            RedeemerLogin = "bob",
            RedeemerDisplayName = "Bob",
            CostPoints = 100,
            StreamSessionId = sessionId,
            Status = LoyaltyRedemptionStatus.Fulfilled,
        }, ct);

        _ = (await repo.CountStreamRedemptionsAsync(workspaceId, item.Id, sessionId, ct)).Should().Be(2);

        // Atomic transition Pending -> Refunded succeeds once and fails second time
        bool firstRefund = await repo.TryTransitionRedemptionStatusAsync(
            workspaceId,
            r1.Id,
            LoyaltyRedemptionStatus.Pending,
            LoyaltyRedemptionStatus.Refunded,
            "Stream offline",
            panelUserId,
            ct);
        bool duplicateRefund = await repo.TryTransitionRedemptionStatusAsync(
            workspaceId,
            r1.Id,
            LoyaltyRedemptionStatus.Pending,
            LoyaltyRedemptionStatus.Refunded,
            "Duplicate",
            panelUserId,
            ct);

        _ = firstRefund.Should().BeTrue();
        _ = duplicateRefund.Should().BeFalse();

        // Refunded redemption no longer counts against per-stream limit
        _ = (await repo.CountStreamRedemptionsAsync(workspaceId, item.Id, sessionId, ct)).Should().Be(1);
        _ = (await repo.GetRedemptionsAsync(workspaceId, LoyaltyRedemptionStatus.Fulfilled, 10, ct)).Should().ContainSingle(x => x.Id == r2.Id);

        await repo.DeleteItemAsync(workspaceId, item.Id, ct);
        _ = (await repo.GetItemByIdAsync(workspaceId, item.Id, ct)).Should().BeNull();
    }
    #endregion

    #region DependencyInjection
    [Fact]
    [Trait("Member", "AddStreamActionsDatabase")]
    public void AddStreamActionsCoreAndDatabase_WiresLoyaltyStoresProvidersAndHostedService()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Bootstrap:Database:Provider"] = "Sqlite",
                ["Bootstrap:Database:ConnectionString"] = "Data Source=:memory:",
            })
            .Build();

        ServiceCollection services = new();
        _ = services.AddLogging();
        _ = services.AddDataProtection();
        _ = services.AddStreamActionsCore(configuration);
        _ = services.AddStreamActionsDatabase(configuration);

        using ServiceProvider provider = services.BuildServiceProvider();
        IViewerProfileStore profileStore = provider.GetRequiredService<IViewerProfileStore>();
        IViewerLoyaltyStore loyaltyStore = provider.GetRequiredService<IViewerLoyaltyStore>();
        ILoyaltySettingsStore settingsStore = provider.GetRequiredService<ILoyaltySettingsStore>();
        ILoyaltyStoreRepository storeRepo = provider.GetRequiredService<ILoyaltyStoreRepository>();
        IViewerProfileService profileService = provider.GetRequiredService<IViewerProfileService>();
        IViewerIdentityService identityService = provider.GetRequiredService<IViewerIdentityService>();
        IActiveEngagementGuard engagementGuard = provider.GetRequiredService<IActiveEngagementGuard>();
        IAuditLogService auditLogService = provider.GetRequiredService<IAuditLogService>();
        ILoyaltyRankProvider rankProvider = provider.GetRequiredService<ILoyaltyRankProvider>();
        ILoyaltySettingsProvider settingsProvider = provider.GetRequiredService<ILoyaltySettingsProvider>();
        IEnumerable<IHostedService> hostedServices = provider.GetServices<IHostedService>();

        _ = profileStore.Should().BeSameAs(loyaltyStore);
        _ = settingsStore.Should().BeOfType<LoyaltySettingsStore>();
        _ = storeRepo.Should().BeOfType<LoyaltyStoreRepository>();
        _ = profileService.Should().BeOfType<ViewerProfileService>();
        _ = identityService.Should().BeOfType<ViewerIdentityService>();
        _ = engagementGuard.Should().BeOfType<ActiveEngagementGuard>();
        _ = auditLogService.Should().BeOfType<AuditLogService>();
        _ = rankProvider.Should().BeOfType<LoyaltyRankProvider>();
        _ = settingsProvider.Should().BeOfType<LoyaltySettingsProvider>();
        _ = hostedServices.Should().Contain(static s => s is ViewerProfileFlushHostedService);
    }
    #endregion
}
