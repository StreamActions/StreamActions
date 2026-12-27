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

using Microsoft.Extensions.DependencyInjection;
using StreamActions.Abstractions.Actions;
using StreamActions.Abstractions.Storage;
using StreamActions.Discord.Models;
using StreamActions.Discord.Rest;
using StreamActions.Discord.UI.Abstractions;
using StreamActions.Discord.UI.Services;
using System.Globalization;

namespace StreamActions.Discord.UI.Actions;

/// <summary>
/// Builds all built-in Discord <see cref="IPlatformActionHandler"/> definitions contributed by <c>StreamActions.Discord.UI</c>.
/// </summary>
public static class DiscordActionBlockCatalogFactory
{
    #region Public Constants

    /// <summary>
    /// Key-value table storing active temporary Discord role expiration deadlines.
    /// </summary>
    public const string TempRolesTable = "discord_temp_roles";

    /// <summary>
    /// Key-value section storing temporary role entries.
    /// </summary>
    public const string TempRolesSection = "active";

    #endregion Public Constants

    #region Private Constants

    /// <summary>
    /// Canonical lowercase platform identifier for Discord actions.
    /// </summary>
    private const string _discordPlatformId = "discord";

    /// <summary>
    /// Category path for Discord Messaging actions.
    /// </summary>
    private static readonly IReadOnlyList<string> _messagingPath = ["Discord", "Messaging"];

    /// <summary>
    /// Category path for Discord Interaction actions.
    /// </summary>
    private static readonly IReadOnlyList<string> _interactionsPath = ["Discord", "Interactions"];

    /// <summary>
    /// Category path for Discord Moderation actions.
    /// </summary>
    private static readonly IReadOnlyList<string> _moderationPath = ["Discord", "Moderation"];

    /// <summary>
    /// Category path for Discord Channel actions.
    /// </summary>
    private static readonly IReadOnlyList<string> _channelsPath = ["Discord", "Channels"];

    /// <summary>
    /// Category path for Discord Role actions.
    /// </summary>
    private static readonly IReadOnlyList<string> _rolesPath = ["Discord", "Roles"];

    /// <summary>
    /// Category path for Discord Webhook actions.
    /// </summary>
    private static readonly IReadOnlyList<string> _webhooksPath = ["Discord", "Webhooks"];

    #endregion Private Constants

    #region Public Methods

    /// <summary>
    /// Creates all default Discord <see cref="IPlatformActionHandler"/> implementations.
    /// </summary>
    /// <returns>All Discord action handlers.</returns>
    public static IReadOnlyList<IPlatformActionHandler> CreateDefaultActions() =>
    [
        new SendEmbedActionHandler(),
        new ReplyInteractionActionHandler(),
        new TimeoutMemberActionHandler(),
        new KickMemberActionHandler(),
        new BanMemberActionHandler(),
        new UnbanMemberActionHandler(),
        new PurgeMessagesActionHandler(),
        new SetSlowmodeActionHandler(),
        new ManageChannelActionHandler(),
        new AddRoleActionHandler(),
        new RemoveRoleActionHandler(),
        new TempRoleActionHandler(),
        new SendWebhookActionHandler(),
    ];

    #endregion Public Methods

    #region Private Helpers

    /// <summary>
    /// Resolves a required non-empty parameter value.
    /// </summary>
    /// <param name="parameters">The parameter map.</param>
    /// <param name="key">The parameter key.</param>
    /// <returns>The trimmed non-empty parameter value.</returns>
    private static string GetRequiredString(IReadOnlyDictionary<string, string> parameters, string key) =>
        !parameters.TryGetValue(key, out string? value) || string.IsNullOrWhiteSpace(value)
            ? throw new ArgumentException($"Required parameter '{key}' is missing or empty.", nameof(parameters))
            : value.Trim();

    /// <summary>
    /// Resolves an optional trimmed parameter value.
    /// </summary>
    /// <param name="parameters">The parameter map.</param>
    /// <param name="key">The parameter key.</param>
    /// <returns>The trimmed value, or <see langword="null"/> if absent or whitespace.</returns>
    private static string? GetOptionalString(IReadOnlyDictionary<string, string> parameters, string key) =>
        parameters.TryGetValue(key, out string? value) && !string.IsNullOrWhiteSpace(value)
            ? value.Trim()
            : null;

    /// <summary>
    /// Resolves an optional integer parameter value.
    /// </summary>
    /// <param name="parameters">The parameter map.</param>
    /// <param name="key">The parameter key.</param>
    /// <returns>The parsed integer, or <see langword="null"/> if absent.</returns>
    private static int? GetOptionalInt(IReadOnlyDictionary<string, string> parameters, string key)
    {
        string? raw = GetOptionalString(parameters, key);
        return raw is null
            ? null
            : int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
            ? parsed
            : throw new ArgumentException($"Parameter '{key}' must be a valid integer.", nameof(parameters));
    }

    /// <summary>
    /// Parses a hex color string (such as <c>#5865F2</c> or <c>5865F2</c>) or decimal integer into a 24-bit RGB color.
    /// </summary>
    /// <param name="rawColor">The raw color string.</param>
    /// <returns>The parsed RGB color integer, or <see langword="null"/> when empty.</returns>
    private static int? ParseColor(string? rawColor)
    {
        if (string.IsNullOrWhiteSpace(rawColor))
        {
            return null;
        }

        string trimmed = rawColor.Trim();
        return trimmed.StartsWith('#')
            ? int.TryParse(trimmed[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int hex)
                ? hex
                : null
            : trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? int.TryParse(trimmed[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int prefixedHex)
                ? prefixedHex
                : null
            : int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out int dec)
            ? dec
            : null;
    }

    /// <summary>
    /// Acquires a <see cref="DiscordWorkspaceSessionLease"/> from <paramref name="context"/> and executes <paramref name="operation"/>.
    /// </summary>
    /// <param name="context">The active Action Block execution context.</param>
    /// <param name="operation">The callback to run with the leased session.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The optional action output value.</returns>
    private static async ValueTask<string?> ExecuteWithLeaseAsync(
        IActionExecutionContext context,
        Func<DiscordWorkspaceSessionLease, ValueTask<string?>> operation,
        CancellationToken cancellationToken)
    {
        IDiscordWorkspaceSessionProvider? sessionProvider = context.ServiceProvider?.GetService<IDiscordWorkspaceSessionProvider>();
        if (sessionProvider is null)
        {
            return null;
        }

        DiscordWorkspaceSessionLease? lease = await sessionProvider
            .GetSessionAsync(context.WorkspaceId, cancellationToken)
            .ConfigureAwait(false);
        if (lease is null)
        {
            return null;
        }

        await using (lease.ConfigureAwait(false))
        {
            return await operation(lease).ConfigureAwait(false);
        }
    }

    #endregion Private Helpers

    #region Action Handlers

    /// <summary>
    /// Action handler sending a rich embed message to a Discord channel (<c>discord.send_embed</c>).
    /// </summary>
    private sealed class SendEmbedActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "discord.send_embed";

        /// <inheritdoc/>
        public string PlatformId => _discordPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _messagingPath;

        /// <inheritdoc/>
        public string DisplayName => "Send Discord Embed";

        /// <inheritdoc/>
        public string RequiredPermissionKey => DiscordActionPermissions.SendEmbed;

        /// <inheritdoc/>
        public string DefaultOutputVariableName => "discordMessageId";

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("channelId", "Channel ID", ActionInputKind.TemplateString, IsRequired: true),
            new("title", "Embed Title", ActionInputKind.TemplateString, IsRequired: false),
            new("description", "Embed Description", ActionInputKind.TemplateString, IsRequired: true),
            new("color", "Hex Color (e.g. #5865F2)", ActionInputKind.TemplateString, IsRequired: false),
            new("content", "Message Content", ActionInputKind.TemplateString, IsRequired: false),
            new("footer", "Footer Text", ActionInputKind.TemplateString, IsRequired: false),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken)
        {
            string channelId = GetRequiredString(resolvedParameters, "channelId");
            string description = GetRequiredString(resolvedParameters, "description");
            string? title = GetOptionalString(resolvedParameters, "title");
            int? color = ParseColor(GetOptionalString(resolvedParameters, "color"));
            string? content = GetOptionalString(resolvedParameters, "content");
            string? footer = GetOptionalString(resolvedParameters, "footer");

            if (context.DryRun)
            {
                return ValueTask.FromResult<string?>($"[DryRun] embed -> {channelId}");
            }

            DiscordEmbed embed = new()
            {
                Title = title,
                Description = description,
                Color = color,
                Footer = footer is not null ? new DiscordEmbedFooter { Text = footer } : null,
            };

            return ExecuteWithLeaseAsync(
                context,
                async lease =>
                {
                    DiscordMessage sent = await lease.RestClient
                        .SendMessageAsync(
                            channelId,
                            new DiscordCreateMessageRequest { Content = content, Embeds = [embed] },
                            lease.WorkspaceRateLimitKey,
                            cancellationToken)
                        .ConfigureAwait(false);
                    return sent.Id;
                },
                cancellationToken);
        }
    }

    /// <summary>
    /// Action handler replying to or editing an interaction response (<c>discord.reply_interaction</c>).
    /// </summary>
    private sealed class ReplyInteractionActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "discord.reply_interaction";

        /// <inheritdoc/>
        public string PlatformId => _discordPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _interactionsPath;

        /// <inheritdoc/>
        public string DisplayName => "Reply to Discord Interaction";

        /// <inheritdoc/>
        public string RequiredPermissionKey => DiscordActionPermissions.ReplyInteraction;

        /// <inheritdoc/>
        public string DefaultOutputVariableName => "discordInteractionMessageId";

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("interactionToken", "Interaction Token", ActionInputKind.TemplateString, IsRequired: true),
            new("content", "Reply Content", ActionInputKind.TemplateString, IsRequired: true),
            new("ephemeral", "Ephemeral", ActionInputKind.Boolean, IsRequired: false, DefaultValue: "false"),
            new("mode", "Reply Mode", ActionInputKind.SelectList, IsRequired: false, DefaultValue: "edit_original", AllowedValues: ["edit_original", "followup"]),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken)
        {
            string token = GetRequiredString(resolvedParameters, "interactionToken");
            string content = GetRequiredString(resolvedParameters, "content");
            bool ephemeral = string.Equals(GetOptionalString(resolvedParameters, "ephemeral"), "true", StringComparison.OrdinalIgnoreCase);
            string mode = GetOptionalString(resolvedParameters, "mode") ?? "edit_original";

            return context.DryRun
                ? ValueTask.FromResult<string?>($"[DryRun] interaction-reply ({mode})")
                : ExecuteWithLeaseAsync(
                context,
                async lease =>
                {
                    if (string.IsNullOrWhiteSpace(lease.ApplicationId))
                    {
                        throw new InvalidOperationException($"Workspace {lease.WorkspaceId} does not have a configured Discord ApplicationId.");
                    }

                    if (string.Equals(mode, "followup", StringComparison.OrdinalIgnoreCase))
                    {
                        DiscordMessage msg = await lease.InteractionsClient
                            .CreateFollowupMessageAsync(
                                lease.ApplicationId,
                                token,
                                new DiscordExecuteWebhookRequest
                                {
                                    Content = content,
                                    Flags = ephemeral ? DiscordMessageFlags.Ephemeral : null,
                                },
                                lease.WorkspaceRateLimitKey,
                                cancellationToken)
                            .ConfigureAwait(false);
                        return msg.Id;
                    }

                    DiscordMessage edited = await lease.InteractionsClient
                        .EditOriginalInteractionResponseAsync(
                            lease.ApplicationId,
                            token,
                            new DiscordEditWebhookMessageRequest { Content = content },
                            lease.WorkspaceRateLimitKey,
                            cancellationToken)
                        .ConfigureAwait(false);
                    return edited.Id;
                },
                cancellationToken);
        }
    }

    /// <summary>
    /// Action handler timing out a Discord guild member (<c>discord.timeout_member</c>).
    /// </summary>
    private sealed class TimeoutMemberActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "discord.timeout_member";

        /// <inheritdoc/>
        public string PlatformId => _discordPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _moderationPath;

        /// <inheritdoc/>
        public string DisplayName => "Timeout Discord Member";

        /// <inheritdoc/>
        public string RequiredPermissionKey => DiscordActionPermissions.Timeout;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("userId", "User ID", ActionInputKind.TemplateString, IsRequired: true),
            new("durationSeconds", "Duration (seconds)", ActionInputKind.Integer, IsRequired: true, DefaultValue: "300"),
            new("reason", "Reason", ActionInputKind.TemplateString, IsRequired: false),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken)
        {
            string userId = GetRequiredString(resolvedParameters, "userId");
            int durationSeconds = GetOptionalInt(resolvedParameters, "durationSeconds") ?? 300;
            string? reason = GetOptionalString(resolvedParameters, "reason");

            if (durationSeconds <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(resolvedParameters), durationSeconds, "Timeout duration must be positive.");
            }

            if (context.DryRun)
            {
                return ValueTask.FromResult<string?>($"[DryRun] timeout {userId} for {durationSeconds}s");
            }

            DateTimeOffset until = context.TimeProvider.GetUtcNow().AddSeconds(Math.Min(durationSeconds, 2_419_200));

            return ExecuteWithLeaseAsync(
                context,
                async lease =>
                {
                    _ = await lease.RestClient
                        .TimeoutGuildMemberAsync(lease.GuildId, userId, until, reason, lease.WorkspaceRateLimitKey, cancellationToken)
                        .ConfigureAwait(false);
                    return userId;
                },
                cancellationToken);
        }
    }

    /// <summary>
    /// Action handler kicking a Discord guild member (<c>discord.kick_member</c>).
    /// </summary>
    private sealed class KickMemberActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "discord.kick_member";

        /// <inheritdoc/>
        public string PlatformId => _discordPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _moderationPath;

        /// <inheritdoc/>
        public string DisplayName => "Kick Discord Member";

        /// <inheritdoc/>
        public string RequiredPermissionKey => DiscordActionPermissions.Kick;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("userId", "User ID", ActionInputKind.TemplateString, IsRequired: true),
            new("reason", "Reason", ActionInputKind.TemplateString, IsRequired: false),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken)
        {
            string userId = GetRequiredString(resolvedParameters, "userId");
            string? reason = GetOptionalString(resolvedParameters, "reason");

            return context.DryRun
                ? ValueTask.FromResult<string?>($"[DryRun] kick {userId}")
                : ExecuteWithLeaseAsync(
                context,
                async lease =>
                {
                    await lease.RestClient
                        .KickGuildMemberAsync(lease.GuildId, userId, reason, lease.WorkspaceRateLimitKey, cancellationToken)
                        .ConfigureAwait(false);
                    return userId;
                },
                cancellationToken);
        }
    }

    /// <summary>
    /// Action handler banning a Discord guild member (<c>discord.ban_member</c>).
    /// </summary>
    private sealed class BanMemberActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "discord.ban_member";

        /// <inheritdoc/>
        public string PlatformId => _discordPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _moderationPath;

        /// <inheritdoc/>
        public string DisplayName => "Ban Discord Member";

        /// <inheritdoc/>
        public string RequiredPermissionKey => DiscordActionPermissions.Ban;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("userId", "User ID", ActionInputKind.TemplateString, IsRequired: true),
            new("deleteMessageSeconds", "Delete Message Seconds (0-604800)", ActionInputKind.Integer, IsRequired: false, DefaultValue: "0"),
            new("reason", "Reason", ActionInputKind.TemplateString, IsRequired: false),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken)
        {
            string userId = GetRequiredString(resolvedParameters, "userId");
            int? deleteMessageSeconds = GetOptionalInt(resolvedParameters, "deleteMessageSeconds");
            string? reason = GetOptionalString(resolvedParameters, "reason");

            return context.DryRun
                ? ValueTask.FromResult<string?>($"[DryRun] ban {userId}")
                : ExecuteWithLeaseAsync(
                context,
                async lease =>
                {
                    await lease.RestClient
                        .BanGuildMemberAsync(lease.GuildId, userId, deleteMessageSeconds, reason, lease.WorkspaceRateLimitKey, cancellationToken)
                        .ConfigureAwait(false);
                    return userId;
                },
                cancellationToken);
        }
    }

    /// <summary>
    /// Action handler unbanning a Discord guild member (<c>discord.unban_member</c>).
    /// </summary>
    private sealed class UnbanMemberActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "discord.unban_member";

        /// <inheritdoc/>
        public string PlatformId => _discordPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _moderationPath;

        /// <inheritdoc/>
        public string DisplayName => "Unban Discord Member";

        /// <inheritdoc/>
        public string RequiredPermissionKey => DiscordActionPermissions.Unban;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("userId", "User ID", ActionInputKind.TemplateString, IsRequired: true),
            new("reason", "Reason", ActionInputKind.TemplateString, IsRequired: false),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken)
        {
            string userId = GetRequiredString(resolvedParameters, "userId");
            string? reason = GetOptionalString(resolvedParameters, "reason");

            return context.DryRun
                ? ValueTask.FromResult<string?>($"[DryRun] unban {userId}")
                : ExecuteWithLeaseAsync(
                context,
                async lease =>
                {
                    await lease.RestClient
                        .UnbanGuildMemberAsync(lease.GuildId, userId, reason, lease.WorkspaceRateLimitKey, cancellationToken)
                        .ConfigureAwait(false);
                    return userId;
                },
                cancellationToken);
        }
    }

    /// <summary>
    /// Action handler bulk-deleting messages in a Discord channel (<c>discord.purge_messages</c>).
    /// </summary>
    private sealed class PurgeMessagesActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "discord.purge_messages";

        /// <inheritdoc/>
        public string PlatformId => _discordPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _moderationPath;

        /// <inheritdoc/>
        public string DisplayName => "Purge Discord Messages";

        /// <inheritdoc/>
        public string RequiredPermissionKey => DiscordActionPermissions.Purge;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("channelId", "Channel ID", ActionInputKind.TemplateString, IsRequired: true),
            new("messageIds", "Comma-Separated Message IDs (2-100)", ActionInputKind.TemplateString, IsRequired: true),
            new("reason", "Reason", ActionInputKind.TemplateString, IsRequired: false),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken)
        {
            string channelId = GetRequiredString(resolvedParameters, "channelId");
            string rawIds = GetRequiredString(resolvedParameters, "messageIds");
            string? reason = GetOptionalString(resolvedParameters, "reason");

            string[] ids =
            [
                .. rawIds.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            ];

            return ids.Length == 0
                ? throw new ArgumentException("At least one messageId is required.", nameof(resolvedParameters))
                : context.DryRun
                ? ValueTask.FromResult<string?>($"[DryRun] purge {ids.Length} messages in {channelId}")
                : ExecuteWithLeaseAsync(
                context,
                async lease =>
                {
                    if (ids.Length == 1)
                    {
                        await lease.RestClient
                            .DeleteMessageAsync(channelId, ids[0], reason, lease.WorkspaceRateLimitKey, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    else
                    {
                        await lease.RestClient
                            .BulkDeleteMessagesAsync(channelId, ids, reason, lease.WorkspaceRateLimitKey, cancellationToken)
                            .ConfigureAwait(false);
                    }

                    return ids.Length.ToString(CultureInfo.InvariantCulture);
                },
                cancellationToken);
        }
    }

    /// <summary>
    /// Action handler configuring slowmode delay on a Discord channel (<c>discord.set_slowmode</c>).
    /// </summary>
    private sealed class SetSlowmodeActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "discord.set_slowmode";

        /// <inheritdoc/>
        public string PlatformId => _discordPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _channelsPath;

        /// <inheritdoc/>
        public string DisplayName => "Set Discord Channel Slowmode";

        /// <inheritdoc/>
        public string RequiredPermissionKey => DiscordActionPermissions.Slowmode;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("channelId", "Channel ID", ActionInputKind.TemplateString, IsRequired: true),
            new("seconds", "Slowmode Seconds (0-21600)", ActionInputKind.Integer, IsRequired: true),
            new("reason", "Reason", ActionInputKind.TemplateString, IsRequired: false),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken)
        {
            string channelId = GetRequiredString(resolvedParameters, "channelId");
            int seconds = GetOptionalInt(resolvedParameters, "seconds") ?? 0;
            string? reason = GetOptionalString(resolvedParameters, "reason");

            return seconds is < 0 or > 21_600
                ? throw new ArgumentOutOfRangeException(nameof(resolvedParameters), seconds, "Slowmode seconds must be between 0 and 21600.")
                : context.DryRun
                ? ValueTask.FromResult<string?>($"[DryRun] slowmode {channelId}={seconds}s")
                : ExecuteWithLeaseAsync(
                context,
                async lease =>
                {
                    DiscordChannel updated = await lease.RestClient
                        .SetChannelSlowmodeAsync(channelId, seconds, reason, lease.WorkspaceRateLimitKey, cancellationToken)
                        .ConfigureAwait(false);
                    return (updated.RateLimitPerUser ?? seconds).ToString(CultureInfo.InvariantCulture);
                },
                cancellationToken);
        }
    }

    /// <summary>
    /// Action handler modifying Discord channel metadata (<c>discord.manage_channel</c>).
    /// </summary>
    private sealed class ManageChannelActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "discord.manage_channel";

        /// <inheritdoc/>
        public string PlatformId => _discordPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _channelsPath;

        /// <inheritdoc/>
        public string DisplayName => "Manage Discord Channel";

        /// <inheritdoc/>
        public string RequiredPermissionKey => DiscordActionPermissions.ManageChannel;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("channelId", "Channel ID", ActionInputKind.TemplateString, IsRequired: true),
            new("name", "Channel Name", ActionInputKind.TemplateString, IsRequired: false),
            new("topic", "Channel Topic", ActionInputKind.TemplateString, IsRequired: false),
            new("rateLimitPerUser", "Slowmode Seconds", ActionInputKind.Integer, IsRequired: false),
            new("nsfw", "NSFW", ActionInputKind.Boolean, IsRequired: false),
            new("reason", "Reason", ActionInputKind.TemplateString, IsRequired: false),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken)
        {
            string channelId = GetRequiredString(resolvedParameters, "channelId");
            string? name = GetOptionalString(resolvedParameters, "name");
            string? topic = GetOptionalString(resolvedParameters, "topic");
            int? slowmode = GetOptionalInt(resolvedParameters, "rateLimitPerUser");
            string? nsfwText = GetOptionalString(resolvedParameters, "nsfw");
            bool? nsfw = nsfwText is null ? null : string.Equals(nsfwText, "true", StringComparison.OrdinalIgnoreCase);
            string? reason = GetOptionalString(resolvedParameters, "reason");

            return context.DryRun
                ? ValueTask.FromResult<string?>($"[DryRun] modify channel {channelId}")
                : ExecuteWithLeaseAsync(
                context,
                async lease =>
                {
                    DiscordChannel updated = await lease.RestClient
                        .ModifyChannelAsync(
                            channelId,
                            new DiscordModifyChannelRequest
                            {
                                Name = name,
                                Topic = topic,
                                RateLimitPerUser = slowmode,
                                Nsfw = nsfw,
                            },
                            reason,
                            lease.WorkspaceRateLimitKey,
                            cancellationToken)
                        .ConfigureAwait(false);
                    return updated.Id;
                },
                cancellationToken);
        }
    }

    /// <summary>
    /// Action handler adding a Discord guild role to a member (<c>discord.add_role</c>).
    /// </summary>
    private sealed class AddRoleActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "discord.add_role";

        /// <inheritdoc/>
        public string PlatformId => _discordPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _rolesPath;

        /// <inheritdoc/>
        public string DisplayName => "Add Discord Role";

        /// <inheritdoc/>
        public string RequiredPermissionKey => DiscordActionPermissions.AddRole;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("userId", "User ID", ActionInputKind.TemplateString, IsRequired: true),
            new("roleId", "Role ID", ActionInputKind.TemplateString, IsRequired: true),
            new("reason", "Reason", ActionInputKind.TemplateString, IsRequired: false),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken)
        {
            string userId = GetRequiredString(resolvedParameters, "userId");
            string roleId = GetRequiredString(resolvedParameters, "roleId");
            string? reason = GetOptionalString(resolvedParameters, "reason");

            return context.DryRun
                ? ValueTask.FromResult<string?>($"[DryRun] add role {roleId} to {userId}")
                : ExecuteWithLeaseAsync(
                context,
                async lease =>
                {
                    await lease.RestClient
                        .AddGuildMemberRoleAsync(lease.GuildId, userId, roleId, reason, lease.WorkspaceRateLimitKey, cancellationToken)
                        .ConfigureAwait(false);
                    return roleId;
                },
                cancellationToken);
        }
    }

    /// <summary>
    /// Action handler removing a Discord guild role from a member (<c>discord.remove_role</c>).
    /// </summary>
    private sealed class RemoveRoleActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "discord.remove_role";

        /// <inheritdoc/>
        public string PlatformId => _discordPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _rolesPath;

        /// <inheritdoc/>
        public string DisplayName => "Remove Discord Role";

        /// <inheritdoc/>
        public string RequiredPermissionKey => DiscordActionPermissions.RemoveRole;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("userId", "User ID", ActionInputKind.TemplateString, IsRequired: true),
            new("roleId", "Role ID", ActionInputKind.TemplateString, IsRequired: true),
            new("reason", "Reason", ActionInputKind.TemplateString, IsRequired: false),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken)
        {
            string userId = GetRequiredString(resolvedParameters, "userId");
            string roleId = GetRequiredString(resolvedParameters, "roleId");
            string? reason = GetOptionalString(resolvedParameters, "reason");

            return context.DryRun
                ? ValueTask.FromResult<string?>($"[DryRun] remove role {roleId} from {userId}")
                : ExecuteWithLeaseAsync(
                context,
                async lease =>
                {
                    await lease.RestClient
                        .RemoveGuildMemberRoleAsync(lease.GuildId, userId, roleId, reason, lease.WorkspaceRateLimitKey, cancellationToken)
                        .ConfigureAwait(false);
                    return roleId;
                },
                cancellationToken);
        }
    }

    /// <summary>
    /// Action handler temporarily assigning a Discord role and scheduling expiration in <see cref="IWorkspaceKeyValueStore"/> (<c>discord.temp_role</c>).
    /// </summary>
    private sealed class TempRoleActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "discord.temp_role";

        /// <inheritdoc/>
        public string PlatformId => _discordPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _rolesPath;

        /// <inheritdoc/>
        public string DisplayName => "Grant Temporary Discord Role";

        /// <inheritdoc/>
        public string RequiredPermissionKey => DiscordActionPermissions.TempRole;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("userId", "User ID", ActionInputKind.TemplateString, IsRequired: true),
            new("roleId", "Role ID", ActionInputKind.TemplateString, IsRequired: true),
            new("durationSeconds", "Duration (seconds)", ActionInputKind.Integer, IsRequired: true, DefaultValue: "3600"),
            new("reason", "Reason", ActionInputKind.TemplateString, IsRequired: false),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken)
        {
            string userId = GetRequiredString(resolvedParameters, "userId");
            string roleId = GetRequiredString(resolvedParameters, "roleId");
            int durationSeconds = GetOptionalInt(resolvedParameters, "durationSeconds") ?? 3600;
            string? reason = GetOptionalString(resolvedParameters, "reason");

            if (durationSeconds <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(resolvedParameters), durationSeconds, "Temporary role duration must be positive.");
            }

            if (context.DryRun)
            {
                return ValueTask.FromResult<string?>($"[DryRun] temp role {roleId} to {userId} for {durationSeconds}s");
            }

            DateTimeOffset expiresAtUtc = context.TimeProvider.GetUtcNow().AddSeconds(durationSeconds);

            return ExecuteWithLeaseAsync(
                context,
                async lease =>
                {
                    await lease.RestClient
                        .AddGuildMemberRoleAsync(lease.GuildId, userId, roleId, reason, lease.WorkspaceRateLimitKey, cancellationToken)
                        .ConfigureAwait(false);

                    IWorkspaceKeyValueStore? kvStore = context.ServiceProvider?.GetService<IWorkspaceKeyValueStore>();
                    if (kvStore is not null)
                    {
                        string key = $"{userId}:{roleId}";
                        await kvStore
                            .SetAsync(
                                context.WorkspaceId,
                                TempRolesTable,
                                TempRolesSection,
                                key,
                                expiresAtUtc.ToString("O", CultureInfo.InvariantCulture),
                                cancellationToken)
                            .ConfigureAwait(false);
                    }

                    return expiresAtUtc.ToString("O", CultureInfo.InvariantCulture);
                },
                cancellationToken);
        }
    }

    /// <summary>
    /// Action handler sending a message via a guild-validated Discord webhook (<c>discord.send_webhook</c>).
    /// </summary>
    private sealed class SendWebhookActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "discord.send_webhook";

        /// <inheritdoc/>
        public string PlatformId => _discordPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _webhooksPath;

        /// <inheritdoc/>
        public string DisplayName => "Send Guild-Scoped Discord Webhook";

        /// <inheritdoc/>
        public string RequiredPermissionKey => DiscordActionPermissions.WebhookSend;

        /// <inheritdoc/>
        public string DefaultOutputVariableName => "discordWebhookMessageId";

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("webhookId", "Webhook ID", ActionInputKind.TemplateString, IsRequired: false),
            new("webhookToken", "Webhook Token", ActionInputKind.TemplateString, IsRequired: false),
            new("webhookUrl", "Webhook URL", ActionInputKind.TemplateString, IsRequired: false),
            new("content", "Message Content", ActionInputKind.TemplateString, IsRequired: true),
            new("username", "Override Username", ActionInputKind.TemplateString, IsRequired: false),
            new("avatarUrl", "Override Avatar URL", ActionInputKind.TemplateString, IsRequired: false),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken)
        {
            string? webhookId = GetOptionalString(resolvedParameters, "webhookId");
            string? webhookToken = GetOptionalString(resolvedParameters, "webhookToken");
            string? rawWebhookUrl = GetOptionalString(resolvedParameters, "webhookUrl");
            string content = GetRequiredString(resolvedParameters, "content");
            string? username = GetOptionalString(resolvedParameters, "username");
            string? rawAvatarUrl = GetOptionalString(resolvedParameters, "avatarUrl");

            Uri? webhookUri = rawWebhookUrl is not null && Uri.TryCreate(rawWebhookUrl, UriKind.Absolute, out Uri? parsedUrl)
                ? parsedUrl
                : null;
            if (rawWebhookUrl is not null && webhookUri is null)
            {
                throw new ArgumentException("Webhook URL must be a valid absolute URI.", nameof(resolvedParameters));
            }

            Uri? avatarUri = rawAvatarUrl is not null && Uri.TryCreate(rawAvatarUrl, UriKind.Absolute, out Uri? parsedAvatar)
                ? parsedAvatar
                : null;

            return context.DryRun
                ? ValueTask.FromResult<string?>($"[DryRun] webhook -> {webhookId ?? rawWebhookUrl}")
                : ExecuteWithLeaseAsync(
                context,
                async lease =>
                {
                    DiscordWebhookGuardService guard = context.ServiceProvider?.GetService<DiscordWebhookGuardService>()
                        ?? new DiscordWebhookGuardService();

                    DiscordMessage? sent = await guard
                        .ExecuteGuildScopedWebhookAsync(
                            lease,
                            new DiscordExecuteWebhookRequest
                            {
                                Content = content,
                                Username = username,
                                AvatarUrl = avatarUri,
                            },
                            webhookId: webhookId,
                            webhookToken: webhookToken,
                            webhookUrl: webhookUri,
                            wait: true,
                            cancellationToken: cancellationToken)
                        .ConfigureAwait(false);

                    return sent?.Id;
                },
                cancellationToken);
        }
    }

    #endregion Action Handlers
}
