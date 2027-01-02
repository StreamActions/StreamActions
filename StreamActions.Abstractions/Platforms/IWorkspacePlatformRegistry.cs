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

namespace StreamActions.Abstractions.Platforms;

/// <summary>
/// Represents a platform attachment configured on a workspace, projected cleanly for plugin consumption.
/// </summary>
/// <param name="WorkspaceId">The parent workspace identifier.</param>
/// <param name="PlatformId">The normalized lowercase platform identifier.</param>
/// <param name="Role">The role of this platform within the workspace.</param>
/// <param name="PlatformChannelId">The platform-specific channel, guild, or destination identifier.</param>
/// <param name="ExtraSettings">Optional platform-specific key-value settings.</param>
public sealed record WorkspacePlatformAttachment(
    Guid WorkspaceId,
    string PlatformId,
    PlatformRole Role,
    string PlatformChannelId,
    IReadOnlyDictionary<string, string>? ExtraSettings = null);

/// <summary>
/// Provides plugin-safe discovery and registration of workspace platform attachments without exposing internal persistence stores.
/// </summary>
public interface IWorkspacePlatformRegistry
{
    /// <summary>
    /// Retrieves all workspace platform attachments registered for <paramref name="platformId"/>.
    /// </summary>
    /// <param name="platformId">The normalized platform identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of matching <see cref="WorkspacePlatformAttachment"/> records.</returns>
    ValueTask<IReadOnlyList<WorkspacePlatformAttachment>> GetAttachmentsForPlatformAsync(
        string platformId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Finds the workspace attachment matching a specific <paramref name="platformId"/> and <paramref name="platformChannelId"/>.
    /// </summary>
    /// <param name="platformId">The normalized platform identifier.</param>
    /// <param name="platformChannelId">The platform-specific channel or guild identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="WorkspacePlatformAttachment"/>, or <see langword="null"/> if none is found.</returns>
    ValueTask<WorkspacePlatformAttachment?> FindWorkspaceByChannelAsync(
        string platformId,
        string platformChannelId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates or updates a platform attachment for the specified workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The normalized platform identifier.</param>
    /// <param name="role">The role of the platform within the workspace.</param>
    /// <param name="platformChannelId">The platform-specific channel or guild identifier.</param>
    /// <param name="extraSettings">Optional platform-specific key-value settings to merge into the attachment.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    ValueTask UpsertPlatformAttachmentAsync(
        Guid workspaceId,
        string platformId,
        PlatformRole role,
        string platformChannelId,
        IReadOnlyDictionary<string, string>? extraSettings = null,
        CancellationToken cancellationToken = default);
}
