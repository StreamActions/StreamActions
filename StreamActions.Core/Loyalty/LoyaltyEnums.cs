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

namespace StreamActions.Core.Loyalty;

/// <summary>
/// Specifies the execution behavior of a loyalty store item when redeemed.
/// </summary>
public enum LoyaltyStoreItemType
{
    /// <summary>
    /// Executes the item's serialized custom template or action routine.
    /// </summary>
    CustomRoutine = 0,

    /// <summary>
    /// Executes an Action Block task referenced by <c>ActionTaskId</c>.
    /// </summary>
    ActionBlockTask = 1,

    /// <summary>
    /// Triggers a soundboard and/or overlay alert using <c>SoundAssetKey</c> and <c>AlertTemplateText</c>.
    /// </summary>
    SoundboardAlert = 2,

    /// <summary>
    /// Extends an active countdown timer identified by <c>CountdownTimerSlug</c>.
    /// </summary>
    CountdownTimerIncrease = 3,

    /// <summary>
    /// Speaks a viewer-supplied or templated text-to-speech message via overlay alert dispatch.
    /// </summary>
    TtsMessage = 4,

    /// <summary>
    /// Triggers a visual/audio media alert on stream overlays.
    /// </summary>
    MediaAlert = 5,
}

/// <summary>
/// Specifies the detailed outcome of attempting to redeem a loyalty store item.
/// </summary>
public enum LoyaltyRedemptionOutcome
{
    /// <summary>
    /// The redemption succeeded and was immediately fulfilled.
    /// </summary>
    Fulfilled = 0,

    /// <summary>
    /// Viewer input was held for moderator review while keeping points reserved in <see cref="LoyaltyRedemptionStatus.Pending"/> state.
    /// </summary>
    PendingModeration = 1,

    /// <summary>
    /// No store item matching the requested slug exists in the workspace.
    /// </summary>
    ItemNotFound = 2,

    /// <summary>
    /// The matching store item exists but is currently disabled.
    /// </summary>
    ItemDisabled = 3,

    /// <summary>
    /// The item requires the stream to be live and the stream is currently offline.
    /// </summary>
    StreamOffline = 4,

    /// <summary>
    /// The item has reached its configured maximum redemptions for the current stream session.
    /// </summary>
    OutOfStock = 5,

    /// <summary>
    /// The item's global cooldown is currently active.
    /// </summary>
    GlobalCooldownActive = 6,

    /// <summary>
    /// The redeeming viewer's per-user cooldown for the item is currently active.
    /// </summary>
    UserCooldownActive = 7,

    /// <summary>
    /// The viewer does not have enough loyalty points to cover the item's cost.
    /// </summary>
    InsufficientPoints = 8,

    /// <summary>
    /// The countdown timer handler rejected or failed to extend the configured timer; spent points were refunded.
    /// </summary>
    CountdownTimerRejected = 9,

    /// <summary>
    /// Template routine evaluation was canceled (for example via <c>{cancel}</c>) or incomplete; spent points were refunded.
    /// </summary>
    TemplateCanceled = 10,

    /// <summary>
    /// Action Block task execution failed or was unavailable; spent points were refunded.
    /// </summary>
    ActionFlowFailed = 11,

    /// <summary>
    /// Viewer input was blocked by moderation and no moderation hold queue was available; spent points were refunded.
    /// </summary>
    ModerationBlocked = 12,

    /// <summary>
    /// An unexpected exception occurred during execution; spent points were refunded.
    /// </summary>
    ExecutionFailed = 13,
}

/// <summary>
/// Specifies the moderation and fulfillment lifecycle status of a loyalty store redemption.
/// </summary>
public enum LoyaltyRedemptionStatus
{
    /// <summary>
    /// The redemption is queued or awaiting fulfillment.
    /// </summary>
    Pending = 0,

    /// <summary>
    /// The redemption has been fulfilled.
    /// </summary>
    Fulfilled = 1,

    /// <summary>
    /// The redemption was cancelled without refunding points.
    /// </summary>
    Cancelled = 2,

    /// <summary>
    /// The redemption was cancelled and the spent points were refunded to the viewer.
    /// </summary>
    Refunded = 3,
}

/// <summary>
/// Specifies how inactivity point decay is calculated for inactive viewers.
/// </summary>
public enum LoyaltyDecayMode
{
    /// <summary>
    /// Deducts a percentage of each inactive viewer's current points balance down to the configured floor.
    /// </summary>
    Percentage = 0,

    /// <summary>
    /// Deducts a flat number of points from each inactive viewer's balance down to the configured floor.
    /// </summary>
    Flat = 1,
}

/// <summary>
/// Represents a viewer's subscription tier on a streaming platform.
/// </summary>
public enum SubscriptionTier
{
    /// <summary>
    /// Viewer is not currently subscribed.
    /// </summary>
    None = 0,

    /// <summary>
    /// Tier 1 subscription.
    /// </summary>
    Tier1 = 1,

    /// <summary>
    /// Tier 2 subscription.
    /// </summary>
    Tier2 = 2,

    /// <summary>
    /// Tier 3 subscription.
    /// </summary>
    Tier3 = 3,
}

