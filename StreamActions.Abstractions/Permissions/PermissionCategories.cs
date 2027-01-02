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

namespace StreamActions.Abstractions.Permissions;

/// <summary>
/// Defines the built-in permission category names.
/// </summary>
public static class PermissionCategories
{
    /// <summary>
    /// Category for globally gated workspace feature toggles (<c>feature.*</c>).
    /// </summary>
    public const string Features = "Features";

    /// <summary>
    /// Category for web panel user interface permissions (<c>ui.*</c>).
    /// </summary>
    public const string Ui = "UI";

    /// <summary>
    /// Category for chat and channel moderation permissions (<c>moderation.*</c>).
    /// </summary>
    public const string Moderation = "Moderation";

    /// <summary>
    /// Category for executable bot and chat actions (<c>action.*</c>).
    /// </summary>
    public const string Actions = "Actions";

    /// <summary>
    /// Name of the built-in Tier 1 global permission group seeded with default global feature grants and assigned to all workspaces.
    /// </summary>
    public const string DefaultWorkspacePlanGroupName = "Default Workspace Plan";
}

/// <summary>
/// Defines all built-in permission keys seeded into <see cref="IPermissionRegistry"/>.
/// </summary>
public static class BuiltInPermissionKeys
{
    /// <summary>
    /// Name of the built-in Tier 1 global permission group seeded with default global feature grants and assigned to all workspaces.
    /// </summary>
    public const string DefaultWorkspacePlanGroupName = PermissionCategories.DefaultWorkspacePlanGroupName;

    /// <summary>
    /// Enables custom chat commands within a workspace.
    /// </summary>
    public const string FeatureCustomCommands = "feature.custom_commands";

    /// <summary>
    /// Enables scheduled chat timers within a workspace.
    /// </summary>
    public const string FeatureTimers = "feature.timers";

    /// <summary>
    /// Enables channel quotes within a workspace.
    /// </summary>
    public const string FeatureQuotes = "feature.quotes";

    /// <summary>
    /// Enables channel counters within a workspace.
    /// </summary>
    public const string FeatureCounters = "feature.counters";

    /// <summary>
    /// Enables automated chat moderation within a workspace.
    /// </summary>
    public const string FeatureModeration = "feature.moderation";

    /// <summary>
    /// Enables viewer loyalty points within a workspace.
    /// </summary>
    public const string FeatureLoyalty = "feature.loyalty";

    /// <summary>
    /// Enables browser source overlays within a workspace.
    /// </summary>
    public const string FeatureOverlays = "feature.overlays";

    /// <summary>
    /// Enables uploading custom media assets to workspace overlays.
    /// </summary>
    public const string FeatureOverlaysMediaUpload = "feature.overlays.media_upload";

    /// <summary>
    /// Enables authoring custom CSS on workspace overlays.
    /// </summary>
    public const string FeatureOverlaysCustomCss = "feature.overlays.custom_css";

    /// <summary>
    /// Enables loading external font stylesheets within workspace overlays.
    /// </summary>
    public const string FeatureOverlaysExternalFonts = "feature.overlays.external_fonts";

    /// <summary>
    /// Enables soundboard playback within a workspace.
    /// </summary>
    public const string FeatureSoundboard = "feature.soundboard";

    /// <summary>
    /// Enables stream alert triggers within a workspace.
    /// </summary>
    public const string FeatureAlerts = "feature.alerts";

    /// <summary>
    /// Enables anonymous viewer access to the public workspace portal.
    /// </summary>
    public const string FeaturePublicAnonymousAccess = "feature.public.anonymous_access";

    /// <summary>
    /// Enables viewer login on the public workspace portal.
    /// </summary>
    public const string FeaturePublicViewerLogin = "feature.public.viewer_login";

    /// <summary>
    /// Enables interactive viewer actions on the public workspace portal.
    /// </summary>
    public const string FeaturePublicViewerActions = "feature.public.viewer_actions";

    /// <summary>
    /// Enables connecting the Discord add-on platform adapter within a workspace.
    /// </summary>
    public const string FeatureAddonDiscord = "feature.addon.discord";

    /// <summary>
    /// Enables creating and operating a standalone Discord primary workspace without a streaming platform anchor.
    /// </summary>
    public const string FeaturePlatformDiscordStandalone = "feature.platform.discord.standalone";

    /// <summary>
    /// Enables bounded in-memory Discord message caching for moderation and deletion audit logging.
    /// </summary>
    public const string FeatureDiscordMessageCache = "feature.discord.message_cache";

    /// <summary>
    /// Enables user-authored JavaScript execution in the ClearScript V8 sandbox within a workspace.
    /// </summary>
    public const string FeatureScriptingClearScript = "feature.scripting.clearscript";

    /// <summary>
    /// Allows workspace ClearScript scripts to remain permanently loaded in memory across stream sessions.
    /// </summary>
    public const string FeatureScriptingClearScriptPersistent = "feature.scripting.clearscript.persistent";

    /// <summary>
    /// Allows Timer and Cron Action Block profiles to execute outside of live stream sessions and the 30-minute post-stream grace period.
    /// </summary>
    public const string FeatureActionBlocksOfflineSchedule = "feature.action_blocks.offline_schedule";

    /// <summary>
    /// Enables third-party plugin execution within a workspace.
    /// </summary>
    public const string FeaturePlugins = "feature.plugins";

    /// <summary>
    /// Enables configuring and using custom per-workspace platform OAuth application credentials.
    /// </summary>
    public const string FeatureCustomOAuthApp = "feature.custom_oauth_app";

    /// <summary>
    /// Enables connecting and using a custom per-workspace bot chat account.
    /// </summary>
    public const string FeatureCustomBotAccount = "feature.custom_bot_account";

    /// <summary>
    /// Enables configuring and using custom per-workspace external OIDC identity providers.
    /// </summary>
    public const string FeatureCustomOidcProvider = "feature.custom_oidc_provider";

    /// <summary>
    /// Allows accessing the workspace web panel.
    /// </summary>
    public const string UiPanelAccess = "ui.panel.access";

    /// <summary>
    /// Allows viewing the workspace dashboard in the web panel.
    /// </summary>
    public const string UiDashboardView = "ui.dashboard.view";

    /// <summary>
    /// Allows viewing custom commands in the web panel.
    /// </summary>
    public const string UiCommandsView = "ui.commands.view";

    /// <summary>
    /// Allows creating custom commands in the web panel.
    /// </summary>
    public const string UiCommandsCreate = "ui.commands.create";

    /// <summary>
    /// Allows creating, editing, and deleting custom commands in the web panel.
    /// </summary>
    public const string UiCommandsEdit = "ui.commands.edit";

    /// <summary>
    /// Allows enabling and disabling custom commands in the web panel.
    /// </summary>
    public const string UiCommandsToggle = "ui.commands.toggle";

    /// <summary>
    /// Allows deleting custom commands in the web panel.
    /// </summary>
    public const string UiCommandsDelete = "ui.commands.delete";

    /// <summary>
    /// Allows editing built-in command settings and overrides in the web panel.
    /// </summary>
    public const string UiCommandsBuiltinEdit = "ui.commands.builtin.edit";

    /// <summary>
    /// Allows editing custom command script routines in the web panel.
    /// </summary>
    public const string UiCommandsScriptEdit = "ui.commands.script.edit";

    /// <summary>
    /// Allows viewing workspace secrets metadata in the web panel.
    /// </summary>
    public const string UiSecretsView = "ui.secrets.view";

    /// <summary>
    /// Allows creating, updating, and deleting workspace secrets in the web panel.
    /// </summary>
    public const string UiSecretsManage = "ui.secrets.manage";

    /// <summary>
    /// Allows creating, rotating, revoking, and configuring verifier tokens in the web panel.
    /// </summary>
    public const string UiTokensManage = "ui.tokens.manage";

    /// <summary>
    /// Allows viewing scheduled chat timers in the web panel.
    /// </summary>
    public const string UiTimersView = "ui.timers.view";

    /// <summary>
    /// Allows managing timers in the web panel.
    /// </summary>
    public const string UiTimersManage = "ui.timers.manage";

    /// <summary>
    /// Allows viewing countdown timers in the web panel.
    /// </summary>
    public const string UiCountdownTimersView = "ui.countdown_timers.view";

    /// <summary>
    /// Allows creating, editing, controlling, and deleting countdown timers in the web panel.
    /// </summary>
    public const string UiCountdownTimersManage = "ui.countdown_timers.manage";

    /// <summary>
    /// Allows viewing channel quotes in the web panel.
    /// </summary>
    public const string UiQuotesView = "ui.quotes.view";

    /// <summary>
    /// Allows managing quotes in the web panel.
    /// </summary>
    public const string UiQuotesManage = "ui.quotes.manage";

    /// <summary>
    /// Allows managing counters in the web panel.
    /// </summary>
    public const string UiCountersManage = "ui.counters.manage";

    /// <summary>
    /// Allows viewing moderation settings, filters, and activity in the web panel.
    /// </summary>
    public const string UiModerationView = "ui.moderation.view";

    /// <summary>
    /// Allows managing moderation settings and filters in the web panel.
    /// </summary>
    public const string UiModerationManage = "ui.moderation.manage";

    /// <summary>
    /// Allows managing workspace permission groups and overrides in the web panel.
    /// </summary>
    public const string UiPermissionsManage = "ui.permissions.manage";

    /// <summary>
    /// Allows managing general workspace settings in the web panel.
    /// </summary>
    public const string UiSettingsManage = "ui.settings.manage";

    /// <summary>
    /// Allows viewing the workspace audit log in the web panel.
    /// </summary>
    public const string UiAuditLogView = "ui.audit_log.view";

    /// <summary>
    /// Allows viewing viewer loyalty points, leaderboards, and settings in the web panel.
    /// </summary>
    public const string UiLoyaltyView = "ui.loyalty.view";

    /// <summary>
    /// Allows managing viewer loyalty points and settings in the web panel and chat templates.
    /// </summary>
    public const string UiLoyaltyManage = "ui.loyalty.manage";

    /// <summary>
    /// Allows creating or editing command actions that assign or remove Discord roles.
    /// </summary>
    public const string UiCommandsActionsDiscordRoles = "ui.commands.actions.discord_roles";

    /// <summary>
    /// Allows viewing running Action Block flows and loaded ClearScript V8 instances in the workspace Task Manager.
    /// </summary>
    public const string UiTaskManagerView = "ui.task_manager.view";

    /// <summary>
    /// Allows terminating running Action Block flows and unloading ClearScript V8 script instances in the workspace Task Manager.
    /// </summary>
    public const string UiTaskManagerTerminate = "ui.task_manager.terminate";

    /// <summary>
    /// Allows viewing browser source overlay configuration and live status in the web panel.
    /// </summary>
    public const string UiOverlaysView = "ui.overlays.view";

    /// <summary>
    /// Allows creating, editing, and deleting browser source overlays and components in the web panel.
    /// </summary>
    public const string UiOverlaysEdit = "ui.overlays.edit";

    /// <summary>
    /// Allows editing custom CSS and font configuration on workspace overlays in the web panel.
    /// </summary>
    public const string UiOverlaysCss = "ui.overlays.css";

    /// <summary>
    /// Allows uploading, browsing, and deleting workspace overlay media assets in the web panel.
    /// </summary>
    public const string UiOverlaysMediaManage = "ui.overlays.media.manage";

    /// <summary>
    /// Allows viewing and rotating private browser source overlay URLs in the web panel.
    /// </summary>
    public const string UiOverlaysUrlView = "ui.overlays.url.view";

    /// <summary>
    /// Allows triggering emergency overlay pause, TTS mute, and skip controls in the web panel.
    /// </summary>
    public const string UiOverlaysPanic = "ui.overlays.panic";

    /// <summary>
    /// Allows managing queued overlay announcements (reordering, replaying, playing next, or clearing) in the web panel.
    /// </summary>
    public const string UiOverlaysQueueManage = "ui.overlays.queue.manage";

    /// <summary>
    /// Allows approving or rejecting held overlay announcements in the moderation queue.
    /// </summary>
    public const string UiOverlaysQueueModerate = "ui.overlays.queue.moderate";

    /// <summary>
    /// Allows viewing localization strings and workspace overrides in the web panel.
    /// </summary>
    public const string UiLocalizationView = "ui.localization.view";

    /// <summary>
    /// Allows editing workspace localization overrides in the web panel.
    /// </summary>
    public const string UiLocalizationEdit = "ui.localization.edit";

    /// <summary>
    /// Allows viewing workspace key-value datastore entries in the web panel.
    /// </summary>
    public const string UiDatastoreView = "ui.datastore.view";

    /// <summary>
    /// Allows creating and updating workspace key-value datastore entries in the web panel.
    /// </summary>
    public const string UiDatastoreEdit = "ui.datastore.edit";

    /// <summary>
    /// Allows deleting workspace key-value datastore entries in the web panel.
    /// </summary>
    public const string UiDatastoreDelete = "ui.datastore.delete";

    /// <summary>
    /// Allows rolling back eligible configuration changes from the workspace audit log.
    /// </summary>
    public const string UiAuditLogRollback = "ui.audit_log.rollback";

    /// <summary>
    /// Allows exporting and importing portable workspace backup archives in the web panel.
    /// </summary>
    public const string UiWorkspaceBackup = "ui.workspace.backup";

    /// <summary>
    /// Allows previewing and importing legacy chatbot data into the workspace in the web panel.
    /// </summary>
    public const string UiWorkspaceMigration = "ui.workspace.migration";

    /// <summary>
    /// Allows viewing polls and option results in the web panel.
    /// </summary>
    public const string UiPollsView = "ui.polls.view";

    /// <summary>
    /// Allows creating, editing, opening, locking, closing, resetting, and deleting polls in the web panel.
    /// </summary>
    public const string UiPollsManage = "ui.polls.manage";

    /// <summary>
    /// Allows viewing viewer queues and waiting lists in the web panel.
    /// </summary>
    public const string UiQueuesView = "ui.queues.view";

    /// <summary>
    /// Allows creating, opening, locking, closing, and clearing viewer queues in the web panel.
    /// </summary>
    public const string UiQueuesManage = "ui.queues.manage";

    /// <summary>
    /// Allows picking or advancing entrants from viewer queues in the web panel.
    /// </summary>
    public const string UiQueuesPick = "ui.queues.pick";

    /// <summary>
    /// Allows viewing the song request queue, backup playlist, and player in the web panel.
    /// </summary>
    public const string UiSongsView = "ui.songs.view";

    /// <summary>
    /// Allows promoting, skipping, removing, blocking, and configuring song requests in the web panel.
    /// </summary>
    public const string UiSongsManage = "ui.songs.manage";

    /// <summary>
    /// Allows viewing giveaways and entrants in the web panel.
    /// </summary>
    public const string UiGiveawaysView = "ui.giveaways.view";

    /// <summary>
    /// Allows creating, editing, opening, locking, closing, and deleting giveaways in the web panel.
    /// </summary>
    public const string UiGiveawaysManage = "ui.giveaways.manage";

    /// <summary>
    /// Allows drawing and rerolling giveaway winners in the web panel.
    /// </summary>
    public const string UiGiveawaysDraw = "ui.giveaways.draw";

    /// <summary>
    /// Allows viewing betting pools, wagers, and payout ratios in the web panel.
    /// </summary>
    public const string UiBettingView = "ui.betting.view";

    /// <summary>
    /// Allows opening, locking, resolving, and canceling betting pools in the web panel.
    /// </summary>
    public const string UiBettingManage = "ui.betting.manage";

    /// <summary>
    /// Allows viewing Action Block profiles, tasks, and condition rules in the web panel.
    /// </summary>
    public const string UiActionBlocksView = "ui.action_blocks.view";

    /// <summary>
    /// Allows creating, editing, testing, and deleting Action Block profiles and tasks in the web panel.
    /// </summary>
    public const string UiActionBlocksManage = "ui.action_blocks.manage";

    /// <summary>
    /// Allows viewing workspace ClearScript V8 scripts and virtual files in the web panel.
    /// </summary>
    public const string UiScriptsView = "ui.scripts.view";

    /// <summary>
    /// Allows viewing public commands on the public workspace portal.
    /// </summary>
    public const string UiPublicCommandsView = "ui.public.commands.view";

    /// <summary>
    /// Allows viewing polls on the public workspace portal.
    /// </summary>
    public const string UiPublicPollsView = "ui.public.polls.view";

    /// <summary>
    /// Allows voting in active polls on the public workspace portal.
    /// </summary>
    public const string UiPublicPollsVote = "ui.public.polls.vote";

    /// <summary>
    /// Allows viewing channel quotes on the public workspace portal.
    /// </summary>
    public const string UiPublicQuotesView = "ui.public.quotes.view";

    /// <summary>
    /// Allows viewing loyalty leaderboards on the public workspace portal.
    /// </summary>
    public const string UiPublicLeaderboardsView = "ui.public.leaderboards.view";

    /// <summary>
    /// Allows viewing viewer queues on the public workspace portal.
    /// </summary>
    public const string UiPublicQueueView = "ui.public.queue.view";

    /// <summary>
    /// Allows joining viewer queues on the public workspace portal.
    /// </summary>
    public const string UiPublicQueuesJoin = "ui.public.queues.join";

    /// <summary>
    /// Allows viewing active giveaways and raffles on the public workspace portal.
    /// </summary>
    public const string UiPublicGiveawayView = "ui.public.giveaway.view";

    /// <summary>
    /// Allows entering active raffles on the public workspace portal.
    /// </summary>
    public const string UiPublicRafflesEnter = "ui.public.raffles.enter";

    /// <summary>
    /// Allows viewing song request queues on the public workspace portal.
    /// </summary>
    public const string UiPublicSongsView = "ui.public.songs.view";

    /// <summary>
    /// Allows viewing loyalty store items on the public workspace portal.
    /// </summary>
    public const string UiPublicStoreView = "ui.public.store.view";

    /// <summary>
    /// Allows redeeming loyalty store items on the public workspace portal.
    /// </summary>
    public const string UiPublicStoreRedeem = "ui.public.store.redeem";

    /// <summary>
    /// Allows viewing viewer profiles on the public workspace portal.
    /// </summary>
    public const string UiPublicProfileView = "ui.public.profile.view";

    /// <summary>
    /// Allows linking platform accounts on the public workspace portal.
    /// </summary>
    public const string UiPublicProfileLink = "ui.public.profile.link";

    /// <summary>
    /// Allows transferring loyalty points on the public workspace portal.
    /// </summary>
    public const string UiPublicPointsTransfer = "ui.public.points.transfer";

    /// <summary>
    /// Allows timing out users in chat.
    /// </summary>
    public const string ModerationTimeout = "moderation.timeout";

    /// <summary>
    /// Allows banning users in chat.
    /// </summary>
    public const string ModerationBan = "moderation.ban";

    /// <summary>
    /// Allows unbanning users in chat.
    /// </summary>
    public const string ModerationUnban = "moderation.unban";

    /// <summary>
    /// Allows deleting individual chat messages.
    /// </summary>
    public const string ModerationDeleteMessage = "moderation.delete_message";

    /// <summary>
    /// Allows bypassing automated link filters in chat.
    /// </summary>
    public const string ModerationBypassLinks = "moderation.bypass_links";

    /// <summary>
    /// Allows bypassing automated caps filters in chat.
    /// </summary>
    public const string ModerationBypassCaps = "moderation.bypass_caps";

    /// <summary>
    /// Allows bypassing automated spam filters in chat.
    /// </summary>
    public const string ModerationBypassSpam = "moderation.bypass_spam";

    /// <summary>
    /// Allows modifying moderation filters via chat commands.
    /// </summary>
    public const string ModerationManageFilters = "moderation.manage_filters";

    /// <summary>
    /// Allows executing custom chat commands.
    /// </summary>
    public const string ActionRunCommand = "action.run_command";

    /// <summary>
    /// Allows adding, editing, or removing quotes via chat actions.
    /// </summary>
    public const string ActionManageQuotes = "action.manage_quotes";

    /// <summary>
    /// Allows incrementing or modifying counters via chat actions.
    /// </summary>
    public const string ActionManageCounters = "action.manage_counters";

    /// <summary>
    /// Allows triggering soundboard clips.
    /// </summary>
    public const string ActionTriggerSoundboard = "action.trigger_soundboard";

    /// <summary>
    /// Allows triggering stream alerts.
    /// </summary>
    public const string ActionTriggerAlert = "action.trigger_alert";

    /// <summary>
    /// Allows switching the active OBS Studio program scene.
    /// </summary>
    public const string ActionObsSwitchScene = "action.obs.switch_scene";

    /// <summary>
    /// Allows toggling or setting OBS Studio scene source visibility.
    /// </summary>
    public const string ActionObsToggleSource = "action.obs.toggle_source";

    /// <summary>
    /// Allows triggering OBS Studio hotkeys by name.
    /// </summary>
    public const string ActionObsTriggerHotkey = "action.obs.trigger_hotkey";

    /// <summary>
    /// Allows updating text on OBS Studio text inputs.
    /// </summary>
    public const string ActionObsSetTextGdi = "action.obs.set_text_gdi";

    /// <summary>
    /// Allows pausing the workspace overlay announcement queue.
    /// </summary>
    public const string ActionOverlayPauseQueue = "action.overlay.pause_queue";

    /// <summary>
    /// Allows resuming the workspace overlay announcement queue.
    /// </summary>
    public const string ActionOverlayResumeQueue = "action.overlay.resume_queue";

    /// <summary>
    /// Allows showing a specific overlay layer from Action Blocks or scripts.
    /// </summary>
    public const string ActionOverlayShowLayer = "action.overlay.show_layer";

    /// <summary>
    /// Allows hiding a specific overlay layer from Action Blocks or scripts.
    /// </summary>
    public const string ActionOverlayHideLayer = "action.overlay.hide_layer";

    /// <summary>
    /// Allows toggling visibility of a specific overlay component from Action Blocks or scripts.
    /// </summary>
    public const string ActionOverlayToggleComponent = "action.overlay.toggle_component";

    /// <summary>
    /// Allows triggering a custom overlay alert from Action Blocks or scripts.
    /// </summary>
    public const string ActionOverlayTriggerCustomAlert = "action.overlay.trigger_custom_alert";

    /// <summary>
    /// Allows skipping the active overlay alert from Action Blocks or scripts.
    /// </summary>
    public const string ActionOverlaySkipAlert = "action.overlay.skip_alert";

    /// <summary>
    /// Allows clearing queued overlay announcements from Action Blocks or scripts.
    /// </summary>
    public const string ActionOverlayClearQueue = "action.overlay.clear_queue";

    /// <summary>
    /// Allows immediately playing the next queued overlay announcement from Action Blocks or scripts.
    /// </summary>
    public const string ActionOverlayPlayNextQueued = "action.overlay.play_next_queued";

    /// <summary>
    /// Allows dropping items into the overlay physics cup from Action Blocks or triggers.
    /// </summary>
    public const string ActionOverlayCupDrop = "action.overlay.cup_drop";

    /// <summary>
    /// Allows clearing items from the overlay physics cup from Action Blocks or scripts.
    /// </summary>
    public const string ActionOverlayCupClear = "action.overlay.cup_clear";
}

