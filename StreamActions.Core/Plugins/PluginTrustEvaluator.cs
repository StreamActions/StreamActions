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

using StreamActions.Core.Configuration;

namespace StreamActions.Core.Plugins;

/// <summary>
/// Evaluates whether a plugin is permitted to load and initialize under host <see cref="SecurityBootstrapOptions"/>.
/// </summary>
public static class PluginTrustEvaluator
{
    /// <summary>
    /// Evaluates trust policy for a plugin given host security configuration, provenance, and signature status.
    /// </summary>
    /// <param name="security">The immutable host security bootstrap options.</param>
    /// <param name="isExternal"><see langword="true"/> for external plugins; <see langword="false"/> for built-in first-party plugins.</param>
    /// <param name="isSigned"><see langword="true"/> if the plugin carries a verified signature; otherwise <see langword="false"/>.</param>
    /// <returns>A <see cref="PluginTrustDecision"/> describing whether the plugin is allowed and its trust metadata.</returns>
    public static PluginTrustDecision Evaluate(
        SecurityBootstrapOptions security,
        bool isExternal,
        bool isSigned)
    {
        ArgumentNullException.ThrowIfNull(security);

        if (!isExternal)
        {
            return new PluginTrustDecision(
                isAllowed: true,
                isExternal: false,
                isUnsigned: false);
        }

        bool isUnsigned = !isSigned;
        return security.DisableExternalPlugins
            ? new PluginTrustDecision(
                isAllowed: false,
                isExternal: true,
                isUnsigned: isUnsigned,
                rejectionReason: "External plugins are disabled by host security policy (Bootstrap:Security:DisableExternalPlugins).")
            : isSigned
                ? new PluginTrustDecision(
                    isAllowed: true,
                    isExternal: true,
                    isUnsigned: false)
                : security.EffectiveAllowUnsignedLocalPlugins
                    ? new PluginTrustDecision(
                        isAllowed: true,
                        isExternal: true,
                        isUnsigned: true)
                    : new PluginTrustDecision(
                        isAllowed: false,
                        isExternal: true,
                        isUnsigned: true,
                        rejectionReason: "Unsigned external plugins are rejected unless Bootstrap:Security:AllowUnsignedLocalPlugins is enabled and DisableExternalPlugins is false.");
    }

    /// <summary>
    /// Evaluates trust policy for a plugin described by <see cref="PluginManifestMetadata"/>.
    /// </summary>
    /// <param name="security">The immutable host security bootstrap options.</param>
    /// <param name="manifest">The parsed plugin manifest metadata.</param>
    /// <param name="isExternal">Whether the plugin is an external plugin.</param>
    /// <returns>A <see cref="PluginTrustDecision"/> describing whether the plugin is allowed and its trust metadata.</returns>
    public static PluginTrustDecision Evaluate(
        SecurityBootstrapOptions security,
        PluginManifestMetadata manifest,
        bool isExternal = true)
    {
        ArgumentNullException.ThrowIfNull(security);
        ArgumentNullException.ThrowIfNull(manifest);

        return Evaluate(security, isExternal, isSigned: !manifest.IsUnsigned);
    }
}

