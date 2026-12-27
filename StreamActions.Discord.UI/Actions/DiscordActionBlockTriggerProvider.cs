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

using StreamActions.Abstractions.Actions;

namespace StreamActions.Discord.UI.Actions;

/// <summary>
/// Built-in Discord guild Action Block trigger identifiers.
/// </summary>
public static class DiscordTriggerIds
{
    /// <summary>Fires when a Discord message is edited.</summary>
    public const string MessageEdited = "discord.message.edited";

    /// <summary>Fires when a Discord message is deleted.</summary>
    public const string MessageDeleted = "discord.message.deleted";

    /// <summary>Fires when Discord messages are bulk-deleted.</summary>
    public const string MessageBulkDeleted = "discord.message.bulk_deleted";

    /// <summary>Fires when a member joins a Discord guild.</summary>
    public const string MemberJoined = "discord.member.joined";

    /// <summary>Fires when a member leaves or is removed from a Discord guild.</summary>
    public const string MemberLeft = "discord.member.left";

    /// <summary>Fires when a guild member's assigned roles change.</summary>
    public const string MemberRoleChanged = "discord.member.role_changed";

    /// <summary>Fires when a reaction is added to a Discord message.</summary>
    public const string ReactionAdded = "discord.reaction.added";

    /// <summary>Fires when a reaction is removed from a Discord message.</summary>
    public const string ReactionRemoved = "discord.reaction.removed";

    /// <summary>Fires when a thread is created in a Discord guild.</summary>
    public const string ThreadCreated = "discord.thread.created";

    /// <summary>Fires when a guild member's voice state updates.</summary>
    public const string VoiceStateUpdated = "discord.voice.state_updated";

    /// <summary>Fires when Discord native Auto Moderation executes a rule action.</summary>
    public const string AutoModExecuted = "discord.automod.executed";
}

/// <summary>
/// Contributes all 11 Discord guild <see cref="ITriggerDescriptor"/> definitions to <see cref="IActionBlockCatalog"/>.
/// </summary>
public sealed class DiscordActionBlockTriggerProvider : IActionBlockTriggerProvider
{
    #region Private Classes

    /// <summary>
    /// Immutable Discord trigger descriptor implementation.
    /// </summary>
    /// <param name="TriggerId">The unique trigger identifier.</param>
    /// <param name="CategoryPath">The category hierarchy path.</param>
    /// <param name="DisplayName">The human-readable display name.</param>
    /// <param name="Description">The trigger description.</param>
    /// <param name="OutputParameters">The output parameters emitted by this trigger.</param>
    private sealed record DiscordTriggerDescriptor(
        string TriggerId,
        IReadOnlyList<string> CategoryPath,
        string DisplayName,
        string Description,
        IReadOnlyList<TaskParameterDefinition> OutputParameters) : ITriggerDescriptor
    {
        /// <inheritdoc/>
        public string PlatformId => "discord";
    }

    #endregion Private Classes

    #region Private Fields

    /// <summary>
    /// Cached list of all 11 Discord guild trigger descriptors.
    /// </summary>
    private static readonly IReadOnlyList<ITriggerDescriptor> _triggers =
    [
        new DiscordTriggerDescriptor(
            DiscordTriggerIds.MessageEdited,
            ["Discord", "Messages"],
            "On Discord Message Edited",
            "Fires when a message in the bound Discord guild is edited.",
            [
                new("guild_id", "Guild ID", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "guild_id"),
                new("channel_id", "Channel ID", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "channel_id"),
                new("message_id", "Message ID", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "message_id"),
                new("user_id", "Author User ID", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "user_id"),
                new("previous_content", "Previous Content", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "previous_content"),
                new("content", "New Content", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "content"),
            ]),
        new DiscordTriggerDescriptor(
            DiscordTriggerIds.MessageDeleted,
            ["Discord", "Messages"],
            "On Discord Message Deleted",
            "Fires when a single message in the bound Discord guild is deleted.",
            [
                new("guild_id", "Guild ID", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "guild_id"),
                new("channel_id", "Channel ID", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "channel_id"),
                new("message_id", "Message ID", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "message_id"),
                new("user_id", "Author User ID", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "user_id"),
                new("cached_content", "Cached Content", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "cached_content"),
            ]),
        new DiscordTriggerDescriptor(
            DiscordTriggerIds.MessageBulkDeleted,
            ["Discord", "Messages"],
            "On Discord Messages Bulk Deleted",
            "Fires when multiple messages are bulk-deleted in a Discord channel.",
            [
                new("guild_id", "Guild ID", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "guild_id"),
                new("channel_id", "Channel ID", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "channel_id"),
                new("deleted_count", "Deleted Count", ActionInputKind.Integer, PopulatedFromTriggerKey: "deleted_count"),
                new("message_ids", "Message IDs", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "message_ids"),
            ]),
        new DiscordTriggerDescriptor(
            DiscordTriggerIds.MemberJoined,
            ["Discord", "Members"],
            "On Discord Member Joined",
            "Fires when a user joins the bound Discord guild.",
            [
                new("guild_id", "Guild ID", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "guild_id"),
                new("user_id", "User ID", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "user_id"),
                new("username", "Username", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "username"),
            ]),
        new DiscordTriggerDescriptor(
            DiscordTriggerIds.MemberLeft,
            ["Discord", "Members"],
            "On Discord Member Left",
            "Fires when a member leaves or is removed from the bound Discord guild.",
            [
                new("guild_id", "Guild ID", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "guild_id"),
                new("user_id", "User ID", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "user_id"),
                new("username", "Username", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "username"),
            ]),
        new DiscordTriggerDescriptor(
            DiscordTriggerIds.MemberRoleChanged,
            ["Discord", "Members"],
            "On Discord Member Roles Changed",
            "Fires when a guild member's assigned Discord role list is updated.",
            [
                new("guild_id", "Guild ID", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "guild_id"),
                new("user_id", "User ID", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "user_id"),
                new("username", "Username", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "username"),
                new("role_ids", "Role IDs", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "role_ids"),
            ]),
        new DiscordTriggerDescriptor(
            DiscordTriggerIds.ReactionAdded,
            ["Discord", "Reactions"],
            "On Discord Reaction Added",
            "Fires when a user adds a reaction emoji to a message.",
            [
                new("guild_id", "Guild ID", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "guild_id"),
                new("channel_id", "Channel ID", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "channel_id"),
                new("message_id", "Message ID", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "message_id"),
                new("user_id", "User ID", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "user_id"),
                new("emoji", "Emoji", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "emoji"),
            ]),
        new DiscordTriggerDescriptor(
            DiscordTriggerIds.ReactionRemoved,
            ["Discord", "Reactions"],
            "On Discord Reaction Removed",
            "Fires when a user removes a reaction emoji from a message.",
            [
                new("guild_id", "Guild ID", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "guild_id"),
                new("channel_id", "Channel ID", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "channel_id"),
                new("message_id", "Message ID", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "message_id"),
                new("user_id", "User ID", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "user_id"),
                new("emoji", "Emoji", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "emoji"),
            ]),
        new DiscordTriggerDescriptor(
            DiscordTriggerIds.ThreadCreated,
            ["Discord", "Channels"],
            "On Discord Thread Created",
            "Fires when a new thread is created in the bound Discord guild.",
            [
                new("guild_id", "Guild ID", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "guild_id"),
                new("channel_id", "Thread Channel ID", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "channel_id"),
                new("parent_id", "Parent Channel ID", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "parent_id"),
                new("thread_name", "Thread Name", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "thread_name"),
                new("owner_id", "Owner ID", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "owner_id"),
            ]),
        new DiscordTriggerDescriptor(
            DiscordTriggerIds.VoiceStateUpdated,
            ["Discord", "Voice"],
            "On Discord Voice State Updated",
            "Fires when a member joins, leaves, mutes, or moves in a Discord voice channel.",
            [
                new("guild_id", "Guild ID", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "guild_id"),
                new("channel_id", "Voice Channel ID", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "channel_id"),
                new("user_id", "User ID", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "user_id"),
                new("self_mute", "Self Mute", ActionInputKind.Boolean, PopulatedFromTriggerKey: "self_mute"),
                new("self_deaf", "Self Deaf", ActionInputKind.Boolean, PopulatedFromTriggerKey: "self_deaf"),
            ]),
        new DiscordTriggerDescriptor(
            DiscordTriggerIds.AutoModExecuted,
            ["Discord", "Moderation"],
            "On Discord AutoMod Executed",
            "Fires when Discord native Auto Moderation executes an action on a message.",
            [
                new("guild_id", "Guild ID", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "guild_id"),
                new("channel_id", "Channel ID", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "channel_id"),
                new("user_id", "User ID", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "user_id"),
                new("rule_id", "Rule ID", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "rule_id"),
                new("matched_keyword", "Matched Keyword", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "matched_keyword"),
                new("content", "Message Content", ActionInputKind.TemplateString, PopulatedFromTriggerKey: "content"),
            ]),
    ];

    #endregion Private Fields

    #region Public Methods

    /// <inheritdoc/>
    public IReadOnlyList<ITriggerDescriptor> GetTriggers() => _triggers;

    #endregion Public Methods
}
