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

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Integrations.Tips.Streamlabs;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;

namespace StreamActions.Integrations.UI.Services;

/// <summary>
/// Diagnostic snapshot describing a managed Streamlabs Socket.IO connection for UI health display.
/// </summary>
/// <param name="WorkspaceId">The workspace owning the connection.</param>
/// <param name="TokenHashPrefix">A non-sensitive prefix of the SHA-256 socket token hash.</param>
/// <param name="IsConnected">Whether the underlying WebSocket transport is currently open.</param>
/// <param name="SessionId">The active Engine.IO v3 session identifier, if connected.</param>
/// <param name="TipsEnabled">Whether Streamlabs (Tips) holds an active lease on this socket.</param>
/// <param name="CharityEnabled">Whether Streamlabs Charity holds an active lease on this socket.</param>
/// <param name="IsSharedWithCharity">Whether both Streamlabs (Tips) and Streamlabs Charity share this single connection.</param>
/// <param name="RefCount">The total number of active provider leases attached to this socket.</param>
public sealed record StreamlabsSocketConnectionDiagnostics(
    Guid WorkspaceId,
    string TokenHashPrefix,
    bool IsConnected,
    string? SessionId,
    bool TipsEnabled,
    bool CharityEnabled,
    bool IsSharedWithCharity,
    int RefCount);

/// <summary>
/// Coordinates a single shared <see cref="StreamlabsSocketClient"/> connection per <c>(WorkspaceId, SocketTokenHash)</c>
/// when both Streamlabs (Tips) and Streamlabs Charity are enabled in the same workspace.
/// </summary>
public sealed partial class SharedStreamlabsSocketManager : IAsyncDisposable
{
    /// <summary>
    /// Tracks active shared socket state and event subscriptions for a single <c>(WorkspaceId, SocketTokenHash)</c> key.
    /// </summary>
    /// <remarks>
    /// Initializes a new instance of the <see cref="SharedSocketEntry"/> class.
    /// </remarks>
    /// <param name="key">The dictionary key identifying the workspace and socket token hash.</param>
    /// <param name="client">The underlying shared <see cref="StreamlabsSocketClient"/> instance.</param>
    /// <param name="donationHandler">Stored donation handler delegate for unsubscription.</param>
    /// <param name="charityHandler">Stored charity donation handler delegate for unsubscription.</param>
    /// <param name="relayedHandler">Stored relayed event handler delegate for unsubscription.</param>
    /// <param name="initialTipsLeaseCount">Initial count of active leases enabling standard Streamlabs tips.</param>
    /// <param name="initialCharityLeaseCount">Initial count of active leases enabling Streamlabs Charity donations.</param>
    private sealed class SharedSocketEntry(
        (Guid WorkspaceId, string TokenHash) key,
        StreamlabsSocketClient client,
        EventHandler<StreamlabsDonationEventArgs> donationHandler,
        EventHandler<StreamlabsCharityDonationEventArgs> charityHandler,
        EventHandler<StreamlabsRelayedEventArgs> relayedHandler,
        int initialTipsLeaseCount,
        int initialCharityLeaseCount)
    {

        /// <summary>
        /// Gets the composite key identifying the workspace and hashed socket token.
        /// </summary>
        public (Guid WorkspaceId, string TokenHash) Key { get; } = key;

        /// <summary>
        /// Gets the shared Streamlabs Socket.IO client instance.
        /// </summary>
        public StreamlabsSocketClient Client { get; } = client;

        /// <summary>
        /// Gets the stored delegate subscribed to <see cref="StreamlabsSocketClient.DonationReceived"/>.
        /// </summary>
        public EventHandler<StreamlabsDonationEventArgs> DonationHandler { get; } = donationHandler;

        /// <summary>
        /// Gets the stored delegate subscribed to <see cref="StreamlabsSocketClient.CharityDonationReceived"/>.
        /// </summary>
        public EventHandler<StreamlabsCharityDonationEventArgs> CharityHandler { get; } = charityHandler;

        /// <summary>
        /// Gets the stored delegate subscribed to <see cref="StreamlabsSocketClient.RelayedEventReceived"/>.
        /// </summary>
        public EventHandler<StreamlabsRelayedEventArgs> RelayedHandler { get; } = relayedHandler;

        /// <summary>
        /// Gets or sets the count of active leases enabling standard Streamlabs tips.
        /// </summary>
        public int TipsLeaseCount
        {
            get => Volatile.Read(ref field);
            set => Volatile.Write(ref field, value);
        } = initialTipsLeaseCount;

        /// <summary>
        /// Gets or sets the count of active leases enabling Streamlabs Charity donations.
        /// </summary>
        public int CharityLeaseCount
        {
            get => Volatile.Read(ref field);
            set => Volatile.Write(ref field, value);
        } = initialCharityLeaseCount;

        /// <summary>
        /// Gets a value indicating whether at least one active lease enables standard Streamlabs tips.
        /// </summary>
        public bool TipsEnabled => this.TipsLeaseCount > 0;

        /// <summary>
        /// Gets a value indicating whether at least one active lease enables Streamlabs Charity donations.
        /// </summary>
        public bool CharityEnabled => this.CharityLeaseCount > 0;

        /// <summary>
        /// Gets a value indicating whether this single socket serves both Streamlabs (Tips) and Streamlabs Charity.
        /// </summary>
        public bool IsSharedWithCharity => this.TipsEnabled && this.CharityEnabled;

        /// <summary>
        /// Gets the total number of active leases attached to this entry.
        /// </summary>
        public int TotalRefCount => this.TipsLeaseCount + this.CharityLeaseCount;

        /// <summary>
        /// Creates a non-sensitive diagnostic snapshot for UI consumption.
        /// </summary>
        /// <returns>The current <see cref="StreamlabsSocketConnectionDiagnostics"/> record.</returns>
        public StreamlabsSocketConnectionDiagnostics ToDiagnostics() => new(
            WorkspaceId: this.Key.WorkspaceId,
            TokenHashPrefix: this.Key.TokenHash[..Math.Min(8, this.Key.TokenHash.Length)],
            IsConnected: this.Client.IsConnected,
            SessionId: this.Client.SessionId,
            TipsEnabled: this.TipsEnabled,
            CharityEnabled: this.CharityEnabled,
            IsSharedWithCharity: this.IsSharedWithCharity,
            RefCount: this.TotalRefCount);
    }

    /// <summary>
    /// Serializes async acquire, release, and disposal transitions across shared sockets.
    /// </summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>
    /// Active shared socket entries keyed by <c>(WorkspaceId, SocketTokenHash)</c>.
    /// </summary>
    private readonly Dictionary<(Guid WorkspaceId, string TokenHash), SharedSocketEntry> _entries = [];

    /// <summary>
    /// Optional realtime event normalization service receiving events from shared sockets.
    /// </summary>
    private readonly IRealtimeTipNormalizationService? _normalizationService;

    /// <summary>
    /// Factory creating new <see cref="StreamlabsSocketClient"/> instances.
    /// </summary>
    private readonly Func<StreamlabsSocketClient> _clientFactory;

    /// <summary>
    /// Logger instance for socket lifecycle and forwarding diagnostics.
    /// </summary>
    private readonly ILogger<SharedStreamlabsSocketManager> _logger;

    /// <summary>
    /// Tracks whether this manager has been disposed (<c>1</c> when disposed).
    /// </summary>
    private int _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="SharedStreamlabsSocketManager"/> class for dependency injection.
    /// </summary>
    /// <param name="normalizationService">Optional normalization service receiving inbound socket events.</param>
    /// <param name="timeProvider">Optional clock forwarded to newly created socket clients.</param>
    /// <param name="logger">Optional logger instance.</param>
    [ActivatorUtilitiesConstructor]
    public SharedStreamlabsSocketManager(
        IRealtimeTipNormalizationService? normalizationService = null,
        TimeProvider? timeProvider = null,
        ILogger<SharedStreamlabsSocketManager>? logger = null)
        : this(
            normalizationService,
            clientFactory: () => new StreamlabsSocketClient(timeProvider: timeProvider),
            logger)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SharedStreamlabsSocketManager"/> class with an injectable client factory for offline testing.
    /// </summary>
    /// <param name="normalizationService">Optional normalization service receiving inbound socket events.</param>
    /// <param name="clientFactory">Factory producing <see cref="StreamlabsSocketClient"/> instances.</param>
    /// <param name="logger">Optional logger instance.</param>
    internal SharedStreamlabsSocketManager(
        IRealtimeTipNormalizationService? normalizationService,
        Func<StreamlabsSocketClient> clientFactory,
        ILogger<SharedStreamlabsSocketManager>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(clientFactory);

        this._normalizationService = normalizationService;
        this._clientFactory = clientFactory;
        this._logger = logger ?? NullLogger<SharedStreamlabsSocketManager>.Instance;
    }

    /// <summary>
    /// Computes the uppercase hexadecimal SHA-256 hash of a trimmed Streamlabs socket token.
    /// </summary>
    /// <param name="socketToken">The raw socket authentication token.</param>
    /// <returns>The SHA-256 hexadecimal digest.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="socketToken"/> is null, empty, or whitespace.</exception>
    public static string ComputeTokenHash(string socketToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(socketToken);

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(socketToken.Trim()));
        return Convert.ToHexString(hash);
    }

    /// <summary>
    /// Acquires a shared <see cref="StreamlabsSocketClient"/> lease for the specified workspace and socket token.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="socketToken">The Streamlabs socket authentication token.</param>
    /// <param name="enableTips">Whether this lease activates standard Streamlabs tip processing.</param>
    /// <param name="enableCharity">Whether this lease activates Streamlabs Charity donation processing.</param>
    /// <param name="cancellationToken">A token to cancel connection setup.</param>
    /// <returns>A disposable <see cref="SharedStreamlabsSocketLease"/> referencing the shared client.</returns>
    /// <exception cref="ObjectDisposedException">Thrown when this manager has been disposed.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="workspaceId"/> is empty, <paramref name="socketToken"/> is blank, or neither provider flag is enabled.</exception>
    public async Task<SharedStreamlabsSocketLease> AcquireAsync(
        Guid workspaceId,
        string socketToken,
        bool enableTips = false,
        bool enableCharity = false,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) == 1, this);
        if (workspaceId == Guid.Empty)
        {
            throw new ArgumentException("Workspace ID must not be empty.", nameof(workspaceId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(socketToken);
        if (!enableTips && !enableCharity)
        {
            throw new ArgumentException("At least one of enableTips or enableCharity must be true.", nameof(enableTips));
        }

        string trimmedToken = socketToken.Trim();
        string tokenHash = ComputeTokenHash(trimmedToken);
        (Guid WorkspaceId, string TokenHash) key = (workspaceId, tokenHash);

        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) == 1, this);

            if (!this._entries.TryGetValue(key, out SharedSocketEntry? entry))
            {
                StreamlabsSocketClient client = this._clientFactory();
                SharedSocketEntry? createdEntry = null;
                EventHandler<StreamlabsDonationEventArgs> donationHandler = (sender, args) =>
                {
                    if (Volatile.Read(ref createdEntry) is { TipsEnabled: true })
                    {
                        _ = this.ForwardDonationSafeAsync(workspaceId, args.Donation);
                    }
                };
                EventHandler<StreamlabsCharityDonationEventArgs> charityHandler = (sender, args) =>
                {
                    if (Volatile.Read(ref createdEntry) is { CharityEnabled: true })
                    {
                        _ = this.ForwardCharityDonationSafeAsync(workspaceId, args.CharityDonation);
                    }
                };
                EventHandler<StreamlabsRelayedEventArgs> relayedHandler = (sender, args) =>
                {
                    if (Volatile.Read(ref createdEntry) is { TipsEnabled: true })
                    {
                        _ = this.ForwardRelayedEventSafeAsync(workspaceId, args.RelayedEvent);
                    }
                };

                SharedSocketEntry pendingEntry = new(
                    key,
                    client,
                    donationHandler,
                    charityHandler,
                    relayedHandler,
                    initialTipsLeaseCount: enableTips ? 1 : 0,
                    initialCharityLeaseCount: enableCharity ? 1 : 0);
                Volatile.Write(ref createdEntry, pendingEntry);

                client.DonationReceived += donationHandler;
                client.CharityDonationReceived += charityHandler;
                client.RelayedEventReceived += relayedHandler;

                bool connected = false;
                try
                {
                    await client.ConnectAsync(trimmedToken, cancellationToken).ConfigureAwait(false);
                    connected = true;
                }
                finally
                {
                    if (!connected)
                    {
                        await DisposeEntryAsync(pendingEntry).ConfigureAwait(false);
                    }
                }

                this._entries[key] = pendingEntry;
                entry = pendingEntry;
            }
            else
            {
                if (enableTips)
                {
                    entry.TipsLeaseCount++;
                }

                if (enableCharity)
                {
                    entry.CharityLeaseCount++;
                }
            }

            return new(this, key, entry.Client, enableTips, enableCharity);
        }
        finally
        {
            _ = this._gate.Release();
        }
    }

    /// <summary>
    /// Returns diagnostic snapshots for all active shared Streamlabs socket connections belonging to <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier to inspect.</param>
    /// <param name="cancellationToken"></param>
    /// <returns>A read-only list of connection diagnostic snapshots.</returns>
    public async Task<IReadOnlyList<StreamlabsSocketConnectionDiagnostics>> GetDiagnosticsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return [.. this._entries.Values
                .Where(entry => entry.Key.WorkspaceId == workspaceId)
                .Select(static entry => entry.ToDiagnostics())];
        }
        finally
        {
            _ = this._gate.Release();
        }
    }

    /// <summary>
    /// Returns the current diagnostic snapshot for a specific <c>(workspaceId, tokenHash)</c> entry, if active.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="tokenHash">The SHA-256 hash of the socket token.</param>
    /// <param name="cancellationToken">A token to cancel waiting on the manager lock.</param>
    /// <returns>The diagnostic snapshot, or <see langword="null"/> when no connection is active.</returns>
    public async Task<StreamlabsSocketConnectionDiagnostics?> GetConnectionDiagnosticsAsync(
        Guid workspaceId,
        string tokenHash,
        CancellationToken cancellationToken = default)
    {
        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return this._entries.TryGetValue((workspaceId, tokenHash), out SharedSocketEntry? entry)
                ? entry.ToDiagnostics()
                : null;
        }
        finally
        {
            _ = this._gate.Release();
        }
    }

    /// <summary>
    /// Disconnects and disposes all managed shared socket connections.
    /// </summary>
    /// <returns>A <see cref="ValueTask"/> representing asynchronous disposal.</returns>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) == 1)
        {
            return;
        }

        List<SharedSocketEntry> entriesToDispose;
        await this._gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            entriesToDispose = [.. this._entries.Values];
            this._entries.Clear();
        }
        finally
        {
            _ = this._gate.Release();
        }

        foreach (SharedSocketEntry entry in entriesToDispose)
        {
            await DisposeEntryAsync(entry).ConfigureAwait(false);
        }

        this._gate.Dispose();
    }

    /// <summary>
    /// Releases a single lease's provider flags and disposes the shared socket when no leases remain.
    /// </summary>
    /// <param name="key">The workspace and token-hash key.</param>
    /// <param name="tipsReleased">Whether the released lease enabled tips.</param>
    /// <param name="charityReleased">Whether the released lease enabled charity donations.</param>
    internal async ValueTask ReleaseLeaseAsync(
        (Guid WorkspaceId, string TokenHash) key,
        bool tipsReleased,
        bool charityReleased)
    {
        SharedSocketEntry? entryToDispose = null;
        if (Volatile.Read(ref this._disposed) == 1)
        {
            return;
        }

        await this._gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            if (this._entries.TryGetValue(key, out SharedSocketEntry? entry))
            {
                if (tipsReleased && entry.TipsLeaseCount > 0)
                {
                    entry.TipsLeaseCount--;
                }

                if (charityReleased && entry.CharityLeaseCount > 0)
                {
                    entry.CharityLeaseCount--;
                }

                if (entry.TotalRefCount == 0)
                {
                    _ = this._entries.Remove(key);
                    entryToDispose = entry;
                }
            }
        }
        finally
        {
            _ = this._gate.Release();
        }

        if (entryToDispose is not null)
        {
            await DisposeEntryAsync(entryToDispose).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Unsubscribes event handlers and disposes the underlying <see cref="StreamlabsSocketClient"/>.
    /// </summary>
    /// <param name="entry">The entry being torn down.</param>
    private static async ValueTask DisposeEntryAsync(SharedSocketEntry entry)
    {
        entry.Client.DonationReceived -= entry.DonationHandler;
        entry.Client.CharityDonationReceived -= entry.CharityHandler;
        entry.Client.RelayedEventReceived -= entry.RelayedHandler;
        await entry.Client.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Forwards a standard Streamlabs donation to <see cref="_normalizationService"/> with per-event error isolation.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="donation">The donation event payload.</param>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Socket event handlers must isolate failures per event so subsequent deliveries continue.")]
    private async Task ForwardDonationSafeAsync(Guid workspaceId, StreamlabsDonation donation)
    {
        if (this._normalizationService is null)
        {
            return;
        }

        try
        {
            _ = await this._normalizationService.ProcessStreamlabsDonationAsync(workspaceId, donation).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            LogSocketEventForwardFailed(this._logger, workspaceId, "donation", exception);
        }
    }

    /// <summary>
    /// Forwards a Streamlabs Charity donation to <see cref="_normalizationService"/> with per-event error isolation.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="donation">The charity donation event payload.</param>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Socket event handlers must isolate failures per event so subsequent deliveries continue.")]
    private async Task ForwardCharityDonationSafeAsync(Guid workspaceId, StreamlabsCharityDonation donation)
    {
        if (this._normalizationService is null)
        {
            return;
        }

        try
        {
            _ = await this._normalizationService.ProcessStreamlabsCharityDonationAsync(workspaceId, donation).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            LogSocketEventForwardFailed(this._logger, workspaceId, "streamlabscharitydonation", exception);
        }
    }

    /// <summary>
    /// Forwards a relayed Streamlabs event to <see cref="_normalizationService"/> with per-event error isolation.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="relayedEvent">The relayed event payload.</param>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Socket event handlers must isolate failures per event so subsequent deliveries continue.")]
    private async Task ForwardRelayedEventSafeAsync(Guid workspaceId, StreamlabsRelayedEvent relayedEvent)
    {
        if (this._normalizationService is null)
        {
            return;
        }

        try
        {
            _ = await this._normalizationService.ProcessStreamlabsRelayedEventAsync(workspaceId, relayedEvent).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            LogSocketEventForwardFailed(this._logger, workspaceId, relayedEvent.Type ?? "relayed", exception);
        }
    }

    /// <summary>
    /// Logs a warning when forwarding an inbound shared Streamlabs socket event fails.
    /// </summary>
    /// <param name="logger">The target logger.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="eventType">The Streamlabs event type.</param>
    /// <param name="exception">The exception encountered.</param>
    [LoggerMessage(
        EventId = 12,
        Level = LogLevel.Warning,
        Message = "Failed to forward shared Streamlabs socket event {EventType} for workspace {WorkspaceId}.")]
    private static partial void LogSocketEventForwardFailed(
        ILogger logger,
        Guid workspaceId,
        string eventType,
        Exception exception);
}

/// <summary>
/// Represents an active provider lease referencing a shared <see cref="StreamlabsSocketClient"/> managed by <see cref="SharedStreamlabsSocketManager"/>.
/// </summary>
public sealed class SharedStreamlabsSocketLease : IAsyncDisposable
{
    /// <summary>
    /// The owning socket manager.
    /// </summary>
    private readonly SharedStreamlabsSocketManager _manager;

    /// <summary>
    /// Composite key identifying the workspace and socket token hash.
    /// </summary>
    private readonly (Guid WorkspaceId, string TokenHash) _key;

    /// <summary>
    /// Whether this lease enabled standard tips.
    /// </summary>
    private readonly bool _tipsEnabled;

    /// <summary>
    /// Whether this lease enabled charity donations.
    /// </summary>
    private readonly bool _charityEnabled;

    /// <summary>
    /// Tracks whether this lease has already been disposed (<c>1</c> when disposed).
    /// </summary>
    private int _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="SharedStreamlabsSocketLease"/> class.
    /// </summary>
    /// <param name="manager">The owning manager instance.</param>
    /// <param name="key">The composite workspace and token-hash key.</param>
    /// <param name="client">The shared <see cref="StreamlabsSocketClient"/> instance.</param>
    /// <param name="tipsEnabled">Whether this lease enabled standard tips.</param>
    /// <param name="charityEnabled">Whether this lease enabled charity donations.</param>
    internal SharedStreamlabsSocketLease(
        SharedStreamlabsSocketManager manager,
        (Guid WorkspaceId, string TokenHash) key,
        StreamlabsSocketClient client,
        bool tipsEnabled,
        bool charityEnabled)
    {
        this._manager = manager;
        this._key = key;
        this.Client = client;
        this._tipsEnabled = tipsEnabled;
        this._charityEnabled = charityEnabled;
    }

    /// <summary>
    /// Gets the workspace identifier owning this lease.
    /// </summary>
    public Guid WorkspaceId => this._key.WorkspaceId;

    /// <summary>
    /// Gets the SHA-256 hash of the shared socket token.
    /// </summary>
    public string TokenHash => this._key.TokenHash;

    /// <summary>
    /// Gets the shared <see cref="StreamlabsSocketClient"/> instance.
    /// </summary>
    public StreamlabsSocketClient Client { get; }

    /// <summary>
    /// Retrieves the latest connection diagnostic snapshot, including <see cref="StreamlabsSocketConnectionDiagnostics.IsSharedWithCharity"/>.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel waiting on manager state.</param>
    /// <returns>The diagnostic snapshot, or <see langword="null"/> if the lease was already released.</returns>
    public Task<StreamlabsSocketConnectionDiagnostics?> GetDiagnosticsAsync(CancellationToken cancellationToken = default) =>
        this._manager.GetConnectionDiagnosticsAsync(this._key.WorkspaceId, this._key.TokenHash, cancellationToken);

    /// <summary>
    /// Releases this provider lease from the shared socket connection without closing the socket if another provider lease remains active.
    /// </summary>
    /// <returns>A <see cref="ValueTask"/> representing asynchronous release.</returns>
    public ValueTask DisposeAsync() =>
        Interlocked.Exchange(ref this._disposed, 1) == 1
            ? ValueTask.CompletedTask
            : this._manager.ReleaseLeaseAsync(this._key, this._tipsEnabled, this._charityEnabled);
}
