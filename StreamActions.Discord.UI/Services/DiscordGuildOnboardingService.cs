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

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Abstractions.Permissions;
using StreamActions.Abstractions.Platforms;
using StreamActions.Discord.UI.Abstractions;

namespace StreamActions.Discord.UI.Services;

/// <summary>
/// Manages dual-mode Discord guild onboarding, binding one Discord guild per workspace via
/// <see cref="IWorkspacePlatformRegistry"/> while strictly enforcing Tier 1 feature permission gates.
/// </summary>
public sealed partial class DiscordGuildOnboardingService
{
    #region Private Constants

    /// <summary>
    /// Canonical lowercase platform identifier for Discord.
    /// </summary>
    private const string _discordPlatformId = "discord";

    /// <summary>
    /// Extra setting key storing the human-readable bound guild name.
    /// </summary>
    private const string _guildNameSettingKey = "guild_name";

    /// <summary>
    /// System actor representing workspace feature entitlement evaluation.
    /// </summary>
    private static readonly PlatformUserIdentity _workspaceSystemActor = new(
        "core",
        "workspace-feature-check",
        "workspace-feature-check",
        PlatformUserDesignations.Broadcaster);

    #endregion Private Constants

    #region Private Fields

    /// <summary>
    /// Workspace platform attachment registry.
    /// </summary>
    private readonly IWorkspacePlatformRegistry _platformRegistry;

    /// <summary>
    /// Two-tier permission service enforcing feature gates.
    /// </summary>
    private readonly IPermissionService _permissionService;

    /// <summary>
    /// Logger for onboarding and feature-gate diagnostics.
    /// </summary>
    private readonly ILogger<DiscordGuildOnboardingService> _logger;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordGuildOnboardingService"/> class.
    /// </summary>
    /// <param name="platformRegistry">The workspace platform registry.</param>
    /// <param name="permissionService">The permission service used to evaluate feature gates.</param>
    /// <param name="logger">Optional logger instance.</param>
    public DiscordGuildOnboardingService(
        IWorkspacePlatformRegistry platformRegistry,
        IPermissionService permissionService,
        ILogger<DiscordGuildOnboardingService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(platformRegistry);
        ArgumentNullException.ThrowIfNull(permissionService);

        this._platformRegistry = platformRegistry;
        this._permissionService = permissionService;
        this._logger = logger ?? NullLogger<DiscordGuildOnboardingService>.Instance;
    }

    #endregion Public Constructors

    #region Public Methods

    /// <summary>
    /// Binds a Discord guild (<paramref name="guildId"/>) to <paramref name="workspaceId"/> under <paramref name="role"/>,
    /// enforcing <see cref="BuiltInPermissionKeys.FeaturePlatformDiscordStandalone"/> for <see cref="PlatformRole.Primary"/>
    /// and <see cref="BuiltInPermissionKeys.FeatureAddonDiscord"/> for <see cref="PlatformRole.Addon"/> or <see cref="PlatformRole.SimulcastPeer"/>.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="role">The role of Discord within the workspace.</param>
    /// <param name="guildId">The Discord guild snowflake ID stored in <see cref="WorkspacePlatformAttachment.PlatformChannelId"/>.</param>
    /// <param name="guildName">Optional human-readable guild name stored in extra settings.</param>
    /// <param name="extraSettings">Optional additional extra settings to persist.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="DiscordGuildOnboardingResult"/> indicating success or the denial reason.</returns>
    public async ValueTask<DiscordGuildOnboardingResult> BindGuildAsync(
        Guid workspaceId,
        PlatformRole role,
        string guildId,
        string? guildName = null,
        IReadOnlyDictionary<string, string>? extraSettings = null,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            return new DiscordGuildOnboardingResult(false, "Workspace identifier cannot be empty.");
        }

        if (string.IsNullOrWhiteSpace(guildId) || !DiscordSnowflake.TryParse(guildId.Trim(), out _))
        {
            return new DiscordGuildOnboardingResult(false, "A valid non-zero Discord guild snowflake ID is required.");
        }

        string normalizedGuildId = guildId.Trim();
        string requiredFeatureKey = role == PlatformRole.Primary
            ? BuiltInPermissionKeys.FeaturePlatformDiscordStandalone
            : BuiltInPermissionKeys.FeatureAddonDiscord;

        bool featureAllowed = await this._permissionService
            .IsAllowedAsync(workspaceId, _workspaceSystemActor, requiredFeatureKey, cancellationToken)
            .ConfigureAwait(false);

        if (!featureAllowed)
        {
            LogFeatureGateDenied(this._logger, workspaceId, role, requiredFeatureKey);
            return new DiscordGuildOnboardingResult(
                false,
                $"Workspace {workspaceId} lacks permission '{requiredFeatureKey}' required for Discord {role} mode.");
        }

        WorkspacePlatformAttachment? existingOwner = await this._platformRegistry
            .FindWorkspaceByChannelAsync(_discordPlatformId, normalizedGuildId, cancellationToken)
            .ConfigureAwait(false);

        if (existingOwner is not null && existingOwner.WorkspaceId != workspaceId)
        {
            return new DiscordGuildOnboardingResult(
                false,
                $"Discord guild '{normalizedGuildId}' is already bound to another workspace.");
        }

        Dictionary<string, string> mergedSettings = new(StringComparer.OrdinalIgnoreCase);
        if (extraSettings is not null)
        {
            foreach ((string key, string value) in extraSettings)
            {
                if (!string.IsNullOrWhiteSpace(key))
                {
                    mergedSettings[key.Trim()] = value;
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(guildName))
        {
            mergedSettings[_guildNameSettingKey] = guildName.Trim();
        }

        await this._platformRegistry
            .UpsertPlatformAttachmentAsync(
                workspaceId,
                _discordPlatformId,
                role,
                normalizedGuildId,
                mergedSettings,
                cancellationToken)
            .ConfigureAwait(false);

        WorkspacePlatformAttachment attachment = new(
            workspaceId,
            _discordPlatformId,
            role,
            normalizedGuildId,
            mergedSettings);

        LogGuildBound(this._logger, workspaceId, normalizedGuildId, role);
        return new DiscordGuildOnboardingResult(true, Attachment: attachment);
    }

    /// <summary>
    /// Retrieves the active Discord guild attachment for <paramref name="workspaceId"/>, if present.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="WorkspacePlatformAttachment"/>, or <see langword="null"/>.</returns>
    public async ValueTask<WorkspacePlatformAttachment?> GetGuildAttachmentAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            return null;
        }

        IReadOnlyList<WorkspacePlatformAttachment> attachments = await this._platformRegistry
            .GetAttachmentsForPlatformAsync(_discordPlatformId, cancellationToken)
            .ConfigureAwait(false);

        return attachments.FirstOrDefault(a => a.WorkspaceId == workspaceId);
    }

    /// <summary>
    /// Resolves the workspace attachment bound to <paramref name="guildId"/>.
    /// </summary>
    /// <param name="guildId">The Discord guild snowflake ID.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="WorkspacePlatformAttachment"/>, or <see langword="null"/>.</returns>
    public ValueTask<WorkspacePlatformAttachment?> FindWorkspaceByGuildAsync(
        string guildId,
        CancellationToken cancellationToken = default) => string.IsNullOrWhiteSpace(guildId)
            ? ValueTask.FromResult<WorkspacePlatformAttachment?>(null)
            : this._platformRegistry.FindWorkspaceByChannelAsync(
            _discordPlatformId,
            guildId.Trim(),
            cancellationToken);

    #endregion Public Methods

    #region Logging

    /// <summary>
    /// Logs a warning when Discord guild binding is blocked by a Tier 1 feature gate.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="role">The requested platform role.</param>
    /// <param name="featureKey">The missing feature permission key.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Denied Discord {Role} guild binding for workspace {WorkspaceId} because '{FeatureKey}' is not granted.")]
    private static partial void LogFeatureGateDenied(ILogger logger, Guid workspaceId, PlatformRole role, string featureKey);

    /// <summary>
    /// Logs when a Discord guild is bound to a workspace.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="guildId">The bound Discord guild snowflake ID.</param>
    /// <param name="role">The active platform role.</param>
    [LoggerMessage(Level = LogLevel.Information, Message = "Bound Discord guild {GuildId} to workspace {WorkspaceId} with role {Role}.")]
    private static partial void LogGuildBound(ILogger logger, Guid workspaceId, string guildId, PlatformRole role);

    #endregion Logging
}
