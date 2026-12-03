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
using StreamActions.Common.Net;
using StreamActions.Twitch.Api.Channels;
using StreamActions.Twitch.Api.Chat;
using StreamActions.Twitch.Api.Clips;
using StreamActions.Twitch.Api.Common;
using StreamActions.Twitch.Api.Users;
using StreamActions.Twitch.Exceptions;
using StreamActions.Twitch.UI.Abstractions;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Security.Cryptography;

namespace StreamActions.Twitch.UI.Platforms;

/// <summary>
/// <see cref="IRaidShoutoutPlatformProvider"/> implementation for Twitch native shoutouts, recent clip selection, and broadcaster channel summaries.
/// </summary>
public sealed partial class TwitchRaidShoutoutPlatformProvider : IRaidShoutoutPlatformProvider
{
    #region Private Constants

    /// <summary>
    /// Canonical lowercase platform identifier for Twitch.
    /// </summary>
    private const string _twitchPlatformId = "twitch";

    /// <summary>
    /// Maximum number of recent clips requested per <see cref="GetRandomRecentClipAsync"/> lookup.
    /// </summary>
    private const int _recentClipsFetchCount = 20;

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
    /// Delegate invoking Twitch Helix native shoutouts.
    /// </summary>
    private readonly SendShoutoutDelegate _sendShoutout;

    /// <summary>
    /// Delegate invoking Twitch Helix clip lookups.
    /// </summary>
    private readonly GetClipsDelegate _getClips;

    /// <summary>
    /// Delegate invoking Twitch Helix user lookups.
    /// </summary>
    private readonly GetUsersDelegate _getUsers;

    /// <summary>
    /// Delegate invoking Twitch Helix channel information lookups.
    /// </summary>
    private readonly GetChannelInfoDelegate _getChannelInfo;

    /// <summary>
    /// Deterministic or random index selector receiving the candidate clip count and returning an index in <c>[0, count)</c>.
    /// </summary>
    private readonly Func<int, int> _selectClipIndex;

    /// <summary>
    /// Logger instance for shoutout, clip, and channel summary diagnostics.
    /// </summary>
    private readonly ILogger<TwitchRaidShoutoutPlatformProvider> _logger;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchRaidShoutoutPlatformProvider"/> class.
    /// </summary>
    /// <param name="scopeFactory">The DI service scope factory used to acquire workspace Twitch sessions.</param>
    /// <param name="logger">Optional logger instance.</param>
    [ActivatorUtilitiesConstructor]
    public TwitchRaidShoutoutPlatformProvider(
        IServiceScopeFactory scopeFactory,
        ILogger<TwitchRaidShoutoutPlatformProvider>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);

        this._scopeFactory = scopeFactory;
        this._sendShoutout = Shoutout.SendShoutout;
        this._getClips = DefaultGetClipsAsync;
        this._getUsers = User.GetUsers;
        this._getChannelInfo = Channel.GetChannelInformation;
        this._selectClipIndex = static count => RandomNumberGenerator.GetInt32(count);
        this._logger = logger ?? NullLogger<TwitchRaidShoutoutPlatformProvider>.Instance;
    }

    #endregion Public Constructors

    #region Internal Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchRaidShoutoutPlatformProvider"/> class with injectable seams for deterministic offline testing.
    /// </summary>
    /// <param name="sessionProvider">The workspace session provider.</param>
    /// <param name="selectClipIndex">Optional deterministic index selector receiving the available clip count.</param>
    /// <param name="sendShoutout">Optional shoutout Helix delegate override.</param>
    /// <param name="getClips">Optional clips Helix delegate override.</param>
    /// <param name="getUsers">Optional users Helix delegate override.</param>
    /// <param name="getChannelInfo">Optional channel info Helix delegate override.</param>
    /// <param name="logger">Optional logger instance.</param>
    internal TwitchRaidShoutoutPlatformProvider(
        ITwitchWorkspaceSessionProvider sessionProvider,
        Func<int, int>? selectClipIndex = null,
        SendShoutoutDelegate? sendShoutout = null,
        GetClipsDelegate? getClips = null,
        GetUsersDelegate? getUsers = null,
        GetChannelInfoDelegate? getChannelInfo = null,
        ILogger<TwitchRaidShoutoutPlatformProvider>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(sessionProvider);

        this._sessionProvider = sessionProvider;
        this._selectClipIndex = selectClipIndex ?? (static count => RandomNumberGenerator.GetInt32(count));
        this._sendShoutout = sendShoutout ?? Shoutout.SendShoutout;
        this._getClips = getClips ?? DefaultGetClipsAsync;
        this._getUsers = getUsers ?? User.GetUsers;
        this._getChannelInfo = getChannelInfo ?? Channel.GetChannelInformation;
        this._logger = logger ?? NullLogger<TwitchRaidShoutoutPlatformProvider>.Instance;
    }

    #endregion Internal Constructors

    #region Internal Delegates

    /// <summary>
    /// Delegate matching <see cref="Shoutout.SendShoutout"/>.
    /// </summary>
    /// <param name="session">The authorized Twitch session.</param>
    /// <param name="fromBroadcasterId">The host broadcaster ID.</param>
    /// <param name="toBroadcasterId">The target broadcaster ID.</param>
    /// <param name="moderatorId">The moderator or broadcaster ID.</param>
    /// <returns>The Helix <see cref="JsonApiResponse"/>.</returns>
    internal delegate Task<JsonApiResponse?> SendShoutoutDelegate(
        TwitchSession session,
        string fromBroadcasterId,
        string toBroadcasterId,
        string moderatorId);

    /// <summary>
    /// Delegate invoking recent clip lookup for a broadcaster.
    /// </summary>
    /// <param name="session">The authorized Twitch session.</param>
    /// <param name="broadcasterId">The target broadcaster ID.</param>
    /// <param name="first">The maximum number of clips to fetch.</param>
    /// <returns>The Helix response containing <see cref="Clip"/> entries.</returns>
    internal delegate Task<ResponseData<Clip>?> GetClipsDelegate(
        TwitchSession session,
        string broadcasterId,
        int first);

    /// <summary>
    /// Delegate matching <see cref="User.GetUsers"/>.
    /// </summary>
    /// <param name="session">The authorized Twitch session.</param>
    /// <param name="ids">Optional user IDs.</param>
    /// <param name="logins">Optional user logins.</param>
    /// <returns>The Helix response containing <see cref="User"/> entries.</returns>
    internal delegate Task<ResponseData<User>?> GetUsersDelegate(
        TwitchSession session,
        IEnumerable<string>? ids = null,
        IEnumerable<string>? logins = null);

    /// <summary>
    /// Delegate matching <see cref="Channel.GetChannelInformation"/>.
    /// </summary>
    /// <param name="session">The authorized Twitch session.</param>
    /// <param name="broadcasterIds">The broadcaster IDs to inspect.</param>
    /// <returns>The Helix response containing <see cref="Channel"/> entries.</returns>
    internal delegate Task<ResponseData<Channel>?> GetChannelInfoDelegate(
        TwitchSession session,
        IEnumerable<string> broadcasterIds);

    #endregion Internal Delegates

    #region Public Properties

    /// <inheritdoc/>
    public string PlatformId => _twitchPlatformId;

    #endregion Public Properties

    #region Public Methods

    /// <inheritdoc/>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Native shoutouts degrade gracefully into ShoutoutSendResult failures so fallback chat shoutouts can proceed.")]
    public async ValueTask<ShoutoutSendResult> SendNativeShoutoutAsync(
        Guid workspaceId,
        string fromBroadcasterId,
        string toBroadcasterId,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty || string.IsNullOrWhiteSpace(toBroadcasterId))
        {
            return new ShoutoutSendResult(Succeeded: false, ErrorMessage: "Workspace or target broadcaster identifier is missing.");
        }

        AcquiredSession acquired = await this.AcquireSessionAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        await using (acquired.ConfigureAwait(false))
        {
            if (acquired.Lease is not { } lease)
            {
                LogMissingSession(this._logger, workspaceId, nameof(SendNativeShoutoutAsync));
                return new ShoutoutSendResult(Succeeded: false, ErrorMessage: "Twitch session lease is unavailable.");
            }

            string resolvedFromId = string.IsNullOrWhiteSpace(fromBroadcasterId)
                ? lease.BroadcasterId
                : fromBroadcasterId.Trim();
            string resolvedToId = toBroadcasterId.Trim();
            string moderatorId = !string.IsNullOrWhiteSpace(lease.BroadcasterId)
                ? lease.BroadcasterId
                : lease.TwitchSession.Token?.UserId ?? resolvedFromId;

            if (string.IsNullOrWhiteSpace(resolvedFromId) || string.IsNullOrWhiteSpace(moderatorId))
            {
                return new ShoutoutSendResult(Succeeded: false, ErrorMessage: "Host broadcaster or moderator identifier is missing.");
            }

            try
            {
                JsonApiResponse? response = await this._sendShoutout(
                    lease.TwitchSession,
                    resolvedFromId,
                    resolvedToId,
                    moderatorId).ConfigureAwait(false);

                return response is null
                    ? new ShoutoutSendResult(Succeeded: false, ErrorMessage: "Twitch shoutout request returned no response.")
                    : response.Status == HttpStatusCode.NoContent || response.IsSuccessStatusCode
                    ? new ShoutoutSendResult(Succeeded: true)
                    : response.Status == HttpStatusCode.TooManyRequests
                    ? new ShoutoutSendResult(
                        Succeeded: false,
                        IsRateLimited: true,
                        ErrorMessage: string.IsNullOrWhiteSpace(response.Message)
                            ? "Twitch shoutout cooldown or rate limit is active."
                            : response.Message)
                    : new ShoutoutSendResult(
                    Succeeded: false,
                    ErrorMessage: string.IsNullOrWhiteSpace(response.Message)
                        ? $"Twitch shoutout failed with status {(int)response.Status}."
                        : response.Message);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TwitchScopeMissingException or TokenTypeException)
            {
                LogOperationException(this._logger, workspaceId, nameof(SendNativeShoutoutAsync), ex);
                return new ShoutoutSendResult(Succeeded: false, ErrorMessage: ex.Message);
            }
        }
    }

    /// <inheritdoc/>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Clip lookup failures return null so raid/shoutout overlays degrade cleanly without a clip.")]
    public async ValueTask<PlatformClipInfo?> GetRandomRecentClipAsync(
        Guid workspaceId,
        string broadcasterId,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty || string.IsNullOrWhiteSpace(broadcasterId))
        {
            return null;
        }

        AcquiredSession acquired = await this.AcquireSessionAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        await using (acquired.ConfigureAwait(false))
        {
            if (acquired.Lease is not { } lease)
            {
                LogMissingSession(this._logger, workspaceId, nameof(GetRandomRecentClipAsync));
                return null;
            }

            try
            {
                ResponseData<Clip>? response = await this._getClips(
                    lease.TwitchSession,
                    broadcasterId.Trim(),
                    _recentClipsFetchCount).ConfigureAwait(false);

                if (response is null || !response.IsSuccessStatusCode || response.Data is not { Count: > 0 })
                {
                    return null;
                }

                List<Clip> candidates = [.. response.Data.Where(static c => c.Url is not null)];
                if (candidates.Count == 0)
                {
                    return null;
                }

                int selectedIndex = Math.Clamp(this._selectClipIndex(candidates.Count), 0, candidates.Count - 1);
                Clip selected = candidates[selectedIndex];

                return new PlatformClipInfo(
                    selected.Id ?? string.Empty,
                    selected.Url!,
                    selected.EmbedUrl,
                    selected.Title ?? string.Empty,
                    selected.DurationSeconds ?? 0d,
                    ToUtcDateTimeOffset(selected.CreatedAt));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TwitchScopeMissingException or TokenTypeException)
            {
                LogOperationException(this._logger, workspaceId, nameof(GetRandomRecentClipAsync), ex);
                return null;
            }
        }
    }

    /// <inheritdoc/>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Channel summary lookup failures return null so shoutout templates can degrade cleanly.")]
    public async ValueTask<PlatformChannelSummary?> GetChannelSummaryAsync(
        Guid workspaceId,
        string broadcasterLoginOrId,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty || string.IsNullOrWhiteSpace(broadcasterLoginOrId))
        {
            return null;
        }

        AcquiredSession acquired = await this.AcquireSessionAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        await using (acquired.ConfigureAwait(false))
        {
            if (acquired.Lease is not { } lease)
            {
                LogMissingSession(this._logger, workspaceId, nameof(GetChannelSummaryAsync));
                return null;
            }

            string lookup = broadcasterLoginOrId.Trim();
            bool isNumericId = IsAsciiDigits(lookup);

            try
            {
                ResponseData<User>? usersResponse = isNumericId
                    ? await this._getUsers(lease.TwitchSession, ids: [lookup], logins: null).ConfigureAwait(false)
                    : await this._getUsers(lease.TwitchSession, ids: null, logins: [lookup]).ConfigureAwait(false);

                if (isNumericId && (usersResponse is null || !usersResponse.IsSuccessStatusCode || usersResponse.Data is not { Count: > 0 }))
                {
                    usersResponse = await this._getUsers(lease.TwitchSession, ids: null, logins: [lookup]).ConfigureAwait(false);
                }

                if (usersResponse is null || !usersResponse.IsSuccessStatusCode || usersResponse.Data is not { Count: > 0 })
                {
                    return null;
                }

                User user = usersResponse.Data[0];
                if (string.IsNullOrWhiteSpace(user.Id))
                {
                    return null;
                }

                ResponseData<Channel>? channelResponse = await this._getChannelInfo(
                    lease.TwitchSession,
                    [user.Id]).ConfigureAwait(false);

                Channel? channel = channelResponse is not null
                    && channelResponse.IsSuccessStatusCode
                    && channelResponse.Data is { Count: > 0 }
                    ? channelResponse.Data[0]
                    : null;

                string resolvedLogin = user.Login ?? channel?.BroadcasterLogin ?? lookup;
                string resolvedDisplayName = user.DisplayName ?? channel?.BroadcasterName ?? resolvedLogin;

                return new PlatformChannelSummary(
                    user.Id,
                    resolvedLogin,
                    resolvedDisplayName,
                    GameName: NullIfWhiteSpace(channel?.GameName),
                    Title: NullIfWhiteSpace(channel?.Title));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TwitchScopeMissingException or TokenTypeException)
            {
                LogOperationException(this._logger, workspaceId, nameof(GetChannelSummaryAsync), ex);
                return null;
            }
        }
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Default implementation of <see cref="GetClipsDelegate"/> calling <see cref="Clip.GetClips"/>.
    /// </summary>
    /// <param name="session">The authorized Twitch session.</param>
    /// <param name="broadcasterId">The target broadcaster ID.</param>
    /// <param name="first">The maximum number of clips to retrieve.</param>
    /// <returns>The Helix response containing <see cref="Clip"/> entries.</returns>
    private static Task<ResponseData<Clip>?> DefaultGetClipsAsync(
        TwitchSession session,
        string broadcasterId,
        int first) =>
        Clip.GetClips(session, broadcasterId: broadcasterId, first: first);

    /// <summary>
    /// Determines whether <paramref name="value"/> consists exclusively of ASCII digits.
    /// </summary>
    /// <param name="value">The candidate string.</param>
    /// <returns><see langword="true"/> if non-empty and all characters are ASCII digits; otherwise, <see langword="false"/>.</returns>
    private static bool IsAsciiDigits(string value)
    {
        if (value.Length == 0)
        {
            return false;
        }

        foreach (char c in value)
        {
            if (!char.IsAsciiDigit(c))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Converts a nullable <see cref="DateTime"/> to a UTC <see cref="DateTimeOffset"/> independent of the local timezone.
    /// </summary>
    /// <param name="value">The nullable timestamp.</param>
    /// <returns>A UTC <see cref="DateTimeOffset"/>, or <see cref="DateTimeOffset.MinValue"/> when <see langword="null"/>.</returns>
    private static DateTimeOffset ToUtcDateTimeOffset(DateTime? value)
    {
        if (!value.HasValue)
        {
            return DateTimeOffset.MinValue;
        }

        DateTime dt = value.Value;
        return dt.Kind == DateTimeKind.Utc
            ? new DateTimeOffset(dt, TimeSpan.Zero)
            : dt.Kind == DateTimeKind.Local
                ? new DateTimeOffset(dt.ToUniversalTime(), TimeSpan.Zero)
                : new DateTimeOffset(DateTime.SpecifyKind(dt, DateTimeKind.Utc), TimeSpan.Zero);
    }

    /// <summary>
    /// Returns <see langword="null"/> when <paramref name="value"/> is <see langword="null"/> or whitespace; otherwise returns the trimmed value.
    /// </summary>
    /// <param name="value">The candidate string.</param>
    /// <returns>The trimmed string or <see langword="null"/>.</returns>
    private static string? NullIfWhiteSpace(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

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
    /// Logs a warning when no Twitch session lease is available for the workspace.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="operation">The operation name.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Twitch session lease is unavailable for workspace {WorkspaceId} during {Operation}.")]
    private static partial void LogMissingSession(ILogger logger, Guid workspaceId, string operation);

    /// <summary>
    /// Logs a warning when a Twitch Helix call throws an expected exception during raid/shoutout workflows.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="operation">The operation name.</param>
    /// <param name="exception">The exception encountered.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Twitch Helix {Operation} for workspace {WorkspaceId} threw an exception.")]
    private static partial void LogOperationException(ILogger logger, Guid workspaceId, string operation, Exception exception);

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
