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
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Events;
using StreamActions.Core.Overlays;
using StreamActions.Database.Services;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Database.Tests;

/// <summary>
/// Integration tests for <see cref="OverlayCupService"/> verifying bounded persisted state,
/// <see cref="CupOverflowBehavior"/>, restart persistence until <c>ClearCupAsync</c>,
/// <c>IsTest</c> isolation, Media VFS / provider icon validation, and external URL rejection.
/// </summary>
public sealed class OverlayCupServiceTests
{
    #region DropTokensAsync

    /// <summary>
    /// Verifies bounded persisted cup state up to <c>MaxActiveBodies</c> for both
    /// <see cref="CupOverflowBehavior.AutoDrainOldest"/> and <see cref="CupOverflowBehavior.SpillOver"/>,
    /// as well as persistence across service restarts until <see cref="OverlayCupService.ClearCupAsync"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "DropTokensAsync")]
    public async Task DropTokensAsync_EnforcesMaxActiveBodiesAndPersistsAcrossRestartsUntilClear()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero));
        OverlayCupIconRegistry iconRegistry = new();
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);

        using OverlayCupService cupService1 = new(factory, iconRegistry, eventBus, fakeTime);

        _ = await cupService1.ConfigureCupAsync(
            new CupConfigureRequest(
                WorkspaceId: workspaceId,
                CupSlugOrId: "drain-cup",
                MaxActiveBodies: 3,
                MaxTokensPerDrop: 10,
                OverflowBehavior: CupOverflowBehavior.AutoDrainOldest,
                ContainerPreset: "jar"),
            ct);

        CupDropResult drainDrop = await cupService1.DropTokensAsync(
            new CupDropRequest(
                WorkspaceId: workspaceId,
                CupSlugOrId: "drain-cup",
                Tokens:
                [
                    new CupTokenVisual(ProviderIconKey: "builtin:coin", Label: "T1"),
                    new CupTokenVisual(ProviderIconKey: "builtin:star", Label: "T2"),
                    new CupTokenVisual(ProviderIconKey: "builtin:heart", Label: "T3"),
                    new CupTokenVisual(ProviderIconKey: "builtin:gem", Label: "T4"),
                    new CupTokenVisual(ProviderIconKey: "builtin:bit", Label: "T5"),
                ]),
            ct);

        _ = drainDrop.Accepted.Should().BeTrue();
        _ = drainDrop.DroppedCount.Should().Be(5);
        _ = drainDrop.ActiveBodyCount.Should().Be(3);

        CupStateSnapshot? drainedState = await cupService1.GetCupStateAsync(workspaceId, "drain-cup", ct);
        _ = drainedState.Should().NotBeNull();
        _ = drainedState.ActiveTokens.Select(static t => t.Label).Should().Equal("T3", "T4", "T5");

        // Configure SpillOver cup with MaxActiveBodies = 2.
        _ = await cupService1.ConfigureCupAsync(
            new CupConfigureRequest(
                WorkspaceId: workspaceId,
                CupSlugOrId: "spill-cup",
                MaxActiveBodies: 2,
                OverflowBehavior: CupOverflowBehavior.SpillOver,
                ContainerPreset: "glass"),
            ct);

        CupDropResult spillDrop = await cupService1.DropTokensAsync(
            new CupDropRequest(
                WorkspaceId: workspaceId,
                CupSlugOrId: "spill-cup",
                Tokens:
                [
                    new CupTokenVisual(ProviderIconKey: "builtin:coin", Label: "S1"),
                    new CupTokenVisual(ProviderIconKey: "builtin:star", Label: "S2"),
                    new CupTokenVisual(ProviderIconKey: "builtin:gem", Label: "S3"),
                ]),
            ct);
        _ = spillDrop.Accepted.Should().BeTrue();
        _ = spillDrop.ActiveBodyCount.Should().Be(2);

        // Simulate daemon restart by creating a fresh OverlayCupService reading from the same SQLite DB.
        using OverlayCupService cupService2 = new(factory, iconRegistry, eventBus, fakeTime);
        CupStateSnapshot? restored = await cupService2.GetCupStateAsync(workspaceId, "drain-cup", ct);
        _ = restored.Should().NotBeNull();
        _ = restored.ActiveTokens.Select(static t => t.Label).Should().Equal("T3", "T4", "T5");

        // ClearCupAsync resets persisted tokens and publishes IsCleared = true.
        TaskCompletionSource<OverlayCupUpdatedEvent> clearTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable sub = eventBus.Subscribe<OverlayCupUpdatedEvent>((evt, cancellationToken) =>
        {
            if (evt.IsCleared && evt.CupSlug == "drain-cup")
            {
                _ = clearTcs.TrySetResult(evt);
            }
            return ValueTask.CompletedTask;
        });

        CupStateSnapshot? cleared = await cupService2.ClearCupAsync(workspaceId, "drain-cup", ct);
        _ = cleared.Should().NotBeNull();
        _ = cleared.ActiveTokens.Should().BeEmpty();

        OverlayCupUpdatedEvent clearedEvent = await clearTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        _ = clearedEvent.IsCleared.Should().BeTrue();
        _ = clearedEvent.Snapshot.ActiveTokens.Should().BeEmpty();
    }

    /// <summary>
    /// Verifies that <see cref="CupDropRequest.IsTest"/> dispatches <see cref="OverlayCupUpdatedEvent"/>
    /// with <c>IsTest = true</c> while performing zero database mutations.
    /// </summary>
    [Fact]
    [Trait("Member", "DropTokensAsync")]
    public async Task DropTokensAsync_WhenIsTestTrue_PublishesTestEventWithoutMutatingDatabase()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        OverlayCupIconRegistry iconRegistry = new();
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        using OverlayCupService cupService = new(factory, iconRegistry, eventBus);

        TaskCompletionSource<OverlayCupUpdatedEvent> testEventTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable sub = eventBus.Subscribe<OverlayCupUpdatedEvent>((evt, cancellationToken) =>
        {
            if (evt.IsTest)
            {
                _ = testEventTcs.TrySetResult(evt);
            }
            return ValueTask.CompletedTask;
        });

        CupDropResult result = await cupService.DropTokensAsync(
            new CupDropRequest(
                WorkspaceId: workspaceId,
                CupSlugOrId: "test-cup",
                Tokens: [new CupTokenVisual(ProviderIconKey: "builtin:coin", Label: "TestCoin")],
                IsTest: true),
            ct);

        _ = result.Accepted.Should().BeTrue();
        _ = result.IsTest.Should().BeTrue();
        _ = result.DroppedCount.Should().Be(1);

        OverlayCupUpdatedEvent dispatched = await testEventTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        _ = dispatched.IsTest.Should().BeTrue();
        _ = dispatched.AddedTokens.Should().ContainSingle();

        // Zero rows persisted in WorkspaceOverlayCupStates.
        await using StreamActionsDbContext db = factory.CreateDbContext();
        int count = await db.WorkspaceOverlayCupStates.CountAsync(x => x.WorkspaceId == workspaceId, ct);
        _ = count.Should().Be(0);
    }

    /// <summary>
    /// Verifies strict validation of workspace Media VFS asset IDs and registered provider icon keys,
    /// rejecting arbitrary external URLs, cross-workspace assets, and unknown icon keys.
    /// </summary>
    [Theory]
    [Trait("Member", "DropTokensAsync")]
    [InlineData("https://evil.example/a.png")]
    [InlineData("http://evil.example/a.png")]
    [InlineData("data:image/svg+xml,<svg/>")]
    [InlineData("javascript:alert(1)")]
    [InlineData("//cdn.example/x.png")]
    [InlineData("unknown:provider:key")]
    public async Task DropTokensAsync_RejectsExternalUrlsAndUnknownProviderKeys(string candidateKey)
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        using OverlayCupService cupService = new(factory, new OverlayCupIconRegistry());

        CupDropResult result = await cupService.DropTokensAsync(
            new CupDropRequest(
                WorkspaceId: workspaceId,
                CupSlugOrId: "bits",
                Tokens: [new CupTokenVisual(ProviderIconKey: candidateKey)]),
            ct);

        _ = result.Accepted.Should().BeFalse();
        _ = result.RejectionReason.Should().NotBeNullOrWhiteSpace();
    }

    /// <summary>
    /// Verifies that Media VFS <c>AssetId</c> tokens succeed only when owned by the target workspace
    /// and cached provider keys succeed only after registration in <see cref="IOverlayCupIconRegistry"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "DropTokensAsync")]
    public async Task DropTokensAsync_AcceptsSameWorkspaceMediaAssetAndCachedProviderKeyOnly()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid wsA) = await factory.SeedWorkspaceAsync(ct);
        (_, Guid wsB) = await factory.SeedWorkspaceAsync(ct);

        Guid assetInWsA = Guid.CreateVersion7();
        Guid assetInWsB = Guid.CreateVersion7();
        await using (StreamActionsDbContext db = factory.CreateDbContext())
        {
            _ = db.WorkspaceMediaAssets.Add(new WorkspaceMediaAsset
            {
                Id = assetInWsA,
                WorkspaceId = wsA,
                VfsPath = "tokens/coin.png",
                DisplayName = "Custom Coin",
                MimeType = "image/png",
                SizeBytes = 1024,
                Sha256 = new string('a', 64),
                CreatedAtUtc = DateTimeOffset.UtcNow,
            });
            _ = db.WorkspaceMediaAssets.Add(new WorkspaceMediaAsset
            {
                Id = assetInWsB,
                WorkspaceId = wsB,
                VfsPath = "tokens/other.png",
                DisplayName = "Other Coin",
                MimeType = "image/png",
                SizeBytes = 1024,
                Sha256 = new string('b', 64),
                CreatedAtUtc = DateTimeOffset.UtcNow,
            });
            _ = await db.SaveChangesAsync(ct);
        }

        OverlayCupIconRegistry iconRegistry = new();
        iconRegistry.RegisterProviderIcon("twitch:cheer:100:dark", new Uri("https://static-cdn.jtvnw.net/bits/dark/static/purple/4.png"));

        using OverlayCupService cupService = new(factory, iconRegistry);

        // Cross-workspace MediaAssetId is rejected.
        CupDropResult crossWorkspace = await cupService.DropTokensAsync(
            new CupDropRequest(wsA, "bits", [new CupTokenVisual(MediaAssetId: assetInWsB)]),
            ct);
        _ = crossWorkspace.Accepted.Should().BeFalse();

        // Same-workspace MediaAssetId and cached provider icon key succeed.
        CupDropResult valid = await cupService.DropTokensAsync(
            new CupDropRequest(
                wsA,
                "bits",
                [
                    new CupTokenVisual(MediaAssetId: assetInWsA),
                    new CupTokenVisual(ProviderIconKey: "twitch:cheer:100:dark"),
                ]),
            ct);

        _ = valid.Accepted.Should().BeTrue();
        _ = valid.DroppedCount.Should().Be(2);
        _ = valid.DroppedTokens![0].ResolvedImageUrl.Should().Contain(assetInWsA.ToString("D"));
        _ = valid.DroppedTokens[1].ResolvedImageUrl.Should().Be("https://static-cdn.jtvnw.net/bits/dark/static/purple/4.png");
    }

    #endregion DropTokensAsync
}
