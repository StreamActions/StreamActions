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

namespace StreamActions.Abstractions.Plugins;

/// <summary>
/// Defines the host cryptographic policy applied when verifying signed plugin packages.
/// </summary>
public enum PluginSignaturePolicy
{
    /// <summary>
    /// Verifies post-quantum or hybrid signatures whenever supported by the host runtime, falling back to classical
    /// signatures only when no host-supported post-quantum signature is present.
    /// </summary>
    PreferPqcWithFallback = 0,

    /// <summary>
    /// Requires a verified post-quantum or hybrid signature and rejects classical-only envelopes or hosts without native PQC support.
    /// </summary>
    RequirePqc = 1,
}
