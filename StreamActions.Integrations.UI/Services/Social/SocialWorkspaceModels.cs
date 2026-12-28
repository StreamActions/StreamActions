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

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Abstractions.Security;
using StreamActions.Abstractions.Storage;
using StreamActions.Integrations.Common;
using StreamActions.Integrations.Social;
using StreamActions.Integrations.Social.Bluesky;
using StreamActions.Integrations.Social.Mastodon;
using StreamActions.Integrations.Social.Threads;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace StreamActions.Integrations.UI.Services.Social;

/// <summary>
/// Defines storage keys, rate-limit minimums, cooldown bounds, and default limits for the shared social media framework.
/// </summary>
public static class SocialWorkspaceDefaults
{
    /// <summary>
    /// Tier-B <see cref="IWorkspaceKeyValueStore"/> table storing per-workspace social configuration and runtime state.
    /// </summary>
    public const string SettingsTableName = "integrations_settings";

    /// <summary>
    /// Tier-B <see cref="IWorkspaceKeyValueStore"/> section for social media settings, watermarks, own-post memory, and auto-post state.
    /// </summary>
    public const string SocialSectionName = "social";

    /// <summary>
    /// Tier-B variable key storing serialized <see cref="SocialWorkspaceConfig"/> JSON.
    /// </summary>
    public const string ConfigVariableName = "config";

    /// <summary>
    /// Tier-B variable key storing persisted <see cref="SocialPollWatermark"/> entries keyed by platform and poll type.
    /// </summary>
    public const string WatermarksVariableName = "watermarks";

    /// <summary>
    /// Tier-B variable key storing persisted <see cref="SocialOwnPostRecord"/> entries for self-post suppression.
    /// </summary>
    public const string OwnPostsVariableName = "own_posts";

    /// <summary>
    /// Tier-B variable key storing persisted <see cref="SocialAutoPostState"/> cooldown and live status metadata.
    /// </summary>
    public const string AutoPostStateVariableName = "auto_post_state";

    /// <summary>
    /// Tier-B section storing registered viewer social handles keyed by platform identifier.
    /// </summary>
    public const string RepostHandlesSectionName = "social_repost_handles";

    /// <summary>
    /// Tier-B section storing per-user repost reward cooldown timestamps keyed by platform identifier.
    /// </summary>
    public const string RepostCooldownsSectionName = "social_repost_cooldowns";

    /// <summary>
    /// Minimum polling delay in seconds for <see cref="SocialPollType.Posts"/>.
    /// </summary>
    public const int MinPostsPollDelaySeconds = 15;

    /// <summary>
    /// Minimum polling delay in seconds for <see cref="SocialPollType.Mentions"/>.
    /// </summary>
    public const int MinMentionsPollDelaySeconds = 60;

    /// <summary>
    /// Minimum polling delay in seconds for <see cref="SocialPollType.Reposts"/>.
    /// </summary>
    public const int MinRepostsPollDelaySeconds = 60;

    /// <summary>
    /// Default go-live auto-post cooldown in minutes.
    /// </summary>
    public const int DefaultGoLiveCooldownMinutes = 15;

    /// <summary>
    /// Minimum go-live auto-post cooldown in minutes.
    /// </summary>
    public const int MinGoLiveCooldownMinutes = 1;

    /// <summary>
    /// Maximum go-live auto-post cooldown in minutes (8 hours).
    /// </summary>
    public const int MaxGoLiveCooldownMinutes = 480;

    /// <summary>
    /// Default game/category-change auto-post cooldown in minutes (1 hour).
    /// </summary>
    public const int DefaultGameChangeCooldownMinutes = 60;

    /// <summary>
    /// Minimum game/category-change auto-post cooldown in minutes.
    /// </summary>
    public const int MinGameChangeCooldownMinutes = 5;

    /// <summary>
    /// Maximum game/category-change auto-post cooldown in minutes (8 hours).
    /// </summary>
    public const int MaxGameChangeCooldownMinutes = 480;

    /// <summary>
    /// Minimum periodic while-live auto-post interval in minutes (3 hours).
    /// </summary>
    public const int MinPeriodicIntervalMinutes = 180;

    /// <summary>
    /// Maximum periodic while-live auto-post interval in minutes (24 hours).
    /// </summary>
    public const int MaxPeriodicIntervalMinutes = 1440;

    /// <summary>
    /// Default per-user repost reward cooldown in minutes (4 hours).
    /// </summary>
    public const int DefaultRepostRewardCooldownMinutes = 240;

    /// <summary>
    /// Minimum own-post TTL retention in minutes (1 hour).
    /// </summary>
    public const int MinOwnPostsRetentionMinutes = 60;

    /// <summary>
    /// Maximum number of new social items announced per platform poll cycle.
    /// </summary>
    public const int MaxAnnouncePerPoll = 3;

    /// <summary>
    /// Maximum thumbnail payload size accepted for <see cref="SocialLinkCard"/> fetches (1 MiB).
    /// </summary>
    public const int MaxThumbnailBytes = 1_048_576;

    /// <summary>
    /// Maximum pending Discord feed items buffered in memory per workspace and platform.
    /// </summary>
    public const int MaxPendingFeedItemsPerPlatform = 50;

    /// <summary>
    /// Permission key required to execute social posting Action Blocks.
    /// </summary>
    public const string PostActionPermissionKey = "action.integrations.social.post";

    /// <summary>
    /// Secret vault key holding the workspace Mastodon access token.
    /// </summary>
    public const string MastodonAccessTokenSecretKey = "social.mastodon.access_token";

    /// <summary>
    /// Secret vault key holding the workspace Bluesky access token.
    /// </summary>
    public const string BlueskyAccessTokenSecretKey = "social.bluesky.access_token";

    /// <summary>
    /// Secret vault key holding the workspace Threads access token.
    /// </summary>
    public const string ThreadsAccessTokenSecretKey = "social.threads.access_token";

    /// <summary>
    /// Default template used for go-live auto-posts.
    /// </summary>
    public const string DefaultGoLiveTemplate = "Going live with {game}: {title}{nl}{stream_url}";

    /// <summary>
    /// Default template used for game/category-change auto-posts.
    /// </summary>
    public const string DefaultGameChangeTemplate = "Switching to {game}! {title}{nl}{stream_url}";

    /// <summary>
    /// Default template used for periodic while-live auto-posts.
    /// </summary>
    public const string DefaultPeriodicTemplate = "Still live playing {game} ({uptime})! {stream_url}";

    /// <summary>
    /// Default chat announcement template used when awarding repost loyalty points.
    /// </summary>
    public const string DefaultRepostRewardAnnouncementTemplate = "{user} earned {points} points for reposting on {platform}!";

    /// <summary>
    /// Shared timer interval driving background social polling across tracked workspaces.
    /// </summary>
    public static readonly TimeSpan SharedPollTickInterval = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Ordered list of supported canonical social media platform identifiers.
    /// </summary>
    public static IReadOnlyList<string> SupportedPlatformIds { get; } =
    [
        IntegrationProviderIds.Mastodon,
        IntegrationProviderIds.Bluesky,
        IntegrationProviderIds.Threads,
    ];
}

/// <summary>
/// Defines how outgoing social post text exceeding a platform's length limit is handled.
/// </summary>
public enum SocialOverflowBehaviors
{
    /// <summary>
    /// Deterministically truncates text on grapheme cluster and UTF-8 byte boundaries.
    /// </summary>
    Truncate = 0,

    /// <summary>
    /// Rejects the post without publishing when text exceeds platform limits.
    /// </summary>
    Reject = 1,
}

/// <summary>
/// Represents per-poll-type toggles and delay configuration for a social media platform.
/// </summary>
public sealed record SocialPollTypeSettings
{
    /// <summary>
    /// Gets a value indicating whether new items should be announced in stream chat.
    /// </summary>
    public bool? EnableChatAnnouncements { get; init; }

    /// <summary>
    /// Gets a value indicating whether new items should be queued for Discord content feed posting.
    /// </summary>
    public bool? EnableDiscordAnnouncements { get; init; }

    /// <summary>
    /// Gets a value indicating whether repost items should award loyalty points.
    /// </summary>
    public bool? EnableRepostRewards { get; init; }

    /// <summary>
    /// Gets the requested polling delay in seconds, clamped to the per-poll-type minimum when evaluated.
    /// </summary>
    public int? PollDelaySeconds { get; init; }
}

/// <summary>
/// Represents per-platform configuration stored inside <see cref="SocialWorkspaceConfig"/>.
/// </summary>
public sealed record SocialPlatformSettings
{
    /// <summary>
    /// Gets the canonical lowercase platform identifier (<c>mastodon</c>, <c>bluesky</c>, or <c>threads</c>).
    /// </summary>
    public string? PlatformId { get; init; }

    /// <summary>
    /// Gets a value indicating whether this platform is enabled for polling and auto-posting.
    /// </summary>
    public bool? Enabled { get; init; }

    /// <summary>
    /// Gets the linked account's immutable platform identifier (account ID or ATProto DID).
    /// </summary>
    public string? LinkedAccountId { get; init; }

    /// <summary>
    /// Gets the linked account's display handle or username.
    /// </summary>
    public string? LinkedAccountHandle { get; init; }

    /// <summary>
    /// Gets the HTTPS instance base URI for federated platforms such as Mastodon.
    /// </summary>
    public Uri? InstanceUrl { get; init; }

    /// <summary>
    /// Gets the optional PDS service base URI for Bluesky.
    /// </summary>
    public Uri? ServiceUrl { get; init; }

    /// <summary>
    /// Gets the default post visibility for platforms supporting visibility levels (for example, <c>public</c>).
    /// </summary>
    public string? DefaultVisibility { get; init; }

    /// <summary>
    /// Gets optional default BCP-47 language tags attached to outgoing posts.
    /// </summary>
    public IReadOnlyList<string>? DefaultLangs { get; init; }

    /// <summary>
    /// Gets the overflow behavior applied when outgoing post text exceeds platform limits.
    /// </summary>
    public SocialOverflowBehaviors? OverflowBehavior { get; init; }

    /// <summary>
    /// Gets an optional maximum character limit override (for example, custom Mastodon instance limits).
    /// </summary>
    public int? MaxCharacters { get; init; }

    /// <summary>
    /// Gets polling settings for <see cref="SocialPollType.Posts"/>.
    /// </summary>
    public SocialPollTypeSettings? Posts { get; init; }

    /// <summary>
    /// Gets polling settings for <see cref="SocialPollType.Mentions"/>.
    /// </summary>
    public SocialPollTypeSettings? Mentions { get; init; }

    /// <summary>
    /// Gets polling settings for <see cref="SocialPollType.Reposts"/>.
    /// </summary>
    public SocialPollTypeSettings? Reposts { get; init; }

    /// <summary>
    /// Returns the <see cref="SocialPollTypeSettings"/> associated with <paramref name="pollType"/>.
    /// </summary>
    /// <param name="pollType">The target poll type.</param>
    /// <returns>The configured settings, or an empty instance when omitted.</returns>
    public SocialPollTypeSettings GetPollSettings(SocialPollType pollType) => pollType switch
    {
        SocialPollType.Posts => this.Posts ?? new SocialPollTypeSettings(),
        SocialPollType.Mentions => this.Mentions ?? new SocialPollTypeSettings(),
        SocialPollType.Reposts => this.Reposts ?? new SocialPollTypeSettings(),
        _ => new SocialPollTypeSettings(),
    };

    /// <summary>
    /// Returns the clamped effective polling delay in seconds for <paramref name="pollType"/>.
    /// </summary>
    /// <param name="pollType">The target poll type.</param>
    /// <returns>The delay in seconds respecting per-type minimums (<c>15s</c> posts, <c>60s</c> mentions/reposts).</returns>
    public int GetEffectivePollDelaySeconds(SocialPollType pollType)
    {
        int minimum = GetMinimumPollDelaySeconds(pollType);
        int configured = this.GetPollSettings(pollType).PollDelaySeconds ?? minimum;
        return Math.Max(minimum, configured);
    }

    /// <summary>
    /// Returns the effective overflow handling policy, defaulting to <see cref="SocialOverflowBehaviors.Truncate"/>.
    /// </summary>
    /// <returns>The effective <see cref="SocialOverflowBehaviors"/> value.</returns>
    public SocialOverflowBehaviors GetEffectiveOverflowBehavior() =>
        this.OverflowBehavior ?? SocialOverflowBehaviors.Truncate;

    /// <summary>
    /// Returns the effective grapheme/character limit for this platform.
    /// </summary>
    /// <param name="fallbackPlatformId">Optional platform identifier used when <see cref="PlatformId"/> is omitted.</param>
    /// <returns>The maximum permitted grapheme/character count.</returns>
    public int GetEffectiveMaxCharacters(string? fallbackPlatformId = null)
    {
        if (this.MaxCharacters is > 0)
        {
            return this.MaxCharacters.Value;
        }

        string normalized = NormalizePlatformId(this.PlatformId ?? fallbackPlatformId);
        return normalized switch
        {
            IntegrationProviderIds.Bluesky => BlueskyRichTextHelper.MaxGraphemes,
            IntegrationProviderIds.Threads => ThreadsClient.MaxTextCharacters,
            _ => MastodonClient.DefaultMaxCharacters,
        };
    }

    /// <summary>
    /// Returns a normalized copy of this settings record with poll delays clamped to safe minimums.
    /// </summary>
    /// <param name="platformId">The canonical platform identifier.</param>
    /// <returns>A normalized <see cref="SocialPlatformSettings"/> instance.</returns>
    public SocialPlatformSettings Normalize(string platformId) => this with
    {
        PlatformId = NormalizePlatformId(platformId),
        LinkedAccountId = TrimToNull(this.LinkedAccountId),
        LinkedAccountHandle = TrimToNull(this.LinkedAccountHandle),
        DefaultVisibility = TrimToNull(this.DefaultVisibility),
        OverflowBehavior = this.GetEffectiveOverflowBehavior(),
        Posts = NormalizePollSettings(this.Posts, SocialPollType.Posts),
        Mentions = NormalizePollSettings(this.Mentions, SocialPollType.Mentions),
        Reposts = NormalizePollSettings(this.Reposts, SocialPollType.Reposts),
    };

    /// <summary>
    /// Returns the enforced minimum polling delay in seconds for <paramref name="pollType"/>.
    /// </summary>
    /// <param name="pollType">The target poll type.</param>
    /// <returns>The minimum delay in seconds.</returns>
    internal static int GetMinimumPollDelaySeconds(SocialPollType pollType) => pollType switch
    {
        SocialPollType.Posts => SocialWorkspaceDefaults.MinPostsPollDelaySeconds,
        SocialPollType.Mentions => SocialWorkspaceDefaults.MinMentionsPollDelaySeconds,
        SocialPollType.Reposts => SocialWorkspaceDefaults.MinRepostsPollDelaySeconds,
        _ => SocialWorkspaceDefaults.MinMentionsPollDelaySeconds,
    };

    /// <summary>
    /// Normalizes a single poll-type settings record by clamping its delay to the minimum threshold.
    /// </summary>
    /// <param name="settings">Optional raw poll-type settings.</param>
    /// <param name="pollType">The target poll type.</param>
    /// <returns>A normalized <see cref="SocialPollTypeSettings"/> record.</returns>
    private static SocialPollTypeSettings NormalizePollSettings(SocialPollTypeSettings? settings, SocialPollType pollType)
    {
        int minimum = GetMinimumPollDelaySeconds(pollType);
        return new SocialPollTypeSettings
        {
            EnableChatAnnouncements = settings?.EnableChatAnnouncements ?? false,
            EnableDiscordAnnouncements = settings?.EnableDiscordAnnouncements ?? false,
            EnableRepostRewards = settings?.EnableRepostRewards ?? false,
            PollDelaySeconds = Math.Max(minimum, settings?.PollDelaySeconds ?? minimum),
        };
    }

    /// <summary>
    /// Normalizes a raw platform identifier string to canonical lowercase invariant form.
    /// </summary>
    /// <param name="rawPlatformId">The raw platform identifier.</param>
    /// <returns>The normalized lowercase identifier.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Social platform identifiers are canonicalized to lowercase invariant.")]
    internal static string NormalizePlatformId(string? rawPlatformId) =>
        string.IsNullOrWhiteSpace(rawPlatformId) ? string.Empty : rawPlatformId.Trim().ToLowerInvariant();

    /// <summary>
    /// Trims a string and converts blank values to <see langword="null"/>.
    /// </summary>
    /// <param name="value">The raw string value.</param>
    /// <returns>The trimmed string, or <see langword="null"/>.</returns>
    private static string? TrimToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>
/// Represents automated stream lifecycle and periodic social posting settings.
/// </summary>
public sealed record SocialAutoPostSettings
{
    /// <summary>
    /// Gets a value indicating whether go-live auto-posts are enabled.
    /// </summary>
    public bool? GoLiveEnabled { get; init; }

    /// <summary>
    /// Gets the go-live post template supporting <c>{title}</c>, <c>{game}</c>, <c>{uptime}</c>, <c>{stream_url}</c>, and <c>{nl}</c>.
    /// </summary>
    public string? GoLiveTemplate { get; init; }

    /// <summary>
    /// Gets the go-live cooldown in minutes (default <c>15</c>, clamped <c>1..480</c>).
    /// </summary>
    public int? GoLiveCooldownMinutes { get; init; }

    /// <summary>
    /// Gets a value indicating whether game/category-change auto-posts are enabled.
    /// </summary>
    public bool? GameChangeEnabled { get; init; }

    /// <summary>
    /// Gets the game/category-change post template.
    /// </summary>
    public string? GameChangeTemplate { get; init; }

    /// <summary>
    /// Gets the game/category-change cooldown in minutes (default <c>60</c>, clamped <c>5..480</c>).
    /// </summary>
    public int? GameChangeCooldownMinutes { get; init; }

    /// <summary>
    /// Gets a value indicating whether periodic while-live auto-posts are enabled.
    /// </summary>
    public bool? PeriodicWhileLiveEnabled { get; init; }

    /// <summary>
    /// Gets the periodic while-live post template.
    /// </summary>
    public string? PeriodicTemplate { get; init; }

    /// <summary>
    /// Gets the periodic while-live interval in minutes (default <c>180</c>, clamped <c>180..1440</c>).
    /// </summary>
    public int? PeriodicIntervalMinutes { get; init; }

    /// <summary>
    /// Gets a value indicating whether auto-posts attach a <see cref="SocialLinkCard"/> preview.
    /// </summary>
    public bool? IncludeLinkCard { get; init; }

    /// <summary>
    /// Gets the default stream URI used in templates and link cards when events omit a stream URI.
    /// </summary>
    public Uri? StreamUrl { get; init; }

    /// <summary>
    /// Gets an optional title override for attached <see cref="SocialLinkCard"/> previews.
    /// </summary>
    public string? LinkCardTitle { get; init; }

    /// <summary>
    /// Gets an optional description override for attached <see cref="SocialLinkCard"/> previews.
    /// </summary>
    public string? LinkCardDescription { get; init; }

    /// <summary>
    /// Gets an optional thumbnail URI fetched through <see cref="ISafeExternalHttpClient"/> with a 1 MiB cap.
    /// </summary>
    public Uri? LinkCardThumbnailUrl { get; init; }

    /// <summary>
    /// Returns the effective clamped go-live cooldown duration.
    /// </summary>
    /// <returns>A <see cref="TimeSpan"/> clamped between 1 and 480 minutes.</returns>
    public TimeSpan GetEffectiveGoLiveCooldown() =>
        TimeSpan.FromMinutes(Math.Clamp(
            this.GoLiveCooldownMinutes ?? SocialWorkspaceDefaults.DefaultGoLiveCooldownMinutes,
            SocialWorkspaceDefaults.MinGoLiveCooldownMinutes,
            SocialWorkspaceDefaults.MaxGoLiveCooldownMinutes));

    /// <summary>
    /// Returns the effective clamped game/category-change cooldown duration.
    /// </summary>
    /// <returns>A <see cref="TimeSpan"/> clamped between 5 and 480 minutes.</returns>
    public TimeSpan GetEffectiveGameChangeCooldown() =>
        TimeSpan.FromMinutes(Math.Clamp(
            this.GameChangeCooldownMinutes ?? SocialWorkspaceDefaults.DefaultGameChangeCooldownMinutes,
            SocialWorkspaceDefaults.MinGameChangeCooldownMinutes,
            SocialWorkspaceDefaults.MaxGameChangeCooldownMinutes));

    /// <summary>
    /// Returns the effective clamped periodic while-live interval duration.
    /// </summary>
    /// <returns>A <see cref="TimeSpan"/> clamped between 180 and 1,440 minutes.</returns>
    public TimeSpan GetEffectivePeriodicInterval() =>
        TimeSpan.FromMinutes(Math.Clamp(
            this.PeriodicIntervalMinutes ?? SocialWorkspaceDefaults.MinPeriodicIntervalMinutes,
            SocialWorkspaceDefaults.MinPeriodicIntervalMinutes,
            SocialWorkspaceDefaults.MaxPeriodicIntervalMinutes));

    /// <summary>
    /// Returns a normalized copy of these auto-post settings with bounded cooldowns and intervals.
    /// </summary>
    /// <returns>A normalized <see cref="SocialAutoPostSettings"/> record.</returns>
    public SocialAutoPostSettings Normalize() => this with
    {
        GoLiveEnabled = this.GoLiveEnabled ?? false,
        GoLiveTemplate = string.IsNullOrWhiteSpace(this.GoLiveTemplate)
            ? SocialWorkspaceDefaults.DefaultGoLiveTemplate
            : this.GoLiveTemplate,
        GoLiveCooldownMinutes = (int)this.GetEffectiveGoLiveCooldown().TotalMinutes,
        GameChangeEnabled = this.GameChangeEnabled ?? false,
        GameChangeTemplate = string.IsNullOrWhiteSpace(this.GameChangeTemplate)
            ? SocialWorkspaceDefaults.DefaultGameChangeTemplate
            : this.GameChangeTemplate,
        GameChangeCooldownMinutes = (int)this.GetEffectiveGameChangeCooldown().TotalMinutes,
        PeriodicWhileLiveEnabled = this.PeriodicWhileLiveEnabled ?? false,
        PeriodicTemplate = string.IsNullOrWhiteSpace(this.PeriodicTemplate)
            ? SocialWorkspaceDefaults.DefaultPeriodicTemplate
            : this.PeriodicTemplate,
        PeriodicIntervalMinutes = (int)this.GetEffectivePeriodicInterval().TotalMinutes,
        IncludeLinkCard = this.IncludeLinkCard ?? false,
    };
}

/// <summary>
/// Represents loyalty point reward settings for verified viewer social reposts.
/// </summary>
public sealed record SocialRepostRewardSettings
{
    /// <summary>
    /// Gets a value indicating whether repost rewards are enabled.
    /// </summary>
    public bool? Enabled { get; init; }

    /// <summary>
    /// Gets the loyalty points awarded per qualifying repost.
    /// </summary>
    public long? PointsAmount { get; init; }

    /// <summary>
    /// Gets the per-viewer repost reward cooldown in minutes (default <c>240</c>, representing 4 hours).
    /// </summary>
    public int? CooldownMinutes { get; init; }

    /// <summary>
    /// Gets a value indicating whether awarded repost rewards are announced in chat.
    /// </summary>
    public bool? AnnounceInChat { get; init; }

    /// <summary>
    /// Gets the chat announcement template supporting <c>{user}</c>, <c>{points}</c>, and <c>{platform}</c>.
    /// </summary>
    public string? AnnouncementTemplate { get; init; }

    /// <summary>
    /// Returns the effective non-negative loyalty points amount.
    /// </summary>
    /// <returns>The points amount to award.</returns>
    public long GetEffectivePointsAmount() => Math.Max(0L, this.PointsAmount ?? 0L);

    /// <summary>
    /// Returns the effective per-viewer repost cooldown duration.
    /// </summary>
    /// <returns>A non-negative <see cref="TimeSpan"/> defaulting to 4 hours.</returns>
    public TimeSpan GetEffectiveCooldown() =>
        TimeSpan.FromMinutes(Math.Max(0, this.CooldownMinutes ?? SocialWorkspaceDefaults.DefaultRepostRewardCooldownMinutes));

    /// <summary>
    /// Returns a normalized copy of these repost reward settings.
    /// </summary>
    /// <returns>A normalized <see cref="SocialRepostRewardSettings"/> record.</returns>
    public SocialRepostRewardSettings Normalize() => this with
    {
        Enabled = this.Enabled ?? false,
        PointsAmount = this.GetEffectivePointsAmount(),
        CooldownMinutes = (int)this.GetEffectiveCooldown().TotalMinutes,
        AnnounceInChat = this.AnnounceInChat ?? false,
        AnnouncementTemplate = string.IsNullOrWhiteSpace(this.AnnouncementTemplate)
            ? SocialWorkspaceDefaults.DefaultRepostRewardAnnouncementTemplate
            : this.AnnouncementTemplate,
    };
}

/// <summary>
/// Root per-workspace social media configuration persisted in Tier-B <see cref="IWorkspaceKeyValueStore"/>.
/// </summary>
public sealed record SocialWorkspaceConfig
{
    /// <summary>
    /// Gets per-platform settings keyed by canonical lowercase platform identifier.
    /// </summary>
    public IReadOnlyDictionary<string, SocialPlatformSettings>? Platforms { get; init; }

    /// <summary>
    /// Gets automated lifecycle and periodic posting settings.
    /// </summary>
    public SocialAutoPostSettings? AutoPost { get; init; }

    /// <summary>
    /// Gets repost loyalty reward settings.
    /// </summary>
    public SocialRepostRewardSettings? RepostRewards { get; init; }

    /// <summary>
    /// Gets the default streaming platform identifier targeted for chat announcements and loyalty balances.
    /// </summary>
    public string? DefaultChatPlatformId { get; init; }

    /// <summary>
    /// Gets the optional default channel identifier targeted for chat announcements.
    /// </summary>
    public string? DefaultChatChannelId { get; init; }

    /// <summary>
    /// Gets the own-post suppression TTL retention in minutes (minimum <c>60</c>).
    /// </summary>
    public int? OwnPostsRetentionMinutes { get; init; }

    /// <summary>
    /// Returns the settings for <paramref name="platformId"/>, or a default disabled settings record when absent.
    /// </summary>
    /// <param name="platformId">The canonical or raw platform identifier.</param>
    /// <returns>The matching <see cref="SocialPlatformSettings"/> instance.</returns>
    public SocialPlatformSettings GetPlatform(string platformId)
    {
        string normalized = SocialPlatformSettings.NormalizePlatformId(platformId);
        if (this.Platforms is not null)
        {
            foreach (KeyValuePair<string, SocialPlatformSettings> pair in this.Platforms)
            {
                if (string.Equals(pair.Key, normalized, StringComparison.OrdinalIgnoreCase))
                {
                    return pair.Value.Normalize(normalized);
                }
            }
        }

        return new SocialPlatformSettings
        {
            PlatformId = normalized,
            Enabled = false,
        }.Normalize(normalized);
    }

    /// <summary>
    /// Returns the effective own-post suppression TTL retention, enforcing a minimum of 1 hour.
    /// </summary>
    /// <returns>A <see cref="TimeSpan"/> of at least 1 hour.</returns>
    public TimeSpan GetEffectiveOwnPostsTtl() =>
        TimeSpan.FromMinutes(Math.Max(
            SocialWorkspaceDefaults.MinOwnPostsRetentionMinutes,
            this.OwnPostsRetentionMinutes ?? SocialWorkspaceDefaults.MinOwnPostsRetentionMinutes));

    /// <summary>
    /// Returns a normalized copy of this configuration with clamped bounds across all sections.
    /// </summary>
    /// <returns>A normalized <see cref="SocialWorkspaceConfig"/> record.</returns>
    public SocialWorkspaceConfig Normalize()
    {
        Dictionary<string, SocialPlatformSettings> normalizedPlatforms = new(StringComparer.OrdinalIgnoreCase);
        if (this.Platforms is not null)
        {
            foreach (KeyValuePair<string, SocialPlatformSettings> pair in this.Platforms)
            {
                string key = SocialPlatformSettings.NormalizePlatformId(pair.Key);
                if (!string.IsNullOrWhiteSpace(key) && pair.Value is not null)
                {
                    normalizedPlatforms[key] = pair.Value.Normalize(key);
                }
            }
        }

        foreach (string platformId in SocialWorkspaceDefaults.SupportedPlatformIds)
        {
            if (!normalizedPlatforms.ContainsKey(platformId))
            {
                normalizedPlatforms[platformId] = new SocialPlatformSettings
                {
                    PlatformId = platformId,
                    Enabled = false,
                }.Normalize(platformId);
            }
        }

        return this with
        {
            Platforms = normalizedPlatforms,
            AutoPost = (this.AutoPost ?? new SocialAutoPostSettings()).Normalize(),
            RepostRewards = (this.RepostRewards ?? new SocialRepostRewardSettings()).Normalize(),
            DefaultChatPlatformId = string.IsNullOrWhiteSpace(this.DefaultChatPlatformId)
                ? "twitch"
                : SocialPlatformSettings.NormalizePlatformId(this.DefaultChatPlatformId),
            OwnPostsRetentionMinutes = (int)this.GetEffectiveOwnPostsTtl().TotalMinutes,
        };
    }

    /// <summary>
    /// Creates a default normalized <see cref="SocialWorkspaceConfig"/> with all platforms disabled.
    /// </summary>
    /// <returns>The default configuration record.</returns>
    public static SocialWorkspaceConfig CreateDefault() => new SocialWorkspaceConfig().Normalize();
}

/// <summary>
/// Persisted polling watermark state for a single platform and <see cref="SocialPollType"/>.
/// </summary>
public sealed record SocialPollWatermark
{
    /// <summary>
    /// Gets the newest observed item identifier.
    /// </summary>
    public string? LastItemId { get; init; }

    /// <summary>
    /// Gets the publication timestamp of the newest observed item in UTC.
    /// </summary>
    public DateTimeOffset? LastPublishedAtUtc { get; init; }

    /// <summary>
    /// Gets the opaque platform pagination cursor returned by the last successful poll.
    /// </summary>
    public string? LastCursor { get; init; }

    /// <summary>
    /// Gets the UTC timestamp of the last successful poll.
    /// </summary>
    public DateTimeOffset? LastPolledAtUtc { get; init; }

    /// <summary>
    /// Gets the linked account identifier active when the watermark was recorded.
    /// </summary>
    public string? LinkedAccountId { get; init; }
}

/// <summary>
/// Persisted record of an outgoing post published by StreamActions for self-announcement suppression.
/// </summary>
public sealed record SocialOwnPostRecord
{
    /// <summary>
    /// Gets the canonical lowercase platform identifier.
    /// </summary>
    public string? PlatformId { get; init; }

    /// <summary>
    /// Gets the published post identifier returned by the platform.
    /// </summary>
    public string? PostId { get; init; }

    /// <summary>
    /// Gets the UTC timestamp when the post was published.
    /// </summary>
    public DateTimeOffset? CreatedAtUtc { get; init; }
}

/// <summary>
/// Persisted runtime state tracking stream live status and auto-post cooldown timestamps across daemon restarts.
/// </summary>
public sealed record SocialAutoPostState
{
    /// <summary>
    /// Gets a value indicating whether the workspace stream is currently live.
    /// </summary>
    public bool? IsLive { get; init; }

    /// <summary>
    /// Gets the UTC timestamp when the current live session started.
    /// </summary>
    public DateTimeOffset? StreamStartedAtUtc { get; init; }

    /// <summary>
    /// Gets the most recently observed stream title.
    /// </summary>
    public string? CurrentTitle { get; init; }

    /// <summary>
    /// Gets the most recently observed game or category name.
    /// </summary>
    public string? CurrentGame { get; init; }

    /// <summary>
    /// Gets the most recently observed stream URI.
    /// </summary>
    public Uri? CurrentStreamUrl { get; init; }

    /// <summary>
    /// Gets the UTC timestamp of the last successful go-live auto-post.
    /// </summary>
    public DateTimeOffset? LastGoLivePostedAtUtc { get; init; }

    /// <summary>
    /// Gets the UTC timestamp of the last successful game/category-change auto-post.
    /// </summary>
    public DateTimeOffset? LastGameChangePostedAtUtc { get; init; }

    /// <summary>
    /// Gets the UTC timestamp of the last periodic while-live auto-post (or session baseline anchor).
    /// </summary>
    public DateTimeOffset? LastPeriodicPostedAtUtc { get; init; }
}

/// <summary>
/// Describes a dry-run auto-post preview computed for a single social platform.
/// </summary>
/// <param name="PlatformId">The canonical lowercase platform identifier.</param>
/// <param name="DisplayName">The human-readable platform display name.</param>
/// <param name="RenderedText">The template-rendered text prior to truncation or rejection.</param>
/// <param name="OriginalGraphemeCount">The grapheme cluster count of <paramref name="RenderedText"/>.</param>
/// <param name="OriginalCharacterCount">The UTF-16 character count of <paramref name="RenderedText"/>.</param>
/// <param name="OriginalUtf8ByteCount">The UTF-8 byte count of <paramref name="RenderedText"/>.</param>
/// <param name="FinalText">The final text that would be published after applying overflow rules.</param>
/// <param name="FinalGraphemeCount">The grapheme cluster count of <paramref name="FinalText"/>.</param>
/// <param name="FinalCharacterCount">The UTF-16 character count of <paramref name="FinalText"/>.</param>
/// <param name="FinalUtf8ByteCount">The UTF-8 byte count of <paramref name="FinalText"/>.</param>
/// <param name="WasTruncated">Whether <paramref name="FinalText"/> was truncated to fit platform limits.</param>
/// <param name="WasRejected">Whether the post would be rejected due to <see cref="SocialOverflowBehaviors.Reject"/>.</param>
/// <param name="OverflowBehavior">The platform's active overflow policy.</param>
/// <param name="RejectionReason">Optional diagnostic reason when <paramref name="WasRejected"/> is <see langword="true"/>.</param>
public sealed record SocialAutoPostPreviewItem(
    string PlatformId,
    string DisplayName,
    string RenderedText,
    int OriginalGraphemeCount,
    int OriginalCharacterCount,
    int OriginalUtf8ByteCount,
    string FinalText,
    int FinalGraphemeCount,
    int FinalCharacterCount,
    int FinalUtf8ByteCount,
    bool WasTruncated,
    bool WasRejected,
    SocialOverflowBehaviors OverflowBehavior,
    string? RejectionReason = null);

/// <summary>
/// Summarizes the outcome of publishing an auto-post to a single social platform.
/// </summary>
/// <param name="PlatformId">The canonical lowercase platform identifier.</param>
/// <param name="Succeeded">Whether the post succeeded.</param>
/// <param name="Skipped">Whether publishing was skipped due to overflow rejection or configuration.</param>
/// <param name="PostId">The created post identifier when available.</param>
/// <param name="PostUrl">The created post web URI when available.</param>
/// <param name="ErrorMessage">Optional diagnostic error or skip reason.</param>
public sealed record SocialAutoPostPlatformResult(
    string PlatformId,
    bool Succeeded,
    bool Skipped = false,
    string? PostId = null,
    Uri? PostUrl = null,
    string? ErrorMessage = null);

/// <summary>
/// Summarizes the outcome of a single auto-post trigger dispatch across enabled platforms.
/// </summary>
/// <param name="Trigger">The trigger identifier (<c>go_live</c>, <c>game_change</c>, or <c>periodic</c>).</param>
/// <param name="SucceededCount">Number of platforms where publishing succeeded.</param>
/// <param name="FailedCount">Number of platforms where publishing failed.</param>
/// <param name="SkippedReason">Optional reason when the entire dispatch was skipped before publishing.</param>
/// <param name="PlatformResults">Per-platform dispatch outcomes.</param>
public sealed record SocialAutoPostDispatchResult(
    string Trigger,
    int SucceededCount,
    int FailedCount,
    string? SkippedReason = null,
    IReadOnlyList<SocialAutoPostPlatformResult>? PlatformResults = null);

/// <summary>
/// Represents the outcome of a bounded thumbnail fetch for a <see cref="SocialLinkCard"/>.
/// </summary>
/// <param name="Succeeded">Whether thumbnail bytes were retrieved within size and security limits.</param>
/// <param name="Content">The fetched bytes when <paramref name="Succeeded"/> is <see langword="true"/>.</param>
/// <param name="ContentType">Optional media content type header.</param>
/// <param name="ErrorMessage">Optional failure reason when rejected or failed.</param>
[SuppressMessage("Performance", "CA1819:Properties should not return arrays", Justification = "Transfer record carrying bounded binary thumbnail payload bytes.")]
public sealed record SocialLinkCardFetchResult(
    bool Succeeded,
    byte[] Content,
    string? ContentType = null,
    string? ErrorMessage = null);

/// <summary>
/// Represents a viewer's verified social account registration for repost loyalty rewards.
/// </summary>
public sealed record SocialRegisteredHandle
{
    /// <summary>
    /// Gets the canonical lowercase social platform identifier.
    /// </summary>
    public string? PlatformId { get; init; }

    /// <summary>
    /// Gets the viewer's immutable streaming platform user identifier.
    /// </summary>
    public string? ViewerUserId { get; init; }

    /// <summary>
    /// Gets the streaming platform identifier associated with <see cref="ViewerUserId"/>.
    /// </summary>
    public string? ViewerPlatformId { get; init; }

    /// <summary>
    /// Gets the viewer's display name captured during registration.
    /// </summary>
    public string? ViewerDisplayName { get; init; }

    /// <summary>
    /// Gets the resolved immutable social account identifier (for example, Mastodon account ID or ATProto DID).
    /// </summary>
    public string? AccountId { get; init; }

    /// <summary>
    /// Gets the registered social handle.
    /// </summary>
    public string? Handle { get; init; }

    /// <summary>
    /// Gets the UTC timestamp when the handle was registered.
    /// </summary>
    public DateTimeOffset? RegisteredAtUtc { get; init; }
}

/// <summary>
/// Summarizes the result of attempting to register a viewer's social handle.
/// </summary>
/// <param name="Succeeded">Whether registration succeeded.</param>
/// <param name="Registration">The persisted registration record when successful.</param>
/// <param name="ErrorMessage">Optional error description when rejected.</param>
public sealed record SocialHandleRegistrationResult(
    bool Succeeded,
    SocialRegisteredHandle? Registration = null,
    string? ErrorMessage = null);

/// <summary>
/// Summarizes repost loyalty point reward processing for a poll batch.
/// </summary>
/// <param name="AwardedCount">Number of viewers awarded points.</param>
/// <param name="SkippedCooldownCount">Number of reposts skipped due to active per-user cooldown.</param>
/// <param name="SkippedUnregisteredCount">Number of reposts from authors without a registered viewer link.</param>
/// <param name="SkippedDuplicateAuthorCount">Number of reposts deduplicated by immutable author ID within the same poll.</param>
/// <param name="SkippedUnsupportedCount">Number of reposts skipped because the platform does not support repost rewards.</param>
public sealed record SocialRepostRewardOutcome(
    int AwardedCount,
    int SkippedCooldownCount,
    int SkippedUnregisteredCount,
    int SkippedDuplicateAuthorCount,
    int SkippedUnsupportedCount);

/// <summary>
/// Summarizes a single workspace polling pass executed by <see cref="ISocialPollerService"/>.
/// </summary>
/// <param name="WorkspaceId">The polled workspace identifier.</param>
/// <param name="PlatformsPolled">Number of configured enabled platforms polled.</param>
/// <param name="ItemsAnnounced">Number of items dispatched to chat or Discord feed announcements.</param>
/// <param name="ItemsSuppressedOwnPost">Number of authored posts suppressed via persisted own-post TTL memory.</param>
/// <param name="ItemsSuppressedOwnAccount">Number of self-authored mentions or reposts excluded.</param>
/// <param name="ItemsBlockedByModeration">Number of viewer-authored items blocked by event coordinator or moderation screening.</param>
/// <param name="PrimedFeeds">Number of feeds executed in <c>primeOnly</c> safety mode.</param>
/// <param name="RepostRewardsAwarded">Number of viewer repost rewards awarded during this cycle.</param>
public sealed record SocialPollCycleResult(
    Guid WorkspaceId,
    int PlatformsPolled,
    int ItemsAnnounced,
    int ItemsSuppressedOwnPost,
    int ItemsSuppressedOwnAccount,
    int ItemsBlockedByModeration,
    int PrimedFeeds,
    int RepostRewardsAwarded);

/// <summary>
/// Represents a sanitized social item queued for Discord content feed routing.
/// </summary>
/// <param name="PlatformId">The canonical lowercase social platform identifier.</param>
/// <param name="ContentType">The normalized activity feed bucket (<c>posts</c>, <c>mentions</c>, or <c>reposts</c>).</param>
/// <param name="ItemId">The unique platform item identifier.</param>
/// <param name="Title">The Discord-sanitized post text.</param>
/// <param name="Url">The canonical web URI for the item.</param>
/// <param name="PublishedAtUtc">Optional UTC publication timestamp.</param>
/// <param name="ThumbnailUrl">Optional preview media URI.</param>
/// <param name="AuthorName">Optional Discord-sanitized author display name or handle.</param>
public sealed record SocialPendingFeedItem(
    string PlatformId,
    string ContentType,
    string ItemId,
    string Title,
    Uri Url,
    DateTimeOffset? PublishedAtUtc = null,
    Uri? ThumbnailUrl = null,
    string? AuthorName = null);

/// <summary>
/// Persists and loads per-workspace <see cref="SocialWorkspaceConfig"/> records in Tier-B <see cref="IWorkspaceKeyValueStore"/>.
/// </summary>
public interface ISocialWorkspaceConfigStore
{
    /// <summary>
    /// Loads and normalizes the workspace's <see cref="SocialWorkspaceConfig"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The normalized <see cref="SocialWorkspaceConfig"/>.</returns>
    ValueTask<SocialWorkspaceConfig> GetConfigAsync(Guid workspaceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Normalizes and persists the workspace's <see cref="SocialWorkspaceConfig"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="config">The configuration to persist.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The normalized configuration written to storage.</returns>
    ValueTask<SocialWorkspaceConfig> SaveConfigAsync(Guid workspaceId, SocialWorkspaceConfig config, CancellationToken cancellationToken = default);
}

/// <summary>
/// Default Tier-B <see cref="IWorkspaceKeyValueStore"/> implementation of <see cref="ISocialWorkspaceConfigStore"/>.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="SocialWorkspaceConfigStore"/> class.
/// </para>
/// </remarks>
/// <param name="keyValueStore">The workspace key-value store.</param>
/// <param name="logger">Optional logger for JSON deserialization diagnostics.</param>
public sealed partial class SocialWorkspaceConfigStore(
    IWorkspaceKeyValueStore keyValueStore,
    ILogger<SocialWorkspaceConfigStore>? logger = null) : ISocialWorkspaceConfigStore
{
    /// <summary>
    /// Shared web-default JSON serializer options.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Backing workspace-scoped key-value store.
    /// </summary>
    private readonly IWorkspaceKeyValueStore _keyValueStore = keyValueStore ?? throw new ArgumentNullException(nameof(keyValueStore));

    /// <summary>
    /// Logger instance for deserialization warnings.
    /// </summary>
    private readonly ILogger<SocialWorkspaceConfigStore> _logger = logger ?? NullLogger<SocialWorkspaceConfigStore>.Instance;

    /// <inheritdoc/>
    public async ValueTask<SocialWorkspaceConfig> GetConfigAsync(Guid workspaceId, CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            return SocialWorkspaceConfig.CreateDefault();
        }

        string? raw = await this._keyValueStore
            .GetStringAsync(
                workspaceId,
                SocialWorkspaceDefaults.SettingsTableName,
                SocialWorkspaceDefaults.SocialSectionName,
                SocialWorkspaceDefaults.ConfigVariableName,
                null,
                cancellationToken)
            .ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(raw))
        {
            return SocialWorkspaceConfig.CreateDefault();
        }

        try
        {
            SocialWorkspaceConfig? parsed = JsonSerializer.Deserialize<SocialWorkspaceConfig>(raw, _jsonOptions);
            return (parsed ?? new SocialWorkspaceConfig()).Normalize();
        }
        catch (JsonException ex)
        {
            LogInvalidConfigJson(this._logger, workspaceId, ex);
            return SocialWorkspaceConfig.CreateDefault();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<SocialWorkspaceConfig> SaveConfigAsync(
        Guid workspaceId,
        SocialWorkspaceConfig config,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (workspaceId == Guid.Empty)
        {
            throw new ArgumentException("Workspace ID must not be empty.", nameof(workspaceId));
        }

        SocialWorkspaceConfig normalized = config.Normalize();
        string json = JsonSerializer.Serialize(normalized, _jsonOptions);
        await this._keyValueStore
            .SetAsync(
                workspaceId,
                SocialWorkspaceDefaults.SettingsTableName,
                SocialWorkspaceDefaults.SocialSectionName,
                SocialWorkspaceDefaults.ConfigVariableName,
                json,
                cancellationToken)
            .ConfigureAwait(false);
        return normalized;
    }

    /// <summary>
    /// Logs a warning when persisted social configuration JSON cannot be deserialized.
    /// </summary>
    /// <param name="logger">The target logger.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="exception">The JSON deserialization failure.</param>
    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Warning,
        Message = "Failed to deserialize social workspace config for workspace {WorkspaceId}; falling back to defaults.")]
    private static partial void LogInvalidConfigJson(ILogger logger, Guid workspaceId, Exception exception);
}

/// <summary>
/// Resolves configured <see cref="ISocialPlatform"/> adapters per workspace for Mastodon, Bluesky, and Threads.
/// </summary>
public interface ISocialWorkspacePlatformResolver
{
    /// <summary>
    /// Resolves the <see cref="ISocialPlatform"/> instance for <paramref name="platformId"/> in <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The canonical lowercase platform identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The configured <see cref="ISocialPlatform"/>, or <see langword="null"/> when disabled or unconfigured.</returns>
    ValueTask<ISocialPlatform?> ResolvePlatformAsync(
        Guid workspaceId,
        string platformId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Resolves all enabled, configured <see cref="ISocialPlatform"/> instances for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of configured <see cref="ISocialPlatform"/> instances.</returns>
    ValueTask<IReadOnlyList<ISocialPlatform>> ResolveConfiguredPlatformsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Default implementation of <see cref="ISocialWorkspacePlatformResolver"/> constructing
/// <see cref="MastodonSocialPlatform"/>, <see cref="BlueskySocialPlatform"/>, and <see cref="ThreadsSocialPlatform"/>
/// from workspace settings and lazily resolved <see cref="ISecretVault"/> credentials.
/// </summary>
public sealed partial class DefaultSocialWorkspacePlatformResolver : ISocialWorkspacePlatformResolver
{
    /// <summary>
    /// Shared fallback HTTP client used when no <see cref="IHttpClientFactory"/> is registered.
    /// </summary>
    private static readonly HttpClient _fallbackHttpClient = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
    });

    /// <summary>
    /// Workspace social configuration store.
    /// </summary>
    private readonly ISocialWorkspaceConfigStore _configStore;

    /// <summary>
    /// Root service provider used to lazily resolve optional <see cref="ISecretVault"/> and <see cref="IHttpClientFactory"/> services.
    /// </summary>
    private readonly IServiceProvider _serviceProvider;

    /// <summary>
    /// Optional time provider passed to time-aware social clients.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger instance for platform resolution diagnostics.
    /// </summary>
    private readonly ILogger<DefaultSocialWorkspacePlatformResolver> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="DefaultSocialWorkspacePlatformResolver"/> class.
    /// </summary>
    /// <param name="configStore">The workspace social configuration store.</param>
    /// <param name="serviceProvider">The root service provider for lazy optional service resolution.</param>
    /// <param name="timeProvider">Optional clock instance; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger instance.</param>
    [ActivatorUtilitiesConstructor]
    public DefaultSocialWorkspacePlatformResolver(
        ISocialWorkspaceConfigStore configStore,
        IServiceProvider serviceProvider,
        TimeProvider? timeProvider = null,
        ILogger<DefaultSocialWorkspacePlatformResolver>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(configStore);
        ArgumentNullException.ThrowIfNull(serviceProvider);

        this._configStore = configStore;
        this._serviceProvider = serviceProvider;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<DefaultSocialWorkspacePlatformResolver>.Instance;
    }

    /// <inheritdoc/>
    public async ValueTask<ISocialPlatform?> ResolvePlatformAsync(
        Guid workspaceId,
        string platformId,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            return null;
        }

        string normalized = SocialPlatformSettings.NormalizePlatformId(platformId);
        SocialWorkspaceConfig config = await this._configStore.GetConfigAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        SocialPlatformSettings settings = config.GetPlatform(normalized);
        if (settings.Enabled != true)
        {
            return null;
        }

        ISecretVault? secretVault = this._serviceProvider.GetService<ISecretVault>();
        if (secretVault is null)
        {
            return null;
        }

        HttpClient httpClient = this.ResolveHttpClient();
        return normalized switch
        {
            IntegrationProviderIds.Mastodon => await this.TryCreateMastodonAsync(workspaceId, settings, secretVault, httpClient, cancellationToken).ConfigureAwait(false),
            IntegrationProviderIds.Bluesky => await this.TryCreateBlueskyAsync(workspaceId, settings, secretVault, httpClient, cancellationToken).ConfigureAwait(false),
            IntegrationProviderIds.Threads => await this.TryCreateThreadsAsync(workspaceId, settings, secretVault, httpClient, cancellationToken).ConfigureAwait(false),
            _ => null,
        };
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<ISocialPlatform>> ResolveConfiguredPlatformsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        List<ISocialPlatform> resolved = [];
        foreach (string platformId in SocialWorkspaceDefaults.SupportedPlatformIds)
        {
            ISocialPlatform? platform = await this.ResolvePlatformAsync(workspaceId, platformId, cancellationToken).ConfigureAwait(false);
            if (platform is { IsConfigured: true })
            {
                resolved.Add(platform);
            }
        }

        return resolved;
    }

    /// <summary>
    /// Attempts to construct a configured <see cref="MastodonSocialPlatform"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="settings">Platform settings.</param>
    /// <param name="secretVault">Workspace secret vault.</param>
    /// <param name="httpClient">HTTP client instance.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The constructed platform, or <see langword="null"/> when incomplete or invalid.</returns>
    private async ValueTask<ISocialPlatform?> TryCreateMastodonAsync(
        Guid workspaceId,
        SocialPlatformSettings settings,
        ISecretVault secretVault,
        HttpClient httpClient,
        CancellationToken cancellationToken)
    {
        if (settings.InstanceUrl is null || string.IsNullOrWhiteSpace(settings.LinkedAccountId))
        {
            return null;
        }

        string? token = await secretVault
            .GetSecretValueAsync(workspaceId, SocialWorkspaceDefaults.MastodonAccessTokenSecretKey, cancellationToken)
            .ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        try
        {
            MastodonClient client = new(httpClient, settings.InstanceUrl);
            return new MastodonSocialPlatform(
                client,
                new MastodonPlatformOptions
                {
                    InstanceUri = settings.InstanceUrl,
                    AccessToken = token,
                    AccountId = settings.LinkedAccountId,
                    AccountHandle = settings.LinkedAccountHandle,
                    MaxCharacters = settings.MaxCharacters,
                    DefaultVisibility = settings.DefaultVisibility,
                });
        }
        catch (ArgumentException ex)
        {
            LogPlatformResolutionFailed(this._logger, workspaceId, IntegrationProviderIds.Mastodon, ex);
            return null;
        }
    }

    /// <summary>
    /// Attempts to construct a configured <see cref="BlueskySocialPlatform"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="settings">Platform settings.</param>
    /// <param name="secretVault">Workspace secret vault.</param>
    /// <param name="httpClient">HTTP client instance.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The constructed platform, or <see langword="null"/> when incomplete or invalid.</returns>
    private async ValueTask<ISocialPlatform?> TryCreateBlueskyAsync(
        Guid workspaceId,
        SocialPlatformSettings settings,
        ISecretVault secretVault,
        HttpClient httpClient,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(settings.LinkedAccountId))
        {
            return null;
        }

        string? token = await secretVault
            .GetSecretValueAsync(workspaceId, SocialWorkspaceDefaults.BlueskyAccessTokenSecretKey, cancellationToken)
            .ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        Uri serviceUri = settings.ServiceUrl ?? BlueskyClient.DefaultServiceUri;
        try
        {
            BlueskyClient client = new(httpClient, serviceUri);
            return new BlueskySocialPlatform(
                client,
                new BlueskyPlatformOptions
                {
                    ServiceUri = serviceUri,
                    Did = settings.LinkedAccountId,
                    Handle = settings.LinkedAccountHandle,
                    AccessToken = token,
                    Langs = settings.DefaultLangs,
                });
        }
        catch (ArgumentException ex)
        {
            LogPlatformResolutionFailed(this._logger, workspaceId, IntegrationProviderIds.Bluesky, ex);
            return null;
        }
    }

    /// <summary>
    /// Attempts to construct a configured <see cref="ThreadsSocialPlatform"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="settings">Platform settings.</param>
    /// <param name="secretVault">Workspace secret vault.</param>
    /// <param name="httpClient">HTTP client instance.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The constructed platform, or <see langword="null"/> when incomplete or invalid.</returns>
    private async ValueTask<ISocialPlatform?> TryCreateThreadsAsync(
        Guid workspaceId,
        SocialPlatformSettings settings,
        ISecretVault secretVault,
        HttpClient httpClient,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(settings.LinkedAccountId))
        {
            return null;
        }

        string? token = await secretVault
            .GetSecretValueAsync(workspaceId, SocialWorkspaceDefaults.ThreadsAccessTokenSecretKey, cancellationToken)
            .ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        ThreadsClient client = new(httpClient, this._timeProvider);
        return new ThreadsSocialPlatform(
            client,
            new ThreadsPlatformOptions
            {
                UserId = settings.LinkedAccountId,
                Username = settings.LinkedAccountHandle,
                AccessToken = token,
            });
    }

    /// <summary>
    /// Resolves an <see cref="HttpClient"/> from <see cref="IHttpClientFactory"/> when registered, falling back to a shared pooled client.
    /// </summary>
    /// <returns>An <see cref="HttpClient"/> instance.</returns>
    private HttpClient ResolveHttpClient()
    {
        IHttpClientFactory? factory = this._serviceProvider.GetService<IHttpClientFactory>();
        return factory is not null ? factory.CreateClient(nameof(DefaultSocialWorkspacePlatformResolver)) : _fallbackHttpClient;
    }

    /// <summary>
    /// Logs a warning when constructing a social platform client fails validation.
    /// </summary>
    /// <param name="logger">The target logger.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The social platform identifier.</param>
    /// <param name="exception">The validation failure.</param>
    [LoggerMessage(
        EventId = 2,
        Level = LogLevel.Warning,
        Message = "Failed to construct social platform client for workspace {WorkspaceId} ({PlatformId}).")]
    private static partial void LogPlatformResolutionFailed(
        ILogger logger,
        Guid workspaceId,
        string platformId,
        Exception exception);
}

/// <summary>
/// Evaluates per-platform grapheme, character, and UTF-8 byte counts and enforces <see cref="SocialOverflowBehaviors"/>.
/// </summary>
internal static class SocialPostTextFormatter
{
    /// <summary>
    /// Computes preview metrics and final text for <paramref name="text"/> targeting <paramref name="platformId"/>.
    /// </summary>
    /// <param name="platformId">The canonical lowercase platform identifier.</param>
    /// <param name="displayName">The platform display name.</param>
    /// <param name="text">The rendered text body.</param>
    /// <param name="settings">The platform configuration record.</param>
    /// <returns>A <see cref="SocialAutoPostPreviewItem"/> containing exact counts and overflow outcomes.</returns>
    public static SocialAutoPostPreviewItem Evaluate(
        string platformId,
        string displayName,
        string text,
        SocialPlatformSettings settings)
    {
        string normalizedPlatform = SocialPlatformSettings.NormalizePlatformId(platformId);
        string input = text ?? string.Empty;
        int originalGraphemes = new StringInfo(input).LengthInTextElements;
        int originalChars = input.Length;
        int originalBytes = Encoding.UTF8.GetByteCount(input);
        int maxCharacters = settings.GetEffectiveMaxCharacters(normalizedPlatform);
        int? maxUtf8Bytes = normalizedPlatform switch
        {
            IntegrationProviderIds.Bluesky => BlueskyRichTextHelper.MaxUtf8Bytes,
            IntegrationProviderIds.Threads => ThreadsClient.MaxTextUtf8Bytes,
            _ => null,
        };

        bool overflows = originalGraphemes > maxCharacters || (maxUtf8Bytes.HasValue && originalBytes > maxUtf8Bytes.Value);
        SocialOverflowBehaviors behavior = settings.GetEffectiveOverflowBehavior();

        if (!overflows)
        {
            return new SocialAutoPostPreviewItem(
                normalizedPlatform,
                displayName,
                input,
                originalGraphemes,
                originalChars,
                originalBytes,
                input,
                originalGraphemes,
                originalChars,
                originalBytes,
                WasTruncated: false,
                WasRejected: false,
                behavior);
        }

        if (behavior == SocialOverflowBehaviors.Reject)
        {
            string reason = maxUtf8Bytes.HasValue
                ? $"Post exceeds {displayName} limit ({originalGraphemes}/{maxCharacters} graphemes, {originalBytes}/{maxUtf8Bytes.Value} UTF-8 bytes)."
                : $"Post exceeds {displayName} limit ({originalGraphemes}/{maxCharacters} graphemes).";
            return new SocialAutoPostPreviewItem(
                normalizedPlatform,
                displayName,
                input,
                originalGraphemes,
                originalChars,
                originalBytes,
                input,
                originalGraphemes,
                originalChars,
                originalBytes,
                WasTruncated: false,
                WasRejected: true,
                behavior,
                reason);
        }

        string truncated = normalizedPlatform switch
        {
            IntegrationProviderIds.Bluesky => BlueskyRichTextHelper.Truncate(input, maxCharacters, BlueskyRichTextHelper.MaxUtf8Bytes),
            IntegrationProviderIds.Threads => ThreadsClient.TruncateText(input, maxCharacters, ThreadsClient.MaxTextUtf8Bytes),
            _ => MastodonClient.TruncateStatusText(input, maxCharacters),
        };

        int finalGraphemes = new StringInfo(truncated).LengthInTextElements;
        int finalBytes = Encoding.UTF8.GetByteCount(truncated);
        return new SocialAutoPostPreviewItem(
            normalizedPlatform,
            displayName,
            input,
            originalGraphemes,
            originalChars,
            originalBytes,
            truncated,
            finalGraphemes,
            truncated.Length,
            finalBytes,
            WasTruncated: true,
            WasRejected: false,
            behavior);
    }

    /// <summary>
    /// Returns the human-readable display name for a canonical social platform identifier.
    /// </summary>
    /// <param name="platformId">The canonical lowercase platform identifier.</param>
    /// <returns>The display name string.</returns>
    public static string GetDisplayName(string platformId)
    {
        string normalized = SocialPlatformSettings.NormalizePlatformId(platformId);
        return normalized switch
        {
            IntegrationProviderIds.Mastodon => "Mastodon",
            IntegrationProviderIds.Bluesky => "Bluesky",
            IntegrationProviderIds.Threads => "Threads",
            _ => normalized,
        };
    }
}
