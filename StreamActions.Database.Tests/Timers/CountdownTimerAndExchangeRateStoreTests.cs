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
using Microsoft.EntityFrameworkCore;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Timers;
using StreamActions.Database.Services;
using Xunit;

namespace StreamActions.Database.Tests.Timers;

/// <summary>
/// SQLite integration tests for <see cref="CountdownTimerStore"/> and <see cref="CurrencyExchangeRateStore"/>.
/// </summary>
public sealed class CountdownTimerAndExchangeRateStoreTests
{
    #region CountdownTimerStore

    /// <summary>
    /// Verifies CRUD, case-insensitive slug/name lookup, platform trigger upsert, history persistence,
    /// explicit history deletion, and timer cascade delete on <see cref="CountdownTimerStore"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "CountdownTimerStore")]
    public async Task CountdownTimerStore_RoundTripsTimersTriggersAndHistoryWithCascadeDelete()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);

        CountdownTimerStore store = new(factory);
        DateTimeOffset t0 = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);
        Guid timerId = Guid.CreateVersion7();

        _ = await store.UpsertTimerAsync(new WorkspaceCountdownTimer
        {
            Id = timerId,
            WorkspaceId = workspaceId,
            Name = "Subathon Timer",
            TimerSlug = "SUBATHON",
            InitialDurationSeconds = 3600,
            MaxTotalDurationSeconds = 7200,
            DisplayTemplate = "Time: {timeleft}",
            ZeroMode = CountdownTimerZeroMode.StopOnZero,
            RemainingSecondsAtAnchor = 3600,
            CreatedAtUtc = t0,
            UpdatedAtUtc = t0,
        }, ct);

        WorkspaceCountdownTimer? bySlug = await store.GetTimerBySlugOrNameAsync(workspaceId, "subathon", ct);
        _ = bySlug.Should().NotBeNull();
        _ = bySlug.TimerSlug.Should().Be("subathon");

        WorkspaceCountdownTimer? byName = await store.GetTimerBySlugOrNameAsync(workspaceId, "subathon timer", ct);
        _ = byName.Should().NotBeNull();
        _ = byName.Id.Should().Be(timerId);

        _ = await store.UpsertPlatformTriggerAsync(new WorkspaceCountdownTimerPlatformTrigger
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            TimerId = timerId,
            PlatformId = "TWITCH",
            IsEnabled = true,
            ConfigJson = "{\"followIncreaseSeconds\":15}",
            UpdatedAtUtc = t0,
        }, ct);

        IReadOnlyList<WorkspaceCountdownTimerPlatformTrigger> triggers = await store.GetPlatformTriggersAsync(workspaceId, timerId, ct);
        _ = triggers.Should().ContainSingle();
        _ = triggers[0].PlatformId.Should().Be("twitch");

        await store.AddHistoryEntryAsync(new WorkspaceCountdownTimerHistoryEntry
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            TimerId = timerId,
            TimestampUtc = t0.AddMinutes(1),
            Origin = "twitch",
            ViewerName = "Alice",
            EventType = "follow",
            EventDescription = "Follow (+15s)",
            AppliedDeltaSeconds = 15,
        }, ct);
        await store.AddHistoryEntryAsync(new WorkspaceCountdownTimerHistoryEntry
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            TimerId = timerId,
            TimestampUtc = t0.AddMinutes(2),
            Origin = "external_api",
            ExternalAppName = "Deck",
            EventType = "external_trigger",
            EventDescription = "Bonus (+60s)",
            RawAmount = 5.50m,
            RawCurrency = "USD",
            AppliedDeltaSeconds = 60,
            WasBuffered = true,
        }, ct);

        IReadOnlyList<WorkspaceCountdownTimerHistoryEntry> history = await store.GetHistoryAsync(workspaceId, timerId, cancellationToken: ct);
        _ = history.Should().HaveCount(2);
        _ = history[0].EventType.Should().Be("external_trigger");
        _ = history[0].RawAmount.Should().Be(5.50m);

        int deletedHistory = await store.DeleteHistoryAsync(workspaceId, timerId, ct);
        _ = deletedHistory.Should().Be(2);
        _ = (await store.GetHistoryAsync(workspaceId, timerId, cancellationToken: ct)).Should().BeEmpty();

        _ = await store.DeleteTimerAsync(workspaceId, timerId, ct);
        _ = (await store.ListTimersAsync(workspaceId, ct)).Should().BeEmpty();

        await using StreamActionsDbContext verifyDb = factory.CreateDbContext();
        _ = (await verifyDb.WorkspaceCountdownTimerPlatformTriggers.CountAsync(ct)).Should().Be(0);
    }

    #endregion

    #region CurrencyExchangeRateStore

    /// <summary>
    /// Verifies upsert and normalized uppercase base-currency lookup on <see cref="CurrencyExchangeRateStore"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "CurrencyExchangeRateStore")]
    public async Task CurrencyExchangeRateStore_UpsertAndLookup_NormalizesBaseCurrencyUppercase()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        CurrencyExchangeRateStore store = new(factory);
        DateTimeOffset t0 = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);

        await store.UpsertAsync(new CurrencyExchangeRateCacheEntry
        {
            BaseCurrency = "eur",
            RatesJson = "{\"USD\":1.18}",
            FetchedAtUtc = t0,
            ProviderName = "Frankfurter",
        }, ct);

        await store.UpsertAsync(new CurrencyExchangeRateCacheEntry
        {
            BaseCurrency = "EUR",
            RatesJson = "{\"USD\":1.20}",
            FetchedAtUtc = t0.AddHours(12),
            ProviderName = "Frankfurter",
        }, ct);

        CurrencyExchangeRateCacheEntry? loaded = await store.GetByBaseCurrencyAsync("eur", ct);
        _ = loaded.Should().NotBeNull();
        _ = loaded.BaseCurrency.Should().Be("EUR");
        _ = loaded.RatesJson.Should().Be("{\"USD\":1.20}");
    }

    #endregion
}
