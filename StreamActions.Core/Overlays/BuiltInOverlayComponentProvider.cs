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

namespace StreamActions.Core.Overlays;

/// <summary>
/// Contributes the 18 built-in StreamActions browser-source overlay components across Alerts &amp; Media, Live Data, Interactive / Info, and Static Primitives.
/// </summary>
public sealed class BuiltInOverlayComponentProvider : IOverlayComponentProvider
{
    /// <summary>
    /// Cached immutable list of the 18 built-in overlay component descriptors.
    /// </summary>
    private static readonly IReadOnlyList<OverlayComponentDescriptor> _components =
    [
        // Alerts & Media
        new(
            ComponentId: "alert_box",
            PlatformId: "core",
            DisplayName: "Alert Box",
            Description: "Displays queued follow, subscription, cheer, raid, and channel point alerts with variation rules.",
            RequiredPermissionKey: BuiltInPermissionKeys.FeatureAlerts,
            Category: "Alerts & Media",
            SupportedVariables:
            [
                new("username", "Triggering user login name", "streamviewer"),
                new("display_name", "Triggering user display name", "StreamViewer"),
                new("amount", "Numeric amount (bits, currency, or viewers)", "500"),
                new("currency", "Currency or unit label", "bits"),
                new("months", "Cumulative subscription months", "12"),
                new("tier", "Subscription tier", "Tier 1"),
                new("message", "Viewer-supplied alert message", "Love the stream!"),
                new("raiders", "Incoming raid viewer count", "42"),
                new("reward_title", "Channel Point reward title", "Hydrate"),
                new("event_type", "Normalized alert event category", "cheer"),
                new("channel", "Target channel name", "Broadcaster"),
            ],
            DefaultConfigJson: "{\"defaultMediaAssetId\":null,\"defaultAudioAssetId\":null,\"ttsEnabled\":false,\"ttsVoice\":\"default\",\"ttsMinAmount\":0,\"queueMode\":\"fifo\"}",
            DefaultWidth: 520,
            DefaultHeight: 260,
            RendererType: "alert_box"),

        new(
            ComponentId: "audio_soundboard",
            PlatformId: "core",
            DisplayName: "Audio / Soundboard",
            Description: "Plays workspace audio clips triggered by alerts, commands, or Action Blocks.",
            RequiredPermissionKey: BuiltInPermissionKeys.FeatureSoundboard,
            Category: "Alerts & Media",
            SupportedVariables:
            [
                new("username", "Triggering user login name", "streamviewer"),
                new("sound_name", "Soundboard clip display name", "Airhorn"),
                new("hook", "Soundboard trigger hook key", "airhorn"),
            ],
            DefaultConfigJson: "{\"audioAssetId\":null,\"hook\":\"default\",\"volume\":1.0,\"overlap\":true}",
            DefaultWidth: 220,
            DefaultHeight: 80,
            RendererType: "audio_soundboard"),

        new(
            ComponentId: "raid_clip_player",
            PlatformId: "core",
            DisplayName: "Raid Clip Player",
            Description: "Automatically plays a recent highlight clip from an incoming raider channel.",
            RequiredPermissionKey: BuiltInPermissionKeys.FeatureAlerts,
            Category: "Alerts & Media",
            SupportedVariables:
            [
                new("raider", "Incoming raider login name", "raiderchannel"),
                new("raider_display_name", "Incoming raider display name", "RaiderChannel"),
                new("viewers", "Incoming raid viewer count", "85"),
                new("clip_title", "Selected clip title", "Insane Clutch!"),
                new("game_name", "Clipped game or category name", "Just Chatting"),
            ],
            DefaultConfigJson: "{\"maxDurationSeconds\":30,\"volume\":0.8,\"autoPlay\":true}",
            DefaultWidth: 640,
            DefaultHeight: 360,
            RendererType: "raid_clip_player"),

        new(
            ComponentId: "flying_emotes",
            PlatformId: "core",
            DisplayName: "Flying Emotes",
            Description: "Animates chat and cheer emotes across the overlay canvas with physics and combo triggers.",
            RequiredPermissionKey: BuiltInPermissionKeys.FeatureOverlays,
            Category: "Alerts & Media",
            SupportedVariables:
            [
                new("emote_code", "Emote code token", "Kappa"),
                new("emote_provider", "Emote provider identifier", "twitch"),
                new("emote_id", "Provider-specific emote identifier", "25"),
                new("username", "Sender login name", "streamviewer"),
            ],
            DefaultConfigJson: "{\"emoteSizePx\":56,\"maxSimultaneous\":40,\"speedMultiplier\":1.0,\"gravity\":0.25,\"comboOnly\":false,\"comboThreshold\":3,\"allowedProviders\":[\"twitch\",\"bttv\",\"ffz\",\"7tv\"]}",
            DefaultWidth: 1920,
            DefaultHeight: 1080,
            RendererType: "flying_emotes"),

        new(
            ComponentId: "bits_cup",
            PlatformId: "core",
            DisplayName: "Bits Cup",
            Description: "Physics-driven cup container that fills with cheering bits, emotes, or tokens.",
            RequiredPermissionKey: BuiltInPermissionKeys.FeatureOverlays,
            Category: "Alerts & Media",
            SupportedVariables:
            [
                new("username", "Cheering user login name", "streamviewer"),
                new("amount", "Cheer amount", "100"),
                new("total_amount", "Cumulative cup total", "2450"),
                new("currency", "Currency or token label", "bits"),
            ],
            DefaultConfigJson: "{\"cupBackgroundAssetId\":null,\"cupForegroundAssetId\":null,\"cupShape\":\"pint\",\"fillPhysics\":true,\"maxItems\":150,\"resetOnStreamStart\":false}",
            DefaultWidth: 360,
            DefaultHeight: 420,
            RendererType: "bits_cup"),

        // Live Data
        new(
            ComponentId: "countdown_timer",
            PlatformId: "core",
            DisplayName: "Countdown Timer",
            Description: "Displays a live synchronized subathon or event countdown timer.",
            RequiredPermissionKey: BuiltInPermissionKeys.FeatureTimers,
            Category: "Live Data",
            SupportedVariables:
            [
                new("timer_name", "Countdown timer display name", "Subathon"),
                new("remaining", "Formatted remaining time", "01:24:15"),
                new("hours", "Remaining hours", "01"),
                new("minutes", "Remaining minutes", "24"),
                new("seconds", "Remaining seconds", "15"),
                new("status", "Timer run state", "Running"),
            ],
            DefaultConfigJson: "{\"timerId\":null,\"format\":\"HH:mm:ss\",\"showLabel\":true}",
            DefaultWidth: 360,
            DefaultHeight: 120,
            RendererType: "countdown_timer"),

        new(
            ComponentId: "animated_counter",
            PlatformId: "core",
            DisplayName: "Animated Counter",
            Description: "Renders a live workspace counter with animated numeric transitions.",
            RequiredPermissionKey: BuiltInPermissionKeys.FeatureCounters,
            Category: "Live Data",
            SupportedVariables:
            [
                new("counter_name", "Counter identifier", "deaths"),
                new("value", "Current counter value", "42"),
                new("previous_value", "Previous counter value", "41"),
                new("delta", "Change from previous update", "+1"),
            ],
            DefaultConfigJson: "{\"counterName\":\"deaths\",\"animateDurationMs\":600,\"prefix\":\"\",\"suffix\":\"\"}",
            DefaultWidth: 320,
            DefaultHeight: 110,
            RendererType: "animated_counter"),

        new(
            ComponentId: "goal_bar",
            PlatformId: "core",
            DisplayName: "Goal Bar",
            Description: "Tracks follower, subscriber, or bit progress toward a configurable target.",
            RequiredPermissionKey: BuiltInPermissionKeys.FeatureOverlays,
            Category: "Live Data",
            SupportedVariables:
            [
                new("goal_title", "Goal title", "Sub Goal"),
                new("current", "Current progress value", "68"),
                new("target", "Goal target value", "100"),
                new("percent", "Completion percentage", "68%"),
                new("remaining", "Amount remaining to reach target", "32"),
            ],
            DefaultConfigJson: "{\"goalType\":\"followers\",\"targetValue\":100,\"currentValue\":0,\"barColor\":\"#9146ff\",\"backgroundAssetId\":null}",
            DefaultWidth: 500,
            DefaultHeight: 90,
            RendererType: "goal_bar"),

        new(
            ComponentId: "event_list",
            PlatformId: "core",
            DisplayName: "Event List / Recent Activity",
            Description: "Displays a live scrolling feed of recent follows, subscriptions, cheers, and raids.",
            RequiredPermissionKey: BuiltInPermissionKeys.FeatureOverlays,
            Category: "Live Data",
            SupportedVariables:
            [
                new("username", "Event actor username", "streamviewer"),
                new("event_type", "Event category label", "Sub"),
                new("detail", "Event summary detail", "Tier 1 (3 months)"),
                new("amount", "Optional numeric amount", "500"),
                new("timestamp", "Formatted event timestamp", "12:34"),
            ],
            DefaultConfigJson: "{\"maxItems\":5,\"showFollows\":true,\"showSubs\":true,\"showCheers\":true,\"showRaids\":true}",
            DefaultWidth: 420,
            DefaultHeight: 320,
            RendererType: "event_list"),

        new(
            ComponentId: "chat_box",
            PlatformId: "core",
            DisplayName: "On-Screen Chat Box",
            Description: "Renders live chat messages with badges, role colors, and platform emotes.",
            RequiredPermissionKey: BuiltInPermissionKeys.FeatureOverlays,
            Category: "Live Data",
            SupportedVariables:
            [
                new("username", "Chatter login name", "streamviewer"),
                new("display_name", "Chatter display name", "StreamViewer"),
                new("message", "Sanitized chat message content", "Hello everyone!"),
                new("color", "Chatter name color", "#9146ff"),
                new("badges", "Formatted badge list", "Subscriber"),
            ],
            DefaultConfigJson: "{\"maxMessages\":25,\"fadeAfterSeconds\":0,\"showBadges\":true,\"showEmotes\":true,\"hideCommands\":true}",
            DefaultWidth: 460,
            DefaultHeight: 480,
            RendererType: "chat_box"),

        // Interactive / Info
        new(
            ComponentId: "poll_prediction",
            PlatformId: "core",
            DisplayName: "Poll / Prediction",
            Description: "Shows live poll or prediction options, vote counts, and winning outcome.",
            RequiredPermissionKey: BuiltInPermissionKeys.FeatureOverlays,
            Category: "Interactive / Info",
            SupportedVariables:
            [
                new("title", "Poll or prediction title", "Next Boss?"),
                new("status", "Current poll/prediction status", "Open"),
                new("total_votes", "Total cast votes or points", "154"),
                new("remaining", "Remaining time formatted", "01:30"),
                new("winning_option", "Currently leading option", "Option A"),
            ],
            DefaultConfigJson: "{\"mode\":\"auto\",\"showPercentages\":true,\"hideWhenInactive\":true}",
            DefaultWidth: 480,
            DefaultHeight: 280,
            RendererType: "poll_prediction"),

        new(
            ComponentId: "viewer_queue",
            PlatformId: "core",
            DisplayName: "Viewer Queue",
            Description: "Displays the active viewer queue roster and next up participants.",
            RequiredPermissionKey: BuiltInPermissionKeys.FeatureOverlays,
            Category: "Interactive / Info",
            SupportedVariables:
            [
                new("queue_title", "Viewer queue title", "Community Games"),
                new("queue_count", "Total waiting entries", "12"),
                new("next_user", "Next participant display name", "StreamViewer"),
                new("status", "Queue open/closed status", "Open"),
            ],
            DefaultConfigJson: "{\"queueId\":null,\"maxVisibleEntries\":10,\"showPosition\":true}",
            DefaultWidth: 420,
            DefaultHeight: 320,
            RendererType: "viewer_queue"),

        new(
            ComponentId: "raffle_giveaway",
            PlatformId: "core",
            DisplayName: "Raffle / Giveaway",
            Description: "Displays active raffle entry instructions, ticket counts, and winner reveals.",
            RequiredPermissionKey: BuiltInPermissionKeys.FeatureOverlays,
            Category: "Interactive / Info",
            SupportedVariables:
            [
                new("raffle_title", "Giveaway title", "Gift Sub Raffle"),
                new("keyword", "Chat entry keyword", "!enter"),
                new("entry_count", "Total participant entries", "48"),
                new("winner_name", "Selected winner display name", "LuckyViewer"),
                new("status", "Raffle lifecycle state", "Open"),
            ],
            DefaultConfigJson: "{\"raffleId\":null,\"showEntries\":true,\"celebrateWinner\":true}",
            DefaultWidth: 460,
            DefaultHeight: 260,
            RendererType: "raffle_giveaway"),

        new(
            ComponentId: "now_playing",
            PlatformId: "core",
            DisplayName: "Now Playing / Song Request Info",
            Description: "Displays metadata for the currently playing song request without embedding video players.",
            RequiredPermissionKey: BuiltInPermissionKeys.FeatureOverlays,
            Category: "Interactive / Info",
            SupportedVariables:
            [
                new("title", "Current track title", "Synthwave Mix"),
                new("channel", "Track artist or channel name", "RetroWave FM"),
                new("requester", "Requesting viewer display name", "MusicFan"),
                new("duration", "Formatted track duration", "03:45"),
                new("queue_length", "Remaining queued tracks", "4"),
            ],
            DefaultConfigJson: "{\"showThumbnail\":true,\"showRequester\":true,\"hideWhenEmpty\":true,\"metadataOnly\":true}",
            DefaultWidth: 480,
            DefaultHeight: 130,
            RendererType: "now_playing"),

        // Static Primitives
        new(
            ComponentId: "text_label",
            PlatformId: "core",
            DisplayName: "Text / Label",
            Description: "Static or variable-bound formatted text banner rendered via paired template tags.",
            RequiredPermissionKey: BuiltInPermissionKeys.FeatureOverlays,
            Category: "Static Primitives",
            SupportedVariables:
            [
                new("channel", "Workspace channel display name", "Broadcaster"),
                new("game", "Current stream game or category", "Software & Game Development"),
                new("title", "Current stream title", "Building StreamActions!"),
                new("viewer_count", "Current live viewer count", "128"),
                new("date", "Current UTC date", "2026-12-20"),
                new("time", "Current UTC time", "20:00"),
            ],
            DefaultConfigJson: "{\"textAlign\":\"left\",\"fontSizePx\":28,\"color\":\"#ffffff\"}",
            DefaultWidth: 360,
            DefaultHeight: 80,
            RendererType: "text_label"),

        new(
            ComponentId: "image_gif",
            PlatformId: "core",
            DisplayName: "Image / GIF",
            Description: "Renders an uploaded image or animated GIF/WebP asset from the workspace Media VFS.",
            RequiredPermissionKey: BuiltInPermissionKeys.FeatureOverlays,
            Category: "Static Primitives",
            SupportedVariables:
            [
                new("asset_name", "Referenced Media VFS asset display name", "channel-logo.png"),
            ],
            DefaultConfigJson: "{\"mediaAssetId\":null,\"fitMode\":\"contain\",\"altText\":\"\"}",
            DefaultWidth: 320,
            DefaultHeight: 320,
            RendererType: "image_gif"),

        new(
            ComponentId: "looping_video",
            PlatformId: "core",
            DisplayName: "Looping Video",
            Description: "Renders a looping WebM or MP4 video asset from the workspace Media VFS.",
            RequiredPermissionKey: BuiltInPermissionKeys.FeatureOverlays,
            Category: "Static Primitives",
            SupportedVariables:
            [
                new("asset_name", "Referenced Media VFS video display name", "frame-loop.webm"),
            ],
            DefaultConfigJson: "{\"mediaAssetId\":null,\"loop\":true,\"muted\":true,\"volume\":0.0,\"fitMode\":\"cover\"}",
            DefaultWidth: 480,
            DefaultHeight: 270,
            RendererType: "looping_video"),

        new(
            ComponentId: "shape_box",
            PlatformId: "core",
            DisplayName: "Shape / Box",
            Description: "Configurable rectangle, rounded card, or accent frame background primitive.",
            RequiredPermissionKey: BuiltInPermissionKeys.FeatureOverlays,
            Category: "Static Primitives",
            SupportedVariables:
            [
                new("label", "Optional box label text", "Live"),
            ],
            DefaultConfigJson: "{\"shape\":\"rectangle\",\"fillColor\":\"#18181b\",\"borderColor\":\"#9146ff\",\"borderWidthPx\":2,\"borderRadiusPx\":12,\"opacity\":0.85}",
            DefaultWidth: 320,
            DefaultHeight: 180,
            RendererType: "shape_box"),
    ];

    /// <inheritdoc/>
    public IReadOnlyList<OverlayComponentDescriptor> GetOverlayComponents() => _components;
}
