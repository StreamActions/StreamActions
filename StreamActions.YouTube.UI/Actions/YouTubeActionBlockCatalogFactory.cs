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

using StreamActions.Abstractions.Actions;
using StreamActions.Common.Net;
using StreamActions.YouTube.Api.LatestVideos;
using StreamActions.YouTube.Api.LiveBroadcasts;
using StreamActions.YouTube.Api.LiveBroadcasts.Objects;
using StreamActions.YouTube.Api.LiveChatBans;
using StreamActions.YouTube.Api.LiveChatMessages;
using StreamActions.YouTube.Api.LiveChatMessages.Objects;
using StreamActions.YouTube.Api.Videos;
using StreamActions.YouTube.UI.Abstractions;
using System.Globalization;
using System.Text.Json;

namespace StreamActions.YouTube.UI.Actions;

/// <summary>
/// Builds all built-in YouTube <see cref="IPlatformActionHandler"/> definitions contributed by <c>StreamActions.YouTube.UI</c>.
/// </summary>
public static class YouTubeActionBlockCatalogFactory
{
    #region Private Constants

    /// <summary>
    /// Canonical lowercase platform identifier for YouTube actions.
    /// </summary>
    private const string _youtubePlatformId = "youtube";

    /// <summary>
    /// Category path for YouTube Video actions.
    /// </summary>
    private static readonly IReadOnlyList<string> _videosCategoryPath = ["YouTube", "Videos"];

    /// <summary>
    /// Category path for YouTube Chapter actions.
    /// </summary>
    private static readonly IReadOnlyList<string> _chaptersCategoryPath = ["YouTube", "Chapters"];

    /// <summary>
    /// Category path for YouTube Chat actions.
    /// </summary>
    private static readonly IReadOnlyList<string> _chatCategoryPath = ["YouTube", "Chat"];

    /// <summary>
    /// Category path for YouTube Moderation actions.
    /// </summary>
    private static readonly IReadOnlyList<string> _moderationCategoryPath = ["YouTube", "Moderation"];

    /// <summary>
    /// Category path for YouTube Broadcast actions.
    /// </summary>
    private static readonly IReadOnlyList<string> _broadcastCategoryPath = ["YouTube", "Broadcast"];

    /// <summary>
    /// Serializer options for structured action output payloads.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    #endregion Private Constants

    #region Public Methods

    /// <summary>
    /// Creates all default YouTube <see cref="IPlatformActionHandler"/> implementations.
    /// </summary>
    /// <returns>All YouTube action handlers.</returns>
    public static IReadOnlyList<IPlatformActionHandler> CreateDefaultActions() =>
    [
        new GetLatestVideosActionHandler(),
        new CreateChapterMarkerActionHandler(),
        new DeleteChatMessageActionHandler(),
        new TimeoutUserActionHandler(),
        new BanUserActionHandler(),
        new UnbanUserActionHandler(),
        new UpdateBroadcastMetadataActionHandler(),
        new InsertBroadcastCuepointActionHandler(),
    ];

    #endregion Public Methods

    #region Private Helpers

    /// <summary>
    /// Resolves a required non-empty parameter value.
    /// </summary>
    private static string GetRequiredString(IReadOnlyDictionary<string, string> parameters, string key) => !parameters.TryGetValue(key, out string? value) || string.IsNullOrWhiteSpace(value)
            ? throw new ArgumentException($"Required parameter '{key}' is missing or empty.", nameof(parameters))
            : value.Trim();

    /// <summary>
    /// Resolves an optional trimmed parameter value.
    /// </summary>
    private static string? GetOptionalString(IReadOnlyDictionary<string, string> parameters, string key) =>
        parameters.TryGetValue(key, out string? value) && !string.IsNullOrWhiteSpace(value)
            ? value.Trim()
            : null;

    /// <summary>
    /// Executes an action callback with an acquired <see cref="YouTubeWorkspaceSessionLease"/>.
    /// </summary>
    private static async ValueTask<string?> ExecuteWithLeaseAsync(
        IActionExecutionContext context,
        Func<YouTubeWorkspaceSessionLease, ValueTask<string?>> operation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.ServiceProvider?.GetService(typeof(IYouTubeWorkspaceSessionProvider)) is not IYouTubeWorkspaceSessionProvider provider)
        {
            return null;
        }

        YouTubeWorkspaceSessionLease? lease = await provider.GetSessionAsync(context.WorkspaceId, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return null;
        }

        await using (lease.ConfigureAwait(false))
        {
            return await operation(lease).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Resolves the target broadcast identifier from explicit parameter or active broadcast resolver state.
    /// </summary>
    private static async ValueTask<string> ResolveBroadcastIdAsync(
        IActionExecutionContext context,
        IReadOnlyDictionary<string, string> parameters,
        CancellationToken cancellationToken)
    {
        string? explicitId = GetOptionalString(parameters, "broadcastId");
        if (!string.IsNullOrWhiteSpace(explicitId))
        {
            return explicitId;
        }

        if (context.ServiceProvider?.GetService(typeof(IYouTubeBroadcastResolver)) is IYouTubeBroadcastResolver resolver)
        {
            YouTubeBroadcastState? state = await resolver.GetStateAsync(context.WorkspaceId, cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(state?.BroadcastId))
            {
                return state.BroadcastId;
            }
        }

        throw new InvalidOperationException("No YouTube broadcastId was provided and no active live broadcast is tracked for this workspace.");
    }

    /// <summary>
    /// Resolves the target live chat identifier from context channel or active broadcast resolver state.
    /// </summary>
    private static async ValueTask<string> ResolveLiveChatIdAsync(
        IActionExecutionContext context,
        CancellationToken cancellationToken)
    {
        if (context.ServiceProvider?.GetService(typeof(IYouTubeBroadcastResolver)) is IYouTubeBroadcastResolver resolver)
        {
            YouTubeBroadcastState? state = await resolver.GetStateAsync(context.WorkspaceId, cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(state?.LiveChatId))
            {
                return state.LiveChatId;
            }
        }

        return !string.IsNullOrWhiteSpace(context.ChannelId)
            ? context.ChannelId.Trim()
            : throw new InvalidOperationException("No active YouTube liveChatId is available for this workspace.");
    }

    /// <summary>
    /// Validates that <paramref name="response"/> succeeded.
    /// </summary>
    private static void EnsureSuccess(JsonApiResponse? response, string actionId)
    {
        if (response is null)
        {
            throw new InvalidOperationException($"YouTube action '{actionId}' returned an empty response.");
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"YouTube action '{actionId}' failed with status {(int)response.Status} ({response.Status}).");
        }
    }

    #endregion Private Helpers

    #region Action Handlers

    /// <summary>
    /// Retrieves latest YouTube videos or Shorts via <see cref="IYouTubeLatestVideosService"/> (<c>youtube.api.videos.get_latest</c>).
    /// </summary>
    private sealed class GetLatestVideosActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "youtube.api.videos.get_latest";

        /// <inheritdoc/>
        public string PlatformId => _youtubePlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _videosCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Get Latest Videos / Shorts";

        /// <inheritdoc/>
        public string RequiredPermissionKey => YouTubeActionPermissions.VideosGetLatest;

        /// <inheritdoc/>
        public string? DefaultOutputVariableName => "youtube_latest_videos";

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("type", "Content Type", ActionInputKind.SelectList, IsRequired: false, DefaultValue: "all", AllowedValues: ["all", "video", "short"]),
            new("maxResults", "Max Results", ActionInputKind.Integer, IsRequired: false, DefaultValue: "5"),
            new("excludeLive", "Exclude Active Live Streams", ActionInputKind.Boolean, IsRequired: false, DefaultValue: "true"),
            new("titleQuery", "Title Filter", ActionInputKind.TemplateString, IsRequired: false),
            new("tag", "Tag Filter", ActionInputKind.TemplateString, IsRequired: false),
            new("channelId", "Channel ID Override", ActionInputKind.TemplateString, IsRequired: false),
        ];

        /// <inheritdoc/>
        public async ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(context);
            if (context.ServiceProvider?.GetService(typeof(IYouTubeLatestVideosService)) is not IYouTubeLatestVideosService service)
            {
                return null;
            }

            string? rawType = GetOptionalString(resolvedParameters, "type");
            YouTubeVideoFilterType filterType = rawType?.ToUpperInvariant() switch
            {
                "VIDEO" or "VIDEOS" => YouTubeVideoFilterType.Video,
                "SHORT" or "SHORTS" => YouTubeVideoFilterType.Short,
                _ => YouTubeVideoFilterType.All,
            };

            int maxResults = 5;
            string? rawMax = GetOptionalString(resolvedParameters, "maxResults");
            if (!string.IsNullOrWhiteSpace(rawMax)
                && int.TryParse(rawMax, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedMax)
                && parsedMax > 0)
            {
                maxResults = Math.Clamp(parsedMax, 1, 50);
            }

            bool excludeLive = !string.Equals(GetOptionalString(resolvedParameters, "excludeLive"), "false", StringComparison.OrdinalIgnoreCase);

            YouTubeLatestVideosQuery query = new(
                FilterType: filterType,
                MaxResults: maxResults,
                ExcludeLive: excludeLive,
                TitleQuery: GetOptionalString(resolvedParameters, "titleQuery"),
                Tag: GetOptionalString(resolvedParameters, "tag"),
                ChannelId: GetOptionalString(resolvedParameters, "channelId"));

            YouTubeLatestVideosResult result = await service.GetLatestAsync(context.WorkspaceId, query, cancellationToken).ConfigureAwait(false);
            IReadOnlyList<Video> videos = result.Videos ?? [];

            var projected = videos.Select(static v => new
            {
                id = v.Id,
                title = v.Snippet?.Title,
                url = string.IsNullOrWhiteSpace(v.Id) ? null : $"https://www.youtube.com/watch?v={v.Id}",
                channelId = v.Snippet?.ChannelId,
                publishedAt = v.Snippet?.PublishedAt,
                durationSeconds = (int)(v.ContentDetails?.Duration?.TotalSeconds ?? 0),
                viewCount = v.Statistics?.ViewCount,
                tags = v.Snippet?.Tags,
            });

            return JsonSerializer.Serialize(projected, _jsonOptions);
        }
    }

    /// <summary>
    /// Creates a timestamped VOD chapter marker via <see cref="IYouTubeChapterTracker"/> (<c>youtube.create_chapter_marker</c>).
    /// </summary>
    private sealed class CreateChapterMarkerActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "youtube.create_chapter_marker";

        /// <inheritdoc/>
        public string PlatformId => _youtubePlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _chaptersCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Create VOD Chapter Marker";

        /// <inheritdoc/>
        public string RequiredPermissionKey => YouTubeActionPermissions.ChaptersCreate;

        /// <inheritdoc/>
        public string? DefaultOutputVariableName => "youtube_chapter_timestamp";

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("label", "Chapter Marker Label", ActionInputKind.TemplateString, IsRequired: true),
        ];

        /// <inheritdoc/>
        public async ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(context);
            if (context.ServiceProvider?.GetService(typeof(IYouTubeChapterTracker)) is not IYouTubeChapterTracker tracker)
            {
                return null;
            }

            string label = GetRequiredString(resolvedParameters, "label");
            YouTubeChapterMarker marker = await tracker
                .RecordMarkerAsync(context.WorkspaceId, label, "action", explicitOffset: null, cancellationToken)
                .ConfigureAwait(false);

            return $"{marker.FormattedTimestamp} {marker.Label}";
        }
    }

    /// <summary>
    /// Deletes a YouTube Live chat message via <c>liveChatMessages.delete</c> (<c>youtube.api.chat.delete_message</c>).
    /// </summary>
    private sealed class DeleteChatMessageActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "youtube.api.chat.delete_message";

        /// <inheritdoc/>
        public string PlatformId => _youtubePlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _chatCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Delete Live Chat Message";

        /// <inheritdoc/>
        public string RequiredPermissionKey => YouTubeActionPermissions.ChatDelete;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("messageId", "Live Chat Message ID", ActionInputKind.TemplateString, IsRequired: true),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            ExecuteWithLeaseAsync(context, async lease =>
            {
                string messageId = GetRequiredString(resolvedParameters, "messageId");
                JsonApiResponse? response = await LiveChatMessage.DeleteAsync(lease.YouTubeSession, messageId).ConfigureAwait(false);
                EnsureSuccess(response, this.ActionId);
                return messageId;
            }, cancellationToken);
    }

    /// <summary>
    /// Times out a YouTube Live chat user via <c>liveChatBans.insert</c> (<c>youtube.api.moderation.timeout_user</c>).
    /// </summary>
    private sealed class TimeoutUserActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "youtube.api.moderation.timeout_user";

        /// <inheritdoc/>
        public string PlatformId => _youtubePlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _moderationCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Timeout Live Chat User";

        /// <inheritdoc/>
        public string RequiredPermissionKey => YouTubeActionPermissions.ModerationTimeout;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("channelId", "Target Channel ID", ActionInputKind.TemplateString, IsRequired: true),
            new("durationSeconds", "Duration (Seconds)", ActionInputKind.Integer, IsRequired: false, DefaultValue: "300"),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            ExecuteWithLeaseAsync(context, async lease =>
            {
                string channelId = GetRequiredString(resolvedParameters, "channelId");
                string? rawDuration = GetOptionalString(resolvedParameters, "durationSeconds");
                ulong durationSeconds = 300UL;
                if (!string.IsNullOrWhiteSpace(rawDuration))
                {
                    if (!ulong.TryParse(rawDuration, NumberStyles.Integer, CultureInfo.InvariantCulture, out durationSeconds)
                        || durationSeconds == 0)
                    {
                        throw new ArgumentException("durationSeconds must be a positive integer.", nameof(resolvedParameters));
                    }

                    durationSeconds = Math.Min(durationSeconds, 86_400UL);
                }

                string liveChatId = await ResolveLiveChatIdAsync(context, cancellationToken).ConfigureAwait(false);
                LiveChatBan? response = await LiveChatBan.InsertAsync(
                    lease.YouTubeSession,
                    liveChatId,
                    channelId,
                    LiveChatBanTypes.Temporary,
                    durationSeconds).ConfigureAwait(false);
                EnsureSuccess(response, this.ActionId);
                return response?.Id;
            }, cancellationToken);
    }

    /// <summary>
    /// Permanently bans a YouTube Live chat user via <c>liveChatBans.insert</c> (<c>youtube.api.moderation.ban_user</c>).
    /// </summary>
    private sealed class BanUserActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "youtube.api.moderation.ban_user";

        /// <inheritdoc/>
        public string PlatformId => _youtubePlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _moderationCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Ban Live Chat User";

        /// <inheritdoc/>
        public string RequiredPermissionKey => YouTubeActionPermissions.ModerationBan;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("channelId", "Target Channel ID", ActionInputKind.TemplateString, IsRequired: true),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            ExecuteWithLeaseAsync(context, async lease =>
            {
                string channelId = GetRequiredString(resolvedParameters, "channelId");
                string liveChatId = await ResolveLiveChatIdAsync(context, cancellationToken).ConfigureAwait(false);
                LiveChatBan? response = await LiveChatBan.InsertAsync(
                    lease.YouTubeSession,
                    liveChatId,
                    channelId,
                    LiveChatBanTypes.Permanent).ConfigureAwait(false);
                EnsureSuccess(response, this.ActionId);
                return response?.Id;
            }, cancellationToken);
    }

    /// <summary>
    /// Unbans a YouTube Live chat user via <c>liveChatBans.delete</c> (<c>youtube.api.moderation.unban_user</c>).
    /// </summary>
    private sealed class UnbanUserActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "youtube.api.moderation.unban_user";

        /// <inheritdoc/>
        public string PlatformId => _youtubePlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _moderationCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Unban Live Chat User";

        /// <inheritdoc/>
        public string RequiredPermissionKey => YouTubeActionPermissions.ModerationUnban;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("banId", "Live Chat Ban ID", ActionInputKind.TemplateString, IsRequired: true),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            ExecuteWithLeaseAsync(context, async lease =>
            {
                string banId = GetRequiredString(resolvedParameters, "banId");
                JsonApiResponse? response = await LiveChatBan.DeleteAsync(lease.YouTubeSession, banId).ConfigureAwait(false);
                EnsureSuccess(response, this.ActionId);
                return banId;
            }, cancellationToken);
    }

    /// <summary>
    /// Updates a live broadcast's title or description via <c>liveBroadcasts.update</c> (<c>youtube.api.broadcast.update_metadata</c>).
    /// </summary>
    private sealed class UpdateBroadcastMetadataActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "youtube.api.broadcast.update_metadata";

        /// <inheritdoc/>
        public string PlatformId => _youtubePlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _broadcastCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Update Broadcast Metadata";

        /// <inheritdoc/>
        public string RequiredPermissionKey => YouTubeActionPermissions.BroadcastUpdate;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("broadcastId", "Broadcast ID (optional)", ActionInputKind.TemplateString, IsRequired: false),
            new("title", "Broadcast Title", ActionInputKind.TemplateString, IsRequired: false),
            new("description", "Broadcast Description", ActionInputKind.TemplateString, IsRequired: false),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            ExecuteWithLeaseAsync(context, async lease =>
            {
                string broadcastId = await ResolveBroadcastIdAsync(context, resolvedParameters, cancellationToken).ConfigureAwait(false);
                string? title = GetOptionalString(resolvedParameters, "title");
                string? description = GetOptionalString(resolvedParameters, "description");
                if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(description))
                {
                    throw new ArgumentException("At least one of 'title' or 'description' must be provided.", nameof(resolvedParameters));
                }

                LiveBroadcast? response = await LiveBroadcast.UpdateAsync(
                    lease.YouTubeSession,
                    new LiveBroadcastUpdateRequest
                    {
                        Id = broadcastId,
                        Snippet = new LiveBroadcastUpdateSnippet
                        {
                            Title = title,
                            Description = description,
                        },
                    },
                    part: "snippet").ConfigureAwait(false);

                return response is null || !response.IsSuccessStatusCode
                    ? throw new InvalidOperationException($"YouTube action '{this.ActionId}' failed with status {response?.HttpStatus}.")
                    : response.Id ?? broadcastId;
            }, cancellationToken);
    }

    /// <summary>
    /// Inserts an ad cuepoint into an active live broadcast via <c>liveBroadcasts.cuepoint</c> (<c>youtube.api.broadcast.insert_cuepoint</c>).
    /// </summary>
    private sealed class InsertBroadcastCuepointActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "youtube.api.broadcast.insert_cuepoint";

        /// <inheritdoc/>
        public string PlatformId => _youtubePlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _broadcastCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Insert Broadcast Ad Cuepoint";

        /// <inheritdoc/>
        public string RequiredPermissionKey => YouTubeActionPermissions.BroadcastCuepoint;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("broadcastId", "Broadcast ID (optional)", ActionInputKind.TemplateString, IsRequired: false),
            new("durationSeconds", "Ad Duration (Seconds)", ActionInputKind.Integer, IsRequired: false, DefaultValue: "30"),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            ExecuteWithLeaseAsync(context, async lease =>
            {
                string broadcastId = await ResolveBroadcastIdAsync(context, resolvedParameters, cancellationToken).ConfigureAwait(false);
                long? durationSeconds = 30;
                string? rawDuration = GetOptionalString(resolvedParameters, "durationSeconds");
                if (!string.IsNullOrWhiteSpace(rawDuration)
                    && long.TryParse(rawDuration, NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed)
                    && parsed > 0)
                {
                    durationSeconds = parsed;
                }

                LiveBroadcastCuepoint? response = await LiveBroadcast
                    .InsertCuepointAsync(lease.YouTubeSession, broadcastId, "cueTypeAd", durationSeconds)
                    .ConfigureAwait(false) ?? throw new InvalidOperationException($"YouTube action '{this.ActionId}' returned an empty response.");
                return response.Id ?? broadcastId;
            }, cancellationToken);
    }

    #endregion Action Handlers
}
