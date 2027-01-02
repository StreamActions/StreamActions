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

using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Discord.Permissions;

/// <summary>
/// Represents Discord bitwise permission flags serialized as unsigned 64-bit integers or decimal strings.
/// </summary>
[Flags]
[SuppressMessage("Design", "CA1028:Enum Storage should be Int32", Justification = "Discord permissions use a 64-bit unsigned bitmask supporting flags above bit 31.")]
public enum DiscordPermissions : ulong
{
    /// <summary>
    /// No permissions granted.
    /// </summary>
    None = 0,

    /// <summary>
    /// Allows creation of instant invites.
    /// </summary>
    CreateInstantInvite = 1UL << 0,

    /// <summary>
    /// Allows kicking members.
    /// </summary>
    KickMembers = 1UL << 1,

    /// <summary>
    /// Allows banning members.
    /// </summary>
    BanMembers = 1UL << 2,

    /// <summary>
    /// Allows all permissions and bypasses channel permission overwrites.
    /// </summary>
    Administrator = 1UL << 3,

    /// <summary>
    /// Allows management and editing of channels.
    /// </summary>
    ManageChannels = 1UL << 4,

    /// <summary>
    /// Allows management and editing of the guild.
    /// </summary>
    ManageGuild = 1UL << 5,

    /// <summary>
    /// Allows adding reactions to messages.
    /// </summary>
    AddReactions = 1UL << 6,

    /// <summary>
    /// Allows viewing of audit logs.
    /// </summary>
    ViewAuditLog = 1UL << 7,

    /// <summary>
    /// Allows using priority speaker in a voice channel.
    /// </summary>
    PrioritySpeaker = 1UL << 8,

    /// <summary>
    /// Allows the user to go live in voice channels.
    /// </summary>
    Stream = 1UL << 9,

    /// <summary>
    /// Allows guild members to view a channel.
    /// </summary>
    ViewChannel = 1UL << 10,

    /// <summary>
    /// Allows sending messages in a channel and creating threads in a forum.
    /// </summary>
    SendMessages = 1UL << 11,

    /// <summary>
    /// Allows sending text-to-speech messages.
    /// </summary>
    SendTtsMessages = 1UL << 12,

    /// <summary>
    /// Allows deletion of other users' messages.
    /// </summary>
    ManageMessages = 1UL << 13,

    /// <summary>
    /// Allows links sent by users with this permission to be auto-embedded.
    /// </summary>
    EmbedLinks = 1UL << 14,

    /// <summary>
    /// Allows uploading images and files.
    /// </summary>
    AttachFiles = 1UL << 15,

    /// <summary>
    /// Allows reading of message history.
    /// </summary>
    ReadMessageHistory = 1UL << 16,

    /// <summary>
    /// Allows using <c>@everyone</c> and <c>@here</c> mentions.
    /// </summary>
    MentionEveryone = 1UL << 17,

    /// <summary>
    /// Allows using custom emojis from other guilds.
    /// </summary>
    UseExternalEmojis = 1UL << 18,

    /// <summary>
    /// Allows viewing guild insights.
    /// </summary>
    ViewGuildInsights = 1UL << 19,

    /// <summary>
    /// Allows joining a voice channel.
    /// </summary>
    Connect = 1UL << 20,

    /// <summary>
    /// Allows speaking in a voice channel.
    /// </summary>
    Speak = 1UL << 21,

    /// <summary>
    /// Allows muting members in a voice channel.
    /// </summary>
    MuteMembers = 1UL << 22,

    /// <summary>
    /// Allows deafening members in a voice channel.
    /// </summary>
    DeafenMembers = 1UL << 23,

    /// <summary>
    /// Allows moving members between voice channels.
    /// </summary>
    MoveMembers = 1UL << 24,

    /// <summary>
    /// Allows using voice-activity-detection in a voice channel.
    /// </summary>
    UseVad = 1UL << 25,

    /// <summary>
    /// Allows modification of own nickname.
    /// </summary>
    ChangeNickname = 1UL << 26,

    /// <summary>
    /// Allows modification of other users' nicknames.
    /// </summary>
    ManageNicknames = 1UL << 27,

    /// <summary>
    /// Allows management and editing of roles.
    /// </summary>
    ManageRoles = 1UL << 28,

    /// <summary>
    /// Allows management and editing of webhooks.
    /// </summary>
    ManageWebhooks = 1UL << 29,

    /// <summary>
    /// Allows editing and deleting emojis, stickers, and soundboard sounds.
    /// </summary>
    ManageGuildExpressions = 1UL << 30,

    /// <summary>
    /// Allows using application commands, including slash commands and context menu commands.
    /// </summary>
    UseApplicationCommands = 1UL << 31,

    /// <summary>
    /// Allows requesting to speak in stage channels.
    /// </summary>
    RequestToSpeak = 1UL << 32,

    /// <summary>
    /// Allows editing and deleting scheduled events.
    /// </summary>
    ManageEvents = 1UL << 33,

    /// <summary>
    /// Allows deleting and archiving threads, and viewing all private threads.
    /// </summary>
    ManageThreads = 1UL << 34,

    /// <summary>
    /// Allows creating public and announcement threads.
    /// </summary>
    CreatePublicThreads = 1UL << 35,

    /// <summary>
    /// Allows creating private threads.
    /// </summary>
    CreatePrivateThreads = 1UL << 36,

    /// <summary>
    /// Allows using custom stickers from other guilds.
    /// </summary>
    UseExternalStickers = 1UL << 37,

    /// <summary>
    /// Allows sending messages in threads.
    /// </summary>
    SendMessagesInThreads = 1UL << 38,

    /// <summary>
    /// Allows using embedded activities in a voice channel.
    /// </summary>
    UseEmbeddedActivities = 1UL << 39,

    /// <summary>
    /// Allows timing out users to prevent them from sending or reacting to messages and joining voice channels.
    /// </summary>
    ModerateMembers = 1UL << 40,

    /// <summary>
    /// Allows viewing role subscription insights.
    /// </summary>
    ViewCreatorMonetizationAnalytics = 1UL << 41,

    /// <summary>
    /// Allows using soundboard in a voice channel.
    /// </summary>
    UseSoundboard = 1UL << 42,

    /// <summary>
    /// Allows creating emojis, stickers, and soundboard sounds.
    /// </summary>
    CreateGuildExpressions = 1UL << 43,

    /// <summary>
    /// Allows creating scheduled events.
    /// </summary>
    CreateEvents = 1UL << 44,

    /// <summary>
    /// Allows using custom soundboard sounds from other guilds.
    /// </summary>
    UseExternalSounds = 1UL << 45,

    /// <summary>
    /// Allows sending voice messages.
    /// </summary>
    SendVoiceMessages = 1UL << 46,

    /// <summary>
    /// Allows sending polls.
    /// </summary>
    SendPolls = 1UL << 49,

    /// <summary>
    /// Allows user-installed apps to send public responses.
    /// </summary>
    UseExternalApps = 1UL << 50
}
