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

namespace StreamActions.Web.Security;

/// <summary>
/// Tracks transient dismissals of the Root-only Windows DPAPI root key backup warning banner
/// scoped by panel session ID and active root key fingerprint.
/// </summary>
public interface IDpapiBackupBannerDismissalStore
{
    /// <summary>
    /// Records a dismissal for <paramref name="sessionId"/> and <paramref name="rootKeyFingerprint"/> valid until the session ends or 24 hours elapse.
    /// </summary>
    /// <param name="sessionId">The current panel session identifier.</param>
    /// <param name="rootKeyFingerprint">The active Data Protection root key SHA-256 fingerprint.</param>
    void Dismiss(string sessionId, string rootKeyFingerprint);

    /// <summary>
    /// Determines whether the DPAPI backup warning banner is currently dismissed for <paramref name="sessionId"/> and <paramref name="rootKeyFingerprint"/>.
    /// </summary>
    /// <param name="sessionId">The current panel session identifier.</param>
    /// <param name="rootKeyFingerprint">The active Data Protection root key SHA-256 fingerprint.</param>
    /// <returns><see langword="true"/> if dismissed within the last 24 hours for this exact session and root key fingerprint; otherwise <see langword="false"/>.</returns>
    bool IsDismissed(string sessionId, string rootKeyFingerprint);
}
