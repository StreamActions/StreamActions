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

namespace StreamActions.Core.Triggers;

/// <summary>
/// Resolves and executes saved <see cref="Entities.Features.WorkspaceExternalTrigger"/> definitions and inline external trigger payloads.
/// </summary>
public interface IExternalTriggerService
{
    /// <summary>
    /// Invokes a saved external trigger by slug (with optional request overrides) or an inline external trigger payload.
    /// </summary>
    /// <param name="request">The external trigger invocation request.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>An <see cref="ExternalTriggerExecutionResult"/> summarizing the execution outcome.</returns>
    ValueTask<ExternalTriggerExecutionResult> InvokeAsync(
        ExternalTriggerInvokeRequest request,
        CancellationToken cancellationToken = default);
}
