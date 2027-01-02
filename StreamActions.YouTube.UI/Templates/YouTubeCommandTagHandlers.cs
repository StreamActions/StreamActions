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

using StreamActions.Abstractions.Templates;
using StreamActions.YouTube.Api.LatestVideos;
using StreamActions.YouTube.Api.Videos;
using StreamActions.YouTube.UI.Abstractions;

namespace StreamActions.YouTube.UI.Templates;

/// <summary>
/// Factory exposing all YouTube <see cref="ICommandTagHandler"/> instances (<c>{yt_latest_video}</c>, <c>{yt_latest_short}</c>, and <c>{yt_chapters}</c>).
/// </summary>
public static class YouTubeCommandTagHandlers
{
    /// <summary>
    /// Canonical lowercase platform identifier for YouTube template tags.
    /// </summary>
    internal const string _youtubePlatformId = "youtube";

    /// <summary>
    /// Creates all YouTube <see cref="ICommandTagHandler"/> instances.
    /// </summary>
    /// <returns>The list of YouTube tag handlers.</returns>
    public static IReadOnlyList<ICommandTagHandler> CreateDefaultHandlers() =>
    [
        new YouTubeLatestVideoTagHandler(),
        new YouTubeLatestShortTagHandler(),
        new YouTubeChaptersTagHandler(),
    ];

    /// <summary>
    /// Resolves a memoized latest YouTube video or Short for template tag formatting.
    /// </summary>
    internal static async ValueTask<TagResult> EvaluateLatestMediaAsync(
        ITagEvaluationContext context,
        IReadOnlyList<TemplateNode> unevaluatedArgs,
        YouTubeVideoFilterType filterType,
        bool isShort,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(unevaluatedArgs);

        IYouTubeLatestVideosService? latestService = context.GetService<IYouTubeLatestVideosService>();
        if (latestService is null)
        {
            return TagResult.Complete(string.Empty);
        }

        string? formatMode = null;
        if (unevaluatedArgs.Count > 0)
        {
            TagResult argResult = await unevaluatedArgs[0].EvaluateAsync(context, cancellationToken).ConfigureAwait(false);
            if (!argResult.IsComplete)
            {
                return argResult;
            }

            formatMode = argResult.Value?.Trim();
        }

        string memoKey = $"yt:tag:latest:{context.WorkspaceId}:{(int)filterType}";
        Video? video = await context.GetOrComputeMemoizedAsync<Video?>(
            memoKey,
            async ct =>
            {
                YouTubeLatestVideosResult res = await latestService.GetLatestAsync(
                    context.WorkspaceId,
                    new YouTubeLatestVideosQuery(FilterType: filterType, MaxResults: 1, ExcludeLive: true),
                    ct).ConfigureAwait(false);
                return res.Videos is { Count: > 0 } list ? list[0] : null;
            },
            cancellationToken).ConfigureAwait(false);

        if (video is null || string.IsNullOrWhiteSpace(video.Id))
        {
            return TagResult.Complete(string.Empty);
        }

        string url = isShort
            ? $"https://www.youtube.com/shorts/{video.Id}"
            : $"https://www.youtube.com/watch?v={video.Id}";
        string title = video.Snippet?.Title ?? video.Id;

        string formatted = formatMode?.ToUpperInvariant() switch
        {
            "URL" => url,
            "TITLE" => title,
            "ID" => video.Id,
            _ => $"{title} — {url}",
        };

        return TagResult.Complete(formatted);
    }
}

/// <summary>
/// Handles the <c>{yt_latest_video}</c> YouTube template tag.
/// </summary>
/// <example>
/// <code>{yt_latest_video}</code>
/// <code>{yt_latest_video "URL"}</code>
/// <code>{yt_latest_video "TITLE"}</code>
/// </example>
public sealed class YouTubeLatestVideoTagHandler : ICommandTagHandler
{
    /// <inheritdoc/>
    public string TagName => "yt_latest_video";

    /// <inheritdoc/>
    public string? PlatformId => YouTubeCommandTagHandlers._youtubePlatformId;

    /// <inheritdoc/>
    public ValueTask<TagResult> EvaluateAsync(
        ITagEvaluationContext context,
        IReadOnlyList<TemplateNode> unevaluatedArgs,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(unevaluatedArgs);

        return YouTubeCommandTagHandlers.EvaluateLatestMediaAsync(
            context,
            unevaluatedArgs,
            YouTubeVideoFilterType.Video,
            isShort: false,
            cancellationToken);
    }
}

/// <summary>
/// Handles the <c>{yt_latest_short}</c> YouTube template tag.
/// </summary>
/// <example>
/// <code>{yt_latest_short}</code>
/// <code>{yt_latest_short "URL"}</code>
/// <code>{yt_latest_short "TITLE"}</code>
/// </example>
public sealed class YouTubeLatestShortTagHandler : ICommandTagHandler
{
    /// <inheritdoc/>
    public string TagName => "yt_latest_short";

    /// <inheritdoc/>
    public string? PlatformId => YouTubeCommandTagHandlers._youtubePlatformId;

    /// <inheritdoc/>
    public ValueTask<TagResult> EvaluateAsync(
        ITagEvaluationContext context,
        IReadOnlyList<TemplateNode> unevaluatedArgs,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(unevaluatedArgs);

        return YouTubeCommandTagHandlers.EvaluateLatestMediaAsync(
            context,
            unevaluatedArgs,
            YouTubeVideoFilterType.Short,
            isShort: true,
            cancellationToken);
    }
}

/// <summary>
/// Handles the <c>{yt_chapters}</c> YouTube template tag, returning the formatted <c>HH:mm:ss</c> VOD chapter block.
/// </summary>
/// <example>
/// <code>{yt_chapters}</code>
/// </example>
public sealed class YouTubeChaptersTagHandler : ICommandTagHandler
{
    /// <inheritdoc/>
    public string TagName => "yt_chapters";

    /// <inheritdoc/>
    public string? PlatformId => YouTubeCommandTagHandlers._youtubePlatformId;

    /// <inheritdoc/>
    public async ValueTask<TagResult> EvaluateAsync(
        ITagEvaluationContext context,
        IReadOnlyList<TemplateNode> unevaluatedArgs,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(unevaluatedArgs);

        IYouTubeChapterTracker? tracker = context.GetService<IYouTubeChapterTracker>();
        if (tracker is null)
        {
            return TagResult.Complete(string.Empty);
        }

        string block = await tracker.FormatChaptersBlockAsync(context.WorkspaceId, cancellationToken).ConfigureAwait(false);
        return TagResult.Complete(block);
    }
}
