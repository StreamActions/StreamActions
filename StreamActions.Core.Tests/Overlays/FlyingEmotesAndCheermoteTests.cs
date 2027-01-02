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
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Actions;
using StreamActions.Core.Commands;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Http;
using StreamActions.Core.Overlays;
using StreamActions.Core.Permissions;
using StreamActions.Core.Security;
using StreamActions.Core.Templates;
using StreamActions.Core.Tests.Commands;
using System.Collections.Frozen;
using System.Net;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Core.Tests.Overlays;

/// <summary>
/// Comprehensive tests for Flying Emotes (<see cref="FrankerFaceZEmoteProvider"/>, <see cref="BetterTtvEmoteProvider"/>,
/// <see cref="SevenTvEmoteProvider"/>, <see cref="EmoteCatalogService"/>, <see cref="HybridCache"/>,
/// <see cref="FrozenDictionary{TKey, TValue}"/>, operator filters, flood caps, CSS validation),
/// <see cref="TwitchCheermoteHelper"/>, <see cref="CupCommandHandler"/>,
/// and <c>overlay.cup_drop</c> / <c>overlay.cup_clear</c> Action Blocks.
/// </summary>
public sealed class FlyingEmotesAndCheermoteTests
{
    #region EmoteCatalogService

    /// <summary>
    /// Verifies Kestrel-backed <see cref="FrankerFaceZEmoteProvider"/> and <see cref="BetterTtvEmoteProvider"/> fetches
    /// via <see cref="SafeExternalHttpClient"/>, <see cref="HybridCache"/> caching, <see cref="FrozenDictionary{TKey, TValue}"/>
    /// token matching, Twitch native fragments, animated/static URL selection, and CSS class regex validation.
    /// </summary>
    [Fact]
    [Trait("Member", "MatchEmotesAsync")]
    public async Task EmoteCatalogServiceFetchesFfzAndBttvViaSafeHttpClientCachesInHybridCacheAndMatchesTokens()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        int ffzGlobalHits = 0;
        int ffzChannelHits = 0;
        int bttvGlobalHits = 0;
        int bttvChannelHits = 0;

        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        _ = builder.Logging.ClearProviders();
        _ = builder.WebHost.UseKestrel(static opt => opt.Listen(IPAddress.Loopback, 0));
        await using WebApplication app = builder.Build();

        _ = app.MapGet("/v1/set/global", () =>
        {
            _ = Interlocked.Increment(ref ffzGlobalHits);
            return Results.Content(
                """
                {
                  "default_sets": [3],
                  "sets": {
                    "3": {
                      "emoticons": [
                        {
                          "id": 1001,
                          "name": "CatBag",
                          "urls": { "1": "//cdn.frankerfacez.com/emote/1001/1", "4": "//cdn.frankerfacez.com/emote/1001/4" }
                        }
                      ]
                    }
                  }
                }
                """,
                "application/json");
        });

        _ = app.MapGet("/v1/room/id/12345", () =>
        {
            _ = Interlocked.Increment(ref ffzChannelHits);
            return Results.Content(
                """
                {
                  "room": { "set": 77 },
                  "sets": {
                    "77": {
                      "emoticons": [
                        {
                          "id": 2002,
                          "name": "catJAM",
                          "urls": { "4": "https://cdn.frankerfacez.com/emote/2002/4" },
                          "animated": { "4": "https://cdn.frankerfacez.com/emote/2002/animated/4" }
                        }
                      ]
                    }
                  }
                }
                """,
                "application/json");
        });

        _ = app.MapGet("/3/cached/emotes/global", () =>
        {
            _ = Interlocked.Increment(ref bttvGlobalHits);
            return Results.Content(
                """
                [
                  { "id": "bttv-g1", "code": "SourPls", "imageType": "gif", "animated": true }
                ]
                """,
                "application/json");
        });

        _ = app.MapGet("/3/cached/users/twitch/12345", () =>
        {
            _ = Interlocked.Increment(ref bttvChannelHits);
            return Results.Content(
                """
                {
                  "channelEmotes": [
                    { "id": "bttv-c1", "code": "OMEGALUL", "imageType": "png", "animated": false }
                  ],
                  "sharedEmotes": [
                    { "id": "bttv-s1", "code": "KEKW", "imageType": "png", "animated": false }
                  ]
                }
                """,
                "application/json");
        });

        await app.StartAsync(ct);
        string boundAddress = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        int port = new Uri(boundAddress).Port;

        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero));
        using SafeExternalHttpClient safeHttp = new(
            new SecretRedactor(),
            fakeTime,
            NullLogger<SafeExternalHttpClient>.Instance,
            secretVault: null,
            resolveHostAddressesAsync: static (_, _) => ValueTask.FromResult(new[] { IPAddress.Parse("93.184.216.34") }),
            rewriteTestEndPoint: _ => new IPEndPoint(IPAddress.Loopback, port));

        IOptions<EmoteProviderEndpointOptions> endpointOptions = Options.Create(new EmoteProviderEndpointOptions
        {
            FrankerFaceZBaseUri = new Uri("http://mock.frankerfacez.test"),
            BetterTtvBaseUri = new Uri("http://mock.betterttv.test"),
            CacheDuration = TimeSpan.FromMinutes(10),
        });

        ServiceCollection services = new();
        _ = services.AddHybridCache();
        await using ServiceProvider provider = services.BuildServiceProvider();
        HybridCache hybridCache = provider.GetRequiredService<HybridCache>();

        FrankerFaceZEmoteProvider ffzProvider = new(safeHttp, endpointOptions);
        BetterTtvEmoteProvider bttvProvider = new(safeHttp, endpointOptions);
        EmoteCatalogService catalog = new([ffzProvider, bttvProvider], hybridCache, endpointOptions, fakeTime);

        NativeChatEmoteFragment twitchKappa = new(
            EmoteId: "25",
            Code: "Kappa",
            ImageUrl: new Uri("https://static-cdn.jtvnw.net/emoticons/v2/25/animated/dark/3.0"),
            IsAnimated: true,
            StaticImageUrl: new Uri("https://static-cdn.jtvnw.net/emoticons/v2/25/static/dark/3.0"),
            IsGlobal: true,
            PlatformId: "twitch");

        FlyingEmotesFilterOptions filterOptions = new()
        {
            EnabledProviders = ["twitch", "ffz", "bttv"],
            Scope = EmoteScopeFilter.GlobalAndChannel,
            MaxEmotesPerMessage = 10,
            MinSizePx = 48,
            MaxSizePx = 48,
            PreferAnimated = true,
            EmoteCssClassMap = new Dictionary<string, string>
            {
                ["catJAM"] = "emote-party_1",
                ["OMEGALUL"] = "bad; color: red",
                ["Kappa"] = "123invalid",
            },
        };

        EmoteMatchResult first = await catalog.MatchEmotesAsync(
            new EmoteMatchRequest(
                WorkspaceId: workspaceId,
                PlatformId: "twitch",
                ChannelId: "12345",
                MessageText: "Kappa hello catJAM OMEGALUL CatBag SourPls",
                SenderUserId: "viewer-1",
                NativeFragments: [twitchKappa],
                Options: filterOptions),
            ct);

        _ = first.IsCooldownBlocked.Should().BeFalse();
        _ = first.Particles.Select(static p => p.Code).Should().Equal("Kappa", "catJAM", "OMEGALUL", "CatBag", "SourPls");
        _ = first.Particles[0].SelectedImageUrl.AbsoluteUri.Should().Contain("/animated/");
        _ = first.Particles[0].CssClass.Should().BeNull();
        _ = first.Particles[1].CssClass.Should().Be("emote-party_1");
        _ = first.Particles[1].SelectedImageUrl.AbsoluteUri.Should().Be("https://cdn.frankerfacez.com/emote/2002/animated/4");
        _ = first.Particles[2].CssClass.Should().BeNull();
        _ = first.Particles[3].SelectedImageUrl.AbsoluteUri.Should().Be("https://cdn.frankerfacez.com/emote/1001/4");
        _ = first.Particles[4].SelectedImageUrl.AbsoluteUri.Should().Be("https://cdn.betterttv.net/emote/bttv-g1/3x");

        // Second call must hit HybridCache / FrozenDictionary with zero additional HTTP calls.
        EmoteMatchResult second = await catalog.MatchEmotesAsync(
            new EmoteMatchRequest(
                WorkspaceId: workspaceId,
                PlatformId: "twitch",
                ChannelId: "12345",
                MessageText: "catJAM SourPls",
                SenderUserId: "viewer-2",
                Options: filterOptions with { PreferAnimated = false }),
            ct);

        _ = ffzGlobalHits.Should().Be(1);
        _ = ffzChannelHits.Should().Be(1);
        _ = bttvGlobalHits.Should().Be(1);
        _ = bttvChannelHits.Should().Be(1);

        // PreferAnimated = false selects StaticImageUrl.
        _ = second.Particles[0].SelectedImageUrl.AbsoluteUri.Should().Be("https://cdn.frankerfacez.com/emote/2002/4");
        _ = second.Particles[0].IsAnimated.Should().BeFalse();
        _ = second.Particles[1].SelectedImageUrl.AbsoluteUri.Should().Be("https://cdn.betterttv.net/emote/bttv-g1/static/3x");
        _ = second.Particles[1].IsAnimated.Should().BeFalse();

        // Lookup dictionary is FrozenDictionary.
        FrozenDictionary<string, IReadOnlyList<EmoteDescriptor>> frozenLookup = await catalog.GetChannelLookupAsync(workspaceId, "12345", null, ct);
        _ = frozenLookup.Should().ContainKey("catJAM");
        _ = frozenLookup.Should().ContainKey("KEKW");
    }

    /// <summary>
    /// Verifies operator filters (provider selection, global/channel scope, allowlist/denylist,
    /// <c>MaxEmotesPerMessage</c>, per-user cooldown via <see cref="FakeTimeProvider"/>, and CSS class validation).
    /// </summary>
    [Fact]
    [Trait("Member", "MatchEmotesAsync")]
    public async Task EmoteCatalogServiceEnforcesOperatorFiltersFloodCapsAndPerUserCooldown()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 20, 14, 0, 0, TimeSpan.Zero));

        StubEmoteProvider ffzStub = new(
            "ffz",
            globalEmotes:
            [
                new EmoteDescriptor("ffz-g1", "GlobalFfz", "ffz", new Uri("https://cdn.frankerfacez.com/1"), IsGlobal: true),
            ],
            channelEmotes:
            [
                new EmoteDescriptor("ffz-c1", "ChanFfz", "ffz", new Uri("https://cdn.frankerfacez.com/2"), IsGlobal: false),
            ]);

        StubEmoteProvider bttvStub = new(
            "bttv",
            globalEmotes:
            [
                new EmoteDescriptor("bttv-g1", "GlobalBttv", "bttv", new Uri("https://cdn.betterttv.net/1"), IsGlobal: true),
            ],
            channelEmotes:
            [
                new EmoteDescriptor("bttv-c1", "ChanBttv", "bttv", new Uri("https://cdn.betterttv.net/2"), IsGlobal: false),
                new EmoteDescriptor("bttv-c2", "BlockedEmote", "bttv", new Uri("https://cdn.betterttv.net/3"), IsGlobal: false),
            ]);

        ServiceCollection services = new();
        _ = services.AddHybridCache();
        await using ServiceProvider provider = services.BuildServiceProvider();
        EmoteCatalogService catalog = new(
            [ffzStub, bttvStub],
            provider.GetRequiredService<HybridCache>(),
            timeProvider: fakeTime);

        // Provider filter: FFZ disabled -> only BTTV matches; Scope GlobalOnly -> only GlobalBttv.
        EmoteMatchResult globalBttvOnly = await catalog.MatchEmotesAsync(
            new EmoteMatchRequest(
                workspaceId,
                "twitch",
                "ch1",
                "GlobalFfz ChanFfz GlobalBttv ChanBttv",
                Options: new FlyingEmotesFilterOptions
                {
                    EnabledProviders = ["bttv"],
                    Scope = EmoteScopeFilter.GlobalOnly,
                }),
            ct);
        _ = globalBttvOnly.Particles.Select(static p => p.Code).Should().Equal("GlobalBttv");

        // Scope ChannelOnly + Denylist + Allowlist + MaxEmotesPerMessage = 2.
        EmoteMatchResult filteredChannel = await catalog.MatchEmotesAsync(
            new EmoteMatchRequest(
                workspaceId,
                "twitch",
                "ch1",
                "GlobalFfz ChanFfz ChanBttv BlockedEmote ChanFfz",
                SenderUserId: "user-99",
                Options: new FlyingEmotesFilterOptions
                {
                    EnabledProviders = ["ffz", "bttv"],
                    Scope = EmoteScopeFilter.ChannelOnly,
                    Allowlist = ["ChanFfz", "bttv-c1", "BlockedEmote"],
                    Denylist = ["BlockedEmote"],
                    MaxEmotesPerMessage = 2,
                    PerUserCooldownSeconds = 10,
                }),
            ct);

        _ = filteredChannel.IsCooldownBlocked.Should().BeFalse();
        _ = filteredChannel.Particles.Select(static p => p.Code).Should().Equal("ChanFfz", "ChanBttv");

        // Immediate second message from same user is blocked by 10s cooldown.
        fakeTime.Advance(TimeSpan.FromSeconds(5));
        EmoteMatchResult blocked = await catalog.MatchEmotesAsync(
            new EmoteMatchRequest(
                workspaceId,
                "twitch",
                "ch1",
                "ChanFfz",
                SenderUserId: "user-99",
                Options: new FlyingEmotesFilterOptions
                {
                    EnabledProviders = ["ffz"],
                    PerUserCooldownSeconds = 10,
                }),
            ct);
        _ = blocked.IsCooldownBlocked.Should().BeTrue();
        _ = blocked.Particles.Should().BeEmpty();

        // After cooldown expires, user can trigger again.
        fakeTime.Advance(TimeSpan.FromSeconds(5));
        EmoteMatchResult unblocked = await catalog.MatchEmotesAsync(
            new EmoteMatchRequest(
                workspaceId,
                "twitch",
                "ch1",
                "ChanFfz",
                SenderUserId: "user-99",
                Options: new FlyingEmotesFilterOptions
                {
                    EnabledProviders = ["ffz"],
                    PerUserCooldownSeconds = 10,
                }),
            ct);
        _ = unblocked.IsCooldownBlocked.Should().BeFalse();
        _ = unblocked.Particles.Should().ContainSingle(static p => p.Code == "ChanFfz");

        // CSS regex validation checks.
        _ = catalog.ValidateCssClassName("valid_emote-1").Should().Be("valid_emote-1");
        _ = catalog.ValidateCssClassName("_spin").Should().Be("_spin");
        _ = catalog.ValidateCssClassName("1starts-with-digit").Should().BeNull();
        _ = catalog.ValidateCssClassName("bad;background:url(x)").Should().BeNull();
    }

    /// <summary>
    /// Verifies Kestrel-backed <see cref="SevenTvEmoteProvider"/> integration with <see cref="EmoteCatalogService"/>,
    /// including protocol-relative <c>cdn.7tv.app</c> normalization, untrusted host filtering, 404 channel fallback,
    /// <see cref="HybridCache"/> caching, <see cref="FrozenDictionary{TKey, TValue}"/> token matching,
    /// <c>PreferAnimated = false</c> static asset selection, and <c>EnabledProviders</c> filtering with <c>7tv</c>.
    /// </summary>
    [Fact]
    [Trait("Member", "MatchEmotesAsync")]
    public async Task SevenTvEmoteProviderFetchesGlobalAndChannelEmotesFiltersUntrustedHostsAndIntegratesWithCatalog()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        int sevenTvGlobalHits = 0;
        int sevenTvChannelHits = 0;

        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        _ = builder.Logging.ClearProviders();
        _ = builder.WebHost.UseKestrel(static opt => opt.Listen(IPAddress.Loopback, 0));
        await using WebApplication app = builder.Build();

        _ = app.MapGet("/v3/emote-sets/global", () =>
        {
            _ = Interlocked.Increment(ref sevenTvGlobalHits);
            return Results.Content(
                """
                {
                  "id": "global",
                  "emotes": [
                    {
                      "id": "7tv-g1",
                      "name": "EZ",
                      "data": {
                        "id": "7tv-g1",
                        "name": "EZ",
                        "animated": false,
                        "host": {
                          "url": "//cdn.7tv.app/emote/7tv-g1",
                          "files": [
                            { "name": "1x.webp", "format": "WEBP" },
                            { "name": "3x.webp", "format": "WEBP" }
                          ]
                        }
                      }
                    },
                    {
                      "id": "7tv-evil",
                      "name": "EvilEmote",
                      "data": {
                        "id": "7tv-evil",
                        "name": "EvilEmote",
                        "animated": false,
                        "host": {
                          "url": "//evil.example/emote/7tv-evil",
                          "files": [
                            { "name": "3x.webp", "format": "WEBP" }
                          ]
                        }
                      }
                    }
                  ]
                }
                """,
                "application/json");
        });

        _ = app.MapGet("/v3/users/twitch/12345", () =>
        {
            _ = Interlocked.Increment(ref sevenTvChannelHits);
            return Results.Content(
                """
                {
                  "id": "user-12345",
                  "emote_set": {
                    "id": "set-12345",
                    "emotes": [
                      {
                        "id": "7tv-c1",
                        "name": "CATJAM",
                        "data": {
                          "id": "7tv-c1",
                          "name": "CATJAM",
                          "animated": true,
                          "host": {
                            "url": "//cdn.7tv.app/emote/7tv-c1",
                            "files": [
                              { "name": "2x.webp", "static_name": "2x_static.webp", "format": "WEBP" },
                              { "name": "3x.webp", "static_name": "3x_static.webp", "format": "WEBP" }
                            ]
                          }
                        }
                      }
                    ]
                  }
                }
                """,
                "application/json");
        });

        _ = app.MapGet("/v3/users/twitch/missing404", () => Results.NotFound());

        await app.StartAsync(ct);
        string boundAddress = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        int port = new Uri(boundAddress).Port;

        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero));
        using SafeExternalHttpClient safeHttp = new(
            new SecretRedactor(),
            fakeTime,
            NullLogger<SafeExternalHttpClient>.Instance,
            secretVault: null,
            resolveHostAddressesAsync: static (_, _) => ValueTask.FromResult(new[] { IPAddress.Parse("93.184.216.34") }),
            rewriteTestEndPoint: _ => new IPEndPoint(IPAddress.Loopback, port));

        IOptions<EmoteProviderEndpointOptions> endpointOptions = Options.Create(new EmoteProviderEndpointOptions
        {
            SevenTvBaseUri = new Uri("http://mock.seventv.test"),
            CacheDuration = TimeSpan.FromMinutes(10),
        });

        ServiceCollection services = new();
        _ = services.AddHybridCache();
        await using ServiceProvider provider = services.BuildServiceProvider();
        HybridCache hybridCache = provider.GetRequiredService<HybridCache>();

        SevenTvEmoteProvider sevenTvProvider = new(safeHttp, endpointOptions);
        EmoteCatalogService catalog = new([sevenTvProvider], hybridCache, endpointOptions, fakeTime);

        // Default options include "7tv" and default SevenTvBaseUri is https://7tv.io.
        _ = new FlyingEmotesFilterOptions().EnabledProviders.Should().Contain("7tv");
        _ = new EmoteProviderEndpointOptions().SevenTvBaseUri.Should().Be(new Uri("https://7tv.io"));
        _ = sevenTvProvider.PlatformId.Should().Be("7tv");

        // 404 channel returns empty list gracefully without throwing.
        IReadOnlyList<EmoteDescriptor> missingChannelEmotes = await sevenTvProvider.GetChannelEmotesAsync(workspaceId, "missing404", ct);
        _ = missingChannelEmotes.Should().BeEmpty();

        FlyingEmotesFilterOptions defaultOptions = new()
        {
            MinSizePx = 48,
            MaxSizePx = 48,
            PreferAnimated = true,
        };

        EmoteMatchResult animatedMatch = await catalog.MatchEmotesAsync(
            new EmoteMatchRequest(
                WorkspaceId: workspaceId,
                PlatformId: "twitch",
                ChannelId: "12345",
                MessageText: "EZ CATJAM EvilEmote",
                SenderUserId: "viewer-1",
                Options: defaultOptions),
            ct);

        _ = animatedMatch.Particles.Select(static p => p.Code).Should().Equal("EZ", "CATJAM");
        _ = animatedMatch.Particles[0].PlatformId.Should().Be("7tv");
        _ = animatedMatch.Particles[0].SelectedImageUrl.AbsoluteUri.Should().Be("https://cdn.7tv.app/emote/7tv-g1/3x.webp");
        _ = animatedMatch.Particles[1].SelectedImageUrl.AbsoluteUri.Should().Be("https://cdn.7tv.app/emote/7tv-c1/3x.webp");
        _ = animatedMatch.Particles[1].IsAnimated.Should().BeTrue();

        // Second call hits HybridCache / FrozenDictionary with PreferAnimated = false selecting 3x_static.webp.
        EmoteMatchResult staticMatch = await catalog.MatchEmotesAsync(
            new EmoteMatchRequest(
                WorkspaceId: workspaceId,
                PlatformId: "twitch",
                ChannelId: "12345",
                MessageText: "CATJAM",
                SenderUserId: "viewer-2",
                Options: defaultOptions with { PreferAnimated = false }),
            ct);

        _ = sevenTvGlobalHits.Should().Be(1);
        _ = sevenTvChannelHits.Should().Be(1);
        _ = staticMatch.Particles.Should().ContainSingle();
        _ = staticMatch.Particles[0].SelectedImageUrl.AbsoluteUri.Should().Be("https://cdn.7tv.app/emote/7tv-c1/3x_static.webp");
        _ = staticMatch.Particles[0].IsAnimated.Should().BeFalse();

        // FrozenDictionary lookup excludes untrusted host emotes and includes valid ones.
        FrozenDictionary<string, IReadOnlyList<EmoteDescriptor>> frozenLookup = await catalog.GetChannelLookupAsync(workspaceId, "12345", ["7tv"], ct);
        _ = frozenLookup.Should().ContainKey("CATJAM");
        _ = frozenLookup.Should().ContainKey("EZ");
        _ = frozenLookup.Should().NotContainKey("EvilEmote");

        // Excluding "7tv" from EnabledProviders filters out 7TV emotes.
        EmoteMatchResult disabledMatch = await catalog.MatchEmotesAsync(
            new EmoteMatchRequest(
                WorkspaceId: workspaceId,
                PlatformId: "twitch",
                ChannelId: "12345",
                MessageText: "EZ CATJAM",
                SenderUserId: "viewer-3",
                Options: defaultOptions with { EnabledProviders = ["twitch", "ffz", "bttv"] }),
            ct);
        _ = disabledMatch.Particles.Should().BeEmpty();
    }

    #endregion EmoteCatalogService

    #region TwitchCheermoteHelper

    /// <summary>
    /// Verifies cheermote token decomposition (<see cref="CupCheermoteSpawnMode.PerCheermoteFragment"/> vs
    /// <see cref="CupCheermoteSpawnMode.DenominationBreakdown"/>), light/dark theme keys, <c>MaxTokensPerDrop</c> cap,
    /// and <see cref="IOverlayCupIconRegistry"/> caching.
    /// </summary>
    [Fact]
    [Trait("Member", "BuildCheermoteTokens")]
    public void TwitchCheermoteHelperResolvesFragmentsAndDenominationsWithThemeKeysAndCap()
    {
        OverlayCupIconRegistry registry = new();
        List<CheermoteTierDescriptor> tiers =
        [
            new(1, new Uri("https://static-cdn.jtvnw.net/bits/light/static/gray/4.png"), "#979797"),
            new(100, new Uri("https://static-cdn.jtvnw.net/bits/light/static/purple/4.png"), "#9c3ee8"),
            new(1000, new Uri("https://static-cdn.jtvnw.net/bits/light/static/green/4.png"), "#1db2a5"),
            new(5000, new Uri("https://static-cdn.jtvnw.net/bits/light/static/blue/4.png"), "#0099fe"),
            new(10000, new Uri("https://static-cdn.jtvnw.net/bits/light/static/red/4.png"), "#f43021"),
        ];

        // DenominationBreakdown for 1205 bits => 1x 1000, 2x 100, 5x 1 (8 tokens).
        IReadOnlyList<CupTokenVisual> breakdown = TwitchCheermoteHelper.BuildCheermoteTokens(
            prefix: "Cheer",
            theme: "light",
            tiers: tiers,
            spawnMode: CupCheermoteSpawnMode.DenominationBreakdown,
            fragments: null,
            totalBits: 1205,
            iconRegistry: registry,
            maxTokensPerDrop: 50);

        _ = breakdown.Should().HaveCount(8);
        _ = breakdown[0].ProviderIconKey.Should().Be("twitch:cheer:1000:light");
        _ = breakdown[1].ProviderIconKey.Should().Be("twitch:cheer:100:light");
        _ = breakdown[2].ProviderIconKey.Should().Be("twitch:cheer:100:light");
        _ = breakdown[3].ProviderIconKey.Should().Be("twitch:cheer:1:light");

        _ = registry.TryResolveIcon("twitch:cheer:1000:light", out string? resolved1000).Should().BeTrue();
        _ = resolved1000.Should().Be("https://static-cdn.jtvnw.net/bits/light/static/green/4.png");

        // Capped by MaxTokensPerDrop = 4.
        IReadOnlyList<CupTokenVisual> capped = TwitchCheermoteHelper.BuildCheermoteTokens(
            prefix: "Cheer",
            theme: "light",
            tiers: tiers,
            spawnMode: CupCheermoteSpawnMode.DenominationBreakdown,
            fragments: null,
            totalBits: 1205,
            iconRegistry: registry,
            maxTokensPerDrop: 4);
        _ = capped.Should().HaveCount(4);

        // PerCheermoteFragment spawns 1 token per fragment.
        IReadOnlyList<CupTokenVisual> perFragment = TwitchCheermoteHelper.BuildCheermoteTokens(
            prefix: "Cheer",
            theme: "dark",
            tiers: tiers,
            spawnMode: CupCheermoteSpawnMode.PerCheermoteFragment,
            fragments: [new("Cheer", 500), new("Cheer", 1500)],
            totalBits: 2000,
            iconRegistry: registry,
            maxTokensPerDrop: 50);
        _ = perFragment.Should().HaveCount(2);
        _ = perFragment[0].ProviderIconKey.Should().Be("twitch:cheer:100:dark");
        _ = perFragment[1].ProviderIconKey.Should().Be("twitch:cheer:1000:dark");
    }

    #endregion TwitchCheermoteHelper

    #region CupCommandAndActionBlocks

    /// <summary>
    /// Verifies <c>!bot cup clear</c> command permissions and cup clearing, plus <c>overlay.cup_drop</c>
    /// and <c>overlay.cup_clear</c> Action Block execution.
    /// </summary>
    [Fact]
    [Trait("Member", "CupCommandAndActions")]
    public async Task CupCommandAndActionBlocksEnforcePermissionsAndClearOrDropCups()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        Guid modGroupId = Guid.NewGuid();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 20, 16, 0, 0, TimeSpan.Zero));
        InMemoryCupServiceStub cupService = new();
        CommandTestHarness.RecordingOutboundChatDispatcher outbound = new();

        ServiceCollection sc = new();
        _ = sc.AddHybridCache();
        _ = sc.AddSingleton<IOverlayCupService>(cupService);
        _ = sc.AddSingleton<TimeProvider>(fakeTime);
        await using ServiceProvider sp = sc.BuildServiceProvider();

        CommandTestHarness.InMemoryPermissionStore permStore = new();
        permStore.Workspaces[workspaceId] = new Workspace
        {
            Id = workspaceId,
            OwnerUserId = Guid.NewGuid(),
            Name = "Cup Test Workspace",
            PrimaryPlatformId = "twitch",
        };
        permStore.WorkspaceGroups[modGroupId] = new PermissionGroup
        {
            Id = modGroupId,
            WorkspaceId = workspaceId,
            Name = "Moderators",
            MappedPlatformDesignation = "Moderator",
        };
        permStore.Grants.Add(new PermissionGrant
        {
            Id = Guid.NewGuid(),
            GroupId = modGroupId,
            PermissionKey = BuiltInPermissionKeys.UiOverlaysEdit,
            State = PermissionState.Allow,
        });
        permStore.Grants.Add(new PermissionGrant
        {
            Id = Guid.NewGuid(),
            GroupId = modGroupId,
            PermissionKey = BuiltInPermissionKeys.ActionOverlayCupDrop,
            State = PermissionState.Allow,
        });
        permStore.Grants.Add(new PermissionGrant
        {
            Id = Guid.NewGuid(),
            GroupId = modGroupId,
            PermissionKey = BuiltInPermissionKeys.ActionOverlayCupClear,
            State = PermissionState.Allow,
        });

        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        PermissionService permissionService = new(permStore, new PermissionRegistry(), sp.GetRequiredService<HybridCache>(), eventBus);
        TagRegistry tagRegistry = new(CoreTagRegistryFactory.CreateDefaultHandlers());
        ActionBlockCatalog catalog = new(
            CoreActionBlockCatalogFactory.CreateDefaultActions(),
            CoreActionBlockCatalogFactory.CreateDefaultTriggers(),
            [new CoreActionBlockPredicateProvider()]);

        _ = catalog.GetAction("overlay.cup_drop").Should().NotBeNull();
        _ = catalog.GetAction("overlay.cup_clear").Should().NotBeNull();

        ActionFlowRunner flowRunner = new(
            new InMemoryActionBlockStore(),
            catalog,
            tagRegistry,
            new RuntimeExecutionTracker(),
            permissionService,
            outbound,
            scopeFactory: sp.GetRequiredService<IServiceScopeFactory>(),
            timeProvider: fakeTime);

        WorkspaceActionBlockTask dropTask = new()
        {
            Id = Guid.NewGuid(),
            WorkspaceId = workspaceId,
            Name = "DropBits",
            IsEnabled = true,
            Blocks =
            [
                new PlatformActionBlock("overlay.cup_drop", new Dictionary<string, string>
                {
                    ["cup_slug"] = "bits",
                    ["provider_icon_key"] = "builtin:coin",
                    ["count"] = "3",
                }),
            ],
        };

        PlatformUserIdentity modIdentity = new("twitch", "mod-1", "moduser", PlatformUserDesignations.Moderator);
        ActionExecutionTrace dropTrace = await flowRunner.ExecuteAsync(
            new ActionExecutionRequest
            {
                WorkspaceId = workspaceId,
                PlatformId = "twitch",
                ChannelId = "ch1",
                ChannelName = "streamer",
                ActorIdentity = modIdentity,
                TaskOverride = dropTask,
            },
            ct);

        _ = dropTrace.Succeeded.Should().BeTrue();
        _ = cupService.Cups["bits"].ActiveTokens.Should().HaveCount(3);

        // Viewer without ui.overlays.edit / ui.overlays.panic cannot clear via !bot cup clear.
        CupCommandHandler cupHandler = new(permissionService, cupService);
        BuiltInCommandRegistry registry = new([cupHandler]);
        using CommandAstCache astCache = new(tagRegistry);
        CommandCooldownTracker cooldownTracker = new(fakeTime);
        using CommandDispatcher dispatcher = new(
            registry,
            astCache,
            cooldownTracker,
            tagRegistry,
            timeProvider: fakeTime,
            scopeFactory: sp.GetRequiredService<IServiceScopeFactory>(),
            serviceProvider: sp,
            commandRepository: new EmptyCommandRepo(),
            outboundDispatcher: outbound);

        ChatCommand viewerCmd = CommandTestHarness.CreateChatCommand(
            "bot",
            ["cup", "clear", "bits"],
            "cup clear bits",
            userId: "viewer-1",
            designations: PlatformUserDesignations.None,
            workspaceId: workspaceId);

        CommandDispatchResult viewerResult = await dispatcher.DispatchAsync(viewerCmd, ct);
        _ = viewerResult.Status.Should().Be(CommandDispatchStatus.PermissionDenied);
        _ = cupService.Cups["bits"].ActiveTokens.Should().HaveCount(3);

        // Moderator with ui.overlays.edit clears cup via !bot cup clear bits.
        ChatCommand modCmd = CommandTestHarness.CreateChatCommand(
            "bot",
            ["cup", "clear", "bits"],
            "cup clear bits",
            userId: "mod-1",
            designations: PlatformUserDesignations.Moderator,
            workspaceId: workspaceId);

        CommandDispatchResult modResult = await dispatcher.DispatchAsync(modCmd, ct);
        _ = modResult.Executed.Should().BeTrue();
        _ = cupService.Cups["bits"].ActiveTokens.Should().BeEmpty();

        // Re-drop then clear via overlay.cup_clear Action Block.
        _ = await cupService.DropTokensAsync(new CupDropRequest(workspaceId, "bits", [new CupTokenVisual(ProviderIconKey: "builtin:star")]), ct);
        _ = cupService.Cups["bits"].ActiveTokens.Should().HaveCount(1);

        WorkspaceActionBlockTask clearTask = new()
        {
            Id = Guid.NewGuid(),
            WorkspaceId = workspaceId,
            Name = "ClearBits",
            IsEnabled = true,
            Blocks =
            [
                new PlatformActionBlock("overlay.cup_clear", new Dictionary<string, string>
                {
                    ["cup_slug"] = "bits",
                }),
            ],
        };

        ActionExecutionTrace clearTrace = await flowRunner.ExecuteAsync(
            new ActionExecutionRequest
            {
                WorkspaceId = workspaceId,
                PlatformId = "twitch",
                ChannelId = "ch1",
                ChannelName = "streamer",
                ActorIdentity = modIdentity,
                TaskOverride = clearTask,
            },
            ct);

        _ = clearTrace.Succeeded.Should().BeTrue();
        _ = cupService.Cups["bits"].ActiveTokens.Should().BeEmpty();
    }

    #endregion CupCommandAndActionBlocks

    private sealed class StubEmoteProvider(
        string platformId,
        IReadOnlyList<EmoteDescriptor> globalEmotes,
        IReadOnlyList<EmoteDescriptor> channelEmotes) : IEmoteProvider
    {
        public string PlatformId => platformId;

        public ValueTask<IReadOnlyList<EmoteDescriptor>> GetChannelEmotesAsync(
            Guid workspaceId,
            string channelId,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(channelEmotes);

        public ValueTask<IReadOnlyList<EmoteDescriptor>> GetGlobalEmotesAsync(
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(globalEmotes);
    }

    private sealed class InMemoryCupServiceStub : IOverlayCupService
    {
        private readonly OverlayCupIconRegistry _icons = new();
        public Dictionary<string, CupStateSnapshot> Cups { get; } = new(StringComparer.OrdinalIgnoreCase);

        public ValueTask<CupDropResult> DropTokensAsync(CupDropRequest request, CancellationToken cancellationToken = default)
        {
            string slug = request.CupSlugOrId.Trim();
            List<CupTokenState> existing = this.Cups.TryGetValue(slug, out CupStateSnapshot? snap)
                ? [.. snap.ActiveTokens]
                : [];
            List<CupTokenState> added = [];
            foreach (CupTokenVisual token in request.Tokens)
            {
                _ = this._icons.TryResolveIcon(token.ProviderIconKey, out string? url);
                CupTokenState state = new(
                    Guid.NewGuid(),
                    token.MediaAssetId,
                    token.ProviderIconKey,
                    url ?? string.Empty,
                    token.Label,
                    token.SizePx ?? 32,
                    token.TintColor,
                    DateTimeOffset.UtcNow);
                added.Add(state);
                existing.Add(state);
            }

            this.Cups[slug] = new CupStateSnapshot(
                Guid.NewGuid(),
                request.WorkspaceId,
                slug,
                null,
                null,
                150,
                50,
                CupOverflowBehavior.SpillOver,
                "pint",
                null,
                null,
                existing.AsReadOnly(),
                DateTimeOffset.UtcNow);

            return ValueTask.FromResult(new CupDropResult(
                true,
                this.Cups[slug].CupId,
                slug,
                added.Count,
                existing.Count,
                request.IsTest,
                DroppedTokens: added.AsReadOnly()));
        }

        public ValueTask<CupStateSnapshot?> GetCupStateAsync(Guid workspaceId, string cupSlugOrId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Cups.GetValueOrDefault(cupSlugOrId.Trim()));

        public ValueTask<IReadOnlyList<CupStateSnapshot>> ListCupsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<CupStateSnapshot>>([.. this.Cups.Values]);

        public ValueTask<CupStateSnapshot> ConfigureCupAsync(CupConfigureRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask<CupStateSnapshot?> ClearCupAsync(Guid workspaceId, string cupSlugOrId, CancellationToken cancellationToken = default)
        {
            string slug = cupSlugOrId.Trim();
            if (!this.Cups.TryGetValue(slug, out CupStateSnapshot? existing))
            {
                return ValueTask.FromResult<CupStateSnapshot?>(null);
            }

            CupStateSnapshot cleared = existing with { ActiveTokens = [], UpdatedAtUtc = DateTimeOffset.UtcNow };
            this.Cups[slug] = cleared;
            return ValueTask.FromResult<CupStateSnapshot?>(cleared);
        }
    }

    /// <summary>
    /// Empty <see cref="ICommandRepository"/> stub for command dispatcher tests.
    /// </summary>
    private sealed class EmptyCommandRepo : ICommandRepository
    {
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<CustomCommand>> GetCommandsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<CustomCommand>>([]);

        /// <inheritdoc/>
        public ValueTask<CustomCommand?> GetByTriggerAsync(Guid workspaceId, string trigger, CancellationToken cancellationToken = default) => ValueTask.FromResult<CustomCommand?>(null);

        /// <inheritdoc/>
        public ValueTask UpsertAsync(CustomCommand command, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask DeleteAsync(Guid workspaceId, Guid commandId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    private sealed class InMemoryActionBlockStore : IActionBlockStore
    {
        public ValueTask<WorkspaceActionBlockTask?> GetTaskByIdAsync(Guid workspaceId, Guid taskId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceActionBlockTask?>(null);
        public ValueTask<WorkspaceActionBlockTask?> GetTaskByNameAsync(Guid workspaceId, string name, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceActionBlockTask?>(null);
        public ValueTask<WorkspaceActionBlockTask> UpsertTaskAsync(WorkspaceActionBlockTask task, CancellationToken cancellationToken = default) => ValueTask.FromResult(task);
        public ValueTask<bool> DeleteTaskAsync(Guid workspaceId, Guid taskId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
        public ValueTask<WorkspaceActionBlockProfile?> GetProfileByIdAsync(Guid workspaceId, Guid profileId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceActionBlockProfile?>(null);
        public ValueTask<WorkspaceActionBlockProfile?> GetProfileByNameAsync(Guid workspaceId, string name, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceActionBlockProfile?>(null);
        public ValueTask<WorkspaceActionBlockProfile> UpsertProfileAsync(WorkspaceActionBlockProfile profile, CancellationToken cancellationToken = default) => ValueTask.FromResult(profile);
        public ValueTask<bool> DeleteProfileAsync(Guid workspaceId, Guid profileId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
        public ValueTask<IReadOnlyList<WorkspaceActionBlockTask>> GetTasksAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockTask>>([]);
        public ValueTask<IReadOnlyList<WorkspaceActionBlockProfile>> GetProfilesAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockProfile>>([]);
        public ValueTask<IReadOnlyList<WorkspaceActionBlockProfile>> GetAllProfilesAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockProfile>>([]);
        public ValueTask<bool> SetProfileEnabledAsync(Guid workspaceId, Guid profileId, bool isEnabled, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
    }
}
