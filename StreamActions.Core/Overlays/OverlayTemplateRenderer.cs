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

using StreamActions.Core.Templates;
using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace StreamActions.Core.Overlays;

/// <summary>
/// Safely renders a parsed overlay <see cref="TemplateNode"/> AST into controlled HTML using allowlisted tags, styles, and strictly HTML-encoded literal text.
/// </summary>
public sealed partial class OverlayTemplateRenderer
{
    /// <summary>
    /// Allowlisted animation identifiers accepted by <c>{anim "..."}</c> tags.
    /// </summary>
    private static readonly FrozenSet<string> _allowedAnimations = new[]
    {
        "wiggle",
        "bounce",
        "pulse",
        "rainbow",
        "shake",
        "fade",
        "float",
        "glow",
        "slide-up",
        "zoom",
        "none",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Standard CSS named color keywords permitted by <c>{color ...}</c> tags.
    /// </summary>
    private static readonly FrozenSet<string> _namedCssColors = new[]
    {
        "aliceblue", "antiquewhite", "aqua", "aquamarine", "azure", "beige", "bisque", "black",
        "blanchedalmond", "blue", "blueviolet", "brown", "burlywood", "cadetblue", "chartreuse",
        "chocolate", "coral", "cornflowerblue", "cornsilk", "crimson", "currentcolor", "cyan",
        "darkblue", "darkcyan", "darkgoldenrod", "darkgray", "darkgreen", "darkgrey", "darkkhaki",
        "darkmagenta", "darkolivegreen", "darkorange", "darkorchid", "darkred", "darksalmon",
        "darkseagreen", "darkslateblue", "darkslategray", "darkslategrey", "darkturquoise",
        "darkviolet", "deeppink", "deepskyblue", "dimgray", "dimgrey", "dodgerblue", "firebrick",
        "floralwhite", "forestgreen", "fuchsia", "gainsboro", "ghostwhite", "gold", "goldenrod",
        "gray", "green", "greenyellow", "grey", "honeydew", "hotpink", "indianred", "indigo",
        "ivory", "khaki", "lavender", "lavenderblush", "lawngreen", "lemonchiffon", "lightblue",
        "lightcoral", "lightcyan", "lightgoldenrodyellow", "lightgray", "lightgreen", "lightgrey",
        "lightpink", "lightsalmon", "lightseagreen", "lightskyblue", "lightslategray",
        "lightslategrey", "lightsteelblue", "lightyellow", "lime", "limegreen", "linen", "magenta",
        "maroon", "mediumaquamarine", "mediumblue", "mediumorchid", "mediumpurple",
        "mediumseagreen", "mediumslateblue", "mediumspringgreen", "mediumturquoise",
        "mediumvioletred", "midnightblue", "mintcream", "mistyrose", "moccasin", "navajowhite",
        "navy", "oldlace", "olive", "olivedrab", "orange", "orangered", "orchid", "palegoldenrod",
        "palegreen", "paleturquoise", "palevioletred", "papayawhip", "peachpuff", "peru", "pink",
        "plum", "powderblue", "purple", "rebeccapurple", "red", "rosybrown", "royalblue",
        "saddlebrown", "salmon", "sandybrown", "seagreen", "seashell", "sienna", "silver",
        "skyblue", "slateblue", "slategray", "slategrey", "snow", "springgreen", "steelblue",
        "tan", "teal", "thistle", "tomato", "transparent", "turquoise", "violet", "wheat",
        "white", "whitesmoke", "yellow", "yellowgreen",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Validates strict CSS class identifiers for <c>{class "..."}</c>.
    /// </summary>
    [GeneratedRegex(@"^[a-zA-Z_-][a-zA-Z0-9_-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex CssClassRegex();

    /// <summary>
    /// Validates hexadecimal CSS colors (<c>#RGB</c>, <c>#RGBA</c>, <c>#RRGGBB</c>, <c>#RRGGBBAA</c>).
    /// </summary>
    [GeneratedRegex(@"^#(?:[0-9a-fA-F]{3}|[0-9a-fA-F]{4}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$", RegexOptions.CultureInvariant)]
    private static partial Regex HexColorRegex();

    /// <summary>
    /// Validates functional CSS color expressions (<c>rgb(...)</c>, <c>rgba(...)</c>, <c>hsl(...)</c>, <c>hsla(...)</c>).
    /// </summary>
    [GeneratedRegex(@"^(?:rgba?|hsla?)\(\s*[0-9.+%\s,/]+\)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FunctionalColorRegex();

    /// <summary>
    /// Validates CSS font sizes (<c>px</c>, <c>em</c>, <c>rem</c>, <c>%</c>).
    /// </summary>
    [GeneratedRegex(@"^(?:\d+(?:\.\d+)?|\.\d+)(?:px|em|rem|%)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FontSizeRegex();

    /// <summary>
    /// Validates safe CSS font family strings without semicolons, <c>url(</c>, braces, or angle brackets.
    /// </summary>
    [GeneratedRegex(@"^[a-zA-Z0-9\s,'-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex FontFamilyRegex();

    /// <summary>
    /// Parses <paramref name="template"/> with <see cref="TemplateParser.ParseOverlayTemplate"/> and renders controlled HTML against <paramref name="variables"/>.
    /// </summary>
    /// <param name="template">The raw overlay template text.</param>
    /// <param name="variables">Resolved runtime variable dictionary.</param>
    /// <param name="allowedVariables">Optional set of allowed variable names for parse diagnostics.</param>
    /// <returns>Sanitized HTML containing only controlled <c>&lt;span&gt;</c> and <c>&lt;br&gt;</c> elements and HTML-encoded text.</returns>
    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Injectable singleton overlay template renderer service.")]
    public string RenderHtml(
        string? template,
        IReadOnlyDictionary<string, string>? variables = null,
        IReadOnlySet<string>? allowedVariables = null)
    {
        if (string.IsNullOrEmpty(template))
        {
            return string.Empty;
        }

        TemplateParseResult parsed = TemplateParser.ParseOverlayTemplate(template, allowedVariables);
        return this.RenderHtml(parsed.Root, variables);
    }

    /// <summary>
    /// Renders an already-parsed <see cref="TemplateNode"/> AST into controlled HTML against <paramref name="variables"/>.
    /// </summary>
    /// <param name="root">The root AST node.</param>
    /// <param name="variables">Resolved runtime variable dictionary.</param>
    /// <returns>Sanitized HTML containing only controlled <c>&lt;span&gt;</c> and <c>&lt;br&gt;</c> elements and HTML-encoded text.</returns>
    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Injectable singleton overlay template renderer service.")]
    public string RenderHtml(
        TemplateNode root,
        IReadOnlyDictionary<string, string>? variables = null)
    {
        ArgumentNullException.ThrowIfNull(root);

        StringBuilder builder = new();
        RenderNodeHtml(root, variables, builder);
        return builder.ToString();
    }

    /// <summary>
    /// Recursively renders a single <see cref="TemplateNode"/> into <paramref name="builder"/>.
    /// </summary>
    /// <param name="node">The AST node to render.</param>
    /// <param name="variables">Resolved runtime variable dictionary.</param>
    /// <param name="builder">The destination HTML string builder.</param>
    private static void RenderNodeHtml(
        TemplateNode node,
        IReadOnlyDictionary<string, string>? variables,
        StringBuilder builder)
    {
        switch (node)
        {
            case LiteralNode literal:
                _ = builder.Append(WebUtility.HtmlEncode(literal.Text));
                break;

            case CompositeNode composite:
                foreach (TemplateNode child in composite.Children)
                {
                    RenderNodeHtml(child, variables, builder);
                }

                break;

            case TagNode tag:
                if (string.Equals(tag.TagName, "br", StringComparison.OrdinalIgnoreCase))
                {
                    _ = builder.Append("<br>");
                }
                else
                {
                    string resolved = ResolveVariable(tag.TagName, variables);
                    _ = builder.Append(WebUtility.HtmlEncode(resolved));
                }

                break;

            case PairedTagNode paired:
                RenderPairedTagHtml(paired, variables, builder);
                break;

            default:
                break;
        }
    }

    /// <summary>
    /// Renders a <see cref="PairedTagNode"/> as a controlled <c>&lt;span&gt;</c> when its formatting arguments pass strict validation.
    /// </summary>
    /// <param name="paired">The paired formatting AST node.</param>
    /// <param name="variables">Resolved runtime variable dictionary.</param>
    /// <param name="builder">The destination HTML string builder.</param>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "HTML tag and animation attribute identifiers require lowercase normalization.")]
    private static void RenderPairedTagHtml(
        PairedTagNode paired,
        IReadOnlyDictionary<string, string>? variables,
        StringBuilder builder)
    {
        string normalizedTag = paired.TagName.ToLowerInvariant();
        string? rawSingleArg = paired.Arguments.Count == 1
            ? EvaluatePlainText(paired.Arguments[0], variables).Trim()
            : null;
        string? joinedArgs = paired.Arguments.Count > 0
            ? string.Join(' ', paired.Arguments.Select(arg => EvaluatePlainText(arg, variables).Trim())).Trim()
            : null;

        switch (normalizedTag)
        {
            case "bold":
                WrapSpan(builder, "style=\"font-weight:700\"", paired.Body, variables);
                break;

            case "italic":
                WrapSpan(builder, "style=\"font-style:italic\"", paired.Body, variables);
                break;

            case "underline":
                WrapSpan(builder, "style=\"text-decoration:underline\"", paired.Body, variables);
                break;

            case "color":
                if (TryValidateColor(joinedArgs, out string safeColor))
                {
                    WrapSpan(builder, $"style=\"color:{WebUtility.HtmlEncode(safeColor)}\"", paired.Body, variables);
                }
                else
                {
                    RenderNodeHtml(paired.Body, variables, builder);
                }

                break;

            case "size":
                if (TryValidateFontSize(joinedArgs, out string safeSize))
                {
                    WrapSpan(builder, $"style=\"font-size:{WebUtility.HtmlEncode(safeSize)}\"", paired.Body, variables);
                }
                else
                {
                    RenderNodeHtml(paired.Body, variables, builder);
                }

                break;

            case "font":
                if (TryValidateFontFamily(joinedArgs, out string safeFont))
                {
                    WrapSpan(builder, $"style=\"font-family:{WebUtility.HtmlEncode(safeFont)}\"", paired.Body, variables);
                }
                else
                {
                    RenderNodeHtml(paired.Body, variables, builder);
                }

                break;

            case "class":
                if (!string.IsNullOrEmpty(rawSingleArg) && CssClassRegex().IsMatch(rawSingleArg))
                {
                    WrapSpan(builder, $"class=\"{WebUtility.HtmlEncode(rawSingleArg)}\"", paired.Body, variables);
                }
                else
                {
                    RenderNodeHtml(paired.Body, variables, builder);
                }

                break;

            case "anim":
                if (!string.IsNullOrEmpty(rawSingleArg) && _allowedAnimations.Contains(rawSingleArg))
                {
                    string animLower = rawSingleArg.ToLowerInvariant();
                    WrapSpan(builder, $"data-overlay-anim=\"{WebUtility.HtmlEncode(animLower)}\"", paired.Body, variables);
                }
                else
                {
                    RenderNodeHtml(paired.Body, variables, builder);
                }

                break;

            default:
                RenderNodeHtml(paired.Body, variables, builder);
                break;
        }
    }

    /// <summary>
    /// Wraps the rendered body of <paramref name="body"/> in a <c>&lt;span&gt;</c> element carrying <paramref name="attributeText"/>.
    /// </summary>
    /// <param name="builder">The destination HTML string builder.</param>
    /// <param name="attributeText">The pre-validated attribute string.</param>
    /// <param name="body">The inner AST node to render.</param>
    /// <param name="variables">Resolved runtime variable dictionary.</param>
    private static void WrapSpan(
        StringBuilder builder,
        string attributeText,
        TemplateNode body,
        IReadOnlyDictionary<string, string>? variables)
    {
        _ = builder.Append('<').Append("span ").Append(attributeText).Append('>');
        RenderNodeHtml(body, variables, builder);
        _ = builder.Append("</span>");
    }

    /// <summary>
    /// Evaluates an AST argument node as plain text without HTML encoding.
    /// </summary>
    /// <param name="node">The argument node.</param>
    /// <param name="variables">Resolved runtime variable dictionary.</param>
    /// <returns>The plain string representation.</returns>
    private static string EvaluatePlainText(TemplateNode node, IReadOnlyDictionary<string, string>? variables)
    {
        switch (node)
        {
            case LiteralNode literal:
                return literal.Text;

            case CompositeNode composite:
                StringBuilder sb = new();
                foreach (TemplateNode child in composite.Children)
                {
                    _ = sb.Append(EvaluatePlainText(child, variables));
                }

                return sb.ToString();

            case TagNode tag:
                return string.Equals(tag.TagName, "br", StringComparison.OrdinalIgnoreCase)
                    ? "\n"
                    : ResolveVariable(tag.TagName, variables);

            case PairedTagNode paired:
                return EvaluatePlainText(paired.Body, variables);

            default:
                return string.Empty;
        }
    }

    /// <summary>
    /// Resolves a variable name from <paramref name="variables"/> using exact match then case-insensitive fallback.
    /// </summary>
    /// <param name="tagName">The variable name.</param>
    /// <param name="variables">The variable dictionary.</param>
    /// <returns>The raw variable value, or <see cref="string.Empty"/> when missing.</returns>
    private static string ResolveVariable(string tagName, IReadOnlyDictionary<string, string>? variables)
    {
        if (variables is null || string.IsNullOrEmpty(tagName))
        {
            return string.Empty;
        }

        if (variables.TryGetValue(tagName, out string? value))
        {
            return value ?? string.Empty;
        }

        foreach (KeyValuePair<string, string> pair in variables)
        {
            if (string.Equals(pair.Key, tagName, StringComparison.OrdinalIgnoreCase))
            {
                return pair.Value ?? string.Empty;
            }
        }

        return string.Empty;
    }

    /// <summary>
    /// Validates a CSS color token against hex, functional rgb/hsl, and named CSS keyword allowlists.
    /// </summary>
    /// <param name="rawColor">The raw color argument.</param>
    /// <param name="safeColor">The validated color string.</param>
    /// <returns><see langword="true"/> if valid; otherwise <see langword="false"/>.</returns>
    internal static bool TryValidateColor(string? rawColor, out string safeColor)
    {
        safeColor = string.Empty;
        if (string.IsNullOrWhiteSpace(rawColor))
        {
            return false;
        }

        string trimmed = rawColor.Trim();
        if (HexColorRegex().IsMatch(trimmed)
            || FunctionalColorRegex().IsMatch(trimmed)
            || _namedCssColors.Contains(trimmed))
        {
            safeColor = trimmed;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Validates a CSS font-size token against strict numeric <c>px</c>, <c>em</c>, <c>rem</c>, or <c>%</c> units.
    /// </summary>
    /// <param name="rawSize">The raw font-size argument.</param>
    /// <param name="safeSize">The validated font-size string.</param>
    /// <returns><see langword="true"/> if valid; otherwise <see langword="false"/>.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "CSS font-size units require lowercase normalization.")]
    internal static bool TryValidateFontSize(string? rawSize, out string safeSize)
    {
        safeSize = string.Empty;
        if (string.IsNullOrWhiteSpace(rawSize))
        {
            return false;
        }

        string trimmed = rawSize.Trim();
        if (!FontSizeRegex().IsMatch(trimmed))
        {
            return false;
        }

        safeSize = trimmed.ToLower(CultureInfo.InvariantCulture);
        return true;
    }

    /// <summary>
    /// Validates a CSS font-family token without semicolons, <c>url(</c>, braces, or angle brackets.
    /// </summary>
    /// <param name="rawFont">The raw font-family argument.</param>
    /// <param name="safeFont">The validated font-family string.</param>
    /// <returns><see langword="true"/> if valid; otherwise <see langword="false"/>.</returns>
    internal static bool TryValidateFontFamily(string? rawFont, out string safeFont)
    {
        safeFont = string.Empty;
        if (string.IsNullOrWhiteSpace(rawFont))
        {
            return false;
        }

        string trimmed = rawFont.Trim();
        if (trimmed.Length > 128
            || trimmed.Contains("url(", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("expression(", StringComparison.OrdinalIgnoreCase)
            || !FontFamilyRegex().IsMatch(trimmed))
        {
            return false;
        }

        safeFont = trimmed;
        return true;
    }
}
