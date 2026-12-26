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

namespace StreamActions.Abstractions.Storage;

/// <summary>
/// Invalidates local <c>HybridCache</c> tags and broadcasts tag invalidations across cluster nodes.
/// </summary>
public interface IClusterCacheInvalidator
{
    /// <summary>
    /// Invalidates all cache entries associated with <paramref name="tag"/> locally and notifies peer cluster nodes.
    /// </summary>
    /// <param name="tag">The cache tag to invalidate.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous invalidation operation.</returns>
    ValueTask InvalidateTagAsync(string tag, CancellationToken cancellationToken = default);

    /// <summary>
    /// Invalidates all cache entries associated with each tag in <paramref name="tags"/> locally and notifies peer cluster nodes.
    /// </summary>
    /// <param name="tags">The cache tags to invalidate.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous invalidation operation.</returns>
    ValueTask InvalidateTagsAsync(IEnumerable<string> tags, CancellationToken cancellationToken = default);
}
