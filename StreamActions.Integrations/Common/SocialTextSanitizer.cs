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

using System.Text;
using System.Text.RegularExpressions;

namespace StreamActions.Integrations.Common;

/// <summary>
/// Sanitizes external integration and social text before relaying it to chat platforms or Discord channels.
/// </summary>
public static partial class SocialTextSanitizer
{
    /// <summary>
    /// Gets the default maximum character length allowed by <see cref="SanitizeForChat"/>.
    /// </summary>
    public const int DefaultChatMaxLength = 250;

    /// <summary>
    /// Sanitizes text for single-line chat output by replacing control characters and line breaks with spaces,
    /// collapsing whitespace, repeatedly stripping leading <c>'/'</c> and <c>'.'</c> command prefixes, and capping length.
    /// </summary>
    /// <param name="text">The untrusted input text.</param>
    /// <param name="maxLength">The maximum output length in UTF-16 code units. Defaults to <see cref="DefaultChatMaxLength"/>.</param>
    /// <returns>The sanitized chat text, or <see cref="string.Empty"/> when input is blank or reduces to empty.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maxLength"/> is negative.</exception>
    public static string SanitizeForChat(string? text, int maxLength = DefaultChatMaxLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxLength);

        if (string.IsNullOrWhiteSpace(text) || maxLength == 0)
        {
            return string.Empty;
        }

        StringBuilder builder = new(text.Length);
        bool previousWasSpace = true;

        foreach (char character in text)
        {
            if (char.IsControl(character) || char.IsWhiteSpace(character))
            {
                if (!previousWasSpace)
                {
                    _ = builder.Append(' ');
                    previousWasSpace = true;
                }

                continue;
            }

            _ = builder.Append(character);
            previousWasSpace = false;
        }

        int start = 0;
        while (start < builder.Length && builder[start] is '/' or '.' or ' ')
        {
            start++;
        }

        int end = builder.Length;
        while (end > start && builder[end - 1] == ' ')
        {
            end--;
        }

        if (start >= end)
        {
            return string.Empty;
        }

        int length = end - start;
        if (length > maxLength)
        {
            length = maxLength;
            if (length > 0 && char.IsHighSurrogate(builder[start + length - 1]))
            {
                length--;
            }

            while (length > 0 && builder[start + length - 1] == ' ')
            {
                length--;
            }
        }

        return length == 0 ? string.Empty : builder.ToString(start, length);
    }

    /// <summary>
    /// Removes Discord broadcast pings and structured mention tokens (<c>@everyone</c>, <c>@here</c>,
    /// <c>&lt;@&amp;...&gt;</c>, <c>&lt;@!...&gt;</c>, <c>&lt;@...&gt;</c>, and <c>&lt;#...&gt;</c>) from <paramref name="text"/>.
    /// </summary>
    /// <param name="text">The untrusted input text.</param>
    /// <returns>The text with Discord ping and mention tokens removed, or <see cref="string.Empty"/> when input is null or empty.</returns>
    public static string SanitizeForDiscord(string? text) => string.IsNullOrEmpty(text) ? string.Empty : DiscordMentionRegex().Replace(text, string.Empty);

    /// <summary>
    /// Matches Discord <c>@everyone</c>, <c>@here</c>, role mentions, user mentions, and channel mentions.
    /// </summary>
    /// <returns>A compiled regular expression matching Discord mention syntax.</returns>
    [GeneratedRegex(@"@everyone|@here|<@(?:&|!)?\d+>|<#\d+>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DiscordMentionRegex();
}
