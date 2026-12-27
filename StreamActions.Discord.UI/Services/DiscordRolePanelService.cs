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
using StreamActions.Abstractions.Storage;
using StreamActions.Discord.Components;
using StreamActions.Discord.Interactions;
using StreamActions.Discord.Models;
using StreamActions.Discord.Permissions;
using StreamActions.Discord.Rest;
using StreamActions.Discord.UI.Abstractions;
using System.Text.Json;

namespace StreamActions.Discord.UI.Services;

/// <summary>
/// Publishes and handles persistent self-assignable Discord role panels across button, select-menu, and reaction modes
/// (toggle, single-choice, multi-choice, and exclusive) with strict <see cref="DiscordRoleHierarchy"/> enforcement.
/// </summary>
public sealed class DiscordRolePanelService
{
    #region Public Constants

    /// <summary>
    /// Custom ID prefix shared by role panel buttons and select menus.
    /// </summary>
    public const string CustomIdPrefix = "sa:rolepanel:";

    #endregion Public Constants

    #region Private Constants

    /// <summary>
    /// Key-value table storing role panel definitions.
    /// </summary>
    private const string _panelTable = "discord_role_panels";

    /// <summary>
    /// Key-value section storing role panel definitions.
    /// </summary>
    private const string _panelSection = "panels";

    /// <summary>
    /// Cached JSON serializer options.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    #endregion Private Constants

    #region Private Fields

    /// <summary>
    /// Workspace key-value store persisting panel definitions.
    /// </summary>
    private readonly IWorkspaceKeyValueStore _kvStore;

    /// <summary>
    /// Optional service scope factory for resolving workspace sessions.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Optional direct session provider override for unit testing.
    /// </summary>
    private readonly IDiscordWorkspaceSessionProvider? _sessionProvider;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordRolePanelService"/> class for dependency injection.
    /// </summary>
    /// <param name="kvStore">The workspace key-value store.</param>
    /// <param name="scopeFactory">The DI scope factory used to resolve workspace sessions.</param>
    [ActivatorUtilitiesConstructor]
    public DiscordRolePanelService(
        IWorkspaceKeyValueStore kvStore,
        IServiceScopeFactory scopeFactory)
    {
        ArgumentNullException.ThrowIfNull(kvStore);
        ArgumentNullException.ThrowIfNull(scopeFactory);

        this._kvStore = kvStore;
        this._scopeFactory = scopeFactory;
    }

    #endregion Public Constructors

    #region Internal Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordRolePanelService"/> class with explicit test doubles.
    /// </summary>
    /// <param name="kvStore">The workspace key-value store.</param>
    /// <param name="sessionProvider">The Discord workspace session provider.</param>
    internal DiscordRolePanelService(
        IWorkspaceKeyValueStore kvStore,
        IDiscordWorkspaceSessionProvider sessionProvider)
    {
        ArgumentNullException.ThrowIfNull(kvStore);
        ArgumentNullException.ThrowIfNull(sessionProvider);

        this._kvStore = kvStore;
        this._sessionProvider = sessionProvider;
    }

    #endregion Internal Constructors

    #region Public Methods

    /// <summary>
    /// Lists all configured <see cref="DiscordRolePanelConfig"/> entries for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The list of configured role panels.</returns>
    public async ValueTask<IReadOnlyList<DiscordRolePanelConfig>> GetPanelsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<string> keys = await this._kvStore
            .GetKeysAsync(workspaceId, _panelTable, _panelSection, cancellationToken)
            .ConfigureAwait(false);

        List<DiscordRolePanelConfig> panels = [];
        foreach (string key in keys)
        {
            string? json = await this._kvStore
                .GetStringAsync(workspaceId, _panelTable, _panelSection, key, ct: cancellationToken)
                .ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(json))
            {
                continue;
            }

            DiscordRolePanelConfig? panel = JsonSerializer.Deserialize<DiscordRolePanelConfig>(json, _jsonOptions);
            if (panel is not null)
            {
                panels.Add(panel);
            }
        }

        return panels;
    }

    /// <summary>
    /// Persists a <see cref="DiscordRolePanelConfig"/> without publishing to Discord.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="panel">The panel configuration.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    public ValueTask SavePanelAsync(
        Guid workspaceId,
        DiscordRolePanelConfig panel,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(panel);
        ArgumentException.ThrowIfNullOrWhiteSpace(panel.PanelId);

        string json = JsonSerializer.Serialize(panel, _jsonOptions);
        return this._kvStore.SetAsync(workspaceId, _panelTable, _panelSection, panel.PanelId.Trim(), json, cancellationToken);
    }

    /// <summary>
    /// Validates role hierarchy safety, publishes or updates the role panel message in Discord,
    /// attaches interactive components or reactions, and saves the resulting message ID.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="panel">The panel configuration to publish.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated <see cref="DiscordRolePanelConfig"/> with its published <see cref="DiscordRolePanelConfig.MessageId"/>.</returns>
    public async ValueTask<DiscordRolePanelConfig> PublishPanelAsync(
        Guid workspaceId,
        DiscordRolePanelConfig panel,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(panel);
        ArgumentException.ThrowIfNullOrWhiteSpace(panel.PanelId);
        _ = DiscordSnowflake.Validate(panel.ChannelId, nameof(panel));

        DiscordWorkspaceSessionLease lease = await this.AcquireLeaseAsync(workspaceId, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Discord session is unavailable for workspace {workspaceId}.");

        await using (lease.ConfigureAwait(false))
        {
            await ValidatePanelRolesManageableAsync(lease, panel.Options, cancellationToken).ConfigureAwait(false);

            DiscordEmbed embed = new()
            {
                Title = string.IsNullOrWhiteSpace(panel.Title) ? "Role Selection" : panel.Title,
                Description = string.IsNullOrWhiteSpace(panel.Description) ? "Choose your roles below." : panel.Description,
                Color = 0x5865F2,
            };

            IReadOnlyList<DiscordMessageComponent> components = BuildComponents(panel);

            DiscordMessage sentMessage = !string.IsNullOrWhiteSpace(panel.MessageId) && DiscordSnowflake.IsValid(panel.MessageId)
                ? await lease.RestClient
                    .EditMessageAsync(
                        panel.ChannelId,
                        panel.MessageId,
                        new DiscordEditMessageRequest { Embeds = [embed], Components = components },
                        lease.WorkspaceRateLimitKey,
                        cancellationToken)
                    .ConfigureAwait(false)
                : await lease.RestClient
                    .SendMessageAsync(
                        panel.ChannelId,
                        new DiscordCreateMessageRequest { Embeds = [embed], Components = components },
                        lease.WorkspaceRateLimitKey,
                        cancellationToken)
                    .ConfigureAwait(false);
            if (panel.Style == DiscordRolePanelStyles.Reactions && !string.IsNullOrWhiteSpace(sentMessage.Id))
            {
                foreach (DiscordRolePanelOption option in panel.Options)
                {
                    if (!string.IsNullOrWhiteSpace(option.Emoji))
                    {
                        await lease.RestClient
                            .CreateReactionAsync(
                                panel.ChannelId,
                                sentMessage.Id,
                                option.Emoji.Trim(),
                                lease.WorkspaceRateLimitKey,
                                cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
            }

            DiscordRolePanelConfig updated = panel with { MessageId = sentMessage.Id };
            await this.SavePanelAsync(workspaceId, updated, cancellationToken).ConfigureAwait(false);
            return updated;
        }
    }

    /// <summary>
    /// Handles a role panel button or select-menu interaction and replies ephemerally.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="interaction">The incoming <see cref="DiscordInteraction"/>.</param>
    /// <param name="lifecycle">The interaction lifecycle manager.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the interaction belonged to a role panel; otherwise, <see langword="false"/>.</returns>
    public async ValueTask<bool> TryHandleComponentInteractionAsync(
        Guid workspaceId,
        DiscordInteraction interaction,
        DiscordInteractionLifecycle lifecycle,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(interaction);
        ArgumentNullException.ThrowIfNull(lifecycle);

        string? customId = interaction.Data?.CustomId;
        if (string.IsNullOrWhiteSpace(customId)
            || !customId.StartsWith(CustomIdPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string remainder = customId[CustomIdPrefix.Length..];
        string[] parts = remainder.Split(':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            return false;
        }

        string panelId = parts[0];
        IReadOnlyList<DiscordRolePanelConfig> panels = await this.GetPanelsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        DiscordRolePanelConfig? panel = panels.FirstOrDefault(p => string.Equals(p.PanelId, panelId, StringComparison.OrdinalIgnoreCase));
        if (panel is null)
        {
            await lifecycle.RespondImmediateAsync(
                new DiscordInteractionCallbackData
                {
                    Content = "This role panel is no longer configured.",
                    Flags = DiscordMessageFlags.Ephemeral,
                },
                cancellationToken).ConfigureAwait(false);
            return true;
        }

        string? userId = interaction.Member?.User?.Id ?? interaction.User?.Id;
        if (string.IsNullOrWhiteSpace(userId))
        {
            return true;
        }

        IReadOnlyList<string> selectedRoleIds = parts.Length >= 2
            ? [parts[1]]
            : interaction.Data?.Values ?? [];

        await lifecycle.DeferAsync(ephemeral: true, cancellationToken).ConfigureAwait(false);

        string summary = await this
            .ApplyPanelSelectionAsync(workspaceId, panel, userId, selectedRoleIds, interaction.Member?.Roles, isExplicitAdd: null, cancellationToken)
            .ConfigureAwait(false);

        _ = await lifecycle.EditOriginalAsync(
            new DiscordEditWebhookMessageRequest { Content = summary },
            cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Handles a reaction add/remove event on a reaction-mode role panel message.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="channelId">The channel snowflake ID.</param>
    /// <param name="messageId">The message snowflake ID.</param>
    /// <param name="userId">The reacting user snowflake ID.</param>
    /// <param name="emoji">The emoji identifier or Unicode string.</param>
    /// <param name="added"><see langword="true"/> for reaction add; <see langword="false"/> for reaction remove.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if a reaction role panel matched and processed the event; otherwise, <see langword="false"/>.</returns>
    public async ValueTask<bool> TryHandleReactionAsync(
        Guid workspaceId,
        string channelId,
        string messageId,
        string userId,
        string emoji,
        bool added,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(channelId) || string.IsNullOrWhiteSpace(messageId) || string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(emoji))
        {
            return false;
        }

        IReadOnlyList<DiscordRolePanelConfig> panels = await this.GetPanelsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        DiscordRolePanelConfig? panel = panels.FirstOrDefault(p =>
            p.Style == DiscordRolePanelStyles.Reactions
            && string.Equals(p.ChannelId, channelId, StringComparison.Ordinal)
            && string.Equals(p.MessageId, messageId, StringComparison.Ordinal));

        if (panel is null)
        {
            return false;
        }

        DiscordRolePanelOption? option = panel.Options.FirstOrDefault(o =>
            !string.IsNullOrWhiteSpace(o.Emoji)
            && string.Equals(o.Emoji.Trim(), emoji.Trim(), StringComparison.OrdinalIgnoreCase));

        if (option is null)
        {
            return false;
        }

        _ = await this
            .ApplyPanelSelectionAsync(workspaceId, panel, userId, [option.RoleId], currentMemberRoles: null, isExplicitAdd: added, cancellationToken)
            .ConfigureAwait(false);
        return true;
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Applies role additions and removals according to <paramref name="panel"/>'s <see cref="DiscordRolePanelModes"/>
    /// while strictly enforcing <see cref="DiscordRoleHierarchy"/> rules.
    /// </summary>
    private async ValueTask<string> ApplyPanelSelectionAsync(
        Guid workspaceId,
        DiscordRolePanelConfig panel,
        string userId,
        IReadOnlyList<string> selectedRoleIds,
        IReadOnlyList<string>? currentMemberRoles,
        bool? isExplicitAdd,
        CancellationToken cancellationToken)
    {
        DiscordWorkspaceSessionLease? lease = await this.AcquireLeaseAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return "Discord bot session is unavailable.";
        }

        await using (lease.ConfigureAwait(false))
        {
            (IReadOnlyList<DiscordRole> guildRoles, IReadOnlyCollection<string> botRoles, bool botIsOwner) = await LoadBotHierarchyContextAsync(lease, cancellationToken).ConfigureAwait(false);

            IReadOnlyList<string> memberRoles = currentMemberRoles
                ?? (await lease.RestClient.GetGuildMemberAsync(lease.GuildId, userId, lease.WorkspaceRateLimitKey, cancellationToken).ConfigureAwait(false)).Roles
                ?? [];

            HashSet<string> heldSet = new(memberRoles, StringComparer.Ordinal);
            HashSet<string> panelRoleSet = new(panel.Options.Select(static o => o.RoleId), StringComparer.Ordinal);
            HashSet<string> selectedSet = new(selectedRoleIds.Where(panelRoleSet.Contains), StringComparer.Ordinal);

            List<string> rolesToAdd = [];
            List<string> rolesToRemove = [];

            if (isExplicitAdd.HasValue)
            {
                foreach (string roleId in selectedSet)
                {
                    if (isExplicitAdd.Value)
                    {
                        if (!heldSet.Contains(roleId))
                        {
                            rolesToAdd.Add(roleId);
                        }

                        if (panel.Mode is DiscordRolePanelModes.SingleChoice or DiscordRolePanelModes.Exclusive)
                        {
                            foreach (string existingPanelRole in panelRoleSet.Where(r => r != roleId && heldSet.Contains(r)))
                            {
                                rolesToRemove.Add(existingPanelRole);
                            }
                        }
                    }
                    else if (heldSet.Contains(roleId))
                    {
                        rolesToRemove.Add(roleId);
                    }
                }
            }
            else if (panel.Mode is DiscordRolePanelModes.SingleChoice or DiscordRolePanelModes.Exclusive)
            {
                string? targetRole = selectedSet.FirstOrDefault();
                if (targetRole is null)
                {
                    foreach (string existing in panelRoleSet.Where(heldSet.Contains))
                    {
                        rolesToRemove.Add(existing);
                    }
                }
                else if (heldSet.Contains(targetRole) && panel.Mode == DiscordRolePanelModes.SingleChoice)
                {
                    rolesToRemove.Add(targetRole);
                }
                else
                {
                    if (!heldSet.Contains(targetRole))
                    {
                        rolesToAdd.Add(targetRole);
                    }

                    foreach (string otherRole in panelRoleSet.Where(r => r != targetRole && heldSet.Contains(r)))
                    {
                        rolesToRemove.Add(otherRole);
                    }
                }
            }
            else if (panel.Mode == DiscordRolePanelModes.Toggle)
            {
                foreach (string roleId in selectedSet)
                {
                    if (heldSet.Contains(roleId))
                    {
                        rolesToRemove.Add(roleId);
                    }
                    else
                    {
                        rolesToAdd.Add(roleId);
                    }
                }
            }
            else
            {
                foreach (string roleId in selectedSet.Where(r => !heldSet.Contains(r)))
                {
                    rolesToAdd.Add(roleId);
                }

                if (panel.Style == DiscordRolePanelStyles.SelectMenu)
                {
                    foreach (string deselected in panelRoleSet.Where(r => !selectedSet.Contains(r) && heldSet.Contains(r)))
                    {
                        rolesToRemove.Add(deselected);
                    }
                }
            }

            foreach (string roleId in rolesToAdd.Concat(rolesToRemove))
            {
                if (!DiscordRoleMappingService.CanManageTargetRole(guildRoles, botRoles, roleId, botIsOwner))
                {
                    return $"Bot lacks role hierarchy permission to manage role `{roleId}`.";
                }
            }

            foreach (string roleId in rolesToRemove.Distinct(StringComparer.Ordinal))
            {
                await lease.RestClient
                    .RemoveGuildMemberRoleAsync(lease.GuildId, userId, roleId, $"Role panel '{panel.PanelId}'", lease.WorkspaceRateLimitKey, cancellationToken)
                    .ConfigureAwait(false);
            }

            foreach (string roleId in rolesToAdd.Distinct(StringComparer.Ordinal))
            {
                await lease.RestClient
                    .AddGuildMemberRoleAsync(lease.GuildId, userId, roleId, $"Role panel '{panel.PanelId}'", lease.WorkspaceRateLimitKey, cancellationToken)
                    .ConfigureAwait(false);
            }

            return $"Updated roles: +{rolesToAdd.Count} / -{rolesToRemove.Count}.";
        }
    }

    /// <summary>
    /// Validates that every role configured in <paramref name="options"/> is below the bot's highest role in the guild hierarchy.
    /// </summary>
    private static async ValueTask ValidatePanelRolesManageableAsync(
        DiscordWorkspaceSessionLease lease,
        IReadOnlyList<DiscordRolePanelOption> options,
        CancellationToken cancellationToken)
    {
        if (options.Count == 0)
        {
            return;
        }

        (IReadOnlyList<DiscordRole> guildRoles, IReadOnlyCollection<string> botRoles, bool botIsOwner) =
            await LoadBotHierarchyContextAsync(lease, cancellationToken).ConfigureAwait(false);

        foreach (DiscordRolePanelOption option in options)
        {
            if (!DiscordRoleMappingService.CanManageTargetRole(guildRoles, botRoles, option.RoleId, botIsOwner))
            {
                throw new InvalidOperationException(
                    $"Role '{option.RoleId}' cannot be managed by the bot due to Discord role hierarchy or managed-role restrictions.");
            }
        }
    }

    /// <summary>
    /// Loads guild roles and bot role positions for <see cref="DiscordRoleHierarchy"/> validation.
    /// </summary>
    private static async ValueTask<(IReadOnlyList<DiscordRole> GuildRoles, IReadOnlyCollection<string> BotRoles, bool BotIsOwner)> LoadBotHierarchyContextAsync(
        DiscordWorkspaceSessionLease lease,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<DiscordRole> guildRoles = await lease.RestClient
            .GetGuildRolesAsync(lease.GuildId, lease.WorkspaceRateLimitKey, cancellationToken)
            .ConfigureAwait(false);

        DiscordGuild guild = await lease.RestClient
            .GetGuildAsync(lease.GuildId, withCounts: false, lease.WorkspaceRateLimitKey, cancellationToken)
            .ConfigureAwait(false);

        DiscordUser botUser = await lease.RestClient
            .GetCurrentUserAsync(lease.WorkspaceRateLimitKey, cancellationToken)
            .ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(botUser.Id))
        {
            return (guildRoles, [], false);
        }

        bool isOwner = string.Equals(guild.OwnerId, botUser.Id, StringComparison.Ordinal);
        DiscordGuildMember botMember = await lease.RestClient
            .GetGuildMemberAsync(lease.GuildId, botUser.Id, lease.WorkspaceRateLimitKey, cancellationToken)
            .ConfigureAwait(false);

        return (guildRoles, botMember.Roles ?? [], isOwner);
    }

    /// <summary>
    /// Builds Discord Action Row components for a button or select-menu role panel.
    /// </summary>
    private static List<DiscordMessageComponent> BuildComponents(DiscordRolePanelConfig panel)
    {
        if (panel.Style == DiscordRolePanelStyles.Reactions || panel.Options.Count == 0)
        {
            return [];
        }

        if (panel.Style == DiscordRolePanelStyles.SelectMenu)
        {
            int maxValues = panel.Mode is DiscordRolePanelModes.SingleChoice or DiscordRolePanelModes.Exclusive
                ? 1
                : Math.Min(25, panel.Options.Count);

            DiscordStringSelectComponent select = new()
            {
                CustomId = $"{CustomIdPrefix}{panel.PanelId}",
                Placeholder = "Select roles...",
                MinValues = 0,
                MaxValues = maxValues,
                Options =
                [
                    .. panel.Options.Take(25).Select(static o => new DiscordSelectOption
                    {
                        Label = o.Label,
                        Value = o.RoleId,
                        Description = o.Description,
                        Emoji = string.IsNullOrWhiteSpace(o.Emoji) ? null : new DiscordEmoji { Name = o.Emoji },
                    }),
                ],
            };

            return [new DiscordActionRowComponent { Components = [select] }];
        }

        List<DiscordMessageComponent> rows = [];
        foreach (DiscordRolePanelOption[] chunk in panel.Options.Chunk(5).Take(5))
        {
            List<DiscordMessageComponent> buttons =
            [
                .. chunk.Select(o => new DiscordButtonComponent
                {
                    Style = DiscordButtonComponent.DiscordButtonStyles.Primary,
                    CustomId = $"{CustomIdPrefix}{panel.PanelId}:{o.RoleId}",
                    Label = o.Label,
                    Emoji = string.IsNullOrWhiteSpace(o.Emoji) ? null : new DiscordEmoji { Name = o.Emoji },
                }),
            ];

            rows.Add(new DiscordActionRowComponent { Components = buttons });
        }

        return rows;
    }

    /// <summary>
    /// Acquires a <see cref="DiscordWorkspaceSessionLease"/> for <paramref name="workspaceId"/>.
    /// </summary>
    private async ValueTask<DiscordWorkspaceSessionLease?> AcquireLeaseAsync(
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        if (this._sessionProvider is not null)
        {
            return await this._sessionProvider.GetSessionAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        }

        if (this._scopeFactory is null)
        {
            return null;
        }

        AsyncServiceScope scope = this._scopeFactory.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            IDiscordWorkspaceSessionProvider? provider = scope.ServiceProvider.GetService<IDiscordWorkspaceSessionProvider>();
            return provider is not null
                ? await provider.GetSessionAsync(workspaceId, cancellationToken).ConfigureAwait(false)
                : null;
        }
    }

    #endregion Private Methods
}
