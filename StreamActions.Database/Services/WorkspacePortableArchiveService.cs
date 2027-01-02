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

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using StreamActions.Core.Auth;
using StreamActions.Core.Commands;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Platforms;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Permissions;
using StreamActions.Core.Scripting;
using StreamActions.Core.Timers;
using StreamActions.Core.Workspaces;
using System.IO.Compression;
using System.Text.Json;

namespace StreamActions.Database.Services;

/// <summary>
/// Exports and imports portable streaming ZIP <c>.sabackup</c> workspace and global instance archives without leaking secrets or OAuth tokens.
/// </summary>
public sealed partial class WorkspacePortableArchiveService : IWorkspacePortableArchiveService
{
    /// <summary>
    /// Compact JSON serializer options used for <c>.sabackup</c> manifest payloads.
    /// </summary>
    private static readonly JsonSerializerOptions _serializerOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
    };

    /// <summary>
    /// Database context factory.
    /// </summary>
    private readonly IDbContextFactory<StreamActionsDbContext> _contextFactory;

    /// <summary>
    /// Time provider used to stamp exported archive metadata.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Optional content-addressed media blob store for opt-in streaming media bundling.
    /// </summary>
    private readonly IMediaBlobStore? _mediaBlobStore;

    /// <summary>
    /// Optional permission store used to enforce workspace media quotas on import.
    /// </summary>
    private readonly IPermissionStore? _permissionStore;

    /// <summary>
    /// Optional instance settings service used to enforce global media quotas on import.
    /// </summary>
    private readonly IInstanceSettingsService? _instanceSettingsService;

    /// <summary>
    /// Optional instance OAuth config service used to emit non-secret platform/clientId metadata on global export.
    /// </summary>
    private readonly IInstanceOAuthConfigService? _instanceOAuthConfigService;

    /// <summary>
    /// Initializes a new instance of the <see cref="WorkspacePortableArchiveService"/> class.
    /// </summary>
    /// <param name="contextFactory">The database context factory.</param>
    /// <param name="timeProvider">The time provider.</param>
    /// <param name="mediaBlobStore">Optional content-addressed media blob store for opt-in media bundling.</param>
    /// <param name="permissionStore">Optional permission store for quota validation during media import.</param>
    /// <param name="instanceSettingsService">Optional instance settings service for global quota validation during media import.</param>
    /// <param name="instanceOAuthConfigService">Optional instance OAuth configuration service for safe excluded-secret metadata.</param>
    public WorkspacePortableArchiveService(
        IDbContextFactory<StreamActionsDbContext> contextFactory,
        TimeProvider timeProvider,
        IMediaBlobStore? mediaBlobStore = null,
        IPermissionStore? permissionStore = null,
        IInstanceSettingsService? instanceSettingsService = null,
        IInstanceOAuthConfigService? instanceOAuthConfigService = null)
    {
        ArgumentNullException.ThrowIfNull(contextFactory);
        ArgumentNullException.ThrowIfNull(timeProvider);

        this._contextFactory = contextFactory;
        this._timeProvider = timeProvider;
        this._mediaBlobStore = mediaBlobStore;
        this._permissionStore = permissionStore;
        this._instanceSettingsService = instanceSettingsService;
        this._instanceOAuthConfigService = instanceOAuthConfigService;
    }

    /// <inheritdoc />
    public ValueTask<WorkspacePortableArchive> ExportAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
        => this.ExportAsync(workspaceId, new WorkspaceBackupOptions(), cancellationToken);

    /// <inheritdoc />
    public async ValueTask<WorkspacePortableArchive> ExportAsync(
        Guid workspaceId,
        WorkspaceBackupOptions? options,
        CancellationToken cancellationToken = default)
    {
        WorkspaceBackupOptions effectiveOptions = options ?? new WorkspaceBackupOptions();
        StreamActionsDbContext dbContext = await this._contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            Workspace workspace = await dbContext.Workspaces
                .FirstOrDefaultAsync(x => x.Id == workspaceId, cancellationToken)
                .ConfigureAwait(false)
                ?? throw new KeyNotFoundException($"Workspace '{workspaceId}' was not found.");

            return await this.ExportWorkspaceManifestAsync(dbContext, workspace, effectiveOptions, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask ImportAsync(
        Guid workspaceId,
        WorkspacePortableArchive archive,
        CancellationToken cancellationToken = default)
        => _ = await this.ImportWithSummaryAsync(
            workspaceId,
            archive,
            WorkspaceArchiveConflictMode.SkipExisting,
            cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<WorkspaceArchiveImportSummary> ImportWithSummaryAsync(
        Guid workspaceId,
        WorkspacePortableArchive archive,
        WorkspaceArchiveConflictMode conflictMode = WorkspaceArchiveConflictMode.SkipExisting,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(archive);
        if (archive.ArchiveScope != BackupArchiveScope.Workspace)
        {
            throw new InvalidDataException($"Archive scope mismatch: expected '{BackupArchiveScope.Workspace}' but found '{archive.ArchiveScope}'.");
        }

        if (archive.FormatVersion != 1)
        {
            throw new InvalidDataException($"Unsupported workspace archive format version '{archive.FormatVersion}'.");
        }

        StreamActionsDbContext dbContext = await this._contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                WorkspaceArchiveImportSummary summary = await this.ImportWorkspaceCoreAsync(
                    dbContext,
                    workspaceId,
                    archive,
                    conflictMode,
                    zipEntries: null,
                    blobPrefix: "blobs",
                    cancellationToken).ConfigureAwait(false);

                _ = await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return summary;
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask ExportWorkspaceZipAsync(
        Guid workspaceId,
        Stream destination,
        WorkspaceBackupOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        WorkspaceBackupOptions effectiveOptions = options ?? new WorkspaceBackupOptions();

        StreamActionsDbContext dbContext = await this._contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            Workspace workspace = await dbContext.Workspaces
                .FirstOrDefaultAsync(x => x.Id == workspaceId, cancellationToken)
                .ConfigureAwait(false)
                ?? throw new KeyNotFoundException($"Workspace '{workspaceId}' was not found.");

            WorkspacePortableArchive manifest = await this
                .ExportWorkspaceManifestAsync(dbContext, workspace, effectiveOptions, cancellationToken)
                .ConfigureAwait(false);

            using ZipArchive zip = new(destination, ZipArchiveMode.Create, leaveOpen: true);
            await WriteJsonEntryAsync(zip, WorkspaceManifestEntryName, manifest, cancellationToken).ConfigureAwait(false);

            if (effectiveOptions.IncludeMediaAssets && effectiveOptions.IncludeOverlays)
            {
                await this.WriteMediaBlobsToZipAsync(
                    zip,
                    workspaceId,
                    manifest.MediaAssets,
                    "blobs",
                    cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask<WorkspaceArchiveImportSummary> ImportWorkspaceZipAsync(
        Guid workspaceId,
        Stream source,
        WorkspaceArchiveConflictMode conflictMode = WorkspaceArchiveConflictMode.SkipExisting,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);

        SeekableStreamLease lease = await EnsureSeekableZipStreamAsync(source, cancellationToken).ConfigureAwait(false);
        await using (lease.ConfigureAwait(false))
        {
            using ZipArchive zip = new(lease.Stream, ZipArchiveMode.Read, leaveOpen: true);
            Dictionary<string, ZipArchiveEntry> entries = ValidateAndIndexZipEntries(zip, MaxWorkspaceZipEntries);

            if (entries.ContainsKey(GlobalManifestEntryName))
            {
                throw new InvalidDataException("Expected a workspace .sabackup archive, but received a global instance archive.");
            }

            if (!entries.TryGetValue(WorkspaceManifestEntryName, out ZipArchiveEntry? manifestEntry))
            {
                throw new InvalidDataException($"Workspace archive is missing '{WorkspaceManifestEntryName}'.");
            }

            WorkspacePortableArchive manifest = await ReadManifestEntryAsync<WorkspacePortableArchive>(
                manifestEntry,
                cancellationToken).ConfigureAwait(false);

            if (manifest.ArchiveScope != BackupArchiveScope.Workspace)
            {
                throw new InvalidDataException($"Archive scope mismatch: expected '{BackupArchiveScope.Workspace}' but found '{manifest.ArchiveScope}'.");
            }

            if (manifest.FormatVersion != 1)
            {
                throw new InvalidDataException($"Unsupported workspace archive format version '{manifest.FormatVersion}'.");
            }

            StreamActionsDbContext dbContext = await this._contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (dbContext.ConfigureAwait(false))
            {
                IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                await using (transaction.ConfigureAwait(false))
                {
                    WorkspaceArchiveImportSummary summary = await this.ImportWorkspaceCoreAsync(
                        dbContext,
                        workspaceId,
                        manifest,
                        conflictMode,
                        entries,
                        "blobs",
                        cancellationToken).ConfigureAwait(false);

                    _ = await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                    return summary;
                }
            }
        }
    }

    /// <summary>
    /// Builds a complete portable manifest for <paramref name="workspace"/> according to <paramref name="options"/>.
    /// </summary>
    /// <param name="dbContext">The active database context.</param>
    /// <param name="workspace">The source workspace entity.</param>
    /// <param name="options">Category inclusion flags.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The populated <see cref="WorkspacePortableArchive"/> manifest.</returns>
    private async ValueTask<WorkspacePortableArchive> ExportWorkspaceManifestAsync(
        StreamActionsDbContext dbContext,
        Workspace workspace,
        WorkspaceBackupOptions options,
        CancellationToken cancellationToken)
    {
        Guid workspaceId = workspace.Id;

        List<WorkspaceCommandGroup> commandGroups = await dbContext.WorkspaceCommandGroups
            .Where(x => x.WorkspaceId == workspaceId)
            .OrderBy(static x => x.SortOrder)
            .ThenBy(static x => x.Name)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<CustomCommand> commands = await dbContext.CustomCommands
            .Where(x => x.WorkspaceId == workspaceId)
            .OrderBy(static x => x.Trigger)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<WorkspaceTimer> timers = await dbContext.WorkspaceTimers
            .Where(x => x.WorkspaceId == workspaceId)
            .OrderBy(static x => x.PoolName)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<WorkspaceKeyword> keywords = await dbContext.WorkspaceKeywords
            .Where(x => x.WorkspaceId == workspaceId)
            .OrderBy(static x => x.Name)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<PermissionGroup> groups = await dbContext.PermissionGroups
            .Where(x => x.WorkspaceId == workspaceId)
            .OrderBy(static x => x.Name)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<Guid> groupIds = [.. groups.Select(static g => g.Id)];
        List<PermissionGrant> grants = groupIds.Count == 0
            ? []
            : await dbContext.PermissionGrants
                .Where(x => groupIds.Contains(x.GroupId))
                .OrderBy(static x => x.PermissionKey)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

        List<PermissionGroupMember> groupMembers = groupIds.Count == 0
            ? []
            : await dbContext.PermissionGroupMembers
                .Where(x => groupIds.Contains(x.GroupId))
                .OrderBy(static x => x.PlatformId)
                .ThenBy(static x => x.PlatformUserId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

        List<UserPermissionOverride> overrides = await dbContext.UserPermissionOverrides
            .Where(x => x.WorkspaceId == workspaceId)
            .OrderBy(static x => x.PlatformId)
            .ThenBy(static x => x.PlatformUserId)
            .ThenBy(static x => x.PermissionKey)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<WorkspaceCounter> counters = await dbContext.WorkspaceCounters
            .Where(x => x.WorkspaceId == workspaceId)
            .OrderBy(static x => x.CounterName)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<WorkspaceKeyValueEntry> kvEntries = await dbContext.WorkspaceKeyValueEntries
            .Where(x => x.WorkspaceId == workspaceId)
            .OrderBy(static x => x.TableName)
            .ThenBy(static x => x.Section)
            .ThenBy(static x => x.Variable)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        WorkspaceEventSettings? eventSettings = await dbContext.WorkspaceEventSettings
            .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId, cancellationToken)
            .ConfigureAwait(false);

        WorkspaceModerationSettings? moderationSettings = await dbContext.WorkspaceModerationSettings
            .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId, cancellationToken)
            .ConfigureAwait(false);

        List<ModerationFilterRule> filterRules = await dbContext.ModerationFilterRules
            .Where(x => x.WorkspaceId == workspaceId)
            .OrderBy(static x => x.Priority)
            .ThenBy(static x => x.Name)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<BlocklistSubscription> blocklistSubs = await dbContext.BlocklistSubscriptions
            .Where(x => x.WorkspaceId == workspaceId)
            .OrderBy(static x => x.Name)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<WorkspaceExternalTrigger> externalTriggers = await dbContext.WorkspaceExternalTriggers
            .Where(x => x.WorkspaceId == workspaceId)
            .OrderBy(static x => x.TriggerSlug)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<WorkspacePlatform> platforms = await dbContext.WorkspacePlatforms
            .Where(x => x.WorkspaceId == workspaceId)
            .OrderBy(static x => x.PlatformId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<WorkspaceObsConnection> obsConnections = await dbContext.WorkspaceObsConnections
            .Where(x => x.WorkspaceId == workspaceId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<ExternalOidcProvider> oidcProviders = await dbContext.ExternalOidcProviders
            .Where(x => x.WorkspaceId == workspaceId)
            .OrderBy(static x => x.Slug)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<PluginState> pluginStates = await dbContext.PluginStates
            .Where(x => x.WorkspaceId == workspaceId)
            .OrderBy(static x => x.PluginId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<WorkspaceSecret> secrets = await dbContext.WorkspaceSecrets
            .Where(x => x.WorkspaceId == workspaceId)
            .OrderBy(static x => x.SecretName)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<PlatformCredential> platformCredentials = await dbContext.PlatformCredentials
            .Where(x => x.WorkspaceId == workspaceId)
            .OrderBy(static x => x.PlatformId)
            .ThenBy(static x => x.TokenRole)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<WorkspaceVerifierToken> verifierTokens = await dbContext.WorkspaceVerifierTokens
            .Where(x => x.ScopeLevel == VerifierTokenOwnerScope.Workspace && x.WorkspaceId == workspaceId)
            .OrderBy(static x => x.Name)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<ExcludedSecretDescriptor> excludedSecrets = [];
        foreach (WorkspaceSecret secret in secrets)
        {
            excludedSecrets.Add(new ExcludedSecretDescriptor(
                ExcludedSecretCategory.WorkspaceSecret,
                secret.SecretName,
                $"$secret.{secret.SecretName}",
                "workspace",
                JsonSerializer.Serialize(new
                {
                    allowedHostPatterns = ParseStringArraySafe(secret.AllowedHostPatternsJson),
                    expiresAtUtc = secret.ExpiresAtUtc,
                }, _serializerOptions)));
        }

        foreach (PlatformCredential cred in platformCredentials)
        {
            excludedSecrets.Add(new ExcludedSecretDescriptor(
                ExcludedSecretCategory.PlatformOAuthToken,
                $"{cred.PlatformId}:{cred.TokenRole}",
                $"{cred.PlatformId} ({cred.TokenRole})",
                "workspace",
                JsonSerializer.Serialize(new
                {
                    platformId = cred.PlatformId,
                    tokenRole = cred.TokenRole.ToString(),
                    status = cred.Status.ToString(),
                    expiresAtUtc = cred.ExpiresAtUtc,
                }, _serializerOptions)));
        }

        foreach (WorkspacePlatform platform in platforms.Where(static p => !string.IsNullOrWhiteSpace(p.EncryptedCustomClientSecret)))
        {
            excludedSecrets.Add(new ExcludedSecretDescriptor(
                ExcludedSecretCategory.WorkspaceCustomPlatformOAuthSecret,
                platform.PlatformId,
                $"{platform.PlatformId} Custom OAuth Client Secret",
                "workspace",
                JsonSerializer.Serialize(new
                {
                    platformId = platform.PlatformId,
                    customClientId = platform.CustomClientId,
                }, _serializerOptions)));
        }

        foreach (WorkspaceObsConnection obs in obsConnections.Where(static o => !string.IsNullOrWhiteSpace(o.EncryptedPassword)))
        {
            excludedSecrets.Add(new ExcludedSecretDescriptor(
                ExcludedSecretCategory.ObsWebSocketPassword,
                "obs",
                $"OBS WebSocket ({obs.Host}:{obs.Port})",
                "workspace",
                JsonSerializer.Serialize(new
                {
                    host = obs.Host,
                    port = obs.Port,
                    useTls = obs.UseTls,
                }, _serializerOptions)));
        }

        foreach (ExternalOidcProvider oidc in oidcProviders.Where(static p => !string.IsNullOrWhiteSpace(p.EncryptedClientSecret)))
        {
            excludedSecrets.Add(new ExcludedSecretDescriptor(
                ExcludedSecretCategory.WorkspaceOidcClientSecret,
                oidc.Slug,
                $"OIDC Provider '{oidc.DisplayName}'",
                "workspace",
                JsonSerializer.Serialize(new
                {
                    slug = oidc.Slug,
                    clientId = oidc.ClientId,
                }, _serializerOptions)));
        }

        foreach (WorkspaceVerifierToken token in verifierTokens)
        {
            excludedSecrets.Add(new ExcludedSecretDescriptor(
                ExcludedSecretCategory.WorkspaceVerifierToken,
                token.Name,
                $"Verifier Token '{token.Name}'",
                "workspace",
                JsonSerializer.Serialize(new
                {
                    name = token.Name,
                    scopes = ParseStringArraySafe(token.ScopesJson),
                    expiresAtUtc = token.ExpiresAtUtc,
                }, _serializerOptions)));
        }

        WorkspacePortableArchive manifest = new()
        {
            FormatVersion = 1,
            ArchiveScope = BackupArchiveScope.Workspace,
            ExportedAtUtc = this._timeProvider.GetUtcNow(),
            SourceWorkspaceId = workspace.Id,
            WorkspaceName = workspace.Name,
            WorkspaceSlug = workspace.Slug,
            PrimaryPlatformId = workspace.PrimaryPlatformId,
            Options = options,
            WorkspaceSettings = new PortableWorkspaceSettingsDto
            {
                RequireExternalOidcLogin = workspace.RequireExternalOidcLogin,
                AllowCustomBotAccountOverride = workspace.AllowCustomBotAccountOverride,
                AllowAnonymousPublicPages = workspace.AllowAnonymousPublicPages,
                AllowViewerLogin = workspace.AllowViewerLogin,
                MfaPasskeyAvailability = workspace.MfaPasskeyAvailability,
                MfaTotpAvailability = workspace.MfaTotpAvailability,
                LoginMfaRequirement = workspace.LoginMfaRequirement,
                StepUpSudoPolicy = workspace.StepUpSudoPolicy,
                RequireVerifierTokenExpiry = workspace.RequireVerifierTokenExpiry,
                MaxVerifierTokenLifetimeDays = workspace.MaxVerifierTokenLifetimeDays,
                BotCulture = workspace.BotCulture,
                TimeZoneId = workspace.TimeZoneId,
            },
            CommandGroups = [.. commandGroups.Select(static g => new PortableCommandGroupDto
            {
                OriginalCommandGroupId = g.Id,
                Name = g.Name,
                Description = g.Description,
                DefaultPermissionKey = g.DefaultPermissionKey,
                DefaultGlobalCooldownSeconds = g.DefaultGlobalCooldownSeconds,
                DefaultUserCooldownSeconds = g.DefaultUserCooldownSeconds,
                DefaultCostPoints = g.DefaultCostPoints,
                GameRestriction = g.GameRestriction,
                SortOrder = g.SortOrder,
                IsEnabled = g.IsEnabled,
                CreatedAtUtc = g.CreatedAtUtc,
                UpdatedAtUtc = g.UpdatedAtUtc,
            })],
            Commands = [.. commands.Select(static c => new PortableCommandDto
            {
                OriginalCommandGroupId = c.CommandGroupId,
                Trigger = c.Trigger,
                AliasesJson = c.AliasesJson,
                GlobalCooldownSeconds = c.GlobalCooldownSeconds,
                UserCooldownSeconds = c.UserCooldownSeconds,
                CostPoints = c.CostPoints,
                RewardPoints = c.RewardPoints,
                BoundCounterName = c.BoundCounterName,
                BoundCounterScopeMode = c.BoundCounterScopeMode,
                CounterUsageBehavior = c.CounterUsageBehavior,
                DeliveryMode = c.DeliveryMode,
                StreamStatusRequirement = c.StreamStatusRequirement,
                IsHiddenFromPublicPortal = c.IsHiddenFromPublicPortal,
                ExposeAsDiscordSlashCommand = c.ExposeAsDiscordSlashCommand,
                RoutineJson = c.RoutineJson,
                IsEnabled = c.IsEnabled,
                Metadata = c.Metadata,
            })],
            Timers = [.. timers.Select(static t => new PortableTimerDto
            {
                PoolName = t.PoolName,
                SelectionMode = t.SelectionMode,
                IntervalSeconds = t.IntervalSeconds,
                MinChatLinesThreshold = t.MinChatLinesThreshold,
                StreamStatusRequirement = t.StreamStatusRequirement,
                GameRestriction = t.GameRestriction,
                RoutineJson = t.RoutineJson,
                IsEnabled = t.IsEnabled,
                CommandTrigger = t.CommandTrigger,
                IsCommandEnabled = t.IsCommandEnabled,
                MarkSentOnCommandTrigger = t.MarkSentOnCommandTrigger,
                CommandDefaultAllowedDesignations = t.CommandDefaultAllowedDesignations,
                CommandGlobalCooldownSeconds = t.CommandGlobalCooldownSeconds,
                CommandUserCooldownSeconds = t.CommandUserCooldownSeconds,
                ShowCommandInPublicPortal = t.ShowCommandInPublicPortal,
            })],
            Keywords = [.. keywords.Select(static k => new PortableKeywordDto
            {
                Name = k.Name,
                Pattern = k.Pattern,
                IsRegex = k.IsRegex,
                IsCaseSensitive = k.IsCaseSensitive,
                IgnoreUserMentions = k.IgnoreUserMentions,
                GameRestriction = k.GameRestriction,
                RequiredPermissionKey = k.RequiredPermissionKey,
                GlobalCooldownSeconds = k.GlobalCooldownSeconds,
                UserCooldownSeconds = k.UserCooldownSeconds,
                StreamStatusRequirement = k.StreamStatusRequirement,
                RoutineJson = k.RoutineJson,
                IsEnabled = k.IsEnabled,
                CreatedAtUtc = k.CreatedAtUtc,
                UpdatedAtUtc = k.UpdatedAtUtc,
            })],
            PermissionGroups = [.. groups.Select(static g => MapPermissionGroup(g, includeQuotas: false))],
            PermissionGrants = [.. grants.Select(static g => new PortablePermissionGrantDto
            {
                OriginalGroupId = g.GroupId,
                PermissionKey = g.PermissionKey,
                State = g.State,
            })],
            PermissionGroupMembers = [.. groupMembers.Select(static m => new PortablePermissionGroupMemberDto
            {
                OriginalGroupId = m.GroupId,
                PlatformId = m.PlatformId,
                PlatformUserId = m.PlatformUserId,
                LastKnownUsername = m.LastKnownUsername,
                AddedAtUtc = m.AddedAtUtc,
            })],
            UserPermissionOverrides = [.. overrides.Select(static o => new PortableUserPermissionOverrideDto
            {
                PlatformId = o.PlatformId,
                PlatformUserId = o.PlatformUserId,
                PermissionKey = o.PermissionKey,
                State = o.State,
            })],
            Counters = [.. counters.Select(static c => new PortableCounterDto
            {
                CounterName = c.CounterName,
                ScopeMode = c.ScopeMode,
                GameCategory = c.GameCategory,
                CurrentValue = c.CurrentValue,
                UpdatedAtUtc = c.UpdatedAtUtc,
            })],
            KeyValueEntries = [.. kvEntries.Select(static k => new PortableKeyValueEntryDto
            {
                TableName = k.TableName,
                Section = k.Section,
                Variable = k.Variable,
                Value = k.Value,
            })],
            EventSettings = eventSettings is null ? null : new PortableEventSettingsDto
            {
                GiftSubAnnouncementMode = eventSettings.GiftSubAnnouncementMode,
                GiftSubDebounceSeconds = eventSettings.GiftSubDebounceSeconds,
                DefaultChatSyncMode = eventSettings.DefaultChatSyncMode,
                StreamOfflinePolicy = eventSettings.StreamOfflinePolicy,
                PreAirReviewEnabled = eventSettings.PreAirReviewEnabled,
                PreAirReviewDelaySeconds = eventSettings.PreAirReviewDelaySeconds,
                PreAirReviewCategoriesJson = eventSettings.PreAirReviewCategoriesJson,
                ModerationHoldTtlSeconds = eventSettings.ModerationHoldTtlSeconds,
                EventReplayDeduplicationTtlMinutes = eventSettings.EventReplayDeduplicationTtlMinutes,
                AutoShoutoutOnRaidEnabled = eventSettings.AutoShoutoutOnRaidEnabled,
                AutoShoutoutMinRaidViewers = eventSettings.AutoShoutoutMinRaidViewers,
                AutoShoutoutMessageTemplate = eventSettings.AutoShoutoutMessageTemplate,
                LurkSuppressMentions = eventSettings.LurkSuppressMentions,
                LurkExcludeFromRandomChatter = eventSettings.LurkExcludeFromRandomChatter,
                LurkMessageTemplate = eventSettings.LurkMessageTemplate,
                UnlurkMessageTemplate = eventSettings.UnlurkMessageTemplate,
                TriggerClipOnRaidShoutout = eventSettings.TriggerClipOnRaidShoutout,
                UpdatedAtUtc = eventSettings.UpdatedAtUtc,
            },
            ModerationSettings = moderationSettings is null ? null : new PortableModerationSettingsDto
            {
                IsEnabled = moderationSettings.IsEnabled,
                ClearStrikesOnManualUnbanOrUntimeout = moderationSettings.ClearStrikesOnManualUnbanOrUntimeout,
                DefaultWarningDeliveryMode = moderationSettings.DefaultWarningDeliveryMode,
                LinkFilterEnabled = moderationSettings.LinkFilterEnabled,
                LinkFilterMode = moderationSettings.LinkFilterMode,
                AllowedDomainsJson = moderationSettings.AllowedDomainsJson,
                CapsFilterEnabled = moderationSettings.CapsFilterEnabled,
                CapsMinLength = moderationSettings.CapsMinLength,
                CapsMaxPercentage = moderationSettings.CapsMaxPercentage,
                SymbolsFilterEnabled = moderationSettings.SymbolsFilterEnabled,
                SymbolsMinLength = moderationSettings.SymbolsMinLength,
                SymbolsMaxPercentage = moderationSettings.SymbolsMaxPercentage,
                ScreenAlertPayloadsForCapsAndSymbols = moderationSettings.ScreenAlertPayloadsForCapsAndSymbols,
                LockdownPolicy = moderationSettings.LockdownPolicy,
                LockdownTimeoutSeconds = moderationSettings.LockdownTimeoutSeconds,
                LockdownActivateShieldMode = moderationSettings.LockdownActivateShieldMode,
                BurstShieldEnabled = moderationSettings.BurstShieldEnabled,
                BurstShieldFollowThreshold = moderationSettings.BurstShieldFollowThreshold,
                BurstShieldFollowWindowSeconds = moderationSettings.BurstShieldFollowWindowSeconds,
                BurstShieldNewAccountChatThreshold = moderationSettings.BurstShieldNewAccountChatThreshold,
                BurstShieldNewAccountChatWindowSeconds = moderationSettings.BurstShieldNewAccountChatWindowSeconds,
                BurstShieldNewAccountMaxAgeDays = moderationSettings.BurstShieldNewAccountMaxAgeDays,
                BurstShieldQuietRecoverySeconds = moderationSettings.BurstShieldQuietRecoverySeconds,
                BurstShieldActivateShieldMode = moderationSettings.BurstShieldActivateShieldMode,
                BurstShieldActivateLockdown = moderationSettings.BurstShieldActivateLockdown,
                BurstShieldAutoPunishAccounts = moderationSettings.BurstShieldAutoPunishAccounts,
                BurstShieldAutoPunishAction = moderationSettings.BurstShieldAutoPunishAction,
                BurstShieldAutoPunishTimeoutSeconds = moderationSettings.BurstShieldAutoPunishTimeoutSeconds,
                CategoryPoliciesJson = moderationSettings.CategoryPoliciesJson,
                UpdatedAtUtc = moderationSettings.UpdatedAtUtc,
            },
            ModerationFilterRules = [.. filterRules.Select(static r => new PortableModerationFilterRuleDto
            {
                OriginalRuleId = r.Id,
                Name = r.Name,
                Category = r.Category,
                RuleType = r.RuleType,
                Pattern = r.Pattern,
                IsEnabled = r.IsEnabled,
                Priority = r.Priority,
                RequiredGamePattern = r.RequiredGamePattern,
                RequiredTitlePattern = r.RequiredTitlePattern,
                ExemptGamePattern = r.ExemptGamePattern,
                ExemptTitlePattern = r.ExemptTitlePattern,
                ApplyOnlyToFirstTimeChatters = r.ApplyOnlyToFirstTimeChatters,
                MinAccountAgeDays = r.MinAccountAgeDays,
                ApplyToSuspiciousUsersOnly = r.ApplyToSuspiciousUsersOnly,
                PunishmentPolicyOverrideJson = r.PunishmentPolicyOverrideJson,
                CreatedAtUtc = r.CreatedAtUtc,
                UpdatedAtUtc = r.UpdatedAtUtc,
            })],
            BlocklistSubscriptions = [.. blocklistSubs.Select(static b => new PortableBlocklistSubscriptionDto
            {
                Name = b.Name,
                SourceUrl = b.SourceUrl,
                IsEnabled = b.IsEnabled,
                RefreshIntervalMinutes = b.RefreshIntervalMinutes,
                CreatedAtUtc = b.CreatedAtUtc,
                UpdatedAtUtc = b.UpdatedAtUtc,
            })],
            ExternalTriggers = [.. externalTriggers.Select(static e => new PortableExternalTriggerDto
            {
                Name = e.Name,
                TriggerSlug = e.TriggerSlug,
                ActionType = e.ActionType,
                ConfigJson = e.ConfigJson,
                IsEnabled = e.IsEnabled,
                CreatedAtUtc = e.CreatedAtUtc,
                UpdatedAtUtc = e.UpdatedAtUtc,
            })],
            Platforms = [.. platforms.Select(static p => new PortableWorkspacePlatformDto
            {
                PlatformId = p.PlatformId,
                Role = p.Role,
                PlatformChannelId = p.PlatformChannelId,
                CustomClientId = p.CustomClientId,
                CustomRedirectUri = p.CustomRedirectUri,
                Metadata = p.Metadata,
            })],
            ObsConnections = [.. obsConnections.Select(static o => new PortableObsConnectionDto
            {
                Host = o.Host,
                Port = o.Port,
                UseTls = o.UseTls,
                IsEnabled = o.IsEnabled,
                AutoReconnect = o.AutoReconnect,
                CreatedAtUtc = o.CreatedAtUtc,
                UpdatedAtUtc = o.UpdatedAtUtc,
            })],
            OidcProviders = [.. oidcProviders.Select(static p => new PortableExternalOidcProviderDto
            {
                Slug = p.Slug,
                DisplayName = p.DisplayName,
                AuthorityUrl = p.AuthorityUrl,
                ClientId = p.ClientId,
                ScopesJson = p.ScopesJson,
                GroupClaimType = p.GroupClaimType,
                IsEnabled = p.IsEnabled,
            })],
            PluginStates = [.. pluginStates.Select(static p => new PortablePluginStateDto
            {
                PluginId = p.PluginId,
                IsEnabled = p.IsEnabled,
                SettingsJson = p.SettingsJson,
                UpdatedAtUtc = p.UpdatedAtUtc,
            })],
            SecretMetadata = [.. secrets.Select(static s => new PortableSecretMetadataDto
            {
                SecretName = s.SecretName,
                AllowedHostPatternsJson = s.AllowedHostPatternsJson,
                ExpiresAtUtc = s.ExpiresAtUtc,
            })],
            ExcludedSecrets = excludedSecrets,
        };

        if (options.IncludeAutomationAndScripts)
        {
            List<WorkspaceActionBlockTask> tasks = await dbContext.WorkspaceActionBlockTasks
                .Where(x => x.WorkspaceId == workspaceId)
                .OrderBy(static x => x.Name)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            List<WorkspaceActionBlockProfile> profiles = await dbContext.WorkspaceActionBlockProfiles
                .Where(x => x.WorkspaceId == workspaceId)
                .OrderBy(static x => x.Name)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            List<WorkspaceScript> scripts = await dbContext.WorkspaceScripts
                .Where(x => x.WorkspaceId == workspaceId)
                .OrderBy(static x => x.Path)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            manifest.ActionBlockTasks = [.. tasks.Select(static t => new PortableActionBlockTaskDto
            {
                OriginalTaskId = t.Id,
                Name = t.Name,
                IsEnabled = t.IsEnabled,
                InputParametersJson = JsonSerializer.Serialize(t.InputParameters, ActionBlockJson.Default),
                BlocksJson = JsonSerializer.Serialize(t.Blocks, ActionBlockJson.Default),
                UpdatedAtUtc = t.UpdatedAtUtc,
            })];

            manifest.ActionBlockProfiles = [.. profiles.Select(static p => new PortableActionBlockProfileDto
            {
                Name = p.Name,
                IsEnabled = p.IsEnabled,
                TriggerJson = JsonSerializer.Serialize(p.Trigger, ActionBlockJson.Default),
                PredicatesJson = p.Predicates is null ? null : JsonSerializer.Serialize(p.Predicates, ActionBlockJson.Default),
                OriginalAttachedTaskId = p.AttachedTaskId,
                ParameterMappingsJson = JsonSerializer.Serialize(p.ParameterMappings, ActionBlockJson.Default),
                UpdatedAtUtc = p.UpdatedAtUtc,
            })];

            manifest.Scripts = [.. scripts.Select(static s => new PortableScriptDto
            {
                Path = s.Path,
                Code = s.Code,
                IsEnabled = s.IsEnabled,
                IsPermanentlyLoaded = s.IsPermanentlyLoaded,
                RegisteredCommandsJson = JsonSerializer.Serialize(s.RegisteredCommands, ActionBlockJson.Default),
                UpdatedAtUtc = s.UpdatedAtUtc,
            })];
        }

        if (options.IncludeOverlays)
        {
            List<WorkspaceOverlay> overlays = await dbContext.WorkspaceOverlays
                .Where(x => x.WorkspaceId == workspaceId)
                .OrderBy(static x => x.Slug)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            List<WorkspaceAnnouncementQueueState> queueStates = await dbContext.WorkspaceAnnouncementQueueStates
                .Where(x => x.WorkspaceId == workspaceId)
                .OrderBy(static x => x.ChannelName)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            List<WorkspaceCountdownTimer> countdownTimers = await dbContext.WorkspaceCountdownTimers
                .Where(x => x.WorkspaceId == workspaceId)
                .OrderBy(static x => x.TimerSlug)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            List<WorkspaceCountdownTimerPlatformTrigger> countdownTriggers = await dbContext.WorkspaceCountdownTimerPlatformTriggers
                .Where(x => x.WorkspaceId == workspaceId)
                .OrderBy(static x => x.PlatformId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            List<WorkspaceOverlayCupState> cupStates = await dbContext.WorkspaceOverlayCupStates
                .Where(x => x.WorkspaceId == workspaceId)
                .OrderBy(static x => x.CupSlug)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            List<WorkspaceMediaAsset> mediaAssets = await dbContext.WorkspaceMediaAssets
                .Where(x => x.WorkspaceId == workspaceId)
                .OrderBy(static x => x.VfsPath)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            manifest.Overlays = [.. overlays.Select(static o => new PortableOverlayDto
            {
                OriginalOverlayId = o.Id,
                Name = o.Name,
                Slug = o.Slug,
                Width = o.Width,
                Height = o.Height,
                ScalingMode = o.ScalingMode,
                DefinitionJson = o.DefinitionJson,
                CustomCss = o.CustomCss,
                ExternalFontUrlsJson = o.ExternalFontUrlsJson,
                EditorReferenceAssetId = o.EditorReferenceAssetId,
                CreatedAtUtc = o.CreatedAtUtc,
                UpdatedAtUtc = o.UpdatedAtUtc,
            })];

            manifest.AnnouncementQueueStates = [.. queueStates.Select(static q => new PortableAnnouncementQueueStateDto
            {
                ChannelName = q.ChannelName,
                IsTtsMuted = q.IsTtsMuted,
                AutoHoldWhenNoVisibleRenderer = q.AutoHoldWhenNoVisibleRenderer,
                MidPlaybackHidePolicy = q.MidPlaybackHidePolicy,
                InterAlertDelayMs = q.InterAlertDelayMs,
                ChatSyncMode = q.ChatSyncMode,
                MaxQueueDepth = q.MaxQueueDepth,
                OverflowPolicy = q.OverflowPolicy,
                ItemTtlSeconds = q.ItemTtlSeconds,
                StreamOfflinePolicy = q.StreamOfflinePolicy,
                ReviewDelayEnabled = q.ReviewDelayEnabled,
                ReviewDelayCategoriesJson = q.ReviewDelayCategoriesJson,
                DefaultReviewDelaySeconds = q.DefaultReviewDelaySeconds,
                PerCategoryReviewDelayJson = q.PerCategoryReviewDelayJson,
                ModerationHoldTtlSeconds = q.ModerationHoldTtlSeconds,
                MaxModerationHoldDepth = q.MaxModerationHoldDepth,
                UpdatedAtUtc = q.UpdatedAtUtc,
            })];

            manifest.CountdownTimers = [.. countdownTimers.Select(static t => new PortableCountdownTimerDto
            {
                OriginalTimerId = t.Id,
                Name = t.Name,
                TimerSlug = t.TimerSlug,
                InitialDurationSeconds = t.InitialDurationSeconds,
                MaxTotalDurationSeconds = t.MaxTotalDurationSeconds,
                DisplayTemplate = t.DisplayTemplate,
                ZeroMode = t.ZeroMode,
                ZeroCustomText = t.ZeroCustomText,
                AllowIncreaseWhilePaused = t.AllowIncreaseWhilePaused,
                DefaultExternalAppIncreaseSeconds = t.DefaultExternalAppIncreaseSeconds,
                CreatedAtUtc = t.CreatedAtUtc,
                UpdatedAtUtc = t.UpdatedAtUtc,
            })];

            manifest.CountdownTimerPlatformTriggers = [.. countdownTriggers.Select(static t => new PortableCountdownTimerPlatformTriggerDto
            {
                OriginalTimerId = t.TimerId,
                PlatformId = t.PlatformId,
                IsEnabled = t.IsEnabled,
                ConfigJson = t.ConfigJson,
                UpdatedAtUtc = t.UpdatedAtUtc,
            })];

            manifest.OverlayCupStates = [.. cupStates.Select(static c => new PortableOverlayCupStateDto
            {
                CupSlug = c.CupSlug,
                OriginalOverlayId = c.OverlayId,
                ComponentId = c.ComponentId,
                MaxActiveBodies = c.MaxActiveBodies,
                MaxTokensPerDrop = c.MaxTokensPerDrop,
                OverflowBehavior = c.OverflowBehavior,
                ContainerPreset = c.ContainerPreset,
                BackgroundAssetId = c.BackgroundAssetId,
                ForegroundAssetId = c.ForegroundAssetId,
                TokensJson = c.TokensJson,
                UpdatedAtUtc = c.UpdatedAtUtc,
            })];

            manifest.MediaAssets = [.. mediaAssets.Select(static m => new PortableMediaAssetDto
            {
                OriginalAssetId = m.Id,
                VfsPath = m.VfsPath,
                DisplayName = m.DisplayName,
                MimeType = m.MimeType,
                SizeBytes = m.SizeBytes,
                Sha256 = m.Sha256,
                Width = m.Width,
                Height = m.Height,
                DurationMs = m.DurationMs,
                CreatedAtUtc = m.CreatedAtUtc,
            })];
        }

        if (options.IncludeEngagementAndLoyalty)
        {
            await ExportEngagementAndLoyaltyAsync(dbContext, workspaceId, manifest, cancellationToken).ConfigureAwait(false);
        }

        return manifest;
    }

    /// <summary>
    /// Imports all core config, automation, overlay, media, and engagement entities from <paramref name="archive"/>
    /// into <paramref name="workspaceId"/> inside the active database transaction.
    /// </summary>
    /// <param name="dbContext">The active database context.</param>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="archive">The validated workspace manifest.</param>
    /// <param name="conflictMode">Conflict resolution policy for natural-key matches.</param>
    /// <param name="zipEntries">Optional indexed ZIP entries for streaming media blob restoration.</param>
    /// <param name="blobPrefix">Entry path prefix for media blobs inside <paramref name="zipEntries"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The populated <see cref="WorkspaceArchiveImportSummary"/>.</returns>
    private async ValueTask<WorkspaceArchiveImportSummary> ImportWorkspaceCoreAsync(
        StreamActionsDbContext dbContext,
        Guid workspaceId,
        WorkspacePortableArchive archive,
        WorkspaceArchiveConflictMode conflictMode,
        IReadOnlyDictionary<string, ZipArchiveEntry>? zipEntries,
        string blobPrefix,
        CancellationToken cancellationToken)
    {
        Workspace targetWorkspace = await dbContext.Workspaces
            .AsTracking()
            .FirstOrDefaultAsync(x => x.Id == workspaceId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"Target workspace '{workspaceId}' was not found.");

        ImportCountTracker counts = new();
        DateTimeOffset now = this._timeProvider.GetUtcNow();

        if (archive.WorkspaceSettings is not null && conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
        {
            PortableWorkspaceSettingsDto ws = archive.WorkspaceSettings;
            targetWorkspace.RequireExternalOidcLogin = ws.RequireExternalOidcLogin;
            targetWorkspace.AllowCustomBotAccountOverride = ws.AllowCustomBotAccountOverride;
            targetWorkspace.AllowAnonymousPublicPages = ws.AllowAnonymousPublicPages;
            targetWorkspace.AllowViewerLogin = ws.AllowViewerLogin;
            targetWorkspace.MfaPasskeyAvailability = ws.MfaPasskeyAvailability;
            targetWorkspace.MfaTotpAvailability = ws.MfaTotpAvailability;
            targetWorkspace.LoginMfaRequirement = ws.LoginMfaRequirement;
            targetWorkspace.StepUpSudoPolicy = ws.StepUpSudoPolicy;
            targetWorkspace.RequireVerifierTokenExpiry = ws.RequireVerifierTokenExpiry;
            targetWorkspace.MaxVerifierTokenLifetimeDays = ws.MaxVerifierTokenLifetimeDays;
            if (!string.IsNullOrWhiteSpace(ws.BotCulture))
            {
                targetWorkspace.BotCulture = ws.BotCulture.Trim();
            }

            if (!string.IsNullOrWhiteSpace(ws.TimeZoneId))
            {
                targetWorkspace.TimeZoneId = ws.TimeZoneId.Trim();
            }

            counts.Updated("workspaceSettings");
        }

        // Command groups MUST be imported before commands so CommandGroupId remaps cleanly.
        Dictionary<Guid, Guid> commandGroupIdMap = await ImportCommandGroupsAsync(
            dbContext, workspaceId, archive.CommandGroups, conflictMode, counts, now, cancellationToken).ConfigureAwait(false);

        await ImportCommandsAsync(
            dbContext, workspaceId, archive.Commands, commandGroupIdMap, conflictMode, counts, cancellationToken).ConfigureAwait(false);

        await ImportTimersAsync(
            dbContext, workspaceId, archive.Timers, conflictMode, counts, cancellationToken).ConfigureAwait(false);

        await ImportKeywordsAsync(
            dbContext, workspaceId, archive.Keywords, conflictMode, counts, now, cancellationToken).ConfigureAwait(false);

        Dictionary<Guid, Guid> permissionGroupIdMap = await ImportPermissionGroupsAsync(
            dbContext, workspaceId, archive.PermissionGroups, conflictMode, counts, cancellationToken).ConfigureAwait(false);

        await ImportPermissionGrantsAndMembersAsync(
            dbContext, workspaceId, archive.PermissionGrants, archive.PermissionGroupMembers, archive.UserPermissionOverrides, permissionGroupIdMap, conflictMode, counts, now, cancellationToken).ConfigureAwait(false);

        await ImportCountersAndKeyValuesAsync(
            dbContext, workspaceId, archive.Counters, archive.KeyValueEntries, conflictMode, counts, now, cancellationToken).ConfigureAwait(false);

        Dictionary<Guid, Guid> filterRuleIdMap = await ImportModerationAndEventConfigAsync(
            dbContext, workspaceId, archive, conflictMode, counts, now, cancellationToken).ConfigureAwait(false);

        await ImportExternalConfigAsync(
            dbContext, workspaceId, archive, conflictMode, counts, now, cancellationToken).ConfigureAwait(false);

        Dictionary<Guid, Guid> taskIdMap = await ImportAutomationAndScriptsAsync(
            dbContext, workspaceId, archive, conflictMode, counts, now, cancellationToken).ConfigureAwait(false);

        (Dictionary<Guid, Guid> mediaAssetIdMap, int restoredBlobCount) = archive.MediaAssets is { Count: > 0 }
            ? await this.ImportMediaAssetsAsync(dbContext, workspaceId, archive, conflictMode, zipEntries, blobPrefix, counts, cancellationToken).ConfigureAwait(false)
            : ([], 0);

        Dictionary<Guid, Guid> overlayIdMap = await ImportOverlaysAndRuntimeConfigAsync(
            dbContext, workspaceId, archive, mediaAssetIdMap, conflictMode, counts, now, cancellationToken).ConfigureAwait(false);
        _ = overlayIdMap;

        await ImportEngagementAndLoyaltyAsync(
            dbContext, workspaceId, archive, taskIdMap, filterRuleIdMap, conflictMode, counts, now, cancellationToken).ConfigureAwait(false);

        return new WorkspaceArchiveImportSummary
        {
            TargetWorkspaceId = workspaceId,
            SourceWorkspaceId = archive.SourceWorkspaceId,
            SourceWorkspaceName = archive.WorkspaceName,
            SourceWorkspaceSlug = archive.WorkspaceSlug,
            ExportedAtUtc = archive.ExportedAtUtc,
            ConflictMode = conflictMode,
            ImportedCounts = counts.ImportedCounts,
            UpdatedCounts = counts.UpdatedCounts,
            SkippedCounts = counts.SkippedCounts,
            ExcludedSecrets = archive.ExcludedSecrets,
            SecretMetadata = archive.SecretMetadata,
            RestoredMediaBlobCount = restoredBlobCount,
        };
    }

    /// <summary>
    /// Imports command groups and returns a map from source group IDs to persisted target group IDs.
    /// </summary>
    private static async ValueTask<Dictionary<Guid, Guid>> ImportCommandGroupsAsync(
        StreamActionsDbContext dbContext,
        Guid workspaceId,
        IReadOnlyList<PortableCommandGroupDto> dtos,
        WorkspaceArchiveConflictMode conflictMode,
        ImportCountTracker counts,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        Dictionary<Guid, Guid> idMap = [];
        if (dtos.Count == 0)
        {
            return idMap;
        }

        Dictionary<string, WorkspaceCommandGroup> existingByName = (await dbContext.WorkspaceCommandGroups
            .AsTracking()
            .Where(x => x.WorkspaceId == workspaceId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false))
            .ToDictionary(static g => NormalizeLower(g.Name), StringComparer.Ordinal);

        foreach (PortableCommandGroupDto dto in dtos)
        {
            string key = NormalizeLower(dto.Name);
            if (existingByName.TryGetValue(key, out WorkspaceCommandGroup? existing))
            {
                if (dto.OriginalCommandGroupId != Guid.Empty)
                {
                    idMap[dto.OriginalCommandGroupId] = existing.Id;
                }

                if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                {
                    existing.Name = dto.Name;
                    existing.Description = dto.Description;
                    existing.DefaultPermissionKey = dto.DefaultPermissionKey;
                    existing.DefaultGlobalCooldownSeconds = dto.DefaultGlobalCooldownSeconds;
                    existing.DefaultUserCooldownSeconds = dto.DefaultUserCooldownSeconds;
                    existing.DefaultCostPoints = dto.DefaultCostPoints;
                    existing.GameRestriction = dto.GameRestriction;
                    existing.SortOrder = dto.SortOrder;
                    existing.IsEnabled = dto.IsEnabled;
                    existing.UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc;
                    counts.Updated("commandGroups");
                }
                else
                {
                    counts.Skipped("commandGroups");
                }

                continue;
            }

            Guid newId = Guid.CreateVersion7();
            WorkspaceCommandGroup created = new()
            {
                Id = newId,
                WorkspaceId = workspaceId,
                Name = dto.Name,
                Description = dto.Description,
                DefaultPermissionKey = dto.DefaultPermissionKey,
                DefaultGlobalCooldownSeconds = dto.DefaultGlobalCooldownSeconds,
                DefaultUserCooldownSeconds = dto.DefaultUserCooldownSeconds,
                DefaultCostPoints = dto.DefaultCostPoints,
                GameRestriction = dto.GameRestriction,
                SortOrder = dto.SortOrder,
                IsEnabled = dto.IsEnabled,
                CreatedAtUtc = dto.CreatedAtUtc == default ? now : dto.CreatedAtUtc,
                UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc,
            };
            _ = dbContext.WorkspaceCommandGroups.Add(created);
            existingByName[key] = created;
            if (dto.OriginalCommandGroupId != Guid.Empty)
            {
                idMap[dto.OriginalCommandGroupId] = newId;
            }

            counts.Imported("commandGroups");
        }

        return idMap;
    }

    /// <summary>
    /// Imports custom commands with remapped command group IDs and counter scope modes.
    /// </summary>
    private static async ValueTask ImportCommandsAsync(
        StreamActionsDbContext dbContext,
        Guid workspaceId,
        IReadOnlyList<PortableCommandDto> dtos,
        Dictionary<Guid, Guid> commandGroupIdMap,
        WorkspaceArchiveConflictMode conflictMode,
        ImportCountTracker counts,
        CancellationToken cancellationToken)
    {
        if (dtos.Count == 0)
        {
            return;
        }

        Dictionary<string, CustomCommand> existingByTrigger = (await dbContext.CustomCommands
            .AsTracking()
            .Where(x => x.WorkspaceId == workspaceId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false))
            .ToDictionary(static c => NormalizeLower(c.Trigger), StringComparer.Ordinal);

        foreach (PortableCommandDto dto in dtos)
        {
            string trigger = NormalizeLower(dto.Trigger);
            Guid? mappedGroupId = dto.OriginalCommandGroupId.HasValue
                && commandGroupIdMap.TryGetValue(dto.OriginalCommandGroupId.Value, out Guid gId)
                    ? gId
                    : null;

            if (existingByTrigger.TryGetValue(trigger, out CustomCommand? existing))
            {
                if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                {
                    existing.CommandGroupId = mappedGroupId;
                    existing.AliasesJson = dto.AliasesJson;
                    existing.GlobalCooldownSeconds = dto.GlobalCooldownSeconds;
                    existing.UserCooldownSeconds = dto.UserCooldownSeconds;
                    existing.CostPoints = dto.CostPoints;
                    existing.RewardPoints = dto.RewardPoints;
                    existing.BoundCounterName = dto.BoundCounterName?.Trim().ToLowerInvariant();
                    existing.BoundCounterScopeMode = dto.BoundCounterScopeMode;
                    existing.CounterUsageBehavior = dto.CounterUsageBehavior;
                    existing.DeliveryMode = dto.DeliveryMode;
                    existing.StreamStatusRequirement = dto.StreamStatusRequirement;
                    existing.IsHiddenFromPublicPortal = dto.IsHiddenFromPublicPortal;
                    existing.ExposeAsDiscordSlashCommand = dto.ExposeAsDiscordSlashCommand;
                    existing.RoutineJson = dto.RoutineJson;
                    existing.IsEnabled = dto.IsEnabled;
                    existing.Metadata = dto.Metadata;
                    counts.Updated("commands");
                }
                else
                {
                    counts.Skipped("commands");
                }

                continue;
            }

            CustomCommand created = new()
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                CommandGroupId = mappedGroupId,
                Trigger = trigger,
                AliasesJson = dto.AliasesJson,
                GlobalCooldownSeconds = dto.GlobalCooldownSeconds,
                UserCooldownSeconds = dto.UserCooldownSeconds,
                CostPoints = dto.CostPoints,
                RewardPoints = dto.RewardPoints,
                BoundCounterName = dto.BoundCounterName?.Trim().ToLowerInvariant(),
                BoundCounterScopeMode = dto.BoundCounterScopeMode,
                CounterUsageBehavior = dto.CounterUsageBehavior,
                DeliveryMode = dto.DeliveryMode,
                StreamStatusRequirement = dto.StreamStatusRequirement,
                IsHiddenFromPublicPortal = dto.IsHiddenFromPublicPortal,
                ExposeAsDiscordSlashCommand = dto.ExposeAsDiscordSlashCommand,
                RoutineJson = dto.RoutineJson,
                IsEnabled = dto.IsEnabled,
                Metadata = dto.Metadata,
            };
            _ = dbContext.CustomCommands.Add(created);
            existingByTrigger[trigger] = created;
            counts.Imported("commands");
        }
    }

    /// <summary>
    /// Imports scheduled workspace timers using natural-key matching.
    /// </summary>
    private static async ValueTask ImportTimersAsync(
        StreamActionsDbContext dbContext,
        Guid workspaceId,
        IReadOnlyList<PortableTimerDto> dtos,
        WorkspaceArchiveConflictMode conflictMode,
        ImportCountTracker counts,
        CancellationToken cancellationToken)
    {
        if (dtos.Count == 0)
        {
            return;
        }

        List<WorkspaceTimer> existingTimers = await dbContext.WorkspaceTimers
            .AsTracking()
            .Where(x => x.WorkspaceId == workspaceId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (PortableTimerDto dto in dtos)
        {
            string normalizedTrigger = BuiltInCommandRegistry.NormalizeTrigger(dto.CommandTrigger);
            string? triggerValue = string.IsNullOrEmpty(normalizedTrigger)
                ? null
                : (normalizedTrigger.Length > 64 ? normalizedTrigger[..64] : normalizedTrigger);

            WorkspaceTimer? existing = existingTimers.FirstOrDefault(t =>
                string.Equals(t.PoolName, dto.PoolName, StringComparison.OrdinalIgnoreCase)
                && string.Equals(t.CommandTrigger, triggerValue, StringComparison.OrdinalIgnoreCase)
                && string.Equals(t.RoutineJson, dto.RoutineJson, StringComparison.Ordinal));

            if (existing is not null)
            {
                if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                {
                    existing.SelectionMode = dto.SelectionMode;
                    existing.IntervalSeconds = dto.IntervalSeconds;
                    existing.MinChatLinesThreshold = dto.MinChatLinesThreshold;
                    existing.StreamStatusRequirement = dto.StreamStatusRequirement;
                    existing.GameRestriction = dto.GameRestriction;
                    existing.IsEnabled = dto.IsEnabled;
                    existing.IsCommandEnabled = dto.IsCommandEnabled;
                    existing.MarkSentOnCommandTrigger = dto.MarkSentOnCommandTrigger;
                    existing.CommandDefaultAllowedDesignations = dto.CommandDefaultAllowedDesignations;
                    existing.CommandGlobalCooldownSeconds = Math.Max(0, dto.CommandGlobalCooldownSeconds);
                    existing.CommandUserCooldownSeconds = Math.Max(0, dto.CommandUserCooldownSeconds);
                    existing.ShowCommandInPublicPortal = dto.ShowCommandInPublicPortal;
                    counts.Updated("timers");
                }
                else
                {
                    counts.Skipped("timers");
                }

                continue;
            }

            WorkspaceTimer created = new()
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                PoolName = dto.PoolName,
                SelectionMode = dto.SelectionMode,
                IntervalSeconds = dto.IntervalSeconds,
                MinChatLinesThreshold = dto.MinChatLinesThreshold,
                StreamStatusRequirement = dto.StreamStatusRequirement,
                GameRestriction = dto.GameRestriction,
                RoutineJson = dto.RoutineJson,
                IsEnabled = dto.IsEnabled,
                CommandTrigger = triggerValue,
                IsCommandEnabled = dto.IsCommandEnabled,
                MarkSentOnCommandTrigger = dto.MarkSentOnCommandTrigger,
                CommandDefaultAllowedDesignations = dto.CommandDefaultAllowedDesignations,
                CommandGlobalCooldownSeconds = Math.Max(0, dto.CommandGlobalCooldownSeconds),
                CommandUserCooldownSeconds = Math.Max(0, dto.CommandUserCooldownSeconds),
                ShowCommandInPublicPortal = dto.ShowCommandInPublicPortal,
            };
            _ = dbContext.WorkspaceTimers.Add(created);
            existingTimers.Add(created);
            counts.Imported("timers");
        }
    }

    /// <summary>
    /// Imports workspace chat keywords keyed by normalized name.
    /// </summary>
    private static async ValueTask ImportKeywordsAsync(
        StreamActionsDbContext dbContext,
        Guid workspaceId,
        IReadOnlyList<PortableKeywordDto> dtos,
        WorkspaceArchiveConflictMode conflictMode,
        ImportCountTracker counts,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (dtos.Count == 0)
        {
            return;
        }

        Dictionary<string, WorkspaceKeyword> existingByName = (await dbContext.WorkspaceKeywords
            .AsTracking()
            .Where(x => x.WorkspaceId == workspaceId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false))
            .ToDictionary(static k => NormalizeLower(k.Name), StringComparer.Ordinal);

        foreach (PortableKeywordDto dto in dtos)
        {
            string key = NormalizeLower(dto.Name);
            if (existingByName.TryGetValue(key, out WorkspaceKeyword? existing))
            {
                if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                {
                    existing.Name = dto.Name;
                    existing.Pattern = dto.Pattern;
                    existing.IsRegex = dto.IsRegex;
                    existing.IsCaseSensitive = dto.IsCaseSensitive;
                    existing.IgnoreUserMentions = dto.IgnoreUserMentions;
                    existing.GameRestriction = dto.GameRestriction;
                    existing.RequiredPermissionKey = dto.RequiredPermissionKey;
                    existing.GlobalCooldownSeconds = dto.GlobalCooldownSeconds;
                    existing.UserCooldownSeconds = dto.UserCooldownSeconds;
                    existing.StreamStatusRequirement = dto.StreamStatusRequirement;
                    existing.RoutineJson = dto.RoutineJson;
                    existing.IsEnabled = dto.IsEnabled;
                    existing.UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc;
                    counts.Updated("keywords");
                }
                else
                {
                    counts.Skipped("keywords");
                }

                continue;
            }

            WorkspaceKeyword created = new()
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                Name = dto.Name,
                Pattern = dto.Pattern,
                IsRegex = dto.IsRegex,
                IsCaseSensitive = dto.IsCaseSensitive,
                IgnoreUserMentions = dto.IgnoreUserMentions,
                GameRestriction = dto.GameRestriction,
                RequiredPermissionKey = dto.RequiredPermissionKey,
                GlobalCooldownSeconds = dto.GlobalCooldownSeconds,
                UserCooldownSeconds = dto.UserCooldownSeconds,
                StreamStatusRequirement = dto.StreamStatusRequirement,
                RoutineJson = dto.RoutineJson,
                IsEnabled = dto.IsEnabled,
                CreatedAtUtc = dto.CreatedAtUtc == default ? now : dto.CreatedAtUtc,
                UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc,
            };
            _ = dbContext.WorkspaceKeywords.Add(created);
            existingByName[key] = created;
            counts.Imported("keywords");
        }
    }

    /// <summary>
    /// Imports workspace-scoped permission groups and returns an ID remap dictionary.
    /// </summary>
    private static async ValueTask<Dictionary<Guid, Guid>> ImportPermissionGroupsAsync(
        StreamActionsDbContext dbContext,
        Guid workspaceId,
        IReadOnlyList<PortablePermissionGroupDto> dtos,
        WorkspaceArchiveConflictMode conflictMode,
        ImportCountTracker counts,
        CancellationToken cancellationToken)
    {
        Dictionary<Guid, Guid> idMap = [];
        if (dtos.Count == 0)
        {
            return idMap;
        }

        Dictionary<string, PermissionGroup> existingByName = (await dbContext.PermissionGroups
            .AsTracking()
            .Where(x => x.WorkspaceId == workspaceId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false))
            .ToDictionary(static g => NormalizeLower(g.Name), StringComparer.Ordinal);

        foreach (PortablePermissionGroupDto dto in dtos)
        {
            string key = NormalizeLower(dto.Name);
            if (existingByName.TryGetValue(key, out PermissionGroup? existing))
            {
                idMap[dto.OriginalGroupId] = existing.Id;
                if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                {
                    ApplyPermissionGroup(existing, dto, includeQuotas: false);
                    counts.Updated("permissionGroups");
                }
                else
                {
                    counts.Skipped("permissionGroups");
                }

                continue;
            }

            Guid newId = Guid.CreateVersion7();
            PermissionGroup created = new()
            {
                Id = newId,
                WorkspaceId = workspaceId,
            };
            ApplyPermissionGroup(created, dto, includeQuotas: false);
            _ = dbContext.PermissionGroups.Add(created);
            existingByName[key] = created;
            idMap[dto.OriginalGroupId] = newId;
            counts.Imported("permissionGroups");
        }

        return idMap;
    }

    /// <summary>
    /// Imports workspace permission grants, explicit group members, and per-user overrides.
    /// </summary>
    private static async ValueTask ImportPermissionGrantsAndMembersAsync(
        StreamActionsDbContext dbContext,
        Guid workspaceId,
        IReadOnlyList<PortablePermissionGrantDto> grants,
        IReadOnlyList<PortablePermissionGroupMemberDto> members,
        IReadOnlyList<PortableUserPermissionOverrideDto> overrides,
        Dictionary<Guid, Guid> groupIdMap,
        WorkspaceArchiveConflictMode conflictMode,
        ImportCountTracker counts,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        List<Guid> mappedGroupIds = [.. groupIdMap.Values.Distinct()];
        if (grants.Count > 0 && mappedGroupIds.Count > 0)
        {
            Dictionary<(Guid, string), PermissionGrant> existingGrants = (await dbContext.PermissionGrants
                .AsTracking()
                .Where(x => mappedGroupIds.Contains(x.GroupId))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
                .ToDictionary(static g => (g.GroupId, NormalizeLower(g.PermissionKey)));

            foreach (PortablePermissionGrantDto dto in grants)
            {
                if (!groupIdMap.TryGetValue(dto.OriginalGroupId, out Guid targetGroupId))
                {
                    continue;
                }

                (Guid, string) key = (targetGroupId, NormalizeLower(dto.PermissionKey));
                if (existingGrants.TryGetValue(key, out PermissionGrant? existing))
                {
                    if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                    {
                        existing.State = dto.State;
                        counts.Updated("permissionGrants");
                    }
                    else
                    {
                        counts.Skipped("permissionGrants");
                    }

                    continue;
                }

                PermissionGrant created = new()
                {
                    Id = Guid.CreateVersion7(),
                    GroupId = targetGroupId,
                    PermissionKey = dto.PermissionKey,
                    State = dto.State,
                };
                _ = dbContext.PermissionGrants.Add(created);
                existingGrants[key] = created;
                counts.Imported("permissionGrants");
            }
        }

        if (members.Count > 0 && mappedGroupIds.Count > 0)
        {
            Dictionary<(Guid, string, string), PermissionGroupMember> existingMembers = (await dbContext.PermissionGroupMembers
                .AsTracking()
                .Where(x => mappedGroupIds.Contains(x.GroupId))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
                .ToDictionary(static m => (m.GroupId, NormalizeLower(m.PlatformId), NormalizeLower(m.PlatformUserId)));

            foreach (PortablePermissionGroupMemberDto dto in members)
            {
                if (!groupIdMap.TryGetValue(dto.OriginalGroupId, out Guid targetGroupId))
                {
                    continue;
                }

                string platformId = NormalizeLower(dto.PlatformId);
                string platformUserId = NormalizeLower(dto.PlatformUserId);
                (Guid, string, string) key = (targetGroupId, platformId, platformUserId);
                if (existingMembers.TryGetValue(key, out PermissionGroupMember? existing))
                {
                    if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                    {
                        existing.LastKnownUsername = dto.LastKnownUsername;
                        counts.Updated("permissionGroupMembers");
                    }
                    else
                    {
                        counts.Skipped("permissionGroupMembers");
                    }

                    continue;
                }

                PermissionGroupMember created = new()
                {
                    Id = Guid.CreateVersion7(),
                    GroupId = targetGroupId,
                    PlatformId = platformId,
                    PlatformUserId = platformUserId,
                    LastKnownUsername = dto.LastKnownUsername,
                    AddedAtUtc = dto.AddedAtUtc == default ? now : dto.AddedAtUtc,
                };
                _ = dbContext.PermissionGroupMembers.Add(created);
                existingMembers[key] = created;
                counts.Imported("permissionGroupMembers");
            }
        }

        if (overrides.Count > 0)
        {
            Dictionary<(string, string, string), UserPermissionOverride> existingOverrides = (await dbContext.UserPermissionOverrides
                .AsTracking()
                .Where(x => x.WorkspaceId == workspaceId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
                .ToDictionary(static o => (NormalizeLower(o.PlatformId), NormalizeLower(o.PlatformUserId), NormalizeLower(o.PermissionKey)));

            foreach (PortableUserPermissionOverrideDto dto in overrides)
            {
                string platformId = NormalizeLower(dto.PlatformId);
                string platformUserId = NormalizeLower(dto.PlatformUserId);
                string permKey = NormalizeLower(dto.PermissionKey);
                (string, string, string) key = (platformId, platformUserId, permKey);
                if (existingOverrides.TryGetValue(key, out UserPermissionOverride? existing))
                {
                    if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                    {
                        existing.State = dto.State;
                        counts.Updated("userPermissionOverrides");
                    }
                    else
                    {
                        counts.Skipped("userPermissionOverrides");
                    }

                    continue;
                }

                UserPermissionOverride created = new()
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    PlatformId = platformId,
                    PlatformUserId = platformUserId,
                    PermissionKey = dto.PermissionKey,
                    State = dto.State,
                };
                _ = dbContext.UserPermissionOverrides.Add(created);
                existingOverrides[key] = created;
                counts.Imported("userPermissionOverrides");
            }
        }
    }

    /// <summary>
    /// Imports workspace counters and key-value entries.
    /// </summary>
    private static async ValueTask ImportCountersAndKeyValuesAsync(
        StreamActionsDbContext dbContext,
        Guid workspaceId,
        IReadOnlyList<PortableCounterDto> counters,
        IReadOnlyList<PortableKeyValueEntryDto> kvEntries,
        WorkspaceArchiveConflictMode conflictMode,
        ImportCountTracker counts,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (counters.Count > 0)
        {
            Dictionary<(string, CounterScopeMode, string), WorkspaceCounter> existingCounters = (await dbContext.WorkspaceCounters
                .AsTracking()
                .Where(x => x.WorkspaceId == workspaceId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
                .ToDictionary(static c => (NormalizeLower(c.CounterName), c.ScopeMode, c.GameCategory));

            foreach (PortableCounterDto dto in counters)
            {
                string name = NormalizeLower(dto.CounterName);
                (string, CounterScopeMode, string) key = (name, dto.ScopeMode, dto.GameCategory);
                if (existingCounters.TryGetValue(key, out WorkspaceCounter? existing))
                {
                    if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                    {
                        existing.CurrentValue = dto.CurrentValue;
                        existing.UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc;
                        counts.Updated("counters");
                    }
                    else
                    {
                        counts.Skipped("counters");
                    }

                    continue;
                }

                WorkspaceCounter created = new()
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    CounterName = name,
                    ScopeMode = dto.ScopeMode,
                    GameCategory = dto.GameCategory,
                    CurrentValue = dto.CurrentValue,
                    UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc,
                };
                _ = dbContext.WorkspaceCounters.Add(created);
                existingCounters[key] = created;
                counts.Imported("counters");
            }
        }

        if (kvEntries.Count > 0)
        {
            Dictionary<(string, string, string), WorkspaceKeyValueEntry> existingKv = (await dbContext.WorkspaceKeyValueEntries
                .AsTracking()
                .Where(x => x.WorkspaceId == workspaceId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
                .ToDictionary(static k => (NormalizeLower(k.TableName), NormalizeLower(k.Section), NormalizeLower(k.Variable)));

            foreach (PortableKeyValueEntryDto dto in kvEntries)
            {
                string table = NormalizeLower(dto.TableName);
                string section = NormalizeLower(dto.Section);
                string variable = NormalizeLower(dto.Variable);
                (string, string, string) key = (table, section, variable);
                if (existingKv.TryGetValue(key, out WorkspaceKeyValueEntry? existing))
                {
                    if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                    {
                        existing.Value = dto.Value;
                        counts.Updated("keyValueEntries");
                    }
                    else
                    {
                        counts.Skipped("keyValueEntries");
                    }

                    continue;
                }

                WorkspaceKeyValueEntry created = new()
                {
                    WorkspaceId = workspaceId,
                    TableName = table,
                    Section = section,
                    Variable = variable,
                    Value = dto.Value,
                };
                _ = dbContext.WorkspaceKeyValueEntries.Add(created);
                existingKv[key] = created;
                counts.Imported("keyValueEntries");
            }
        }
    }

    /// <summary>
    /// Imports event settings, moderation policy settings (resetting transient lockdown), filter rules, and blocklist subscriptions.
    /// </summary>
    private static async ValueTask<Dictionary<Guid, Guid>> ImportModerationAndEventConfigAsync(
        StreamActionsDbContext dbContext,
        Guid workspaceId,
        WorkspacePortableArchive archive,
        WorkspaceArchiveConflictMode conflictMode,
        ImportCountTracker counts,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (archive.EventSettings is not null)
        {
            WorkspaceEventSettings? existingEvent = await dbContext.WorkspaceEventSettings
                .AsTracking()
                .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId, cancellationToken)
                .ConfigureAwait(false);
            PortableEventSettingsDto dto = archive.EventSettings;
            if (existingEvent is null)
            {
                _ = dbContext.WorkspaceEventSettings.Add(new WorkspaceEventSettings
                {
                    WorkspaceId = workspaceId,
                    GiftSubAnnouncementMode = dto.GiftSubAnnouncementMode,
                    GiftSubDebounceSeconds = dto.GiftSubDebounceSeconds,
                    DefaultChatSyncMode = dto.DefaultChatSyncMode,
                    StreamOfflinePolicy = dto.StreamOfflinePolicy,
                    PreAirReviewEnabled = dto.PreAirReviewEnabled,
                    PreAirReviewDelaySeconds = dto.PreAirReviewDelaySeconds,
                    PreAirReviewCategoriesJson = dto.PreAirReviewCategoriesJson,
                    ModerationHoldTtlSeconds = dto.ModerationHoldTtlSeconds,
                    EventReplayDeduplicationTtlMinutes = dto.EventReplayDeduplicationTtlMinutes,
                    AutoShoutoutOnRaidEnabled = dto.AutoShoutoutOnRaidEnabled,
                    AutoShoutoutMinRaidViewers = dto.AutoShoutoutMinRaidViewers,
                    AutoShoutoutMessageTemplate = dto.AutoShoutoutMessageTemplate,
                    LurkSuppressMentions = dto.LurkSuppressMentions,
                    LurkExcludeFromRandomChatter = dto.LurkExcludeFromRandomChatter,
                    LurkMessageTemplate = dto.LurkMessageTemplate,
                    UnlurkMessageTemplate = dto.UnlurkMessageTemplate,
                    TriggerClipOnRaidShoutout = dto.TriggerClipOnRaidShoutout,
                    UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc,
                });
                counts.Imported("eventSettings");
            }
            else if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
            {
                existingEvent.GiftSubAnnouncementMode = dto.GiftSubAnnouncementMode;
                existingEvent.GiftSubDebounceSeconds = dto.GiftSubDebounceSeconds;
                existingEvent.DefaultChatSyncMode = dto.DefaultChatSyncMode;
                existingEvent.StreamOfflinePolicy = dto.StreamOfflinePolicy;
                existingEvent.PreAirReviewEnabled = dto.PreAirReviewEnabled;
                existingEvent.PreAirReviewDelaySeconds = dto.PreAirReviewDelaySeconds;
                existingEvent.PreAirReviewCategoriesJson = dto.PreAirReviewCategoriesJson;
                existingEvent.ModerationHoldTtlSeconds = dto.ModerationHoldTtlSeconds;
                existingEvent.EventReplayDeduplicationTtlMinutes = dto.EventReplayDeduplicationTtlMinutes;
                existingEvent.AutoShoutoutOnRaidEnabled = dto.AutoShoutoutOnRaidEnabled;
                existingEvent.AutoShoutoutMinRaidViewers = dto.AutoShoutoutMinRaidViewers;
                existingEvent.AutoShoutoutMessageTemplate = dto.AutoShoutoutMessageTemplate;
                existingEvent.LurkSuppressMentions = dto.LurkSuppressMentions;
                existingEvent.LurkExcludeFromRandomChatter = dto.LurkExcludeFromRandomChatter;
                existingEvent.LurkMessageTemplate = dto.LurkMessageTemplate;
                existingEvent.UnlurkMessageTemplate = dto.UnlurkMessageTemplate;
                existingEvent.TriggerClipOnRaidShoutout = dto.TriggerClipOnRaidShoutout;
                existingEvent.UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc;
                counts.Updated("eventSettings");
            }
            else
            {
                counts.Skipped("eventSettings");
            }
        }

        if (archive.ModerationSettings is not null)
        {
            WorkspaceModerationSettings? existingMod = await dbContext.WorkspaceModerationSettings
                .AsTracking()
                .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId, cancellationToken)
                .ConfigureAwait(false);
            PortableModerationSettingsDto dto = archive.ModerationSettings;
            if (existingMod is null)
            {
                _ = dbContext.WorkspaceModerationSettings.Add(new WorkspaceModerationSettings
                {
                    WorkspaceId = workspaceId,
                    IsEnabled = dto.IsEnabled,
                    ClearStrikesOnManualUnbanOrUntimeout = dto.ClearStrikesOnManualUnbanOrUntimeout,
                    DefaultWarningDeliveryMode = dto.DefaultWarningDeliveryMode,
                    LinkFilterEnabled = dto.LinkFilterEnabled,
                    LinkFilterMode = dto.LinkFilterMode,
                    AllowedDomainsJson = dto.AllowedDomainsJson,
                    CapsFilterEnabled = dto.CapsFilterEnabled,
                    CapsMinLength = dto.CapsMinLength,
                    CapsMaxPercentage = dto.CapsMaxPercentage,
                    SymbolsFilterEnabled = dto.SymbolsFilterEnabled,
                    SymbolsMinLength = dto.SymbolsMinLength,
                    SymbolsMaxPercentage = dto.SymbolsMaxPercentage,
                    ScreenAlertPayloadsForCapsAndSymbols = dto.ScreenAlertPayloadsForCapsAndSymbols,
                    LockdownActive = false,
                    LockdownPolicy = dto.LockdownPolicy,
                    LockdownTimeoutSeconds = dto.LockdownTimeoutSeconds,
                    LockdownActivatedAtUtc = null,
                    LockdownExpiresAtUtc = null,
                    LockdownReason = null,
                    LockdownActivateShieldMode = dto.LockdownActivateShieldMode,
                    BurstShieldEnabled = dto.BurstShieldEnabled,
                    BurstShieldFollowThreshold = dto.BurstShieldFollowThreshold,
                    BurstShieldFollowWindowSeconds = dto.BurstShieldFollowWindowSeconds,
                    BurstShieldNewAccountChatThreshold = dto.BurstShieldNewAccountChatThreshold,
                    BurstShieldNewAccountChatWindowSeconds = dto.BurstShieldNewAccountChatWindowSeconds,
                    BurstShieldNewAccountMaxAgeDays = dto.BurstShieldNewAccountMaxAgeDays,
                    BurstShieldQuietRecoverySeconds = dto.BurstShieldQuietRecoverySeconds,
                    BurstShieldActivateShieldMode = dto.BurstShieldActivateShieldMode,
                    BurstShieldActivateLockdown = dto.BurstShieldActivateLockdown,
                    BurstShieldAutoPunishAccounts = dto.BurstShieldAutoPunishAccounts,
                    BurstShieldAutoPunishAction = dto.BurstShieldAutoPunishAction,
                    BurstShieldAutoPunishTimeoutSeconds = dto.BurstShieldAutoPunishTimeoutSeconds,
                    CategoryPoliciesJson = dto.CategoryPoliciesJson,
                    UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc,
                });
                counts.Imported("moderationSettings");
            }
            else if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
            {
                existingMod.IsEnabled = dto.IsEnabled;
                existingMod.ClearStrikesOnManualUnbanOrUntimeout = dto.ClearStrikesOnManualUnbanOrUntimeout;
                existingMod.DefaultWarningDeliveryMode = dto.DefaultWarningDeliveryMode;
                existingMod.LinkFilterEnabled = dto.LinkFilterEnabled;
                existingMod.LinkFilterMode = dto.LinkFilterMode;
                existingMod.AllowedDomainsJson = dto.AllowedDomainsJson;
                existingMod.CapsFilterEnabled = dto.CapsFilterEnabled;
                existingMod.CapsMinLength = dto.CapsMinLength;
                existingMod.CapsMaxPercentage = dto.CapsMaxPercentage;
                existingMod.SymbolsFilterEnabled = dto.SymbolsFilterEnabled;
                existingMod.SymbolsMinLength = dto.SymbolsMinLength;
                existingMod.SymbolsMaxPercentage = dto.SymbolsMaxPercentage;
                existingMod.ScreenAlertPayloadsForCapsAndSymbols = dto.ScreenAlertPayloadsForCapsAndSymbols;
                existingMod.LockdownActive = false;
                existingMod.LockdownPolicy = dto.LockdownPolicy;
                existingMod.LockdownTimeoutSeconds = dto.LockdownTimeoutSeconds;
                existingMod.LockdownActivatedAtUtc = null;
                existingMod.LockdownExpiresAtUtc = null;
                existingMod.LockdownReason = null;
                existingMod.LockdownActivateShieldMode = dto.LockdownActivateShieldMode;
                existingMod.BurstShieldEnabled = dto.BurstShieldEnabled;
                existingMod.BurstShieldFollowThreshold = dto.BurstShieldFollowThreshold;
                existingMod.BurstShieldFollowWindowSeconds = dto.BurstShieldFollowWindowSeconds;
                existingMod.BurstShieldNewAccountChatThreshold = dto.BurstShieldNewAccountChatThreshold;
                existingMod.BurstShieldNewAccountChatWindowSeconds = dto.BurstShieldNewAccountChatWindowSeconds;
                existingMod.BurstShieldNewAccountMaxAgeDays = dto.BurstShieldNewAccountMaxAgeDays;
                existingMod.BurstShieldQuietRecoverySeconds = dto.BurstShieldQuietRecoverySeconds;
                existingMod.BurstShieldActivateShieldMode = dto.BurstShieldActivateShieldMode;
                existingMod.BurstShieldActivateLockdown = dto.BurstShieldActivateLockdown;
                existingMod.BurstShieldAutoPunishAccounts = dto.BurstShieldAutoPunishAccounts;
                existingMod.BurstShieldAutoPunishAction = dto.BurstShieldAutoPunishAction;
                existingMod.BurstShieldAutoPunishTimeoutSeconds = dto.BurstShieldAutoPunishTimeoutSeconds;
                existingMod.CategoryPoliciesJson = dto.CategoryPoliciesJson;
                existingMod.UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc;
                counts.Updated("moderationSettings");
            }
            else
            {
                counts.Skipped("moderationSettings");
            }
        }

        Dictionary<Guid, Guid> ruleIdMap = [];
        if (archive.ModerationFilterRules.Count > 0)
        {
            Dictionary<(string, Core.Moderation.ModerationFilterCategory, string), ModerationFilterRule> existingRules = (await dbContext.ModerationFilterRules
                .AsTracking()
                .Where(x => x.WorkspaceId == workspaceId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
                .ToDictionary(static r => (NormalizeLower(r.Name), r.Category, r.Pattern));

            foreach (PortableModerationFilterRuleDto dto in archive.ModerationFilterRules)
            {
                (string, Core.Moderation.ModerationFilterCategory, string) key = (NormalizeLower(dto.Name), dto.Category, dto.Pattern);
                if (existingRules.TryGetValue(key, out ModerationFilterRule? existing))
                {
                    if (dto.OriginalRuleId != Guid.Empty)
                    {
                        ruleIdMap[dto.OriginalRuleId] = existing.Id;
                    }

                    if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                    {
                        existing.RuleType = dto.RuleType;
                        existing.IsEnabled = dto.IsEnabled;
                        existing.Priority = dto.Priority;
                        existing.RequiredGamePattern = dto.RequiredGamePattern;
                        existing.RequiredTitlePattern = dto.RequiredTitlePattern;
                        existing.ExemptGamePattern = dto.ExemptGamePattern;
                        existing.ExemptTitlePattern = dto.ExemptTitlePattern;
                        existing.ApplyOnlyToFirstTimeChatters = dto.ApplyOnlyToFirstTimeChatters;
                        existing.MinAccountAgeDays = dto.MinAccountAgeDays;
                        existing.ApplyToSuspiciousUsersOnly = dto.ApplyToSuspiciousUsersOnly;
                        existing.PunishmentPolicyOverrideJson = dto.PunishmentPolicyOverrideJson;
                        existing.UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc;
                        counts.Updated("moderationFilterRules");
                    }
                    else
                    {
                        counts.Skipped("moderationFilterRules");
                    }

                    continue;
                }

                Guid newId = Guid.CreateVersion7();
                ModerationFilterRule created = new()
                {
                    Id = newId,
                    WorkspaceId = workspaceId,
                    Name = dto.Name,
                    Category = dto.Category,
                    RuleType = dto.RuleType,
                    Pattern = dto.Pattern,
                    IsEnabled = dto.IsEnabled,
                    Priority = dto.Priority,
                    RequiredGamePattern = dto.RequiredGamePattern,
                    RequiredTitlePattern = dto.RequiredTitlePattern,
                    ExemptGamePattern = dto.ExemptGamePattern,
                    ExemptTitlePattern = dto.ExemptTitlePattern,
                    ApplyOnlyToFirstTimeChatters = dto.ApplyOnlyToFirstTimeChatters,
                    MinAccountAgeDays = dto.MinAccountAgeDays,
                    ApplyToSuspiciousUsersOnly = dto.ApplyToSuspiciousUsersOnly,
                    PunishmentPolicyOverrideJson = dto.PunishmentPolicyOverrideJson,
                    CreatedAtUtc = dto.CreatedAtUtc == default ? now : dto.CreatedAtUtc,
                    UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc,
                };
                _ = dbContext.ModerationFilterRules.Add(created);
                existingRules[key] = created;
                if (dto.OriginalRuleId != Guid.Empty)
                {
                    ruleIdMap[dto.OriginalRuleId] = newId;
                }

                counts.Imported("moderationFilterRules");
            }
        }

        if (archive.BlocklistSubscriptions.Count > 0)
        {
            Dictionary<string, BlocklistSubscription> existingSubs = (await dbContext.BlocklistSubscriptions
                .AsTracking()
                .Where(x => x.WorkspaceId == workspaceId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
                .ToDictionary(static b => NormalizeLower(b.Name), StringComparer.Ordinal);

            foreach (PortableBlocklistSubscriptionDto dto in archive.BlocklistSubscriptions)
            {
                string key = NormalizeLower(dto.Name);
                if (existingSubs.TryGetValue(key, out BlocklistSubscription? existing))
                {
                    if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                    {
                        existing.SourceUrl = dto.SourceUrl;
                        existing.IsEnabled = dto.IsEnabled;
                        existing.RefreshIntervalMinutes = Math.Max(5, dto.RefreshIntervalMinutes);
                        existing.ETag = null;
                        existing.LastFetchedAtUtc = null;
                        existing.LastStatusCode = null;
                        existing.LastError = null;
                        existing.EntryCount = 0;
                        existing.CachedEntriesJson = "[]";
                        existing.UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc;
                        counts.Updated("blocklistSubscriptions");
                    }
                    else
                    {
                        counts.Skipped("blocklistSubscriptions");
                    }

                    continue;
                }

                BlocklistSubscription created = new()
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    Name = dto.Name,
                    SourceUrl = dto.SourceUrl,
                    IsEnabled = dto.IsEnabled,
                    RefreshIntervalMinutes = Math.Max(5, dto.RefreshIntervalMinutes),
                    CachedEntriesJson = "[]",
                    CreatedAtUtc = dto.CreatedAtUtc == default ? now : dto.CreatedAtUtc,
                    UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc,
                };
                _ = dbContext.BlocklistSubscriptions.Add(created);
                existingSubs[key] = created;
                counts.Imported("blocklistSubscriptions");
            }
        }

        return ruleIdMap;
    }

    /// <summary>
    /// Imports external triggers, non-secret platforms, OBS settings, OIDC metadata, and plugin states.
    /// </summary>
    private static async ValueTask ImportExternalConfigAsync(
        StreamActionsDbContext dbContext,
        Guid workspaceId,
        WorkspacePortableArchive archive,
        WorkspaceArchiveConflictMode conflictMode,
        ImportCountTracker counts,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (archive.ExternalTriggers.Count > 0)
        {
            Dictionary<string, WorkspaceExternalTrigger> existingTriggers = (await dbContext.WorkspaceExternalTriggers
                .AsTracking()
                .Where(x => x.WorkspaceId == workspaceId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
                .ToDictionary(static t => NormalizeLower(t.TriggerSlug), StringComparer.Ordinal);

            foreach (PortableExternalTriggerDto dto in archive.ExternalTriggers)
            {
                string slug = NormalizeLower(dto.TriggerSlug);
                if (existingTriggers.TryGetValue(slug, out WorkspaceExternalTrigger? existing))
                {
                    if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                    {
                        existing.Name = dto.Name;
                        existing.ActionType = dto.ActionType;
                        existing.ConfigJson = dto.ConfigJson;
                        existing.IsEnabled = dto.IsEnabled;
                        existing.UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc;
                        counts.Updated("externalTriggers");
                    }
                    else
                    {
                        counts.Skipped("externalTriggers");
                    }

                    continue;
                }

                WorkspaceExternalTrigger created = new()
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    Name = dto.Name,
                    TriggerSlug = slug,
                    ActionType = dto.ActionType,
                    ConfigJson = dto.ConfigJson,
                    IsEnabled = dto.IsEnabled,
                    CreatedAtUtc = dto.CreatedAtUtc == default ? now : dto.CreatedAtUtc,
                    UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc,
                };
                _ = dbContext.WorkspaceExternalTriggers.Add(created);
                existingTriggers[slug] = created;
                counts.Imported("externalTriggers");
            }
        }

        if (archive.Platforms.Count > 0)
        {
            Dictionary<string, WorkspacePlatform> existingPlatforms = (await dbContext.WorkspacePlatforms
                .AsTracking()
                .Where(x => x.WorkspaceId == workspaceId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
                .ToDictionary(static p => NormalizeLower(p.PlatformId), StringComparer.Ordinal);

            foreach (PortableWorkspacePlatformDto dto in archive.Platforms)
            {
                string platformId = NormalizeLower(dto.PlatformId);
                if (existingPlatforms.TryGetValue(platformId, out WorkspacePlatform? existing))
                {
                    if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                    {
                        existing.Role = dto.Role;
                        existing.PlatformChannelId = dto.PlatformChannelId;
                        existing.CustomClientId = dto.CustomClientId;
                        existing.CustomRedirectUri = dto.CustomRedirectUri;
                        existing.Metadata = dto.Metadata;
                        counts.Updated("platforms");
                    }
                    else
                    {
                        counts.Skipped("platforms");
                    }

                    continue;
                }

                WorkspacePlatform created = new()
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    PlatformId = platformId,
                    Role = dto.Role,
                    PlatformChannelId = dto.PlatformChannelId,
                    CustomClientId = dto.CustomClientId,
                    EncryptedCustomClientSecret = null,
                    CustomRedirectUri = dto.CustomRedirectUri,
                    Metadata = dto.Metadata,
                };
                _ = dbContext.WorkspacePlatforms.Add(created);
                existingPlatforms[platformId] = created;
                counts.Imported("platforms");
            }
        }

        if (archive.ObsConnections.Count > 0)
        {
            PortableObsConnectionDto dto = archive.ObsConnections[0];
            WorkspaceObsConnection? existingObs = await dbContext.WorkspaceObsConnections
                .AsTracking()
                .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId, cancellationToken)
                .ConfigureAwait(false);
            if (existingObs is null)
            {
                _ = dbContext.WorkspaceObsConnections.Add(new WorkspaceObsConnection
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    Host = dto.Host,
                    Port = dto.Port,
                    UseTls = dto.UseTls,
                    EncryptedPassword = null,
                    IsEnabled = dto.IsEnabled,
                    AutoReconnect = dto.AutoReconnect,
                    CreatedAtUtc = dto.CreatedAtUtc == default ? now : dto.CreatedAtUtc,
                    UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc,
                });
                counts.Imported("obsConnections");
            }
            else if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
            {
                existingObs.Host = dto.Host;
                existingObs.Port = dto.Port;
                existingObs.UseTls = dto.UseTls;
                existingObs.IsEnabled = dto.IsEnabled;
                existingObs.AutoReconnect = dto.AutoReconnect;
                existingObs.UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc;
                counts.Updated("obsConnections");
            }
            else
            {
                counts.Skipped("obsConnections");
            }
        }

        if (archive.OidcProviders.Count > 0)
        {
            Dictionary<string, ExternalOidcProvider> existingOidc = (await dbContext.ExternalOidcProviders
                .AsTracking()
                .Where(x => x.WorkspaceId == workspaceId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
                .ToDictionary(static p => NormalizeLower(p.Slug), StringComparer.Ordinal);

            foreach (PortableExternalOidcProviderDto dto in archive.OidcProviders)
            {
                string slug = NormalizeLower(dto.Slug);
                if (existingOidc.TryGetValue(slug, out ExternalOidcProvider? existing))
                {
                    if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                    {
                        existing.DisplayName = dto.DisplayName;
                        existing.AuthorityUrl = dto.AuthorityUrl;
                        existing.ClientId = dto.ClientId;
                        existing.ScopesJson = dto.ScopesJson;
                        existing.GroupClaimType = dto.GroupClaimType;
                        existing.IsEnabled = dto.IsEnabled;
                        counts.Updated("oidcProviders");
                    }
                    else
                    {
                        counts.Skipped("oidcProviders");
                    }

                    continue;
                }

                ExternalOidcProvider created = new()
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    Slug = slug,
                    DisplayName = dto.DisplayName,
                    AuthorityUrl = dto.AuthorityUrl,
                    ClientId = dto.ClientId,
                    EncryptedClientSecret = string.Empty,
                    ScopesJson = dto.ScopesJson,
                    GroupClaimType = dto.GroupClaimType,
                    IsEnabled = dto.IsEnabled,
                };
                _ = dbContext.ExternalOidcProviders.Add(created);
                existingOidc[slug] = created;
                counts.Imported("oidcProviders");
            }
        }

        if (archive.PluginStates.Count > 0)
        {
            Dictionary<string, PluginState> existingStates = (await dbContext.PluginStates
                .AsTracking()
                .Where(x => x.WorkspaceId == workspaceId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
                .ToDictionary(static p => NormalizeLower(p.PluginId), StringComparer.Ordinal);

            foreach (PortablePluginStateDto dto in archive.PluginStates)
            {
                string key = NormalizeLower(dto.PluginId);
                if (existingStates.TryGetValue(key, out PluginState? existing))
                {
                    if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                    {
                        existing.IsEnabled = dto.IsEnabled;
                        existing.SettingsJson = dto.SettingsJson;
                        existing.UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc;
                        counts.Updated("pluginStates");
                    }
                    else
                    {
                        counts.Skipped("pluginStates");
                    }

                    continue;
                }

                PluginState created = new()
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    PluginId = dto.PluginId,
                    IsEnabled = dto.IsEnabled,
                    SettingsJson = dto.SettingsJson,
                    UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc,
                };
                _ = dbContext.PluginStates.Add(created);
                existingStates[key] = created;
                counts.Imported("pluginStates");
            }
        }
    }

    /// <summary>
    /// Imports Action Block tasks (with two-pass recursive task GUID remapping), trigger profiles, and workspace scripts.
    /// </summary>
    private static async ValueTask<Dictionary<Guid, Guid>> ImportAutomationAndScriptsAsync(
        StreamActionsDbContext dbContext,
        Guid workspaceId,
        WorkspacePortableArchive archive,
        WorkspaceArchiveConflictMode conflictMode,
        ImportCountTracker counts,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        Dictionary<Guid, Guid> taskIdMap = [];
        List<(WorkspaceActionBlockTask Entity, PortableActionBlockTaskDto Dto, bool ShouldWriteBlocks)> pendingTasks = [];

        if (archive.ActionBlockTasks.Count > 0)
        {
            Dictionary<string, WorkspaceActionBlockTask> existingTasks = (await dbContext.WorkspaceActionBlockTasks
                .AsTracking()
                .Where(x => x.WorkspaceId == workspaceId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
                .ToDictionary(static t => NormalizeLower(t.Name), StringComparer.Ordinal);

            foreach (PortableActionBlockTaskDto dto in archive.ActionBlockTasks)
            {
                string key = NormalizeLower(dto.Name);
                List<TaskParameterDefinition> parameters = JsonSerializer.Deserialize<List<TaskParameterDefinition>>(
                    string.IsNullOrWhiteSpace(dto.InputParametersJson) ? "[]" : dto.InputParametersJson,
                    ActionBlockJson.Default) ?? [];

                if (existingTasks.TryGetValue(key, out WorkspaceActionBlockTask? existing))
                {
                    if (dto.OriginalTaskId != Guid.Empty)
                    {
                        taskIdMap[dto.OriginalTaskId] = existing.Id;
                    }

                    if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                    {
                        existing.IsEnabled = dto.IsEnabled;
                        existing.InputParameters = parameters;
                        existing.UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc;
                        pendingTasks.Add((existing, dto, true));
                        counts.Updated("actionBlockTasks");
                    }
                    else
                    {
                        counts.Skipped("actionBlockTasks");
                    }

                    continue;
                }

                Guid newId = Guid.CreateVersion7();
                WorkspaceActionBlockTask created = new()
                {
                    Id = newId,
                    WorkspaceId = workspaceId,
                    Name = dto.Name,
                    IsEnabled = dto.IsEnabled,
                    InputParameters = parameters,
                    Blocks = [],
                    UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc,
                };
                _ = dbContext.WorkspaceActionBlockTasks.Add(created);
                existingTasks[key] = created;
                if (dto.OriginalTaskId != Guid.Empty)
                {
                    taskIdMap[dto.OriginalTaskId] = newId;
                }

                pendingTasks.Add((created, dto, true));
                counts.Imported("actionBlockTasks");
            }

            foreach ((WorkspaceActionBlockTask entity, PortableActionBlockTaskDto dto, bool shouldWriteBlocks) in pendingTasks)
            {
                if (!shouldWriteBlocks)
                {
                    continue;
                }

                string remappedBlocksJson = RemapGuidsInJson(
                    string.IsNullOrWhiteSpace(dto.BlocksJson) ? "[]" : dto.BlocksJson,
                    taskIdMap);
                entity.Blocks = JsonSerializer.Deserialize<List<ActionBlock>>(remappedBlocksJson, ActionBlockJson.Default) ?? [];
            }
        }

        if (archive.ActionBlockProfiles.Count > 0)
        {
            Dictionary<string, WorkspaceActionBlockProfile> existingProfiles = (await dbContext.WorkspaceActionBlockProfiles
                .AsTracking()
                .Where(x => x.WorkspaceId == workspaceId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
                .ToDictionary(static p => NormalizeLower(p.Name), StringComparer.Ordinal);

            foreach (PortableActionBlockProfileDto dto in archive.ActionBlockProfiles)
            {
                if (!taskIdMap.TryGetValue(dto.OriginalAttachedTaskId, out Guid mappedTaskId))
                {
                    counts.Skipped("actionBlockProfiles");
                    continue;
                }

                ProfileTriggerDefinition trigger = JsonSerializer.Deserialize<ProfileTriggerDefinition>(
                    string.IsNullOrWhiteSpace(dto.TriggerJson) ? "{}" : dto.TriggerJson,
                    ActionBlockJson.Default) ?? new ProfileTriggerDefinition();
                ActionBlockConditionGroup? predicates = string.IsNullOrWhiteSpace(dto.PredicatesJson)
                    ? null
                    : JsonSerializer.Deserialize<ActionBlockConditionGroup>(dto.PredicatesJson, ActionBlockJson.Default);
                Dictionary<string, string> mappings = JsonSerializer.Deserialize<Dictionary<string, string>>(
                    string.IsNullOrWhiteSpace(dto.ParameterMappingsJson) ? "{}" : dto.ParameterMappingsJson,
                    ActionBlockJson.Default) ?? [];

                string key = NormalizeLower(dto.Name);
                if (existingProfiles.TryGetValue(key, out WorkspaceActionBlockProfile? existing))
                {
                    if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                    {
                        existing.IsEnabled = dto.IsEnabled;
                        existing.Trigger = trigger;
                        existing.Predicates = predicates;
                        existing.AttachedTaskId = mappedTaskId;
                        existing.ParameterMappings = mappings;
                        existing.UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc;
                        counts.Updated("actionBlockProfiles");
                    }
                    else
                    {
                        counts.Skipped("actionBlockProfiles");
                    }

                    continue;
                }

                WorkspaceActionBlockProfile created = new()
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    Name = dto.Name,
                    IsEnabled = dto.IsEnabled,
                    Trigger = trigger,
                    Predicates = predicates,
                    AttachedTaskId = mappedTaskId,
                    ParameterMappings = mappings,
                    UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc,
                };
                _ = dbContext.WorkspaceActionBlockProfiles.Add(created);
                existingProfiles[key] = created;
                counts.Imported("actionBlockProfiles");
            }
        }

        if (archive.Scripts.Count > 0)
        {
            Dictionary<string, WorkspaceScript> existingScripts = (await dbContext.WorkspaceScripts
                .AsTracking()
                .Where(x => x.WorkspaceId == workspaceId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
                .ToDictionary(static s => NormalizeLower(s.Path), StringComparer.Ordinal);

            foreach (PortableScriptDto dto in archive.Scripts)
            {
                string key = NormalizeLower(dto.Path);
                List<ScriptCommandRegistration> regCommands = JsonSerializer.Deserialize<List<ScriptCommandRegistration>>(
                    string.IsNullOrWhiteSpace(dto.RegisteredCommandsJson) ? "[]" : dto.RegisteredCommandsJson,
                    ActionBlockJson.Default) ?? [];

                if (existingScripts.TryGetValue(key, out WorkspaceScript? existing))
                {
                    if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                    {
                        existing.Code = dto.Code;
                        existing.IsEnabled = dto.IsEnabled;
                        existing.IsPermanentlyLoaded = dto.IsPermanentlyLoaded;
                        existing.RegisteredCommands = regCommands;
                        existing.UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc;
                        counts.Updated("scripts");
                    }
                    else
                    {
                        counts.Skipped("scripts");
                    }

                    continue;
                }

                WorkspaceScript created = new()
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    Path = dto.Path,
                    Code = dto.Code,
                    IsEnabled = dto.IsEnabled,
                    IsPermanentlyLoaded = dto.IsPermanentlyLoaded,
                    RegisteredCommands = regCommands,
                    UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc,
                };
                _ = dbContext.WorkspaceScripts.Add(created);
                existingScripts[key] = created;
                counts.Imported("scripts");
            }
        }

        return taskIdMap;
    }

    /// <summary>
    /// Imports unified overlays, announcement queue policy (runtime state reset), countdown timers + platform triggers, and physics cup states.
    /// </summary>
    private static async ValueTask<Dictionary<Guid, Guid>> ImportOverlaysAndRuntimeConfigAsync(
        StreamActionsDbContext dbContext,
        Guid workspaceId,
        WorkspacePortableArchive archive,
        Dictionary<Guid, Guid> mediaAssetIdMap,
        WorkspaceArchiveConflictMode conflictMode,
        ImportCountTracker counts,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        Dictionary<Guid, Guid> overlayIdMap = [];

        if (archive.Overlays.Count > 0)
        {
            Dictionary<string, WorkspaceOverlay> existingOverlays = (await dbContext.WorkspaceOverlays
                .AsTracking()
                .Where(x => x.WorkspaceId == workspaceId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
                .ToDictionary(static o => NormalizeLower(o.Slug), StringComparer.Ordinal);

            foreach (PortableOverlayDto dto in archive.Overlays)
            {
                string slug = NormalizeLower(dto.Slug);
                Guid? remappedEditorRef = dto.EditorReferenceAssetId.HasValue
                    && mediaAssetIdMap.TryGetValue(dto.EditorReferenceAssetId.Value, out Guid mappedEditorAsset)
                        ? mappedEditorAsset
                        : dto.EditorReferenceAssetId;
                string remappedDefinitionJson = RemapOverlayDefinitionJson(
                    dto.DefinitionJson,
                    archive.SourceWorkspaceId,
                    workspaceId,
                    mediaAssetIdMap);
                string? remappedCanvasCss = RemapMediaReferencesInText(
                    dto.CustomCss,
                    archive.SourceWorkspaceId,
                    workspaceId,
                    mediaAssetIdMap);
                int width = Math.Clamp(dto.Width, 1, WorkspaceOverlayService.MaxCanvasWidth);
                int height = Math.Clamp(dto.Height, 1, WorkspaceOverlayService.MaxCanvasHeight);
                string name = dto.Name.Length <= 128 ? dto.Name : dto.Name[..128];

                if (existingOverlays.TryGetValue(slug, out WorkspaceOverlay? existing))
                {
                    if (dto.OriginalOverlayId != Guid.Empty)
                    {
                        overlayIdMap[dto.OriginalOverlayId] = existing.Id;
                    }

                    if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                    {
                        existing.Name = name;
                        existing.Width = width;
                        existing.Height = height;
                        existing.ScalingMode = dto.ScalingMode;
                        existing.Revision++;
                        existing.DefinitionJson = remappedDefinitionJson;
                        existing.CustomCss = remappedCanvasCss;
                        existing.ExternalFontUrlsJson = dto.ExternalFontUrlsJson;
                        existing.EditorReferenceAssetId = remappedEditorRef;
                        existing.UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc;
                        counts.Updated("overlays");
                    }
                    else
                    {
                        counts.Skipped("overlays");
                    }

                    continue;
                }

                Guid newOverlayId = Guid.CreateVersion7();
                WorkspaceOverlay created = new()
                {
                    Id = newOverlayId,
                    WorkspaceId = workspaceId,
                    Name = name,
                    Slug = slug,
                    Width = width,
                    Height = height,
                    ScalingMode = dto.ScalingMode,
                    Revision = 1,
                    DefinitionJson = remappedDefinitionJson,
                    CustomCss = remappedCanvasCss,
                    ExternalFontUrlsJson = dto.ExternalFontUrlsJson,
                    EditorReferenceAssetId = remappedEditorRef,
                    CreatedAtUtc = dto.CreatedAtUtc == default ? now : dto.CreatedAtUtc,
                    UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc,
                };
                _ = dbContext.WorkspaceOverlays.Add(created);
                existingOverlays[slug] = created;
                if (dto.OriginalOverlayId != Guid.Empty)
                {
                    overlayIdMap[dto.OriginalOverlayId] = newOverlayId;
                }

                counts.Imported("overlays");
            }
        }

        if (archive.AnnouncementQueueStates.Count > 0)
        {
            Dictionary<string, WorkspaceAnnouncementQueueState> existingQueues = (await dbContext.WorkspaceAnnouncementQueueStates
                .AsTracking()
                .Where(x => x.WorkspaceId == workspaceId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
                .ToDictionary(static q => NormalizeLower(q.ChannelName), StringComparer.Ordinal);

            foreach (PortableAnnouncementQueueStateDto dto in archive.AnnouncementQueueStates)
            {
                string channel = NormalizeLower(dto.ChannelName);
                if (existingQueues.TryGetValue(channel, out WorkspaceAnnouncementQueueState? existing))
                {
                    if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                    {
                        existing.ActivePauseReasons = QueuePauseReason.None;
                        existing.ManualPausedUntilUtc = null;
                        existing.IsTtsMuted = dto.IsTtsMuted;
                        existing.AutoHoldWhenNoVisibleRenderer = dto.AutoHoldWhenNoVisibleRenderer;
                        existing.MidPlaybackHidePolicy = dto.MidPlaybackHidePolicy;
                        existing.InterAlertDelayMs = dto.InterAlertDelayMs;
                        existing.ChatSyncMode = dto.ChatSyncMode;
                        existing.MaxQueueDepth = dto.MaxQueueDepth;
                        existing.OverflowPolicy = dto.OverflowPolicy;
                        existing.ItemTtlSeconds = dto.ItemTtlSeconds;
                        existing.StreamOfflinePolicy = dto.StreamOfflinePolicy;
                        existing.ReviewDelayEnabled = dto.ReviewDelayEnabled;
                        existing.ReviewDelayCategoriesJson = dto.ReviewDelayCategoriesJson;
                        existing.DefaultReviewDelaySeconds = dto.DefaultReviewDelaySeconds;
                        existing.PerCategoryReviewDelayJson = dto.PerCategoryReviewDelayJson;
                        existing.ModerationHoldTtlSeconds = dto.ModerationHoldTtlSeconds;
                        existing.MaxModerationHoldDepth = dto.MaxModerationHoldDepth;
                        existing.IsStreamOnline = false;
                        existing.PostStreamGraceExpiresAtUtc = null;
                        existing.LastDispatchedAtUtc = null;
                        existing.UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc;
                        counts.Updated("announcementQueueStates");
                    }
                    else
                    {
                        counts.Skipped("announcementQueueStates");
                    }

                    continue;
                }

                WorkspaceAnnouncementQueueState created = new()
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    ChannelName = channel,
                    ActivePauseReasons = QueuePauseReason.None,
                    ManualPausedUntilUtc = null,
                    IsTtsMuted = dto.IsTtsMuted,
                    AutoHoldWhenNoVisibleRenderer = dto.AutoHoldWhenNoVisibleRenderer,
                    MidPlaybackHidePolicy = dto.MidPlaybackHidePolicy,
                    InterAlertDelayMs = dto.InterAlertDelayMs,
                    ChatSyncMode = dto.ChatSyncMode,
                    MaxQueueDepth = dto.MaxQueueDepth,
                    OverflowPolicy = dto.OverflowPolicy,
                    ItemTtlSeconds = dto.ItemTtlSeconds,
                    StreamOfflinePolicy = dto.StreamOfflinePolicy,
                    ReviewDelayEnabled = dto.ReviewDelayEnabled,
                    ReviewDelayCategoriesJson = dto.ReviewDelayCategoriesJson,
                    DefaultReviewDelaySeconds = dto.DefaultReviewDelaySeconds,
                    PerCategoryReviewDelayJson = dto.PerCategoryReviewDelayJson,
                    ModerationHoldTtlSeconds = dto.ModerationHoldTtlSeconds,
                    MaxModerationHoldDepth = dto.MaxModerationHoldDepth,
                    IsStreamOnline = false,
                    PostStreamGraceExpiresAtUtc = null,
                    LastDispatchedAtUtc = null,
                    UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc,
                };
                _ = dbContext.WorkspaceAnnouncementQueueStates.Add(created);
                existingQueues[channel] = created;
                counts.Imported("announcementQueueStates");
            }
        }

        Dictionary<Guid, Guid> countdownTimerIdMap = [];
        if (archive.CountdownTimers.Count > 0)
        {
            Dictionary<string, WorkspaceCountdownTimer> existingTimers = (await dbContext.WorkspaceCountdownTimers
                .AsTracking()
                .Where(x => x.WorkspaceId == workspaceId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
                .ToDictionary(static t => NormalizeLower(t.TimerSlug), StringComparer.Ordinal);

            foreach (PortableCountdownTimerDto dto in archive.CountdownTimers)
            {
                string slug = NormalizeLower(dto.TimerSlug);
                if (existingTimers.TryGetValue(slug, out WorkspaceCountdownTimer? existing))
                {
                    if (dto.OriginalTimerId != Guid.Empty)
                    {
                        countdownTimerIdMap[dto.OriginalTimerId] = existing.Id;
                    }

                    if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                    {
                        existing.Name = dto.Name;
                        existing.InitialDurationSeconds = dto.InitialDurationSeconds;
                        existing.MaxTotalDurationSeconds = dto.MaxTotalDurationSeconds;
                        existing.DisplayTemplate = dto.DisplayTemplate;
                        existing.ZeroMode = dto.ZeroMode;
                        existing.ZeroCustomText = dto.ZeroCustomText;
                        existing.AllowIncreaseWhilePaused = dto.AllowIncreaseWhilePaused;
                        existing.DefaultExternalAppIncreaseSeconds = dto.DefaultExternalAppIncreaseSeconds;
                        existing.RunStatus = CountdownTimerRunStatus.Stopped;
                        existing.SessionState = CountdownTimerSessionState.Idle;
                        existing.RemainingSecondsAtAnchor = dto.InitialDurationSeconds;
                        existing.CumulativeNetIncreaseSeconds = 0;
                        existing.StateAnchoredAtUtc = null;
                        existing.StreamSessionStartedAtUtc = null;
                        existing.OfflineGraceStartedAtUtc = null;
                        existing.UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc;
                        counts.Updated("countdownTimers");
                    }
                    else
                    {
                        counts.Skipped("countdownTimers");
                    }

                    continue;
                }

                Guid newTimerId = Guid.CreateVersion7();
                WorkspaceCountdownTimer created = new()
                {
                    Id = newTimerId,
                    WorkspaceId = workspaceId,
                    Name = dto.Name,
                    TimerSlug = slug,
                    InitialDurationSeconds = dto.InitialDurationSeconds,
                    MaxTotalDurationSeconds = dto.MaxTotalDurationSeconds,
                    DisplayTemplate = dto.DisplayTemplate,
                    ZeroMode = dto.ZeroMode,
                    ZeroCustomText = dto.ZeroCustomText,
                    AllowIncreaseWhilePaused = dto.AllowIncreaseWhilePaused,
                    DefaultExternalAppIncreaseSeconds = dto.DefaultExternalAppIncreaseSeconds,
                    RunStatus = CountdownTimerRunStatus.Stopped,
                    SessionState = CountdownTimerSessionState.Idle,
                    RemainingSecondsAtAnchor = dto.InitialDurationSeconds,
                    CreatedAtUtc = dto.CreatedAtUtc == default ? now : dto.CreatedAtUtc,
                    UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc,
                };
                _ = dbContext.WorkspaceCountdownTimers.Add(created);
                existingTimers[slug] = created;
                if (dto.OriginalTimerId != Guid.Empty)
                {
                    countdownTimerIdMap[dto.OriginalTimerId] = newTimerId;
                }

                counts.Imported("countdownTimers");
            }
        }

        if (archive.CountdownTimerPlatformTriggers.Count > 0 && countdownTimerIdMap.Count > 0)
        {
            List<Guid> mappedTimerIds = [.. countdownTimerIdMap.Values.Distinct()];
            Dictionary<(Guid, string), WorkspaceCountdownTimerPlatformTrigger> existingTriggers = (await dbContext.WorkspaceCountdownTimerPlatformTriggers
                .AsTracking()
                .Where(x => mappedTimerIds.Contains(x.TimerId))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
                .ToDictionary(static t => (t.TimerId, NormalizeLower(t.PlatformId)));

            foreach (PortableCountdownTimerPlatformTriggerDto dto in archive.CountdownTimerPlatformTriggers)
            {
                if (!countdownTimerIdMap.TryGetValue(dto.OriginalTimerId, out Guid targetTimerId))
                {
                    continue;
                }

                string platformId = NormalizeLower(dto.PlatformId);
                (Guid, string) key = (targetTimerId, platformId);
                if (existingTriggers.TryGetValue(key, out WorkspaceCountdownTimerPlatformTrigger? existing))
                {
                    if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                    {
                        existing.IsEnabled = dto.IsEnabled;
                        existing.ConfigJson = dto.ConfigJson;
                        existing.UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc;
                        counts.Updated("countdownTimerPlatformTriggers");
                    }
                    else
                    {
                        counts.Skipped("countdownTimerPlatformTriggers");
                    }

                    continue;
                }

                WorkspaceCountdownTimerPlatformTrigger created = new()
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    TimerId = targetTimerId,
                    PlatformId = platformId,
                    IsEnabled = dto.IsEnabled,
                    ConfigJson = dto.ConfigJson,
                    UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc,
                };
                _ = dbContext.WorkspaceCountdownTimerPlatformTriggers.Add(created);
                existingTriggers[key] = created;
                counts.Imported("countdownTimerPlatformTriggers");
            }
        }

        if (archive.OverlayCupStates.Count > 0)
        {
            Dictionary<string, WorkspaceOverlayCupState> existingCups = (await dbContext.WorkspaceOverlayCupStates
                .AsTracking()
                .Where(x => x.WorkspaceId == workspaceId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
                .ToDictionary(static c => NormalizeLower(c.CupSlug), StringComparer.Ordinal);

            foreach (PortableOverlayCupStateDto dto in archive.OverlayCupStates)
            {
                string slug = NormalizeLower(dto.CupSlug);
                Guid? mappedOverlayId = dto.OriginalOverlayId.HasValue
                    && overlayIdMap.TryGetValue(dto.OriginalOverlayId.Value, out Guid oId)
                        ? oId
                        : null;
                Guid? mappedBgId = dto.BackgroundAssetId.HasValue
                    && mediaAssetIdMap.TryGetValue(dto.BackgroundAssetId.Value, out Guid bgId)
                        ? bgId
                        : null;
                Guid? mappedFgId = dto.ForegroundAssetId.HasValue
                    && mediaAssetIdMap.TryGetValue(dto.ForegroundAssetId.Value, out Guid fgId)
                        ? fgId
                        : null;

                if (existingCups.TryGetValue(slug, out WorkspaceOverlayCupState? existing))
                {
                    if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                    {
                        existing.OverlayId = mappedOverlayId;
                        existing.ComponentId = dto.ComponentId;
                        existing.MaxActiveBodies = dto.MaxActiveBodies;
                        existing.MaxTokensPerDrop = dto.MaxTokensPerDrop;
                        existing.OverflowBehavior = dto.OverflowBehavior;
                        existing.ContainerPreset = dto.ContainerPreset;
                        existing.BackgroundAssetId = mappedBgId;
                        existing.ForegroundAssetId = mappedFgId;
                        existing.TokensJson = dto.TokensJson;
                        existing.UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc;
                        counts.Updated("overlayCupStates");
                    }
                    else
                    {
                        counts.Skipped("overlayCupStates");
                    }

                    continue;
                }

                WorkspaceOverlayCupState created = new()
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    CupSlug = slug,
                    OverlayId = mappedOverlayId,
                    ComponentId = dto.ComponentId,
                    MaxActiveBodies = dto.MaxActiveBodies,
                    MaxTokensPerDrop = dto.MaxTokensPerDrop,
                    OverflowBehavior = dto.OverflowBehavior,
                    ContainerPreset = dto.ContainerPreset,
                    BackgroundAssetId = mappedBgId,
                    ForegroundAssetId = mappedFgId,
                    TokensJson = dto.TokensJson,
                    UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc,
                };
                _ = dbContext.WorkspaceOverlayCupStates.Add(created);
                existingCups[slug] = created;
                counts.Imported("overlayCupStates");
            }
        }

        return overlayIdMap;
    }
}
