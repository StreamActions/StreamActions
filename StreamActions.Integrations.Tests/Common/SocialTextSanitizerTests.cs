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

namespace StreamActions.Integrations.Tests.Common;

public sealed class SocialTextSanitizerTests
{
    #region SanitizeForChat

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("   ///...   ", "")]
    [InlineData("///...ban user", "ban user")]
    [InlineData("  / . /timeout user 60", "timeout user 60")]
    [InlineData("line1\r\nline2\nline3\t\u0000end", "line1 line2 line3 end")]
    [InlineData("\r\n  ///.. /hello\r\nworld  ", "hello world")]
    [Trait("Member", "SanitizeForChat")]
    public void SanitizeForChat_StripsLeadingCommandPrefixesAndCollapsesControlChars(string? input, string expected)
    {
        string result = SocialTextSanitizer.SanitizeForChat(input);

        _ = result.Should().Be(expected);
    }

    [Fact]
    [Trait("Member", "SanitizeForChat")]
    public void SanitizeForChat_CapsOutputAtDefaultMaxLength()
    {
        string input = new('a', 300);

        string result = SocialTextSanitizer.SanitizeForChat(input);

        _ = result.Should().HaveLength(250);
    }

    [Fact]
    [Trait("Member", "SanitizeForChat")]
    public void SanitizeForChat_WhenTruncatingAtHighSurrogate_DoesNotSplitSurrogatePair()
    {
        string input = "abc😀def";

        string result = SocialTextSanitizer.SanitizeForChat(input, maxLength: 4);

        _ = result.Should().Be("abc");
    }

    [Fact]
    [Trait("Member", "SanitizeForChat")]
    public void SanitizeForChat_WhenMaxLengthIsZero_ReturnsEmpty() =>
        _ = SocialTextSanitizer.SanitizeForChat("hello", maxLength: 0).Should().BeEmpty();

    [Fact]
    [Trait("Member", "SanitizeForChat")]
    public void SanitizeForChat_WhenMaxLengthIsNegative_ThrowsArgumentOutOfRangeException()
    {
        Action action = () => SocialTextSanitizer.SanitizeForChat("hello", maxLength: -1);

        _ = action.Should().Throw<ArgumentOutOfRangeException>()
            .WithParameterName("maxLength");
    }

    #endregion

    #region SanitizeForDiscord

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("hi @everyone and @HERE!", "hi  and !")]
    [InlineData("role <@&123456789> user <@!987654> plain <@111222> chan <#333444>", "role  user  plain  chan ")]
    [InlineData("line1\nline2", "line1\nline2")]
    [Trait("Member", "SanitizeForDiscord")]
    public void SanitizeForDiscord_RemovesBroadcastPingsAndStructuredMentions(string? input, string expected)
    {
        string result = SocialTextSanitizer.SanitizeForDiscord(input);

        _ = result.Should().Be(expected);
    }

    #endregion
}
