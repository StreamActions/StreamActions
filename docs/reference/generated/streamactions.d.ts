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

// Generated deterministically by StreamActions.Daemon --generate-docs.
/** Descriptor returned to the JavaScript `$` proxy representing an exported property or cross-isolate callable. */
export interface DollarExportDescriptor {
    /** Gets a value indicating whether the exported member is callable. */
    readonly IsCallable: boolean;
    /** Gets the non-callable exported value. */
    readonly Value: unknown;
    /**
     * Invokes the cross-isolate callable with an argument array supplied by the JavaScript proxy.
     * @param argsObject A JavaScript array (ScriptObject) or .NET enumerable of arguments.
     * @returns The marshaled return value or Task`1.
     */
    InvokeArray(argsObject: unknown): unknown;
}

/** Per-script `$` root namespace bridge backed by the workspace's WorkspaceScriptEnvironment. Tags every assigned export and `$.bind`/`$.on` event subscription with `ownerScriptId` and marshals cross-isolate calls cleanly across separate V8ScriptEngine instances. */
export interface ScopedDollarProxy {
    /**
     * Registers an event handler bound via `$.bind(eventName, handler)` or `$.on(eventName, handler)`.
     * @param eventName The event name.
     * @param handler The JavaScript handler function.
     */
    BindEvent(eventName: string, handler: unknown): void;
    /**
     * Retrieves an exported descriptor for the specified name, or null if undefined.
     * @param name The exported property name.
     * @returns The DollarExportDescriptor or null.
     */
    GetExport(name: string): DollarExportDescriptor;
    /**
     * Assigns an exported value or callable onto the workspace `$` namespace tagged with this script's identifier.
     * @param name The property name.
     * @param value The exported value or JavaScript function.
     */
    SetExport(name: string, value: unknown): void;
}

/** JavaScript-facing HTTP response returned by `context.fetch(url, options)`. */
export interface ScriptFetchResponse {
    /** The response body (bounded to 64 KB). */
    readonly body: string;
    /** Whether the status code is in the 2xx range. */
    readonly ok: boolean;
    /** The HTTP status code. */
    readonly status: number;
}

/** Workspace-pinned key-value script API exposed to JavaScript as `context.kv` (`$.inidb`-style convenience with strict tenant isolation). */
export interface ScopedKeyValueScriptApi {
    /**
     * Deletes a key from the workspace key-value store.
     */
    delete(table: string, section: string, key: string): Promise<boolean>;
    /**
     * Reads a boolean value from the workspace key-value store.
     */
    getBool(table: string, section: string, key: string, defaultValue?: boolean): Promise<boolean>;
    /**
     * Reads a double-precision floating-point value from the workspace key-value store.
     */
    getDouble(table: string, section: string, key: string, defaultValue?: number): Promise<number>;
    /**
     * Reads a single-precision floating-point value from the workspace key-value store.
     */
    getFloat(table: string, section: string, key: string, defaultValue?: number): Promise<number>;
    /**
     * Reads a 32-bit integer value from the workspace key-value store.
     */
    getInt(table: string, section: string, key: string, defaultValue?: number): Promise<number>;
    /**
     * Lists all variable keys in the specified table and section.
     */
    getKeys(table: string, section: string): Promise<string[]>;
    /**
     * Reads a 64-bit integer value from the workspace key-value store.
     */
    getLong(table: string, section: string, key: string, defaultValue?: number): Promise<number>;
    /**
     * Reads a string value from the workspace key-value store.
     */
    getString(table: string, section: string, key: string, defaultValue?: string): Promise<string>;
    /**
     * Atomically increments a 64-bit integer key in the workspace key-value store.
     */
    incrementLong(table: string, section: string, key: string, delta?: number): Promise<number>;
    /**
     * Writes a value into the workspace key-value store.
     */
    set(table: string, section: string, key: string, value: unknown): Promise<void>;
}

/** Host `context` object injected into every sandboxed ClearScript V8 isolate. */
export interface ScriptContextObject {
    /** Gets the workspace-scoped key-value store API (`context.kv`). */
    readonly kv: ScopedKeyValueScriptApi;
    /**
     * Performs an SSRF-safe outbound HTTP request supporting `$secret.NAME` injection.
     */
    fetch(url: string, options?: unknown): Promise<ScriptFetchResponse>;
    /**
     * Reads a variable from the enclosing Action Block flow.
     */
    getVar(name: string): string;
    /**
     * Logs an informational diagnostic message for this workspace script.
     */
    log(message: string): void;
    /**
     * Enqueues an outbound chat message in the active workspace channel.
     */
    sendChat(message: string): Promise<void>;
    /**
     * Writes a variable into the enclosing Action Block flow.
     */
    setVar(name: string, value: unknown): void;
}

/** Workspace-pinned YouTube script host proxy exposed to JavaScript as `youtube`. */
export interface YouTubeNamespaceProxy {
    /**
     * Retrieves the latest YouTube videos for the pinned workspace using optional JavaScript filter options.
     * @param options Optional JavaScript options object supporting `type`, `maxResults`, `excludeLive`, `titleQuery`, `tag`, and `channelId`.
     * @returns An array of JS-accessible PropertyBag objects containing camelCase keys (`videoId`, `title`, `description`, `url`, `channelId`, `publishedAtUtc`, `durationSeconds`, `isShort`, `isLive`, `viewCount`, and `tags`).
     */
    getLatestVideos(options?: unknown): Promise<unknown[]>;
}

/** Global per-script `$` namespace proxy supporting event bindings and cross-isolate exports. */
export interface DollarGlobal extends ScopedDollarProxy {
    bind(eventName: string, handler: (...args: unknown[]) => unknown): void;
    on(eventName: string, handler: (...args: unknown[]) => unknown): void;
    [exportName: string]: unknown;
}

/** Workspace-scoped `$` root namespace proxy. */
declare const $: DollarGlobal;

/** Workspace-scoped script execution context. */
declare const context: ScriptContextObject;

/** Workspace-scoped YouTube Live script host proxy. */
declare const youtube: YouTubeNamespaceProxy;
declare namespace twitch {
    namespace Ads {
        /** Sends and represents a response element for a request to get the ad schedule or snooze the next ad. */
        namespace AdSchedule {
            /**
             * This endpoint returns ad schedule related information, including snooze, when the last ad was run, when the next ad is scheduled, and if the channel is currently in pre-roll free time. Note that a new ad cannot be run until 8 minutes after running a previous ad.
             * @param broadcasterId The ID of the broadcaster whose ad schedule is being retrieved.
             * @returns A ResponseData`1 with elements of type AdSchedule containing the response.
             */
            function GetAdSchedule(broadcasterId: string): Promise<ResponseData>;
            /**
             * If available, pushes back the timestamp of the upcoming automatic mid-roll ad by 5 minutes. This endpoint duplicates the snooze functionality in the creator dashboard's Ads Manager.
             * @param broadcasterId The ID of the broadcaster whose ads are being snoozed.
             * @returns A ResponseData`1 with elements of type AdSchedule containing the response.
             */
            function SnoozeNextAd(broadcasterId: string): Promise<ResponseData>;
        }
        /** Sends and represents a response element for a request to start a commercial. */
        namespace Commercial {
            /**
             * Starts a commercial on the specified channel.
             * @param parameters The StartCommercialParameters with the request parameters.
             * @returns A ResponseData`1 with elements of type Commercial containing the response.
             */
            function StartCommercial(parameters: StartCommercialParameters): Promise<ResponseData>;
        }
    }
    namespace Analytics {
        /** Sends and represents a response element for a request for extension analytics. */
        namespace ExtensionAnalytics {
            /**
             * Gets an analytics report for one or more extensions. The response contains the URLs used to download the reports (CSV files).
             * @param extensionId The extension's client ID. If specified, the response contains a report for the specified extension. If not specified, the response includes a report for each extension that the authenticated user owns.
             * @param type The type of analytics report to get.
             * @param startedAt The reporting window's start date. This must be on or after January 31, 2018. If you specify a start date, you must specify an end date.
             * @param endedAt The reporting window's end date. This must be on or after January 31, 2018. Because it can take up to two days for the data to be available, you must specify an end date that's earlier than today minus one to two days. If not, the API ignores your end date and uses an end date that is today minus one to two days.
             * @param first The maximum number of report URLs to return per page in the response. Maximum: 100. Default: 20.
             * @param after The cursor used to get the next page of results.
             * @returns A ResponseData`1 with elements of type ExtensionAnalytics containing the response.
             */
            function GetExtensionAnalytics(extensionId?: string, type?: string, startedAt?: string | null, endedAt?: string | null, first?: number, after?: string): Promise<ResponseData>;
        }
        /** Sends and represents a response element for a request for game analytics. */
        namespace GameAnalytics {
            /**
             * Gets an analytics report for one or more games. The response contains the URLs used to download the reports (CSV files).
             * @param gameId The game's client ID. If specified, the response contains a report for the specified game. If not specified, the response includes a report for each of the authenticated user's games.
             * @param type The type of analytics report to get.
             * @param startedAt The reporting window's start date. If you specify a start date, you must specify an end date. The start date must be within one year of today's date.
             * @param endedAt The reporting window's end date. Because it can take up to two days for the data to be available, you must specify an end date that's earlier than today minus one to two days. If not, the API ignores your end date and uses an end date that is today minus one to two days.
             * @param first The maximum number of report URLs to return per page in the response. Maximum: 100. Default: 20.
             * @param after The cursor used to get the next page of results.
             * @returns A ResponseData`1 with elements of type ExtensionAnalytics containing the response.
             */
            function GetGameAnalytics(gameId?: string, type?: string, startedAt?: string | null, endedAt?: string | null, first?: number, after?: string): Promise<ResponseData>;
        }
    }
    namespace Bits {
        /** Sends and represents a response for a request for a list of cheermotes. */
        namespace Cheermote {
            /**
             * Gets a list of Cheermotes that users can use to cheer Bits in any Bits-enabled channel's chat room. Cheermotes are animated emotes that viewers can assign Bits to.
             * @param broadcasterId The ID of the broadcaster whose custom Cheermotes you want to get. If not specified, the response contains only global Cheermotes.
             * @returns A ResponseData`1 with elements of type Cheermote containing the response.
             */
            function GetCheermotes(broadcasterId?: string): Promise<ResponseData>;
        }
        /** Sends and represents a response element from a request for custom power-ups. */
        namespace CustomPowerUp {
            /**
             * Gets a list of custom Power-ups that the specified broadcaster created.
             * @param broadcasterId The ID of the broadcaster whose custom Power-ups you want to get. This ID must match the user ID found in the access token.
             * @param id A list of IDs to filter the Power-ups by. You may specify a maximum of 50 IDs.
             * @returns A ResponseData`1 with elements of type CustomPowerUp containing the response.
             */
            function GetCustomPowerUps(broadcasterId: string, id?: string[]): Promise<ResponseData>;
        }
        /** Sends and represents a response element from a request for the bits leaderboard. */
        namespace Leaderboard {
            /**
             * Gets the Bits leaderboard for the authenticated broadcaster.
             * @param count The number of results to return. Maximum: 100. Default: 10.
             * @param period The time period over which data is aggregated (uses the PST time zone). This parameter interacts with startedAt.
             * @param startedAt The start date used for determining the aggregation period. Note that the date is converted to PST before being used. Can not be used with a period of All.
             * @param userId An ID that identifies a user that cheered bits in the channel. If count is greater than 1, the response may include users ranked above and below the specified user.
             * @returns A ResponseData`1 with elements of type Leaderboard containing the response.
             */
            function GetBitsLeaderboard(count?: number, period?: string, startedAt?: string | null, userId?: string): Promise<ResponseData>;
        }
    }
    namespace CCLs {
        /** Sends and represents a response element from a request for content classification labels. */
        namespace ContentClassificationLabel {
            /**
             * Gets information about Twitch content classification labels.
             * @param locale Locale for the Content Classification Labels. Default: "en-US".
             * @returns A ResponseData`1 with elements of type ContentClassificationLabel containing the response.
             */
            function GetContentClassificationLabels(locale?: string): Promise<ResponseData>;
        }
    }
    namespace ChannelPoints {
        /** Sends and represents a response element for a request to update or get channel points reward redemptions. */
        namespace ChannelPointsRedemption {
            /**
             * Gets a list of redemptions for the specified custom reward.
             * @param broadcasterId The ID of the broadcaster that owns the custom reward.
             * @param rewardId The ID that identifies the custom reward whose redemptions you want to get.
             * @param status The status of the redemptions to return.
             * @param id A list of IDs to filter the redemptions by. You may specify a maximum of 50 IDs.
             * @param sort The order to sort redemptions by.
             * @param after The cursor used to get the next page of results.
             * @param first The maximum number of redemptions to return per page in the response. Maximum: 50. Default: 20.
             * @returns A ResponseData`1 with elements of type ChannelPointsRedemption containing the response.
             */
            function GetCustomRewardRedemption(broadcasterId: string, rewardId: string, status?: string, id?: string[], sort?: string, after?: string, first?: number): Promise<ResponseData>;
            /**
             * Updates the status of one or more redemptions for a custom reward.
             * @param id A list of IDs that identify the redemptions to update. You may specify a maximum of 50 IDs.
             * @param broadcasterId The ID of the broadcaster that's updating the redemption.
             * @param rewardId The ID that identifies the reward that's been redeemed.
             * @param parameters The parameters describing the new state of the redemptions.
             * @returns A ResponseData`1 with elements of type ChannelPointsRedemption containing the response.
             */
            function UpdateRedemptionStatus(id: string[], broadcasterId: string, rewardId: string, parameters: ChannelPointsRedemptionUpdateParameters): Promise<ResponseData>;
        }
        /** Sends and represents a response element for a request to create, edit, delete, or get channel points rewards. */
        namespace ChannelPointsReward {
            /**
             * Creates a Custom Reward in the broadcaster's channel.
             * @param broadcasterId The ID of the broadcaster to add the custom reward to.
             * @param parameters The custom reward to create.
             * @returns A ResponseData`1 with elements of type ChannelPointsReward containing the response.
             */
            function CreateCustomReward(broadcasterId: string, parameters: ChannelPointsRewardCreationParameters): Promise<ResponseData>;
            /**
             * Deletes a custom reward that the broadcaster created.
             * @param broadcasterId The ID of the broadcaster that created the custom reward.
             * @param id The ID of the custom reward to delete.
             * @returns A JsonApiResponse containing the response code.
             */
            function DeleteCustomReward(broadcasterId: string, id: string): Promise<JsonApiResponse>;
            /**
             * Returns a list of Custom Reward objects for the Custom Rewards on a channel.
             * @param broadcasterId The ID of the broadcaster whose custom rewards you want to get.
             * @param id A list of IDs to filter the rewards by. You may specify a maximum of 50 IDs.
             * @param onlyManageableRewards A Boolean value that determines whether the response contains only the custom rewards that the app may manage (the app is identified by the ID in the Client-Id header). Set to true to get only the custom rewards that the app may manage. The default is false.
             * @returns A ResponseData`1 with elements of type ChannelPointsReward containing the response.
             */
            function GetCustomReward(broadcasterId: string, id?: string[], onlyManageableRewards?: boolean | null): Promise<ResponseData>;
            /**
             * Updates a custom reward.
             * @param broadcasterId The ID of the broadcaster to add the custom reward to.
             * @param id The ID of the custom reward to update.
             * @param parameters The custom reward to create.
             * @returns A ResponseData`1 with elements of type ChannelPointsReward containing the response.
             */
            function UpdateCustomReward(broadcasterId: string, id: string, parameters: ChannelPointsRewardUpdateParameters): Promise<ResponseData>;
        }
    }
    namespace Channels {
        /** Sends and represents a response element for a request for channel information. */
        namespace Channel {
            /**
             * Gets information about one or more channels.
             * @param broadcasterId The ID of the broadcaster whose channel you want to get. You may specify a maximum of 100 IDs.
             * @returns A ResponseData`1 with elements of type Channel containing the response.
             */
            function GetChannelInformation(broadcasterId: string[]): Promise<ResponseData>;
            /**
             * Modifies channel information for users.
             * @param broadcasterId The ID of the broadcaster whose channel you want to update.
             * @param parameters The ModifyChannelParameters with the request parameters.
             * @returns A JsonApiResponse with the response code.
             */
            function ModifyChannelInformation(broadcasterId: string, parameters: ModifyChannelParameters): Promise<JsonApiResponse>;
        }
        /** Sends and represents a response element for a request for the channel editors list. */
        namespace ChannelEditor {
            /**
             * Gets the broadcaster's list of editors.
             * @param broadcasterId The ID of the broadcaster that owns the channel.
             * @returns A ResponseData`1 with elements of type ChannelEditor containing the response.
             */
            function GetChannelEditors(broadcasterId: string): Promise<ResponseData>;
        }
        /** Sends and represents a response element for a request for a list of channel followers. */
        namespace ChannelFollower {
            /**
             * Gets a list of users that follow the specified broadcaster. You can also use this endpoint to see whether a specific user follows the broadcaster.
             * @param broadcasterId The broadcaster's ID. Returns the list of users that follow this broadcaster. The user ID in Token must match this ID or be a channel moderator.
             * @param userId A user's ID. Use this parameter to see whether the user follows this broadcaster. If null, the response contains all users that follow the broadcaster.
             * @param first The maximum number of items to return per page in the response. Minimum: 1. Maximum: 100.
             * @param after The cursor used to get the next page of results.
             * @returns A ResponseData`1 with elements of type ChannelFollower containing the response.
             */
            function GetChannelFollowers(broadcasterId: string, userId?: string, first?: number, after?: string): Promise<ResponseData>;
        }
        /** Sends and represents a response element for a request for a list of followed channels. */
        namespace FollowedChannel {
            /**
             * Gets a list of broadcasters that the specified user follows. You can also use this endpoint to see whether a user follows a specific broadcaster.
             * @param userId A user's ID. Returns the list of broadcasters that this user follows.
             * @param broadcasterId A broadcaster's ID. Use this parameter to see whether the user follows this broadcaster. If null, the response contains all broadcasters that the user follows.
             * @param first The maximum number of items to return per page in the response. Minimum: 1. Maximum: 100.
             * @param after The cursor used to get the next page of results.
             * @returns A ResponseData`1 with elements of type FollowedChannel containing the response.
             */
            function GetFollowedChannels(userId: string, broadcasterId?: string, first?: number, after?: string): Promise<ResponseData>;
        }
    }
    namespace Charity {
        /** Represents a charity campaign that a broadcaster is running. */
        namespace CharityCampaign {
            /**
             * Gets information about the charity campaign that a broadcaster is running.
             * @param broadcasterId The ID of the broadcaster that's currently running a charity campaign.
             * @returns A ResponseData`1 with elements of type CharityCampaign containing the response.
             */
            function GetCharityCampaigns(broadcasterId: string): Promise<ResponseData>;
        }
        /** Represents a donation that a user has made to a broadcaster's active charity campaign. */
        namespace CharityDonation {
            /**
             * Gets the list of donations that users have made to the broadcaster's active charity campaign.
             * @param broadcasterId The ID of the broadcaster that's currently running a charity campaign.
             * @param first The maximum number of items to return per page in the response. Minimum: 1. Maximum: 100. Default: 20.
             * @param after The cursor used to get the next page of results.
             * @returns A ResponseData`1 with elements of type CharityDonation containing the response.
             */
            function GetCharityCampaignDonations(broadcasterId: string, first?: number, after?: string): Promise<ResponseData>;
        }
    }
    namespace Chat {
        /** Sends requests to transmit an announcement message to Twitch chat. */
        namespace Announcement {
            /**
             * Sends an announcement to the broadcaster's chat room.
             * @param broadcasterId The ID of the broadcaster that owns the chat room to send the announcement to.
             * @param moderatorId The ID of a user who has permission to moderate the broadcaster's chat room, or the broadcaster's ID if they're sending the announcement.
             * @param message An Announcement containing the message to send and the color to use.
             * @returns A JsonApiResponse with the response code.
             */
            function SendChatAnnouncement(broadcasterId: string, moderatorId: string, message: Announcement): Promise<JsonApiResponse>;
        }
        /** Represents a chat badge. */
        namespace ChatBadge {
            /**
             * Gets the broadcaster's list of custom chat badges.
             * @param broadcasterId The ID of the broadcaster whose chat badges you want to get.
             * @returns A ResponseData`1 with elements of type ChatBadge containing the response.
             */
            function GetChannelChatBadges(broadcasterId: string): Promise<ResponseData>;
            /**
             * Gets Twitch's list of chat badges, which users may use in any channel's chat room.
             * @returns A ResponseData`1 with elements of type ChatBadge containing the response.
             */
            function GetGlobalChatBadges(): Promise<ResponseData>;
        }
        /** Sends and represents a response element for a request to retrieve or update a users chat color. */
        namespace ChatColor {
            /**
             * Gets the color used for the user's name in chat.
             * @param userId The ID of the user whose username color you want to get. Limit: 100.
             * @returns A ResponseData`1 with elements of type ChatColor containing the response.
             */
            function GetUserChatColor(userId: string[]): Promise<ResponseData>;
            /**
             * Updates the color used for the user's name in chat.
             * @param userId The ID of the user whose chat color you want to update.
             * @param color The color to use for the user's name in chat.
             * @param hex The hex color code to use for the user's name in chat. Used only if color is set to Custom.
             * @returns A JsonApiResponse with the response code.
             */
            function UpdateUserChatColor(userId: string, color: string, hex?: string): Promise<JsonApiResponse>;
        }
        /** Represents the chat settings for a broadcaster's channel. */
        namespace ChatSettings {
            /**
             * Gets the broadcaster's chat settings.
             * @param broadcasterId The ID of the broadcaster whose chat settings you want to get.
             * @param moderatorId The ID of the broadcaster or one of the broadcaster's moderators.
             * @returns A ResponseData`1 with elements of type ChatSettings containing the response.
             */
            function GetChatSettings(broadcasterId: string, moderatorId?: string): Promise<ResponseData>;
            /**
             * Updates the broadcaster's chat settings.
             * @param broadcasterId The ID of the broadcaster whose chat settings you want to update.
             * @param moderatorId The ID of a user that has permission to moderate the broadcaster's chat room, or the broadcaster's ID if they're making the update.
             * @param settings The chat settings to update.
             * @returns A ResponseData`1 with elements of type ChatSettings containing the response.
             */
            function UpdateChatSettings(broadcasterId: string, moderatorId: string, settings: ChatSettings): Promise<ResponseData>;
        }
        /** Sends and represents a response element for a request for a list of users in chat. */
        namespace Chatter {
            /**
             * Gets the list of users that are connected to the broadcaster's chat session.
             * @param broadcasterId The ID of the broadcaster whose list of chatters you want to get.
             * @param moderatorId The ID of the broadcaster or one of the broadcaster's moderators.
             * @param first The maximum number of items to return per page in the response. Minimum: 1. Maximum: 1,000. Default: 100.
             * @param after The cursor used to get the next page of results.
             * @returns A ResponseData`1 with elements of type Chatter containing the response.
             */
            function GetChatters(broadcasterId: string, moderatorId: string, first?: number, after?: string): Promise<ResponseData>;
        }
        /** Sends and represents a response element for a request for emotes. */
        namespace Emote {
            /**
             * Gets the broadcaster's list of custom emotes.
             * @param broadcasterId An ID that identifies the broadcaster whose emotes you want to get.
             * @returns An EmoteResponse containing the response.
             */
            function GetChannelEmotes(broadcasterId: string): Promise<EmoteResponse>;
            /**
             * Gets emotes for one or more specified emote sets.
             * @param emoteSetIds An ID that identifies the emote set to get. You may specify a maximum of 25 IDs.
             * @returns An EmoteResponse containing the response.
             */
            function GetEmoteSets(emoteSetIds: string[]): Promise<EmoteResponse>;
            /**
             * Gets the list of global emotes.
             * @returns An EmoteResponse containing the response.
             */
            function GetGlobalEmotes(): Promise<EmoteResponse>;
            /**
             * Retrieves emotes available to the user across all channels.
             * @param userId The ID of the user.
             * @param broadcasterId The User ID of a broadcaster you wish to get follower emotes of.
             * @param after The cursor used to get the next page of results.
             * @returns An EmoteResponse containing the response.
             */
            function GetUserEmotes(userId: string, broadcasterId?: string, after?: string): Promise<EmoteResponse>;
        }
        /** Represents a pinned chat message. */
        namespace PinnedChatMessage {
            /**
             * Gets the currently pinned message for the broadcaster's chat room.
             * @param broadcasterId The ID of the broadcaster that owns the chat room.
             * @param moderatorId The ID of the broadcaster or a user that has permission to moderate the broadcaster's chat room.
             * @returns A ResponseData`1 with elements of type PinnedChatMessage containing the response.
             */
            function GetPinnedChatMessages(broadcasterId: string, moderatorId: string): Promise<ResponseData>;
            /**
             * Pins a chat message to the specified broadcaster's chat room.
             * @param broadcasterId The ID of the broadcaster that owns the chat room.
             * @param moderatorId The ID of the broadcaster or a user that has permission to moderate the broadcaster's chat room.
             * @param messageId The ID of the message to pin.
             * @param durationSeconds The number of seconds the message should be pinned for. Minimum: 30. Maximum: 1800. If not specified, the message will be pinned until the stream ends.
             * @returns A JsonApiResponse with the response code.
             */
            function PinChatMessage(broadcasterId: string, moderatorId: string, messageId: string, durationSeconds?: number): Promise<JsonApiResponse>;
            /**
             * Unpins a pinned chat message from the specified broadcaster's chat room.
             * @param broadcasterId The ID of the broadcaster that owns the chat room.
             * @param moderatorId The ID of the broadcaster or a user that has permission to moderate the broadcaster's chat room.
             * @param messageId The ID of the message to unpin.
             * @returns A JsonApiResponse with the response code.
             */
            function UnpinChatMessage(broadcasterId: string, moderatorId: string, messageId: string): Promise<JsonApiResponse>;
            /**
             * Updates the duration of an existing pinned chat message.
             * @param broadcasterId The ID of the broadcaster that owns the chat room.
             * @param moderatorId The ID of the broadcaster or a user that has permission to moderate the broadcaster's chat room.
             * @param messageId The ID of the pinned message to update.
             * @param durationSeconds The new number of seconds the message should remain pinned, starting from now. Minimum: 30. Maximum: 1800. If not specified, the message will be pinned until the stream ends.
             * @returns A JsonApiResponse with the response code.
             */
            function UpdatePinnedChatMessage(broadcasterId: string, moderatorId: string, messageId: string, durationSeconds?: number): Promise<JsonApiResponse>;
        }
        /** Sends and represents a response for a request to send a message to a Twitch channels chat. */
        namespace SendChat {
            /**
             * Sends a message to the broadcaster's chat room.
             * @param parameters The SendChatParameters with the request parameters.
             * @returns A ResponseData`1 with elements of type SendChat containing the response.
             */
            function SendChatMessage(parameters: SendChatParameters): Promise<ResponseData>;
        }
        /** A shared chat session. */
        namespace SharedChatSession {
            /**
             * Retrieves the active shared chat session for a channel.
             * @param broadcasterId The User ID of the channel broadcaster.
             * @returns A ResponseData`1 with elements of type SharedChatSession containing the response. Returns an empty array if the broadcaster_id in the request isn't in a shared chat session.
             */
            function GetSharedChatSession(broadcasterId: string): Promise<ResponseData>;
        }
        /** Sends requests to shoutout another broadcaster. */
        namespace Shoutout {
            /**
             * Sends a Shoutout to the specified broadcaster.
             * @param fromBroadcasterId The ID of the broadcaster that's sending the Shoutout.
             * @param toBroadcasterId The ID of the broadcaster that's receiving the Shoutout.
             * @param moderatorId The ID of the broadcaster or a user that is one of the broadcaster's moderators.
             * @returns A JsonApiResponse with the response code.
             */
            function SendShoutout(fromBroadcasterId: string, toBroadcasterId: string, moderatorId: string): Promise<JsonApiResponse>;
        }
    }
    namespace Clips {
        /** Sends and represents a response element for a request for clips. */
        namespace Clip {
            /**
             * Gets one or more video clips that were captured from streams.
             * @param broadcasterId An ID that identifies the broadcaster whose video clips you want to get. Use this parameter to get clips that were captured from the broadcaster's streams.
             * @param gameId An ID that identifies the game whose clips you want to get. Use this parameter to get clips that were captured from streams that were playing this game.
             * @param id An ID that identifies the clip to get. You may specify a maximum of 100 IDs.
             * @param startedAt The start date used to filter clips. The API returns only clips within the start and end date window.
             * @param endedAt The end date used to filter clips. If not specified, the time window is the start date plus one week.
             * @param first The maximum number of clips to return per page in the response. Maximum: 100. Default: 20.
             * @param before The cursor used to get the previous page of results.
             * @param after The cursor used to get the next page of results.
             * @param isFeatured A Boolean value that determines whether the response includes featured clips. If true, returns only clips that are featured. If false, returns only clips that aren't featured. All clips are returned if this parameter is not present.
             * @returns A ResponseData`1 with elements of type Clip containing the response.
             */
            function GetClips(broadcasterId?: string, gameId?: string, id?: string[], startedAt?: string | null, endedAt?: string | null, first?: number, before?: string, after?: string, isFeatured?: boolean | null): Promise<ResponseData>;
        }
        /** URLs to download the video file(s) for the specified clips. */
        namespace ClipDownload {
            /**
             * Provides URLs to download the video file(s) for the specified clips.
             * @param broadcasterId The ID of the broadcaster you want to download clips for.
             * @param editorId The User ID of the editor for the channel you want to download a clip for. If using the broadcaster's auth token, this is the same as broadcasterId.
             * @param clipId The ID that identifies the clip you want to download. You may specify a maximum of 10 clips.
             * @returns A ResponseData`1 with elements of type ClipDownload containing the response.
             */
            function GetClipsDownload(broadcasterId: string, editorId: string, clipId: string[]): Promise<ResponseData>;
        }
        /** Sends and represents a response element for a request to create a clip. */
        namespace CreatedClip {
            /**
             * Creates a clip from the broadcaster's stream.
             * @param broadcasterId The ID of the broadcaster whose stream you want to create a clip from.
             * @param title The title of the clip.
             * @param duration The length of the clip in seconds. Possible values range from 5 to 60 inclusively with a precision of 0.1. The default is 30.
             * @returns A ResponseData`1 with elements of type CreatedClip containing the response.
             */
            function CreateClip(broadcasterId: string, title?: string, duration?: number | null): Promise<ResponseData>;
            /**
             * Creates a clip from a broadcaster's VOD on behalf of the broadcaster or an editor of the channel.
             * @param broadcasterId The user ID for the channel you want to create a clip for.
             * @param editorId The user ID of the editor for the channel you want to create a clip for. If using the broadcaster's auth token, this is the same as broadcasterId.
             * @param vodId ID of the VOD the user wants to clip.
             * @param vodOffset The zero-based offset, in seconds, to where the clip should end in the video (VOD).
             * @param title The title of the clip.
             * @param duration The length of the clip, in seconds. Precision is 0.1. Defaults to 30. Min: 5 seconds, Max: 60 seconds.
             * @returns A ResponseData`1 with elements of type CreatedClip containing the response.
             */
            function CreateClipFromVod(broadcasterId: string, editorId: string, vodId: string, vodOffset: number, title: string, duration?: number | null): Promise<ResponseData>;
        }
    }
    namespace Entitlements {
        /** Represents a Drop entitlement. */
        namespace DropEntitlement {
            /**
             * Gets an organization's list of entitlements that have been granted to a game, a user, or both.
             * @param ids An ID that identifies the entitlement to get. You may specify a maximum of 100 IDs.
             * @param userId An ID that identifies a user that was granted entitlements.
             * @param gameId An ID that identifies a game that offered entitlements.
             * @param fulfillmentStatus The entitlement's fulfillment status. Used to filter the list to only those with the specified status.
             * @param first The maximum number of entitlements to return per page in the response. Minimum: 1. Maximum: 1000. Default: 20.
             * @param after The cursor used to get the next page of results.
             * @returns A ResponseData`1 with elements of type DropEntitlement containing the response.
             */
            function GetDropsEntitlements(ids?: string[], userId?: string, gameId?: string, fulfillmentStatus?: string | null, first?: number, after?: string): Promise<ResponseData>;
            /**
             * Updates the Drop entitlement's fulfillment status.
             * @param parameters The UpdateDropsEntitlementsParameters with the request parameters.
             * @returns A ResponseData`1 with elements of type UpdateDropsEntitlementsStatus containing the response.
             */
            function UpdateDropsEntitlements(parameters: UpdateDropsEntitlementsParameters): Promise<ResponseData>;
        }
    }
    namespace EventSub {
        /** Represents a conduit used by EventSub to deliver notifications. */
        namespace Conduit {
            /**
             * Creates a conduit.
             * @param parameters The parameters for the new conduit.
             * @returns A ResponseData`1 with elements of type Conduit containing the response.
             */
            function CreateConduits(parameters: ConduitCreationParameters): Promise<ResponseData>;
            /**
             * Deletes a conduit.
             * @param id The ID of the conduit to delete.
             * @returns A JsonApiResponse containing the response code.
             */
            function DeleteConduit(id: string): Promise<JsonApiResponse>;
            /**
             * Gets a list of conduits that the client in the access token created.
             * @returns A ResponseData`1 with elements of type Conduit containing the response.
             */
            function GetConduits(): Promise<ResponseData>;
            /**
             * Updates a conduit's shard count.
             * @param parameters The parameters for the update.
             * @returns A ResponseData`1 with elements of type Conduit containing the response.
             */
            function UpdateConduits(parameters: ConduitUpdateParameters): Promise<ResponseData>;
        }
        /** Represents a shard in a conduit. */
        namespace ConduitShard {
            /**
             * Gets a list of conduit shards.
             * @param conduitId Conduit ID.
             * @param status Status to filter by.
             * @param after The cursor used to get the next page of results.
             * @returns A ResponseData`1 with elements of type ConduitShard containing the response.
             */
            function GetConduitShards(conduitId: string, status?: string | null, after?: string): Promise<ResponseData>;
            /**
             * Updates conduit shards.
             * @param parameters The parameters for the update.
             * @returns A ConduitShardUpdateResponse containing the response.
             */
            function UpdateConduitShards(parameters: ConduitShardUpdateParameters): Promise<ConduitShardUpdateResponse>;
        }
        /** Sends and represents a response element for a request for EventSub Subscriptions. */
        namespace EventSubSubscription {
            /**
             * Creates an EventSub subscription.
             * @param parameters The subscription to create.
             * @returns A ResponseData`1 with elements of type EventSubSubscription containing the response.
             */
            function CreateEventSubSubscription(parameters: EventSubSubscriptionCreationParameters): Promise<ResponseData>;
            /**
             * Deletes an EventSub subscription.
             * @param id The ID of the subscription to delete.
             * @returns A JsonApiResponse containing the response code of the request.
             */
            function DeleteEventSubSubscription(id: string): Promise<JsonApiResponse>;
            /**
             * Gets a list of EventSub subscriptions that the client in the access token created.
             * @param status Filter subscriptions by its status.
             * @param type Filter subscriptions by subscription type.
             * @param userId Filter subscriptions by a user ID in the condition.
             * @param subscriptionId Filter to the specified subscription ID, or blank if it does not exist.
             * @param conduitId Filter subscriptions by conduit ID.
             * @param after The cursor used to get the next page of results.
             * @returns A ResponseData`1 with elements of type EventSubSubscription containing the response.
             */
            function GetEventSubSubscriptions(status?: string | null, type?: string, userId?: string, subscriptionId?: string | null, conduitId?: string | null, after?: string): Promise<ResponseData>;
        }
    }
    namespace Extensions {
        /** Sends and represents a response element for a request for extensions. */
        namespace Extension {
            /**
             * Gets information about an extension.
             * @param extensionId The ID of the extension to get.
             * @param extensionVersion The version of the extension to get. If not specified, it returns the latest, released version.
             * @returns A ResponseData`1 with elements of type Extension containing the response.
             */
            function GetExtensions(extensionId: string, extensionVersion?: string): Promise<ResponseData>;
            /**
             * Gets information about a released extension. Returns the extension if its state is Released.
             * @param extensionId The ID of the extension to get.
             * @param extensionVersion The version of the extension to get. If not specified, it returns the latest version.
             * @returns A ResponseData`1 with elements of type Extension containing the response.
             */
            function GetReleasedExtensions(extensionId: string, extensionVersion?: string): Promise<ResponseData>;
        }
        /** Contains extension bits products methods. */
        namespace ExtensionBitsProduct {
            /**
             * Gets the list of Bits products that belongs to the extension.
             * @param shouldIncludeAll A Boolean value that determines whether to include disabled or expired Bits products in the response.
             * @returns A ResponseData`1 with elements of type ExtensionProductData containing the response.
             */
            function GetExtensionBitsProducts(shouldIncludeAll?: boolean): Promise<ResponseData>;
            /**
             * Adds or updates a Bits product that the extension created.
             * @param parameters The UpdateExtensionBitsProductParameters for the request.
             * @returns A ResponseData`1 with elements of type ExtensionProductData containing the response.
             */
            function UpdateExtensionBitsProduct(parameters: UpdateExtensionBitsProductParameters): Promise<ResponseData>;
        }
        /** Contains extension chat message methods. */
        namespace ExtensionChatMessage {
            /**
             * Sends a message to the specified broadcaster's chat room.
             * @param broadcasterId The ID of the broadcaster that has activated the extension.
             * @param parameters The SendExtensionChatMessageParameters for the request.
             * @returns A JsonApiResponse containing the response.
             */
            function SendExtensionChatMessage(broadcasterId: string, parameters: SendExtensionChatMessageParameters): Promise<JsonApiResponse>;
        }
        /** Contains extension configuration segment data and methods to get and set segments. */
        namespace ExtensionConfigurationSegment {
            /**
             * Gets the specified configuration segment from the specified extension.
             * @param extensionId The ID of the extension that contains the configuration segment you want to get.
             * @param segment The type of configuration segment to get. Possible case-sensitive values are: broadcaster, developer, global. You may specify one or more segments.
             * @param broadcasterId The ID of the broadcaster that installed the extension. This parameter is required if you set the segment parameter to broadcaster or developer.
             * @returns A ResponseData`1 with elements of type ExtensionConfigurationSegment containing the response.
             */
            function GetExtensionConfigurationSegment(extensionId: string, segment: string[], broadcasterId?: string): Promise<ResponseData>;
            /**
             * Updates a configuration segment. The segment is limited to 5 KB.
             * @param parameters The SetExtensionConfigurationSegmentParameters for the request.
             * @returns A JsonApiResponse containing the response.
             */
            function SetExtensionConfigurationSegment(parameters: SetExtensionConfigurationSegmentParameters): Promise<JsonApiResponse>;
        }
        /** Sends and represents a response element for a request for extension live channels. */
        namespace ExtensionLiveChannel {
            /**
             * Gets a list of broadcasters that are streaming live and have installed or activated the extension.
             * @param extensionId The ID of the extension to get. Returns the list of broadcasters that are live and that have installed or activated this extension.
             * @param first The specific maximum number of items per page in the response. Maximum: 100.
             * @param after The cursor used to get the next page of results.
             * @returns A ResponseData`1 with elements of type ExtensionLiveChannel containing the response.
             */
            function GetExtensionLiveChannels(extensionId: string, first?: number, after?: string): Promise<ResponseData>;
        }
        /** Contains extension PubSub message methods. */
        namespace ExtensionPubSubMessage {
            /**
             * Sends a message to one or more viewers. You can send messages to a specific channel or to all channels where your extension is active.
             * @param parameters The SendExtensionPubSubMessageParameters for the request.
             * @returns A JsonApiResponse containing the response.
             */
            function SendExtensionPubSubMessage(parameters: SendExtensionPubSubMessageParameters): Promise<JsonApiResponse>;
        }
        /** Contains extension required configuration methods. */
        namespace ExtensionRequiredConfiguration {
            /**
             * Updates the extension's required_configuration string.
             * @param broadcasterId The ID of the broadcaster that installed the extension on their channel.
             * @param parameters The SetExtensionRequiredConfigurationParameters for the request.
             * @returns A JsonApiResponse containing the response.
             */
            function SetExtensionRequiredConfiguration(broadcasterId: string, parameters: SetExtensionRequiredConfigurationParameters): Promise<JsonApiResponse>;
        }
        /** Sends and represents a response element for a request for extension secrets. */
        namespace ExtensionSecret {
            /**
             * Creates a shared secret used to sign and verify JWT tokens.
             * @param extensionId The ID of the extension to apply the shared secret to.
             * @param delay The amount of time, in seconds, to delay activating the secret. Minimum: 300. Default: 300.
             * @returns A ResponseData`1 with elements of type ExtensionSecret containing the response.
             */
            function CreateExtensionSecret(extensionId: string, delay?: number): Promise<ResponseData>;
            /**
             * Gets an extension's list of shared secrets.
             * @param extensionId The ID of the extension whose shared secrets you want to get.
             * @returns A ResponseData`1 with elements of type ExtensionSecret containing the response.
             */
            function GetExtensionSecrets(extensionId: string): Promise<ResponseData>;
        }
        /** Sends and represents the response for a request for extension transactions. */
        namespace ExtensionTransaction {
            /**
             * Gets an extension's list of transactions. A transaction records the exchange of a currency (for example, Bits) for a digital product.
             * @param extensionId The ID of the extension whose list of transactions you want to get.
             * @param id A transaction ID used to filter the list of transactions. Maximum: 100.
             * @param first The maximum number of items to return per page in the response. Maximum: 100. Default: 20.
             * @param after The cursor used to get the next page of result.
             * @returns A ResponseData`1 with elements of type ExtensionTransaction containing the response.
             */
            function GetExtensionTransactions(extensionId: string, id?: string[], first?: number, after?: string): Promise<ResponseData>;
        }
    }
    namespace Games {
        /** Represents a game on Twitch. */
        namespace Game {
            /**
             * Gets information about one or more specified games. You may get games by ID, name, or IGDB ID. At least one of these parameters must be provided.
             * @param gameIds A list of game IDs. Maximum of 100 combined IDs/names/IGDB IDs across all parameters.
             * @param gameNames A list of game names. Names must be an exact match. Maximum of 100 combined IDs/names/IGDB IDs across all parameters.
             * @param igdbIds A list of IGDB IDs. Maximum of 100 combined IDs/names/IGDB IDs across all parameters.
             * @returns A ResponseData`1 with elements of type Game containing the response, or null if the request fails.
             */
            function GetGames(gameIds?: string[], gameNames?: string[], igdbIds?: string[]): Promise<ResponseData>;
            /**
             * Gets a list of games, sorted by the number of current viewers in descending order.
             * @param first The maximum number of items to return per page in the response. Minimum: 1. Maximum: 100. Default: 20.
             * @param after The cursor that identifies the page of results to retrieve.
             * @param before The cursor that identifies the page of results to retrieve.
             * @returns A ResponseData`1 with elements of type Game containing the response.
             */
            function GetTopGames(first?: number, after?: string, before?: string): Promise<ResponseData>;
        }
    }
    namespace Goals {
        /** Sends and represents a response element for a request for creator goals. */
        namespace Goal {
            /**
             * Gets the broadcaster's list of active goals. Use this endpoint to get the current progress of each goal.
             * @param broadcasterId The ID of the broadcaster that created the goals.
             * @returns A ResponseData`1 with elements of type Goal containing the response.
             */
            function GetCreatorGoals(broadcasterId: string): Promise<ResponseData>;
        }
    }
    namespace GuestStar {
        /** Represents the channel settings for configuration of the Guest Star feature for a particular host. */
        namespace ChannelGuestStarSettings {
            /**
             * Gets the channel settings for configuration of the Guest Star feature for a particular host.
             * @param broadcasterId The ID of the broadcaster you want to get guest star settings for.
             * @param moderatorId The ID of the broadcaster or a user that has permission to moderate the broadcaster's chat room.
             * @returns A ResponseData`1 with elements of type ChannelGuestStarSettings containing the response, or null if the request fails.
             */
            function GetChannelGuestStarSettings(broadcasterId: string, moderatorId: string): Promise<ResponseData>;
            /**
             * Mutates the channel settings for configuration of the Guest Star feature for a particular host.
             * @param broadcasterId The ID of the broadcaster you want to update Guest Star settings for.
             * @param parameters The parameters to update.
             * @returns A JsonApiResponse containing the response.
             */
            function UpdateChannelGuestStarSettings(broadcasterId: string, parameters: ChannelGuestStarSettingsUpdateParameters): Promise<JsonApiResponse>;
        }
        /** Represents a pending invite to a Guest Star session, including the invitee's ready status while joining the waiting room. */
        namespace GuestStarInvite {
            /**
             * Revokes a previously sent invite for a Guest Star session.
             * @param broadcasterId The ID of the broadcaster running the Guest Star session.
             * @param moderatorId The ID of the broadcaster or a user that has permission to moderate the broadcaster's chat room.
             * @param sessionId The ID of the session for the invite to be revoked on behalf of the broadcaster.
             * @param guestId Twitch User ID for the guest to revoke the Guest Star session invite from.
             * @returns A JsonApiResponse containing the response.
             */
            function DeleteGuestStarInvite(broadcasterId: string, moderatorId: string, sessionId: string, guestId: string): Promise<JsonApiResponse>;
            /**
             * Provides the caller with a list of pending invites to a Guest Star session.
             * @param broadcasterId The ID of the broadcaster running the Guest Star session.
             * @param moderatorId The ID of the broadcaster or a user that has permission to moderate the broadcaster's chat room.
             * @param sessionId The session ID to query for invite status.
             * @returns A ResponseData`1 with elements of type GuestStarInvite containing the response, or null if the request fails.
             */
            function GetGuestStarInvites(broadcasterId: string, moderatorId: string, sessionId: string): Promise<ResponseData>;
            /**
             * Sends an invite to a specified guest on behalf of the broadcaster for a Guest Star session in progress.
             * @param broadcasterId The ID of the broadcaster running the Guest Star session.
             * @param moderatorId The ID of the broadcaster or a user that has permission to moderate the broadcaster's chat room.
             * @param sessionId The session ID for the invite to be sent on behalf of the broadcaster.
             * @param guestId Twitch User ID for the guest to invite to the Guest Star session.
             * @returns A JsonApiResponse containing the response.
             */
            function SendGuestStarInvite(broadcasterId: string, moderatorId: string, sessionId: string, guestId: string): Promise<JsonApiResponse>;
        }
        /** Summary of the Guest Star session details. */
        namespace GuestStarSession {
            /**
             * Programmatically creates a Guest Star session on behalf of the broadcaster.
             * @param broadcasterId The ID of the broadcaster you want to create a Guest Star session for.
             * @returns A ResponseData`1 with elements of type GuestStarSession containing the response, or null if the request fails.
             */
            function CreateGuestStarSession(broadcasterId: string): Promise<ResponseData>;
            /**
             * Programmatically ends a Guest Star session on behalf of the broadcaster.
             * @param broadcasterId The ID of the broadcaster you want to end a Guest Star session for.
             * @param sessionId ID for the session to end on behalf of the broadcaster.
             * @returns A ResponseData`1 with elements of type GuestStarSession containing the response, or null if the request fails.
             */
            function EndGuestStarSession(broadcasterId: string, sessionId: string): Promise<ResponseData>;
            /**
             * Gets information about an ongoing Guest Star session for a particular channel.
             * @param broadcasterId ID for the user hosting the Guest Star session.
             * @param moderatorId The ID of the broadcaster or a user that has permission to moderate the broadcaster's chat room.
             * @returns A ResponseData`1 with elements of type GuestStarSession containing the response, or null if the request fails.
             */
            function GetGuestStarSession(broadcasterId: string, moderatorId: string): Promise<ResponseData>;
        }
        /** Provides methods to assign, update, and remove Guest Star slots. */
        namespace GuestStarSlot {
            /**
             * Allows a previously invited user to be assigned a slot within the active Guest Star session, once that guest has indicated they are ready to join.
             * @param broadcasterId The ID of the broadcaster running the Guest Star session.
             * @param moderatorId The ID of the broadcaster or a user that has permission to moderate the broadcaster's chat room.
             * @param sessionId The ID of the Guest Star session in which to assign the slot.
             * @param guestId The Twitch User ID corresponding to the guest to assign a slot in the session.
             * @param slotId The slot assignment to give to the user.
             * @returns A JsonApiResponse containing the response.
             */
            function AssignGuestStarSlot(broadcasterId: string, moderatorId: string, sessionId: string, guestId: string, slotId: string): Promise<JsonApiResponse>;
            /**
             * Allows a caller to remove a slot assignment from a user participating in an active Guest Star session.
             * @param broadcasterId The ID of the broadcaster running the Guest Star session.
             * @param moderatorId The ID of the broadcaster or a user that has permission to moderate the broadcaster's chat room.
             * @param sessionId The ID of the Guest Star session in which to remove the slot assignment.
             * @param guestId The Twitch User ID corresponding to the guest to remove from the session.
             * @param slotId The slot ID representing the slot assignment to remove from the session.
             * @param shouldReinviteGuest Flag signaling that the guest should be reinvited to the session, sending them back to the invite queue.
             * @returns A JsonApiResponse containing the response.
             */
            function DeleteGuestStarSlot(broadcasterId: string, moderatorId: string, sessionId: string, guestId: string, slotId: string, shouldReinviteGuest?: boolean | null): Promise<JsonApiResponse>;
            /**
             * Allows a user to update the assigned slot for a particular user within the active Guest Star session.
             * @param broadcasterId The ID of the broadcaster running the Guest Star session.
             * @param moderatorId The ID of the broadcaster or a user that has permission to moderate the broadcaster's chat room.
             * @param sessionId The ID of the Guest Star session in which to update slot settings.
             * @param sourceSlotId The slot assignment previously assigned to a user.
             * @param destinationSlotId The slot to move this user assignment to. If occupied, the user assigned will be swapped into source_slot_id.
             * @returns A JsonApiResponse containing the response.
             */
            function UpdateGuestStarSlot(broadcasterId: string, moderatorId: string, sessionId: string, sourceSlotId: string, destinationSlotId?: string): Promise<JsonApiResponse>;
            /**
             * Allows a user to update slot settings for a particular guest within a Guest Star session.
             * @param broadcasterId The ID of the broadcaster running the Guest Star session.
             * @param moderatorId The ID of the broadcaster or a user that has permission to moderate the broadcaster's chat room.
             * @param sessionId The ID of the Guest Star session in which to update a slot's settings.
             * @param slotId The slot assignment that has previously been assigned to a user.
             * @param isAudioEnabled Flag indicating whether the slot is allowed to share their audio with the rest of the session.
             * @param isVideoEnabled Flag indicating whether the slot is allowed to share their video with the rest of the session.
             * @param isLive Flag indicating whether the user assigned to this slot is visible/can be heard from any public subscriptions.
             * @param volume Value from 0-100 that controls the audio volume for shared views containing the slot.
             * @returns A JsonApiResponse containing the response.
             */
            function UpdateGuestStarSlotSettings(broadcasterId: string, moderatorId: string, sessionId: string, slotId: string, isAudioEnabled?: boolean | null, isVideoEnabled?: boolean | null, isLive?: boolean | null, volume?: number | null): Promise<JsonApiResponse>;
        }
    }
    namespace HypeTrain {
        /** Sends and represents a response element from a request for hype train status. */
        namespace HypeTrainStatus {
            /**
             * Get the status of a Hype Train for the specified broadcaster.
             * @param broadcasterId The User ID of the channel broadcaster.
             * @returns A ResponseData`1 with elements of type HypeTrainStatus containing the response.
             */
            function GetHypeTrainStatus(broadcasterId: string): Promise<ResponseData>;
        }
    }
    namespace Moderation {
        namespace Objects {
            /** Represents the broadcaster's AutoMod settings. */
            namespace AutoModSettings {
                /**
                 * Gets the broadcaster's AutoMod settings.
                 * @param broadcasterId The ID of the broadcaster whose AutoMod settings you want to get.
                 * @param moderatorId The ID of the broadcaster or a user that has permission to moderate the broadcaster's chat room.
                 * @returns A ResponseData`1 with elements of type AutoModSettings containing the response.
                 */
                function GetAutoModSettings(broadcasterId: string, moderatorId: string): Promise<ResponseData>;
                /**
                 * Updates the broadcaster's AutoMod settings.
                 * @param broadcasterId The ID of the broadcaster whose AutoMod settings you want to update.
                 * @param moderatorId The ID of the broadcaster or a user that has permission to moderate the broadcaster's chat room.
                 * @param settings The AutoModSettings to apply.
                 * @returns A ResponseData`1 with elements of type AutoModSettings containing the response.
                 */
                function UpdateAutoModSettings(broadcasterId: string, moderatorId: string, settings: AutoModSettings): Promise<ResponseData>;
            }
            /** Represents a response from banning or timing out a user. */
            namespace Ban {
                /**
                 * Bans a user from participating in a broadcaster's chat room or puts them in a timeout.
                 * @param broadcasterId The ID of the broadcaster whose chat room the user is being banned from.
                 * @param moderatorId The ID of the broadcaster or a user that has permission to moderate the broadcaster's chat room.
                 * @param parameters The BanUserParameters identifying the user and type of ban.
                 * @returns A ResponseData`1 with elements of type Ban containing the response.
                 */
                function BanUser(broadcasterId: string, moderatorId: string, parameters: BanUserParameters): Promise<ResponseData>;
                /**
                 * Removes the ban or timeout that was placed on the specified user.
                 * @param broadcasterId The ID of the broadcaster whose chat room the user is banned from chatting in.
                 * @param moderatorId The ID of the broadcaster or a user that has permission to moderate the broadcaster's chat room.
                 * @param userId The ID of the user to remove the ban or timeout from.
                 * @returns A JsonApiResponse containing the response code.
                 */
                function UnbanUser(broadcasterId: string, moderatorId: string, userId: string): Promise<JsonApiResponse>;
            }
            /** Represents a user who has been banned or timed out from a broadcaster's chat room. */
            namespace BannedUser {
                /**
                 * Gets all users that the broadcaster banned or put in a timeout.
                 * @param broadcasterId The ID of the broadcaster whose list of banned users you want to get.
                 * @param userIds A list of user IDs used to filter the results. Maximum of 100 IDs.
                 * @param first The maximum number of items to return per page in the response. Minimum: 1. Maximum: 100. Default: 20.
                 * @param after The cursor that identifies the page of results to retrieve.
                 * @param before The cursor that identifies the page of results to retrieve.
                 * @returns A ResponseData`1 with elements of type BannedUser containing the response, or null if the request fails.
                 */
                function GetBannedUsers(broadcasterId: string, userIds?: string[], first?: number, after?: string, before?: string): Promise<ResponseData>;
            }
            /** Represents a blocked term in a broadcaster's channel. */
            namespace BlockedTerm {
                /**
                 * Adds a word or phrase to the broadcaster's list of blocked terms.
                 * @param broadcasterId The ID of the broadcaster that owns the list of blocked terms.
                 * @param moderatorId The ID of the broadcaster or a user that has permission to moderate the broadcaster's chat room.
                 * @param parameters The AddBlockedTermParameters containing the term to block.
                 * @returns A ResponseData`1 with elements of type BlockedTerm containing the response.
                 */
                function AddBlockedTerm(broadcasterId: string, moderatorId: string, parameters: AddBlockedTermParameters): Promise<ResponseData>;
                /**
                 * Gets the broadcaster's list of non-private, blocked words or phrases.
                 * @param broadcasterId The ID of the broadcaster whose blocked terms you're getting.
                 * @param moderatorId The ID of the broadcaster or a user that has permission to moderate the broadcaster's chat room.
                 * @param first The maximum number of items to return per page in the response. Minimum: 1. Maximum: 100. Default: 20.
                 * @param after The cursor used to get the next page of results.
                 * @returns A ResponseData`1 with elements of type BlockedTerm containing the response.
                 */
                function GetBlockedTerms(broadcasterId: string, moderatorId: string, first?: number, after?: string): Promise<ResponseData>;
                /**
                 * Removes the word or phrase from the broadcaster's list of blocked terms.
                 * @param broadcasterId The ID of the broadcaster that owns the list of blocked terms.
                 * @param moderatorId The ID of the broadcaster or a user that has permission to moderate the broadcaster's chat room.
                 * @param id The ID of the blocked term to remove from the broadcaster's list of blocked terms.
                 * @returns A JsonApiResponse containing the response code.
                 */
                function RemoveBlockedTerm(broadcasterId: string, moderatorId: string, id: string): Promise<JsonApiResponse>;
            }
            /** Represents actions that can be performed on chat messages. */
            namespace ChatMessage {
                /**
                 * Removes a single chat message or all chat messages from the broadcaster's chat room.
                 * @param broadcasterId The ID of the broadcaster that owns the chat room to remove messages from.
                 * @param moderatorId The ID of the broadcaster or a user that has permission to moderate the broadcaster's chat room.
                 * @param messageId The ID of the message to remove. If not specified, the request removes all messages in the broadcaster's chat room.
                 * @returns A JsonApiResponse containing the response code.
                 */
                function DeleteChatMessages(broadcasterId: string, moderatorId: string, messageId?: string): Promise<JsonApiResponse>;
            }
            /** Represents a channel that a user has moderator privileges in. */
            namespace ModeratedChannel {
                /**
                 * Gets a list of channels that the specified user has moderator privileges in.
                 * @param userId A user's ID. Returns the list of channels that this user has moderator privileges in.
                 * @param after The cursor used to get the next page of results.
                 * @param first The maximum number of items to return per page in the response. Minimum: 1. Maximum: 100. Default: 20.
                 * @returns A ResponseData`1 with elements of type ModeratedChannel containing the response.
                 */
                function GetModeratedChannels(userId: string, after?: string, first?: number): Promise<ResponseData>;
            }
            /** Sends and represents a response element for a request to update or retrieve a list of channel moderators. */
            namespace Moderator {
                /**
                 * Adds a moderator to the broadcaster's chat room.
                 * @param broadcasterId The ID of the broadcaster that owns the chat room.
                 * @param userId The ID of the user to add as a moderator in the broadcaster's chat room.
                 * @returns A JsonApiResponse containing the response code.
                 */
                function AddChannelModerator(broadcasterId: string, userId: string): Promise<JsonApiResponse>;
                /**
                 * Gets all users allowed to moderate the broadcaster's chat room.
                 * @param broadcasterId The ID of the broadcaster whose list of moderators you want to get.
                 * @param userId A list of user IDs used to filter the results. Limit: 100.
                 * @param first The maximum number of items to return per page in the response. Minimum: 1. Maximum: 100.
                 * @param after The cursor used to get the next page of results.
                 * @returns A ResponseData`1 with elements of type Moderator containing the response.
                 */
                function GetModerators(broadcasterId: string, userId?: string[], first?: number, after?: string): Promise<ResponseData>;
                /**
                 * Removes a moderator to the broadcaster's chat room.
                 * @param broadcasterId The ID of the broadcaster that owns the chat room.
                 * @param userId The ID of the user to remove as a moderator in the broadcaster's chat room.
                 * @returns A JsonApiResponse containing the response code.
                 */
                function RemoveChannelModerator(broadcasterId: string, userId: string): Promise<JsonApiResponse>;
            }
            /** Sends and represents a response element for a request to retrieve or update the status of Shield Mode. */
            namespace ShieldMode {
                /**
                 * Gets the broadcaster's Shield Mode activation status.
                 * @param broadcasterId The ID of the broadcaster whose Shield Mode activation status you want to get.
                 * @param moderatorId The ID of the broadcaster or one of the broadcaster's moderators.
                 * @returns A ResponseData`1 with elements of type ShieldMode containing the response.
                 */
                function GetShieldModeStatus(broadcasterId: string, moderatorId: string): Promise<ResponseData>;
                /**
                 * Activates or deactivates the broadcaster's Shield Mode.
                 * @param broadcasterId The ID of the broadcaster whose Shield Mode activation status you want to activate or deactivate.
                 * @param moderatorId The ID of the broadcaster or one of the broadcaster's moderators.
                 * @param parameters The ShieldModeUpdateParameters with the request parameters.
                 * @returns A ResponseData`1 with elements of type ShieldMode containing the response.
                 */
                function UpdateShieldModeStatus(broadcasterId: string, moderatorId: string, parameters: ShieldModeUpdateParameters): Promise<ResponseData>;
            }
            /** Represents a suspicious user status in a broadcaster's channel. */
            namespace SuspiciousUser {
                /**
                 * Adds a suspicious user status to a chatter on the broadcaster's channel.
                 * @param broadcasterId The user ID of the broadcaster, indicating the channel where the status is being applied.
                 * @param moderatorId The user ID of the moderator who is applying the status.
                 * @param parameters The AddSuspiciousStatusParameters with the request parameters.
                 * @returns A ResponseData`1 with elements of type SuspiciousUser containing the response.
                 */
                function AddSuspiciousStatus(broadcasterId: string, moderatorId: string, parameters: AddSuspiciousStatusParameters): Promise<ResponseData>;
                /**
                 * Remove a suspicious user status from a chatter on broadcaster's channel.
                 * @param broadcasterId The user ID of the broadcaster, indicating the channel where the status is being removed.
                 * @param moderatorId The user ID of the moderator who is removing the status.
                 * @param userId The ID of the user having the suspicious status removed.
                 * @returns A ResponseData`1 with elements of type SuspiciousUser containing the response.
                 */
                function RemoveSuspiciousStatus(broadcasterId: string, moderatorId: string, userId: string): Promise<ResponseData>;
            }
            /** Sends and represents a response element for a request to update or retrieve a list of channel VIPs. */
            namespace VIP {
                /**
                 * Adds the specified user as a VIP in the broadcaster's channel.
                 * @param broadcasterId The ID of the broadcaster that's adding the user as a VIP.
                 * @param userId The ID of the user to give VIP status to.
                 * @returns A JsonApiResponse containing the response code.
                 */
                function AddChannelVIP(broadcasterId: string, userId: string): Promise<JsonApiResponse>;
                /**
                 * Gets a list of the broadcaster's VIPs.
                 * @param broadcasterId The ID of the broadcaster whose list of VIPs you want to get.
                 * @param userId Filters the list for specific VIPs. Limit: 100.
                 * @param first The maximum number of items to return per page in the response. Minimum: 1. Maximum: 100.
                 * @param after The cursor used to get the next page of results.
                 * @returns A ResponseData`1 with elements of type VIP containing the response.
                 */
                function GetVIPs(broadcasterId: string, userId?: string[], first?: number, after?: string): Promise<ResponseData>;
                /**
                 * Removes the specified user as a VIP in the broadcaster's channel.
                 * @param broadcasterId The ID of the broadcaster who owns the channel where the user has VIP status.
                 * @param userId The ID of the user to remove VIP status from.
                 * @returns A JsonApiResponse containing the response code.
                 */
                function RemoveChannelVIP(broadcasterId: string, userId: string): Promise<JsonApiResponse>;
            }
            /** Represents a warning issued to a user in a broadcaster's chat room. */
            namespace Warning {
                /**
                 * Warns a user in the specified broadcaster's chat room, preventing them from chat interaction until the warning is acknowledged.
                 * @param broadcasterId The ID of the channel in which the warning will take effect.
                 * @param moderatorId The ID of the twitch user who requested the warning.
                 * @param parameters The WarnChatUserParameters with the request parameters.
                 * @returns A ResponseData`1 with elements of type Warning containing the response.
                 */
                function WarnChatUser(broadcasterId: string, moderatorId: string, parameters: WarnChatUserParameters): Promise<ResponseData>;
            }
        }
        /** Represents the result of an AutoMod status check. */
        namespace AutoModStatus {
            /**
             * Checks whether AutoMod would flag the specified message for review.
             * @param broadcasterId The ID of the broadcaster whose AutoMod settings and list of blocked terms are used to check the message.
             * @param parameters The CheckAutoModStatusParameters containing the messages to check.
             * @returns A ResponseData`1 with elements of type AutoModStatus containing the response.
             */
            function CheckAutoModStatus(broadcasterId: string, parameters: CheckAutoModStatusParameters): Promise<ResponseData>;
            /**
             * Allow or deny the message that AutoMod flagged for review.
             * @param parameters The ManageHeldAutoModMessageParameters containing the action details.
             * @returns A JsonApiResponse containing the response code.
             */
            function ManageHeldAutoModMessage(parameters: ManageHeldAutoModMessageParameters): Promise<JsonApiResponse>;
        }
        /** Represents an unban request for a broadcaster's channel. */
        namespace UnbanRequest {
            /**
             * Gets a list of unban requests for a broadcaster's channel.
             * @param broadcasterId The ID of the broadcaster whose channel is receiving unban requests.
             * @param moderatorId The ID of the broadcaster or a user that has permission to moderate the broadcaster's unban requests.
             * @param status Filter by a status.
             * @param userId The ID used to filter what unban requests are returned.
             * @param after Cursor used to get next page of results.
             * @param first The maximum number of items to return per page in response.
             * @returns A ResponseData`1 with elements of type UnbanRequest containing the response.
             */
            function GetUnbanRequests(broadcasterId: string, moderatorId: string, status: string, userId?: string, after?: string, first?: number): Promise<ResponseData>;
            /**
             * Resolves an unban request by approving or denying it.
             * @param broadcasterId The ID of the broadcaster whose channel is approving or denying the unban request.
             * @param moderatorId The ID of the broadcaster or a user that has permission to moderate the broadcaster's unban requests.
             * @param unbanRequestId The ID of the unban request to resolve.
             * @param parameters The ResolveUnbanRequestParameters containing the resolution details.
             * @returns A ResponseData`1 with elements of type UnbanRequest containing the response.
             */
            function ResolveUnbanRequest(broadcasterId: string, moderatorId: string, unbanRequestId: string, parameters: ResolveUnbanRequestParameters): Promise<ResponseData>;
        }
    }
    namespace Polls {
        namespace Objects {
            /** Sends and represents a response element for a request for poll information. */
            namespace Poll {
                /**
                 * Creates a poll that viewers in the broadcaster's channel can vote on.
                 * @param parameters The PollCreationParameters with the request parameters.
                 * @returns A ResponseData`1 with elements of type Poll containing the response.
                 */
                function CreatePoll(parameters: PollCreationParameters): Promise<ResponseData>;
                /**
                 * Ends an active poll. You have the option to end it or end it and archive it.
                 * @param parameters The PollEndParameters with the request parameters.
                 * @returns A ResponseData`1 with elements of type Poll containing the response.
                 */
                function EndPoll(parameters: PollEndParameters): Promise<ResponseData>;
                /**
                 * Gets a list of polls that the broadcaster created.
                 * @param broadcasterId The ID of the broadcaster that created the polls.
                 * @param id A list of IDs that identify the polls to return. Specify this parameter only if you want to filter the list that the request returns. The endpoint ignores duplicate IDs and those not owned by this broadcaster. Maximum: 20
                 * @param first The maximum number of items to return per page in the response. Maximum: 20. Default: 20.
                 * @param after The cursor used to get the next page of results.
                 * @returns A ResponseData`1 with elements of type Poll containing the response.
                 */
                function GetPolls(broadcasterId: string, id?: string[], first?: number, after?: string): Promise<ResponseData>;
            }
        }
    }
    namespace Predictions {
        namespace Objects {
            /** Represents a prediction that viewers can participate in. */
            namespace Prediction {
                /**
                 * Creates a prediction that viewers in the broadcaster's channel can participate in.
                 * @param parameters The PredictionCreationParameters with the request parameters.
                 * @returns A ResponseData`1 with elements of type Prediction containing the response.
                 */
                function CreatePrediction(parameters: PredictionCreationParameters): Promise<ResponseData>;
                /**
                 * Ends an active prediction.
                 * @param parameters The PredictionEndParameters with the request parameters.
                 * @returns A ResponseData`1 with elements of type Prediction containing the response.
                 */
                function EndPrediction(parameters: PredictionEndParameters): Promise<ResponseData>;
                /**
                 * Gets a list of predictions that the broadcaster created.
                 * @param broadcasterId The ID of the broadcaster that created the predictions.
                 * @param id A list of IDs that identify the predictions to return. Specify this parameter only if you want to filter the list that the request returns. The endpoint ignores duplicate IDs and those not owned by this broadcaster. Maximum: 25
                 * @param first The maximum number of items to return per page in the response. Maximum: 25. Default: 20.
                 * @param after The cursor used to get the next page of results.
                 * @returns A ResponseData`1 with elements of type Prediction containing the response.
                 */
                function GetPredictions(broadcasterId: string, id?: string[], first?: number, after?: string): Promise<ResponseData>;
            }
        }
    }
    namespace Raids {
        namespace Objects {
            /** Sends requests to start or cancel a Raid. */
            namespace Raid {
                /**
                 * Cancel a pending raid.
                 * @param broadcasterId The ID of the broadcaster that initiated the raid.
                 * @returns A JsonApiResponse with the response code.
                 */
                function CancelARaid(broadcasterId: string): Promise<JsonApiResponse>;
                /**
                 * Raid another channel by sending the broadcaster's viewers to the targeted channel.
                 * @param fromBroadcasterId The ID of the broadcaster that's sending the raiding party.
                 * @param toBroadcasterId The ID of the broadcaster to raid.
                 * @returns A ResponseData`1 with an element of type Raid containing the response.
                 */
                function StartARaid(fromBroadcasterId: string, toBroadcasterId: string): Promise<ResponseData>;
            }
        }
    }
    namespace Schedule {
        namespace Objects {
            /** Represents a broadcaster's streaming schedule. */
            namespace ChannelSchedule {
                /**
                 * Adds a single or recurring broadcast to the broadcaster's streaming schedule.
                 * @param broadcasterId The ID of the broadcaster that owns the schedule to add the broadcast segment to. This ID must match the user ID in the user access token.
                 * @param parameters The parameters for the new segment.
                 * @returns A ResponseDataObject`1 containing the response.
                 */
                function CreateChannelStreamScheduleSegment(broadcasterId: string, parameters: CreateChannelStreamScheduleSegmentParameters): Promise<ResponseDataObject>;
                /**
                 * Removes a broadcast segment from the broadcaster's streaming schedule.
                 * @param broadcasterId The ID of the broadcaster that owns the streaming schedule. This ID must match the user ID in the user access token.
                 * @param segmentId The ID of the broadcast segment to remove.
                 * @returns A JsonApiResponse containing the response.
                 */
                function DeleteChannelStreamScheduleSegment(broadcasterId: string, segmentId: string): Promise<JsonApiResponse>;
                /**
                 * Gets the broadcaster's streaming schedule as an iCalendar.
                 * @param broadcasterId The ID of the broadcaster that owns the streaming schedule you want to get.
                 * @returns A String containing the iCalendar data, or null if the request fails.
                 */
                function GetChannelICalendar(broadcasterId: string): Promise<string>;
                /**
                 * Gets the broadcaster's streaming schedule.
                 * @param broadcasterId The ID of the broadcaster that owns the streaming schedule you want to get.
                 * @param segmentIds A list of scheduled segment IDs. Maximum of 100 IDs.
                 * @param startTime The UTC date and time that identifies when in the broadcaster's schedule to start returning segments.
                 * @param first The maximum number of items to return per page in the response. Minimum: 1. Maximum: 25. Default: 20.
                 * @param after The cursor that identifies the page of results to retrieve.
                 * @returns A ResponseDataObject`1 containing the response.
                 */
                function GetChannelStreamSchedule(broadcasterId: string, segmentIds?: string[], startTime?: string | null, first?: number, after?: string): Promise<ResponseDataObject>;
                /**
                 * Updates the broadcaster's schedule settings, such as scheduling a vacation.
                 * @param broadcasterId The ID of the broadcaster whose schedule settings you want to update. This ID must match the user ID in the access token.
                 * @param isVacationEnabled A Boolean value that indicates whether the broadcaster has scheduled a vacation.
                 * @param vacationStartTime The UTC date and time of when the broadcaster's vacation starts.
                 * @param vacationEndTime The UTC date and time of when the broadcaster's vacation ends.
                 * @param timezone The time zone that the broadcaster broadcasts from.
                 * @returns A JsonApiResponse containing the response.
                 */
                function UpdateChannelStreamSchedule(broadcasterId: string, isVacationEnabled?: boolean | null, vacationStartTime?: string | null, vacationEndTime?: string | null, timezone?: string): Promise<JsonApiResponse>;
                /**
                 * Updates a scheduled broadcast segment.
                 * @param broadcasterId The ID of the broadcaster who owns the broadcast segment to update. This ID must match the user ID in the user access token.
                 * @param segmentId The ID of the broadcast segment to update.
                 * @param parameters The parameters to update.
                 * @returns A ResponseDataObject`1 containing the response.
                 */
                function UpdateChannelStreamScheduleSegment(broadcasterId: string, segmentId: string, parameters: UpdateChannelStreamScheduleSegmentParameters): Promise<ResponseDataObject>;
            }
        }
    }
    namespace Search {
        /** Represents a game or category found in a search. */
        namespace SearchCategory {
            /**
             * Gets the games or categories that match the specified query.
             * @param query The URI-encoded search string.
             * @param first The maximum number of items to return per page in the response. Minimum: 1. Maximum: 100. Default: 20.
             * @param after The cursor used to get the next page of results.
             * @returns A ResponseData`1 with elements of type SearchCategory containing the response.
             */
            function SearchCategories(query: string, first?: number, after?: string): Promise<ResponseData>;
        }
        /** Represents a channel found in a search. */
        namespace SearchChannel {
            /**
             * Gets the channels that match the specified query and have streamed content within the past 6 months.
             * @param query The URI-encoded search string.
             * @param liveOnly A Boolean value that determines whether the response includes only channels that are currently streaming live. Default: false.
             * @param first The maximum number of items to return per page in the response. Minimum: 1. Maximum: 100. Default: 20.
             * @param after The cursor used to get the next page of results.
             * @returns A ResponseData`1 with elements of type SearchChannel containing the response.
             */
            function SearchChannels(query: string, liveOnly?: boolean, first?: number, after?: string): Promise<ResponseData>;
        }
    }
    namespace Streams {
        /** Represents a channel's stream key. */
        namespace StreamKey {
            /**
             * Gets the channel's stream key.
             * @param broadcasterId The ID of the broadcaster that owns the channel. This ID must match the user ID in the access token.
             * @returns A ResponseData`1 with elements of type StreamKey containing the response.
             */
            function GetStreamKey(broadcasterId: string): Promise<ResponseData>;
        }
        /** Represents a marker in a live stream. */
        namespace StreamMarker {
            /**
             * Adds a marker to a live stream.
             * @param parameters The parameters for creating the stream marker.
             * @returns A ResponseData`1 with elements of type StreamMarker containing the response.
             */
            function CreateStreamMarker(parameters: CreateStreamMarkerParameters): Promise<ResponseData>;
        }
        /** Represents a Twitch stream. */
        namespace TwitchStream {
            /**
             * Gets the list of broadcasters that the user follows and that are streaming live.
             * @param userId The ID of the user whose list of followed streams you want to get. This ID must match the user ID in the access token.
             * @param first The maximum number of items to return per page in the response. Minimum: 1. Maximum: 100. Default: 100.
             * @param after The cursor used to get the next page of results.
             * @returns A ResponseData`1 with elements of type TwitchStream containing the response.
             */
            function GetFollowedStreams(userId: string, first?: number, after?: string): Promise<ResponseData>;
            /**
             * Gets a list of all streams.
             * @param userIds A user ID used to filter the list of streams. Returns only the streams of those users that are broadcasting. Maximum: 100.
             * @param userLogins A user login name used to filter the list of streams. Returns only the streams of those users that are broadcasting. Maximum: 100.
             * @param gameIds A game (category) ID used to filter the list of streams. Returns only the streams that are broadcasting the game (category). Maximum: 100.
             * @param type The type of stream to filter the list of streams by. Default: All.
             * @param languages A language code used to filter the list of streams. Returns only streams that broadcast in the specified language. Maximum: 100.
             * @param first The maximum number of items to return per page in the response. Minimum: 1. Maximum: 100. Default: 20.
             * @param before The cursor used to get the previous page of results.
             * @param after The cursor used to get the next page of results.
             * @returns A ResponseData`1 with elements of type TwitchStream containing the response.
             */
            function GetStreams(userIds?: string[], userLogins?: string[], gameIds?: string[], type?: string, languages?: string[], first?: number, before?: string, after?: string): Promise<ResponseData>;
        }
        /** Represents markers grouped by user. */
        namespace UserMarkers {
            /**
             * Gets a list of markers from the user's most recent stream or from the specified VOD/video.
             * @param userId The ID of the user whose markers you want to get. Returns markers from this user's most recent video.
             * @param videoId A video on demand (VOD)/video ID. Returns markers from this VOD/video.
             * @param first The maximum number of items to return per page in the response. Minimum: 1. Maximum: 100. Default: 20.
             * @param before The cursor used to get the previous page of results.
             * @param after The cursor used to get the next page of results.
             * @returns A ResponseData`1 with elements of type UserMarkers containing the response.
             */
            function GetStreamMarkers(userId?: string, videoId?: string, first?: number, before?: string, after?: string): Promise<ResponseData>;
        }
    }
    namespace Subscriptions {
        /** Sends and represents a response element for a request for a list of subscribers. */
        namespace Subscription {
            /**
             * Checks whether the user subscribes to the broadcaster's channel.
             * @param broadcasterId The ID of a partner or affiliate broadcaster.
             * @param userId The ID of the user that you're checking to see whether they subscribe to the broadcaster in broadcasterId.
             * @returns A SubscriptionResponse with elements of type Subscription containing the response. The response contains a Status of NotFound if the userId is not subscribed to broadcasterId.
             */
            function CheckUserSubscription(broadcasterId: string, userId: string): Promise<SubscriptionResponse>;
            /**
             * Gets a list of users that subscribe to the specified broadcaster.
             * @param broadcasterId The broadcaster's ID.
             * @param userId Filters the list to include only the specified subscribers. You may specify a maximum of 100 subscribers.
             * @param first The maximum number of items to return per page in the response. Maximum: 100. Default: 20.
             * @param before The cursor used to get the previous page of results.
             * @param after The cursor used to get the next page of results.
             * @returns A SubscriptionResponse with elements of type Subscription containing the response.
             */
            function GetBroadcasterSubscriptions(broadcasterId: string, userId?: string[], first?: number, before?: string, after?: string): Promise<SubscriptionResponse>;
        }
    }
    namespace Teams {
        /** Represents a Twitch team. */
        namespace Team {
            /**
             * Gets the list of Twitch teams that the broadcaster is a member of.
             * @param broadcasterId The ID of the broadcaster whose teams you want to get.
             * @returns A ResponseData`1 with elements of type Team containing the response.
             */
            function GetChannelTeams(broadcasterId: string): Promise<ResponseData>;
            /**
             * Gets information about the specified Twitch team.
             * @param teamId The ID of the team to get. This parameter and teamName are mutually exclusive.
             * @param teamName The name of the team to get. This parameter and teamId are mutually exclusive.
             * @returns A ResponseData`1 with elements of type Team containing the response.
             */
            function GetTeams(teamId?: string, teamName?: string): Promise<ResponseData>;
        }
    }
    namespace Users {
        /** Represents a user that the broadcaster has blocked. */
        namespace BlockedUser {
            /**
             * Blocks the specified user from interacting with or having contact with the broadcaster.
             * @param targetUserId The ID of the user to block.
             * @param sourceContext The location where the harassment took place that is causing the broadcaster to block the user.
             * @param reason The reason that the broadcaster is blocking the user.
             * @returns A JsonApiResponse with the response code.
             */
            function BlockUser(targetUserId: string, sourceContext?: string | null, reason?: string | null): Promise<JsonApiResponse>;
            /**
             * Gets the list of users that the broadcaster has blocked.
             * @param broadcasterId The ID of the broadcaster whose list of blocked users you want to get.
             * @param first The maximum number of items to return per page in the response. Minimum: 1. Maximum: 100. Default: 20.
             * @param after The cursor used to get the next page of results.
             * @returns A ResponseData`1 with elements of type BlockedUser containing the response.
             */
            function GetBlockedUsers(broadcasterId: string, first?: number, after?: string): Promise<ResponseData>;
            /**
             * Removes the user from the broadcaster's list of blocked users.
             * @param targetUserId The ID of the user to remove from the broadcaster's list of blocked users.
             * @returns A JsonApiResponse with the response code.
             */
            function UnblockUser(targetUserId: string): Promise<JsonApiResponse>;
        }
        /** Represents a Twitch user, providing details like ID, login name, display name, and broadcaster type. */
        namespace User {
            /**
             * Gets information about one or more specified Twitch users.
             * @param ids A list of user IDs to look up. You may specify a combined maximum of 100 IDs and login names.
             * @param logins A list of user login names to look up. You may specify a combined maximum of 100 IDs and login names.
             * @returns A ResponseData`1 with elements of type User containing the response, or null if the request fails.
             */
            function GetUsers(ids?: string[], logins?: string[]): Promise<ResponseData>;
            /**
             * Updates the specified user's information.
             * @param description The string to update the channel's description to. The description is limited to a maximum of 300 characters. To remove the description, specify an empty string.
             * @returns A ResponseData`1 with elements of type User containing the response, or null if the request fails.
             */
            function UpdateUser(description?: string): Promise<ResponseData>;
        }
        /** Represents the active extensions that the broadcaster has installed. */
        namespace UserActiveExtensions {
            /**
             * Gets the active extensions that the broadcaster has installed for each configuration.
             * @param userId The ID of the broadcaster whose active extensions you want to get.
             * @returns A ResponseDataObject`1 containing the response.
             */
            function GetUserActiveExtensions(userId?: string): Promise<ResponseDataObject>;
            /**
             * Updates an installed extension's information.
             * @param parameters The extensions to update.
             * @returns A ResponseDataObject`1 containing the response.
             */
            function UpdateUserExtensions(parameters: UpdateUserExtensionsParameters): Promise<ResponseDataObject>;
        }
        /** Represents authorization scopes that a user has granted the application. */
        namespace UserAuthorization {
            /**
             * Gets the authorization scopes that the specified user(s) have granted the application.
             * @param userIds The ID of the user(s) you want to check authorization for. You may specify a maximum of 10 IDs.
             * @returns A ResponseData`1 with elements of type UserAuthorization containing the response.
             */
            function GetAuthorizationByUser(userIds: string[]): Promise<ResponseData>;
        }
        /** Represents an extension that the broadcaster has installed. */
        namespace UserExtension {
            /**
             * Gets a list of all extensions (both active and inactive) that the broadcaster has installed.
             * @returns A ResponseData`1 with elements of type UserExtension containing the response.
             */
            function GetUserExtensions(): Promise<ResponseData>;
        }
    }
    namespace Videos {
        /** Sends and represents a response element for a request for a broadcasters videos. */
        namespace Video {
            /**
             * Deletes one or more videos. You may delete past broadcasts, highlights, or uploads.
             * @param id The list of videos to delete. You can delete a maximum of 5 videos per request.
             * @returns A ResponseData`1 with the IDs of the videos that were deleted.
             */
            function DeleteVideos(id: string[]): Promise<ResponseData>;
            /**
             * Gets information about one or more published videos. You may get videos by ID, by user, or by game/category.
             * @param id A list of IDs that identify the videos you want to get. You may specify a maximum of 100 IDs.
             * @param userId The ID of the user whose list of videos you want to get.
             * @param gameId A category or game ID. The response contains a maximum of 500 videos that show this content.
             * @param language A filter used to filter the list of videos by the language that the video owner broadcasts in. For supported languages, set this parameter to the ISO 639-1 two-letter code for the language. If the language is not supported, use `"other"`.
             * @param period A filter used to filter the list of videos by when they were published. Default: All.
             * @param sort The order to sort the returned videos in. Default: Time.
             * @param type A filter used to filter the list of videos by the video's type. Default: All.
             * @param first The maximum number of items to return per page in the response. Limit: 100. Default: 20.
             * @param before The cursor used to get the next page of results.
             * @param after The cursor used to get the previous page of results.
             * @returns A ResponseData`1 with elements of type Video containing the response.
             */
            function GetVideos(id?: string[], userId?: string, gameId?: string, language?: string, period?: string, sort?: string, type?: string, first?: number, before?: string, after?: string): Promise<ResponseData>;
        }
    }
    namespace Whisper {
        /** Sends requests to transmit private messages (Whispers) to other Twitch users. */
        namespace Whisper {
            /**
             * Sends a whisper message to the specified user.
             * @param fromUserId The ID of the user sending the whisper.
             * @param toUserId The ID of the user to receive the whisper.
             * @param message A Whisper containing the message to send.
             * @returns A JsonApiResponse with the response code.
             */
            function SendWhisper(fromUserId: string, toUserId: string, message: Whisper): Promise<JsonApiResponse>;
        }
    }
}

declare namespace StreamActionsYouTubeApi {
    namespace Channels {
        /** Represents a YouTube channel resource and provides access to `channels.list`. */
        namespace Channel {
            /**
             * Retrieves one or more YouTube channels via `channels.list`, automatically batching channel ID lookups in chunks of up to 50 IDs.
             * @param ids Optional YouTube channel IDs to retrieve (batched in groups of up to 50 per HTTP request).
             * @param forHandle Optional YouTube handle (for example, `@handle`) to resolve.
             * @param forUsername Optional legacy YouTube username to resolve.
             * @param mine true to retrieve the authenticated user's channel (requires OAuth user token).
             * @param part Comma-separated resource parts to request. Defaults to `snippet,contentDetails,statistics`.
             * @param maxResults Optional maximum items per page (1 to 50).
             * @param pageToken Optional pagination token.
             * @returns A YouTubeListResponse`1 containing matching Channel items, or error details.
             */
            function GetAsync(ids?: string[], forHandle?: string, forUsername?: string, mine?: boolean, part?: string, maxResults?: number | null, pageToken?: string): Promise<YouTubeListResponse>;
        }
    }
    namespace LatestVideos {
        /** Retrieves a channel's latest videos or Shorts without calling the expensive `search.list` endpoint (100 units), using `channels.list` (cached), `playlistItems.list`, and batched `videos.list` calls (1 unit each). */
        namespace YouTubeLatestVideosClient {
            /**
             * Retrieves the latest videos or Shorts for a YouTube channel using only `channels.list` (when UploadsPlaylistId is not cached), `playlistItems.list`, and batched `videos.list`.
             * @param channelId The YouTube channel ID.
             * @param options Optional filtering, pagination, and cached uploads playlist settings.
             * @returns A YouTubeLatestVideosResult containing matching videos and the resolved uploads playlist ID.
             */
            function GetLatestAsync(channelId: string, options?: YouTubeLatestVideosOptions): Promise<YouTubeLatestVideosResult>;
        }
    }
    namespace LiveBroadcasts {
        /** Represents a YouTube live broadcast resource and provides `liveBroadcasts.list`, `update`, `transition`, and `cuepoint` operations. */
        namespace LiveBroadcast {
            /**
             * Retrieves live broadcasts for the authenticated channel or by ID via `liveBroadcasts.list`.
             * @param ids Optional broadcast IDs to retrieve.
             * @param broadcastStatus Optional broadcast status filter (`all`, `active`, `completed`, or `upcoming`).
             * @param broadcastType Optional broadcast type filter (`all`, `event`, or `persistent`).
             * @param mine Optional flag to return only broadcasts owned by the authenticated user.
             * @param part Comma-separated resource parts. Defaults to `snippet,contentDetails,status`.
             * @param maxResults Optional maximum results per page (1 to 50).
             * @param pageToken Optional pagination token.
             * @returns A YouTubeListResponse`1 containing matching LiveBroadcast entries.
             */
            function GetAsync(ids?: string[], broadcastStatus?: string, broadcastType?: string, mine?: boolean | null, part?: string, maxResults?: number | null, pageToken?: string): Promise<YouTubeListResponse>;
            /**
             * Inserts an ad cuepoint into a live broadcast via `liveBroadcasts.cuepoint`.
             * @param broadcastId The ID of the live broadcast.
             * @param cueType The cuepoint type (defaults to `cueTypeAd`).
             * @param durationSeconds Optional duration of the ad break in seconds.
             * @param walltimeMs Optional UTC wall-clock insertion timestamp in milliseconds.
             * @param insertionOffsetTimeMs Optional stream offset insertion time in milliseconds.
             * @returns A LiveBroadcastCuepoint describing the inserted cuepoint.
             */
            function InsertCuepointAsync(broadcastId: string, cueType?: string, durationSeconds?: number | null, walltimeMs?: number | null, insertionOffsetTimeMs?: number | null): Promise<LiveBroadcastCuepoint>;
            /**
             * Transitions a YouTube live broadcast to a new lifecycle state via `liveBroadcasts.transition`.
             * @param broadcastId The ID of the broadcast to transition.
             * @param targetStatus The target lifecycle status (Testing, Live, or Complete).
             * @param part Comma-separated resource parts to return. Defaults to `snippet,contentDetails,status`.
             * @returns The transitioned LiveBroadcast resource.
             */
            function TransitionAsync(broadcastId: string, targetStatus: string, part?: string): Promise<LiveBroadcast>;
            /**
             * Updates a YouTube live broadcast's metadata via `liveBroadcasts.update`.
             * @param request The LiveBroadcastUpdateRequest payload.
             * @param part Optional comma-separated parts to update.
             * @returns The updated LiveBroadcast resource.
             */
            function UpdateAsync(request: LiveBroadcastUpdateRequest, part?: string): Promise<LiveBroadcast>;
        }
    }
    namespace LiveChatBans {
        /** Represents a YouTube live chat ban resource and provides `liveChatBans.insert` and `liveChatBans.delete` operations. */
        namespace LiveChatBan {
            /**
             * Removes a live chat ban (unbans a user) via `liveChatBans.delete`.
             * @param banId The ID of the ban resource returned by String).
             * @returns A JsonApiResponse indicating the HTTP status of the deletion.
             */
            function DeleteAsync(banId: string): Promise<JsonApiResponse>;
            /**
             * Bans or times out a user in a YouTube live chat via `liveChatBans.insert`.
             * @param liveChatId The target live chat ID.
             * @param bannedChannelId The YouTube channel ID of the user to ban or time out.
             * @param banType The ban type (Temporary or Permanent).
             * @param banDurationSeconds Timeout duration in seconds; required and positive when banType is Temporary, and must be null for permanent bans.
             * @param part Comma-separated resource parts. Defaults to `snippet`.
             * @returns The created LiveChatBan resource.
             */
            function InsertAsync(liveChatId: string, bannedChannelId: string, banType?: string, banDurationSeconds?: number | null, part?: string): Promise<LiveChatBan>;
        }
    }
    namespace LiveChatMessages {
        /** Represents a YouTube live chat message resource and provides REST `list`, `insert`, and `delete` operations. */
        namespace LiveChatMessage {
            /**
             * Deletes a live chat message via `liveChatMessages.delete`.
             * @param messageId The ID of the live chat message to delete.
             * @returns A JsonApiResponse indicating the HTTP status of the deletion.
             */
            function DeleteAsync(messageId: string): Promise<JsonApiResponse>;
            /**
             * Retrieves live chat messages via the REST `liveChatMessages.list` endpoint (used directly or as fallback when gRPC streaming encounters transient errors).
             * @param liveChatId The live chat ID to poll.
             * @param part Comma-separated resource parts. Defaults to `id,snippet,authorDetails`.
             * @param hl Optional BCP-47 localization language for system messages.
             * @param profileImageSize Optional square avatar pixel dimension (16 to 720).
             * @param maxResults Optional maximum items per page (200 to 2000).
             * @param pageToken Optional pagination cursor from a previous LiveChatMessageListResponse.
             * @returns A LiveChatMessageListResponse containing messages, polling interval, and next page token.
             */
            function GetAsync(liveChatId: string, part?: string, hl?: string, profileImageSize?: number | null, maxResults?: number | null, pageToken?: string): Promise<LiveChatMessageListResponse>;
            /**
             * Posts a text message to a live chat via `liveChatMessages.insert`.
             * @param liveChatId The target live chat ID.
             * @param messageText The chat message text to send.
             * @param part Comma-separated parts to include and return. Defaults to `snippet`.
             * @returns The created LiveChatMessage resource.
             */
            function InsertAsync(liveChatId: string, messageText: string, part?: string): Promise<LiveChatMessage>;
        }
    }
    namespace LiveChatModerators {
        /** Represents a YouTube live chat moderator resource and provides `list`, `insert`, and `delete` operations. */
        namespace LiveChatModerator {
            /**
             * Removes a moderator from a YouTube live chat via `liveChatModerators.delete`.
             * @param moderatorId The unique moderator assignment ID returned by String) or String).
             * @returns A JsonApiResponse indicating the HTTP status of the deletion.
             */
            function DeleteAsync(moderatorId: string): Promise<JsonApiResponse>;
            /**
             * Lists moderators assigned to a live chat via `liveChatModerators.list`.
             * @param liveChatId The live chat ID.
             * @param part Comma-separated resource parts. Defaults to `id,snippet`.
             * @param maxResults Optional maximum results per page (1 to 50).
             * @param pageToken Optional pagination token.
             * @returns A YouTubeListResponse`1 containing matching LiveChatModerator records.
             */
            function GetAsync(liveChatId: string, part?: string, maxResults?: number | null, pageToken?: string): Promise<YouTubeListResponse>;
            /**
             * Adds a moderator to a YouTube live chat via `liveChatModerators.insert`.
             * @param liveChatId The target live chat ID.
             * @param moderatorChannelId The YouTube channel ID of the user to promote to moderator.
             * @param part Comma-separated resource parts. Defaults to `snippet`.
             * @returns The created LiveChatModerator resource.
             */
            function InsertAsync(liveChatId: string, moderatorChannelId: string, part?: string): Promise<LiveChatModerator>;
        }
    }
    namespace LiveStreams {
        /** Represents a YouTube live ingestion stream resource and provides `liveStreams.list`. */
        namespace LiveStream {
            /**
             * Retrieves live streams owned by the authenticated user or matching specified IDs via `liveStreams.list`.
             * @param ids Optional live stream IDs to retrieve.
             * @param mine Optional flag to return only streams owned by the authenticated user.
             * @param part Comma-separated resource parts. Defaults to `snippet,cdn,status`.
             * @param maxResults Optional maximum results per page (1 to 50).
             * @param pageToken Optional pagination token.
             * @returns A YouTubeListResponse`1 containing matching LiveStream items.
             */
            function GetAsync(ids?: string[], mine?: boolean | null, part?: string, maxResults?: number | null, pageToken?: string): Promise<YouTubeListResponse>;
        }
    }
    namespace PlaylistItems {
        /** Represents a YouTube playlist item resource and provides access to `playlistItems.list`. */
        namespace PlaylistItem {
            /**
             * Retrieves items from a YouTube playlist or by playlist item IDs via `playlistItems.list`.
             * @param playlistId The playlist ID whose items should be retrieved.
             * @param ids Optional playlist item IDs to retrieve.
             * @param videoId Optional video ID filter within the specified playlistId.
             * @param part Comma-separated resource parts to request. Defaults to `snippet,contentDetails,status`.
             * @param maxResults Optional maximum number of items to return (1 to 50).
             * @param pageToken Optional pagination token.
             * @returns A YouTubeListResponse`1 containing matching PlaylistItem entries.
             */
            function GetAsync(playlistId?: string, ids?: string[], videoId?: string, part?: string, maxResults?: number | null, pageToken?: string): Promise<YouTubeListResponse>;
        }
    }
    namespace SuperChatEvents {
        /** Represents a YouTube Super Chat / Super Sticker event resource and provides `superChatEvents.list`. */
        namespace SuperChatEvent {
            /**
             * Lists Super Chat and Super Sticker events for the authenticated channel via `superChatEvents.list`.
             * @param part Comma-separated resource parts. Defaults to `id,snippet`.
             * @param hl Optional BCP-47 localization language code.
             * @param maxResults Optional maximum results per page (1 to 50).
             * @param pageToken Optional pagination token.
             * @returns A YouTubeListResponse`1 containing matching SuperChatEvent items.
             */
            function GetAsync(part?: string, hl?: string, maxResults?: number | null, pageToken?: string): Promise<YouTubeListResponse>;
        }
    }
    namespace Videos {
        /** Represents a YouTube video resource and provides `videos.list` and `videos.update` operations. */
        namespace Video {
            /**
             * Retrieves one or more YouTube videos via `videos.list`, automatically batching video IDs in chunks of up to 50.
             * @param ids Optional YouTube video IDs to retrieve (automatically batched in chunks of up to 50).
             * @param chart Optional chart filter (for example, `mostPopular`).
             * @param myRating Optional rating filter (`like` or `dislike`; requires OAuth user token).
             * @param part Comma-separated resource parts to request. Defaults to `snippet,contentDetails,liveStreamingDetails,statistics,status`.
             * @param maxResults Optional maximum results per page (1 to 50).
             * @param pageToken Optional pagination token.
             * @returns A YouTubeListResponse`1 containing matching Video items.
             */
            function GetAsync(ids?: string[], chart?: string, myRating?: string, part?: string, maxResults?: number | null, pageToken?: string): Promise<YouTubeListResponse>;
            /**
             * Updates a YouTube video's metadata via `videos.update`.
             * @param request The VideoUpdateRequest containing the video ID and updated properties.
             * @param part Comma-separated parts included in request. Defaults to parts derived from non-null properties.
             * @returns The updated Video resource, or error details.
             */
            function UpdateAsync(request: VideoUpdateRequest, part?: string): Promise<Video>;
        }
    }
}

declare namespace StreamActionsDiscordApi {
    namespace Components {
        /** Serializes and deserializes DiscordMessageComponent hierarchies using Discord's integer `type` discriminator. */
        namespace DiscordMessageComponentJsonConverter {
            /**
             * Reads a polymorphic DiscordMessageComponent from JSON.
             * @param reader The UTF-8 JSON reader.
             * @param typeToConvert The target type.
             * @param options The serializer options.
             * @returns The deserialized component, or null if JSON null.
             */
            function Read(reader: Utf8JsonReader, typeToConvert: Type, options: JsonSerializerOptions): DiscordMessageComponent;
            /**
             * Writes a concrete DiscordMessageComponent as JSON.
             * @param writer The UTF-8 JSON writer.
             * @param value The component instance to serialize.
             * @param options The serializer options.
             */
            function Write(writer: Utf8JsonWriter, value: DiscordMessageComponent, options: JsonSerializerOptions): void;
        }
    }
    namespace Gateway {
        /** Parses Gateway `DISPATCH` (`op: 0`) JSON payloads into strongly typed event models. */
        namespace DiscordGatewayEventParser {
            /**
             * Deserializes a Gateway `DISPATCH``d` element based on eventName.
             * @param eventName The Gateway dispatch event name (`t`).
             * @param data The raw JSON payload element (`d`).
             * @returns The strongly typed event object for supported events, or null if unrecognized or empty.
             */
            function ParseDispatch(eventName: string, data: JsonElement | null): unknown;
        }
        /** Enforces Discord Gateway intent policy constraints, rejecting GuildPresences and requiring explicit opt-in for MessageContent. */
        namespace DiscordGatewayIntentValidator {
            /**
             * Validates the requested DiscordGatewayIntents bitmask against SDK policy.
             * @param intents The requested Gateway intents.
             * @param allowMessageContentIntent Whether the caller explicitly opted in to MessageContent.
             * @returns The validated DiscordGatewayIntents value.
             */
            function Validate(intents: string, allowMessageContentIntent?: boolean): string;
        }
        /** Manages a single Discord Gateway v10 WebSocket shard lifecycle including `HELLO`, `TimeProvider`-driven heartbeats, zombie detection, `IDENTIFY`, `RESUME`, `RECONNECT`, and `ArrayPool<byte>` frame assembly. */
        namespace DiscordGatewayShardClient {
            /**
             * Synchronously stops and disposes the shard client.
             */
            function Dispose(): void;
            /**
             * Stops the shard and releases all owned resources.
             * @returns A ValueTask representing the asynchronous disposal.
             */
            function DisposeAsync(): Promise<void>;
            /**
             * Sends an arbitrary Gateway opcode payload over the active WebSocket connection.
             * @param opcode The DiscordGatewayOpcodes value.
             * @param data The payload data object serialized as `d`.
             * @returns A Task representing the asynchronous send operation.
             */
            function SendOpcodeAsync(opcode: string, data: unknown): Promise<void>;
            /**
             * Connects the shard to the Gateway and starts the background event, heartbeat, and reconnect loop.
             * @returns A Task that completes once the initial WebSocket connection is open.
             */
            function StartAsync(): Promise<void>;
            /**
             * Gracefully stops the shard, closes any open WebSocket, and waits for the background loop to exit.
             * @returns A Task representing the asynchronous shutdown.
             */
            function StopAsync(): Promise<void>;
        }
        /** Coordinates a multi-shard or sparse-subset Discord Gateway topology and routes guild operations using `(guild_id >> 22) % num_shards`. */
        namespace DiscordGatewayShardCoordinator {
            /**
             * Disposes all managed shards synchronously.
             */
            function Dispose(): void;
            /**
             * Disposes all managed shards asynchronously.
             * @returns A ValueTask representing the asynchronous disposal.
             */
            function DisposeAsync(): Promise<void>;
            /**
             * Returns the shard client for a specific zero-based shardId.
             * @param shardId The zero-based shard index.
             * @returns The DiscordGatewayShardClient.
             */
            function GetShard(shardId: number): DiscordGatewayShardClient;
            /**
             * Computes the shard index for guildId and returns the responsible DiscordGatewayShardClient.
             * @param guildId The string Discord guild snowflake.
             * @returns The DiscordGatewayShardClient assigned to guildId.
             */
            function GetShardForGuild(guildId: string): DiscordGatewayShardClient;
            /**
             * Computes the shard index for guildId and returns the responsible DiscordGatewayShardClient.
             * @param guildId The 64-bit Discord guild snowflake.
             * @returns The DiscordGatewayShardClient assigned to guildId.
             */
            function GetShardForGuild(guildId: number): DiscordGatewayShardClient;
            /**
             * Routes a Gateway opcode payload to the shard owning guildId.
             * @param guildId The target guild snowflake.
             * @param opcode The DiscordGatewayOpcodes value.
             * @param data The payload data object.
             * @returns A Task representing the send operation.
             */
            function SendToGuildShardAsync(guildId: number, opcode: string, data: unknown): Promise<void>;
            /**
             * Starts all shards sequentially, applying _identifyDelay between shards when configured.
             * @returns A Task representing startup completion across all shards.
             */
            function StartAllAsync(): Promise<void>;
            /**
             * Gracefully stops all managed shards concurrently.
             * @returns A Task representing shutdown completion across all shards.
             */
            function StopAllAsync(): Promise<void>;
        }
    }
    namespace Interactions {
        /** Manages Discord's 3-second interaction acknowledgement window, deferred responses, original edits, and follow-up messages. */
        namespace DiscordInteractionLifecycle {
            /**
             * Sends a DeferredChannelMessageWithSource acknowledgement within the 3-second window.
             * @param ephemeral Whether the subsequent response should only be visible to the invoking user.
             * @returns A Task representing the asynchronous operation.
             */
            function DeferAsync(ephemeral?: boolean): Promise<void>;
            /**
             * Sends a DeferredUpdateMessage acknowledgement for a component interaction.
             * @returns A Task representing the asynchronous operation.
             */
            function DeferUpdateAsync(): Promise<void>;
            /**
             * Deletes a follow-up message sent during this interaction.
             * @param messageId The follow-up message snowflake ID.
             * @returns A Task representing the asynchronous operation.
             */
            function DeleteFollowupAsync(messageId: string): Promise<void>;
            /**
             * Deletes the initial interaction response (`@original`).
             * @returns A Task representing the asynchronous operation.
             */
            function DeleteOriginalAsync(): Promise<void>;
            /**
             * Edits a follow-up message sent during this interaction.
             * @param messageId The follow-up message snowflake ID.
             * @param request The updated message payload.
             * @returns The updated DiscordMessage.
             */
            function EditFollowupAsync(messageId: string, request: DiscordEditWebhookMessageRequest): Promise<DiscordMessage>;
            /**
             * Edits the original interaction response (`@original`).
             * @param request The updated message payload.
             * @returns The updated DiscordMessage.
             */
            function EditOriginalAsync(request: DiscordEditWebhookMessageRequest): Promise<DiscordMessage>;
            /**
             * Immediately acknowledges the interaction with DeferredChannelMessageWithSource, runs work, and delivers the final payload to `@original`.
             * @param work Asynchronous work producing the final edited message payload.
             * @param ephemeral Whether the deferred and final response should be ephemeral.
             * @returns The final edited DiscordMessage.
             */
            function ExecuteWithDeferredAckAsync(work: Func, ephemeral?: boolean): Promise<DiscordMessage>;
            /**
             * Responds to an autocomplete interaction with ApplicationCommandAutocompleteResult.
             * @param choices The autocomplete suggestion choices (up to 25).
             * @returns A Task representing the asynchronous operation.
             */
            function RespondAutocompleteAsync(choices: DiscordApplicationCommandOptionChoice[]): Promise<void>;
            /**
             * Immediately responds to the interaction with a channel message (ChannelMessageWithSource).
             * @param data The callback response message data.
             * @returns A Task representing the asynchronous operation.
             */
            function RespondImmediateAsync(data: DiscordInteractionCallbackData): Promise<void>;
            /**
             * Sends a follow-up message after the initial acknowledgement.
             * @param request The follow-up message payload.
             * @returns The created follow-up DiscordMessage.
             */
            function SendFollowupAsync(request: DiscordExecuteWebhookRequest): Promise<DiscordMessage>;
            /**
             * Immediately updates the component's parent message (UpdateMessage).
             * @param data The updated message payload data.
             * @returns A Task representing the asynchronous operation.
             */
            function UpdateMessageAsync(data: DiscordInteractionCallbackData): Promise<void>;
        }
        /** Provides Discord Guild Application Command CRUD and Interaction response/follow-up lifecycle REST operations. */
        namespace DiscordInteractionsClient {
            /**
             * Replaces all registered guild Application Commands for an application in a single bulk overwrite call.
             * @param applicationId The application snowflake ID.
             * @param guildId The target guild snowflake ID.
             * @param commands The complete set of commands to register for the guild.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns The registered DiscordApplicationCommand list.
             */
            function BulkOverwriteGuildCommandsAsync(applicationId: string, guildId: string, commands: DiscordCreateApplicationCommandRequest[], workspaceKey?: string): Promise<DiscordApplicationCommand[]>;
            /**
             * Sends a follow-up message after an interaction has already been acknowledged.
             * @param applicationId The application snowflake ID.
             * @param interactionToken The interaction continuation token.
             * @param request The follow-up message payload.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns The created follow-up DiscordMessage.
             */
            function CreateFollowupMessageAsync(applicationId: string, interactionToken: string, request: DiscordExecuteWebhookRequest, workspaceKey?: string): Promise<DiscordMessage>;
            /**
             * Creates or updates a single guild Application Command.
             * @param applicationId The application snowflake ID.
             * @param guildId The target guild snowflake ID.
             * @param command The command definition.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns The created or updated DiscordApplicationCommand.
             */
            function CreateGuildCommandAsync(applicationId: string, guildId: string, command: DiscordCreateApplicationCommandRequest, workspaceKey?: string): Promise<DiscordApplicationCommand>;
            /**
             * Sends the initial response or deferred acknowledgement for a Discord interaction within the 3-second deadline.
             * @param interactionId The interaction snowflake ID.
             * @param interactionToken The interaction continuation token.
             * @param response The callback response payload (for example, types 4, 5, 6, 7, or 8).
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns A Task representing the asynchronous operation.
             */
            function CreateInteractionResponseAsync(interactionId: string, interactionToken: string, response: DiscordInteractionResponse, workspaceKey?: string): Promise<void>;
            /**
             * Deletes a previously sent follow-up message for an interaction.
             * @param applicationId The application snowflake ID.
             * @param interactionToken The interaction continuation token.
             * @param messageId The follow-up message snowflake ID.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns A Task representing the asynchronous operation.
             */
            function DeleteFollowupMessageAsync(applicationId: string, interactionToken: string, messageId: string, workspaceKey?: string): Promise<void>;
            /**
             * Deletes a guild Application Command by snowflake ID.
             * @param applicationId The application snowflake ID.
             * @param guildId The target guild snowflake ID.
             * @param commandId The command snowflake ID to delete.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns A Task representing the asynchronous operation.
             */
            function DeleteGuildCommandAsync(applicationId: string, guildId: string, commandId: string, workspaceKey?: string): Promise<void>;
            /**
             * Deletes the initial interaction response message (`@original`).
             * @param applicationId The application snowflake ID.
             * @param interactionToken The interaction continuation token.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns A Task representing the asynchronous operation.
             */
            function DeleteOriginalInteractionResponseAsync(applicationId: string, interactionToken: string, workspaceKey?: string): Promise<void>;
            /**
             * Edits a previously sent interaction follow-up message.
             * @param applicationId The application snowflake ID.
             * @param interactionToken The interaction continuation token.
             * @param messageId The follow-up message snowflake ID.
             * @param request The updated message payload.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns The updated DiscordMessage.
             */
            function EditFollowupMessageAsync(applicationId: string, interactionToken: string, messageId: string, request: DiscordEditWebhookMessageRequest, workspaceKey?: string): Promise<DiscordMessage>;
            /**
             * Edits the initial interaction response message (`@original`), typically after deferring with type `5` or `6`.
             * @param applicationId The application snowflake ID.
             * @param interactionToken The interaction continuation token.
             * @param request The updated message payload.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns The updated DiscordMessage.
             */
            function EditOriginalInteractionResponseAsync(applicationId: string, interactionToken: string, request: DiscordEditWebhookMessageRequest, workspaceKey?: string): Promise<DiscordMessage>;
            /**
             * Lists all Application Commands registered for a specific guild.
             * @param applicationId The application snowflake ID.
             * @param guildId The target guild snowflake ID.
             * @param withLocalizations Whether to include full localization dictionaries in the response.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns The list of DiscordApplicationCommand entries.
             */
            function GetGuildCommandsAsync(applicationId: string, guildId: string, withLocalizations?: boolean, workspaceKey?: string): Promise<DiscordApplicationCommand[]>;
        }
    }
    namespace OAuth {
        /** Implements Discord OAuth2 authorization URL generation (with PKCE S256 and bot invite options), code exchange, token refresh, revocation, and authorization introspection. */
        namespace DiscordOAuthClient {
            /**
             * Builds a Discord OAuth2 authorization or bot invite Uri with optional PKCE S256, bot permission bitmask, and guild pre-selection.
             * @param clientId The Discord application client ID.
             * @param redirectUri The registered OAuth2 redirect URI.
             * @param scopes The requested OAuth2 scopes (for example, `identify`, `bot`, `applications.commands`).
             * @param state The opaque CSRF protection state parameter.
             * @param codeChallenge Optional RFC 7636 S256 PKCE code challenge.
             * @param permissions Optional bot invite permissions bitmask when `bot` scope is requested.
             * @param guildId Optional guild snowflake ID to pre-select during bot authorization.
             * @param disableGuildSelect When true, prevents the user from changing the selected guild.
             * @param prompt Optional Discord prompt behavior (`consent` or `none`).
             * @param responseType The OAuth2 `response_type`, defaulting to `code`.
             * @returns The fully constructed authorization Uri.
             */
            function BuildAuthorizeUri(clientId: string, redirectUri: string, scopes: string[], state?: string, codeChallenge?: string, permissions?: string | null, guildId?: string, disableGuildSelect?: boolean, prompt?: string, responseType?: string): string;
            /**
             * Computes the RFC 7636 `S256` PKCE code challenge from a validated codeVerifier.
             * @param codeVerifier The PKCE code verifier (43 to 128 unreserved characters).
             * @returns The Base64Url-encoded SHA-256 code challenge without padding.
             */
            function ComputeCodeChallengeS256(codeVerifier: string): string;
            /**
             * Releases the internally created HttpClient, if owned by this instance.
             */
            function Dispose(): void;
            /**
             * Exchanges an authorization code for an OAuth2 access token and refresh token.
             * @param clientId The Discord application client ID.
             * @param clientSecret The Discord application client secret.
             * @param code The authorization code received from Discord's redirect callback.
             * @param redirectUri The exact redirect URI used during authorization.
             * @param codeVerifier Optional RFC 7636 PKCE code verifier matching the challenge sent in String).
             * @returns The DiscordOAuthTokenResponse.
             */
            function ExchangeCodeAsync(clientId: string, clientSecret: string, code: string, redirectUri: string, codeVerifier?: string): Promise<DiscordOAuthTokenResponse>;
            /**
             * Generates a cryptographically random RFC 7636 PKCE code verifier.
             * @param byteLength Number of random bytes before Base64Url encoding (32 to 96 bytes, yielding 43 to 128 characters).
             * @returns A Base64Url-encoded PKCE code verifier.
             */
            function GenerateCodeVerifier(byteLength?: number): string;
            /**
             * Retrieves current authorization details (application, scopes, expiration, and user) for an OAuth2 bearer token.
             * @param bearerAccessToken The OAuth2 bearer access token.
             * @returns The DiscordApplicationAuthorization details.
             */
            function GetCurrentAuthorizationAsync(bearerAccessToken: string): Promise<DiscordApplicationAuthorization>;
            /**
             * Refreshes an expired or expiring Discord OAuth2 access token using a refresh token.
             * @param clientId The Discord application client ID.
             * @param clientSecret The Discord application client secret.
             * @param refreshToken The OAuth2 refresh token.
             * @returns The refreshed DiscordOAuthTokenResponse.
             */
            function RefreshTokenAsync(clientId: string, clientSecret: string, refreshToken: string): Promise<DiscordOAuthTokenResponse>;
            /**
             * Revokes an active Discord OAuth2 access token or refresh token.
             * @param clientId The Discord application client ID.
             * @param clientSecret The Discord application client secret.
             * @param token The access or refresh token to revoke.
             * @param tokenTypeHint Optional token type hint (`access_token` or `refresh_token`).
             * @returns A Task representing the asynchronous operation.
             */
            function RevokeTokenAsync(clientId: string, clientSecret: string, token: string, tokenTypeHint?: string): Promise<void>;
        }
        /** Represents stored credential and expiration metadata for a Discord Bot or OAuth2 Bearer token. */
        namespace DiscordToken {
            /**
             * Creates a DiscordToken from an OAuth2 token endpoint response.
             * @param response The DiscordOAuthTokenResponse returned by Discord.
             * @param timeProvider Optional TimeProvider used to compute ExpiresAtUtc.
             * @returns A new DiscordToken instance.
             */
            function FromOAuthResponse(response: DiscordOAuthTokenResponse, timeProvider?: TimeProvider): DiscordToken;
        }
    }
    namespace Permissions {
        /** Converts nullable DiscordPermissions values to and from Discord's decimal string or integer JSON representation. */
        namespace DiscordNullablePermissionsJsonConverter {
            /**
             * Reads a nullable DiscordPermissions value from JSON.
             * @param reader The UTF-8 JSON reader.
             * @param typeToConvert The target type.
             * @param options The serializer options.
             * @returns The parsed DiscordPermissions value, or null.
             */
            function Read(reader: Utf8JsonReader, typeToConvert: Type, options: JsonSerializerOptions): string | null;
            /**
             * Writes a nullable DiscordPermissions value as a decimal string or JSON null.
             * @param writer The UTF-8 JSON writer.
             * @param value The nullable permission flags to serialize.
             * @param options The serializer options.
             */
            function Write(writer: Utf8JsonWriter, value: string | null, options: JsonSerializerOptions): void;
        }
        /** Converts DiscordPermissions values to and from Discord's decimal string or integer JSON representation. */
        namespace DiscordPermissionsJsonConverter {
            /**
             * Reads a DiscordPermissions value from JSON.
             * @param reader The UTF-8 JSON reader.
             * @param typeToConvert The target type.
             * @param options The serializer options.
             * @returns The parsed DiscordPermissions bitmask.
             */
            function Read(reader: Utf8JsonReader, typeToConvert: Type, options: JsonSerializerOptions): string;
            /**
             * Writes a DiscordPermissions value as a decimal string in JSON.
             * @param writer The UTF-8 JSON writer.
             * @param value The permission flags to serialize.
             * @param options The serializer options.
             */
            function Write(writer: Utf8JsonWriter, value: string, options: JsonSerializerOptions): void;
        }
        /** Evaluates Discord guild role hierarchy and permission bitmask checks for role management and member moderation. */
        namespace DiscordRoleHierarchy {
            /**
             * Determines whether an actor whose highest role is actorHighestRole can manage targetRole.
             * @param actorHighestRole The actor's highest role in the guild.
             * @param targetRole The target role to manage.
             * @param isGuildOwner Whether the actor is the guild owner.
             * @param hasManageRolesOrAdmin Whether the actor holds ManageRoles or Administrator.
             * @returns true if the actor can manage targetRole; otherwise, false.
             */
            function CanManageRole(actorHighestRole: DiscordRole, targetRole: DiscordRole, isGuildOwner?: boolean, hasManageRolesOrAdmin?: boolean): boolean;
            /**
             * Determines whether an actor with actorHighestRolePosition can manage a target role at targetRolePosition.
             * @param actorHighestRolePosition The position of the actor's highest assigned role.
             * @param targetRolePosition The position of the target role being modified, assigned, or removed.
             * @param isGuildOwner Whether the actor is the guild owner, who bypasses role hierarchy checks.
             * @param hasManageRolesOrAdmin Whether the actor holds ManageRoles or Administrator.
             * @returns true if the actor can manage the target role; otherwise, false.
             */
            function CanManageRole(actorHighestRolePosition: number, targetRolePosition: number, isGuildOwner?: boolean, hasManageRolesOrAdmin?: boolean): boolean;
            /**
             * Determines whether an actor can moderate (kick, ban, or time out) a target member based on role hierarchy and guild ownership.
             * @param actorHighestRolePosition The position of the actor's highest role.
             * @param targetHighestRolePosition The position of the target member's highest role.
             * @param actorIsGuildOwner Whether the actor is the guild owner.
             * @param targetIsGuildOwner Whether the target member is the guild owner.
             * @returns true if the actor outranks the target and the target is not the guild owner; otherwise, false.
             */
            function CanModerateMember(actorHighestRolePosition: number, targetHighestRolePosition: number, actorIsGuildOwner?: boolean, targetIsGuildOwner?: boolean): boolean;
            /**
             * Computes the highest role position held by a member given the guild's role list and the member's assigned role IDs.
             * @param guildRoles All roles defined in the guild.
             * @param memberRoleIds The role snowflake IDs assigned to the member.
             * @returns The highest role position, or `0` if no matching roles are found.
             */
            function GetHighestRolePosition(guildRoles: DiscordRole[], memberRoleIds: string[]): number;
            /**
             * Determines whether granted satisfies all flags in required, honoring Administrator.
             * @param granted The permission bitmask granted to the user or bot.
             * @param required The required permission flags.
             * @returns true if authorized; otherwise, false.
             */
            function HasPermission(granted: string, required: string): boolean;
        }
    }
    namespace RateLimiting {
        /** Enforces Discord per-route rate-limit buckets, per-bot global 50 req/s caps, `429 Retry-After` backoffs, and isolated per-workspace REST quotas. */
        namespace DiscordRateLimiter {
            /**
             * Configures or updates an isolated rate-limit policy for a specific workspace key.
             * @param workspaceKey The workspace identifier.
             * @param maxRequestsPerWindow The maximum number of requests allowed per window.
             * @param window The sliding window duration.
             */
            function ConfigureWorkspaceLimit(workspaceKey: string, maxRequestsPerWindow: number, window: string): void;
            /**
             * Computes the retry delay for an HTTP `429` response.
             * @param response The HTTP `429` response message.
             * @param bodyRetryAfterSeconds Optional `retry_after` seconds parsed from the JSON body.
             * @returns The retry delay duration, defaulting to `1` second if no header or body delay is present.
             */
            function GetRetryDelay(response: HttpResponseMessage, bodyRetryAfterSeconds?: number | null): string;
            /**
             * Removes an explicit per-workspace quota override.
             * @param workspaceKey The workspace identifier.
             * @returns true if a workspace entry was removed; otherwise, false.
             */
            function RemoveWorkspaceLimit(workspaceKey: string): boolean;
            /**
             * Updates route bucket and global rate-limit state from Discord HTTP response headers and optional JSON `429` metadata.
             * @param routeKey The normalized Discord route key.
             * @param tokenScopeKey The bot token scope identifier, or null.
             * @param response The received HttpResponseMessage.
             * @param bodyRetryAfterSeconds Optional `retry_after` seconds parsed from a JSON `429` response body.
             * @param bodyIsGlobal Optional `global` flag parsed from a JSON `429` response body.
             */
            function UpdateFromResponse(routeKey: string, tokenScopeKey: string, response: HttpResponseMessage, bodyRetryAfterSeconds?: number | null, bodyIsGlobal?: boolean | null): void;
            /**
             * Waits for isolated workspace, global bot token, and per-route rate-limit availability before dispatching a REST request.
             * @param routeKey The normalized Discord route key (for example, `POST:/channels/123/messages`).
             * @param tokenScopeKey The bot token scope identifier, or null for unauthenticated webhook/interaction token requests.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace throttling.
             * @returns A ValueTask representing the asynchronous wait.
             */
            function WaitAsync(routeKey: string, tokenScopeKey?: string, workspaceKey?: string): Promise<void>;
        }
    }
    namespace Rest {
        /** Provides authenticated HTTP REST operations against the Discord v10 API with per-route, global, and workspace-isolated rate limiting. */
        namespace DiscordRestClient {
            /**
             * Assigns a role to a guild member.
             * @param guildId The guild snowflake ID.
             * @param userId The user snowflake ID.
             * @param roleId The role snowflake ID.
             * @param auditLogReason Optional audit log reason attached via `X-Audit-Log-Reason`.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns A Task representing the asynchronous operation.
             */
            function AddGuildMemberRoleAsync(guildId: string, userId: string, roleId: string, auditLogReason?: string, workspaceKey?: string): Promise<void>;
            /**
             * Bans a member from a guild and optionally deletes recent messages.
             * @param guildId The guild snowflake ID.
             * @param userId The user snowflake ID.
             * @param deleteMessageSeconds Optional number of seconds of recent messages to delete (`0` to `604800`).
             * @param auditLogReason Optional audit log reason attached via `X-Audit-Log-Reason`.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns A Task representing the asynchronous operation.
             */
            function BanGuildMemberAsync(guildId: string, userId: string, deleteMessageSeconds?: number | null, auditLogReason?: string, workspaceKey?: string): Promise<void>;
            /**
             * Deletes multiple messages (2 to 100) in a single channel request.
             * @param channelId The target channel snowflake ID.
             * @param messageIds The snowflake IDs of 2 to 100 messages to delete.
             * @param auditLogReason Optional audit log reason attached via `X-Audit-Log-Reason`.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns A Task representing the asynchronous operation.
             */
            function BulkDeleteMessagesAsync(channelId: string, messageIds: string[], auditLogReason?: string, workspaceKey?: string): Promise<void>;
            /**
             * Adds a reaction emoji to a message as the current bot user.
             * @param channelId The channel snowflake ID.
             * @param messageId The message snowflake ID.
             * @param emoji The URL-safe or raw Unicode / `name:id` emoji identifier.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns A Task representing the asynchronous operation.
             */
            function CreateReactionAsync(channelId: string, messageId: string, emoji: string, workspaceKey?: string): Promise<void>;
            /**
             * Creates an incoming webhook in a guild channel.
             * @param channelId The target channel snowflake ID.
             * @param request The webhook creation payload.
             * @param auditLogReason Optional audit log reason attached via `X-Audit-Log-Reason`.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns The newly created DiscordWebhook including its execution token.
             */
            function CreateWebhookAsync(channelId: string, request: DiscordCreateWebhookRequest, auditLogReason?: string, workspaceKey?: string): Promise<DiscordWebhook>;
            /**
             * Deletes a message from a channel.
             * @param channelId The channel snowflake ID.
             * @param messageId The message snowflake ID.
             * @param auditLogReason Optional audit log reason attached via `X-Audit-Log-Reason`.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns A Task representing the asynchronous operation.
             */
            function DeleteMessageAsync(channelId: string, messageId: string, auditLogReason?: string, workspaceKey?: string): Promise<void>;
            /**
             * Deletes the current bot user's reaction emoji from a message.
             * @param channelId The channel snowflake ID.
             * @param messageId The message snowflake ID.
             * @param emoji The Unicode emoji or `name:id` custom emoji identifier.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns A Task representing the asynchronous operation.
             */
            function DeleteOwnReactionAsync(channelId: string, messageId: string, emoji: string, workspaceKey?: string): Promise<void>;
            /**
             * Deletes another user's reaction emoji from a message.
             * @param channelId The channel snowflake ID.
             * @param messageId The message snowflake ID.
             * @param emoji The Unicode emoji or `name:id` custom emoji identifier.
             * @param userId The reacting user's snowflake ID.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns A Task representing the asynchronous operation.
             */
            function DeleteUserReactionAsync(channelId: string, messageId: string, emoji: string, userId: string, workspaceKey?: string): Promise<void>;
            /**
             * Deletes a webhook permanently using bot authentication.
             * @param webhookId The webhook snowflake ID.
             * @param auditLogReason Optional audit log reason attached via `X-Audit-Log-Reason`.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns A Task representing the asynchronous operation.
             */
            function DeleteWebhookAsync(webhookId: string, auditLogReason?: string, workspaceKey?: string): Promise<void>;
            /**
             * Deletes a message previously sent by a webhook.
             * @param webhookId The webhook snowflake ID.
             * @param webhookToken The webhook execution token.
             * @param messageId The message snowflake ID.
             * @param threadId Optional thread ID if the message is inside a thread.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns A Task representing the asynchronous operation.
             */
            function DeleteWebhookMessageAsync(webhookId: string, webhookToken: string, messageId: string, threadId?: string, workspaceKey?: string): Promise<void>;
            /**
             * Releases the internally created HttpClient, if owned by this instance.
             */
            function Dispose(): void;
            /**
             * Edits a previously sent message in a channel.
             * @param channelId The channel snowflake ID.
             * @param messageId The message snowflake ID.
             * @param request The message edit payload.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns The updated DiscordMessage.
             */
            function EditMessageAsync(channelId: string, messageId: string, request: DiscordEditMessageRequest, workspaceKey?: string): Promise<DiscordMessage>;
            /**
             * Edits a message previously sent by a webhook.
             * @param webhookId The webhook snowflake ID.
             * @param webhookToken The webhook execution token.
             * @param messageId The message snowflake ID.
             * @param request The updated message payload.
             * @param threadId Optional thread ID if the message is inside a thread.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns The updated DiscordMessage.
             */
            function EditWebhookMessageAsync(webhookId: string, webhookToken: string, messageId: string, request: DiscordEditWebhookMessageRequest, threadId?: string, workspaceKey?: string): Promise<DiscordMessage>;
            /**
             * Executes an incoming webhook using its secret token.
             * @param webhookId The webhook snowflake ID.
             * @param webhookToken The webhook execution token.
             * @param request The webhook execution payload.
             * @param wait When true, Discord waits for server confirmation and returns the created DiscordMessage.
             * @param threadId Optional thread ID to target instead of the webhook's parent channel.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns The created DiscordMessage when wait is true, or null on `204 No Content`.
             */
            function ExecuteWebhookAsync(webhookId: string, webhookToken: string, request: DiscordExecuteWebhookRequest, wait?: boolean, threadId?: string, workspaceKey?: string): Promise<DiscordMessage>;
            /**
             * Retrieves a single Auto Moderation rule for a guild.
             * @param guildId The guild snowflake ID.
             * @param ruleId The Auto Moderation rule snowflake ID.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns The DiscordAutoModerationRule.
             */
            function GetAutoModerationRuleAsync(guildId: string, ruleId: string, workspaceKey?: string): Promise<DiscordAutoModerationRule>;
            /**
             * Retrieves a channel or thread object by snowflake ID.
             * @param channelId The channel snowflake ID.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns The DiscordChannel.
             */
            function GetChannelAsync(channelId: string, workspaceKey?: string): Promise<DiscordChannel>;
            /**
             * Lists all webhooks configured for a specific channel.
             * @param channelId The channel snowflake ID.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns The channel's DiscordWebhook list.
             */
            function GetChannelWebhooksAsync(channelId: string, workspaceKey?: string): Promise<DiscordWebhook[]>;
            /**
             * Retrieves the currently authenticated bot or OAuth2 user object.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns The current DiscordUser.
             */
            function GetCurrentUserAsync(workspaceKey?: string): Promise<DiscordUser>;
            /**
             * Lists partial guild objects the current user or bot is a member of.
             * @param before Return guilds before this guild snowflake ID.
             * @param after Return guilds after this guild snowflake ID.
             * @param limit Maximum number of guilds to return (`1` to `200`).
             * @param withCounts Whether to include approximate member and presence counts.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns The list of partial DiscordGuild entries.
             */
            function GetCurrentUserGuildsAsync(before?: string, after?: string, limit?: number | null, withCounts?: boolean | null, workspaceKey?: string): Promise<DiscordGuild[]>;
            /**
             * Retrieves the Gateway WSS URL, recommended shard count, and session start limits for the bot.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns The DiscordGatewayBotInfo response.
             */
            function GetGatewayBotAsync(workspaceKey?: string): Promise<DiscordGatewayBotInfo>;
            /**
             * Retrieves a guild object by snowflake ID.
             * @param guildId The guild snowflake ID.
             * @param withCounts Whether to include approximate member and presence counts.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns The DiscordGuild.
             */
            function GetGuildAsync(guildId: string, withCounts?: boolean, workspaceKey?: string): Promise<DiscordGuild>;
            /**
             * Retrieves filtered audit log entries for a guild.
             * @param guildId The guild snowflake ID.
             * @param userId Optional filter for entries performed by this actor user ID.
             * @param actionType Optional Discord audit log action type integer filter.
             * @param before Optional cursor returning entries before this entry ID.
             * @param after Optional cursor returning entries after this entry ID.
             * @param limit Optional maximum entry count (`1` to `100`).
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns The DiscordAuditLog payload.
             */
            function GetGuildAuditLogAsync(guildId: string, userId?: string, actionType?: number | null, before?: string, after?: string, limit?: number | null, workspaceKey?: string): Promise<DiscordAuditLog>;
            /**
             * Lists all channels belonging to a guild.
             * @param guildId The guild snowflake ID.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns The guild's DiscordChannel list.
             */
            function GetGuildChannelsAsync(guildId: string, workspaceKey?: string): Promise<DiscordChannel[]>;
            /**
             * Retrieves a single member of a guild.
             * @param guildId The guild snowflake ID.
             * @param userId The user snowflake ID.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns The DiscordGuildMember.
             */
            function GetGuildMemberAsync(guildId: string, userId: string, workspaceKey?: string): Promise<DiscordGuildMember>;
            /**
             * Retrieves all roles defined in a guild.
             * @param guildId The guild snowflake ID.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns The list of DiscordRole entries.
             */
            function GetGuildRolesAsync(guildId: string, workspaceKey?: string): Promise<DiscordRole[]>;
            /**
             * Lists all guild-scoped webhooks across a guild.
             * @param guildId The guild snowflake ID.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns The guild's DiscordWebhook list.
             */
            function GetGuildWebhooksAsync(guildId: string, workspaceKey?: string): Promise<DiscordWebhook[]>;
            /**
             * Retrieves a specific message from a channel.
             * @param channelId The channel snowflake ID.
             * @param messageId The message snowflake ID.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns The retrieved DiscordMessage.
             */
            function GetMessageAsync(channelId: string, messageId: string, workspaceKey?: string): Promise<DiscordMessage>;
            /**
             * Kicks (removes) a member from a guild.
             * @param guildId The guild snowflake ID.
             * @param userId The user snowflake ID.
             * @param auditLogReason Optional audit log reason attached via `X-Audit-Log-Reason`.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns A Task representing the asynchronous operation.
             */
            function KickGuildMemberAsync(guildId: string, userId: string, auditLogReason?: string, workspaceKey?: string): Promise<void>;
            /**
             * Lists all Auto Moderation rules configured for a guild.
             * @param guildId The guild snowflake ID.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns The guild's DiscordAutoModerationRule list.
             */
            function ListAutoModerationRulesAsync(guildId: string, workspaceKey?: string): Promise<DiscordAutoModerationRule[]>;
            /**
             * Lists a page of guild members using cursor pagination instead of full-guild Gateway chunking.
             * @param guildId The guild snowflake ID.
             * @param limit Maximum number of members to return (`1` to `1000`).
             * @param after Return members with user IDs after this snowflake ID.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns A list of DiscordGuildMember objects.
             */
            function ListGuildMembersAsync(guildId: string, limit?: number | null, after?: string, workspaceKey?: string): Promise<DiscordGuildMember[]>;
            /**
             * Updates a channel's settings (name, topic, slowmode, thread lock/archive, and related properties).
             * @param channelId The channel snowflake ID.
             * @param request The channel modification payload.
             * @param auditLogReason Optional audit log reason attached via `X-Audit-Log-Reason`.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns The updated DiscordChannel.
             */
            function ModifyChannelAsync(channelId: string, request: DiscordModifyChannelRequest, auditLogReason?: string, workspaceKey?: string): Promise<DiscordChannel>;
            /**
             * Pins a message in a channel.
             * @param channelId The channel snowflake ID.
             * @param messageId The message snowflake ID.
             * @param auditLogReason Optional audit log reason attached via `X-Audit-Log-Reason`.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns A Task representing the asynchronous operation.
             */
            function PinMessageAsync(channelId: string, messageId: string, auditLogReason?: string, workspaceKey?: string): Promise<void>;
            /**
             * Removes a role from a guild member.
             * @param guildId The guild snowflake ID.
             * @param userId The user snowflake ID.
             * @param roleId The role snowflake ID.
             * @param auditLogReason Optional audit log reason attached via `X-Audit-Log-Reason`.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns A Task representing the asynchronous operation.
             */
            function RemoveGuildMemberRoleAsync(guildId: string, userId: string, roleId: string, auditLogReason?: string, workspaceKey?: string): Promise<void>;
            /**
             * Posts a message to a Discord guild text, announcement, or thread channel.
             * @param channelId The target channel snowflake ID.
             * @param request The message creation payload.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns The created DiscordMessage.
             */
            function SendMessageAsync(channelId: string, request: DiscordCreateMessageRequest, workspaceKey?: string): Promise<DiscordMessage>;
            /**
             * Sets per-user slowmode delay on a channel (`0` to `21600` seconds).
             * @param channelId The channel snowflake ID.
             * @param rateLimitPerUserSeconds The slowmode delay in seconds (`0` disables slowmode; maximum `21600`).
             * @param auditLogReason Optional audit log reason attached via `X-Audit-Log-Reason`.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns The updated DiscordChannel.
             */
            function SetChannelSlowmodeAsync(channelId: string, rateLimitPerUserSeconds: number, auditLogReason?: string, workspaceKey?: string): Promise<DiscordChannel>;
            /**
             * Starts a new thread attached to an existing message.
             * @param channelId The parent channel snowflake ID.
             * @param messageId The starter message snowflake ID.
             * @param request The thread creation payload.
             * @param auditLogReason Optional audit log reason attached via `X-Audit-Log-Reason`.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns The created thread DiscordChannel.
             */
            function StartThreadFromMessageAsync(channelId: string, messageId: string, request: DiscordStartThreadRequest, auditLogReason?: string, workspaceKey?: string): Promise<DiscordChannel>;
            /**
             * Starts a new thread without an existing starter message.
             * @param channelId The parent channel snowflake ID.
             * @param request The thread creation payload.
             * @param auditLogReason Optional audit log reason attached via `X-Audit-Log-Reason`.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns The created thread DiscordChannel.
             */
            function StartThreadWithoutMessageAsync(channelId: string, request: DiscordStartThreadRequest, auditLogReason?: string, workspaceKey?: string): Promise<DiscordChannel>;
            /**
             * Times out or clears a timeout for a guild member by setting `communication_disabled_until`.
             * @param guildId The guild snowflake ID.
             * @param userId The user snowflake ID.
             * @param communicationDisabledUntil The UTC timestamp until which communication is disabled, or null to remove an active timeout.
             * @param auditLogReason Optional audit log reason attached via `X-Audit-Log-Reason`.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns The updated DiscordGuildMember.
             */
            function TimeoutGuildMemberAsync(guildId: string, userId: string, communicationDisabledUntil: string | null, auditLogReason?: string, workspaceKey?: string): Promise<DiscordGuildMember>;
            /**
             * Removes a ban for a user from a guild.
             * @param guildId The guild snowflake ID.
             * @param userId The user snowflake ID.
             * @param auditLogReason Optional audit log reason attached via `X-Audit-Log-Reason`.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns A Task representing the asynchronous operation.
             */
            function UnbanGuildMemberAsync(guildId: string, userId: string, auditLogReason?: string, workspaceKey?: string): Promise<void>;
            /**
             * Unpins a message in a channel.
             * @param channelId The channel snowflake ID.
             * @param messageId The message snowflake ID.
             * @param auditLogReason Optional audit log reason attached via `X-Audit-Log-Reason`.
             * @param workspaceKey Optional workspace identifier for isolated per-workspace rate limiting.
             * @returns A Task representing the asynchronous operation.
             */
            function UnpinMessageAsync(channelId: string, messageId: string, auditLogReason?: string, workspaceKey?: string): Promise<void>;
        }
    }
}

declare namespace StreamActionsIntegrationsApi {
    namespace Charity {
        namespace DonorDrive {
            /** Polling client for the DonorDrive Public API supporting curated and custom HTTPS tenants, conditional `If-None-Match` / `304 Not Modified` handling, and a strict 15-second minimum polling interval. */
            namespace DonorDriveClient {
                /**
                 * Polls `GET /api/events/{eventId}/donations`.
                 * @param tenantBaseUri The DonorDrive tenant base URI.
                 * @param eventId The positive numeric event identifier.
                 * @param etag Optional prior `ETag` sent in `If-None-Match`.
                 * @returns A DonorDrivePollResult`1 containing the parsed event donations or a `304` result.
                 */
                function GetEventDonationsAsync(tenantBaseUri: string, eventId: number, etag?: string): Promise<DonorDrivePollResult>;
                /**
                 * Polls `GET /api/participants/{participantId}`.
                 * @param tenantBaseUri The curated or custom HTTPS DonorDrive tenant base URI.
                 * @param participantId The positive numeric participant identifier.
                 * @param etag Optional prior `ETag` sent in `If-None-Match`.
                 * @returns A DonorDrivePollResult`1 containing the parsed participant or a `304` result.
                 */
                function GetParticipantAsync(tenantBaseUri: string, participantId: number, etag?: string): Promise<DonorDrivePollResult>;
                /**
                 * Polls `GET /api/participants/{participantId}/donations`.
                 * @param tenantBaseUri The DonorDrive tenant base URI.
                 * @param participantId The positive numeric participant identifier.
                 * @param etag Optional prior `ETag` sent in `If-None-Match`.
                 * @returns A DonorDrivePollResult`1 containing the parsed donations or a `304` result.
                 */
                function GetParticipantDonationsAsync(tenantBaseUri: string, participantId: number, etag?: string): Promise<DonorDrivePollResult>;
                /**
                 * Polls `GET /api/participants/{participantId}/donors`.
                 * @param tenantBaseUri The DonorDrive tenant base URI.
                 * @param participantId The positive numeric participant identifier.
                 * @param etag Optional prior `ETag` sent in `If-None-Match`.
                 * @returns A DonorDrivePollResult`1 containing the parsed donors or a `304` result.
                 */
                function GetParticipantDonorsAsync(tenantBaseUri: string, participantId: number, etag?: string): Promise<DonorDrivePollResult>;
                /**
                 * Polls `GET /api/participants/{participantId}/incentives`.
                 * @param tenantBaseUri The DonorDrive tenant base URI.
                 * @param participantId The positive numeric participant identifier.
                 * @param etag Optional prior `ETag` sent in `If-None-Match`.
                 * @returns A DonorDrivePollResult`1 containing the parsed incentives or a `304` result.
                 */
                function GetParticipantIncentivesAsync(tenantBaseUri: string, participantId: number, etag?: string): Promise<DonorDrivePollResult>;
                /**
                 * Polls `GET /api/participants/{participantId}/milestones`.
                 * @param tenantBaseUri The DonorDrive tenant base URI.
                 * @param participantId The positive numeric participant identifier.
                 * @param etag Optional prior `ETag` sent in `If-None-Match`.
                 * @returns A DonorDrivePollResult`1 containing the parsed milestones or a `304` result.
                 */
                function GetParticipantMilestonesAsync(tenantBaseUri: string, participantId: number, etag?: string): Promise<DonorDrivePollResult>;
                /**
                 * Polls `GET /api/teams/{teamId}/donations`.
                 * @param tenantBaseUri The DonorDrive tenant base URI.
                 * @param teamId The positive numeric team identifier.
                 * @param etag Optional prior `ETag` sent in `If-None-Match`.
                 * @returns A DonorDrivePollResult`1 containing the parsed team donations or a `304` result.
                 */
                function GetTeamDonationsAsync(tenantBaseUri: string, teamId: number, etag?: string): Promise<DonorDrivePollResult>;
                /**
                 * Attempts to reserve a polling slot for tenantBaseUri and entityKey enforcing MinimumPollInterval.
                 * @param tenantBaseUri The validated DonorDrive tenant base URI.
                 * @param entityKey The relative entity path key.
                 * @param retryAfter When denied, contains the remaining cooldown duration.
                 * @returns true when the poll may proceed; otherwise false.
                 */
                function TryReservePollSlot(tenantBaseUri: string, entityKey: string, retryAfter: string): boolean;
            }
            /** Provides curated DonorDrive tenant presets and strict HTTPS custom tenant host validation. */
            namespace DonorDriveTenantPresets {
                /**
                 * Attempts to resolve a curated preset by identifier (case-insensitive).
                 * @param presetId The preset identifier to look up.
                 * @returns The matching DonorDriveTenantPreset, or null when not found.
                 */
                function FindById(presetId: string): DonorDriveTenantPreset;
                /**
                 * Validates a custom DonorDrive tenant URL string, permitting only absolute HTTPS URIs with valid non-local hosts.
                 * @param rawUrl The raw tenant URL string.
                 * @param normalizedBaseUri When valid, contains the normalized HTTPS base URI ending in `'/'`.
                 * @param errorMessage When invalid, contains a descriptive validation error message.
                 * @returns true when valid; otherwise false.
                 */
                function ValidateTenantHost(rawUrl: string, normalizedBaseUri: string, errorMessage: string): boolean;
                /**
                 * Validates a custom DonorDrive tenant Uri, permitting only HTTPS URIs with valid non-local public hosts.
                 * @param candidate The candidate tenant URI.
                 * @param normalizedBaseUri When valid, contains the normalized HTTPS base URI ending in `'/'`.
                 * @param errorMessage When invalid, contains a descriptive validation error message.
                 * @returns true when valid; otherwise false.
                 */
                function ValidateTenantHost(candidate: string, normalizedBaseUri: string, errorMessage: string): boolean;
            }
        }
        namespace JustGiving {
            /** Client for JustGiving via the Blackbaud SKY API (`https://api.sky.blackbaud.com/jg/consumer/app/`), supporting OAuth2 with PKCE (`S256`) and `svv=jg`, mandatory `Bb-Api-Subscription-Key` header, optional bearer authentication, 3-month maximum date-range validation, and JustGivingQuotaGovernor enforcement. */
            namespace JustGivingClient {
                /**
                 * Builds the JustGiving Blackbaud SKY API OAuth2 authorization URI with `svv=jg`.
                 * @param request The authorization request parameters.
                 * @returns The constructed authorization Uri.
                 */
                function BuildAuthorizeUri(request: JustGivingOAuthAuthorizeRequest): string;
                /**
                 * Generates a PKCE `S256` verifier and challenge pair.
                 * @param codeVerifier Optional explicit verifier; when omitted, 32 cryptographically random bytes are generated.
                 * @returns The generated JustGivingPkceChallenge.
                 */
                function CreatePkceChallenge(codeVerifier?: string): JustGivingPkceChallenge;
                /**
                 * Exchanges an authorization code (with optional PKCE verifier) or refresh token at `POST https://oauth2.sky.blackbaud.com/token`.
                 * @param request The token request parameters.
                 * @returns The parsed JustGivingOAuthTokenResponse.
                 */
                function ExchangeTokenAsync(request: JustGivingOAuthTokenRequest): Promise<JustGivingOAuthTokenResponse>;
                /**
                 * Retrieves fundraising page details and totals from `GET consumer/v1/fundraising/pages/{prefix}/{pageShortName}`.
                 * @param subscriptionKey The mandatory Blackbaud `Bb-Api-Subscription-Key`.
                 * @param pageShortName The JustGiving fundraising page short name.
                 * @param accessToken Optional bearer access token; when provided, sent as `Authorization: Bearer`.
                 * @param prefix The page identifier prefix (`"page"` for claimed pages, `"ID"` for unclaimed pages).
                 * @returns The parsed JustGivingFundraisingPage.
                 */
                function GetFundraisingPageAsync(subscriptionKey: string, pageShortName: string, accessToken?: string, prefix?: string): Promise<JustGivingFundraisingPage>;
                /**
                 * Retrieves a single cursor-paginated page of fundraising donations from `GET consumer/v1/fundraising/pages/{prefix}/{pageShortName}/donations`.
                 * @param subscriptionKey The mandatory Blackbaud `Bb-Api-Subscription-Key`.
                 * @param pageShortName The JustGiving fundraising page short name.
                 * @param pageSize Optional page size sent as `PageSize`.
                 * @param pageCursor Optional cursor token sent as `PageCursor`.
                 * @param accessToken Optional bearer access token; when provided, sent as `Authorization: Bearer`.
                 * @param prefix The page identifier prefix (`"page"` for claimed pages, `"ID"` for unclaimed pages).
                 * @returns The parsed JustGivingDonationsPage.
                 */
                function GetPageDonationsAsync(subscriptionKey: string, pageShortName: string, pageSize?: number | null, pageCursor?: string, accessToken?: string, prefix?: string): Promise<JustGivingDonationsPage>;
                /**
                 * Validates that a donation date range is non-inverted, non-future, and does not exceed 3 calendar months.
                 * @param startUtc The inclusive UTC range start.
                 * @param endUtc The inclusive UTC range end.
                 * @param timeProvider The clock used to reject future dates.
                 */
                function ValidateDateRange(startUtc: string, endUtc: string, timeProvider: TimeProvider): void;
            }
            /** Enforces Blackbaud SKY API JustGiving rate limits (10 calls/sec rolling window), tier daily call caps resetting at `00:00 UTC`, `429 Retry-After` backoff, and clean `403 Forbidden` halting until the next `00:00 UTC` quota reset. */
            namespace JustGivingQuotaGovernor {
                /**
                 * Returns the daily call cap associated with tier.
                 * @param tier The Blackbaud SKY API subscription tier.
                 * @returns The daily request limit.
                 */
                function GetDailyLimit(tier: string): number;
                /**
                 * Returns a point-in-time diagnostic snapshot including the countdown to the next `00:00 UTC` quota reset.
                 * @returns The current JustGivingQuotaSnapshot.
                 */
                function GetSnapshot(): JustGivingQuotaSnapshot;
                /**
                 * Records a `403 Forbidden` quota response and cleanly halts non-essential polling until `00:00 UTC`.
                 * @param detail Optional non-sensitive diagnostic detail.
                 */
                function RecordQuotaForbidden(detail?: string): void;
                /**
                 * Records a `429 Too Many Requests` response and applies its `Retry-After` header backoff.
                 * @param headers Optional HTTP response headers from the `429` response.
                 */
                function RecordRateLimited(headers: HttpResponseHeaders): void;
                /**
                 * Records a `429 Too Many Requests` response using a raw `Retry-After` header value (delta seconds or HTTP-date).
                 * @param retryAfterHeaderValue The raw `Retry-After` header string, if supplied.
                 */
                function RecordRateLimited(retryAfterHeaderValue: string): void;
                /**
                 * Attempts to reserve a single API call against the 10 calls/sec window, daily tier cap, active `429 Retry-After` backoff, and `403` quota halt state.
                 * @param blockReason When denied, contains a descriptive non-sensitive reason.
                 * @param retryAfter When denied, contains the wait duration before the next eligible attempt.
                 * @returns true when the request is permitted; otherwise false.
                 */
                function TryAcquire(blockReason: string, retryAfter: string | null): boolean;
            }
        }
        namespace StreamlabsCharity {
            /** Optional best-effort cookie-free polling client strictly allowlisted to `https://streamlabscharity.com`. Enforces a conservative 30-second minimum polling interval and degrades gracefully to socket-only mode on `404`, `410`, or `5xx` responses without throwing. */
            namespace StreamlabsCharityPollingClient {
                /**
                 * Polls `GET /api/v1/teams/@{teamSlug}/{campaignSlug}` without cookies.
                 * @param teamSlug The validated team slug.
                 * @param campaignSlug The validated campaign slug.
                 * @returns The best-effort poll result.
                 */
                function GetTeamCampaignAsync(teamSlug: string, campaignSlug: string): Promise<StreamlabsCharityPollResult>;
                /**
                 * Polls `GET /api/v1/teams/{teamId}/donations` without cookies.
                 * @param teamId The validated team identifier.
                 * @returns The best-effort poll result.
                 */
                function GetTeamDonationsAsync(teamId: string): Promise<StreamlabsCharityPollResult>;
                /**
                 * Polls `GET /api/v1/teams/{teamId}/leaderboards` without cookies.
                 * @param teamId The validated team identifier.
                 * @returns The best-effort poll result.
                 */
                function GetTeamLeaderboardsAsync(teamId: string): Promise<StreamlabsCharityPollResult>;
                /**
                 * Polls `GET /api/v1/teams/{teamId}/members` without cookies.
                 * @param teamId The validated team identifier.
                 * @returns The best-effort poll result.
                 */
                function GetTeamMembersAsync(teamId: string): Promise<StreamlabsCharityPollResult>;
                /**
                 * Polls `GET /api/v1/widgets/milestones/{widgetToken}` without cookies.
                 * @param widgetToken The validated widget token.
                 * @returns The best-effort poll result.
                 */
                function GetWidgetMilestonesAsync(widgetToken: string): Promise<StreamlabsCharityPollResult>;
                /**
                 * Determines whether an HTTP status code signals graceful fallback to socket-only mode.
                 * @param statusCode The HTTP status code returned by the endpoint.
                 * @returns true for `404`, `410`, or any `5xx` status code.
                 */
                function IsUnavailableStatusCode(statusCode: number): boolean;
                /**
                 * Validates that candidate strictly targets `https://streamlabscharity.com`.
                 * @param candidate The candidate base URI.
                 * @param allowLoopbackForTesting Whether loopback hosts are allowed for offline testing.
                 * @returns The normalized base URI ending with `'/'`.
                 */
                function ValidateBaseUri(candidate: string, allowLoopbackForTesting?: boolean): string;
                /**
                 * Validates a team or campaign slug, rejecting path traversal and disallowed characters.
                 * @param slug The candidate slug.
                 * @param paramName The caller parameter name for exception reporting.
                 * @returns The trimmed valid slug.
                 */
                function ValidateSlug(slug: string, paramName: string): string;
                /**
                 * Validates a team identifier, rejecting path traversal and disallowed characters.
                 * @param teamId The candidate team identifier.
                 * @param paramName The caller parameter name for exception reporting.
                 * @returns The trimmed valid team identifier.
                 */
                function ValidateTeamId(teamId: string, paramName: string): string;
                /**
                 * Validates a milestone widget token, rejecting path traversal and disallowed characters.
                 * @param token The candidate widget token.
                 * @param paramName The caller parameter name for exception reporting.
                 * @returns The trimmed valid token.
                 */
                function ValidateWidgetToken(token: string, paramName: string): string;
            }
        }
        namespace Tiltify {
            /** HTTP client for Tiltify API v5 OAuth2 authorization, token exchange, campaign facts, polls, rewards, milestones, and donations. */
            namespace TiltifyClient {
                /**
                 * Builds a Tiltify v5 OAuth2 authorization code URI.
                 * @param request The authorization request parameters.
                 * @returns The constructed OAuth2 authorization Uri.
                 */
                function BuildAuthorizeUri(request: TiltifyOAuthAuthorizeRequest): string;
                /**
                 * Exchanges an authorization code, client credentials, or refresh token at `POST /oauth/token`.
                 * @param request The OAuth2 token request parameters.
                 * @returns The parsed TiltifyOAuthTokenResponse.
                 */
                function ExchangeTokenAsync(request: TiltifyOAuthTokenRequest): Promise<TiltifyOAuthTokenResponse>;
                /**
                 * Retrieves campaign or event fundraising facts from `GET /api/public/facts/{fact_id}`.
                 * @param accessToken The bearer access token.
                 * @param factId The Tiltify fact identifier.
                 * @returns The parsed TiltifyCampaignFacts.
                 */
                function GetCampaignFactsAsync(accessToken: string, factId: string): Promise<TiltifyCampaignFacts>;
                /**
                 * Retrieves campaign donations from `GET /api/public/campaigns/{campaignId}/donations`.
                 * @param accessToken The bearer access token.
                 * @param campaignId The Tiltify campaign identifier.
                 * @param limit Optional page size limit.
                 * @param after Optional pagination cursor.
                 * @returns The parsed list of TiltifyDonation items.
                 */
                function GetDonationsAsync(accessToken: string, campaignId: string, limit?: number | null, after?: string): Promise<TiltifyDonation[]>;
                /**
                 * Retrieves campaign milestones from `GET /api/public/campaigns/{campaignId}/milestones`.
                 * @param accessToken The bearer access token.
                 * @param campaignId The Tiltify campaign identifier.
                 * @returns The parsed list of TiltifyMilestone items.
                 */
                function GetMilestonesAsync(accessToken: string, campaignId: string): Promise<TiltifyMilestone[]>;
                /**
                 * Retrieves campaign polls from `GET /api/public/campaigns/{campaignId}/polls`.
                 * @param accessToken The bearer access token.
                 * @param campaignId The Tiltify campaign identifier.
                 * @returns The parsed list of TiltifyPoll items.
                 */
                function GetPollsAsync(accessToken: string, campaignId: string): Promise<TiltifyPoll[]>;
                /**
                 * Retrieves campaign rewards from `GET /api/public/campaigns/{campaignId}/rewards`.
                 * @param accessToken The bearer access token.
                 * @param campaignId The Tiltify campaign identifier.
                 * @returns The parsed list of TiltifyReward items.
                 */
                function GetRewardsAsync(accessToken: string, campaignId: string): Promise<TiltifyReward[]>;
            }
            /** Verifies timestamped Base64 HMAC-SHA256 signatures and parses Tiltify API v5 webhook deliveries, enforcing a ±5 minute replay window on ISO-8601 `X-Tiltify-Timestamp` and tolerating Tiltify's upstream misspelled `X-Tiltify-Verision` header. */
            namespace TiltifyWebhookParser {
                /**
                 * Maps a Tiltify API v5 webhook event type to its normalized StreamActions event type.
                 * @param eventType The Tiltify `meta.event_type` value.
                 * @returns `"core.stream.charity_donation"` or `"core.stream.charity_milestone"`.
                 */
                function MapNormalizedEventType(eventType: string): string;
                /**
                 * Verifies the timestamped Base64 HMAC-SHA256 signature, validates the ISO-8601 replay window, and parses a Tiltify API v5 webhook JSON payload.
                 * @param rawBody The raw UTF-8 webhook request body bytes.
                 * @param secret The configured Tiltify webhook signing secret.
                 * @param signatureHeader The value of `X-Tiltify-Signature`.
                 * @param timestampHeader The ISO-8601 value of `X-Tiltify-Timestamp`.
                 * @param timeProvider The clock used to enforce the replay window.
                 * @param versionHeader Optional version value from `X-Tiltify-Version` or `X-Tiltify-Verision`.
                 * @param usedMisspelledVersionHeader Whether versionHeader came from `X-Tiltify-Verision`.
                 * @param maxSkew Optional replay window override; defaults to DefaultReplayWindow (±5 minutes).
                 * @returns A TiltifyWebhookParseResult describing acceptance or rejection.
                 */
                function ParseAndVerify(rawBody: ReadOnlySpan, secret: string, signatureHeader: string, timestampHeader: string, timeProvider: TimeProvider, versionHeader?: string, usedMisspelledVersionHeader?: boolean, maxSkew?: string | null): TiltifyWebhookParseResult;
                /**
                 * Resolves the Tiltify webhook version header, gracefully accepting both VersionHeader and the upstream misspelled MisspelledVersionHeader without failing if absent.
                 * @param headers The HTTP request headers dictionary.
                 * @param usedMisspelledHeader Set to true when the value came from MisspelledVersionHeader.
                 * @returns The resolved version string, or null if neither header is present.
                 */
                function ResolveVersionHeader(headers: Record<string, string>, usedMisspelledHeader: boolean): string;
            }
        }
    }
    namespace Common {
        /** Reads request streams using pooled buffers while enforcing a strict maximum payload size. */
        namespace BoundedRequestBodyReader {
            /**
             * Reads stream into memory up to maxBytes without buffering unbounded input.
             * @param stream The readable input stream.
             * @param maxBytes The maximum permitted payload size in bytes. Defaults to DefaultMaxBytes.
             * @returns A BoundedRequestBodyResult indicating either overflow (IsTooLarge) so callers can respond with HTTP 413 Payload Too Large, or the exact buffered bytes and UTF-8 text.
             */
            function ReadAsync(stream: Stream, maxBytes?: number): Promise<BoundedRequestBodyResult>;
        }
        /** Represents the outcome of reading an HTTP request body within a configured maximum byte limit. */
        namespace BoundedRequestBodyResult {
            /**
             * Creates a successful result from the exact buffered request bytes.
             * @param rawBytes The exact request payload bytes.
             * @returns A BoundedRequestBodyResult containing the raw bytes and decoded UTF-8 text.
             */
            function Success(rawBytes: number[]): BoundedRequestBodyResult;
            /**
             * Creates a result representing an oversized payload.
             * @returns A BoundedRequestBodyResult with IsTooLarge set to true.
             */
            function TooLarge(): BoundedRequestBodyResult;
        }
        /** Provides ISO-4217 currency code normalization, minor-unit conversion, and culture-aware amount formatting. */
        namespace CurrencyAmountHelper {
            /**
             * Formats a monetary amount using the supplied culture without mislabeling foreign currencies.
             * @param amount The monetary amount to format.
             * @param currencyCode The ISO-4217 currency code.
             * @param culture The target display culture.
             * @returns The formatted currency string.
             */
            function FormatAmount(amount: number, currencyCode: string, culture: CultureInfo): string;
            /**
             * Converts an integer amount expressed in minor currency units (for example, cents or yen) into a Decimal.
             * @param minorUnits The integer amount in minor currency units.
             * @param currencyCode The ISO-4217 currency code controlling decimal scaling.
             * @returns The scaled decimal amount.
             */
            function FromMinorUnits(minorUnits: number, currencyCode: string): number;
            /**
             * Returns the ISO-4217 minor-unit decimal digit count for currencyCode.
             * @param currencyCode The ISO-4217 currency code.
             * @returns `0` for zero-decimal currencies, `3` for three-decimal currencies, and `2` otherwise.
             */
            function GetMinorUnitDigits(currencyCode: string): number;
            /**
             * Normalizes an ISO-4217 currency code by trimming whitespace and converting to uppercase invariant form.
             * @param currencyCode The raw currency code, or null to fall back to DefaultCurrencyCode.
             * @returns The normalized uppercase currency code, or DefaultCurrencyCode when input is blank.
             */
            function NormalizeCurrencyCode(currencyCode: string): string;
        }
        /** Pure-managed RFC 8032 section 5.1.7 Ed25519 signature verifier using only built-in .NET cryptography and big-integer primitives. */
        namespace Ed25519SignatureVerifier {
            /**
             * Verifies an Ed25519 signature over message according to RFC 8032 section 5.1.7.
             * @param publicKey The 32-byte compressed Ed25519 public key.
             * @param message The message bytes covered by the signature.
             * @param signature The 64-byte Ed25519 signature (`R || S`).
             * @returns true when the signature is valid and canonical; otherwise false.
             */
            function Verify(publicKey: ReadOnlySpan, message: ReadOnlySpan, signature: ReadOnlySpan): boolean;
            /**
             * Verifies a hex-encoded Ed25519 signature over UTF-8 `"{timestamp}.{rawBody}"`.
             * @param publicKeyHex The 64-character hexadecimal Ed25519 public key.
             * @param timestamp The timestamp string prepended before `'.'` and rawBody.
             * @param rawBody The raw request body bytes.
             * @param signatureHex The 128-character hexadecimal Ed25519 signature.
             * @returns true when inputs are well-formed hex and the signature verifies; otherwise false.
             */
            function VerifyTimestampedHex(publicKeyHex: string, timestamp: string, rawBody: ReadOnlySpan, signatureHex: string): boolean;
        }
        /** Minimal pure-ClientWebSocket client implementing Engine.IO v3 (`EIO=3&transport=websocket`) framing, bounded pooled receives, serialized sends, and TimeProvider-driven heartbeat ping/pong handling. */
        namespace EngineIoV3Client {
            /**
             * Builds an Engine.IO v3 WebSocket endpoint URI containing `EIO=3` and `transport=websocket`.
             * @param endpointUri The base WebSocket endpoint URI.
             * @param extraQueryParameters Optional additional query parameters to append.
             * @returns The fully composed WebSocket URI.
             */
            function BuildWebSocketUri(endpointUri: string, extraQueryParameters?: NameValueCollection): string;
            /**
             * Computes an exponential-backoff reconnect delay bounded by maxDelay.
             * @param attempt The zero-based reconnect attempt number.
             * @param baseDelay The initial delay for attempt 0. Defaults to 1 second.
             * @param maxDelay The upper cap for the computed delay. Defaults to 60 seconds.
             * @param jitterRatio An optional non-negative fractional multiplier applied before clamping (for example, `0.2` adds up to 20%).
             * @returns The bounded reconnect delay.
             */
            function ComputeReconnectDelay(attempt: number, baseDelay?: string | null, maxDelay?: string | null, jitterRatio?: number): string;
            /**
             * Connects to an Engine.IO v3 WebSocket endpoint, completes the Open handshake, and starts the receive and heartbeat background loops.
             * @param endpointUri The base WebSocket endpoint URI.
             * @param extraQueryParameters Optional additional query parameters.
             * @returns A task representing connection and handshake completion.
             */
            function ConnectAsync(endpointUri: string, extraQueryParameters?: NameValueCollection): Promise<void>;
            /**
             * Gracefully closes the active Engine.IO v3 connection and stops background loops.
             * @returns A task representing disconnect completion.
             */
            function DisconnectAsync(): Promise<void>;
            /**
             * Disconnects the active session and releases all internal resources.
             * @returns A ValueTask representing asynchronous disposal.
             */
            function DisposeAsync(): Promise<void>;
            /**
             * Formats an Engine.IO v3 packet string with its single-digit type prefix.
             * @param type The packet type.
             * @param payload The optional text payload.
             * @returns The encoded Engine.IO v3 packet frame.
             */
            function FormatPacket(type: string, payload?: string): string;
            /**
             * Sends an Engine.IO v3 Message (`4`) frame.
             * @param messagePayload The transport message payload to append after the `4` prefix.
             * @returns A task representing the asynchronous send operation.
             */
            function SendMessageAsync(messagePayload: string): Promise<void>;
            /**
             * Sends an Engine.IO v3 packet over the active WebSocket using serialized send locking.
             * @param packetType The packet type prefix to transmit.
             * @param payload Optional text payload following the prefix.
             * @returns A task representing the asynchronous send operation.
             */
            function SendRawAsync(packetType: string, payload?: string): Promise<void>;
            /**
             * Attempts to parse an Engine.IO v3 text frame into a structured EngineIoPacket.
             * @param rawFrame The raw text frame received over the WebSocket.
             * @param packet When this method returns true, contains the parsed packet.
             * @returns true when parsing succeeded; otherwise false.
             */
            function TryParsePacket(rawFrame: string, packet: EngineIoPacket): boolean;
        }
        /** Sanitizes external integration and social text before relaying it to chat platforms or Discord channels. */
        namespace SocialTextSanitizer {
            /**
             * Sanitizes text for single-line chat output by replacing control characters and line breaks with spaces, collapsing whitespace, repeatedly stripping leading `'/'` and `'.'` command prefixes, and capping length.
             * @param text The untrusted input text.
             * @param maxLength The maximum output length in UTF-16 code units. Defaults to DefaultChatMaxLength.
             * @returns The sanitized chat text, or Empty when input is blank or reduces to empty.
             */
            function SanitizeForChat(text: string, maxLength?: number): string;
            /**
             * Removes Discord broadcast pings and structured mention tokens (`@everyone`, `@here`, `<@&...>`, `<@!...>`, `<@...>`, and `<#...>`) from text.
             * @param text The untrusted input text.
             * @returns The text with Discord ping and mention tokens removed, or Empty when input is null or empty.
             */
            function SanitizeForDiscord(text: string): string;
        }
        /** Minimal Socket.IO v2 framing and transport client layered on top of EngineIoV3Client. */
        namespace SocketIoV2Client {
            /**
             * Connects the underlying Engine.IO v3 client to the specified WebSocket endpoint.
             * @param endpointUri The base WebSocket endpoint URI.
             * @param extraQueryParameters Optional additional query parameters.
             * @returns A task representing connection completion.
             */
            function ConnectAsync(endpointUri: string, extraQueryParameters?: NameValueCollection): Promise<void>;
            /**
             * Sends a Socket.IO v2 disconnect packet (`41`) if connected and closes the Engine.IO v3 transport.
             * @returns A task representing disconnect completion.
             */
            function DisconnectAsync(): Promise<void>;
            /**
             * Unsubscribes internal handlers and disposes the underlying Engine.IO v3 transport client.
             * @returns A ValueTask representing asynchronous disposal.
             */
            function DisposeAsync(): Promise<void>;
            /**
             * Emits a Socket.IO v2 event frame (`42["event", payload]`) over the active connection.
             * @param eventName The event name.
             * @param payload Optional JSON-serializable payload.
             * @param socketNamespace Optional namespace starting with `'/'`.
             * @returns A task representing send completion.
             */
            function EmitAsync(eventName: string, payload?: unknown, socketNamespace?: string): Promise<void>;
            /**
             * Formats a Socket.IO v2 connect message payload (excluding the outer Engine.IO `4` prefix).
             * @param socketNamespace Optional namespace starting with `'/'`.
             * @returns The Socket.IO v2 connect payload string.
             */
            function FormatConnectMessage(socketNamespace?: string): string;
            /**
             * Formats a Socket.IO v2 disconnect message payload (excluding the outer Engine.IO `4` prefix).
             * @param socketNamespace Optional namespace starting with `'/'`.
             * @returns The Socket.IO v2 disconnect payload string.
             */
            function FormatDisconnectMessage(socketNamespace?: string): string;
            /**
             * Formats a complete Engine.IO v3 + Socket.IO v2 event frame starting with `"42"`.
             * @param eventName The event name.
             * @param payload Optional JSON-serializable event payload.
             * @param socketNamespace Optional namespace starting with `'/'`.
             * @returns The complete WebSocket text frame.
             */
            function FormatEventFrame(eventName: string, payload?: unknown, socketNamespace?: string): string;
            /**
             * Formats a Socket.IO v2 event message payload (excluding the outer Engine.IO `4` prefix).
             * @param eventName The event name.
             * @param payload Optional JSON-serializable event payload.
             * @param socketNamespace Optional namespace starting with `'/'`.
             * @returns The Socket.IO v2 event message string, for example `2["event",{"a":1}]`.
             */
            function FormatEventMessage(eventName: string, payload?: unknown, socketNamespace?: string): string;
            /**
             * Sends a Socket.IO v2 connect packet (`40`) for the root or specified namespace.
             * @param socketNamespace Optional namespace starting with `'/'`.
             * @returns A task representing send completion.
             */
            function SendNamespaceConnectAsync(socketNamespace?: string): Promise<void>;
            /**
             * Attempts to parse a Socket.IO v2 payload extracted from an Engine.IO v3 message packet.
             * @param engineIoMessagePayload The payload following the Engine.IO `'4'` prefix.
             * @param packet When this method returns true, contains the parsed Socket.IO packet.
             * @returns true when parsing succeeded; otherwise false.
             */
            function TryParseMessage(engineIoMessagePayload: string, packet: SocketIoPacket): boolean;
        }
        /** Provides constant-time webhook signature verification, static token comparison, and replay timestamp validation. */
        namespace WebhookSignatureVerifier {
            /**
             * Attempts to parse a webhook timestamp formatted as either Unix seconds or an ISO-8601 string.
             * @param rawTimestamp The raw timestamp text.
             * @param timestamp When this method returns true, contains the parsed UTC timestamp.
             * @returns true if parsing succeeded; otherwise false.
             */
            function TryParseTimestamp(rawTimestamp: string, timestamp: string): boolean;
            /**
             * Validates that timestamp falls within the allowed skew window around timeProvider.
             * @param timestamp The timestamp extracted from the webhook request.
             * @param timeProvider The clock used to evaluate current UTC time.
             * @param maxSkew The maximum allowed absolute clock skew. Defaults to DefaultReplayWindow.
             * @returns true when timestamp is within the allowed window; otherwise false.
             */
            function ValidateReplayTimestamp(timestamp: string, timeProvider: TimeProvider, maxSkew?: string | null): boolean;
            /**
             * Parses a Unix-seconds or ISO-8601 timestamp string and validates it against the replay window.
             * @param rawTimestamp The raw timestamp text from the webhook request.
             * @param timeProvider The clock used to evaluate current UTC time.
             * @param maxSkew The maximum allowed absolute clock skew. Defaults to DefaultReplayWindow.
             * @returns true when the timestamp parses cleanly and falls within the allowed window; otherwise false.
             */
            function ValidateReplayTimestamp(rawTimestamp: string, timeProvider: TimeProvider, maxSkew?: string | null): boolean;
            /**
             * Verifies a lowercase hexadecimal HMAC-MD5 signature over raw UTF-8 body bytes in constant time.
             * @param rawBody The raw UTF-8 webhook request body bytes.
             * @param secret The shared signing secret.
             * @param providedSignature The signature supplied in the webhook header.
             * @param prefix An optional exact prefix required before the hex digest.
             * @returns true when the signature matches; otherwise false.
             */
            function VerifyHmacMd5Hex(rawBody: ReadOnlySpan, secret: string, providedSignature: string, prefix?: string): boolean;
            /**
             * Verifies a Base64-encoded HMAC-SHA256 signature over raw UTF-8 body bytes in constant time.
             * @param rawBody The raw UTF-8 webhook request body bytes.
             * @param secret The shared signing secret.
             * @param providedSignature The Base64 signature supplied in the webhook header.
             * @returns true when the signature matches; otherwise false.
             */
            function VerifyHmacSha256Base64(rawBody: ReadOnlySpan, secret: string, providedSignature: string): boolean;
            /**
             * Verifies a lowercase hexadecimal HMAC-SHA256 signature over raw UTF-8 body bytes in constant time.
             * @param rawBody The raw UTF-8 webhook request body bytes.
             * @param secret The shared signing secret.
             * @param providedSignature The signature supplied in the webhook header.
             * @param prefix An optional exact prefix required before the hex digest, such as `"sha256="`.
             * @returns true when the signature matches; otherwise false.
             */
            function VerifyHmacSha256Hex(rawBody: ReadOnlySpan, secret: string, providedSignature: string, prefix?: string): boolean;
            /**
             * Compares an expected static verification token against a provided token in constant time using UTF-8 encoding.
             * @param expectedToken The configured expected verification token.
             * @param providedToken The verification token received in the webhook payload or header.
             * @returns true when both tokens are non-whitespace and identical; otherwise false.
             */
            function VerifyStaticToken(expectedToken: string, providedToken: string): boolean;
            /**
             * Verifies a Base64-encoded HMAC-SHA256 signature computed over UTF-8 `"{timestamp}.{rawBody}"` in constant time.
             * @param rawBody The raw UTF-8 webhook request body bytes.
             * @param secret The shared signing secret.
             * @param timestamp The timestamp header value included in the signed payload.
             * @param providedSignature The Base64 signature supplied in the webhook header.
             * @returns true when the signature matches; otherwise false.
             */
            function VerifyTimestampedHmacSha256Base64(rawBody: ReadOnlySpan, secret: string, timestamp: string, providedSignature: string): boolean;
        }
    }
    namespace Social {
        namespace Bluesky {
            /** Client for Bluesky / AT Protocol supporting dual authentication (OAuth 2.1 with PAR, PKCE `S256`, and ES256 DPoP nonce retry, plus App Password session fallback), blob uploads, post record publishing, author feeds, read-only notification polling, batched `getPosts`, repost lists, and identity lookup. */
            namespace BlueskyClient {
                /**
                 * Builds the user-facing ATProto OAuth 2.1 authorization redirect URI following a PAR submission.
                 * @param authorizationEndpoint The authorization endpoint URI from server metadata.
                 * @param clientId The OAuth client metadata URL.
                 * @param requestUri The `request_uri` returned by CancellationToken).
                 * @returns The constructed authorization Uri.
                 */
                function BuildAuthorizeUri(authorizationEndpoint: string, clientId: string, requestUri: string): string;
                /**
                 * Builds an ATProto OAuth 2.1 `client-metadata.json` descriptor configured for DPoP-bound public clients.
                 * @param clientId The HTTPS URL where the client metadata document is hosted.
                 * @param clientName The human-readable application name.
                 * @param clientUri The application homepage URI.
                 * @param redirectUris Permitted OAuth redirect URIs.
                 * @param scope Optional scope string (defaults to DefaultOAuthScope).
                 * @param applicationType The OAuth application type (`web` or `native`).
                 * @returns The constructed BlueskyOAuthClientMetadata.
                 */
                function BuildClientMetadata(clientId: string, clientName: string, clientUri: string, redirectUris: string[], scope?: string, applicationType?: string): BlueskyOAuthClientMetadata;
                /**
                 * Converts an ATProto post URI (`at://<did>/app.bsky.feed.post/<rkey>`) into its canonical `https://bsky.app/profile/{handleOrDid}/post/{rkey}` web URL.
                 * @param atUri The ATProto `at://` post identifier.
                 * @param handleOrDid Optional preferred handle (falls back to the DID embedded in atUri).
                 * @returns The canonical Bluesky web Uri, or null when atUri is not a valid post URI.
                 */
                function ConvertAtUriToWebUrl(atUri: string, handleOrDid?: string): string;
                /**
                 * Generates a PKCE `S256` verifier and challenge pair.
                 * @param codeVerifier Optional explicit verifier; when omitted, 32 random bytes are Base64URL-encoded.
                 * @returns The generated BlueskyPkceChallenge.
                 */
                function CreatePkceChallenge(codeVerifier?: string): BlueskyPkceChallenge;
                /**
                 * Publishes an `app.bsky.feed.post` record via `POST /xrpc/com.atproto.repo.createRecord`.
                 * @param accessToken The active bearer or DPoP-bound access token.
                 * @param repoDid The author repository DID.
                 * @param record The post record payload.
                 * @param useDpop Whether to authenticate with `Authorization: DPoP` and a DPoP proof header.
                 * @returns The created record URI and CID.
                 */
                function CreatePostRecordAsync(accessToken: string, repoDid: string, record: BlueskyPostRecord, useDpop?: boolean): Promise<BlueskyCreateRecordResponse>;
                /**
                 * Creates an app-password session via `POST /xrpc/com.atproto.server.createSession`.
                 * @param identifier The account handle, DID, or email.
                 * @param appPassword The account app password.
                 * @returns The parsed BlueskySessionResponse.
                 */
                function CreateSessionAsync(identifier: string, appPassword: string): Promise<BlueskySessionResponse>;
                /**
                 * Fetches OAuth 2.1 authorization server metadata from `GET /.well-known/oauth-authorization-server`.
                 * @param authorizationServerUri The authorization server issuer URI.
                 * @returns The parsed BlueskyAuthorizationServerMetadata.
                 */
                function DiscoverAuthorizationServerAsync(authorizationServerUri: string): Promise<BlueskyAuthorizationServerMetadata>;
                /**
                 * Fetches OAuth protected resource metadata from `GET /.well-known/oauth-protected-resource` on a PDS.
                 * @param pdsUri The PDS base URI.
                 * @returns The parsed BlueskyProtectedResourceMetadata.
                 */
                function DiscoverProtectedResourceAsync(pdsUri: string): Promise<BlueskyProtectedResourceMetadata>;
                /**
                 * Exchanges an authorization code and PKCE verifier at the token endpoint with DPoP proof and nonce retry.
                 * @param tokenEndpoint The authorization server token endpoint URI.
                 * @param clientId The OAuth client metadata URL.
                 * @param redirectUri The registered redirect URI matching the PAR request.
                 * @param code The authorization code returned to the redirect URI.
                 * @param codeVerifier The PKCE verifier paired with the PAR challenge.
                 * @returns The parsed BlueskyOAuthTokenResponse.
                 */
                function ExchangeAuthorizationCodeAsync(tokenEndpoint: string, clientId: string, redirectUri: string, code: string, codeVerifier: string): Promise<BlueskyOAuthTokenResponse>;
                /**
                 * Fetches an author's feed via `GET /xrpc/app.bsky.feed.getAuthorFeed`.
                 * @param accessToken The active bearer or DPoP-bound access token.
                 * @param actor The target actor DID or handle.
                 * @param filter The ATProto feed filter (defaults to `posts_no_replies`).
                 * @param limit Maximum number of entries to return (between `1` and `100`).
                 * @param cursor Optional pagination cursor.
                 * @param useDpop Whether to authenticate with `Authorization: DPoP` and a DPoP proof header.
                 * @returns The parsed BlueskyAuthorFeedResponse.
                 */
                function GetAuthorFeedAsync(accessToken: string, actor: string, filter?: string, limit?: number, cursor?: string, useDpop?: boolean): Promise<BlueskyAuthorFeedResponse>;
                /**
                 * Batch-fetches hydrated post views via `GET /xrpc/app.bsky.feed.getPosts`, chunking requests to at most MaxGetPostsBatchSize (25) unique URIs per call.
                 * @param accessToken The active bearer or DPoP-bound access token.
                 * @param uris The ATProto `at://` post identifiers to fetch.
                 * @param useDpop Whether to authenticate with `Authorization: DPoP` and a DPoP proof header.
                 * @returns The combined list of non-tombstone BlueskyPostView records.
                 */
                function GetPostsAsync(accessToken: string, uris: string[], useDpop?: boolean): Promise<BlueskyPostView[]>;
                /**
                 * Lists actors who reposted a post via `GET /xrpc/app.bsky.feed.getRepostedBy`.
                 * @param accessToken The active bearer or DPoP-bound access token.
                 * @param uri The ATProto `at://` identifier of the post.
                 * @param cid Optional content identifier (CID) pinning a specific version.
                 * @param limit Maximum number of actors to return (between `1` and `100`).
                 * @param cursor Optional pagination cursor.
                 * @param useDpop Whether to authenticate with `Authorization: DPoP` and a DPoP proof header.
                 * @returns The parsed BlueskyGetRepostedByResponse.
                 */
                function GetRepostedByAsync(accessToken: string, uri: string, cid?: string, limit?: number, cursor?: string, useDpop?: boolean): Promise<BlueskyGetRepostedByResponse>;
                /**
                 * Determines whether a BlueskyPostView represents a `#notFoundPost` or `#blockedPost` tombstone.
                 * @param post The post view to inspect.
                 * @returns true when the post is a tombstone or missing its URI; otherwise false.
                 */
                function IsTombstonePost(post: BlueskyPostView): boolean;
                /**
                 * Polls notifications from `GET /xrpc/app.bsky.notification.listNotifications` without ever marking notifications as read.
                 * @param accessToken The active bearer or DPoP-bound access token.
                 * @param reasons Optional reason filters (for example, `mention`, `reply`, `quote`, or `repost`).
                 * @param limit Maximum number of notifications to fetch (between `1` and `100`).
                 * @param cursor Optional pagination cursor.
                 * @param useDpop Whether to authenticate with `Authorization: DPoP` and a DPoP proof header.
                 * @returns The parsed BlueskyNotificationsResponse.
                 */
                function ListNotificationsAsync(accessToken: string, reasons?: string[], limit?: number, cursor?: string, useDpop?: boolean): Promise<BlueskyNotificationsResponse>;
                /**
                 * Submits an RFC 9126 Pushed Authorization Request (PAR) with PKCE (`S256`) and DPoP nonce retry.
                 * @param parEndpoint The PAR endpoint URI advertised in authorization server metadata.
                 * @param clientId The OAuth client metadata URL.
                 * @param redirectUri The registered redirect URI.
                 * @param state The CSRF state parameter.
                 * @param pkce The PKCE `S256` challenge pair.
                 * @param scope Optional scope string (defaults to DefaultOAuthScope).
                 * @param loginHint Optional user handle or DID hint.
                 * @returns The parsed BlueskyParResponse.
                 */
                function PushAuthorizationRequestAsync(parEndpoint: string, clientId: string, redirectUri: string, state: string, pkce: BlueskyPkceChallenge, scope?: string, loginHint?: string): Promise<BlueskyParResponse>;
                /**
                 * Refreshes a DPoP-bound OAuth 2.1 access token with automatic `use_dpop_nonce` retry.
                 * @param tokenEndpoint The authorization server token endpoint URI.
                 * @param clientId The OAuth client metadata URL.
                 * @param refreshToken The refresh token previously issued to the client.
                 * @returns The rotated BlueskyOAuthTokenResponse.
                 */
                function RefreshOAuthTokenAsync(tokenEndpoint: string, clientId: string, refreshToken: string): Promise<BlueskyOAuthTokenResponse>;
                /**
                 * Refreshes an app-password session via `POST /xrpc/com.atproto.server.refreshSession`.
                 * @param refreshJwt The refresh JWT returned by CancellationToken).
                 * @returns The refreshed BlueskySessionResponse.
                 */
                function RefreshSessionAsync(refreshJwt: string): Promise<BlueskySessionResponse>;
                /**
                 * Resolves a Bluesky handle to its DID via `GET /xrpc/com.atproto.identity.resolveHandle`.
                 * @param handle The Bluesky handle (with or without leading `@`).
                 * @returns The resolved DID string, or null when not found.
                 */
                function ResolveHandleAsync(handle: string): Promise<string>;
                /**
                 * Resolves the Personal Data Server (PDS) endpoint URI from a `did:plc` or `did:web` document.
                 * @param did The decentralized identifier (`did:plc:...` or `did:web:...`).
                 * @returns The discovered PDS service endpoint Uri.
                 */
                function ResolvePdsEndpointAsync(did: string): Promise<string>;
                /**
                 * Uploads an image or thumbnail blob via `POST /xrpc/com.atproto.repo.uploadBlob`, enforcing the `1 MiB` (MaxThumbnailBytes) cap.
                 * @param accessToken The active bearer or DPoP-bound access token.
                 * @param data The raw image bytes (must be non-empty and at most MaxThumbnailBytes bytes).
                 * @param mimeType The MIME content type (for example, `image/png` or `image/jpeg`).
                 * @param useDpop Whether to authenticate with `Authorization: DPoP` and a DPoP proof header.
                 * @returns The uploaded BlueskyBlobRef.
                 */
                function UploadBlobAsync(accessToken: string, data: number[], mimeType: string, useDpop?: boolean): Promise<BlueskyBlobRef>;
            }
            /** Generates RFC 9449 DPoP proof JWTs signed with `ES256` (NIST P-256) using built-in .NET cryptography and tracks per-origin `DPoP-Nonce` values required by ATProto OAuth 2.1 servers. */
            namespace BlueskyDpopProofGenerator {
                /**
                 * Computes the RFC 9449 `ath` claim (Base64URL-encoded SHA-256 hash of the ASCII access token).
                 * @param accessToken The access token bound to the DPoP proof.
                 * @returns The Base64URL-encoded SHA-256 digest.
                 */
                function ComputeAccessTokenHash(accessToken: string): string;
                /**
                 * Creates a compact JWS DPoP proof (`typ: dpop+jwt`, `alg: ES256`) for an HTTP request.
                 * @param httpMethod The HTTP verb (for example, `POST` or `GET`).
                 * @param requestUri The absolute target URI (query and fragment are stripped per RFC 9449).
                 * @param nonce Optional explicit server nonce; falls back to the cached nonce for the URI origin when omitted.
                 * @param accessToken Optional access token used to populate the `ath` claim on resource server calls.
                 * @param issuedAt Optional explicit issuance timestamp; defaults to the configured TimeProvider.
                 * @param jti Optional unique token identifier; defaults to a fresh random Base64URL string.
                 * @returns The compact serialized DPoP JWT.
                 */
                function CreateProof(httpMethod: string, requestUri: string, nonce?: string, accessToken?: string, issuedAt?: string | null, jti?: string): string;
                function Dispose(): void;
                /**
                 * Exports the public JWK JSON representation corresponding to the signing key.
                 * @returns A canonical RFC 7638-ordered JSON string describing the public P-256 JWK.
                 */
                function ExportPublicJwkJson(): string;
                /**
                 * Exports the public ECParameters for offline signature verification.
                 * @returns The public curve parameters.
                 */
                function ExportPublicParameters(): ECParameters;
                /**
                 * Computes the RFC 7638 SHA-256 JWK thumbprint for the signing key.
                 * @returns The Base64URL-encoded thumbprint string.
                 */
                function GetJwkThumbprint(): string;
                /**
                 * Retrieves the most recently cached `DPoP-Nonce` for the origin of requestUri.
                 * @param requestUri The target request URI.
                 * @returns The cached nonce string, or null if none is cached.
                 */
                function GetNonce(requestUri: string): string;
                /**
                 * Stores or replaces the cached `DPoP-Nonce` for the origin of requestUri.
                 * @param requestUri The target request URI whose origin issued the nonce.
                 * @param nonce The server-issued `DPoP-Nonce` header value.
                 */
                function UpdateNonce(requestUri: string, nonce: string): void;
            }
            /** Provides ATProto rich-text helpers enforcing the dual 300-grapheme and 3,000-UTF-8-byte post limits and building `app.bsky.richtext.facet` entries with exact UTF-8 byte offsets. */
            namespace BlueskyRichTextHelper {
                /**
                 * Detects links, `@mentions`, and `#hashtags` in text and builds ATProto rich-text facets using exact UTF-8 byte offsets.
                 * @param text The post text to scan.
                 * @param resolveHandleAsync Optional asynchronous delegate resolving a handle (without leading `@`) to a DID.
                 * @param maxMentionLookups Maximum number of unique handles resolved per call.
                 * @returns Facets sorted in ascending ByteStart order.
                 */
                function BuildFacetsAsync(text: string, resolveHandleAsync?: Func, maxMentionLookups?: number): Promise<BlueskyRichTextFacet[]>;
                /**
                 * Counts extended grapheme clusters in text using StringInfo.
                 * @param text The text to measure.
                 * @returns The grapheme count, or `0` when text is empty.
                 */
                function CountGraphemes(text: string): number;
                /**
                 * Counts UTF-8 encoded bytes in text.
                 * @param text The text to measure.
                 * @returns The UTF-8 byte count, or `0` when text is empty.
                 */
                function CountUtf8Bytes(text: string): number;
                /**
                 * Deterministically truncates text on extended grapheme cluster boundaries so that it satisfies both maxGraphemes and maxUtf8Bytes.
                 * @param text The input post text.
                 * @param maxGraphemes Maximum allowed grapheme count (defaults to MaxGraphemes).
                 * @param maxUtf8Bytes Maximum allowed UTF-8 byte count (defaults to MaxUtf8Bytes).
                 * @returns The original text if it fits, or a boundary-safe truncated string.
                 */
                function Truncate(text: string, maxGraphemes?: number, maxUtf8Bytes?: number): string;
            }
            /** ISocialPlatform implementation for Bluesky / AT Protocol supporting posts, mentions/replies/quotes, reposts, read-only notification polling, tombstone handling, batched subject enrichment, rich-text UTF-8 facets, and link-card publishing. */
            namespace BlueskySocialPlatform {
                function CreatePostAsync(text: string, linkCard?: SocialLinkCard): Promise<SocialPostResult>;
                function FetchAsync(pollType: string, cursor?: string): Promise<SocialFetchResult>;
                function ResolveAccountIdAsync(handle: string): Promise<string>;
            }
        }
        namespace Mastodon {
            /** Client for Mastodon REST APIs supporting OAuth metadata discovery, dynamic app registration, instance limit inspection, media uploads, idempotent status creation, visibility-safe polling, reblog verification, account lookup, and rate-limit header parsing. */
            namespace MastodonClient {
                /**
                 * Publishes a new status via `POST /api/v1/statuses` with an `Idempotency-Key` header and deterministic truncation to maxCharacters.
                 * @param accessToken The OAuth bearer token with `write:statuses` scope.
                 * @param statusRequest The status creation parameters.
                 * @param maxCharacters The instance maximum character limit (defaults to DefaultMaxCharacters).
                 * @returns The created MastodonStatus wrapped in MastodonApiResponse`1.
                 */
                function CreateStatusAsync(accessToken: string, statusRequest: MastodonCreateStatusRequest, maxCharacters?: number): Promise<MastodonApiResponse>;
                /**
                 * Discovers OAuth 2.0 server metadata from `GET /.well-known/oauth-authorization-server`.
                 * @returns The parsed MastodonOAuthMetadata wrapped in MastodonApiResponse`1.
                 */
                function DiscoverOAuthMetadataAsync(): Promise<MastodonApiResponse>;
                /**
                 * Fetches an account's recent original statuses via `GET /api/v1/accounts/{id}/statuses` with `exclude_replies=true` and `exclude_reblogs=true`.
                 * @param accessToken The OAuth bearer token with `read:statuses` scope.
                 * @param accountId The Mastodon account identifier.
                 * @param minId Optional lower-bound cursor returning statuses newer than this ID in ascending proximity.
                 * @param sinceId Optional lower-bound cursor returning the newest statuses after this ID.
                 * @param limit Maximum number of statuses to fetch (must be between `1` and MaxStatusesPerPage).
                 * @returns The fetched list of MastodonStatus items wrapped in MastodonApiResponse`1.
                 */
                function GetAccountStatusesAsync(accessToken: string, accountId: string, minId?: string, sinceId?: string, limit?: number): Promise<MastodonApiResponse>;
                /**
                 * Retrieves instance capabilities and status limits from `GET /api/v2/instance`.
                 * @returns The parsed MastodonInstanceInfo wrapped in MastodonApiResponse`1.
                 */
                function GetInstanceInfoAsync(): Promise<MastodonApiResponse>;
                /**
                 * Fetches notifications from `GET /api/v1/notifications` filtered by the specified types.
                 * @param accessToken The OAuth bearer token with `read:notifications` scope.
                 * @param types Optional notification types sent as repeated `types[]` query parameters.
                 * @param minId Optional lower-bound notification cursor.
                 * @param sinceId Optional lower-bound notification cursor returning newest items.
                 * @param limit Maximum number of notifications to fetch (between `1` and MaxStatusesPerPage).
                 * @returns The fetched list of MastodonNotification items wrapped in MastodonApiResponse`1.
                 */
                function GetNotificationsAsync(accessToken: string, types?: string[], minId?: string, sinceId?: string, limit?: number): Promise<MastodonApiResponse>;
                /**
                 * Lists accounts that reblogged a status via `GET /api/v1/statuses/{id}/reblogged_by`.
                 * @param accessToken The OAuth bearer token with `read:statuses` scope.
                 * @param statusId The status identifier to inspect.
                 * @param limit Maximum number of accounts to return (between `1` and `80`).
                 * @returns The list of accounts that reblogged the status wrapped in MastodonApiResponse`1.
                 */
                function GetStatusRebloggedByAsync(accessToken: string, statusId: string, limit?: number): Promise<MastodonApiResponse>;
                /**
                 * Determines whether a Mastodon visibility string represents a publicly readable post (`public` or `unlisted`). Rejects `private`, `direct`, blank, and unrecognized values so non-public posts and DMs never leak.
                 * @param visibility The visibility string returned by Mastodon.
                 * @returns true when visibility is `public` or `unlisted`; otherwise false.
                 */
                function IsPublicOrUnlisted(visibility: string): boolean;
                /**
                 * Resolves a Mastodon handle via `GET /api/v1/accounts/lookup?acct=...`.
                 * @param accessToken The OAuth bearer token with `read:accounts` scope.
                 * @param acct The WebFinger handle or username to look up.
                 * @returns The resolved MastodonAccount, or null when not found.
                 */
                function LookupAccountAsync(accessToken: string, acct: string): Promise<MastodonApiResponse>;
                /**
                 * Parses Mastodon rate-limit headers from an HTTP response.
                 * @param headers The HTTP response headers to inspect.
                 * @returns A MastodonRateLimitInfo snapshot containing any parsed values.
                 */
                function ParseRateLimitHeaders(headers: HttpResponseHeaders): MastodonRateLimitInfo;
                /**
                 * Dynamically registers an OAuth application via `POST /api/v1/apps`.
                 * @param registrationRequest The app registration details.
                 * @returns The registered MastodonAppRegistration wrapped in MastodonApiResponse`1.
                 */
                function RegisterAppAsync(registrationRequest: MastodonAppRegistrationRequest): Promise<MastodonApiResponse>;
                /**
                 * Strips HTML markup from a Mastodon status body and decodes HTML entities into normalized plain text.
                 * @param html The HTML status content returned by Mastodon.
                 * @returns The plain-text content, or Empty when html is blank.
                 */
                function StripHtml(html: string): string;
                /**
                 * Deterministically truncates status text to at most maxCharacters extended grapheme clusters without splitting surrogate pairs or combining sequences.
                 * @param text The input status text.
                 * @param maxCharacters The maximum allowed character count.
                 * @returns The original text if it fits, or a deterministically truncated string.
                 */
                function TruncateStatusText(text: string, maxCharacters?: number): string;
                /**
                 * Uploads a media file with optional alt-text description via `POST /api/v2/media`, handling both synchronous `200 OK` and asynchronous `202 Accepted` responses.
                 * @param accessToken The OAuth bearer token with `write:media` scope.
                 * @param content The raw media bytes.
                 * @param fileName The file name reported in the multipart form upload.
                 * @param contentType The MIME content type of the media file.
                 * @param description Optional alt-text description for accessibility.
                 * @returns The parsed MastodonMediaUploadResult.
                 */
                function UploadMediaAsync(accessToken: string, content: number[], fileName: string, contentType: string, description?: string): Promise<MastodonMediaUploadResult>;
                /**
                 * Validates that instanceUri is an absolute HTTPS URI targeting a non-local public host.
                 * @param instanceUri The candidate instance URI.
                 * @param allowLoopbackForTesting When true, allows loopback hosts for offline tests.
                 * @returns The normalized instance base URI ending with `'/'`.
                 */
                function ValidateInstanceUri(instanceUri: string, allowLoopbackForTesting?: boolean): string;
            }
            /** ISocialPlatform implementation for Mastodon supporting posts, mentions, quotes (with graceful degradation), reposts, visibility-safe filtering, edit-retrigger suppression, and idempotent status publishing. */
            namespace MastodonSocialPlatform {
                function CreatePostAsync(text: string, linkCard?: SocialLinkCard): Promise<SocialPostResult>;
                function FetchAsync(pollType: string, cursor?: string): Promise<SocialFetchResult>;
                function ResolveAccountIdAsync(handle: string): Promise<string>;
            }
        }
        namespace Threads {
            /** Client for the Meta Threads Graph API supporting OAuth 2.0 authorization, 60-day long-lived token exchange/refresh, 90-day private-profile re-authorization health tracking, 2-step container publishing with media readiness polling, 500-character/UTF-8-byte text enforcement, rolling 24-hour publish and API call quotas, mutually exclusive cursors, and polling for user threads, replies, conversations, and mentions. */
            namespace ThreadsClient {
                /**
                 * Builds the Meta Threads OAuth 2.0 authorization URI.
                 * @param clientId The Threads app identifier.
                 * @param redirectUri The registered OAuth callback URI.
                 * @param state Optional CSRF state parameter.
                 * @param includeMentionsScope When true, appends OptionalMentionsScope.
                 * @returns The constructed authorization Uri.
                 */
                function BuildAuthorizeUri(clientId: string, redirectUri: string, state?: string, includeMentionsScope?: boolean): string;
                /**
                 * Computes the rolling 24-hour general API call limit as `max(48,000, 4,800 * user_impressions)`.
                 * @param userImpressions The account's impression count.
                 * @returns The effective 24-hour API call ceiling.
                 */
                function ComputeApiCallLimit(userImpressions: number): number;
                /**
                 * Step 1 of publishing: creates a media container via `POST /v1.0/{user-id}/threads`, enforcing the 500-character / 500-UTF-8-byte text cap and checking rolling 24-hour quotas.
                 * @param accessToken The bearer access token with `threads_content_publish` scope.
                 * @param userId The Threads user identifier.
                 * @param containerRequest The container creation parameters.
                 * @returns The created ThreadsContainerResponse.
                 */
                function CreateContainerAsync(accessToken: string, userId: string, containerRequest: ThreadsCreateContainerRequest): Promise<ThreadsContainerResponse>;
                /**
                 * Evaluates 60-day long-lived token refresh needs and 90-day private-profile manual re-authorization status.
                 * @param tokenExpiresAtUtc UTC timestamp when the current long-lived token expires.
                 * @param permissionGrantExpiresAtUtc UTC timestamp when the private-profile permission grant expires.
                 * @param isPrivateProfile Whether the connected account is a private profile.
                 * @param tokenRefreshLeadTime Optional lead time before token expiry (defaults to 7 days).
                 * @param privateReauthLeadTime Optional lead time before 90-day grant expiry (defaults to 7 days).
                 * @returns The evaluated ThreadsTokenHealthSnapshot.
                 */
                function EvaluateTokenHealth(tokenExpiresAtUtc: string | null, permissionGrantExpiresAtUtc: string | null, isPrivateProfile: boolean, tokenRefreshLeadTime?: string | null, privateReauthLeadTime?: string | null): ThreadsTokenHealthSnapshot;
                /**
                 * Exchanges a short-lived authorization token for a 60-day long-lived token via `GET /access_token?grant_type=th_exchange_token`.
                 * @param clientSecret The Threads app secret.
                 * @param shortLivedToken The short-lived user access token to exchange.
                 * @returns The parsed ThreadsTokenResponse.
                 */
                function ExchangeLongLivedTokenAsync(clientSecret: string, shortLivedToken: string): Promise<ThreadsTokenResponse>;
                /**
                 * Checks container processing readiness via `GET /v1.0/{container-id}?fields=id,status,error_message`.
                 * @param accessToken The bearer access token.
                 * @param containerId The container identifier returned by CancellationToken).
                 * @returns The parsed ThreadsContainerStatusResponse.
                 */
                function GetContainerStatusAsync(accessToken: string, containerId: string): Promise<ThreadsContainerStatusResponse>;
                /**
                 * Fetches the full conversation tree for a media item via `GET /v1.0/{media-id}/conversation`.
                 * @param accessToken The bearer access token with `threads_read_replies` scope.
                 * @param mediaId The root Threads media identifier.
                 * @param before Optional cursor preceding the current page (mutually exclusive with after).
                 * @param after Optional cursor following the current page (mutually exclusive with before).
                 * @param reverse Optional sort direction toggle.
                 * @returns The parsed ThreadsMediaListResponse.
                 */
                function GetMediaConversationAsync(accessToken: string, mediaId: string, before?: string, after?: string, reverse?: boolean | null): Promise<ThreadsMediaListResponse>;
                /**
                 * Fetches top-level replies to a media item via `GET /v1.0/{media-id}/replies`.
                 * @param accessToken The bearer access token with `threads_read_replies` scope.
                 * @param mediaId The parent Threads media identifier.
                 * @param before Optional cursor preceding the current page (mutually exclusive with after).
                 * @param after Optional cursor following the current page (mutually exclusive with before).
                 * @param reverse Optional sort direction toggle.
                 * @returns The parsed ThreadsMediaListResponse.
                 */
                function GetMediaRepliesAsync(accessToken: string, mediaId: string, before?: string, after?: string, reverse?: boolean | null): Promise<ThreadsMediaListResponse>;
                /**
                 * Returns a rolling 24-hour snapshot of post publishing and general API call quotas.
                 * @returns The current ThreadsQuotaSnapshot.
                 */
                function GetQuotaSnapshot(): ThreadsQuotaSnapshot;
                /**
                 * Fetches mentions of the user via `GET /v1.0/{user-id}/mentions`.
                 * @param accessToken The bearer access token.
                 * @param userId The Threads user identifier (or `me`).
                 * @param before Optional cursor preceding the current page (mutually exclusive with after).
                 * @param after Optional cursor following the current page (mutually exclusive with before).
                 * @param limit Optional maximum item count (between `1` and `100`).
                 * @returns The parsed ThreadsMediaListResponse.
                 */
                function GetUserMentionsAsync(accessToken: string, userId: string, before?: string, after?: string, limit?: number | null): Promise<ThreadsMediaListResponse>;
                /**
                 * Fetches basic profile information via `GET /v1.0/{user-id}`.
                 * @param accessToken The bearer access token with `threads_basic` scope.
                 * @param userId The Threads user identifier (defaults to `me`).
                 * @returns The parsed ThreadsUserProfile.
                 */
                function GetUserProfileAsync(accessToken: string, userId?: string): Promise<ThreadsUserProfile>;
                /**
                 * Fetches a user's Threads posts via `GET /v1.0/{user-id}/threads` with mutually exclusive `before`/`after` cursors.
                 * @param accessToken The bearer access token with `threads_basic` scope.
                 * @param userId The Threads user identifier (or `me`).
                 * @param before Optional cursor preceding the current page (mutually exclusive with after).
                 * @param after Optional cursor following the current page (mutually exclusive with before).
                 * @param limit Optional maximum item count (between `1` and `100`).
                 * @returns The parsed ThreadsMediaListResponse.
                 */
                function GetUserThreadsAsync(accessToken: string, userId: string, before?: string, after?: string, limit?: number | null): Promise<ThreadsMediaListResponse>;
                /**
                 * Step 2 of publishing: publishes a ready container via `POST /v1.0/{user-id}/threads_publish` and records the published post against the rolling 24-hour 250-post quota.
                 * @param accessToken The bearer access token with `threads_content_publish` scope.
                 * @param userId The Threads user identifier.
                 * @param creationId The container identifier returned by CancellationToken).
                 * @returns The parsed ThreadsPublishResponse.
                 */
                function PublishContainerAsync(accessToken: string, userId: string, creationId: string): Promise<ThreadsPublishResponse>;
                /**
                 * Executes the full Threads publishing flow: creates a container, polls container readiness for non-text media, and publishes the finished container.
                 * @param accessToken The bearer access token with `threads_content_publish` scope.
                 * @param userId The Threads user identifier.
                 * @param containerRequest The container parameters.
                 * @param maxStatusPolls Maximum number of readiness polls performed for media containers.
                 * @param pollDelay Optional delay between readiness polls.
                 * @returns The parsed ThreadsPublishResponse.
                 */
                function PublishTextOrMediaAsync(accessToken: string, userId: string, containerRequest: ThreadsCreateContainerRequest, maxStatusPolls?: number, pollDelay?: string | null): Promise<ThreadsPublishResponse>;
                /**
                 * Proactively refreshes a 60-day long-lived token via `GET /refresh_access_token?grant_type=th_refresh_token`.
                 * @param longLivedToken The active long-lived token to refresh.
                 * @returns The refreshed ThreadsTokenResponse.
                 */
                function RefreshLongLivedTokenAsync(longLivedToken: string): Promise<ThreadsTokenResponse>;
                /**
                 * Deterministically truncates Threads text on grapheme cluster boundaries so it satisfies both maxCharacters and maxUtf8Bytes.
                 * @param text The input post text.
                 * @param maxCharacters Maximum permitted characters/graphemes (defaults to MaxTextCharacters).
                 * @param maxUtf8Bytes Maximum permitted UTF-8 bytes (defaults to MaxTextUtf8Bytes).
                 * @returns The original text if within limits, or a boundary-safe truncated string.
                 */
                function TruncateText(text: string, maxCharacters?: number, maxUtf8Bytes?: number): string;
                /**
                 * Updates the impression count used to compute the dynamic 24-hour API call ceiling.
                 * @param userImpressions The updated impression count (clamped to non-negative values).
                 */
                function UpdateUserImpressions(userImpressions: number): void;
            }
            /** ISocialPlatform implementation for Meta Threads supporting posts (skipping `REPOST_FACADE`), mentions, 2-step text/link publishing, token health evaluation (60-day refresh and 90-day private-profile re-auth), and explicitly reporting SupportsRepostRewards as false. */
            namespace ThreadsSocialPlatform {
                function CreatePostAsync(text: string, linkCard?: SocialLinkCard): Promise<SocialPostResult>;
                function FetchAsync(pollType: string, cursor?: string): Promise<SocialFetchResult>;
                /**
                 * Returns the current rolling 24-hour publishing and general API call quota snapshot.
                 * @returns The active ThreadsQuotaSnapshot.
                 */
                function GetQuotaSnapshot(): ThreadsQuotaSnapshot;
                /**
                 * Evaluates the configured token's 60-day refresh status and 90-day private-profile manual re-authorization status.
                 * @returns A ThreadsTokenHealthSnapshot describing current token health.
                 */
                function GetTokenHealthSnapshot(): ThreadsTokenHealthSnapshot;
                function ResolveAccountIdAsync(handle: string): Promise<string>;
            }
        }
        /** Defines the shared contract implemented by social media platform adapters supporting polling, publishing, and account lookup. */
        namespace ISocialPlatform {
            /**
             * Publishes a new text post, optionally accompanied by a SocialLinkCard preview.
             * @param text The post text content to publish.
             * @param linkCard Optional link preview metadata.
             * @returns A SocialPostResult containing the published post identifier and URI, or failure details.
             */
            function CreatePostAsync(text: string, linkCard?: SocialLinkCard): Promise<SocialPostResult>;
            /**
             * Fetches a page of normalized social items for the requested pollType.
             * @param pollType The activity feed category to fetch.
             * @param cursor Optional opaque cursor returned by a previous call.
             * @returns A SocialFetchResult describing the fetched page or failure details.
             */
            function FetchAsync(pollType: string, cursor?: string): Promise<SocialFetchResult>;
            /**
             * Resolves a platform-specific handle into its stable account identifier.
             * @param handle The user handle to look up.
             * @returns The resolved stable account identifier, or null when not found.
             */
            function ResolveAccountIdAsync(handle: string): Promise<string>;
        }
    }
    namespace Tips {
        namespace BuyMeACoffee {
            /** HTTP client for Buy Me a Coffee REST v1 endpoints supporting Bearer authentication and Laravel-style pagination. */
            namespace BuyMeACoffeeClient {
                /**
                 * Retrieves a paginated list of extra purchases or catalog items from `GET /extras`.
                 * @param accessToken The Buy Me a Coffee personal access token.
                 * @param page Optional 1-based page number.
                 * @returns The parsed BuyMeACoffeePagedResponse`1 of extras.
                 */
                function GetExtrasAsync(accessToken: string, page?: number | null): Promise<BuyMeACoffeePagedResponse>;
                /**
                 * Retrieves a paginated list of recurring memberships from `GET /subscriptions`.
                 * @param accessToken The Buy Me a Coffee personal access token.
                 * @param status Optional subscription status filter (for example, `active`, `inactive`, or `all`).
                 * @param page Optional 1-based page number.
                 * @returns The parsed BuyMeACoffeePagedResponse`1 of subscriptions.
                 */
                function GetSubscriptionsAsync(accessToken: string, status?: string, page?: number | null): Promise<BuyMeACoffeePagedResponse>;
                /**
                 * Retrieves a paginated list of one-time supporters from `GET /supporters`.
                 * @param accessToken The Buy Me a Coffee personal access token.
                 * @param page Optional 1-based page number.
                 * @returns The parsed BuyMeACoffeePagedResponse`1 of supporters.
                 */
                function GetSupportersAsync(accessToken: string, page?: number | null): Promise<BuyMeACoffeePagedResponse>;
            }
            /** Verifies lowercase hex HMAC-SHA256 signatures and normalizes Buy Me a Coffee webhook payloads. */
            namespace BuyMeACoffeeWebhookParser {
                /**
                 * Maps a Buy Me a Coffee webhook event name to its normalized category.
                 * @param eventType The raw event type string.
                 * @returns `"tip"`, `"membership"`, `"merch"`, or null when unsupported.
                 */
                function MapNormalizedEventType(eventType: string): string;
                /**
                 * Verifies `x-signature-sha256` and parses either `data` or legacy `response` webhook envelopes.
                 * @param rawBody The raw UTF-8 webhook request body bytes.
                 * @param secret The configured webhook signing secret.
                 * @param signatureHeader The `x-signature-sha256` header value.
                 * @returns A BuyMeACoffeeWebhookParseResult describing acceptance or rejection.
                 */
                function ParseAndVerify(rawBody: ReadOnlySpan, secret: string, signatureHeader: string): BuyMeACoffeeWebhookParseResult;
            }
        }
        namespace Fourthwall {
            /** HTTP client for Fourthwall Open API v1.0 supporting Platform App OAuth2 token exchanges and webhook registration. */
            namespace FourthwallClient {
                /**
                 * Exchanges Platform App OAuth2 credentials, authorization code, or refresh token at `POST /open-api/v1.0/platform/token`.
                 * @param request The OAuth2 token request payload.
                 * @returns The parsed FourthwallOAuthTokenResponse.
                 */
                function ExchangePlatformTokenAsync(request: FourthwallOAuthTokenRequest): Promise<FourthwallOAuthTokenResponse>;
                /**
                 * Registers a webhook endpoint via `POST /open-api/v1.0/webhooks` using Open API Basic authentication.
                 * @param username The Fourthwall Open API Basic Auth username.
                 * @param password The Fourthwall Open API Basic Auth password.
                 * @param request The webhook registration request.
                 * @returns The created FourthwallWebhookRegistrationResponse.
                 */
                function RegisterWebhookWithBasicAuthAsync(username: string, password: string, request: FourthwallWebhookRegistrationRequest): Promise<FourthwallWebhookRegistrationResponse>;
                /**
                 * Registers a webhook endpoint via `POST /open-api/v1.0/webhooks` using a Platform App Bearer access token.
                 * @param accessToken The Platform App Bearer access token.
                 * @param request The webhook registration request.
                 * @returns The created FourthwallWebhookRegistrationResponse.
                 */
                function RegisterWebhookWithBearerTokenAsync(accessToken: string, request: FourthwallWebhookRegistrationRequest): Promise<FourthwallWebhookRegistrationResponse>;
            }
            /** Verifies Base64 HMAC-SHA256 signatures and parses Fourthwall Open API and Platform App webhook deliveries. */
            namespace FourthwallWebhookParser {
                /**
                 * Maps a Fourthwall uppercase webhook type to its normalized platform event type.
                 * @param eventType The uppercase Fourthwall event type.
                 * @returns `"tip"`, `"membership"`, or `"core.stream.merch_order"`.
                 */
                function MapNormalizedEventType(eventType: string): string;
                /**
                 * Verifies the Base64 HMAC-SHA256 signature and parses a Fourthwall webhook JSON document.
                 * @param rawBody The raw UTF-8 webhook request body bytes.
                 * @param secret The configured webhook signing secret copied from the Fourthwall dashboard.
                 * @param signatureHeader The value of `X-Fourthwall-Hmac-SHA256` or `X-Fourthwall-Hmac-Apps-SHA256`.
                 * @returns A FourthwallWebhookParseResult describing acceptance or rejection.
                 */
                function ParseAndVerify(rawBody: ReadOnlySpan, secret: string, signatureHeader: string): FourthwallWebhookParseResult;
                /**
                 * Resolves the signature header value from either HmacSignatureHeader or AppsHmacSignatureHeader.
                 * @param headers The HTTP request headers dictionary.
                 * @returns The first non-empty signature header value, or null if neither header is present.
                 */
                function ResolveSignatureHeader(headers: Record<string, string>): string;
            }
        }
        namespace Kofi {
            /** Parses and verifies inbound Ko-fi `application/x-www-form-urlencoded` webhook payloads. */
            namespace KofiWebhookParser {
                /**
                 * Builds a composite deduplication key from MessageId and KofiTransactionId.
                 * @param payload The parsed Ko-fi webhook payload.
                 * @returns The composite deduplication key, or null when neither identifier is present.
                 */
                function BuildCompositeDedupKey(payload: KofiWebhookPayload): string;
                /**
                 * Parses a form-encoded Ko-fi webhook body, validates the JSON payload, and verifies `verification_token` in constant time.
                 * @param formBody The raw `application/x-www-form-urlencoded` request body.
                 * @param expectedVerificationToken The configured workspace verification token.
                 * @returns A KofiWebhookParseResult describing acceptance or rejection.
                 */
                function ParseAndVerify(formBody: string, expectedVerificationToken: string): KofiWebhookParseResult;
                /**
                 * Extracts the URL-decoded `data` JSON string from an `application/x-www-form-urlencoded` body.
                 * @param formBody The raw form-encoded request body text.
                 * @param dataJson When this method returns true, contains the decoded JSON payload string.
                 * @returns true if a non-empty `data` field was found and decoded; otherwise false.
                 */
                function TryExtractDataJson(formBody: string, dataJson: string): boolean;
            }
            /** Represents the decoded JSON payload delivered inside the `data` form field of a Ko-fi webhook request. */
            namespace KofiWebhookPayload {
                /**
                 * Builds a composite deduplication key combining MessageId and KofiTransactionId.
                 * @returns The composite key string, or null when both identifiers are absent.
                 */
                function BuildCompositeDedupKey(): string;
            }
        }
        namespace Patreon {
            /** HTTP client for Patreon OAuth2 authorization/token exchanges, campaign webhook registration, and member reconciliation. */
            namespace PatreonClient {
                /**
                 * Builds a Patreon OAuth2 authorization URL using Default when no scopes are specified.
                 * @param request The OAuth2 authorization request parameters.
                 * @returns The composed authorization Uri.
                 */
                function BuildAuthorizationUrl(request: PatreonOAuthAuthorizeRequest): string;
                /**
                 * Exchanges a Patreon OAuth2 authorization code for access and refresh tokens.
                 * @param request The token request parameters.
                 * @returns The parsed PatreonOAuthTokenResponse.
                 */
                function ExchangeAuthorizationCodeAsync(request: PatreonOAuthTokenRequest): Promise<PatreonOAuthTokenResponse>;
                /**
                 * Fetches a page of campaign members via `GET /api/oauth2/v2/campaigns/{campaignId}/members`, resolving `included` user and entitled tier relationships.
                 * @param accessToken The Patreon bearer access token.
                 * @param campaignId The Patreon campaign identifier.
                 * @param pageCursor Optional cursor from a prior NextCursor.
                 * @param pageSize Optional maximum number of members to request per page.
                 * @returns A PatreonMembersPage containing resolved members and pagination metadata.
                 */
                function GetCampaignMembersAsync(accessToken: string, campaignId: string, pageCursor?: string, pageSize?: number | null): Promise<PatreonMembersPage>;
                /**
                 * Retrieves campaigns accessible to the authenticated creator via `GET /api/oauth2/v2/campaigns`.
                 * @param accessToken The Patreon bearer access token.
                 * @returns The parsed list of PatreonCampaign records.
                 */
                function GetCampaignsAsync(accessToken: string): Promise<PatreonCampaign[]>;
                /**
                 * Exchanges a Patreon OAuth2 refresh token for a fresh token pair.
                 * @param request The refresh request parameters.
                 * @returns The parsed PatreonOAuthTokenResponse.
                 */
                function RefreshAccessTokenAsync(request: PatreonOAuthTokenRequest): Promise<PatreonOAuthTokenResponse>;
                /**
                 * Registers a campaign webhook via `POST /api/oauth2/v2/webhooks`.
                 * @param accessToken The Patreon bearer access token.
                 * @param request The webhook registration payload.
                 * @returns The created PatreonWebhookRecord.
                 */
                function RegisterWebhookAsync(accessToken: string, request: PatreonWebhookRegistrationRequest): Promise<PatreonWebhookRecord>;
            }
            /** Verifies HMAC-MD5 signatures and parses Patreon JSON:API webhook deliveries. */
            namespace PatreonWebhookParser {
                /**
                 * Verifies the `X-Patreon-Signature` HMAC-MD5 header and resolves JSON:API relationships against `included`.
                 * @param rawBody The exact raw UTF-8 request body bytes.
                 * @param secret The configured webhook signing secret.
                 * @param signatureHeader The `X-Patreon-Signature` header value.
                 * @param eventHeader The `X-Patreon-Event` header value.
                 * @returns A PatreonWebhookParseResult describing acceptance or rejection.
                 */
                function ParseAndVerify(rawBody: ReadOnlySpan, secret: string, signatureHeader: string, eventHeader: string): PatreonWebhookParseResult;
            }
        }
        namespace StreamElements {
            /** Pure ClientWebSocket client for the StreamElements Astro WebSocket protocol (`wss://astro.streamelements.com/`). */
            namespace StreamElementsAstroClient {
                /**
                 * Builds the Astro WebSocket URI, appending `reconnect_token` when resuming a prior session.
                 * @param endpointUri The base Astro endpoint URI.
                 * @param reconnectToken Optional reconnect token obtained from a previous `welcome` frame.
                 * @returns The composed WebSocket URI.
                 */
                function BuildWebSocketUri(endpointUri: string, reconnectToken?: string): string;
                /**
                 * Computes the backoff delay for HTTP `429` or transient failures, honoring `Retry-After` when present.
                 * @param response Optional HTTP response carrying status code and `Retry-After` headers.
                 * @param attempt The zero-based retry attempt index.
                 * @param timeProvider Optional clock used for HTTP-date `Retry-After` headers. Defaults to System.
                 * @param baseDelay Optional initial exponential backoff delay. Defaults to 1 second.
                 * @param maxDelay Optional maximum delay cap. Defaults to 60 seconds.
                 * @returns The bounded backoff delay to wait before retrying.
                 */
                function ComputeRetryDelay(response: HttpResponseMessage, attempt: number, timeProvider?: TimeProvider, baseDelay?: string | null, maxDelay?: string | null): string;
                /**
                 * Connects to the StreamElements Astro WebSocket endpoint and starts the bounded receive loop.
                 * @param reconnectToken Optional reconnect token to resume a prior session.
                 * @returns A task representing connection completion.
                 */
                function ConnectAsync(reconnectToken?: string): Promise<void>;
                /**
                 * Gracefully closes the active WebSocket connection and waits for the receive loop to terminate.
                 * @returns A task representing disconnect completion.
                 */
                function DisconnectAsync(): Promise<void>;
                /**
                 * Disconnects the active session and releases all internal resources.
                 * @returns A ValueTask representing asynchronous disposal.
                 */
                function DisposeAsync(): Promise<void>;
                /**
                 * Computes the next retry delay using this client's configured TimeProvider.
                 * @param response Optional HTTP response carrying status code and `Retry-After` headers.
                 * @param attempt The zero-based retry attempt index.
                 * @returns The bounded backoff delay.
                 */
                function GetRetryDelay(response: HttpResponseMessage, attempt: number): string;
                /**
                 * Sends an Astro `subscribe` frame authorizing delivery for the specified topic.
                 * @param token The authentication token (JWT, API key, or OAuth2 access token).
                 * @param tokenType The authentication token type.
                 * @param topic The Astro topic to subscribe to. Defaults to ChannelActivitiesTopic.
                 * @param room Optional room or channel identifier required for certain topics.
                 * @param nonce Optional client correlation nonce; auto-generated when omitted.
                 * @returns The correlation nonce transmitted in the `subscribe` frame.
                 */
                function SubscribeAsync(token: string, tokenType?: string, topic?: string, room?: string, nonce?: string): Promise<string>;
            }
        }
        namespace Streamlabs {
            /** HTTP client for Streamlabs OAuth2 authorization/token exchanges, socket token lookup, and donation history reconciliation. */
            namespace StreamlabsClient {
                /**
                 * Builds a Streamlabs OAuth2 authorization URL using DonationsRead and SocketToken by default.
                 * @param request The OAuth2 authorization request parameters.
                 * @returns The composed authorization Uri.
                 */
                function BuildAuthorizationUrl(request: StreamlabsOAuthAuthorizeRequest): string;
                /**
                 * Exchanges an OAuth2 authorization code for Streamlabs access and refresh tokens.
                 * @param request The token request payload containing client credentials, redirect URI, and authorization code.
                 * @returns The parsed StreamlabsOAuthTokenResponse.
                 */
                function ExchangeAuthorizationCodeAsync(request: StreamlabsOAuthTokenRequest): Promise<StreamlabsOAuthTokenResponse>;
                /**
                 * Fetches recent Streamlabs donations from `GET donations` for backfill or reconciliation.
                 * @param accessToken The Streamlabs bearer access token.
                 * @param limit Optional maximum number of donations to retrieve.
                 * @param beforeId Optional pagination cursor returning donations created before the specified ID.
                 * @param afterId Optional pagination cursor returning donations created after the specified ID.
                 * @param currency Optional ISO-4217 currency filter code.
                 * @param verified Optional filter restricting results to verified donations.
                 * @returns The parsed list of StreamlabsDonation records.
                 */
                function GetDonationsAsync(accessToken: string, limit?: number | null, beforeId?: number | null, afterId?: number | null, currency?: string, verified?: boolean | null): Promise<StreamlabsDonation[]>;
                /**
                 * Retrieves the Socket.IO connection token from `GET socket/token` relative to the configured API base URI.
                 * @param accessToken The Streamlabs bearer access token.
                 * @returns The parsed StreamlabsSocketTokenResponse.
                 */
                function GetSocketTokenAsync(accessToken: string): Promise<StreamlabsSocketTokenResponse>;
                /**
                 * Exchanges a Streamlabs OAuth2 refresh token for a new access token pair.
                 * @param request The token request payload containing client credentials, redirect URI, and refresh token.
                 * @returns The parsed StreamlabsOAuthTokenResponse.
                 */
                function RefreshAccessTokenAsync(request: StreamlabsOAuthTokenRequest): Promise<StreamlabsOAuthTokenResponse>;
            }
            /** Realtime Streamlabs Socket.IO v2 (Engine.IO v3) client that strictly discriminates standard donations, Streamlabs Charity donations, and relayed third-party platform events. */
            namespace StreamlabsSocketClient {
                /**
                 * Connects to the Streamlabs Socket.IO v2 endpoint using Engine.IO v3 and the supplied socket token.
                 * @param socketToken The Streamlabs socket authentication token.
                 * @returns A task representing connection completion.
                 */
                function ConnectAsync(socketToken: string): Promise<void>;
                /**
                 * Gracefully disconnects the underlying Socket.IO v2 transport.
                 * @returns A task representing disconnect completion.
                 */
                function DisconnectAsync(): Promise<void>;
                /**
                 * Unsubscribes internal event handlers and disposes the underlying Socket.IO v2 client.
                 * @returns A ValueTask representing asynchronous disposal.
                 */
                function DisposeAsync(): Promise<void>;
            }
        }
        namespace Throne {
            /** Verifies timestamped Ed25519 signatures and parses Throne wishlist webhook deliveries. */
            namespace ThroneWebhookParser {
                /**
                 * Maps a Throne event name to its normalized platform event type.
                 * @param eventType The raw Throne event name.
                 * @returns `"core.stream.wishlist_contribution"` for contributions, or `"core.stream.wishlist_gift"` for gifts.
                 */
                function MapNormalizedEventType(eventType: string): string;
                /**
                 * Enforces the replay timestamp window, verifies the timestamped Ed25519 signature, and parses a Throne webhook payload.
                 * @param rawBody The raw UTF-8 webhook request body bytes.
                 * @param signatureHex The `X-Signature-Ed25519` header value (128-character hex).
                 * @param timestampHeader The `X-Signature-Timestamp` header value.
                 * @param timeProvider The clock used to enforce the replay tolerance window.
                 * @param publicKeyOverride Optional raw hex, SPKI Base64, or SPKI PEM public key override.
                 * @param maxSkew Optional replay skew window; defaults to DefaultReplayWindow (±5 minutes).
                 * @returns A ThroneWebhookParseResult describing acceptance or rejection.
                 */
                function ParseAndVerify(rawBody: ReadOnlySpan, signatureHex: string, timestampHeader: string, timeProvider: TimeProvider, publicKeyOverride?: string, maxSkew?: string | null): ThroneWebhookParseResult;
                /**
                 * Parses a raw 64-character hex Ed25519 public key, SPKI Base64 string, or SPKI PEM block into a 64-character lowercase hex key.
                 * @param publicKeyInput The raw hex, SPKI Base64, or SPKI PEM public key text.
                 * @param rawPublicKeyHex When this method returns true, contains the lowercase 64-character raw key hex.
                 * @returns true when parsing succeeded; otherwise false.
                 */
                function TryParsePublicKeyHex(publicKeyInput: string, rawPublicKeyHex: string): boolean;
            }
        }
        namespace TipeeeStream {
            /** HTTP client for TipeeeStream's two-step Socket.IO endpoint discovery (`/v2.0/site/socket`) and REST event history fallback (`/v1.0/events.json`). */
            namespace TipeeeStreamClient {
                /**
                 * Discovers the dynamic Socket.IO host and port via `GET /v2.0/site/socket`.
                 * @returns The validated TipeeeStreamSocketEndpoint containing host and port.
                 */
                function DiscoverSocketEndpointAsync(): Promise<TipeeeStreamSocketEndpoint>;
                /**
                 * Retrieves event history from `GET /v1.0/events.json` for REST backfill or fallback polling.
                 * @param apiKey The TipeeeStream API key.
                 * @param types Optional event type filters (defaults to `["donation"]` when omitted or empty).
                 * @param limit Optional maximum number of events to return.
                 * @param page Optional one-based page index.
                 * @param start Optional inclusive start timestamp filter.
                 * @param end Optional inclusive end timestamp filter.
                 * @returns The parsed TipeeeStreamEventsResponse envelope.
                 */
                function GetEventsAsync(apiKey: string, types?: string[], limit?: number | null, page?: number | null, start?: string | null, end?: string | null): Promise<TipeeeStreamEventsResponse>;
            }
            /** Realtime TipeeeStream Socket.IO v2 (Engine.IO v3) client that performs two-step endpoint discovery and emits `join-room` on every initial connect and reconnect. */
            namespace TipeeeStreamSocketClient {
                /**
                 * Discovers the dynamic socket endpoint, connects with `access_token`, and emits `join-room`.
                 * @param apiKey The TipeeeStream API key used for both `access_token` and `join-room`.
                 * @param username Optional TipeeeStream channel username included in `join-room`.
                 * @returns A task representing connection and room-join completion.
                 */
                function ConnectAsync(apiKey: string, username?: string): Promise<void>;
                /**
                 * Gracefully disconnects the underlying Socket.IO v2 transport.
                 * @returns A task representing disconnect completion.
                 */
                function DisconnectAsync(): Promise<void>;
                /**
                 * Unsubscribes internal event handlers and disposes the underlying Socket.IO v2 client.
                 * @returns A ValueTask representing asynchronous disposal.
                 */
                function DisposeAsync(): Promise<void>;
                /**
                 * Disconnects any active socket, re-runs endpoint discovery, reconnects, and emits `join-room` again.
                 * @returns A task representing reconnection and room-join completion.
                 */
                function ReconnectAsync(): Promise<void>;
            }
            /** Represents the dynamic Socket.IO host and port returned by `GET /v2.0/site/socket`. */
            namespace TipeeeStreamSocketEndpoint {
                /**
                 * Converts this discovered endpoint into a WebSocket Uri.
                 * @param useTls When true, builds a `wss://` URI unless Host already specifies a scheme.
                 * @returns The constructed WebSocket endpoint Uri.
                 */
                function ToWebSocketUri(useTls?: boolean): string;
            }
        }
    }
}

