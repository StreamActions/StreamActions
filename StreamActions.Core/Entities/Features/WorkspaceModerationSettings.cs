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
using StreamActions.Core.Moderation;

namespace StreamActions.Core.Entities.Features;

/// <summary>
/// Stores automated chat moderation, lockdown, and follow/account burst-shield settings for a <see cref="Workspace"/>.
/// </summary>
public sealed class WorkspaceModerationSettings
{
    /// <summary>
    /// Gets or sets the parent <see cref="Workspace"/> identifier (primary key).
    /// </summary>
    public Guid WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether automated chat moderation is enabled for the workspace.
    /// </summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether manual unbans or untimeouts received from the platform reset the user's accumulated moderation strikes.
    /// </summary>
    public bool ClearStrikesOnManualUnbanOrUntimeout { get; set; } = true;

    /// <summary>
    /// Gets or sets the default warning delivery mode used when a policy or step does not specify an override.
    /// </summary>
    public WarningDeliveryMode DefaultWarningDeliveryMode { get; set; } = WarningDeliveryMode.PlatformNativeWarningWithChatFallback;

    /// <summary>
    /// Gets or sets a value indicating whether link filtering is enabled.
    /// </summary>
    public bool LinkFilterEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the link detection mode applied when <see cref="LinkFilterEnabled"/> is <see langword="true"/>.
    /// </summary>
    public LinkFilterMode LinkFilterMode { get; set; } = LinkFilterMode.Strict;

    /// <summary>
    /// Gets or sets the serialized JSON array of allowed domain patterns exempt from the link filter.
    /// </summary>
    public string AllowedDomainsJson { get; set; } = "[]";

    /// <summary>
    /// Gets or sets a value indicating whether excessive uppercase filtering is enabled.
    /// </summary>
    public bool CapsFilterEnabled { get; set; }

    /// <summary>
    /// Gets or sets the minimum message letter count before the caps filter evaluates uppercase percentage.
    /// </summary>
    public int CapsMinLength { get; set; } = 10;

    /// <summary>
    /// Gets or sets the maximum allowed percentage of uppercase letters before triggering the caps filter.
    /// </summary>
    public int CapsMaxPercentage { get; set; } = 70;

    /// <summary>
    /// Gets or sets a value indicating whether excessive symbol filtering is enabled.
    /// </summary>
    public bool SymbolsFilterEnabled { get; set; }

    /// <summary>
    /// Gets or sets the minimum message length before the symbols filter evaluates symbol percentage.
    /// </summary>
    public int SymbolsMinLength { get; set; } = 10;

    /// <summary>
    /// Gets or sets the maximum allowed percentage of symbols before triggering the symbols filter.
    /// </summary>
    public int SymbolsMaxPercentage { get; set; } = 60;

    /// <summary>
    /// Gets or sets a value indicating whether alert payload screening also applies caps and symbols filters in addition to banned content filters.
    /// </summary>
    public bool ScreenAlertPayloadsForCapsAndSymbols { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether emergency chat lockdown mode is currently active.
    /// </summary>
    public bool LockdownActive { get; set; }

    /// <summary>
    /// Gets or sets the enforcement policy applied while emergency lockdown is active.
    /// </summary>
    public LockdownPolicy LockdownPolicy { get; set; } = LockdownPolicy.DeleteAllNonExempt;

    /// <summary>
    /// Gets or sets the timeout duration in seconds applied when <see cref="LockdownPolicy"/> is <see cref="Moderation.LockdownPolicy.TimeoutAllNonExempt"/>.
    /// </summary>
    public int LockdownTimeoutSeconds { get; set; } = 60;

    /// <summary>
    /// Gets or sets the UTC timestamp when the current lockdown was activated, if active.
    /// </summary>
    public DateTimeOffset? LockdownActivatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the current lockdown automatically expires, if configured.
    /// </summary>
    public DateTimeOffset? LockdownExpiresAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the optional reason recorded for the active or last lockdown.
    /// </summary>
    public string? LockdownReason { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether activating lockdown also enables platform shield mode when supported.
    /// </summary>
    public bool LockdownActivateShieldMode { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether automated raid and burst-shield protection is enabled.
    /// </summary>
    public bool BurstShieldEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the follow event count threshold within <see cref="BurstShieldFollowWindowSeconds"/> that triggers the follow burst shield.
    /// </summary>
    public int BurstShieldFollowThreshold { get; set; } = 15;

    /// <summary>
    /// Gets or sets the sliding window in seconds used to count incoming follow events for burst detection.
    /// </summary>
    public int BurstShieldFollowWindowSeconds { get; set; } = 10;

    /// <summary>
    /// Gets or sets the new-account chat message count threshold within <see cref="BurstShieldNewAccountChatWindowSeconds"/> that triggers chat burst protection.
    /// </summary>
    public int BurstShieldNewAccountChatThreshold { get; set; } = 10;

    /// <summary>
    /// Gets or sets the sliding window in seconds used to count new-account chat messages for burst detection.
    /// </summary>
    public int BurstShieldNewAccountChatWindowSeconds { get; set; } = 10;

    /// <summary>
    /// Gets or sets the maximum account age in days for a chatter to be classified as a new account by the burst shield.
    /// </summary>
    public int BurstShieldNewAccountMaxAgeDays { get; set; } = 7;

    /// <summary>
    /// Gets or sets the quiet period in seconds with no new burst triggers before burst shield automatically recovers.
    /// </summary>
    public int BurstShieldQuietRecoverySeconds { get; set; } = 60;

    /// <summary>
    /// Gets or sets a value indicating whether burst shield activates platform shield mode when triggered.
    /// </summary>
    public bool BurstShieldActivateShieldMode { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether burst shield activates workspace chat lockdown when triggered.
    /// </summary>
    public bool BurstShieldActivateLockdown { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether accounts participating in a detected burst are automatically punished.
    /// </summary>
    public bool BurstShieldAutoPunishAccounts { get; set; }

    /// <summary>
    /// Gets or sets the moderation action applied to accounts when <see cref="BurstShieldAutoPunishAccounts"/> is enabled.
    /// </summary>
    public ModerationActionType BurstShieldAutoPunishAction { get; set; } = ModerationActionType.Timeout;

    /// <summary>
    /// Gets or sets the timeout duration in seconds applied when <see cref="BurstShieldAutoPunishAction"/> is <see cref="ModerationActionType.Timeout"/>.
    /// </summary>
    public int BurstShieldAutoPunishTimeoutSeconds { get; set; } = 600;

    /// <summary>
    /// Gets or sets the serialized JSON map of <see cref="ModerationFilterCategory"/> keys to <see cref="ModerationPunishmentPolicy"/> configurations.
    /// </summary>
    public string CategoryPoliciesJson { get; set; } = "{}";

    /// <summary>
    /// Gets or sets the UTC timestamp when these settings were last updated.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
