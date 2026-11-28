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
/// Represents the lifecycle status of a stored credential or secret.
/// </summary>
public enum CredentialStatus
{
    /// <summary>
    /// The credential is active and valid for use.
    /// </summary>
    Active = 0,

    /// <summary>
    /// The credential has expired and needs renewal.
    /// </summary>
    Expired = 1,

    /// <summary>
    /// The credential could not be decrypted with the current Data Protection key ring and requires re-authentication.
    /// </summary>
    KeyRingMismatchRequiresReauth = 2,

    /// <summary>
    /// The credential has been explicitly revoked.
    /// </summary>
    Revoked = 3,
}

