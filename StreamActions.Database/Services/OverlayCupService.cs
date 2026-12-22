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
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Common;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Overlays;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace StreamActions.Database.Services;

/// <summary>
/// Persisted EF Core implementation of <see cref="IOverlayCupService"/> managing bounded Bits Cup rigid-body state,
/// strict token visual validation (Media VFS assets or registered provider icon keys only), test isolation, and live broadcasts.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="OverlayCupService"/> class.
/// </para>
/// </remarks>
/// <param name="contextFactory">Database context factory.</param>
/// <param name="iconRegistry">Optional provider icon key registry; defaults to built-in icons when omitted.</param>
/// <param name="eventBus">Optional event bus for broadcasting live cup updates.</param>
/// <param name="timeProvider">Optional time provider.</param>
/// <param name="logger">Optional logger instance.</param>
public sealed partial class OverlayCupService(
    IDbContextFactory<StreamActionsDbContext> contextFactory,
    IOverlayCupIconRegistry? iconRegistry = null,
    IEventBus? eventBus = null,
    TimeProvider? timeProvider = null,
    ILogger<OverlayCupService>? logger = null) : IOverlayCupService, IDisposable
{
    /// <summary>
    /// Default maximum rigid bodies persisted per cup.
    /// </summary>
    public const int DefaultMaxActiveBodies = 150;

    /// <summary>
    /// Default maximum tokens accepted in a single drop request.
    /// </summary>
    public const int DefaultMaxTokensPerDrop = 50;

    /// <summary>
    /// Supported built-in container geometry preset identifiers.
    /// </summary>
    private static readonly HashSet<string> _allowedContainerPresets = new(StringComparer.OrdinalIgnoreCase)
    {
        "glass",
        "cup",
        "jar",
        "pint",
    };

    /// <summary>
    /// Database context factory.
    /// </summary>
    private readonly IDbContextFactory<StreamActionsDbContext> _contextFactory =
        contextFactory ?? throw new ArgumentNullException(nameof(contextFactory));

    /// <summary>
    /// Registry validating built-in and cached platform provider icon keys.
    /// </summary>
    private readonly IOverlayCupIconRegistry _iconRegistry = iconRegistry ?? new OverlayCupIconRegistry();

    /// <summary>
    /// Optional event bus publishing <see cref="OverlayCupUpdatedEvent"/>.
    /// </summary>
    private readonly IEventBus? _eventBus = eventBus;

    /// <summary>
    /// Time provider supplying UTC timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <summary>
    /// Logger for cup state persistence and validation diagnostics.
    /// </summary>
    private readonly ILogger<OverlayCupService> _logger = logger ?? NullLogger<OverlayCupService>.Instance;

    /// <summary>
    /// Serializes per-workspace cup mutations to prevent lost token updates under concurrent drops.
    /// </summary>
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    /// <inheritdoc/>
    public async ValueTask<CupDropResult> DropTokensAsync(
        CupDropRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.WorkspaceId == Guid.Empty)
        {
            return Reject(Guid.Empty, string.Empty, request.IsTest, "WorkspaceId cannot be empty.");
        }

        if (string.IsNullOrWhiteSpace(request.CupSlugOrId))
        {
            return Reject(Guid.Empty, string.Empty, request.IsTest, "CupSlugOrId is required.");
        }

        if (request.Tokens is null || request.Tokens.Count == 0)
        {
            return Reject(Guid.Empty, NormalizeCupSlug(request.CupSlugOrId), request.IsTest, "At least one token visual is required.");
        }

        await this._writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StreamActionsDbContext db = await this._contextFactory
                .CreateDbContextAsync(cancellationToken)
                .ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {

                WorkspaceOverlayCupState? existing = await FindCupAsync(
                    db,
                    request.WorkspaceId,
                    request.CupSlugOrId,
                    asTracking: !request.IsTest,
                    cancellationToken).ConfigureAwait(false);

                string effectiveSlug = existing?.CupSlug ?? NormalizeCupSlug(request.CupSlugOrId);
                if (!IsValidCupSlug(effectiveSlug))
                {
                    return Reject(existing?.Id ?? Guid.Empty, effectiveSlug, request.IsTest, "Cup slug contains invalid characters.");
                }

                int maxPerDrop = Math.Clamp(
                    request.MaxTokensPerDropOverride ?? existing?.MaxTokensPerDrop ?? DefaultMaxTokensPerDrop,
                    1,
                    250);
                int maxActiveBodies = Math.Clamp(existing?.MaxActiveBodies ?? DefaultMaxActiveBodies, 1, 500);
                CupOverflowBehavior overflowBehavior = existing?.OverflowBehavior ?? CupOverflowBehavior.SpillOver;
                Guid? overlayId = existing?.OverlayId;

                int candidateCount = Math.Min(request.Tokens.Count, maxPerDrop);
                Dictionary<Guid, WorkspaceMediaAsset> loadedAssets = await LoadRequestedMediaAssetsAsync(
                        db,
                        request.WorkspaceId,
                        request.Tokens,
                        candidateCount,
                        cancellationToken)
                    .ConfigureAwait(false);

                DateTimeOffset now = this._timeProvider.GetUtcNow();
                List<CupTokenState> resolvedTokens = new(candidateCount);

                for (int i = 0; i < candidateCount; i++)
                {
                    CupTokenVisual visual = request.Tokens[i];
                    if (!this.TryResolveValidatedVisual(
                        request.WorkspaceId,
                        overlayId,
                        visual,
                        loadedAssets,
                        now,
                        out CupTokenState? tokenState,
                        out string? rejectionReason))
                    {
                        return Reject(existing?.Id ?? Guid.Empty, effectiveSlug, request.IsTest, rejectionReason!);
                    }

                    resolvedTokens.Add(tokenState!);
                }

                List<CupTokenState> existingTokens = DeserializeTokensSafe(existing?.TokensJson);

                if (request.IsTest)
                {
                    List<CupTokenState> simulatedTokens = [.. existingTokens, .. resolvedTokens];
                    ApplyBodyCap(simulatedTokens, maxActiveBodies, overflowBehavior);

                    CupStateSnapshot testSnapshot = new(
                        CupId: existing?.Id ?? Guid.Empty,
                        WorkspaceId: request.WorkspaceId,
                        CupSlug: effectiveSlug,
                        OverlayId: overlayId,
                        ComponentId: existing?.ComponentId,
                        MaxActiveBodies: maxActiveBodies,
                        MaxTokensPerDrop: existing?.MaxTokensPerDrop ?? DefaultMaxTokensPerDrop,
                        OverflowBehavior: overflowBehavior,
                        ContainerPreset: existing?.ContainerPreset ?? "pint",
                        BackgroundAssetId: existing?.BackgroundAssetId,
                        ForegroundAssetId: existing?.ForegroundAssetId,
                        ActiveTokens: simulatedTokens.AsReadOnly(),
                        UpdatedAtUtc: now);

                    await this.PublishCupUpdatedAsync(
                        testSnapshot,
                        resolvedTokens.AsReadOnly(),
                        isCleared: false,
                        isTest: true,
                        now,
                        cancellationToken).ConfigureAwait(false);

                    return new CupDropResult(
                        Accepted: true,
                        CupId: testSnapshot.CupId,
                        CupSlug: effectiveSlug,
                        DroppedCount: resolvedTokens.Count,
                        ActiveBodyCount: simulatedTokens.Count,
                        IsTest: true,
                        DroppedTokens: resolvedTokens.AsReadOnly());
                }

                if (existing is null)
                {
                    existing = new WorkspaceOverlayCupState
                    {
                        Id = Guid.CreateVersion7(),
                        WorkspaceId = request.WorkspaceId,
                        CupSlug = effectiveSlug,
                        MaxActiveBodies = DefaultMaxActiveBodies,
                        MaxTokensPerDrop = DefaultMaxTokensPerDrop,
                        OverflowBehavior = CupOverflowBehavior.SpillOver,
                        ContainerPreset = "pint",
                        TokensJson = "[]",
                        UpdatedAtUtc = now,
                    };
                    _ = db.WorkspaceOverlayCupStates.Add(existing);
                }

                existingTokens.AddRange(resolvedTokens);
                ApplyBodyCap(existingTokens, existing.MaxActiveBodies, existing.OverflowBehavior);

                existing.TokensJson = JsonSerializer.Serialize(existingTokens, OverlayJson.Default);
                existing.UpdatedAtUtc = now;

                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                CupStateSnapshot snapshot = ToSnapshot(existing, existingTokens);
                await this.PublishCupUpdatedAsync(
                    snapshot,
                    resolvedTokens.AsReadOnly(),
                    isCleared: false,
                    isTest: false,
                    now,
                    cancellationToken).ConfigureAwait(false);

                return new CupDropResult(
                    Accepted: true,
                    CupId: snapshot.CupId,
                    CupSlug: snapshot.CupSlug,
                    DroppedCount: resolvedTokens.Count,
                    ActiveBodyCount: snapshot.ActiveTokens.Count,
                    IsTest: false,
                    DroppedTokens: resolvedTokens.AsReadOnly());
            }
        }
        finally
        {
            _ = this._writeLock.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<CupStateSnapshot?> GetCupStateAsync(
        Guid workspaceId,
        string cupSlugOrId,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty || string.IsNullOrWhiteSpace(cupSlugOrId))
        {
            return null;
        }

        StreamActionsDbContext db = await this._contextFactory
            .CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceOverlayCupState? entity = await FindCupAsync(db, workspaceId, cupSlugOrId, asTracking: false, cancellationToken)
                .ConfigureAwait(false);
            return entity is null ? null : ToSnapshot(entity, DeserializeTokensSafe(entity.TokensJson));
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<CupStateSnapshot>> ListCupsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            return [];
        }

        StreamActionsDbContext db = await this._contextFactory
            .CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<WorkspaceOverlayCupState> entities = await db.WorkspaceOverlayCupStates
                .Where(x => x.WorkspaceId == workspaceId)
                .OrderBy(static x => x.CupSlug)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return [.. entities.Select(static e => ToSnapshot(e, DeserializeTokensSafe(e.TokensJson)))];
        }
    }

    /// <inheritdoc/>
    public async ValueTask<CupStateSnapshot> ConfigureCupAsync(
        CupConfigureRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.WorkspaceId == Guid.Empty)
        {
            throw new ArgumentException("WorkspaceId cannot be empty.", nameof(request));
        }

        if (string.IsNullOrWhiteSpace(request.CupSlugOrId))
        {
            throw new ArgumentException("CupSlugOrId is required.", nameof(request));
        }

        await this._writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StreamActionsDbContext db = await this._contextFactory
                .CreateDbContextAsync(cancellationToken)
                .ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {

                if (request.BackgroundAssetId is Guid bgAssetId && bgAssetId != Guid.Empty)
                {
                    bool bgExists = await db.WorkspaceMediaAssets
                        .AnyAsync(x => x.WorkspaceId == request.WorkspaceId && x.Id == bgAssetId, cancellationToken)
                        .ConfigureAwait(false);
                    if (!bgExists)
                    {
                        throw new ArgumentException($"Background MediaAssetId '{bgAssetId}' was not found in workspace.", nameof(request));
                    }
                }

                if (request.ForegroundAssetId is Guid fgAssetId && fgAssetId != Guid.Empty)
                {
                    bool fgExists = await db.WorkspaceMediaAssets
                        .AnyAsync(x => x.WorkspaceId == request.WorkspaceId && x.Id == fgAssetId, cancellationToken)
                        .ConfigureAwait(false);
                    if (!fgExists)
                    {
                        throw new ArgumentException($"Foreground MediaAssetId '{fgAssetId}' was not found in workspace.", nameof(request));
                    }
                }

                WorkspaceOverlayCupState? entity = await FindCupAsync(
                    db,
                    request.WorkspaceId,
                    request.CupSlugOrId,
                    asTracking: true,
                    cancellationToken).ConfigureAwait(false);

                DateTimeOffset now = this._timeProvider.GetUtcNow();
                if (entity is null)
                {
                    string slug = NormalizeCupSlug(request.CupSlugOrId);
                    if (!IsValidCupSlug(slug))
                    {
                        throw new ArgumentException($"Cup slug '{request.CupSlugOrId}' is invalid.", nameof(request));
                    }

                    entity = new WorkspaceOverlayCupState
                    {
                        Id = Guid.CreateVersion7(),
                        WorkspaceId = request.WorkspaceId,
                        CupSlug = slug,
                        TokensJson = "[]",
                    };
                    _ = db.WorkspaceOverlayCupStates.Add(entity);
                }

                if (request.OverlayId.HasValue)
                {
                    entity.OverlayId = request.OverlayId.Value == Guid.Empty ? null : request.OverlayId.Value;
                }

                if (request.ComponentId.HasValue)
                {
                    entity.ComponentId = request.ComponentId.Value == Guid.Empty ? null : request.ComponentId.Value;
                }

                if (request.MaxActiveBodies.HasValue)
                {
                    entity.MaxActiveBodies = Math.Clamp(request.MaxActiveBodies.Value, 1, 500);
                }

                if (request.MaxTokensPerDrop.HasValue)
                {
                    entity.MaxTokensPerDrop = Math.Clamp(request.MaxTokensPerDrop.Value, 1, 250);
                }

                if (request.OverflowBehavior.HasValue)
                {
                    entity.OverflowBehavior = request.OverflowBehavior.Value;
                }

                if (!string.IsNullOrWhiteSpace(request.ContainerPreset))
                {
                    entity.ContainerPreset = NormalizeContainerPreset(request.ContainerPreset);
                }

                if (request.BackgroundAssetId.HasValue)
                {
                    entity.BackgroundAssetId = request.BackgroundAssetId.Value == Guid.Empty ? null : request.BackgroundAssetId.Value;
                }

                if (request.ForegroundAssetId.HasValue)
                {
                    entity.ForegroundAssetId = request.ForegroundAssetId.Value == Guid.Empty ? null : request.ForegroundAssetId.Value;
                }

                List<CupTokenState> tokens = DeserializeTokensSafe(entity.TokensJson);
                ApplyBodyCap(tokens, entity.MaxActiveBodies, entity.OverflowBehavior);
                entity.TokensJson = JsonSerializer.Serialize(tokens, OverlayJson.Default);
                entity.UpdatedAtUtc = now;

                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                CupStateSnapshot snapshot = ToSnapshot(entity, tokens);
                await this.PublishCupUpdatedAsync(
                    snapshot,
                    addedTokens: [],
                    isCleared: false,
                    isTest: false,
                    now,
                    cancellationToken).ConfigureAwait(false);

                return snapshot;
            }
        }
        finally
        {
            _ = this._writeLock.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<CupStateSnapshot?> ClearCupAsync(
        Guid workspaceId,
        string cupSlugOrId,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty || string.IsNullOrWhiteSpace(cupSlugOrId))
        {
            return null;
        }

        await this._writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StreamActionsDbContext db = await this._contextFactory
                .CreateDbContextAsync(cancellationToken)
                .ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                WorkspaceOverlayCupState? entity = await FindCupAsync(
                    db,
                    workspaceId,
                    cupSlugOrId,
                    asTracking: true,
                    cancellationToken).ConfigureAwait(false);

                if (entity is null)
                {
                    return null;
                }

                DateTimeOffset now = this._timeProvider.GetUtcNow();
                entity.TokensJson = "[]";
                entity.UpdatedAtUtc = now;

                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                CupStateSnapshot snapshot = ToSnapshot(entity, []);
                await this.PublishCupUpdatedAsync(
                    snapshot,
                    addedTokens: [],
                    isCleared: true,
                    isTest: false,
                    now,
                    cancellationToken).ConfigureAwait(false);

                return snapshot;
            }
        }
        finally
        {
            _ = this._writeLock.Release();
        }
    }

    /// <inheritdoc/>
    public void Dispose() => this._writeLock.Dispose();

    /// <summary>
    /// Validates a single <see cref="CupTokenVisual"/> against workspace-owned <see cref="WorkspaceMediaAsset"/> records
    /// or registered <see cref="IOverlayCupIconRegistry"/> keys, rejecting all arbitrary external URLs.
    /// </summary>
    private bool TryResolveValidatedVisual(
        Guid workspaceId,
        Guid? overlayId,
        CupTokenVisual visual,
        Dictionary<Guid, WorkspaceMediaAsset> loadedAssets,
        DateTimeOffset now,
        out CupTokenState? state,
        out string? rejectionReason)
    {
        state = null;
        rejectionReason = null;

        if (!string.IsNullOrWhiteSpace(visual.ProviderIconKey)
            && OverlayCupIconRegistry.LooksLikeUnsafeOrExternalUrl(visual.ProviderIconKey))
        {
            rejectionReason = "External or arbitrary image URLs are forbidden; specify a workspace MediaAssetId or registered ProviderIconKey.";
            return false;
        }

        string? validatedTint = null;
        if (!string.IsNullOrWhiteSpace(visual.TintColor))
        {
            string trimmedTint = visual.TintColor.Trim();
            if (!Util.IsValidHexColor(trimmedTint))
            {
                rejectionReason = $"TintColor '{trimmedTint}' must be a valid hex color.";
                return false;
            }

            validatedTint = trimmedTint;
        }

        int sizePx = Math.Clamp(visual.SizePx ?? 32, 12, 128);
        string? label = string.IsNullOrWhiteSpace(visual.Label) ? null : visual.Label.Trim();

        if (visual.MediaAssetId is Guid assetId && assetId != Guid.Empty)
        {
            if (!loadedAssets.TryGetValue(assetId, out WorkspaceMediaAsset? asset) || asset.WorkspaceId != workspaceId)
            {
                rejectionReason = $"MediaAssetId '{assetId}' does not exist in workspace '{workspaceId}'.";
                return false;
            }

            string resolvedUrl = overlayId is Guid ovId
                ? $"/overlay/{ovId:D}/media/{assetId:D}"
                : $"/api/workspaces/{workspaceId:D}/media/{assetId:D}";

            state = new CupTokenState(
                Id: Guid.CreateVersion7(),
                MediaAssetId: assetId,
                ProviderIconKey: null,
                ResolvedImageUrl: resolvedUrl,
                Label: label ?? asset.DisplayName,
                SizePx: sizePx,
                TintColor: validatedTint,
                DroppedAtUtc: now);
            return true;
        }

        if (!string.IsNullOrWhiteSpace(visual.ProviderIconKey))
        {
            string key = visual.ProviderIconKey.Trim();
            if (!this._iconRegistry.TryResolveIcon(key, out string? resolvedIconUrl) || string.IsNullOrWhiteSpace(resolvedIconUrl))
            {
                rejectionReason = $"ProviderIconKey '{key}' is not a recognized built-in or cached provider icon.";
                return false;
            }

            state = new CupTokenState(
                Id: Guid.CreateVersion7(),
                MediaAssetId: null,
                ProviderIconKey: key,
                ResolvedImageUrl: resolvedIconUrl,
                Label: label,
                SizePx: sizePx,
                TintColor: validatedTint,
                DroppedAtUtc: now);
            return true;
        }

        rejectionReason = "Each cup token must specify either a valid workspace MediaAssetId or a registered ProviderIconKey.";
        return false;
    }

    /// <summary>
    /// Preloads all <see cref="WorkspaceMediaAsset"/> records referenced by the drop request in a single query.
    /// </summary>
    private static async ValueTask<Dictionary<Guid, WorkspaceMediaAsset>> LoadRequestedMediaAssetsAsync(
        StreamActionsDbContext db,
        Guid workspaceId,
        IReadOnlyList<CupTokenVisual> tokens,
        int count,
        CancellationToken cancellationToken)
    {
        HashSet<Guid> assetIds = [];
        for (int i = 0; i < count; i++)
        {
            if (tokens[i].MediaAssetId is Guid id && id != Guid.Empty)
            {
                _ = assetIds.Add(id);
            }
        }

        if (assetIds.Count == 0)
        {
            return [];
        }

        List<WorkspaceMediaAsset> assets = await db.WorkspaceMediaAssets
            .Where(x => x.WorkspaceId == workspaceId && assetIds.Contains(x.Id))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return assets.ToDictionary(static a => a.Id);
    }

    /// <summary>
    /// Publishes an <see cref="OverlayCupUpdatedEvent"/> on the configured <see cref="IEventBus"/>.
    /// </summary>
    private async ValueTask PublishCupUpdatedAsync(
        CupStateSnapshot snapshot,
        IReadOnlyList<CupTokenState> addedTokens,
        bool isCleared,
        bool isTest,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (this._eventBus is null)
        {
            return;
        }

        try
        {
            await this._eventBus.PublishAsync(
                new OverlayCupUpdatedEvent(
                    WorkspaceId: snapshot.WorkspaceId,
                    CupId: snapshot.CupId,
                    CupSlug: snapshot.CupSlug,
                    OverlayId: snapshot.OverlayId,
                    ComponentId: snapshot.ComponentId,
                    Snapshot: snapshot,
                    AddedTokens: addedTokens,
                    IsCleared: isCleared,
                    IsTest: isTest,
                    OccurredAtUtc: now),
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogPublishFailure(this._logger, snapshot.WorkspaceId, snapshot.CupSlug, ex);
        }
    }

    /// <summary>
    /// Finds a cup entity by GUID or normalized slug within <paramref name="workspaceId"/>.
    /// </summary>
    private static async ValueTask<WorkspaceOverlayCupState?> FindCupAsync(
        StreamActionsDbContext db,
        Guid workspaceId,
        string cupSlugOrId,
        bool asTracking,
        CancellationToken cancellationToken)
    {
        IQueryable<WorkspaceOverlayCupState> query = asTracking
            ? db.WorkspaceOverlayCupStates.AsTracking()
            : db.WorkspaceOverlayCupStates.AsNoTracking();

        if (Guid.TryParse(cupSlugOrId.Trim(), out Guid cupId) && cupId != Guid.Empty)
        {
            WorkspaceOverlayCupState? byId = await query
                .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId && x.Id == cupId, cancellationToken)
                .ConfigureAwait(false);
            if (byId is not null)
            {
                return byId;
            }
        }

        string normalizedSlug = NormalizeCupSlug(cupSlugOrId);
        return await query
            .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId && x.CupSlug == normalizedSlug, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Enforces <paramref name="maxActiveBodies"/> according to <paramref name="overflowBehavior"/>.
    /// </summary>
    private static void ApplyBodyCap(
        List<CupTokenState> tokens,
        int maxActiveBodies,
        CupOverflowBehavior overflowBehavior)
    {
        if (tokens.Count <= maxActiveBodies)
        {
            return;
        }

        if (overflowBehavior == CupOverflowBehavior.AutoDrainOldest)
        {
            tokens.RemoveRange(0, tokens.Count - maxActiveBodies);
        }
        else
        {
            tokens.RemoveRange(maxActiveBodies, tokens.Count - maxActiveBodies);
        }
    }

    /// <summary>
    /// Safely deserializes persisted active token states from JSON.
    /// </summary>
    private static List<CupTokenState> DeserializeTokensSafe(string? tokensJson)
    {
        if (string.IsNullOrWhiteSpace(tokensJson))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<CupTokenState>>(tokensJson, OverlayJson.Default) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>
    /// Projects a <see cref="WorkspaceOverlayCupState"/> entity into a <see cref="CupStateSnapshot"/>.
    /// </summary>
    private static CupStateSnapshot ToSnapshot(WorkspaceOverlayCupState entity, IReadOnlyList<CupTokenState> activeTokens) =>
        new(
            CupId: entity.Id,
            WorkspaceId: entity.WorkspaceId,
            CupSlug: entity.CupSlug,
            OverlayId: entity.OverlayId,
            ComponentId: entity.ComponentId,
            MaxActiveBodies: entity.MaxActiveBodies,
            MaxTokensPerDrop: entity.MaxTokensPerDrop,
            OverflowBehavior: entity.OverflowBehavior,
            ContainerPreset: entity.ContainerPreset,
            BackgroundAssetId: entity.BackgroundAssetId,
            ForegroundAssetId: entity.ForegroundAssetId,
            ActiveTokens: activeTokens is List<CupTokenState> list ? list.AsReadOnly() : activeTokens,
            UpdatedAtUtc: entity.UpdatedAtUtc);

    /// <summary>
    /// Creates a rejected <see cref="CupDropResult"/>.
    /// </summary>
    private static CupDropResult Reject(Guid cupId, string cupSlug, bool isTest, string reason) =>
        new(
            Accepted: false,
            CupId: cupId,
            CupSlug: cupSlug,
            DroppedCount: 0,
            ActiveBodyCount: 0,
            IsTest: isTest,
            RejectionReason: reason,
            DroppedTokens: null);

    /// <summary>
    /// Normalizes a cup slug to lowercase trimmed form.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Cup slugs are canonicalized to lowercase invariant.")]
    private static string NormalizeCupSlug(string rawSlug) => rawSlug.Trim().ToLowerInvariant();

    /// <summary>
    /// Validates normalized cup slug characters (<c>^[a-z0-9][a-z0-9_-]{0,127}$</c>).
    /// </summary>
    private static bool IsValidCupSlug(string slug) =>
        !string.IsNullOrEmpty(slug) && ValidSlugRegex().IsMatch(slug);

    /// <summary>
    /// Normalizes a container geometry preset name, falling back to <c>pint</c> when unrecognized.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Preset identifiers are normalized to lowercase invariant.")]
    private static string NormalizeContainerPreset(string preset)
    {
        string normalized = preset.Trim().ToLowerInvariant();
        return _allowedContainerPresets.Contains(normalized) ? normalized : "pint";
    }

    /// <summary>
    /// Compiled regex validating normalized cup slugs.
    /// </summary>
    [GeneratedRegex("^[a-z0-9][a-z0-9_-]{0,127}$", RegexOptions.CultureInvariant)]
    private static partial Regex ValidSlugRegex();

    /// <summary>
    /// Logs a non-fatal event bus publish failure after a cup update.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to publish OverlayCupUpdatedEvent for workspace {WorkspaceId} cup '{CupSlug}'.")]
    private static partial void LogPublishFailure(ILogger logger, Guid workspaceId, string cupSlug, Exception exception);
}
