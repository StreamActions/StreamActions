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
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Moderation;
using Xunit;

namespace StreamActions.Core.Tests.Moderation;

/// <summary>
/// Unit tests for <see cref="PermitService"/> and <see cref="InMemoryModerationStore"/> permit operations.
/// </summary>
public sealed class PermitServiceTests
{
    #region GrantAndConsume

    [Fact]
    [Trait("Member", "GrantPermitAsync")]
    public async Task GrantAndConsumeMultiUsePermitDecrementsUsesAndExhaustsAfterFinalUse()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 1, 14, 0, 0, TimeSpan.Zero));
        InMemoryModerationStore store = new(timeProvider);
        PermitService service = new(store, timeProvider);
        Guid workspaceId = Guid.NewGuid();

        ModerationPermit granted = await service.GrantPermitAsync(
            workspaceId,
            " Twitch ",
            " USER_123 ",
            "ViewerOne",
            ModerationFilterCategory.Links,
            TimeSpan.FromMinutes(5),
            uses: 2,
            grantedByUserId: "mod-1",
            ct);

        _ = granted.PlatformId.Should().Be("twitch");
        _ = granted.PlatformUserId.Should().Be("user_123");
        _ = granted.RemainingUses.Should().Be(2);
        _ = granted.ExpiresAtUtc.Should().Be(timeProvider.GetUtcNow().AddMinutes(5));

        bool firstUse = await service.TryConsumePermitAsync(workspaceId, "twitch", "USER_123", ModerationFilterCategory.Links, ct);
        IReadOnlyList<ModerationPermit> afterFirst = await service.GetActivePermitsAsync(workspaceId, "TWITCH", "user_123", ct);
        bool secondUse = await service.TryConsumePermitAsync(workspaceId, "TWITCH", " user_123 ", ModerationFilterCategory.Links, ct);
        bool thirdUse = await service.TryConsumePermitAsync(workspaceId, "twitch", "user_123", ModerationFilterCategory.Links, ct);
        IReadOnlyList<ModerationPermit> afterExhaustion = await service.GetActivePermitsAsync(workspaceId, cancellationToken: ct);

        _ = firstUse.Should().BeTrue();
        _ = afterFirst.Should().ContainSingle(static p => p.RemainingUses == 1);
        _ = secondUse.Should().BeTrue();
        _ = thirdUse.Should().BeFalse();
        _ = afterExhaustion.Should().BeEmpty();
    }

    [Fact]
    [Trait("Member", "TryConsumePermitAsync")]
    public async Task TryConsumePermitAsyncExpiredPermitReturnsFalseAndCannotBeConsumed()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 1, 14, 0, 0, TimeSpan.Zero));
        InMemoryModerationStore store = new(timeProvider);
        PermitService service = new(store, timeProvider);
        Guid workspaceId = Guid.NewGuid();

        _ = await service.GrantPermitAsync(
            workspaceId,
            "twitch",
            "user-9",
            null,
            ModerationFilterCategory.Links,
            TimeSpan.FromSeconds(60),
            uses: 1,
            cancellationToken: ct);

        timeProvider.Advance(TimeSpan.FromSeconds(60));

        bool consumed = await service.TryConsumePermitAsync(workspaceId, "twitch", "user-9", ModerationFilterCategory.Links, ct);
        IReadOnlyList<ModerationPermit> active = await service.GetActivePermitsAsync(workspaceId, cancellationToken: ct);

        _ = consumed.Should().BeFalse();
        _ = active.Should().BeEmpty();
    }

    [Fact]
    [Trait("Member", "TryConsumePermitAsync")]
    public async Task TryConsumePermitAsyncDifferentCategoryDoesNotConsumePermit()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 1, 14, 0, 0, TimeSpan.Zero));
        InMemoryModerationStore store = new(timeProvider);
        PermitService service = new(store, timeProvider);
        Guid workspaceId = Guid.NewGuid();

        _ = await service.GrantPermitAsync(
            workspaceId,
            "twitch",
            "user-7",
            null,
            ModerationFilterCategory.Links,
            TimeSpan.FromMinutes(2),
            uses: 1,
            cancellationToken: ct);

        bool wrongCategory = await service.TryConsumePermitAsync(workspaceId, "twitch", "user-7", ModerationFilterCategory.BannedPhrases, ct);
        bool matchingCategory = await service.TryConsumePermitAsync(workspaceId, "twitch", "user-7", ModerationFilterCategory.Links, ct);

        _ = wrongCategory.Should().BeFalse();
        _ = matchingCategory.Should().BeTrue();
    }

    [Fact]
    [Trait("Member", "RevokePermitAsync")]
    public async Task RevokePermitAsyncActivePermitRemovesPermitAndPreventsConsumption()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 1, 14, 0, 0, TimeSpan.Zero));
        InMemoryModerationStore store = new(timeProvider);
        PermitService service = new(store, timeProvider);
        Guid workspaceId = Guid.NewGuid();

        ModerationPermit granted = await service.GrantPermitAsync(
            workspaceId,
            "twitch",
            "user-12",
            "viewer12",
            ModerationFilterCategory.Links,
            TimeSpan.FromMinutes(10),
            uses: 3,
            cancellationToken: ct);

        bool revoked = await service.RevokePermitAsync(workspaceId, granted.Id, ct);
        bool revokedAgain = await service.RevokePermitAsync(workspaceId, granted.Id, ct);
        bool consumed = await service.TryConsumePermitAsync(workspaceId, "twitch", "user-12", ModerationFilterCategory.Links, ct);

        _ = revoked.Should().BeTrue();
        _ = revokedAgain.Should().BeFalse();
        _ = consumed.Should().BeFalse();
    }

    [Fact]
    [Trait("Member", "GrantPermitAsync")]
    public async Task GrantPermitAsyncInvalidArgumentsThrowsAppropriateExceptions()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        PermitService service = new(new InMemoryModerationStore());
        Guid workspaceId = Guid.NewGuid();

        Func<Task> invalidDuration = async () => _ = await service.GrantPermitAsync(
            workspaceId,
            "twitch",
            "user-1",
            null,
            ModerationFilterCategory.Links,
            TimeSpan.Zero,
            uses: 1,
            cancellationToken: ct).ConfigureAwait(false);

        Func<Task> invalidUses = async () => _ = await service.GrantPermitAsync(
            workspaceId,
            "twitch",
            "user-1",
            null,
            ModerationFilterCategory.Links,
            TimeSpan.FromMinutes(1),
            uses: 0,
            cancellationToken: ct).ConfigureAwait(false);

        Func<Task> blankUser = async () => _ = await service.GrantPermitAsync(
            workspaceId,
            "twitch",
            "   ",
            null,
            ModerationFilterCategory.Links,
            TimeSpan.FromMinutes(1),
            uses: 1,
            cancellationToken: ct).ConfigureAwait(false);

        _ = await invalidDuration.Should().ThrowAsync<ArgumentOutOfRangeException>();
        _ = await invalidUses.Should().ThrowAsync<ArgumentOutOfRangeException>();
        _ = await blankUser.Should().ThrowAsync<ArgumentException>();
    }

    #endregion
}
