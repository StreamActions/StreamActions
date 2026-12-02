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

using System.Buffers;
using System.Globalization;
using System.Text;

namespace StreamActions.Core.Moderation;

/// <summary>
/// Normalizes chat text, usernames, and alert payloads by stripping invisible/combining characters and folding Unicode homoglyphs into standard ASCII equivalents.
/// </summary>
public static class UnicodeHomoglyphNormalizer
{
    /// <summary>
    /// Maximum stack-allocated character buffer size before renting from <see cref="ArrayPool{T}.Shared"/>.
    /// </summary>
    private const int _stackAllocThreshold = 512;

    /// <summary>
    /// Normalizes <paramref name="input"/> by stripping zero-width/combining marks, applying compatibility decomposition (<see cref="NormalizationForm.FormKD"/>), and mapping lookalike characters to ASCII.
    /// </summary>
    /// <param name="input">The raw input text to normalize, or <see langword="null"/>.</param>
    /// <returns>The normalized string, or the original <paramref name="input"/> instance unchanged when already pure ASCII.</returns>
    public static string Normalize(string? input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        if (Ascii.IsValid(input))
        {
            return input;
        }

        string source = input.IsNormalized(NormalizationForm.FormKD)
            ? input
            : input.Normalize(NormalizationForm.FormKD);

        int maxLength = checked(source.Length * 3);
        char[]? rented = maxLength > _stackAllocThreshold
            ? ArrayPool<char>.Shared.Rent(maxLength)
            : null;

        try
        {
            Span<char> output = rented is not null
                ? rented.AsSpan(0, maxLength)
                : stackalloc char[maxLength];

            int written = 0;

            for (int i = 0; i < source.Length; i++)
            {
                char ch = source[i];

                if (char.IsHighSurrogate(ch) && (i + 1) < source.Length && char.IsLowSurrogate(source[i + 1]))
                {
                    char low = source[i + 1];
                    Rune rune = new(ch, low);
                    i++;

                    if (TryMapSupplementaryHomoglyph(rune.Value, out char mappedSupplementary))
                    {
                        output[written++] = mappedSupplementary;
                        continue;
                    }

                    UnicodeCategory runeCategory = Rune.GetUnicodeCategory(rune);
                    if (runeCategory is UnicodeCategory.NonSpacingMark or UnicodeCategory.Format)
                    {
                        continue;
                    }

                    output[written++] = ch;
                    output[written++] = low;
                    continue;
                }

                if (IsZeroWidthOrInvisible(ch))
                {
                    continue;
                }

                UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(ch);
                if (category is UnicodeCategory.NonSpacingMark or UnicodeCategory.Format)
                {
                    continue;
                }

                if (category == UnicodeCategory.SpaceSeparator)
                {
                    output[written++] = ' ';
                    continue;
                }

                if (TryMapMultiCharExpansion(ch, out string? expanded))
                {
                    expanded.AsSpan().CopyTo(output[written..]);
                    written += expanded.Length;
                    continue;
                }

                output[written++] = MapBmpHomoglyph(ch);
            }

            ReadOnlySpan<char> resultSpan = output[..written];
            return resultSpan.SequenceEqual(input.AsSpan())
                ? input
                : new string(resultSpan);
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<char>.Shared.Return(rented);
            }
        }
    }

    /// <summary>
    /// Determines whether a BMP character is an invisible or zero-width formatting code point that must be stripped.
    /// </summary>
    /// <param name="ch">The character to inspect.</param>
    /// <returns><see langword="true"/> if the character should be stripped; otherwise, <see langword="false"/>.</returns>
    private static bool IsZeroWidthOrInvisible(char ch) =>
        ch is '\u00AD'
            or '\u034F'
            or '\u061C'
            or '\u115F'
            or '\u1160'
            or '\u17B4'
            or '\u17B5'
            or '\u180E'
            or '\u3164'
            or '\uFEFF'
            or '\uFFA0'
            or (>= '\u200B' and <= '\u200F')
            or (>= '\u202A' and <= '\u202E')
            or (>= '\u2060' and <= '\u206F')
            or (>= '\uFE00' and <= '\uFE0F');

    /// <summary>
    /// Attempts to map a supplementary-plane code point (such as enclosed or squared Latin symbols) to an ASCII letter.
    /// </summary>
    /// <param name="codePoint">The Unicode scalar value.</param>
    /// <param name="mapped">The mapped ASCII character when matched.</param>
    /// <returns><see langword="true"/> if a mapping was found; otherwise, <see langword="false"/>.</returns>
    private static bool TryMapSupplementaryHomoglyph(int codePoint, out char mapped)
    {
        switch (codePoint)
        {
            case >= 0x1F130 and <= 0x1F149:
                mapped = (char)('A' + (codePoint - 0x1F130));
                return true;

            case >= 0x1F150 and <= 0x1F169:
                mapped = (char)('A' + (codePoint - 0x1F150));
                return true;

            case >= 0x1F170 and <= 0x1F189:
                mapped = (char)('A' + (codePoint - 0x1F170));
                return true;

            default:
                mapped = default;
                return false;
        }
    }

    /// <summary>
    /// Attempts to expand a single compatibility ligature or Latin-extended character into multiple ASCII characters.
    /// </summary>
    /// <param name="ch">The character to inspect.</param>
    /// <param name="expanded">The multi-character ASCII expansion when matched.</param>
    /// <returns><see langword="true"/> if an expansion applies; otherwise, <see langword="false"/>.</returns>
    private static bool TryMapMultiCharExpansion(char ch, out string expanded)
    {
        switch (ch)
        {
            case '\u00DF': // ß
                expanded = "ss";
                return true;

            case '\u1E9E': // ẞ
                expanded = "SS";
                return true;

            case '\u00E6': // æ
                expanded = "ae";
                return true;

            case '\u00C6': // Æ
                expanded = "AE";
                return true;

            case '\u0153': // œ
                expanded = "oe";
                return true;

            case '\u0152': // Œ
                expanded = "OE";
                return true;

            case '\u0133': // ĳ
                expanded = "ij";
                return true;

            case '\u0132': // Ĳ
                expanded = "IJ";
                return true;

            case '\uFB00': // ﬀ
                expanded = "ff";
                return true;

            case '\uFB01': // ﬁ
                expanded = "fi";
                return true;

            case '\uFB02': // ﬂ
                expanded = "fl";
                return true;

            case '\uFB03': // ﬃ
                expanded = "ffi";
                return true;

            case '\uFB04': // ﬄ
                expanded = "ffl";
                return true;

            default:
                expanded = string.Empty;
                return false;
        }
    }

    /// <summary>
    /// Maps a single BMP homoglyph (Cyrillic, Greek, enclosed alphanumeric, Armenian, Cherokee, Latin-extended, or lookalike punctuation) to its ASCII equivalent.
    /// </summary>
    /// <param name="ch">The decomposed BMP character.</param>
    /// <returns>The ASCII equivalent character, or <paramref name="ch"/> unchanged if no homoglyph mapping exists.</returns>
    private static char MapBmpHomoglyph(char ch) =>
        ch switch
        {
            // Fast exit for standard ASCII
            <= '\x7F' => ch,

            // Enclosed alphanumerics (belt-and-suspenders alongside FormKD)
            >= '\u24D0' and <= '\u24E9' => (char)('a' + (ch - '\u24D0')),
            >= '\u24B6' and <= '\u24CF' => (char)('A' + (ch - '\u24B6')),
            >= '\u2460' and <= '\u2468' => (char)('1' + (ch - '\u2460')),
            '\u24EA' => '0',

            // Cyrillic lowercase lookalikes
            '\u0430' => 'a', // а
            '\u0432' => 'b', // в
            '\u0435' => 'e', // е
            '\u0451' => 'e', // ё
            '\u0437' => '3', // з
            '\u0438' => 'u', // и
            '\u043A' => 'k', // к
            '\u043C' => 'm', // м
            '\u043D' => 'h', // н
            '\u043E' => 'o', // о
            '\u043F' => 'n', // п
            '\u0440' => 'p', // р
            '\u0441' => 'c', // с
            '\u0442' => 't', // т
            '\u0443' => 'y', // у
            '\u0445' => 'x', // х
            '\u0455' => 's', // ѕ
            '\u0456' => 'i', // і
            '\u0457' => 'i', // ї
            '\u0458' => 'j', // ј
            '\u04BB' => 'h', // һ
            '\u04CF' => 'i', // ӏ
            '\u04C0' => 'I', // Ӏ
            '\u0501' => 'd', // ԁ
            '\u051B' => 'q', // ԛ
            '\u051D' => 'w', // ԝ

            // Cyrillic uppercase lookalikes
            '\u0410' => 'A', // А
            '\u0412' => 'B', // В
            '\u0415' => 'E', // Е
            '\u0401' => 'E', // Ё
            '\u041A' => 'K', // К
            '\u041C' => 'M', // М
            '\u041D' => 'H', // Н
            '\u041E' => 'O', // О
            '\u0420' => 'P', // Р
            '\u0421' => 'C', // С
            '\u0422' => 'T', // Т
            '\u0423' => 'Y', // У
            '\u0425' => 'X', // Х
            '\u0405' => 'S', // Ѕ
            '\u0406' => 'I', // І
            '\u0407' => 'I', // Ї
            '\u0408' => 'J', // Ј
            '\u04AE' => 'Y', // Ү

            // Greek lowercase lookalikes
            '\u03B1' => 'a', // α
            '\u03B2' => 'b', // β
            '\u03B5' => 'e', // ε
            '\u03B7' => 'n', // η
            '\u03B9' => 'i', // ι
            '\u03BA' => 'k', // κ
            '\u03BC' => 'u', // μ
            '\u03BD' => 'v', // ν
            '\u03BF' => 'o', // ο
            '\u03C1' => 'p', // ρ
            '\u03C2' => 'c', // ς
            '\u03C3' => 'o', // σ
            '\u03C4' => 't', // τ
            '\u03C5' => 'u', // υ
            '\u03C7' => 'x', // χ
            '\u03C9' => 'w', // ω

            // Greek uppercase lookalikes
            '\u0391' => 'A', // Α
            '\u0392' => 'B', // Β
            '\u0395' => 'E', // Ε
            '\u0396' => 'Z', // Ζ
            '\u0397' => 'H', // Η
            '\u0399' => 'I', // Ι
            '\u039A' => 'K', // Κ
            '\u039C' => 'M', // Μ
            '\u039D' => 'N', // Ν
            '\u039F' => 'O', // Ο
            '\u03A1' => 'P', // Ρ
            '\u03A4' => 'T', // Τ
            '\u03A5' => 'Y', // Υ
            '\u03A7' => 'X', // Χ

            // Latin-extended, IPA, and small-capital lookalikes
            '\u0131' => 'i', // ı
            '\u0237' => 'j', // ȷ
            '\u0142' => 'l', // ł
            '\u0141' => 'L', // Ł
            '\u00F8' => 'o', // ø
            '\u00D8' => 'O', // Ø
            '\u0111' => 'd', // đ
            '\u0110' => 'D', // Đ
            '\u00F0' => 'd', // ð
            '\u0127' => 'h', // ħ
            '\u0126' => 'H', // Ħ
            '\u0167' => 't', // ŧ
            '\u0166' => 'T', // Ŧ
            '\u014B' => 'n', // ŋ
            '\u0253' => 'b', // ɓ
            '\u0257' => 'd', // ɗ
            '\u0261' => 'g', // ɡ
            '\u026A' => 'I', // ɪ
            '\u029F' => 'L', // ʟ
            '\u0274' => 'N', // ɴ
            '\u0280' => 'R', // ʀ
            '\u028F' => 'Y', // ʏ
            '\u1D00' => 'A', // ᴀ
            '\u0299' => 'B', // ʙ
            '\u1D04' => 'C', // ᴄ
            '\u1D05' => 'D', // ᴅ
            '\u1D07' => 'E', // ᴇ
            '\u0262' => 'G', // ɢ
            '\u029C' => 'H', // ʜ
            '\u1D0A' => 'J', // ᴊ
            '\u1D0B' => 'K', // ᴋ
            '\u1D0D' => 'M', // ᴍ
            '\u1D0F' => 'O', // ᴏ
            '\u1D18' => 'P', // ᴘ
            '\u1D1B' => 'T', // ᴛ
            '\u1D1C' => 'U', // ᴜ
            '\u1D20' => 'V', // ᴠ
            '\u1D21' => 'W', // ᴡ
            '\u1D22' => 'Z', // ᴢ

            // Armenian lookalikes
            '\u0561' => 'w', // ա
            '\u0570' => 'h', // հ
            '\u0578' => 'n', // ո
            '\u057D' => 'u', // ս
            '\u0581' => 'g', // ց
            '\u0584' => 'p', // ք
            '\u0585' => 'o', // օ

            // Cherokee lookalikes
            '\u13A0' => 'D', // Ꭰ
            '\u13A1' => 'R', // Ꭱ
            '\u13A2' => 'T', // Ꭲ
            '\u13AA' => 'A', // Ꭺ
            '\u13AC' => 'E', // Ꭼ
            '\u13B7' => 'M', // Ꮇ
            '\u13BB' => 'H', // Ꮋ
            '\u13C0' => 'G', // Ꮐ
            '\u13C2' => 'h', // Ꮒ
            '\u13C3' => 'Z', // Ꮓ
            '\u13CF' => 'b', // Ꮟ
            '\u13D4' => 'W', // Ꮤ
            '\u13D9' => 'V', // Ꮩ
            '\u13DA' => 'S', // Ꮪ
            '\u13DE' => 'L', // Ꮮ
            '\u13DF' => 'C', // Ꮯ
            '\u13E2' => 'P', // Ꮲ
            '\u13E6' => 'K', // Ꮶ
            '\u13F4' => 'B', // Ᏼ

            // Punctuation & URL separator lookalikes
            '\u3002' or '\u2024' or '\uFE52' or '\uFF0E' => '.',
            '\u2044' or '\u2215' or '\uFF0F' => '/',
            '\u2010' or '\u2011' or '\u2012' or '\u2013' or '\u2014' or '\u2212' => '-',
            '\u2018' or '\u2019' or '\u201B' or '\u2032' => '\'',
            '\u201C' or '\u201D' => '"',

            _ => ch,
        };
}
