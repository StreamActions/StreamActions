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

namespace StreamActions.Core.Messaging;

/// <summary>
/// Evaluates target resolution, simulcast state, and registered <see cref="IOutboundChatInterceptor"/> chains for an <see cref="OutboundChatMessage"/>.
/// </summary>
public interface IOutboundChatInterceptionEvaluator
{
    /// <summary>
    /// Resolves destination platform targets and runs matching <see cref="IOutboundChatInterceptor"/> instances for each target.
    /// </summary>
    /// <param name="message">The outbound chat message to evaluate.</param>
    /// <param name="isDryRun">Whether evaluation runs in dry-run preview mode without side effects.</param>
    /// <param name="services">Optional scoped service provider for interceptor dependency resolution.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>Ordered interception previews for each resolved target platform channel.</returns>
    ValueTask<IReadOnlyList<DryRunOutboundInterceptionPreview>> EvaluateAsync(
        OutboundChatMessage message,
        bool isDryRun = true,
        IServiceProvider? services = null,
        CancellationToken cancellationToken = default);
}
