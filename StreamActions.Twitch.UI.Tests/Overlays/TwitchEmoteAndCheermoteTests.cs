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
using Microsoft.AspNetCore.Http;
using StreamActions.Core.Overlays;
using StreamActions.Twitch.Api.Common;
using StreamActions.Twitch.UI.Abstractions;
using StreamActions.Twitch.UI.Overlays;
using StreamActions.Twitch.UI.Tests.Infrastructure;
using System.Diagnostics.CodeAnalysis;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Twitch.UI.Tests.Overlays;

/// <summary>
/// Kestrel mock tests for <see cref="TwitchEmoteProvider"/> (<c>Emote.GetGlobalEmotes</c> / <c>Emote.GetChannelEmotes</c>)
/// and <see cref="TwitchCheermoteCatalogService"/> (<c>Cheermote.GetCheermotes</c> light/dark sets &amp; spawn modes).
/// </summary>
public sealed class TwitchEmoteAndCheermoteTests
{
    #region TwitchEmoteProvider

    /// <summary>
    /// Verifies <see cref="TwitchEmoteProvider"/> calls Helix <c>/chat/emotes</c> and <c>/chat/emotes/global</c>
    /// via <see cref="TwitchHelixMockServer"/> and preserves animated vs static URLs and <c>IsGlobal</c> flags.
    /// </summary>
    [Fact]
    [Trait("Member", "TwitchEmoteProvider")]
    public async Task TwitchEmoteProviderFetchesChannelAndGlobalEmotesViaHelixMock()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        TwitchHelixMockServer helix = await TwitchHelixMockServer.StartAsync(ct).ConfigureAwait(true);
        await using (helix.ConfigureAwait(true))
        {
            helix.RegisterHandler("GET", "/helix/chat/emotes", static async context =>
            {
                context.Response.StatusCode = StatusCodes.Status200OK;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync(
                    """
                    {
                      "data": [
                        {
                          "id": "emotesv2_chan1",
                          "name": "streamerHype",
                          "images": {
                            "url_1x": "https://static-cdn.jtvnw.net/emoticons/v2/emotesv2_chan1/static/light/1.0",
                            "url_2x": "https://static-cdn.jtvnw.net/emoticons/v2/emotesv2_chan1/static/light/2.0",
                            "url_4x": "https://static-cdn.jtvnw.net/emoticons/v2/emotesv2_chan1/static/light/3.0"
                          },
                          "emote_type": "subscriptions",
                          "emote_set_id": "set-1",
                          "format": ["static", "animated"],
                          "scale": ["1.0", "2.0", "3.0"],
                          "theme_mode": ["light", "dark"]
                        }
                      ],
                      "template": "https://static-cdn.jtvnw.net/emoticons/v2/{{id}}/{{format}}/{{theme_mode}}/{{scale}}"
                    }
                    """,
                    context.RequestAborted).ConfigureAwait(false);
            });

            helix.RegisterHandler("GET", "/helix/chat/emotes/global", static async context =>
            {
                context.Response.StatusCode = StatusCodes.Status200OK;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync(
                    """
                    {
                      "data": [
                        {
                          "id": "25",
                          "name": "Kappa",
                          "images": {
                            "url_1x": "https://static-cdn.jtvnw.net/emoticons/v2/25/static/light/1.0",
                            "url_4x": "https://static-cdn.jtvnw.net/emoticons/v2/25/static/light/3.0"
                          },
                          "format": ["static"],
                          "scale": ["1.0", "3.0"],
                          "theme_mode": ["light", "dark"]
                        }
                      ],
                      "template": "https://static-cdn.jtvnw.net/emoticons/v2/{{id}}/{{format}}/{{theme_mode}}/{{scale}}"
                    }
                    """,
                    context.RequestAborted).ConfigureAwait(false);
            });

            using HttpClient httpClient = new();
            StubSessionProvider sessionProvider = new(helix.HelixBaseUri, httpClient);
            TwitchEmoteProvider provider = new(sessionProvider);

            Guid wsId = Guid.NewGuid();
            IReadOnlyList<EmoteDescriptor> channelEmotes = await provider.GetChannelEmotesAsync(wsId, "12345", ct);
            IReadOnlyList<EmoteDescriptor> globalEmotes = await provider.GetGlobalEmotesAsync(ct);

            _ = channelEmotes.Should().ContainSingle();
            _ = channelEmotes[0].Code.Should().Be("streamerHype");
            _ = channelEmotes[0].IsGlobal.Should().BeFalse();
            _ = channelEmotes[0].IsAnimated.Should().BeTrue();
            _ = channelEmotes[0].ImageUrl.AbsoluteUri.Should().Contain("/animated/dark/3.0");
            _ = channelEmotes[0].StaticImageUrl!.AbsoluteUri.Should().Contain("/static/");

            _ = globalEmotes.Should().ContainSingle();
            _ = globalEmotes[0].Code.Should().Be("Kappa");
            _ = globalEmotes[0].IsGlobal.Should().BeTrue();
            _ = globalEmotes[0].IsAnimated.Should().BeFalse();
        }
    }

    #endregion TwitchEmoteProvider

    #region TwitchCheermoteCatalogService

    /// <summary>
    /// Verifies <see cref="TwitchCheermoteCatalogService"/> calls Helix <c>/bits/cheermotes</c>,
    /// resolves <c>light</c> / <c>dark</c> static image sets, caches keys into <see cref="IOverlayCupIconRegistry"/>,
    /// and respects <see cref="CupCheermoteSpawnMode.DenominationBreakdown"/> and <c>MaxTokensPerDrop</c>.
    /// </summary>
    [Fact]
    [Trait("Member", "TwitchCheermoteCatalogService")]
    public async Task TwitchCheermoteCatalogServiceResolvesLightAndDarkSetsAndCachesKeysInRegistry()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        TwitchHelixMockServer helix = await TwitchHelixMockServer.StartAsync(ct).ConfigureAwait(true);
        await using (helix.ConfigureAwait(true))
        {
            helix.RegisterHandler("GET", "/helix/bits/cheermotes", static async context =>
            {
                context.Response.StatusCode = StatusCodes.Status200OK;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync(
                    """
                    {
                      "data": [
                        {
                          "prefix": "Cheer",
                          "type": "global_first_party",
                          "order": 1,
                          "is_charitable": false,
                          "tiers": [
                            {
                              "min_bits": 1,
                              "id": "1",
                              "color": "#979797",
                              "can_cheer": true,
                              "show_in_bits_card": true,
                              "images": {
                                "dark": { "static": { "4": "https://static-cdn.jtvnw.net/bits/dark/static/gray/4.png" } },
                                "light": { "static": { "4": "https://static-cdn.jtvnw.net/bits/light/static/gray/4.png" } }
                              }
                            },
                            {
                              "min_bits": 100,
                              "id": "100",
                              "color": "#9c3ee8",
                              "can_cheer": true,
                              "show_in_bits_card": true,
                              "images": {
                                "dark": { "static": { "4": "https://static-cdn.jtvnw.net/bits/dark/static/purple/4.png" } },
                                "light": { "static": { "4": "https://static-cdn.jtvnw.net/bits/light/static/purple/4.png" } }
                              }
                            }
                          ]
                        }
                      ]
                    }
                    """,
                    context.RequestAborted).ConfigureAwait(false);
            });

            using HttpClient httpClient = new();
            StubSessionProvider sessionProvider = new(helix.HelixBaseUri, httpClient);
            OverlayCupIconRegistry registry = new();
            TwitchCheermoteCatalogService service = new(registry, sessionProvider);

            IReadOnlyList<CupTokenVisual> lightTokens = await service.ResolveCheerTokensAsync(
                Guid.NewGuid(),
                broadcasterId: "12345",
                prefix: "Cheer",
                totalBits: 205,
                theme: "light",
                spawnMode: CupCheermoteSpawnMode.DenominationBreakdown,
                maxTokensPerDrop: 10,
                cancellationToken: ct);

            _ = lightTokens.Should().HaveCount(7);
            _ = lightTokens[0].ProviderIconKey.Should().Be("twitch:cheer:100:light");
            _ = lightTokens[2].ProviderIconKey.Should().Be("twitch:cheer:1:light");

            _ = registry.TryResolveIcon("twitch:cheer:100:light", out string? light100Url).Should().BeTrue();
            _ = light100Url.Should().Be("https://static-cdn.jtvnw.net/bits/light/static/purple/4.png");

            IReadOnlyList<CupTokenVisual> darkFragmentCapped = await service.ResolveCheerTokensAsync(
                Guid.NewGuid(),
                broadcasterId: "12345",
                prefix: "Cheer",
                totalBits: 300,
                theme: "dark",
                spawnMode: CupCheermoteSpawnMode.PerCheermoteFragment,
                fragmentBitAmounts: [100, 100, 100],
                maxTokensPerDrop: 2,
                cancellationToken: ct);

            _ = darkFragmentCapped.Should().HaveCount(2);
            _ = darkFragmentCapped[0].ProviderIconKey.Should().Be("twitch:cheer:100:dark");
            _ = registry.TryResolveIcon("twitch:cheer:100:dark", out string? dark100Url).Should().BeTrue();
            _ = dark100Url.Should().Be("https://static-cdn.jtvnw.net/bits/dark/static/purple/4.png");
        }
    }

    #endregion TwitchCheermoteCatalogService

    /// <summary>
    /// Stub <see cref="ITwitchWorkspaceSessionProvider"/> directing requests to the local <see cref="TwitchHelixMockServer"/>.
    /// </summary>
    private sealed class StubSessionProvider(Uri helixBaseUri, HttpClient httpClient) : ITwitchWorkspaceSessionProvider
    {
        /// <inheritdoc/>
        [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "Ownership of the created TwitchSession and TwitchWorkspaceSessionLease is transferred to the caller.")]
        public ValueTask<TwitchWorkspaceSessionLease?> GetSessionAsync(
            Guid workspaceId,
            CancellationToken cancellationToken = default)
        {
            TwitchSession session = new()
            {
                CancellationToken = cancellationToken,
                CustomBaseUri = helixBaseUri,
                CustomClientId = "test-client",
                CustomHttpClient = httpClient,
                Token = new TwitchToken
                {
                    OAuth = "test-oauth-token",
                    Type = TwitchToken.TokenType.User,
                    UserId = "12345",
                    Login = "broadcaster",
                },
            };
            return ValueTask.FromResult<TwitchWorkspaceSessionLease?>(
                new TwitchWorkspaceSessionLease(session, "12345", "broadcaster", ownsSession: true));
        }
    }
}
