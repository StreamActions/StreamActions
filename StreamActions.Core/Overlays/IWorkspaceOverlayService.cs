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

using StreamActions.Core.Entities.Features;

namespace StreamActions.Core.Overlays;

/// <summary>
/// Outcome status codes for overlay creation, update, duplication, and JSON import operations.
/// </summary>
public enum OverlaySaveStatus
{
    /// <summary>
    /// The overlay operation succeeded.
    /// </summary>
    Succeeded = 0,

    /// <summary>
    /// The target overlay was not found in the workspace.
    /// </summary>
    NotFound = 1,

    /// <summary>
    /// The request payload contained invalid fields or malformed JSON.
    /// </summary>
    InvalidInput = 2,

    /// <summary>
    /// The overlay width or height fell outside <c>1..7680</c> x <c>1..4320</c>.
    /// </summary>
    InvalidDimensions = 3,

    /// <summary>
    /// Another overlay in the workspace already uses the normalized slug.
    /// </summary>
    DuplicateSlug = 4,

    /// <summary>
    /// The supplied <c>ExpectedRevision</c> did not match the persisted <c>Revision</c>.
    /// </summary>
    ConcurrencyConflict = 5,

    /// <summary>
    /// Creating or importing the overlay would exceed <c>MaxOverlaysPerWorkspace</c>.
    /// </summary>
    OverlayQuotaExceeded = 6,

    /// <summary>
    /// The overlay component count exceeds <c>MaxComponentsPerOverlay</c>.
    /// </summary>
    ComponentQuotaExceeded = 7,
}

/// <summary>
/// Request payload for creating a new <see cref="WorkspaceOverlay"/>.
/// </summary>
/// <param name="WorkspaceId">The owning workspace identifier.</param>
/// <param name="Name">The human-readable overlay name.</param>
/// <param name="Slug">Optional URL slug; derived from <paramref name="Name"/> when omitted.</param>
/// <param name="Width">Canvas width in pixels (<c>1..7680</c>).</param>
/// <param name="Height">Canvas height in pixels (<c>1..4320</c>).</param>
/// <param name="ScalingMode">Browser-source viewport scaling mode.</param>
/// <param name="Definition">Optional structured canvas document.</param>
/// <param name="CustomCss">Optional canvas-wide custom CSS stylesheet.</param>
/// <param name="ExternalFontUrls">Optional allowlisted external font URLs.</param>
/// <param name="EditorReferenceAssetId">Optional Media VFS asset identifier for editor background reference.</param>
/// <param name="AllowExternalFonts">Whether allowlisted external font origins are permitted during CSS sanitization.</param>
public sealed record OverlayCreateRequest(
    Guid WorkspaceId,
    string Name,
    string? Slug = null,
    int Width = 1920,
    int Height = 1080,
    OverlayScalingMode ScalingMode = OverlayScalingMode.ProportionalFit,
    OverlayDefinitionDocument? Definition = null,
    string? CustomCss = null,
    IReadOnlyList<string>? ExternalFontUrls = null,
    Guid? EditorReferenceAssetId = null,
    bool AllowExternalFonts = false);

/// <summary>
/// Request payload for updating an existing <see cref="WorkspaceOverlay"/> with optimistic concurrency.
/// </summary>
/// <param name="WorkspaceId">The owning workspace identifier.</param>
/// <param name="OverlayId">The target overlay identifier.</param>
/// <param name="ExpectedRevision">The optimistic concurrency revision expected by the caller.</param>
/// <param name="Name">The updated overlay display name.</param>
/// <param name="Slug">Optional updated URL slug.</param>
/// <param name="Width">Canvas width in pixels (<c>1..7680</c>).</param>
/// <param name="Height">Canvas height in pixels (<c>1..4320</c>).</param>
/// <param name="ScalingMode">Browser-source viewport scaling mode.</param>
/// <param name="Definition">Updated structured canvas document.</param>
/// <param name="CustomCss">Optional canvas-wide custom CSS stylesheet.</param>
/// <param name="ExternalFontUrls">Optional allowlisted external font URLs.</param>
/// <param name="EditorReferenceAssetId">Optional Media VFS asset identifier for editor background reference.</param>
/// <param name="AllowExternalFonts">Whether allowlisted external font origins are permitted during CSS sanitization.</param>
public sealed record OverlaySaveRequest(
    Guid WorkspaceId,
    Guid OverlayId,
    int ExpectedRevision,
    string Name,
    string? Slug = null,
    int Width = 1920,
    int Height = 1080,
    OverlayScalingMode ScalingMode = OverlayScalingMode.ProportionalFit,
    OverlayDefinitionDocument? Definition = null,
    string? CustomCss = null,
    IReadOnlyList<string>? ExternalFontUrls = null,
    Guid? EditorReferenceAssetId = null,
    bool AllowExternalFonts = false);

/// <summary>
/// Result of creating, saving, duplicating, or importing a <see cref="WorkspaceOverlay"/>.
/// </summary>
/// <param name="Succeeded">Whether the operation succeeded.</param>
/// <param name="Status">The outcome status code.</param>
/// <param name="Overlay">The persisted <see cref="WorkspaceOverlay"/> when successful.</param>
/// <param name="CurrentRevision">The latest persisted revision when <see cref="OverlaySaveStatus.ConcurrencyConflict"/> or success occurs.</param>
/// <param name="FailureReason">The diagnostic failure explanation when unsuccessful.</param>
/// <param name="CssDiagnostics">Any CSS constructs stripped during sanitization.</param>
/// <param name="TemplateDiagnostics">Any template syntax or variable diagnostics detected across components.</param>
public sealed record OverlaySaveResult(
    bool Succeeded,
    OverlaySaveStatus Status,
    WorkspaceOverlay? Overlay = null,
    int? CurrentRevision = null,
    string? FailureReason = null,
    IReadOnlyList<string>? CssDiagnostics = null,
    IReadOnlyList<TemplateDiagnostic>? TemplateDiagnostics = null);

/// <summary>
/// Portable single-overlay JSON export envelope.
/// </summary>
public sealed record OverlayExportDocument
{
    /// <summary>
    /// Gets the export schema version.
    /// </summary>
    public int FormatVersion { get; init; } = 1;

    /// <summary>
    /// Gets the overlay display name.
    /// </summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>
    /// Gets the normalized overlay slug.
    /// </summary>
    public string Slug { get; init; } = string.Empty;

    /// <summary>
    /// Gets the canvas width in pixels.
    /// </summary>
    public int Width { get; init; } = 1920;

    /// <summary>
    /// Gets the canvas height in pixels.
    /// </summary>
    public int Height { get; init; } = 1080;

    /// <summary>
    /// Gets the viewport scaling mode.
    /// </summary>
    public OverlayScalingMode ScalingMode { get; init; } = OverlayScalingMode.ProportionalFit;

    /// <summary>
    /// Gets the structured overlay canvas definition.
    /// </summary>
    public OverlayDefinitionDocument Definition { get; init; } = new();

    /// <summary>
    /// Gets the optional canvas-wide custom CSS.
    /// </summary>
    public string? CustomCss { get; init; }

    /// <summary>
    /// Gets the optional list of allowlisted external font URLs.
    /// </summary>
    public IReadOnlyList<string>? ExternalFontUrls { get; init; }

    /// <summary>
    /// Gets the optional editor background reference asset identifier.
    /// </summary>
    public Guid? EditorReferenceAssetId { get; init; }
}

/// <summary>
/// Manages unified workspace browser-source overlays with quota enforcement, optimistic revision concurrency, CSS sanitization, and JSON import/export.
/// </summary>
public interface IWorkspaceOverlayService
{
    /// <summary>
    /// Lists all overlays belonging to <paramref name="workspaceId"/> ordered by name.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of <see cref="WorkspaceOverlay"/> entities.</returns>
    ValueTask<IReadOnlyList<WorkspaceOverlay>> ListAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves a single overlay by <paramref name="overlayId"/> within <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="overlayId">The overlay identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="WorkspaceOverlay"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspaceOverlay?> GetByIdAsync(
        Guid workspaceId,
        Guid overlayId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves a single overlay by normalized <paramref name="slug"/> within <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="slug">The overlay URL slug.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="WorkspaceOverlay"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspaceOverlay?> GetBySlugAsync(
        Guid workspaceId,
        string slug,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates a new overlay after validating dimensions, quotas, CSS, and templates.
    /// </summary>
    /// <param name="request">The overlay creation request.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>An <see cref="OverlaySaveResult"/> describing the outcome.</returns>
    ValueTask<OverlaySaveResult> CreateAsync(
        OverlayCreateRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves updates to an existing overlay while enforcing optimistic <c>ExpectedRevision</c> concurrency, quotas, CSS sanitization, and template validation.
    /// </summary>
    /// <param name="request">The overlay save request.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>An <see cref="OverlaySaveResult"/> describing the outcome.</returns>
    ValueTask<OverlaySaveResult> SaveAsync(
        OverlaySaveRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes an overlay from <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="overlayId">The overlay identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if an overlay was deleted; otherwise <see langword="false"/>.</returns>
    ValueTask<bool> DeleteAsync(
        Guid workspaceId,
        Guid overlayId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates a copy of an existing overlay with a unique slug and fresh revision <c>1</c>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="overlayId">The source overlay identifier.</param>
    /// <param name="newName">Optional display name for the duplicated overlay.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>An <see cref="OverlaySaveResult"/> describing the outcome.</returns>
    ValueTask<OverlaySaveResult> DuplicateAsync(
        Guid workspaceId,
        Guid overlayId,
        string? newName = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Exports an overlay to a portable JSON string.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="overlayId">The overlay identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The serialized <see cref="OverlayExportDocument"/> JSON.</returns>
    ValueTask<string> ExportJsonAsync(
        Guid workspaceId,
        Guid overlayId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Imports an overlay from a portable JSON string into <paramref name="workspaceId"/>, validating quotas, CSS, and templates.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="json">The serialized <see cref="OverlayExportDocument"/> JSON.</param>
    /// <param name="slugOverride">Optional slug override when importing.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>An <see cref="OverlaySaveResult"/> describing the outcome.</returns>
    ValueTask<OverlaySaveResult> ImportJsonAsync(
        Guid workspaceId,
        string json,
        string? slugOverride = null,
        CancellationToken cancellationToken = default);
}
