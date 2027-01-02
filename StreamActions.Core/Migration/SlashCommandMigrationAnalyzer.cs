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

using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace StreamActions.Core.Migration;

/// <summary>
/// Describes the outcome of analyzing a command or timer template for leading platform slash commands.
/// </summary>
/// <param name="IsSlashCommand">Whether the template begins with a <c>/</c> slash command.</param>
/// <param name="IsSafeSlashCommand">Whether the slash command is safe and transparently handled (for example, <c>/me</c>).</param>
/// <param name="IsPrivileged">Whether the slash command requires privileged platform API permissions.</param>
/// <param name="SlashCommand">The normalized lowercase slash command token (for example, <c>/ban</c>).</param>
/// <param name="PlatformId">The normalized platform identifier evaluated.</param>
/// <param name="ActionId">The mapped Action Block <see cref="PlatformActionBlock.ActionId"/> for privileged commands.</param>
/// <param name="RequiredPermissionKey">The explicit permission key required to execute the mapped action.</param>
/// <param name="BroadcasterOnly">Whether the action is restricted strictly to the channel broadcaster.</param>
/// <param name="PlatformActionBlock">Typed <see cref="PlatformActionBlock"/> equivalent for privileged slash commands.</param>
/// <param name="ScopedSendMessageBlock">Fallback <see cref="SendMessageActionBlock"/> scoped to <see cref="OutboundTargetScope.SpecificPlatform"/>.</param>
/// <param name="Diagnostic">Warning diagnostic emitted when a privileged slash command appears in a plain command template.</param>
public sealed record SlashCommandAnalysisResult(
    bool IsSlashCommand,
    bool IsSafeSlashCommand,
    bool IsPrivileged,
    string? SlashCommand = null,
    string? PlatformId = null,
    string? ActionId = null,
    string? RequiredPermissionKey = null,
    bool BroadcasterOnly = false,
    PlatformActionBlock? PlatformActionBlock = null,
    SendMessageActionBlock? ScopedSendMessageBlock = null,
    BotMigrationDiagnostic? Diagnostic = null);

/// <summary>
/// Detects safe <c>/me</c> commands and privileged Twitch, YouTube, and Discord slash commands during bot migration,
/// mapping privileged commands to typed <see cref="PlatformActionBlock"/> steps and explicit permission requirements.
/// </summary>
public sealed class SlashCommandMigrationAnalyzer
{
    /// <summary>
    /// Internal classification of privileged slash command parsing strategies.
    /// </summary>
    private enum PrivilegedSlashKind
    {
        /// <summary>No special argument mapping beyond default parameters.</summary>
        Empty = 0,

        /// <summary>Single target user or login argument.</summary>
        TargetOnly = 1,

        /// <summary>Target login plus optional reason.</summary>
        TargetAndReason = 2,

        /// <summary>Target login, optional duration seconds, and optional reason.</summary>
        Timeout = 3,

        /// <summary>Message identifier argument (for delete commands).</summary>
        MessageId = 4,

        /// <summary>Free-text announcement with fixed color.</summary>
        Announce = 5,

        /// <summary>Fixed static parameter map (toggle settings).</summary>
        StaticParams = 6,

        /// <summary>Slow-mode chat setting with optional duration.</summary>
        SlowOn = 7,

        /// <summary>Follower-only chat setting with optional duration.</summary>
        FollowersOn = 8,

        /// <summary>Stream marker description.</summary>
        Marker = 9,

        /// <summary>Commercial length seconds.</summary>
        Commercial = 10,

        /// <summary>Discord message purge count.</summary>
        Purge = 11,

        /// <summary>Discord slowmode delay seconds.</summary>
        DiscordSlowmode = 12,

        /// <summary>Discord add/remove role subcommand.</summary>
        DiscordRole = 13,
    }

    /// <summary>
    /// Static metadata entry for a privileged platform slash command.
    /// </summary>
    /// <param name="ActionId">The target Action Block handler identifier.</param>
    /// <param name="PermissionKey">The required permission key.</param>
    /// <param name="BroadcasterOnly">Whether only the broadcaster may invoke this action.</param>
    /// <param name="Kind">The argument mapping strategy.</param>
    /// <param name="StaticValue">Optional auxiliary constant value (for example, announcement color).</param>
    private sealed record SlashCommandSpec(
        string ActionId,
        string PermissionKey,
        bool BroadcasterOnly,
        PrivilegedSlashKind Kind,
        string? StaticValue = null);

    /// <summary>
    /// Twitch privileged slash command table matching <c>TwitchOutboundChatInterceptor</c>.
    /// </summary>
    private static readonly FrozenDictionary<string, SlashCommandSpec> _twitchCommands =
        new Dictionary<string, SlashCommandSpec>(StringComparer.OrdinalIgnoreCase)
        {
            ["/ban"] = new("twitch.api.moderation.ban_user", "action.twitch.moderation.ban_user", false, PrivilegedSlashKind.TargetAndReason),
            ["/timeout"] = new("twitch.api.moderation.ban_user", "action.twitch.moderation.ban_user", false, PrivilegedSlashKind.Timeout, "600"),
            ["/unban"] = new("twitch.api.moderation.unban_user", "action.twitch.moderation.unban_user", false, PrivilegedSlashKind.TargetOnly),
            ["/untimeout"] = new("twitch.api.moderation.unban_user", "action.twitch.moderation.unban_user", false, PrivilegedSlashKind.TargetOnly),
            ["/warn"] = new("twitch.api.moderation.warn_user", "action.twitch.moderation.warn_user", false, PrivilegedSlashKind.TargetAndReason),
            ["/clear"] = new("twitch.api.moderation.delete_messages", "action.twitch.moderation.delete_messages", false, PrivilegedSlashKind.Empty),
            ["/delete"] = new("twitch.api.moderation.delete_messages", "action.twitch.moderation.delete_messages", false, PrivilegedSlashKind.MessageId),
            ["/announce"] = new("twitch.api.chat.announce", "action.twitch.chat.announce", false, PrivilegedSlashKind.Announce, "primary"),
            ["/announceblue"] = new("twitch.api.chat.announce", "action.twitch.chat.announce", false, PrivilegedSlashKind.Announce, "blue"),
            ["/announcegreen"] = new("twitch.api.chat.announce", "action.twitch.chat.announce", false, PrivilegedSlashKind.Announce, "green"),
            ["/announceorange"] = new("twitch.api.chat.announce", "action.twitch.chat.announce", false, PrivilegedSlashKind.Announce, "orange"),
            ["/announcepurple"] = new("twitch.api.chat.announce", "action.twitch.chat.announce", false, PrivilegedSlashKind.Announce, "purple"),
            ["/shoutout"] = new("twitch.api.chat.send_shoutout", "action.twitch.chat.send_shoutout", false, PrivilegedSlashKind.TargetOnly),
            ["/slow"] = new("twitch.api.chat.update_settings", "action.twitch.chat.update_settings", false, PrivilegedSlashKind.SlowOn),
            ["/slowoff"] = new("twitch.api.chat.update_settings", "action.twitch.chat.update_settings", false, PrivilegedSlashKind.StaticParams, "slow_mode=false"),
            ["/followers"] = new("twitch.api.chat.update_settings", "action.twitch.chat.update_settings", false, PrivilegedSlashKind.FollowersOn),
            ["/followersoff"] = new("twitch.api.chat.update_settings", "action.twitch.chat.update_settings", false, PrivilegedSlashKind.StaticParams, "follower_mode=false"),
            ["/subscribers"] = new("twitch.api.chat.update_settings", "action.twitch.chat.update_settings", false, PrivilegedSlashKind.StaticParams, "subscriber_mode=true"),
            ["/subscribersoff"] = new("twitch.api.chat.update_settings", "action.twitch.chat.update_settings", false, PrivilegedSlashKind.StaticParams, "subscriber_mode=false"),
            ["/emoteonly"] = new("twitch.api.chat.update_settings", "action.twitch.chat.update_settings", false, PrivilegedSlashKind.StaticParams, "emote_mode=true"),
            ["/emoteonlyoff"] = new("twitch.api.chat.update_settings", "action.twitch.chat.update_settings", false, PrivilegedSlashKind.StaticParams, "emote_mode=false"),
            ["/uniquechat"] = new("twitch.api.chat.update_settings", "action.twitch.chat.update_settings", false, PrivilegedSlashKind.StaticParams, "unique_chat_mode=true"),
            ["/uniquechatoff"] = new("twitch.api.chat.update_settings", "action.twitch.chat.update_settings", false, PrivilegedSlashKind.StaticParams, "unique_chat_mode=false"),
            ["/r9kbeta"] = new("twitch.api.chat.update_settings", "action.twitch.chat.update_settings", false, PrivilegedSlashKind.StaticParams, "unique_chat_mode=true"),
            ["/r9kbetaoff"] = new("twitch.api.chat.update_settings", "action.twitch.chat.update_settings", false, PrivilegedSlashKind.StaticParams, "unique_chat_mode=false"),
            ["/shield"] = new("twitch.api.moderation.update_shield_mode", "action.twitch.moderation.update_shield_mode", false, PrivilegedSlashKind.StaticParams, "is_active=true"),
            ["/shieldoff"] = new("twitch.api.moderation.update_shield_mode", "action.twitch.moderation.update_shield_mode", false, PrivilegedSlashKind.StaticParams, "is_active=false"),
            ["/marker"] = new("twitch.api.streams.create_marker", "action.twitch.streams.create_marker", false, PrivilegedSlashKind.Marker),
            ["/raid"] = new("twitch.api.raids.start", "action.twitch.raids.start", true, PrivilegedSlashKind.TargetOnly),
            ["/unraid"] = new("twitch.api.raids.cancel", "action.twitch.raids.cancel", true, PrivilegedSlashKind.Empty),
            ["/commercial"] = new("twitch.api.ads.start_commercial", "action.twitch.ads.start_commercial", true, PrivilegedSlashKind.Commercial),
            ["/vip"] = new("twitch.api.channels.add_vip", "action.twitch.channels.add_vip", true, PrivilegedSlashKind.TargetOnly),
            ["/unvip"] = new("twitch.api.channels.remove_vip", "action.twitch.channels.remove_vip", true, PrivilegedSlashKind.TargetOnly),
            ["/mod"] = new("twitch.api.moderation.add_moderator", "action.twitch.moderation.add_moderator", true, PrivilegedSlashKind.TargetOnly),
            ["/unmod"] = new("twitch.api.moderation.remove_moderator", "action.twitch.moderation.remove_moderator", true, PrivilegedSlashKind.TargetOnly),
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// YouTube privileged slash command table matching <c>YouTubeOutboundChatInterceptor</c>.
    /// </summary>
    private static readonly FrozenDictionary<string, SlashCommandSpec> _youtubeCommands =
        new Dictionary<string, SlashCommandSpec>(StringComparer.OrdinalIgnoreCase)
        {
            ["/timeout"] = new("youtube.api.moderation.timeout_user", "action.youtube.moderation.timeout", false, PrivilegedSlashKind.Timeout, "300"),
            ["/ban"] = new("youtube.api.moderation.ban_user", "action.youtube.moderation.ban", false, PrivilegedSlashKind.TargetAndReason),
            ["/unban"] = new("youtube.api.moderation.unban_user", "action.youtube.moderation.unban", false, PrivilegedSlashKind.TargetOnly),
            ["/delete"] = new("youtube.api.chat.delete_message", "action.youtube.chat.delete", false, PrivilegedSlashKind.MessageId),
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Discord privileged slash command table matching <c>DiscordOutboundChatInterceptor</c>.
    /// </summary>
    private static readonly FrozenDictionary<string, SlashCommandSpec> _discordCommands =
        new Dictionary<string, SlashCommandSpec>(StringComparer.OrdinalIgnoreCase)
        {
            ["/timeout"] = new("discord.timeout_member", "action.discord.timeout", false, PrivilegedSlashKind.Timeout, "300"),
            ["/ban"] = new("discord.ban_member", "action.discord.ban", false, PrivilegedSlashKind.TargetAndReason),
            ["/unban"] = new("discord.unban_member", "action.discord.unban", false, PrivilegedSlashKind.TargetOnly),
            ["/kick"] = new("discord.kick_member", "action.discord.kick", false, PrivilegedSlashKind.TargetAndReason),
            ["/purge"] = new("discord.purge_messages", "action.discord.purge", false, PrivilegedSlashKind.Purge),
            ["/slowmode"] = new("discord.set_slowmode", "action.discord.slowmode", false, PrivilegedSlashKind.DiscordSlowmode),
            ["/role"] = new("discord.add_role", "action.discord.add_role", false, PrivilegedSlashKind.DiscordRole),
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Analyzes <paramref name="template"/> for leading safe (<c>/me</c>) or privileged slash commands on <paramref name="platformId"/>.
    /// </summary>
    /// <param name="template">The converted response template text.</param>
    /// <param name="platformId">The target platform identifier (<c>twitch</c>, <c>youtube</c>, or <c>discord</c>); defaults to <c>twitch</c>.</param>
    /// <param name="sourceKey">Optional item key attached to any emitted diagnostic.</param>
    /// <returns>A <see cref="SlashCommandAnalysisResult"/> describing whether the template is safe, privileged, or plain text.</returns>
    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Exposed as an instance method for DI registration and consistent consumer injection.")]
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Slash command identifiers are canonically lowercase.")]
    public SlashCommandAnalysisResult Analyze(
        string? template,
        string? platformId = "twitch",
        string? sourceKey = null)
    {
        if (string.IsNullOrWhiteSpace(template))
        {
            return new SlashCommandAnalysisResult(IsSlashCommand: false, IsSafeSlashCommand: false, IsPrivileged: false);
        }

        string trimmed = template.Trim();
        if (!trimmed.StartsWith('/'))
        {
            return new SlashCommandAnalysisResult(IsSlashCommand: false, IsSafeSlashCommand: false, IsPrivileged: false);
        }

        string normalizedPlatform = NormalizePlatformId(platformId);
        SplitCommand(trimmed, out string commandToken, out string argsText);
        string normalizedCommand = commandToken.ToLowerInvariant();

        if (string.Equals(normalizedCommand, "/me", StringComparison.Ordinal))
        {
            return new SlashCommandAnalysisResult(
                IsSlashCommand: true,
                IsSafeSlashCommand: true,
                IsPrivileged: false,
                SlashCommand: normalizedCommand,
                PlatformId: normalizedPlatform);
        }

        FrozenDictionary<string, SlashCommandSpec>? table = normalizedPlatform switch
        {
            "twitch" => _twitchCommands,
            "youtube" => _youtubeCommands,
            "discord" => _discordCommands,
            _ => null,
        };

        if (table is null || !table.TryGetValue(normalizedCommand, out SlashCommandSpec? spec))
        {
            return new SlashCommandAnalysisResult(
                IsSlashCommand: true,
                IsSafeSlashCommand: false,
                IsPrivileged: false,
                SlashCommand: normalizedCommand,
                PlatformId: normalizedPlatform);
        }

        (string actionId, string permissionKey, Dictionary<string, string> parameters) = BuildActionPayload(spec, argsText);
        PlatformActionBlock platformActionBlock = new(actionId, parameters);
        SendMessageActionBlock scopedSendMessageBlock = new(
            trimmed,
            PlatformId: normalizedPlatform,
            TargetScope: OutboundTargetScope.SpecificPlatform);

        string broadcasterSuffix = spec.BroadcasterOnly
            ? " This action is restricted to the broadcaster."
            : string.Empty;
        BotMigrationDiagnostic diagnostic = new(
            MigrationDiagnosticSeverity.Warning,
            BotMigrationDiagnosticCode.PrivilegedSlashCommand,
            $"Privileged {normalizedPlatform} slash command '{normalizedCommand}' mapped to Action Block '{actionId}' requiring permission '{permissionKey}'.{broadcasterSuffix}",
            SourceKey: sourceKey,
            SourceFragment: trimmed);

        return new SlashCommandAnalysisResult(
            IsSlashCommand: true,
            IsSafeSlashCommand: false,
            IsPrivileged: true,
            SlashCommand: normalizedCommand,
            PlatformId: normalizedPlatform,
            ActionId: actionId,
            RequiredPermissionKey: permissionKey,
            BroadcasterOnly: spec.BroadcasterOnly,
            PlatformActionBlock: platformActionBlock,
            ScopedSendMessageBlock: scopedSendMessageBlock,
            Diagnostic: diagnostic);
    }

    /// <summary>
    /// Normalizes a platform identifier to lowercase, defaulting to <c>twitch</c> when empty.
    /// </summary>
    /// <param name="platformId">The raw platform identifier.</param>
    /// <returns>The normalized platform identifier.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform identifiers are canonically lowercase.")]
    private static string NormalizePlatformId(string? platformId) =>
        string.IsNullOrWhiteSpace(platformId)
            ? "twitch"
            : platformId.Trim().ToLowerInvariant();

    /// <summary>
    /// Splits a leading slash command line into its command token and remaining argument text.
    /// </summary>
    /// <param name="trimmed">Trimmed message starting with <c>/</c>.</param>
    /// <param name="command">Receives the leading command token.</param>
    /// <param name="argsText">Receives the remaining argument text.</param>
    private static void SplitCommand(string trimmed, out string command, out string argsText)
    {
        int spaceIndex = trimmed.IndexOfAny([' ', '\t', '\r', '\n']);
        if (spaceIndex < 0)
        {
            command = trimmed;
            argsText = string.Empty;
            return;
        }

        command = trimmed[..spaceIndex];
        argsText = trimmed[(spaceIndex + 1)..].Trim();
    }

    /// <summary>
    /// Builds the resolved action identifier, permission key, and parameter dictionary for a privileged slash command.
    /// </summary>
    /// <param name="spec">The matched slash command specification.</param>
    /// <param name="argsText">The argument text following the slash command token.</param>
    /// <returns>Tuple of resolved action ID, permission key, and parameter map.</returns>
    private static (string ActionId, string PermissionKey, Dictionary<string, string> Parameters) BuildActionPayload(
        SlashCommandSpec spec,
        string argsText)
    {
        Dictionary<string, string> parameters = new(StringComparer.Ordinal);
        string[] tokens = SplitArguments(argsText);
        string actionId = spec.ActionId;
        string permissionKey = spec.PermissionKey;

        switch (spec.Kind)
        {
            case PrivilegedSlashKind.Empty:
                break;

            case PrivilegedSlashKind.TargetOnly:
                if (tokens.Length > 0)
                {
                    parameters["target_login"] = NormalizeTarget(tokens[0]);
                }

                break;

            case PrivilegedSlashKind.TargetAndReason:
                if (tokens.Length > 0)
                {
                    parameters["target_login"] = NormalizeTarget(tokens[0]);
                }

                if (tokens.Length > 1)
                {
                    parameters["reason"] = JoinRemainder(argsText, tokens[0]);
                }

                break;

            case PrivilegedSlashKind.Timeout:
                if (tokens.Length > 0)
                {
                    parameters["target_login"] = NormalizeTarget(tokens[0]);
                }

                if (tokens.Length > 1 && IsNumericOrTemplate(tokens[1]))
                {
                    parameters["duration_seconds"] = tokens[1];
                    string afterDuration = JoinRemainder(JoinRemainder(argsText, tokens[0]), tokens[1]);
                    if (!string.IsNullOrWhiteSpace(afterDuration))
                    {
                        parameters["reason"] = afterDuration;
                    }
                }
                else
                {
                    parameters["duration_seconds"] = spec.StaticValue ?? "300";
                    if (tokens.Length > 1)
                    {
                        parameters["reason"] = JoinRemainder(argsText, tokens[0]);
                    }
                }

                break;

            case PrivilegedSlashKind.MessageId:
                if (tokens.Length > 0)
                {
                    parameters["message_id"] = tokens[0];
                }

                break;

            case PrivilegedSlashKind.Announce:
                parameters["message"] = argsText;
                parameters["color"] = spec.StaticValue ?? "primary";
                break;

            case PrivilegedSlashKind.StaticParams:
                if (!string.IsNullOrWhiteSpace(spec.StaticValue))
                {
                    int eqIndex = spec.StaticValue.IndexOf('=', StringComparison.Ordinal);
                    if (eqIndex > 0)
                    {
                        parameters[spec.StaticValue[..eqIndex]] = spec.StaticValue[(eqIndex + 1)..];
                    }
                }

                break;

            case PrivilegedSlashKind.SlowOn:
                parameters["slow_mode"] = "true";
                if (tokens.Length > 0)
                {
                    parameters["slow_mode_wait_time"] = tokens[0];
                }

                break;

            case PrivilegedSlashKind.FollowersOn:
                parameters["follower_mode"] = "true";
                if (tokens.Length > 0)
                {
                    parameters["follower_mode_duration"] = tokens[0];
                }

                break;

            case PrivilegedSlashKind.Marker:
                if (!string.IsNullOrWhiteSpace(argsText))
                {
                    parameters["description"] = argsText;
                }

                break;

            case PrivilegedSlashKind.Commercial:
                parameters["length_seconds"] = tokens.Length > 0 ? tokens[0] : "30";
                break;

            case PrivilegedSlashKind.Purge:
                parameters["amount"] = tokens.Length > 0 ? tokens[0] : "10";
                break;

            case PrivilegedSlashKind.DiscordSlowmode:
                parameters["seconds"] = tokens.Length > 0 ? tokens[0] : "0";
                break;

            case PrivilegedSlashKind.DiscordRole:
                if (tokens.Length > 0
                    && (string.Equals(tokens[0], "remove", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(tokens[0], "del", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(tokens[0], "-", StringComparison.Ordinal)))
                {
                    actionId = "discord.remove_role";
                    permissionKey = "action.discord.remove_role";
                    if (tokens.Length > 1)
                    {
                        parameters["target_user"] = NormalizeTarget(tokens[1]);
                    }

                    if (tokens.Length > 2)
                    {
                        parameters["role_id"] = tokens[2];
                    }
                }
                else
                {
                    int startIndex = tokens.Length > 0
                        && (string.Equals(tokens[0], "add", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(tokens[0], "+", StringComparison.Ordinal))
                        ? 1
                        : 0;
                    if (tokens.Length > startIndex)
                    {
                        parameters["target_user"] = NormalizeTarget(tokens[startIndex]);
                    }

                    if (tokens.Length > startIndex + 1)
                    {
                        parameters["role_id"] = tokens[startIndex + 1];
                    }
                }

                break;
            default:
                break;
        }

        return (actionId, permissionKey, parameters);
    }

    /// <summary>
    /// Splits argument text on whitespace without splitting inside <c>{...}</c> template expressions.
    /// </summary>
    /// <param name="argsText">Raw argument text.</param>
    /// <returns>Ordered argument tokens.</returns>
    private static string[] SplitArguments(string argsText)
    {
        if (string.IsNullOrWhiteSpace(argsText))
        {
            return [];
        }

        List<string> tokens = [];
        int depth = 0;
        int start = -1;

        for (int i = 0; i < argsText.Length; i++)
        {
            char ch = argsText[i];
            if (ch == '{')
            {
                if (start < 0)
                {
                    start = i;
                }

                depth++;
            }
            else if (ch == '}')
            {
                if (depth > 0)
                {
                    depth--;
                }
            }
            else if (char.IsWhiteSpace(ch) && depth == 0)
            {
                if (start >= 0)
                {
                    tokens.Add(argsText[start..i]);
                    start = -1;
                }
            }
            else if (start < 0)
            {
                start = i;
            }
        }

        if (start >= 0)
        {
            tokens.Add(argsText[start..]);
        }

        return [.. tokens];
    }

    /// <summary>
    /// Returns the trimmed substring of <paramref name="fullText"/> appearing after <paramref name="leadingToken"/>.
    /// </summary>
    /// <param name="fullText">The source text.</param>
    /// <param name="leadingToken">The token to advance past.</param>
    /// <returns>The trimmed remainder, or an empty string.</returns>
    private static string JoinRemainder(string fullText, string leadingToken)
    {
        int index = fullText.IndexOf(leadingToken, StringComparison.Ordinal);
        return index < 0 ? string.Empty : fullText[(index + leadingToken.Length)..].Trim();
    }

    /// <summary>
    /// Strips a leading <c>@</c> from literal target usernames while keeping template expressions intact.
    /// </summary>
    /// <param name="rawTarget">The raw target token.</param>
    /// <returns>The normalized target token.</returns>
    private static string NormalizeTarget(string rawTarget) =>
        rawTarget.StartsWith('@') && !rawTarget.Contains('{', StringComparison.Ordinal)
            ? rawTarget[1..]
            : rawTarget;

    /// <summary>
    /// Returns whether <paramref name="token"/> is a positive integer or a template expression placeholder.
    /// </summary>
    /// <param name="token">The argument token to inspect.</param>
    /// <returns><see langword="true"/> if numeric or template-driven; otherwise, <see langword="false"/>.</returns>
    private static bool IsNumericOrTemplate(string token) =>
        token.Contains('{', StringComparison.Ordinal)
        || int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out _);
}
