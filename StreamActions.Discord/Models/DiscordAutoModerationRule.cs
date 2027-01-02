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

using StreamActions.Common.Attributes;
using System.Text.Json.Serialization;

namespace StreamActions.Discord.Models;

/// <summary>
/// Represents a Discord guild Auto Moderation rule configuration.
/// </summary>
[DocParser("Discord Auto Moderation Resource", 282, "https://docs.discord.com/developers/resources/auto-moderation", "discord/DiscordParser")]
public sealed record DiscordAutoModerationRule
{
    #region Public Enums

    /// <summary>
    /// Identifies the event context in which an Auto Moderation rule is evaluated.
    /// </summary>
    public enum DiscordAutoModerationEventTypes
    {
        /// <summary>
        /// Evaluated when a member sends or edits a message in the guild.
        /// </summary>
        MessageSend = 1,

        /// <summary>
        /// Evaluated when a member edits their profile.
        /// </summary>
        MemberUpdate = 2
    }

    /// <summary>
    /// Identifies the content type checked by an Auto Moderation rule.
    /// </summary>
    public enum DiscordAutoModerationTriggerTypes
    {
        /// <summary>
        /// Checks if content contains words from a user-defined list of keywords.
        /// </summary>
        Keyword = 1,

        /// <summary>
        /// Checks if content represents generic spam.
        /// </summary>
        Spam = 3,

        /// <summary>
        /// Checks if content contains words from internal pre-defined wordsets.
        /// </summary>
        KeywordPreset = 4,

        /// <summary>
        /// Checks if content contains more unique mentions than allowed.
        /// </summary>
        MentionSpam = 5,

        /// <summary>
        /// Checks if member profile contains words from a user-defined list of keywords.
        /// </summary>
        MemberProfile = 6
    }

    #endregion Public Enums

    #region Public Properties

    /// <summary>
    /// Gets the actions executed when the rule is triggered.
    /// </summary>
    [JsonPropertyName("actions")]
    public IReadOnlyList<DiscordAutoModerationAction>? Actions { get; init; }

    /// <summary>
    /// Gets the user snowflake ID of the user who first created this rule.
    /// </summary>
    [JsonPropertyName("creator_id")]
    public string? CreatorId { get; init; }

    /// <summary>
    /// Gets a value indicating whether the rule is enabled.
    /// </summary>
    [JsonPropertyName("enabled")]
    public bool? Enabled { get; init; }

    /// <summary>
    /// Gets the <see cref="DiscordAutoModerationEventTypes"/> value for this rule.
    /// </summary>
    [JsonPropertyName("event_type")]
    public DiscordAutoModerationEventTypes? EventType { get; init; }

    /// <summary>
    /// Gets the channel IDs exempt from triggering this rule.
    /// </summary>
    [JsonPropertyName("exempt_channels")]
    public IReadOnlyList<string>? ExemptChannels { get; init; }

    /// <summary>
    /// Gets the role IDs exempt from triggering this rule.
    /// </summary>
    [JsonPropertyName("exempt_roles")]
    public IReadOnlyList<string>? ExemptRoles { get; init; }

    /// <summary>
    /// Gets the guild snowflake ID this rule belongs to.
    /// </summary>
    [JsonPropertyName("guild_id")]
    public string? GuildId { get; init; }

    /// <summary>
    /// Gets the rule snowflake ID.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>
    /// Gets the rule name.
    /// </summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    /// <summary>
    /// Gets the trigger metadata for this rule.
    /// </summary>
    [JsonPropertyName("trigger_metadata")]
    public DiscordAutoModerationTriggerMetadata? TriggerMetadata { get; init; }

    /// <summary>
    /// Gets the <see cref="DiscordAutoModerationTriggerTypes"/> value for this rule.
    /// </summary>
    [JsonPropertyName("trigger_type")]
    public DiscordAutoModerationTriggerTypes? TriggerType { get; init; }

    #endregion Public Properties
}
