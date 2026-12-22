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

using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.RegularExpressions;

namespace StreamActions.Core.Templates;

/// <summary>
/// Parses curly-brace <c>{tag ...}</c> template strings into an immutable <see cref="TemplateNode"/> AST with structured syntax and registry diagnostics.
/// </summary>
public sealed partial class TemplateParser
{
    /// <summary>
    /// Built-in paired formatting tag names supported by <see cref="ParseOverlayTemplate"/>.
    /// </summary>
    private static readonly FrozenSet<string> _pairedOverlayTags = new[]
    {
        "color",
        "bold",
        "italic",
        "underline",
        "size",
        "font",
        "class",
        "anim",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Validates CSS class names inside overlay <c>{class "..."}</c> tags.
    /// </summary>
    [GeneratedRegex(@"^[a-zA-Z_-][a-zA-Z0-9_-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex OverlayCssClassRegex();
    /// <summary>
    /// Hard recursion ceiling to protect the parser call stack against pathological inputs with thousands of unclosed braces.
    /// </summary>
    private const int _hardRecursionLimit = TemplateExecutionLimits.MaxAstNestingDepth * 4;

    /// <summary>
    /// The raw source template text being parsed.
    /// </summary>
    private readonly string _input;

    /// <summary>
    /// Optional tag registry used to emit warnings for unknown tag names.
    /// </summary>
    private readonly ITagRegistry? _tagRegistry;

    /// <summary>
    /// Optional platform identifier used during registry validation.
    /// </summary>
    private readonly string? _platformId;

    /// <summary>
    /// Mutable list collecting parse diagnostics in source order.
    /// </summary>
    private readonly List<TemplateDiagnostic> _diagnostics = [];

    /// <summary>
    /// Current zero-based character cursor in <see cref="_input"/>.
    /// </summary>
    private int _index;

    /// <summary>
    /// Initializes a new parser state for <paramref name="input"/>.
    /// </summary>
    /// <param name="input">The raw template text.</param>
    /// <param name="tagRegistry">Optional tag registry for unknown-tag warnings.</param>
    /// <param name="platformId">Optional platform identifier for layered registry checks.</param>
    private TemplateParser(string input, ITagRegistry? tagRegistry, string? platformId)
    {
        this._input = input;
        this._tagRegistry = tagRegistry;
        this._platformId = platformId;
    }

    /// <summary>
    /// Parses <paramref name="template"/> into a <see cref="TemplateParseResult"/> containing the AST root and any syntax or validation diagnostics.
    /// </summary>
    /// <param name="template">The raw template string to parse.</param>
    /// <param name="tagRegistry">Optional tag registry; when supplied, unrecognized tag names emit <see cref="TemplateDiagnosticCode.UnknownTag"/> warnings.</param>
    /// <param name="platformId">Optional platform identifier used when checking <paramref name="tagRegistry"/>.</param>
    /// <returns>The parsed <see cref="TemplateParseResult"/>.</returns>
    public static TemplateParseResult Parse(
        string? template,
        ITagRegistry? tagRegistry = null,
        string? platformId = null)
    {
        if (string.IsNullOrEmpty(template))
        {
            return new TemplateParseResult(new LiteralNode(string.Empty), []);
        }

        TemplateParser parser = new(template, tagRegistry, platformId);
        TemplateNode root = parser.ParseTopLevel();
        return new TemplateParseResult(root, parser._diagnostics.AsReadOnly());
    }

    /// <summary>
    /// Parses an overlay template string in a single pass, supporting paired formatting tags, <c>{br}</c>, and optional scoped variable validation.
    /// </summary>
    /// <param name="template">The raw overlay template string to parse.</param>
    /// <param name="allowedVariables">Optional set of allowed scoped variable names; when supplied, unrecognized non-formatting tags emit <see cref="TemplateDiagnosticCode.UnknownTag"/> warnings.</param>
    /// <returns>The parsed <see cref="TemplateParseResult"/> containing <see cref="PairedTagNode"/> and <see cref="TagNode"/> entries.</returns>
    public static TemplateParseResult ParseOverlayTemplate(
        string? template,
        IReadOnlySet<string>? allowedVariables = null)
    {
        if (string.IsNullOrEmpty(template))
        {
            return new TemplateParseResult(new LiteralNode(string.Empty), []);
        }

        TemplateParser parser = new(template, tagRegistry: null, platformId: null);
        TemplateNode root = parser.ParseOverlayTopLevel(allowedVariables);
        return new TemplateParseResult(root, parser._diagnostics.AsReadOnly());
    }

    /// <summary>
    /// Parses top-level plain text, escape sequences, and root-level <c>{tag}</c> expressions.
    /// </summary>
    /// <returns>The root <see cref="TemplateNode"/>.</returns>
    private TemplateNode ParseTopLevel()
    {
        List<TemplateNode> nodes = [];
        StringBuilder literal = new();

        while (this._index < this._input.Length)
        {
            char c = this._input[this._index];
            if (c == '\\')
            {
                if (this.TryConsumeEscape(literal))
                {
                    continue;
                }

                _ = literal.Append('\\');
                this._index++;
                continue;
            }

            if (c == '{')
            {
                FlushLiteral(literal, nodes);
                nodes.Add(this.ParseTag(1));
                continue;
            }

            if (c == '}')
            {
                this._diagnostics.Add(new TemplateDiagnostic(
                    TemplateDiagnosticSeverity.Error,
                    TemplateDiagnosticCode.UnexpectedClosingBrace,
                    "Unexpected closing '}' brace.",
                    this._index,
                    1));
                this._index++;
                continue;
            }

            _ = literal.Append(c);
            this._index++;
        }

        FlushLiteral(literal, nodes);

        return BuildCompositeOrSingle(nodes);
    }

    /// <summary>
    /// Parses top-level overlay templates with paired formatting tags, <c>{br}</c>, and scoped variable validation.
    /// </summary>
    /// <param name="allowedVariables">Optional allowlist of variable tag names.</param>
    /// <returns>The root <see cref="TemplateNode"/>.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Overlay paired tag identifiers use canonical lowercase names.")]
    private TemplateNode ParseOverlayTopLevel(IReadOnlySet<string>? allowedVariables)
    {
        List<TemplateNode> rootNodes = [];
        StringBuilder rootLiteral = new();
        List<OpenPairedTagFrame> openFrames = [];

        while (this._index < this._input.Length)
        {
            char c = this._input[this._index];
            StringBuilder activeLiteral = openFrames.Count > 0 ? openFrames[^1].Literal : rootLiteral;

            if (c == '\\')
            {
                if (this.TryConsumeEscape(activeLiteral))
                {
                    continue;
                }

                _ = activeLiteral.Append('\\');
                this._index++;
                continue;
            }

            if (c == '{')
            {
                List<TemplateNode> activeChildren = openFrames.Count > 0 ? openFrames[^1].Children : rootNodes;
                FlushLiteral(activeLiteral, activeChildren);

                if (this.TryParseOverlayClosingTag(out int closeBracePos, out string closeTagName))
                {
                    if (string.IsNullOrEmpty(closeTagName))
                    {
                        this._diagnostics.Add(new TemplateDiagnostic(
                            TemplateDiagnosticSeverity.Error,
                            TemplateDiagnosticCode.UnexpectedClosingTag,
                            "Unexpected empty closing tag '{/}'.",
                            closeBracePos,
                            Math.Max(1, this._index - closeBracePos)));
                        continue;
                    }

                    if (openFrames.Count == 0)
                    {
                        this._diagnostics.Add(new TemplateDiagnostic(
                            TemplateDiagnosticSeverity.Error,
                            TemplateDiagnosticCode.UnexpectedClosingTag,
                            $"Unexpected closing tag '{{/{closeTagName}}}'.",
                            closeBracePos,
                            Math.Max(1, this._index - closeBracePos)));
                        continue;
                    }

                    if (string.Equals(openFrames[^1].TagName, closeTagName, StringComparison.OrdinalIgnoreCase))
                    {
                        OpenPairedTagFrame frame = openFrames[^1];
                        openFrames.RemoveAt(openFrames.Count - 1);
                        FlushLiteral(frame.Literal, frame.Children);
                        List<TemplateNode> parentChildren = openFrames.Count > 0 ? openFrames[^1].Children : rootNodes;
                        AppendMergedPart(parentChildren, new PairedTagNode(frame.TagName, frame.Arguments, BuildCompositeOrSingle(frame.Children)));
                        continue;
                    }

                    this._diagnostics.Add(new TemplateDiagnostic(
                        TemplateDiagnosticSeverity.Error,
                        TemplateDiagnosticCode.MismatchedClosingTag,
                        $"Mismatched closing tag '{{/{closeTagName}}}'; expected '{{/{openFrames[^1].TagName}}}'.",
                        closeBracePos,
                        Math.Max(1, this._index - closeBracePos)));

                    int matchIndex = -1;
                    for (int i = openFrames.Count - 1; i >= 0; i--)
                    {
                        if (string.Equals(openFrames[i].TagName, closeTagName, StringComparison.OrdinalIgnoreCase))
                        {
                            matchIndex = i;
                            break;
                        }
                    }

                    if (matchIndex >= 0)
                    {
                        for (int i = openFrames.Count - 1; i >= matchIndex; i--)
                        {
                            OpenPairedTagFrame frame = openFrames[i];
                            openFrames.RemoveAt(i);
                            FlushLiteral(frame.Literal, frame.Children);
                            List<TemplateNode> parentChildren = openFrames.Count > 0 ? openFrames[^1].Children : rootNodes;
                            AppendMergedPart(parentChildren, new PairedTagNode(frame.TagName, frame.Arguments, BuildCompositeOrSingle(frame.Children)));
                        }
                    }

                    continue;
                }

                ParsedTagInfo tagInfo = this.ParseTagCore(1 + openFrames.Count, validateRegistry: false);
                if (string.IsNullOrEmpty(tagInfo.TagName))
                {
                    continue;
                }

                if (_pairedOverlayTags.Contains(tagInfo.TagName))
                {
                    string canonicalTag = tagInfo.TagName.ToLowerInvariant();
                    if (string.Equals(canonicalTag, "class", StringComparison.Ordinal))
                    {
                        bool validClass = tagInfo.Arguments.Count == 1
                            && TryGetLiteralArgumentText(tagInfo.Arguments[0], out string className)
                            && OverlayCssClassRegex().IsMatch(className);
                        if (!validClass)
                        {
                            this._diagnostics.Add(new TemplateDiagnostic(
                                TemplateDiagnosticSeverity.Error,
                                TemplateDiagnosticCode.InvalidCssClassName,
                                "Invalid CSS class name in '{class}' tag; expected identifier matching ^[a-zA-Z_-][a-zA-Z0-9_-]*$.",
                                tagInfo.OpenBracePosition,
                                Math.Max(1, this._index - tagInfo.OpenBracePosition)));
                        }
                    }

                    openFrames.Add(new OpenPairedTagFrame(canonicalTag, tagInfo.Arguments, tagInfo.OpenBracePosition));
                    continue;
                }

                if (string.Equals(tagInfo.TagName, "br", StringComparison.OrdinalIgnoreCase))
                {
                    AppendMergedPart(activeChildren, new TagNode("br", tagInfo.Arguments));
                    continue;
                }

                if (allowedVariables is not null && !allowedVariables.Contains(tagInfo.TagName))
                {
                    this._diagnostics.Add(new TemplateDiagnostic(
                        TemplateDiagnosticSeverity.Warning,
                        TemplateDiagnosticCode.UnknownTag,
                        $"Unknown or disallowed overlay variable '{tagInfo.TagName}'.",
                        tagInfo.TagNameStart,
                        Math.Max(1, tagInfo.TagNameLength)));
                }

                AppendMergedPart(activeChildren, new TagNode(tagInfo.TagName, tagInfo.Arguments));
                continue;
            }

            if (c == '}')
            {
                this._diagnostics.Add(new TemplateDiagnostic(
                    TemplateDiagnosticSeverity.Error,
                    TemplateDiagnosticCode.UnexpectedClosingBrace,
                    "Unexpected closing '}' brace.",
                    this._index,
                    1));
                this._index++;
                continue;
            }

            _ = activeLiteral.Append(c);
            this._index++;
        }

        while (openFrames.Count > 0)
        {
            OpenPairedTagFrame unclosed = openFrames[^1];
            openFrames.RemoveAt(openFrames.Count - 1);
            this._diagnostics.Add(new TemplateDiagnostic(
                TemplateDiagnosticSeverity.Error,
                TemplateDiagnosticCode.UnclosedPairedTag,
                $"Unclosed paired tag '{{{unclosed.TagName}}}'.",
                unclosed.OpenPosition,
                unclosed.TagName.Length + 2));

            FlushLiteral(unclosed.Literal, unclosed.Children);
            List<TemplateNode> parentChildren = openFrames.Count > 0 ? openFrames[^1].Children : rootNodes;
            AppendMergedPart(parentChildren, new PairedTagNode(unclosed.TagName, unclosed.Arguments, BuildCompositeOrSingle(unclosed.Children)));
        }

        FlushLiteral(rootLiteral, rootNodes);
        return BuildCompositeOrSingle(rootNodes);
    }

    /// <summary>
    /// Attempts to consume a closing overlay tag <c>{/tagName}</c> at the current cursor.
    /// </summary>
    /// <param name="openBracePos">Outputs the opening <c>{</c> index if a closing tag was consumed.</param>
    /// <param name="closeTagName">Outputs the parsed closing tag name.</param>
    /// <returns><see langword="true"/> if a closing tag syntax was detected; otherwise <see langword="false"/>.</returns>
    private bool TryParseOverlayClosingTag(out int openBracePos, out string closeTagName)
    {
        openBracePos = this._index;
        closeTagName = string.Empty;

        int probe = this._index + 1;
        while (probe < this._input.Length && char.IsWhiteSpace(this._input[probe]))
        {
            probe++;
        }

        if (probe >= this._input.Length || this._input[probe] != '/')
        {
            return false;
        }

        this._index = probe + 1;
        StringBuilder nameBuilder = new();
        while (this._index < this._input.Length)
        {
            char ch = this._input[this._index];
            if (char.IsWhiteSpace(ch) || ch is '}' or '{' or '"')
            {
                break;
            }

            _ = nameBuilder.Append(ch);
            this._index++;
        }

        closeTagName = nameBuilder.ToString();
        this.SkipWhitespace();

        if (this._index >= this._input.Length)
        {
            this._diagnostics.Add(new TemplateDiagnostic(
                TemplateDiagnosticSeverity.Error,
                TemplateDiagnosticCode.UnclosedBrace,
                "Unclosed '{' brace in closing tag.",
                openBracePos,
                1));
        }
        else if (this._input[this._index] == '}')
        {
            this._index++;
        }
        else
        {
            while (this._index < this._input.Length && this._input[this._index] != '}')
            {
                this._index++;
            }

            if (this._index < this._input.Length && this._input[this._index] == '}')
            {
                this._index++;
            }
            else
            {
                this._diagnostics.Add(new TemplateDiagnostic(
                    TemplateDiagnosticSeverity.Error,
                    TemplateDiagnosticCode.UnclosedBrace,
                    "Unclosed '{' brace in closing tag.",
                    openBracePos,
                    1));
            }
        }

        return true;
    }

    /// <summary>
    /// Parses a <c>{tagName arg1 arg2 ...}</c> expression starting at the opening <c>{</c> brace.
    /// </summary>
    /// <param name="tagDepth">The 1-based tag nesting depth of this tag.</param>
    /// <returns>The parsed <see cref="TagNode"/>.</returns>
    private TagNode ParseTag(int tagDepth)
    {
        ParsedTagInfo info = this.ParseTagCore(tagDepth, validateRegistry: true);
        return new TagNode(info.TagName, info.Arguments);
    }

    /// <summary>
    /// Parses a <c>{tagName arg1 arg2 ...}</c> expression starting at the opening <c>{</c> brace and returns structured tag metadata.
    /// </summary>
    /// <param name="tagDepth">The 1-based tag nesting depth of this tag.</param>
    /// <param name="validateRegistry">Whether to emit <see cref="TemplateDiagnosticCode.UnknownTag"/> warnings against <see cref="_tagRegistry"/>.</param>
    /// <returns>The parsed tag metadata.</returns>
    private ParsedTagInfo ParseTagCore(int tagDepth, bool validateRegistry)
    {
        int openBracePos = this._index;
        this._index++;

        if (tagDepth > TemplateExecutionLimits.MaxAstNestingDepth)
        {
            this._diagnostics.Add(new TemplateDiagnostic(
                TemplateDiagnosticSeverity.Error,
                TemplateDiagnosticCode.MaxNestingDepthExceeded,
                $"Template nesting depth {tagDepth} exceeds maximum of {TemplateExecutionLimits.MaxAstNestingDepth}.",
                openBracePos,
                1));
        }

        if (tagDepth > _hardRecursionLimit)
        {
            this._index = this._input.Length;
            return new ParsedTagInfo(string.Empty, [], openBracePos, openBracePos, 0);
        }

        this.SkipWhitespace();

        if (this._index >= this._input.Length)
        {
            this._diagnostics.Add(new TemplateDiagnostic(
                TemplateDiagnosticSeverity.Error,
                TemplateDiagnosticCode.UnclosedBrace,
                "Unclosed '{' brace.",
                openBracePos,
                1));
            return new ParsedTagInfo(string.Empty, [], openBracePos, openBracePos, 0);
        }

        if (this._input[this._index] == '}')
        {
            int length = this._index - openBracePos + 1;
            this._diagnostics.Add(new TemplateDiagnostic(
                TemplateDiagnosticSeverity.Error,
                TemplateDiagnosticCode.EmptyTag,
                "Empty '{}' tag expression.",
                openBracePos,
                length));
            this._index++;
            return new ParsedTagInfo(string.Empty, [], openBracePos, openBracePos, 0);
        }

        int tagNameStart = this._index;
        StringBuilder tagNameBuilder = new();
        while (this._index < this._input.Length)
        {
            char c = this._input[this._index];
            if (char.IsWhiteSpace(c) || c is '}' or '{' or '"')
            {
                break;
            }

            if (c == '\\' && this.TryConsumeEscape(tagNameBuilder))
            {
                continue;
            }

            _ = tagNameBuilder.Append(c);
            this._index++;
        }

        string tagName = tagNameBuilder.ToString();
        int tagNameLength = this._index - tagNameStart;

        if (string.IsNullOrEmpty(tagName))
        {
            this._diagnostics.Add(new TemplateDiagnostic(
                TemplateDiagnosticSeverity.Error,
                TemplateDiagnosticCode.EmptyTag,
                "Missing tag name after '{'.",
                openBracePos,
                1));
        }
        else if (validateRegistry && this._tagRegistry is not null && !this._tagRegistry.IsRegistered(tagName, this._platformId))
        {
            this._diagnostics.Add(new TemplateDiagnostic(
                TemplateDiagnosticSeverity.Warning,
                TemplateDiagnosticCode.UnknownTag,
                $"Unknown tag '{tagName}'.",
                tagNameStart,
                Math.Max(1, tagNameLength)));
        }

        List<TemplateNode> arguments = [];
        while (true)
        {
            this.SkipWhitespace();

            if (this._index >= this._input.Length)
            {
                this._diagnostics.Add(new TemplateDiagnostic(
                    TemplateDiagnosticSeverity.Error,
                    TemplateDiagnosticCode.UnclosedBrace,
                    "Unclosed '{' brace.",
                    openBracePos,
                    1));
                break;
            }

            char c = this._input[this._index];
            if (c == '}')
            {
                this._index++;
                break;
            }

            if (c == '"')
            {
                arguments.Add(this.ParseQuotedArgument(tagDepth));
            }
            else
            {
                arguments.Add(this.ParseUnquotedArgument(tagDepth));
            }
        }

        return new ParsedTagInfo(tagName, arguments.AsReadOnly(), openBracePos, tagNameStart, tagNameLength);
    }

    /// <summary>
    /// Parses a double-quoted argument string as a <see cref="CompositeNode"/>, supporting escape sequences and nested tag interpolation.
    /// </summary>
    /// <param name="currentDepth">The current tag nesting depth.</param>
    /// <returns>A <see cref="CompositeNode"/> representing the quoted argument.</returns>
    private CompositeNode ParseQuotedArgument(int currentDepth)
    {
        int quoteStart = this._index;
        this._index++;

        List<TemplateNode> children = [];
        StringBuilder literal = new();
        bool closed = false;

        while (this._index < this._input.Length)
        {
            char c = this._input[this._index];
            if (c == '"')
            {
                this._index++;
                closed = true;
                break;
            }

            if (c == '\\')
            {
                if (this.TryConsumeEscape(literal))
                {
                    continue;
                }

                _ = literal.Append('\\');
                this._index++;
                continue;
            }

            if (c == '{')
            {
                FlushLiteral(literal, children);
                children.Add(this.ParseTag(currentDepth + 1));
                continue;
            }

            if (c == '}')
            {
                this._diagnostics.Add(new TemplateDiagnostic(
                    TemplateDiagnosticSeverity.Error,
                    TemplateDiagnosticCode.UnexpectedClosingBrace,
                    "Unexpected closing '}' brace inside quoted string.",
                    this._index,
                    1));
                this._index++;
                continue;
            }

            _ = literal.Append(c);
            this._index++;
        }

        if (!closed)
        {
            this._diagnostics.Add(new TemplateDiagnostic(
                TemplateDiagnosticSeverity.Error,
                TemplateDiagnosticCode.UnclosedQuote,
                "Unclosed quoted string argument.",
                quoteStart,
                1));
        }

        FlushLiteral(literal, children);
        return new CompositeNode(children.AsReadOnly());
    }

    /// <summary>
    /// Parses an unquoted word, inline tag, or key-value <c>key="..."</c> argument until whitespace or a closing <c>}</c> brace.
    /// </summary>
    /// <param name="currentDepth">The current tag nesting depth.</param>
    /// <returns>A <see cref="TemplateNode"/> representing the parsed argument.</returns>
    private TemplateNode ParseUnquotedArgument(int currentDepth)
    {
        List<TemplateNode> parts = [];
        StringBuilder literal = new();

        while (this._index < this._input.Length)
        {
            char c = this._input[this._index];
            if (char.IsWhiteSpace(c) || c == '}')
            {
                break;
            }

            if (c == '"')
            {
                FlushLiteral(literal, parts);
                CompositeNode quoted = this.ParseQuotedArgument(currentDepth);
                foreach (TemplateNode child in quoted.Children)
                {
                    AppendMergedPart(parts, child);
                }

                continue;
            }

            if (c == '{')
            {
                FlushLiteral(literal, parts);
                parts.Add(this.ParseTag(currentDepth + 1));
                continue;
            }

            if (c == '\\')
            {
                if (this.TryConsumeEscape(literal))
                {
                    continue;
                }

                _ = literal.Append('\\');
                this._index++;
                continue;
            }

            _ = literal.Append(c);
            this._index++;
        }

        FlushLiteral(literal, parts);

        return parts.Count == 0
            ? new LiteralNode(string.Empty)
            : parts.Count == 1
            ? parts[0]
            : new CompositeNode(parts.AsReadOnly());
    }

    /// <summary>
    /// Consumes a recognized backslash escape sequence (<c>\{</c>, <c>\}</c>, <c>\"</c>, <c>\\</c>) at the current cursor.
    /// </summary>
    /// <param name="target">The destination string builder.</param>
    /// <returns><see langword="true"/> if an escape sequence was consumed; otherwise, <see langword="false"/>.</returns>
    private bool TryConsumeEscape(StringBuilder target)
    {
        if (this._index + 1 >= this._input.Length)
        {
            return false;
        }

        char next = this._input[this._index + 1];
        if (next is '{' or '}' or '"' or '\\')
        {
            _ = target.Append(next);
            this._index += 2;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Advances the cursor past any whitespace characters.
    /// </summary>
    private void SkipWhitespace()
    {
        while (this._index < this._input.Length && char.IsWhiteSpace(this._input[this._index]))
        {
            this._index++;
        }
    }

    /// <summary>
    /// Flushes accumulated text from <paramref name="literal"/> into <paramref name="nodes"/> if non-empty.
    /// </summary>
    /// <param name="literal">The pending literal character buffer.</param>
    /// <param name="nodes">The destination AST node list.</param>
    private static void FlushLiteral(StringBuilder literal, List<TemplateNode> nodes)
    {
        if (literal.Length == 0)
        {
            return;
        }

        AppendMergedPart(nodes, new LiteralNode(literal.ToString()));
        _ = literal.Clear();
    }

    /// <summary>
    /// Appends a child node while coalescing adjacent <see cref="LiteralNode"/> instances.
    /// </summary>
    /// <param name="nodes">The destination node list.</param>
    /// <param name="node">The node to append.</param>
    private static void AppendMergedPart(List<TemplateNode> nodes, TemplateNode node)
    {
        if (node is LiteralNode newLiteral && nodes.Count > 0 && nodes[^1] is LiteralNode prevLiteral)
        {
            nodes[^1] = new LiteralNode(prevLiteral.Text + newLiteral.Text);
            return;
        }

        nodes.Add(node);
    }

    /// <summary>
    /// Collapses a list of child AST nodes into a single <see cref="LiteralNode"/>, single child, or <see cref="CompositeNode"/>.
    /// </summary>
    /// <param name="nodes">The child AST nodes.</param>
    /// <returns>The collapsed <see cref="TemplateNode"/>.</returns>
    private static TemplateNode BuildCompositeOrSingle(List<TemplateNode> nodes) =>
        nodes.Count == 0
            ? new LiteralNode(string.Empty)
            : nodes.Count == 1
            ? nodes[0]
            : new CompositeNode(nodes.AsReadOnly());

    /// <summary>
    /// Extracts static literal text from an argument node (supporting quoted <see cref="CompositeNode"/> wrappers).
    /// </summary>
    /// <param name="node">The argument AST node.</param>
    /// <param name="text">The extracted literal text.</param>
    /// <returns><see langword="true"/> if the argument consists solely of static literal text; otherwise <see langword="false"/>.</returns>
    private static bool TryGetLiteralArgumentText(TemplateNode node, out string text)
    {
        switch (node)
        {
            case LiteralNode literal:
                text = literal.Text;
                return true;

            case CompositeNode composite:
                StringBuilder sb = new();
                foreach (TemplateNode child in composite.Children)
                {
                    if (child is not LiteralNode childLiteral)
                    {
                        text = string.Empty;
                        return false;
                    }

                    _ = sb.Append(childLiteral.Text);
                }

                text = sb.ToString();
                return true;

            default:
                text = string.Empty;
                return false;
        }
    }

    /// <summary>
    /// Captures parsed tag name, arguments, and source spans returned by <see cref="ParseTagCore"/>.
    /// </summary>
    /// <param name="TagName">The parsed tag name.</param>
    /// <param name="Arguments">The parsed tag arguments.</param>
    /// <param name="OpenBracePosition">The zero-based index of the opening <c>{</c> brace.</param>
    /// <param name="TagNameStart">The zero-based index where the tag name started.</param>
    /// <param name="TagNameLength">The raw character span length of the tag name.</param>
    private readonly record struct ParsedTagInfo(
        string TagName,
        IReadOnlyList<TemplateNode> Arguments,
        int OpenBracePosition,
        int TagNameStart,
        int TagNameLength);

    /// <summary>
    /// Tracks an open paired overlay formatting tag on the parser stack.
    /// </summary>
    /// <param name="tagName">The canonical paired tag name.</param>
    /// <param name="arguments">The parsed tag arguments.</param>
    /// <param name="openPosition">The zero-based source index of the opening tag.</param>
    private sealed class OpenPairedTagFrame(string tagName, IReadOnlyList<TemplateNode> arguments, int openPosition)
    {
        /// <summary>
        /// Gets the canonical paired tag name.
        /// </summary>
        public string TagName { get; } = tagName;

        /// <summary>
        /// Gets the opening tag arguments.
        /// </summary>
        public IReadOnlyList<TemplateNode> Arguments { get; } = arguments;

        /// <summary>
        /// Gets the zero-based source index of the opening tag.
        /// </summary>
        public int OpenPosition { get; } = openPosition;

        /// <summary>
        /// Gets the accumulated child AST nodes inside this paired tag.
        /// </summary>
        public List<TemplateNode> Children { get; } = [];

        /// <summary>
        /// Gets the pending literal character buffer inside this paired tag.
        /// </summary>
        public StringBuilder Literal { get; } = new();
    }
}
