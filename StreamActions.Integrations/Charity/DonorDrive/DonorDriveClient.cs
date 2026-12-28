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

using StreamActions.Common.Attributes;
using System.Net;
using System.Net.Http.Headers;

namespace StreamActions.Integrations.Charity.DonorDrive;

/// <summary>
/// Polling client for the DonorDrive Public API supporting curated and custom HTTPS tenants,
/// conditional <c>If-None-Match</c> / <c>304 Not Modified</c> handling, and a strict 15-second minimum polling interval.
/// </summary>
[DocParser("DonorDrive Public API", 295, "https://raw.githubusercontent.com/DonorDrive/PublicAPI/master/overview.md", "donordrive/DonorDriveParser")]
[DocParser("DonorDrive Public API Participants", 295, "https://raw.githubusercontent.com/DonorDrive/PublicAPI/master/resources/participants.md", "donordrive/DonorDriveParser")]
[DocParser("DonorDrive Public API Donations", 295, "https://raw.githubusercontent.com/DonorDrive/PublicAPI/master/resources/donations.md", "donordrive/DonorDriveParser")]
[DocParser("DonorDrive Public API Incentives", 295, "https://raw.githubusercontent.com/DonorDrive/PublicAPI/master/resources/incentives.md", "donordrive/DonorDriveParser")]
[DocParser("DonorDrive Public API Milestones", 295, "https://raw.githubusercontent.com/DonorDrive/PublicAPI/master/resources/milestones.md", "donordrive/DonorDriveParser")]
[DocParser("DonorDrive Public API Donors", 295, "https://raw.githubusercontent.com/DonorDrive/PublicAPI/master/resources/donors.md", "donordrive/DonorDriveParser")]
[DocParser("DonorDrive Public API Teams", 295, "https://raw.githubusercontent.com/DonorDrive/PublicAPI/master/resources/teams.md", "donordrive/DonorDriveParser")]
[DocParser("DonorDrive Public API Events", 295, "https://raw.githubusercontent.com/DonorDrive/PublicAPI/master/resources/events.md", "donordrive/DonorDriveParser")]
public sealed class DonorDriveClient
{
    /// <summary>
    /// Gets the strict minimum polling interval enforced per tenant and entity.
    /// </summary>
    public static readonly TimeSpan MinimumPollInterval = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Caller-owned HTTP client used for outgoing requests.
    /// </summary>
    private readonly HttpClient _httpClient;

    /// <summary>
    /// Clock used to enforce <see cref="MinimumPollInterval"/>.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Synchronizes access to <see cref="_lastPollTimestamps"/>.
    /// </summary>
    private readonly Lock _pollLock = new();

    /// <summary>
    /// Tracks the last poll UTC timestamp per normalized <c>(host, relativePath)</c> key.
    /// </summary>
    private readonly Dictionary<string, DateTimeOffset> _lastPollTimestamps = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Whether loopback URIs are permitted (restricted strictly to internal offline tests).
    /// </summary>
    private readonly bool _allowLoopbackForTesting;

    /// <summary>
    /// Initializes a new instance of the <see cref="DonorDriveClient"/> class.
    /// </summary>
    /// <param name="httpClient">The HTTP client instance used for outbound requests.</param>
    /// <param name="timeProvider">Optional clock instance; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="httpClient"/> is <see langword="null"/>.</exception>
    public DonorDriveClient(HttpClient httpClient, TimeProvider? timeProvider = null)
        : this(httpClient, timeProvider, allowLoopbackForTesting: false)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DonorDriveClient"/> class with an optional loopback bypass for offline tests.
    /// </summary>
    /// <param name="httpClient">The HTTP client instance used for outbound requests.</param>
    /// <param name="timeProvider">Optional clock instance; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="allowLoopbackForTesting">When <see langword="true"/>, allows local loopback hosts during unit tests.</param>
    internal DonorDriveClient(
        HttpClient httpClient,
        TimeProvider? timeProvider,
        bool allowLoopbackForTesting)
    {
        ArgumentNullException.ThrowIfNull(httpClient);

        this._httpClient = httpClient;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._allowLoopbackForTesting = allowLoopbackForTesting;
    }

    /// <summary>
    /// Attempts to reserve a polling slot for <paramref name="tenantBaseUri"/> and <paramref name="entityKey"/>
    /// enforcing <see cref="MinimumPollInterval"/>.
    /// </summary>
    /// <param name="tenantBaseUri">The validated DonorDrive tenant base URI.</param>
    /// <param name="entityKey">The relative entity path key.</param>
    /// <param name="retryAfter">When denied, contains the remaining cooldown duration.</param>
    /// <returns><see langword="true"/> when the poll may proceed; otherwise <see langword="false"/>.</returns>
    public bool TryReservePollSlot(Uri tenantBaseUri, string entityKey, out TimeSpan retryAfter)
    {
        ArgumentNullException.ThrowIfNull(tenantBaseUri);
        ArgumentException.ThrowIfNullOrWhiteSpace(entityKey);

        string slotKey = $"{tenantBaseUri.Authority.ToUpperInvariant()}|{entityKey.Trim()}";
        DateTimeOffset now = this._timeProvider.GetUtcNow();

        lock (this._pollLock)
        {
            if (this._lastPollTimestamps.TryGetValue(slotKey, out DateTimeOffset lastPoll))
            {
                TimeSpan elapsed = now - lastPoll;
                if (elapsed < MinimumPollInterval)
                {
                    retryAfter = MinimumPollInterval - elapsed;
                    return false;
                }
            }

            this._lastPollTimestamps[slotKey] = now;
            retryAfter = TimeSpan.Zero;
            return true;
        }
    }

    /// <summary>
    /// Polls <c>GET /api/participants/{participantId}</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c> with participant JSON, <c>304 Not Modified</c> when <paramref name="etag"/>
    /// matches the server representation, <c>404 Not Found</c> for unknown participant IDs, <c>429 Too Many Requests</c> when throttled,
    /// and <c>5xx</c> for transient server failures.
    /// </para>
    /// </remarks>
    /// <param name="tenantBaseUri">The curated or custom HTTPS DonorDrive tenant base URI.</param>
    /// <param name="participantId">The positive numeric participant identifier.</param>
    /// <param name="etag">Optional prior <c>ETag</c> sent in <c>If-None-Match</c>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="DonorDrivePollResult{T}"/> containing the parsed participant or a <c>304</c> result.</returns>
    public Task<DonorDrivePollResult<DonorDriveParticipant>> GetParticipantAsync(
        Uri tenantBaseUri,
        long participantId,
        string? etag = null,
        CancellationToken cancellationToken = default) =>
        this.PollAsync(
            tenantBaseUri,
            BuildParticipantRelativePath(participantId),
            etag,
            DonorDriveJsonParser.ParseParticipant,
            cancellationToken);

    /// <summary>
    /// Polls <c>GET /api/participants/{participantId}/donations</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c>, <c>304 Not Modified</c>, <c>404 Not Found</c>,
    /// <c>429 Too Many Requests</c>, and <c>5xx</c>.
    /// </para>
    /// </remarks>
    /// <param name="tenantBaseUri">The DonorDrive tenant base URI.</param>
    /// <param name="participantId">The positive numeric participant identifier.</param>
    /// <param name="etag">Optional prior <c>ETag</c> sent in <c>If-None-Match</c>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="DonorDrivePollResult{T}"/> containing the parsed donations or a <c>304</c> result.</returns>
    public Task<DonorDrivePollResult<IReadOnlyList<DonorDriveDonation>>> GetParticipantDonationsAsync(
        Uri tenantBaseUri,
        long participantId,
        string? etag = null,
        CancellationToken cancellationToken = default) =>
        this.PollAsync(
            tenantBaseUri,
            BuildParticipantDonationsRelativePath(participantId),
            etag,
            DonorDriveJsonParser.ParseDonations,
            cancellationToken);

    /// <summary>
    /// Polls <c>GET /api/participants/{participantId}/incentives</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c>, <c>304 Not Modified</c>, <c>404 Not Found</c>,
    /// <c>429 Too Many Requests</c>, and <c>5xx</c>.
    /// </para>
    /// </remarks>
    /// <param name="tenantBaseUri">The DonorDrive tenant base URI.</param>
    /// <param name="participantId">The positive numeric participant identifier.</param>
    /// <param name="etag">Optional prior <c>ETag</c> sent in <c>If-None-Match</c>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="DonorDrivePollResult{T}"/> containing the parsed incentives or a <c>304</c> result.</returns>
    public Task<DonorDrivePollResult<IReadOnlyList<DonorDriveIncentive>>> GetParticipantIncentivesAsync(
        Uri tenantBaseUri,
        long participantId,
        string? etag = null,
        CancellationToken cancellationToken = default) =>
        this.PollAsync(
            tenantBaseUri,
            BuildParticipantIncentivesRelativePath(participantId),
            etag,
            DonorDriveJsonParser.ParseIncentives,
            cancellationToken);

    /// <summary>
    /// Polls <c>GET /api/participants/{participantId}/milestones</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c>, <c>304 Not Modified</c>, <c>404 Not Found</c>,
    /// <c>429 Too Many Requests</c>, and <c>5xx</c>.
    /// </para>
    /// </remarks>
    /// <param name="tenantBaseUri">The DonorDrive tenant base URI.</param>
    /// <param name="participantId">The positive numeric participant identifier.</param>
    /// <param name="etag">Optional prior <c>ETag</c> sent in <c>If-None-Match</c>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="DonorDrivePollResult{T}"/> containing the parsed milestones or a <c>304</c> result.</returns>
    public Task<DonorDrivePollResult<IReadOnlyList<DonorDriveMilestone>>> GetParticipantMilestonesAsync(
        Uri tenantBaseUri,
        long participantId,
        string? etag = null,
        CancellationToken cancellationToken = default) =>
        this.PollAsync(
            tenantBaseUri,
            BuildParticipantMilestonesRelativePath(participantId),
            etag,
            DonorDriveJsonParser.ParseMilestones,
            cancellationToken);

    /// <summary>
    /// Polls <c>GET /api/participants/{participantId}/donors</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c>, <c>304 Not Modified</c>, <c>404 Not Found</c>,
    /// <c>429 Too Many Requests</c>, and <c>5xx</c>.
    /// </para>
    /// </remarks>
    /// <param name="tenantBaseUri">The DonorDrive tenant base URI.</param>
    /// <param name="participantId">The positive numeric participant identifier.</param>
    /// <param name="etag">Optional prior <c>ETag</c> sent in <c>If-None-Match</c>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="DonorDrivePollResult{T}"/> containing the parsed donors or a <c>304</c> result.</returns>
    public Task<DonorDrivePollResult<IReadOnlyList<DonorDriveDonor>>> GetParticipantDonorsAsync(
        Uri tenantBaseUri,
        long participantId,
        string? etag = null,
        CancellationToken cancellationToken = default) =>
        this.PollAsync(
            tenantBaseUri,
            BuildParticipantDonorsRelativePath(participantId),
            etag,
            DonorDriveJsonParser.ParseDonors,
            cancellationToken);

    /// <summary>
    /// Polls <c>GET /api/teams/{teamId}/donations</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c>, <c>304 Not Modified</c>, <c>404 Not Found</c>,
    /// <c>429 Too Many Requests</c>, and <c>5xx</c>.
    /// </para>
    /// </remarks>
    /// <param name="tenantBaseUri">The DonorDrive tenant base URI.</param>
    /// <param name="teamId">The positive numeric team identifier.</param>
    /// <param name="etag">Optional prior <c>ETag</c> sent in <c>If-None-Match</c>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="DonorDrivePollResult{T}"/> containing the parsed team donations or a <c>304</c> result.</returns>
    public Task<DonorDrivePollResult<IReadOnlyList<DonorDriveDonation>>> GetTeamDonationsAsync(
        Uri tenantBaseUri,
        long teamId,
        string? etag = null,
        CancellationToken cancellationToken = default) =>
        this.PollAsync(
            tenantBaseUri,
            BuildTeamDonationsRelativePath(teamId),
            etag,
            DonorDriveJsonParser.ParseDonations,
            cancellationToken);

    /// <summary>
    /// Polls <c>GET /api/events/{eventId}/donations</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c>, <c>304 Not Modified</c>, <c>404 Not Found</c>,
    /// <c>429 Too Many Requests</c>, and <c>5xx</c>.
    /// </para>
    /// </remarks>
    /// <param name="tenantBaseUri">The DonorDrive tenant base URI.</param>
    /// <param name="eventId">The positive numeric event identifier.</param>
    /// <param name="etag">Optional prior <c>ETag</c> sent in <c>If-None-Match</c>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="DonorDrivePollResult{T}"/> containing the parsed event donations or a <c>304</c> result.</returns>
    public Task<DonorDrivePollResult<IReadOnlyList<DonorDriveDonation>>> GetEventDonationsAsync(
        Uri tenantBaseUri,
        long eventId,
        string? etag = null,
        CancellationToken cancellationToken = default) =>
        this.PollAsync(
            tenantBaseUri,
            BuildEventDonationsRelativePath(eventId),
            etag,
            DonorDriveJsonParser.ParseDonations,
            cancellationToken);

    /// <summary>
    /// Builds the relative path for a participant summary request.
    /// </summary>
    /// <param name="participantId">The positive participant identifier.</param>
    /// <returns>The relative API path.</returns>
    internal static string BuildParticipantRelativePath(long participantId)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(participantId);
        return $"api/participants/{participantId}";
    }

    /// <summary>
    /// Builds the relative path for participant donations.
    /// </summary>
    /// <param name="participantId">The positive participant identifier.</param>
    /// <returns>The relative API path.</returns>
    internal static string BuildParticipantDonationsRelativePath(long participantId)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(participantId);
        return $"api/participants/{participantId}/donations";
    }

    /// <summary>
    /// Builds the relative path for participant incentives.
    /// </summary>
    /// <param name="participantId">The positive participant identifier.</param>
    /// <returns>The relative API path.</returns>
    internal static string BuildParticipantIncentivesRelativePath(long participantId)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(participantId);
        return $"api/participants/{participantId}/incentives";
    }

    /// <summary>
    /// Builds the relative path for participant milestones.
    /// </summary>
    /// <param name="participantId">The positive participant identifier.</param>
    /// <returns>The relative API path.</returns>
    internal static string BuildParticipantMilestonesRelativePath(long participantId)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(participantId);
        return $"api/participants/{participantId}/milestones";
    }

    /// <summary>
    /// Builds the relative path for participant donors.
    /// </summary>
    /// <param name="participantId">The positive participant identifier.</param>
    /// <returns>The relative API path.</returns>
    internal static string BuildParticipantDonorsRelativePath(long participantId)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(participantId);
        return $"api/participants/{participantId}/donors";
    }

    /// <summary>
    /// Builds the relative path for team donations.
    /// </summary>
    /// <param name="teamId">The positive team identifier.</param>
    /// <returns>The relative API path.</returns>
    internal static string BuildTeamDonationsRelativePath(long teamId)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(teamId);
        return $"api/teams/{teamId}/donations";
    }

    /// <summary>
    /// Builds the relative path for event donations.
    /// </summary>
    /// <param name="eventId">The positive event identifier.</param>
    /// <returns>The relative API path.</returns>
    internal static string BuildEventDonationsRelativePath(long eventId)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(eventId);
        return $"api/events/{eventId}/donations";
    }

    /// <summary>
    /// Executes a validated conditional GET request against a DonorDrive tenant endpoint.
    /// </summary>
    /// <typeparam name="T">The parsed response type.</typeparam>
    /// <param name="tenantBaseUri">The tenant base URI.</param>
    /// <param name="relativePath">The relative DonorDrive API path.</param>
    /// <param name="etag">Optional prior <c>ETag</c> value.</param>
    /// <param name="parser">Parser converting a <c>200 OK</c> JSON body into <typeparamref name="T"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The conditional poll result.</returns>
    private async Task<DonorDrivePollResult<T>> PollAsync<T>(
        Uri tenantBaseUri,
        string relativePath,
        string? etag,
        Func<string, T> parser,
        CancellationToken cancellationToken)
    {
        Uri normalizedBase = this.ValidateBaseUri(tenantBaseUri);
        if (!this.TryReservePollSlot(normalizedBase, relativePath, out TimeSpan retryAfter))
        {
            throw new InvalidOperationException(
                $"DonorDrive minimum polling interval of {MinimumPollInterval.TotalSeconds:0} seconds has not elapsed for '{relativePath}'. Retry after {retryAfter.TotalSeconds:0.#}s.");
        }

        Uri requestUri = new(normalizedBase, relativePath);
        using HttpRequestMessage request = new(HttpMethod.Get, requestUri);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (!string.IsNullOrWhiteSpace(etag))
        {
            _ = request.Headers.TryAddWithoutValidation("If-None-Match", etag.Trim());
        }

        using HttpResponseMessage response = await this._httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        string? responseETag = response.Headers.ETag?.ToString();
        if (responseETag is null && response.Headers.TryGetValues("ETag", out IEnumerable<string>? etagValues))
        {
            responseETag = etagValues.FirstOrDefault();
        }

        if (response.StatusCode == HttpStatusCode.NotModified)
        {
            return new(IsNotModified: true, ETag: responseETag ?? etag, Data: default);
        }

        _ = response.EnsureSuccessStatusCode();
        string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return new(IsNotModified: false, ETag: responseETag, Data: parser(body));
    }

    /// <summary>
    /// Validates the tenant base URI, enforcing HTTPS non-local hosts in production.
    /// </summary>
    /// <param name="tenantBaseUri">The candidate tenant base URI.</param>
    /// <returns>The normalized base URI ending with <c>'/'</c>.</returns>
    private Uri ValidateBaseUri(Uri tenantBaseUri)
    {
        ArgumentNullException.ThrowIfNull(tenantBaseUri);

        if (this._allowLoopbackForTesting && tenantBaseUri.IsAbsoluteUri && tenantBaseUri.IsLoopback)
        {
            string text = tenantBaseUri.ToString();
            return text.EndsWith('/') ? tenantBaseUri : new Uri(text + "/");
        }

        return !DonorDriveTenantPresets.ValidateTenantHost(tenantBaseUri, out Uri? normalized, out string? errorMessage)
            || normalized is null
            ? throw new ArgumentException(errorMessage ?? "Invalid DonorDrive tenant base URI.", nameof(tenantBaseUri))
            : normalized;
    }
}
