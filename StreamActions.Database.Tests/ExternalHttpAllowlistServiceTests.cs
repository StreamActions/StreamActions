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
using StreamActions.Core.Entities.Configuration;
using StreamActions.Database.Services;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Xunit;

namespace StreamActions.Database.Tests;

/// <summary>
/// Persistence and runtime matching tests for <see cref="ExternalHttpAllowlistService"/>.
/// </summary>
public sealed class ExternalHttpAllowlistServiceTests
{
    #region UpsertAsync

    /// <summary>
    /// Verifies that <see cref="ExternalHttpAllowlistService"/> supports full CRUD and normalizes stored fields.
    /// </summary>
    [Fact]
    [Trait("Member", "UpsertAsync")]
    public async Task CrudLifecycle_PersistsNormalizesUpdatesAndDeletesEntries()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 4, 1, 10, 0, 0, TimeSpan.Zero));
        ExternalHttpAllowlistService service = new(factory, timeProvider);
        Guid workspaceId = Guid.CreateVersion7();

        ExternalHttpAllowlistEntry created = await service.UpsertAsync(
            new ExternalHttpAllowlistEntry
            {
                Label = "Local Relay",
                Scheme = "HTTP",
                Authority = "192.168.10.20",
                AbsolutePath = "/relay/trigger",
                AuthorizedWorkspaceIdsJson = JsonSerializer.Serialize(new[] { workspaceId }),
                AllowSecrets = true,
                IsEnabled = true,
            },
            ct);

        _ = created.Id.Should().NotBe(Guid.Empty);
        _ = created.Scheme.Should().Be("http");
        _ = created.Authority.Should().Be("192.168.10.20:80");
        _ = created.AllowSecrets.Should().BeTrue();

        ExternalHttpAllowlistEntry? loaded = await service.GetByIdAsync(created.Id, ct);
        _ = loaded.Should().NotBeNull();
        _ = loaded.Label.Should().Be("Local Relay");

        timeProvider.Advance(TimeSpan.FromMinutes(5));
        loaded.Label = "Updated Relay";
        loaded.AllowSecrets = false;
        ExternalHttpAllowlistEntry updated = await service.UpsertAsync(loaded, ct);
        _ = updated.Label.Should().Be("Updated Relay");
        _ = updated.AllowSecrets.Should().BeFalse();

        IReadOnlyList<ExternalHttpAllowlistEntry> all = await service.GetAllAsync(ct);
        _ = all.Should().ContainSingle(x => x.Id == created.Id);

        bool deleted = await service.DeleteAsync(created.Id, ct);
        _ = deleted.Should().BeTrue();
        _ = (await service.GetByIdAsync(created.Id, ct)).Should().BeNull();
    }

    #endregion

    #region FindMatchingEntryAsync

    /// <summary>
    /// Verifies exact Scheme+Authority+Path matching, dynamic query allowance, workspace scoping, enabled state, and traversal rejection.
    /// </summary>
    /// <param name="rawUrl">The raw target URL to evaluate.</param>
    /// <param name="useAuthorizedWorkspace">Whether to query with the authorized workspace ID.</param>
    /// <param name="expectedMatch">Whether a match is expected.</param>
    [Theory]
    [Trait("Member", "FindMatchingEntryAsync")]
    [SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "Testing raw URL strings containing unnormalized path traversal.")]
    [InlineData("http://192.168.1.50/api/hook?user=bob&count=3", true, true)]
    [InlineData("http://192.168.1.50:80/api/hook", true, true)]
    [InlineData("https://192.168.1.50/api/hook", true, false)]
    [InlineData("http://192.168.1.50:8080/api/hook", true, false)]
    [InlineData("http://192.168.1.50/api/Hook", true, false)]
    [InlineData("http://192.168.1.50/api/hook/sub", true, false)]
    [InlineData("http://192.168.1.50/api/../api/hook", true, false)]
    [InlineData("http://192.168.1.50/api/%2e%2e/api/hook", true, false)]
    [InlineData("http://192.168.1.50/api%2fhook", true, false)]
    [InlineData("http://192.168.1.50/api%5chook", true, false)]
    [InlineData("http://192.168.1.50/api/hook", false, false)]
    public async Task FindMatchingEntryAsync_EnforcesExactMatchAndTraversalGuards(
        string rawUrl,
        bool useAuthorizedWorkspace,
        bool expectedMatch)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        ExternalHttpAllowlistService service = new(factory, TimeProvider.System);
        Guid authorizedWs = Guid.CreateVersion7();
        Guid otherWs = Guid.CreateVersion7();

        _ = await service.UpsertAsync(
            new ExternalHttpAllowlistEntry
            {
                Label = "Exact Rule",
                Scheme = "http",
                Authority = "192.168.1.50",
                AbsolutePath = "/api/hook",
                AuthorizedWorkspaceIdsJson = JsonSerializer.Serialize(new[] { authorizedWs }),
                IsEnabled = true,
            },
            ct);

        Uri parsed = new(rawUrl, UriKind.Absolute);
        ExternalHttpAllowlistEntry? match = await service.FindMatchingEntryAsync(
            useAuthorizedWorkspace ? authorizedWs : otherWs,
            parsed,
            rawUrl,
            ct);

        _ = expectedMatch ? match.Should().NotBeNull() : match.Should().BeNull();
    }

    #endregion
}
