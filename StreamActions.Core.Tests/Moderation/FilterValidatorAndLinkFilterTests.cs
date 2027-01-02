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
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Moderation;
using System.Text.RegularExpressions;
using Xunit;

namespace StreamActions.Core.Tests.Moderation;

/// <summary>
/// Unit tests for <see cref="FilterValidator"/> and <see cref="TldLinkFilter"/>.
/// </summary>
public sealed class FilterValidatorAndLinkFilterTests
{
    #region Validate

    /// <summary>
    /// Verifies that <see cref="FilterValidator.Validate"/> rejects empty or whitespace filter patterns and negative minimum account ages.
    /// </summary>
    /// <param name="pattern">The invalid pattern string.</param>
    [Theory]
    [Trait("Member", "Validate")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\r\n")]
    public void ValidateEmptyOrWhitespacePatternReturnsInvalid(string pattern)
    {
        ModerationFilterRule rule = new()
        {
            Id = Guid.NewGuid(),
            WorkspaceId = Guid.NewGuid(),
            Name = "EmptyRule",
            Category = ModerationFilterCategory.BannedPhrases,
            RuleType = ModerationFilterRuleType.Phrase,
            Pattern = pattern,
        };

        FilterValidationResult result = FilterValidator.Validate(rule);

        _ = result.IsValid.Should().BeFalse();
        _ = result.ErrorMessage.Should().NotBeNullOrWhiteSpace();
    }

    /// <summary>
    /// Verifies that <see cref="FilterValidator.Validate"/> accepts valid <see cref="RegexOptions.NonBacktracking"/> regex rules and contextual patterns.
    /// </summary>
    [Fact]
    [Trait("Member", "Validate")]
    public void ValidateValidNonBacktrackingRegexAndContextPatternsReturnsValid()
    {
        ModerationFilterRule rule = new()
        {
            Id = Guid.NewGuid(),
            WorkspaceId = Guid.NewGuid(),
            Name = "PromoRegex",
            Category = ModerationFilterCategory.Regex,
            RuleType = ModerationFilterRuleType.Regex,
            Pattern = @"\b(?:free|cheap)\s+followers\b",
            RequiredGamePattern = @"^(?:Just Chatting|IRL)$",
            RequiredTitlePattern = @"no\s+spoilers",
            ExemptGamePattern = @"Minecraft",
            ExemptTitlePattern = @"allow\s+promo",
            MinAccountAgeDays = 7,
        };

        FilterValidationResult result = FilterValidator.Validate(rule);

        _ = result.IsValid.Should().BeTrue();
        _ = result.ErrorMessage.Should().BeNull();
    }

    /// <summary>
    /// Verifies that <see cref="FilterValidator.Validate"/> rejects invalid regex syntax and unsupported backtracking constructs such as lookarounds and backreferences.
    /// </summary>
    /// <param name="invalidRegex">The invalid or backtracking regex pattern.</param>
    [Theory]
    [Trait("Member", "Validate")]
    [InlineData("[unclosed-group")]
    [InlineData("(?invalid)")]
    [InlineData("foo(?=bar)")]
    [InlineData("foo(?!bar)")]
    [InlineData("(?<=foo)bar")]
    [InlineData(@"(word)\1")]
    public void ValidateInvalidSyntaxOrBacktrackingConstructReturnsInvalid(string invalidRegex)
    {
        ModerationFilterRule rule = new()
        {
            Id = Guid.NewGuid(),
            WorkspaceId = Guid.NewGuid(),
            Name = "BadRegex",
            Category = ModerationFilterCategory.Regex,
            RuleType = ModerationFilterRuleType.Regex,
            Pattern = invalidRegex,
        };

        FilterValidationResult result = FilterValidator.Validate(rule);

        _ = result.IsValid.Should().BeFalse();
        _ = result.ErrorMessage.Should().NotBeNullOrWhiteSpace();
    }

    /// <summary>
    /// Verifies that <see cref="FilterValidator.Validate"/> validates optional title/game context patterns with <see cref="RegexOptions.NonBacktracking"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "Validate")]
    public void ValidateInvalidContextRegexPatternReturnsInvalid()
    {
        ModerationFilterRule rule = new()
        {
            Id = Guid.NewGuid(),
            WorkspaceId = Guid.NewGuid(),
            Name = "ContextRule",
            Category = ModerationFilterCategory.TitleGameContext,
            RuleType = ModerationFilterRuleType.TitleGameContext,
            Pattern = "spoiler",
            RequiredTitlePattern = "boss(?=fight)",
        };

        FilterValidationResult result = FilterValidator.Validate(rule);

        _ = result.IsValid.Should().BeFalse();
        _ = result.ErrorMessage.Should().Contain("RequiredTitlePattern");
    }

    #endregion

    #region FindFirstDisallowedLink

    /// <summary>
    /// Verifies that <see cref="TldLinkFilter.FindFirstDisallowedLink"/> detects standard URLs, scheme-less IANA TLD domains, obfuscated TLDs, and homoglyph domains.
    /// </summary>
    /// <param name="message">The inbound message containing a link or obfuscated domain.</param>
    [Theory]
    [Trait("Member", "FindFirstDisallowedLink")]
    [InlineData("Check http://evil.example/promo now")]
    [InlineData("Visit https://spam.org/join?ref=1")]
    [InlineData("Download at ftp://files.example.net/payload")]
    [InlineData("Go to www.example.com today")]
    [InlineData("Check example.com for deals")]
    [InlineData("Watch at short.ly/abc or promo.xyz")]
    [InlineData("Bypass attempt: example[.]com")]
    [InlineData("Bypass attempt: example(dot)com")]
    [InlineData("Bypass attempt: example . com")]
    [InlineData("Bypass attempt: example.c0m")]
    [InlineData("Bypass attempt: example.n3t")]
    [InlineData("Bypass attempt: example.c o m")]
    [InlineData("Bypass attempt: example.1nf0")]
    [InlineData("Homoglyph domain: \u0435x\u0430mpl\u0435.\u0441\u043Em")]
    public void FindFirstDisallowedLinkUrlOrObfuscatedDomainDetectsLink(string message)
    {
        LinkFilterMatch? match = TldLinkFilter.Default.FindFirstDisallowedLink(message);

        _ = match.Should().NotBeNull();
        _ = match.MatchedText.Should().NotBeNullOrWhiteSpace();
    }

    /// <summary>
    /// Verifies that <see cref="TldLinkFilter.FindFirstDisallowedLink"/> does not falsely flag normal chat sentences without domains.
    /// </summary>
    /// <param name="message">Normal chat text.</param>
    [Theory]
    [Trait("Member", "FindFirstDisallowedLink")]
    [InlineData("Hello everyone, how is the stream going today?")]
    [InlineData("Great match. I really liked the ending.")]
    [InlineData("Done. Info about the schedule is in chat.")]
    [InlineData("Patch 1.5 feels way smoother than 1.4!")]
    public void FindFirstDisallowedLinkNormalProseReturnsNull(string message)
    {
        LinkFilterMatch? match = TldLinkFilter.Default.FindFirstDisallowedLink(message);

        _ = match.Should().BeNull();
    }

    /// <summary>
    /// Verifies that <see cref="TldLinkFilter.FindFirstDisallowedLink"/> permits exact and subdomain matches in <c>AllowedDomains</c> and blocks mixed or non-allowlisted domains.
    /// </summary>
    [Fact]
    [Trait("Member", "FindFirstDisallowedLink")]
    public void FindFirstDisallowedLinkAllowedDomainsAllowsExactAndSubdomainsButBlocksOthers()
    {
        string[] allowed = ["twitch.tv", "clips.example.org"];

        _ = TldLinkFilter.Default.FindFirstDisallowedLink("https://twitch.tv/streamer", allowed).Should().BeNull();
        _ = TldLinkFilter.Default.FindFirstDisallowedLink("www.twitch.tv/streamer", allowed).Should().BeNull();
        _ = TldLinkFilter.Default.FindFirstDisallowedLink("clips.twitch.tv/FunnyClip", allowed).Should().BeNull();
        _ = TldLinkFilter.Default.FindFirstDisallowedLink("https://clips.example.org/watch", allowed).Should().BeNull();

        LinkFilterMatch? lookalike = TldLinkFilter.Default.FindFirstDisallowedLink("https://nottwitch.tv/phish", allowed);
        _ = lookalike.Should().NotBeNull();
        _ = lookalike.Host.Should().Be("nottwitch.tv");

        LinkFilterMatch? suffixTrap = TldLinkFilter.Default.FindFirstDisallowedLink("https://twitch.tv.evil.com/login", allowed);
        _ = suffixTrap.Should().NotBeNull();
        _ = suffixTrap.Host.Should().Be("twitch.tv.evil.com");

        LinkFilterMatch? mixed = TldLinkFilter.Default.FindFirstDisallowedLink("Watch twitch.tv/clip and badsite.io", allowed);
        _ = mixed.Should().NotBeNull();
        _ = mixed.Host.Should().Be("badsite.io");
    }

    /// <summary>
    /// Verifies the mode detection matrix across <see cref="LinkFilterMode.Basic"/>, <see cref="LinkFilterMode.Moderate"/>, and <see cref="LinkFilterMode.Strict"/>.
    /// </summary>
    /// <param name="mode">The link filter mode under test.</param>
    /// <param name="message">The sample message text.</param>
    /// <param name="expectedMatched">Whether a link match is expected.</param>
    [Theory]
    [Trait("Member", "FindFirstDisallowedLink")]
    // foo.notatld: matched by Basic, allowed by Moderate and Strict
    [InlineData(LinkFilterMode.Basic, "Check foo.notatld now", true)]
    [InlineData(LinkFilterMode.Moderate, "Check foo.notatld now", false)]
    [InlineData(LinkFilterMode.Strict, "Check foo.notatld now", false)]
    // Basic [word].[word] examples
    [InlineData(LinkFilterMode.Basic, "Check foo.bar and hello.world and my_host.v2", true)]
    [InlineData(LinkFilterMode.Moderate, "Check my_host.v2", false)]
    // Plain decimals: allowed by all 3 modes
    [InlineData(LinkFilterMode.Basic, "Pi is 3.14 and price is 19.99", false)]
    [InlineData(LinkFilterMode.Moderate, "Pi is 3.14 and price is 19.99", false)]
    [InlineData(LinkFilterMode.Strict, "Pi is 3.14 and price is 19.99", false)]
    // Standard scheme-less and explicit URLs: matched by all 3 modes
    [InlineData(LinkFilterMode.Basic, "Visit example.com", true)]
    [InlineData(LinkFilterMode.Moderate, "Visit example.com", true)]
    [InlineData(LinkFilterMode.Strict, "Visit example.com", true)]
    [InlineData(LinkFilterMode.Basic, "Visit https://example.com/path", true)]
    [InlineData(LinkFilterMode.Moderate, "Visit https://example.com/path", true)]
    [InlineData(LinkFilterMode.Strict, "Visit https://example.com/path", true)]
    // Obfuscated dots & spaced TLDs: matched by Strict only
    [InlineData(LinkFilterMode.Basic, "Bypass example[.]com", false)]
    [InlineData(LinkFilterMode.Moderate, "Bypass example[.]com", false)]
    [InlineData(LinkFilterMode.Strict, "Bypass example[.]com", true)]
    [InlineData(LinkFilterMode.Basic, "Bypass example(dot)com", false)]
    [InlineData(LinkFilterMode.Moderate, "Bypass example(dot)com", false)]
    [InlineData(LinkFilterMode.Strict, "Bypass example(dot)com", true)]
    [InlineData(LinkFilterMode.Basic, "Bypass example . com", false)]
    [InlineData(LinkFilterMode.Moderate, "Bypass example . com", false)]
    [InlineData(LinkFilterMode.Strict, "Bypass example . com", true)]
    [InlineData(LinkFilterMode.Basic, "Bypass example.c o m", false)]
    [InlineData(LinkFilterMode.Moderate, "Bypass example.c o m", false)]
    [InlineData(LinkFilterMode.Strict, "Bypass example.c o m", true)]
    // Leetspeak TLD variants: matched by Basic ([word].[word]) and Strict, NOT Moderate
    [InlineData(LinkFilterMode.Basic, "Bypass example.c0m", true)]
    [InlineData(LinkFilterMode.Moderate, "Bypass example.c0m", false)]
    [InlineData(LinkFilterMode.Strict, "Bypass example.c0m", true)]
    [InlineData(LinkFilterMode.Basic, "Bypass example.n3t", true)]
    [InlineData(LinkFilterMode.Moderate, "Bypass example.n3t", false)]
    [InlineData(LinkFilterMode.Strict, "Bypass example.n3t", true)]
    [InlineData(LinkFilterMode.Basic, "Bypass example.1nf0", true)]
    [InlineData(LinkFilterMode.Moderate, "Bypass example.1nf0", false)]
    [InlineData(LinkFilterMode.Strict, "Bypass example.1nf0", true)]
    public void FindFirstDisallowedLinkModeMatrixMatchesExpectedInputs(
        LinkFilterMode mode,
        string message,
        bool expectedMatched)
    {
        LinkFilterMatch? match = TldLinkFilter.Default.FindFirstDisallowedLink(message, allowedDomains: null, mode: mode);

        _ = expectedMatched ? match.Should().NotBeNull() : match.Should().BeNull();
    }

    /// <summary>
    /// Verifies that <c>AllowedDomains</c> exemptions work across <see cref="LinkFilterMode.Basic"/>, <see cref="LinkFilterMode.Moderate"/>, and <see cref="LinkFilterMode.Strict"/>.
    /// </summary>
    /// <param name="mode">The link filter mode under test.</param>
    [Theory]
    [Trait("Member", "FindFirstDisallowedLink")]
    [InlineData(LinkFilterMode.Basic)]
    [InlineData(LinkFilterMode.Moderate)]
    [InlineData(LinkFilterMode.Strict)]
    public void FindFirstDisallowedLinkAllowedDomainsWorksAcrossAllModes(LinkFilterMode mode)
    {
        string[] allowed = ["example.com", "foo.notatld"];

        _ = TldLinkFilter.Default.FindFirstDisallowedLink("Visit example.com now", allowed, mode).Should().BeNull();
        _ = TldLinkFilter.Default.FindFirstDisallowedLink("Visit sub.example.com/path", allowed, mode).Should().BeNull();
        _ = TldLinkFilter.Default.FindFirstDisallowedLink("Visit https://example.com/path", allowed, mode).Should().BeNull();
        _ = TldLinkFilter.Default.FindFirstDisallowedLink("Check foo.notatld", allowed, mode).Should().BeNull();

        LinkFilterMatch? disallowed = TldLinkFilter.Default.FindFirstDisallowedLink("Visit other.org", allowed, mode);
        _ = disallowed.Should().NotBeNull();
        _ = disallowed.Host.Should().Be("other.org");
    }

    /// <summary>
    /// Verifies that all built-in <see cref="TldLinkFilter"/> regular expressions retain <see cref="RegexOptions.NonBacktracking"/>
    /// with a finite ReDoS-safe match timeout that resists spurious <see cref="RegexMatchTimeoutException"/> failures under parallel CPU contention.
    /// </summary>
    [Fact]
    [Trait("Member", "FindFirstDisallowedLink")]
    public void FindFirstDisallowedLinkBuiltInRegexesUseBoundedNonBacktrackingTimeoutAndSucceedConcurrently()
    {
        _ = FilterValidator.DefaultMatchTimeout.Should().BeGreaterThanOrEqualTo(TimeSpan.FromSeconds(2));
        _ = FilterValidator.DefaultMatchTimeout.Should().BeLessThanOrEqualTo(TimeSpan.FromSeconds(10));

        _ = TldLinkFilter.BuiltInRegexes.Should().NotBeEmpty();
        foreach (Regex regex in TldLinkFilter.BuiltInRegexes)
        {
            _ = regex.Options.HasFlag(RegexOptions.NonBacktracking).Should().BeTrue();
            _ = regex.MatchTimeout.Should().NotBe(Regex.InfiniteMatchTimeout);
            _ = regex.MatchTimeout.Should().Be(FilterValidator.DefaultMatchTimeout);
        }

        string[] allowed = ["example.com", "foo.notatld"];
        LinkFilterMode[] modes = [LinkFilterMode.Basic, LinkFilterMode.Moderate, LinkFilterMode.Strict];

        _ = Parallel.For(0, 64, i =>
        {
            LinkFilterMode mode = modes[i % modes.Length];
            _ = TldLinkFilter.Default.FindFirstDisallowedLink("Visit example.com now", allowed, mode).Should().BeNull();
            _ = TldLinkFilter.Default.FindFirstDisallowedLink("Visit https://example.com/path", allowed, mode).Should().BeNull();

            LinkFilterMatch? disallowed = TldLinkFilter.Default.FindFirstDisallowedLink("Visit other.org", allowed, mode);
            _ = disallowed.Should().NotBeNull();
            _ = disallowed.Host.Should().Be("other.org");
        });
    }

    #endregion

    #region FindAllLinks

    /// <summary>
    /// Verifies that <see cref="TldLinkFilter.FindAllLinks"/> respects the specified <see cref="LinkFilterMode"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "FindAllLinks")]
    public void FindAllLinksRespectsLinkFilterMode()
    {
        const string input = "See https://example.com/path, foo.notatld, example[.]com, and example.c0m";

        IReadOnlyList<LinkFilterMatch> basicMatches = TldLinkFilter.Default.FindAllLinks(input, LinkFilterMode.Basic);
        IReadOnlyList<LinkFilterMatch> moderateMatches = TldLinkFilter.Default.FindAllLinks(input, LinkFilterMode.Moderate);
        IReadOnlyList<LinkFilterMatch> strictMatches = TldLinkFilter.Default.FindAllLinks(input, LinkFilterMode.Strict);

        _ = basicMatches.Select(static m => m.Host).Should().Equal("example.com", "foo.notatld", "example.c0m");
        _ = moderateMatches.Select(static m => m.Host).Should().Equal("example.com");
        _ = strictMatches.Select(static m => m.Host).Should().Equal("example.com", "example.com", "example.c0m");
    }

    #endregion

    #region CreateFromTldPattern

    /// <summary>
    /// Verifies that <see cref="TldLinkFilter.CreateFromTldPattern"/> compiles custom <c>TldRegexUpdater</c> patterns with <see cref="RegexOptions.NonBacktracking"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "CreateFromTldPattern")]
    public void CreateFromTldPatternCustomPatternMatchesConfiguredTlds()
    {
        TldLinkFilter customFilter = TldLinkFilter.CreateFromTldPattern("(?<tld>(?:customtld|streamtest))");

        LinkFilterMatch? match = customFilter.FindFirstDisallowedLink("visit mysite.customtld/join");
        LinkFilterMatch? obfuscated = customFilter.FindFirstDisallowedLink("visit mysite[.]streamtest");

        _ = match.Should().NotBeNull();
        _ = match.Host.Should().Be("mysite.customtld");
        _ = obfuscated.Should().NotBeNull();
        _ = obfuscated.IsObfuscated.Should().BeTrue();
    }

    /// <summary>
    /// Verifies that the generated <see cref="TldLinkFilter.DefaultIanaTldPattern"/> and <see cref="TldLinkFilter.AntiWorkaroundTldPattern"/> constants both compile cleanly under <see cref="RegexOptions.NonBacktracking"/> and stay separated between modes.
    /// </summary>
    [Fact]
    [Trait("Member", "CreateFromTldPattern")]
    public void CreateFromTldPatternGeneratedPatternsCompileWithNonBacktrackingAndRemainSeparated()
    {
        TldLinkFilter ianaOnlyFilter = TldLinkFilter.CreateFromTldPattern(TldLinkFilter.DefaultIanaTldPattern);
        TldLinkFilter antiWorkaroundOnlyFilter = TldLinkFilter.CreateFromTldPattern(TldLinkFilter.AntiWorkaroundTldPattern);

        _ = ianaOnlyFilter.FindFirstDisallowedLink("visit example.com", mode: LinkFilterMode.Moderate).Should().NotBeNull();
        _ = ianaOnlyFilter.FindFirstDisallowedLink("visit example.c0m", mode: LinkFilterMode.Moderate).Should().BeNull();
        _ = antiWorkaroundOnlyFilter.FindFirstDisallowedLink("visit example.c0m", mode: LinkFilterMode.Moderate).Should().NotBeNull();
        _ = antiWorkaroundOnlyFilter.FindFirstDisallowedLink("visit example.com", mode: LinkFilterMode.Moderate).Should().BeNull();
    }

    #endregion
}
