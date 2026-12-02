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

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Core.Entities.Features;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Text.Json;

namespace StreamActions.Core.Moderation;

/// <summary>
/// Background service that periodically refreshes external blocklist subscriptions via <see cref="ISafeExternalHttpClient"/> and maintains vectorized <see cref="PhraseSearchIndex{TMetadata}"/> snapshots.
/// </summary>
public sealed partial class BlocklistSubscriptionService : BackgroundService, IBlocklistSubscriptionService
{
    /// <summary>
    /// Periodic background check interval for evaluating due blocklist subscriptions.
    /// </summary>
    private static readonly TimeSpan _pollInterval = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Line separators supported when parsing fetched plain-text blocklist responses.
    /// </summary>
    private static readonly char[] _lineSeparators = ['\r', '\n'];

    /// <summary>
    /// Backing moderation persistence store.
    /// </summary>
    private readonly IModerationStore _moderationStore;

    /// <summary>
    /// SSRF-hardened HTTP client used to fetch external blocklists.
    /// </summary>
    private readonly ISafeExternalHttpClient _httpClient;

    /// <summary>
    /// Time provider used for refresh scheduling and <see cref="PeriodicTimer"/> ticks.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger used for non-fatal subscription refresh diagnostics.
    /// </summary>
    private readonly ILogger<BlocklistSubscriptionService> _logger;

    /// <summary>
    /// Compiled <see cref="PhraseSearchIndex{TMetadata}"/> snapshots keyed by subscription identifier.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, CachedSubscriptionSnapshot> _snapshots = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="BlocklistSubscriptionService"/> class.
    /// </summary>
    /// <param name="moderationStore">The moderation persistence store.</param>
    /// <param name="httpClient">The SSRF-hardened external HTTP client.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger instance.</param>
    public BlocklistSubscriptionService(
        IModerationStore moderationStore,
        ISafeExternalHttpClient httpClient,
        TimeProvider? timeProvider = null,
        ILogger<BlocklistSubscriptionService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(moderationStore);
        ArgumentNullException.ThrowIfNull(httpClient);

        this._moderationStore = moderationStore;
        this._httpClient = httpClient;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<BlocklistSubscriptionService>.Instance;
    }

    /// <inheritdoc />
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Unexpected fetch failures are recorded on the subscription without crashing moderation or wiping cached snapshots.")]
    public async ValueTask<BlocklistSyncResult> SyncSubscriptionAsync(
        Guid subscriptionId,
        CancellationToken cancellationToken = default)
    {
        BlocklistSubscription? subscription = await this._moderationStore
            .GetBlocklistSubscriptionByIdAsync(subscriptionId, cancellationToken)
            .ConfigureAwait(false);

        if (subscription is null)
        {
            return new BlocklistSyncResult(
                Succeeded: false,
                StatusCode: null,
                NotModified: false,
                EntryCount: 0,
                ErrorMessage: "Subscription not found.",
                Subscription: null);
        }

        Dictionary<string, string>? headers = null;
        if (!string.IsNullOrWhiteSpace(subscription.ETag))
        {
            headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["If-None-Match"] = subscription.ETag.Trim(),
            };
        }

        SafeExternalHttpRequest request = new(
            subscription.SourceUrl,
            HttpMethod.Get,
            headers,
            WorkspaceId: subscription.WorkspaceId);

        DateTimeOffset now = this._timeProvider.GetUtcNow();

        try
        {
            SafeExternalHttpResponse response = await this._httpClient
                .SendAsync(request, cancellationToken)
                .ConfigureAwait(false);

            if (response.StatusCode == (int)HttpStatusCode.NotModified)
            {
                string? updatedEtag = ExtractETag(response.Headers);
                if (!string.IsNullOrWhiteSpace(updatedEtag))
                {
                    subscription.ETag = updatedEtag;
                }

                subscription.LastFetchedAtUtc = now;
                subscription.LastStatusCode = response.StatusCode;
                subscription.LastError = null;
                subscription.UpdatedAtUtc = now;

                BlocklistSubscription persistedNotModified = await this._moderationStore
                    .UpsertBlocklistSubscriptionAsync(subscription, cancellationToken)
                    .ConfigureAwait(false);

                _ = this.EnsureSnapshot(persistedNotModified);

                return new BlocklistSyncResult(
                    Succeeded: true,
                    StatusCode: response.StatusCode,
                    NotModified: true,
                    EntryCount: persistedNotModified.EntryCount,
                    ErrorMessage: null,
                    Subscription: persistedNotModified);
            }

            if (response.IsSuccessStatusCode)
            {
                List<string> entries = ParseBlocklistEntries(response.Body);
                PhraseSearchIndex<string> index = PhraseSearchIndex.Create(entries);

                subscription.CachedEntriesJson = JsonSerializer.Serialize(entries);
                subscription.EntryCount = entries.Count;
                subscription.ETag = ExtractETag(response.Headers);
                subscription.LastFetchedAtUtc = now;
                subscription.LastStatusCode = response.StatusCode;
                subscription.LastError = null;
                subscription.UpdatedAtUtc = now;

                BlocklistSubscription persistedSuccess = await this._moderationStore
                    .UpsertBlocklistSubscriptionAsync(subscription, cancellationToken)
                    .ConfigureAwait(false);

                this._snapshots[persistedSuccess.Id] = new CachedSubscriptionSnapshot(
                    persistedSuccess.UpdatedAtUtc,
                    persistedSuccess.CachedEntriesJson,
                    index);

                return new BlocklistSyncResult(
                    Succeeded: true,
                    StatusCode: response.StatusCode,
                    NotModified: false,
                    EntryCount: persistedSuccess.EntryCount,
                    ErrorMessage: null,
                    Subscription: persistedSuccess);
            }

            string statusError = $"HTTP {response.StatusCode} returned while fetching blocklist.";
            subscription.LastFetchedAtUtc = now;
            subscription.LastStatusCode = response.StatusCode;
            subscription.LastError = statusError;
            subscription.UpdatedAtUtc = now;

            BlocklistSubscription persistedHttpError = await this._moderationStore
                .UpsertBlocklistSubscriptionAsync(subscription, cancellationToken)
                .ConfigureAwait(false);

            LogSubscriptionSyncFailed(this._logger, subscription.Id, statusError);

            return new BlocklistSyncResult(
                Succeeded: false,
                StatusCode: response.StatusCode,
                NotModified: false,
                EntryCount: persistedHttpError.EntryCount,
                ErrorMessage: statusError,
                Subscription: persistedHttpError);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (SafeExternalHttpException ex)
        {
            string safeError = $"{ex.Reason}: {ex.Message}";
            subscription.LastFetchedAtUtc = now;
            subscription.LastStatusCode = null;
            subscription.LastError = safeError;
            subscription.UpdatedAtUtc = now;

            BlocklistSubscription persistedError = await this._moderationStore
                .UpsertBlocklistSubscriptionAsync(subscription, cancellationToken)
                .ConfigureAwait(false);

            LogSubscriptionSyncFailed(this._logger, subscription.Id, safeError);

            return new BlocklistSyncResult(
                Succeeded: false,
                StatusCode: null,
                NotModified: false,
                EntryCount: persistedError.EntryCount,
                ErrorMessage: safeError,
                Subscription: persistedError);
        }
        catch (Exception ex)
        {
            subscription.LastFetchedAtUtc = now;
            subscription.LastStatusCode = null;
            subscription.LastError = ex.Message;
            subscription.UpdatedAtUtc = now;

            BlocklistSubscription persistedUnexpected = await this._moderationStore
                .UpsertBlocklistSubscriptionAsync(subscription, cancellationToken)
                .ConfigureAwait(false);

            LogSubscriptionSyncFailed(this._logger, subscription.Id, ex.Message);

            return new BlocklistSyncResult(
                Succeeded: false,
                StatusCode: null,
                NotModified: false,
                EntryCount: persistedUnexpected.EntryCount,
                ErrorMessage: ex.Message,
                Subscription: persistedUnexpected);
        }
    }

    /// <inheritdoc />
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Failures on one subscription must not prevent refreshing remaining due subscriptions.")]
    public async ValueTask<int> SyncDueSubscriptionsAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<BlocklistSubscription> enabled = await this._moderationStore
            .GetAllEnabledBlocklistSubscriptionsAsync(cancellationToken)
            .ConfigureAwait(false);

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        int processedCount = 0;

        foreach (BlocklistSubscription subscription in enabled)
        {
            TimeSpan interval = TimeSpan.FromMinutes(Math.Max(1, subscription.RefreshIntervalMinutes));
            bool isDue = subscription.LastFetchedAtUtc is null
                || (now - subscription.LastFetchedAtUtc.Value) >= interval;

            if (!isDue)
            {
                continue;
            }

            try
            {
                _ = await this.SyncSubscriptionAsync(subscription.Id, cancellationToken).ConfigureAwait(false);
                processedCount++;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                LogSubscriptionSyncFailed(this._logger, subscription.Id, ex.Message);
            }
        }

        return processedCount;
    }

    /// <inheritdoc />
    public async ValueTask<BlocklistMatch?> FindMatchAsync(
        Guid workspaceId,
        string normalizedText,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(normalizedText))
        {
            return null;
        }

        IReadOnlyList<BlocklistSubscription> subscriptions = await this._moderationStore
            .GetBlocklistSubscriptionsAsync(workspaceId, includeInstanceWide: true, cancellationToken)
            .ConfigureAwait(false);

        foreach (BlocklistSubscription subscription in subscriptions)
        {
            if (!subscription.IsEnabled)
            {
                continue;
            }

            PhraseSearchIndex<string> index = this.EnsureSnapshot(subscription);
            if (index.IsEmpty)
            {
                continue;
            }

            PhraseMatch<string>? match = index.FindMatch(normalizedText);
            if (match is not null)
            {
                return new BlocklistMatch(
                    subscription.Id,
                    subscription.Name,
                    subscription.WorkspaceId,
                    match.MatchedPhrase);
            }
        }

        return null;
    }

    /// <inheritdoc />
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Background periodic sync loop must remain resilient across transient errors.")]
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using PeriodicTimer timer = new(_pollInterval, this._timeProvider);

        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                _ = await this.SyncDueSubscriptionsAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                LogPeriodicSyncFailed(this._logger, ex);
            }
        }
    }

    /// <summary>
    /// Retrieves or rebuilds the compiled <see cref="PhraseSearchIndex{TMetadata}"/> snapshot for <paramref name="subscription"/>.
    /// </summary>
    /// <param name="subscription">The subscription entity.</param>
    /// <returns>The compiled phrase search index.</returns>
    private PhraseSearchIndex<string> EnsureSnapshot(BlocklistSubscription subscription)
    {
        if (this._snapshots.TryGetValue(subscription.Id, out CachedSubscriptionSnapshot? existing)
            && string.Equals(existing.CachedEntriesJson, subscription.CachedEntriesJson, StringComparison.Ordinal))
        {
            return existing.Index;
        }

        List<string> entries = DeserializeEntries(subscription.CachedEntriesJson);
        PhraseSearchIndex<string> index = PhraseSearchIndex.Create(entries);
        CachedSubscriptionSnapshot snapshot = new(subscription.UpdatedAtUtc, subscription.CachedEntriesJson, index);
        this._snapshots[subscription.Id] = snapshot;
        return index;
    }

    /// <summary>
    /// Parses newline-delimited blocklist content into normalized, deduplicated literal entries.
    /// </summary>
    /// <param name="body">The raw text payload returned by the remote endpoint.</param>
    /// <returns>An ordered list of normalized blocklist phrases.</returns>
    private static List<string> ParseBlocklistEntries(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return [];
        }

        List<string> entries = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

        string[] lines = body.Split(_lineSeparators, StringSplitOptions.RemoveEmptyEntries);
        foreach (string rawLine in lines)
        {
            string trimmed = rawLine.Trim();
            if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith('#'))
            {
                continue;
            }

            string normalized = UnicodeHomoglyphNormalizer.Normalize(trimmed);
            if (string.IsNullOrWhiteSpace(normalized))
            {
                continue;
            }

            if (seen.Add(normalized))
            {
                entries.Add(normalized);
            }
        }

        return entries;
    }

    /// <summary>
    /// Deserializes cached JSON array entries safely, returning an empty list on invalid or blank JSON.
    /// </summary>
    /// <param name="json">The serialized JSON array string.</param>
    /// <returns>The deserialized blocklist entries.</returns>
    private static List<string> DeserializeEntries(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<string>>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>
    /// Extracts the HTTP <c>ETag</c> response header value if present.
    /// </summary>
    /// <param name="headers">The scrubbed response headers dictionary.</param>
    /// <returns>The trimmed ETag header value, or <see langword="null"/> if absent.</returns>
    private static string? ExtractETag(IReadOnlyDictionary<string, IReadOnlyList<string>> headers)
    {
        foreach (KeyValuePair<string, IReadOnlyList<string>> kvp in headers)
        {
            if (string.Equals(kvp.Key, "ETag", StringComparison.OrdinalIgnoreCase))
            {
                foreach (string value in kvp.Value)
                {
                    if (!string.IsNullOrWhiteSpace(value))
                    {
                        return value.Trim();
                    }
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Logs a warning when synchronizing a specific blocklist subscription fails.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="subscriptionId">The subscription identifier.</param>
    /// <param name="error">The error description.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Blocklist subscription {SubscriptionId} sync failed: {Error}")]
    private static partial void LogSubscriptionSyncFailed(ILogger logger, Guid subscriptionId, string error);

    /// <summary>
    /// Logs a warning when the periodic background sync pass encounters an unexpected error.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="exception">The exception thrown during the periodic pass.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Periodic blocklist subscription sync pass failed.")]
    private static partial void LogPeriodicSyncFailed(ILogger logger, Exception exception);

    /// <summary>
    /// Cached immutable snapshot tying serialized subscription entries to their compiled <see cref="PhraseSearchIndex{TMetadata}"/>.
    /// </summary>
    /// <param name="UpdatedAtUtc">The subscription update timestamp when built.</param>
    /// <param name="CachedEntriesJson">The serialized entries JSON used to detect changes.</param>
    /// <param name="Index">The compiled <see cref="PhraseSearchIndex{TMetadata}"/>.</param>
    private sealed record CachedSubscriptionSnapshot(
        DateTimeOffset UpdatedAtUtc,
        string CachedEntriesJson,
        PhraseSearchIndex<string> Index);
}
