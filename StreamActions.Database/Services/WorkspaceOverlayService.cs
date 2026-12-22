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
using Microsoft.Extensions.DependencyInjection;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Overlays;
using StreamActions.Core.Templates;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json;

namespace StreamActions.Database.Services;

/// <summary>
/// EF Core-backed implementation of <see cref="IWorkspaceOverlayService"/> and <see cref="IOverlayMediaReferenceTracker"/>.
/// </summary>
public sealed class WorkspaceOverlayService : IWorkspaceOverlayService, IOverlayMediaReferenceTracker, IDisposable
{
    /// <summary>
    /// Minimum permitted overlay canvas dimension in pixels.
    /// </summary>
    public const int MinCanvasDimension = 1;

    /// <summary>
    /// Maximum permitted overlay canvas width in pixels (8K UHD).
    /// </summary>
    public const int MaxCanvasWidth = 7680;

    /// <summary>
    /// Maximum permitted overlay canvas height in pixels (8K UHD).
    /// </summary>
    public const int MaxCanvasHeight = 4320;

    /// <summary>
    /// Allowlisted external font hosts accepted in <c>ExternalFontUrls</c>.
    /// </summary>
    private static readonly HashSet<string> _allowedExternalFontHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "fonts.googleapis.com",
        "fonts.gstatic.com",
    };

    /// <summary>
    /// Pooled EF Core context factory.
    /// </summary>
    private readonly IDbContextFactory<StreamActionsDbContext> _contextFactory;

    /// <summary>
    /// Parser-backed CSS sanitizer and component scoper.
    /// </summary>
    private readonly OverlayCssSanitizer _cssSanitizer;

    /// <summary>
    /// Overlay component catalog used to validate scoped template variables.
    /// </summary>
    private readonly IOverlayComponentCatalog _componentCatalog;

    /// <summary>
    /// Time provider for creation and modification timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Optional DI scope factory used to resolve scoped <see cref="IPermissionService"/> instances safely from singleton lifetime.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Optional direct <see cref="IPermissionService"/> override for unit tests.
    /// </summary>
    private readonly IPermissionService? _permissionServiceOverride;

    /// <summary>
    /// Per-workspace gates serializing overlay quota, slug uniqueness, and optimistic concurrency checks.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _workspaceGates = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="WorkspaceOverlayService"/> class.
    /// </summary>
    /// <param name="contextFactory">The EF Core context factory.</param>
    /// <param name="cssSanitizer">The parser-backed CSS sanitizer.</param>
    /// <param name="componentCatalog">The overlay component catalog.</param>
    /// <param name="timeProvider">The time provider.</param>
    /// <param name="scopeFactory">Optional DI scope factory for resolving <see cref="IPermissionService"/>.</param>
    [ActivatorUtilitiesConstructor]
    public WorkspaceOverlayService(
        IDbContextFactory<StreamActionsDbContext> contextFactory,
        OverlayCssSanitizer cssSanitizer,
        IOverlayComponentCatalog componentCatalog,
        TimeProvider timeProvider,
        IServiceScopeFactory? scopeFactory = null)
        : this(contextFactory, cssSanitizer, componentCatalog, timeProvider, scopeFactory, permissionServiceOverride: null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="WorkspaceOverlayService"/> class with an explicit <see cref="IPermissionService"/> for tests.
    /// </summary>
    /// <param name="contextFactory">The EF Core context factory.</param>
    /// <param name="cssSanitizer">The parser-backed CSS sanitizer.</param>
    /// <param name="componentCatalog">The overlay component catalog.</param>
    /// <param name="timeProvider">The time provider.</param>
    /// <param name="permissionServiceOverride">Direct <see cref="IPermissionService"/> implementation for tests.</param>
    internal WorkspaceOverlayService(
        IDbContextFactory<StreamActionsDbContext> contextFactory,
        OverlayCssSanitizer cssSanitizer,
        IOverlayComponentCatalog componentCatalog,
        TimeProvider timeProvider,
        IPermissionService permissionServiceOverride)
        : this(contextFactory, cssSanitizer, componentCatalog, timeProvider, scopeFactory: null, permissionServiceOverride) => ArgumentNullException.ThrowIfNull(permissionServiceOverride);

    /// <summary>
    /// Shared private constructor initializing all service dependencies.
    /// </summary>
    private WorkspaceOverlayService(
        IDbContextFactory<StreamActionsDbContext> contextFactory,
        OverlayCssSanitizer cssSanitizer,
        IOverlayComponentCatalog componentCatalog,
        TimeProvider timeProvider,
        IServiceScopeFactory? scopeFactory,
        IPermissionService? permissionServiceOverride)
    {
        ArgumentNullException.ThrowIfNull(contextFactory);
        ArgumentNullException.ThrowIfNull(cssSanitizer);
        ArgumentNullException.ThrowIfNull(componentCatalog);
        ArgumentNullException.ThrowIfNull(timeProvider);

        this._contextFactory = contextFactory;
        this._cssSanitizer = cssSanitizer;
        this._componentCatalog = componentCatalog;
        this._timeProvider = timeProvider;
        this._scopeFactory = scopeFactory;
        this._permissionServiceOverride = permissionServiceOverride;
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<WorkspaceOverlay>> ListAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.WorkspaceOverlays
                .Where(x => x.WorkspaceId == workspaceId)
                .OrderBy(static x => x.Name)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceOverlay?> GetByIdAsync(
        Guid workspaceId,
        Guid overlayId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.WorkspaceOverlays
                .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId && x.Id == overlayId, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceOverlay?> GetBySlugAsync(
        Guid workspaceId,
        string slug,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(slug))
        {
            return null;
        }

        string normalizedSlug = NormalizeSlug(slug);
        if (string.IsNullOrEmpty(normalizedSlug))
        {
            return null;
        }

        StreamActionsDbContext db = await this._contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.WorkspaceOverlays
                .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId && x.Slug == normalizedSlug, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<OverlaySaveResult> CreateAsync(
        OverlayCreateRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.WorkspaceId == Guid.Empty)
        {
            return new OverlaySaveResult(false, OverlaySaveStatus.InvalidInput, FailureReason: "Workspace identifier cannot be empty.");
        }

        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return new OverlaySaveResult(false, OverlaySaveStatus.InvalidInput, FailureReason: "Overlay name is required.");
        }

        if (!AreDimensionsValid(request.Width, request.Height))
        {
            return new OverlaySaveResult(
                false,
                OverlaySaveStatus.InvalidDimensions,
                FailureReason: $"Overlay dimensions must be within {MinCanvasDimension}..{MaxCanvasWidth} x {MinCanvasDimension}..{MaxCanvasHeight}.");
        }

        string trimmedName = TrimMax(request.Name.Trim(), 128);
        string slug = string.IsNullOrWhiteSpace(request.Slug)
            ? BuildSlugFromName(trimmedName)
            : NormalizeSlug(request.Slug);

        if (string.IsNullOrEmpty(slug))
        {
            return new OverlaySaveResult(false, OverlaySaveStatus.InvalidInput, FailureReason: "Overlay slug is invalid.");
        }

        WorkspaceResourceQuotas quotas = await this.ResolveWorkspaceQuotasAsync(request.WorkspaceId, cancellationToken).ConfigureAwait(false);
        OverlayDefinitionDocument rawDefinition = request.Definition ?? new OverlayDefinitionDocument();
        if (rawDefinition.Components.Count > quotas.EffectiveMaxComponentsPerOverlay)
        {
            return new OverlaySaveResult(
                false,
                OverlaySaveStatus.ComponentQuotaExceeded,
                FailureReason: $"Overlay defines {rawDefinition.Components.Count} components, exceeding MaxComponentsPerOverlay ({quotas.EffectiveMaxComponentsPerOverlay}).");
        }

        PreparedOverlayPayload prepared = this.PreparePayload(
            rawDefinition,
            request.CustomCss,
            request.ExternalFontUrls,
            request.AllowExternalFonts);

        SemaphoreSlim gate = this._workspaceGates.GetOrAdd(request.WorkspaceId, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StreamActionsDbContext db = await this._contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                int currentCount = await db.WorkspaceOverlays
                    .CountAsync(x => x.WorkspaceId == request.WorkspaceId, cancellationToken)
                    .ConfigureAwait(false);

                if (currentCount >= quotas.EffectiveMaxOverlaysPerWorkspace)
                {
                    return new OverlaySaveResult(
                        false,
                        OverlaySaveStatus.OverlayQuotaExceeded,
                        FailureReason: $"Workspace already has {currentCount} overlay(s), reaching MaxOverlaysPerWorkspace ({quotas.EffectiveMaxOverlaysPerWorkspace}).");
                }

                bool slugExists = await db.WorkspaceOverlays
                    .AnyAsync(x => x.WorkspaceId == request.WorkspaceId && x.Slug == slug, cancellationToken)
                    .ConfigureAwait(false);

                if (slugExists)
                {
                    return new OverlaySaveResult(
                        false,
                        OverlaySaveStatus.DuplicateSlug,
                        FailureReason: $"An overlay with slug '{slug}' already exists in this workspace.");
                }

                DateTimeOffset now = this._timeProvider.GetUtcNow();
                WorkspaceOverlay entity = new()
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = request.WorkspaceId,
                    Name = trimmedName,
                    Slug = slug,
                    Width = request.Width,
                    Height = request.Height,
                    ScalingMode = request.ScalingMode,
                    Revision = 1,
                    DefinitionJson = OverlayJson.SerializeDefinition(prepared.Definition),
                    CustomCss = string.IsNullOrEmpty(prepared.CanvasCss) ? null : prepared.CanvasCss,
                    ExternalFontUrlsJson = prepared.ExternalFontUrlsJson,
                    EditorReferenceAssetId = request.EditorReferenceAssetId,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now,
                };

                _ = db.WorkspaceOverlays.Add(entity);
                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                return new OverlaySaveResult(
                    Succeeded: true,
                    Status: OverlaySaveStatus.Succeeded,
                    Overlay: entity,
                    CurrentRevision: entity.Revision,
                    CssDiagnostics: prepared.CssDiagnostics,
                    TemplateDiagnostics: prepared.TemplateDiagnostics);
            }
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<OverlaySaveResult> SaveAsync(
        OverlaySaveRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.WorkspaceId == Guid.Empty || request.OverlayId == Guid.Empty)
        {
            return new OverlaySaveResult(false, OverlaySaveStatus.InvalidInput, FailureReason: "WorkspaceId and OverlayId are required.");
        }

        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return new OverlaySaveResult(false, OverlaySaveStatus.InvalidInput, FailureReason: "Overlay name is required.");
        }

        if (!AreDimensionsValid(request.Width, request.Height))
        {
            return new OverlaySaveResult(
                false,
                OverlaySaveStatus.InvalidDimensions,
                FailureReason: $"Overlay dimensions must be within {MinCanvasDimension}..{MaxCanvasWidth} x {MinCanvasDimension}..{MaxCanvasHeight}.");
        }

        string trimmedName = TrimMax(request.Name.Trim(), 128);
        string? requestedSlug = string.IsNullOrWhiteSpace(request.Slug) ? null : NormalizeSlug(request.Slug);
        if (request.Slug is not null && !string.IsNullOrWhiteSpace(request.Slug) && string.IsNullOrEmpty(requestedSlug))
        {
            return new OverlaySaveResult(false, OverlaySaveStatus.InvalidInput, FailureReason: "Overlay slug is invalid.");
        }

        WorkspaceResourceQuotas quotas = await this.ResolveWorkspaceQuotasAsync(request.WorkspaceId, cancellationToken).ConfigureAwait(false);
        OverlayDefinitionDocument rawDefinition = request.Definition ?? new OverlayDefinitionDocument();
        if (rawDefinition.Components.Count > quotas.EffectiveMaxComponentsPerOverlay)
        {
            return new OverlaySaveResult(
                false,
                OverlaySaveStatus.ComponentQuotaExceeded,
                FailureReason: $"Overlay defines {rawDefinition.Components.Count} components, exceeding MaxComponentsPerOverlay ({quotas.EffectiveMaxComponentsPerOverlay}).");
        }

        PreparedOverlayPayload prepared = this.PreparePayload(
            rawDefinition,
            request.CustomCss,
            request.ExternalFontUrls,
            request.AllowExternalFonts);

        SemaphoreSlim gate = this._workspaceGates.GetOrAdd(request.WorkspaceId, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StreamActionsDbContext db = await this._contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                WorkspaceOverlay? entity = await db.WorkspaceOverlays
                    .AsTracking()
                    .FirstOrDefaultAsync(x => x.WorkspaceId == request.WorkspaceId && x.Id == request.OverlayId, cancellationToken)
                    .ConfigureAwait(false);

                if (entity is null)
                {
                    return new OverlaySaveResult(false, OverlaySaveStatus.NotFound, FailureReason: "Overlay was not found.");
                }

                if (entity.Revision != request.ExpectedRevision)
                {
                    return new OverlaySaveResult(
                        Succeeded: false,
                        Status: OverlaySaveStatus.ConcurrencyConflict,
                        CurrentRevision: entity.Revision,
                        FailureReason: $"Concurrency conflict: expected revision {request.ExpectedRevision}, but current revision is {entity.Revision}.");
                }

                string targetSlug = requestedSlug ?? entity.Slug;
                if (!string.Equals(targetSlug, entity.Slug, StringComparison.Ordinal))
                {
                    bool slugTaken = await db.WorkspaceOverlays
                        .AnyAsync(x => x.WorkspaceId == request.WorkspaceId && x.Id != request.OverlayId && x.Slug == targetSlug, cancellationToken)
                        .ConfigureAwait(false);
                    if (slugTaken)
                    {
                        return new OverlaySaveResult(
                            false,
                            OverlaySaveStatus.DuplicateSlug,
                            CurrentRevision: entity.Revision,
                            FailureReason: $"An overlay with slug '{targetSlug}' already exists in this workspace.");
                    }
                }

                entity.Name = trimmedName;
                entity.Slug = targetSlug;
                entity.Width = request.Width;
                entity.Height = request.Height;
                entity.ScalingMode = request.ScalingMode;
                entity.Revision += 1;
                entity.DefinitionJson = OverlayJson.SerializeDefinition(prepared.Definition);
                entity.CustomCss = string.IsNullOrEmpty(prepared.CanvasCss) ? null : prepared.CanvasCss;
                entity.ExternalFontUrlsJson = prepared.ExternalFontUrlsJson;
                entity.EditorReferenceAssetId = request.EditorReferenceAssetId;
                entity.UpdatedAtUtc = this._timeProvider.GetUtcNow();

                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                return new OverlaySaveResult(
                    Succeeded: true,
                    Status: OverlaySaveStatus.Succeeded,
                    Overlay: entity,
                    CurrentRevision: entity.Revision,
                    CssDiagnostics: prepared.CssDiagnostics,
                    TemplateDiagnostics: prepared.TemplateDiagnostics);
            }
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<bool> DeleteAsync(
        Guid workspaceId,
        Guid overlayId,
        CancellationToken cancellationToken = default)
    {
        SemaphoreSlim gate = this._workspaceGates.GetOrAdd(workspaceId, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StreamActionsDbContext db = await this._contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                WorkspaceOverlay? entity = await db.WorkspaceOverlays
                    .AsTracking()
                    .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId && x.Id == overlayId, cancellationToken)
                    .ConfigureAwait(false);

                if (entity is null)
                {
                    return false;
                }

                _ = db.WorkspaceOverlays.Remove(entity);
                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return true;
            }
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<OverlaySaveResult> DuplicateAsync(
        Guid workspaceId,
        Guid overlayId,
        string? newName = null,
        CancellationToken cancellationToken = default)
    {
        WorkspaceResourceQuotas quotas = await this.ResolveWorkspaceQuotasAsync(workspaceId, cancellationToken).ConfigureAwait(false);

        SemaphoreSlim gate = this._workspaceGates.GetOrAdd(workspaceId, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StreamActionsDbContext db = await this._contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                WorkspaceOverlay? source = await db.WorkspaceOverlays
                    .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId && x.Id == overlayId, cancellationToken)
                    .ConfigureAwait(false);

                if (source is null)
                {
                    return new OverlaySaveResult(false, OverlaySaveStatus.NotFound, FailureReason: "Source overlay was not found.");
                }

                List<string> existingSlugs = await db.WorkspaceOverlays
                    .Where(x => x.WorkspaceId == workspaceId)
                    .Select(static x => x.Slug)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                if (existingSlugs.Count >= quotas.EffectiveMaxOverlaysPerWorkspace)
                {
                    return new OverlaySaveResult(
                        false,
                        OverlaySaveStatus.OverlayQuotaExceeded,
                        FailureReason: $"Workspace already has {existingSlugs.Count} overlay(s), reaching MaxOverlaysPerWorkspace ({quotas.EffectiveMaxOverlaysPerWorkspace}).");
                }

                OverlayDefinitionDocument sourceDefinition = OverlayJson.DeserializeDefinition(source.DefinitionJson);
                if (sourceDefinition.Components.Count > quotas.EffectiveMaxComponentsPerOverlay)
                {
                    return new OverlaySaveResult(
                        false,
                        OverlaySaveStatus.ComponentQuotaExceeded,
                        FailureReason: $"Source overlay defines {sourceDefinition.Components.Count} components, exceeding MaxComponentsPerOverlay ({quotas.EffectiveMaxComponentsPerOverlay}).");
                }

                string copyName = string.IsNullOrWhiteSpace(newName)
                    ? TrimMax($"{source.Name} (Copy)", 128)
                    : TrimMax(newName.Trim(), 128);
                string baseSlug = string.IsNullOrWhiteSpace(newName)
                    ? $"{source.Slug}-copy"
                    : BuildSlugFromName(copyName);

                HashSet<string> slugSet = new(existingSlugs, StringComparer.Ordinal);
                string uniqueSlug = EnsureUniqueSlug(baseSlug, slugSet);

                // Assign fresh component IDs and re-scope any component CustomCss to the new IDs.
                List<OverlayComponentDefinition> clonedComponents = new(sourceDefinition.Components.Count);
                foreach (OverlayComponentDefinition comp in sourceDefinition.Components)
                {
                    Guid oldId = comp.Id;
                    Guid newId = Guid.CreateVersion7();
                    string? updatedCss = comp.CustomCss;
                    if (!string.IsNullOrEmpty(updatedCss) && oldId != Guid.Empty)
                    {
                        updatedCss = updatedCss.Replace(oldId.ToString("D"), newId.ToString("D"), StringComparison.OrdinalIgnoreCase);
                    }

                    clonedComponents.Add(comp with
                    {
                        Id = newId,
                        CustomCss = updatedCss,
                    });
                }

                OverlayDefinitionDocument clonedDefinition = sourceDefinition with
                {
                    Components = clonedComponents.AsReadOnly(),
                };

                DateTimeOffset now = this._timeProvider.GetUtcNow();
                WorkspaceOverlay duplicate = new()
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    Name = copyName,
                    Slug = uniqueSlug,
                    Width = source.Width,
                    Height = source.Height,
                    ScalingMode = source.ScalingMode,
                    Revision = 1,
                    DefinitionJson = OverlayJson.SerializeDefinition(clonedDefinition),
                    CustomCss = source.CustomCss,
                    ExternalFontUrlsJson = source.ExternalFontUrlsJson,
                    EditorReferenceAssetId = source.EditorReferenceAssetId,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now,
                };

                _ = db.WorkspaceOverlays.Add(duplicate);
                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                return new OverlaySaveResult(
                    Succeeded: true,
                    Status: OverlaySaveStatus.Succeeded,
                    Overlay: duplicate,
                    CurrentRevision: duplicate.Revision);
            }
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<string> ExportJsonAsync(
        Guid workspaceId,
        Guid overlayId,
        CancellationToken cancellationToken = default)
    {
        WorkspaceOverlay overlay = await this.GetByIdAsync(workspaceId, overlayId, cancellationToken).ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"Overlay '{overlayId}' was not found in workspace '{workspaceId}'.");

        IReadOnlyList<string>? externalFontUrls = null;
        if (!string.IsNullOrWhiteSpace(overlay.ExternalFontUrlsJson))
        {
            externalFontUrls = JsonSerializer.Deserialize<List<string>>(overlay.ExternalFontUrlsJson, OverlayJson.Default);
        }

        OverlayExportDocument exportDoc = new()
        {
            FormatVersion = 1,
            Name = overlay.Name,
            Slug = overlay.Slug,
            Width = overlay.Width,
            Height = overlay.Height,
            ScalingMode = overlay.ScalingMode,
            Definition = OverlayJson.DeserializeDefinition(overlay.DefinitionJson),
            CustomCss = overlay.CustomCss,
            ExternalFontUrls = externalFontUrls,
            EditorReferenceAssetId = overlay.EditorReferenceAssetId,
        };

        return JsonSerializer.Serialize(exportDoc, OverlayJson.Default);
    }

    /// <inheritdoc/>
    public async ValueTask<OverlaySaveResult> ImportJsonAsync(
        Guid workspaceId,
        string json,
        string? slugOverride = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new OverlaySaveResult(false, OverlaySaveStatus.InvalidInput, FailureReason: "Import JSON payload cannot be empty.");
        }

        OverlayExportDocument? exportDoc;
        try
        {
            exportDoc = JsonSerializer.Deserialize<OverlayExportDocument>(json, OverlayJson.Default);
        }
        catch (JsonException ex)
        {
            return new OverlaySaveResult(false, OverlaySaveStatus.InvalidInput, FailureReason: $"Invalid overlay export JSON: {ex.Message}");
        }

        if (exportDoc is null || string.IsNullOrWhiteSpace(exportDoc.Name))
        {
            return new OverlaySaveResult(false, OverlaySaveStatus.InvalidInput, FailureReason: "Imported overlay document is missing a valid name.");
        }

        string effectiveSlug = !string.IsNullOrWhiteSpace(slugOverride)
            ? slugOverride
            : exportDoc.Slug;

        bool allowExternalFonts = exportDoc.ExternalFontUrls is { Count: > 0 };

        return await this.CreateAsync(
            new OverlayCreateRequest(
                WorkspaceId: workspaceId,
                Name: exportDoc.Name,
                Slug: effectiveSlug,
                Width: exportDoc.Width,
                Height: exportDoc.Height,
                ScalingMode: exportDoc.ScalingMode,
                Definition: exportDoc.Definition,
                CustomCss: exportDoc.CustomCss,
                ExternalFontUrls: exportDoc.ExternalFontUrls,
                EditorReferenceAssetId: exportDoc.EditorReferenceAssetId,
                AllowExternalFonts: allowExternalFonts),
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<OverlayMediaReference>> GetReferencingOverlaysAsync(
        Guid workspaceId,
        Guid mediaAssetId,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty || mediaAssetId == Guid.Empty)
        {
            return [];
        }

        StreamActionsDbContext db = await this._contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<WorkspaceOverlay> overlays = await db.WorkspaceOverlays
                .Where(x => x.WorkspaceId == workspaceId)
                .OrderBy(static x => x.Name)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            List<OverlayMediaReference> references = [];
            string assetIdText = mediaAssetId.ToString("D");

            foreach (WorkspaceOverlay overlay in overlays)
            {
                if (IsAssetReferencedByOverlay(overlay, mediaAssetId, assetIdText))
                {
                    references.Add(new OverlayMediaReference(overlay.Id, overlay.Name));
                }
            }

            return references.AsReadOnly();
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (SemaphoreSlim gate in this._workspaceGates.Values)
        {
            gate.Dispose();
        }

        this._workspaceGates.Clear();
    }

    /// <summary>
    /// Sanitizes canvas CSS, component-scoped CSS, external font URLs, and validates component AST templates.
    /// </summary>
    /// <param name="definition">The raw overlay definition document.</param>
    /// <param name="customCss">The raw canvas-wide custom CSS.</param>
    /// <param name="externalFontUrls">Optional external font URL list.</param>
    /// <param name="allowExternalFonts">Whether allowlisted external font origins are permitted.</param>
    /// <returns>The sanitized payload and collected diagnostics.</returns>
    private PreparedOverlayPayload PreparePayload(
        OverlayDefinitionDocument definition,
        string? customCss,
        IReadOnlyList<string>? externalFontUrls,
        bool allowExternalFonts)
    {
        List<string> cssDiagnostics = [];
        List<TemplateDiagnostic> templateDiagnostics = [];

        CssSanitizationResult canvasCssResult = this._cssSanitizer.SanitizeCanvasCss(customCss, allowExternalFonts);
        cssDiagnostics.AddRange(canvasCssResult.BlockedDiagnostics);

        List<OverlayComponentDefinition> sanitizedComponents = new(definition.Components.Count);
        foreach (OverlayComponentDefinition component in definition.Components)
        {
            Guid componentId = component.Id == Guid.Empty ? Guid.CreateVersion7() : component.Id;

            CssSanitizationResult compCssResult = this._cssSanitizer.SanitizeAndScopeComponentCss(
                componentId,
                component.CustomCss,
                allowExternalFonts);
            cssDiagnostics.AddRange(compCssResult.BlockedDiagnostics);

            IReadOnlySet<string>? allowedVariables = this.ResolveAllowedVariables(component.ComponentType);
            if (!string.IsNullOrEmpty(component.TextTemplate))
            {
                TemplateParseResult parsed = TemplateParser.ParseOverlayTemplate(component.TextTemplate, allowedVariables);
                templateDiagnostics.AddRange(parsed.Diagnostics);
            }

            foreach (OverlayVariationRule variation in component.Variations)
            {
                if (!string.IsNullOrEmpty(variation.TextTemplate))
                {
                    TemplateParseResult parsedVariation = TemplateParser.ParseOverlayTemplate(variation.TextTemplate, allowedVariables);
                    templateDiagnostics.AddRange(parsedVariation.Diagnostics);
                }
            }

            sanitizedComponents.Add(component with
            {
                Id = componentId,
                CustomCss = string.IsNullOrEmpty(compCssResult.SanitizedCss) ? null : compCssResult.SanitizedCss,
            });
        }

        string? serializedFonts = SanitizeExternalFontUrls(externalFontUrls, allowExternalFonts);

        OverlayDefinitionDocument sanitizedDocument = definition with
        {
            Components = sanitizedComponents.AsReadOnly(),
        };

        return new PreparedOverlayPayload(
            sanitizedDocument,
            canvasCssResult.SanitizedCss,
            serializedFonts,
            cssDiagnostics.AsReadOnly(),
            templateDiagnostics.AsReadOnly());
    }

    /// <summary>
    /// Resolves allowed scoped variable names for <paramref name="componentType"/> from <see cref="_componentCatalog"/>.
    /// </summary>
    /// <param name="componentType">The component type identifier.</param>
    /// <returns>A case-insensitive variable name set, or <see langword="null"/> if the component is unknown or defines no variable list.</returns>
    private HashSet<string>? ResolveAllowedVariables(string componentType)
    {
        OverlayComponentDescriptor? descriptor = this._componentCatalog.GetById(componentType);
        return descriptor?.SupportedVariables is not { Count: > 0 } vars
            ? null
            : new HashSet<string>(vars.Select(static v => v.Name), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Resolves effective workspace resource quotas via <see cref="IPermissionService.GetEffectiveResourceQuotasAsync"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The resolved <see cref="WorkspaceResourceQuotas"/>.</returns>
    private async ValueTask<WorkspaceResourceQuotas> ResolveWorkspaceQuotasAsync(
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        if (this._permissionServiceOverride is not null)
        {
            return await this._permissionServiceOverride
                .GetEffectiveResourceQuotasAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);
        }

        if (this._scopeFactory is not null)
        {
            AsyncServiceScope scope = this._scopeFactory.CreateAsyncScope();
            await using (scope.ConfigureAwait(false))
            {
                IPermissionService? permissionService = scope.ServiceProvider.GetService<IPermissionService>();
                if (permissionService is not null)
                {
                    return await permissionService
                        .GetEffectiveResourceQuotasAsync(workspaceId, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }

        return WorkspaceResourceQuotas.DefaultBaseline;
    }

    /// <summary>
    /// Filters and serializes allowlisted external font URLs when <paramref name="allowExternalFonts"/> is enabled.
    /// </summary>
    /// <param name="externalFontUrls">The candidate font URLs.</param>
    /// <param name="allowExternalFonts">Whether external fonts are allowed.</param>
    /// <returns>Serialized JSON array string, or <see langword="null"/> when empty or disallowed.</returns>
    private static string? SanitizeExternalFontUrls(IReadOnlyList<string>? externalFontUrls, bool allowExternalFonts)
    {
        if (!allowExternalFonts || externalFontUrls is null || externalFontUrls.Count == 0)
        {
            return null;
        }

        List<string> allowed = [];
        foreach (string rawUrl in externalFontUrls)
        {
            if (string.IsNullOrWhiteSpace(rawUrl))
            {
                continue;
            }

            if (Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out Uri? uri)
                && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                && _allowedExternalFontHosts.Contains(uri.Host)
                && string.IsNullOrEmpty(uri.UserInfo))
            {
                allowed.Add(uri.AbsoluteUri);
            }
        }

        return allowed.Count == 0 ? null : JsonSerializer.Serialize(allowed, OverlayJson.Default);
    }

    /// <summary>
    /// Checks whether <paramref name="overlay"/> references <paramref name="mediaAssetId"/> in editor reference, components, variations, or CSS.
    /// </summary>
    /// <param name="overlay">The overlay entity to inspect.</param>
    /// <param name="mediaAssetId">The target media asset identifier.</param>
    /// <param name="assetIdText">Preformatted <c>D</c>-format string of <paramref name="mediaAssetId"/>.</param>
    /// <returns><see langword="true"/> if referenced; otherwise <see langword="false"/>.</returns>
    private static bool IsAssetReferencedByOverlay(
        WorkspaceOverlay overlay,
        Guid mediaAssetId,
        string assetIdText)
    {
        if (overlay.EditorReferenceAssetId == mediaAssetId)
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(overlay.CustomCss)
            && overlay.CustomCss.Contains(assetIdText, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        OverlayDefinitionDocument doc;
        try
        {
            doc = OverlayJson.DeserializeDefinition(overlay.DefinitionJson);
        }
        catch (JsonException)
        {
            return overlay.DefinitionJson.Contains(assetIdText, StringComparison.OrdinalIgnoreCase);
        }

        foreach (OverlayComponentDefinition component in doc.Components)
        {
            if (!string.IsNullOrWhiteSpace(component.CustomCss)
                && component.CustomCss.Contains(assetIdText, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            foreach (OverlayVariationRule variation in component.Variations)
            {
                if (variation.MediaAssetId == mediaAssetId || variation.AudioAssetId == mediaAssetId)
                {
                    return true;
                }
            }

            if (ConfigJsonContainsAssetId(component.ConfigJson, mediaAssetId, assetIdText))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Recursively scans a component <c>ConfigJson</c> payload for exact or embedded references to <paramref name="mediaAssetId"/>.
    /// </summary>
    /// <param name="configJson">The component JSON configuration.</param>
    /// <param name="mediaAssetId">The media asset identifier.</param>
    /// <param name="assetIdText">Preformatted <c>D</c>-format string of <paramref name="mediaAssetId"/>.</param>
    /// <returns><see langword="true"/> if a reference exists; otherwise <see langword="false"/>.</returns>
    private static bool ConfigJsonContainsAssetId(string? configJson, Guid mediaAssetId, string assetIdText)
    {
        if (string.IsNullOrWhiteSpace(configJson))
        {
            return false;
        }

        try
        {
            using JsonDocument jsonDoc = JsonDocument.Parse(configJson);
            return JsonElementContainsAssetId(jsonDoc.RootElement, mediaAssetId, assetIdText);
        }
        catch (JsonException)
        {
            return configJson.Contains(assetIdText, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// Recursively inspects a <see cref="JsonElement"/> for a matching <see cref="Guid"/> string value.
    /// </summary>
    /// <param name="element">The JSON element to inspect.</param>
    /// <param name="mediaAssetId">The media asset identifier.</param>
    /// <param name="assetIdText">Preformatted <c>D</c>-format string of <paramref name="mediaAssetId"/>.</param>
    /// <returns><see langword="true"/> if found; otherwise <see langword="false"/>.</returns>
    private static bool JsonElementContainsAssetId(JsonElement element, Guid mediaAssetId, string assetIdText)
    {
        if (element.ValueKind == JsonValueKind.String)
        {
            string? str = element.GetString();
            return !string.IsNullOrEmpty(str) && ((Guid.TryParse(str, out Guid parsed) && parsed == mediaAssetId)
                || str.Contains(assetIdText, StringComparison.OrdinalIgnoreCase));
        }

        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty property in element.EnumerateObject())
            {
                if (JsonElementContainsAssetId(property.Value, mediaAssetId, assetIdText))
                {
                    return true;
                }
            }

            return false;
        }

        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in element.EnumerateArray())
            {
                if (JsonElementContainsAssetId(item, mediaAssetId, assetIdText))
                {
                    return true;
                }
            }

            return false;
        }

        return false;
    }

    /// <summary>
    /// Checks whether canvas dimensions fall within <c>1..7680</c> x <c>1..4320</c>.
    /// </summary>
    /// <param name="width">Canvas width in pixels.</param>
    /// <param name="height">Canvas height in pixels.</param>
    /// <returns><see langword="true"/> if valid; otherwise <see langword="false"/>.</returns>
    private static bool AreDimensionsValid(int width, int height) =>
        width is >= MinCanvasDimension and <= MaxCanvasWidth
        && height is >= MinCanvasDimension and <= MaxCanvasHeight;

    /// <summary>
    /// Generates a normalized URL slug from an overlay display name.
    /// </summary>
    /// <param name="name">The overlay display name.</param>
    /// <returns>The normalized slug, falling back to <c>overlay</c> if no alphanumeric characters exist.</returns>
    private static string BuildSlugFromName(string name)
    {
        string normalized = NormalizeSlug(name);
        return string.IsNullOrEmpty(normalized) ? "overlay" : normalized;
    }

    /// <summary>
    /// Normalizes an input slug string to lowercase ASCII kebab-case (<c>[a-z0-9-]</c>, max 128 characters).
    /// </summary>
    /// <param name="rawSlug">The candidate slug.</param>
    /// <returns>The normalized slug, or <see cref="string.Empty"/> when empty after normalization.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Overlay URL slugs are normalized to lowercase kebab-case.")]
    private static string NormalizeSlug(string rawSlug)
    {
        if (string.IsNullOrWhiteSpace(rawSlug))
        {
            return string.Empty;
        }

        string lower = rawSlug.Trim().ToLowerInvariant();
        StringBuilder sb = new(lower.Length);
        bool previousHyphen = false;

        foreach (char c in lower)
        {
            if (c is (>= 'a' and <= 'z') or (>= '0' and <= '9'))
            {
                _ = sb.Append(c);
                previousHyphen = false;
            }
            else if (!previousHyphen && sb.Length > 0)
            {
                _ = sb.Append('-');
                previousHyphen = true;
            }
        }

        string result = sb.ToString().Trim('-');
        return TrimMax(result, 128).TrimEnd('-');
    }

    /// <summary>
    /// Appends numeric suffixes (<c>-2</c>, <c>-3</c>, ...) until <paramref name="baseSlug"/> is unique in <paramref name="existingSlugs"/>.
    /// </summary>
    /// <param name="baseSlug">The base slug.</param>
    /// <param name="existingSlugs">Existing slugs in the workspace.</param>
    /// <returns>A unique slug within 128 characters.</returns>
    private static string EnsureUniqueSlug(string baseSlug, HashSet<string> existingSlugs)
    {
        string candidate = TrimMax(baseSlug, 128).TrimEnd('-');
        if (string.IsNullOrEmpty(candidate))
        {
            candidate = "overlay-copy";
        }

        if (!existingSlugs.Contains(candidate))
        {
            return candidate;
        }

        int suffix = 2;
        while (true)
        {
            string suffixText = $"-{suffix}";
            int maxPrefixLength = Math.Max(1, 128 - suffixText.Length);
            string prefix = TrimMax(candidate, maxPrefixLength).TrimEnd('-');
            string withSuffix = $"{prefix}{suffixText}";
            if (!existingSlugs.Contains(withSuffix))
            {
                return withSuffix;
            }

            suffix++;
        }
    }

    /// <summary>
    /// Truncates <paramref name="value"/> to at most <paramref name="maxLength"/> characters.
    /// </summary>
    /// <param name="value">The string to truncate.</param>
    /// <param name="maxLength">Maximum length.</param>
    /// <returns>The truncated string.</returns>
    private static string TrimMax(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];

    /// <summary>
    /// Internal container for sanitized overlay definition, CSS, fonts, and diagnostics.
    /// </summary>
    private readonly record struct PreparedOverlayPayload(
        OverlayDefinitionDocument Definition,
        string CanvasCss,
        string? ExternalFontUrlsJson,
        IReadOnlyList<string> CssDiagnostics,
        IReadOnlyList<TemplateDiagnostic> TemplateDiagnostics);
}
