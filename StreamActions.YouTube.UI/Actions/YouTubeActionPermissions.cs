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

using StreamActions.Abstractions.Permissions;
using StreamActions.Abstractions.Platforms;

namespace StreamActions.YouTube.UI.Actions;

/// <summary>
/// Defines granular permission keys and descriptors for YouTube Action Blocks and privileged slash-command redirects.
/// </summary>
public static class YouTubeActionPermissions
{
    #region Private Constants

    /// <summary>
    /// Default designations allowed for standard broadcaster and moderator channel operations.
    /// </summary>
    private const PlatformUserDesignations _broadcasterAndModerator =
        PlatformUserDesignations.Broadcaster | PlatformUserDesignations.Moderator;

    #endregion Private Constants

    #region Public Constants

    /// <summary>
    /// Permission key for sending YouTube live chat messages.
    /// </summary>
    public const string ChatSend = "action.youtube.chat.send";

    /// <summary>
    /// Permission key for deleting YouTube live chat messages.
    /// </summary>
    public const string ChatDelete = "action.youtube.chat.delete";

    /// <summary>
    /// Permission key for timing out users in YouTube live chat.
    /// </summary>
    public const string ModerationTimeout = "action.youtube.moderation.timeout";

    /// <summary>
    /// Permission key for permanently banning users in YouTube live chat.
    /// </summary>
    public const string ModerationBan = "action.youtube.moderation.ban";

    /// <summary>
    /// Permission key for removing live chat bans in YouTube live chat.
    /// </summary>
    public const string ModerationUnban = "action.youtube.moderation.unban";

    /// <summary>
    /// Permission key for updating YouTube live broadcast metadata.
    /// </summary>
    public const string BroadcastUpdate = "action.youtube.broadcast.update";

    /// <summary>
    /// Permission key for inserting ad cuepoints into a YouTube live broadcast.
    /// </summary>
    public const string BroadcastCuepoint = "action.youtube.broadcast.cuepoint";

    /// <summary>
    /// Permission key for querying latest YouTube videos and Shorts.
    /// </summary>
    public const string VideosGetLatest = "action.youtube.videos.get_latest";

    /// <summary>
    /// Permission key for creating VOD chapter timestamp markers.
    /// </summary>
    public const string ChaptersCreate = "action.youtube.chapters.create";

    /// <summary>
    /// Permission key for updating YouTube video descriptions with VOD chapters.
    /// </summary>
    public const string ChaptersUpdateDescription = "action.youtube.chapters.update_description";

    #endregion Public Constants

    #region Public Properties

    /// <summary>
    /// Gets all YouTube Action Block <see cref="PermissionDescriptor"/> definitions.
    /// </summary>
    public static IReadOnlyList<PermissionDescriptor> Descriptors { get; } =
    [
        CreateDescriptor(ChatSend, "YouTube: Send Live Chat Message", "Allows sending messages to a YouTube Live chat.", _broadcasterAndModerator),
        CreateDescriptor(ChatDelete, "YouTube: Delete Live Chat Message", "Allows deleting messages in a YouTube Live chat.", _broadcasterAndModerator),
        CreateDescriptor(ModerationTimeout, "YouTube: Timeout Chat User", "Allows temporarily timing out users in a YouTube Live chat.", _broadcasterAndModerator),
        CreateDescriptor(ModerationBan, "YouTube: Ban Chat User", "Allows permanently banning users in a YouTube Live chat.", _broadcasterAndModerator),
        CreateDescriptor(ModerationUnban, "YouTube: Unban Chat User", "Allows removing bans in a YouTube Live chat.", _broadcasterAndModerator),
        CreateDescriptor(BroadcastUpdate, "YouTube: Update Broadcast Metadata", "Allows updating YouTube Live broadcast titles and descriptions.", _broadcasterAndModerator),
        CreateDescriptor(BroadcastCuepoint, "YouTube: Insert Broadcast Cuepoint", "Allows inserting ad cuepoints into a YouTube Live broadcast.", PlatformUserDesignations.Broadcaster),
        CreateDescriptor(VideosGetLatest, "YouTube: Get Latest Videos & Shorts", "Allows querying a channel's latest videos and Shorts in Action Blocks.", _broadcasterAndModerator),
        CreateDescriptor(ChaptersCreate, "YouTube: Create Chapter Marker", "Allows creating timestamped VOD chapter markers.", _broadcasterAndModerator),
        CreateDescriptor(ChaptersUpdateDescription, "YouTube: Update Video Description Chapters", "Allows updating YouTube video descriptions with generated VOD chapters.", PlatformUserDesignations.Broadcaster),
    ];

    #endregion Public Properties

    #region Public Methods

    /// <summary>
    /// Registers all YouTube Action Block permission descriptors in <paramref name="registry"/>.
    /// </summary>
    /// <param name="registry">The target <see cref="IPermissionRegistry"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="registry"/> is <see langword="null"/>.</exception>
    public static void RegisterPermissions(IPermissionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        foreach (PermissionDescriptor descriptor in Descriptors)
        {
            registry.Register(descriptor);
        }
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Creates an action-category <see cref="PermissionDescriptor"/> with the given metadata and default designation grants.
    /// </summary>
    /// <param name="key">The permission key.</param>
    /// <param name="displayName">The human-readable display name.</param>
    /// <param name="description">The permission description.</param>
    /// <param name="defaultAllowedDesignations">The default allowed platform designations.</param>
    /// <returns>The constructed <see cref="PermissionDescriptor"/>.</returns>
    private static PermissionDescriptor CreateDescriptor(
        string key,
        string displayName,
        string description,
        PlatformUserDesignations defaultAllowedDesignations) =>
        new(
            Key: key,
            Category: PermissionCategories.Actions,
            DisplayName: displayName,
            Description: description,
            IsGloballyGated: false,
            IsDangerousGlobalFeature: false,
            DefaultAllowedDesignations: defaultAllowedDesignations,
            DefaultState: PermissionState.Inherit);

    #endregion Private Methods
}
