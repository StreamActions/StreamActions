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
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Database.Security;
using StreamActions.Database.Services;
using Xunit;

namespace StreamActions.Database.Tests.Services;

/// <summary>
/// Integration tests for <see cref="DatabasePlatformConduitStateStore"/> against real SQLite databases.
/// </summary>
public sealed class DatabasePlatformConduitStateStoreTests
{
    #region UpsertAsync
    [Fact]
    [Trait("Member", "UpsertAsync")]
    public async Task UpsertAsync_EncryptsWebhookSecretAtRestAndRoundTripsAcrossQueries()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        EphemeralDataProtectionProvider dataProtection = new();
        SecretProtectionService secretProtection = new(dataProtection, NullLogger<SecretProtectionService>.Instance);
        DatabasePlatformConduitStateStore store = new(factory, secretProtection);

        DateTimeOffset createdAt = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        DateTimeOffset updatedAt = createdAt.AddMinutes(5);

        await store.UpsertAsync(new PlatformConduitState(
            PlatformId: "Twitch",
            ScopeKey: "conduit:default",
            ConduitId: "conduit-abc",
            DesiredShardCount: 2,
            ActiveShardCount: 1,
            PreferredTransportKind: PlatformShardTransportKind.Webhook,
            WebhookSecret: "super-secret-signing-key",
            ScaleDownCandidateSinceUtc: createdAt.AddMinutes(1),
            CreatedAtUtc: createdAt,
            UpdatedAtUtc: createdAt), ct);

        // Verify raw database row stores ciphertext, never plaintext.
        await using (StreamActionsDbContext rawDb = factory.CreateDbContext())
        {
            PlatformConduitStateEntity raw = await rawDb.PlatformConduitStates
                .AsNoTracking()
                .SingleAsync(x => x.PlatformId == "twitch" && x.ScopeKey == "conduit:default", ct);
            _ = raw.ProtectedWebhookSecret.Should().NotBeNullOrWhiteSpace();
            _ = raw.ProtectedWebhookSecret.Should().NotBe("super-secret-signing-key");
            _ = raw.ProtectedWebhookSecret.Should().NotContain("super-secret-signing-key");
        }

        PlatformConduitState? loaded = await store.GetAsync("twitch", "conduit:default", ct);
        _ = loaded.Should().NotBeNull();
        _ = loaded!.ConduitId.Should().Be("conduit-abc");
        _ = loaded.DesiredShardCount.Should().Be(2);
        _ = loaded.ActiveShardCount.Should().Be(1);
        _ = loaded.PreferredTransportKind.Should().Be(PlatformShardTransportKind.Webhook);
        _ = loaded.WebhookSecret.Should().Be("super-secret-signing-key");
        _ = loaded.CreatedAtUtc.Should().Be(createdAt);

        PlatformConduitState? byConduit = await store.GetByConduitIdAsync("twitch", "conduit-abc", ct);
        _ = byConduit.Should().NotBeNull();
        _ = byConduit!.WebhookSecret.Should().Be("super-secret-signing-key");

        // Update preserves CreatedAtUtc and re-encrypts updated secret.
        await store.UpsertAsync(new PlatformConduitState(
            PlatformId: "twitch",
            ScopeKey: "conduit:default",
            ConduitId: "conduit-def",
            DesiredShardCount: 4,
            ActiveShardCount: 3,
            PreferredTransportKind: PlatformShardTransportKind.WebSocket,
            WebhookSecret: "rotated-secret-value",
            ScaleDownCandidateSinceUtc: null,
            CreatedAtUtc: updatedAt,
            UpdatedAtUtc: updatedAt), ct);

        await store.UpsertAsync(new PlatformConduitState(
            PlatformId: "twitch",
            ScopeKey: "conduit:alpha",
            ConduitId: "conduit-alpha",
            DesiredShardCount: 1,
            ActiveShardCount: 1,
            PreferredTransportKind: PlatformShardTransportKind.WebSocket,
            WebhookSecret: null,
            ScaleDownCandidateSinceUtc: null,
            CreatedAtUtc: updatedAt,
            UpdatedAtUtc: updatedAt), ct);

        IReadOnlyList<PlatformConduitState> allForTwitch = await store.GetAllForPlatformAsync("twitch", ct);
        _ = allForTwitch.Select(static s => s.ScopeKey).Should().Equal("conduit:alpha", "conduit:default");

        PlatformConduitState reloadedDefault = allForTwitch[1];
        _ = reloadedDefault.ConduitId.Should().Be("conduit-def");
        _ = reloadedDefault.DesiredShardCount.Should().Be(4);
        _ = reloadedDefault.ActiveShardCount.Should().Be(3);
        _ = reloadedDefault.PreferredTransportKind.Should().Be(PlatformShardTransportKind.WebSocket);
        _ = reloadedDefault.WebhookSecret.Should().Be("rotated-secret-value");
        _ = reloadedDefault.CreatedAtUtc.Should().Be(createdAt);
        _ = reloadedDefault.UpdatedAtUtc.Should().Be(updatedAt);

        // Key-ring mismatch returns null webhook secret without throwing.
        DatabasePlatformConduitStateStore mismatchedStore = new(
            factory,
            new SecretProtectionService(new EphemeralDataProtectionProvider(), NullLogger<SecretProtectionService>.Instance));
        PlatformConduitState? mismatchedRead = await mismatchedStore.GetAsync("twitch", "conduit:default", ct);
        _ = mismatchedRead.Should().NotBeNull();
        _ = mismatchedRead!.WebhookSecret.Should().BeNull();

        await store.DeleteAsync("twitch", "conduit:default", ct);
        _ = (await store.GetAsync("twitch", "conduit:default", ct)).Should().BeNull();
    }
    #endregion
}
