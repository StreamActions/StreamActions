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

using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;

namespace StreamActions.Abstractions.Overlays;

/// <summary>
/// Defines how an overlay physics cup behaves when active token bodies exceed <c>MaxActiveBodies</c>.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CupOverflowBehavior
{
    /// <summary>
    /// Allows excess tokens to spill over the container rim visually while bounding persisted active bodies.
    /// </summary>
    SpillOver = 0,

    /// <summary>
    /// Automatically drains the oldest settled tokens from the bottom of the cup when capacity is exceeded.
    /// </summary>
    AutoDrainOldest = 1,
}

/// <summary>
/// Defines how Twitch cheermote bits are converted into physics cup tokens.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CupCheermoteSpawnMode
{
    /// <summary>
    /// Spawns one cup token per parsed cheermote fragment in the chat message.
    /// </summary>
    PerCheermoteFragment = 0,

    /// <summary>
    /// Decomposes total cheered bits into standard cheermote tier denominations.
    /// </summary>
    DenominationBreakdown = 1,
}

/// <summary>
/// Describes a visual token to drop into a physics cup using either a workspace Media VFS asset or a registered provider icon key.
/// </summary>
/// <param name="MediaAssetId">Optional workspace Media VFS asset identifier.</param>
/// <param name="ProviderIconKey">Optional built-in or cached provider icon key (never an arbitrary external URL).</param>
/// <param name="Label">Optional display label for accessibility or badge rendering.</param>
/// <param name="SizePx">Optional rendered diameter in pixels.</param>
/// <param name="TintColor">Optional CSS hex tint color.</param>
public sealed record CupTokenVisual(
    Guid? MediaAssetId = null,
    string? ProviderIconKey = null,
    string? Label = null,
    int? SizePx = null,
    string? TintColor = null);

/// <summary>
/// Request payload for dropping one or more validated visual tokens into an overlay physics cup.
/// </summary>
/// <param name="WorkspaceId">The owning workspace identifier.</param>
/// <param name="CupSlugOrId">The target cup slug or cup GUID.</param>
/// <param name="Tokens">The visual tokens to drop.</param>
/// <param name="ActorDisplayName">Optional triggering viewer display name.</param>
/// <param name="Amount">Optional numeric event amount associated with the drop.</param>
/// <param name="SourcePlatform">Optional originating platform identifier.</param>
/// <param name="IsTest">Whether the drop is an isolated synthetic test that must not mutate persisted cup state.</param>
/// <param name="MaxTokensPerDropOverride">Optional per-request token cap override.</param>
public sealed record CupDropRequest(
    Guid WorkspaceId,
    string CupSlugOrId,
    IReadOnlyList<CupTokenVisual> Tokens,
    string? ActorDisplayName = null,
    decimal? Amount = null,
    string? SourcePlatform = null,
    bool IsTest = false,
    int? MaxTokensPerDropOverride = null);

/// <summary>
/// Represents a single active token persisted or rendered inside an overlay physics cup.
/// </summary>
/// <param name="Id">Unique token instance identifier.</param>
/// <param name="MediaAssetId">Optional workspace Media VFS asset identifier.</param>
/// <param name="ProviderIconKey">Optional built-in or cached provider icon key.</param>
/// <param name="ResolvedImageUrl">Resolved safe image URI or data URI for rendering.</param>
/// <param name="Label">Optional display label.</param>
/// <param name="SizePx">Rendered diameter in pixels.</param>
/// <param name="TintColor">Optional CSS hex tint color.</param>
/// <param name="DroppedAtUtc">UTC timestamp when the token was dropped.</param>
[SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "ResolvedImageUrl may be a relative overlay media route, inline SVG data URI, or cached HTTPS provider URI.")]
[SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "ResolvedImageUrl may be a relative overlay media route, inline SVG data URI, or cached HTTPS provider URI.")]
public sealed record CupTokenState(
    Guid Id,
    Guid? MediaAssetId,
    string? ProviderIconKey,
    string ResolvedImageUrl,
    string? Label,
    int SizePx,
    string? TintColor,
    DateTimeOffset DroppedAtUtc);

/// <summary>
/// Snapshot of an overlay physics cup's configuration and active settled/falling tokens.
/// </summary>
/// <param name="CupId">The persisted cup state identifier.</param>
/// <param name="WorkspaceId">The owning workspace identifier.</param>
/// <param name="CupSlug">The normalized lowercase cup slug.</param>
/// <param name="OverlayId">Optional associated overlay identifier.</param>
/// <param name="ComponentId">Optional associated overlay component identifier.</param>
/// <param name="MaxActiveBodies">Maximum active rigid bodies retained in the cup.</param>
/// <param name="MaxTokensPerDrop">Maximum tokens accepted per drop request.</param>
/// <param name="OverflowBehavior">Behavior when active bodies exceed <paramref name="MaxActiveBodies"/>.</param>
/// <param name="ContainerPreset">Container geometry preset (<c>glass</c>, <c>cup</c>, <c>jar</c>, or <c>pint</c>).</param>
/// <param name="BackgroundAssetId">Optional Media VFS asset identifier rendered behind the cup physics layer.</param>
/// <param name="ForegroundAssetId">Optional Media VFS asset identifier rendered in front of the cup physics layer as a rim.</param>
/// <param name="ActiveTokens">Ordered list of active tokens currently inside the cup.</param>
/// <param name="UpdatedAtUtc">UTC timestamp when the cup state was last updated.</param>
public sealed record CupStateSnapshot(
    Guid CupId,
    Guid WorkspaceId,
    string CupSlug,
    Guid? OverlayId,
    Guid? ComponentId,
    int MaxActiveBodies,
    int MaxTokensPerDrop,
    CupOverflowBehavior OverflowBehavior,
    string ContainerPreset,
    Guid? BackgroundAssetId,
    Guid? ForegroundAssetId,
    IReadOnlyList<CupTokenState> ActiveTokens,
    DateTimeOffset UpdatedAtUtc);

/// <summary>
/// Result of executing a cup token drop operation.
/// </summary>
/// <param name="Accepted">Whether the drop request passed validation and was accepted.</param>
/// <param name="CupId">The resolved cup identifier.</param>
/// <param name="CupSlug">The normalized cup slug.</param>
/// <param name="DroppedCount">The number of tokens dropped.</param>
/// <param name="ActiveBodyCount">The resulting persisted active body count (or simulated count on test drops).</param>
/// <param name="IsTest">Whether the drop was an isolated synthetic test.</param>
/// <param name="RejectionReason">Diagnostic rejection reason when <paramref name="Accepted"/> is <see langword="false"/>.</param>
/// <param name="DroppedTokens">The resolved token states dropped by this operation.</param>
public sealed record CupDropResult(
    bool Accepted,
    Guid CupId,
    string CupSlug,
    int DroppedCount,
    int ActiveBodyCount,
    bool IsTest,
    string? RejectionReason = null,
    IReadOnlyList<CupTokenState>? DroppedTokens = null);

/// <summary>
/// Request payload for creating or updating cup container configuration and physics caps.
/// </summary>
/// <param name="WorkspaceId">The owning workspace identifier.</param>
/// <param name="CupSlugOrId">The target cup slug or identifier.</param>
/// <param name="OverlayId">Optional associated overlay identifier.</param>
/// <param name="ComponentId">Optional associated overlay component identifier.</param>
/// <param name="MaxActiveBodies">Optional maximum active rigid bodies.</param>
/// <param name="MaxTokensPerDrop">Optional maximum tokens per drop.</param>
/// <param name="OverflowBehavior">Optional overflow behavior.</param>
/// <param name="ContainerPreset">Optional container geometry preset.</param>
/// <param name="BackgroundAssetId">Optional Media VFS background asset identifier.</param>
/// <param name="ForegroundAssetId">Optional Media VFS foreground rim asset identifier.</param>
public sealed record CupConfigureRequest(
    Guid WorkspaceId,
    string CupSlugOrId,
    Guid? OverlayId = null,
    Guid? ComponentId = null,
    int? MaxActiveBodies = null,
    int? MaxTokensPerDrop = null,
    CupOverflowBehavior? OverflowBehavior = null,
    string? ContainerPreset = null,
    Guid? BackgroundAssetId = null,
    Guid? ForegroundAssetId = null);

/// <summary>
/// Manages persisted overlay physics cup state, token visual validation, overflow capping, and live broadcasts.
/// </summary>
public interface IOverlayCupService
{
    /// <summary>
    /// Validates and drops one or more visual tokens into the specified cup, persisting bounded state unless <see cref="CupDropRequest.IsTest"/> is <see langword="true"/>.
    /// </summary>
    /// <param name="request">The cup drop request.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="CupDropResult"/> describing the outcome.</returns>
    ValueTask<CupDropResult> DropTokensAsync(
        CupDropRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the current state snapshot of a physics cup by slug or identifier.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cupSlugOrId">The cup slug or GUID.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="CupStateSnapshot"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<CupStateSnapshot?> GetCupStateAsync(
        Guid workspaceId,
        string cupSlugOrId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists all persisted physics cups configured for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of <see cref="CupStateSnapshot"/> instances.</returns>
    ValueTask<IReadOnlyList<CupStateSnapshot>> ListCupsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates or updates configuration properties for an overlay physics cup.
    /// </summary>
    /// <param name="request">The configuration update request.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated <see cref="CupStateSnapshot"/>.</returns>
    ValueTask<CupStateSnapshot> ConfigureCupAsync(
        CupConfigureRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Clears all persisted active tokens from the specified physics cup and broadcasts a clear update.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cupSlugOrId">The cup slug or GUID.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The cleared <see cref="CupStateSnapshot"/>, or <see langword="null"/> if the cup does not exist.</returns>
    ValueTask<CupStateSnapshot?> ClearCupAsync(
        Guid workspaceId,
        string cupSlugOrId,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Thread-safe registry of built-in and cached platform provider icon keys permitted for overlay physics cup drops.
/// </summary>
public interface IOverlayCupIconRegistry
{
    /// <summary>
    /// Registers or updates a safe cached provider icon URI for a symbolic provider icon key.
    /// </summary>
    /// <param name="providerIconKey">The symbolic key (for example, <c>twitch:cheer:100:dark</c>).</param>
    /// <param name="imageUrl">The resolved HTTPS/HTTP provider CDN URI.</param>
    void RegisterProviderIcon(string providerIconKey, Uri imageUrl);

    /// <summary>
    /// Attempts to resolve a built-in or cached provider icon key to its safe image URL string.
    /// </summary>
    /// <param name="providerIconKey">The candidate provider icon key.</param>
    /// <param name="resolvedImageUrl">The resolved image URL when found; otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> if <paramref name="providerIconKey"/> is valid and registered; otherwise <see langword="false"/>.</returns>
    [SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "Outputs either an inline SVG data URI or cached HTTPS provider URI string.")]
    bool TryResolveIcon(string? providerIconKey, out string? resolvedImageUrl);
}
