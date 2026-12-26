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

using StreamActions.YouTube.Api.Common;

namespace StreamActions.YouTube.UI.Abstractions;

/// <summary>
/// Represents a disposable lease over a workspace-scoped <see cref="YouTube.Api.Common.YouTubeSession"/>, channel identity, and OAuth client identifier.
/// </summary>
public sealed class YouTubeWorkspaceSessionLease : IDisposable, IAsyncDisposable
{
    #region Private Fields

    /// <summary>
    /// Indicates whether disposing this lease also disposes <see cref="YouTubeSession"/>.
    /// </summary>
    private readonly bool _ownsSession;

    /// <summary>
    /// Tracks whether this lease has already been disposed.
    /// </summary>
    private bool _disposed;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="YouTubeWorkspaceSessionLease"/> class.
    /// </summary>
    /// <param name="youTubeSession">The configured <see cref="YouTube.Api.Common.YouTubeSession"/> instance.</param>
    /// <param name="channelId">The YouTube channel identifier associated with the workspace, if known.</param>
    /// <param name="channelHandle">The YouTube channel handle or login name associated with the workspace, if known.</param>
    /// <param name="clientId">The effective Google OAuth client identifier associated with quota accounting, if known.</param>
    /// <param name="ownsSession"><see langword="true"/> to dispose <paramref name="youTubeSession"/> when the lease is disposed; otherwise, <see langword="false"/>.</param>
    public YouTubeWorkspaceSessionLease(
        YouTubeSession youTubeSession,
        string channelId,
        string channelHandle,
        string? clientId = null,
        bool ownsSession = true)
    {
        ArgumentNullException.ThrowIfNull(youTubeSession);

        this.YouTubeSession = youTubeSession;
        this.ChannelId = channelId?.Trim() ?? string.Empty;
        this.ChannelHandle = channelHandle?.Trim() ?? string.Empty;
        this.ClientId = string.IsNullOrWhiteSpace(clientId) ? youTubeSession.CustomClientId : clientId.Trim();
        this._ownsSession = ownsSession;
    }

    #endregion Public Constructors

    #region Public Properties

    /// <summary>
    /// Gets the configured <see cref="YouTube.Api.Common.YouTubeSession"/> for YouTube Data API v3 and gRPC requests.
    /// </summary>
    public YouTubeSession YouTubeSession { get; }

    /// <summary>
    /// Gets the YouTube channel identifier associated with the workspace.
    /// </summary>
    public string ChannelId { get; }

    /// <summary>
    /// Gets the YouTube channel handle or display login associated with the workspace.
    /// </summary>
    public string ChannelHandle { get; }

    /// <summary>
    /// Gets the effective Google OAuth client identifier used for per-client quota budget isolation.
    /// </summary>
    public string? ClientId { get; }

    #endregion Public Properties

    #region Public Methods

    /// <inheritdoc />
    public void Dispose()
    {
        if (this._disposed)
        {
            return;
        }

        this._disposed = true;
        if (this._ownsSession)
        {
            this.YouTubeSession.Dispose();
        }
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        this.Dispose();
        return ValueTask.CompletedTask;
    }

    #endregion Public Methods
}

/// <summary>
/// Resolves an authenticated <see cref="YouTubeWorkspaceSessionLease"/> for a workspace.
/// </summary>
public interface IYouTubeWorkspaceSessionProvider
{
    /// <summary>
    /// Acquires a disposable <see cref="YouTubeWorkspaceSessionLease"/> for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="YouTubeWorkspaceSessionLease"/> when credentials are available; otherwise, <see langword="null"/>.</returns>
    ValueTask<YouTubeWorkspaceSessionLease?> GetSessionAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);
}
