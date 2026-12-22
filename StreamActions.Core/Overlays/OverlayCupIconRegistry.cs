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

using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace StreamActions.Core.Overlays;

/// <summary>
/// Thread-safe registry of built-in SVG data URI icons and cached platform provider icon keys
/// permitted by <see cref="IOverlayCupService"/>.
/// </summary>
public sealed partial class OverlayCupIconRegistry : IOverlayCupIconRegistry
{
    /// <summary>
    /// Built-in symbolic icon keys and their inline SVG data URIs.
    /// </summary>
    private static readonly Dictionary<string, string> _builtInIcons =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["builtin:coin"] = "data:image/svg+xml;utf8,%3Csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 64 64'%3E%3Ccircle cx='32' cy='32' r='28' fill='%23f59e0b' stroke='%23b45309' stroke-width='4'/%3E%3Ccircle cx='32' cy='32' r='19' fill='none' stroke='%23fef3c7' stroke-width='3'/%3E%3C/svg%3E",
            ["builtin:star"] = "data:image/svg+xml;utf8,%3Csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 64 64'%3E%3Cpolygon points='32,6 39,23 58,24 43,36 48,55 32,45 16,55 21,36 6,24 25,23' fill='%23fbbf24' stroke='%23d97706' stroke-width='3'/%3E%3C/svg%3E",
            ["builtin:heart"] = "data:image/svg+xml;utf8,%3Csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 64 64'%3E%3Cpath d='M32 56 L10 34 A14 14 0 0 1 32 16 A14 14 0 0 1 54 34 Z' fill='%23ef4444' stroke='%23991b1b' stroke-width='3'/%3E%3C/svg%3E",
            ["builtin:gem"] = "data:image/svg+xml;utf8,%3Csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 64 64'%3E%3Cpolygon points='18,10 46,10 58,24 32,56 6,24' fill='%23a855f7' stroke='%236b21a8' stroke-width='3'/%3E%3C/svg%3E",
            ["builtin:bit"] = "data:image/svg+xml;utf8,%3Csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 64 64'%3E%3Cpolygon points='32,6 54,32 32,58 10,32' fill='%239146ff' stroke='%234c1d95' stroke-width='3'/%3E%3C/svg%3E",
        };

    /// <summary>
    /// Runtime-cached provider icon URLs keyed by symbolic provider icon key.
    /// </summary>
    private readonly ConcurrentDictionary<string, string> _providerIcons = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Initializes a new instance of the <see cref="OverlayCupIconRegistry"/> class seeded with built-in icons.
    /// </summary>
    public OverlayCupIconRegistry()
    {
        foreach (KeyValuePair<string, string> pair in _builtInIcons)
        {
            this._providerIcons[pair.Key] = pair.Value;
        }
    }

    /// <inheritdoc/>
    public void RegisterProviderIcon(string providerIconKey, Uri imageUrl)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerIconKey);
        ArgumentNullException.ThrowIfNull(imageUrl);

        string trimmedKey = providerIconKey.Trim();
        if (LooksLikeUnsafeOrExternalUrl(trimmedKey) || !ValidIconKeyRegex().IsMatch(trimmedKey))
        {
            throw new ArgumentException($"Provider icon key '{trimmedKey}' is not a valid symbolic icon key.", nameof(providerIconKey));
        }

        if (!imageUrl.IsAbsoluteUri
            || (!string.Equals(imageUrl.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(imageUrl.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException("Provider icon URL must be an absolute HTTP or HTTPS URI.", nameof(imageUrl));
        }

        this._providerIcons[trimmedKey] = imageUrl.AbsoluteUri;
    }

    /// <inheritdoc/>
    public bool TryResolveIcon(string? providerIconKey, [NotNullWhen(true)] out string? resolvedImageUrl)
    {
        resolvedImageUrl = null;
        if (string.IsNullOrWhiteSpace(providerIconKey))
        {
            return false;
        }

        string trimmed = providerIconKey.Trim();
        if (LooksLikeUnsafeOrExternalUrl(trimmed) || !ValidIconKeyRegex().IsMatch(trimmed))
        {
            return false;
        }

        if (this._providerIcons.TryGetValue(trimmed, out string? found))
        {
            resolvedImageUrl = found;
            return true;
        }

        return _builtInIcons.TryGetValue(trimmed, out resolvedImageUrl);
    }

    /// <summary>
    /// Determines whether a candidate string resembles an external URL or script/data URI scheme rather than a symbolic key.
    /// </summary>
    /// <param name="candidate">The candidate string to inspect.</param>
    /// <returns><see langword="true"/> if the string resembles a URL or unsafe scheme; otherwise <see langword="false"/>.</returns>
    public static bool LooksLikeUnsafeOrExternalUrl(string? candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return false;
        }

        string trimmed = candidate.Trim();
        return trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("//", StringComparison.Ordinal)
            || trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("vbscript:", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("blob:", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("://", StringComparison.Ordinal);
    }

    /// <summary>
    /// Validates symbolic provider icon keys such as <c>builtin:coin</c> or <c>twitch:cheer:100:dark</c>.
    /// </summary>
    [GeneratedRegex("^[a-zA-Z0-9][a-zA-Z0-9:._-]{1,127}$", RegexOptions.CultureInvariant)]
    private static partial Regex ValidIconKeyRegex();
}
