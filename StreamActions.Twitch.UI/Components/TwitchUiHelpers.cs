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

using StreamActions.Abstractions.Localization;
using System.Globalization;

namespace StreamActions.Twitch.UI.Components;

/// <summary>
/// Shared localization and formatting helpers for Twitch Blazor components.
/// </summary>
internal static class TwitchUiHelpers
{
    /// <summary>
    /// The localization catalog module name for the Twitch plugin.
    /// </summary>
    private const string _localizationModule = "twitch";

    /// <summary>
    /// Resolves a localized UI string from the <c>twitch</c> catalog module with a literal fallback.
    /// </summary>
    /// <param name="localizer">Optional localizer service.</param>
    /// <param name="workspaceId">Optional active workspace identifier.</param>
    /// <param name="key">The localization key.</param>
    /// <param name="fallback">The literal fallback string.</param>
    /// <returns>The localized string or <paramref name="fallback"/>.</returns>
    internal static async ValueTask<string> ResolveUiStringAsync(
        IStreamActionsLocalizer? localizer,
        Guid? workspaceId,
        string key,
        string fallback)
    {
        if (localizer is null || string.IsNullOrWhiteSpace(key))
        {
            return fallback;
        }

        string resolved = await localizer.GetUiStringAsync(workspaceId, _localizationModule, key).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(resolved) || string.Equals(resolved, key, StringComparison.Ordinal)
            ? fallback
            : resolved;
    }

    /// <summary>
    /// Formats a UTC <see cref="DateTime"/> for invariant UI display.
    /// </summary>
    /// <param name="timestamp">The timestamp to format.</param>
    /// <returns>An invariant UTC timestamp string, or an em-dash if <see langword="null"/>.</returns>
    internal static string FormatUtc(DateTime? timestamp) =>
        timestamp.HasValue
            ? timestamp.Value.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture)
            : "—";

    /// <summary>
    /// Formats a <see cref="DateTimeOffset"/> for invariant UI display.
    /// </summary>
    /// <param name="timestamp">The timestamp to format.</param>
    /// <returns>An invariant UTC timestamp string.</returns>
    internal static string FormatUtc(DateTimeOffset timestamp) =>
        timestamp.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture);
}
