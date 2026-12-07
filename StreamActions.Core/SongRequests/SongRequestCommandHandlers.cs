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

using StreamActions.Core.Commands;
using StreamActions.Core.Entities.Features;
using System.Globalization;

namespace StreamActions.Core.SongRequests;

/// <summary>
/// Shared localization and formatting helpers for Song Request chat commands.
/// </summary>
internal static class SongRequestCommandHelper
{
    /// <summary>
    /// Localization module name for song request responses.
    /// </summary>
    internal const string _moduleName = "songs";

    /// <summary>
    /// Fallback English message when song request services are unavailable.
    /// </summary>
    internal const string _fallbackUnavailable = "{sender}, song requests are currently unavailable.";

    /// <summary>
    /// Resolves a localized response template from the <c>songs</c> module and sends it via <paramref name="context"/>.
    /// </summary>
    /// <param name="context">The command execution context.</param>
    /// <param name="localizer">Optional localizer instance.</param>
    /// <param name="responseKey">The localization key inside <c>songs.json</c>.</param>
    /// <param name="fallbackTemplate">Fallback English template string.</param>
    /// <param name="positionalArgs">Positional placeholder values (<c>{1}</c>, <c>{2}</c>, ...).</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous reply operation.</returns>
    internal static async ValueTask SendReplyAsync(
        BuiltInCommandContext context,
        IStreamActionsLocalizer? localizer,
        string responseKey,
        string fallbackTemplate,
        IReadOnlyList<string> positionalArgs,
        CancellationToken cancellationToken)
    {
        string? template = null;
        if (localizer is not null)
        {
            template = await localizer
                .GetResponseTemplateAsync(
                    context.Invocation.WorkspaceId,
                    _moduleName,
                    responseKey,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }

        string formatted = CommandResponseFormatter.FormatTemplate(
            template ?? fallbackTemplate,
            context.Invocation.Sender.DisplayName,
            positionalArgs);

        await context.SendReplyAsync(formatted, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Extracts the normalized invoking user identifier from <paramref name="context"/>.
    /// </summary>
    /// <param name="context">The command execution context.</param>
    /// <returns>The platform user ID or username fallback.</returns>
    internal static string GetSenderUserId(BuiltInCommandContext context) =>
        !string.IsNullOrWhiteSpace(context.Invocation.Sender.PlatformUserId)
            ? context.Invocation.Sender.PlatformUserId.Trim()
            : context.Invocation.Sender.Username.Trim();

    /// <summary>
    /// Formats a machine-readable song request failure reason for chat feedback.
    /// </summary>
    /// <param name="reason">The failure code.</param>
    /// <returns>A human-readable failure explanation.</returns>
    internal static string FormatFailureReason(string? reason) => reason switch
    {
        "song_requests_disabled" => "song requests are currently disabled",
        "queue_full" => "the song queue is full",
        "viewer_limit_reached" => "you have reached the maximum number of queued requests",
        "video_blocked" => "that video is on the channel blocklist",
        "channel_blocked" => "that YouTube channel is on the blocklist",
        "not_embeddable" => "that video does not allow embedding",
        "live_stream_blocked" => "live streams cannot be requested",
        "age_restricted_blocked" => "age-restricted videos cannot be requested",
        "duration_exceeded" => "the video exceeds the maximum allowed duration",
        "min_views_not_met" => "the video does not meet the minimum view count",
        "min_like_ratio_not_met" => "the video does not meet the minimum like-to-view ratio",
        "insufficient_points" => "you do not have enough loyalty points",
        "points_unavailable" => "loyalty points are currently unavailable",
        "video_not_found" => "no matching YouTube video was found",
        "youtube_api_not_configured" => "YouTube search requires a valid video URL/ID or configured API key",
        "invalid_youtube_url" or "invalid_video" or "empty_input" => "please provide a valid YouTube link, video ID, or search query",
        null => "request rejected",
        _ => reason,
    };

    /// <summary>
    /// Formats duration seconds as <c>m:ss</c> or <c>h:mm:ss</c>.
    /// </summary>
    /// <param name="seconds">Total duration in seconds.</param>
    /// <returns>Formatted duration string.</returns>
    internal static string FormatDuration(int seconds)
    {
        if (seconds <= 0)
        {
            return "0:00";
        }

        TimeSpan span = TimeSpan.FromSeconds(seconds);
        return span.TotalHours >= 1
            ? $"{(int)span.TotalHours}:{span.Minutes:D2}:{span.Seconds:D2}"
            : $"{span.Minutes}:{span.Seconds:D2}";
    }
}

/// <summary>
/// Implements <c>!sr</c> / <c>!songrequest</c> / <c>!bot sr</c> (<c>bot.sr</c>) to request a YouTube song.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="SrCommandHandler"/> class.
/// </para>
/// </remarks>
/// <param name="songRequestService">Optional song request service.</param>
/// <param name="localizer">Optional localizer.</param>
[Command(
    "sr",
    Aliases = ["songrequest"],
    DefaultPermissionKey = BuiltInPermissionKeys.ActionRunCommand,
    AllowCustomOverride = true,
    Description = "Request a YouTube song for the stream media queue.")]
public sealed class SrCommandHandler(
    ISongRequestService? songRequestService = null,
    IStreamActionsLocalizer? localizer = null) : IBuiltInCommandHandler
{
    /// <summary>
    /// Optional explicit <see cref="ISongRequestService"/>.
    /// </summary>
    private readonly ISongRequestService? _songRequestService = songRequestService;

    /// <summary>
    /// Optional explicit <see cref="IStreamActionsLocalizer"/>.
    /// </summary>
    private readonly IStreamActionsLocalizer? _localizer = localizer;

    /// <summary>
    /// Shared top-level triggers exposing <c>!sr</c> and <c>!songrequest</c>.
    /// </summary>
    private static readonly IReadOnlyList<string> _topLevelTriggers = ["sr", "songrequest"];

    /// <inheritdoc/>
    public string CommandId => "bot.sr";

    /// <inheritdoc/>
    public string DefaultSubCommandTrigger => "sr";

    /// <inheritdoc/>
    public IReadOnlyList<string> OptionalTopLevelTriggers => _topLevelTriggers;

    /// <inheritdoc/>
    public bool AllowCustomOverride => true;

    /// <inheritdoc/>
    public string? RequiredPermissionKey => BuiltInPermissionKeys.ActionRunCommand;

    /// <inheritdoc/>
    public async ValueTask ExecuteAsync(BuiltInCommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        IStreamActionsLocalizer? effectiveLocalizer = this._localizer ?? context.Localizer;
        ISongRequestService? service = this._songRequestService
            ?? (context.Services?.GetService(typeof(ISongRequestService)) as ISongRequestService);

        if (service is null)
        {
            await SongRequestCommandHelper.SendReplyAsync(
                context,
                effectiveLocalizer,
                "songsUnavailable",
                SongRequestCommandHelper._fallbackUnavailable,
                [],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        string input = !string.IsNullOrWhiteSpace(context.RawArguments)
            ? context.RawArguments.Trim()
            : string.Join(' ', context.Arguments).Trim();

        if (string.IsNullOrWhiteSpace(input))
        {
            await SongRequestCommandHelper.SendReplyAsync(
                context,
                effectiveLocalizer,
                "srUsage",
                "{sender}, usage: !sr <YouTube URL, video ID, or search query>",
                [],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        SongRequestResult result = await service.RequestSongAsync(
            new SongRequestSubmission(
                WorkspaceId: context.Invocation.WorkspaceId,
                Input: input,
                PlatformId: context.Invocation.PlatformId,
                PlatformUserId: SongRequestCommandHelper.GetSenderUserId(context),
                DisplayName: context.Invocation.Sender.DisplayName,
                Designations: context.ActorIdentity.Designations),
            cancellationToken).ConfigureAwait(false);

        if (!result.Succeeded || result.Item is null)
        {
            await SongRequestCommandHelper.SendReplyAsync(
                context,
                effectiveLocalizer,
                "srFailed",
                "{sender}, could not add song request: {1}.",
                [SongRequestCommandHelper.FormatFailureReason(result.FailureReason)],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        await SongRequestCommandHelper.SendReplyAsync(
            context,
            effectiveLocalizer,
            "srAdded",
            "{sender}, added '{1}' to the song queue at #{2}.",
            [result.Item.Title, result.QueuePosition.ToString(CultureInfo.InvariantCulture)],
            cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// Implements <c>!wrongsong</c> / <c>!bot wrongsong</c> (<c>bot.wrongsong</c>) to remove the requester's most recent unplayed song.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="WrongSongCommandHandler"/> class.
/// </para>
/// </remarks>
/// <param name="songRequestService">Optional song request service.</param>
/// <param name="localizer">Optional localizer.</param>
[Command(
    "wrongsong",
    DefaultPermissionKey = BuiltInPermissionKeys.ActionRunCommand,
    AllowCustomOverride = true,
    Description = "Remove your most recent unplayed song request from the queue.")]
public sealed class WrongSongCommandHandler(
    ISongRequestService? songRequestService = null,
    IStreamActionsLocalizer? localizer = null) : IBuiltInCommandHandler
{
    /// <summary>
    /// Optional explicit <see cref="ISongRequestService"/>.
    /// </summary>
    private readonly ISongRequestService? _songRequestService = songRequestService;

    /// <summary>
    /// Optional explicit <see cref="IStreamActionsLocalizer"/>.
    /// </summary>
    private readonly IStreamActionsLocalizer? _localizer = localizer;

    /// <summary>
    /// Shared top-level triggers exposing <c>!wrongsong</c>.
    /// </summary>
    private static readonly IReadOnlyList<string> _topLevelTriggers = ["wrongsong"];

    /// <inheritdoc/>
    public string CommandId => "bot.wrongsong";

    /// <inheritdoc/>
    public string DefaultSubCommandTrigger => "wrongsong";

    /// <inheritdoc/>
    public IReadOnlyList<string> OptionalTopLevelTriggers => _topLevelTriggers;

    /// <inheritdoc/>
    public bool AllowCustomOverride => true;

    /// <inheritdoc/>
    public string? RequiredPermissionKey => BuiltInPermissionKeys.ActionRunCommand;

    /// <inheritdoc/>
    public async ValueTask ExecuteAsync(BuiltInCommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        IStreamActionsLocalizer? effectiveLocalizer = this._localizer ?? context.Localizer;
        ISongRequestService? service = this._songRequestService
            ?? (context.Services?.GetService(typeof(ISongRequestService)) as ISongRequestService);

        if (service is null)
        {
            await SongRequestCommandHelper.SendReplyAsync(
                context,
                effectiveLocalizer,
                "songsUnavailable",
                SongRequestCommandHelper._fallbackUnavailable,
                [],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        WrongSongResult result = await service.RemoveLastViewerRequestAsync(
            context.Invocation.WorkspaceId,
            context.Invocation.PlatformId,
            SongRequestCommandHelper.GetSenderUserId(context),
            cancellationToken: cancellationToken).ConfigureAwait(false);

        if (!result.Succeeded || result.RemovedItem is null)
        {
            await SongRequestCommandHelper.SendReplyAsync(
                context,
                effectiveLocalizer,
                "wrongSongNone",
                "{sender}, you have no unplayed songs in the queue to remove.",
                [],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        if (result.PointsRefunded > 0)
        {
            await SongRequestCommandHelper.SendReplyAsync(
                context,
                effectiveLocalizer,
                "wrongSongRemovedRefunded",
                "{sender}, removed '{1}' from the queue and refunded {2} points.",
                [result.RemovedItem.Title, result.PointsRefunded.ToString(CultureInfo.InvariantCulture)],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        await SongRequestCommandHelper.SendReplyAsync(
            context,
            effectiveLocalizer,
            "wrongSongRemoved",
            "{sender}, removed '{1}' from the queue.",
            [result.RemovedItem.Title],
            cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// Implements <c>!voteskip</c> / <c>!bot voteskip</c> (<c>bot.voteskip</c>) to vote to skip the currently playing song.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="VoteSkipCommandHandler"/> class.
/// </para>
/// </remarks>
/// <param name="songRequestService">Optional song request service.</param>
/// <param name="localizer">Optional localizer.</param>
[Command(
    "voteskip",
    DefaultPermissionKey = BuiltInPermissionKeys.ActionRunCommand,
    AllowCustomOverride = true,
    Description = "Vote to skip the currently playing song.")]
public sealed class VoteSkipCommandHandler(
    ISongRequestService? songRequestService = null,
    IStreamActionsLocalizer? localizer = null) : IBuiltInCommandHandler
{
    /// <summary>
    /// Optional explicit <see cref="ISongRequestService"/>.
    /// </summary>
    private readonly ISongRequestService? _songRequestService = songRequestService;

    /// <summary>
    /// Optional explicit <see cref="IStreamActionsLocalizer"/>.
    /// </summary>
    private readonly IStreamActionsLocalizer? _localizer = localizer;

    /// <summary>
    /// Shared top-level triggers exposing <c>!voteskip</c>.
    /// </summary>
    private static readonly IReadOnlyList<string> _topLevelTriggers = ["voteskip"];

    /// <inheritdoc/>
    public string CommandId => "bot.voteskip";

    /// <inheritdoc/>
    public string DefaultSubCommandTrigger => "voteskip";

    /// <inheritdoc/>
    public IReadOnlyList<string> OptionalTopLevelTriggers => _topLevelTriggers;

    /// <inheritdoc/>
    public bool AllowCustomOverride => true;

    /// <inheritdoc/>
    public string? RequiredPermissionKey => BuiltInPermissionKeys.ActionRunCommand;

    /// <inheritdoc/>
    public async ValueTask ExecuteAsync(BuiltInCommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        IStreamActionsLocalizer? effectiveLocalizer = this._localizer ?? context.Localizer;
        ISongRequestService? service = this._songRequestService
            ?? (context.Services?.GetService(typeof(ISongRequestService)) as ISongRequestService);

        if (service is null)
        {
            await SongRequestCommandHelper.SendReplyAsync(
                context,
                effectiveLocalizer,
                "songsUnavailable",
                SongRequestCommandHelper._fallbackUnavailable,
                [],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        VoteSkipResult result = await service.VoteSkipAsync(
            context.Invocation.WorkspaceId,
            context.Invocation.PlatformId,
            SongRequestCommandHelper.GetSenderUserId(context),
            cancellationToken: cancellationToken).ConfigureAwait(false);

        if (!result.Succeeded)
        {
            await SongRequestCommandHelper.SendReplyAsync(
                context,
                effectiveLocalizer,
                "voteSkipNothingPlaying",
                "{sender}, there is no song currently playing to skip.",
                [],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        if (result.SkippedAndAdvanced)
        {
            string skippedTitle = result.SkippedItem?.Title ?? "current song";
            string nextInfo = result.NextItem is not null
                ? $" Now playing: {result.NextItem.Title}."
                : string.Empty;

            await SongRequestCommandHelper.SendReplyAsync(
                context,
                effectiveLocalizer,
                "voteSkipPassed",
                "{sender}, vote skip passed ({1}/{2})! Skipped '{3}'.{4}",
                [
                    result.CurrentVotes.ToString(CultureInfo.InvariantCulture),
                    result.Threshold.ToString(CultureInfo.InvariantCulture),
                    skippedTitle,
                    nextInfo,
                ],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        await SongRequestCommandHelper.SendReplyAsync(
            context,
            effectiveLocalizer,
            "voteSkipRecorded",
            "{sender}, vote skip recorded ({1}/{2}).",
            [
                result.CurrentVotes.ToString(CultureInfo.InvariantCulture),
                result.Threshold.ToString(CultureInfo.InvariantCulture),
            ],
            cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// Implements <c>!currentsong</c> / <c>!bot currentsong</c> (<c>bot.currentsong</c>) to display the currently playing song.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="CurrentSongCommandHandler"/> class.
/// </para>
/// </remarks>
/// <param name="songRequestService">Optional song request service.</param>
/// <param name="localizer">Optional localizer.</param>
[Command(
    "currentsong",
    DefaultPermissionKey = BuiltInPermissionKeys.ActionRunCommand,
    AllowCustomOverride = true,
    Description = "Display the currently playing song.")]
public sealed class CurrentSongCommandHandler(
    ISongRequestService? songRequestService = null,
    IStreamActionsLocalizer? localizer = null) : IBuiltInCommandHandler
{
    /// <summary>
    /// Optional explicit <see cref="ISongRequestService"/>.
    /// </summary>
    private readonly ISongRequestService? _songRequestService = songRequestService;

    /// <summary>
    /// Optional explicit <see cref="IStreamActionsLocalizer"/>.
    /// </summary>
    private readonly IStreamActionsLocalizer? _localizer = localizer;

    /// <summary>
    /// Shared top-level triggers exposing <c>!currentsong</c>.
    /// </summary>
    private static readonly IReadOnlyList<string> _topLevelTriggers = ["currentsong"];

    /// <inheritdoc/>
    public string CommandId => "bot.currentsong";

    /// <inheritdoc/>
    public string DefaultSubCommandTrigger => "currentsong";

    /// <inheritdoc/>
    public IReadOnlyList<string> OptionalTopLevelTriggers => _topLevelTriggers;

    /// <inheritdoc/>
    public bool AllowCustomOverride => true;

    /// <inheritdoc/>
    public string? RequiredPermissionKey => BuiltInPermissionKeys.ActionRunCommand;

    /// <inheritdoc/>
    public async ValueTask ExecuteAsync(BuiltInCommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        IStreamActionsLocalizer? effectiveLocalizer = this._localizer ?? context.Localizer;
        ISongRequestService? service = this._songRequestService
            ?? (context.Services?.GetService(typeof(ISongRequestService)) as ISongRequestService);

        if (service is null)
        {
            await SongRequestCommandHelper.SendReplyAsync(
                context,
                effectiveLocalizer,
                "songsUnavailable",
                SongRequestCommandHelper._fallbackUnavailable,
                [],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        WorkspaceSongQueueItem? current = await service
            .GetCurrentSongAsync(context.Invocation.WorkspaceId, cancellationToken)
            .ConfigureAwait(false);

        if (current is null)
        {
            await SongRequestCommandHelper.SendReplyAsync(
                context,
                effectiveLocalizer,
                "currentSongNone",
                "{sender}, no song is currently playing.",
                [],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        await SongRequestCommandHelper.SendReplyAsync(
            context,
            effectiveLocalizer,
            "currentSongPlaying",
            "{sender}, currently playing: '{1}' ({2}) requested by {3}.",
            [
                current.Title,
                SongRequestCommandHelper.FormatDuration(current.DurationSeconds),
                current.RequesterDisplayName,
            ],
            cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// Implements <c>!songlist</c> / <c>!bot songlist</c> (<c>bot.songlist</c>) to summarize the upcoming song queue.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="SongListCommandHandler"/> class.
/// </para>
/// </remarks>
/// <param name="songRequestService">Optional song request service.</param>
/// <param name="localizer">Optional localizer.</param>
[Command(
    "songlist",
    DefaultPermissionKey = BuiltInPermissionKeys.ActionRunCommand,
    AllowCustomOverride = true,
    Description = "List upcoming songs in the stream media queue.")]
public sealed class SongListCommandHandler(
    ISongRequestService? songRequestService = null,
    IStreamActionsLocalizer? localizer = null) : IBuiltInCommandHandler
{
    /// <summary>
    /// Optional explicit <see cref="ISongRequestService"/>.
    /// </summary>
    private readonly ISongRequestService? _songRequestService = songRequestService;

    /// <summary>
    /// Optional explicit <see cref="IStreamActionsLocalizer"/>.
    /// </summary>
    private readonly IStreamActionsLocalizer? _localizer = localizer;

    /// <summary>
    /// Shared top-level triggers exposing <c>!songlist</c>.
    /// </summary>
    private static readonly IReadOnlyList<string> _topLevelTriggers = ["songlist"];

    /// <inheritdoc/>
    public string CommandId => "bot.songlist";

    /// <inheritdoc/>
    public string DefaultSubCommandTrigger => "songlist";

    /// <inheritdoc/>
    public IReadOnlyList<string> OptionalTopLevelTriggers => _topLevelTriggers;

    /// <inheritdoc/>
    public bool AllowCustomOverride => true;

    /// <inheritdoc/>
    public string? RequiredPermissionKey => BuiltInPermissionKeys.ActionRunCommand;

    /// <inheritdoc/>
    public async ValueTask ExecuteAsync(BuiltInCommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        IStreamActionsLocalizer? effectiveLocalizer = this._localizer ?? context.Localizer;
        ISongRequestService? service = this._songRequestService
            ?? (context.Services?.GetService(typeof(ISongRequestService)) as ISongRequestService);

        if (service is null)
        {
            await SongRequestCommandHelper.SendReplyAsync(
                context,
                effectiveLocalizer,
                "songsUnavailable",
                SongRequestCommandHelper._fallbackUnavailable,
                [],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        SongQueueSnapshot snapshot = await service
            .GetQueueAsync(context.Invocation.WorkspaceId, cancellationToken)
            .ConfigureAwait(false);

        if (snapshot.QueuedSongs.Count == 0)
        {
            await SongRequestCommandHelper.SendReplyAsync(
                context,
                effectiveLocalizer,
                "songListEmpty",
                "{sender}, the song queue is currently empty.",
                [],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        string preview = string.Join(
            ", ",
            snapshot.QueuedSongs
                .Take(5)
                .Select(static (item, index) => $"#{index + 1} {item.Title} ({item.RequesterDisplayName})"));

        await SongRequestCommandHelper.SendReplyAsync(
            context,
            effectiveLocalizer,
            "songListSummary",
            "{sender}, {1} song(s) in queue: {2}",
            [snapshot.QueuedSongs.Count.ToString(CultureInfo.InvariantCulture), preview],
            cancellationToken).ConfigureAwait(false);
    }
}
