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

using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Commands;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Permissions;
using StreamActions.Core.SongRequests;
using StreamActions.Core.Tests.Commands;
using StreamActions.Core.Workspaces;
using System.Diagnostics.CodeAnalysis;
using Xunit;

namespace StreamActions.Core.Tests.SongRequests;

/// <summary>
/// Additional unit tests covering default interface members, command helpers, handlers, plugin lifecycle,
/// YouTube URL/duration parsing, metadata resolver error paths, and queue management in <c>StreamActions.Core.SongRequests</c>.
/// </summary>
[SuppressMessage("Naming", "CA1707:Identifiers should not contain underscores", Justification = "xUnit test method naming convention.")]
public sealed class SongRequestsCoverageTests
{
    #region DefaultInterfaceImplementations

    /// <summary>
    /// Verifies default interface implementations of <see cref="ISongRequestService.GetRecentHistoryAsync"/>
    /// and <see cref="ISongRequestStore.GetRecentHistoryAsync"/> return empty lists.
    /// </summary>
    [Fact]
    [Trait("Member", "GetRecentHistoryAsync")]
    public async Task DefaultInterfaceImplementations_GetRecentHistoryAsync_ReturnEmptyCollections()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ISongRequestService defaultService = new MinimalSongRequestService();
        ISongRequestStore defaultStore = new MinimalSongRequestStore();

        _ = (await defaultService.GetRecentHistoryAsync(Guid.CreateVersion7(), 10, ct)).Should().BeEmpty();
        _ = (await defaultStore.GetRecentHistoryAsync(Guid.CreateVersion7(), 10, ct)).Should().BeEmpty();
    }

    #endregion

    #region SongRequestCommandHelper

    /// <summary>
    /// Verifies <see cref="SongRequestCommandHelper.FormatFailureReason"/> maps every known failure code.
    /// </summary>
    [Theory]
    [Trait("Member", "FormatFailureReason")]
    [InlineData("song_requests_disabled", "song requests are currently disabled")]
    [InlineData("queue_full", "the song queue is full")]
    [InlineData("viewer_limit_reached", "you have reached the maximum number of queued requests")]
    [InlineData("video_blocked", "that video is on the channel blocklist")]
    [InlineData("channel_blocked", "that YouTube channel is on the blocklist")]
    [InlineData("not_embeddable", "that video does not allow embedding")]
    [InlineData("live_stream_blocked", "live streams cannot be requested")]
    [InlineData("age_restricted_blocked", "age-restricted videos cannot be requested")]
    [InlineData("duration_exceeded", "the video exceeds the maximum allowed duration")]
    [InlineData("min_views_not_met", "the video does not meet the minimum view count")]
    [InlineData("min_like_ratio_not_met", "the video does not meet the minimum like-to-view ratio")]
    [InlineData("insufficient_points", "you do not have enough loyalty points")]
    [InlineData("points_unavailable", "loyalty points are currently unavailable")]
    [InlineData("video_not_found", "no matching YouTube video was found")]
    [InlineData("youtube_api_not_configured", "YouTube search requires a valid video URL/ID or configured API key")]
    [InlineData("invalid_youtube_url", "please provide a valid YouTube link, video ID, or search query")]
    [InlineData("invalid_video", "please provide a valid YouTube link, video ID, or search query")]
    [InlineData("empty_input", "please provide a valid YouTube link, video ID, or search query")]
    [InlineData(null, "request rejected")]
    [InlineData("other_reason", "other_reason")]
    public void FormatFailureReason_ForAllCodes_ReturnsExpectedMessage(string? reason, string expected) =>
        SongRequestCommandHelper.FormatFailureReason(reason).Should().Be(expected);

    /// <summary>
    /// Verifies <see cref="SongRequestCommandHelper.FormatDuration"/> formats zero, minute, and hour durations.
    /// </summary>
    [Theory]
    [Trait("Member", "FormatDuration")]
    [InlineData(0, "0:00")]
    [InlineData(-5, "0:00")]
    [InlineData(185, "3:05")]
    [InlineData(3723, "1:02:03")]
    public void FormatDuration_ForVariousSeconds_FormatsCorrectly(int seconds, string expected) =>
        SongRequestCommandHelper.FormatDuration(seconds).Should().Be(expected);

    #endregion

    #region CommandHandlers

    /// <summary>
    /// Verifies all five song request command handlers reply when services are unavailable,
    /// handle empty or failure states, resolve services from DI, and apply localization overrides.
    /// </summary>
    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task SongRequestHandlers_ExecuteAsync_CoverUnavailableEmptyFailureAndLocalizationBranches()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        StubLocalizer customLoc = new(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["songsUnavailable"] = "OFFLINE {sender}",
        });

        BuiltInCommandContext srUnavail = CreateContext(workspaceId, "bot.sr", "sr", []);
        await new SrCommandHandler(localizer: customLoc).ExecuteAsync(srUnavail, ct);
        _ = srUnavail.SentResponses.Should().ContainSingle().Which.Should().Be("OFFLINE Alice");

        BuiltInCommandContext wrongUnavail = CreateContext(workspaceId, "bot.wrongsong", "wrongsong", []);
        await new WrongSongCommandHandler(localizer: new StubLocalizer(new Dictionary<string, string>(StringComparer.Ordinal))).ExecuteAsync(wrongUnavail, ct);
        _ = wrongUnavail.SentResponses.Should().ContainSingle().Which.Should().Contain("unavailable");

        BuiltInCommandContext skipUnavail = CreateContext(workspaceId, "bot.voteskip", "voteskip", []);
        await new VoteSkipCommandHandler().ExecuteAsync(skipUnavail, ct);
        _ = skipUnavail.SentResponses.Should().ContainSingle().Which.Should().Contain("unavailable");

        BuiltInCommandContext currentUnavail = CreateContext(workspaceId, "bot.currentsong", "currentsong", []);
        await new CurrentSongCommandHandler().ExecuteAsync(currentUnavail, ct);
        _ = currentUnavail.SentResponses.Should().ContainSingle().Which.Should().Contain("unavailable");

        BuiltInCommandContext listUnavail = CreateContext(workspaceId, "bot.songlist", "songlist", []);
        await new SongListCommandHandler().ExecuteAsync(listUnavail, ct);
        _ = listUnavail.SentResponses.Should().ContainSingle().Which.Should().Contain("unavailable");

        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));
        InMemorySongRequestStore store = new(fakeTime);
        SongRequestService service = new(store, timeProvider: fakeTime);
        ServiceCollection sc = new();
        _ = sc.AddSingleton<ISongRequestService>(service);
        using ServiceProvider sp = sc.BuildServiceProvider();

        SrCommandHandler sr = new();
        WrongSongCommandHandler wrong = new();
        VoteSkipCommandHandler skip = new();
        CurrentSongCommandHandler current = new();
        SongListCommandHandler list = new();

        BuiltInCommandContext srUsage = CreateContext(workspaceId, "bot.sr", "sr", [], rawArgs: "   ", services: sp);
        await sr.ExecuteAsync(srUsage, ct);
        _ = srUsage.SentResponses.Should().ContainSingle().Which.Should().Contain("usage:");

        BuiltInCommandContext srFail = CreateContext(workspaceId, "bot.sr", "sr", ["not", "a", "url"], rawArgs: "   ", services: sp);
        await sr.ExecuteAsync(srFail, ct);
        _ = srFail.SentResponses.Should().ContainSingle().Which.Should().Contain("could not add");

        BuiltInCommandContext wrongEmpty = CreateContext(workspaceId, "bot.wrongsong", "wrongsong", [], userId: "", services: sp);
        await wrong.ExecuteAsync(wrongEmpty, ct);
        _ = wrongEmpty.SentResponses.Should().ContainSingle().Which.Should().Contain("no unplayed songs");

        BuiltInCommandContext skipEmpty = CreateContext(workspaceId, "bot.voteskip", "voteskip", [], services: sp);
        await skip.ExecuteAsync(skipEmpty, ct);
        _ = skipEmpty.SentResponses.Should().ContainSingle().Which.Should().Contain("no song currently playing");

        BuiltInCommandContext currentEmpty = CreateContext(workspaceId, "bot.currentsong", "currentsong", [], services: sp);
        await current.ExecuteAsync(currentEmpty, ct);
        _ = currentEmpty.SentResponses.Should().ContainSingle().Which.Should().Contain("no song is currently playing");

        BuiltInCommandContext listEmpty = CreateContext(workspaceId, "bot.songlist", "songlist", [], services: sp);
        await list.ExecuteAsync(listEmpty, ct);
        _ = listEmpty.SentResponses.Should().ContainSingle().Which.Should().Contain("empty");

        // Test refunded wrongsong and vote skip recorded (below threshold) + vote skip passed with no next song.
        InMemoryViewerProfileStore profiles = new();
        _ = profiles.SeedViewer(workspaceId, "twitch", "u1", "Alice", points: 100);
        SongRequestService paidService = new(store, profileStore: profiles, timeProvider: fakeTime);
        _ = await paidService.UpdateSettingsAsync(new WorkspaceSongRequestSettings
        {
            WorkspaceId = workspaceId,
            RequestCostPoints = 25,
            RefundOnWrongSong = true,
            VoteSkipThreshold = 2,
        }, ct);

        _ = await paidService.RequestSongAsync(new SongRequestSubmission(workspaceId, "dQw4w9WgXcQ", "twitch", "u1", "Alice"), ct);
        BuiltInCommandContext wrongRefunded = CreateContext(workspaceId, "bot.wrongsong", "wrongsong", [], services: sp);
        await new WrongSongCommandHandler(paidService).ExecuteAsync(wrongRefunded, ct);
        _ = wrongRefunded.SentResponses.Should().ContainSingle().Which.Should().Contain("refunded 25 points");

        _ = await paidService.RequestSongAsync(new SongRequestSubmission(workspaceId, "dQw4w9WgXcQ", "twitch", "u1", "Alice"), ct);
        _ = await paidService.AdvanceAsync(workspaceId, ct);

        BuiltInCommandContext skipRecorded = CreateContext(workspaceId, "bot.voteskip", "voteskip", [], userId: "v1", displayName: "V1", services: sp);
        await new VoteSkipCommandHandler(paidService).ExecuteAsync(skipRecorded, ct);
        _ = skipRecorded.SentResponses.Should().ContainSingle().Which.Should().Contain("vote skip recorded (1/2)");

        BuiltInCommandContext skipPassedNoNext = CreateContext(workspaceId, "bot.voteskip", "voteskip", [], userId: "v2", displayName: "V2", services: sp);
        await new VoteSkipCommandHandler(paidService).ExecuteAsync(skipPassedNoNext, ct);
        _ = skipPassedNoNext.SentResponses.Should().ContainSingle().Which.Should().Contain("vote skip passed");
    }

    #endregion

    #region SongRequestsPlugin

    /// <summary>
    /// Verifies <see cref="SongRequestsPlugin.InitializeAsync"/> handles empty services, idempotent re-initialization,
    /// metadata properties, and <see cref="SongRequestsPlugin.ShutdownAsync"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "InitializeAsync")]
    public async Task SongRequestsPlugin_InitializeAndShutdown_HandleEmptyAndDuplicateRegistration()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using ServiceProvider emptySp = new ServiceCollection().BuildServiceProvider();
        SongRequestsPlugin plugin = new();
        await plugin.InitializeAsync(new StubPluginContext(emptySp), ct);

        BuiltInCommandRegistry cmdReg = new([]);
        PermissionRegistry permReg = new();
        ServiceCollection sc = new();
        _ = sc.AddSingleton<IBuiltInCommandRegistry>(cmdReg);
        _ = sc.AddSingleton<IPermissionRegistry>(permReg);
        _ = sc.AddSingleton<SrCommandHandler>();
        _ = sc.AddSingleton<WrongSongCommandHandler>();
        _ = sc.AddSingleton<VoteSkipCommandHandler>();
        _ = sc.AddSingleton<CurrentSongCommandHandler>();
        _ = sc.AddSingleton<SongListCommandHandler>();
        using ServiceProvider sp = sc.BuildServiceProvider();

        await plugin.InitializeAsync(new StubPluginContext(sp), ct);
        await plugin.InitializeAsync(new StubPluginContext(sp), ct);
        await plugin.ShutdownAsync(ct);

        _ = plugin.Name.Should().Be("Song Requests");
        _ = plugin.Version.Should().Be(new Version(1, 0, 0));
        _ = cmdReg.ResolveByCommandId("bot.sr").Should().NotBeNull();
    }

    #endregion

    #region YouTubeVideoIdParser

    /// <summary>
    /// Verifies <see cref="YouTubeVideoIdParser.TryParseVideoId"/> and
    /// <see cref="YouTubeVideoIdParser.TryParseIso8601DurationSeconds"/> handle edge and overflow cases.
    /// </summary>
    [Fact]
    [Trait("Member", "TryParseVideoId")]
    public void YouTubeVideoIdParser_EdgeCases_HandleInvalidSchemesMissingParamsAndOverflow()
    {
        _ = YouTubeVideoIdParser.TryParseVideoId("ftp://youtube.com/watch?v=dQw4w9WgXcQ", out _).Should().BeFalse();
        _ = YouTubeVideoIdParser.TryParseVideoId("https://youtu.be/bad", out _).Should().BeFalse();
        _ = YouTubeVideoIdParser.TryParseVideoId("https://www.youtube.com/watch?foo=bar", out _).Should().BeFalse();
        _ = YouTubeVideoIdParser.TryParseVideoId("https://www.youtube.com/channel/abc", out _).Should().BeFalse();
        _ = YouTubeVideoIdParser.TryParseVideoId("https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ", out string nocookieId).Should().BeTrue();
        _ = nocookieId.Should().Be("dQw4w9WgXcQ");

        _ = YouTubeVideoIdParser.TryParseIso8601DurationSeconds("   ", out _).Should().BeFalse();
        _ = YouTubeVideoIdParser.TryParseIso8601DurationSeconds("P30000D", out _).Should().BeFalse();
        _ = YouTubeVideoIdParser.TryParseIso8601DurationSeconds("P9999999999999999D", out _).Should().BeFalse();
    }

    #endregion

    #region YouTubeVideoMetadataResolver

    /// <summary>
    /// Verifies <see cref="YouTubeVideoMetadataResolver.ResolveAsync"/> covers invalid inputs,
    /// missing HTTP client, configuration/secret vault API key lookup, HTTP failures, exceptions, and cancellation.
    /// </summary>
    [Fact]
    [Trait("Member", "ResolveAsync")]
    public async Task YouTubeVideoMetadataResolver_CoversKeyResolutionFailuresAndPayloadParsing()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();

        YouTubeVideoMetadataResolver noHttp = new();
        _ = (await noHttp.ResolveAsync(workspaceId, "", ct)).Status.Should().Be(YouTubeMetadataResolutionStatus.InvalidInput);
        _ = (await noHttp.ResolveAsync(workspaceId, "https://example.com/song", ct)).Status.Should().Be(YouTubeMetadataResolutionStatus.InvalidInput);
        _ = (await noHttp.ResolveAsync(workspaceId, "dQw4w9WgXcQ", ct)).Status.Should().Be(YouTubeMetadataResolutionStatus.NotConfigured);

        StubSafeExternalHttpClient unconfiguredHttp = new(_ => throw new InvalidOperationException("Should not be called"));
        YouTubeVideoMetadataResolver noKey = new(unconfiguredHttp);
        _ = (await noKey.ResolveAsync(workspaceId, "dQw4w9WgXcQ", ct)).Status.Should().Be(YouTubeMetadataResolutionStatus.NotConfigured);

        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["SongRequests:YouTubeApiKey"] = "cfg-key" })
            .Build();
        List<string> capturedUrls = [];
        StubSafeExternalHttpClient okHttp = new(req =>
        {
            capturedUrls.Add(req.Url);
            return new SafeExternalHttpResponse(
                200,
                """{"items":[{"id":"dQw4w9WgXcQ","snippet":{"liveBroadcastContent":"upcoming"},"statistics":{"viewCount":123,"likeCount":"bad"}}]}""",
                new Dictionary<string, IReadOnlyList<string>>(),
                new Uri(req.Url));
        });
        YouTubeVideoMetadataResolver configResolver = new(okHttp, configuration: config, logger: NullLogger<YouTubeVideoMetadataResolver>.Instance);
        YouTubeMetadataResolutionResult cfgResult = await configResolver.ResolveAsync(workspaceId, "dQw4w9WgXcQ", ct);
        _ = cfgResult.Status.Should().Be(YouTubeMetadataResolutionStatus.Resolved);
        _ = cfgResult.Metadata!.IsLiveStream.Should().BeTrue();
        _ = cfgResult.Metadata.ViewCount.Should().Be(123);
        _ = cfgResult.Metadata.LikeCount.Should().Be(0);
        _ = capturedUrls.Should().ContainSingle().Which.Should().Contain("key=cfg-key");

        StubSecretVault vault = new("youtube_api_key");
        YouTubeVideoMetadataResolver vaultResolver = new(okHttp, Options.Create(new YouTubeDataApiOptions { WorkspaceSecretName = "youtube_api_key" }), secretVault: vault);
        _ = await vaultResolver.ResolveAsync(workspaceId, "dQw4w9WgXcQ", ct);
        _ = capturedUrls[^1].Should().Contain("key=$secret.youtube_api_key");

        // Search and fetch errors (exceptions, non-200, empty items, and cancellation rethrow).
        foreach (Exception ex in new Exception[] { new SafeExternalHttpException("ssrf"), new HttpRequestException("net"), new TimeoutException("timeout") })
        {
            StubSafeExternalHttpClient throwing = new(_ => throw ex);
            YouTubeVideoMetadataResolver r = new(throwing, Options.Create(new YouTubeDataApiOptions { ApiKey = "k" }), logger: NullLogger<YouTubeVideoMetadataResolver>.Instance);
            _ = (await r.ResolveAsync(workspaceId, "search query", ct)).Status.Should().Be(YouTubeMetadataResolutionStatus.Error);
            _ = (await r.ResolveAsync(workspaceId, "dQw4w9WgXcQ", ct)).Status.Should().Be(YouTubeMetadataResolutionStatus.Error);
        }

        using CancellationTokenSource canceled = new();
        await canceled.CancelAsync();
        StubSafeExternalHttpClient cancelHttp = new(_ => throw new OperationCanceledException(canceled.Token));
        YouTubeVideoMetadataResolver cancelResolver = new(cancelHttp, Options.Create(new YouTubeDataApiOptions { ApiKey = "k" }));
        Func<Task> cancelSearch = async () => _ = await cancelResolver.ResolveAsync(workspaceId, "query", canceled.Token).ConfigureAwait(false);
        _ = await cancelSearch.Should().ThrowAsync<OperationCanceledException>();
        Func<Task> cancelFetch = async () => _ = await cancelResolver.ResolveAsync(workspaceId, "dQw4w9WgXcQ", canceled.Token).ConfigureAwait(false);
        _ = await cancelFetch.Should().ThrowAsync<OperationCanceledException>();

        StubSafeExternalHttpClient status500 = new(req => new SafeExternalHttpResponse(500, "", new Dictionary<string, IReadOnlyList<string>>(), new Uri(req.Url)));
        YouTubeVideoMetadataResolver errResolver = new(status500, Options.Create(new YouTubeDataApiOptions { ApiKey = "k" }));
        _ = (await errResolver.ResolveAsync(workspaceId, "query", ct)).FailureReason.Should().Be("youtube_api_http_500");
        _ = (await errResolver.ResolveAsync(workspaceId, "dQw4w9WgXcQ", ct)).FailureReason.Should().Be("youtube_api_http_500");

        StubSafeExternalHttpClient emptyItems = new(req => new SafeExternalHttpResponse(200, """{"items":[]}""", new Dictionary<string, IReadOnlyList<string>>(), new Uri(req.Url)));
        YouTubeVideoMetadataResolver notFoundResolver = new(emptyItems, Options.Create(new YouTubeDataApiOptions { ApiKey = "k" }));
        _ = (await notFoundResolver.ResolveAsync(workspaceId, "query", ct)).Status.Should().Be(YouTubeMetadataResolutionStatus.NotFound);
        _ = (await notFoundResolver.ResolveAsync(workspaceId, "dQw4w9WgXcQ", ct)).Status.Should().Be(YouTubeMetadataResolutionStatus.NotFound);

        _ = YouTubeVideoMetadataResolver.TryExtractFirstSearchVideoId("", out _).Should().BeFalse();
        _ = YouTubeVideoMetadataResolver.TryExtractFirstSearchVideoId("{bad", out _).Should().BeFalse();
        _ = YouTubeVideoMetadataResolver.TryExtractFirstSearchVideoId("""{"items":[{"id":{}}]}""", out _).Should().BeFalse();
        _ = YouTubeVideoMetadataResolver.TryExtractFirstSearchVideoId("""{"items":[{"id":{"videoId":"bad"}}]}""", out _).Should().BeFalse();

        _ = YouTubeVideoMetadataResolver.TryParseVideosPayload("", out _).Should().BeFalse();
        _ = YouTubeVideoMetadataResolver.TryParseVideosPayload("{bad", out _).Should().BeFalse();
        _ = YouTubeVideoMetadataResolver.TryParseVideosPayload("""{"items":[{"id":"bad"}]}""", out _).Should().BeFalse();
    }

    #endregion

    #region SongRequestService

    /// <summary>
    /// Verifies <see cref="SongRequestService"/> promotion, removal, blocklist, backup playlist,
    /// fallback metadata resolution, identity resolution, and rollback paths.
    /// </summary>
    [Fact]
    [Trait("Member", "PromoteItemAsync")]
    public async Task SongRequestService_QueueManagementBackupBlocklistAndErrorPaths_WorkAsExpected()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));
        InMemorySongRequestStore store = new(fakeTime);

        SongRequestService unconfigured = new();
        Func<Task> noStore = async () => _ = await unconfigured.GetQueueAsync(workspaceId, ct).ConfigureAwait(false);
        _ = await noStore.Should().ThrowAsync<InvalidOperationException>();

        InMemoryViewerProfileStore profiles = new();
        _ = profiles.SeedViewer(workspaceId, "twitch", "u1", "Alice", points: 100);
        SongRequestService service = new(
            store,
            metadataResolver: null,
            identityService: new NullIdentityService(),
            profileStore: profiles,
            timeProvider: fakeTime);

        Func<Task> emptyWs = async () => _ = await service.RequestSongAsync(new SongRequestSubmission(Guid.Empty, "dQw4w9WgXcQ", "twitch", "u1", "Alice"), ct).ConfigureAwait(false);
        _ = await emptyWs.Should().ThrowAsync<ArgumentException>();
        _ = (await service.RequestSongAsync(new SongRequestSubmission(workspaceId, "   ", "twitch", "u1", "Alice"), ct))
            .FailureReason.Should().Be("empty_input");
        _ = (await service.RequestSongAsync(new SongRequestSubmission(workspaceId, "search term", "twitch", "u1", "Alice"), ct))
            .FailureReason.Should().Be("youtube_api_not_configured");

        // Fallback metadata via direct video ID when resolver is null.
        SongRequestResult fallback1 = await service.RequestSongAsync(new SongRequestSubmission(workspaceId, "dQw4w9WgXcQ", "twitch", "u1", ""), ct);
        _ = fallback1.Succeeded.Should().BeTrue();
        SongRequestResult fallback2 = await service.RequestSongAsync(new SongRequestSubmission(workspaceId, "9bZkp7q19f0", "twitch", "u2", "Bob"), ct);
        _ = fallback2.Succeeded.Should().BeTrue();

        _ = (await service.PromoteItemAsync(workspaceId, Guid.CreateVersion7(), ct)).Should().BeNull();
        WorkspaceSongQueueItem? promoted = await service.PromoteItemAsync(workspaceId, fallback2.Item!.Id, ct);
        _ = promoted!.PriorityTier.Should().Be(1);

        _ = await service.AdvanceAsync(workspaceId, ct);
        _ = (await service.PromoteItemAsync(workspaceId, fallback2.Item.Id, ct)).Should().BeNull();

        _ = (await service.RemoveItemAsync(workspaceId, Guid.CreateVersion7(), ct)).Should().BeFalse();
        _ = (await service.RemoveItemAsync(workspaceId, fallback2.Item.Id, ct)).Should().BeTrue();
        _ = (await service.RemoveItemAsync(workspaceId, fallback2.Item.Id, ct)).Should().BeFalse();
        _ = (await service.RemoveItemAsync(workspaceId, fallback1.Item!.Id, ct)).Should().BeTrue();

        // Blocklist and backup playlist operations.
        Func<Task> invalidBlock = async () => _ = await service.BlockVideoAsync(workspaceId, "bad", cancellationToken: ct).ConfigureAwait(false);
        _ = await invalidBlock.Should().ThrowAsync<ArgumentException>();
        WorkspaceSongBlocklistEntry blockedVid = await service.BlockVideoAsync(workspaceId, "dQw4w9WgXcQ", "No", ct);
        WorkspaceSongBlocklistEntry blockedCh = await service.BlockChannelAsync(workspaceId, "ch-1", "Nope", ct);
        _ = (await service.ListBlocklistAsync(workspaceId, ct)).Should().HaveCount(2);
        _ = (await service.RemoveBlocklistEntryAsync(workspaceId, blockedVid.Id, ct)).Should().BeTrue();
        _ = (await service.RemoveBlocklistEntryAsync(workspaceId, blockedCh.Id, ct)).Should().BeTrue();
        _ = (await service.RemoveBlocklistEntryAsync(workspaceId, Guid.CreateVersion7(), ct)).Should().BeFalse();

        Func<Task> badBackup = async () => _ = await service.AddBackupItemAsync(workspaceId, "search term", ct).ConfigureAwait(false);
        _ = await badBackup.Should().ThrowAsync<InvalidOperationException>();
        WorkspaceSongBackupItem backup = await service.AddBackupItemAsync(workspaceId, "dQw4w9WgXcQ", ct);
        _ = (await service.ListBackupItemsAsync(workspaceId, ct)).Should().ContainSingle();
        _ = (await service.AdvanceAsync(workspaceId, ct))!.VideoId.Should().Be("dQw4w9WgXcQ");
        _ = (await service.RemoveBackupItemAsync(workspaceId, backup.Id, ct)).Should().BeTrue();
        _ = (await service.RemoveBackupItemAsync(workspaceId, Guid.CreateVersion7(), ct)).Should().BeFalse();
        _ = (await service.AdvanceAsync(workspaceId, ct)).Should().BeNull();

        // Cost > 0 with null profile store -> points_unavailable; write error -> point refund rollback.
        _ = await service.UpdateSettingsAsync(new WorkspaceSongRequestSettings { WorkspaceId = workspaceId, RequestCostPoints = 20 }, ct);
        SongRequestService noProfiles = new(store, timeProvider: fakeTime);
        _ = (await noProfiles.RequestSongAsync(new SongRequestSubmission(workspaceId, "dQw4w9WgXcQ", "twitch", "u1", "Alice"), ct))
            .FailureReason.Should().Be("points_unavailable");

        store.ThrowOnAddQueueItem = true;
        Func<Task> addFails = async () => _ = await service.RequestSongAsync(new SongRequestSubmission(workspaceId, "dQw4w9WgXcQ", "twitch", "u1", "Alice"), ct).ConfigureAwait(false);
        _ = await addFails.Should().ThrowAsync<InvalidOperationException>().WithMessage("Simulated queue write failure.");
        _ = (await profiles.GetProfileAsync(workspaceId, "twitch", "u1", ct))!.Points.Should().Be(100);
        store.ThrowOnAddQueueItem = false;

        // Exercise resolver status arms and direct-ID guardrails.
        foreach (YouTubeMetadataResolutionStatus status in new[]
        {
            YouTubeMetadataResolutionStatus.Resolved,
            YouTubeMetadataResolutionStatus.NotConfigured,
            YouTubeMetadataResolutionStatus.NotFound,
            YouTubeMetadataResolutionStatus.InvalidInput,
            YouTubeMetadataResolutionStatus.Error,
            (YouTubeMetadataResolutionStatus)99,
        })
        {
            SongRequestService resService = new(store, new FixedStatusResolver(status), timeProvider: fakeTime);
            _ = await resService.RequestSongAsync(new SongRequestSubmission(workspaceId, "dQw4w9WgXcQ", "twitch", "u9", "Tester", BypassGuardrails: true), ct);
        }

        _ = SongRequestService.EvaluateGuardrails(
            new WorkspaceSongRequestSettings { MinLikeToViewRatio = 0.5 },
            new YouTubeVideoMetadata("dQw4w9WgXcQ", "ZeroViews", "c", "C", 60, 0, 0, true, false, false))
            .Should().Be("min_like_ratio_not_met");
        _ = SongRequestService.ComputePriorityTier(
            new WorkspaceSongRequestSettings { AllowPriorityPromotionForVips = false, AllowPriorityPromotionForSubscribers = false },
            PlatformUserDesignations.Vip | PlatformUserDesignations.Subscriber)
            .Should().Be(0);
    }

    #endregion

    /// <summary>
    /// Creates a <see cref="BuiltInCommandContext"/> for song request command handler tests.
    /// </summary>
    private static BuiltInCommandContext CreateContext(
        Guid workspaceId,
        string commandId,
        string trigger,
        IReadOnlyList<string> args,
        string? rawArgs = null,
        string userId = "u1",
        string displayName = "Alice",
        IServiceProvider? services = null)
    {
        ChatCommand cmd = CommandTestHarness.CreateChatCommand(
            trigger,
            arguments: args,
            rawArguments: rawArgs,
            userId: userId,
            username: displayName.ToUpperInvariant(),
            displayName: displayName,
            workspaceId: workspaceId);
        return new BuiltInCommandContext(cmd, commandId, trigger, false, args, rawArgs ?? cmd.RawArguments, services: services);
    }

    /// <summary>
    /// Minimal <see cref="ISongRequestService"/> relying on the default <c>GetRecentHistoryAsync</c> implementation.
    /// </summary>
    private sealed class MinimalSongRequestService : ISongRequestService
    {
        /// <inheritdoc/>
        public ValueTask<SongRequestResult> RequestSongAsync(SongRequestSubmission request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WrongSongResult> RemoveLastViewerRequestAsync(Guid workspaceId, string platformId, string platformUserId, Guid? viewerProfileId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<VoteSkipResult> VoteSkipAsync(Guid workspaceId, string platformId, string platformUserId, Guid? viewerProfileId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceSongQueueItem?> AdvanceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceSongQueueItem?> SkipCurrentAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceSongQueueItem?> GetCurrentSongAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<SongQueueSnapshot> GetQueueAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceSongQueueItem?> PromoteItemAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<bool> RemoveItemAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceSongBlocklistEntry> BlockVideoAsync(Guid workspaceId, string videoInput, string? reason = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceSongBlocklistEntry> BlockChannelAsync(Guid workspaceId, string channelId, string? reason = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceSongBackupItem> AddBackupItemAsync(Guid workspaceId, string trackInput, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<bool> RemoveBackupItemAsync(Guid workspaceId, Guid backupItemId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceSongBackupItem>> ListBackupItemsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceSongBlocklistEntry>> ListBlocklistAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<bool> RemoveBlocklistEntryAsync(Guid workspaceId, Guid entryId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceSongRequestSettings> GetSettingsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceSongRequestSettings> UpdateSettingsAsync(WorkspaceSongRequestSettings settings, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    /// <summary>
    /// Minimal <see cref="ISongRequestStore"/> relying on the default <c>GetRecentHistoryAsync</c> implementation.
    /// </summary>
    private sealed class MinimalSongRequestStore : ISongRequestStore
    {
        /// <inheritdoc/>
        public ValueTask<WorkspaceSongRequestSettings?> GetSettingsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceSongRequestSettings> GetSettingsOrDefaultAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceSongRequestSettings> UpsertSettingsAsync(WorkspaceSongRequestSettings settings, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceSongQueueItem?> GetQueueItemByIdAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceSongQueueItem?> GetCurrentPlayingAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceSongQueueItem>> ListQueuedItemsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<int> CountQueuedAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<int> CountQueuedByViewerAsync(Guid workspaceId, Guid? viewerProfileId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceSongQueueItem?> GetLastQueuedByViewerAsync(Guid workspaceId, Guid? viewerProfileId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<int> GetNextQueuePositionAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceSongQueueItem> AddQueueItemAsync(WorkspaceSongQueueItem item, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceSongQueueItem> UpdateQueueItemAsync(WorkspaceSongQueueItem item, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceSongBackupItem>> ListBackupItemsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceSongBackupItem> UpsertBackupItemAsync(WorkspaceSongBackupItem item, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<bool> RemoveBackupItemAsync(Guid workspaceId, Guid backupItemId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceSongBlocklistEntry>> ListBlocklistAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<SongBlocklistEntryType?> GetMatchingBlockTypeAsync(Guid workspaceId, string videoId, string? channelId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceSongBlocklistEntry> UpsertBlocklistEntryAsync(WorkspaceSongBlocklistEntry entry, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<bool> RemoveBlocklistEntryAsync(Guid workspaceId, Guid entryId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    /// <summary>
    /// Stub localizer returning configured response templates.
    /// </summary>
    private sealed class StubLocalizer(IReadOnlyDictionary<string, string> templates) : IStreamActionsLocalizer
    {
        /// <summary>
        /// Template dictionary.
        /// </summary>
        private readonly IReadOnlyDictionary<string, string> _templates = templates;

        /// <inheritdoc/>
        public LocalizedString this[string name] => new(name, name, resourceNotFound: true);

        /// <inheritdoc/>
        public LocalizedString this[string name, params object[] arguments] => new(name, name, resourceNotFound: true);

        /// <inheritdoc/>
        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];

        /// <inheritdoc/>
        public ValueTask<string?> GetStringAsync(Guid workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._templates.TryGetValue(key, out string? value) ? value : null);

        /// <inheritdoc/>
        public ValueTask<string> GetUiStringAsync(Guid? workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._templates.TryGetValue(key, out string? value) ? value : key);

        /// <inheritdoc/>
        public ValueTask<string?> GetResponseTemplateAsync(Guid workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._templates.TryGetValue(key, out string? value) ? value : null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<LocalizedCommandDefinition>> GetCommandDefinitionsAsync(Guid workspaceId, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<LocalizedCommandDefinition>>([]);

        /// <inheritdoc/>
        public ValueTask<string?> ResolveCommandIdAsync(Guid workspaceId, string trigger, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<string?>(null);

        /// <inheritdoc/>
        public ValueTask SetWorkspaceOverrideAsync(Guid workspaceId, string module, string key, string value, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<bool> RemoveWorkspaceOverrideAsync(Guid workspaceId, string module, string key, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask SetWorkspaceCommandTriggersAsync(Guid workspaceId, string commandId, IReadOnlyCollection<string> triggers, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask InvalidateWorkspaceCacheAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<string>> GetAvailableCulturesAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<string>>(["en-US"]);

        /// <inheritdoc/>
        public void ReloadCatalogs()
        {
        }
    }

    /// <summary>
    /// Stub <see cref="IPluginContext"/> exposing a service provider.
    /// </summary>
    private sealed class StubPluginContext(IServiceProvider services) : IPluginContext
    {
        /// <inheritdoc/>
        public IServiceProvider Services { get; } = services;

        /// <inheritdoc/>
        public IEventBus EventBus => throw new NotSupportedException();

        /// <inheritdoc/>
        public ILoggerFactory LoggerFactory => NullLoggerFactory.Instance;
    }

    /// <summary>
    /// Stub <see cref="ISafeExternalHttpClient"/> delegating requests to a callback.
    /// </summary>
    private sealed class StubSafeExternalHttpClient(Func<SafeExternalHttpRequest, SafeExternalHttpResponse> handler) : ISafeExternalHttpClient
    {
        /// <inheritdoc/>
        public ValueTask<SafeExternalHttpResponse> SendAsync(SafeExternalHttpRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(handler(request));
    }

    /// <summary>
    /// Stub <see cref="ISecretVault"/> returning a single configured secret metadata item.
    /// </summary>
    private sealed class StubSecretVault(string secretName) : ISecretVault
    {
        /// <inheritdoc/>
        public ValueTask<string?> GetSecretValueAsync(Guid workspaceId, string secretName, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<string?>(null);

        /// <inheritdoc/>
        public ValueTask SetSecretAsync(Guid workspaceId, string secretName, string plaintextValue, IReadOnlyCollection<string> allowedHostPatterns, DateTimeOffset? expiresAtUtc = null, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<bool> DeleteSecretAsync(Guid workspaceId, string secretName, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(true);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceSecretMetadata>> GetSecretsMetadataAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceSecretMetadata>>([
                new WorkspaceSecretMetadata(Guid.CreateVersion7(), workspaceId, secretName, ["www.googleapis.com"], CredentialStatus.Active, ExpiresAtUtc: null, IsExpired: false, UpdatedAtUtc: DateTimeOffset.UtcNow, HasSecretConfigured: true),
            ]);

        /// <inheritdoc/>
        public ValueTask UpdateSecretPolicyAsync(Guid workspaceId, string secretName, IReadOnlyCollection<string> allowedHostPatterns, DateTimeOffset? expiresAtUtc = null, string? newPlaintextValue = null, bool broadcasterConfirmed = false, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<SecretResolutionResult> ResolveForHostAsync(Guid workspaceId, string secretName, Uri targetUri, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    /// <summary>
    /// Metadata resolver returning a fixed status with null metadata.
    /// </summary>
    private sealed class FixedStatusResolver(YouTubeMetadataResolutionStatus status) : IYouTubeVideoMetadataResolver
    {
        /// <inheritdoc/>
        public ValueTask<YouTubeMetadataResolutionResult> ResolveAsync(Guid workspaceId, string inputOrQuery, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new YouTubeMetadataResolutionResult(status, Metadata: null, FailureReason: "fixed_failure"));
    }

    /// <summary>
    /// Identity service always returning null to cover profile store fallback.
    /// </summary>
    private sealed class NullIdentityService : IViewerIdentityService
    {
        /// <inheritdoc/>
        public ValueTask<Guid?> ResolveProfileIdAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<Guid?>(null);
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerIdentity>> GetIdentitiesAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceViewerIdentity>>([]);
        /// <inheritdoc/>
        public ValueTask<ViewerIdentityLinkResult> ConnectIdentityAsync(Guid workspaceId, Guid targetProfileId, string platformId, string platformUserId, string? login = null, string? displayName = null, Guid? actorUserId = null, string? actorDisplayName = null, AuditSource auditSource = AuditSource.WebUI, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<ViewerIdentityUnlinkResult> DisconnectIdentityAsync(Guid workspaceId, Guid viewerProfileId, string platformId, string platformUserId, Guid? actorUserId = null, string? actorDisplayName = null, AuditSource auditSource = AuditSource.WebUI, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    /// <summary>
    /// In-memory <see cref="ISongRequestStore"/> supporting write failure simulation.
    /// </summary>
    private sealed class InMemorySongRequestStore(TimeProvider timeProvider) : ISongRequestStore
    {
        /// <summary>
        /// Stored workspace settings.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceSongRequestSettings> _settings = [];

        /// <summary>
        /// Stored queue items.
        /// </summary>
        private readonly List<WorkspaceSongQueueItem> _items = [];

        /// <summary>
        /// Stored backup items.
        /// </summary>
        private readonly List<WorkspaceSongBackupItem> _backups = [];

        /// <summary>
        /// Stored blocklist entries.
        /// </summary>
        private readonly List<WorkspaceSongBlocklistEntry> _blocklist = [];

        /// <summary>
        /// Next FIFO queue position counter.
        /// </summary>
        private int _nextPosition = 1;

        /// <summary>
        /// Gets or sets a value indicating whether <see cref="AddQueueItemAsync"/> should throw.
        /// </summary>
        public bool ThrowOnAddQueueItem { get; set; }

        /// <inheritdoc/>
        public ValueTask<WorkspaceSongRequestSettings?> GetSettingsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._settings.GetValueOrDefault(workspaceId));

        /// <inheritdoc/>
        public ValueTask<WorkspaceSongRequestSettings> GetSettingsOrDefaultAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._settings.GetValueOrDefault(workspaceId) ?? new WorkspaceSongRequestSettings { WorkspaceId = workspaceId, UpdatedAtUtc = timeProvider.GetUtcNow() });

        /// <inheritdoc/>
        public ValueTask<WorkspaceSongRequestSettings> UpsertSettingsAsync(WorkspaceSongRequestSettings settings, CancellationToken cancellationToken = default)
        {
            this._settings[settings.WorkspaceId] = settings;
            return ValueTask.FromResult(settings);
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceSongQueueItem?> GetQueueItemByIdAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._items.FirstOrDefault(i => i.WorkspaceId == workspaceId && i.Id == itemId));

        /// <inheritdoc/>
        public ValueTask<WorkspaceSongQueueItem?> GetCurrentPlayingAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._items.FirstOrDefault(i => i.WorkspaceId == workspaceId && i.Status == SongQueueItemStatus.Playing));

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceSongQueueItem>> ListQueuedItemsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceSongQueueItem>>([.. this._items.Where(i => i.WorkspaceId == workspaceId && i.Status == SongQueueItemStatus.Queued).OrderByDescending(static i => i.PriorityTier).ThenBy(static i => i.Position)]);

        /// <inheritdoc/>
        public ValueTask<int> CountQueuedAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._items.Count(i => i.WorkspaceId == workspaceId && i.Status == SongQueueItemStatus.Queued));

        /// <inheritdoc/>
        public ValueTask<int> CountQueuedByViewerAsync(Guid workspaceId, Guid? viewerProfileId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._items.Count(i => i.WorkspaceId == workspaceId && i.Status == SongQueueItemStatus.Queued && i.RequesterPlatformId == platformId && i.RequesterPlatformUserId == platformUserId));

        /// <inheritdoc/>
        public ValueTask<WorkspaceSongQueueItem?> GetLastQueuedByViewerAsync(Guid workspaceId, Guid? viewerProfileId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._items.Where(i => i.WorkspaceId == workspaceId && i.Status == SongQueueItemStatus.Queued && i.RequesterPlatformId == platformId && i.RequesterPlatformUserId == platformUserId).OrderByDescending(static i => i.Position).FirstOrDefault());

        /// <inheritdoc/>
        public ValueTask<int> GetNextQueuePositionAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._nextPosition++);

        /// <inheritdoc/>
        public ValueTask<WorkspaceSongQueueItem> AddQueueItemAsync(WorkspaceSongQueueItem item, CancellationToken cancellationToken = default)
        {
            if (this.ThrowOnAddQueueItem)
            {
                throw new InvalidOperationException("Simulated queue write failure.");
            }

            this._items.Add(item);
            return ValueTask.FromResult(item);
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceSongQueueItem> UpdateQueueItemAsync(WorkspaceSongQueueItem item, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(item);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceSongBackupItem>> ListBackupItemsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceSongBackupItem>>([.. this._backups.Where(b => b.WorkspaceId == workspaceId).OrderBy(static b => b.SortOrder)]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceSongBackupItem> UpsertBackupItemAsync(WorkspaceSongBackupItem item, CancellationToken cancellationToken = default)
        {
            this._backups.Add(item);
            return ValueTask.FromResult(item);
        }

        /// <inheritdoc/>
        public ValueTask<bool> RemoveBackupItemAsync(Guid workspaceId, Guid backupItemId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._backups.RemoveAll(b => b.WorkspaceId == workspaceId && b.Id == backupItemId) > 0);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceSongBlocklistEntry>> ListBlocklistAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceSongBlocklistEntry>>([.. this._blocklist.Where(b => b.WorkspaceId == workspaceId)]);

        /// <inheritdoc/>
        public ValueTask<SongBlocklistEntryType?> GetMatchingBlockTypeAsync(Guid workspaceId, string videoId, string? channelId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<SongBlocklistEntryType?>(this._blocklist.FirstOrDefault(b => b.WorkspaceId == workspaceId && ((b.EntryType == SongBlocklistEntryType.VideoId && b.TargetId == videoId) || (b.EntryType == SongBlocklistEntryType.ChannelId && b.TargetId == channelId)))?.EntryType);

        /// <inheritdoc/>
        public ValueTask<WorkspaceSongBlocklistEntry> UpsertBlocklistEntryAsync(WorkspaceSongBlocklistEntry entry, CancellationToken cancellationToken = default)
        {
            this._blocklist.Add(entry);
            return ValueTask.FromResult(entry);
        }

        /// <inheritdoc/>
        public ValueTask<bool> RemoveBlocklistEntryAsync(Guid workspaceId, Guid entryId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._blocklist.RemoveAll(b => b.WorkspaceId == workspaceId && b.Id == entryId) > 0);
    }

    /// <summary>
    /// Minimal in-memory <see cref="IViewerProfileStore"/> for song request tests.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform identifiers are normalized to lowercase invariant.")]
    private sealed class InMemoryViewerProfileStore : IViewerProfileStore
    {
        /// <summary>
        /// Canonical profiles keyed by profile ID.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceViewerProfile> _profiles = [];

        /// <summary>
        /// Identity lookup map.
        /// </summary>
        private readonly Dictionary<(Guid WorkspaceId, string PlatformId, string UserId), Guid> _identities = [];

        /// <summary>
        /// Seeds a viewer profile.
        /// </summary>
        public Guid SeedViewer(Guid workspaceId, string platformId, string userId, string displayName, long points)
        {
            Guid profileId = Guid.CreateVersion7();
            string normP = platformId.Trim().ToLowerInvariant();
            string normU = userId.Trim().ToLowerInvariant();
            this._profiles[profileId] = new WorkspaceViewerProfile
            {
                Id = profileId,
                WorkspaceId = workspaceId,
                LastKnownLogin = normU,
                LastKnownDisplayName = displayName,
                Points = points,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            };
            this._identities[(workspaceId, normP, normU)] = profileId;
            return profileId;
        }

        /// <inheritdoc/>
        public ValueTask<Guid?> ResolveProfileIdAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._identities.TryGetValue((workspaceId, platformId.Trim().ToLowerInvariant(), platformUserId.Trim().ToLowerInvariant()), out Guid id) ? (Guid?)id : null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerIdentity>> GetIdentitiesAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceViewerIdentity>>([]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerProfile?> GetCanonicalProfileAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.GetValueOrDefault(viewerProfileId));

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            this._identities.TryGetValue((workspaceId, platformId.Trim().ToLowerInvariant(), platformUserId.Trim().ToLowerInvariant()), out Guid id)
            && this._profiles.TryGetValue(id, out WorkspaceViewerProfile? p)
                ? ValueTask.FromResult<ViewerLoyaltyProfile?>(new ViewerLoyaltyProfile(p.Id, workspaceId, platformId, platformUserId, p.LastKnownLogin, p.LastKnownDisplayName, p.Points, 0L, 0L, p.UpdatedAtUtc))
                : ValueTask.FromResult<ViewerLoyaltyProfile?>(null);

        /// <inheritdoc/>
        public ValueTask<bool> TrySpendPointsAsync(Guid workspaceId, string platformId, string platformUserId, long cost, CancellationToken cancellationToken = default)
        {
            if (!this._identities.TryGetValue((workspaceId, platformId.Trim().ToLowerInvariant(), platformUserId.Trim().ToLowerInvariant()), out Guid id)
                || !this._profiles.TryGetValue(id, out WorkspaceViewerProfile? p)
                || p.Points < cost)
            {
                return ValueTask.FromResult(false);
            }

            p.Points -= cost;
            return ValueTask.FromResult(true);
        }

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> AdjustPointsAsync(Guid workspaceId, string platformId, string platformUserId, long delta, CancellationToken cancellationToken = default)
        {
            Guid id = this._identities[(workspaceId, platformId.Trim().ToLowerInvariant(), platformUserId.Trim().ToLowerInvariant())];
            WorkspaceViewerProfile p = this._profiles[id];
            p.Points += delta;
            return ValueTask.FromResult(new ViewerLoyaltyProfile(p.Id, workspaceId, platformId, platformUserId, p.LastKnownLogin, p.LastKnownDisplayName, p.Points, 0L, 0L, p.UpdatedAtUtc));
        }

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileByLoginAsync(Guid workspaceId, string platformId, string login, CancellationToken cancellationToken = default) => ValueTask.FromResult<ViewerLoyaltyProfile?>(null);
        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> GetOrCreateProfileAsync(Guid workspaceId, string platformId, string platformUserId, string login, string displayName, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<ViewerLoyaltyProfile>> GetTopByPointsAsync(Guid workspaceId, int count = 10, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<ViewerLoyaltyProfile>>([]);
        /// <inheritdoc/>
        public ValueTask AddWatchTimeAndXpAsync(Guid workspaceId, string platformId, string platformUserId, long watchTimeSecondsDelta, long chatXpDelta, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        /// <inheritdoc/>
        public ValueTask FlushIdentityUpdatesAsync(IReadOnlyList<ViewerIdentityFlushItem> items, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        /// <inheritdoc/>
        public ValueTask FlushTelemetryDeltasAsync(IReadOnlyList<ViewerTelemetryFlushItem> items, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        /// <inheritdoc/>
        public ValueTask<FollowRecordResult> RecordFollowAsync(Guid workspaceId, string platformId, string platformUserId, string? login, string? displayName, DateTimeOffset followedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<bool> HasEverFollowedAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> SetPointsAsync(Guid workspaceId, string platformId, string platformUserId, long points, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<PointTransferResult> TryTransferPointsAsync(Guid workspaceId, string platformId, string fromPlatformUserId, string toPlatformUserId, long amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<PointTransferResult> TryTransferPointsAsync(Guid workspaceId, string fromPlatformId, string fromPlatformUserId, string toPlatformId, string toPlatformUserId, long amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();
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
