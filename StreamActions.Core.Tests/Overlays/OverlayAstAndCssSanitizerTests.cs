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

using FluentAssertions;
using StreamActions.Core.Overlays;
using StreamActions.Core.Templates;
using Xunit;

namespace StreamActions.Core.Tests.Overlays;

/// <summary>
/// Unit tests for overlay paired-tag AST parsing, safe HTML rendering, <see cref="OverlayCssSanitizer"/>, and the 18-component <see cref="IOverlayComponentCatalog"/>.
/// </summary>
public sealed class OverlayAstAndCssSanitizerTests
{
    #region ParseOverlayTemplate

    /// <summary>
    /// Verifies that all paired formatting tags and <c>{br}</c> parse into <see cref="PairedTagNode"/> and <see cref="TagNode"/> trees without errors.
    /// </summary>
    [Fact]
    [Trait("Member", "ParseOverlayTemplate")]
    public void ParseOverlayTemplateAllPairedTagsAndLineBreakProducesExpectedAst()
    {
        HashSet<string> allowedVars = new(StringComparer.OrdinalIgnoreCase) { "username", "amount" };
        string template =
            "{color #ff5500}{bold}{username}{/bold}{/color} cheered " +
            "{italic}{underline}{size 24px}{font Inter}{class \"highlight-box\"}{anim \"pulse\"}{amount}{/anim}{/class}{/font}{/size}{/underline}{/italic}" +
            "{br}Thanks!";

        TemplateParseResult result = TemplateParser.ParseOverlayTemplate(template, allowedVars);

        _ = result.IsValid.Should().BeTrue();
        _ = result.Diagnostics.Should().BeEmpty();
        CompositeNode root = result.Root.Should().BeOfType<CompositeNode>().Subject;

        PairedTagNode colorNode = root.Children[0].Should().BeOfType<PairedTagNode>().Subject;
        _ = colorNode.TagName.Should().Be("color");
        PairedTagNode boldNode = colorNode.Body.Should().BeOfType<PairedTagNode>().Subject;
        _ = boldNode.TagName.Should().Be("bold");
        _ = boldNode.Body.Should().BeOfType<TagNode>().Which.TagName.Should().Be("username");

        PairedTagNode animNode = root.Children[2]
            .Should().BeOfType<PairedTagNode>().Which.Body
            .Should().BeOfType<PairedTagNode>().Which.Body
            .Should().BeOfType<PairedTagNode>().Which.Body
            .Should().BeOfType<PairedTagNode>().Which.Body
            .Should().BeOfType<PairedTagNode>().Which.Body
            .Should().BeOfType<PairedTagNode>().Subject;
        _ = animNode.TagName.Should().Be("anim");
        _ = animNode.Body.Should().BeOfType<TagNode>().Which.TagName.Should().Be("amount");

        _ = root.Children[3].Should().BeOfType<TagNode>().Which.TagName.Should().Be("br");
        _ = root.Children[4].Should().BeOfType<LiteralNode>().Which.Text.Should().Be("Thanks!");
    }

    /// <summary>
    /// Verifies that unclosed, unexpected, mismatched paired tags and invalid CSS class names emit exact diagnostic codes.
    /// </summary>
    [Theory]
    [InlineData("{bold}hello", TemplateDiagnosticCode.UnclosedPairedTag)]
    [InlineData("hello{/bold}", TemplateDiagnosticCode.UnexpectedClosingTag)]
    [InlineData("{bold}{italic}hello{/bold}", TemplateDiagnosticCode.MismatchedClosingTag)]
    [InlineData("{class \"bad class!\"}x{/class}", TemplateDiagnosticCode.InvalidCssClassName)]
    [InlineData("{class \"123bad\"}x{/class}", TemplateDiagnosticCode.InvalidCssClassName)]
    [InlineData("{class \"\"}x{/class}", TemplateDiagnosticCode.InvalidCssClassName)]
    [Trait("Member", "ParseOverlayTemplate")]
    public void ParseOverlayTemplateMalformedPairedTagsOrInvalidClassEmitsExpectedErrorDiagnostic(
        string template,
        TemplateDiagnosticCode expectedCode)
    {
        TemplateParseResult result = TemplateParser.ParseOverlayTemplate(template);

        _ = result.HasErrors.Should().BeTrue();
        _ = result.Diagnostics.Should().Contain(d =>
            d.Severity == TemplateDiagnosticSeverity.Error && d.Code == expectedCode);
    }

    /// <summary>
    /// Verifies that disallowed scoped variable names emit <see cref="TemplateDiagnosticCode.UnknownTag"/> when <c>allowedVariables</c> is provided.
    /// </summary>
    [Fact]
    [Trait("Member", "ParseOverlayTemplate")]
    public void ParseOverlayTemplateDisallowedVariableEmitsUnknownTagWarning()
    {
        HashSet<string> allowed = new(StringComparer.OrdinalIgnoreCase) { "username" };

        TemplateParseResult result = TemplateParser.ParseOverlayTemplate("{bold}{username} {secret_token}{/bold}", allowed);

        _ = result.IsValid.Should().BeTrue();
        _ = result.Diagnostics.Should().ContainSingle(d =>
            d.Code == TemplateDiagnosticCode.UnknownTag && d.Message.Contains("secret_token", StringComparison.Ordinal));
    }

    #endregion

    #region RenderHtml

    /// <summary>
    /// Verifies that literal text and resolved variables are HTML-encoded and never re-parsed as HTML or template AST.
    /// </summary>
    [Fact]
    [Trait("Member", "RenderHtml")]
    public void RenderHtmlLiteralAndVariablePayloadsAreStrictlyHtmlEncodedAndNeverReparsed()
    {
        OverlayTemplateRenderer renderer = new();
        Dictionary<string, string> vars = new(StringComparer.Ordinal)
        {
            ["username"] = "<script>alert(1)</script> {bold}not-bold{/bold}",
            ["message"] = "<b>hi</b> & \"quotes\"",
        };

        string html = renderer.RenderHtml(
            "{bold}{username}{/bold}{br}<img src=x onerror=alert(1)> {message}",
            vars);

        _ = html.Should().NotContain("<script>");
        _ = html.Should().NotContain("<img");
        _ = html.Should().NotContain("<b>hi</b>");
        _ = html.Should().Contain("&lt;script&gt;alert(1)&lt;/script&gt; {bold}not-bold{/bold}");
        _ = html.Should().Contain("<br>&lt;img src=x onerror=alert(1)&gt; &lt;b&gt;hi&lt;/b&gt; &amp; &quot;quotes&quot;");
        _ = html.Should().StartWith("<span style=\"font-weight:700\">");
    }

    /// <summary>
    /// Verifies that all controlled styling tags render safe <c>&lt;span&gt;</c> markup while invalid tag arguments are stripped.
    /// </summary>
    [Fact]
    [Trait("Member", "RenderHtml")]
    public void RenderHtmlControlledFormattingTagsValidatesColorsSizesFontsClassesAndAnimations()
    {
        OverlayTemplateRenderer renderer = new();

        string safeHtml = renderer.RenderHtml(
            "{color #9146ff}A{/color}" +
            "{size 18px}B{/size}" +
            "{font 'Fira Code', sans-serif}C{/font}" +
            "{class \"emote-badge\"}D{/class}" +
            "{anim \"rainbow\"}E{/anim}" +
            "{italic}F{/italic}" +
            "{underline}G{/underline}");

        _ = safeHtml.Should().Contain("<span style=\"color:#9146ff\">A</span>");
        _ = safeHtml.Should().Contain("<span style=\"font-size:18px\">B</span>");
        _ = safeHtml.Should().Contain("<span style=\"font-family:&#39;Fira Code&#39;, sans-serif\">C</span>");
        _ = safeHtml.Should().Contain("<span class=\"emote-badge\">D</span>");
        _ = safeHtml.Should().Contain("<span data-overlay-anim=\"rainbow\">E</span>");
        _ = safeHtml.Should().Contain("<span style=\"font-style:italic\">F</span>");
        _ = safeHtml.Should().Contain("<span style=\"text-decoration:underline\">G</span>");

        string unsafeInjections = renderer.RenderHtml(
            "{color \"red;background:url(evil)\"}A{/color}" +
            "{size \"12px;width:999px\"}B{/size}" +
            "{font \"Arial;url(https://evil.com)\"}C{/font}" +
            "{class \"bad class\"}D{/class}" +
            "{anim \"evil-anim\"}E{/anim}");

        _ = unsafeInjections.Should().Be("ABCDE");
    }

    #endregion

    #region SanitizeCanvasCss

    /// <summary>
    /// Verifies that <see cref="OverlayCssSanitizer"/> blocks dangerous CSS directives, obfuscated escapes, unauthorized URLs, and HTML breakouts.
    /// </summary>
    [Theory]
    [InlineData("@import url(\"https://evil.com/x.css\"); .a { color: red; }")]
    [InlineData("@namespace svg url(http://www.w3.org/2000/svg); .a { color: red; }")]
    [InlineData(".a { background: url(\"javascript:alert(1)\"); color: red; }")]
    [InlineData(".a { background: url(\"\\6a avascript:alert(1)\"); color: red; }")]
    [InlineData(".a { background: url(\"vbscript:msgbox(1)\"); color: red; }")]
    [InlineData(".a { width: \\65 xpression(alert(1)); color: red; }")]
    [InlineData(".a { behavior: url(#default#time2); color: red; }")]
    [InlineData(".a { -moz-binding: url(\"https://evil.com/x.xml#xss\"); color: red; }")]
    [InlineData(".a { background: url(\"data:text/html,<script>alert(1)</script>\"); color: red; }")]
    [InlineData(".a { background: url(\"data:image/svg+xml,<svg onload=alert(1)>\"); color: red; }")]
    [InlineData(".a { background: url(\"https://evil.example/bg.png\"); color: red; }")]
    [InlineData(".a { background: url(\"//evil.example/bg.png\"); color: red; }")]
    [InlineData(".a { color: red; } </style><script>alert(1)</script>")]
    [Trait("Member", "SanitizeCanvasCss")]
    public void SanitizeCanvasCssBlocksDangerousAndObfuscatedConstructs(string maliciousCss)
    {
        OverlayCssSanitizer sanitizer = new();

        CssSanitizationResult result = sanitizer.SanitizeCanvasCss(maliciousCss, allowExternalFonts: false);

        _ = result.HasBlockedConstructs.Should().BeTrue();
        _ = result.BlockedDiagnostics.Should().NotBeEmpty();
        _ = result.SanitizedCss.Should().NotContainEquivalentOf("@import");
        _ = result.SanitizedCss.Should().NotContainEquivalentOf("@namespace");
        _ = result.SanitizedCss.Should().NotContainEquivalentOf("javascript:");
        _ = result.SanitizedCss.Should().NotContainEquivalentOf("vbscript:");
        _ = result.SanitizedCss.Should().NotContainEquivalentOf("expression(");
        _ = result.SanitizedCss.Should().NotContainEquivalentOf("behavior");
        _ = result.SanitizedCss.Should().NotContainEquivalentOf("-moz-binding");
        _ = result.SanitizedCss.Should().NotContainEquivalentOf("data:text/html");
        _ = result.SanitizedCss.Should().NotContainEquivalentOf("data:image/svg+xml");
        _ = result.SanitizedCss.Should().NotContainEquivalentOf("</style");
        _ = result.SanitizedCss.Should().NotContainEquivalentOf("evil.");
    }

    /// <summary>
    /// Verifies that local Media VFS URLs are always permitted and allowlisted external font origins are permitted only when <c>allowExternalFonts</c> is enabled.
    /// </summary>
    [Fact]
    [Trait("Member", "SanitizeCanvasCss")]
    public void SanitizeCanvasCssLocalMediaUrlsAlwaysAllowedExternalFontsRequireAllowFlag()
    {
        OverlayCssSanitizer sanitizer = new();
        Guid wsId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        Guid assetId = Guid.Parse("22222222-2222-2222-2222-222222222222");

        string localCss =
            $".panel {{ background-image: url(/api/workspaces/{wsId:D}/vfs/media/{assetId:D}/content); }} " +
            ".badge { background: url(/overlay/main/media/badge.png); }";
        CssSanitizationResult localResult = sanitizer.SanitizeCanvasCss(localCss, allowExternalFonts: false);

        _ = localResult.HasBlockedConstructs.Should().BeFalse();
        _ = localResult.SanitizedCss.Should().Contain($"/api/workspaces/{wsId:D}/vfs/media/{assetId:D}/content");
        _ = localResult.SanitizedCss.Should().Contain("/overlay/main/media/badge.png");

        string fontFaceCss =
            "@font-face { font-family: 'Roboto'; src: url(https://fonts.gstatic.com/s/roboto/v30/font.woff2); }";
        CssSanitizationResult fontsDisabled = sanitizer.SanitizeCanvasCss(fontFaceCss, allowExternalFonts: false);
        _ = fontsDisabled.HasBlockedConstructs.Should().BeTrue();
        _ = fontsDisabled.SanitizedCss.Should().NotContain("fonts.gstatic.com");

        CssSanitizationResult fontsEnabled = sanitizer.SanitizeCanvasCss(fontFaceCss, allowExternalFonts: true);
        _ = fontsEnabled.HasBlockedConstructs.Should().BeFalse();
        _ = fontsEnabled.SanitizedCss.Should().Contain("https://fonts.gstatic.com/s/roboto/v30/font.woff2");
    }

    #endregion

    #region SanitizeAndScopeComponentCss

    /// <summary>
    /// Verifies component scoping for comma-separated selectors, <c>@media</c>/<c>@supports</c> blocks, <c>@keyframes</c>, and Flying Emotes selectors.
    /// </summary>
    [Fact]
    [Trait("Member", "SanitizeAndScopeComponentCss")]
    public void SanitizeAndScopeComponentCssScopesSelectorsPreservesKeyframesAndSupportsFlyingEmotes()
    {
        OverlayCssSanitizer sanitizer = new();
        Guid componentId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        string scope = $"[data-component-id=\"{componentId:D}\"]";

        string css = """
            .title, .subtitle { color: #ffffff; }
            [data-emote-provider="twitch"][data-emote-code="Kappa"][data-emote-id="25"].emote_kappa { transform: scale(1.2); }
            @media (max-width: 1280px) {
                .title { font-size: 18px; }
            }
            @supports (display: grid) {
                .grid-wrap { display: grid; }
            }
            @keyframes bounceIn {
                from { opacity: 0; }
                to { opacity: 1; }
            }
            """;

        CssSanitizationResult result = sanitizer.SanitizeAndScopeComponentCss(componentId, css, allowExternalFonts: false);

        _ = result.HasBlockedConstructs.Should().BeFalse();
        _ = result.SanitizedCss.Should().Contain($"{scope} .title, {scope} .subtitle");
        _ = result.SanitizedCss.Should().Contain($"{scope} [data-emote-provider=\"twitch\"][data-emote-code=\"Kappa\"][data-emote-id=\"25\"].emote_kappa");
        _ = result.SanitizedCss.Should().Contain($"@media (max-width: 1280px)");
        _ = result.SanitizedCss.Should().Contain($"{scope} .title {{ font-size: 18px; }}");
        _ = result.SanitizedCss.Should().Contain($"@supports (display: grid)");
        _ = result.SanitizedCss.Should().Contain($"{scope} .grid-wrap {{ display: grid; }}");
        _ = result.SanitizedCss.Should().Contain("@keyframes bounceIn");
        _ = result.SanitizedCss.Should().Contain("0% { opacity: 0; }");
        _ = result.SanitizedCss.Should().Contain("100% { opacity: 1; }");
        _ = result.SanitizedCss.Should().NotContain($"{scope} 0%");
        _ = result.SanitizedCss.Should().NotContain($"{scope} from");
    }

    /// <summary>
    /// Verifies that CSS inputs exceeding <see cref="OverlayCssSanitizer.MaxCssLengthChars"/> are cleanly rejected.
    /// </summary>
    [Fact]
    [Trait("Member", "SanitizeCanvasCss")]
    public void SanitizeCanvasCssWhenInputExceeds128KiBRejectsWithDiagnostic()
    {
        OverlayCssSanitizer sanitizer = new();
        string oversized = ".box { color: red; } " + new string('a', OverlayCssSanitizer.MaxCssLengthChars);

        CssSanitizationResult result = sanitizer.SanitizeCanvasCss(oversized, allowExternalFonts: false);

        _ = result.SanitizedCss.Should().BeEmpty();
        _ = result.HasBlockedConstructs.Should().BeTrue();
        _ = result.BlockedDiagnostics.Should().ContainSingle(d => d.Contains("maximum allowed length", StringComparison.OrdinalIgnoreCase));
    }

    #endregion

    #region BuiltInOverlayComponentProvider

    /// <summary>
    /// Verifies that <see cref="IOverlayComponentCatalog"/> registers all 18 built-in components across the four expected categories.
    /// </summary>
    [Fact]
    [Trait("Member", "GetAll")]
    public void OverlayComponentCatalogWithBuiltInProviderExposesAll18BuiltInComponents()
    {
        OverlayComponentCatalog catalog = new([new BuiltInOverlayComponentProvider()]);

        IReadOnlyList<OverlayComponentDescriptor> all = catalog.GetAll();
        _ = all.Should().HaveCount(18);

        string[] expectedIds =
        [
            "alert_box", "audio_soundboard", "raid_clip_player", "flying_emotes", "bits_cup",
            "countdown_timer", "animated_counter", "goal_bar", "event_list", "chat_box",
            "poll_prediction", "viewer_queue", "raffle_giveaway", "now_playing",
            "text_label", "image_gif", "looping_video", "shape_box",
        ];

        _ = all.Select(static c => c.ComponentId).Should().BeEquivalentTo(expectedIds);
        _ = catalog.GetByCategory("Alerts & Media").Should().HaveCount(5);
        _ = catalog.GetByCategory("Live Data").Should().HaveCount(5);
        _ = catalog.GetByCategory("Interactive / Info").Should().HaveCount(4);
        _ = catalog.GetByCategory("Static Primitives").Should().HaveCount(4);

        OverlayComponentDescriptor? nowPlaying = catalog.GetById("now_playing");
        _ = nowPlaying.Should().NotBeNull();
        _ = nowPlaying.DefaultConfigJson.Should().Contain("\"metadataOnly\":true");
        _ = nowPlaying.SupportedVariables.Should().NotBeNullOrEmpty();
    }

    #endregion
}
