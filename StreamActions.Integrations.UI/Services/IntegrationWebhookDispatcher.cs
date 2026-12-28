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
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Abstractions.Events;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Channels;

namespace StreamActions.Integrations.UI.Services;

/// <summary>
/// Describes the outcome classification when an inbound integration webhook request is rejected or accepted.
/// </summary>
public enum IntegrationWebhookRejectionReason
{
    /// <summary>
    /// The webhook payload passed signature, replay, and schema validation.
    /// </summary>
    None = 0,

    /// <summary>
    /// The cryptographic signature or shared secret did not match.
    /// </summary>
    InvalidSignature = 1,

    /// <summary>
    /// The webhook timestamp fell outside the allowed replay tolerance window.
    /// </summary>
    ExpiredTimestamp = 2,

    /// <summary>
    /// The webhook payload could not be parsed or violated required schema constraints.
    /// </summary>
    MalformedPayload = 3,
}

/// <summary>
/// Encapsulates a verified-size inbound HTTP webhook delivery passed to an <see cref="IIntegrationWebhookHandler"/>.
/// </summary>
/// <param name="WorkspaceId">The target workspace identifier from the route.</param>
/// <param name="ProviderId">The canonical lowercase provider identifier from the route.</param>
/// <param name="RawBody">The exact buffered request bytes.</param>
/// <param name="RawBodyText">The UTF-8 decoded request body text.</param>
/// <param name="Headers">Case-insensitive HTTP request headers.</param>
/// <param name="ContentType">Optional HTTP <c>Content-Type</c> header value.</param>
/// <param name="ReceivedAtUtc">The UTC timestamp when the request was received.</param>
public sealed record IntegrationWebhookRequest(
    Guid WorkspaceId,
    string ProviderId,
    ReadOnlyMemory<byte> RawBody,
    string RawBodyText,
    IReadOnlyDictionary<string, string?> Headers,
    string? ContentType,
    DateTimeOffset ReceivedAtUtc);

/// <summary>
/// Represents the validation and parsing outcome produced by an <see cref="IIntegrationWebhookHandler"/>.
/// </summary>
/// <param name="IsValid">Whether the webhook passed authentication and parsing.</param>
/// <param name="RejectionReason">The rejection category when <paramref name="IsValid"/> is <see langword="false"/>.</param>
/// <param name="ErrorMessage">Optional diagnostic error message explaining the rejection.</param>
/// <param name="Events">Zero or more normalized platform events to enqueue for asynchronous dispatch.</param>
/// <param name="SuccessStatusCode">Optional HTTP status code returned on acceptance; defaults to <c>202 Accepted</c> when <see langword="null"/>.</param>
public sealed record IntegrationWebhookValidationResult(
    bool IsValid,
    IntegrationWebhookRejectionReason RejectionReason,
    string? ErrorMessage,
    IReadOnlyList<NormalizedPlatformEvent> Events,
    int? SuccessStatusCode = null)
{
    /// <summary>
    /// Creates an accepted validation result with the parsed <paramref name="events"/>.
    /// </summary>
    /// <param name="events">The normalized events extracted from the webhook payload.</param>
    /// <param name="successStatusCode">Optional HTTP success status code (for example, <c>200</c> for providers requiring <c>200 OK</c>).</param>
    /// <returns>An accepted <see cref="IntegrationWebhookValidationResult"/>.</returns>
    public static IntegrationWebhookValidationResult Accepted(
        IReadOnlyList<NormalizedPlatformEvent> events,
        int? successStatusCode = null)
    {
        ArgumentNullException.ThrowIfNull(events);
        return new(true, IntegrationWebhookRejectionReason.None, null, events, successStatusCode);
    }

    /// <summary>
    /// Creates an unauthorized validation result representing a failed signature or expired replay timestamp.
    /// </summary>
    /// <param name="reason">The authentication rejection reason.</param>
    /// <param name="errorMessage">Optional diagnostic message.</param>
    /// <returns>A rejected <see cref="IntegrationWebhookValidationResult"/>.</returns>
    public static IntegrationWebhookValidationResult Unauthorized(
        IntegrationWebhookRejectionReason reason,
        string? errorMessage = null) =>
        new(false, reason, errorMessage, []);

    /// <summary>
    /// Creates a bad-request validation result representing a malformed payload.
    /// </summary>
    /// <param name="errorMessage">Optional diagnostic message.</param>
    /// <returns>A rejected <see cref="IntegrationWebhookValidationResult"/>.</returns>
    public static IntegrationWebhookValidationResult BadRequest(string? errorMessage = null) =>
        new(false, IntegrationWebhookRejectionReason.MalformedPayload, errorMessage, []);
}

/// <summary>
/// Validates and parses inbound webhook deliveries for a specific external integration provider.
/// </summary>
public interface IIntegrationWebhookHandler
{
    /// <summary>
    /// Gets the canonical lowercase provider identifier handled by this instance.
    /// </summary>
    string ProviderId { get; }

    /// <summary>
    /// Authenticates and parses <paramref name="request"/> into normalized platform events.
    /// </summary>
    /// <param name="request">The bounded inbound webhook request.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>An <see cref="IntegrationWebhookValidationResult"/> indicating acceptance or rejection.</returns>
    ValueTask<IntegrationWebhookValidationResult> ValidateAndParseAsync(
        IntegrationWebhookRequest request,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Non-blocking bounded queue accepting verified inbound integration webhook events for background dispatch.
/// </summary>
public interface IIntegrationWebhookDispatcher
{
    /// <summary>
    /// Gets the approximate number of events currently waiting in the dispatch channel.
    /// </summary>
    int QueuedCount { get; }

    /// <summary>
    /// Attempts to enqueue <paramref name="platformEvent"/> without blocking the caller.
    /// </summary>
    /// <param name="platformEvent">The verified normalized platform event.</param>
    /// <returns><see langword="true"/> if queued; <see langword="false"/> if the queue is full or shutting down.</returns>
    bool TryEnqueue(NormalizedPlatformEvent platformEvent);
}

/// <summary>
/// Bounded-channel background dispatcher forwarding verified inbound integration webhook events to <see cref="IPlatformEventCoordinator"/>.
/// </summary>
public sealed partial class IntegrationWebhookDispatcher : BackgroundService, IIntegrationWebhookDispatcher
{
    #region Public Constants

    /// <summary>
    /// Maximum number of verified inbound webhook events buffered before returning HTTP 503 backpressure.
    /// </summary>
    public const int DefaultChannelCapacity = 1024;

    #endregion Public Constants

    #region Private Fields

    /// <summary>
    /// Bounded FIFO channel isolating HTTP webhook acknowledgment from downstream moderation, TTS, and overlay work.
    /// </summary>
    private readonly Channel<NormalizedPlatformEvent> _channel;

    /// <summary>
    /// Optional root service provider used to resolve <see cref="IPlatformEventCoordinator"/> lazily to avoid DI cycles.
    /// </summary>
    private readonly IServiceProvider? _serviceProvider;

    /// <summary>
    /// Optional explicit event coordinator used primarily in unit tests.
    /// </summary>
    private readonly IPlatformEventCoordinator? _eventCoordinator;

    /// <summary>
    /// Logger instance for dispatch failure and backpressure diagnostics.
    /// </summary>
    private readonly ILogger<IntegrationWebhookDispatcher> _logger;

    /// <summary>
    /// Indicates whether the dispatcher is currently accepting newly enqueued events (<c>1</c> = accepting, <c>0</c> = stopped).
    /// </summary>
    private int _accepting = 1;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="IntegrationWebhookDispatcher"/> class for dependency injection.
    /// </summary>
    /// <param name="serviceProvider">The root service provider used for lazy resolution of <see cref="IPlatformEventCoordinator"/>.</param>
    /// <param name="logger">Optional logger instance.</param>
    [ActivatorUtilitiesConstructor]
    public IntegrationWebhookDispatcher(
        IServiceProvider serviceProvider,
        ILogger<IntegrationWebhookDispatcher>? logger = null)
        : this(serviceProvider, eventCoordinator: null, DefaultChannelCapacity, logger) => ArgumentNullException.ThrowIfNull(serviceProvider);

    #endregion Public Constructors

    #region Internal Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="IntegrationWebhookDispatcher"/> class with explicit test dependencies.
    /// </summary>
    /// <param name="eventCoordinator">Optional explicit platform event coordinator.</param>
    /// <param name="capacity">Bounded channel capacity.</param>
    /// <param name="logger">Optional logger instance.</param>
    internal IntegrationWebhookDispatcher(
        IPlatformEventCoordinator? eventCoordinator = null,
        int capacity = DefaultChannelCapacity,
        ILogger<IntegrationWebhookDispatcher>? logger = null)
        : this(serviceProvider: null, eventCoordinator, capacity, logger)
    {
    }

    #endregion Internal Constructors

    #region Private Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="IntegrationWebhookDispatcher"/> class.
    /// </summary>
    /// <param name="serviceProvider">Optional root service provider.</param>
    /// <param name="eventCoordinator">Optional explicit event coordinator.</param>
    /// <param name="capacity">Bounded channel capacity.</param>
    /// <param name="logger">Optional logger instance.</param>
    private IntegrationWebhookDispatcher(
        IServiceProvider? serviceProvider,
        IPlatformEventCoordinator? eventCoordinator,
        int capacity,
        ILogger<IntegrationWebhookDispatcher>? logger)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);

        this._serviceProvider = serviceProvider;
        this._eventCoordinator = eventCoordinator;
        this._logger = logger ?? NullLogger<IntegrationWebhookDispatcher>.Instance;
        this._channel = Channel.CreateBounded<NormalizedPlatformEvent>(new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false,
            AllowSynchronousContinuations = false,
        });
    }

    #endregion Private Constructors

    #region Public Properties

    /// <inheritdoc/>
    public int QueuedCount => this._channel.Reader.CanCount ? this._channel.Reader.Count : 0;

    #endregion Public Properties

    #region Public Methods

    /// <inheritdoc/>
    public bool TryEnqueue(NormalizedPlatformEvent platformEvent)
    {
        ArgumentNullException.ThrowIfNull(platformEvent);

        return Volatile.Read(ref this._accepting) != 0 && this._channel.Writer.TryWrite(platformEvent);
    }

    /// <inheritdoc/>
    public override Task StopAsync(CancellationToken cancellationToken)
    {
        _ = Interlocked.Exchange(ref this._accepting, 0);
        _ = this._channel.Writer.TryComplete();
        return base.StopAsync(cancellationToken);
    }

    #endregion Public Methods

    #region Protected Methods

    /// <inheritdoc/>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Background dispatcher loop must isolate per-event failures so a single error cannot halt subsequent webhook deliveries.")]
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (NormalizedPlatformEvent platformEvent in this._channel.Reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
            {
                IPlatformEventCoordinator? coordinator = this.ResolveEventCoordinator();
                if (coordinator is null)
                {
                    LogMissingEventCoordinator(this._logger, platformEvent.WorkspaceId, platformEvent.PlatformId);
                    continue;
                }

                try
                {
                    _ = await coordinator.ProcessEventAsync(platformEvent, stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    LogWebhookDispatchFailed(this._logger, platformEvent.WorkspaceId, platformEvent.PlatformId, platformEvent.EventType, ex);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    #endregion Protected Methods

    #region Private Methods

    /// <summary>
    /// Resolves <see cref="IPlatformEventCoordinator"/> lazily from DI or the explicit test instance.
    /// </summary>
    /// <returns>The resolved coordinator, or <see langword="null"/> if unavailable.</returns>
    private IPlatformEventCoordinator? ResolveEventCoordinator() =>
        this._eventCoordinator ?? this._serviceProvider?.GetService<IPlatformEventCoordinator>();

    /// <summary>
    /// Logs a warning when no <see cref="IPlatformEventCoordinator"/> is registered to process a queued webhook event.
    /// </summary>
    /// <param name="logger">The target logger.</param>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="platformId">The originating integration provider identifier.</param>
    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Warning,
        Message = "No IPlatformEventCoordinator is registered; dropping integration webhook event for workspace {WorkspaceId} ({PlatformId}).")]
    private static partial void LogMissingEventCoordinator(ILogger logger, Guid workspaceId, string platformId);

    /// <summary>
    /// Logs an error when dispatching a single queued integration webhook event fails.
    /// </summary>
    /// <param name="logger">The target logger.</param>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="platformId">The originating integration provider identifier.</param>
    /// <param name="eventType">The normalized event type.</param>
    /// <param name="exception">The exception thrown by the event coordinator.</param>
    [LoggerMessage(
        EventId = 2,
        Level = LogLevel.Error,
        Message = "Failed to dispatch queued integration webhook event for workspace {WorkspaceId} ({PlatformId}/{EventType}).")]
    private static partial void LogWebhookDispatchFailed(
        ILogger logger,
        Guid workspaceId,
        string platformId,
        string eventType,
        Exception exception);

    #endregion Private Methods
}
