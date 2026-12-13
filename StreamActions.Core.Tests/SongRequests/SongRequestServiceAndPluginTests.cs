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

using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Configuration;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Events;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Plugins;
using StreamActions.Core.SongRequests;
using System.Diagnostics.CodeAnalysis;
using Xunit;

namespace StreamActions.Core.Tests.SongRequests;

/// <summary>
/// Comprehensive unit tests for <see cref="YouTubeVideoIdParser"/>, <see cref="YouTubeVideoMetadataResolver"/>,
/// <see cref="SongRequestService"/>, <see cref="SongRequestsPlugin"/>, and song request chat commands.
/// </summary>
public sealed class SongRequestServiceAndPluginTests
{
    #region YouTubeVideoIdParser

    /// <summary>
    /// Verifies that <see cref="YouTubeVideoIdParser.TryParseVideoId"/> extracts validated 11-character IDs
    /// across standard YouTube URLs and raw IDs while rejecting unsafe or malformed inputs.
    /// </summary>
    [Theory]
    [Trait("Member", "YouTubeVideoIdParser")]
    [InlineData("dQw4w9WgXcQ", true, "dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ&t=42s", true, "dQw4w9WgXcQ")]
    [InlineData("https://youtu.be/9bZkp7q19f0?si=share123", true, "9bZkp7q19f0")]
    [InlineData("https://www.youtube.com/shorts/3JZ_D3ELwOQ", true, "3JZ_D3ELwOQ")]
    [InlineData("https://www.youtube.com/embed/kJQP7kiw5Fk", true, "kJQP7kiw5Fk")]
    [InlineData("https://music.youtube.com/watch?v=fJ9rUzIMcZQ&list=RD", true, "fJ9rUzIMcZQ")]
    [InlineData("https://evil.example/watch?v=dQw4w9WgXcQ", false, "")]
    [InlineData("javascript:alert(1)", false, "")]
    [InlineData("too_short", false, "")]
    [InlineData("dQw4w9WgXcQextra", false, "")]
    [InlineData("", false, "")]
    public void YouTubeVideoIdParserTryParseVideoIdValidatesUrlsAndRawIds(
        string input,
        bool expectedSuccess,
        string expectedId)
    {
        bool parsed = YouTubeVideoIdParser.TryParseVideoId(input, out string videoId);

        _ = parsed.Should().Be(expectedSuccess);
        _ = videoId.Should().Be(expectedId);
    }

    /// <summary>
    /// Verifies that <see cref="YouTubeVideoIdParser.TryParseIso8601DurationSeconds"/> converts YouTube ISO 8601 duration strings.
    /// </summary>
    [Theory]
    [Trait("Member", "YouTubeVideoIdParser")]
    [InlineData("PT4M13S", true, 253)]
    [InlineData("PT1H2M3S", true, 3723)]
    [InlineData("PT45S", true, 45)]
    [InlineData("PT2M", true, 120)]
    [InlineData("P1DT1H", true, 90000)]
    [InlineData("PT", false, 0)]
    [InlineData("invalid", false, 0)]
    public void YouTubeVideoIdParserTryParseIso8601DurationSecondsParsesDurations(
        string isoDuration,
        bool expectedSuccess,
        int expectedSeconds)
    {
        bool parsed = YouTubeVideoIdParser.TryParseIso8601DurationSeconds(isoDuration, out int seconds);

        _ = parsed.Should().Be(expectedSuccess);
        _ = seconds.Should().Be(expectedSeconds);
    }

    #endregion

    #region YouTubeVideoMetadataResolver

    /// <summary>
    /// Verifies that <see cref="YouTubeVideoMetadataResolver"/> parses YouTube Data API v3 <c>videos</c> and <c>search</c>
    /// JSON payloads via <see cref="ISafeExternalHttpClient"/> without making live network calls.
    /// </summary>
    [Fact]
    [Trait("Member", "YouTubeVideoMetadataResolver")]
    public async Task YouTubeVideoMetadataResolverWhenConfiguredParsesVideosAndSearchPayloadsOffline()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        List<string> requestedUrls = [];

        StubSafeExternalHttpClient mockHttp = new(req =>
        {
            requestedUrls.Add(req.Url);

            return req.Url.Contains("/search?", StringComparison.Ordinal)
                ? new SafeExternalHttpResponse(
                    200,
                    """{"items":[{"id":{"videoId":"9bZkp7q19f0"}}]}""",
                    new Dictionary<string, IReadOnlyList<string>>(),
                    new Uri(req.Url))
                : req.Url.Contains("id=dQw4w9WgXcQ", StringComparison.Ordinal)
                ? new SafeExternalHttpResponse(
                    200,
                    """
                    {
                      "items": [
                        {
                          "id": "dQw4w9WgXcQ",
                          "snippet": {
                            "title": "Never Gonna Give You Up",
                            "channelId": "UCuAXFkgsw1L7xaCfnd5JJOw",
                            "channelTitle": "Rick Astley",
                            "liveBroadcastContent": "none"
                          },
                          "contentDetails": {
                            "duration": "PT3M33S",
                            "contentRating": { "ytRating": "ytAgeRestricted" }
                          },
                          "statistics": {
                            "viewCount": "1500000000",
                            "likeCount": "18000000"
                          },
                          "status": {
                            "embeddable": true
                          }
                        }
                      ]
                    }
                    """,
                    new Dictionary<string, IReadOnlyList<string>>(),
                    new Uri(req.Url))
                : new SafeExternalHttpResponse(
                200,
                """
                {
                  "items": [
                    {
                      "id": "9bZkp7q19f0",
                      "snippet": {
                        "title": "Gangnam Style",
                        "channelId": "UCrDkAvwRgEiUTj0huF2u4tA",
                        "channelTitle": "officialpsy",
                        "liveBroadcastContent": "live"
                      },
                      "contentDetails": { "duration": "PT4M12S" },
                      "statistics": { "viewCount": "5000", "likeCount": "250" },
                      "status": { "embeddable": false }
                    }
                  ]
                }
                """,
                new Dictionary<string, IReadOnlyList<string>>(),
                new Uri(req.Url));
        });

        YouTubeVideoMetadataResolver resolver = new(
            mockHttp,
            Options.Create(new YouTubeDataApiOptions { ApiKey = "test-api-key" }));

        YouTubeMetadataResolutionResult direct = await resolver.ResolveAsync(
            workspaceId,
            "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
            ct);
        _ = direct.Status.Should().Be(YouTubeMetadataResolutionStatus.Resolved);
        _ = direct.Metadata!.VideoId.Should().Be("dQw4w9WgXcQ");
        _ = direct.Metadata.Title.Should().Be("Never Gonna Give You Up");
        _ = direct.Metadata.DurationSeconds.Should().Be(213);
        _ = direct.Metadata.ViewCount.Should().Be(1_500_000_000L);
        _ = direct.Metadata.LikeCount.Should().Be(18_000_000L);
        _ = direct.Metadata.IsEmbeddable.Should().BeTrue();
        _ = direct.Metadata.IsLiveStream.Should().BeFalse();
        _ = direct.Metadata.IsAgeRestricted.Should().BeTrue();

        YouTubeMetadataResolutionResult search = await resolver.ResolveAsync(workspaceId, "gangnam style", ct);
        _ = search.Status.Should().Be(YouTubeMetadataResolutionStatus.Resolved);
        _ = search.Metadata!.VideoId.Should().Be("9bZkp7q19f0");
        _ = search.Metadata.DurationSeconds.Should().Be(252);
        _ = search.Metadata.IsEmbeddable.Should().BeFalse();
        _ = search.Metadata.IsLiveStream.Should().BeTrue();
        _ = search.Metadata.IsAgeRestricted.Should().BeFalse();

        _ = requestedUrls.Should().HaveCount(3);
        _ = requestedUrls[0].Should().Contain("/videos?");
        _ = requestedUrls[1].Should().Contain("/search?");
        _ = requestedUrls[2].Should().Contain("/videos?");
    }

    #endregion

    #region RequestSongAsync

    /// <summary>
    /// Verifies that <see cref="SongRequestService.RequestSongAsync"/> enforces all YouTube guardrails,
    /// video/channel blocklists, queue size, and per-viewer canonical profile limits.
    /// </summary>
    [Fact]
    [Trait("Member", "RequestSongAsync")]
    public async Task RequestSongAsyncEnforcesGuardrailsBlocklistsAndCanonicalViewerLimits()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        Guid canonicalViewerId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero));
        InMemorySongRequestStore store = new(fakeTime);
        InMemoryViewerProfileStore profileStore = new();
        profileStore.LinkProfile(workspaceId, "twitch", "u1", canonicalViewerId);
        profileStore.LinkProfile(workspaceId, "youtube", "yt-u1", canonicalViewerId);

        Dictionary<string, YouTubeVideoMetadata> catalog = new(StringComparer.Ordinal)
        {
            ["goodVideo01"] = new("goodVideo01", "Good Song", "ch-good", "Good Channel", 180, 10_000, 500, true, false, false),
            ["longVideo02"] = new("longVideo02", "Too Long", "ch-good", "Good Channel", 600, 10_000, 500, true, false, false),
            ["lowView0003"] = new("lowView0003", "Low Views", "ch-good", "Good Channel", 180, 50, 10, true, false, false),
            ["lowRatio004"] = new("lowRatio004", "Low Ratio", "ch-good", "Good Channel", 180, 10_000, 5, true, false, false),
            ["noEmbed0005"] = new("noEmbed0005", "No Embed", "ch-good", "Good Channel", 180, 10_000, 500, false, false, false),
            ["liveStrm006"] = new("liveStrm006", "Live Stream", "ch-good", "Good Channel", 180, 10_000, 500, true, true, false),
            ["ageRestr007"] = new("ageRestr007", "Age Restricted", "ch-good", "Good Channel", 180, 10_000, 500, true, false, true),
            ["badChanV008"] = new("badChanV008", "Blocked Channel Video", "ch-blocked", "Bad Channel", 180, 10_000, 500, true, false, false),
            ["goodVideo09"] = new("goodVideo09", "Second Good Song", "ch-good", "Good Channel", 150, 10_000, 500, true, false, false),
        };

        SongRequestService service = new(
            store,
            new StubMetadataResolver(catalog),
            profileStore: profileStore,
            timeProvider: fakeTime);

        _ = await service.UpdateSettingsAsync(new WorkspaceSongRequestSettings
        {
            WorkspaceId = workspaceId,
            IsEnabled = true,
            MaxDurationSeconds = 300,
            MinViewCount = 1000,
            MinLikeToViewRatio = 0.01,
            RequireEmbeddable = true,
            BlockLiveStreams = true,
            BlockAgeRestricted = true,
            MaxQueueSize = 2,
            MaxRequestsPerViewer = 1,
        }, ct);

        _ = await service.BlockVideoAsync(workspaceId, "goodVideo09", "Blocked video", ct);
        _ = await service.BlockChannelAsync(workspaceId, "ch-blocked", "Blocked channel", ct);

        _ = (await service.RequestSongAsync(new(workspaceId, "longVideo02", "twitch", "u1", "Alice"), ct)).FailureReason.Should().Be("duration_exceeded");
        _ = (await service.RequestSongAsync(new(workspaceId, "lowView0003", "twitch", "u1", "Alice"), ct)).FailureReason.Should().Be("min_views_not_met");
        _ = (await service.RequestSongAsync(new(workspaceId, "lowRatio004", "twitch", "u1", "Alice"), ct)).FailureReason.Should().Be("min_like_ratio_not_met");
        _ = (await service.RequestSongAsync(new(workspaceId, "noEmbed0005", "twitch", "u1", "Alice"), ct)).FailureReason.Should().Be("not_embeddable");
        _ = (await service.RequestSongAsync(new(workspaceId, "liveStrm006", "twitch", "u1", "Alice"), ct)).FailureReason.Should().Be("live_stream_blocked");
        _ = (await service.RequestSongAsync(new(workspaceId, "ageRestr007", "twitch", "u1", "Alice"), ct)).FailureReason.Should().Be("age_restricted_blocked");
        _ = (await service.RequestSongAsync(new(workspaceId, "goodVideo09", "twitch", "u1", "Alice"), ct)).FailureReason.Should().Be("video_blocked");
        _ = (await service.RequestSongAsync(new(workspaceId, "badChanV008", "twitch", "u1", "Alice"), ct)).FailureReason.Should().Be("channel_blocked");

        // Disabled check.
        WorkspaceSongRequestSettings currentSettings = await service.GetSettingsAsync(workspaceId, ct);
        currentSettings.IsEnabled = false;
        _ = await service.UpdateSettingsAsync(currentSettings, ct);
        _ = (await service.RequestSongAsync(new(workspaceId, "goodVideo01", "twitch", "u1", "Alice"), ct)).FailureReason.Should().Be("song_requests_disabled");

        currentSettings.IsEnabled = true;
        _ = await service.UpdateSettingsAsync(currentSettings, ct);

        // First request succeeds.
        SongRequestResult ok1 = await service.RequestSongAsync(new(workspaceId, "goodVideo01", "twitch", "u1", "Alice"), ct);
        _ = ok1.Succeeded.Should().BeTrue();
        _ = ok1.Item!.RequesterViewerProfileId.Should().Be(canonicalViewerId);

        // Second request from linked YouTube identity hits canonical MaxRequestsPerViewer = 1.
        SongRequestResult viewerLimit = await service.RequestSongAsync(new(workspaceId, "goodVideo01", "youtube", "yt-u1", "AliceYT"), ct);
        _ = viewerLimit.Succeeded.Should().BeFalse();
        _ = viewerLimit.FailureReason.Should().Be("viewer_limit_reached");

        // Another viewer fills MaxQueueSize = 2.
        SongRequestResult ok2 = await service.RequestSongAsync(new(workspaceId, "goodVideo01", "twitch", "u2", "Bob"), ct);
        _ = ok2.Succeeded.Should().BeTrue();

        SongRequestResult queueFull = await service.RequestSongAsync(new(workspaceId, "goodVideo01", "twitch", "u3", "Charlie"), ct);
        _ = queueFull.Succeeded.Should().BeFalse();
        _ = queueFull.FailureReason.Should().Be("queue_full");
    }

    /// <summary>
    /// Verifies that VIP and Subscriber priority promotion orders playback as <c>PriorityTier DESC, Position ASC</c>.
    /// </summary>
    [Fact]
    [Trait("Member", "RequestSongAsync")]
    public async Task RequestSongAsyncVipAndSubscriberPriorityOrdersPlaybackCorrectly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero));
        InMemorySongRequestStore store = new(fakeTime);
        Dictionary<string, YouTubeVideoMetadata> catalog = new(StringComparer.Ordinal)
        {
            ["stdVideo001"] = new("stdVideo001", "Standard Song", "ch", "Ch", 120, 100, 10, true, false, false),
            ["subVideo002"] = new("subVideo002", "Sub Song", "ch", "Ch", 120, 100, 10, true, false, false),
            ["vipVideo003"] = new("vipVideo003", "VIP Song", "ch", "Ch", 120, 100, 10, true, false, false),
        };

        SongRequestService service = new(store, new StubMetadataResolver(catalog), timeProvider: fakeTime);

        _ = await service.RequestSongAsync(new(workspaceId, "stdVideo001", "twitch", "u1", "Std", Designations: PlatformUserDesignations.None), ct);
        _ = await service.RequestSongAsync(new(workspaceId, "subVideo002", "twitch", "u2", "Sub", Designations: PlatformUserDesignations.Subscriber), ct);
        _ = await service.RequestSongAsync(new(workspaceId, "vipVideo003", "twitch", "u3", "Vip", Designations: PlatformUserDesignations.Vip), ct);

        SongQueueSnapshot queue = await service.GetQueueAsync(workspaceId, ct);
        _ = queue.QueuedSongs.Select(static s => s.VideoId).Should().Equal("vipVideo003", "subVideo002", "stdVideo001");

        WorkspaceSongQueueItem? first = await service.AdvanceAsync(workspaceId, ct);
        _ = first!.VideoId.Should().Be("vipVideo003");
        WorkspaceSongQueueItem? second = await service.AdvanceAsync(workspaceId, ct);
        _ = second!.VideoId.Should().Be("subVideo002");
        WorkspaceSongQueueItem? third = await service.AdvanceAsync(workspaceId, ct);
        _ = third!.VideoId.Should().Be("stdVideo001");
    }

    #endregion

    #region RemoveLastViewerRequestAsync

    /// <summary>
    /// Verifies that <see cref="SongRequestService.RequestSongAsync"/> deducts points atomically and
    /// <see cref="SongRequestService.RemoveLastViewerRequestAsync"/> removes the canonical viewer's most recent queued song
    /// and refunds points once when <c>RefundOnWrongSong</c> is enabled.
    /// </summary>
    [Fact]
    [Trait("Member", "RemoveLastViewerRequestAsync")]
    public async Task RemoveLastViewerRequestAsyncSpendsAndRefundsPointsViaCanonicalProfile()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        Guid canonicalViewerId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero));
        InMemorySongRequestStore store = new(fakeTime);
        InMemoryViewerProfileStore profileStore = new();
        profileStore.LinkProfile(workspaceId, "twitch", "u1", canonicalViewerId, initialPoints: 120);
        profileStore.LinkProfile(workspaceId, "youtube", "yt-u1", canonicalViewerId, initialPoints: 120);

        Dictionary<string, YouTubeVideoMetadata> catalog = new(StringComparer.Ordinal)
        {
            ["songOne0001"] = new("songOne0001", "Song One", "ch", "Ch", 120, 100, 10, true, false, false),
            ["songTwo0002"] = new("songTwo0002", "Song Two", "ch", "Ch", 120, 100, 10, true, false, false),
        };

        SongRequestService service = new(store, new StubMetadataResolver(catalog), profileStore: profileStore, timeProvider: fakeTime);
        _ = await service.UpdateSettingsAsync(new WorkspaceSongRequestSettings
        {
            WorkspaceId = workspaceId,
            RequestCostPoints = 100,
            RefundOnWrongSong = true,
        }, ct);

        SongRequestResult r1 = await service.RequestSongAsync(new(workspaceId, "songOne0001", "twitch", "u1", "Alice"), ct);
        _ = r1.Succeeded.Should().BeTrue();
        _ = profileStore.GetPoints(canonicalViewerId).Should().Be(20);

        // Insufficient points for a second request.
        SongRequestResult r2 = await service.RequestSongAsync(new(workspaceId, "songTwo0002", "twitch", "u1", "Alice"), ct);
        _ = r2.Succeeded.Should().BeFalse();
        _ = r2.FailureReason.Should().Be("insufficient_points");

        // !wrongsong invoked from linked YouTube account removes Twitch request and refunds 100 points.
        WrongSongResult wrong = await service.RemoveLastViewerRequestAsync(workspaceId, "youtube", "yt-u1", cancellationToken: ct);
        _ = wrong.Succeeded.Should().BeTrue();
        _ = wrong.RemovedItem!.VideoId.Should().Be("songOne0001");
        _ = wrong.PointsRefunded.Should().Be(100);
        _ = profileStore.GetPoints(canonicalViewerId).Should().Be(120);
        _ = (await service.GetQueueAsync(workspaceId, ct)).QueuedSongs.Should().BeEmpty();
    }

    #endregion

    #region VoteSkipAsync

    /// <summary>
    /// Verifies that <see cref="SongRequestService.VoteSkipAsync"/> deduplicates votes per playing song ID
    /// by canonical <c>ViewerProfileId</c> and skips/advances automatically at <c>VoteSkipThreshold</c>.
    /// </summary>
    [Fact]
    [Trait("Member", "VoteSkipAsync")]
    public async Task VoteSkipAsyncDeduplicatesByCanonicalViewerAndAdvancesAtThreshold()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        Guid viewerA = Guid.CreateVersion7();
        Guid viewerB = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero));
        InMemorySongRequestStore store = new(fakeTime);
        InMemoryViewerProfileStore profileStore = new();
        profileStore.LinkProfile(workspaceId, "twitch", "a-tw", viewerA);
        profileStore.LinkProfile(workspaceId, "youtube", "a-yt", viewerA);
        profileStore.LinkProfile(workspaceId, "twitch", "b-tw", viewerB);

        Dictionary<string, YouTubeVideoMetadata> catalog = new(StringComparer.Ordinal)
        {
            ["playing0001"] = new("playing0001", "Song Playing", "ch", "Ch", 120, 100, 10, true, false, false),
            ["nextUp00002"] = new("nextUp00002", "Next Song", "ch", "Ch", 120, 100, 10, true, false, false),
        };

        SongRequestService service = new(store, new StubMetadataResolver(catalog), profileStore: profileStore, timeProvider: fakeTime);
        _ = await service.UpdateSettingsAsync(new WorkspaceSongRequestSettings
        {
            WorkspaceId = workspaceId,
            VoteSkipThreshold = 2,
        }, ct);

        _ = await service.RequestSongAsync(new(workspaceId, "playing0001", "twitch", "u1", "U1"), ct);
        _ = await service.RequestSongAsync(new(workspaceId, "nextUp00002", "twitch", "u2", "U2"), ct);
        _ = await service.AdvanceAsync(workspaceId, ct);

        VoteSkipResult v1 = await service.VoteSkipAsync(workspaceId, "twitch", "a-tw", cancellationToken: ct);
        _ = v1.Succeeded.Should().BeTrue();
        _ = v1.CurrentVotes.Should().Be(1);
        _ = v1.Threshold.Should().Be(2);
        _ = v1.SkippedAndAdvanced.Should().BeFalse();

        // Same canonical viewer from YouTube is deduplicated.
        VoteSkipResult v1Dup = await service.VoteSkipAsync(workspaceId, "youtube", "a-yt", cancellationToken: ct);
        _ = v1Dup.AlreadyVoted.Should().BeTrue();
        _ = v1Dup.CurrentVotes.Should().Be(1);
        _ = v1Dup.SkippedAndAdvanced.Should().BeFalse();

        // Second distinct canonical viewer reaches threshold -> skips & advances.
        VoteSkipResult v2 = await service.VoteSkipAsync(workspaceId, "twitch", "b-tw", cancellationToken: ct);
        _ = v2.Succeeded.Should().BeTrue();
        _ = v2.CurrentVotes.Should().Be(2);
        _ = v2.SkippedAndAdvanced.Should().BeTrue();
        _ = v2.SkippedItem!.VideoId.Should().Be("playing0001");
        _ = v2.NextItem!.VideoId.Should().Be("nextUp00002");

        WorkspaceSongQueueItem? current = await service.GetCurrentSongAsync(workspaceId, ct);
        _ = current!.VideoId.Should().Be("nextUp00002");
    }

    #endregion

    #region AdvanceAsync

    /// <summary>
    /// Verifies that <see cref="SongRequestService.AdvanceAsync"/> falls back to the workspace backup playlist
    /// sequentially with wrap-around and with shuffle when enabled, and publishes <see cref="SongQueueUpdatedEvent"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "AdvanceAsync")]
    public async Task AdvanceAsyncWhenQueueEmptyPlaysBackupPlaylistAndPublishesEvents()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero));
        InMemorySongRequestStore store = new(fakeTime);
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);

        List<SongQueueUpdatedEvent> events = [];
        TaskCompletionSource eventsTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable sub = eventBus.Subscribe<SongQueueUpdatedEvent>((evt, cancellationToken) =>
        {
            events.Add(evt);
            if (events.Count >= 5)
            {
                _ = eventsTcs.TrySetResult();
            }

            return ValueTask.CompletedTask;
        });

        Dictionary<string, YouTubeVideoMetadata> catalog = new(StringComparer.Ordinal)
        {
            ["backup00001"] = new("backup00001", "Backup 1", "ch", "Ch", 100, 100, 10, true, false, false),
            ["backup00002"] = new("backup00002", "Backup 2", "ch", "Ch", 110, 100, 10, true, false, false),
        };

        SongRequestService service = new(store, new StubMetadataResolver(catalog), eventBus: eventBus, timeProvider: fakeTime);
        _ = await service.AddBackupItemAsync(workspaceId, "backup00001", ct);
        _ = await service.AddBackupItemAsync(workspaceId, "backup00002", ct);

        WorkspaceSongQueueItem? b1 = await service.AdvanceAsync(workspaceId, ct);
        WorkspaceSongQueueItem? b2 = await service.AdvanceAsync(workspaceId, ct);
        WorkspaceSongQueueItem? b3 = await service.AdvanceAsync(workspaceId, ct);

        _ = b1!.VideoId.Should().Be("backup00001");
        _ = b1.IsBackupPlaylistItem.Should().BeTrue();
        _ = b2!.VideoId.Should().Be("backup00002");
        _ = b3!.VideoId.Should().Be("backup00001");

        await eventsTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        _ = events.Should().Contain(static e => e.EventType == "BackupPlaying");

        // Shuffle mode selects valid backup items without repeating consecutively when > 1 track exists.
        WorkspaceSongRequestSettings settings = await service.GetSettingsAsync(workspaceId, ct);
        settings.BackupPlaylistShuffle = true;
        _ = await service.UpdateSettingsAsync(settings, ct);

        WorkspaceSongQueueItem? s1 = await service.AdvanceAsync(workspaceId, ct);
        WorkspaceSongQueueItem? s2 = await service.AdvanceAsync(workspaceId, ct);
        _ = s1!.VideoId.Should().BeOneOf("backup00001", "backup00002");
        _ = s2!.VideoId.Should().NotBe(s1.VideoId);
    }

    #endregion

    #region GetRecentHistoryAsync

    /// <summary>
    /// Verifies that <see cref="SongRequestService.GetRecentHistoryAsync"/> returns played and skipped items
    /// ordered most recent first, excludes queued/playing/removed items, and clamps the requested limit.
    /// </summary>
    [Fact]
    [Trait("Member", "GetRecentHistoryAsync")]
    public async Task GetRecentHistoryAsyncReturnsPlayedAndSkippedItemsNewestFirstAndClampsLimit()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero));
        InMemorySongRequestStore store = new(fakeTime);

        Dictionary<string, YouTubeVideoMetadata> catalog = new(StringComparer.Ordinal)
        {
            ["histSong001"] = new("histSong001", "First Song", "ch", "Ch", 120, 100, 10, true, false, false),
            ["histSong002"] = new("histSong002", "Second Song", "ch", "Ch", 120, 100, 10, true, false, false),
            ["histSong003"] = new("histSong003", "Removed Song", "ch", "Ch", 120, 100, 10, true, false, false),
            ["histSong004"] = new("histSong004", "Current Song", "ch", "Ch", 120, 100, 10, true, false, false),
        };

        SongRequestService service = new(store, new StubMetadataResolver(catalog), timeProvider: fakeTime);
        _ = await service.RequestSongAsync(new SongRequestSubmission(workspaceId, "histSong001", "twitch", "u1", "Viewer1"), ct);
        _ = await service.RequestSongAsync(new SongRequestSubmission(workspaceId, "histSong002", "twitch", "u2", "Viewer2"), ct);
        _ = await service.RequestSongAsync(new SongRequestSubmission(workspaceId, "histSong003", "twitch", "u3", "Viewer3"), ct);
        _ = await service.RemoveLastViewerRequestAsync(workspaceId, "twitch", "u3", cancellationToken: ct);
        _ = await service.RequestSongAsync(new SongRequestSubmission(workspaceId, "histSong004", "twitch", "u4", "Viewer4"), ct);

        fakeTime.Advance(TimeSpan.FromMinutes(1));
        _ = await service.AdvanceAsync(workspaceId, ct); // Starts histSong001.

        fakeTime.Advance(TimeSpan.FromMinutes(2));
        _ = await service.AdvanceAsync(workspaceId, ct); // Marks histSong001 Played, starts histSong002.

        fakeTime.Advance(TimeSpan.FromMinutes(3));
        _ = await service.SkipCurrentAsync(workspaceId, ct); // Marks histSong002 Skipped, starts histSong004.

        IReadOnlyList<WorkspaceSongQueueItem> history = await service.GetRecentHistoryAsync(workspaceId, 25, ct);
        _ = history.Select(static x => (x.VideoId, x.Status)).Should().Equal(
            ("histSong002", SongQueueItemStatus.Skipped),
            ("histSong001", SongQueueItemStatus.Played));

        IReadOnlyList<WorkspaceSongQueueItem> clampedMin = await service.GetRecentHistoryAsync(workspaceId, 0, ct);
        _ = clampedMin.Select(static x => x.VideoId).Should().Equal("histSong002");
    }

    #endregion

    #region SongRequestsPlugin

    /// <summary>
    /// Verifies that <see cref="SongRequestsPlugin"/> registers <c>ui.songs.view</c>, <c>ui.songs.manage</c>,
    /// and all five chat commands (<c>!sr</c>/<c>!songrequest</c>, <c>!wrongsong</c>, <c>!voteskip</c>, <c>!currentsong</c>, <c>!songlist</c>),
    /// and that executing each command produces expected replies.
    /// </summary>
    [Fact]
    [Trait("Member", "SongRequestsPlugin")]
    public async Task SongRequestsPluginRegistersCommandsPermissionsAndExecutesChatCommands()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero));
        InMemorySongRequestStore store = new(fakeTime);

        Dictionary<string, YouTubeVideoMetadata> catalog = new(StringComparer.Ordinal)
        {
            ["dQw4w9WgXcQ"] = new("dQw4w9WgXcQ", "Never Gonna Give You Up", "ch", "Rick Astley", 213, 1000, 100, true, false, false),
            ["9bZkp7q19f0"] = new("9bZkp7q19f0", "Gangnam Style", "ch", "officialpsy", 252, 1000, 100, true, false, false),
        };

        ServiceCollection services = new();
        _ = services.AddLogging();
        _ = services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        _ = services.AddStreamActionsCore(new ConfigurationBuilder().Build());
        _ = services.AddSingleton<ISongRequestStore>(store);
        _ = services.AddSingleton<IYouTubeVideoMetadataResolver>(new StubMetadataResolver(catalog));
        _ = services.AddSingleton<TimeProvider>(fakeTime);

        using ServiceProvider provider = services.BuildServiceProvider();
        IPluginManager pluginManager = provider.GetRequiredService<IPluginManager>();
        await pluginManager.InitializeAllAsync(ct);

        IPermissionRegistry permissionRegistry = provider.GetRequiredService<IPermissionRegistry>();
        _ = permissionRegistry.GetByKey(SongRequestsPlugin.UiSongsViewPermissionKey).Should().NotBeNull();
        _ = permissionRegistry.GetByKey(SongRequestsPlugin.UiSongsManagePermissionKey).Should().NotBeNull();

        IBuiltInCommandRegistry commandRegistry = provider.GetRequiredService<IBuiltInCommandRegistry>();
        _ = (await commandRegistry.ResolveByTopLevelTriggerAsync(workspaceId, "sr", ct)).Should().NotBeNull();
        _ = (await commandRegistry.ResolveByTopLevelTriggerAsync(workspaceId, "songrequest", ct)).Should().NotBeNull();
        _ = (await commandRegistry.ResolveByTopLevelTriggerAsync(workspaceId, "wrongsong", ct)).Should().NotBeNull();
        _ = (await commandRegistry.ResolveByTopLevelTriggerAsync(workspaceId, "voteskip", ct)).Should().NotBeNull();
        _ = (await commandRegistry.ResolveByTopLevelTriggerAsync(workspaceId, "currentsong", ct)).Should().NotBeNull();
        _ = (await commandRegistry.ResolveByTopLevelTriggerAsync(workspaceId, "songlist", ct)).Should().NotBeNull();

        SrCommandHandler sr = provider.GetRequiredService<SrCommandHandler>();
        WrongSongCommandHandler wrongSong = provider.GetRequiredService<WrongSongCommandHandler>();
        VoteSkipCommandHandler voteSkip = provider.GetRequiredService<VoteSkipCommandHandler>();
        CurrentSongCommandHandler currentSong = provider.GetRequiredService<CurrentSongCommandHandler>();
        SongListCommandHandler songList = provider.GetRequiredService<SongListCommandHandler>();

        BuiltInCommandContext srCtx1 = CreateCommandContext(provider, workspaceId, "bot.sr", "sr", "https://youtu.be/dQw4w9WgXcQ", "u1", "Alice");
        await sr.ExecuteAsync(srCtx1, ct);
        _ = srCtx1.SentResponses.Should().ContainSingle(static m => m.Contains("Never Gonna Give You Up", StringComparison.Ordinal));

        BuiltInCommandContext listCtx = CreateCommandContext(provider, workspaceId, "bot.songlist", "songlist", string.Empty, "u1", "Alice");
        await songList.ExecuteAsync(listCtx, ct);
        _ = listCtx.SentResponses.Should().ContainSingle(static m => m.Contains("Never Gonna Give You Up", StringComparison.Ordinal));

        BuiltInCommandContext wrongCtx = CreateCommandContext(provider, workspaceId, "bot.wrongsong", "wrongsong", string.Empty, "u1", "Alice");
        await wrongSong.ExecuteAsync(wrongCtx, ct);
        _ = wrongCtx.SentResponses.Should().ContainSingle(static m => m.Contains("removed 'Never Gonna Give You Up'", StringComparison.Ordinal));

        BuiltInCommandContext srCtx2 = CreateCommandContext(provider, workspaceId, "bot.sr", "songrequest", "9bZkp7q19f0", "u2", "Bob");
        await sr.ExecuteAsync(srCtx2, ct);
        ISongRequestService songService = provider.GetRequiredService<ISongRequestService>();
        _ = await songService.AdvanceAsync(workspaceId, ct);

        BuiltInCommandContext currentCtx = CreateCommandContext(provider, workspaceId, "bot.currentsong", "currentsong", string.Empty, "u2", "Bob");
        await currentSong.ExecuteAsync(currentCtx, ct);
        _ = currentCtx.SentResponses.Should().ContainSingle(static m => m.Contains("Gangnam Style", StringComparison.Ordinal));

        _ = await songService.UpdateSettingsAsync(new WorkspaceSongRequestSettings { WorkspaceId = workspaceId, VoteSkipThreshold = 1 }, ct);
        BuiltInCommandContext skipCtx = CreateCommandContext(provider, workspaceId, "bot.voteskip", "voteskip", string.Empty, "u1", "Alice");
        await voteSkip.ExecuteAsync(skipCtx, ct);
        _ = skipCtx.SentResponses.Should().ContainSingle(static m => m.Contains("vote skip passed", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Verifies that <see cref="CorePluginStartup"/> registers <see cref="SongRequestsPlugin"/> and all five command handlers.
    /// </summary>
    [Fact]
    [Trait("Member", "CorePluginStartup")]
    public void CorePluginStartupRegistersSongRequestsPluginAndHandlers()
    {
        ServiceCollection services = new();
        IConfiguration configuration = new ConfigurationBuilder().Build();
        _ = services.AddLogging();
        _ = services.AddStreamActionsCore(configuration);

        new CorePluginStartup().ConfigureServices(
            services,
            new PluginHostEnvironment("StreamActions.Core", new DefaultNodeTopology(new NodeBootstrapOptions())));

        using ServiceProvider provider = services.BuildServiceProvider();
        IReadOnlyList<IPlugin> plugins = [.. provider.GetServices<IPlugin>()];
        _ = plugins.Where(static p => p is SongRequestsPlugin && p.Id == "core.song_requests").Should().ContainSingle();
    }

    #endregion

    /// <summary>
    /// Creates a <see cref="BuiltInCommandContext"/> for testing song request command handlers.
    /// </summary>
    private static BuiltInCommandContext CreateCommandContext(
        IServiceProvider services,
        Guid workspaceId,
        string commandId,
        string trigger,
        string rawArgs,
        string userId,
        string displayName)
    {
        StubCommandInvocation invocation = new(
            workspaceId,
            "twitch",
            trigger,
            rawArgs,
            userId,
            displayName);

        return new BuiltInCommandContext(
            invocation,
            commandId,
            trigger,
            isSubCommandInvocation: false,
            invocation.Arguments,
            rawArgs,
            services: services);
    }

    /// <summary>
    /// Stub <see cref="ICommandInvocation"/> for testing command handlers offline.
    /// </summary>
    private sealed class StubCommandInvocation(
        Guid workspaceId,
        string platformId,
        string trigger,
        string rawArgs,
        string userId,
        string displayName) : ICommandInvocation
    {
        /// <inheritdoc/>
        public string Prefix => "!";

        /// <inheritdoc/>
        public string Trigger { get; } = trigger;

        /// <inheritdoc/>
        public IReadOnlyList<string> Arguments { get; } = string.IsNullOrWhiteSpace(rawArgs)
            ? []
            : rawArgs.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        /// <inheritdoc/>
        public string RawArguments { get; } = rawArgs;

        /// <inheritdoc/>
        public Guid WorkspaceId { get; } = workspaceId;

        /// <inheritdoc/>
        public string PlatformId { get; } = platformId;

        /// <inheritdoc/>
        public string MessageId { get; } = "msg-" + Guid.NewGuid().ToString("N");

        /// <inheritdoc/>
        public IChatUser Sender { get; } = new StubChatUser(platformId, userId, displayName);

        /// <inheritdoc/>
        public string RawText { get; } = string.IsNullOrWhiteSpace(rawArgs) ? $"!{trigger}" : $"!{trigger} {rawArgs}";

        /// <inheritdoc/>
        public DateTimeOffset ReceivedAtUtc { get; } = DateTimeOffset.UtcNow;
    }

    /// <summary>
    /// Stub <see cref="IChatUser"/> for testing command handlers offline.
    /// </summary>
    private sealed class StubChatUser(string platformId, string userId, string displayName) : IChatUser
    {
        /// <inheritdoc/>
        public string PlatformId { get; } = platformId;

        /// <inheritdoc/>
        public string PlatformUserId { get; } = userId;

        /// <inheritdoc/>
        [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform login usernames are lowercase invariant.")]
        public string Username { get; } = displayName.ToLowerInvariant();

        /// <inheritdoc/>
        public string DisplayName { get; } = displayName;

        /// <inheritdoc/>
        public PlatformUserDesignations Designations => PlatformUserDesignations.None;
    }

    /// <summary>
    /// Stub <see cref="ISafeExternalHttpClient"/> returning deterministic offline payloads.
    /// </summary>
    private sealed class StubSafeExternalHttpClient(Func<SafeExternalHttpRequest, SafeExternalHttpResponse> handler) : ISafeExternalHttpClient
    {
        /// <inheritdoc/>
        public ValueTask<SafeExternalHttpResponse> SendAsync(SafeExternalHttpRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(handler(request));
    }

    /// <summary>
    /// Stub <see cref="IYouTubeVideoMetadataResolver"/> backed by an in-memory catalog.
    /// </summary>
    private sealed class StubMetadataResolver(IReadOnlyDictionary<string, YouTubeVideoMetadata> catalog) : IYouTubeVideoMetadataResolver
    {
        /// <inheritdoc/>
        public ValueTask<YouTubeMetadataResolutionResult> ResolveAsync(Guid workspaceId, string inputOrQuery, CancellationToken cancellationToken = default) =>
            YouTubeVideoIdParser.TryParseVideoId(inputOrQuery, out string videoId)
                && catalog.TryGetValue(videoId, out YouTubeVideoMetadata? meta)
                ? ValueTask.FromResult(new YouTubeMetadataResolutionResult(YouTubeMetadataResolutionStatus.Resolved, meta))
                : ValueTask.FromResult(new YouTubeMetadataResolutionResult(YouTubeMetadataResolutionStatus.NotFound, FailureReason: "video_not_found"));
    }

    /// <summary>
    /// In-memory <see cref="ISongRequestStore"/> for unit tests.
    /// </summary>
    private sealed class InMemorySongRequestStore(TimeProvider timeProvider) : ISongRequestStore
    {
        /// <summary>
        /// Persisted per-workspace settings.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceSongRequestSettings> _settings = [];

        /// <summary>
        /// Persisted song queue items.
        /// </summary>
        private readonly List<WorkspaceSongQueueItem> _queue = [];

        /// <summary>
        /// Persisted backup playlist items.
        /// </summary>
        private readonly List<WorkspaceSongBackupItem> _backup = [];

        /// <summary>
        /// Persisted blocklist entries.
        /// </summary>
        private readonly List<WorkspaceSongBlocklistEntry> _blocklist = [];

        /// <summary>
        /// Monotonically increasing queue position counter.
        /// </summary>
        private int _nextPos;

        /// <inheritdoc/>
        public ValueTask<WorkspaceSongRequestSettings?> GetSettingsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._settings.TryGetValue(workspaceId, out WorkspaceSongRequestSettings? s) ? s : null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceSongRequestSettings> GetSettingsOrDefaultAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._settings.TryGetValue(workspaceId, out WorkspaceSongRequestSettings? s)
                ? s
                : new WorkspaceSongRequestSettings { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, UpdatedAtUtc = timeProvider.GetUtcNow() });

        /// <inheritdoc/>
        public ValueTask<WorkspaceSongRequestSettings> UpsertSettingsAsync(WorkspaceSongRequestSettings settings, CancellationToken cancellationToken = default)
        {
            this._settings[settings.WorkspaceId] = settings;
            return ValueTask.FromResult(settings);
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceSongQueueItem?> GetQueueItemByIdAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._queue.FirstOrDefault(x => x.WorkspaceId == workspaceId && x.Id == itemId));

        /// <inheritdoc/>
        public ValueTask<WorkspaceSongQueueItem?> GetCurrentPlayingAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._queue.FirstOrDefault(x => x.WorkspaceId == workspaceId && x.Status == SongQueueItemStatus.Playing));

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceSongQueueItem>> ListQueuedItemsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceSongQueueItem>>([.. this._queue.Where(x => x.WorkspaceId == workspaceId && x.Status == SongQueueItemStatus.Queued).OrderByDescending(static x => x.PriorityTier).ThenBy(static x => x.Position)]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceSongQueueItem>> GetRecentHistoryAsync(Guid workspaceId, int limit = 25, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceSongQueueItem>>([.. this._queue
                .Where(x => x.WorkspaceId == workspaceId && (x.Status == SongQueueItemStatus.Played || x.Status == SongQueueItemStatus.Skipped))
                .OrderByDescending(static x => x.CompletedAtUtc ?? x.StartedAtUtc ?? x.RequestedAtUtc)
                .ThenByDescending(static x => x.Position)
                .Take(Math.Clamp(limit, 1, 100))]);

        /// <inheritdoc/>
        public ValueTask<int> CountQueuedAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._queue.Count(x => x.WorkspaceId == workspaceId && x.Status == SongQueueItemStatus.Queued));

        /// <inheritdoc/>
        public ValueTask<int> CountQueuedByViewerAsync(Guid workspaceId, Guid? viewerProfileId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._queue.Count(x => x.WorkspaceId == workspaceId && x.Status == SongQueueItemStatus.Queued
                && ((viewerProfileId.HasValue && x.RequesterViewerProfileId == viewerProfileId.Value)
                    || (string.Equals(x.RequesterPlatformId, platformId, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(x.RequesterPlatformUserId, platformUserId, StringComparison.OrdinalIgnoreCase)))));

        /// <inheritdoc/>
        public ValueTask<WorkspaceSongQueueItem?> GetLastQueuedByViewerAsync(Guid workspaceId, Guid? viewerProfileId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._queue
                .Where(x => x.WorkspaceId == workspaceId && x.Status == SongQueueItemStatus.Queued
                    && ((viewerProfileId.HasValue && x.RequesterViewerProfileId == viewerProfileId.Value)
                        || (string.Equals(x.RequesterPlatformId, platformId, StringComparison.OrdinalIgnoreCase)
                            && string.Equals(x.RequesterPlatformUserId, platformUserId, StringComparison.OrdinalIgnoreCase))))
                .OrderByDescending(static x => x.Position)
                .FirstOrDefault());

        /// <inheritdoc/>
        public ValueTask<int> GetNextQueuePositionAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(++this._nextPos);

        /// <inheritdoc/>
        public ValueTask<WorkspaceSongQueueItem> AddQueueItemAsync(WorkspaceSongQueueItem item, CancellationToken cancellationToken = default)
        {
            this._queue.Add(item);
            return ValueTask.FromResult(item);
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceSongQueueItem> UpdateQueueItemAsync(WorkspaceSongQueueItem item, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(item);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceSongBackupItem>> ListBackupItemsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceSongBackupItem>>([.. this._backup.Where(x => x.WorkspaceId == workspaceId).OrderBy(static x => x.SortOrder)]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceSongBackupItem> UpsertBackupItemAsync(WorkspaceSongBackupItem item, CancellationToken cancellationToken = default)
        {
            _ = this._backup.RemoveAll(x => x.WorkspaceId == item.WorkspaceId && x.VideoId == item.VideoId);
            this._backup.Add(item);
            return ValueTask.FromResult(item);
        }

        /// <inheritdoc/>
        public ValueTask<bool> RemoveBackupItemAsync(Guid workspaceId, Guid backupItemId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._backup.RemoveAll(x => x.WorkspaceId == workspaceId && x.Id == backupItemId) > 0);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceSongBlocklistEntry>> ListBlocklistAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceSongBlocklistEntry>>([.. this._blocklist.Where(x => x.WorkspaceId == workspaceId)]);

        /// <inheritdoc/>
        public ValueTask<SongBlocklistEntryType?> GetMatchingBlockTypeAsync(Guid workspaceId, string videoId, string? channelId, CancellationToken cancellationToken = default) =>
            this._blocklist.Any(x => x.WorkspaceId == workspaceId && x.EntryType == SongBlocklistEntryType.VideoId && x.TargetId == videoId)
                ? ValueTask.FromResult<SongBlocklistEntryType?>(SongBlocklistEntryType.VideoId)
                : !string.IsNullOrWhiteSpace(channelId)
                && this._blocklist.Any(x => x.WorkspaceId == workspaceId && x.EntryType == SongBlocklistEntryType.ChannelId && x.TargetId == channelId)
                ? ValueTask.FromResult<SongBlocklistEntryType?>(SongBlocklistEntryType.ChannelId)
                : ValueTask.FromResult<SongBlocklistEntryType?>(null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceSongBlocklistEntry> UpsertBlocklistEntryAsync(WorkspaceSongBlocklistEntry entry, CancellationToken cancellationToken = default)
        {
            _ = this._blocklist.RemoveAll(x => x.WorkspaceId == entry.WorkspaceId && x.EntryType == entry.EntryType && x.TargetId == entry.TargetId);
            this._blocklist.Add(entry);
            return ValueTask.FromResult(entry);
        }

        /// <inheritdoc/>
        public ValueTask<bool> RemoveBlocklistEntryAsync(Guid workspaceId, Guid entryId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._blocklist.RemoveAll(x => x.WorkspaceId == workspaceId && x.Id == entryId) > 0);
    }

    /// <summary>
    /// In-memory <see cref="IViewerProfileStore"/> for unit tests.
    /// </summary>
    private sealed class InMemoryViewerProfileStore : IViewerProfileStore
    {
        /// <summary>
        /// Platform-to-canonical-profile mappings.
        /// </summary>
        private readonly Dictionary<(Guid WorkspaceId, string Platform, string UserId), Guid> _links = [];

        /// <summary>
        /// Canonical viewer point balances.
        /// </summary>
        private readonly Dictionary<Guid, long> _points = [];

        /// <summary>
        /// Links a platform identity to a canonical viewer profile with optional starting points.
        /// </summary>
        public void LinkProfile(Guid workspaceId, string platformId, string platformUserId, Guid profileId, long initialPoints = 0)
        {
            this._links[(workspaceId, platformId, platformUserId)] = profileId;
            this._points[profileId] = initialPoints;
        }

        /// <summary>
        /// Returns the current balance for <paramref name="profileId"/>.
        /// </summary>
        public long GetPoints(Guid profileId) => this._points.GetValueOrDefault(profileId, 0);

        /// <inheritdoc/>
        public ValueTask<Guid?> ResolveProfileIdAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._links.TryGetValue((workspaceId, platformId, platformUserId), out Guid id) ? (Guid?)id : null);

        /// <inheritdoc/>
        public ValueTask<bool> TrySpendPointsAsync(Guid workspaceId, string platformId, string platformUserId, long cost, CancellationToken cancellationToken = default)
        {
            if (!this._links.TryGetValue((workspaceId, platformId, platformUserId), out Guid id))
            {
                return ValueTask.FromResult(false);
            }

            long bal = this._points.GetValueOrDefault(id, 0);
            if (bal < cost)
            {
                return ValueTask.FromResult(false);
            }

            this._points[id] = bal - cost;
            return ValueTask.FromResult(true);
        }

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> AdjustPointsAsync(Guid workspaceId, string platformId, string platformUserId, long delta, CancellationToken cancellationToken = default)
        {
            Guid id = this._links[(workspaceId, platformId, platformUserId)];
            long next = this._points.GetValueOrDefault(id, 0) + delta;
            this._points[id] = next;
            return ValueTask.FromResult(new ViewerLoyaltyProfile(id, workspaceId, platformId, platformUserId, platformUserId, platformUserId, next, 0, 0, DateTimeOffset.UtcNow));
        }

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileByLoginAsync(Guid workspaceId, string platformId, string login, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> GetOrCreateProfileAsync(Guid workspaceId, string platformId, string platformUserId, string login, string displayName, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<ViewerLoyaltyProfile>> GetTopByPointsAsync(Guid workspaceId, int count = 10, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask AddWatchTimeAndXpAsync(Guid workspaceId, string platformId, string platformUserId, long watchTimeSecondsDelta, long chatXpDelta, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask FlushIdentityUpdatesAsync(IReadOnlyList<ViewerIdentityFlushItem> items, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask FlushTelemetryDeltasAsync(IReadOnlyList<ViewerTelemetryFlushItem> items, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<FollowRecordResult> RecordFollowAsync(Guid workspaceId, string platformId, string platformUserId, string? login, string? displayName, DateTimeOffset followedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<bool> HasEverFollowedAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> SetPointsAsync(Guid workspaceId, string platformId, string platformUserId, long points, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PointTransferResult> TryTransferPointsAsync(Guid workspaceId, string platformId, string fromPlatformUserId, string toPlatformUserId, long amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PointTransferResult> TryTransferPointsAsync(Guid workspaceId, string fromPlatformId, string fromPlatformUserId, string toPlatformId, string toPlatformUserId, long amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerIdentity>> GetIdentitiesAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerProfile?> GetCanonicalProfileAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerIdentityLinkResult> ConnectIdentityAsync(Guid workspaceId, Guid targetProfileId, string platformId, string platformUserId, string? login, string? displayName, DateTimeOffset linkedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerIdentityUnlinkResult> DisconnectIdentityAsync(Guid workspaceId, Guid viewerProfileId, string platformId, string platformUserId, DateTimeOffset unlinkedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<InactivityDecayResult> ApplyInactivityDecayAsync(Guid workspaceId, DateTimeOffset inactiveBeforeUtc, LoyaltyDecayMode mode, decimal decayValue, long floorPoints, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerProfileMergeResult> MergeProfilesAsync(Guid workspaceId, string sourcePlatformId, string sourcePlatformUserId, string targetPlatformId, string targetPlatformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerDataErasureResult> DeleteViewerDataAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
