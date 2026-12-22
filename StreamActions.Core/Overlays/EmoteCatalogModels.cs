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

using System.Text.Json.Serialization;

namespace StreamActions.Core.Overlays;

/// <summary>
/// Filters emote matching to global catalogs, channel catalogs, or both.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum EmoteScopeFilter
{
    /// <summary>
    /// Matches only global emotes.
    /// </summary>
    GlobalOnly = 0,

    /// <summary>
    /// Matches only channel-specific emotes.
    /// </summary>
    ChannelOnly = 1,

    /// <summary>
    /// Matches both global and channel-specific emotes.
    /// </summary>
    GlobalAndChannel = 2,
}

/// <summary>
/// Operator-configured filtering, flood caps, size bounds, and per-emote CSS class mappings for Flying Emotes.
/// </summary>
public sealed record FlyingEmotesFilterOptions
{
    /// <summary>
    /// Gets the enabled emote provider identifiers (defaults to <c>twitch</c>, <c>ffz</c>, <c>bttv</c>, and <c>7tv</c>).
    /// </summary>
    public IReadOnlyList<string> EnabledProviders { get; init; } = ["twitch", "ffz", "bttv", "7tv"];

    /// <summary>
    /// Gets the scope filter restricting global vs channel emotes.
    /// </summary>
    public EmoteScopeFilter Scope { get; init; } = EmoteScopeFilter.GlobalAndChannel;

    /// <summary>
    /// Gets the optional allowlist of emote codes or emote IDs; when non-empty, only matching emotes are permitted.
    /// </summary>
    public IReadOnlyList<string> Allowlist { get; init; } = [];

    /// <summary>
    /// Gets the denylist of emote codes or emote IDs; matching emotes are always excluded.
    /// </summary>
    public IReadOnlyList<string> Denylist { get; init; } = [];

    /// <summary>
    /// Gets the maximum number of emote particles emitted from a single chat message.
    /// </summary>
    public int MaxEmotesPerMessage { get; init; } = 5;

    /// <summary>
    /// Gets the maximum number of simultaneous flying emote particles permitted on screen.
    /// </summary>
    public int MaxSimultaneousOnScreen { get; init; } = 40;

    /// <summary>
    /// Gets the per-user cooldown in seconds between emote bursts (<c>0</c> disables cooldown).
    /// </summary>
    public int PerUserCooldownSeconds { get; init; }

    /// <summary>
    /// Gets the minimum rendered emote size in pixels.
    /// </summary>
    public int MinSizePx { get; init; } = 40;

    /// <summary>
    /// Gets the maximum rendered emote size in pixels.
    /// </summary>
    public int MaxSizePx { get; init; } = 64;

    /// <summary>
    /// Gets a value indicating whether animated emote assets are preferred over static image fallbacks.
    /// </summary>
    public bool PreferAnimated { get; init; } = true;

    /// <summary>
    /// Gets an optional mapping from emote code, emote ID, or <c>provider:code</c> to a validated CSS class name.
    /// </summary>
    public IReadOnlyDictionary<string, string>? EmoteCssClassMap { get; init; }
}

/// <summary>
/// Represents an emote fragment parsed natively by a platform chat event (for example, Twitch EventSub chat fragments).
/// </summary>
/// <param name="EmoteId">The provider emote identifier.</param>
/// <param name="Code">The chat token code.</param>
/// <param name="ImageUrl">The primary image URI.</param>
/// <param name="IsAnimated">Whether an animated asset is available.</param>
/// <param name="StaticImageUrl">Optional static image URI fallback.</param>
/// <param name="IsGlobal">Whether the emote is a global platform emote.</param>
/// <param name="PlatformId">The platform identifier (defaults to <c>twitch</c>).</param>
public sealed record NativeChatEmoteFragment(
    string EmoteId,
    string Code,
    Uri ImageUrl,
    bool IsAnimated = false,
    Uri? StaticImageUrl = null,
    bool IsGlobal = false,
    string PlatformId = "twitch");

/// <summary>
/// Represents a single matched, filtered, and sized Flying Emotes particle ready for overlay dispatch.
/// </summary>
/// <param name="EmoteId">The provider emote identifier.</param>
/// <param name="Code">The matched chat code.</param>
/// <param name="PlatformId">The provider identifier.</param>
/// <param name="SelectedImageUrl">The selected animated or static image URI.</param>
/// <param name="IsAnimated">Whether the selected URI represents an animated image.</param>
/// <param name="SizePx">The computed particle size in pixels.</param>
/// <param name="CssClass">Optional validated custom CSS class name.</param>
public sealed record MatchedEmoteParticle(
    string EmoteId,
    string Code,
    string PlatformId,
    Uri SelectedImageUrl,
    bool IsAnimated,
    int SizePx,
    string? CssClass = null);

/// <summary>
/// Result of matching a chat message against the aggregated emote catalog and operator filters.
/// </summary>
/// <param name="IsCooldownBlocked">Whether the sender was blocked by per-user cooldown.</param>
/// <param name="Particles">The matched and capped emote particles.</param>
public sealed record EmoteMatchResult(
    bool IsCooldownBlocked,
    IReadOnlyList<MatchedEmoteParticle> Particles);

/// <summary>
/// Input parameters for matching chat message emotes via <see cref="IEmoteCatalogService"/>.
/// </summary>
/// <param name="WorkspaceId">The owning workspace identifier.</param>
/// <param name="PlatformId">The originating chat platform identifier.</param>
/// <param name="ChannelId">The channel identifier.</param>
/// <param name="MessageText">The raw chat message text.</param>
/// <param name="SenderUserId">Optional sender user identifier used for per-user cooldown enforcement.</param>
/// <param name="NativeFragments">Optional native platform chat emote fragments.</param>
/// <param name="Options">Optional Flying Emotes filter and sizing options.</param>
/// <param name="RandomSizeSeed">Optional deterministic seed for particle size selection.</param>
public sealed record EmoteMatchRequest(
    Guid WorkspaceId,
    string PlatformId,
    string ChannelId,
    string MessageText,
    string? SenderUserId = null,
    IReadOnlyList<NativeChatEmoteFragment>? NativeFragments = null,
    FlyingEmotesFilterOptions? Options = null,
    int? RandomSizeSeed = null);

/// <summary>
/// Configuration options supplying base URIs and cache duration for third-party emote providers.
/// </summary>
public sealed class EmoteProviderEndpointOptions
{
    /// <summary>
    /// Configuration section name for emote provider endpoints.
    /// </summary>
    public const string SectionName = "EmoteProviders";

    /// <summary>
    /// Gets or sets the FrankerFaceZ API base URI.
    /// </summary>
    public Uri FrankerFaceZBaseUri { get; set; } = new("https://api.frankerfacez.com");

    /// <summary>
    /// Gets or sets the BetterTTV API base URI.
    /// </summary>
    public Uri BetterTtvBaseUri { get; set; } = new("https://api.betterttv.net");

    /// <summary>
    /// Gets or sets the 7TV API base URI.
    /// </summary>
    public Uri SevenTvBaseUri { get; set; } = new("https://7tv.io");

    /// <summary>
    /// Gets or sets the cache expiration duration for fetched provider emote catalogs.
    /// </summary>
    public TimeSpan CacheDuration { get; set; } = TimeSpan.FromMinutes(15);
}
