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
/// Represents the outcome of evaluating whether a viewer is currently participating in an active engagement
/// that blocks identity linking or unlinking.
/// </summary>
/// <param name="IsBlocked">Whether an active engagement blocks the requested identity operation.</param>
/// <param name="BlockingReason">Optional human-readable explanation when <paramref name="IsBlocked"/> is <see langword="true"/>.</param>
/// <param name="BlockingFeature">Optional feature identifier (for example, giveaway or pending redemption) causing the block.</param>
public sealed record ActiveEngagementCheckResult(
    bool IsBlocked,
    string? BlockingReason = null,
    string? BlockingFeature = null);

/// <summary>
/// Contributes active-engagement checks for a specific workspace feature (such as giveaways, raffles, or pending redemptions)
/// to prevent mid-event viewer identity link/unlink manipulation.
/// </summary>
public interface IActiveEngagementContributor
{
    /// <summary>
    /// Evaluates whether the specified viewer profile or platform identity currently holds an active engagement in the workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="viewerProfileId">The canonical viewer profile identifier, or <see cref="Guid.Empty"/> if unpersisted.</param>
    /// <param name="platformId">Optional normalized platform identifier associated with the operation.</param>
    /// <param name="platformUserId">Optional normalized platform-specific user identifier associated with the operation.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>An <see cref="ActiveEngagementCheckResult"/> indicating whether the operation must be blocked.</returns>
    ValueTask<ActiveEngagementCheckResult> CheckActiveEngagementAsync(
        Guid workspaceId,
        Guid viewerProfileId,
        string? platformId = null,
        string? platformUserId = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Evaluates all registered <see cref="IActiveEngagementContributor"/> instances to determine whether a viewer
/// is free of active engagements before linking or disconnecting platform identities.
/// </summary>
public interface IActiveEngagementGuard
{
    /// <summary>
    /// Checks all registered <see cref="IActiveEngagementContributor"/> instances for active engagements blocking the viewer.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="viewerProfileId">The canonical viewer profile identifier, or <see cref="Guid.Empty"/> if unpersisted.</param>
    /// <param name="platformId">Optional platform identifier associated with the operation.</param>
    /// <param name="platformUserId">Optional platform-specific user identifier associated with the operation.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The first blocking <see cref="ActiveEngagementCheckResult"/>, or an unblocked result if all contributors permit the operation.</returns>
    ValueTask<ActiveEngagementCheckResult> EvaluateAsync(
        Guid workspaceId,
        Guid viewerProfileId,
        string? platformId = null,
        string? platformUserId = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Default implementation of <see cref="IActiveEngagementGuard"/> aggregating all registered <see cref="IActiveEngagementContributor"/> instances.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="ActiveEngagementGuard"/> class.
/// </para>
/// </remarks>
/// <param name="contributors">Optional collection of active-engagement contributors.</param>
public sealed class ActiveEngagementGuard(
    IEnumerable<IActiveEngagementContributor>? contributors = null) : IActiveEngagementGuard
{
    /// <summary>
    /// Registered active-engagement contributors evaluated in registration order.
    /// </summary>
    private readonly IReadOnlyList<IActiveEngagementContributor> _contributors = contributors is null
        ? []
        : [.. contributors];

    /// <inheritdoc/>
    public async ValueTask<ActiveEngagementCheckResult> EvaluateAsync(
        Guid workspaceId,
        Guid viewerProfileId,
        string? platformId = null,
        string? platformUserId = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        foreach (IActiveEngagementContributor contributor in this._contributors)
        {
            ActiveEngagementCheckResult result = await contributor
                .CheckActiveEngagementAsync(workspaceId, viewerProfileId, platformId, platformUserId, cancellationToken)
                .ConfigureAwait(false);

            if (result.IsBlocked)
            {
                return result;
            }
        }

        return new ActiveEngagementCheckResult(IsBlocked: false);
    }
}
