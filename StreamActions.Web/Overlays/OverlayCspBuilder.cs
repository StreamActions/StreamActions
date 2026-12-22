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

using StreamActions.Core.Entities.Features;
using StreamActions.Core.Overlays;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace StreamActions.Web.Overlays;

/// <summary>
/// Builds dynamic per-overlay <c>Content-Security-Policy</c> header values scoped strictly to the components,
/// emote providers, and external font permissions configured for an individual <see cref="WorkspaceOverlay"/>.
/// </summary>
public sealed class OverlayCspBuilder
{
    /// <summary>
    /// Twitch embed frame origin permitted only when a <c>raid_clip_player</c> component is present.
    /// </summary>
    private const string _twitchClipsFrameOrigin = "https://clips.twitch.tv";

    /// <summary>
    /// Google Fonts stylesheet origin permitted only when external fonts are granted and referenced.
    /// </summary>
    private const string _googleFontsStyleOrigin = "https://fonts.googleapis.com";

    /// <summary>
    /// Google Fonts font file origin permitted only when external fonts are granted and referenced.
    /// </summary>
    private const string _googleFontsFontOrigin = "https://fonts.gstatic.com";

    /// <summary>
    /// Twitch static CDN origin permitted for Twitch emotes and cheermotes.
    /// </summary>
    private const string _twitchCdnOrigin = "https://static-cdn.jtvnw.net";

    /// <summary>
    /// FrankerFaceZ CDN origin permitted when FFZ emotes are enabled on <c>flying_emotes</c>.
    /// </summary>
    private const string _ffzCdnOrigin = "https://cdn.frankerfacez.com";

    /// <summary>
    /// BetterTTV CDN origin permitted when BTTV emotes are enabled on <c>flying_emotes</c>.
    /// </summary>
    private const string _bttvCdnOrigin = "https://cdn.betterttv.net";

    /// <summary>
    /// 7TV CDN origin permitted when 7TV emotes are enabled on <c>flying_emotes</c>.
    /// </summary>
    private const string _sevenTvCdnOrigin = "https://cdn.7tv.app";

    /// <summary>
    /// Builds a dynamic <c>Content-Security-Policy</c> string for <paramref name="overlay"/>.
    /// </summary>
    /// <param name="overlay">The target overlay entity.</param>
    /// <param name="externalFontsGranted">Whether <c>feature.overlays.external_fonts</c> is granted for the workspace.</param>
    /// <returns>The constructed <c>Content-Security-Policy</c> directive string.</returns>
    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Injectable singleton service for endpoint and test use.")]
    public string Build(WorkspaceOverlay overlay, bool externalFontsGranted)
    {
        ArgumentNullException.ThrowIfNull(overlay);

        OverlayDefinitionDocument definition = DeserializeDefinitionSafe(overlay.DefinitionJson);
        IReadOnlyList<string> externalFontUrls = DeserializeExternalFontUrls(overlay.ExternalFontUrlsJson);
        return this.Build(definition, externalFontsGranted, externalFontUrls, overlay.CustomCss);
    }

    /// <summary>
    /// Builds a dynamic <c>Content-Security-Policy</c> string from a parsed <see cref="OverlayDefinitionDocument"/>.
    /// </summary>
    /// <param name="definition">The overlay definition document.</param>
    /// <param name="externalFontsGranted">Whether <c>feature.overlays.external_fonts</c> is granted for the workspace.</param>
    /// <param name="externalFontUrls">Optional configured external font URLs.</param>
    /// <param name="canvasCustomCss">Optional canvas-level custom CSS.</param>
    /// <returns>The constructed <c>Content-Security-Policy</c> directive string.</returns>
    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Injectable singleton service for endpoint and test use.")]
    public string Build(
        OverlayDefinitionDocument definition,
        bool externalFontsGranted,
        IReadOnlyList<string>? externalFontUrls = null,
        string? canvasCustomCss = null)
    {
        ArgumentNullException.ThrowIfNull(definition);

        bool hasRaidClipPlayer = false;
        bool allowTwitchCdn = false;
        bool allowFfzCdn = false;
        bool allowBttvCdn = false;
        bool allowSevenTvCdn = false;
        bool referencesExternalFonts = externalFontUrls is { Count: > 0 }
            || ContainsExternalFontReference(canvasCustomCss);

        foreach (OverlayComponentDefinition component in definition.Components)
        {
            if (string.Equals(component.ComponentType, "raid_clip_player", StringComparison.OrdinalIgnoreCase))
            {
                hasRaidClipPlayer = true;
            }
            else if (string.Equals(component.ComponentType, "bits_cup", StringComparison.OrdinalIgnoreCase))
            {
                allowTwitchCdn = true;
            }
            else if (string.Equals(component.ComponentType, "flying_emotes", StringComparison.OrdinalIgnoreCase))
            {
                InspectFlyingEmotesProviders(
                    component.ConfigJson,
                    ref allowTwitchCdn,
                    ref allowFfzCdn,
                    ref allowBttvCdn,
                    ref allowSevenTvCdn);
            }

            if (!referencesExternalFonts && ContainsExternalFontReference(component.CustomCss))
            {
                referencesExternalFonts = true;
            }
        }

        bool includeExternalFonts = externalFontsGranted && referencesExternalFonts;

        string styleSrc = includeExternalFonts
            ? $"style-src 'self' {_googleFontsStyleOrigin}"
            : "style-src 'self'";

        string fontSrc = includeExternalFonts
            ? $"font-src 'self' {_googleFontsFontOrigin}"
            : "font-src 'self'";

        List<string> imgSources = ["'self'", "data:"];
        if (allowTwitchCdn)
        {
            imgSources.Add(_twitchCdnOrigin);
        }

        if (allowFfzCdn)
        {
            imgSources.Add(_ffzCdnOrigin);
        }

        if (allowBttvCdn)
        {
            imgSources.Add(_bttvCdnOrigin);
        }

        if (allowSevenTvCdn)
        {
            imgSources.Add(_sevenTvCdnOrigin);
        }

        string imgSrc = $"img-src {string.Join(' ', imgSources)}";
        string frameSrc = hasRaidClipPlayer
            ? $"frame-src {_twitchClipsFrameOrigin}"
            : "frame-src 'none'";

        return string.Join(
            "; ",
            "default-src 'self'",
            "object-src 'none'",
            "script-src 'self'",
            styleSrc,
            imgSrc,
            "media-src 'self'",
            fontSrc,
            "connect-src 'self' ws: wss:",
            frameSrc);
    }

    /// <summary>
    /// Safely deserializes an overlay definition JSON string, returning an empty document when malformed.
    /// </summary>
    /// <param name="definitionJson">The serialized definition JSON.</param>
    /// <returns>The parsed <see cref="OverlayDefinitionDocument"/>.</returns>
    private static OverlayDefinitionDocument DeserializeDefinitionSafe(string? definitionJson)
    {
        if (string.IsNullOrWhiteSpace(definitionJson))
        {
            return new OverlayDefinitionDocument();
        }

        try
        {
            return OverlayJson.DeserializeDefinition(definitionJson);
        }
        catch (JsonException)
        {
            return new OverlayDefinitionDocument();
        }
    }

    /// <summary>
    /// Safely deserializes a JSON string array of external font URLs.
    /// </summary>
    /// <param name="externalFontUrlsJson">The serialized external font URLs JSON.</param>
    /// <returns>A read-only list of font URLs.</returns>
    internal static IReadOnlyList<string> DeserializeExternalFontUrls(string? externalFontUrlsJson)
    {
        if (string.IsNullOrWhiteSpace(externalFontUrlsJson))
        {
            return [];
        }

        try
        {
            List<string>? parsed = JsonSerializer.Deserialize<List<string>>(externalFontUrlsJson, OverlayJson.Default);
            return parsed is { Count: > 0 }
                ? [.. parsed.Where(static u => !string.IsNullOrWhiteSpace(u))]
                : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>
    /// Determines whether a CSS block references allowlisted external font hosts.
    /// </summary>
    /// <param name="css">The CSS string to inspect.</param>
    /// <returns><see langword="true"/> if external font host URLs appear in <paramref name="css"/>; otherwise <see langword="false"/>.</returns>
    private static bool ContainsExternalFontReference(string? css) =>
        !string.IsNullOrWhiteSpace(css)
        && (css.Contains("fonts.googleapis.com", StringComparison.OrdinalIgnoreCase)
            || css.Contains("fonts.gstatic.com", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Inspects <c>flying_emotes</c> component configuration JSON for enabled emote providers.
    /// </summary>
    /// <param name="configJson">The component <c>ConfigJson</c> string.</param>
    /// <param name="allowTwitch">Set to <see langword="true"/> when Twitch emotes are enabled.</param>
    /// <param name="allowFfz">Set to <see langword="true"/> when FFZ emotes are enabled.</param>
    /// <param name="allowBttv">Set to <see langword="true"/> when BTTV emotes are enabled.</param>
    /// <param name="allowSevenTv">Set to <see langword="true"/> when 7TV emotes are enabled.</param>
    private static void InspectFlyingEmotesProviders(
        string? configJson,
        ref bool allowTwitch,
        ref bool allowFfz,
        ref bool allowBttv,
        ref bool allowSevenTv)
    {
        if (string.IsNullOrWhiteSpace(configJson))
        {
            return;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(configJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            if (TryReadProviderArray(doc.RootElement, "allowedProviders", ref allowTwitch, ref allowFfz, ref allowBttv, ref allowSevenTv)
                || TryReadProviderArray(doc.RootElement, "providers", ref allowTwitch, ref allowFfz, ref allowBttv, ref allowSevenTv))
            {
                return;
            }

            if (TryReadBooleanFlag(doc.RootElement, "twitchEnabled", "enableTwitch"))
            {
                allowTwitch = true;
            }

            if (TryReadBooleanFlag(doc.RootElement, "ffzEnabled", "enableFfz"))
            {
                allowFfz = true;
            }

            if (TryReadBooleanFlag(doc.RootElement, "bttvEnabled", "enableBttv"))
            {
                allowBttv = true;
            }

            if (TryReadBooleanFlag(doc.RootElement, "sevenTvEnabled", "enableSevenTv")
                || TryReadBooleanFlag(doc.RootElement, "7tvEnabled", "enable7tv"))
            {
                allowSevenTv = true;
            }
        }
        catch (JsonException)
        {
            // Ignore malformed component ConfigJson when building CSP.
        }
    }

    /// <summary>
    /// Reads an array property containing enabled provider identifiers.
    /// </summary>
    /// <param name="root">The JSON root object.</param>
    /// <param name="propertyName">The candidate property name.</param>
    /// <param name="allowTwitch">Set to <see langword="true"/> when Twitch is listed.</param>
    /// <param name="allowFfz">Set to <see langword="true"/> when FFZ is listed.</param>
    /// <param name="allowBttv">Set to <see langword="true"/> when BTTV is listed.</param>
    /// <param name="allowSevenTv">Set to <see langword="true"/> when 7TV is listed.</param>
    /// <returns><see langword="true"/> if the property existed as a JSON array; otherwise <see langword="false"/>.</returns>
    private static bool TryReadProviderArray(
        JsonElement root,
        string propertyName,
        ref bool allowTwitch,
        ref bool allowFfz,
        ref bool allowBttv,
        ref bool allowSevenTv)
    {
        foreach (JsonProperty prop in root.EnumerateObject())
        {
            if (!string.Equals(prop.Name, propertyName, StringComparison.OrdinalIgnoreCase)
                || prop.Value.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (JsonElement item in prop.Value.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                string? value = item.GetString()?.Trim();
                if (string.IsNullOrEmpty(value))
                {
                    continue;
                }

                if (string.Equals(value, "twitch", StringComparison.OrdinalIgnoreCase))
                {
                    allowTwitch = true;
                }
                else if (string.Equals(value, "ffz", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(value, "frankerfacez", StringComparison.OrdinalIgnoreCase))
                {
                    allowFfz = true;
                }
                else if (string.Equals(value, "bttv", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(value, "betterttv", StringComparison.OrdinalIgnoreCase))
                {
                    allowBttv = true;
                }
                else if (string.Equals(value, "7tv", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(value, "seventv", StringComparison.OrdinalIgnoreCase))
                {
                    allowSevenTv = true;
                }
            }

            return true;
        }

        return false;
    }

    /// <summary>
    /// Reads a case-insensitive boolean flag matching either of two candidate property names.
    /// </summary>
    /// <param name="root">The JSON root object.</param>
    /// <param name="primaryName">Primary property name.</param>
    /// <param name="secondaryName">Secondary property name.</param>
    /// <returns><see langword="true"/> if a matching boolean property is <see langword="true"/>; otherwise <see langword="false"/>.</returns>
    private static bool TryReadBooleanFlag(JsonElement root, string primaryName, string secondaryName)
    {
        foreach (JsonProperty prop in root.EnumerateObject())
        {
            if ((string.Equals(prop.Name, primaryName, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(prop.Name, secondaryName, StringComparison.OrdinalIgnoreCase))
                && prop.Value.ValueKind == JsonValueKind.True)
            {
                return true;
            }
        }

        return false;
    }
}
