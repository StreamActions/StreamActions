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
using StreamActions.Core.Overlays;
using Xunit;

namespace StreamActions.Core.Tests.Moderation;

/// <summary>
/// Unit tests for <see cref="InMemoryAnnouncementQueueService"/>.
/// </summary>
public sealed class InMemoryAnnouncementQueueServiceTests
{
    #region HoldReasons

    [Fact]
    [Trait("Member", "GetActiveHoldReasonsAsync")]
    public async Task HoldReasonsComposableAllAndFollowScopesClearFollowBurstShieldWithoutClearingManualOrRenderer()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        InMemoryAnnouncementQueueService service = new();
        Guid workspaceId = Guid.NewGuid();

        await service.SetHoldReasonAsync(workspaceId, QueuePauseReason.Manual, AnnouncementHoldScope.All, cancellationToken: ct);
        await service.SetHoldReasonAsync(workspaceId, QueuePauseReason.NoVisibleRenderer, AnnouncementHoldScope.All, cancellationToken: ct);
        await service.SetHoldReasonAsync(workspaceId, QueuePauseReason.BurstShield, AnnouncementHoldScope.FollowAlerts, "MyChannel", ct);

        QueuePauseReason combinedFollow = await service.GetActiveHoldReasonsAsync(
            workspaceId,
            AnnouncementHoldScope.FollowAlerts,
            "mychannel",
            ct);

        QueuePauseReason allScopeOnly = await service.GetActiveHoldReasonsAsync(
            workspaceId,
            AnnouncementHoldScope.All,
            cancellationToken: ct);

        _ = combinedFollow.Should().Be(
            QueuePauseReason.Manual
            | QueuePauseReason.NoVisibleRenderer
            | QueuePauseReason.BurstShield);
        _ = allScopeOnly.Should().Be(QueuePauseReason.Manual | QueuePauseReason.NoVisibleRenderer);

        await service.ClearHoldReasonAsync(workspaceId, QueuePauseReason.BurstShield, AnnouncementHoldScope.FollowAlerts, "MYCHANNEL", ct);

        QueuePauseReason afterBurstCleared = await service.GetActiveHoldReasonsAsync(
            workspaceId,
            AnnouncementHoldScope.FollowAlerts,
            "mychannel",
            ct);

        _ = afterBurstCleared.Should().Be(QueuePauseReason.Manual | QueuePauseReason.NoVisibleRenderer);
    }

    [Fact]
    [Trait("Member", "ClearHoldReasonAsync")]
    public async Task HoldReasonsWorkspacesAndChannelsAreIsolatedAndClearingAllFlagsReturnsNone()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        InMemoryAnnouncementQueueService service = new();
        Guid workspaceA = Guid.NewGuid();
        Guid workspaceB = Guid.NewGuid();

        await service.SetHoldReasonAsync(workspaceA, QueuePauseReason.BurstShield, AnnouncementHoldScope.FollowAlerts, "channelA", ct);
        await service.SetHoldReasonAsync(workspaceA, QueuePauseReason.SceneRule, AnnouncementHoldScope.FollowAlerts, "channelB", ct);

        QueuePauseReason holdA = await service.GetActiveHoldReasonsAsync(workspaceA, AnnouncementHoldScope.FollowAlerts, "channelA", ct);
        QueuePauseReason holdB = await service.GetActiveHoldReasonsAsync(workspaceA, AnnouncementHoldScope.FollowAlerts, "channelB", ct);
        QueuePauseReason otherWorkspace = await service.GetActiveHoldReasonsAsync(workspaceB, AnnouncementHoldScope.FollowAlerts, "channelA", ct);

        _ = holdA.Should().Be(QueuePauseReason.BurstShield);
        _ = holdB.Should().Be(QueuePauseReason.SceneRule);
        _ = otherWorkspace.Should().Be(QueuePauseReason.None);

        await service.ClearHoldReasonAsync(workspaceA, QueuePauseReason.BurstShield, AnnouncementHoldScope.FollowAlerts, "channelA", ct);
        QueuePauseReason clearedA = await service.GetActiveHoldReasonsAsync(workspaceA, AnnouncementHoldScope.FollowAlerts, "channelA", ct);

        _ = clearedA.Should().Be(QueuePauseReason.None);
    }

    #endregion
}
