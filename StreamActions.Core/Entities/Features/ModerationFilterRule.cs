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
/// Represents a workspace-scoped automated chat moderation filter rule.
/// </summary>
public sealed class ModerationFilterRule
{
    /// <summary>
    /// Gets or sets the unique filter rule identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the parent <see cref="Workspace"/> identifier.
    /// </summary>
    public Guid WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets the operator-assigned rule name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the moderation filter category this rule belongs to.
    /// </summary>
    public ModerationFilterCategory Category { get; set; }

    /// <summary>
    /// Gets or sets the matching mechanism used by this rule.
    /// </summary>
    public ModerationFilterRuleType RuleType { get; set; }

    /// <summary>
    /// Gets or sets the phrase, regex, or link pattern evaluated by this rule.
    /// </summary>
    public string Pattern { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether this rule is enabled.
    /// </summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the evaluation priority where lower values are evaluated first.
    /// </summary>
    public int Priority { get; set; }

    /// <summary>
    /// Gets or sets an optional game/category pattern that must match the active stream game for this rule to apply.
    /// </summary>
    public string? RequiredGamePattern { get; set; }

    /// <summary>
    /// Gets or sets an optional stream title pattern that must match the active stream title for this rule to apply.
    /// </summary>
    public string? RequiredTitlePattern { get; set; }

    /// <summary>
    /// Gets or sets an optional game/category pattern that exempts matching streams from this rule.
    /// </summary>
    public string? ExemptGamePattern { get; set; }

    /// <summary>
    /// Gets or sets an optional stream title pattern that exempts matching streams from this rule.
    /// </summary>
    public string? ExemptTitlePattern { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this rule applies only to first-time chatters.
    /// </summary>
    public bool ApplyOnlyToFirstTimeChatters { get; set; }

    /// <summary>
    /// Gets or sets an optional minimum account age in days required to bypass this rule.
    /// </summary>
    public int? MinAccountAgeDays { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this rule applies only to users flagged as suspicious by the platform.
    /// </summary>
    public bool ApplyToSuspiciousUsersOnly { get; set; }

    /// <summary>
    /// Gets or sets an optional serialized JSON <see cref="ModerationPunishmentPolicy"/> overriding the category default.
    /// </summary>
    public string? PunishmentPolicyOverrideJson { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when this rule was created.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when this rule was last updated.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
