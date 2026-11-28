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

namespace StreamActions.Core.Plugins;

/// <summary>
/// Represents the trust evaluation outcome and recorded signature metadata for a plugin candidate.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="PluginTrustDecision"/> class.
/// </remarks>
/// <param name="isAllowed">Whether the plugin is permitted to load and initialize.</param>
/// <param name="isExternal">Whether the plugin is an external assembly rather than a built-in module.</param>
/// <param name="isUnsigned">Whether the plugin lacks a trusted signature.</param>
/// <param name="rejectionReason">The optional diagnostic reason explaining why loading was denied.</param>
public sealed class PluginTrustDecision(
    bool isAllowed,
    bool isExternal,
    bool isUnsigned,
    string? rejectionReason = null)
{

    /// <summary>
    /// Gets a value indicating whether the plugin is allowed to load and initialize.
    /// </summary>
    public bool IsAllowed { get; } = isAllowed;

    /// <summary>
    /// Gets a value indicating whether the plugin is an external plugin rather than a first-party built-in module.
    /// </summary>
    public bool IsExternal { get; } = isExternal;

    /// <summary>
    /// Gets a value indicating whether the plugin is unsigned.
    /// </summary>
    public bool IsUnsigned { get; } = isUnsigned;

    /// <summary>
    /// Gets the reason the plugin was rejected, or <see langword="null"/> when allowed.
    /// </summary>
    public string? RejectionReason { get; } = rejectionReason;
}

