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
using StreamActions.Twitch.Api.Clips;
using StreamActions.Twitch.Api.Common;
using StreamActions.Twitch.Exceptions;
using StreamActions.Twitch.UI.Abstractions;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Twitch.UI.Platforms;

/// <summary>
/// <see cref="IPlatformContentFeedProvider"/> implementation exposing recent Twitch clips for a workspace.
/// </summary>
public sealed partial class TwitchContentFeedProvider : IPlatformContentFeedProvider
{
    /// <summary>
    /// Canonical lowercase platform identifier for Twitch.
    /// </summary>
    private const string _twitchPlatformId = "twitch";

    /// <summary>
    /// Optional DI scope factory used to resolve scoped <see cref="ITwitchWorkspaceSessionProvider"/> instances.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Optional direct <see cref="ITwitchWorkspaceSessionProvider"/> override for unit testing.
    /// </summary>
    private readonly ITwitchWorkspaceSessionProvider? _sessionProvider;

    /// <summary>
    /// Delegate invoking Twitch Helix clip lookups.
    /// </summary>
    private readonly GetClipsDelegate _getClips;

    /// <summary>
    /// Logger for diagnostic clip feed errors.
    /// </summary>
    private readonly ILogger<TwitchContentFeedProvider> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchContentFeedProvider"/> class.
    /// </summary>
    /// <param name="scopeFactory">The DI service scope factory used to acquire workspace Twitch sessions.</param>
    /// <param name="logger">Optional logger instance.</param>
    [ActivatorUtilitiesConstructor]
    public TwitchContentFeedProvider(
        IServiceScopeFactory scopeFactory,
        ILogger<TwitchContentFeedProvider>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);

        this._scopeFactory = scopeFactory;
        this._getClips = DefaultGetClipsAsync;
        this._logger = logger ?? NullLogger<TwitchContentFeedProvider>.Instance;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchContentFeedProvider"/> class with explicit test seams.
    /// </summary>
    /// <param name="sessionProvider">The workspace session provider.</param>
    /// <param name="getClips">Optional clips Helix delegate override.</param>
    /// <param name="logger">Optional logger instance.</param>
    internal TwitchContentFeedProvider(
        ITwitchWorkspaceSessionProvider sessionProvider,
        GetClipsDelegate? getClips = null,
        ILogger<TwitchContentFeedProvider>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(sessionProvider);

        this._sessionProvider = sessionProvider;
        this._getClips = getClips ?? DefaultGetClipsAsync;
        this._logger = logger ?? NullLogger<TwitchContentFeedProvider>.Instance;
    }

    /// <summary>
    /// Delegate matching <see cref="Clip.GetClips"/>.
    /// </summary>
    /// <param name="session">The authorized Twitch session.</param>
    /// <param name="broadcasterId">The broadcaster user ID.</param>
    /// <param name="first">Maximum number of clips to fetch.</param>
    /// <returns>The Helix clip response.</returns>
    internal delegate Task<ResponseData<Clip>?> GetClipsDelegate(
        TwitchSession session,
        string broadcasterId,
        int first);

    /// <inheritdoc/>
    public string PlatformId => _twitchPlatformId;

    /// <inheritdoc/>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Unconfigured or failing Twitch clip lookups degrade gracefully to an empty feed.")]
    public async ValueTask<IReadOnlyList<PlatformContentFeedItem>> GetLatestItemsAsync(
        Guid workspaceId,
        int maxResults = 5,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty || maxResults <= 0)
        {
            return [];
        }

        AcquiredSession acquired = await this.AcquireSessionAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        await using (acquired.ConfigureAwait(false))
        {
            if (acquired.Lease is not { } lease || string.IsNullOrWhiteSpace(lease.BroadcasterId))
            {
                return [];
            }

            try
            {
                int fetchCount = Math.Clamp(maxResults, 1, 100);
                ResponseData<Clip>? response = await this._getClips(
                    lease.TwitchSession,
                    lease.BroadcasterId.Trim(),
                    fetchCount).ConfigureAwait(false);

                if (response is null || !response.IsSuccessStatusCode || response.Data is not { Count: > 0 })
                {
                    return [];
                }

                List<PlatformContentFeedItem> items = new(Math.Min(fetchCount, response.Data.Count));
                foreach (Clip clip in response.Data)
                {
                    if (clip.Url is null || string.IsNullOrWhiteSpace(clip.Id))
                    {
                        continue;
                    }

                    DateTimeOffset? publishedAt = clip.CreatedAt.HasValue
                        ? ToUtcDateTimeOffset(clip.CreatedAt.Value)
                        : null;

                    items.Add(new PlatformContentFeedItem(
                        _twitchPlatformId,
                        clip.Id.Trim(),
                        clip.Title?.Trim() ?? string.Empty,
                        clip.Url,
                        publishedAt,
                        clip.ThumbnailUrl,
                        string.IsNullOrWhiteSpace(clip.BroadcasterName) ? null : clip.BroadcasterName.Trim(),
                        ContentType: "clip"));

                    if (items.Count >= fetchCount)
                    {
                        break;
                    }
                }

                return items;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TwitchScopeMissingException or TokenTypeException)
            {
                LogFeedLookupFailed(this._logger, workspaceId, ex);
                return [];
            }
        }
    }

    /// <summary>
    /// Default implementation of <see cref="GetClipsDelegate"/> calling <see cref="Clip.GetClips"/>.
    /// </summary>
    /// <param name="session">The authorized Twitch session.</param>
    /// <param name="broadcasterId">The broadcaster user ID.</param>
    /// <param name="first">Maximum number of clips to fetch.</param>
    /// <returns>The Helix clip response.</returns>
    private static Task<ResponseData<Clip>?> DefaultGetClipsAsync(
        TwitchSession session,
        string broadcasterId,
        int first) =>
        Clip.GetClips(session, broadcasterId: broadcasterId, first: first);

    /// <summary>
    /// Converts a <see cref="DateTime"/> to a UTC <see cref="DateTimeOffset"/> independent of the local timezone.
    /// </summary>
    /// <param name="dt">The input <see cref="DateTime"/> value.</param>
    /// <returns>The corresponding UTC <see cref="DateTimeOffset"/>.</returns>
    private static DateTimeOffset ToUtcDateTimeOffset(DateTime dt) =>
        dt.Kind == DateTimeKind.Utc
            ? new DateTimeOffset(dt, TimeSpan.Zero)
            : dt.Kind == DateTimeKind.Local
                ? new DateTimeOffset(dt.ToUniversalTime(), TimeSpan.Zero)
                : new DateTimeOffset(DateTime.SpecifyKind(dt, DateTimeKind.Utc), TimeSpan.Zero);

    /// <summary>
    /// Acquires a workspace-scoped <see cref="TwitchWorkspaceSessionLease"/> from either the direct test provider or a scoped DI provider.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The acquired session wrapper.</returns>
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
            ITwitchWorkspaceSessionProvider? provider = scope.ServiceProvider.GetService<ITwitchWorkspaceSessionProvider>();
            TwitchWorkspaceSessionLease? lease = provider is not null
                ? await provider.GetSessionAsync(workspaceId, cancellationToken).ConfigureAwait(false)
                : null;
            return new AcquiredSession(scope, lease);
        }
        catch
        {
            await scope.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Logs a warning when retrieving Twitch clips fails.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="exception">The exception encountered.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to fetch Twitch content feed for workspace {WorkspaceId}.")]
    private static partial void LogFeedLookupFailed(ILogger logger, Guid workspaceId, Exception exception);

    /// <summary>
    /// Holds an acquired <see cref="TwitchWorkspaceSessionLease"/> and its owning <see cref="AsyncServiceScope"/>.
    /// </summary>
    private readonly struct AcquiredSession(AsyncServiceScope? scope, TwitchWorkspaceSessionLease? lease) : IAsyncDisposable
    {
        /// <summary>
        /// Gets the acquired session lease, if available.
        /// </summary>
        public TwitchWorkspaceSessionLease? Lease { get; } = lease;

        /// <inheritdoc/>
        public async ValueTask DisposeAsync()
        {
            if (this.Lease is not null)
            {
                await this.Lease.DisposeAsync().ConfigureAwait(false);
            }

            if (scope.HasValue)
            {
                await scope.Value.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}
