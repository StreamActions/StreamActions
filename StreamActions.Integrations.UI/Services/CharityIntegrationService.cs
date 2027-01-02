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
using StreamActions.Abstractions.Events;
using StreamActions.Abstractions.Security;
using StreamActions.Abstractions.Storage;
using StreamActions.Integrations.Charity.DonorDrive;
using StreamActions.Integrations.Charity.JustGiving;
using StreamActions.Integrations.Charity.StreamlabsCharity;
using StreamActions.Integrations.Charity.Tiltify;
using StreamActions.Integrations.Common;
using StreamActions.Integrations.Tips.Streamlabs;
using StreamActions.Integrations.UI.Services.Webhooks;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;

namespace StreamActions.Integrations.UI.Services;

/// <summary>
/// Diagnostic snapshot describing DonorDrive polling health for a workspace.
/// </summary>
/// <param name="IsConfigured">Whether a custom or preset DonorDrive tenant URL is configured.</param>
/// <param name="TenantBaseUri">The validated HTTPS DonorDrive tenant base URI, if configured.</param>
/// <param name="MinimumPollInterval">The enforced minimum polling interval (15 seconds).</param>
/// <param name="TotalPolls">Total outbound DonorDrive polls executed for this workspace.</param>
/// <param name="NotModified304Hits">Count of <c>304 Not Modified</c> conditional cache hits.</param>
/// <param name="LastETag">Most recently observed <c>ETag</c> value, if any.</param>
/// <param name="LastPollUtc">UTC timestamp of the most recent DonorDrive poll, if any.</param>
public sealed record DonorDriveDiagnostics(
    bool IsConfigured,
    Uri? TenantBaseUri,
    TimeSpan MinimumPollInterval,
    int TotalPolls,
    int NotModified304Hits,
    string? LastETag,
    DateTimeOffset? LastPollUtc);

/// <summary>
/// Diagnostic snapshot describing Streamlabs Charity polling-vs-socket-only fallback state for a workspace.
/// </summary>
/// <param name="IsConfigured">Whether Streamlabs Charity polling or socket monitoring has been used.</param>
/// <param name="IsSharedSocketConnected">Whether the shared Streamlabs Socket.IO connection is currently open.</param>
/// <param name="IsSharedWithTips">Whether the shared Streamlabs socket is serving both Tips and Charity.</param>
/// <param name="IsEndpointUnavailable">Whether the best-effort REST polling endpoint returned <c>404</c>, <c>410</c>, or <c>5xx</c>.</param>
/// <param name="FallbackToSocketOnly">Whether polling has degraded to socket-only mode.</param>
/// <param name="MinimumPollInterval">The enforced minimum polling interval (30 seconds).</param>
/// <param name="DeduplicatedDonationsCount">Number of polled donations suppressed as duplicates of realtime socket events.</param>
/// <param name="LastPollUtc">UTC timestamp of the most recent REST poll attempt, if any.</param>
/// <param name="LastError">Most recent non-sensitive fallback or error message, if any.</param>
public sealed record StreamlabsCharityDiagnostics(
    bool IsConfigured,
    bool IsSharedSocketConnected,
    bool IsSharedWithTips,
    bool IsEndpointUnavailable,
    bool FallbackToSocketOnly,
    TimeSpan MinimumPollInterval,
    int DeduplicatedDonationsCount,
    DateTimeOffset? LastPollUtc,
    string? LastError);

/// <summary>
/// Aggregated charity integration diagnostics exposed per workspace.
/// </summary>
/// <param name="WorkspaceId">The owning workspace identifier.</param>
/// <param name="DonorDrive">DonorDrive polling and <c>304</c> conditional cache diagnostics.</param>
/// <param name="JustGiving">JustGiving Blackbaud SKY API quota governor snapshot with <c>00:00 UTC</c> countdown.</param>
/// <param name="StreamlabsCharity">Streamlabs Charity shared socket and socket-only fallback diagnostics.</param>
public sealed record CharityWorkspaceDiagnostics(
    Guid WorkspaceId,
    DonorDriveDiagnostics DonorDrive,
    JustGivingQuotaSnapshot JustGiving,
    StreamlabsCharityDiagnostics StreamlabsCharity);

/// <summary>
/// Coordinates outbound charity API synchronization through <see cref="ISafeExternalHttpClient"/>,
/// normalizes and dispatches charity events to <see cref="IPlatformEventCoordinator"/>,
/// deduplicates Streamlabs Charity REST donations against <see cref="SharedStreamlabsSocketManager"/>,
/// and exposes per-workspace charity diagnostics.
/// </summary>
public interface ICharityIntegrationService
{
    /// <summary>
    /// Validates and persists a curated or custom HTTPS DonorDrive tenant URL for the workspace.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="tenantUrl">The candidate HTTPS tenant URL.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The normalized HTTPS tenant base URI.</returns>
    [SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "Raw tenant URL strings come from operator input and may be syntactically invalid before validation.")]
    ValueTask<Uri> ValidateAndSaveDonorDriveTenantAsync(
        Guid workspaceId,
        string tenantUrl,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Polls a DonorDrive participant summary through <see cref="ISafeExternalHttpClient"/> with ETag caching.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="participantId">The DonorDrive participant identifier.</param>
    /// <param name="tenantUrlOverride">Optional tenant URL validated before request dispatch.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The conditional poll result.</returns>
    [SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "Raw tenant URL overrides come from operator or stored configuration and are validated at request time.")]
    ValueTask<DonorDrivePollResult<DonorDriveParticipant>> PollDonorDriveParticipantAsync(
        Guid workspaceId,
        long participantId,
        string? tenantUrlOverride = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Polls DonorDrive participant donations through <see cref="ISafeExternalHttpClient"/> and dispatches
    /// newly fetched donations to <see cref="IPlatformEventCoordinator"/>.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="participantId">The DonorDrive participant identifier.</param>
    /// <param name="tenantUrlOverride">Optional tenant URL validated before request dispatch.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The conditional poll result.</returns>
    [SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "Raw tenant URL overrides come from operator or stored configuration and are validated at request time.")]
    ValueTask<DonorDrivePollResult<IReadOnlyList<DonorDriveDonation>>> PollDonorDriveDonationsAsync(
        Guid workspaceId,
        long participantId,
        string? tenantUrlOverride = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Polls DonorDrive participant incentives through <see cref="ISafeExternalHttpClient"/>.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="participantId">The DonorDrive participant identifier.</param>
    /// <param name="tenantUrlOverride">Optional tenant URL validated before request dispatch.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The conditional poll result.</returns>
    [SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "Raw tenant URL overrides come from operator or stored configuration and are validated at request time.")]
    ValueTask<DonorDrivePollResult<IReadOnlyList<DonorDriveIncentive>>> PollDonorDriveIncentivesAsync(
        Guid workspaceId,
        long participantId,
        string? tenantUrlOverride = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Polls DonorDrive participant milestones through <see cref="ISafeExternalHttpClient"/> and dispatches milestone events.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="participantId">The DonorDrive participant identifier.</param>
    /// <param name="tenantUrlOverride">Optional tenant URL validated before request dispatch.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The conditional poll result.</returns>
    [SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "Raw tenant URL overrides come from operator or stored configuration and are validated at request time.")]
    ValueTask<DonorDrivePollResult<IReadOnlyList<DonorDriveMilestone>>> PollDonorDriveMilestonesAsync(
        Guid workspaceId,
        long participantId,
        string? tenantUrlOverride = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Polls DonorDrive participant donors through <see cref="ISafeExternalHttpClient"/>.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="participantId">The DonorDrive participant identifier.</param>
    /// <param name="tenantUrlOverride">Optional tenant URL validated before request dispatch.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The conditional poll result.</returns>
    [SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "Raw tenant URL overrides come from operator or stored configuration and are validated at request time.")]
    ValueTask<DonorDrivePollResult<IReadOnlyList<DonorDriveDonor>>> PollDonorDriveDonorsAsync(
        Guid workspaceId,
        long participantId,
        string? tenantUrlOverride = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Polls DonorDrive team donations through <see cref="ISafeExternalHttpClient"/> and dispatches donation events.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="teamId">The DonorDrive team identifier.</param>
    /// <param name="tenantUrlOverride">Optional tenant URL validated before request dispatch.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The conditional poll result.</returns>
    [SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "Raw tenant URL overrides come from operator or stored configuration and are validated at request time.")]
    ValueTask<DonorDrivePollResult<IReadOnlyList<DonorDriveDonation>>> PollDonorDriveTeamDonationsAsync(
        Guid workspaceId,
        long teamId,
        string? tenantUrlOverride = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Polls DonorDrive event donations through <see cref="ISafeExternalHttpClient"/> and dispatches donation events.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="eventId">The DonorDrive event identifier.</param>
    /// <param name="tenantUrlOverride">Optional tenant URL validated before request dispatch.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The conditional poll result.</returns>
    [SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "Raw tenant URL overrides come from operator or stored configuration and are validated at request time.")]
    ValueTask<DonorDrivePollResult<IReadOnlyList<DonorDriveDonation>>> PollDonorDriveEventDonationsAsync(
        Guid workspaceId,
        long eventId,
        string? tenantUrlOverride = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Synchronizes Tiltify campaign polls, rewards, milestones, and optional facts through <see cref="ISafeExternalHttpClient"/>,
    /// dispatching normalized charity events to <see cref="IPlatformEventCoordinator"/>.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="accessToken">The Tiltify bearer access token.</param>
    /// <param name="campaignId">The Tiltify campaign identifier.</param>
    /// <param name="factId">Optional Tiltify fact identifier for fundraising totals.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The total number of normalized events dispatched.</returns>
    ValueTask<int> SyncTiltifyCampaignAsync(
        Guid workspaceId,
        string accessToken,
        string campaignId,
        string? factId = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Polls a JustGiving fundraising page through the Blackbaud SKY API via <see cref="ISafeExternalHttpClient"/>.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="accessToken">Optional Blackbaud bearer access token.</param>
    /// <param name="subscriptionKey">The mandatory <c>Bb-Api-Subscription-Key</c> value.</param>
    /// <param name="pageShortName">The JustGiving fundraising page short name.</param>
    /// <param name="tier">The Blackbaud SKY API subscription tier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The parsed fundraising page summary.</returns>
    ValueTask<JustGivingFundraisingPage> PollJustGivingFundraisingPageAsync(
        Guid workspaceId,
        string? accessToken,
        string subscriptionKey,
        string pageShortName,
        JustGivingApiTiers tier = JustGivingApiTiers.Free,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Polls JustGiving donations within a validated 3-month window through the Blackbaud SKY API via <see cref="ISafeExternalHttpClient"/>.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="accessToken">Optional Blackbaud bearer access token.</param>
    /// <param name="subscriptionKey">The mandatory <c>Bb-Api-Subscription-Key</c> value.</param>
    /// <param name="pageShortName">The JustGiving fundraising page short name.</param>
    /// <param name="startUtc">The inclusive UTC start timestamp.</param>
    /// <param name="endUtc">The inclusive UTC end timestamp.</param>
    /// <param name="tier">The Blackbaud SKY API subscription tier.</param>
    /// <param name="pageSize">Optional page size sent as <c>PageSize</c>.</param>
    /// <param name="pageCursor">Optional cursor token sent as <c>PageCursor</c>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The parsed donation list.</returns>
    ValueTask<IReadOnlyList<JustGivingDonation>> PollJustGivingDonationsAsync(
        Guid workspaceId,
        string? accessToken,
        string subscriptionKey,
        string pageShortName,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        JustGivingApiTiers tier = JustGivingApiTiers.Free,
        int? pageSize = null,
        string? pageCursor = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Registers a realtime Streamlabs Charity donation received from <see cref="SharedStreamlabsSocketManager"/>
    /// so subsequent best-effort REST polls deduplicate it by <c>charityDonationId</c> or <c>id</c>.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="donation">The realtime socket donation payload.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A completed <see cref="ValueTask"/>.</returns>
    ValueTask RecordRealtimeStreamlabsCharityDonationAsync(
        Guid workspaceId,
        StreamlabsCharityDonation donation,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Executes a best-effort cookie-free poll against Streamlabs Charity team donations via <see cref="ISafeExternalHttpClient"/>,
    /// deduplicating against realtime socket events and degrading gracefully to socket-only mode on <c>404</c>/<c>410</c>/<c>5xx</c>.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="teamId">The validated Streamlabs Charity team identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The best-effort poll result containing only non-duplicate donations when successful.</returns>
    ValueTask<StreamlabsCharityPollResult<IReadOnlyList<StreamlabsCharityPolledDonation>>> PollStreamlabsCharityTeamDonationsAsync(
        Guid workspaceId,
        string teamId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns structured per-workspace charity diagnostics covering DonorDrive, JustGiving, and Streamlabs Charity.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The aggregated <see cref="CharityWorkspaceDiagnostics"/> snapshot.</returns>
    ValueTask<CharityWorkspaceDiagnostics> GetDiagnosticsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Default implementation of <see cref="ICharityIntegrationService"/>.
/// </summary>
public sealed partial class CharityIntegrationService : ICharityIntegrationService
{
    /// <summary>
    /// Key-value table storing per-workspace charity configuration.
    /// </summary>
    public const string ConfigTableName = "integrations_config";

    /// <summary>
    /// Key-value variable storing the validated DonorDrive tenant URL.
    /// </summary>
    public const string DonorDriveTenantUrlVariable = "tenant_url";

    /// <summary>
    /// Maximum number of Streamlabs Charity donation identifiers retained per workspace for deduplication.
    /// </summary>
    private const int _maxDedupCacheSize = 4096;

    /// <summary>
    /// Tracks mutable per-workspace charity polling state, ETags, quota governor, and deduplication cache.
    /// </summary>
    private sealed class WorkspaceCharityState
    {
        /// <summary>
        /// Synchronizes mutable fields inside this workspace state object.
        /// </summary>
        public Lock Gate { get; } = new();

        /// <summary>
        /// Validated DonorDrive tenant base URI, if configured.
        /// </summary>
        public Uri? DonorDriveTenantBaseUri { get; set; }

        /// <summary>
        /// Total DonorDrive HTTP polls executed.
        /// </summary>
        public int DonorDriveTotalPolls { get; set; }

        /// <summary>
        /// Total DonorDrive <c>304 Not Modified</c> cache hits.
        /// </summary>
        public int DonorDriveNotModified304Hits { get; set; }

        /// <summary>
        /// Most recently observed DonorDrive <c>ETag</c>.
        /// </summary>
        public string? DonorDriveLastETag { get; set; }

        /// <summary>
        /// UTC timestamp of the most recent DonorDrive poll.
        /// </summary>
        public DateTimeOffset? DonorDriveLastPollUtc { get; set; }

        /// <summary>
        /// Cached DonorDrive ETags keyed by entity relative path.
        /// </summary>
        public Dictionary<string, string> DonorDriveETags { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Last poll timestamps keyed by DonorDrive slot key.
        /// </summary>
        public Dictionary<string, DateTimeOffset> DonorDriveLastPollBySlot { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Per-workspace JustGiving quota governor instance.
        /// </summary>
        public JustGivingQuotaGovernor? JustGivingGovernor { get; set; }

        /// <summary>
        /// Whether Streamlabs Charity polling or realtime tracking has been active.
        /// </summary>
        public bool StreamlabsCharityConfigured { get; set; }

        /// <summary>
        /// Whether the Streamlabs Charity REST endpoint returned <c>404</c>, <c>410</c>, or <c>5xx</c>.
        /// </summary>
        public bool StreamlabsCharityEndpointUnavailable { get; set; }

        /// <summary>
        /// Whether Streamlabs Charity polling has degraded to socket-only mode.
        /// </summary>
        public bool StreamlabsCharityFallbackToSocketOnly { get; set; }

        /// <summary>
        /// Count of polled donations suppressed as duplicates of realtime socket events.
        /// </summary>
        public int StreamlabsCharityDedupCount { get; set; }

        /// <summary>
        /// Most recent Streamlabs Charity poll UTC timestamp.
        /// </summary>
        public DateTimeOffset? StreamlabsCharityLastPollUtc { get; set; }

        /// <summary>
        /// Most recent non-sensitive Streamlabs Charity polling error or fallback reason.
        /// </summary>
        public string? StreamlabsCharityLastError { get; set; }

        /// <summary>
        /// Last poll timestamps keyed by Streamlabs Charity relative path.
        /// </summary>
        public Dictionary<string, DateTimeOffset> StreamlabsCharityLastPollByPath { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Bounded set of seen Streamlabs Charity donation identifiers.
        /// </summary>
        public HashSet<string> SeenStreamlabsCharityIds { get; } = new(StringComparer.Ordinal);

        /// <summary>
        /// FIFO insertion queue bounding <see cref="SeenStreamlabsCharityIds"/>.
        /// </summary>
        public Queue<string> SeenStreamlabsCharityOrder { get; } = new();
    }

    /// <summary>
    /// Workspace-scoped key-value store persisting validated tenant configuration.
    /// </summary>
    private readonly IWorkspaceKeyValueStore _keyValueStore;

    /// <summary>
    /// Optional root service provider used to lazily resolve <see cref="ISafeExternalHttpClient"/> and <see cref="IPlatformEventCoordinator"/>.
    /// </summary>
    private readonly IServiceProvider? _serviceProvider;

    /// <summary>
    /// Explicit safe HTTP client injected in unit tests.
    /// </summary>
    private readonly ISafeExternalHttpClient? _safeHttpClient;

    /// <summary>
    /// Explicit event coordinator injected in unit tests.
    /// </summary>
    private readonly IPlatformEventCoordinator? _eventCoordinator;

    /// <summary>
    /// Optional shared Streamlabs socket manager providing live socket sharing diagnostics.
    /// </summary>
    private readonly SharedStreamlabsSocketManager? _sharedSocketManager;

    /// <summary>
    /// Clock used for polling cooldowns, quota windows, and fallback timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger instance for diagnostic messages.
    /// </summary>
    private readonly ILogger<CharityIntegrationService> _logger;

    /// <summary>
    /// Per-workspace mutable state dictionary.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, WorkspaceCharityState> _states = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="CharityIntegrationService"/> class for dependency injection.
    /// </summary>
    /// <param name="keyValueStore">Workspace-scoped key-value store.</param>
    /// <param name="serviceProvider">Root service provider used to lazily resolve host services without DI cycles.</param>
    /// <param name="sharedSocketManager">Optional shared Streamlabs socket manager.</param>
    /// <param name="timeProvider">Optional clock instance; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger instance.</param>
    [ActivatorUtilitiesConstructor]
    public CharityIntegrationService(
        IWorkspaceKeyValueStore keyValueStore,
        IServiceProvider serviceProvider,
        SharedStreamlabsSocketManager? sharedSocketManager = null,
        TimeProvider? timeProvider = null,
        ILogger<CharityIntegrationService>? logger = null)
        : this(
            keyValueStore,
            serviceProvider,
            safeHttpClient: null,
            eventCoordinator: null,
            sharedSocketManager,
            timeProvider,
            logger) => ArgumentNullException.ThrowIfNull(serviceProvider);

    /// <summary>
    /// Initializes a new instance of the <see cref="CharityIntegrationService"/> class with explicit dependencies for testing.
    /// </summary>
    /// <param name="keyValueStore">Workspace-scoped key-value store.</param>
    /// <param name="safeHttpClient">SSRF-hardened external HTTP client.</param>
    /// <param name="eventCoordinator">Platform event coordinator receiving normalized charity events.</param>
    /// <param name="sharedSocketManager">Optional shared Streamlabs socket manager.</param>
    /// <param name="timeProvider">Optional clock instance.</param>
    /// <param name="logger">Optional logger instance.</param>
    internal CharityIntegrationService(
        IWorkspaceKeyValueStore keyValueStore,
        ISafeExternalHttpClient safeHttpClient,
        IPlatformEventCoordinator eventCoordinator,
        SharedStreamlabsSocketManager? sharedSocketManager = null,
        TimeProvider? timeProvider = null,
        ILogger<CharityIntegrationService>? logger = null)
        : this(
            keyValueStore,
            serviceProvider: null,
            safeHttpClient,
            eventCoordinator,
            sharedSocketManager,
            timeProvider,
            logger)
    {
        ArgumentNullException.ThrowIfNull(safeHttpClient);
        ArgumentNullException.ThrowIfNull(eventCoordinator);
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="CharityIntegrationService"/> class.
    /// </summary>
    /// <param name="keyValueStore">Workspace-scoped key-value store.</param>
    /// <param name="serviceProvider">Optional root service provider.</param>
    /// <param name="safeHttpClient">Optional explicit safe HTTP client.</param>
    /// <param name="eventCoordinator">Optional explicit platform event coordinator.</param>
    /// <param name="sharedSocketManager">Optional shared Streamlabs socket manager.</param>
    /// <param name="timeProvider">Optional clock instance.</param>
    /// <param name="logger">Optional logger instance.</param>
    private CharityIntegrationService(
        IWorkspaceKeyValueStore keyValueStore,
        IServiceProvider? serviceProvider,
        ISafeExternalHttpClient? safeHttpClient,
        IPlatformEventCoordinator? eventCoordinator,
        SharedStreamlabsSocketManager? sharedSocketManager,
        TimeProvider? timeProvider,
        ILogger<CharityIntegrationService>? logger)
    {
        ArgumentNullException.ThrowIfNull(keyValueStore);

        this._keyValueStore = keyValueStore;
        this._serviceProvider = serviceProvider;
        this._safeHttpClient = safeHttpClient;
        this._eventCoordinator = eventCoordinator;
        this._sharedSocketManager = sharedSocketManager;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<CharityIntegrationService>.Instance;
    }

    /// <inheritdoc/>
    [SuppressMessage("Usage", "CA2234:Pass system uri objects instead of strings", Justification = "Validates raw operator-supplied URL strings that may be syntactically invalid URIs.")]
    public async ValueTask<Uri> ValidateAndSaveDonorDriveTenantAsync(
        Guid workspaceId,
        string tenantUrl,
        CancellationToken cancellationToken = default)
    {
        EnsureValidWorkspaceId(workspaceId);
        if (!DonorDriveTenantPresets.ValidateTenantHost(tenantUrl, out Uri? normalizedBaseUri, out string? errorMessage)
            || normalizedBaseUri is null)
        {
            throw new ArgumentException(errorMessage ?? "Invalid DonorDrive tenant URL.", nameof(tenantUrl));
        }

        await this._keyValueStore
            .SetAsync(
                workspaceId,
                ConfigTableName,
                IntegrationProviderIds.DonorDrive,
                DonorDriveTenantUrlVariable,
                normalizedBaseUri.ToString(),
                cancellationToken)
            .ConfigureAwait(false);

        WorkspaceCharityState state = this.GetOrCreateState(workspaceId);
        lock (state.Gate)
        {
            state.DonorDriveTenantBaseUri = normalizedBaseUri;
        }

        return normalizedBaseUri;
    }

    /// <inheritdoc/>
    public ValueTask<DonorDrivePollResult<DonorDriveParticipant>> PollDonorDriveParticipantAsync(
        Guid workspaceId,
        long participantId,
        string? tenantUrlOverride = null,
        CancellationToken cancellationToken = default) =>
        this.PollDonorDriveCoreAsync(
            workspaceId,
            DonorDriveClient.BuildParticipantRelativePath(participantId),
            tenantUrlOverride,
            DonorDriveJsonParser.ParseParticipant,
            cancellationToken);

    /// <inheritdoc/>
    public async ValueTask<DonorDrivePollResult<IReadOnlyList<DonorDriveDonation>>> PollDonorDriveDonationsAsync(
        Guid workspaceId,
        long participantId,
        string? tenantUrlOverride = null,
        CancellationToken cancellationToken = default)
    {
        DonorDrivePollResult<IReadOnlyList<DonorDriveDonation>> result = await this
            .PollDonorDriveCoreAsync(
                workspaceId,
                DonorDriveClient.BuildParticipantDonationsRelativePath(participantId),
                tenantUrlOverride,
                DonorDriveJsonParser.ParseDonations,
                cancellationToken)
            .ConfigureAwait(false);

        if (!result.IsNotModified && result.Data is not null)
        {
            await this.DispatchDonorDriveDonationsAsync(workspaceId, result.Data, cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    /// <inheritdoc/>
    public ValueTask<DonorDrivePollResult<IReadOnlyList<DonorDriveIncentive>>> PollDonorDriveIncentivesAsync(
        Guid workspaceId,
        long participantId,
        string? tenantUrlOverride = null,
        CancellationToken cancellationToken = default) =>
        this.PollDonorDriveCoreAsync(
            workspaceId,
            DonorDriveClient.BuildParticipantIncentivesRelativePath(participantId),
            tenantUrlOverride,
            DonorDriveJsonParser.ParseIncentives,
            cancellationToken);

    /// <inheritdoc/>
    public async ValueTask<DonorDrivePollResult<IReadOnlyList<DonorDriveMilestone>>> PollDonorDriveMilestonesAsync(
        Guid workspaceId,
        long participantId,
        string? tenantUrlOverride = null,
        CancellationToken cancellationToken = default)
    {
        DonorDrivePollResult<IReadOnlyList<DonorDriveMilestone>> result = await this
            .PollDonorDriveCoreAsync(
                workspaceId,
                DonorDriveClient.BuildParticipantMilestonesRelativePath(participantId),
                tenantUrlOverride,
                DonorDriveJsonParser.ParseMilestones,
                cancellationToken)
            .ConfigureAwait(false);

        if (!result.IsNotModified && result.Data is not null)
        {
            foreach (DonorDriveMilestone milestone in result.Data)
            {
                await this.DispatchEventAsync(
                    BuildCharityEvent(
                        workspaceId,
                        IntegrationProviderIds.DonorDrive,
                        "core.stream.charity_milestone",
                        milestone.MilestoneId,
                        displayName: milestone.Description ?? "Milestone",
                        amount: milestone.FundraisingGoal,
                        currencyCode: CurrencyAmountHelper.DefaultCurrencyCode,
                        message: null,
                        itemName: milestone.Description,
                        campaignId: participantId.ToString(CultureInfo.InvariantCulture),
                        occurredAtUtc: this._timeProvider.GetUtcNow().ToUniversalTime(),
                        extraMetadata: milestone.IsComplete.HasValue
                            ? new Dictionary<string, string> { ["is_complete"] = milestone.IsComplete.Value ? "true" : "false" }
                            : null),
                    cancellationToken).ConfigureAwait(false);
            }
        }

        return result;
    }

    /// <inheritdoc/>
    public ValueTask<DonorDrivePollResult<IReadOnlyList<DonorDriveDonor>>> PollDonorDriveDonorsAsync(
        Guid workspaceId,
        long participantId,
        string? tenantUrlOverride = null,
        CancellationToken cancellationToken = default) =>
        this.PollDonorDriveCoreAsync(
            workspaceId,
            DonorDriveClient.BuildParticipantDonorsRelativePath(participantId),
            tenantUrlOverride,
            DonorDriveJsonParser.ParseDonors,
            cancellationToken);

    /// <inheritdoc/>
    public async ValueTask<DonorDrivePollResult<IReadOnlyList<DonorDriveDonation>>> PollDonorDriveTeamDonationsAsync(
        Guid workspaceId,
        long teamId,
        string? tenantUrlOverride = null,
        CancellationToken cancellationToken = default)
    {
        DonorDrivePollResult<IReadOnlyList<DonorDriveDonation>> result = await this
            .PollDonorDriveCoreAsync(
                workspaceId,
                DonorDriveClient.BuildTeamDonationsRelativePath(teamId),
                tenantUrlOverride,
                DonorDriveJsonParser.ParseDonations,
                cancellationToken)
            .ConfigureAwait(false);

        if (!result.IsNotModified && result.Data is not null)
        {
            await this.DispatchDonorDriveDonationsAsync(workspaceId, result.Data, cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    /// <inheritdoc/>
    public async ValueTask<DonorDrivePollResult<IReadOnlyList<DonorDriveDonation>>> PollDonorDriveEventDonationsAsync(
        Guid workspaceId,
        long eventId,
        string? tenantUrlOverride = null,
        CancellationToken cancellationToken = default)
    {
        DonorDrivePollResult<IReadOnlyList<DonorDriveDonation>> result = await this
            .PollDonorDriveCoreAsync(
                workspaceId,
                DonorDriveClient.BuildEventDonationsRelativePath(eventId),
                tenantUrlOverride,
                DonorDriveJsonParser.ParseDonations,
                cancellationToken)
            .ConfigureAwait(false);

        if (!result.IsNotModified && result.Data is not null)
        {
            await this.DispatchDonorDriveDonationsAsync(workspaceId, result.Data, cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    /// <inheritdoc/>
    public async ValueTask<int> SyncTiltifyCampaignAsync(
        Guid workspaceId,
        string accessToken,
        string campaignId,
        string? factId = null,
        CancellationToken cancellationToken = default)
    {
        EnsureValidWorkspaceId(workspaceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        ArgumentException.ThrowIfNullOrWhiteSpace(campaignId);

        ISafeExternalHttpClient httpClient = this.RequireSafeHttpClient();
        Dictionary<string, string> headers = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Authorization"] = $"Bearer {accessToken.Trim()}",
            ["Accept"] = "application/json"
        };

        int dispatched = 0;
        DateTimeOffset now = this._timeProvider.GetUtcNow().ToUniversalTime();

        if (!string.IsNullOrWhiteSpace(factId))
        {
            Uri factsUri = TiltifyClient.BuildCampaignFactsUri(TiltifyClient.DefaultApiBaseUri, factId);
            SafeExternalHttpResponse factsResponse = await httpClient
                .SendAsync(new(factsUri.ToString(), HttpMethod.Get, headers, WorkspaceId: workspaceId), cancellationToken)
                .ConfigureAwait(false);
            if (factsResponse.IsSuccessStatusCode)
            {
                TiltifyCampaignFacts facts = TiltifyJsonParser.ParseCampaignFactsResponse(factsResponse.Body);
                await this.DispatchEventAsync(
                    BuildCharityEvent(
                        workspaceId,
                        IntegrationProviderIds.Tiltify,
                        "core.stream.charity_milestone",
                        facts.Id ?? factId.Trim(),
                        displayName: facts.Name ?? "Tiltify Campaign",
                        amount: facts.TotalAmountRaised?.Value ?? facts.AmountRaised?.Value,
                        currencyCode: CurrencyAmountHelper.NormalizeCurrencyCode(facts.TotalAmountRaised?.Currency ?? facts.AmountRaised?.Currency),
                        message: null,
                        itemName: facts.Name,
                        campaignId: campaignId.Trim(),
                        occurredAtUtc: facts.UpdatedAtUtc ?? now),
                    cancellationToken).ConfigureAwait(false);
                dispatched++;
            }
        }

        Uri pollsUri = TiltifyClient.BuildCampaignSubResourceUri(TiltifyClient.DefaultApiBaseUri, campaignId, "polls");
        SafeExternalHttpResponse pollsResponse = await httpClient
            .SendAsync(new(pollsUri.ToString(), HttpMethod.Get, headers, WorkspaceId: workspaceId), cancellationToken)
            .ConfigureAwait(false);
        if (pollsResponse.IsSuccessStatusCode)
        {
            foreach (TiltifyPoll poll in TiltifyJsonParser.ParsePollsResponse(pollsResponse.Body))
            {
                await this.DispatchEventAsync(
                    BuildCharityEvent(
                        workspaceId,
                        IntegrationProviderIds.Tiltify,
                        "core.stream.charity_poll_update",
                        poll.Id,
                        displayName: poll.Name ?? "Poll",
                        amount: poll.AmountRaised?.Value,
                        currencyCode: CurrencyAmountHelper.NormalizeCurrencyCode(poll.AmountRaised?.Currency),
                        message: null,
                        itemName: poll.Name,
                        campaignId: campaignId.Trim(),
                        occurredAtUtc: poll.UpdatedAtUtc ?? now),
                    cancellationToken).ConfigureAwait(false);
                dispatched++;
            }
        }

        Uri rewardsUri = TiltifyClient.BuildCampaignSubResourceUri(TiltifyClient.DefaultApiBaseUri, campaignId, "rewards");
        SafeExternalHttpResponse rewardsResponse = await httpClient
            .SendAsync(new(rewardsUri.ToString(), HttpMethod.Get, headers, WorkspaceId: workspaceId), cancellationToken)
            .ConfigureAwait(false);
        if (rewardsResponse.IsSuccessStatusCode)
        {
            foreach (TiltifyReward reward in TiltifyJsonParser.ParseRewardsResponse(rewardsResponse.Body))
            {
                await this.DispatchEventAsync(
                    BuildCharityEvent(
                        workspaceId,
                        IntegrationProviderIds.Tiltify,
                        "core.stream.charity_reward_claimed",
                        reward.Id,
                        displayName: reward.Name ?? "Reward",
                        amount: reward.Amount?.Value,
                        currencyCode: CurrencyAmountHelper.NormalizeCurrencyCode(reward.Amount?.Currency),
                        message: reward.Description,
                        itemName: reward.Name,
                        campaignId: campaignId.Trim(),
                        occurredAtUtc: reward.UpdatedAtUtc ?? now),
                    cancellationToken).ConfigureAwait(false);
                dispatched++;
            }
        }

        Uri milestonesUri = TiltifyClient.BuildCampaignSubResourceUri(TiltifyClient.DefaultApiBaseUri, campaignId, "milestones");
        SafeExternalHttpResponse milestonesResponse = await httpClient
            .SendAsync(new(milestonesUri.ToString(), HttpMethod.Get, headers, WorkspaceId: workspaceId), cancellationToken)
            .ConfigureAwait(false);
        if (milestonesResponse.IsSuccessStatusCode)
        {
            foreach (TiltifyMilestone milestone in TiltifyJsonParser.ParseMilestonesResponse(milestonesResponse.Body))
            {
                await this.DispatchEventAsync(
                    BuildCharityEvent(
                        workspaceId,
                        IntegrationProviderIds.Tiltify,
                        "core.stream.charity_milestone",
                        milestone.Id,
                        displayName: milestone.Name ?? "Milestone",
                        amount: milestone.Amount?.Value,
                        currencyCode: CurrencyAmountHelper.NormalizeCurrencyCode(milestone.Amount?.Currency),
                        message: null,
                        itemName: milestone.Name,
                        campaignId: campaignId.Trim(),
                        occurredAtUtc: milestone.UpdatedAtUtc ?? now),
                    cancellationToken).ConfigureAwait(false);
                dispatched++;
            }
        }

        return dispatched;
    }

    /// <inheritdoc/>
    public async ValueTask<JustGivingFundraisingPage> PollJustGivingFundraisingPageAsync(
        Guid workspaceId,
        string? accessToken,
        string subscriptionKey,
        string pageShortName,
        JustGivingApiTiers tier = JustGivingApiTiers.Free,
        CancellationToken cancellationToken = default)
    {
        EnsureValidWorkspaceId(workspaceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(subscriptionKey);

        Uri requestUri = JustGivingClient.BuildFundraisingPageUri(JustGivingClient.DefaultApiBaseUri, pageShortName);
        string body = await this
            .SendJustGivingRequestAsync(workspaceId, accessToken, subscriptionKey, requestUri, tier, cancellationToken)
            .ConfigureAwait(false);
        return JustGivingJsonParser.ParseFundraisingPage(body);
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<JustGivingDonation>> PollJustGivingDonationsAsync(
        Guid workspaceId,
        string? accessToken,
        string subscriptionKey,
        string pageShortName,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        JustGivingApiTiers tier = JustGivingApiTiers.Free,
        int? pageSize = null,
        string? pageCursor = null,
        CancellationToken cancellationToken = default)
    {
        EnsureValidWorkspaceId(workspaceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(subscriptionKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(pageShortName);
        JustGivingClient.ValidateDateRange(startUtc, endUtc, this._timeProvider);

        Uri requestUri = JustGivingClient.BuildPageDonationsUri(
            JustGivingClient.DefaultApiBaseUri,
            pageShortName,
            pageSize,
            pageCursor);
        string body = await this
            .SendJustGivingRequestAsync(workspaceId, accessToken, subscriptionKey, requestUri, tier, cancellationToken)
            .ConfigureAwait(false);
        JustGivingDonationsPage page = JustGivingJsonParser.ParseDonationsPage(body, pageShortName.Trim());
        IReadOnlyList<JustGivingDonation> donations = page.Donations ?? [];

        foreach (JustGivingDonation donation in donations)
        {
            await this.DispatchEventAsync(
                BuildCharityEvent(
                    workspaceId,
                    IntegrationProviderIds.JustGiving,
                    "core.stream.charity_donation",
                    donation.Id,
                    displayName: IntegrationWebhookHandlerHelpers.ResolveDisplayName(donation.DonorDisplayName, isAnonymous: false),
                    amount: donation.Amount,
                    currencyCode: CurrencyAmountHelper.NormalizeCurrencyCode(donation.CurrencyCode),
                    message: donation.Message,
                    itemName: null,
                    campaignId: pageShortName.Trim(),
                    occurredAtUtc: donation.DonationDateUtc ?? this._timeProvider.GetUtcNow().ToUniversalTime()),
                cancellationToken).ConfigureAwait(false);
        }

        return donations;
    }

    /// <inheritdoc/>
    public ValueTask RecordRealtimeStreamlabsCharityDonationAsync(
        Guid workspaceId,
        StreamlabsCharityDonation donation,
        CancellationToken cancellationToken = default)
    {
        EnsureValidWorkspaceId(workspaceId);
        ArgumentNullException.ThrowIfNull(donation);

        WorkspaceCharityState state = this.GetOrCreateState(workspaceId);
        lock (state.Gate)
        {
            state.StreamlabsCharityConfigured = true;
            _ = TryRecordStreamlabsCharityDonationIdsLocked(state, donation.CharityDonationId, donation.Id);
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public async ValueTask<StreamlabsCharityPollResult<IReadOnlyList<StreamlabsCharityPolledDonation>>> PollStreamlabsCharityTeamDonationsAsync(
        Guid workspaceId,
        string teamId,
        CancellationToken cancellationToken = default)
    {
        EnsureValidWorkspaceId(workspaceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(teamId);
        string relativePath = StreamlabsCharityPollingClient.BuildTeamSubResourceRelativePath(teamId, "donations");
        Uri baseUri = StreamlabsCharityPollingClient.ValidateBaseUri(StreamlabsCharityPollingClient.DefaultBaseUri);
        WorkspaceCharityState state = this.GetOrCreateState(workspaceId);
        DateTimeOffset now = this._timeProvider.GetUtcNow().ToUniversalTime();

        lock (state.Gate)
        {
            state.StreamlabsCharityConfigured = true;
            if (state.StreamlabsCharityLastPollByPath.TryGetValue(relativePath, out DateTimeOffset lastPoll))
            {
                TimeSpan elapsed = now - lastPoll;
                if (elapsed < StreamlabsCharityPollingClient.MinimumPollInterval)
                {
                    TimeSpan retryAfter = StreamlabsCharityPollingClient.MinimumPollInterval - elapsed;
                    return new(
                        Data: null,
                        StatusCode: 0,
                        IsSuccess: false,
                        IsEndpointUnavailable: state.StreamlabsCharityEndpointUnavailable,
                        FallbackToSocketOnly: state.StreamlabsCharityFallbackToSocketOnly,
                        IsThrottled: true,
                        ErrorMessage: $"Minimum Streamlabs Charity polling interval ({StreamlabsCharityPollingClient.MinimumPollInterval.TotalSeconds:0}s) has not elapsed. Retry after {retryAfter.TotalSeconds:0.#}s.");
                }
            }

            state.StreamlabsCharityLastPollByPath[relativePath] = now;
            state.StreamlabsCharityLastPollUtc = now;
        }

        ISafeExternalHttpClient httpClient = this.RequireSafeHttpClient();
        Uri requestUri = new(baseUri, relativePath);
        Dictionary<string, string> headers = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Accept"] = "application/json"
        };

        SafeExternalHttpResponse response = await httpClient
            .SendAsync(new(requestUri.ToString(), HttpMethod.Get, headers, WorkspaceId: workspaceId), cancellationToken)
            .ConfigureAwait(false);

        if (StreamlabsCharityPollingClient.IsUnavailableStatusCode(response.StatusCode))
        {
            string message = $"Streamlabs Charity endpoint returned HTTP {response.StatusCode}; falling back to socket-only mode.";
            lock (state.Gate)
            {
                state.StreamlabsCharityEndpointUnavailable = true;
                state.StreamlabsCharityFallbackToSocketOnly = true;
                state.StreamlabsCharityLastError = message;
            }

            return new(
                Data: null,
                StatusCode: response.StatusCode,
                IsSuccess: false,
                IsEndpointUnavailable: true,
                FallbackToSocketOnly: true,
                IsThrottled: false,
                ErrorMessage: message);
        }

        if (!response.IsSuccessStatusCode)
        {
            string message = $"Streamlabs Charity endpoint returned HTTP {response.StatusCode}.";
            lock (state.Gate)
            {
                state.StreamlabsCharityLastError = message;
            }

            return new(
                Data: null,
                StatusCode: response.StatusCode,
                IsSuccess: false,
                IsEndpointUnavailable: false,
                FallbackToSocketOnly: false,
                IsThrottled: false,
                ErrorMessage: message);
        }

        IReadOnlyList<StreamlabsCharityPolledDonation> polled = StreamlabsCharityJsonParser.ParseDonations(response.Body);
        List<StreamlabsCharityPolledDonation> novelDonations = [];

        lock (state.Gate)
        {
            state.StreamlabsCharityEndpointUnavailable = false;
            state.StreamlabsCharityFallbackToSocketOnly = false;
            state.StreamlabsCharityLastError = null;

            foreach (StreamlabsCharityPolledDonation donation in polled)
            {
                if (TryRecordStreamlabsCharityDonationIdsLocked(state, donation.CharityDonationId, donation.DonationId))
                {
                    novelDonations.Add(donation);
                }
                else
                {
                    state.StreamlabsCharityDedupCount++;
                }
            }
        }

        foreach (StreamlabsCharityPolledDonation donation in novelDonations)
        {
            string? externalId = !string.IsNullOrWhiteSpace(donation.CharityDonationId)
                ? donation.CharityDonationId
                : donation.DonationId;
            await this.DispatchEventAsync(
                BuildCharityEvent(
                    workspaceId,
                    IntegrationProviderIds.StreamlabsCharity,
                    "core.stream.charity_donation",
                    externalId,
                    displayName: IntegrationWebhookHandlerHelpers.ResolveDisplayName(donation.From, isAnonymous: false),
                    amount: donation.Amount,
                    currencyCode: CurrencyAmountHelper.NormalizeCurrencyCode(donation.CurrencyCode),
                    message: donation.Message,
                    itemName: null,
                    campaignId: teamId.Trim(),
                    occurredAtUtc: donation.CreatedAtUtc ?? now),
                cancellationToken).ConfigureAwait(false);
        }

        return new(
            Data: novelDonations,
            StatusCode: response.StatusCode,
            IsSuccess: true,
            IsEndpointUnavailable: false,
            FallbackToSocketOnly: false);
    }

    /// <inheritdoc/>
    public async ValueTask<CharityWorkspaceDiagnostics> GetDiagnosticsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        EnsureValidWorkspaceId(workspaceId);
        WorkspaceCharityState state = this.GetOrCreateState(workspaceId);

        bool isSocketConnected = false;
        bool isSharedWithTips = false;
        if (this._sharedSocketManager is not null)
        {
            IReadOnlyList<StreamlabsSocketConnectionDiagnostics> socketDiagnostics = await this._sharedSocketManager
                .GetDiagnosticsAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);
            isSocketConnected = socketDiagnostics.Any(static d => d.IsConnected && d.CharityEnabled);
            isSharedWithTips = socketDiagnostics.Any(static d => d.IsSharedWithCharity);
        }

        lock (state.Gate)
        {
            state.JustGivingGovernor ??= new JustGivingQuotaGovernor(JustGivingApiTiers.Free, this._timeProvider);
            DonorDriveDiagnostics donorDrive = new(
                IsConfigured: state.DonorDriveTenantBaseUri is not null,
                TenantBaseUri: state.DonorDriveTenantBaseUri,
                MinimumPollInterval: DonorDriveClient.MinimumPollInterval,
                TotalPolls: state.DonorDriveTotalPolls,
                NotModified304Hits: state.DonorDriveNotModified304Hits,
                LastETag: state.DonorDriveLastETag,
                LastPollUtc: state.DonorDriveLastPollUtc);

            StreamlabsCharityDiagnostics streamlabsCharity = new(
                IsConfigured: state.StreamlabsCharityConfigured || isSocketConnected,
                IsSharedSocketConnected: isSocketConnected,
                IsSharedWithTips: isSharedWithTips,
                IsEndpointUnavailable: state.StreamlabsCharityEndpointUnavailable,
                FallbackToSocketOnly: state.StreamlabsCharityFallbackToSocketOnly,
                MinimumPollInterval: StreamlabsCharityPollingClient.MinimumPollInterval,
                DeduplicatedDonationsCount: state.StreamlabsCharityDedupCount,
                LastPollUtc: state.StreamlabsCharityLastPollUtc,
                LastError: state.StreamlabsCharityLastError);

            return new(
                workspaceId,
                donorDrive,
                state.JustGivingGovernor.GetSnapshot(),
                streamlabsCharity);
        }
    }

    /// <summary>
    /// Executes a validated conditional DonorDrive poll via <see cref="ISafeExternalHttpClient"/>.
    /// </summary>
    /// <typeparam name="T">The parsed response type.</typeparam>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="relativePath">The relative DonorDrive API path.</param>
    /// <param name="tenantUrlOverride">Optional tenant URL validated before dispatch.</param>
    /// <param name="parser">Parser converting a <c>200 OK</c> JSON body into <typeparamref name="T"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The conditional poll result.</returns>
    private async ValueTask<DonorDrivePollResult<T>> PollDonorDriveCoreAsync<T>(
        Guid workspaceId,
        string relativePath,
        string? tenantUrlOverride,
        Func<string, T> parser,
        CancellationToken cancellationToken)
    {
        EnsureValidWorkspaceId(workspaceId);
        Uri baseUri = await this.ResolveValidatedDonorDriveTenantAsync(workspaceId, tenantUrlOverride, cancellationToken).ConfigureAwait(false);
        WorkspaceCharityState state = this.GetOrCreateState(workspaceId);
        string slotKey = $"{baseUri.Authority.ToUpperInvariant()}|{relativePath}";
        DateTimeOffset now = this._timeProvider.GetUtcNow().ToUniversalTime();
        string? priorETag;

        lock (state.Gate)
        {
            if (state.DonorDriveLastPollBySlot.TryGetValue(slotKey, out DateTimeOffset lastPoll))
            {
                TimeSpan elapsed = now - lastPoll;
                if (elapsed < DonorDriveClient.MinimumPollInterval)
                {
                    TimeSpan retryAfter = DonorDriveClient.MinimumPollInterval - elapsed;
                    throw new InvalidOperationException(
                        $"DonorDrive minimum polling interval of {DonorDriveClient.MinimumPollInterval.TotalSeconds:0} seconds has not elapsed for '{relativePath}'. Retry after {retryAfter.TotalSeconds:0.#}s.");
                }
            }

            state.DonorDriveTenantBaseUri = baseUri;
            state.DonorDriveLastPollBySlot[slotKey] = now;
            state.DonorDriveLastPollUtc = now;
            state.DonorDriveTotalPolls++;
            _ = state.DonorDriveETags.TryGetValue(slotKey, out priorETag);
        }

        ISafeExternalHttpClient httpClient = this.RequireSafeHttpClient();
        Uri requestUri = new(baseUri, relativePath);
        Dictionary<string, string> headers = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Accept"] = "application/json"
        };

        SafeExternalHttpResponse response = await httpClient
            .SendAsync(
                new(
                    requestUri.ToString(),
                    HttpMethod.Get,
                    headers,
                    WorkspaceId: workspaceId,
                    IfNoneMatch: priorETag),
                cancellationToken)
            .ConfigureAwait(false);

        string? responseETag = TryGetResponseHeader(response.Headers, "ETag");
        if (response.StatusCode == (int)HttpStatusCode.NotModified)
        {
            string? effectiveETag = responseETag ?? priorETag;
            lock (state.Gate)
            {
                state.DonorDriveNotModified304Hits++;
                if (!string.IsNullOrWhiteSpace(effectiveETag))
                {
                    state.DonorDriveETags[slotKey] = effectiveETag;
                    state.DonorDriveLastETag = effectiveETag;
                }
            }

            return new(IsNotModified: true, ETag: effectiveETag, Data: default);
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"DonorDrive endpoint returned HTTP {response.StatusCode}.", inner: null, (HttpStatusCode)response.StatusCode);
        }

        if (!string.IsNullOrWhiteSpace(responseETag))
        {
            lock (state.Gate)
            {
                state.DonorDriveETags[slotKey] = responseETag;
                state.DonorDriveLastETag = responseETag;
            }
        }

        return new(IsNotModified: false, ETag: responseETag, Data: parser(response.Body));
    }

    /// <summary>
    /// Executes a quota-governed JustGiving Blackbaud SKY API request via <see cref="ISafeExternalHttpClient"/>.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="accessToken">Optional bearer access token.</param>
    /// <param name="subscriptionKey">The mandatory <c>Bb-Api-Subscription-Key</c>.</param>
    /// <param name="requestUri">The target SKY API URI.</param>
    /// <param name="tier">The Blackbaud subscription tier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The raw JSON response body.</returns>
    private async ValueTask<string> SendJustGivingRequestAsync(
        Guid workspaceId,
        string? accessToken,
        string subscriptionKey,
        Uri requestUri,
        JustGivingApiTiers tier,
        CancellationToken cancellationToken)
    {
        WorkspaceCharityState state = this.GetOrCreateState(workspaceId);
        JustGivingQuotaGovernor governor;
        lock (state.Gate)
        {
            if (state.JustGivingGovernor is null || state.JustGivingGovernor.Tier != tier)
            {
                state.JustGivingGovernor = new JustGivingQuotaGovernor(tier, this._timeProvider);
            }

            governor = state.JustGivingGovernor;
        }

        if (!governor.TryAcquire(out string? blockReason, out _))
        {
            throw new InvalidOperationException(blockReason ?? "JustGiving request blocked by quota governor.");
        }

        ISafeExternalHttpClient httpClient = this.RequireSafeHttpClient();
        Dictionary<string, string> headers = new(StringComparer.OrdinalIgnoreCase)
        {
            [JustGivingClient.SubscriptionKeyHeader] = subscriptionKey.Trim(),
            ["Accept"] = "application/json"
        };
        if (!string.IsNullOrWhiteSpace(accessToken))
        {
            headers["Authorization"] = $"Bearer {accessToken.Trim()}";
        }

        SafeExternalHttpResponse response = await httpClient
            .SendAsync(new(requestUri.ToString(), HttpMethod.Get, headers, WorkspaceId: workspaceId), cancellationToken)
            .ConfigureAwait(false);

        if (response.StatusCode == (int)HttpStatusCode.TooManyRequests)
        {
            governor.RecordRateLimited(TryGetResponseHeader(response.Headers, "Retry-After"));
            throw new HttpRequestException("JustGiving API returned 429 Too Many Requests.", inner: null, HttpStatusCode.TooManyRequests);
        }

        if (response.StatusCode == (int)HttpStatusCode.Forbidden)
        {
            governor.RecordQuotaForbidden();
            throw new HttpRequestException("JustGiving API returned 403 Forbidden; polling halted until 00:00 UTC reset.", inner: null, HttpStatusCode.Forbidden);
        }

        return !response.IsSuccessStatusCode
            ? throw new HttpRequestException($"JustGiving API returned HTTP {response.StatusCode}.", inner: null, (HttpStatusCode)response.StatusCode)
            : response.Body;
    }

    /// <summary>
    /// Resolves and re-validates the configured or overridden DonorDrive HTTPS tenant base URI at request time.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="tenantUrlOverride">Optional explicit tenant URL override.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The validated HTTPS tenant base URI.</returns>
    [SuppressMessage("Usage", "CA2234:Pass system uri objects instead of strings", Justification = "Validates raw stored or overridden URL strings that may be syntactically invalid URIs.")]
    private async ValueTask<Uri> ResolveValidatedDonorDriveTenantAsync(
        Guid workspaceId,
        string? tenantUrlOverride,
        CancellationToken cancellationToken)
    {
        string? rawUrl = tenantUrlOverride;
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            rawUrl = await this._keyValueStore
                .GetStringAsync(
                    workspaceId,
                    ConfigTableName,
                    IntegrationProviderIds.DonorDrive,
                    DonorDriveTenantUrlVariable,
                    defaultValue: null,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        return !DonorDriveTenantPresets.ValidateTenantHost(rawUrl, out Uri? normalizedBaseUri, out string? errorMessage)
            || normalizedBaseUri is null
            ? throw new ArgumentException(errorMessage ?? "DonorDrive tenant URL is invalid or not configured.", nameof(tenantUrlOverride))
            : normalizedBaseUri;
    }

    /// <summary>
    /// Dispatches normalized DonorDrive donation events to <see cref="IPlatformEventCoordinator"/>.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="donations">The parsed donation list.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    private async ValueTask DispatchDonorDriveDonationsAsync(
        Guid workspaceId,
        IReadOnlyList<DonorDriveDonation> donations,
        CancellationToken cancellationToken)
    {
        DateTimeOffset now = this._timeProvider.GetUtcNow().ToUniversalTime();
        foreach (DonorDriveDonation donation in donations)
        {
            string? campaignId = (donation.ParticipantId ?? donation.TeamId ?? donation.EventId)?.ToString(CultureInfo.InvariantCulture);
            await this.DispatchEventAsync(
                BuildCharityEvent(
                    workspaceId,
                    IntegrationProviderIds.DonorDrive,
                    "core.stream.charity_donation",
                    donation.DonationId,
                    displayName: IntegrationWebhookHandlerHelpers.ResolveDisplayName(donation.DisplayName, isAnonymous: false),
                    amount: donation.Amount,
                    currencyCode: CurrencyAmountHelper.DefaultCurrencyCode,
                    message: donation.Message,
                    itemName: null,
                    campaignId: campaignId,
                    occurredAtUtc: donation.CreatedDateUtc ?? now),
                cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Forwards a normalized charity event to <see cref="IPlatformEventCoordinator"/> when registered.
    /// </summary>
    /// <param name="platformEvent">The normalized event payload.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    private async ValueTask DispatchEventAsync(NormalizedPlatformEvent platformEvent, CancellationToken cancellationToken)
    {
        IPlatformEventCoordinator? coordinator = this._eventCoordinator
            ?? this._serviceProvider?.GetService<IPlatformEventCoordinator>();
        if (coordinator is null)
        {
            LogMissingCoordinator(this._logger, platformEvent.WorkspaceId, platformEvent.PlatformId, platformEvent.EventType);
            return;
        }

        _ = await coordinator.ProcessEventAsync(platformEvent, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Resolves <see cref="ISafeExternalHttpClient"/> or throws when unconfigured.
    /// </summary>
    /// <returns>The SSRF-hardened external HTTP client.</returns>
    private ISafeExternalHttpClient RequireSafeHttpClient() =>
        this._safeHttpClient
        ?? this._serviceProvider?.GetService<ISafeExternalHttpClient>()
        ?? throw new InvalidOperationException("ISafeExternalHttpClient is not registered in the service container.");

    /// <summary>
    /// Returns or creates the mutable charity state bucket for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <returns>The workspace state object.</returns>
    private WorkspaceCharityState GetOrCreateState(Guid workspaceId) =>
        this._states.GetOrAdd(workspaceId, static _ => new WorkspaceCharityState());

    /// <summary>
    /// Records Streamlabs Charity donation deduplication keys (<c>charityDonationId</c> and <c>donationId</c>)
    /// while holding <see cref="WorkspaceCharityState.Gate"/>.
    /// </summary>
    /// <param name="state">The workspace charity state.</param>
    /// <param name="charityDonationId">Optional Streamlabs Charity donation identifier.</param>
    /// <param name="donationId">Optional fallback donation identifier.</param>
    /// <returns><see langword="true"/> when the donation is novel; <see langword="false"/> when already seen.</returns>
    private static bool TryRecordStreamlabsCharityDonationIdsLocked(
        WorkspaceCharityState state,
        string? charityDonationId,
        string? donationId)
    {
        string? primaryKey = !string.IsNullOrWhiteSpace(charityDonationId)
            ? $"charity:{charityDonationId.Trim()}"
            : null;
        string? secondaryKey = !string.IsNullOrWhiteSpace(donationId)
            ? $"id:{donationId.Trim()}"
            : null;

        if (primaryKey is null && secondaryKey is null)
        {
            return true;
        }

        bool alreadySeen = (primaryKey is not null && state.SeenStreamlabsCharityIds.Contains(primaryKey))
            || (secondaryKey is not null && state.SeenStreamlabsCharityIds.Contains(secondaryKey));

        if (primaryKey is not null)
        {
            RecordBoundedKey(state, primaryKey);
        }

        if (secondaryKey is not null)
        {
            RecordBoundedKey(state, secondaryKey);
        }

        return !alreadySeen;
    }

    /// <summary>
    /// Inserts a deduplication key into the workspace's bounded FIFO set.
    /// </summary>
    /// <param name="state">The workspace state.</param>
    /// <param name="key">The normalized dedup key.</param>
    private static void RecordBoundedKey(WorkspaceCharityState state, string key)
    {
        if (!state.SeenStreamlabsCharityIds.Add(key))
        {
            return;
        }

        state.SeenStreamlabsCharityOrder.Enqueue(key);
        while (state.SeenStreamlabsCharityOrder.Count > _maxDedupCacheSize)
        {
            string evicted = state.SeenStreamlabsCharityOrder.Dequeue();
            _ = state.SeenStreamlabsCharityIds.Remove(evicted);
        }
    }

    /// <summary>
    /// Builds a normalized charity <see cref="NormalizedPlatformEvent"/> with standardized metadata.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="providerId">The canonical provider identifier.</param>
    /// <param name="eventType">The normalized charity event type.</param>
    /// <param name="externalId">Optional external entity identifier.</param>
    /// <param name="displayName">The actor or item display name.</param>
    /// <param name="amount">Optional decimal monetary amount.</param>
    /// <param name="currencyCode">Normalized ISO-4217 currency code.</param>
    /// <param name="message">Optional supporter message.</param>
    /// <param name="itemName">Optional reward, milestone, or poll name.</param>
    /// <param name="campaignId">Optional campaign identifier.</param>
    /// <param name="occurredAtUtc">Event UTC timestamp.</param>
    /// <param name="extraMetadata">Optional additional metadata entries.</param>
    /// <returns>The constructed <see cref="NormalizedPlatformEvent"/>.</returns>
    private static NormalizedPlatformEvent BuildCharityEvent(
        Guid workspaceId,
        string providerId,
        string eventType,
        string? externalId,
        string displayName,
        decimal? amount,
        string currencyCode,
        string? message,
        string? itemName,
        string? campaignId,
        DateTimeOffset occurredAtUtc,
        IReadOnlyDictionary<string, string>? extraMetadata = null)
    {
        Dictionary<string, string> metadata = IntegrationWebhookHandlerHelpers.CreateBaseMetadata(
            providerId,
            externalId,
            displayName,
            amount,
            amountMinorUnits: null,
            currencyCode,
            message,
            itemName,
            tierName: null,
            isAnonymous: false,
            isTest: false,
            occurredAtUtc);
        metadata[IntegrationMetadataKeys.Area] = IntegrationArea.Charity.ToString();

        if (!string.IsNullOrWhiteSpace(campaignId))
        {
            metadata[IntegrationMetadataKeys.CampaignId] = campaignId.Trim();
        }

        if (extraMetadata is not null)
        {
            foreach (KeyValuePair<string, string> entry in extraMetadata)
            {
                metadata[entry.Key] = entry.Value;
            }
        }

        return new(
            WorkspaceId: workspaceId,
            PlatformId: providerId,
            PlatformOrigin: PlatformEventOrigin.Primary,
            ChannelId: providerId,
            ChannelLogin: providerId,
            MessageId: IntegrationWebhookHandlerHelpers.BuildMessageId(providerId, eventType, externalId),
            EventType: eventType,
            ActorDisplayName: displayName,
            ViewerMessageText: message,
            OccurredAtUtc: occurredAtUtc.ToUniversalTime(),
            Metadata: metadata);
    }

    /// <summary>
    /// Performs a case-insensitive header lookup on a <see cref="SafeExternalHttpResponse"/> header dictionary.
    /// </summary>
    /// <param name="headers">The response headers dictionary.</param>
    /// <param name="headerName">The header name to locate.</param>
    /// <returns>The first non-whitespace value, or <see langword="null"/>.</returns>
    private static string? TryGetResponseHeader(IReadOnlyDictionary<string, IReadOnlyList<string>> headers, string headerName)
    {
        foreach (KeyValuePair<string, IReadOnlyList<string>> pair in headers)
        {
            if (string.Equals(pair.Key, headerName, StringComparison.OrdinalIgnoreCase) && pair.Value.Count > 0)
            {
                string? value = pair.Value[0];
                if (!string.IsNullOrWhiteSpace(value))
                {
                    return value;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Ensures <paramref name="workspaceId"/> is non-empty.
    /// </summary>
    /// <param name="workspaceId">The candidate workspace identifier.</param>
    private static void EnsureValidWorkspaceId(Guid workspaceId)
    {
        if (workspaceId == Guid.Empty)
        {
            throw new ArgumentException("Workspace ID must not be empty.", nameof(workspaceId));
        }
    }

    /// <summary>
    /// Logs a warning when no <see cref="IPlatformEventCoordinator"/> is registered.
    /// </summary>
    /// <param name="logger">The target logger.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The charity provider identifier.</param>
    /// <param name="eventType">The normalized event type.</param>
    [LoggerMessage(
        EventId = 13,
        Level = LogLevel.Warning,
        Message = "No IPlatformEventCoordinator is registered; dropping charity event for workspace {WorkspaceId} ({PlatformId}/{EventType}).")]
    private static partial void LogMissingCoordinator(ILogger logger, Guid workspaceId, string platformId, string eventType);
}
