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
using StreamActions.Core.Commands;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Overlays;
using StreamActions.Core.Permissions;
using StreamActions.Core.Workspaces;
using System.Diagnostics.CodeAnalysis;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace StreamActions.Database.Services;

/// <summary>
/// Exports and imports portable <c>.sabackup</c> workspace archives as GZipped JSON without leaking secret values or OAuth tokens.
/// </summary>
public sealed class WorkspacePortableArchiveService : IWorkspacePortableArchiveService
{
    /// <summary>
    /// Compact JSON serializer options used for <c>.sabackup</c> archive payloads.
    /// </summary>
    private static readonly JsonSerializerOptions _serializerOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
    };

    /// <summary>
    /// The database context factory.
    /// </summary>
    private readonly IDbContextFactory<StreamActionsDbContext> _contextFactory;

    /// <summary>
    /// The time provider used to stamp exported archive metadata.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Optional content-addressed media blob store for opt-in media archive bundling.
    /// </summary>
    private readonly IMediaBlobStore? _mediaBlobStore;

    /// <summary>
    /// Optional permission store used to check workspace media quotas on import.
    /// </summary>
    private readonly IPermissionStore? _permissionStore;

    /// <summary>
    /// Optional instance settings service used to check global media quotas on import.
    /// </summary>
    private readonly IInstanceSettingsService? _instanceSettingsService;

    /// <summary>
    /// Initializes a new instance of the <see cref="WorkspacePortableArchiveService"/> class.
    /// </summary>
    /// <param name="contextFactory">The database context factory.</param>
    /// <param name="timeProvider">The time provider.</param>
    /// <param name="mediaBlobStore">Optional content-addressed media blob store for opt-in media bundling.</param>
    /// <param name="permissionStore">Optional permission store for quota validation during media import.</param>
    /// <param name="instanceSettingsService">Optional instance settings service for global quota validation during media import.</param>
    public WorkspacePortableArchiveService(
        IDbContextFactory<StreamActionsDbContext> contextFactory,
        TimeProvider timeProvider,
        IMediaBlobStore? mediaBlobStore = null,
        IPermissionStore? permissionStore = null,
        IInstanceSettingsService? instanceSettingsService = null)
    {
        ArgumentNullException.ThrowIfNull(contextFactory);
        ArgumentNullException.ThrowIfNull(timeProvider);

        this._contextFactory = contextFactory;
        this._timeProvider = timeProvider;
        this._mediaBlobStore = mediaBlobStore;
        this._permissionStore = permissionStore;
        this._instanceSettingsService = instanceSettingsService;
    }

    /// <inheritdoc/>
    public ValueTask<WorkspacePortableArchive> ExportAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
        => this.ExportAsync(workspaceId, includeMediaAssets: false, cancellationToken);

    /// <inheritdoc/>
    public async ValueTask<WorkspacePortableArchive> ExportAsync(
        Guid workspaceId,
        bool includeMediaAssets,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext dbContext = await this._contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            Workspace workspace = await dbContext.Workspaces
                .FirstOrDefaultAsync(x => x.Id == workspaceId, cancellationToken)
                .ConfigureAwait(false)
                ?? throw new KeyNotFoundException($"Workspace '{workspaceId}' was not found.");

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

            List<WorkspaceCounter> counters = await dbContext.WorkspaceCounters
                .Where(x => x.WorkspaceId == workspaceId)
                .OrderBy(static x => x.CounterName)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            List<WorkspaceViewerProfile> viewerProfiles = await dbContext.WorkspaceViewerProfiles
                .Include(static x => x.Identities)
                .Where(x => x.WorkspaceId == workspaceId)
                .OrderBy(static x => x.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            List<WorkspaceViewerIdentity> viewerIdentities = await dbContext.WorkspaceViewerIdentities
                .Where(x => x.WorkspaceId == workspaceId)
                .OrderBy(static x => x.PlatformId)
                .ThenBy(static x => x.PlatformUserId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            List<WorkspaceKeyValueEntry> kvEntries = await dbContext.WorkspaceKeyValueEntries
                .Where(x => x.WorkspaceId == workspaceId)
                .OrderBy(static x => x.TableName)
                .ThenBy(static x => x.Section)
                .ThenBy(static x => x.Variable)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            List<WorkspaceSecret> secrets = await dbContext.WorkspaceSecrets
                .Where(x => x.WorkspaceId == workspaceId)
                .OrderBy(static x => x.SecretName)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            List<WorkspaceMediaAsset> mediaAssets = await dbContext.WorkspaceMediaAssets
                .Where(x => x.WorkspaceId == workspaceId)
                .OrderBy(static x => x.VfsPath)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            List<WorkspaceOverlay> overlays = await dbContext.WorkspaceOverlays
                .Where(x => x.WorkspaceId == workspaceId)
                .OrderBy(static x => x.Slug)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            Dictionary<string, string>? mediaBlobs = null;
            if (includeMediaAssets && this._mediaBlobStore is not null && mediaAssets.Count > 0)
            {
                mediaBlobs = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (string sha256 in mediaAssets.Select(static a => a.Sha256).Distinct(StringComparer.Ordinal))
                {
                    Stream? blobStream = await this._mediaBlobStore.OpenReadAsync(workspaceId, sha256, cancellationToken).ConfigureAwait(false);
                    if (blobStream is null)
                    {
                        continue;
                    }

                    await using (blobStream.ConfigureAwait(false))
                    {
                        using MemoryStream memory = new();
                        await blobStream.CopyToAsync(memory, cancellationToken).ConfigureAwait(false);
                        mediaBlobs[sha256] = Convert.ToBase64String(memory.GetBuffer(), 0, (int)memory.Length);
                    }
                }
            }

            return new WorkspacePortableArchive
            {
                FormatVersion = 1,
                ExportedAtUtc = this._timeProvider.GetUtcNow(),
                SourceWorkspaceId = workspace.Id,
                WorkspaceName = workspace.Name,
                PrimaryPlatformId = workspace.PrimaryPlatformId,
                Commands = [.. commands.Select(static c => new PortableCommandDto
                {
                    Trigger = c.Trigger,
                    AliasesJson = c.AliasesJson,
                    GlobalCooldownSeconds = c.GlobalCooldownSeconds,
                    UserCooldownSeconds = c.UserCooldownSeconds,
                    CostPoints = c.CostPoints,
                    RewardPoints = c.RewardPoints,
                    BoundCounterName = c.BoundCounterName,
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
                PermissionGroups = [.. groups.Select(static g => new PortablePermissionGroupDto
                {
                    OriginalGroupId = g.Id,
                    Name = g.Name,
                    MappedPlatformDesignation = g.MappedPlatformDesignation,
                    MappedOidcGroupClaim = g.MappedOidcGroupClaim,
                })],
                PermissionGrants = [.. grants.Select(static g => new PortablePermissionGrantDto
                {
                    OriginalGroupId = g.GroupId,
                    PermissionKey = g.PermissionKey,
                    State = g.State,
                })],
                Counters = [.. counters.Select(static c => new PortableCounterDto
                {
                    CounterName = c.CounterName,
                    ScopeMode = c.ScopeMode,
                    GameCategory = c.GameCategory,
                    CurrentValue = c.CurrentValue,
                    UpdatedAtUtc = c.UpdatedAtUtc,
                })],
                ViewerProfiles =
                [
                    .. viewerProfiles.Select(static v =>
                    {
                        WorkspaceViewerIdentity? primary = v.Identities.FirstOrDefault(static i => i.IsPrimary)
                            ?? v.Identities.OrderBy(static i => i.LinkedAtUtc).FirstOrDefault();

                        return new PortableViewerProfileDto
                        {
                            OriginalProfileId = v.Id,
                            PlatformId = primary?.PlatformId ?? string.Empty,
                            PlatformUserId = primary?.PlatformUserId ?? string.Empty,
                            LastKnownLogin = v.LastKnownLogin,
                            LastKnownDisplayName = v.LastKnownDisplayName,
                            Points = v.Points,
                            WatchTimeSeconds = v.WatchTimeSeconds,
                            ChatXp = v.ChatXp,
                            HasEverFollowed = v.HasEverFollowed,
                            FirstFollowedAtUtc = v.FirstFollowedAtUtc,
                            LastActivityAtUtc = v.LastActivityAtUtc,
                            LastIdentityUnlinkedAtUtc = v.LastIdentityUnlinkedAtUtc,
                            UpdatedAtUtc = v.UpdatedAtUtc,
                        };
                    }),
                ],
                ViewerIdentities =
                [
                    .. viewerIdentities.Select(static i => new PortableViewerIdentityDto
                    {
                        OriginalProfileId = i.ViewerProfileId,
                        PlatformId = i.PlatformId,
                        PlatformUserId = i.PlatformUserId,
                        NormalizedLogin = i.NormalizedLogin,
                        DisplayName = i.DisplayName,
                        IsPrimary = i.IsPrimary,
                        LinkedAtUtc = i.LinkedAtUtc,
                        LastUnlinkedAtUtc = i.LastUnlinkedAtUtc,
                    }),
                ],
                KeyValueEntries = [.. kvEntries.Select(static k => new PortableKeyValueEntryDto
                {
                    TableName = k.TableName,
                    Section = k.Section,
                    Variable = k.Variable,
                    Value = k.Value,
                })],
                SecretMetadata = [.. secrets.Select(static s => new PortableSecretMetadataDto
                {
                    SecretName = s.SecretName,
                    AllowedHostPatternsJson = s.AllowedHostPatternsJson,
                    ExpiresAtUtc = s.ExpiresAtUtc,
                })],
                MediaAssets = [.. mediaAssets.Select(static m => new PortableMediaAssetDto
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
                })],
                MediaBlobs = mediaBlobs,
                Overlays = [.. overlays.Select(static o => new PortableOverlayDto
                {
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
                })],
            };
        }
    }

    /// <inheritdoc/>
    public async ValueTask ImportAsync(
        Guid workspaceId,
        WorkspacePortableArchive archive,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(archive);

        StreamActionsDbContext dbContext = await this._contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            bool workspaceExists = await dbContext.Workspaces
                .AnyAsync(x => x.Id == workspaceId, cancellationToken)
                .ConfigureAwait(false);

            if (!workspaceExists)
            {
                throw new KeyNotFoundException($"Target workspace '{workspaceId}' was not found.");
            }

            Dictionary<Guid, Guid> groupIdMap = [];
            foreach (PortablePermissionGroupDto groupDto in archive.PermissionGroups)
            {
                Guid newGroupId = Guid.CreateVersion7();
                groupIdMap[groupDto.OriginalGroupId] = newGroupId;

                _ = dbContext.PermissionGroups.Add(new PermissionGroup
                {
                    Id = newGroupId,
                    WorkspaceId = workspaceId,
                    Name = groupDto.Name,
                    MappedPlatformDesignation = groupDto.MappedPlatformDesignation,
                    MappedOidcGroupClaim = groupDto.MappedOidcGroupClaim,
                });
            }

            foreach (PortablePermissionGrantDto grantDto in archive.PermissionGrants)
            {
                if (groupIdMap.TryGetValue(grantDto.OriginalGroupId, out Guid mappedGroupId))
                {
                    _ = dbContext.PermissionGrants.Add(new PermissionGrant
                    {
                        Id = Guid.CreateVersion7(),
                        GroupId = mappedGroupId,
                        PermissionKey = grantDto.PermissionKey,
                        State = grantDto.State,
                    });
                }
            }

            foreach (PortableCommandDto commandDto in archive.Commands)
            {
                _ = dbContext.CustomCommands.Add(new CustomCommand
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    Trigger = commandDto.Trigger.ToLowerInvariant(),
                    AliasesJson = commandDto.AliasesJson,
                    GlobalCooldownSeconds = commandDto.GlobalCooldownSeconds,
                    UserCooldownSeconds = commandDto.UserCooldownSeconds,
                    CostPoints = commandDto.CostPoints,
                    RewardPoints = commandDto.RewardPoints,
                    BoundCounterName = commandDto.BoundCounterName?.ToLowerInvariant(),
                    CounterUsageBehavior = commandDto.CounterUsageBehavior,
                    DeliveryMode = commandDto.DeliveryMode,
                    StreamStatusRequirement = commandDto.StreamStatusRequirement,
                    IsHiddenFromPublicPortal = commandDto.IsHiddenFromPublicPortal,
                    ExposeAsDiscordSlashCommand = commandDto.ExposeAsDiscordSlashCommand,
                    RoutineJson = commandDto.RoutineJson,
                    IsEnabled = commandDto.IsEnabled,
                    Metadata = commandDto.Metadata,
                });
            }

            foreach (PortableTimerDto timerDto in archive.Timers)
            {
                string normalizedTrigger = BuiltInCommandRegistry.NormalizeTrigger(timerDto.CommandTrigger);
                _ = dbContext.WorkspaceTimers.Add(new WorkspaceTimer
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    PoolName = timerDto.PoolName,
                    SelectionMode = timerDto.SelectionMode,
                    IntervalSeconds = timerDto.IntervalSeconds,
                    MinChatLinesThreshold = timerDto.MinChatLinesThreshold,
                    StreamStatusRequirement = timerDto.StreamStatusRequirement,
                    GameRestriction = timerDto.GameRestriction,
                    RoutineJson = timerDto.RoutineJson,
                    IsEnabled = timerDto.IsEnabled,
                    CommandTrigger = string.IsNullOrEmpty(normalizedTrigger)
                        ? null
                        : (normalizedTrigger.Length > 64 ? normalizedTrigger[..64] : normalizedTrigger),
                    IsCommandEnabled = timerDto.IsCommandEnabled,
                    MarkSentOnCommandTrigger = timerDto.MarkSentOnCommandTrigger,
                    CommandDefaultAllowedDesignations = timerDto.CommandDefaultAllowedDesignations,
                    CommandGlobalCooldownSeconds = Math.Max(0, timerDto.CommandGlobalCooldownSeconds),
                    CommandUserCooldownSeconds = Math.Max(0, timerDto.CommandUserCooldownSeconds),
                    ShowCommandInPublicPortal = timerDto.ShowCommandInPublicPortal,
                });
            }

            foreach (PortableCounterDto counterDto in archive.Counters)
            {
                _ = dbContext.WorkspaceCounters.Add(new WorkspaceCounter
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    CounterName = counterDto.CounterName.ToLowerInvariant(),
                    ScopeMode = counterDto.ScopeMode,
                    GameCategory = counterDto.GameCategory,
                    CurrentValue = counterDto.CurrentValue,
                    UpdatedAtUtc = counterDto.UpdatedAtUtc,
                });
            }

            Dictionary<Guid, Guid> profileIdMap = [];
            bool hasExplicitIdentities = archive.ViewerIdentities is { Count: > 0 };

            foreach (PortableViewerProfileDto profileDto in archive.ViewerProfiles)
            {
                Guid newProfileId = Guid.CreateVersion7();
                if (profileDto.OriginalProfileId != Guid.Empty)
                {
                    profileIdMap[profileDto.OriginalProfileId] = newProfileId;
                }

                _ = dbContext.WorkspaceViewerProfiles.Add(new WorkspaceViewerProfile
                {
                    Id = newProfileId,
                    WorkspaceId = workspaceId,
                    LastKnownLogin = profileDto.LastKnownLogin ?? string.Empty,
                    LastKnownDisplayName = profileDto.LastKnownDisplayName ?? string.Empty,
                    Points = profileDto.Points,
                    WatchTimeSeconds = profileDto.WatchTimeSeconds,
                    ChatXp = profileDto.ChatXp,
                    HasEverFollowed = profileDto.HasEverFollowed,
                    FirstFollowedAtUtc = profileDto.FirstFollowedAtUtc,
                    LastActivityAtUtc = profileDto.LastActivityAtUtc,
                    LastIdentityUnlinkedAtUtc = profileDto.LastIdentityUnlinkedAtUtc,
                    UpdatedAtUtc = profileDto.UpdatedAtUtc,
                });

                if (!hasExplicitIdentities
                    && !string.IsNullOrWhiteSpace(profileDto.PlatformId)
                    && !string.IsNullOrWhiteSpace(profileDto.PlatformUserId))
                {
                    _ = dbContext.WorkspaceViewerIdentities.Add(new WorkspaceViewerIdentity
                    {
                        Id = Guid.CreateVersion7(),
                        WorkspaceId = workspaceId,
                        ViewerProfileId = newProfileId,
                        PlatformId = NormalizeLower(profileDto.PlatformId),
                        PlatformUserId = NormalizeLower(profileDto.PlatformUserId),
                        NormalizedLogin = NormalizeLower(profileDto.LastKnownLogin),
                        DisplayName = (profileDto.LastKnownDisplayName ?? string.Empty).Trim(),
                        IsPrimary = true,
                        LinkedAtUtc = profileDto.UpdatedAtUtc,
                    });
                }
            }

            if (hasExplicitIdentities)
            {
                foreach (PortableViewerIdentityDto identityDto in archive.ViewerIdentities)
                {
                    if (!profileIdMap.TryGetValue(identityDto.OriginalProfileId, out Guid mappedProfileId))
                    {
                        continue;
                    }

                    _ = dbContext.WorkspaceViewerIdentities.Add(new WorkspaceViewerIdentity
                    {
                        Id = Guid.CreateVersion7(),
                        WorkspaceId = workspaceId,
                        ViewerProfileId = mappedProfileId,
                        PlatformId = NormalizeLower(identityDto.PlatformId),
                        PlatformUserId = NormalizeLower(identityDto.PlatformUserId),
                        NormalizedLogin = NormalizeLower(identityDto.NormalizedLogin),
                        DisplayName = (identityDto.DisplayName ?? string.Empty).Trim(),
                        IsPrimary = identityDto.IsPrimary,
                        LinkedAtUtc = identityDto.LinkedAtUtc,
                        LastUnlinkedAtUtc = identityDto.LastUnlinkedAtUtc,
                    });
                }
            }

            foreach (PortableKeyValueEntryDto kvDto in archive.KeyValueEntries)
            {
                _ = dbContext.WorkspaceKeyValueEntries.Add(new WorkspaceKeyValueEntry
                {
                    WorkspaceId = workspaceId,
                    TableName = kvDto.TableName.ToLowerInvariant(),
                    Section = kvDto.Section.ToLowerInvariant(),
                    Variable = kvDto.Variable.ToLowerInvariant(),
                    Value = kvDto.Value,
                });
            }

            Dictionary<Guid, Guid> mediaAssetIdMap = archive.MediaAssets is { Count: > 0 }
                ? await this.ImportMediaAssetsAsync(dbContext, workspaceId, archive, cancellationToken).ConfigureAwait(false)
                : [];

            if (archive.Overlays is { Count: > 0 })
            {
                this.ImportOverlays(dbContext, workspaceId, archive, mediaAssetIdMap);
            }

            _ = await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public ValueTask ExportGzipAsync(
        Guid workspaceId,
        Stream destination,
        CancellationToken cancellationToken = default)
        => this.ExportGzipAsync(workspaceId, destination, includeMediaAssets: false, cancellationToken);

    /// <inheritdoc/>
    public async ValueTask ExportGzipAsync(
        Guid workspaceId,
        Stream destination,
        bool includeMediaAssets,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(destination);

        WorkspacePortableArchive archive = await this.ExportAsync(workspaceId, includeMediaAssets, cancellationToken).ConfigureAwait(false);
        GZipStream gzipStream = new(destination, CompressionLevel.Optimal, leaveOpen: true);
        await using (gzipStream.ConfigureAwait(false))
        {
            await JsonSerializer.SerializeAsync(gzipStream, archive, _serializerOptions, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask ImportGzipAsync(
        Guid workspaceId,
        Stream source,
        CancellationToken cancellationToken = default)
        => _ = await this.ImportGzipWithSummaryAsync(workspaceId, source, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc/>
    public async ValueTask<WorkspacePortableArchive> ImportGzipWithSummaryAsync(
        Guid workspaceId,
        Stream source,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);

        GZipStream gzipStream = new(source, CompressionMode.Decompress, leaveOpen: true);
        await using (gzipStream.ConfigureAwait(false))
        {
            WorkspacePortableArchive archive = await JsonSerializer.DeserializeAsync<WorkspacePortableArchive>(gzipStream, _serializerOptions, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidDataException("The .sabackup archive payload could not be deserialized.");

            await this.ImportAsync(workspaceId, archive, cancellationToken).ConfigureAwait(false);
            return archive;
        }
    }

    /// <summary>
    /// Imports portable media asset metadata and optional content-addressed blobs with SHA-256 verification and quota enforcement.
    /// </summary>
    /// <param name="dbContext">The active database context.</param>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="archive">The source portable archive.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A mapping from source archive media asset identifiers to persisted target asset identifiers.</returns>
    private async ValueTask<Dictionary<Guid, Guid>> ImportMediaAssetsAsync(
        StreamActionsDbContext dbContext,
        Guid workspaceId,
        WorkspacePortableArchive archive,
        CancellationToken cancellationToken)
    {
        WorkspaceResourceQuotas quotas = WorkspaceResourceQuotas.DefaultBaseline;
        if (this._permissionStore is not null)
        {
            IReadOnlyList<PermissionGroup> globalGroups = await this._permissionStore
                .GetGlobalGroupsForWorkspaceAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);
            quotas = WorkspaceResourceQuotas.ResolveEffective(globalGroups.Select(static g => new WorkspaceResourceQuotas(
                g.MaxClearScriptTotalRamBytes,
                g.MaxActionBlocksPerFlow,
                g.MaxActionBlockFlowRuntimeSeconds,
                g.MaxClearScriptBurstRamBytes,
                g.MaxMediaFileSizeBytes,
                g.MaxWorkspaceMediaStorageBytes,
                g.MaxOverlaysPerWorkspace,
                g.MaxComponentsPerOverlay,
                g.MaxQueuedAnnouncementsPerWorkspace)));
        }

        long globalQuotaBytes = InstanceSettings.DefaultMaxGlobalMediaStorageBytes;
        if (this._instanceSettingsService is not null)
        {
            InstanceSettings settings = await this._instanceSettingsService.GetAsync(cancellationToken).ConfigureAwait(false);
            if (settings.MaxGlobalMediaStorageBytes is > 0)
            {
                globalQuotaBytes = settings.MaxGlobalMediaStorageBytes.Value;
            }
        }

        List<WorkspaceMediaAsset> allExistingAssets = await dbContext.WorkspaceMediaAssets
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        Dictionary<string, Guid> existingWorkspaceAssetsByPath = allExistingAssets
            .Where(x => x.WorkspaceId == workspaceId)
            .ToDictionary(static x => x.VfsPath, static x => x.Id, StringComparer.Ordinal);
        HashSet<string> existingWorkspaceShas = new(
            allExistingAssets.Where(x => x.WorkspaceId == workspaceId).Select(static x => x.Sha256),
            StringComparer.Ordinal);

        long workspaceUsedBytes = allExistingAssets
            .Where(x => x.WorkspaceId == workspaceId)
            .DistinctBy(static x => x.Sha256, StringComparer.Ordinal)
            .Sum(static x => x.SizeBytes);

        long globalUsedBytes = allExistingAssets
            .DistinctBy(static x => (x.WorkspaceId, x.Sha256))
            .Sum(static x => x.SizeBytes);

        Dictionary<Guid, Guid> mediaAssetIdMap = [];

        foreach (PortableMediaAssetDto dto in archive.MediaAssets)
        {
            MediaVfsPathValidationResult pathResult = MediaVfsPathNormalizer.ValidateAndNormalize(dto.VfsPath);
            if (!pathResult.IsValid)
            {
                throw new InvalidDataException($"Archive contains an invalid media VFS path '{dto.VfsPath}': {pathResult.ErrorReason}");
            }

            if (existingWorkspaceAssetsByPath.TryGetValue(pathResult.NormalizedPath, out Guid existingAssetId))
            {
                if (dto.OriginalAssetId != Guid.Empty)
                {
                    mediaAssetIdMap[dto.OriginalAssetId] = existingAssetId;
                }

                continue;
            }

            string normalizedSha = NormalizeLower(dto.Sha256);
            byte[]? blobBytes = null;
            if (archive.MediaBlobs is not null && archive.MediaBlobs.TryGetValue(normalizedSha, out string? base64Payload))
            {
                blobBytes = Convert.FromBase64String(base64Payload);
                string computedSha = Convert.ToHexStringLower(SHA256.HashData(blobBytes));
                if (!string.Equals(computedSha, normalizedSha, StringComparison.Ordinal))
                {
                    throw new InvalidDataException(
                        $"Media blob SHA-256 verification failed for '{pathResult.NormalizedPath}'. Expected '{normalizedSha}' but computed '{computedSha}'.");
                }

                MediaSniffResult sniff = MediaFormatSniffer.Sniff(blobBytes, dto.MimeType);
                if (!sniff.IsValid || string.IsNullOrEmpty(sniff.MimeType))
                {
                    throw new InvalidDataException($"Media blob '{pathResult.NormalizedPath}' failed format validation: {sniff.FailureReason}");
                }

                if (blobBytes.LongLength > quotas.EffectiveMaxMediaFileSizeBytes)
                {
                    throw new InvalidOperationException(
                        $"Imported media asset '{pathResult.NormalizedPath}' ({blobBytes.LongLength} bytes) exceeds MaxMediaFileSizeBytes ({quotas.EffectiveMaxMediaFileSizeBytes}).");
                }

                bool isNewWorkspaceBlob = existingWorkspaceShas.Add(normalizedSha);
                long deltaBytes = isNewWorkspaceBlob ? blobBytes.LongLength : 0L;
                if (workspaceUsedBytes + deltaBytes > quotas.EffectiveMaxWorkspaceMediaStorageBytes)
                {
                    throw new InvalidOperationException(
                        $"Importing media asset '{pathResult.NormalizedPath}' would exceed MaxWorkspaceMediaStorageBytes ({quotas.EffectiveMaxWorkspaceMediaStorageBytes}).");
                }

                if (globalUsedBytes + deltaBytes > globalQuotaBytes)
                {
                    throw new InvalidOperationException(
                        $"Importing media asset '{pathResult.NormalizedPath}' would exceed MaxGlobalMediaStorageBytes ({globalQuotaBytes}).");
                }

                if (this._mediaBlobStore is not null)
                {
                    using MemoryStream ms = new(blobBytes, writable: false);
                    await this._mediaBlobStore.WriteIfMissingAsync(workspaceId, normalizedSha, ms, cancellationToken).ConfigureAwait(false);
                }

                workspaceUsedBytes += deltaBytes;
                globalUsedBytes += deltaBytes;
            }

            long persistedSizeBytes = blobBytes?.LongLength ?? dto.SizeBytes;
            string persistedMimeType = string.IsNullOrWhiteSpace(dto.MimeType) ? "application/octet-stream" : dto.MimeType.Trim();
            string persistedDisplayName = string.IsNullOrWhiteSpace(dto.DisplayName)
                ? Path.GetFileName(pathResult.NormalizedPath)
                : dto.DisplayName.Trim();

            Guid newAssetId = Guid.CreateVersion7();
            existingWorkspaceAssetsByPath[pathResult.NormalizedPath] = newAssetId;
            if (dto.OriginalAssetId != Guid.Empty)
            {
                mediaAssetIdMap[dto.OriginalAssetId] = newAssetId;
            }

            _ = dbContext.WorkspaceMediaAssets.Add(new WorkspaceMediaAsset
            {
                Id = newAssetId,
                WorkspaceId = workspaceId,
                VfsPath = pathResult.NormalizedPath,
                DisplayName = persistedDisplayName,
                MimeType = persistedMimeType,
                SizeBytes = persistedSizeBytes,
                Sha256 = normalizedSha,
                Width = dto.Width,
                Height = dto.Height,
                DurationMs = dto.DurationMs,
                CreatedAtUtc = dto.CreatedAtUtc == default ? this._timeProvider.GetUtcNow() : dto.CreatedAtUtc,
            });
        }

        return mediaAssetIdMap;
    }

    /// <summary>
    /// Imports portable <see cref="WorkspaceOverlay"/> records into <paramref name="workspaceId"/>, remapping imported Media VFS asset GUIDs.
    /// </summary>
    /// <param name="dbContext">The active database context.</param>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="archive">The source portable archive.</param>
    /// <param name="mediaAssetIdMap">Mapping from exported media asset GUIDs to newly imported target GUIDs.</param>
    private void ImportOverlays(
        StreamActionsDbContext dbContext,
        Guid workspaceId,
        WorkspacePortableArchive archive,
        Dictionary<Guid, Guid> mediaAssetIdMap)
    {
        DateTimeOffset now = this._timeProvider.GetUtcNow();

        foreach (PortableOverlayDto dto in archive.Overlays)
        {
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

            _ = dbContext.WorkspaceOverlays.Add(new WorkspaceOverlay
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                Name = dto.Name.Length <= 128 ? dto.Name : dto.Name[..128],
                Slug = NormalizeLower(dto.Slug),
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
            });
        }
    }

    /// <summary>
    /// Remaps Media VFS asset GUIDs across component configs, variations, and scoped CSS inside an overlay definition document.
    /// </summary>
    /// <param name="definitionJson">The source serialized <see cref="OverlayDefinitionDocument"/>.</param>
    /// <param name="sourceWorkspaceId">The exported source workspace identifier.</param>
    /// <param name="targetWorkspaceId">The target workspace identifier.</param>
    /// <param name="mediaAssetIdMap">Mapping from old asset GUIDs to new asset GUIDs.</param>
    /// <returns>The remapped definition JSON string.</returns>
    private static string RemapOverlayDefinitionJson(
        string? definitionJson,
        Guid sourceWorkspaceId,
        Guid targetWorkspaceId,
        Dictionary<Guid, Guid> mediaAssetIdMap)
    {
        if (string.IsNullOrWhiteSpace(definitionJson))
        {
            return "{}";
        }

        if (mediaAssetIdMap.Count == 0 && (sourceWorkspaceId == Guid.Empty || sourceWorkspaceId == targetWorkspaceId))
        {
            return definitionJson;
        }

        OverlayDefinitionDocument doc;
        try
        {
            doc = OverlayJson.DeserializeDefinition(definitionJson);
        }
        catch (JsonException)
        {
            return definitionJson;
        }

        List<OverlayComponentDefinition> remappedComponents = new(doc.Components.Count);
        foreach (OverlayComponentDefinition comp in doc.Components)
        {
            List<OverlayVariationRule> remappedVariations = new(comp.Variations.Count);
            foreach (OverlayVariationRule variation in comp.Variations)
            {
                Guid? mediaId = variation.MediaAssetId.HasValue
                    && mediaAssetIdMap.TryGetValue(variation.MediaAssetId.Value, out Guid mappedMedia)
                        ? mappedMedia
                        : variation.MediaAssetId;

                Guid? audioId = variation.AudioAssetId.HasValue
                    && mediaAssetIdMap.TryGetValue(variation.AudioAssetId.Value, out Guid mappedAudio)
                        ? mappedAudio
                        : variation.AudioAssetId;

                remappedVariations.Add(variation with
                {
                    MediaAssetId = mediaId,
                    AudioAssetId = audioId,
                });
            }

            string remappedConfig = RemapConfigJsonAssetIds(
                comp.ConfigJson,
                sourceWorkspaceId,
                targetWorkspaceId,
                mediaAssetIdMap);

            string? remappedComponentCss = RemapMediaReferencesInText(
                comp.CustomCss,
                sourceWorkspaceId,
                targetWorkspaceId,
                mediaAssetIdMap);

            remappedComponents.Add(comp with
            {
                ConfigJson = remappedConfig,
                CustomCss = remappedComponentCss,
                Variations = remappedVariations.AsReadOnly(),
            });
        }

        return OverlayJson.SerializeDefinition(doc with
        {
            Components = remappedComponents.AsReadOnly(),
        });
    }

    /// <summary>
    /// Recursively remaps any <see cref="Guid"/> strings in <paramref name="configJson"/> matching <paramref name="mediaAssetIdMap"/>.
    /// </summary>
    /// <param name="configJson">The component config JSON.</param>
    /// <param name="sourceWorkspaceId">The exported source workspace identifier.</param>
    /// <param name="targetWorkspaceId">The target workspace identifier.</param>
    /// <param name="mediaAssetIdMap">Mapping from old asset GUIDs to new asset GUIDs.</param>
    /// <returns>The remapped config JSON string.</returns>
    private static string RemapConfigJsonAssetIds(
        string configJson,
        Guid sourceWorkspaceId,
        Guid targetWorkspaceId,
        Dictionary<Guid, Guid> mediaAssetIdMap)
    {
        if (string.IsNullOrWhiteSpace(configJson) || mediaAssetIdMap.Count == 0)
        {
            return configJson;
        }

        JsonNode? root;
        try
        {
            root = JsonNode.Parse(configJson);
        }
        catch (JsonException)
        {
            return configJson;
        }

        if (root is null)
        {
            return configJson;
        }

        JsonNode remapped = RemapJsonNode(root, sourceWorkspaceId, targetWorkspaceId, mediaAssetIdMap);
        return remapped.ToJsonString();
    }

    /// <summary>
    /// Recursively rewrites string values in a <see cref="JsonNode"/> tree when they match an exported media asset GUID.
    /// </summary>
    /// <param name="node">The JSON node to inspect.</param>
    /// <param name="sourceWorkspaceId">The source workspace identifier.</param>
    /// <param name="targetWorkspaceId">The target workspace identifier.</param>
    /// <param name="mediaAssetIdMap">The asset GUID map.</param>
    /// <returns>The updated <see cref="JsonNode"/>.</returns>
    private static JsonNode RemapJsonNode(
        JsonNode node,
        Guid sourceWorkspaceId,
        Guid targetWorkspaceId,
        Dictionary<Guid, Guid> mediaAssetIdMap)
    {
        switch (node)
        {
            case JsonObject obj:
                List<string> keys = [.. obj.Select(static kvp => kvp.Key)];
                foreach (string key in keys)
                {
                    JsonNode? child = obj[key];
                    if (child is not null)
                    {
                        JsonNode remappedChild = RemapJsonNode(child, sourceWorkspaceId, targetWorkspaceId, mediaAssetIdMap);
                        if (!ReferenceEquals(remappedChild, child))
                        {
                            obj[key] = remappedChild;
                        }
                    }
                }

                return obj;

            case JsonArray array:
                for (int i = 0; i < array.Count; i++)
                {
                    JsonNode? item = array[i];
                    if (item is not null)
                    {
                        JsonNode remappedItem = RemapJsonNode(item, sourceWorkspaceId, targetWorkspaceId, mediaAssetIdMap);
                        if (!ReferenceEquals(remappedItem, item))
                        {
                            array[i] = remappedItem;
                        }
                    }
                }

                return array;

            case JsonValue val when val.TryGetValue(out string? str) && !string.IsNullOrEmpty(str):
                if (Guid.TryParse(str, out Guid parsed) && mediaAssetIdMap.TryGetValue(parsed, out Guid mapped))
                {
                    return (JsonNode?)JsonValue.Create(mapped.ToString("D")) ?? node;
                }

                string? replaced = RemapMediaReferencesInText(str, sourceWorkspaceId, targetWorkspaceId, mediaAssetIdMap);
                return !string.Equals(replaced, str, StringComparison.Ordinal)
                    ? (JsonNode?)JsonValue.Create(replaced) ?? node
                    : node;

            default:
                return node;
        }
    }

    /// <summary>
    /// Replaces workspace and media asset GUID references embedded in CSS or URL text.
    /// </summary>
    /// <param name="text">The text to update.</param>
    /// <param name="sourceWorkspaceId">The source workspace identifier.</param>
    /// <param name="targetWorkspaceId">The target workspace identifier.</param>
    /// <param name="mediaAssetIdMap">The asset GUID map.</param>
    /// <returns>The updated text, or <see langword="null"/> when <paramref name="text"/> is <see langword="null"/>.</returns>
    private static string? RemapMediaReferencesInText(
        string? text,
        Guid sourceWorkspaceId,
        Guid targetWorkspaceId,
        Dictionary<Guid, Guid> mediaAssetIdMap)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        string updated = text;
        if (sourceWorkspaceId != Guid.Empty && sourceWorkspaceId != targetWorkspaceId)
        {
            updated = updated.Replace(
                sourceWorkspaceId.ToString("D"),
                targetWorkspaceId.ToString("D"),
                StringComparison.OrdinalIgnoreCase);
        }

        foreach (KeyValuePair<Guid, Guid> kvp in mediaAssetIdMap)
        {
            updated = updated.Replace(
                kvp.Key.ToString("D"),
                kvp.Value.ToString("D"),
                StringComparison.OrdinalIgnoreCase);
        }

        return updated;
    }

    /// <summary>
    /// Trims and normalizes an identifier or login string to lowercase invariant.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform, user, and login identifiers to lowercase invariant.")]
    private static string NormalizeLower(string? value) =>
        string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim().ToLowerInvariant();
}
