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
using StreamActions.Abstractions.Commands;
using StreamActions.Abstractions.Permissions;
using StreamActions.Abstractions.Platforms;
using StreamActions.YouTube.UI.Abstractions;
using StreamActions.YouTube.UI.Actions;

namespace StreamActions.YouTube.UI.Commands;

/// <summary>
/// Implements the built-in <c>!marker [description]</c> command (<c>youtube.marker</c>),
/// logging elapsed <c>HH:mm:ss</c> VOD chapter markers via <see cref="IYouTubeChapterTracker"/>.
/// </summary>
[Command(
    "marker",
    DefaultPermissionKey = YouTubeActionPermissions.ChaptersCreate,
    AllowCustomOverride = true,
    Description = "Creates a timestamped VOD chapter marker at the current stream elapsed time.")]
public sealed class YouTubeMarkerCommandHandler : IBuiltInCommandHandler
{
    #region Private Constants

    /// <summary>
    /// Top-level command trigger exposed without the <c>!bot</c> prefix.
    /// </summary>
    private static readonly IReadOnlyList<string> _topLevelTriggers = ["marker"];

    /// <summary>
    /// Fallback chapter label when the user invokes <c>!marker</c> without arguments.
    /// </summary>
    private const string _defaultMarkerLabel = "Chapter Marker";

    #endregion Private Constants

    #region Private Fields

    /// <summary>
    /// Optional chapter tracker injected via DI or unit tests.
    /// </summary>
    private readonly IYouTubeChapterTracker? _chapterTracker;

    /// <summary>
    /// Optional DI scope factory used to resolve scoped <see cref="IPermissionService"/> instances safely from a singleton.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Optional direct <see cref="IPermissionService"/> override used to verify <see cref="YouTubeActionPermissions.ChaptersCreate"/> in unit tests.
    /// </summary>
    private readonly IPermissionService? _permissionService;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="YouTubeMarkerCommandHandler"/> class for dependency injection.
    /// </summary>
    /// <param name="chapterTracker">Optional chapter tracker.</param>
    /// <param name="scopeFactory">Optional DI scope factory used to resolve scoped <see cref="IPermissionService"/> instances.</param>
    [ActivatorUtilitiesConstructor]
    public YouTubeMarkerCommandHandler(
        IYouTubeChapterTracker? chapterTracker = null,
        IServiceScopeFactory? scopeFactory = null)
    {
        this._chapterTracker = chapterTracker;
        this._scopeFactory = scopeFactory;
    }

    #endregion Public Constructors

    #region Internal Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="YouTubeMarkerCommandHandler"/> class with an explicit <see cref="IPermissionService"/> for testing.
    /// </summary>
    /// <param name="chapterTracker">Optional chapter tracker.</param>
    /// <param name="permissionService">Optional permission evaluation service.</param>
    internal YouTubeMarkerCommandHandler(
        IYouTubeChapterTracker? chapterTracker,
        IPermissionService? permissionService)
    {
        this._chapterTracker = chapterTracker;
        this._permissionService = permissionService;
    }

    #endregion Internal Constructors

    #region Public Properties

    /// <inheritdoc/>
    public string CommandId => "youtube.marker";

    /// <inheritdoc/>
    public string DefaultSubCommandTrigger => "marker";

    /// <inheritdoc/>
    public IReadOnlyList<string> OptionalTopLevelTriggers => _topLevelTriggers;

    /// <inheritdoc/>
    public bool AllowCustomOverride => true;

    /// <inheritdoc/>
    public string? RequiredPermissionKey => YouTubeActionPermissions.ChaptersCreate;

    #endregion Public Properties

    #region Public Methods

    /// <inheritdoc/>
    public async ValueTask ExecuteAsync(BuiltInCommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        if (!await this.IsAuthorizedAsync(context, cancellationToken).ConfigureAwait(false))
        {
            await context
                .SendReplyAsync("Only the broadcaster or moderators can create chapter markers.", cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        IYouTubeChapterTracker? tracker = this._chapterTracker
            ?? (context.Services?.GetService(typeof(IYouTubeChapterTracker)) as IYouTubeChapterTracker);
        if (tracker is null)
        {
            return;
        }

        string label = string.IsNullOrWhiteSpace(context.RawArguments)
            ? _defaultMarkerLabel
            : context.RawArguments.Trim();

        YouTubeChapterMarker marker = await tracker
            .RecordMarkerAsync(context.Invocation.WorkspaceId, label, "command", explicitOffset: null, cancellationToken)
            .ConfigureAwait(false);

        await context
            .SendReplyAsync($"Chapter marker added at {marker.FormattedTimestamp}: {marker.Label}", cancellationToken)
            .ConfigureAwait(false);
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Enforces broadcaster/moderator gating or <see cref="IPermissionService"/> authorization.
    /// </summary>
    /// <param name="context">The command execution context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if authorized; otherwise, <see langword="false"/>.</returns>
    private async ValueTask<bool> IsAuthorizedAsync(BuiltInCommandContext context, CancellationToken cancellationToken)
    {
        IPermissionService? permissionService = this._permissionService
            ?? (context.Services?.GetService(typeof(IPermissionService)) as IPermissionService);

        AsyncServiceScope? tempScope = null;
        try
        {
            if (permissionService is null && this._scopeFactory is not null)
            {
                tempScope = this._scopeFactory.CreateAsyncScope();
                permissionService = tempScope.Value.ServiceProvider.GetService<IPermissionService>();
            }

            if (permissionService is not null)
            {
                PermissionEvaluationResult evaluation = await permissionService
                    .EvaluateAsync(context.Invocation.WorkspaceId, context.ActorIdentity, YouTubeActionPermissions.ChaptersCreate, cancellationToken)
                    .ConfigureAwait(false);
                return evaluation.IsAllowed;
            }

            return (context.ActorIdentity.Designations & (PlatformUserDesignations.Broadcaster | PlatformUserDesignations.Moderator)) != 0;
        }
        finally
        {
            if (tempScope.HasValue)
            {
                await tempScope.Value.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    #endregion Private Methods
}
