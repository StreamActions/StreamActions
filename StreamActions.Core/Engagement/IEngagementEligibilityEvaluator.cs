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

namespace StreamActions.Core.Engagement;

/// <summary>
/// Evaluates shared viewer eligibility rules (<see cref="EngagementEligibilityRules"/>) across chat and non-chat
/// channels, enforcing simulcast platform scopes, canonical loyalty points balances, and platform-scoped roles/tiers/groups.
/// </summary>
public interface IEngagementEligibilityEvaluator
{
    /// <summary>
    /// Evaluates whether the viewer described by <paramref name="request"/> is eligible to participate.
    /// </summary>
    /// <param name="request">The viewer and rule context to evaluate.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>An <see cref="EngagementEligibilityResult"/> containing eligibility status, failure reason, profile ID, and points balance.</returns>
    ValueTask<EngagementEligibilityResult> EvaluateAsync(
        EngagementEligibilityRequest request,
        CancellationToken cancellationToken = default);
}
