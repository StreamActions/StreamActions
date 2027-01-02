/*
 * This file is part of StreamActions.
 * Copyright © 2019-2027 StreamActions Team (streamactions.github.io)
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

namespace StreamActions.Abstractions.Platforms;

/// <summary>
/// Resolves workspace-scoped platform credentials, OAuth client configuration, and token refresh operations without exposing persistence stores to plugins.
/// </summary>
public interface IPlatformSessionCredentialProvider
{
    /// <summary>
    /// Resolves active session credentials and channel metadata for the specified workspace and platform.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The normalized platform identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The resolved <see cref="PlatformWorkspaceSessionCredentials"/>, or <see langword="null"/> if no active credential exists.</returns>
    ValueTask<PlatformWorkspaceSessionCredentials?> GetSessionCredentialsAsync(
        Guid workspaceId,
        string platformId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Refreshes an OAuth token for the specified credential scope, platform, and token role.
    /// </summary>
    /// <param name="scopeWorkspaceId">The credential scope workspace identifier, or <see langword="null"/> for instance-level credentials.</param>
    /// <param name="platformId">The normalized platform identifier.</param>
    /// <param name="role">The token role to refresh.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The refreshed <see cref="PlatformTokenPayload"/>, or <see langword="null"/> if refresh failed or is unsupported.</returns>
    ValueTask<PlatformTokenPayload?> RefreshTokenAsync(
        Guid? scopeWorkspaceId,
        string platformId,
        TokenRole role,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Resolves application-level credentials for the specified workspace and platform.
    /// </summary>
    /// <param name="workspaceId">The optional workspace identifier, or <see langword="null"/> for instance-level application credentials.</param>
    /// <param name="platformId">The normalized platform identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The resolved <see cref="PlatformWorkspaceSessionCredentials"/>, or <see langword="null"/> if no application credentials are available.</returns>
    ValueTask<PlatformWorkspaceSessionCredentials?> GetAppCredentialsAsync(
        Guid? workspaceId,
        string platformId,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<PlatformWorkspaceSessionCredentials?>(null);
}

