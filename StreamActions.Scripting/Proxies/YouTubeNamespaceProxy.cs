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

using Microsoft.ClearScript;
using StreamActions.Scripting.Runtime;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace StreamActions.Scripting.Proxies;

/// <summary>
/// Workspace-pinned YouTube script host proxy exposed to JavaScript as <c>youtube</c>.
/// </summary>
public sealed class YouTubeNamespaceProxy
{
    /// <summary>
    /// Workspace identifier pinned inside C# and unreachable from JavaScript.
    /// </summary>
    private readonly Guid _workspaceId;

    /// <summary>
    /// Backing YouTube script video provider.
    /// </summary>
    private readonly IYouTubeScriptVideoProvider _videoProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="YouTubeNamespaceProxy"/> class.
    /// </summary>
    /// <param name="workspaceId">The pinned workspace identifier.</param>
    /// <param name="videoProvider">The YouTube script video provider.</param>
    public YouTubeNamespaceProxy(Guid workspaceId, IYouTubeScriptVideoProvider videoProvider)
    {
        ArgumentNullException.ThrowIfNull(videoProvider);

        this._workspaceId = workspaceId;
        this._videoProvider = videoProvider;
    }

    /// <summary>
    /// Retrieves the latest YouTube videos for the pinned workspace using optional JavaScript filter options.
    /// </summary>
    /// <param name="options">
    /// Optional JavaScript options object supporting <c>type</c>, <c>maxResults</c>, <c>excludeLive</c>,
    /// <c>titleQuery</c>, <c>tag</c>, and <c>channelId</c>.
    /// </param>
    /// <returns>
    /// An array of JS-accessible <see cref="PropertyBag"/> objects containing camelCase keys
    /// (<c>videoId</c>, <c>title</c>, <c>description</c>, <c>url</c>, <c>channelId</c>, <c>publishedAtUtc</c>,
    /// <c>durationSeconds</c>, <c>isShort</c>, <c>isLive</c>, <c>viewCount</c>, and <c>tags</c>).
    /// </returns>
    [SuppressMessage("Style", "IDE1006:Naming Styles", Justification = "Lowercase JavaScript method contract.")]
    public async Task<object[]> getLatestVideos(object? options = null)
    {
        string type = "all";
        int maxResults = 5;
        bool excludeLive = true;
        string? titleQuery = null;
        string? tag = null;
        string? channelId = null;

        if (options is ScriptObject opt)
        {
            if (opt.GetProperty("type") is string rawType && !string.IsNullOrWhiteSpace(rawType))
            {
                type = rawType.Trim();
            }

            if (TryConvertToInt32(opt.GetProperty("maxResults"), out int parsedMaxResults))
            {
                maxResults = parsedMaxResults;
            }

            if (opt.GetProperty("excludeLive") is bool excludeLiveVal)
            {
                excludeLive = excludeLiveVal;
            }

            if (opt.GetProperty("titleQuery") is string rawTitleQuery && !string.IsNullOrWhiteSpace(rawTitleQuery))
            {
                titleQuery = rawTitleQuery.Trim();
            }

            if (opt.GetProperty("tag") is string rawTag && !string.IsNullOrWhiteSpace(rawTag))
            {
                tag = rawTag.Trim();
            }

            if (opt.GetProperty("channelId") is string rawChannelId && !string.IsNullOrWhiteSpace(rawChannelId))
            {
                channelId = rawChannelId.Trim();
            }
        }

        YouTubeScriptLatestVideosRequest request = new(
            Type: type,
            MaxResults: maxResults,
            ExcludeLive: excludeLive,
            TitleQuery: titleQuery,
            Tag: tag,
            ChannelId: channelId);

        IReadOnlyList<YouTubeScriptVideoItem> items = await this._videoProvider
            .GetLatestVideosAsync(this._workspaceId, request, CancellationToken.None)
            .ConfigureAwait(false);

        if (items.Count == 0)
        {
            return [];
        }

        object[] results = new object[items.Count];
        for (int i = 0; i < items.Count; i++)
        {
            YouTubeScriptVideoItem item = items[i];
            string[] tags = item.Tags is { Count: > 0 } ? [.. item.Tags] : [];
            results[i] = new PropertyBag
            {
                ["videoId"] = item.VideoId,
                ["title"] = item.Title,
                ["description"] = item.Description,
                ["url"] = item.Url,
                ["channelId"] = item.ChannelId,
                ["publishedAtUtc"] = item.PublishedAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                ["durationSeconds"] = item.DurationSeconds,
                ["isShort"] = item.IsShort,
                ["isLive"] = item.IsLive,
                ["viewCount"] = item.ViewCount,
                ["tags"] = tags,
            };
        }

        return results;
    }

    /// <summary>
    /// Converts a JavaScript numeric value into a 32-bit integer when finite and in range.
    /// </summary>
    /// <param name="value">The raw value read from a <see cref="ScriptObject"/> property.</param>
    /// <param name="result">The converted integer when successful.</param>
    /// <returns><see langword="true"/> when <paramref name="value"/> represents a valid 32-bit integer; otherwise, <see langword="false"/>.</returns>
    private static bool TryConvertToInt32(object? value, out int result)
    {
        switch (value)
        {
            case int i:
                result = i;
                return true;
            case long l and >= int.MinValue and <= int.MaxValue:
                result = (int)l;
                return true;
            case double d when !double.IsNaN(d) && !double.IsInfinity(d) && d >= int.MinValue && d <= int.MaxValue:
                result = (int)d;
                return true;
            case float f when !float.IsNaN(f) && !float.IsInfinity(f) && f >= int.MinValue && f <= int.MaxValue:
                result = (int)f;
                return true;
            case decimal m and >= int.MinValue and <= int.MaxValue:
                result = (int)m;
                return true;
            default:
                result = 0;
                return false;
        }
    }
}
