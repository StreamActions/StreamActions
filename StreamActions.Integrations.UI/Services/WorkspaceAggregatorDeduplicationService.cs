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

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Abstractions.Platforms;
using StreamActions.Abstractions.Storage;
using StreamActions.Integrations.Common;
using System.Text.Json;

namespace StreamActions.Integrations.UI.Services;

/// <summary>
/// Per-workspace configuration controlling whether aggregator-relayed Twitch and YouTube events
/// are processed when native platform adapters are enabled.
/// </summary>
public sealed record AggregatorDeduplicationConfig
{
    /// <summary>
    /// Gets a value indicating whether relayed Twitch events from Streamlabs or StreamElements are allowed
    /// even when the native Twitch adapter is enabled in the workspace. Defaults to suppressed (<see langword="false"/>).
    /// </summary>
    public bool? AllowRelayedTwitchEvents { get; init; }

    /// <summary>
    /// Gets a value indicating whether relayed YouTube events from Streamlabs or StreamElements are allowed
    /// even when the native YouTube adapter is enabled in the workspace. Defaults to suppressed (<see langword="false"/>).
    /// </summary>
    public bool? AllowRelayedYouTubeEvents { get; init; }
}

/// <summary>
/// Persists per-workspace aggregator deduplication toggles and decides whether relayed third-party events
/// from Streamlabs or StreamElements should be processed or suppressed to avoid duplicate alerts.
/// </summary>
public interface IWorkspaceAggregatorDeduplicationService
{
    /// <summary>
    /// Retrieves the stored aggregator deduplication configuration for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="AggregatorDeduplicationConfig"/>, or an empty default config when unset.</returns>
    ValueTask<AggregatorDeduplicationConfig> GetConfigAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Persists aggregator deduplication toggles for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="config">The configuration to save.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous save operation.</returns>
    ValueTask SetConfigAsync(
        Guid workspaceId,
        AggregatorDeduplicationConfig config,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Determines whether a Streamlabs socket event with the given <c>for</c> discriminator should be processed.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="forValue">The Streamlabs <c>for</c> field (for example, <c>"streamlabs"</c>, <c>"streamlabscharity"</c>, <c>"twitch_account"</c>, or <c>"youtube_account"</c>).</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the event should be processed; <see langword="false"/> if suppressed to prevent duplicate alerts.</returns>
    ValueTask<bool> ShouldProcessStreamlabsEventAsync(
        Guid workspaceId,
        string? forValue,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Determines whether a StreamElements Astro activity with the given <c>provider</c> value should be processed.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="dataProvider">The StreamElements <c>data.provider</c> field (for example, <c>"streamelements"</c>, <c>"twitch"</c>, or <c>"youtube"</c>).</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the event should be processed; <see langword="false"/> if suppressed to prevent duplicate alerts.</returns>
    ValueTask<bool> ShouldProcessStreamElementsEventAsync(
        Guid workspaceId,
        string? dataProvider,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Tier-B <see cref="IWorkspaceKeyValueStore"/> implementation of <see cref="IWorkspaceAggregatorDeduplicationService"/>.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="WorkspaceAggregatorDeduplicationService"/> class.
/// </para>
/// </remarks>
/// <param name="keyValueStore">Optional Tier-B workspace key-value store.</param>
/// <param name="platformRegistry">Optional workspace platform registry used to detect enabled native Twitch and YouTube adapters.</param>
/// <param name="logger">Optional logger instance.</param>
public sealed partial class WorkspaceAggregatorDeduplicationService(
    IWorkspaceKeyValueStore? keyValueStore = null,
    IWorkspacePlatformRegistry? platformRegistry = null,
    ILogger<WorkspaceAggregatorDeduplicationService>? logger = null) : IWorkspaceAggregatorDeduplicationService
{
    /// <summary>
    /// Logical key-value table name storing integration settings.
    /// </summary>
    public const string TableName = "integrations_settings";

    /// <summary>
    /// Key-value section name storing aggregator deduplication preferences.
    /// </summary>
    public const string SectionName = "aggregator_dedup";

    /// <summary>
    /// Key-value variable name storing the serialized deduplication configuration record.
    /// </summary>
    public const string VariableName = "config";

    /// <summary>
    /// Canonical platform identifier for native Twitch adapters.
    /// </summary>
    private const string _twitchPlatformId = "twitch";

    /// <summary>
    /// Canonical platform identifier for native YouTube adapters.
    /// </summary>
    private const string _youtubePlatformId = "youtube";

    /// <summary>
    /// Shared JSON serializer options for settings records.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Optional workspace-scoped Tier-B key-value store.
    /// </summary>
    private readonly IWorkspaceKeyValueStore? _keyValueStore = keyValueStore;

    /// <summary>
    /// Optional platform registry queried to detect active native Twitch and YouTube attachments.
    /// </summary>
    private readonly IWorkspacePlatformRegistry? _platformRegistry = platformRegistry;

    /// <summary>
    /// Logger instance for deserialization diagnostics.
    /// </summary>
    private readonly ILogger<WorkspaceAggregatorDeduplicationService> _logger =
        logger ?? NullLogger<WorkspaceAggregatorDeduplicationService>.Instance;

    /// <inheritdoc/>
    public async ValueTask<AggregatorDeduplicationConfig> GetConfigAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty || this._keyValueStore is null)
        {
            return new();
        }

        string? rawJson = await this._keyValueStore
            .GetStringAsync(workspaceId, TableName, SectionName, VariableName, null, cancellationToken)
            .ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(rawJson))
        {
            return new();
        }

        try
        {
            return JsonSerializer.Deserialize<AggregatorDeduplicationConfig>(rawJson, _jsonOptions) ?? new();
        }
        catch (JsonException exception)
        {
            LogConfigDeserializeFailed(this._logger, workspaceId, exception);
            return new();
        }
    }

    /// <inheritdoc/>
    public async ValueTask SetConfigAsync(
        Guid workspaceId,
        AggregatorDeduplicationConfig config,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (workspaceId == Guid.Empty || this._keyValueStore is null)
        {
            return;
        }

        string rawJson = JsonSerializer.Serialize(config, _jsonOptions);
        await this._keyValueStore
            .SetAsync(workspaceId, TableName, SectionName, VariableName, rawJson, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public ValueTask<bool> ShouldProcessStreamlabsEventAsync(
        Guid workspaceId,
        string? forValue,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(forValue))
        {
            return ValueTask.FromResult(true);
        }

        string trimmed = forValue.Trim();
        return string.Equals(trimmed, IntegrationProviderIds.Streamlabs, StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "streamlabscharity", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, IntegrationProviderIds.StreamlabsCharity, StringComparison.OrdinalIgnoreCase)
            ? ValueTask.FromResult(true)
            : this.EvaluateRelayedPlatformAsync(workspaceId, trimmed, cancellationToken);
    }

    /// <inheritdoc/>
    public ValueTask<bool> ShouldProcessStreamElementsEventAsync(
        Guid workspaceId,
        string? dataProvider,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(dataProvider))
        {
            return ValueTask.FromResult(true);
        }

        string trimmed = dataProvider.Trim();
        return string.Equals(trimmed, IntegrationProviderIds.StreamElements, StringComparison.OrdinalIgnoreCase)
            ? ValueTask.FromResult(true)
            : this.EvaluateRelayedPlatformAsync(workspaceId, trimmed, cancellationToken);
    }

    /// <summary>
    /// Evaluates whether a relayed event originating from <paramref name="relayedSource"/> should pass
    /// given the workspace's enabled native adapters and explicit opt-out toggles.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="relayedSource">The relayed provider discriminator string.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> when allowed; <see langword="false"/> when suppressed.</returns>
    private async ValueTask<bool> EvaluateRelayedPlatformAsync(
        Guid workspaceId,
        string relayedSource,
        CancellationToken cancellationToken)
    {
        if (workspaceId == Guid.Empty)
        {
            return true;
        }

        string? nativePlatformId = MapRelayedSourceToNativePlatform(relayedSource);
        if (nativePlatformId is null)
        {
            return true;
        }

        bool nativeEnabled = await this.IsNativePlatformEnabledAsync(workspaceId, nativePlatformId, cancellationToken).ConfigureAwait(false);
        if (!nativeEnabled)
        {
            return true;
        }

        AggregatorDeduplicationConfig config = await this.GetConfigAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        return nativePlatformId switch
        {
            _twitchPlatformId => config.AllowRelayedTwitchEvents == true,
            _youtubePlatformId => config.AllowRelayedYouTubeEvents == true,
            _ => true
        };
    }

    /// <summary>
    /// Maps known Streamlabs and StreamElements relayed source values to canonical native platform identifiers.
    /// </summary>
    /// <param name="relayedSource">The trimmed relayed source string.</param>
    /// <returns><c>"twitch"</c>, <c>"youtube"</c>, or <see langword="null"/> when unrecognized.</returns>
    private static string? MapRelayedSourceToNativePlatform(string relayedSource) =>
        relayedSource.ToUpperInvariant() switch
        {
            "TWITCH" or "TWITCH_ACCOUNT" => _twitchPlatformId,
            "YOUTUBE" or "YOUTUBE_ACCOUNT" => _youtubePlatformId,
            _ => null
        };

    /// <summary>
    /// Checks whether the workspace has an active native platform attachment for <paramref name="platformId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The canonical lowercase native platform identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if an attachment exists for the workspace; otherwise <see langword="false"/>.</returns>
    private async ValueTask<bool> IsNativePlatformEnabledAsync(
        Guid workspaceId,
        string platformId,
        CancellationToken cancellationToken)
    {
        if (this._platformRegistry is null)
        {
            return false;
        }

        IReadOnlyList<WorkspacePlatformAttachment> attachments = await this._platformRegistry
            .GetAttachmentsForPlatformAsync(platformId, cancellationToken)
            .ConfigureAwait(false);

        return attachments.Any(attachment => attachment.WorkspaceId == workspaceId);
    }

    /// <summary>
    /// Logs a warning when persisted deduplication JSON cannot be deserialized.
    /// </summary>
    /// <param name="logger">The target logger.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="exception">The deserialization exception.</param>
    [LoggerMessage(
        EventId = 10,
        Level = LogLevel.Warning,
        Message = "Failed to deserialize aggregator deduplication config for workspace {WorkspaceId}; falling back to defaults.")]
    private static partial void LogConfigDeserializeFailed(
        ILogger logger,
        Guid workspaceId,
        Exception exception);
}
