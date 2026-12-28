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
using StreamActions.Abstractions.Events;
using StreamActions.Integrations.Common;
using StreamActions.Integrations.Tips.StreamElements;
using StreamActions.Integrations.Tips.Streamlabs;
using StreamActions.Integrations.Tips.TipeeeStream;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace StreamActions.Integrations.UI.Services;

/// <summary>
/// Normalizes realtime events from Streamlabs, Streamlabs Charity, StreamElements, and TipeeeStream
/// into <see cref="NormalizedPlatformEvent"/> instances and forwards allowed events to <see cref="IPlatformEventCoordinator"/>.
/// </summary>
public interface IRealtimeTipNormalizationService
{
    /// <summary>
    /// Normalizes a standard Streamlabs donation into a <c>"tip"</c> event (<c>core.stream.tip</c>).
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="donation">The parsed Streamlabs donation.</param>
    /// <param name="channelId">Optional channel identifier override.</param>
    /// <param name="channelLogin">Optional channel login override.</param>
    /// <returns>The normalized <see cref="NormalizedPlatformEvent"/>.</returns>
    NormalizedPlatformEvent NormalizeStreamlabsDonation(
        Guid workspaceId,
        StreamlabsDonation donation,
        string? channelId = null,
        string? channelLogin = null);

    /// <summary>
    /// Normalizes a Streamlabs Charity donation into a <c>"charity"</c> event (<c>core.stream.charity_donation</c>),
    /// never emitting it as a standard tip event.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="donation">The parsed Streamlabs Charity donation.</param>
    /// <param name="channelId">Optional channel identifier override.</param>
    /// <param name="channelLogin">Optional channel login override.</param>
    /// <returns>The normalized <see cref="NormalizedPlatformEvent"/>.</returns>
    NormalizedPlatformEvent NormalizeStreamlabsCharityDonation(
        Guid workspaceId,
        StreamlabsCharityDonation donation,
        string? channelId = null,
        string? channelLogin = null);

    /// <summary>
    /// Normalizes a supported StreamElements Astro activity (<c>tip</c>, <c>merch</c>, or <c>charityCampaignDonation</c>)
    /// into a <see cref="NormalizedPlatformEvent"/>.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="activity">The parsed StreamElements activity.</param>
    /// <param name="channelId">Optional channel identifier override.</param>
    /// <param name="channelLogin">Optional channel login override.</param>
    /// <returns>The normalized event, or <see langword="null"/> if the activity type is not mapped.</returns>
    NormalizedPlatformEvent? NormalizeStreamElementsActivity(
        Guid workspaceId,
        StreamElementsActivity activity,
        string? channelId = null,
        string? channelLogin = null);

    /// <summary>
    /// Normalizes a TipeeeStream donation into a <c>"tip"</c> event (<c>core.stream.tip</c>).
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="donation">The parsed TipeeeStream donation.</param>
    /// <param name="channelId">Optional channel identifier override.</param>
    /// <param name="channelLogin">Optional channel login override.</param>
    /// <returns>The normalized <see cref="NormalizedPlatformEvent"/>.</returns>
    NormalizedPlatformEvent NormalizeTipeeeStreamDonation(
        Guid workspaceId,
        TipeeeStreamEvent donation,
        string? channelId = null,
        string? channelLogin = null);

    /// <summary>
    /// Normalizes and forwards a Streamlabs donation to <see cref="IPlatformEventCoordinator"/>.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="donation">The parsed Streamlabs donation.</param>
    /// <param name="channelId">Optional channel identifier override.</param>
    /// <param name="channelLogin">Optional channel login override.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The processing result returned by the event coordinator.</returns>
    ValueTask<PlatformEventProcessingResult> ProcessStreamlabsDonationAsync(
        Guid workspaceId,
        StreamlabsDonation donation,
        string? channelId = null,
        string? channelLogin = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Normalizes and forwards a Streamlabs Charity donation to <see cref="IPlatformEventCoordinator"/>.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="donation">The parsed Streamlabs Charity donation.</param>
    /// <param name="channelId">Optional channel identifier override.</param>
    /// <param name="channelLogin">Optional channel login override.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The processing result returned by the event coordinator.</returns>
    ValueTask<PlatformEventProcessingResult> ProcessStreamlabsCharityDonationAsync(
        Guid workspaceId,
        StreamlabsCharityDonation donation,
        string? channelId = null,
        string? channelLogin = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Evaluates aggregator deduplication for a relayed Streamlabs event and forwards it when allowed.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="relayedEvent">The relayed Streamlabs socket event.</param>
    /// <param name="channelId">Optional channel identifier override.</param>
    /// <param name="channelLogin">Optional channel login override.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The processing result, or a dropped result when suppressed by deduplication.</returns>
    ValueTask<PlatformEventProcessingResult> ProcessStreamlabsRelayedEventAsync(
        Guid workspaceId,
        StreamlabsRelayedEvent relayedEvent,
        string? channelId = null,
        string? channelLogin = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Evaluates aggregator deduplication for a StreamElements activity and forwards supported normalized events when allowed.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="activity">The parsed StreamElements activity.</param>
    /// <param name="channelId">Optional channel identifier override.</param>
    /// <param name="channelLogin">Optional channel login override.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The processing result, or a dropped result when suppressed or unsupported.</returns>
    ValueTask<PlatformEventProcessingResult> ProcessStreamElementsActivityAsync(
        Guid workspaceId,
        StreamElementsActivity activity,
        string? channelId = null,
        string? channelLogin = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Normalizes and forwards a TipeeeStream donation to <see cref="IPlatformEventCoordinator"/>.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="donation">The parsed TipeeeStream donation.</param>
    /// <param name="channelId">Optional channel identifier override.</param>
    /// <param name="channelLogin">Optional channel login override.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The processing result returned by the event coordinator.</returns>
    ValueTask<PlatformEventProcessingResult> ProcessTipeeeStreamDonationAsync(
        Guid workspaceId,
        TipeeeStreamEvent donation,
        string? channelId = null,
        string? channelLogin = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Default implementation of <see cref="IRealtimeTipNormalizationService"/>.
/// </summary>
public sealed partial class RealtimeTipNormalizationService : IRealtimeTipNormalizationService
{
    /// <summary>
    /// Diagnostic drop reason returned when a relayed event is suppressed by workspace aggregator deduplication rules.
    /// </summary>
    public const string SuppressedByAggregatorDedupReason = "suppressed_by_aggregator_dedup";

    /// <summary>
    /// Diagnostic drop reason returned when no <see cref="IPlatformEventCoordinator"/> is registered.
    /// </summary>
    public const string MissingEventCoordinatorReason = "missing_event_coordinator";

    /// <summary>
    /// Diagnostic drop reason returned when a StreamElements activity type does not map to a normalized event.
    /// </summary>
    public const string UnsupportedActivityTypeReason = "unsupported_activity_type";

    /// <summary>
    /// Fixed culture used when generating fallback display amounts independent of host locale.
    /// </summary>
    private static readonly CultureInfo _fallbackFormatCulture = CultureInfo.GetCultureInfo("en-US");

    /// <summary>
    /// Optional root service provider used to resolve <see cref="IPlatformEventCoordinator"/> lazily without DI cycles.
    /// </summary>
    private readonly IServiceProvider? _serviceProvider;

    /// <summary>
    /// Optional explicit event coordinator used primarily in unit tests.
    /// </summary>
    private readonly IPlatformEventCoordinator? _eventCoordinator;

    /// <summary>
    /// Per-workspace aggregator deduplication service.
    /// </summary>
    private readonly IWorkspaceAggregatorDeduplicationService _deduplicationService;

    /// <summary>
    /// Clock supplying fallback UTC timestamps when provider payloads omit timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger instance for dispatch diagnostics.
    /// </summary>
    private readonly ILogger<RealtimeTipNormalizationService> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="RealtimeTipNormalizationService"/> class for dependency injection.
    /// </summary>
    /// <param name="serviceProvider">The root service provider used to lazily resolve <see cref="IPlatformEventCoordinator"/>.</param>
    /// <param name="deduplicationService">The workspace aggregator deduplication service.</param>
    /// <param name="timeProvider">Optional clock instance; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger instance.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="serviceProvider"/> or <paramref name="deduplicationService"/> is <see langword="null"/>.</exception>
    [ActivatorUtilitiesConstructor]
    public RealtimeTipNormalizationService(
        IServiceProvider serviceProvider,
        IWorkspaceAggregatorDeduplicationService deduplicationService,
        TimeProvider? timeProvider = null,
        ILogger<RealtimeTipNormalizationService>? logger = null)
        : this(serviceProvider, eventCoordinator: null, deduplicationService, timeProvider, logger) =>
        ArgumentNullException.ThrowIfNull(serviceProvider);

    /// <summary>
    /// Initializes a new instance of the <see cref="RealtimeTipNormalizationService"/> class with explicit test dependencies.
    /// </summary>
    /// <param name="deduplicationService">The workspace aggregator deduplication service.</param>
    /// <param name="eventCoordinator">Optional explicit platform event coordinator.</param>
    /// <param name="timeProvider">Optional clock instance; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger instance.</param>
    internal RealtimeTipNormalizationService(
        IWorkspaceAggregatorDeduplicationService deduplicationService,
        IPlatformEventCoordinator? eventCoordinator,
        TimeProvider? timeProvider = null,
        ILogger<RealtimeTipNormalizationService>? logger = null)
        : this(serviceProvider: null, eventCoordinator, deduplicationService, timeProvider, logger)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="RealtimeTipNormalizationService"/> class.
    /// </summary>
    /// <param name="serviceProvider">Optional root service provider.</param>
    /// <param name="eventCoordinator">Optional explicit platform event coordinator.</param>
    /// <param name="deduplicationService">The workspace aggregator deduplication service.</param>
    /// <param name="timeProvider">Optional clock instance.</param>
    /// <param name="logger">Optional logger instance.</param>
    private RealtimeTipNormalizationService(
        IServiceProvider? serviceProvider,
        IPlatformEventCoordinator? eventCoordinator,
        IWorkspaceAggregatorDeduplicationService deduplicationService,
        TimeProvider? timeProvider,
        ILogger<RealtimeTipNormalizationService>? logger)
    {
        ArgumentNullException.ThrowIfNull(deduplicationService);

        this._serviceProvider = serviceProvider;
        this._eventCoordinator = eventCoordinator;
        this._deduplicationService = deduplicationService;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<RealtimeTipNormalizationService>.Instance;
    }

    /// <inheritdoc/>
    public NormalizedPlatformEvent NormalizeStreamlabsDonation(
        Guid workspaceId,
        StreamlabsDonation donation,
        string? channelId = null,
        string? channelLogin = null)
    {
        ArgumentNullException.ThrowIfNull(donation);

        string currency = CurrencyAmountHelper.NormalizeCurrencyCode(donation.Currency);
        string donorName = NormalizeDisplayName(donation.Name);
        string? formattedAmount = ResolveFormattedAmount(donation.FormattedAmount, donation.Amount, currency);
        DateTimeOffset occurredAtUtc = (donation.CreatedAtUtc ?? this._timeProvider.GetUtcNow()).ToUniversalTime();
        string messageId = BuildMessageId(IntegrationProviderIds.Streamlabs, "donation", donation.Id);

        Dictionary<string, string> metadata = CreateBaseMetadata(
            IntegrationProviderIds.Streamlabs,
            IntegrationArea.Tips,
            donation.Id,
            donation.Amount,
            currency,
            formattedAmount,
            donorName,
            donation.Message,
            donation.IsTest == true,
            occurredAtUtc);

        return new(
            WorkspaceId: workspaceId,
            PlatformId: IntegrationProviderIds.Streamlabs,
            PlatformOrigin: PlatformEventOrigin.Primary,
            ChannelId: NormalizeChannelValue(channelId, IntegrationProviderIds.Streamlabs),
            ChannelLogin: NormalizeChannelValue(channelLogin, IntegrationProviderIds.Streamlabs),
            MessageId: messageId,
            EventType: "tip",
            ActorDisplayName: donorName,
            ViewerMessageText: donation.Message,
            OccurredAtUtc: occurredAtUtc,
            Metadata: metadata);
    }

    /// <inheritdoc/>
    public NormalizedPlatformEvent NormalizeStreamlabsCharityDonation(
        Guid workspaceId,
        StreamlabsCharityDonation donation,
        string? channelId = null,
        string? channelLogin = null)
    {
        ArgumentNullException.ThrowIfNull(donation);

        string currency = CurrencyAmountHelper.NormalizeCurrencyCode(donation.Currency);
        string donorName = NormalizeDisplayName(donation.From);
        string? formattedAmount = ResolveFormattedAmount(donation.FormattedAmount, donation.Amount, currency);
        DateTimeOffset occurredAtUtc = (donation.CreatedAtUtc ?? this._timeProvider.GetUtcNow()).ToUniversalTime();
        string? externalId = !string.IsNullOrWhiteSpace(donation.CharityDonationId)
            ? donation.CharityDonationId
            : donation.Id;
        string messageId = BuildMessageId(IntegrationProviderIds.StreamlabsCharity, "charity", externalId);

        Dictionary<string, string> metadata = CreateBaseMetadata(
            IntegrationProviderIds.StreamlabsCharity,
            IntegrationArea.Charity,
            externalId,
            donation.Amount,
            currency,
            formattedAmount,
            donorName,
            donation.Message,
            donation.IsTest == true,
            occurredAtUtc);

        if (!string.IsNullOrWhiteSpace(donation.ToName))
        {
            string charityName = donation.ToName.Trim();
            metadata["charityName"] = charityName;
            metadata["charity_name"] = charityName;
        }

        if (!string.IsNullOrWhiteSpace(donation.CampaignId))
        {
            metadata[IntegrationMetadataKeys.CampaignId] = donation.CampaignId.Trim();
            metadata["campaignId"] = donation.CampaignId.Trim();
        }

        return new(
            WorkspaceId: workspaceId,
            PlatformId: IntegrationProviderIds.StreamlabsCharity,
            PlatformOrigin: PlatformEventOrigin.Primary,
            ChannelId: NormalizeChannelValue(channelId, IntegrationProviderIds.StreamlabsCharity),
            ChannelLogin: NormalizeChannelValue(channelLogin, IntegrationProviderIds.StreamlabsCharity),
            MessageId: messageId,
            EventType: "charity",
            ActorDisplayName: donorName,
            ViewerMessageText: donation.Message,
            OccurredAtUtc: occurredAtUtc,
            Metadata: metadata);
    }

    /// <inheritdoc/>
    public NormalizedPlatformEvent? NormalizeStreamElementsActivity(
        Guid workspaceId,
        StreamElementsActivity activity,
        string? channelId = null,
        string? channelLogin = null)
    {
        ArgumentNullException.ThrowIfNull(activity);

        if (string.IsNullOrWhiteSpace(activity.Type))
        {
            return null;
        }

        string eventType;
        IntegrationArea area;
        switch (activity.Type.Trim().ToUpperInvariant())
        {
            case "TIP":
                eventType = "tip";
                area = IntegrationArea.Tips;
                break;

            case "MERCH":
                eventType = "merch";
                area = IntegrationArea.Tips;
                break;

            case "CHARITYCAMPAIGNDONATION":
                eventType = "charity";
                area = IntegrationArea.Charity;
                break;

            default:
                return null;
        }

        string provider = NormalizeProvider(activity.Provider, IntegrationProviderIds.StreamElements);
        string currency = CurrencyAmountHelper.NormalizeCurrencyCode(activity.Currency);
        string donorName = NormalizeDisplayName(activity.DisplayName ?? activity.Username);
        string? formattedAmount = ResolveFormattedAmount(null, activity.Amount, currency);
        DateTimeOffset occurredAtUtc = (activity.TimestampUtc ?? this._timeProvider.GetUtcNow()).ToUniversalTime();
        string messageId = BuildMessageId(IntegrationProviderIds.StreamElements, eventType, activity.Id);

        Dictionary<string, string> metadata = CreateBaseMetadata(
            provider,
            area,
            activity.Id,
            activity.Amount,
            currency,
            formattedAmount,
            donorName,
            activity.Message,
            activity.IsTest == true,
            occurredAtUtc);

        if (!string.IsNullOrWhiteSpace(activity.ItemName))
        {
            string itemName = activity.ItemName.Trim();
            metadata[IntegrationMetadataKeys.ItemName] = itemName;
            metadata["itemName"] = itemName;
        }

        if (!string.IsNullOrWhiteSpace(activity.CharityName))
        {
            string charityName = activity.CharityName.Trim();
            metadata["charityName"] = charityName;
            metadata["charity_name"] = charityName;
        }

        return new(
            WorkspaceId: workspaceId,
            PlatformId: IntegrationProviderIds.StreamElements,
            PlatformOrigin: PlatformEventOrigin.Primary,
            ChannelId: NormalizeChannelValue(channelId ?? activity.ChannelId, IntegrationProviderIds.StreamElements),
            ChannelLogin: NormalizeChannelValue(channelLogin ?? activity.ChannelId, IntegrationProviderIds.StreamElements),
            MessageId: messageId,
            EventType: eventType,
            ActorLogin: activity.Username,
            ActorDisplayName: donorName,
            ViewerMessageText: activity.Message,
            OccurredAtUtc: occurredAtUtc,
            Metadata: metadata);
    }

    /// <inheritdoc/>
    public NormalizedPlatformEvent NormalizeTipeeeStreamDonation(
        Guid workspaceId,
        TipeeeStreamEvent donation,
        string? channelId = null,
        string? channelLogin = null)
    {
        ArgumentNullException.ThrowIfNull(donation);

        string currency = CurrencyAmountHelper.NormalizeCurrencyCode(donation.Currency);
        string donorName = NormalizeDisplayName(donation.Username);
        string? formattedAmount = ResolveFormattedAmount(donation.FormattedAmount, donation.Amount, currency);
        DateTimeOffset occurredAtUtc = (donation.CreatedAtUtc ?? this._timeProvider.GetUtcNow()).ToUniversalTime();
        string? externalId = !string.IsNullOrWhiteSpace(donation.Id) ? donation.Id : donation.Ref;
        string messageId = BuildMessageId(IntegrationProviderIds.TipeeeStream, "donation", externalId);

        Dictionary<string, string> metadata = CreateBaseMetadata(
            IntegrationProviderIds.TipeeeStream,
            IntegrationArea.Tips,
            externalId,
            donation.Amount,
            currency,
            formattedAmount,
            donorName,
            donation.Message,
            isTest: false,
            occurredAtUtc);

        return new(
            WorkspaceId: workspaceId,
            PlatformId: IntegrationProviderIds.TipeeeStream,
            PlatformOrigin: PlatformEventOrigin.Primary,
            ChannelId: NormalizeChannelValue(channelId, IntegrationProviderIds.TipeeeStream),
            ChannelLogin: NormalizeChannelValue(channelLogin, IntegrationProviderIds.TipeeeStream),
            MessageId: messageId,
            EventType: "tip",
            ActorLogin: donation.Username,
            ActorDisplayName: donorName,
            ViewerMessageText: donation.Message,
            OccurredAtUtc: occurredAtUtc,
            Metadata: metadata);
    }

    /// <inheritdoc/>
    public ValueTask<PlatformEventProcessingResult> ProcessStreamlabsDonationAsync(
        Guid workspaceId,
        StreamlabsDonation donation,
        string? channelId = null,
        string? channelLogin = null,
        CancellationToken cancellationToken = default)
    {
        NormalizedPlatformEvent normalized = this.NormalizeStreamlabsDonation(workspaceId, donation, channelId, channelLogin);
        return this.ForwardToCoordinatorAsync(normalized, cancellationToken);
    }

    /// <inheritdoc/>
    public ValueTask<PlatformEventProcessingResult> ProcessStreamlabsCharityDonationAsync(
        Guid workspaceId,
        StreamlabsCharityDonation donation,
        string? channelId = null,
        string? channelLogin = null,
        CancellationToken cancellationToken = default)
    {
        NormalizedPlatformEvent normalized = this.NormalizeStreamlabsCharityDonation(workspaceId, donation, channelId, channelLogin);
        return this.ForwardToCoordinatorAsync(normalized, cancellationToken);
    }

    /// <inheritdoc/>
    public async ValueTask<PlatformEventProcessingResult> ProcessStreamlabsRelayedEventAsync(
        Guid workspaceId,
        StreamlabsRelayedEvent relayedEvent,
        string? channelId = null,
        string? channelLogin = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(relayedEvent);

        bool allowed = await this._deduplicationService
            .ShouldProcessStreamlabsEventAsync(workspaceId, relayedEvent.For, cancellationToken)
            .ConfigureAwait(false);
        if (!allowed)
        {
            return new(Accepted: false, WasDropped: true, Reason: SuppressedByAggregatorDedupReason);
        }

        string provider = NormalizeProvider(relayedEvent.For, IntegrationProviderIds.Streamlabs);
        string eventType = string.IsNullOrWhiteSpace(relayedEvent.Type) ? "relayed" : relayedEvent.Type.Trim();
        DateTimeOffset occurredAtUtc = this._timeProvider.GetUtcNow().ToUniversalTime();

        Dictionary<string, string> metadata = new(StringComparer.OrdinalIgnoreCase)
        {
            [IntegrationMetadataKeys.ProviderId] = IntegrationProviderIds.Streamlabs,
            ["provider"] = provider,
            ["relayed"] = "true",
            ["isTest"] = "false",
            [IntegrationMetadataKeys.TimestampUtc] = occurredAtUtc.ToString("O", CultureInfo.InvariantCulture)
        };

        if (!string.IsNullOrWhiteSpace(relayedEvent.RawMessageJson))
        {
            metadata["rawMessage"] = relayedEvent.RawMessageJson;
        }

        NormalizedPlatformEvent normalized = new(
            WorkspaceId: workspaceId,
            PlatformId: IntegrationProviderIds.Streamlabs,
            PlatformOrigin: PlatformEventOrigin.Primary,
            ChannelId: NormalizeChannelValue(channelId, IntegrationProviderIds.Streamlabs),
            ChannelLogin: NormalizeChannelValue(channelLogin, IntegrationProviderIds.Streamlabs),
            MessageId: BuildMessageId(IntegrationProviderIds.Streamlabs, eventType, externalId: null),
            EventType: eventType,
            OccurredAtUtc: occurredAtUtc,
            Metadata: metadata);

        return await this.ForwardToCoordinatorAsync(normalized, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask<PlatformEventProcessingResult> ProcessStreamElementsActivityAsync(
        Guid workspaceId,
        StreamElementsActivity activity,
        string? channelId = null,
        string? channelLogin = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(activity);

        bool allowed = await this._deduplicationService
            .ShouldProcessStreamElementsEventAsync(workspaceId, activity.Provider, cancellationToken)
            .ConfigureAwait(false);
        if (!allowed)
        {
            return new(Accepted: false, WasDropped: true, Reason: SuppressedByAggregatorDedupReason);
        }

        NormalizedPlatformEvent? normalized = this.NormalizeStreamElementsActivity(workspaceId, activity, channelId, channelLogin);
        return normalized is null
            ? new(Accepted: false, WasDropped: true, Reason: UnsupportedActivityTypeReason)
            : await this.ForwardToCoordinatorAsync(normalized, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public ValueTask<PlatformEventProcessingResult> ProcessTipeeeStreamDonationAsync(
        Guid workspaceId,
        TipeeeStreamEvent donation,
        string? channelId = null,
        string? channelLogin = null,
        CancellationToken cancellationToken = default)
    {
        NormalizedPlatformEvent normalized = this.NormalizeTipeeeStreamDonation(workspaceId, donation, channelId, channelLogin);
        return this.ForwardToCoordinatorAsync(normalized, cancellationToken);
    }

    /// <summary>
    /// Forwards a normalized event to the resolved <see cref="IPlatformEventCoordinator"/>.
    /// </summary>
    /// <param name="platformEvent">The normalized event payload.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The processing outcome from the coordinator, or a dropped result when unavailable.</returns>
    private ValueTask<PlatformEventProcessingResult> ForwardToCoordinatorAsync(
        NormalizedPlatformEvent platformEvent,
        CancellationToken cancellationToken)
    {
        IPlatformEventCoordinator? coordinator = this._eventCoordinator
            ?? this._serviceProvider?.GetService<IPlatformEventCoordinator>();
        if (coordinator is null)
        {
            LogMissingCoordinator(this._logger, platformEvent.WorkspaceId, platformEvent.PlatformId, platformEvent.EventType);
            return ValueTask.FromResult(new PlatformEventProcessingResult(Accepted: false, WasDropped: true, Reason: MissingEventCoordinatorReason));
        }

        return coordinator.ProcessEventAsync(platformEvent, cancellationToken);
    }

    /// <summary>
    /// Creates the standardized metadata dictionary attached to normalized tip, merch, and charity events.
    /// </summary>
    /// <param name="provider">The canonical provider identifier.</param>
    /// <param name="area">The integration functional area.</param>
    /// <param name="externalId">Optional external event identifier.</param>
    /// <param name="amount">Optional decimal monetary amount.</param>
    /// <param name="currency">Normalized ISO-4217 currency code.</param>
    /// <param name="formattedAmount">Optional pre-formatted monetary string.</param>
    /// <param name="donorName">Normalized supporter display name.</param>
    /// <param name="message">Optional supporter message.</param>
    /// <param name="isTest">Whether the event represents a synthetic test event.</param>
    /// <param name="occurredAtUtc">The UTC timestamp associated with the event.</param>
    /// <returns>A mutable case-insensitive metadata dictionary.</returns>
    private static Dictionary<string, string> CreateBaseMetadata(
        string provider,
        IntegrationArea area,
        string? externalId,
        decimal? amount,
        string currency,
        string? formattedAmount,
        string donorName,
        string? message,
        bool isTest,
        DateTimeOffset occurredAtUtc)
    {
        Dictionary<string, string> metadata = new(StringComparer.OrdinalIgnoreCase)
        {
            [IntegrationMetadataKeys.ProviderId] = provider,
            ["provider"] = provider,
            [IntegrationMetadataKeys.Area] = area.ToString(),
            [IntegrationMetadataKeys.CurrencyCode] = currency,
            ["currency"] = currency,
            [IntegrationMetadataKeys.DonorName] = donorName,
            ["donorName"] = donorName,
            ["isTest"] = isTest ? "true" : "false",
            [IntegrationMetadataKeys.TimestampUtc] = occurredAtUtc.ToString("O", CultureInfo.InvariantCulture)
        };

        if (!string.IsNullOrWhiteSpace(externalId))
        {
            metadata[IntegrationMetadataKeys.ExternalEventId] = externalId.Trim();
        }

        if (amount.HasValue)
        {
            string formattedNumeric = amount.Value.ToString(CultureInfo.InvariantCulture);
            metadata[IntegrationMetadataKeys.Amount] = formattedNumeric;
            metadata["amount"] = formattedNumeric;
        }

        if (!string.IsNullOrWhiteSpace(formattedAmount))
        {
            metadata["formattedAmount"] = formattedAmount.Trim();
        }

        if (!string.IsNullOrWhiteSpace(message))
        {
            metadata[IntegrationMetadataKeys.Message] = message.Trim();
        }

        return metadata;
    }

    /// <summary>
    /// Formats a fallback display amount using a fixed neutral culture when the provider omits <c>formattedAmount</c>.
    /// </summary>
    /// <param name="providerFormatted">The provider-supplied formatted amount, if any.</param>
    /// <param name="amount">The decimal amount, if available.</param>
    /// <param name="currency">The normalized ISO-4217 currency code.</param>
    /// <returns>The formatted amount string, or <see langword="null"/> when unavailable.</returns>
    private static string? ResolveFormattedAmount(string? providerFormatted, decimal? amount, string currency) =>
        !string.IsNullOrWhiteSpace(providerFormatted)
            ? providerFormatted.Trim()
            : amount.HasValue
            ? CurrencyAmountHelper.FormatAmount(amount.Value, currency, _fallbackFormatCulture)
            : null;

    /// <summary>
    /// Normalizes a supporter display name, falling back to <c>"Anonymous"</c>.
    /// </summary>
    /// <param name="name">The raw supporter name.</param>
    /// <returns>The trimmed display name or <c>"Anonymous"</c>.</returns>
    private static string NormalizeDisplayName(string? name) =>
        string.IsNullOrWhiteSpace(name) ? "Anonymous" : name.Trim();

    /// <summary>
    /// Normalizes a channel identifier or login string, falling back to the provider identifier.
    /// </summary>
    /// <param name="value">The candidate channel value.</param>
    /// <param name="fallbackProviderId">The fallback provider identifier.</param>
    /// <returns>The trimmed channel value.</returns>
    private static string NormalizeChannelValue(string? value, string fallbackProviderId) =>
        string.IsNullOrWhiteSpace(value) ? fallbackProviderId : value.Trim();

    /// <summary>
    /// Normalizes a provider identifier to lowercase invariant form.
    /// </summary>
    /// <param name="provider">The raw provider identifier.</param>
    /// <param name="fallback">The fallback identifier when blank.</param>
    /// <returns>The normalized lowercase provider identifier.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Integration provider identifiers are canonicalized to lowercase invariant.")]
    private static string NormalizeProvider(string? provider, string fallback) =>
        string.IsNullOrWhiteSpace(provider) ? fallback : provider.Trim().ToLowerInvariant();

    /// <summary>
    /// Builds a deterministic replay-deduplication message identifier when an external event ID is supplied.
    /// </summary>
    /// <param name="provider">The canonical provider identifier.</param>
    /// <param name="eventType">The normalized event type.</param>
    /// <param name="externalId">Optional external event identifier.</param>
    /// <returns>The message identifier string.</returns>
    private static string BuildMessageId(string provider, string eventType, string? externalId) =>
        !string.IsNullOrWhiteSpace(externalId)
            ? $"{provider}:{eventType}:{externalId.Trim()}"
            : $"{provider}:{eventType}:{Guid.NewGuid():N}";

    /// <summary>
    /// Logs a warning when no <see cref="IPlatformEventCoordinator"/> is available to receive a normalized event.
    /// </summary>
    /// <param name="logger">The target logger.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="eventType">The event type.</param>
    [LoggerMessage(
        EventId = 11,
        Level = LogLevel.Warning,
        Message = "No IPlatformEventCoordinator is registered; dropping realtime event for workspace {WorkspaceId} ({PlatformId}/{EventType}).")]
    private static partial void LogMissingCoordinator(ILogger logger, Guid workspaceId, string platformId, string eventType);
}
