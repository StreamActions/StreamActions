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
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Platforms;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Workspaces;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace StreamActions.Database.Services;

public sealed partial class WorkspacePortableArchiveService
{
    /// <inheritdoc />
    public async ValueTask ExportGlobalZipAsync(
        Stream destination,
        GlobalInstanceBackupOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        GlobalInstanceBackupOptions effectiveOptions = options ?? new GlobalInstanceBackupOptions();
        WorkspaceBackupOptions workspaceOptions = effectiveOptions.WorkspaceOptions ?? new WorkspaceBackupOptions();

        StreamActionsDbContext dbContext = await this._contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            List<Workspace> workspaces = await dbContext.Workspaces
                .OrderBy(static x => x.Slug)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            GlobalInstancePortableArchive globalArchive = await this
                .ExportGlobalManifestAsync(dbContext, workspaces, effectiveOptions, cancellationToken)
                .ConfigureAwait(false);

            using ZipArchive zip = new(destination, ZipArchiveMode.Create, leaveOpen: true);

            if (effectiveOptions.IncludeAllWorkspaces)
            {
                List<GlobalWorkspaceBundleEntryDto> bundleEntries = new(workspaces.Count);
                foreach (Workspace workspace in workspaces)
                {
                    WorkspacePortableArchive wsManifest = await this
                        .ExportWorkspaceManifestAsync(dbContext, workspace, workspaceOptions, cancellationToken)
                        .ConfigureAwait(false);

                    string manifestPath = $"workspaces/{workspace.Id:N}/manifest.json";
                    await WriteJsonEntryAsync(zip, manifestPath, wsManifest, cancellationToken).ConfigureAwait(false);

                    if (workspaceOptions.IncludeMediaAssets && workspaceOptions.IncludeOverlays)
                    {
                        await this.WriteMediaBlobsToZipAsync(
                            zip,
                            workspace.Id,
                            wsManifest.MediaAssets,
                            $"workspaces/{workspace.Id:N}/blobs",
                            cancellationToken).ConfigureAwait(false);
                    }

                    bundleEntries.Add(new GlobalWorkspaceBundleEntryDto
                    {
                        SourceWorkspaceId = workspace.Id,
                        Slug = workspace.Slug,
                        Name = workspace.Name,
                        PrimaryPlatformId = workspace.PrimaryPlatformId,
                        ManifestEntryPath = manifestPath,
                    });
                }

                globalArchive.Workspaces = bundleEntries;
            }

            await WriteJsonEntryAsync(zip, GlobalManifestEntryName, globalArchive, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<GlobalInstanceArchiveImportSummary> ImportGlobalZipAsync(
        Stream source,
        WorkspaceArchiveConflictMode conflictMode = WorkspaceArchiveConflictMode.SkipExisting,
        Guid? fallbackOwnerUserId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);

        SeekableStreamLease lease = await EnsureSeekableZipStreamAsync(source, cancellationToken).ConfigureAwait(false);
        await using (lease.ConfigureAwait(false))
        {
            using ZipArchive zip = new(lease.Stream, ZipArchiveMode.Read, leaveOpen: true);
            Dictionary<string, ZipArchiveEntry> entries = ValidateAndIndexZipEntries(zip, MaxGlobalZipEntries);

            if (entries.ContainsKey(WorkspaceManifestEntryName))
            {
                throw new InvalidDataException("Expected a global instance .sabackup archive, but received a single-workspace archive.");
            }

            if (!entries.TryGetValue(GlobalManifestEntryName, out ZipArchiveEntry? globalManifestEntry))
            {
                throw new InvalidDataException($"Global instance archive is missing '{GlobalManifestEntryName}'.");
            }

            GlobalInstancePortableArchive globalArchive = await ReadManifestEntryAsync<GlobalInstancePortableArchive>(
                globalManifestEntry,
                cancellationToken).ConfigureAwait(false);

            if (globalArchive.ArchiveScope != BackupArchiveScope.GlobalInstance)
            {
                throw new InvalidDataException($"Archive scope mismatch: expected '{BackupArchiveScope.GlobalInstance}' but found '{globalArchive.ArchiveScope}'.");
            }

            if (globalArchive.SchemaVersion != 1)
            {
                throw new InvalidDataException($"Unsupported global instance archive schema version '{globalArchive.SchemaVersion}'.");
            }

            ImportCountTracker counts = new();
            List<WorkspaceArchiveImportSummary> workspaceSummaries = [];
            List<string> skippedWorkspaceSlugs = [];
            List<ExcludedSecretDescriptor> aggregatedSecrets = [.. globalArchive.ExcludedSecrets];

            StreamActionsDbContext dbContext = await this._contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (dbContext.ConfigureAwait(false))
            {
                IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                await using (transaction.ConfigureAwait(false))
                {
                    Guid? resolvedFallbackOwnerId = fallbackOwnerUserId;
                    if (!resolvedFallbackOwnerId.HasValue)
                    {
                        List<PanelUser> users = await dbContext.PanelUsers.ToListAsync(cancellationToken).ConfigureAwait(false);
                        resolvedFallbackOwnerId = users
                            .OrderByDescending(static u => u.IsRoot)
                            .ThenBy(static u => u.CreatedAtUtc)
                            .Select(static u => (Guid?)u.Id)
                            .FirstOrDefault();
                    }

                    Dictionary<string, Workspace> workspacesBySlug = (await dbContext.Workspaces
                        .AsTracking()
                        .ToListAsync(cancellationToken)
                        .ConfigureAwait(false))
                        .ToDictionary(static w => NormalizeLower(w.Slug), StringComparer.Ordinal);

                    if (globalArchive.IncludesWorkspaces && globalArchive.Workspaces.Count > 0)
                    {
                        foreach (GlobalWorkspaceBundleEntryDto bundleEntry in globalArchive.Workspaces)
                        {
                            if (!entries.TryGetValue(bundleEntry.ManifestEntryPath, out ZipArchiveEntry? wsManifestEntry))
                            {
                                throw new InvalidDataException($"Global archive references missing workspace manifest '{bundleEntry.ManifestEntryPath}'.");
                            }

                            WorkspacePortableArchive wsManifest = await ReadManifestEntryAsync<WorkspacePortableArchive>(
                                wsManifestEntry,
                                cancellationToken).ConfigureAwait(false);

                            if (wsManifest.ArchiveScope != BackupArchiveScope.Workspace || wsManifest.FormatVersion != 1)
                            {
                                throw new InvalidDataException($"Bundled workspace manifest '{bundleEntry.ManifestEntryPath}' has an invalid scope or format version.");
                            }

                            string slugKey = NormalizeLower(string.IsNullOrWhiteSpace(bundleEntry.Slug) ? wsManifest.WorkspaceSlug : bundleEntry.Slug);
                            if (!workspacesBySlug.TryGetValue(slugKey, out Workspace? targetWorkspace))
                            {
                                if (!resolvedFallbackOwnerId.HasValue)
                                {
                                    skippedWorkspaceSlugs.Add(slugKey);
                                    continue;
                                }

                                targetWorkspace = new Workspace
                                {
                                    Id = Guid.CreateVersion7(),
                                    OwnerUserId = resolvedFallbackOwnerId.Value,
                                    Slug = slugKey,
                                    Name = string.IsNullOrWhiteSpace(bundleEntry.Name) ? slugKey : bundleEntry.Name.Trim(),
                                    PrimaryPlatformId = string.IsNullOrWhiteSpace(bundleEntry.PrimaryPlatformId)
                                        ? "twitch"
                                        : NormalizeLower(bundleEntry.PrimaryPlatformId),
                                    CreatedAtUtc = this._timeProvider.GetUtcNow(),
                                };
                                _ = dbContext.Workspaces.Add(targetWorkspace);
                                _ = await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                                workspacesBySlug[slugKey] = targetWorkspace;
                                counts.Imported("workspaces");
                            }

                            string blobPrefix = $"workspaces/{bundleEntry.SourceWorkspaceId:N}/blobs";
                            WorkspaceArchiveImportSummary wsSummary = await this.ImportWorkspaceCoreAsync(
                                dbContext,
                                targetWorkspace.Id,
                                wsManifest,
                                conflictMode,
                                entries,
                                blobPrefix,
                                cancellationToken).ConfigureAwait(false);

                            workspaceSummaries.Add(wsSummary);
                            foreach (ExcludedSecretDescriptor descriptor in wsSummary.ExcludedSecrets)
                            {
                                aggregatedSecrets.Add(descriptor with
                                {
                                    ScopeLabel = $"workspace:{slugKey}",
                                });
                            }
                        }
                    }

                    await this.ImportGlobalCoreAsync(
                        dbContext,
                        globalArchive,
                        conflictMode,
                        workspacesBySlug,
                        counts,
                        cancellationToken).ConfigureAwait(false);

                    _ = await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                }
            }

            return new GlobalInstanceArchiveImportSummary
            {
                ExportedAtUtc = globalArchive.ExportedAtUtc,
                ConflictMode = conflictMode,
                IncludedWorkspaces = globalArchive.IncludesWorkspaces,
                ImportedCounts = counts.ImportedCounts,
                UpdatedCounts = counts.UpdatedCounts,
                SkippedCounts = counts.SkippedCounts,
                WorkspaceSummaries = workspaceSummaries,
                SkippedWorkspaceSlugs = skippedWorkspaceSlugs,
                ExcludedSecrets = aggregatedSecrets,
            };
        }
    }

    /// <summary>
    /// Builds the portable <see cref="GlobalInstancePortableArchive"/> manifest and safe global <see cref="ExcludedSecretDescriptor"/> list.
    /// </summary>
    /// <param name="dbContext">The active database context.</param>
    /// <param name="workspaces">All workspaces present on the instance.</param>
    /// <param name="options">Requested global backup options.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The populated <see cref="GlobalInstancePortableArchive"/>.</returns>
    private async ValueTask<GlobalInstancePortableArchive> ExportGlobalManifestAsync(
        StreamActionsDbContext dbContext,
        List<Workspace> workspaces,
        GlobalInstanceBackupOptions options,
        CancellationToken cancellationToken)
    {
        Dictionary<Guid, string> slugByWorkspaceId = workspaces.ToDictionary(static w => w.Id, static w => w.Slug);

        InstanceSettings? settings = await dbContext.InstanceSettings
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        List<PermissionGroup> globalGroups = await dbContext.PermissionGroups
            .Where(static x => x.WorkspaceId == null)
            .OrderBy(static x => x.Name)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<Guid> globalGroupIds = [.. globalGroups.Select(static g => g.Id)];
        Dictionary<Guid, string> groupNameById = globalGroups.ToDictionary(static g => g.Id, static g => g.Name);

        List<PermissionGrant> globalGrants = globalGroupIds.Count == 0
            ? []
            : await dbContext.PermissionGrants
                .Where(x => globalGroupIds.Contains(x.GroupId))
                .OrderBy(static x => x.PermissionKey)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

        List<PermissionGroupMember> globalMembers = globalGroupIds.Count == 0
            ? []
            : await dbContext.PermissionGroupMembers
                .Where(x => globalGroupIds.Contains(x.GroupId))
                .OrderBy(static x => x.PlatformId)
                .ThenBy(static x => x.PlatformUserId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

        List<WorkspaceGlobalGroupAssignment> assignments = await dbContext.WorkspaceGlobalGroupAssignments
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<BlocklistSubscription> globalBlocklists = await dbContext.BlocklistSubscriptions
            .Where(static x => x.WorkspaceId == null)
            .OrderBy(static x => x.Name)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<PluginState> globalPluginStates = await dbContext.PluginStates
            .Where(static x => x.WorkspaceId == null)
            .OrderBy(static x => x.PluginId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<PluginRepositoryEntity> pluginRepos = await dbContext.PluginRepositories
            .OrderBy(static x => x.RepositoryId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<PluginTrustedKeyEntity> trustedKeys = await dbContext.PluginTrustedKeys
            .OrderBy(static x => x.KeyId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<ExternalHttpAllowlistEntry> allowlistEntries = await dbContext.ExternalHttpAllowlistEntries
            .OrderBy(static x => x.Scheme)
            .ThenBy(static x => x.Authority)
            .ThenBy(static x => x.AbsolutePath)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<ExternalOidcProvider> globalOidcProviders = await dbContext.ExternalOidcProviders
            .Where(static x => x.WorkspaceId == null)
            .OrderBy(static x => x.Slug)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<PlatformCredential> globalCredentials = await dbContext.PlatformCredentials
            .Where(static x => x.WorkspaceId == null)
            .OrderBy(static x => x.PlatformId)
            .ThenBy(static x => x.TokenRole)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<WorkspaceVerifierToken> rootTokens = await dbContext.WorkspaceVerifierTokens
            .Where(static x => x.ScopeLevel == VerifierTokenOwnerScope.Root)
            .OrderBy(static x => x.Name)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<ExcludedSecretDescriptor> excludedSecrets = [];
        if (settings is not null && !string.IsNullOrWhiteSpace(settings.EncryptedPlatformOAuthConfigJson))
        {
            await this.AppendInstanceOAuthExcludedSecretsAsync(excludedSecrets, cancellationToken).ConfigureAwait(false);
        }

        foreach (PlatformCredential credential in globalCredentials)
        {
            excludedSecrets.Add(new ExcludedSecretDescriptor(
                ExcludedSecretCategory.InstanceBotOAuthToken,
                $"{credential.PlatformId}:{credential.TokenRole}",
                $"Instance {credential.PlatformId} ({credential.TokenRole})",
                "global",
                JsonSerializer.Serialize(new
                {
                    platformId = credential.PlatformId,
                    tokenRole = credential.TokenRole.ToString(),
                    status = credential.Status.ToString(),
                    expiresAtUtc = credential.ExpiresAtUtc,
                }, _serializerOptions)));
        }

        foreach (ExternalOidcProvider provider in globalOidcProviders.Where(static p => !string.IsNullOrWhiteSpace(p.EncryptedClientSecret)))
        {
            excludedSecrets.Add(new ExcludedSecretDescriptor(
                ExcludedSecretCategory.GlobalOidcClientSecret,
                provider.Slug,
                $"Global OIDC Provider '{provider.DisplayName}'",
                "global",
                JsonSerializer.Serialize(new
                {
                    slug = provider.Slug,
                    clientId = provider.ClientId,
                }, _serializerOptions)));
        }

        foreach (WorkspaceVerifierToken token in rootTokens)
        {
            excludedSecrets.Add(new ExcludedSecretDescriptor(
                ExcludedSecretCategory.RootApiToken,
                token.Name,
                $"Root API Token '{token.Name}'",
                "global",
                JsonSerializer.Serialize(new
                {
                    name = token.Name,
                    scopes = ParseStringArraySafe(token.ScopesJson),
                    expiresAtUtc = token.ExpiresAtUtc,
                }, _serializerOptions)));
        }

        excludedSecrets.Add(new ExcludedSecretDescriptor(
            ExcludedSecretCategory.DataProtectionRootKey,
            "data-protection-root-key",
            "Data Protection Root Key (.sarootkey / DPAPI)",
            "global",
            JsonSerializer.Serialize(new
            {
                action = "Back up the Data Protection root key separately for disaster recovery.",
            }, _serializerOptions)));

        return new GlobalInstancePortableArchive
        {
            SchemaVersion = 1,
            ArchiveScope = BackupArchiveScope.GlobalInstance,
            ExportedAtUtc = this._timeProvider.GetUtcNow(),
            IncludesWorkspaces = options.IncludeAllWorkspaces,
            Options = options,
            InstanceSettings = settings is null ? null : MapInstanceSettings(settings),
            GlobalPermissionGroups = [.. globalGroups.Select(static g => MapPermissionGroup(g, includeQuotas: true))],
            GlobalPermissionGrants = [.. globalGrants.Select(static g => new PortablePermissionGrantDto
            {
                OriginalGroupId = g.GroupId,
                PermissionKey = g.PermissionKey,
                State = g.State,
            })],
            GlobalPermissionGroupMembers = [.. globalMembers.Select(static m => new PortablePermissionGroupMemberDto
            {
                OriginalGroupId = m.GroupId,
                PlatformId = m.PlatformId,
                PlatformUserId = m.PlatformUserId,
                LastKnownUsername = m.LastKnownUsername,
                AddedAtUtc = m.AddedAtUtc,
            })],
            WorkspaceGlobalGroupAssignments =
            [
                .. assignments
                    .Where(a => slugByWorkspaceId.ContainsKey(a.WorkspaceId) && groupNameById.ContainsKey(a.GlobalGroupId))
                    .Select(a => new PortableWorkspaceGlobalGroupAssignmentDto
                    {
                        WorkspaceSlug = slugByWorkspaceId[a.WorkspaceId],
                        GlobalGroupName = groupNameById[a.GlobalGroupId],
                        AssignedAtUtc = a.AssignedAtUtc,
                    }),
            ],
            GlobalBlocklistSubscriptions = [.. globalBlocklists.Select(static b => new PortableBlocklistSubscriptionDto
            {
                Name = b.Name,
                SourceUrl = b.SourceUrl,
                IsEnabled = b.IsEnabled,
                RefreshIntervalMinutes = b.RefreshIntervalMinutes,
                CreatedAtUtc = b.CreatedAtUtc,
                UpdatedAtUtc = b.UpdatedAtUtc,
            })],
            GlobalPluginStates = [.. globalPluginStates.Select(static p => new PortablePluginStateDto
            {
                PluginId = p.PluginId,
                IsEnabled = p.IsEnabled,
                SettingsJson = p.SettingsJson,
                UpdatedAtUtc = p.UpdatedAtUtc,
            })],
            PluginRepositories = [.. pluginRepos.Select(static r => new PortablePluginRepositoryDto
            {
                RepositoryId = r.RepositoryId,
                Name = r.Name,
                IndexUrl = r.IndexUrl,
                IsEnabled = r.IsEnabled,
                IsBuiltIn = r.IsBuiltIn,
                CreatedAtUtc = r.CreatedAtUtc,
                UpdatedAtUtc = r.UpdatedAtUtc,
            })],
            PluginTrustedKeys = [.. trustedKeys.Select(static k => new PortablePluginTrustedKeyDto
            {
                KeyId = k.KeyId,
                PublisherId = k.PublisherId,
                Algorithm = k.Algorithm,
                PublicKeyPem = k.PublicKeyPem,
                IsRevoked = k.IsRevoked,
                Notes = k.Notes,
                AddedAtUtc = k.AddedAtUtc,
                UpdatedAtUtc = k.UpdatedAtUtc,
            })],
            ExternalHttpAllowlistEntries =
            [
                .. allowlistEntries.Select(e => new PortableExternalHttpAllowlistEntryDto
                {
                    Label = e.Label,
                    Scheme = e.Scheme,
                    Authority = e.Authority,
                    AbsolutePath = e.AbsolutePath,
                    AuthorizedWorkspaceSlugs =
                    [
                        .. ParseGuidArraySafe(e.AuthorizedWorkspaceIdsJson)
                            .Where(slugByWorkspaceId.ContainsKey)
                            .Select(id => slugByWorkspaceId[id])
                            .Distinct(StringComparer.OrdinalIgnoreCase),
                    ],
                    AllowSecrets = e.AllowSecrets,
                    IsEnabled = e.IsEnabled,
                    CreatedAtUtc = e.CreatedAtUtc,
                    UpdatedAtUtc = e.UpdatedAtUtc,
                }),
            ],
            GlobalOidcProviders = [.. globalOidcProviders.Select(static p => new PortableExternalOidcProviderDto
            {
                Slug = p.Slug,
                DisplayName = p.DisplayName,
                AuthorityUrl = p.AuthorityUrl,
                ClientId = p.ClientId,
                ScopesJson = p.ScopesJson,
                GroupClaimType = p.GroupClaimType,
                IsEnabled = p.IsEnabled,
            })],
            ExcludedSecrets = excludedSecrets,
        };
    }

    /// <summary>
    /// Appends non-secret instance platform OAuth client metadata descriptors without exposing any secret values or ciphertext.
    /// </summary>
    /// <param name="target">The excluded secret list to append to.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous lookup.</returns>
    private async ValueTask AppendInstanceOAuthExcludedSecretsAsync(
        List<ExcludedSecretDescriptor> target,
        CancellationToken cancellationToken)
    {
        if (this._instanceOAuthConfigService is not null)
        {
            try
            {
                IReadOnlyDictionary<string, PlatformOAuthAppCredentials> configs = await this._instanceOAuthConfigService
                    .GetAllAsync(cancellationToken)
                    .ConfigureAwait(false);
                if (configs.Count > 0)
                {
                    foreach (KeyValuePair<string, PlatformOAuthAppCredentials> entry in configs.OrderBy(static k => k.Key, StringComparer.Ordinal))
                    {
                        target.Add(new ExcludedSecretDescriptor(
                            ExcludedSecretCategory.InstancePlatformOAuthSecret,
                            entry.Key,
                            $"Instance Platform OAuth Secret ({entry.Key})",
                            "global",
                            JsonSerializer.Serialize(new
                            {
                                platformId = entry.Key,
                                clientId = entry.Value.ClientId,
                            }, _serializerOptions)));
                    }

                    return;
                }
            }
            catch (CryptographicException)
            {
                // Fall back to a generic metadata descriptor when the key ring cannot decrypt legacy ciphertext.
            }
            catch (InvalidOperationException)
            {
                // Fall back to a generic metadata descriptor when decryption is unavailable.
            }
            catch (FormatException)
            {
                // Fall back to a generic metadata descriptor when stored payload is undecryptable.
            }
        }

        target.Add(new ExcludedSecretDescriptor(
            ExcludedSecretCategory.InstancePlatformOAuthSecret,
            "instance-platform-oauth",
            "Instance Platform OAuth Client Secrets",
            "global",
            JsonSerializer.Serialize(new
            {
                configured = true,
            }, _serializerOptions)));
    }

    /// <summary>
    /// Applies global configuration records from <paramref name="archive"/> to <paramref name="dbContext"/> under <paramref name="conflictMode"/>.
    /// </summary>
    /// <param name="dbContext">The active database context inside a transaction.</param>
    /// <param name="archive">The validated global instance manifest.</param>
    /// <param name="conflictMode">Conflict handling policy for natural-key matches.</param>
    /// <param name="workspacesBySlug">Target workspace lookup keyed by normalized lowercase slug.</param>
    /// <param name="counts">Import count tracker.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous import.</returns>
    private async ValueTask ImportGlobalCoreAsync(
        StreamActionsDbContext dbContext,
        GlobalInstancePortableArchive archive,
        WorkspaceArchiveConflictMode conflictMode,
        Dictionary<string, Workspace> workspacesBySlug,
        ImportCountTracker counts,
        CancellationToken cancellationToken)
    {
        DateTimeOffset now = this._timeProvider.GetUtcNow();

        if (archive.InstanceSettings is not null)
        {
            InstanceSettings? existingSettings = await dbContext.InstanceSettings
                .AsTracking()
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

            if (existingSettings is null)
            {
                InstanceSettings created = new()
                {
                    Id = Guid.CreateVersion7(),
                    AnonymousInstallId = Guid.NewGuid(),
                    UpdatedAtUtc = now,
                };
                ApplyInstanceSettings(created, archive.InstanceSettings);
                _ = dbContext.InstanceSettings.Add(created);
                counts.Imported("instanceSettings");
            }
            else if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
            {
                ApplyInstanceSettings(existingSettings, archive.InstanceSettings);
                existingSettings.UpdatedAtUtc = now;
                counts.Updated("instanceSettings");
            }
            else
            {
                counts.Skipped("instanceSettings");
            }
        }

        List<PermissionGroup> existingGlobalGroups = await dbContext.PermissionGroups
            .AsTracking()
            .Where(static x => x.WorkspaceId == null)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        Dictionary<string, PermissionGroup> globalGroupsByName = existingGlobalGroups
            .ToDictionary(static g => NormalizeLower(g.Name), StringComparer.Ordinal);
        Dictionary<Guid, Guid> globalGroupIdMap = [];

        foreach (PortablePermissionGroupDto groupDto in archive.GlobalPermissionGroups)
        {
            string nameKey = NormalizeLower(groupDto.Name);
            if (globalGroupsByName.TryGetValue(nameKey, out PermissionGroup? existingGroup))
            {
                globalGroupIdMap[groupDto.OriginalGroupId] = existingGroup.Id;
                if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                {
                    ApplyPermissionGroup(existingGroup, groupDto, includeQuotas: true);
                    counts.Updated("globalPermissionGroups");
                }
                else
                {
                    counts.Skipped("globalPermissionGroups");
                }

                continue;
            }

            Guid newGroupId = Guid.CreateVersion7();
            PermissionGroup created = new()
            {
                Id = newGroupId,
                WorkspaceId = null,
            };
            ApplyPermissionGroup(created, groupDto, includeQuotas: true);
            _ = dbContext.PermissionGroups.Add(created);
            globalGroupsByName[nameKey] = created;
            globalGroupIdMap[groupDto.OriginalGroupId] = newGroupId;
            counts.Imported("globalPermissionGroups");
        }

        List<Guid> allGlobalGroupIds = [.. globalGroupsByName.Values.Select(static g => g.Id)];
        Dictionary<(Guid GroupId, string Key), PermissionGrant> existingGrants = allGlobalGroupIds.Count == 0
            ? []
            : (await dbContext.PermissionGrants
                .AsTracking()
                .Where(x => allGlobalGroupIds.Contains(x.GroupId))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
                .ToDictionary(static g => (g.GroupId, NormalizeLower(g.PermissionKey)));

        foreach (PortablePermissionGrantDto grantDto in archive.GlobalPermissionGrants)
        {
            if (!globalGroupIdMap.TryGetValue(grantDto.OriginalGroupId, out Guid targetGroupId))
            {
                continue;
            }

            (Guid, string) key = (targetGroupId, NormalizeLower(grantDto.PermissionKey));
            if (existingGrants.TryGetValue(key, out PermissionGrant? existingGrant))
            {
                if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                {
                    existingGrant.State = grantDto.State;
                    counts.Updated("globalPermissionGrants");
                }
                else
                {
                    counts.Skipped("globalPermissionGrants");
                }

                continue;
            }

            PermissionGrant created = new()
            {
                Id = Guid.CreateVersion7(),
                GroupId = targetGroupId,
                PermissionKey = grantDto.PermissionKey,
                State = grantDto.State,
            };
            _ = dbContext.PermissionGrants.Add(created);
            existingGrants[key] = created;
            counts.Imported("globalPermissionGrants");
        }

        Dictionary<(Guid GroupId, string PlatformId, string PlatformUserId), PermissionGroupMember> existingMembers = allGlobalGroupIds.Count == 0
            ? []
            : (await dbContext.PermissionGroupMembers
                .AsTracking()
                .Where(x => allGlobalGroupIds.Contains(x.GroupId))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
                .ToDictionary(static m => (m.GroupId, NormalizeLower(m.PlatformId), NormalizeLower(m.PlatformUserId)));

        foreach (PortablePermissionGroupMemberDto memberDto in archive.GlobalPermissionGroupMembers)
        {
            if (!globalGroupIdMap.TryGetValue(memberDto.OriginalGroupId, out Guid targetGroupId))
            {
                continue;
            }

            string platformId = NormalizeLower(memberDto.PlatformId);
            string platformUserId = NormalizeLower(memberDto.PlatformUserId);
            (Guid, string, string) key = (targetGroupId, platformId, platformUserId);
            if (existingMembers.TryGetValue(key, out PermissionGroupMember? existingMember))
            {
                if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                {
                    existingMember.LastKnownUsername = memberDto.LastKnownUsername;
                    counts.Updated("globalPermissionGroupMembers");
                }
                else
                {
                    counts.Skipped("globalPermissionGroupMembers");
                }

                continue;
            }

            PermissionGroupMember created = new()
            {
                Id = Guid.CreateVersion7(),
                GroupId = targetGroupId,
                PlatformId = platformId,
                PlatformUserId = platformUserId,
                LastKnownUsername = memberDto.LastKnownUsername,
                AddedAtUtc = memberDto.AddedAtUtc == default ? now : memberDto.AddedAtUtc,
            };
            _ = dbContext.PermissionGroupMembers.Add(created);
            existingMembers[key] = created;
            counts.Imported("globalPermissionGroupMembers");
        }

        HashSet<(Guid WorkspaceId, Guid GlobalGroupId)> existingAssignments = [.. (await dbContext.WorkspaceGlobalGroupAssignments
                .AsNoTracking()
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
                .Select(static a => (a.WorkspaceId, a.GlobalGroupId))];

        foreach (PortableWorkspaceGlobalGroupAssignmentDto assignmentDto in archive.WorkspaceGlobalGroupAssignments)
        {
            if (!workspacesBySlug.TryGetValue(NormalizeLower(assignmentDto.WorkspaceSlug), out Workspace? workspace)
                || !globalGroupsByName.TryGetValue(NormalizeLower(assignmentDto.GlobalGroupName), out PermissionGroup? group))
            {
                counts.Skipped("workspaceGlobalGroupAssignments");
                continue;
            }

            if (!existingAssignments.Add((workspace.Id, group.Id)))
            {
                counts.Skipped("workspaceGlobalGroupAssignments");
                continue;
            }

            _ = dbContext.WorkspaceGlobalGroupAssignments.Add(new WorkspaceGlobalGroupAssignment
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspace.Id,
                GlobalGroupId = group.Id,
                AssignedAtUtc = assignmentDto.AssignedAtUtc == default ? now : assignmentDto.AssignedAtUtc,
            });
            counts.Imported("workspaceGlobalGroupAssignments");
        }

        Dictionary<string, BlocklistSubscription> existingBlocklists = (await dbContext.BlocklistSubscriptions
            .AsTracking()
            .Where(static x => x.WorkspaceId == null)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false))
            .ToDictionary(static b => NormalizeLower(b.Name), StringComparer.Ordinal);

        foreach (PortableBlocklistSubscriptionDto dto in archive.GlobalBlocklistSubscriptions)
        {
            string key = NormalizeLower(dto.Name);
            if (existingBlocklists.TryGetValue(key, out BlocklistSubscription? existing))
            {
                if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                {
                    existing.Name = dto.Name;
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
                    counts.Updated("globalBlocklistSubscriptions");
                }
                else
                {
                    counts.Skipped("globalBlocklistSubscriptions");
                }

                continue;
            }

            BlocklistSubscription created = new()
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = null,
                Name = dto.Name,
                SourceUrl = dto.SourceUrl,
                IsEnabled = dto.IsEnabled,
                RefreshIntervalMinutes = Math.Max(5, dto.RefreshIntervalMinutes),
                CachedEntriesJson = "[]",
                CreatedAtUtc = dto.CreatedAtUtc == default ? now : dto.CreatedAtUtc,
                UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc,
            };
            _ = dbContext.BlocklistSubscriptions.Add(created);
            existingBlocklists[key] = created;
            counts.Imported("globalBlocklistSubscriptions");
        }

        Dictionary<string, PluginState> existingPluginStates = (await dbContext.PluginStates
            .AsTracking()
            .Where(static x => x.WorkspaceId == null)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false))
            .ToDictionary(static p => NormalizeLower(p.PluginId), StringComparer.Ordinal);

        foreach (PortablePluginStateDto dto in archive.GlobalPluginStates)
        {
            string key = NormalizeLower(dto.PluginId);
            if (existingPluginStates.TryGetValue(key, out PluginState? existing))
            {
                if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                {
                    existing.IsEnabled = dto.IsEnabled;
                    existing.SettingsJson = dto.SettingsJson;
                    existing.UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc;
                    counts.Updated("globalPluginStates");
                }
                else
                {
                    counts.Skipped("globalPluginStates");
                }

                continue;
            }

            PluginState created = new()
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = null,
                PluginId = dto.PluginId,
                IsEnabled = dto.IsEnabled,
                SettingsJson = dto.SettingsJson,
                UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc,
            };
            _ = dbContext.PluginStates.Add(created);
            existingPluginStates[key] = created;
            counts.Imported("globalPluginStates");
        }

        Dictionary<string, PluginRepositoryEntity> existingRepos = (await dbContext.PluginRepositories
            .AsTracking()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false))
            .ToDictionary(static r => NormalizeLower(r.RepositoryId), StringComparer.Ordinal);

        foreach (PortablePluginRepositoryDto dto in archive.PluginRepositories)
        {
            string key = NormalizeLower(dto.RepositoryId);
            if (existingRepos.TryGetValue(key, out PluginRepositoryEntity? existing))
            {
                if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                {
                    existing.Name = dto.Name;
                    existing.IndexUrl = dto.IndexUrl;
                    existing.IsEnabled = dto.IsEnabled;
                    existing.IsBuiltIn = dto.IsBuiltIn;
                    existing.UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc;
                    counts.Updated("pluginRepositories");
                }
                else
                {
                    counts.Skipped("pluginRepositories");
                }

                continue;
            }

            PluginRepositoryEntity created = new()
            {
                Id = Guid.CreateVersion7(),
                RepositoryId = dto.RepositoryId,
                Name = dto.Name,
                IndexUrl = dto.IndexUrl,
                IsEnabled = dto.IsEnabled,
                IsBuiltIn = dto.IsBuiltIn,
                CreatedAtUtc = dto.CreatedAtUtc == default ? now : dto.CreatedAtUtc,
                UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc,
            };
            _ = dbContext.PluginRepositories.Add(created);
            existingRepos[key] = created;
            counts.Imported("pluginRepositories");
        }

        Dictionary<string, PluginTrustedKeyEntity> existingKeys = (await dbContext.PluginTrustedKeys
            .AsTracking()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false))
            .ToDictionary(static k => NormalizeLower(k.KeyId), StringComparer.Ordinal);

        foreach (PortablePluginTrustedKeyDto dto in archive.PluginTrustedKeys)
        {
            string key = NormalizeLower(dto.KeyId);
            if (existingKeys.TryGetValue(key, out PluginTrustedKeyEntity? existing))
            {
                if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                {
                    existing.PublisherId = dto.PublisherId;
                    existing.Algorithm = dto.Algorithm;
                    existing.PublicKeyPem = dto.PublicKeyPem;
                    existing.IsRevoked = dto.IsRevoked;
                    existing.Notes = dto.Notes;
                    existing.UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc;
                    counts.Updated("pluginTrustedKeys");
                }
                else
                {
                    counts.Skipped("pluginTrustedKeys");
                }

                continue;
            }

            PluginTrustedKeyEntity created = new()
            {
                Id = Guid.CreateVersion7(),
                KeyId = dto.KeyId,
                PublisherId = dto.PublisherId,
                Algorithm = dto.Algorithm,
                PublicKeyPem = dto.PublicKeyPem,
                IsRevoked = dto.IsRevoked,
                Notes = dto.Notes,
                AddedAtUtc = dto.AddedAtUtc == default ? now : dto.AddedAtUtc,
                UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc,
            };
            _ = dbContext.PluginTrustedKeys.Add(created);
            existingKeys[key] = created;
            counts.Imported("pluginTrustedKeys");
        }

        Dictionary<(string Scheme, string Authority, string Path), ExternalHttpAllowlistEntry> existingAllowlist = (await dbContext.ExternalHttpAllowlistEntries
            .AsTracking()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false))
            .ToDictionary(static e => (NormalizeLower(e.Scheme), NormalizeLower(e.Authority), e.AbsolutePath));

        foreach (PortableExternalHttpAllowlistEntryDto dto in archive.ExternalHttpAllowlistEntries)
        {
            (string, string, string) key = (NormalizeLower(dto.Scheme), NormalizeLower(dto.Authority), dto.AbsolutePath);
            List<Guid> mappedWorkspaceIds =
            [
                .. dto.AuthorizedWorkspaceSlugs
                    .Select(NormalizeLower)
                    .Where(workspacesBySlug.ContainsKey)
                    .Select(slug => workspacesBySlug[slug].Id)
                    .Distinct(),
            ];
            string mappedIdsJson = JsonSerializer.Serialize(mappedWorkspaceIds, _serializerOptions);

            if (existingAllowlist.TryGetValue(key, out ExternalHttpAllowlistEntry? existing))
            {
                if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                {
                    existing.Label = dto.Label;
                    existing.AuthorizedWorkspaceIdsJson = mappedIdsJson;
                    existing.AllowSecrets = dto.AllowSecrets;
                    existing.IsEnabled = dto.IsEnabled;
                    existing.UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc;
                    counts.Updated("externalHttpAllowlistEntries");
                }
                else
                {
                    counts.Skipped("externalHttpAllowlistEntries");
                }

                continue;
            }

            ExternalHttpAllowlistEntry created = new()
            {
                Id = Guid.CreateVersion7(),
                Label = dto.Label,
                Scheme = NormalizeLower(dto.Scheme),
                Authority = NormalizeLower(dto.Authority),
                AbsolutePath = dto.AbsolutePath,
                AuthorizedWorkspaceIdsJson = mappedIdsJson,
                AllowSecrets = dto.AllowSecrets,
                IsEnabled = dto.IsEnabled,
                CreatedAtUtc = dto.CreatedAtUtc == default ? now : dto.CreatedAtUtc,
                UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc,
            };
            _ = dbContext.ExternalHttpAllowlistEntries.Add(created);
            existingAllowlist[key] = created;
            counts.Imported("externalHttpAllowlistEntries");
        }

        Dictionary<string, ExternalOidcProvider> existingGlobalOidc = (await dbContext.ExternalOidcProviders
            .AsTracking()
            .Where(static x => x.WorkspaceId == null)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false))
            .ToDictionary(static p => NormalizeLower(p.Slug), StringComparer.Ordinal);

        foreach (PortableExternalOidcProviderDto dto in archive.GlobalOidcProviders)
        {
            string key = NormalizeLower(dto.Slug);
            if (existingGlobalOidc.TryGetValue(key, out ExternalOidcProvider? existing))
            {
                if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                {
                    existing.DisplayName = dto.DisplayName;
                    existing.AuthorityUrl = dto.AuthorityUrl;
                    existing.ClientId = dto.ClientId;
                    existing.ScopesJson = dto.ScopesJson;
                    existing.GroupClaimType = dto.GroupClaimType;
                    existing.IsEnabled = dto.IsEnabled;
                    counts.Updated("globalOidcProviders");
                }
                else
                {
                    counts.Skipped("globalOidcProviders");
                }

                continue;
            }

            ExternalOidcProvider created = new()
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = null,
                Slug = key,
                DisplayName = dto.DisplayName,
                AuthorityUrl = dto.AuthorityUrl,
                ClientId = dto.ClientId,
                EncryptedClientSecret = string.Empty,
                ScopesJson = dto.ScopesJson,
                GroupClaimType = dto.GroupClaimType,
                IsEnabled = dto.IsEnabled,
            };
            _ = dbContext.ExternalOidcProviders.Add(created);
            existingGlobalOidc[key] = created;
            counts.Imported("globalOidcProviders");
        }
    }

    /// <summary>
    /// Maps portable <see cref="InstanceSettings"/> fields into a DTO, excluding secrets, install ID, and local fingerprints.
    /// </summary>
    /// <param name="source">Source entity.</param>
    /// <returns>Portable DTO.</returns>
    private static PortableInstanceSettingsDto MapInstanceSettings(InstanceSettings source) => new()
    {
        SentryOptIn = source.SentryOptIn,
        SentryCustomDsn = source.SentryCustomDsn,
        SentryEnabled = source.SentryEnabled,
        SentryTracesSampleRate = source.SentryTracesSampleRate,
        LogLevelsJson = source.LogLevelsJson,
        BackupIntervalHours = source.BackupIntervalHours,
        MaxBackupFiles = source.MaxBackupFiles,
        InstanceName = source.InstanceName,
        TotpIssuerName = source.TotpIssuerName,
        InstanceOAuthAppPolicy = source.InstanceOAuthAppPolicy,
        PlatformOAuthAppPoliciesJson = source.PlatformOAuthAppPoliciesJson,
        InstanceBotAccountPolicy = source.InstanceBotAccountPolicy,
        AllowOpenRegistration = source.AllowOpenRegistration,
        ExternalOidcLoginMode = source.ExternalOidcLoginMode,
        MfaPasskeyAvailability = source.MfaPasskeyAvailability,
        MfaTotpAvailability = source.MfaTotpAvailability,
        LoginMfaRequirement = source.LoginMfaRequirement,
        StepUpSudoPolicy = source.StepUpSudoPolicy,
        RequireVerifierTokenExpiry = source.RequireVerifierTokenExpiry,
        MaxVerifierTokenLifetimeDays = source.MaxVerifierTokenLifetimeDays,
        PostStreamGracePeriodMinutes = source.PostStreamGracePeriodMinutes,
        OffStreamScriptIdleTimeoutMinutes = source.OffStreamScriptIdleTimeoutMinutes,
        ClearScriptExecutionTimeoutSeconds = source.ClearScriptExecutionTimeoutSeconds,
        ClearScriptMaxConcurrencyPerWorkspace = source.ClearScriptMaxConcurrencyPerWorkspace,
        MaxGlobalClearScriptRamBytes = source.MaxGlobalClearScriptRamBytes,
        MaxGlobalMediaStorageBytes = source.MaxGlobalMediaStorageBytes,
        MaxGlobalClearScriptRamPercent = source.MaxGlobalClearScriptRamPercent,
        ClearScriptMemoryPressureHighWatermarkPercent = source.ClearScriptMemoryPressureHighWatermarkPercent,
        DefaultTheme = source.DefaultTheme,
        DefaultUiCulture = source.DefaultUiCulture,
        BroadcastMessage = source.BroadcastMessage,
        BroadcastSeverity = source.BroadcastSeverity,
        BroadcastExpiresAtUtc = source.BroadcastExpiresAtUtc,
        PluginUpdateAutoScanEnabled = source.PluginUpdateAutoScanEnabled,
        PluginUpdateScanIntervalMinutes = source.PluginUpdateScanIntervalMinutes,
        AppUpdateAutoScanEnabled = source.AppUpdateAutoScanEnabled,
        AppUpdateScanIntervalMinutes = source.AppUpdateScanIntervalMinutes,
        PublicWebhookBaseUrl = source.PublicWebhookBaseUrl,
        PlatformShardingWorkspaceThreshold = source.PlatformShardingWorkspaceThreshold,
        TwitchEventSubTransportMode = source.TwitchEventSubTransportMode,
        MaxConcurrentGlobalBackups = source.MaxConcurrentGlobalBackups,
        MaxQueuedGlobalBackups = source.MaxQueuedGlobalBackups,
        MaxGlobalBackupStorageBytes = source.MaxGlobalBackupStorageBytes,
        WorkspaceBackupJobTimeoutMinutes = source.WorkspaceBackupJobTimeoutMinutes,
        MaxDatabaseBackupStorageBytes = source.MaxDatabaseBackupStorageBytes,
        AuditLogRetentionDays = source.AuditLogRetentionDays,
        AccountLockoutThreshold = source.AccountLockoutThreshold,
        AccountLockoutBaseSeconds = source.AccountLockoutBaseSeconds,
        AccountLockoutMaxSeconds = source.AccountLockoutMaxSeconds,
        AccountLockoutFailureWindowMinutes = source.AccountLockoutFailureWindowMinutes,
    };

    /// <summary>
    /// Applies portable <see cref="PortableInstanceSettingsDto"/> fields onto <paramref name="target"/> without touching excluded fields.
    /// </summary>
    /// <param name="target">Target entity.</param>
    /// <param name="dto">Source portable DTO.</param>
    private static void ApplyInstanceSettings(InstanceSettings target, PortableInstanceSettingsDto dto)
    {
        target.SentryOptIn = dto.SentryOptIn;
        target.SentryCustomDsn = dto.SentryCustomDsn;
        target.SentryEnabled = dto.SentryEnabled;
        target.SentryTracesSampleRate = dto.SentryTracesSampleRate;
        target.LogLevelsJson = dto.LogLevelsJson;
        target.BackupIntervalHours = dto.BackupIntervalHours;
        target.MaxBackupFiles = dto.MaxBackupFiles;
        target.InstanceName = dto.InstanceName;
        target.TotpIssuerName = dto.TotpIssuerName;
        target.InstanceOAuthAppPolicy = dto.InstanceOAuthAppPolicy;
        target.PlatformOAuthAppPoliciesJson = dto.PlatformOAuthAppPoliciesJson;
        target.InstanceBotAccountPolicy = dto.InstanceBotAccountPolicy;
        target.AllowOpenRegistration = dto.AllowOpenRegistration;
        target.ExternalOidcLoginMode = dto.ExternalOidcLoginMode;
        target.MfaPasskeyAvailability = dto.MfaPasskeyAvailability;
        target.MfaTotpAvailability = dto.MfaTotpAvailability;
        target.LoginMfaRequirement = dto.LoginMfaRequirement;
        target.StepUpSudoPolicy = dto.StepUpSudoPolicy;
        target.RequireVerifierTokenExpiry = dto.RequireVerifierTokenExpiry;
        target.MaxVerifierTokenLifetimeDays = dto.MaxVerifierTokenLifetimeDays;
        target.PostStreamGracePeriodMinutes = dto.PostStreamGracePeriodMinutes;
        target.OffStreamScriptIdleTimeoutMinutes = dto.OffStreamScriptIdleTimeoutMinutes;
        target.ClearScriptExecutionTimeoutSeconds = dto.ClearScriptExecutionTimeoutSeconds;
        target.ClearScriptMaxConcurrencyPerWorkspace = dto.ClearScriptMaxConcurrencyPerWorkspace;
        target.MaxGlobalClearScriptRamBytes = dto.MaxGlobalClearScriptRamBytes;
        target.MaxGlobalMediaStorageBytes = dto.MaxGlobalMediaStorageBytes;
        target.MaxGlobalClearScriptRamPercent = dto.MaxGlobalClearScriptRamPercent;
        target.ClearScriptMemoryPressureHighWatermarkPercent = dto.ClearScriptMemoryPressureHighWatermarkPercent;
        target.DefaultTheme = dto.DefaultTheme;
        target.DefaultUiCulture = dto.DefaultUiCulture;
        target.BroadcastMessage = dto.BroadcastMessage;
        target.BroadcastSeverity = dto.BroadcastSeverity;
        target.BroadcastExpiresAtUtc = dto.BroadcastExpiresAtUtc;
        target.PluginUpdateAutoScanEnabled = dto.PluginUpdateAutoScanEnabled;
        target.PluginUpdateScanIntervalMinutes = dto.PluginUpdateScanIntervalMinutes;
        target.AppUpdateAutoScanEnabled = dto.AppUpdateAutoScanEnabled;
        target.AppUpdateScanIntervalMinutes = dto.AppUpdateScanIntervalMinutes;
        target.PublicWebhookBaseUrl = dto.PublicWebhookBaseUrl;
        target.PlatformShardingWorkspaceThreshold = dto.PlatformShardingWorkspaceThreshold;
        target.TwitchEventSubTransportMode = dto.TwitchEventSubTransportMode;
        target.MaxConcurrentGlobalBackups = dto.MaxConcurrentGlobalBackups;
        target.MaxQueuedGlobalBackups = dto.MaxQueuedGlobalBackups;
        target.MaxGlobalBackupStorageBytes = dto.MaxGlobalBackupStorageBytes;
        target.WorkspaceBackupJobTimeoutMinutes = dto.WorkspaceBackupJobTimeoutMinutes;
        target.MaxDatabaseBackupStorageBytes = dto.MaxDatabaseBackupStorageBytes;
        target.AuditLogRetentionDays = dto.AuditLogRetentionDays;
        target.AccountLockoutThreshold = dto.AccountLockoutThreshold;
        target.AccountLockoutBaseSeconds = dto.AccountLockoutBaseSeconds;
        target.AccountLockoutMaxSeconds = dto.AccountLockoutMaxSeconds;
        target.AccountLockoutFailureWindowMinutes = dto.AccountLockoutFailureWindowMinutes;
    }

    /// <summary>
    /// Maps a <see cref="PermissionGroup"/> entity to a portable DTO, optionally including Tier-1 quota columns.
    /// </summary>
    /// <param name="source">Source permission group entity.</param>
    /// <param name="includeQuotas">Whether to copy global quota fields.</param>
    /// <returns>The portable DTO.</returns>
    private static PortablePermissionGroupDto MapPermissionGroup(PermissionGroup source, bool includeQuotas) => new()
    {
        OriginalGroupId = source.Id,
        Name = source.Name,
        MappedPlatformDesignation = source.MappedPlatformDesignation,
        MappedOidcGroupClaim = source.MappedOidcGroupClaim,
        MaxClearScriptTotalRamBytes = includeQuotas ? source.MaxClearScriptTotalRamBytes : null,
        MaxClearScriptBurstRamBytes = includeQuotas ? source.MaxClearScriptBurstRamBytes : null,
        MaxActionBlocksPerFlow = includeQuotas ? source.MaxActionBlocksPerFlow : null,
        MaxActionBlockFlowRuntimeSeconds = includeQuotas ? source.MaxActionBlockFlowRuntimeSeconds : null,
        MaxMediaFileSizeBytes = includeQuotas ? source.MaxMediaFileSizeBytes : null,
        MaxWorkspaceMediaStorageBytes = includeQuotas ? source.MaxWorkspaceMediaStorageBytes : null,
        MaxOverlaysPerWorkspace = includeQuotas ? source.MaxOverlaysPerWorkspace : null,
        MaxComponentsPerOverlay = includeQuotas ? source.MaxComponentsPerOverlay : null,
        MaxQueuedAnnouncementsPerWorkspace = includeQuotas ? source.MaxQueuedAnnouncementsPerWorkspace : null,
        WorkspaceBackupCooldownMinutes = includeQuotas ? source.WorkspaceBackupCooldownMinutes : null,
        MaxReadyBackupsPerWorkspace = includeQuotas ? source.MaxReadyBackupsPerWorkspace : null,
        MaxWorkspaceBackupStorageBytes = includeQuotas ? source.MaxWorkspaceBackupStorageBytes : null,
        WorkspaceBackupRetentionHours = includeQuotas ? source.WorkspaceBackupRetentionHours : null,
        MaxKeyValueEntries = includeQuotas ? source.MaxKeyValueEntries : null,
        MaxKeyValueBytes = includeQuotas ? source.MaxKeyValueBytes : null,
    };

    /// <summary>
    /// Applies portable permission group fields onto <paramref name="target"/>.
    /// </summary>
    /// <param name="target">Target entity.</param>
    /// <param name="dto">Source DTO.</param>
    /// <param name="includeQuotas">Whether to apply Tier-1 global quota columns.</param>
    private static void ApplyPermissionGroup(PermissionGroup target, PortablePermissionGroupDto dto, bool includeQuotas)
    {
        target.Name = dto.Name;
        target.MappedPlatformDesignation = dto.MappedPlatformDesignation;
        target.MappedOidcGroupClaim = dto.MappedOidcGroupClaim;
        if (includeQuotas)
        {
            target.MaxClearScriptTotalRamBytes = dto.MaxClearScriptTotalRamBytes;
            target.MaxClearScriptBurstRamBytes = dto.MaxClearScriptBurstRamBytes;
            target.MaxActionBlocksPerFlow = dto.MaxActionBlocksPerFlow;
            target.MaxActionBlockFlowRuntimeSeconds = dto.MaxActionBlockFlowRuntimeSeconds;
            target.MaxMediaFileSizeBytes = dto.MaxMediaFileSizeBytes;
            target.MaxWorkspaceMediaStorageBytes = dto.MaxWorkspaceMediaStorageBytes;
            target.MaxOverlaysPerWorkspace = dto.MaxOverlaysPerWorkspace;
            target.MaxComponentsPerOverlay = dto.MaxComponentsPerOverlay;
            target.MaxQueuedAnnouncementsPerWorkspace = dto.MaxQueuedAnnouncementsPerWorkspace;
            target.WorkspaceBackupCooldownMinutes = dto.WorkspaceBackupCooldownMinutes;
            target.MaxReadyBackupsPerWorkspace = dto.MaxReadyBackupsPerWorkspace;
            target.MaxWorkspaceBackupStorageBytes = dto.MaxWorkspaceBackupStorageBytes;
            target.WorkspaceBackupRetentionHours = dto.WorkspaceBackupRetentionHours;
            target.MaxKeyValueEntries = dto.MaxKeyValueEntries;
            target.MaxKeyValueBytes = dto.MaxKeyValueBytes;
        }
    }
}
