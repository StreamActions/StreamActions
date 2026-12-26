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
using Microsoft.Extensions.Options;
using StreamActions.Abstractions.Storage;
using StreamActions.YouTube.Api.Common;
using StreamActions.YouTube.Api.Videos;
using StreamActions.YouTube.Api.Videos.Objects;
using StreamActions.YouTube.UI.Abstractions;
using StreamActions.YouTube.UI.Plugins;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;

namespace StreamActions.YouTube.UI.Services;

/// <summary>
/// Tracks elapsed VOD chapter timestamp markers during YouTube Live broadcasts and optionally appends
/// idempotent chapter blocks to YouTube video descriptions when the broadcast ends.
/// </summary>
public sealed partial class YouTubeChapterTracker : IYouTubeChapterTracker
{
    #region Public Constants

    /// <summary>
    /// Key-value table name storing chapter markers and settings per workspace.
    /// </summary>
    public const string TableName = "youtube_chapters";

    /// <summary>
    /// Key-value section name for chapter configuration.
    /// </summary>
    public const string ConfigSection = "config";

    /// <summary>
    /// Key-value section name for the active stream chapter session.
    /// </summary>
    public const string SessionSection = "session";

    /// <summary>
    /// Key-value variable controlling auto-append on stream end.
    /// </summary>
    public const string AutoAppendVariable = "auto_append";

    /// <summary>
    /// Key-value variable storing the active broadcast start UTC timestamp.
    /// </summary>
    public const string ActualStartVariable = "actual_start_utc";

    /// <summary>
    /// Key-value variable storing the active broadcast identifier.
    /// </summary>
    public const string BroadcastIdVariable = "broadcast_id";

    /// <summary>
    /// Key-value variable storing the serialized chapter markers list.
    /// </summary>
    public const string MarkersVariable = "markers";

    /// <summary>
    /// Heading line used when appending chapter markers to a YouTube video description.
    /// </summary>
    public const string ChaptersHeading = "Chapters:";

    #endregion Public Constants

    #region Private Fields

    /// <summary>
    /// Cached serializer options for chapter marker persistence.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Optional workspace key-value store for durable chapter marker persistence.
    /// </summary>
    private readonly IWorkspaceKeyValueStore? _keyValueStore;

    /// <summary>
    /// Optional DI scope factory used to acquire scoped <see cref="IYouTubeWorkspaceSessionProvider"/> instances.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Optional direct <see cref="IYouTubeWorkspaceSessionProvider"/> override for testing.
    /// </summary>
    private readonly IYouTubeWorkspaceSessionProvider? _sessionProvider;

    /// <summary>
    /// Time provider used to calculate elapsed offsets from broadcast start.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Plugin options supplying default baseline chapter label.
    /// </summary>
    private readonly YouTubePluginOptions _options;

    /// <summary>
    /// Logger for chapter tracking and video description updates.
    /// </summary>
    private readonly ILogger<YouTubeChapterTracker> _logger;

    /// <summary>
    /// In-memory per-workspace synchronization and fallback cache when <see cref="_keyValueStore"/> is absent.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, WorkspaceChapterState> _states = new();

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="YouTubeChapterTracker"/> class for dependency injection.
    /// </summary>
    /// <param name="keyValueStore">Optional workspace key-value store.</param>
    /// <param name="scopeFactory">Optional DI scope factory.</param>
    /// <param name="options">Optional plugin options.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="logger">Optional logger instance.</param>
    [ActivatorUtilitiesConstructor]
    public YouTubeChapterTracker(
        IWorkspaceKeyValueStore? keyValueStore = null,
        IServiceScopeFactory? scopeFactory = null,
        IOptions<YouTubePluginOptions>? options = null,
        TimeProvider? timeProvider = null,
        ILogger<YouTubeChapterTracker>? logger = null)
    {
        this._keyValueStore = keyValueStore;
        this._scopeFactory = scopeFactory;
        this._options = options?.Value ?? new YouTubePluginOptions();
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<YouTubeChapterTracker>.Instance;
    }

    #endregion Public Constructors

    #region Internal Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="YouTubeChapterTracker"/> class with explicit test dependencies.
    /// </summary>
    /// <param name="keyValueStore">Optional workspace key-value store.</param>
    /// <param name="sessionProvider">Optional YouTube session provider.</param>
    /// <param name="options">Optional plugin options.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="logger">Optional logger instance.</param>
    internal YouTubeChapterTracker(
        IWorkspaceKeyValueStore? keyValueStore,
        IYouTubeWorkspaceSessionProvider? sessionProvider,
        YouTubePluginOptions? options = null,
        TimeProvider? timeProvider = null,
        ILogger<YouTubeChapterTracker>? logger = null)
    {
        this._keyValueStore = keyValueStore;
        this._sessionProvider = sessionProvider;
        this._options = options ?? new YouTubePluginOptions();
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<YouTubeChapterTracker>.Instance;
    }

    #endregion Internal Constructors

    #region Public Methods

    /// <inheritdoc/>
    public async ValueTask OnStreamStartedAsync(
        Guid workspaceId,
        string? broadcastId,
        DateTimeOffset actualStartTimeUtc,
        string? initialCategory = null,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            return;
        }

        WorkspaceChapterState state = this._states.GetOrAdd(workspaceId, static _ => new WorkspaceChapterState());
        await state.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            state.BroadcastId = string.IsNullOrWhiteSpace(broadcastId) ? null : broadcastId.Trim();
            state.ActualStartTimeUtc = actualStartTimeUtc.ToUniversalTime();
            state.Markers.Clear();

            string introLabel = string.IsNullOrWhiteSpace(initialCategory)
                ? this.GetDefaultIntroLabel()
                : initialCategory.Trim();

            state.Markers.Add(new YouTubeChapterMarker(
                Guid.NewGuid(),
                TimeSpan.Zero,
                FormatElapsed(TimeSpan.Zero),
                introLabel,
                "stream_start",
                this._timeProvider.GetUtcNow()));

            await this.PersistSessionAsync(workspaceId, state, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _ = state.Gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<YouTubeChapterMarker> RecordMarkerAsync(
        Guid workspaceId,
        string label,
        string source = "manual",
        TimeSpan? explicitOffset = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        if (workspaceId == Guid.Empty)
        {
            throw new ArgumentException("Workspace ID cannot be empty.", nameof(workspaceId));
        }

        WorkspaceChapterState state = this._states.GetOrAdd(workspaceId, static _ => new WorkspaceChapterState());
        await state.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await this.EnsureLoadedAsync(workspaceId, state, cancellationToken).ConfigureAwait(false);

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            TimeSpan offset = explicitOffset.HasValue
                ? explicitOffset.Value < TimeSpan.Zero ? TimeSpan.Zero : explicitOffset.Value
                : state.ActualStartTimeUtc.HasValue
                    ? now > state.ActualStartTimeUtc.Value
                        ? now - state.ActualStartTimeUtc.Value
                        : TimeSpan.Zero
                    : TimeSpan.Zero;

            offset = TimeSpan.FromSeconds(Math.Floor(offset.TotalSeconds));

            if (state.Markers.Count == 0 && offset > TimeSpan.Zero)
            {
                state.Markers.Add(new YouTubeChapterMarker(
                    Guid.NewGuid(),
                    TimeSpan.Zero,
                    FormatElapsed(TimeSpan.Zero),
                    this.GetDefaultIntroLabel(),
                    "baseline",
                    now));
            }
            else if (state.Markers.Count > 0 && state.Markers.Min(static m => m.Offset) > TimeSpan.Zero)
            {
                state.Markers.Insert(0, new YouTubeChapterMarker(
                    Guid.NewGuid(),
                    TimeSpan.Zero,
                    FormatElapsed(TimeSpan.Zero),
                    this.GetDefaultIntroLabel(),
                    "baseline",
                    now));
            }

            YouTubeChapterMarker marker = new(
                Guid.NewGuid(),
                offset,
                FormatElapsed(offset),
                label.Trim(),
                string.IsNullOrWhiteSpace(source) ? "manual" : source.Trim(),
                now);

            state.Markers.Add(marker);
            state.Markers.Sort(static (a, b) => a.Offset.CompareTo(b.Offset));

            await this.PersistSessionAsync(workspaceId, state, cancellationToken).ConfigureAwait(false);
            return marker;
        }
        finally
        {
            _ = state.Gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask OnCategoryChangedAsync(
        Guid workspaceId,
        string categoryLabel,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty || string.IsNullOrWhiteSpace(categoryLabel))
        {
            return;
        }

        _ = await this.RecordMarkerAsync(
            workspaceId,
            categoryLabel.Trim(),
            source: "category",
            explicitOffset: null,
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Stream-end description updates must report failures gracefully without crashing broadcast cleanup.")]
    public async ValueTask<YouTubeChapterAutoAppendResult> OnStreamEndedAsync(
        Guid workspaceId,
        string? videoId,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            return new YouTubeChapterAutoAppendResult(false, false, videoId, "Invalid workspace ID.");
        }

        bool autoAppend = await this.GetAutoAppendEnabledAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (!autoAppend)
        {
            return new YouTubeChapterAutoAppendResult(false, false, videoId, "Auto-append disabled.");
        }

        string formattedBlock = await this.FormatChaptersBlockAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(formattedBlock))
        {
            return new YouTubeChapterAutoAppendResult(false, false, videoId, "No chapter markers recorded.");
        }

        WorkspaceChapterState state = this._states.GetOrAdd(workspaceId, static _ => new WorkspaceChapterState());
        string? effectiveVideoId = !string.IsNullOrWhiteSpace(videoId) ? videoId.Trim() : state.BroadcastId;
        if (string.IsNullOrWhiteSpace(effectiveVideoId))
        {
            return new YouTubeChapterAutoAppendResult(false, false, null, "No broadcast or video ID available.");
        }

        AcquiredSession acquired = await this.AcquireSessionAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        await using (acquired.ConfigureAwait(false))
        {
            if (acquired.Lease is not { } lease)
            {
                return new YouTubeChapterAutoAppendResult(true, false, effectiveVideoId, "YouTube session lease unavailable.");
            }

            try
            {
                YouTubeListResponse<Video>? listResponse = await Video
                    .GetAsync(lease.YouTubeSession, ids: [effectiveVideoId], part: "snippet")
                    .ConfigureAwait(false);

                Video? existing = listResponse?.Items is { Count: > 0 } items ? items[0] : null;
                if (existing?.Snippet is null)
                {
                    return new YouTubeChapterAutoAppendResult(true, false, effectiveVideoId, "Target YouTube video not found.");
                }

                string updatedDescription = BuildIdempotentDescription(existing.Snippet.Description, formattedBlock);
                if (string.Equals(existing.Snippet.Description, updatedDescription, StringComparison.Ordinal))
                {
                    return new YouTubeChapterAutoAppendResult(true, true, effectiveVideoId, "Chapters already up to date.");
                }

                VideoUpdateRequest updateRequest = new()
                {
                    Id = effectiveVideoId,
                    Snippet = new VideoUpdateSnippet
                    {
                        Title = existing.Snippet.Title ?? "Live Stream",
                        CategoryId = string.IsNullOrWhiteSpace(existing.Snippet.CategoryId) ? "20" : existing.Snippet.CategoryId,
                        DefaultLanguage = existing.Snippet.DefaultLanguage,
                        Tags = existing.Snippet.Tags,
                        Description = updatedDescription,
                    },
                };

                Video? updated = await Video
                    .UpdateAsync(lease.YouTubeSession, updateRequest, part: "snippet")
                    .ConfigureAwait(false);

                if (updated is null || !updated.IsSuccessStatusCode)
                {
                    LogChapterAutoAppendFailed(this._logger, workspaceId, effectiveVideoId, updated?.Message);
                    return new YouTubeChapterAutoAppendResult(
                        true,
                        false,
                        effectiveVideoId,
                        updated?.Message ?? "YouTube videos.update failed.");
                }

                LogChapterAutoAppendSucceeded(this._logger, workspaceId, effectiveVideoId);
                return new YouTubeChapterAutoAppendResult(true, true, effectiveVideoId, "Chapters updated on YouTube.");
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                LogChapterAutoAppendFailed(this._logger, workspaceId, effectiveVideoId, ex.Message);
                return new YouTubeChapterAutoAppendResult(true, false, effectiveVideoId, ex.Message);
            }
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<YouTubeChapterMarker>> GetMarkersAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            return [];
        }

        WorkspaceChapterState state = this._states.GetOrAdd(workspaceId, static _ => new WorkspaceChapterState());
        await state.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await this.EnsureLoadedAsync(workspaceId, state, cancellationToken).ConfigureAwait(false);
            return [.. state.Markers];
        }
        finally
        {
            _ = state.Gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<string> FormatChaptersBlockAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<YouTubeChapterMarker> markers = await this.GetMarkersAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (markers.Count == 0)
        {
            return string.Empty;
        }

        List<YouTubeChapterMarker> normalized = EnsureBaselineZeroMarker(markers, this.GetDefaultIntroLabel());
        return string.Join('\n', normalized.Select(static m => $"{m.FormattedTimestamp} {m.Label}"));
    }

    /// <inheritdoc/>
    public async ValueTask<bool> GetAutoAppendEnabledAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            return false;
        }

        WorkspaceChapterState state = this._states.GetOrAdd(workspaceId, static _ => new WorkspaceChapterState());
        await state.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (this._keyValueStore is not null)
            {
                bool stored = await this._keyValueStore
                    .GetBoolAsync(workspaceId, TableName, ConfigSection, AutoAppendVariable, state.AutoAppendEnabled, cancellationToken)
                    .ConfigureAwait(false);
                state.AutoAppendEnabled = stored;
            }

            return state.AutoAppendEnabled;
        }
        finally
        {
            _ = state.Gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask SetAutoAppendEnabledAsync(
        Guid workspaceId,
        bool enabled,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            return;
        }

        WorkspaceChapterState state = this._states.GetOrAdd(workspaceId, static _ => new WorkspaceChapterState());
        await state.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            state.AutoAppendEnabled = enabled;
            if (this._keyValueStore is not null)
            {
                await this._keyValueStore
                    .SetAsync(workspaceId, TableName, ConfigSection, AutoAppendVariable, enabled, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        finally
        {
            _ = state.Gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask ClearMarkersAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            return;
        }

        WorkspaceChapterState state = this._states.GetOrAdd(workspaceId, static _ => new WorkspaceChapterState());
        await state.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            state.Markers.Clear();
            await this.PersistSessionAsync(workspaceId, state, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _ = state.Gate.Release();
        }
    }

    /// <summary>
    /// Formats a non-negative <see cref="TimeSpan"/> offset as <c>HH:mm:ss</c>.
    /// </summary>
    /// <param name="offset">The elapsed offset.</param>
    /// <returns>The <c>HH:mm:ss</c> formatted string.</returns>
    public static string FormatElapsed(TimeSpan offset)
    {
        TimeSpan clamped = offset < TimeSpan.Zero ? TimeSpan.Zero : offset;
        int totalHours = (int)clamped.TotalHours;
        return string.Create(CultureInfo.InvariantCulture, $"{totalHours:D2}:{clamped.Minutes:D2}:{clamped.Seconds:D2}");
    }

    /// <summary>
    /// Appends or replaces the <c>Chapters:</c> section in <paramref name="existingDescription"/> idempotently.
    /// </summary>
    /// <param name="existingDescription">The current video description text.</param>
    /// <param name="formattedChaptersBlock">The formatted multi-line <c>HH:mm:ss Label</c> block.</param>
    /// <returns>The updated description text.</returns>
    public static string BuildIdempotentDescription(string? existingDescription, string formattedChaptersBlock)
    {
        ArgumentNullException.ThrowIfNull(formattedChaptersBlock);

        string normalizedBlock = formattedChaptersBlock.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
        string section = $"{ChaptersHeading}\n{normalizedBlock}";

        if (string.IsNullOrWhiteSpace(existingDescription))
        {
            return section;
        }

        string normalizedExisting = existingDescription.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd();
        int headingIndex = normalizedExisting.IndexOf(ChaptersHeading, StringComparison.Ordinal);
        if (headingIndex >= 0)
        {
            string before = normalizedExisting[..headingIndex].TrimEnd();
            return string.IsNullOrEmpty(before) ? section : $"{before}\n\n{section}";
        }

        return $"{normalizedExisting}\n\n{section}";
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Ensures a <c>00:00:00</c> baseline entry precedes later timestamps when formatting chapters for YouTube.
    /// </summary>
    private static List<YouTubeChapterMarker> EnsureBaselineZeroMarker(
        IReadOnlyList<YouTubeChapterMarker> markers,
        string introLabel)
    {
        List<YouTubeChapterMarker> sorted = [.. markers.OrderBy(static m => m.Offset)];
        if (sorted.Count > 0 && sorted[0].Offset > TimeSpan.Zero)
        {
            sorted.Insert(0, new YouTubeChapterMarker(
                Guid.Empty,
                TimeSpan.Zero,
                FormatElapsed(TimeSpan.Zero),
                introLabel,
                "baseline",
                sorted[0].RecordedAtUtc));
        }

        return sorted;
    }

    /// <summary>
    /// Resolves the fallback intro label for <c>00:00:00</c> baseline chapters.
    /// </summary>
    private string GetDefaultIntroLabel() =>
        string.IsNullOrWhiteSpace(this._options.DefaultChapterIntroLabel)
            ? "Intro"
            : this._options.DefaultChapterIntroLabel.Trim();

    /// <summary>
    /// Loads persisted session state from <see cref="_keyValueStore"/> once per workspace when available.
    /// </summary>
    private async ValueTask EnsureLoadedAsync(
        Guid workspaceId,
        WorkspaceChapterState state,
        CancellationToken cancellationToken)
    {
        if (state.LoadedFromStore || this._keyValueStore is null)
        {
            state.LoadedFromStore = true;
            return;
        }

        string? broadcastId = await this._keyValueStore
            .GetStringAsync(workspaceId, TableName, SessionSection, BroadcastIdVariable, null, cancellationToken)
            .ConfigureAwait(false);
        string? rawStart = await this._keyValueStore
            .GetStringAsync(workspaceId, TableName, SessionSection, ActualStartVariable, null, cancellationToken)
            .ConfigureAwait(false);
        string? rawMarkers = await this._keyValueStore
            .GetStringAsync(workspaceId, TableName, SessionSection, MarkersVariable, null, cancellationToken)
            .ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(broadcastId))
        {
            state.BroadcastId = broadcastId.Trim();
        }

        if (!string.IsNullOrWhiteSpace(rawStart)
            && DateTimeOffset.TryParse(rawStart, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTimeOffset parsedStart))
        {
            state.ActualStartTimeUtc = parsedStart;
        }

        if (!string.IsNullOrWhiteSpace(rawMarkers))
        {
            try
            {
                List<YouTubeChapterMarker>? deserialized = JsonSerializer.Deserialize<List<YouTubeChapterMarker>>(rawMarkers, _jsonOptions);
                if (deserialized is not null)
                {
                    state.Markers.Clear();
                    state.Markers.AddRange(deserialized.OrderBy(static m => m.Offset));
                }
            }
            catch (JsonException)
            {
                // Ignore corrupt persisted marker JSON and continue with empty markers.
            }
        }

        state.LoadedFromStore = true;
    }

    /// <summary>
    /// Persists the workspace chapter session to <see cref="_keyValueStore"/> when configured.
    /// </summary>
    private async ValueTask PersistSessionAsync(
        Guid workspaceId,
        WorkspaceChapterState state,
        CancellationToken cancellationToken)
    {
        state.LoadedFromStore = true;
        if (this._keyValueStore is null)
        {
            return;
        }

        await this._keyValueStore
            .SetAsync(workspaceId, TableName, SessionSection, BroadcastIdVariable, state.BroadcastId ?? string.Empty, cancellationToken)
            .ConfigureAwait(false);

        if (state.ActualStartTimeUtc.HasValue)
        {
            await this._keyValueStore
                .SetAsync(
                    workspaceId,
                    TableName,
                    SessionSection,
                    ActualStartVariable,
                    state.ActualStartTimeUtc.Value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        string serialized = JsonSerializer.Serialize(state.Markers, _jsonOptions);
        await this._keyValueStore
            .SetAsync(workspaceId, TableName, SessionSection, MarkersVariable, serialized, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Acquires a <see cref="YouTubeWorkspaceSessionLease"/> from the explicit provider or DI scope factory.
    /// </summary>
    private async ValueTask<AcquiredSession> AcquireSessionAsync(
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        if (this._sessionProvider is not null)
        {
            YouTubeWorkspaceSessionLease? directLease = await this._sessionProvider
                .GetSessionAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);
            return new AcquiredSession(scope: null, directLease);
        }

        if (this._scopeFactory is null)
        {
            return default;
        }

        AsyncServiceScope scope = this._scopeFactory.CreateAsyncScope();
        try
        {
            IYouTubeWorkspaceSessionProvider? provider = scope.ServiceProvider.GetService<IYouTubeWorkspaceSessionProvider>();
            if (provider is null)
            {
                await scope.DisposeAsync().ConfigureAwait(false);
                return default;
            }

            YouTubeWorkspaceSessionLease? lease = await provider
                .GetSessionAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);

            if (lease is null)
            {
                await scope.DisposeAsync().ConfigureAwait(false);
                return default;
            }

            return new AcquiredSession(scope, lease);
        }
        catch
        {
            await scope.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Logs a successful automatic chapter update on YouTube.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Information, Message = "Appended VOD chapters to YouTube video {VideoId} for workspace {WorkspaceId}.")]
    private static partial void LogChapterAutoAppendSucceeded(ILogger logger, Guid workspaceId, string videoId);

    /// <summary>
    /// Logs a warning when automatic chapter appending fails.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed appending VOD chapters to YouTube video {VideoId} for workspace {WorkspaceId}: {Reason}.")]
    private static partial void LogChapterAutoAppendFailed(ILogger logger, Guid workspaceId, string videoId, string? reason);

    #endregion Private Methods

    #region Nested Types

    /// <summary>
    /// Synchronized per-workspace chapter tracking state.
    /// </summary>
    private sealed class WorkspaceChapterState
    {
        /// <summary>
        /// Gets the asynchronous mutex guarding state mutations.
        /// </summary>
        public SemaphoreSlim Gate { get; } = new(1, 1);

        /// <summary>
        /// Gets or sets whether persisted state has been loaded from <see cref="IWorkspaceKeyValueStore"/>.
        /// </summary>
        public bool LoadedFromStore { get; set; }

        /// <summary>
        /// Gets or sets the active or latest broadcast identifier.
        /// </summary>
        public string? BroadcastId { get; set; }

        /// <summary>
        /// Gets or sets the UTC start timestamp of the broadcast.
        /// </summary>
        public DateTimeOffset? ActualStartTimeUtc { get; set; }

        /// <summary>
        /// Gets or sets whether chapters are auto-appended on stream end.
        /// </summary>
        public bool AutoAppendEnabled { get; set; }

        /// <summary>
        /// Gets the ordered list of recorded chapter markers.
        /// </summary>
        public List<YouTubeChapterMarker> Markers { get; } = [];
    }

    /// <summary>
    /// Holds an acquired <see cref="YouTubeWorkspaceSessionLease"/> and its owning <see cref="AsyncServiceScope"/>, if created.
    /// </summary>
    private readonly struct AcquiredSession(AsyncServiceScope? scope, YouTubeWorkspaceSessionLease? lease) : IAsyncDisposable
    {
        /// <summary>
        /// Optional DI async scope owning the resolved <see cref="IYouTubeWorkspaceSessionProvider"/>.
        /// </summary>
        private readonly AsyncServiceScope? _scope = scope;

        /// <summary>
        /// Gets the acquired <see cref="YouTubeWorkspaceSessionLease"/>, if available.
        /// </summary>
        public YouTubeWorkspaceSessionLease? Lease { get; } = lease;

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

    #endregion Nested Types
}
