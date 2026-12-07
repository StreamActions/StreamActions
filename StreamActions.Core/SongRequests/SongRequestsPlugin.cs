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

namespace StreamActions.Core.SongRequests;

/// <summary>
/// Built-in core plugin (<c>core.song_requests</c>) registering <c>!sr</c> (<c>!songrequest</c>),
/// <c>!wrongsong</c>, <c>!voteskip</c>, <c>!currentsong</c>, <c>!songlist</c>,
/// and the <c>ui.songs.view</c> / <c>ui.songs.manage</c> permissions.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="SongRequestsPlugin"/> class.
/// </para>
/// </remarks>
/// <param name="srHandler">Optional explicit <see cref="SrCommandHandler"/>.</param>
/// <param name="wrongSongHandler">Optional explicit <see cref="WrongSongCommandHandler"/>.</param>
/// <param name="voteSkipHandler">Optional explicit <see cref="VoteSkipCommandHandler"/>.</param>
/// <param name="currentSongHandler">Optional explicit <see cref="CurrentSongCommandHandler"/>.</param>
/// <param name="songListHandler">Optional explicit <see cref="SongListCommandHandler"/>.</param>
public sealed class SongRequestsPlugin(
    SrCommandHandler? srHandler = null,
    WrongSongCommandHandler? wrongSongHandler = null,
    VoteSkipCommandHandler? voteSkipHandler = null,
    CurrentSongCommandHandler? currentSongHandler = null,
    SongListCommandHandler? songListHandler = null) : IPlugin
{
    /// <summary>
    /// Permission key allowing viewing the song request queue, backup playlist, and player page.
    /// </summary>
    public const string UiSongsViewPermissionKey = "ui.songs.view";

    /// <summary>
    /// Permission key allowing promoting, skipping, removing, blocking, and configuring song requests.
    /// </summary>
    public const string UiSongsManagePermissionKey = "ui.songs.manage";

    /// <summary>
    /// Optional explicit <see cref="SrCommandHandler"/> instance.
    /// </summary>
    private readonly SrCommandHandler? _srHandler = srHandler;

    /// <summary>
    /// Optional explicit <see cref="WrongSongCommandHandler"/> instance.
    /// </summary>
    private readonly WrongSongCommandHandler? _wrongSongHandler = wrongSongHandler;

    /// <summary>
    /// Optional explicit <see cref="VoteSkipCommandHandler"/> instance.
    /// </summary>
    private readonly VoteSkipCommandHandler? _voteSkipHandler = voteSkipHandler;

    /// <summary>
    /// Optional explicit <see cref="CurrentSongCommandHandler"/> instance.
    /// </summary>
    private readonly CurrentSongCommandHandler? _currentSongHandler = currentSongHandler;

    /// <summary>
    /// Optional explicit <see cref="SongListCommandHandler"/> instance.
    /// </summary>
    private readonly SongListCommandHandler? _songListHandler = songListHandler;

    /// <inheritdoc/>
    public string Id => "core.song_requests";

    /// <inheritdoc/>
    public string Name => "Song Requests";

    /// <inheritdoc/>
    public Version Version { get; } = new(1, 0, 0);

    /// <inheritdoc/>
    public ValueTask InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        if (context.Services.GetService(typeof(IBuiltInCommandRegistry)) is IBuiltInCommandRegistry registry)
        {
            RegisterIfPresent(registry, this._srHandler ?? context.Services.GetService(typeof(SrCommandHandler)) as SrCommandHandler);
            RegisterIfPresent(registry, this._wrongSongHandler ?? context.Services.GetService(typeof(WrongSongCommandHandler)) as WrongSongCommandHandler);
            RegisterIfPresent(registry, this._voteSkipHandler ?? context.Services.GetService(typeof(VoteSkipCommandHandler)) as VoteSkipCommandHandler);
            RegisterIfPresent(registry, this._currentSongHandler ?? context.Services.GetService(typeof(CurrentSongCommandHandler)) as CurrentSongCommandHandler);
            RegisterIfPresent(registry, this._songListHandler ?? context.Services.GetService(typeof(SongListCommandHandler)) as SongListCommandHandler);
        }

        if (context.Services.GetService(typeof(IPermissionRegistry)) is IPermissionRegistry permissionRegistry)
        {
            const PlatformUserDesignations broadcasterAndModerator =
                PlatformUserDesignations.Broadcaster | PlatformUserDesignations.Moderator;

            RegisterPermissionIfAbsent(
                permissionRegistry,
                new PermissionDescriptor(
                    UiSongsViewPermissionKey,
                    PermissionCategories.Ui,
                    "View Song Requests",
                    "Allows viewing the song request queue, backup playlist, and player page in the web panel.",
                    DefaultAllowedDesignations: broadcasterAndModerator));

            RegisterPermissionIfAbsent(
                permissionRegistry,
                new PermissionDescriptor(
                    UiSongsManagePermissionKey,
                    PermissionCategories.Ui,
                    "Manage Song Requests",
                    "Allows promoting, skipping, removing, blocking, and configuring song requests in the web panel.",
                    DefaultAllowedDesignations: broadcasterAndModerator));
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public ValueTask ShutdownAsync(CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;

    /// <summary>
    /// Registers a built-in command handler when non-null and not already present in <paramref name="registry"/>.
    /// </summary>
    /// <param name="registry">The target built-in command registry.</param>
    /// <param name="handler">The handler to register, if available.</param>
    private static void RegisterIfPresent(IBuiltInCommandRegistry registry, IBuiltInCommandHandler? handler)
    {
        if (handler is not null && registry.ResolveByCommandId(handler.CommandId) is null)
        {
            registry.Register(handler);
        }
    }

    /// <summary>
    /// Registers a permission descriptor when not already registered in <paramref name="permissionRegistry"/>.
    /// </summary>
    /// <param name="permissionRegistry">The target permission registry.</param>
    /// <param name="descriptor">The descriptor to register.</param>
    private static void RegisterPermissionIfAbsent(IPermissionRegistry permissionRegistry, PermissionDescriptor descriptor)
    {
        if (permissionRegistry.GetByKey(descriptor.Key) is null)
        {
            permissionRegistry.Register(descriptor);
        }
    }
}
