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

namespace StreamActions.Abstractions.Platforms;

/// <summary>
/// Represents resolved workspace platform session credentials, channel metadata, and OAuth client configuration.
/// </summary>
/// <param name="BroadcasterId">The resolved platform broadcaster or channel identifier.</param>
/// <param name="BroadcasterLogin">The resolved platform broadcaster login name.</param>
/// <param name="ExtraSettings">Additional platform-specific settings attached to the workspace platform.</param>
/// <param name="ScopeWorkspaceId">The workspace identifier owning the resolved credential, or <see langword="null"/> for instance-wide credentials.</param>
/// <param name="ResolvedRole">The resolved token role.</param>
/// <param name="Payload">The decrypted OAuth token payload.</param>
/// <param name="ClientId">The resolved OAuth application client identifier, if available.</param>
/// <param name="ClientSecret">The resolved OAuth application client secret, if available.</param>
public sealed record PlatformWorkspaceSessionCredentials(
    string BroadcasterId,
    string BroadcasterLogin,
    IReadOnlyDictionary<string, string> ExtraSettings,
    Guid? ScopeWorkspaceId,
    TokenRole ResolvedRole,
    PlatformTokenPayload Payload,
    string? ClientId,
    string? ClientSecret)
{
    /// <summary>
    /// Gets a value indicating whether these credentials represent an instance-wide application token rather than a workspace-specific application token.
    /// </summary>
    public bool IsInstanceApp { get; init; }
}

