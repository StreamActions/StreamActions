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
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Abstractions.Commands;
using StreamActions.Abstractions.Events;
using StreamActions.Abstractions.Localization;
using StreamActions.Abstractions.Messaging;
using StreamActions.Abstractions.Platforms;
using StreamActions.Abstractions.Plugins;
using StreamActions.Abstractions.Security;
using StreamActions.Integrations.Charity.DonorDrive;
using StreamActions.Integrations.Charity.JustGiving;
using StreamActions.Integrations.Charity.StreamlabsCharity;
using StreamActions.Integrations.Common;
using StreamActions.Integrations.Social;
using StreamActions.Integrations.UI.Commands;
using StreamActions.Integrations.UI.Services;
using StreamActions.Integrations.UI.Services.Social;
using StreamActions.Integrations.UI.Tests.TestDoubles;
using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Integrations.UI.Tests;

/// <summary>
/// Unit tests covering social platform resolution, integrations management/UI helpers,
/// content feed providers, built-in social commands, auto-post service, background poller host,
/// and DonorDrive/JustGiving/Streamlabs Charity service branches in <c>StreamActions.Integrations.UI</c>.
/// </summary>
public sealed class IntegrationsUiCoverageTests
{
    #region DefaultSocialWorkspacePlatformResolver

    /// <summary>
    /// Verifies <see cref="DefaultSocialWorkspacePlatformResolver"/> guards, missing-secret paths,
    /// Mastodon/Bluesky/Threads resolution with and without <see cref="IHttpClientFactory"/>,
    /// and invalid URI validation warnings.
    /// </summary>
    [Fact]
    [Trait("Member", "ResolveConfiguredPlatformsAsync")]
    public async Task DefaultSocialWorkspacePlatformResolver_AllPlatformsAndEdgeCases_ResolvesExpectedInstances()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        InMemoryWorkspaceKeyValueStore kv = new();
        SocialWorkspaceConfigStore configStore = new(kv);

        // Empty workspaceId returns null.
        using (ServiceProvider emptySp = new ServiceCollection().BuildServiceProvider())
        {
            DefaultSocialWorkspacePlatformResolver emptyResolver = new(configStore, emptySp);
            _ = (await emptyResolver.ResolvePlatformAsync(Guid.Empty, IntegrationProviderIds.Mastodon, ct)).Should().BeNull();
            _ = (await emptyResolver.ResolvePlatformAsync(workspaceId, IntegrationProviderIds.Mastodon, ct)).Should().BeNull();
        }

        // Enabled platform with no ISecretVault returns null.
        _ = await configStore.SaveConfigAsync(workspaceId, new SocialWorkspaceConfig
        {
            Platforms = new Dictionary<string, SocialPlatformSettings>
            {
                [IntegrationProviderIds.Mastodon] = new()
                {
                    Enabled = true,
                    InstanceUrl = new Uri("https://mastodon.social"),
                    LinkedAccountId = "m-1",
                    LinkedAccountHandle = "@streamer",
                },
                [IntegrationProviderIds.Bluesky] = new()
                {
                    Enabled = true,
                    LinkedAccountId = "did:plc:abc123",
                    LinkedAccountHandle = "streamer.bsky.social",
                },
                [IntegrationProviderIds.Threads] = new()
                {
                    Enabled = true,
                    LinkedAccountId = "t-1",
                    LinkedAccountHandle = "streamer_threads",
                },
            },
        }, ct);

        using (ServiceProvider noVaultSp = new ServiceCollection().BuildServiceProvider())
        {
            DefaultSocialWorkspacePlatformResolver noVaultResolver = new(configStore, noVaultSp);
            _ = (await noVaultResolver.ResolvePlatformAsync(workspaceId, IntegrationProviderIds.Mastodon, ct)).Should().BeNull();
        }

        // Missing tokens return null.
        InMemorySecretVault vault = new();
        using (ServiceProvider noTokenSp = new ServiceCollection().AddSingleton<ISecretVault>(vault).BuildServiceProvider())
        {
            DefaultSocialWorkspacePlatformResolver noTokenResolver = new(configStore, noTokenSp);
            _ = (await noTokenResolver.ResolveConfiguredPlatformsAsync(workspaceId, ct)).Should().BeEmpty();
            _ = (await noTokenResolver.ResolvePlatformAsync(workspaceId, "unknown", ct)).Should().BeNull();
        }

        // Populate tokens and resolve all three platforms without IHttpClientFactory (uses fallback pooled client).
        vault.Set(workspaceId, SocialWorkspaceDefaults.MastodonAccessTokenSecretKey, "m-tok");
        vault.Set(workspaceId, SocialWorkspaceDefaults.BlueskyAccessTokenSecretKey, "b-tok");
        vault.Set(workspaceId, SocialWorkspaceDefaults.ThreadsAccessTokenSecretKey, "t-tok");

        using (ServiceProvider sp = new ServiceCollection().AddSingleton<ISecretVault>(vault).BuildServiceProvider())
        {
            DefaultSocialWorkspacePlatformResolver resolver = new(configStore, sp);
            IReadOnlyList<ISocialPlatform> platforms = await resolver.ResolveConfiguredPlatformsAsync(workspaceId, ct);
            _ = platforms.Should().HaveCount(3);
            _ = platforms.Select(static p => p.Id).Should().Contain([IntegrationProviderIds.Mastodon, IntegrationProviderIds.Bluesky, IntegrationProviderIds.Threads]);
        }

        // Also cover missing InstanceUrl/LinkedAccountId and invalid Mastodon/Bluesky URI catch branches + IHttpClientFactory.
        _ = await configStore.SaveConfigAsync(workspaceId, new SocialWorkspaceConfig
        {
            Platforms = new Dictionary<string, SocialPlatformSettings>
            {
                [IntegrationProviderIds.Mastodon] = new()
                {
                    Enabled = true,
                    InstanceUrl = new Uri("ftp://invalid.example.com"),
                    LinkedAccountId = "m-1",
                },
                [IntegrationProviderIds.Bluesky] = new()
                {
                    Enabled = true,
                    ServiceUrl = new Uri("ftp://invalid.bsky.example"),
                    LinkedAccountId = "did:plc:abc123",
                },
            },
        }, ct);

        using ServiceProvider factorySp = new ServiceCollection()
            .AddSingleton<ISecretVault>(vault)
            .AddSingleton<IHttpClientFactory>(new StubHttpClientFactory())
            .BuildServiceProvider();
        DefaultSocialWorkspacePlatformResolver factoryResolver = new(configStore, factorySp);
        _ = (await factoryResolver.ResolvePlatformAsync(workspaceId, IntegrationProviderIds.Mastodon, ct)).Should().BeNull();
        _ = (await factoryResolver.ResolvePlatformAsync(workspaceId, IntegrationProviderIds.Bluesky, ct)).Should().BeNull();
    }

    #endregion

    #region IntegrationsUiHelpers

    /// <summary>
    /// Verifies <see cref="IntegrationsUiHelpers"/> percentage, SVG width, countdown, host classification,
    /// webhook URL construction, localization fallback, and display name mappings.
    /// </summary>
    [Fact]
    [Trait("Member", "IsLocalOrLanHost")]
    public async Task IntegrationsUiHelpers_AllHelpers_CoverEdgeAndBoundaryCases()
    {
        _ = IntegrationsUiHelpers.ComputePercent(5, 0).Should().Be(0d);
        _ = IntegrationsUiHelpers.ComputePercent(150, 100).Should().Be(100d);
        _ = IntegrationsUiHelpers.ComputePercent(25, 100).Should().Be(25d);
        _ = IntegrationsUiHelpers.FormatSvgBarWidth(123.456d).Should().Be("100");
        _ = IntegrationsUiHelpers.FormatSvgBarWidth(42.5d).Should().Be("42.5");
        _ = IntegrationsUiHelpers.FormatCountdown(TimeSpan.FromSeconds(-5)).Should().Be("00h 00m 00s");
        _ = IntegrationsUiHelpers.FormatCountdown(new TimeSpan(2, 3, 4)).Should().Be("02h 03m 04s");

        _ = IntegrationsUiHelpers.IsLocalOrLanHost(null).Should().BeTrue();
        _ = IntegrationsUiHelpers.IsLocalOrLanHost(new Uri("/rel", UriKind.Relative)).Should().BeTrue();
        _ = IntegrationsUiHelpers.IsLocalOrLanHost(new Uri("http://public.example.com")).Should().BeTrue();
        _ = IntegrationsUiHelpers.IsLocalOrLanHost(new Uri("https://127.0.0.1")).Should().BeTrue();
        _ = IntegrationsUiHelpers.IsLocalOrLanHost(new Uri("https://localhost")).Should().BeTrue();
        _ = IntegrationsUiHelpers.IsLocalOrLanHost(new Uri("https://bot.local")).Should().BeTrue();
        _ = IntegrationsUiHelpers.IsLocalOrLanHost(new Uri("https://bot.lan")).Should().BeTrue();
        _ = IntegrationsUiHelpers.IsLocalOrLanHost(new Uri("https://bot.home.arpa")).Should().BeTrue();
        _ = IntegrationsUiHelpers.IsLocalOrLanHost(new Uri("https://10.0.0.5")).Should().BeTrue();
        _ = IntegrationsUiHelpers.IsLocalOrLanHost(new Uri("https://172.16.0.1")).Should().BeTrue();
        _ = IntegrationsUiHelpers.IsLocalOrLanHost(new Uri("https://192.168.1.10")).Should().BeTrue();
        _ = IntegrationsUiHelpers.IsLocalOrLanHost(new Uri("https://169.254.1.2")).Should().BeTrue();
        _ = IntegrationsUiHelpers.IsLocalOrLanHost(new Uri("https://[fe80::1]")).Should().BeTrue();
        _ = IntegrationsUiHelpers.IsLocalOrLanHost(new Uri("https://[fd00::1]")).Should().BeTrue();
        _ = IntegrationsUiHelpers.IsLocalOrLanHost(new Uri("https://stream.example.com")).Should().BeFalse();

        Guid workspaceId = Guid.CreateVersion7();
        _ = IntegrationsUiHelpers.BuildWebhookUrl(null, workspaceId, " KoFi ").Should().Be($"/api/workspaces/{workspaceId:D}/integrations/webhooks/kofi");
        _ = IntegrationsUiHelpers.BuildWebhookUrl(new Uri("https://panel.example.com:8443/sub"), workspaceId, "tiltify")
            .Should().Be($"https://panel.example.com:8443/api/workspaces/{workspaceId:D}/integrations/webhooks/tiltify");

        _ = (await IntegrationsUiHelpers.ResolveUiStringAsync(null, workspaceId, "k", "fallback")).Should().Be("fallback");
        _ = (await IntegrationsUiHelpers.ResolveUiStringAsync(new StubLocalizer("k"), workspaceId, "k", "fallback")).Should().Be("fallback");
        _ = (await IntegrationsUiHelpers.ResolveUiStringAsync(new StubLocalizer("Localized!"), workspaceId, "k", "fallback")).Should().Be("Localized!");

        string[] allIds =
        [
            "streamlabs", "streamelements", "tipeeestream", "kofi", "patreon", "buymeacoffee",
            "fourthwall", "throne", "tiltify", "donordrive", "justgiving", "streamlabs_charity",
            "mastodon", "bluesky", "threads", "custom_other",
        ];
        foreach (string id in allIds)
        {
            _ = IntegrationsUiHelpers.GetProviderDisplayName(id).Should().NotBeNullOrWhiteSpace();
        }
    }

    #endregion

    #region IntegrationsManagementService

    /// <summary>
    /// Verifies <see cref="IntegrationsManagementService"/> overviews, fallback diagnostics across JustGiving tiers,
    /// Threads health evaluation, secret protection, charity/social saves preserving unrelated Discord keys,
    /// auto-post preview fallback, and synthetic test events.
    /// </summary>
    [Fact]
    [Trait("Member", "GetDiagnosticsSnapshotAsync")]
    public async Task IntegrationsManagementService_OverviewsPersistenceAndSyntheticEvents_CoverAllBranches()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero));
        InMemoryWorkspaceKeyValueStore kv = new();
        RecordingPlatformEventCoordinator coordinator = new();
        WorkspaceIntegrationLedgerService ledger = new(kv);
        StubSecretRedactor redactor = new();
        IDataProtectionProvider dp = new EphemeralDataProtectionProvider();

        // Seed existing Discord content feed JSON with unrelated keys to ensure preservation.
        await kv.SetAsync(
            workspaceId,
            IntegrationsManagementKeys.DiscordSettingsTableName,
            IntegrationsManagementKeys.DiscordContentFeedSectionName,
            IntegrationsManagementKeys.DiscordContentFeedConfigVariable,
            """{"enabled":true,"maxItemsPerPoll":9,"platformChannelIds":{"twitch":"chan-twitch"}}""",
            ct);

        // Minimal service provider (no ICharityIntegrationService, no IOverlayCupService) covers fallback diagnostics.
        using ServiceProvider fallbackSp = new ServiceCollection()
            .AddSingleton<IWorkspaceIntegrationLedgerService>(ledger)
            .AddSingleton<ISecretRedactor>(redactor)
            .AddSingleton<IDataProtectionProvider>(dp)
            .AddSingleton<IPluginStateStore>(new InMemoryPluginStateStore())
            .BuildServiceProvider();
        IntegrationsManagementService fallbackSvc = new(kv, fallbackSp, fakeTime);

        await fallbackSvc.SaveProviderEnabledAsync(workspaceId, IntegrationProviderIds.Mastodon, isEnabled: true, ct);
        _ = (await fallbackSvc.SaveProviderSecretAsync(workspaceId, IntegrationProviderIds.DonorDrive, "x", clearExisting: false, ct)).Should().BeFalse();
        _ = (await fallbackSvc.SaveProviderSecretAsync(workspaceId, IntegrationProviderIds.Mastodon, IntegrationsManagementKeys.SecretMaskPlaceholder, clearExisting: false, ct)).Should().BeFalse();
        _ = (await fallbackSvc.SaveProviderSecretAsync(workspaceId, IntegrationProviderIds.Mastodon, "tok-secret-1", clearExisting: false, ct)).Should().BeTrue();
        _ = redactor.Registered.Should().Contain("tok-secret-1");
        _ = (await fallbackSvc.SaveProviderSecretAsync(workspaceId, IntegrationProviderIds.Mastodon, null, clearExisting: true, ct)).Should().BeTrue();

        await fallbackSvc.SaveAggregatorDeduplicationAsync(workspaceId, new AggregatorDeduplicationConfig { AllowRelayedTwitchEvents = true }, ct);

        // Invalid custom DonorDrive URL throws ArgumentException.
        Func<Task> badDd = async () => _ = await fallbackSvc.SaveCharitySettingsAsync(workspaceId, new CharityProviderSettings(), "http://127.0.0.1/", ct);
        _ = await badDd.Should().ThrowAsync<ArgumentException>();

        // Valid custom DonorDrive URL saves and triggers Standard/Partner fallback daily limits.
        _ = await fallbackSvc.SaveCharitySettingsAsync(
            workspaceId,
            new CharityProviderSettings { JustGivingTier = JustGivingApiTiers.Standard, DonorDrivePollIntervalSeconds = 5, StreamlabsCharityTeamSlug = "team-a" },
            "https://www.extra-life.org",
            ct);

        await ledger.SetLastTipAsync(workspaceId, new TipLedgerEntry { DonorName = "Pat", Amount = 15m, Currency = "USD" }, ct);
        await ledger.SetLastCharityDonationAsync(workspaceId, new CharityDonationLedgerEntry { DonorName = "Sam", Amount = 25m, Currency = "USD" }, ct);

        TipsOverviewModel tipsOverview = await fallbackSvc.GetTipsOverviewAsync(workspaceId, new Uri("https://127.0.0.1:5001"), ct);
        _ = tipsOverview.Providers.Should().HaveCount(8);
        _ = tipsOverview.RequiresHttpsGuidance.Should().BeTrue();
        _ = tipsOverview.LastTip!.DonorName.Should().Be("Pat");

        CharityOverviewModel charityOverview = await fallbackSvc.GetCharityOverviewAsync(workspaceId, new Uri("https://panel.example.com"), ct);
        _ = charityOverview.Diagnostics!.JustGiving.DailyLimit.Should().Be(25_000);
        _ = charityOverview.RequiresHttpsGuidance.Should().BeFalse();

        _ = await fallbackSvc.SaveCharitySettingsAsync(
            workspaceId,
            new CharityProviderSettings { JustGivingTier = JustGivingApiTiers.Partner, DonorDrivePresetId = DonorDriveTenantPresets.All[0].Id },
            donorDriveTenantUrlInput: null,
            ct);
        _ = (await fallbackSvc.GetCharityOverviewAsync(workspaceId, null, ct)).Diagnostics!.JustGiving.DailyLimit.Should().Be(500_000);

        // SaveSocialSettingsAsync updates Threads expiry metadata and preserves unrelated Discord keys.
        _ = await fallbackSvc.SaveSocialSettingsAsync(
            workspaceId,
            SocialWorkspaceConfig.CreateDefault(),
            new SocialProviderMetadata
            {
                BlueskyAuthMode = "app_password",
                ThreadsIsPrivateProfile = true,
                ThreadsTokenExpiresAtUtc = fakeTime.GetUtcNow().AddDays(2),
                ThreadsPermissionGrantExpiresAtUtc = fakeTime.GetUtcNow().AddDays(-1),
            },
            new DiscordSocialRoutingConfig
            {
                Enabled = true,
                MastodonChannelId = "m-chan",
                BlueskyPostsChannelId = "b-posts",
            },
            ct);

        SocialOverviewModel socialOverview = await fallbackSvc.GetSocialOverviewAsync(workspaceId, ct);
        _ = socialOverview.ThreadsHealth!.NeedsTokenRefresh.Should().BeTrue();
        _ = socialOverview.ThreadsHealth.NeedsManualPrivateProfileReauth.Should().BeTrue();
        _ = socialOverview.ThreadsHealth.DaysUntilTokenExpiry.Should().Be(2);
        _ = socialOverview.ThreadsHealth.DaysUntilPrivateReauth.Should().Be(0);

        string mergedDiscordJson = (await kv.GetStringAsync(
            workspaceId,
            IntegrationsManagementKeys.DiscordSettingsTableName,
            IntegrationsManagementKeys.DiscordContentFeedSectionName,
            IntegrationsManagementKeys.DiscordContentFeedConfigVariable,
            null,
            ct))!;
        JsonObject mergedRoot = JsonNode.Parse(mergedDiscordJson)!.AsObject();
        _ = mergedRoot["maxItemsPerPoll"]!.GetValue<int>().Should().Be(9);
        _ = mergedRoot["platformChannelIds"]!["twitch"]!.GetValue<string>().Should().Be("chan-twitch");
        _ = mergedRoot["platformChannelIds"]!["mastodon"]!.GetValue<string>().Should().Be("m-chan");

        IntegrationsDiagnosticsSnapshot snap = await fallbackSvc.GetDiagnosticsSnapshotAsync(workspaceId, ct);
        _ = snap.LastTipSummary.Should().Contain("Pat");
        _ = snap.LastCharitySummary.Should().Contain("Sam");
        _ = snap.ThreadsHealth!.NeedsTokenRefresh.Should().BeTrue();

        // PreviewSocialAutoPostAsync fallback path.
        IReadOnlyList<SocialAutoPostPreviewItem> previews = await fallbackSvc.PreviewSocialAutoPostAsync(
            workspaceId,
            "Live: {title} | {game} | {uptime} | {stream_url}",
            "Boss Rush",
            "Action",
            TimeSpan.FromMinutes(90),
            new Uri("https://stream.example.com/live"),
            ct);
        _ = previews.Should().HaveCount(3);
        _ = previews[0].RenderedText.Should().Contain("Boss Rush");

        // SendSyntheticTestEventAsync without coordinator returns dropped.
        SyntheticTestEventResult noCoord = await fallbackSvc.SendSyntheticTestEventAsync(workspaceId, new SyntheticTestEventRequest { EventKind = "tip" }, ct);
        _ = noCoord.WasDropped.Should().BeTrue();

        // SendSyntheticTestEventAsync with coordinator covers all kinds, surprise gift masking, and missing overlay helper.
        using ServiceProvider coordSp = new ServiceCollection()
            .AddSingleton<IPlatformEventCoordinator>(coordinator)
            .BuildServiceProvider();
        IntegrationsManagementService coordSvc = new(kv, coordSp, fakeTime);

        string[] kinds = ["tip", "membership", "charity", "merch", "wishlist", "social_mention"];
        foreach (string kind in kinds)
        {
            SyntheticTestEventResult res = await coordSvc.SendSyntheticTestEventAsync(
                workspaceId,
                new SyntheticTestEventRequest
                {
                    EventKind = kind,
                    ActorName = "Tester",
                    Amount = 10m,
                    CurrencyCode = "USD",
                    MessageText = "Hi",
                    ItemName = "Secret Item",
                    IsSurpriseGift = string.Equals(kind, "wishlist", StringComparison.Ordinal),
                    TriggerOverlayCup = string.Equals(kind, "tip", StringComparison.Ordinal),
                    OverlayCupSlug = "main-cup",
                },
                ct);
            _ = res.Accepted.Should().BeTrue();
        }

        _ = coordinator.Events.Should().Contain(static e => e.EventType == "wishlist" && e.Metadata![IntegrationMetadataKeys.ItemName] == WorkspaceIntegrationLedgerService.SurpriseGiftMask);
    }

    #endregion

    #region SocialContentFeedProviders

    /// <summary>
    /// Verifies <see cref="MastodonContentFeedProvider"/>, <see cref="BlueskyContentFeedProvider"/>,
    /// and <see cref="ThreadsContentFeedProvider"/> guards, empty results, and Discord sanitization.
    /// </summary>
    [Fact]
    [Trait("Member", "GetLatestItemsAsync")]
    public async Task SocialContentFeedProviders_GetLatestItemsAsync_SanitizesAndHandlesGuards()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();

        Action nullCtor = () => _ = new MastodonContentFeedProvider(null!);
        _ = nullCtor.Should().Throw<ArgumentNullException>();

        StubPollerService emptyPoller = new([]);
        MastodonContentFeedProvider emptyMastodon = new(emptyPoller);
        _ = (await emptyMastodon.GetLatestItemsAsync(Guid.Empty, 5, ct)).Should().BeEmpty();
        _ = (await emptyMastodon.GetLatestItemsAsync(workspaceId, 0, ct)).Should().BeEmpty();
        _ = (await emptyMastodon.GetLatestItemsAsync(workspaceId, 5, ct)).Should().BeEmpty();

        DateTimeOffset now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
        StubPollerService populatedPoller = new(
        [
            new SocialPendingFeedItem(IntegrationProviderIds.Bluesky, "posts", "b1", "@everyone Hello!", new Uri("https://bsky.app/p/1"), now, AuthorName: "@here Bob"),
            new SocialPendingFeedItem(IntegrationProviderIds.Threads, "mentions", "t1", "Mention text", new Uri("https://threads.net/p/1"), now, AuthorName: null),
        ]);

        IReadOnlyList<PlatformContentFeedItem> bskyItems = await new BlueskyContentFeedProvider(populatedPoller).GetLatestItemsAsync(workspaceId, 5, ct);
        PlatformContentFeedItem bsky = bskyItems.Should().ContainSingle().Which;
        _ = bsky.Title.Should().NotContain("@everyone");
        _ = bsky.AuthorName.Should().NotContain("@here");

        IReadOnlyList<PlatformContentFeedItem> threadsItems = await new ThreadsContentFeedProvider(populatedPoller).GetLatestItemsAsync(workspaceId, 5, ct);
        _ = threadsItems.Should().ContainSingle().Which.AuthorName.Should().BeNull();
    }

    #endregion

    #region SocialBuiltInCommandHandlers

    /// <summary>
    /// Verifies <see cref="SocialBuiltInCommandHandlerBase"/> across <c>lastpost</c>, <c>lastmention</c>,
    /// <c>lastrepost</c>, <c>register</c>, <c>unregister</c>, and unknown subcommand usage replies.
    /// </summary>
    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task SocialBuiltInCommandHandlers_AllSubCommands_ProduceExpectedReplies()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero));
        InMemoryWorkspaceKeyValueStore kv = new();
        WorkspaceIntegrationLedgerService ledger = new(kv);
        StubRepostRewardService reposts = new();

        await ledger.SetLatestSocialByActivityAsync(workspaceId, "mention", new SocialLedgerEntry
        {
            PlatformId = IntegrationProviderIds.Bluesky,
            Text = "Hey @streamer",
            Url = new Uri("https://bsky.app/m/1"),
        }, ct);
        await ledger.SetLatestSocialByActivityAsync(workspaceId, "repost", new SocialLedgerEntry
        {
            PlatformId = IntegrationProviderIds.Mastodon,
            Text = "Boosted!",
            Url = new Uri("https://mastodon.social/r/1"),
        }, ct);

        SocialBuiltInCommandHandler social = new(ledger, reposts);
        MastodonBuiltInCommandHandler mastodon = new(ledger, reposts);
        BlueskyBuiltInCommandHandler bluesky = new(ledger, reposts);
        ThreadsBuiltInCommandHandler threads = new(ledger, reposts);

        List<string> replies = [];
        RecordingChatDispatcher chatDispatcher = new(replies);
        BuiltInCommandContext MakeCtx(string trigger, params string[] args)
        {
            replies.Clear();
            return new BuiltInCommandContext(
                new FakeCommandInvocation(workspaceId, trigger, args),
                $"integrations.{trigger}",
                trigger,
                isSubCommandInvocation: false,
                args,
                string.Join(' ', args),
                new PlatformUserIdentity("twitch", "u1", "viewer", PlatformUserDesignations.None),
                chatDispatcher);
        }

        // Unknown subcommand -> usage message for both aggregate and fixed-platform commands.
        await social.ExecuteAsync(MakeCtx("social", "wat"), ct);
        _ = replies.Should().ContainSingle().Which.Should().StartWith("Usage: !social");
        await mastodon.ExecuteAsync(MakeCtx("mastodon", "wat"), ct);
        _ = replies.Should().ContainSingle().Which.Should().StartWith("Usage: !mastodon");

        // lastmention: matching platform, mismatched platform, empty.
        await bluesky.ExecuteAsync(MakeCtx("bluesky", "lastmention"), ct);
        _ = replies.Should().ContainSingle().Which.Should().Contain("Latest Bluesky mention");
        await mastodon.ExecuteAsync(MakeCtx("mastodon", "lastmention"), ct);
        _ = replies.Should().ContainSingle().Which.Should().Contain("No recent Mastodon mention");

        // lastrepost: Threads unsupported, Mastodon hit, Bluesky miss.
        await threads.ExecuteAsync(MakeCtx("threads", "lastrepost"), ct);
        _ = replies.Should().ContainSingle().Which.Should().Contain("does not support repost");
        await mastodon.ExecuteAsync(MakeCtx("mastodon", "lastrepost"), ct);
        _ = replies.Should().ContainSingle().Which.Should().Contain("Latest Mastodon repost");
        await bluesky.ExecuteAsync(MakeCtx("bluesky", "lastrepost"), ct);
        _ = replies.Should().ContainSingle().Which.Should().Contain("No recent Bluesky repost");

        // register/unregister missing args, success, and failure.
        await social.ExecuteAsync(MakeCtx("social", "register"), ct);
        _ = replies.Should().ContainSingle().Which.Should().Contain("Usage: !social register");
        await mastodon.ExecuteAsync(MakeCtx("mastodon", "register"), ct);
        _ = replies.Should().ContainSingle().Which.Should().Contain("Usage: !mastodon register");
        await mastodon.ExecuteAsync(MakeCtx("mastodon", "register", "@ok"), ct);
        _ = replies.Should().ContainSingle().Which.Should().Contain("Linked your Mastodon");
        reposts.ShouldFailRegister = true;
        await mastodon.ExecuteAsync(MakeCtx("mastodon", "register", "@bad"), ct);
        _ = replies.Should().ContainSingle().Which.Should().Contain("bad-handle");

        await social.ExecuteAsync(MakeCtx("social", "unregister"), ct);
        _ = replies.Should().ContainSingle().Which.Should().Contain("Usage: !social unregister");
        await mastodon.ExecuteAsync(MakeCtx("mastodon", "unregister"), ct);
        _ = replies.Should().ContainSingle().Which.Should().Contain("Unlinked your Mastodon");
        reposts.UnregisterReturns = false;
        await mastodon.ExecuteAsync(MakeCtx("mastodon", "unregister"), ct);
        _ = replies.Should().ContainSingle().Which.Should().Contain("No Mastodon account was linked");
    }

    #endregion

    #region SocialAutoPostService

    /// <summary>
    /// Verifies <see cref="SocialAutoPostService"/> platform event routing, metadata aliasing,
    /// HTTP URI validation, thumbnail acceptance/rejection, and failing publish isolation.
    /// </summary>
    [Fact]
    [Trait("Member", "HandlePlatformEventAsync")]
    public async Task SocialAutoPostService_EventsLinkCardsAndFailures_CoversAllBranches()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero));
        InMemoryWorkspaceKeyValueStore kv = new();
        SocialWorkspaceConfigStore configStore = new(kv);

        _ = await configStore.SaveConfigAsync(workspaceId, new SocialWorkspaceConfig
        {
            Platforms = new Dictionary<string, SocialPlatformSettings>
            {
                [IntegrationProviderIds.Mastodon] = new() { Enabled = true, LinkedAccountId = "m1" },
            },
            AutoPost = new SocialAutoPostSettings
            {
                GoLiveEnabled = true,
                GameChangeEnabled = true,
                PeriodicWhileLiveEnabled = true,
                IncludeLinkCard = true,
                LinkCardThumbnailUrl = new Uri("https://cdn.example.com/thumb.png"),
                LinkCardTitle = "Custom Card",
                LinkCardDescription = "Custom Desc",
            },
        }, ct);

        StubSingleSocialPlatform platform = new(IntegrationProviderIds.Mastodon);
        StubSingleResolver resolver = new(platform);
        StubPollerService poller = new([]);
        StubBytesHttpClient bytesClient = new(new SafeExternalHttpBytesResponse(200, [1, 2, 3], IsNotModified: false, ETag: null, ContentType: "image/png", Headers: new Dictionary<string, IReadOnlyList<string>>()));
        using SocialAutoPostService sut = new(kv, configStore, resolver, poller, bytesClient, fakeTime);

        // Null / empty workspace / unknown event are safe no-ops.
        await sut.HandlePlatformEventAsync(null!, ct);
        await sut.HandlePlatformEventAsync(new NormalizedPlatformEvent(Guid.Empty, "twitch", PlatformEventOrigin.Primary, "c", "l", "m0", "stream.online"), ct);
        await sut.HandlePlatformEventAsync(new NormalizedPlatformEvent(workspaceId, "twitch", PlatformEventOrigin.Primary, "c", "l", "m1", "other.evt"), ct);

        // stream.online with valid thumbnail and metadata alias.
        await sut.HandlePlatformEventAsync(new NormalizedPlatformEvent(
            workspaceId,
            "twitch",
            PlatformEventOrigin.Primary,
            "c",
            "l",
            "m2",
            "core.stream.online",
            Metadata: new Dictionary<string, string>
            {
                ["title"] = "Opening Stream",
                ["categoryName"] = "Indie",
                ["streamUrl"] = "https://stream.example.com/live",
            }), ct);
        _ = platform.Published.Should().ContainSingle();
        _ = platform.Published[0].Card!.ThumbnailUrl.Should().Be(new Uri("https://cdn.example.com/thumb.png"));

        // Non-HTTP URI in metadata is ignored; rejected thumbnail omits ThumbnailUrl but still publishes.
        bytesClient.Response = new SafeExternalHttpBytesResponse(404, [], IsNotModified: false, ETag: null, ContentType: null, Headers: new Dictionary<string, IReadOnlyList<string>>(), ErrorMessage: "Not Found");
        await sut.HandlePlatformEventAsync(new NormalizedPlatformEvent(
            workspaceId,
            "twitch",
            PlatformEventOrigin.Primary,
            "c",
            "l",
            "m3",
            "channel.update",
            Metadata: new Dictionary<string, string>
            {
                ["category"] = "Puzzle",
                ["stream_url"] = "javascript:alert(1)",
            }), ct);
        _ = platform.Published.Should().HaveCount(2);
        _ = platform.Published[1].Card!.ThumbnailUrl.Should().BeNull();

        // Failing publish is isolated and counted as failed.
        platform.ThrowOnPost = true;
        fakeTime.Advance(TimeSpan.FromHours(4));
        SocialAutoPostDispatchResult periodicRes = await sut.ProcessPeriodicTickAsync(workspaceId, ct);
        _ = periodicRes.FailedCount.Should().Be(1);

        // Offline resets state cleanly.
        await sut.HandlePlatformEventAsync(new NormalizedPlatformEvent(workspaceId, "twitch", PlatformEventOrigin.Primary, "c", "l", "m4", "stream.offline"), ct);
        SocialAutoPostDispatchResult offlineTick = await sut.ProcessPeriodicTickAsync(workspaceId, ct);
        _ = offlineTick.SkippedReason.Should().Contain("offline");
    }

    #endregion

    #region SocialPollerHostedService

    /// <summary>
    /// Verifies <see cref="SocialPollerHostedService"/> event forwarding, periodic polling ticks,
    /// exception isolation across poll and auto-post phases, and clean shutdown disposal.
    /// </summary>
    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task SocialPollerHostedService_TickAndEventForwarding_IsolatesErrorsAndDisposesCleanly()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        TimerTrackingFakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero));
        StubPollerService poller = new([]) { ThrowOnPoll = true, TrackedWorkspaces = [workspaceId] };
        StubAutoPostService autoPost = new() { ThrowOnPeriodic = true };
        FakeEventBus eventBus = new();

        using SocialPollerHostedService hosted = new(poller, autoPost, eventBus, fakeTime);
        await hosted.StartAsync(ct);

        await eventBus.PublishAsync(new NormalizedPlatformEvent(Guid.Empty, "twitch", PlatformEventOrigin.Primary, "c", "l", "m0", "stream.online"), ct);
        await eventBus.PublishAsync(new NormalizedPlatformEvent(workspaceId, "twitch", PlatformEventOrigin.Primary, "c", "l", "m1", "stream.online"), ct);
        _ = autoPost.HandledEvents.Should().ContainSingle();

        await fakeTime.TimerCreatedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        fakeTime.Advance(SocialWorkspaceDefaults.SharedPollTickInterval);
        await poller.PollCalledTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        await autoPost.PeriodicCalledTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

        await hosted.StopAsync(ct);
        hosted.Dispose();
    }

    #endregion

    #region CharityIntegrationService

    /// <summary>
    /// Verifies <see cref="CharityIntegrationService"/> DonorDrive sub-resource pollers, throttling,
    /// HTTP errors, JustGiving 429/403/500 paths, Streamlabs Charity throttling/fallback,
    /// and missing coordinator handling.
    /// </summary>
    [Fact]
    [Trait("Member", "PollDonorDriveParticipantAsync")]
    public async Task CharityIntegrationService_DonorDriveJustGivingAndStreamlabs_CoversUncoveredPaths()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero));
        InMemoryWorkspaceKeyValueStore kv = new();
        RecordingPlatformEventCoordinator coordinator = new();

        int statusCode = 200;
        string body = "{}";
        Dictionary<string, IReadOnlyList<string>> respHeaders = [];
        RecordingHttpClient http = new(req => new SafeExternalHttpResponse(statusCode, body, respHeaders, new Uri(req.Url)));
        CharityIntegrationService sut = new(kv, http, coordinator, timeProvider: fakeTime);

        _ = await sut.ValidateAndSaveDonorDriveTenantAsync(workspaceId, "https://www.extra-life.org", ct);

        // Participant, incentives, milestones, donors, team donations, event donations.
        body = """{"participantID":1,"displayName":"P1","sumDonations":100}""";
        _ = (await sut.PollDonorDriveParticipantAsync(workspaceId, 1, cancellationToken: ct)).Data!.DisplayName.Should().Be("P1");

        // Throttled repeat poll throws InvalidOperationException.
        Func<Task> throttledAct = async () => _ = await sut.PollDonorDriveParticipantAsync(workspaceId, 1, cancellationToken: ct);
        _ = await throttledAct.Should().ThrowAsync<InvalidOperationException>().WithMessage("*minimum polling interval*");

        body = """[{"incentiveID":"inc1","description":"Hat","amount":10}]""";
        _ = (await sut.PollDonorDriveIncentivesAsync(workspaceId, 1, cancellationToken: ct)).Data.Should().HaveCount(1);

        body = """[{"milestoneID":"ms1","description":"Goal","fundraisingGoal":50,"isComplete":true}]""";
        _ = (await sut.PollDonorDriveMilestonesAsync(workspaceId, 1, cancellationToken: ct)).Data.Should().HaveCount(1);

        body = """[{"displayName":"DonorA","sumDonations":20}]""";
        _ = (await sut.PollDonorDriveDonorsAsync(workspaceId, 1, cancellationToken: ct)).Data.Should().HaveCount(1);

        body = """[{"donationID":"td1","teamID":9,"displayName":"TeamD","amount":5}]""";
        _ = (await sut.PollDonorDriveTeamDonationsAsync(workspaceId, 9, cancellationToken: ct)).Data.Should().HaveCount(1);

        body = """[{"donationID":"ed1","eventID":7,"displayName":"EventD","amount":8}]""";
        _ = (await sut.PollDonorDriveEventDonationsAsync(workspaceId, 7, cancellationToken: ct)).Data.Should().HaveCount(1);

        // DonorDrive HTTP 500 error.
        fakeTime.Advance(TimeSpan.FromSeconds(20));
        statusCode = 500;
        Func<Task> dd500 = async () => _ = await sut.PollDonorDriveParticipantAsync(workspaceId, 1, cancellationToken: ct);
        _ = await dd500.Should().ThrowAsync<HttpRequestException>();

        // JustGiving 429 and 403 paths.
        statusCode = 429;
        respHeaders = new Dictionary<string, IReadOnlyList<string>> { ["Retry-After"] = ["5"] };
        Func<Task> jg429 = async () => _ = await sut.PollJustGivingFundraisingPageAsync(workspaceId, "tok", "sub-key", "mypage", JustGivingApiTiers.Free, ct);
        _ = await jg429.Should().ThrowAsync<HttpRequestException>();

        fakeTime.Advance(TimeSpan.FromSeconds(10));
        statusCode = 403;
        Func<Task> jg403 = async () => _ = await sut.PollJustGivingFundraisingPageAsync(workspaceId, "tok", "sub-key", "mypage", JustGivingApiTiers.Free, ct);
        _ = await jg403.Should().ThrowAsync<HttpRequestException>();

        // Subsequent JustGiving call is blocked by quota governor until reset.
        Func<Task> jgBlocked = async () => _ = await sut.PollJustGivingFundraisingPageAsync(workspaceId, "tok", "sub-key", "mypage", JustGivingApiTiers.Free, ct);
        _ = await jgBlocked.Should().ThrowAsync<InvalidOperationException>();

        // Streamlabs Charity throttle, 404 fallback, and 500 error.
        statusCode = 404;
        respHeaders = [];
        StreamlabsCharityPollResult<IReadOnlyList<StreamlabsCharityPolledDonation>> sc404 = await sut.PollStreamlabsCharityTeamDonationsAsync(workspaceId, "team-1", ct);
        _ = sc404.FallbackToSocketOnly.Should().BeTrue();

        StreamlabsCharityPollResult<IReadOnlyList<StreamlabsCharityPolledDonation>> scThrottled = await sut.PollStreamlabsCharityTeamDonationsAsync(workspaceId, "team-1", ct);
        _ = scThrottled.IsThrottled.Should().BeTrue();

        fakeTime.Advance(TimeSpan.FromSeconds(35));
        statusCode = 502;
        StreamlabsCharityPollResult<IReadOnlyList<StreamlabsCharityPolledDonation>> sc502 = await sut.PollStreamlabsCharityTeamDonationsAsync(workspaceId, "team-1", ct);
        _ = sc502.IsEndpointUnavailable.Should().BeTrue();

        CharityWorkspaceDiagnostics diag = await sut.GetDiagnosticsAsync(workspaceId, ct);
        _ = diag.StreamlabsCharity.FallbackToSocketOnly.Should().BeTrue();
        _ = diag.DonorDrive.TotalPolls.Should().BeGreaterThanOrEqualTo(7);
    }

    #endregion

    /// <summary>
    /// Simple in-memory <see cref="ISecretVault"/> test double.
    /// </summary>
    private sealed class InMemorySecretVault : ISecretVault
    {
        /// <summary>Stored secrets keyed by workspace and key name.</summary>
        private readonly Dictionary<(Guid, string), string> _values = [];

        /// <summary>Stores a secret value in memory.</summary>
        /// <param name="workspaceId">Workspace identifier.</param>
        /// <param name="key">Secret key name.</param>
        /// <param name="value">Secret plaintext value.</param>
        public void Set(Guid workspaceId, string key, string value) => this._values[(workspaceId, key)] = value;

        /// <inheritdoc/>
        public ValueTask<string?> GetSecretValueAsync(Guid workspaceId, string key, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._values.GetValueOrDefault((workspaceId, key)));
        public ValueTask SetSecretAsync(Guid workspaceId, string secretName, string plaintextValue, IReadOnlyCollection<string> allowedHostPatterns, DateTimeOffset? expiresAtUtc = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public ValueTask<bool> DeleteSecretAsync(Guid workspaceId, string secretName, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public ValueTask<IReadOnlyList<WorkspaceSecretMetadata>> GetSecretsMetadataAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public ValueTask UpdateSecretPolicyAsync(Guid workspaceId, string secretName, IReadOnlyCollection<string> allowedHostPatterns, DateTimeOffset? expiresAtUtc = null, string? newPlaintextValue = null, bool broadcasterConfirmed = false, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public ValueTask<SecretResolutionResult> ResolveForHostAsync(Guid workspaceId, string secretName, Uri targetUri, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    /// <summary>
    /// Stub <see cref="IHttpClientFactory"/> returning a pooled <see cref="HttpClient"/> without outbound calls.
    /// </summary>
    private sealed class StubHttpClientFactory : IHttpClientFactory
    {
        /// <summary>Shared client instance.</summary>
        private static readonly HttpClient _client = new();

        /// <inheritdoc/>
        public HttpClient CreateClient(string name) => _client;
    }

    /// <summary>
    /// Stub <see cref="IStreamActionsLocalizer"/> returning a fixed string.
    /// </summary>
    /// <param name="fixedValue">Fixed response value.</param>
    private sealed class StubLocalizer(string fixedValue) : IStreamActionsLocalizer
    {
        /// <inheritdoc/>
        public LocalizedString this[string name] => new(name, fixedValue, resourceNotFound: false);

        /// <inheritdoc/>
        public LocalizedString this[string name, params object[] arguments] => new(name, fixedValue, resourceNotFound: false);

        /// <inheritdoc/>
        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];

        /// <inheritdoc/>
        public ValueTask<string?> GetStringAsync(Guid workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<string?>(fixedValue);

        /// <inheritdoc/>
        public ValueTask<string> GetUiStringAsync(Guid? workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(fixedValue);

        /// <inheritdoc/>
        public ValueTask<string?> GetResponseTemplateAsync(Guid workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<string?>(fixedValue);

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
    /// Simple recording <see cref="ISecretRedactor"/>.
    /// </summary>
    private sealed class StubSecretRedactor : ISecretRedactor
    {
        /// <summary>Gets all registered secret values.</summary>
        public List<string> Registered { get; } = [];

        /// <inheritdoc/>
        public void RegisterSecret(string? secretValue)
        {
            if (!string.IsNullOrWhiteSpace(secretValue))
            {
                this.Registered.Add(secretValue);
            }
        }

        /// <inheritdoc/>
        public string Redact(string? input) => input ?? string.Empty;
    }

    /// <summary>
    /// In-memory <see cref="IPluginStateStore"/> for testing provider enablement.
    /// </summary>
    private sealed class InMemoryPluginStateStore : IPluginStateStore
    {
        /// <summary>Stored workspace plugin states.</summary>
        private readonly Dictionary<(Guid, string), PluginWorkspaceState> _states = [];

        /// <inheritdoc/>
        public ValueTask<PluginWorkspaceState?> GetStateAsync(Guid workspaceId, string pluginId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._states.GetValueOrDefault((workspaceId, pluginId)));

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PluginWorkspaceState>> GetStatesForWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PluginWorkspaceState>>([.. this._states.Where(k => k.Key.Item1 == workspaceId).Select(static k => k.Value)]);

        /// <inheritdoc/>
        public ValueTask SetEnabledAsync(Guid workspaceId, string pluginId, bool isEnabled, CancellationToken cancellationToken = default)
        {
            this._states[(workspaceId, pluginId)] = new PluginWorkspaceState(workspaceId, pluginId, isEnabled, DateTimeOffset.UtcNow);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<bool> IsEnabledForWorkspaceAsync(Guid workspaceId, string pluginId, bool defaultEnabled = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._states.TryGetValue((workspaceId, pluginId), out PluginWorkspaceState? state) ? state.IsEnabled : defaultEnabled);
    }

    /// <summary>
    /// Stub <see cref="ISocialPollerService"/> returning preconfigured pending feed items and optionally throwing on poll.
    /// </summary>
    /// <param name="pendingItems">Items returned from <see cref="GetPendingFeedItemsAsync"/>.</param>
    private sealed class StubPollerService(IReadOnlyList<SocialPendingFeedItem> pendingItems) : ISocialPollerService
    {
        /// <summary>Gets or sets tracked workspaces.</summary>
        public IReadOnlyList<Guid> TrackedWorkspaces { get; set; } = [];

        /// <summary>Gets or sets a value indicating whether <see cref="PollWorkspaceOnceAsync"/> throws.</summary>
        public bool ThrowOnPoll { get; set; }

        /// <summary>Gets signaled when <see cref="PollWorkspaceOnceAsync"/> is invoked.</summary>
        public TaskCompletionSource PollCalledTcs { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <inheritdoc/>
        public void TrackWorkspace(Guid workspaceId)
        {
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Guid>> GetTrackedWorkspacesAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.TrackedWorkspaces);

        /// <inheritdoc/>
        public ValueTask<SocialPollCycleResult> PollWorkspaceOnceAsync(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            _ = this.PollCalledTcs.TrySetResult();
            return this.ThrowOnPoll
                ? throw new InvalidOperationException("poll-boom")
                : ValueTask.FromResult(new SocialPollCycleResult(workspaceId, 0, 0, 0, 0, 0, 0, 0));
        }

        /// <inheritdoc/>
        public ValueTask RegisterOwnPostAsync(Guid workspaceId, string platformId, string postId, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<SocialPendingFeedItem>> GetPendingFeedItemsAsync(Guid workspaceId, string platformId, int maxResults = 5, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<SocialPendingFeedItem>>([.. pendingItems.Where(i => string.Equals(i.PlatformId, platformId, StringComparison.OrdinalIgnoreCase)).Take(maxResults)]);
    }

    /// <summary>
    /// Stub <see cref="ISocialRepostRewardService"/> for built-in command handler testing.
    /// </summary>
    private sealed class StubRepostRewardService : ISocialRepostRewardService
    {
        /// <summary>Gets or sets a value indicating whether registration fails.</summary>
        public bool ShouldFailRegister { get; set; }

        /// <summary>Gets or sets the return value for unregistration.</summary>
        public bool UnregisterReturns { get; set; } = true;

        /// <inheritdoc/>
        public ValueTask<SocialHandleRegistrationResult> RegisterViewerHandleAsync(
            Guid workspaceId,
            string platformId,
            string viewerUserId,
            string viewerDisplayName,
            string handle,
            string? viewerPlatformId = null,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.ShouldFailRegister
                ? new SocialHandleRegistrationResult(false, ErrorMessage: "bad-handle")
                : new SocialHandleRegistrationResult(true, new SocialRegisteredHandle { PlatformId = platformId, Handle = handle }));

        /// <inheritdoc/>
        public ValueTask<bool> UnregisterViewerHandleAsync(Guid workspaceId, string platformId, string viewerUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.UnregisterReturns);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<SocialRegisteredHandle>> ListRegisteredHandlesAsync(Guid workspaceId, string? platformId = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<SocialRegisteredHandle>>([]);

        /// <inheritdoc/>
        public ValueTask<SocialRepostRewardOutcome> ProcessRepostsAsync(Guid workspaceId, string platformId, IReadOnlyList<SocialItem> reposts, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new SocialRepostRewardOutcome(0, 0, 0, 0, 0));
    }

    /// <summary>
    /// Minimal <see cref="ICommandInvocation"/> for social command handler tests.
    /// </summary>
    /// <param name="workspaceId">Workspace identifier.</param>
    /// <param name="trigger">Command trigger.</param>
    /// <param name="args">Command arguments.</param>
    private sealed class FakeCommandInvocation(Guid workspaceId, string trigger, IReadOnlyList<string> args) : ICommandInvocation
    {
        /// <inheritdoc/>
        public string Prefix => "!";

        /// <inheritdoc/>
        public string Trigger => trigger;

        /// <inheritdoc/>
        public IReadOnlyList<string> Arguments => args;

        /// <inheritdoc/>
        public string RawArguments => string.Join(' ', args);

        /// <inheritdoc/>
        public Guid WorkspaceId => workspaceId;

        /// <inheritdoc/>
        public string PlatformId => "twitch";

        /// <inheritdoc/>
        public string MessageId => "msg-1";

        /// <inheritdoc/>
        public IChatUser Sender { get; } = new ChatUser("twitch", "u1", "viewer", "Viewer", PlatformUserDesignations.None);

        /// <inheritdoc/>
        public string RawText => $"!{trigger} {this.RawArguments}";

        /// <inheritdoc/>
        public DateTimeOffset ReceivedAtUtc => DateTimeOffset.UnixEpoch;
    }

    /// <summary>
    /// Minimal fake <see cref="ISocialPlatform"/> supporting configurable post failures.
    /// </summary>
    /// <param name="id">Platform identifier.</param>
    private sealed class StubSingleSocialPlatform(string id) : ISocialPlatform
    {
        /// <summary>Gets published posts and link cards.</summary>
        public List<(string Text, SocialLinkCard? Card)> Published { get; } = [];

        /// <summary>Gets or sets a value indicating whether <see cref="CreatePostAsync"/> throws.</summary>
        public bool ThrowOnPost { get; set; }

        /// <inheritdoc/>
        public string Id => id;

        /// <inheritdoc/>
        public string DisplayName => id;

        /// <inheritdoc/>
        public bool IsConfigured => true;

        /// <inheritdoc/>
        public string? AccountName => id;

        /// <inheritdoc/>
        public Uri? ProfileUrl => new($"https://example.social/{id}");

        /// <inheritdoc/>
        public IReadOnlySet<SocialPollType> SupportedPollTypes { get; } = new HashSet<SocialPollType>([SocialPollType.Posts]);

        /// <inheritdoc/>
        public bool SupportsRepostRewards => false;

        /// <inheritdoc/>
        public Task<SocialFetchResult> FetchAsync(SocialPollType pollType, string? cursor = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SocialFetchResult { Succeeded = true, Items = [] });

        /// <inheritdoc/>
        public Task<SocialPostResult> CreatePostAsync(string text, SocialLinkCard? linkCard = null, CancellationToken cancellationToken = default)
        {
            if (this.ThrowOnPost)
            {
                throw new InvalidOperationException("publish-boom");
            }

            this.Published.Add((text, linkCard));
            return Task.FromResult(new SocialPostResult { Succeeded = true, PostId = $"p-{this.Published.Count}" });
        }

        /// <inheritdoc/>
        public Task<string?> ResolveAccountIdAsync(string handle, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(null);
    }

    /// <summary>
    /// Minimal <see cref="ISocialWorkspacePlatformResolver"/> returning one configured platform.
    /// </summary>
    /// <param name="platform">Configured platform instance.</param>
    private sealed class StubSingleResolver(ISocialPlatform platform) : ISocialWorkspacePlatformResolver
    {
        /// <inheritdoc/>
        public ValueTask<ISocialPlatform?> ResolvePlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<ISocialPlatform?>(string.Equals(platformId, platform.Id, StringComparison.OrdinalIgnoreCase) ? platform : null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<ISocialPlatform>> ResolveConfiguredPlatformsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<ISocialPlatform>>([platform]);
    }

    /// <summary>
    /// Stub <see cref="ISafeExternalHttpClient"/> returning a configurable binary response.
    /// </summary>
    /// <param name="response">Initial response.</param>
    private sealed class StubBytesHttpClient(SafeExternalHttpBytesResponse response) : ISafeExternalHttpClient
    {
        /// <summary>Gets or sets the binary response returned on send.</summary>
        public SafeExternalHttpBytesResponse Response { get; set; } = response;

        /// <inheritdoc/>
        public ValueTask<SafeExternalHttpResponse> SendAsync(SafeExternalHttpRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<SafeExternalHttpBytesResponse> SendBytesAsync(SafeExternalHttpRequest request, long maxResponseBytes, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxResponseBytes);
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(this.Response);
        }
    }

    /// <summary>
    /// Simple <see cref="IOutboundChatDispatcher"/> recording outgoing message text.
    /// </summary>
    /// <param name="messages">Target list collecting sent message text.</param>
    private sealed class RecordingChatDispatcher(List<string> messages) : IOutboundChatDispatcher
    {
        /// <inheritdoc/>
        public ValueTask EnqueueAsync(OutboundChatMessage message, CancellationToken cancellationToken = default)
        {
            messages.Add(message.Message);
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// Recording <see cref="ISafeExternalHttpClient"/> for charity integration tests.
    /// </summary>
    /// <param name="handler">Response factory callback.</param>
    private sealed class RecordingHttpClient(Func<SafeExternalHttpRequest, SafeExternalHttpResponse> handler) : ISafeExternalHttpClient
    {
        /// <inheritdoc/>
        public ValueTask<SafeExternalHttpResponse> SendAsync(SafeExternalHttpRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(handler(request));
    }

    /// <summary>
    /// Stub <see cref="ISocialAutoPostService"/> capturing platform events and optionally throwing on periodic ticks.
    /// </summary>
    private sealed class StubAutoPostService : ISocialAutoPostService
    {
        /// <summary>Gets captured platform events.</summary>
        public ConcurrentQueue<NormalizedPlatformEvent> HandledEvents { get; } = new();

        /// <summary>Gets or sets a value indicating whether <see cref="ProcessPeriodicTickAsync"/> throws.</summary>
        public bool ThrowOnPeriodic { get; set; }

        /// <summary>Gets signaled when <see cref="ProcessPeriodicTickAsync"/> is called.</summary>
        public TaskCompletionSource PeriodicCalledTcs { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <inheritdoc/>
        public string RenderTemplate(string postTemplate, string? title, string? game, TimeSpan? uptime, Uri? streamUrl) => postTemplate;

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<SocialAutoPostPreviewItem>> PreviewAutoPostAsync(Guid workspaceId, string? postTemplate, string? title, string? game, TimeSpan? uptime, Uri? streamUrl, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<SocialAutoPostPreviewItem>>([]);

        /// <inheritdoc/>
        public ValueTask<SocialLinkCardFetchResult> FetchThumbnailBytesAsync(Guid workspaceId, Uri thumbnailUri, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new SocialLinkCardFetchResult(false, []));

        /// <inheritdoc/>
        public ValueTask HandlePlatformEventAsync(NormalizedPlatformEvent platformEvent, CancellationToken cancellationToken = default)
        {
            this.HandledEvents.Enqueue(platformEvent);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<SocialAutoPostDispatchResult> HandleStreamOnlineAsync(Guid workspaceId, string? title, string? game, Uri? streamUrl, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new SocialAutoPostDispatchResult("go_live", 0, 0));

        /// <inheritdoc/>
        public ValueTask<SocialAutoPostDispatchResult> HandleChannelUpdateAsync(Guid workspaceId, string? title, string? game, Uri? streamUrl, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new SocialAutoPostDispatchResult("game_change", 0, 0));

        /// <inheritdoc/>
        public ValueTask HandleStreamOfflineAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<SocialAutoPostDispatchResult> ProcessPeriodicTickAsync(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            _ = this.PeriodicCalledTcs.TrySetResult();
            return this.ThrowOnPeriodic
                ? throw new InvalidOperationException("periodic-boom")
                : ValueTask.FromResult(new SocialAutoPostDispatchResult("periodic", 0, 0));
        }
    }

    /// <summary>
    /// Simple synchronous <see cref="IEventBus"/> for hosted service tests.
    /// </summary>
    private sealed class FakeEventBus : IEventBus
    {
        /// <summary>Registered handlers by event type.</summary>
        private readonly Dictionary<Type, List<Delegate>> _handlers = [];

        /// <inheritdoc/>
        public IDisposable Subscribe<TEvent>(Func<TEvent, CancellationToken, ValueTask> handler) where TEvent : class
        {
            if (!this._handlers.TryGetValue(typeof(TEvent), out List<Delegate>? list))
            {
                list = [];
                this._handlers[typeof(TEvent)] = list;
            }

            list.Add(handler);
            return new Subscription(() => list.Remove(handler));
        }

        /// <inheritdoc/>
        public async ValueTask PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken = default) where TEvent : class
        {
            if (!this._handlers.TryGetValue(typeof(TEvent), out List<Delegate>? list))
            {
                return;
            }

            foreach (Func<TEvent, CancellationToken, ValueTask> handler in list.ToArray().Cast<Func<TEvent, CancellationToken, ValueTask>>())
            {
                await handler(@event, cancellationToken);
            }
        }

        /// <summary>Subscription removal token.</summary>
        /// <param name="onDispose">Removal action.</param>
        private sealed class Subscription(Action onDispose) : IDisposable
        {
            /// <inheritdoc/>
            public void Dispose() => onDispose();
        }
    }

    /// <summary>
    /// <see cref="FakeTimeProvider"/> signaling when its periodic timer is created.
    /// </summary>
    /// <param name="start">Initial UTC timestamp.</param>
    private sealed class TimerTrackingFakeTimeProvider(DateTimeOffset start) : FakeTimeProvider(start)
    {
        /// <summary>Gets signaled once the first timer is created.</summary>
        public TaskCompletionSource TimerCreatedTcs { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <inheritdoc/>
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            ITimer timer = base.CreateTimer(callback, state, dueTime, period);
            _ = this.TimerCreatedTcs.TrySetResult();
            return timer;
        }
    }
}
