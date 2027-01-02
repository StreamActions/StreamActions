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

using System.Text.Json.Serialization;

namespace StreamActions.Discord.Models;

/// <summary>
/// Represents trigger filter criteria for a <see cref="DiscordAutoModerationRule"/>.
/// </summary>
public sealed record DiscordAutoModerationTriggerMetadata
{
    #region Public Properties

    /// <summary>
    /// Gets substrings that should be exempt from triggering the preset or keyword rule.
    /// </summary>
    [JsonPropertyName("allow_list")]
    public IReadOnlyList<string>? AllowList { get; init; }

    /// <summary>
    /// Gets words configured to trigger the rule.
    /// </summary>
    [JsonPropertyName("keyword_filter")]
    public IReadOnlyList<string>? KeywordFilter { get; init; }

    /// <summary>
    /// Gets a value indicating whether to automatically detect mention raids.
    /// </summary>
    [JsonPropertyName("mention_raid_protection_enabled")]
    public bool? MentionRaidProtectionEnabled { get; init; }

    /// <summary>
    /// Gets the total number of unique role and user mentions allowed per message.
    /// </summary>
    [JsonPropertyName("mention_total_limit")]
    public int? MentionTotalLimit { get; init; }

    /// <summary>
    /// Gets the built-in Discord keyword preset identifiers enabled on the rule.
    /// </summary>
    [JsonPropertyName("presets")]
    public IReadOnlyList<int>? Presets { get; init; }

    /// <summary>
    /// Gets regular expression patterns matched against content.
    /// </summary>
    [JsonPropertyName("regex_patterns")]
    public IReadOnlyList<string>? RegexPatterns { get; init; }

    #endregion Public Properties
}
