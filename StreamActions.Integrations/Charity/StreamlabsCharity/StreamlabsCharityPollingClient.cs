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
using System.Text.RegularExpressions;

namespace StreamActions.Integrations.Charity.StreamlabsCharity;

/// <summary>
/// Optional best-effort cookie-free polling client strictly allowlisted to <c>https://streamlabscharity.com</c>.
/// Enforces a conservative 30-second minimum polling interval and degrades gracefully to socket-only mode
/// on <c>404</c>, <c>410</c>, or <c>5xx</c> responses without throwing.
/// </summary>
[DocParser("Streamlabs Charity API", 286, "https://dev.streamlabs.com/llms.txt", "streamlabs/StreamlabsParser")]
public sealed partial class StreamlabsCharityPollingClient
{
    /// <summary>
    /// Sole allowlisted production host name for Streamlabs Charity polling requests.
    /// </summary>
    public const string AllowedHost = "streamlabscharity.com";

    /// <summary>
    /// Gets the canonical Streamlabs Charity base URI.
    /// </summary>
    public static Uri DefaultBaseUri { get; } = new("https://streamlabscharity.com/");

    /// <summary>
    /// Gets the conservative minimum polling interval enforced per endpoint key.
    /// </summary>
    public static readonly TimeSpan MinimumPollInterval = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Caller-owned HTTP client used for outgoing cookie-free requests.
    /// </summary>
    private readonly HttpClient _httpClient;

    /// <summary>
    /// Validated Streamlabs Charity base URI.
    /// </summary>
    private readonly Uri _baseUri;

    /// <summary>
    /// Clock used to enforce <see cref="MinimumPollInterval"/>.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Synchronizes access to <see cref="_lastPollTimestamps"/>.
    /// </summary>
    private readonly Lock _pollLock = new();

    /// <summary>
    /// Tracks the last poll UTC timestamp per relative endpoint path.
    /// </summary>
    private readonly Dictionary<string, DateTimeOffset> _lastPollTimestamps = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Initializes a new instance of the <see cref="StreamlabsCharityPollingClient"/> class pinned to <see cref="DefaultBaseUri"/>.
    /// </summary>
    /// <param name="httpClient">The HTTP client instance used for outbound requests.</param>
    /// <param name="timeProvider">Optional clock instance; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="httpClient"/> is <see langword="null"/>.</exception>
    public StreamlabsCharityPollingClient(HttpClient httpClient, TimeProvider? timeProvider = null)
        : this(httpClient, DefaultBaseUri, timeProvider, allowLoopbackForTesting: false)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="StreamlabsCharityPollingClient"/> class with a validated base URI.
    /// </summary>
    /// <param name="httpClient">The HTTP client instance used for outbound requests.</param>
    /// <param name="baseUri">The target base URI (must be <c>https://streamlabscharity.com</c> outside tests).</param>
    /// <param name="timeProvider">Optional clock instance.</param>
    /// <param name="allowLoopbackForTesting">When <see langword="true"/>, allows loopback test servers.</param>
    internal StreamlabsCharityPollingClient(
        HttpClient httpClient,
        Uri baseUri,
        TimeProvider? timeProvider = null,
        bool allowLoopbackForTesting = false)
    {
        ArgumentNullException.ThrowIfNull(httpClient);

        this._httpClient = httpClient;
        this._baseUri = ValidateBaseUri(baseUri, allowLoopbackForTesting);
        this._timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    /// Compiled regex validating Streamlabs Charity team and campaign URL slugs.
    /// </summary>
    /// <returns>The compiled <see cref="Regex"/> instance.</returns>
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_-]{0,99}$", RegexOptions.CultureInvariant)]
    private static partial Regex SlugRegex();

    /// <summary>
    /// Compiled regex validating Streamlabs Charity team identifiers.
    /// </summary>
    /// <returns>The compiled <see cref="Regex"/> instance.</returns>
    [GeneratedRegex(@"^[A-Za-z0-9_-]{1,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex TeamIdRegex();

    /// <summary>
    /// Compiled regex validating Streamlabs Charity milestone widget tokens.
    /// </summary>
    /// <returns>The compiled <see cref="Regex"/> instance.</returns>
    [GeneratedRegex(@"^[A-Za-z0-9_-]{1,128}$", RegexOptions.CultureInvariant)]
    private static partial Regex WidgetTokenRegex();

    /// <summary>
    /// Validates a team or campaign slug, rejecting path traversal and disallowed characters.
    /// </summary>
    /// <param name="slug">The candidate slug.</param>
    /// <param name="paramName">The caller parameter name for exception reporting.</param>
    /// <returns>The trimmed valid slug.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="slug"/> is blank or contains disallowed characters.</exception>
    public static string ValidateSlug(string? slug, string paramName)
    {
        if (string.IsNullOrWhiteSpace(slug))
        {
            throw new ArgumentException("Streamlabs Charity slug is required.", paramName);
        }

        string trimmed = slug.Trim();
        return trimmed.Contains("..", StringComparison.Ordinal) || !SlugRegex().IsMatch(trimmed)
            ? throw new ArgumentException("Streamlabs Charity slug contains invalid characters.", paramName)
            : trimmed;
    }

    /// <summary>
    /// Validates a team identifier, rejecting path traversal and disallowed characters.
    /// </summary>
    /// <param name="teamId">The candidate team identifier.</param>
    /// <param name="paramName">The caller parameter name for exception reporting.</param>
    /// <returns>The trimmed valid team identifier.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="teamId"/> is blank or invalid.</exception>
    public static string ValidateTeamId(string? teamId, string paramName)
    {
        if (string.IsNullOrWhiteSpace(teamId))
        {
            throw new ArgumentException("Streamlabs Charity team ID is required.", paramName);
        }

        string trimmed = teamId.Trim();
        return trimmed.Contains("..", StringComparison.Ordinal) || !TeamIdRegex().IsMatch(trimmed)
            ? throw new ArgumentException("Streamlabs Charity team ID contains invalid characters.", paramName)
            : trimmed;
    }

    /// <summary>
    /// Validates a milestone widget token, rejecting path traversal and disallowed characters.
    /// </summary>
    /// <param name="token">The candidate widget token.</param>
    /// <param name="paramName">The caller parameter name for exception reporting.</param>
    /// <returns>The trimmed valid token.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="token"/> is blank or invalid.</exception>
    public static string ValidateWidgetToken(string? token, string paramName)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new ArgumentException("Streamlabs Charity widget token is required.", paramName);
        }

        string trimmed = token.Trim();
        return trimmed.Contains("..", StringComparison.Ordinal) || !WidgetTokenRegex().IsMatch(trimmed)
            ? throw new ArgumentException("Streamlabs Charity widget token contains invalid characters.", paramName)
            : trimmed;
    }

    /// <summary>
    /// Validates that <paramref name="candidate"/> strictly targets <c>https://streamlabscharity.com</c>.
    /// </summary>
    /// <param name="candidate">The candidate base URI.</param>
    /// <param name="allowLoopbackForTesting">Whether loopback hosts are allowed for offline testing.</param>
    /// <returns>The normalized base URI ending with <c>'/'</c>.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="candidate"/> violates the host or scheme allowlist.</exception>
    public static Uri ValidateBaseUri(Uri candidate, bool allowLoopbackForTesting = false)
    {
        ArgumentNullException.ThrowIfNull(candidate);

        if (!candidate.IsAbsoluteUri)
        {
            throw new ArgumentException("Streamlabs Charity base URI must be absolute.", nameof(candidate));
        }

        if (!string.IsNullOrEmpty(candidate.UserInfo))
        {
            throw new ArgumentException("Streamlabs Charity base URI must not contain userinfo.", nameof(candidate));
        }

        bool isAllowedHost = string.Equals(candidate.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            && string.Equals(candidate.Host, AllowedHost, StringComparison.OrdinalIgnoreCase);

        if (!isAllowedHost && !(allowLoopbackForTesting && candidate.IsLoopback))
        {
            throw new ArgumentException("Streamlabs Charity polling is strictly allowlisted to https://streamlabscharity.com.", nameof(candidate));
        }

        string text = candidate.ToString();
        return text.EndsWith('/') ? candidate : new Uri(text + "/");
    }

    /// <summary>
    /// Determines whether an HTTP status code signals graceful fallback to socket-only mode.
    /// </summary>
    /// <param name="statusCode">The HTTP status code returned by the endpoint.</param>
    /// <returns><see langword="true"/> for <c>404</c>, <c>410</c>, or any <c>5xx</c> status code.</returns>
    public static bool IsUnavailableStatusCode(int statusCode) =>
        statusCode is (int)HttpStatusCode.NotFound or (int)HttpStatusCode.Gone or (>= 500 and <= 599);

    /// <summary>
    /// Polls <c>GET /api/v1/teams/@{teamSlug}/{campaignSlug}</c> without cookies.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c> with campaign summary JSON,
    /// <c>404 Not Found</c>, <c>410 Gone</c>, or <c>5xx</c> (all handled gracefully by returning
    /// <see cref="StreamlabsCharityPollResult{T}.FallbackToSocketOnly"/> = <see langword="true"/>).
    /// </para>
    /// </remarks>
    /// <param name="teamSlug">The validated team slug.</param>
    /// <param name="campaignSlug">The validated campaign slug.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The best-effort poll result.</returns>
    public Task<StreamlabsCharityPollResult<StreamlabsCharityCampaign>> GetTeamCampaignAsync(
        string teamSlug,
        string campaignSlug,
        CancellationToken cancellationToken = default)
    {
        string relativePath = BuildTeamCampaignRelativePath(teamSlug, campaignSlug);
        return this.PollAsync(relativePath, StreamlabsCharityJsonParser.ParseCampaign, cancellationToken);
    }

    /// <summary>
    /// Polls <c>GET /api/v1/teams/{teamId}/members</c> without cookies.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c>, <c>404 Not Found</c>, <c>410 Gone</c>, and <c>5xx</c>.
    /// </para>
    /// </remarks>
    /// <param name="teamId">The validated team identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The best-effort poll result.</returns>
    public Task<StreamlabsCharityPollResult<IReadOnlyList<StreamlabsCharityMember>>> GetTeamMembersAsync(
        string teamId,
        CancellationToken cancellationToken = default)
    {
        string relativePath = BuildTeamSubResourceRelativePath(teamId, "members");
        return this.PollAsync(relativePath, StreamlabsCharityJsonParser.ParseMembers, cancellationToken);
    }

    /// <summary>
    /// Polls <c>GET /api/v1/teams/{teamId}/leaderboards</c> without cookies.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c>, <c>404 Not Found</c>, <c>410 Gone</c>, and <c>5xx</c>.
    /// </para>
    /// </remarks>
    /// <param name="teamId">The validated team identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The best-effort poll result.</returns>
    public Task<StreamlabsCharityPollResult<IReadOnlyList<StreamlabsCharityLeaderboardEntry>>> GetTeamLeaderboardsAsync(
        string teamId,
        CancellationToken cancellationToken = default)
    {
        string relativePath = BuildTeamSubResourceRelativePath(teamId, "leaderboards");
        return this.PollAsync(relativePath, StreamlabsCharityJsonParser.ParseLeaderboards, cancellationToken);
    }

    /// <summary>
    /// Polls <c>GET /api/v1/teams/{teamId}/donations</c> without cookies.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c>, <c>404 Not Found</c>, <c>410 Gone</c>, and <c>5xx</c>.
    /// </para>
    /// </remarks>
    /// <param name="teamId">The validated team identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The best-effort poll result.</returns>
    public Task<StreamlabsCharityPollResult<IReadOnlyList<StreamlabsCharityPolledDonation>>> GetTeamDonationsAsync(
        string teamId,
        CancellationToken cancellationToken = default)
    {
        string relativePath = BuildTeamSubResourceRelativePath(teamId, "donations");
        return this.PollAsync(relativePath, StreamlabsCharityJsonParser.ParseDonations, cancellationToken);
    }

    /// <summary>
    /// Polls <c>GET /api/v1/widgets/milestones/{widgetToken}</c> without cookies.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c>, <c>404 Not Found</c>, <c>410 Gone</c>, and <c>5xx</c>.
    /// </para>
    /// </remarks>
    /// <param name="widgetToken">The validated widget token.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The best-effort poll result.</returns>
    public Task<StreamlabsCharityPollResult<IReadOnlyList<StreamlabsCharityMilestone>>> GetWidgetMilestonesAsync(
        string widgetToken,
        CancellationToken cancellationToken = default)
    {
        string relativePath = BuildWidgetMilestonesRelativePath(widgetToken);
        return this.PollAsync(relativePath, StreamlabsCharityJsonParser.ParseMilestones, cancellationToken);
    }

    /// <summary>
    /// Builds the validated relative path for a team campaign endpoint.
    /// </summary>
    /// <param name="teamSlug">The team slug.</param>
    /// <param name="campaignSlug">The campaign slug.</param>
    /// <returns>The validated relative API path.</returns>
    internal static string BuildTeamCampaignRelativePath(string teamSlug, string campaignSlug)
    {
        string validTeam = ValidateSlug(teamSlug, nameof(teamSlug));
        string validCampaign = ValidateSlug(campaignSlug, nameof(campaignSlug));
        return $"api/v1/teams/@{validTeam}/{validCampaign}";
    }

    /// <summary>
    /// Builds the validated relative path for a team sub-resource endpoint.
    /// </summary>
    /// <param name="teamId">The team identifier.</param>
    /// <param name="resource">The sub-resource segment.</param>
    /// <returns>The validated relative API path.</returns>
    internal static string BuildTeamSubResourceRelativePath(string teamId, string resource)
    {
        string validTeamId = ValidateTeamId(teamId, nameof(teamId));
        return $"api/v1/teams/{validTeamId}/{resource}";
    }

    /// <summary>
    /// Builds the validated relative path for a milestone widget endpoint.
    /// </summary>
    /// <param name="widgetToken">The widget token.</param>
    /// <returns>The validated relative API path.</returns>
    internal static string BuildWidgetMilestonesRelativePath(string widgetToken)
    {
        string validToken = ValidateWidgetToken(widgetToken, nameof(widgetToken));
        return $"api/v1/widgets/milestones/{validToken}";
    }

    /// <summary>
    /// Attempts to reserve a polling slot for <paramref name="relativePath"/> enforcing <see cref="MinimumPollInterval"/>.
    /// </summary>
    /// <param name="relativePath">The relative endpoint path key.</param>
    /// <param name="retryAfter">When throttled, contains the remaining wait time.</param>
    /// <returns><see langword="true"/> if polling may proceed; otherwise <see langword="false"/>.</returns>
    private bool TryReservePollSlot(string relativePath, out TimeSpan retryAfter)
    {
        DateTimeOffset now = this._timeProvider.GetUtcNow();
        lock (this._pollLock)
        {
            if (this._lastPollTimestamps.TryGetValue(relativePath, out DateTimeOffset lastPoll))
            {
                TimeSpan elapsed = now - lastPoll;
                if (elapsed < MinimumPollInterval)
                {
                    retryAfter = MinimumPollInterval - elapsed;
                    return false;
                }
            }

            this._lastPollTimestamps[relativePath] = now;
            retryAfter = TimeSpan.Zero;
            return true;
        }
    }

    /// <summary>
    /// Sends a cookie-free GET request and degrades gracefully on <c>404</c>, <c>410</c>, or <c>5xx</c>.
    /// </summary>
    /// <typeparam name="T">The parsed response type.</typeparam>
    /// <param name="relativePath">The validated relative API path.</param>
    /// <param name="parser">Delegate converting a <c>200 OK</c> JSON body into <typeparamref name="T"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The best-effort poll result.</returns>
    private async Task<StreamlabsCharityPollResult<T>> PollAsync<T>(
        string relativePath,
        Func<string, T> parser,
        CancellationToken cancellationToken)
    {
        if (!this.TryReservePollSlot(relativePath, out TimeSpan retryAfter))
        {
            return new(
                Data: default,
                StatusCode: 0,
                IsSuccess: false,
                IsEndpointUnavailable: false,
                FallbackToSocketOnly: false,
                IsThrottled: true,
                ErrorMessage: $"Minimum Streamlabs Charity polling interval ({MinimumPollInterval.TotalSeconds:0}s) has not elapsed. Retry after {retryAfter.TotalSeconds:0.#}s.");
        }

        Uri requestUri = new(this._baseUri, relativePath);
        using HttpRequestMessage request = new(HttpMethod.Get, requestUri);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        _ = request.Headers.Remove("Cookie");

        using HttpResponseMessage response = await this._httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        int statusCode = (int)response.StatusCode;

        if (IsUnavailableStatusCode(statusCode))
        {
            return new(
                Data: default,
                StatusCode: statusCode,
                IsSuccess: false,
                IsEndpointUnavailable: true,
                FallbackToSocketOnly: true,
                IsThrottled: false,
                ErrorMessage: $"Streamlabs Charity endpoint returned HTTP {statusCode}; falling back to socket-only mode.");
        }

        if (!response.IsSuccessStatusCode)
        {
            return new(
                Data: default,
                StatusCode: statusCode,
                IsSuccess: false,
                IsEndpointUnavailable: false,
                FallbackToSocketOnly: false,
                IsThrottled: false,
                ErrorMessage: $"Streamlabs Charity endpoint returned HTTP {statusCode}.");
        }

        string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return new(
            Data: parser(body),
            StatusCode: statusCode,
            IsSuccess: true,
            IsEndpointUnavailable: false,
            FallbackToSocketOnly: false);
    }
}
