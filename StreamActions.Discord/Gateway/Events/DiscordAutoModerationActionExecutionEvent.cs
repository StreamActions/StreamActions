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

using StreamActions.Discord.Models;
using System.Text.Json.Serialization;

namespace StreamActions.Discord.Gateway.Events;

/// <summary>
/// Represents the Gateway <c>AUTO_MODERATION_ACTION_EXECUTION</c> dispatch event payload.
/// </summary>
public sealed record DiscordAutoModerationActionExecutionEvent
{
    #region Public Properties

    /// <summary>
    /// Gets the action executed by Auto Moderation.
    /// </summary>
    [JsonPropertyName("action")]
    public DiscordAutoModerationAction? Action { get; init; }

    /// <summary>
    /// Gets the message ID of any system alert message posted as a result of this execution.
    /// </summary>
    [JsonPropertyName("alert_system_message_id")]
    public string? AlertSystemMessageId { get; init; }

    /// <summary>
    /// Gets the channel snowflake ID where the user content was posted.
    /// </summary>
    [JsonPropertyName("channel_id")]
    public string? ChannelId { get; init; }

    /// <summary>
    /// Gets the user-generated text content that matched the rule.
    /// </summary>
    [JsonPropertyName("content")]
    public string? Content { get; init; }

    /// <summary>
    /// Gets the guild snowflake ID where the action was executed.
    /// </summary>
    [JsonPropertyName("guild_id")]
    public string? GuildId { get; init; }

    /// <summary>
    /// Gets the word or phrase configured in the rule that triggered execution.
    /// </summary>
    [JsonPropertyName("matched_keyword")]
    public string? MatchedKeyword { get; init; }

    /// <summary>
    /// Gets the substring in <see cref="Content"/> that matched the rule.
    /// </summary>
    [JsonPropertyName("matched_content")]
    public string? MatchedContent { get; init; }

    /// <summary>
    /// Gets the message snowflake ID, if the message was not blocked from posting.
    /// </summary>
    [JsonPropertyName("message_id")]
    public string? MessageId { get; init; }

    /// <summary>
    /// Gets the ID of the Auto Moderation rule that was triggered.
    /// </summary>
    [JsonPropertyName("rule_id")]
    public string? RuleId { get; init; }

    /// <summary>
    /// Gets the trigger type of the rule that was executed.
    /// </summary>
    [JsonPropertyName("rule_trigger_type")]
    public DiscordAutoModerationRule.DiscordAutoModerationTriggerTypes? RuleTriggerType { get; init; }

    /// <summary>
    /// Gets the user snowflake ID of the user who generated the content.
    /// </summary>
    [JsonPropertyName("user_id")]
    public string? UserId { get; init; }

    #endregion Public Properties
}
