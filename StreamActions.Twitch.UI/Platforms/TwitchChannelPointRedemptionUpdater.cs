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
using StreamActions.Abstractions.Platforms;
using StreamActions.Common.Exceptions;
using StreamActions.Twitch.Api.ChannelPoints;
using StreamActions.Twitch.Api.Common;
using StreamActions.Twitch.Exceptions;
using StreamActions.Twitch.UI.Abstractions;
using System.Diagnostics.CodeAnalysis;
using System.Net;

namespace StreamActions.Twitch.UI.Platforms;

/// <summary>
/// <see cref="IChannelPointRedemptionUpdater"/> implementation updating Twitch custom reward redemption statuses via Helix.
/// </summary>
public sealed partial class TwitchChannelPointRedemptionUpdater : IChannelPointRedemptionUpdater
{
    #region Private Constants

    /// <summary>
    /// Canonical lowercase platform identifier for Twitch.
    /// </summary>
    private const string _twitchPlatformId = "twitch";

    #endregion Private Constants

    #region Private Fields

    /// <summary>
    /// Optional DI scope factory used to resolve scoped <see cref="ITwitchWorkspaceSessionProvider"/> instances.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Optional direct <see cref="ITwitchWorkspaceSessionProvider"/> override for unit testing.
    /// </summary>
    private readonly ITwitchWorkspaceSessionProvider? _sessionProvider;

    /// <summary>
    /// Delegate invoking Twitch Helix redemption status update (defaults to <see cref="ChannelPointsRedemption.UpdateRedemptionStatus"/>).
    /// </summary>
    private readonly UpdateRedemptionStatusDelegate _updateRedemptionStatus;

    /// <summary>
    /// Logger instance for redemption update diagnostics.
    /// </summary>
    private readonly ILogger<TwitchChannelPointRedemptionUpdater> _logger;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchChannelPointRedemptionUpdater"/> class.
    /// </summary>
    /// <param name="scopeFactory">The DI service scope factory used to acquire workspace Twitch sessions.</param>
    /// <param name="logger">Optional logger instance.</param>
    [ActivatorUtilitiesConstructor]
    public TwitchChannelPointRedemptionUpdater(
        IServiceScopeFactory scopeFactory,
        ILogger<TwitchChannelPointRedemptionUpdater>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);

        this._scopeFactory = scopeFactory;
        this._updateRedemptionStatus = ChannelPointsRedemption.UpdateRedemptionStatus;
        this._logger = logger ?? NullLogger<TwitchChannelPointRedemptionUpdater>.Instance;
    }

    #endregion Public Constructors

    #region Internal Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchChannelPointRedemptionUpdater"/> class with an explicit session provider and API delegate for unit testing.
    /// </summary>
    /// <param name="sessionProvider">The workspace session provider.</param>
    /// <param name="updateRedemptionStatus">Optional Helix update delegate override.</param>
    /// <param name="logger">Optional logger instance.</param>
    internal TwitchChannelPointRedemptionUpdater(
        ITwitchWorkspaceSessionProvider sessionProvider,
        UpdateRedemptionStatusDelegate? updateRedemptionStatus = null,
        ILogger<TwitchChannelPointRedemptionUpdater>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(sessionProvider);

        this._sessionProvider = sessionProvider;
        this._updateRedemptionStatus = updateRedemptionStatus ?? ChannelPointsRedemption.UpdateRedemptionStatus;
        this._logger = logger ?? NullLogger<TwitchChannelPointRedemptionUpdater>.Instance;
    }

    #endregion Internal Constructors

    #region Internal Delegates

    /// <summary>
    /// Delegate matching <see cref="ChannelPointsRedemption.UpdateRedemptionStatus"/> for testable Helix dispatch.
    /// </summary>
    /// <param name="session">The authorized Twitch session.</param>
    /// <param name="id">The redemption identifiers to update.</param>
    /// <param name="broadcasterId">The broadcaster identifier.</param>
    /// <param name="rewardId">The custom reward identifier.</param>
    /// <param name="parameters">The redemption update parameters.</param>
    /// <returns>The Helix response containing updated <see cref="ChannelPointsRedemption"/> rows.</returns>
    internal delegate Task<ResponseData<ChannelPointsRedemption>?> UpdateRedemptionStatusDelegate(
        TwitchSession session,
        IEnumerable<Guid> id,
        string broadcasterId,
        Guid rewardId,
        ChannelPointsRedemptionUpdateParameters parameters);

    #endregion Internal Delegates

    #region Public Properties

    /// <inheritdoc/>
    public string PlatformId => _twitchPlatformId;

    #endregion Public Properties

    #region Public Methods

    /// <inheritdoc/>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Platform redemption status update failures must return false rather than throwing out of action or moderation workflows.")]
    public async ValueTask<bool> UpdateRedemptionStatusAsync(
        Guid workspaceId,
        string channelId,
        Guid rewardId,
        Guid redemptionId,
        bool fulfill,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty || rewardId == Guid.Empty || redemptionId == Guid.Empty)
        {
            return false;
        }

        AcquiredSession acquired = await this.AcquireSessionAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        await using (acquired.ConfigureAwait(false))
        {
            if (acquired.Lease is not { } lease)
            {
                LogMissingSession(this._logger, workspaceId);
                return false;
            }

            string broadcasterId = string.IsNullOrWhiteSpace(channelId)
                ? lease.BroadcasterId
                : channelId.Trim();

            if (string.IsNullOrWhiteSpace(broadcasterId))
            {
                LogMissingSession(this._logger, workspaceId);
                return false;
            }

            ChannelPointsRedemptionUpdateParameters parameters = new()
            {
                Status = fulfill
                    ? ChannelPointsRedemption.RedemptionStatus.Fulfilled
                    : ChannelPointsRedemption.RedemptionStatus.Canceled,
            };

            try
            {
                ResponseData<ChannelPointsRedemption>? response = await this._updateRedemptionStatus(
                    lease.TwitchSession,
                    [redemptionId],
                    broadcasterId,
                    rewardId,
                    parameters).ConfigureAwait(false);

                if (response is not null && response.IsSuccessStatusCode)
                {
                    return true;
                }

                LogUpdateFailed(this._logger, workspaceId, redemptionId, response?.Status);
                return false;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TwitchScopeMissingException or TokenTypeException)
            {
                LogUpdateException(this._logger, workspaceId, redemptionId, ex);
                return false;
            }
        }
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Acquires a workspace-scoped <see cref="TwitchWorkspaceSessionLease"/> from either the direct test provider or a scoped DI provider.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>An <see cref="AcquiredSession"/> wrapper.</returns>
    private async ValueTask<AcquiredSession> AcquireSessionAsync(
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        if (this._sessionProvider is not null)
        {
            TwitchWorkspaceSessionLease? directLease = await this._sessionProvider
                .GetSessionAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);
            return new AcquiredSession(scope: null, directLease);
        }

        AsyncServiceScope scope = this._scopeFactory!.CreateAsyncScope();
        try
        {
            ITwitchWorkspaceSessionProvider provider = scope.ServiceProvider.GetRequiredService<ITwitchWorkspaceSessionProvider>();
            TwitchWorkspaceSessionLease? lease = await provider
                .GetSessionAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);
            return new AcquiredSession(scope, lease);
        }
        catch
        {
            await scope.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Logs a warning when no Twitch session lease or broadcaster ID is available for the workspace.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Twitch session lease is unavailable for workspace {WorkspaceId} when updating channel point redemption status.")]
    private static partial void LogMissingSession(ILogger logger, Guid workspaceId);

    /// <summary>
    /// Logs a warning when Twitch Helix returns a non-success status code for a redemption update.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="redemptionId">The redemption identifier.</param>
    /// <param name="statusCode">The HTTP status code returned by Helix.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to update Twitch channel point redemption {RedemptionId} for workspace {WorkspaceId} (status: {StatusCode}).")]
    private static partial void LogUpdateFailed(ILogger logger, Guid workspaceId, Guid redemptionId, HttpStatusCode? statusCode);

    /// <summary>
    /// Logs a warning when updating a Twitch channel point redemption throws an expected API or HTTP exception.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="redemptionId">The redemption identifier.</param>
    /// <param name="exception">The exception encountered.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Twitch channel point redemption update for {RedemptionId} in workspace {WorkspaceId} threw an exception.")]
    private static partial void LogUpdateException(ILogger logger, Guid workspaceId, Guid redemptionId, Exception exception);

    #endregion Private Methods

    #region Private Nested Types

    /// <summary>
    /// Holds an acquired <see cref="TwitchWorkspaceSessionLease"/> and its owning <see cref="AsyncServiceScope"/>, if created.
    /// </summary>
    /// <param name="scope">The owning async service scope, if created.</param>
    /// <param name="lease">The acquired workspace session lease.</param>
    private readonly struct AcquiredSession(AsyncServiceScope? scope, TwitchWorkspaceSessionLease? lease) : IAsyncDisposable
    {
        /// <summary>
        /// Optional DI async scope owning the resolved <see cref="ITwitchWorkspaceSessionProvider"/>.
        /// </summary>
        private readonly AsyncServiceScope? _scope = scope;

        /// <summary>
        /// Gets the acquired <see cref="TwitchWorkspaceSessionLease"/>, if available.
        /// </summary>
        public TwitchWorkspaceSessionLease? Lease { get; } = lease;

        /// <inheritdoc/>
        public async ValueTask DisposeAsync()
        {
            if (this.Lease is not null)
            {
                await this.Lease.DisposeAsync().ConfigureAwait(false);
            }

            if (this._scope.HasValue)
            {
                await this._scope.Value.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    #endregion Private Nested Types
}
