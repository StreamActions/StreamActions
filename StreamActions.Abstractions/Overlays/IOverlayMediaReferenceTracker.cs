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

namespace StreamActions.Abstractions.Overlays;

/// <summary>
/// Identifies a browser source overlay that references a workspace media asset.
/// </summary>
/// <param name="OverlayId">The referencing overlay identifier.</param>
/// <param name="OverlayName">The display name of the referencing overlay.</param>
public sealed record OverlayMediaReference(Guid OverlayId, string OverlayName);

/// <summary>
/// Tracks references from workspace overlays and components to uploaded media assets before deletion.
/// </summary>
public interface IOverlayMediaReferenceTracker
{
    /// <summary>
    /// Returns all overlays in <paramref name="workspaceId"/> that reference <paramref name="mediaAssetId"/>.
    /// </summary>
    /// <param name="workspaceId">The owning workspace identifier.</param>
    /// <param name="mediaAssetId">The media asset identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of referencing <see cref="OverlayMediaReference"/> records.</returns>
    ValueTask<IReadOnlyList<OverlayMediaReference>> GetReferencingOverlaysAsync(
        Guid workspaceId,
        Guid mediaAssetId,
        CancellationToken cancellationToken = default);
}
