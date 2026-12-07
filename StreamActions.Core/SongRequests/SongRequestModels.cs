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

using StreamActions.Core.Entities.Features;

namespace StreamActions.Core.SongRequests;

/// <summary>
/// Defines lifecycle states for a <see cref="WorkspaceSongQueueItem"/>.
/// </summary>
public enum SongQueueItemStatus
{
    /// <summary>
    /// The song is waiting in the queue to be played.
    /// </summary>
    Queued = 0,

    /// <summary>
    /// The song is currently playing in the player host.
    /// </summary>
    Playing = 1,

    /// <summary>
    /// The song finished playing normally.
    /// </summary>
    Played = 2,

    /// <summary>
    /// The song was skipped by a moderator, broadcaster, or viewer vote-skip.
    /// </summary>
    Skipped = 3,

    /// <summary>
    /// The song was removed before playing (for example, via <c>!wrongsong</c> or moderation).
    /// </summary>
    Removed = 4,
}

/// <summary>
/// Categorizes a <see cref="WorkspaceSongBlocklistEntry"/> target identifier.
/// </summary>
public enum SongBlocklistEntryType
{
    /// <summary>
    /// Blocks an individual 11-character YouTube video identifier.
    /// </summary>
    VideoId = 0,

    /// <summary>
    /// Blocks all videos originating from a specific YouTube channel identifier.
    /// </summary>
    ChannelId = 1,
}

/// <summary>
/// Categorizes the outcome of resolving YouTube video metadata.
/// </summary>
public enum YouTubeMetadataResolutionStatus
{
    /// <summary>
    /// Video metadata was resolved from the YouTube Data API.
    /// </summary>
    Resolved = 0,

    /// <summary>
    /// No YouTube Data API key or workspace secret is configured.
    /// </summary>
    NotConfigured = 1,

    /// <summary>
    /// The video or search query returned no matching playable YouTube video.
    /// </summary>
    NotFound = 2,

    /// <summary>
    /// The supplied input was blank or malformed.
    /// </summary>
    InvalidInput = 3,

    /// <summary>
    /// An HTTP or JSON parsing error prevented resolving video metadata.
    /// </summary>
    Error = 4,
}

/// <summary>
/// Configuration options for <see cref="YouTubeVideoMetadataResolver"/>.
/// </summary>
public sealed class YouTubeDataApiOptions
{
    /// <summary>
    /// Configuration section name for YouTube Data API settings.
    /// </summary>
    public const string SectionName = "YouTube";

    /// <summary>
    /// Gets or sets the optional global YouTube Data API v3 key.
    /// </summary>
    public string? ApiKey { get; set; }

    /// <summary>
    /// Gets or sets the workspace secret name checked in <see cref="ISecretVault"/> when <see cref="ApiKey"/> is unset.
    /// </summary>
    public string WorkspaceSecretName { get; set; } = "youtube_api_key";

    /// <summary>
    /// Gets or sets the YouTube Data API v3 base URL without a trailing slash.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "Configuration binding base URL template.")]
    public string BaseUrl { get; set; } = "https://www.googleapis.com/youtube/v3";
}

/// <summary>
/// Resolved YouTube Data API v3 metadata for a single video.
/// </summary>
/// <param name="VideoId">The validated 11-character YouTube video identifier.</param>
/// <param name="Title">The video title.</param>
/// <param name="ChannelId">The uploading YouTube channel identifier.</param>
/// <param name="ChannelTitle">The uploading YouTube channel display name.</param>
/// <param name="DurationSeconds">The parsed video duration in seconds.</param>
/// <param name="ViewCount">The reported total view count.</param>
/// <param name="LikeCount">The reported total like count.</param>
/// <param name="IsEmbeddable">Whether the video permits off-site embedding.</param>
/// <param name="IsLiveStream">Whether the video is a live or upcoming live broadcast.</param>
/// <param name="IsAgeRestricted">Whether the video carries an age-restricted rating (<c>ytAgeRestricted</c>).</param>
public sealed record YouTubeVideoMetadata(
    string VideoId,
    string Title,
    string ChannelId,
    string ChannelTitle,
    int DurationSeconds,
    long ViewCount,
    long LikeCount,
    bool IsEmbeddable,
    bool IsLiveStream,
    bool IsAgeRestricted);

/// <summary>
/// Outcome of looking up metadata for a YouTube URL, video ID, or search query.
/// </summary>
/// <param name="Status">The lookup status.</param>
/// <param name="Metadata">The resolved metadata when <paramref name="Status"/> is <see cref="YouTubeMetadataResolutionStatus.Resolved"/>.</param>
/// <param name="FailureReason">Optional diagnostic or machine-readable failure reason.</param>
public sealed record YouTubeMetadataResolutionResult(
    YouTubeMetadataResolutionStatus Status,
    YouTubeVideoMetadata? Metadata = null,
    string? FailureReason = null);

/// <summary>
/// Input parameters for submitting a viewer or panel song request.
/// </summary>
/// <param name="WorkspaceId">The target workspace identifier.</param>
/// <param name="Input">The YouTube URL, 11-character video ID, or search query.</param>
/// <param name="PlatformId">The originating platform identifier.</param>
/// <param name="PlatformUserId">The originating platform-specific user identifier.</param>
/// <param name="DisplayName">The requester's display name.</param>
/// <param name="ViewerProfileId">Optional pre-resolved canonical viewer profile identifier.</param>
/// <param name="Designations">Platform designations held by the requester for VIP/Subscriber priority evaluation.</param>
/// <param name="BypassGuardrails">Whether panel moderators/broadcasters explicitly bypass viewer guardrail checks.</param>
public sealed record SongRequestSubmission(
    Guid WorkspaceId,
    string Input,
    string PlatformId,
    string PlatformUserId,
    string DisplayName,
    Guid? ViewerProfileId = null,
    PlatformUserDesignations Designations = PlatformUserDesignations.None,
    bool BypassGuardrails = false);

/// <summary>
/// Outcome of attempting to enqueue a song request.
/// </summary>
/// <param name="Succeeded">Whether the song was accepted and added to the queue.</param>
/// <param name="Item">The created queue item when <paramref name="Succeeded"/> is <see langword="true"/>.</param>
/// <param name="FailureReason">Normalized machine-readable failure code when <paramref name="Succeeded"/> is <see langword="false"/>.</param>
/// <param name="QueuePosition">1-based effective playback rank in the queued items list when succeeded.</param>
public sealed record SongRequestResult(
    bool Succeeded,
    WorkspaceSongQueueItem? Item = null,
    string? FailureReason = null,
    int QueuePosition = 0);

/// <summary>
/// Outcome of removing a viewer's most recent unplayed request via <c>!wrongsong</c>.
/// </summary>
/// <param name="Succeeded">Whether a queued request was found and removed.</param>
/// <param name="RemovedItem">The removed queue item when succeeded.</param>
/// <param name="PointsRefunded">The number of loyalty points refunded to the requester.</param>
/// <param name="FailureReason">Normalized machine-readable failure code when failed.</param>
public sealed record WrongSongResult(
    bool Succeeded,
    WorkspaceSongQueueItem? RemovedItem = null,
    long PointsRefunded = 0,
    string? FailureReason = null);

/// <summary>
/// Outcome of casting a viewer vote to skip the currently playing song.
/// </summary>
/// <param name="Succeeded">Whether the vote skip request was processed (or already recorded).</param>
/// <param name="CurrentVotes">Total unique skip votes recorded for the current playing item.</param>
/// <param name="Threshold">Configured workspace threshold required to skip.</param>
/// <param name="SkippedAndAdvanced">Whether reaching <paramref name="Threshold"/> triggered an automatic skip and advance.</param>
/// <param name="SkippedItem">The item that was skipped when <paramref name="SkippedAndAdvanced"/> is <see langword="true"/>.</param>
/// <param name="NextItem">The newly playing item after advancing, if any.</param>
/// <param name="AlreadyVoted">Whether this canonical viewer had already voted to skip the current item.</param>
/// <param name="FailureReason">Normalized machine-readable failure code when failed.</param>
public sealed record VoteSkipResult(
    bool Succeeded,
    int CurrentVotes = 0,
    int Threshold = 0,
    bool SkippedAndAdvanced = false,
    WorkspaceSongQueueItem? SkippedItem = null,
    WorkspaceSongQueueItem? NextItem = null,
    bool AlreadyVoted = false,
    string? FailureReason = null);

/// <summary>
/// Snapshot of the current playing song and upcoming queued songs for a workspace.
/// </summary>
/// <param name="CurrentSong">The currently playing song, or <see langword="null"/> when idle.</param>
/// <param name="QueuedSongs">Upcoming queued songs ordered by <c>PriorityTier DESC, Position ASC</c>.</param>
public sealed record SongQueueSnapshot(
    WorkspaceSongQueueItem? CurrentSong,
    IReadOnlyList<WorkspaceSongQueueItem> QueuedSongs);

/// <summary>
/// Event published on <see cref="IEventBus"/> whenever the workspace song queue, backup playlist, blocklist, or settings change.
/// </summary>
/// <param name="WorkspaceId">The owning workspace identifier.</param>
/// <param name="EventType">The change classification (for example, <c>Requested</c>, <c>Advanced</c>, <c>Skipped</c>, <c>VoteSkipped</c>, <c>WrongSongRemoved</c>, <c>Promoted</c>, <c>Removed</c>, <c>BackupPlaying</c>, <c>QueueEnded</c>, <c>BackupUpdated</c>, <c>BlocklistUpdated</c>, or <c>SettingsUpdated</c>).</param>
/// <param name="CurrentSong">The currently playing item after the change, if any.</param>
/// <param name="QueuedCount">The number of items currently in <see cref="SongQueueItemStatus.Queued"/> status.</param>
/// <param name="OccurredAtUtc">The UTC timestamp when the change occurred.</param>
public sealed record SongQueueUpdatedEvent(
    Guid WorkspaceId,
    string EventType,
    WorkspaceSongQueueItem? CurrentSong,
    int QueuedCount,
    DateTimeOffset OccurredAtUtc);
