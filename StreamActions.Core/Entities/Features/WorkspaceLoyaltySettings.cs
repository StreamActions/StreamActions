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

using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Loyalty;

namespace StreamActions.Core.Entities.Features;

/// <summary>
/// Represents per-<see cref="Workspace"/> configuration for loyalty currency payouts, decay, XP leveling, and rank tiers.
/// </summary>
public sealed class WorkspaceLoyaltySettings
{
    /// <summary>
    /// Gets or sets the unique loyalty settings record identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the parent <see cref="Workspace"/> identifier.
    /// </summary>
    public Guid WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether loyalty currency and XP features are enabled for the workspace.
    /// </summary>
    public bool IsLoyaltyEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the singular display name for the loyalty currency.
    /// </summary>
    public string CurrencySingularName { get; set; } = "point";

    /// <summary>
    /// Gets or sets the plural display name for the loyalty currency.
    /// </summary>
    public string CurrencyPluralName { get; set; } = "points";

    /// <summary>
    /// Gets or sets the payout interval in seconds while a stream is live.
    /// </summary>
    public int OnlineTickIntervalSeconds { get; set; } = 300;

    /// <summary>
    /// Gets or sets the payout interval in seconds while a stream is offline; <c>0</c> disables offline payouts.
    /// </summary>
    public int OfflineTickIntervalSeconds { get; set; }

    /// <summary>
    /// Gets or sets the base loyalty points awarded per online watch tick.
    /// </summary>
    public long OnlineBasePayoutPoints { get; set; } = 10;

    /// <summary>
    /// Gets or sets the base loyalty points awarded per offline watch tick.
    /// </summary>
    public long OfflineBasePayoutPoints { get; set; }

    /// <summary>
    /// Gets or sets the points payout multiplier applied to Tier 1 subscribers.
    /// </summary>
    public decimal Tier1Multiplier { get; set; } = 1.5m;

    /// <summary>
    /// Gets or sets the points payout multiplier applied to Tier 2 subscribers.
    /// </summary>
    public decimal Tier2Multiplier { get; set; } = 2.0m;

    /// <summary>
    /// Gets or sets the points payout multiplier applied to Tier 3 subscribers.
    /// </summary>
    public decimal Tier3Multiplier { get; set; } = 3.0m;

    /// <summary>
    /// Gets or sets the base points awarded for a new subscription.
    /// </summary>
    public long SubBaseAwardPoints { get; set; } = 100;

    /// <summary>
    /// Gets or sets the base points awarded for a resubscription.
    /// </summary>
    public long ResubBaseAwardPoints { get; set; } = 100;

    /// <summary>
    /// Gets or sets the points awarded to a gift subscription giver per gifted subscription.
    /// </summary>
    public long GiftSubGiverPointsPerSub { get; set; } = 100;

    /// <summary>
    /// Gets or sets a value indicating whether gift subscription recipients receive bonus points.
    /// </summary>
    public bool AwardGiftSubRecipientBonus { get; set; }

    /// <summary>
    /// Gets or sets the bonus points awarded to gift subscription recipients when <see cref="AwardGiftSubRecipientBonus"/> is enabled.
    /// </summary>
    public long GiftSubRecipientBonusPoints { get; set; } = 50;

    /// <summary>
    /// Gets or sets a value indicating whether inactivity points decay is enabled.
    /// </summary>
    public bool InactivityDecayEnabled { get; set; }

    /// <summary>
    /// Gets or sets the number of inactive days required before points decay applies.
    /// </summary>
    public int InactivityDecayDays { get; set; } = 30;

    /// <summary>
    /// Gets or sets the calculation mode for inactivity points decay.
    /// </summary>
    public LoyaltyDecayMode InactivityDecayMode { get; set; } = LoyaltyDecayMode.Percentage;

    /// <summary>
    /// Gets or sets the decay percentage or flat deduction amount depending on <see cref="InactivityDecayMode"/>.
    /// </summary>
    public decimal InactivityDecayValue { get; set; } = 10m;

    /// <summary>
    /// Gets or sets the minimum points balance floor preserved by inactivity decay.
    /// </summary>
    public long InactivityDecayFloorPoints { get; set; }

    /// <summary>
    /// Gets or sets the interval in hours between inactivity decay sweeps.
    /// </summary>
    public int InactivityDecayIntervalHours { get; set; } = 24;

    /// <summary>
    /// Gets or sets a value indicating whether chat XP accrual and leveling are enabled.
    /// </summary>
    public bool IsXpEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the XP awarded per eligible chat message outside the cooldown window.
    /// </summary>
    public long XpPerChatMessage { get; set; } = 10;

    /// <summary>
    /// Gets or sets the per-viewer chat XP cooldown window in seconds.
    /// </summary>
    public int XpChatCooldownSeconds { get; set; } = 60;

    /// <summary>
    /// Gets or sets the base XP requirement used in the level curve <c>BaseXp * Math.Pow(level, GrowthFactor)</c>.
    /// </summary>
    public double XpBaseRequirement { get; set; } = 100.0;

    /// <summary>
    /// Gets or sets the growth exponent used in the level curve <c>BaseXp * Math.Pow(level, GrowthFactor)</c>.
    /// </summary>
    public double XpGrowthFactor { get; set; } = 1.5;

    /// <summary>
    /// Gets or sets a value indicating whether level-up announcements should be posted to chat.
    /// </summary>
    public bool AnnounceLevelUpInChat { get; set; }

    /// <summary>
    /// Gets or sets the serialized JSON array of configured <see cref="LoyaltyRankTier"/> definitions.
    /// </summary>
    public string RankTiersJson { get; set; } = "[]";

    /// <summary>
    /// Gets or sets the cooldown window in hours enforced between viewer identity link/unlink operations.
    /// </summary>
    public int ViewerIdentityLinkCooldownHours { get; set; } = 24;

    /// <summary>
    /// Gets or sets a value indicating whether viewer-to-viewer loyalty point transfers are enabled in this workspace.
    /// </summary>
    public bool AllowPointTransfers { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether viewer-to-viewer loyalty point transfers are permitted from the public viewer portal.
    /// </summary>
    public bool AllowPortalPointTransfers { get; set; } = true;

    /// <summary>
    /// Gets or sets the minimum number of loyalty points allowed per transfer.
    /// </summary>
    public long MinPointTransferAmount { get; set; } = 1;

    /// <summary>
    /// Gets or sets the maximum number of loyalty points allowed per transfer; <c>0</c> indicates unlimited.
    /// </summary>
    public long MaxPointTransferAmount { get; set; }

    /// <summary>
    /// Gets or sets the per-sender cooldown in seconds between successful loyalty point transfers; <c>0</c> disables transfer cooldowns.
    /// </summary>
    public int PointTransferCooldownSeconds { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the settings were last updated.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
