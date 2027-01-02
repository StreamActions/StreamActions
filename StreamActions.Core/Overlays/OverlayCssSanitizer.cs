/*
 * This file is part of StreamActions.
 * Copyright © 2019-2027 StreamActions Team (streamactions.github.io)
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

using ExCSS;
using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace StreamActions.Core.Overlays;

/// <summary>
/// Represents the output of <see cref="OverlayCssSanitizer"/>, including sanitized CSS and any blocked constructs.
/// </summary>
/// <param name="SanitizedCss">The sanitized, safe CSS string ready for browser-source output.</param>
/// <param name="BlockedDiagnostics">Human-readable descriptions of every blocked CSS rule, property, or URL.</param>
/// <param name="HasBlockedConstructs">Whether one or more constructs were blocked during sanitization.</param>
public sealed record CssSanitizationResult(
    string SanitizedCss,
    IReadOnlyList<string> BlockedDiagnostics,
    bool HasBlockedConstructs);

/// <summary>
/// Parser-backed CSS sanitizer and <c>[data-component-id]</c> selector scoper powered by <see cref="StylesheetParser"/>.
/// </summary>
public sealed partial class OverlayCssSanitizer
{
    /// <summary>
    /// Maximum accepted raw CSS input length in characters (128 KiB).
    /// </summary>
    public const int MaxCssLengthChars = 128 * 1024;

    /// <summary>
    /// Match timeout in milliseconds enforced on all CSS sanitization regular expressions.
    /// </summary>
    private const int _regexMatchTimeoutMs = 250;

    /// <summary>
    /// Allowlisted external font origins permitted only when <c>allowExternalFonts</c> is enabled.
    /// </summary>
    private static readonly FrozenSet<string> _allowedFontHosts = new[]
    {
        "fonts.googleapis.com",
        "fonts.gstatic.com",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Blocked legacy/non-standard CSS property names capable of script execution.
    /// </summary>
    private static readonly FrozenSet<string> _blockedPropertyNames = new[]
    {
        "behavior",
        "-moz-binding",
        "binding",
        "-o-link",
        "-o-link-source",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Matches CSS comments (<c>/* ... */</c>) for pre-scan normalization.
    /// </summary>
    [GeneratedRegex(@"/\*[\s\S]*?\*/", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, matchTimeoutMilliseconds: _regexMatchTimeoutMs)]
    private static partial Regex CssCommentRegex();

    /// <summary>
    /// Matches CSS <c>url(...)</c> functional values.
    /// </summary>
    [GeneratedRegex(@"url\(\s*(?:'([^']*)'|""([^""]*)""|([^)]*))\s*\)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, matchTimeoutMilliseconds: _regexMatchTimeoutMs)]
    private static partial Regex CssUrlFunctionRegex();

    /// <summary>
    /// Matches CSS <c>expression(</c> calls with optional intervening whitespace.
    /// </summary>
    [GeneratedRegex(@"expression\s*\(", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, matchTimeoutMilliseconds: _regexMatchTimeoutMs)]
    private static partial Regex CssExpressionRegex();

    /// <summary>
    /// Matches CSS <c>@import</c> directives in normalized text.
    /// </summary>
    [GeneratedRegex(@"(?:^|[\s;{}])@import\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, matchTimeoutMilliseconds: _regexMatchTimeoutMs)]
    private static partial Regex AtImportRegex();

    /// <summary>
    /// Matches CSS <c>@namespace</c> directives in normalized text.
    /// </summary>
    [GeneratedRegex(@"(?:^|[\s;{}])@namespace\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, matchTimeoutMilliseconds: _regexMatchTimeoutMs)]
    private static partial Regex AtNamespaceRegex();

    /// <summary>
    /// Matches valid CSS identifier tokens (keyframes names, class names).
    /// </summary>
    [GeneratedRegex(@"^[a-zA-Z_-][a-zA-Z0-9_-]*$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, matchTimeoutMilliseconds: _regexMatchTimeoutMs)]
    private static partial Regex CssIdentifierRegex();

    /// <summary>
    /// Matches <c>&lt;/style</c> HTML breakout sequences including optional whitespace.
    /// </summary>
    [GeneratedRegex(@"<\s*/\s*style", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, matchTimeoutMilliseconds: _regexMatchTimeoutMs)]
    private static partial Regex ClosingStyleTagRegex();

    /// <summary>
    /// Matches <c>:scope</c> pseudo-class tokens for component selector scoping.
    /// </summary>
    [GeneratedRegex(@":scope", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, matchTimeoutMilliseconds: _regexMatchTimeoutMs)]
    private static partial Regex ScopePseudoRegex();

    /// <summary>
    /// Matches <c>:host</c> pseudo-class tokens for component selector scoping.
    /// </summary>
    [GeneratedRegex(@":host", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, matchTimeoutMilliseconds: _regexMatchTimeoutMs)]
    private static partial Regex HostPseudoRegex();

    /// <summary>
    /// Matches local workspace Media VFS content URLs.
    /// </summary>
    [GeneratedRegex(@"^/api/workspaces/[0-9a-fA-F-]+/vfs/media/[0-9a-fA-F-]+/content(?:\?.*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, matchTimeoutMilliseconds: _regexMatchTimeoutMs)]
    private static partial Regex LocalWorkspaceMediaUrlRegex();

    /// <summary>
    /// Matches local public overlay Media VFS URLs.
    /// </summary>
    [GeneratedRegex(@"^/overlay/[^/\s?#]+/media/[^/\s?#]+(?:\?.*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, matchTimeoutMilliseconds: _regexMatchTimeoutMs)]
    private static partial Regex LocalOverlayMediaUrlRegex();

    /// <summary>
    /// Sanitizes canvas-wide custom CSS without component scoping.
    /// </summary>
    /// <param name="css">The raw CSS text.</param>
    /// <param name="allowExternalFonts">Whether allowlisted external font origins are permitted.</param>
    /// <returns>A <see cref="CssSanitizationResult"/>.</returns>
    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Injectable singleton CSS sanitizer service.")]
    public CssSanitizationResult SanitizeCanvasCss(string? css, bool allowExternalFonts) =>
        SanitizeCore(componentId: null, css, allowExternalFonts);

    /// <summary>
    /// Sanitizes component custom CSS and scopes every style selector strictly under <c>[data-component-id="&lt;guid&gt;"]</c>.
    /// </summary>
    /// <param name="componentId">The owning component identifier.</param>
    /// <param name="css">The raw component CSS text.</param>
    /// <param name="allowExternalFonts">Whether allowlisted external font origins are permitted.</param>
    /// <returns>A <see cref="CssSanitizationResult"/>.</returns>
    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Injectable singleton CSS sanitizer service.")]
    public CssSanitizationResult SanitizeAndScopeComponentCss(
        Guid componentId,
        string? css,
        bool allowExternalFonts) => componentId == Guid.Empty
            ? throw new ArgumentException("Component identifier cannot be empty.", nameof(componentId))
            : SanitizeCore(componentId, css, allowExternalFonts);

    /// <summary>
    /// Normalizes CSS escape sequences (<c>\XXXX</c> hex escapes and backslash character escapes) so obfuscated payloads cannot bypass checks.
    /// </summary>
    /// <param name="input">The raw CSS fragment.</param>
    /// <returns>The escape-decoded string.</returns>
    internal static string NormalizeCssEscapes(string input)
    {
        if (string.IsNullOrEmpty(input) || !input.Contains('\\', StringComparison.Ordinal))
        {
            return input;
        }

        StringBuilder sb = new(input.Length);
        int i = 0;
        while (i < input.Length)
        {
            char c = input[i];
            if (c != '\\' || i + 1 >= input.Length)
            {
                _ = sb.Append(c);
                i++;
                continue;
            }

            char next = input[i + 1];
            if (next is '\r' or '\n' or '\f')
            {
                // Escaped newline inside CSS string is line continuation.
                i += 2;
                if (next == '\r' && i < input.Length && input[i] == '\n')
                {
                    i++;
                }

                continue;
            }

            if (IsHexDigit(next))
            {
                int hexStart = i + 1;
                int hexCount = 0;
                while (hexStart + hexCount < input.Length && hexCount < 6 && IsHexDigit(input[hexStart + hexCount]))
                {
                    hexCount++;
                }

                ReadOnlySpan<char> hexSpan = input.AsSpan(hexStart, hexCount);
                _ = int.TryParse(hexSpan, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int codePoint)
                    && codePoint is > 0 and <= 0x10FFFF
                    && codePoint is not (>= 0xD800 and <= 0xDFFF)
                    ? sb.Append(char.ConvertFromUtf32(codePoint))
                    : sb.Append('\uFFFD');

                i = hexStart + hexCount;
                // CSS Syntax Level 3 consumes a single optional whitespace character after a hex escape.
                if (i < input.Length && input[i] is ' ' or '\t' or '\n' or '\r' or '\f')
                {
                    if (input[i] == '\r' && i + 1 < input.Length && input[i + 1] == '\n')
                    {
                        i += 2;
                    }
                    else
                    {
                        i++;
                    }
                }

                continue;
            }

            _ = sb.Append(next);
            i += 2;
        }

        return sb.ToString();
    }

    /// <summary>
    /// Core CSS sanitization pipeline shared between canvas and component-scoped modes.
    /// </summary>
    /// <param name="componentId">Optional component identifier for selector scoping.</param>
    /// <param name="css">The raw CSS text.</param>
    /// <param name="allowExternalFonts">Whether allowlisted external font origins are permitted.</param>
    /// <returns>A <see cref="CssSanitizationResult"/>.</returns>
    private static CssSanitizationResult SanitizeCore(
        Guid? componentId,
        string? css,
        bool allowExternalFonts)
    {
        if (string.IsNullOrWhiteSpace(css))
        {
            return new CssSanitizationResult(string.Empty, [], false);
        }

        if (css.Length > MaxCssLengthChars)
        {
            return new CssSanitizationResult(
                string.Empty,
                [$"Blocked CSS payload exceeding the maximum allowed length of {MaxCssLengthChars} characters."],
                true);
        }

        try
        {
            List<string> diagnostics = [];
            string commentStripped = CssCommentRegex().Replace(css, string.Empty);
            string normalizedSource = NormalizeCssEscapes(commentStripped);

            if (normalizedSource.Contains("</style", StringComparison.OrdinalIgnoreCase)
                || ClosingStyleTagRegex().IsMatch(normalizedSource))
            {
                diagnostics.Add("Blocked HTML </style> breakout attempt in CSS.");
                normalizedSource = ClosingStyleTagRegex().Replace(normalizedSource, string.Empty);
            }

            // Pre-scan normalized text for obfuscated @import / @namespace in case malformed syntax would be skipped by the parser.
            bool preDetectedImport = AtImportRegex().IsMatch(normalizedSource);
            bool preDetectedNamespace = AtNamespaceRegex().IsMatch(normalizedSource);

            StylesheetParser parser = new(
                includeUnknownRules: true,
                includeUnknownDeclarations: true,
                tolerateInvalidSelectors: true,
                tolerateInvalidValues: true,
                tolerateInvalidConstraints: true,
                preserveComments: false,
                preserveDuplicateProperties: true);

            Stylesheet stylesheet = parser.Parse(normalizedSource);
            string? scopePrefix = componentId.HasValue
                ? $"[data-component-id=\"{componentId.Value:D}\"]"
                : null;

            StringBuilder output = new();
            bool sawImportRule = false;
            bool sawNamespaceRule = false;

            foreach (IStylesheetNode node in stylesheet.Children)
            {
                switch (node)
                {
                    case IImportRule:
                        sawImportRule = true;
                        diagnostics.Add("Blocked @import rule.");
                        break;

                    case INamespaceRule:
                        sawNamespaceRule = true;
                        diagnostics.Add("Blocked @namespace rule.");
                        break;

                    default:
                        if (node is IRule rule)
                        {
                            AppendSanitizedRule(rule, scopePrefix, allowExternalFonts, diagnostics, output);
                        }

                        break;
                }
            }

            if (preDetectedImport && !sawImportRule)
            {
                diagnostics.Add("Blocked @import directive.");
            }

            if (preDetectedNamespace && !sawNamespaceRule)
            {
                diagnostics.Add("Blocked @namespace directive.");
            }

            string sanitized = output.ToString().Trim();
            return new CssSanitizationResult(
                sanitized,
                diagnostics.AsReadOnly(),
                diagnostics.Count > 0);
        }
        catch (RegexMatchTimeoutException)
        {
            return new CssSanitizationResult(
                string.Empty,
                ["Blocked CSS payload because sanitization exceeded the regular expression timeout."],
                true);
        }
    }

    /// <summary>
    /// Sanitizes an individual <see cref="IRule"/> node and appends safe output to <paramref name="output"/>.
    /// </summary>
    /// <param name="rule">The parsed CSS rule.</param>
    /// <param name="scopePrefix">Optional <c>[data-component-id="..."]</c> scope prefix.</param>
    /// <param name="allowExternalFonts">Whether allowlisted external font origins are permitted.</param>
    /// <param name="diagnostics">Diagnostic list collecting blocked construct messages.</param>
    /// <param name="output">Destination CSS output builder.</param>
    private static void AppendSanitizedRule(
        IRule rule,
        string? scopePrefix,
        bool allowExternalFonts,
        List<string> diagnostics,
        StringBuilder output)
    {
        switch (rule)
        {
            case IImportRule:
                diagnostics.Add("Blocked @import rule.");
                return;

            case INamespaceRule:
                diagnostics.Add("Blocked @namespace rule.");
                return;

            case ICharsetRule:
                diagnostics.Add("Blocked @charset rule.");
                return;

            case IStyleRule styleRule:
                AppendSanitizedStyleRule(styleRule, scopePrefix, allowExternalFonts, diagnostics, output);
                return;

            case IMediaRule mediaRule:
                AppendSanitizedGroupingRule(
                    atKeyword: "media",
                    condition: mediaRule.ConditionText,
                    rules: mediaRule.Rules,
                    scopePrefix: scopePrefix,
                    allowExternalFonts: allowExternalFonts,
                    diagnostics: diagnostics,
                    output: output);
                return;

            case ISupportsRule supportsRule:
                AppendSanitizedGroupingRule(
                    atKeyword: "supports",
                    condition: supportsRule.ConditionText,
                    rules: supportsRule.Rules,
                    scopePrefix: scopePrefix,
                    allowExternalFonts: allowExternalFonts,
                    diagnostics: diagnostics,
                    output: output);
                return;

            case IKeyframesRule keyframesRule:
                AppendSanitizedKeyframesRule(keyframesRule, allowExternalFonts, diagnostics, output);
                return;

            case IFontFaceRule fontFaceRule:
                AppendSanitizedFontFaceRule(fontFaceRule, allowExternalFonts, diagnostics, output);
                return;

            default:
                string normalizedRuleText = NormalizeCssEscapes(rule.Text ?? string.Empty).TrimStart();
                if (normalizedRuleText.StartsWith("@import", StringComparison.OrdinalIgnoreCase))
                {
                    diagnostics.Add("Blocked @import rule.");
                }
                else if (normalizedRuleText.StartsWith("@namespace", StringComparison.OrdinalIgnoreCase))
                {
                    diagnostics.Add("Blocked @namespace rule.");
                }
                else
                {
                    diagnostics.Add($"Blocked unsupported CSS rule '{rule.Type}'.");
                }

                return;
        }
    }

    /// <summary>
    /// Sanitizes and optionally scopes a standard CSS <see cref="IStyleRule"/>.
    /// </summary>
    /// <param name="styleRule">The style rule.</param>
    /// <param name="scopePrefix">Optional <c>[data-component-id="..."]</c> prefix.</param>
    /// <param name="allowExternalFonts">Whether allowlisted external font origins are permitted.</param>
    /// <param name="diagnostics">Diagnostic collector.</param>
    /// <param name="output">Destination CSS output builder.</param>
    private static void AppendSanitizedStyleRule(
        IStyleRule styleRule,
        string? scopePrefix,
        bool allowExternalFonts,
        List<string> diagnostics,
        StringBuilder output)
    {
        string rawSelector = NormalizeCssEscapes(styleRule.SelectorText ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(rawSelector))
        {
            return;
        }

        if (ContainsDangerousToken(rawSelector))
        {
            diagnostics.Add("Blocked CSS selector containing unsafe construct.");
            return;
        }

        string? safeSelector = scopePrefix is null
            ? ValidateSelectorList(rawSelector, diagnostics)
            : ScopeAndValidateSelectorList(rawSelector, scopePrefix, diagnostics);

        if (string.IsNullOrWhiteSpace(safeSelector))
        {
            return;
        }

        string declarations = SanitizeDeclarations(styleRule.Style, allowExternalFonts, diagnostics);
        if (string.IsNullOrEmpty(declarations))
        {
            return;
        }

        _ = output.Append(safeSelector)
            .Append(" { ")
            .Append(declarations)
            .AppendLine(" }");
    }

    /// <summary>
    /// Sanitizes an <c>@media</c> or <c>@supports</c> grouping rule and its nested rules.
    /// </summary>
    /// <param name="atKeyword">The at-rule keyword (<c>media</c> or <c>supports</c>).</param>
    /// <param name="condition">The rule condition text.</param>
    /// <param name="rules">The nested rules.</param>
    /// <param name="scopePrefix">Optional <c>[data-component-id="..."]</c> prefix.</param>
    /// <param name="allowExternalFonts">Whether allowlisted external font origins are permitted.</param>
    /// <param name="diagnostics">Diagnostic collector.</param>
    /// <param name="output">Destination CSS output builder.</param>
    private static void AppendSanitizedGroupingRule(
        string atKeyword,
        string? condition,
        IRuleList rules,
        string? scopePrefix,
        bool allowExternalFonts,
        List<string> diagnostics,
        StringBuilder output)
    {
        string normalizedCondition = NormalizeCssEscapes(condition ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(normalizedCondition) || ContainsDangerousToken(normalizedCondition))
        {
            diagnostics.Add($"Blocked @{atKeyword} rule with unsafe condition.");
            return;
        }

        StringBuilder inner = new();
        foreach (IRule nested in rules)
        {
            AppendSanitizedRule(nested, scopePrefix, allowExternalFonts, diagnostics, inner);
        }

        string innerText = inner.ToString().Trim();
        if (string.IsNullOrEmpty(innerText))
        {
            return;
        }

        _ = output.Append('@')
            .Append(atKeyword)
            .Append(' ')
            .Append(normalizedCondition)
            .AppendLine(" {")
            .AppendLine(innerText)
            .AppendLine("}");
    }

    /// <summary>
    /// Sanitizes an <c>@keyframes</c> rule without adding component scope prefixes to keyframe stops.
    /// </summary>
    /// <param name="keyframesRule">The keyframes rule.</param>
    /// <param name="allowExternalFonts">Whether allowlisted external font origins are permitted.</param>
    /// <param name="diagnostics">Diagnostic collector.</param>
    /// <param name="output">Destination CSS output builder.</param>
    private static void AppendSanitizedKeyframesRule(
        IKeyframesRule keyframesRule,
        bool allowExternalFonts,
        List<string> diagnostics,
        StringBuilder output)
    {
        string name = NormalizeCssEscapes(keyframesRule.Name ?? string.Empty).Trim();
        if (!CssIdentifierRegex().IsMatch(name))
        {
            diagnostics.Add($"Blocked @keyframes rule with invalid name '{name}'.");
            return;
        }

        StringBuilder inner = new();
        foreach (IRule child in keyframesRule.Rules)
        {
            if (child is not IKeyframeRule keyframe)
            {
                continue;
            }

            string keyText = NormalizeCssEscapes(keyframe.KeyText ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(keyText) || ContainsDangerousToken(keyText))
            {
                diagnostics.Add("Blocked unsafe @keyframes stop selector.");
                continue;
            }

            string declarations = SanitizeDeclarations(keyframe.Style, allowExternalFonts, diagnostics);
            if (string.IsNullOrEmpty(declarations))
            {
                continue;
            }

            _ = inner.Append("  ")
                .Append(keyText)
                .Append(" { ")
                .Append(declarations)
                .AppendLine(" }");
        }

        string innerText = inner.ToString().TrimEnd();
        if (string.IsNullOrEmpty(innerText))
        {
            return;
        }

        _ = output.Append("@keyframes ")
            .Append(name)
            .AppendLine(" {")
            .AppendLine(innerText)
            .AppendLine("}");
    }

    /// <summary>
    /// Sanitizes an <c>@font-face</c> rule by validating its source URLs and declarations.
    /// </summary>
    /// <param name="fontFaceRule">The font-face rule.</param>
    /// <param name="allowExternalFonts">Whether allowlisted external font origins are permitted.</param>
    /// <param name="diagnostics">Diagnostic collector.</param>
    /// <param name="output">Destination CSS output builder.</param>
    private static void AppendSanitizedFontFaceRule(
        IFontFaceRule fontFaceRule,
        bool allowExternalFonts,
        List<string> diagnostics,
        StringBuilder output)
    {
        // Re-parse the @font-face body as a temporary rule so ExCSS exposes all declarations uniformly.
        string rawText = NormalizeCssEscapes(fontFaceRule.Text ?? string.Empty);
        int openBrace = rawText.IndexOf('{', StringComparison.Ordinal);
        int closeBrace = rawText.LastIndexOf('}');
        if (openBrace < 0 || closeBrace <= openBrace)
        {
            return;
        }

        string innerBody = rawText[(openBrace + 1)..closeBrace];
        StylesheetParser helperParser = new(
            includeUnknownRules: true,
            includeUnknownDeclarations: true,
            tolerateInvalidSelectors: true,
            tolerateInvalidValues: true,
            tolerateInvalidConstraints: true,
            preserveComments: false,
            preserveDuplicateProperties: true);
        Stylesheet parsedBody = helperParser.Parse($"dummy {{ {innerBody} }}");
        IStyleRule? wrapperRule = parsedBody.StyleRules.FirstOrDefault();
        if (wrapperRule is null)
        {
            return;
        }

        string sanitizedDeclarations = SanitizeDeclarations(wrapperRule.Style, allowExternalFonts, diagnostics);
        if (string.IsNullOrEmpty(sanitizedDeclarations))
        {
            return;
        }

        _ = output.Append("@font-face { ")
            .Append(sanitizedDeclarations)
            .AppendLine(" }");
    }

    /// <summary>
    /// Sanitizes all declarations inside <paramref name="declaration"/> and formats the surviving safe declarations.
    /// </summary>
    /// <param name="declaration">The ExCSS declaration collection.</param>
    /// <param name="allowExternalFonts">Whether allowlisted external font origins are permitted.</param>
    /// <param name="diagnostics">Diagnostic collector.</param>
    /// <returns>The sanitized declaration list without trailing outer braces.</returns>
    private static string SanitizeDeclarations(
        StyleDeclaration declaration,
        bool allowExternalFonts,
        List<string> diagnostics)
    {
        List<string> safeParts = [];

        foreach (IProperty prop in declaration)
        {
            string propName = NormalizeCssEscapes(prop.Name ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(propName))
            {
                continue;
            }

            if (_blockedPropertyNames.Contains(propName) || ContainsDangerousToken(propName))
            {
                diagnostics.Add($"Blocked unsafe CSS property '{propName}'.");
                continue;
            }

            string rawValue = !string.IsNullOrWhiteSpace(prop.Original)
                ? prop.Original
                : prop.Value ?? string.Empty;
            string propValue = NormalizeCssEscapes(rawValue).Trim();
            if (string.IsNullOrWhiteSpace(propValue))
            {
                continue;
            }

            if (ContainsDangerousToken(propValue))
            {
                diagnostics.Add($"Blocked unsafe value in CSS property '{propName}'.");
                continue;
            }

            if (!ValidateAllUrlFunctions(propValue, allowExternalFonts, out string? urlError))
            {
                diagnostics.Add(urlError ?? $"Blocked unauthorized url() in CSS property '{propName}'.");
                continue;
            }

            string importantSuffix = prop.IsImportant ? " !important" : string.Empty;
            safeParts.Add($"{propName}: {propValue}{importantSuffix}");
        }

        return safeParts.Count == 0 ? string.Empty : string.Join("; ", safeParts) + ";";
    }

    /// <summary>
    /// Validates every <c>url(...)</c> call within <paramref name="cssValue"/> against Media VFS and external font allowlists.
    /// </summary>
    /// <param name="cssValue">The escape-normalized CSS property value.</param>
    /// <param name="allowExternalFonts">Whether allowlisted external font origins are permitted.</param>
    /// <param name="error">Outputs a diagnostic reason if any URL is rejected.</param>
    /// <returns><see langword="true"/> if all URLs (or zero URLs) are permitted; otherwise <see langword="false"/>.</returns>
    private static bool ValidateAllUrlFunctions(
        string cssValue,
        bool allowExternalFonts,
        out string? error)
    {
        error = null;
        MatchCollection matches = CssUrlFunctionRegex().Matches(cssValue);
        foreach (Match match in matches)
        {
            string rawUrl = match.Groups[1].Success
                ? match.Groups[1].Value
                : match.Groups[2].Success
                    ? match.Groups[2].Value
                    : match.Groups[3].Value;

            string candidate = NormalizeCssEscapes(rawUrl).Trim();
            if (string.IsNullOrWhiteSpace(candidate))
            {
                error = "Blocked empty url() reference in CSS.";
                return false;
            }

            if (candidate.StartsWith("//", StringComparison.Ordinal))
            {
                error = $"Blocked protocol-relative url({candidate}) in CSS.";
                return false;
            }

            if (LocalWorkspaceMediaUrlRegex().IsMatch(candidate) || LocalOverlayMediaUrlRegex().IsMatch(candidate))
            {
                continue;
            }

            if (candidate.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                error = $"Blocked data: URI in CSS url({candidate}).";
                return false;
            }

            if (Uri.TryCreate(candidate, UriKind.Absolute, out Uri? uri))
            {
                if (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                    && allowExternalFonts
                    && _allowedFontHosts.Contains(uri.Host)
                    && string.IsNullOrEmpty(uri.UserInfo))
                {
                    continue;
                }

                error = $"Blocked unauthorized external url({uri}) in CSS.";
                return false;
            }

            error = $"Blocked unauthorized url({candidate}) in CSS.";
            return false;
        }

        return true;
    }

    /// <summary>
    /// Validates a comma-separated CSS selector list for canvas-wide CSS.
    /// </summary>
    /// <param name="rawSelector">The raw selector text.</param>
    /// <param name="diagnostics">Diagnostic collector.</param>
    /// <returns>The validated selector list, or <see langword="null"/> if no valid selectors remain.</returns>
    private static string? ValidateSelectorList(string rawSelector, List<string> diagnostics)
    {
        List<string> parts = SplitTopLevelSelectors(rawSelector);
        List<string> valid = [];

        foreach (string part in parts)
        {
            if (ValidateSelectorPart(part, diagnostics))
            {
                valid.Add(part);
            }
        }

        return valid.Count == 0 ? null : string.Join(", ", valid);
    }

    /// <summary>
    /// Validates and prefixes every comma-separated selector in <paramref name="rawSelector"/> with <paramref name="scopePrefix"/>.
    /// </summary>
    /// <param name="rawSelector">The raw selector list.</param>
    /// <param name="scopePrefix">The <c>[data-component-id="..."]</c> prefix.</param>
    /// <param name="diagnostics">Diagnostic collector.</param>
    /// <returns>The scoped selector list, or <see langword="null"/> if no valid selectors remain.</returns>
    private static string? ScopeAndValidateSelectorList(
        string rawSelector,
        string scopePrefix,
        List<string> diagnostics)
    {
        List<string> parts = SplitTopLevelSelectors(rawSelector);
        List<string> scoped = [];

        foreach (string part in parts)
        {
            if (!ValidateSelectorPart(part, diagnostics))
            {
                continue;
            }

            if (part.StartsWith(scopePrefix, StringComparison.OrdinalIgnoreCase))
            {
                scoped.Add(part);
            }
            else if (part.Contains(":scope", StringComparison.OrdinalIgnoreCase))
            {
                scoped.Add(ScopePseudoRegex().Replace(part, scopePrefix));
            }
            else if (part.Contains(":host", StringComparison.OrdinalIgnoreCase))
            {
                scoped.Add(HostPseudoRegex().Replace(part, scopePrefix));
            }
            else
            {
                scoped.Add($"{scopePrefix} {part}");
            }
        }

        return scoped.Count == 0 ? null : string.Join(", ", scoped);
    }

    /// <summary>
    /// Validates an individual selector part, verifying class identifiers and rejecting unsafe constructs.
    /// </summary>
    /// <param name="selectorPart">The single selector expression.</param>
    /// <param name="diagnostics">Diagnostic collector.</param>
    /// <returns><see langword="true"/> if valid; otherwise <see langword="false"/>.</returns>
    private static bool ValidateSelectorPart(string selectorPart, List<string> diagnostics)
    {
        if (string.IsNullOrWhiteSpace(selectorPart) || ContainsDangerousToken(selectorPart))
        {
            diagnostics.Add("Blocked unsafe CSS selector.");
            return false;
        }

        return true;
    }

    /// <summary>
    /// Splits a CSS selector list on top-level commas while respecting quotes and bracket/parenthesis nesting.
    /// </summary>
    /// <param name="selectorList">The raw selector list string.</param>
    /// <returns>The trimmed non-empty selector parts.</returns>
    private static List<string> SplitTopLevelSelectors(string selectorList)
    {
        List<string> results = [];
        int parenDepth = 0;
        int bracketDepth = 0;
        char? activeQuote = null;
        int start = 0;

        for (int i = 0; i < selectorList.Length; i++)
        {
            char c = selectorList[i];
            if (activeQuote.HasValue)
            {
                if (c == '\\' && i + 1 < selectorList.Length)
                {
                    i++;
                    continue;
                }

                if (c == activeQuote.Value)
                {
                    activeQuote = null;
                }

                continue;
            }

            if (c is '"' or '\'')
            {
                activeQuote = c;
                continue;
            }

            switch (c)
            {
                case '(':
                    parenDepth++;
                    break;
                case ')':
                    parenDepth = Math.Max(0, parenDepth - 1);
                    break;
                case '[':
                    bracketDepth++;
                    break;
                case ']':
                    bracketDepth = Math.Max(0, bracketDepth - 1);
                    break;
                case ',' when parenDepth == 0 && bracketDepth == 0:
                    string segment = selectorList[start..i].Trim();
                    if (!string.IsNullOrEmpty(segment))
                    {
                        results.Add(segment);
                    }

                    start = i + 1;
                    break;
                default:
                    break;
            }
        }

        string tail = selectorList[start..].Trim();
        if (!string.IsNullOrEmpty(tail))
        {
            results.Add(tail);
        }

        return results;
    }

    /// <summary>
    /// Checks whether a normalized CSS string contains known dangerous execution or breakout tokens.
    /// </summary>
    /// <param name="normalized">The escape-normalized CSS text.</param>
    /// <returns><see langword="true"/> if a dangerous token is detected; otherwise <see langword="false"/>.</returns>
    private static bool ContainsDangerousToken(string normalized) =>
        normalized.Contains("javascript:", StringComparison.OrdinalIgnoreCase)
        || normalized.Contains("vbscript:", StringComparison.OrdinalIgnoreCase)
        || normalized.Contains("data:text/html", StringComparison.OrdinalIgnoreCase)
        || normalized.Contains("data:image/svg+xml", StringComparison.OrdinalIgnoreCase)
        || normalized.Contains("</style", StringComparison.OrdinalIgnoreCase)
        || normalized.Contains("-moz-binding", StringComparison.OrdinalIgnoreCase)
        || normalized.Contains("behavior:", StringComparison.OrdinalIgnoreCase)
        || CssExpressionRegex().IsMatch(normalized);

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="c"/> is an ASCII hexadecimal digit.
    /// </summary>
    /// <param name="c">The character to test.</param>
    /// <returns><see langword="true"/> if hexadecimal; otherwise <see langword="false"/>.</returns>
    private static bool IsHexDigit(char c) =>
        c is (>= '0' and <= '9') or (>= 'a' and <= 'f') or (>= 'A' and <= 'F');
}
