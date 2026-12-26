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

namespace StreamActions.YouTube.UI.Components;

/// <summary>
/// Shared localization and formatting helpers for YouTube Blazor components.
/// </summary>
internal static class YouTubeUiHelpers
{
    /// <summary>
    /// The localization catalog module name for the YouTube plugin.
    /// </summary>
    private const string _localizationModule = "youtube";

    /// <summary>
    /// Resolves a localized UI string from the <c>youtube</c> catalog module with a literal fallback.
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
    /// Formats a <see cref="DateTimeOffset"/> for invariant UTC UI display.
    /// </summary>
    /// <param name="timestamp">The timestamp to format.</param>
    /// <returns>An invariant UTC timestamp string, or an em-dash if <see langword="null"/>.</returns>
    internal static string FormatUtc(DateTimeOffset? timestamp) =>
        timestamp.HasValue
            ? timestamp.Value.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture)
            : "—";

    /// <summary>
    /// Formats a quota percentage width string (<c>0</c> to <c>100</c>) for pure SVG gauge bars.
    /// </summary>
    /// <param name="percentUsed">The percentage of daily quota used.</param>
    /// <returns>An invariant culture formatted percentage string clamped to <c>[0, 100]</c>.</returns>
    internal static string FormatSvgBarWidth(double percentUsed)
    {
        double clamped = Math.Clamp(percentUsed, 0.0, 100.0);
        return clamped.ToString("0.###", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Formats a <see cref="TimeSpan"/> polling cadence concisely for UI display.
    /// </summary>
    /// <param name="interval">The polling interval.</param>
    /// <returns>A formatted cadence string.</returns>
    internal static string FormatInterval(TimeSpan interval) =>
        interval.TotalMinutes >= 1.0
            ? string.Create(CultureInfo.InvariantCulture, $"{interval.TotalMinutes:0.#}m")
            : string.Create(CultureInfo.InvariantCulture, $"{(int)Math.Round(interval.TotalSeconds)}s");
}
