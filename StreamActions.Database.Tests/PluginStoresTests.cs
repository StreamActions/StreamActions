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
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core;
using StreamActions.Core.Entities.Platforms;
using StreamActions.Core.Plugins;
using StreamActions.Database.Services;
using Xunit;

namespace StreamActions.Database.Tests;

/// <summary>
/// Database persistence tests for <see cref="DatabasePluginStateStore"/>, <see cref="DatabasePluginRepositoryStore"/>,
/// and DI registration replacements.
/// </summary>
public sealed class PluginStoresTests
{
    #region DatabasePluginStateStore

    [Fact]
    [Trait("Member", "DatabasePluginStateStore")]
    public async Task PluginStateStore_GetSetToggleListAndWorkspaceIsolation_WorksEndToEnd()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceA) = await factory.SeedWorkspaceAsync(ct);
        (_, Guid workspaceB) = await factory.SeedWorkspaceAsync(ct);

        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 25, 1, 0, 0, TimeSpan.Zero));
        DatabasePluginStateStore store = new(factory, timeProvider);

        PluginWorkspaceState? unset = await store.GetStateAsync(workspaceA, "com.example.alpha", ct);
        _ = unset.Should().BeNull();
        _ = (await store.IsEnabledForWorkspaceAsync(workspaceA, "com.example.alpha", defaultEnabled: true, ct)).Should().BeTrue();
        _ = (await store.IsEnabledForWorkspaceAsync(workspaceA, "com.example.alpha", defaultEnabled: false, ct)).Should().BeFalse();

        await store.SetEnabledAsync(workspaceA, "Com.Example.Alpha", isEnabled: false, ct);
        await store.SetEnabledAsync(workspaceA, "com.example.beta", isEnabled: true, ct);
        await store.SetEnabledAsync(workspaceB, "com.example.alpha", isEnabled: true, ct);

        PluginWorkspaceState? stateA = await store.GetStateAsync(workspaceA, "com.example.alpha", ct);
        _ = stateA.Should().NotBeNull();
        _ = stateA!.PluginId.Should().Be("com.example.alpha");
        _ = stateA.IsEnabled.Should().BeFalse();
        _ = stateA.UpdatedAtUtc.Should().Be(timeProvider.GetUtcNow());

        _ = (await store.IsEnabledForWorkspaceAsync(workspaceA, "com.example.alpha", defaultEnabled: true, ct)).Should().BeFalse();
        _ = (await store.IsEnabledForWorkspaceAsync(workspaceB, "com.example.alpha", defaultEnabled: false, ct)).Should().BeTrue();

        IReadOnlyList<PluginWorkspaceState> workspaceAStates = await store.GetStatesForWorkspaceAsync(workspaceA, ct);
        _ = workspaceAStates.Should().HaveCount(2);
        _ = workspaceAStates.Select(static s => s.PluginId).Should().Equal("com.example.alpha", "com.example.beta");

        timeProvider.Advance(TimeSpan.FromMinutes(5));
        await store.SetEnabledAsync(workspaceA, "com.example.alpha", isEnabled: true, ct);
        PluginWorkspaceState? updatedA = await store.GetStateAsync(workspaceA, "com.example.alpha", ct);
        _ = updatedA!.IsEnabled.Should().BeTrue();
        _ = updatedA.UpdatedAtUtc.Should().Be(timeProvider.GetUtcNow());
    }

    #endregion

    #region DatabasePluginRepositoryStore

    [Fact]
    [Trait("Member", "DatabasePluginRepositoryStore")]
    public async Task RepositoryCrudAndFetchStateUpdates_PersistAcrossContexts()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 25, 2, 0, 0, TimeSpan.Zero));
        DatabasePluginRepositoryStore store = new(factory, timeProvider);

        await store.AddOrUpdateRepositoryAsync(
            new PluginRepositorySource("Official", "StreamActions Official", "https://plugins.example.com/index.json", IsEnabled: true, IsBuiltIn: true),
            ct);
        await store.AddOrUpdateRepositoryAsync(
            new PluginRepositorySource("community", "Community Feed", "https://community.example.com/index.json", IsEnabled: false, IsBuiltIn: false),
            ct);

        IReadOnlyList<PluginRepositorySource> repos = await store.GetRepositoriesAsync(ct);
        _ = repos.Should().HaveCount(2);
        _ = repos.Select(static r => r.Id).Should().Equal("community", "official");

        DateTimeOffset fetchedAt = timeProvider.GetUtcNow();
        await store.UpdateRepositoryFetchStateAsync("official", "\"etag-1\"", fetchedAt, lastError: null, ct);
        await store.UpdateRepositoryFetchStateAsync("official", eTag: null, fetchedAtUtc: null, lastError: "Temporary timeout", ct);

        await using (StreamActionsDbContext db = factory.CreateDbContext())
        {
            PluginRepositoryEntity? entity = await db.PluginRepositories.FirstOrDefaultAsync(x => x.RepositoryId == "official", ct);
            _ = entity.Should().NotBeNull();
            _ = entity!.LastETag.Should().Be("\"etag-1\"");
            _ = entity.LastFetchedAtUtc.Should().Be(fetchedAt);
            _ = entity.LastError.Should().Be("Temporary timeout");
        }

        await store.UpdateRepositoryFetchStateAsync("official", "\"etag-2\"", fetchedAt.AddMinutes(10), lastError: null, ct);
        IReadOnlyList<PluginRepositorySource> refreshed = await store.GetRepositoriesAsync(ct);
        PluginRepositorySource official = refreshed.Single(static r => r.Id == "official");
        _ = official.ETag.Should().Be("\"etag-2\"");
        _ = official.LastFetchedAtUtc.Should().Be(fetchedAt.AddMinutes(10));

        _ = (await store.RemoveRepositoryAsync("community", ct)).Should().BeTrue();
        _ = (await store.RemoveRepositoryAsync("missing", ct)).Should().BeFalse();
        _ = (await store.GetRepositoriesAsync(ct)).Should().ContainSingle(static r => r.Id == "official");
    }

    [Fact]
    [Trait("Member", "DatabasePluginRepositoryStore")]
    public async Task TrustedKeyCrudAndRevoke_PersistCorrectly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 25, 3, 0, 0, TimeSpan.Zero));
        DatabasePluginRepositoryStore store = new(factory, timeProvider);

        PluginTrustedKey key = new(
            "abc123key",
            "publisher.one",
            PluginSignatureAlgorithms.Es256,
            "-----BEGIN PUBLIC KEY-----\nMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE\n-----END PUBLIC KEY-----",
            IsRevoked: false,
            Notes: "Primary signing key");

        await store.AddOrUpdateTrustedKeyAsync(key, ct);
        IReadOnlyList<PluginTrustedKey> keys = await store.GetTrustedKeysAsync(ct);
        _ = keys.Should().ContainSingle().Which.Should().BeEquivalentTo(new
        {
            key.KeyId,
            key.PublisherId,
            key.Algorithm,
            key.PublicKeyPem,
            IsRevoked = false,
            key.Notes,
        });

        _ = (await store.RevokeTrustedKeyAsync("abc123key", ct)).Should().BeTrue();
        _ = (await store.RevokeTrustedKeyAsync("unknown", ct)).Should().BeFalse();

        PluginTrustedKey revoked = (await store.GetTrustedKeysAsync(ct)).Single();
        _ = revoked.IsRevoked.Should().BeTrue();

        _ = (await store.RemoveTrustedKeyAsync("abc123key", ct)).Should().BeTrue();
        _ = (await store.RemoveTrustedKeyAsync("abc123key", ct)).Should().BeFalse();
        _ = (await store.GetTrustedKeysAsync(ct)).Should().BeEmpty();
    }

    #endregion

    #region AddStreamActionsDatabase

    [Fact]
    [Trait("Member", "AddStreamActionsDatabase")]
    public async Task AddStreamActionsDatabase_ReplacesInMemoryPluginStoresWithDatabaseImplementations()
    {
        string tempDb = Path.Combine(Path.GetTempPath(), $"sa-plugin-di-{Guid.NewGuid():N}.db");
        try
        {
            IConfiguration configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Bootstrap:Database:Provider"] = "Sqlite",
                    ["Bootstrap:Database:ConnectionString"] = $"Data Source={tempDb}",
                })
                .Build();

            ServiceCollection services = new();
            _ = services.AddLogging();
            _ = services.AddStreamActionsCore(configuration);
            _ = services.AddStreamActionsDatabase(configuration);

            await using ServiceProvider provider = services.BuildServiceProvider();
            _ = provider.GetRequiredService<IPluginStateStore>().Should().BeOfType<DatabasePluginStateStore>();
            _ = provider.GetRequiredService<IPluginRepositoryStore>().Should().BeOfType<DatabasePluginRepositoryStore>();
        }
        finally
        {
            if (File.Exists(tempDb))
            {
                File.Delete(tempDb);
            }
        }
    }

    #endregion
}
