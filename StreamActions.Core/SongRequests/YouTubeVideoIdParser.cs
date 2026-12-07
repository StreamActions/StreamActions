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

using System.Collections.Specialized;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Web;

namespace StreamActions.Core.SongRequests;

/// <summary>
/// Provides safe, non-backtracking validation and parsing for YouTube 11-character video identifiers and ISO 8601 durations.
/// </summary>
public static partial class YouTubeVideoIdParser
{
    /// <summary>
    /// Exact character length of a standard YouTube video identifier.
    /// </summary>
    public const int VideoIdLength = 11;

    /// <summary>
    /// Path prefixes under YouTube web hosts whose second segment carries the 11-character video identifier.
    /// </summary>
    private static readonly HashSet<string> _pathVideoPrefixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "shorts",
        "embed",
        "live",
        "v",
    };

    /// <summary>
    /// Non-backtracking pattern validating an exact 11-character YouTube video identifier (<c>[A-Za-z0-9_-]{11}</c>).
    /// </summary>
    [GeneratedRegex("^[A-Za-z0-9_-]{11}$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex VideoIdRegex();

    /// <summary>
    /// Non-backtracking pattern parsing ISO 8601 duration strings such as <c>PT4M13S</c> or <c>PT1H2M3S</c>.
    /// </summary>
    [GeneratedRegex("^P(?:(?<days>\\d+)D)?(?:T(?:(?<hours>\\d+)H)?(?:(?<minutes>\\d+)M)?(?:(?<seconds>\\d+)S)?)?$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex Iso8601DurationRegex();

    /// <summary>
    /// Determines whether <paramref name="videoId"/> is an exact 11-character YouTube video identifier.
    /// </summary>
    /// <param name="videoId">The candidate video identifier.</param>
    /// <returns><see langword="true"/> if valid; otherwise, <see langword="false"/>.</returns>
    public static bool IsValidVideoId(string? videoId) =>
        !string.IsNullOrWhiteSpace(videoId)
        && videoId.Length == VideoIdLength
        && VideoIdRegex().IsMatch(videoId);

    /// <summary>
    /// Attempts to extract a validated 11-character YouTube video identifier from a raw ID or standard YouTube URL.
    /// </summary>
    /// <param name="input">A raw 11-character video ID or URL (<c>youtube.com/watch?v=</c>, <c>youtu.be/</c>, <c>youtube.com/shorts/</c>, <c>youtube.com/embed/</c>, or <c>music.youtube.com/watch?v=</c>).</param>
    /// <param name="videoId">When successful, receives the validated 11-character video identifier.</param>
    /// <returns><see langword="true"/> if a valid YouTube video identifier was extracted; otherwise, <see langword="false"/>.</returns>
    public static bool TryParseVideoId(string? input, out string videoId)
    {
        videoId = string.Empty;
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        string trimmed = input.Trim();
        if (IsValidVideoId(trimmed))
        {
            videoId = trimmed;
            return true;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri))
        {
            return false;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string host = uri.Host;
        string[] segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);

        if (string.Equals(host, "youtu.be", StringComparison.OrdinalIgnoreCase))
        {
            if (segments.Length >= 1 && IsValidVideoId(segments[0]))
            {
                videoId = segments[0];
                return true;
            }

            return false;
        }

        if (!IsSupportedYouTubeHost(host))
        {
            return false;
        }

        if (segments.Length >= 2 && _pathVideoPrefixes.Contains(segments[0]) && IsValidVideoId(segments[1]))
        {
            videoId = segments[1];
            return true;
        }

        if ((segments.Length == 1 && string.Equals(segments[0], "watch", StringComparison.OrdinalIgnoreCase))
            || segments.Length == 0)
        {
            NameValueCollection queryParams = HttpUtility.ParseQueryString(uri.Query);
            string? candidate = queryParams["v"];
            if (IsValidVideoId(candidate))
            {
                videoId = candidate!;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Attempts to parse an ISO 8601 duration string (for example, <c>PT4M13S</c>) into total whole seconds.
    /// </summary>
    /// <param name="isoDuration">The ISO 8601 duration string.</param>
    /// <param name="totalSeconds">When successful, receives the parsed non-negative duration in seconds.</param>
    /// <returns><see langword="true"/> if parsing succeeded; otherwise, <see langword="false"/>.</returns>
    public static bool TryParseIso8601DurationSeconds(string? isoDuration, out int totalSeconds)
    {
        totalSeconds = 0;
        if (string.IsNullOrWhiteSpace(isoDuration))
        {
            return false;
        }

        string trimmed = isoDuration.Trim();
        Match match = Iso8601DurationRegex().Match(trimmed);
        if (!match.Success)
        {
            return false;
        }

        Group daysGroup = match.Groups["days"];
        Group hoursGroup = match.Groups["hours"];
        Group minutesGroup = match.Groups["minutes"];
        Group secondsGroup = match.Groups["seconds"];

        if (!daysGroup.Success && !hoursGroup.Success && !minutesGroup.Success && !secondsGroup.Success)
        {
            return false;
        }

        long days = daysGroup.Success ? long.Parse(daysGroup.Value, CultureInfo.InvariantCulture) : 0L;
        long hours = hoursGroup.Success ? long.Parse(hoursGroup.Value, CultureInfo.InvariantCulture) : 0L;
        long minutes = minutesGroup.Success ? long.Parse(minutesGroup.Value, CultureInfo.InvariantCulture) : 0L;
        long seconds = secondsGroup.Success ? long.Parse(secondsGroup.Value, CultureInfo.InvariantCulture) : 0L;

        try
        {
            long computed = checked((days * 86_400L) + (hours * 3_600L) + (minutes * 60L) + seconds);
            if (computed > int.MaxValue)
            {
                return false;
            }

            totalSeconds = (int)computed;
            return true;
        }
        catch (OverflowException)
        {
            return false;
        }
    }

    /// <summary>
    /// Checks whether <paramref name="host"/> is an allowed YouTube web host.
    /// </summary>
    /// <param name="host">The normalized URI host name.</param>
    /// <returns><see langword="true"/> if supported; otherwise, <see langword="false"/>.</returns>
    private static bool IsSupportedYouTubeHost(string host) =>
        string.Equals(host, "youtube.com", StringComparison.OrdinalIgnoreCase)
        || string.Equals(host, "www.youtube.com", StringComparison.OrdinalIgnoreCase)
        || string.Equals(host, "m.youtube.com", StringComparison.OrdinalIgnoreCase)
        || string.Equals(host, "music.youtube.com", StringComparison.OrdinalIgnoreCase)
        || string.Equals(host, "youtube-nocookie.com", StringComparison.OrdinalIgnoreCase)
        || string.Equals(host, "www.youtube-nocookie.com", StringComparison.OrdinalIgnoreCase);
}
