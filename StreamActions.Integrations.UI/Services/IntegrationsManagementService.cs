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

using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Abstractions.Events;
using StreamActions.Abstractions.Localization;
using StreamActions.Abstractions.Overlays;
using StreamActions.Abstractions.Plugins;
using StreamActions.Abstractions.Security;
using StreamActions.Abstractions.Storage;
using StreamActions.Integrations.Charity.DonorDrive;
using StreamActions.Integrations.Charity.JustGiving;
using StreamActions.Integrations.Common;
using StreamActions.Integrations.Social.Threads;
using StreamActions.Integrations.UI.Services.Social;
using StreamActions.Integrations.UI.Services.Webhooks;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace StreamActions.Integrations.UI.Services;

/// <summary>
/// Shared key-value storage keys, plugin prefixes, and masking constants for integrations management.
/// </summary>
public static class IntegrationsManagementKeys
{
    /// <summary>
    /// Tier-B table storing non-secret integration settings and provider enablement fallbacks.
    /// </summary>
    public const string SettingsTableName = "integrations_settings";

    /// <summary>
    /// Tier-B section storing per-provider configuration and enablement fallback flags.
    /// </summary>
    public const string ProvidersSectionName = "providers";

    /// <summary>
    /// Tier-B table storing protected integration secrets and webhook signing credentials.
    /// </summary>
    public const string SecretsTableName = IntegrationWebhookHandlerHelpers.SecretsTableName;

    /// <summary>
    /// Data Protection prefix applied to protected secret payloads written by <see cref="IntegrationsManagementService"/>.
    /// </summary>
    public const string ProtectedSecretPrefix = "dp:v1:";

    /// <summary>
    /// Non-sensitive placeholder rendered in credential inputs whenever a secret is already configured.
    /// </summary>
    public const string SecretMaskPlaceholder = "••••••••";

    /// <summary>
    /// Purpose string passed to <see cref="IDataProtectionProvider.CreateProtector(string)"/> for credential encryption.
    /// </summary>
    public const string DataProtectionPurpose = "StreamActions.Integrations.Credentials.v1";

    /// <summary>
    /// Prefix applied to modular integration plugin identifiers stored in <see cref="IPluginStateStore"/>.
    /// </summary>
    public const string PluginIdPrefix = "integration.";

    /// <summary>
    /// Tier-B table shared with the Discord plugin for content feed routing configuration.
    /// </summary>
    public const string DiscordSettingsTableName = "discord_settings";

    /// <summary>
    /// Tier-B section storing Discord content feed settings.
    /// </summary>
    public const string DiscordContentFeedSectionName = "content_feed";

    /// <summary>
    /// Tier-B variable storing serialized Discord content feed routing JSON.
    /// </summary>
    public const string DiscordContentFeedConfigVariable = "config";

    /// <summary>
    /// Default variable key used for provider tokens when not overridden by a webhook handler convention.
    /// </summary>
    public const string DefaultSecretVariable = "secret";
}

/// <summary>
/// Non-sensitive UI status and webhook metadata for a single external integration provider.
/// </summary>
public sealed record IntegrationProviderStatusModel
{
    /// <summary>
    /// Gets the canonical lowercase provider identifier.
    /// </summary>
    public string? ProviderId { get; init; }

    /// <summary>
    /// Gets the human-readable provider display name.
    /// </summary>
    public string? DisplayName { get; init; }

    /// <summary>
    /// Gets the integration functional area.
    /// </summary>
    public IntegrationArea? Area { get; init; }

    /// <summary>
    /// Gets a value indicating whether the provider is enabled for the active workspace.
    /// </summary>
    public bool? IsEnabled { get; init; }

    /// <summary>
    /// Gets a value indicating whether minimum required credentials or tenant settings are present.
    /// </summary>
    public bool? IsConfigured { get; init; }

    /// <summary>
    /// Gets a value indicating whether a credential secret is stored without ever exposing its raw value.
    /// </summary>
    public bool? HasSecretConfigured { get; init; }

    /// <summary>
    /// Gets the masked placeholder displayed when <see cref="HasSecretConfigured"/> is <see langword="true"/>.
    /// </summary>
    public string? MaskedSecretPlaceholder { get; init; }

    /// <summary>
    /// Gets a value indicating whether this provider accepts a credential secret input.
    /// </summary>
    public bool? SupportsSecret { get; init; }

    /// <summary>
    /// Gets the operator-facing label for the provider's credential secret input.
    /// </summary>
    public string? SecretLabel { get; init; }

    /// <summary>
    /// Gets a value indicating whether this provider exposes a workspace-scoped inbound webhook endpoint.
    /// </summary>
    public bool? SupportsWebhook { get; init; }

    /// <summary>
    /// Gets a value indicating whether this provider relies on inbound HTTPS webhooks requiring public reachability.
    /// </summary>
    public bool? IsWebhookOnly { get; init; }

    /// <summary>
    /// Gets the computed workspace-scoped webhook URL, when <see cref="SupportsWebhook"/> is <see langword="true"/>.
    /// </summary>
    [SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "Webhook URLs are rendered directly in copyable text inputs and may be relative when no public base URI is supplied.")]
    public string? WebhookUrl { get; init; }

    /// <summary>
    /// Gets optional setup guidance or behavioral notes displayed on the provider card.
    /// </summary>
    public string? SetupNote { get; init; }

    /// <summary>
    /// Gets optional realtime socket status text (for example, <c>Connected</c>, <c>Shared</c>, or <c>Idle</c>).
    /// </summary>
    public string? SocketState { get; init; }
}

/// <summary>
/// Per-workspace non-secret configuration for the four charity providers.
/// </summary>
public sealed record CharityProviderSettings
{
    /// <summary>
    /// Gets the optional Tiltify campaign identifier for hybrid polling.
    /// </summary>
    public string? TiltifyCampaignId { get; init; }

    /// <summary>
    /// Gets the optional Tiltify fundraising fact identifier.
    /// </summary>
    public string? TiltifyFactId { get; init; }

    /// <summary>
    /// Gets the selected curated DonorDrive tenant preset identifier, if any.
    /// </summary>
    public string? DonorDrivePresetId { get; init; }

    /// <summary>
    /// Gets the validated DonorDrive HTTPS tenant base URI, if configured.
    /// </summary>
    public Uri? DonorDriveTenantBaseUri { get; init; }

    /// <summary>
    /// Gets the optional DonorDrive participant identifier for polling.
    /// </summary>
    public long? DonorDriveParticipantId { get; init; }

    /// <summary>
    /// Gets the configured DonorDrive poll interval in seconds (minimum <c>15</c>).
    /// </summary>
    public int? DonorDrivePollIntervalSeconds { get; init; }

    /// <summary>
    /// Gets the optional JustGiving fundraising page short name.
    /// </summary>
    public string? JustGivingPageShortName { get; init; }

    /// <summary>
    /// Gets the selected Blackbaud SKY API subscription tier.
    /// </summary>
    public JustGivingApiTiers? JustGivingTier { get; init; }

    /// <summary>
    /// Gets the optional best-effort Streamlabs Charity team slug.
    /// </summary>
    public string? StreamlabsCharityTeamSlug { get; init; }

    /// <summary>
    /// Gets the optional best-effort Streamlabs Charity campaign slug.
    /// </summary>
    public string? StreamlabsCharityCampaignSlug { get; init; }

    /// <summary>
    /// Gets a value indicating whether best-effort Streamlabs Charity REST polling is preferred alongside the shared socket.
    /// </summary>
    public bool? StreamlabsCharityPreferPolling { get; init; }
}

/// <summary>
/// Per-workspace Discord content feed channel routing settings for social media platforms.
/// </summary>
public sealed record DiscordSocialRoutingConfig
{
    /// <summary>
    /// Gets a value indicating whether Discord content feed posting is enabled.
    /// </summary>
    public bool? Enabled { get; init; }

    /// <summary>
    /// Gets the default Discord channel ID for Mastodon items.
    /// </summary>
    public string? MastodonChannelId { get; init; }

    /// <summary>
    /// Gets the default Discord channel ID for Bluesky items.
    /// </summary>
    public string? BlueskyChannelId { get; init; }

    /// <summary>
    /// Gets the default Discord channel ID for Threads items.
    /// </summary>
    public string? ThreadsChannelId { get; init; }

    /// <summary>
    /// Gets the optional Discord channel override for Mastodon posts.
    /// </summary>
    public string? MastodonPostsChannelId { get; init; }

    /// <summary>
    /// Gets the optional Discord channel override for Mastodon mentions.
    /// </summary>
    public string? MastodonMentionsChannelId { get; init; }

    /// <summary>
    /// Gets the optional Discord channel override for Mastodon reposts.
    /// </summary>
    public string? MastodonRepostsChannelId { get; init; }

    /// <summary>
    /// Gets the optional Discord channel override for Bluesky posts.
    /// </summary>
    public string? BlueskyPostsChannelId { get; init; }

    /// <summary>
    /// Gets the optional Discord channel override for Bluesky mentions.
    /// </summary>
    public string? BlueskyMentionsChannelId { get; init; }

    /// <summary>
    /// Gets the optional Discord channel override for Bluesky reposts.
    /// </summary>
    public string? BlueskyRepostsChannelId { get; init; }

    /// <summary>
    /// Gets the optional Discord channel override for Threads posts.
    /// </summary>
    public string? ThreadsPostsChannelId { get; init; }

    /// <summary>
    /// Gets the optional Discord channel override for Threads mentions.
    /// </summary>
    public string? ThreadsMentionsChannelId { get; init; }
}

/// <summary>
/// Per-workspace non-secret social metadata stored alongside <see cref="SocialWorkspaceConfig"/>.
/// </summary>
public sealed record SocialProviderMetadata
{
    /// <summary>
    /// Gets the configured Bluesky authentication mode (<c>oauth</c> or <c>app_password</c>).
    /// </summary>
    public string? BlueskyAuthMode { get; init; }

    /// <summary>
    /// Gets the UTC expiry timestamp of the Threads 60-day long-lived token, if known.
    /// </summary>
    public DateTimeOffset? ThreadsTokenExpiresAtUtc { get; init; }

    /// <summary>
    /// Gets the UTC expiry timestamp of the Threads 90-day private-profile permission grant, if known.
    /// </summary>
    public DateTimeOffset? ThreadsPermissionGrantExpiresAtUtc { get; init; }

    /// <summary>
    /// Gets a value indicating whether the connected Threads profile is private and requires manual 90-day re-authorization.
    /// </summary>
    public bool? ThreadsIsPrivateProfile { get; init; }
}

/// <summary>
/// Computed UI health summary for Meta Threads 60-day token refresh and 90-day private-profile re-authorization.
/// </summary>
public sealed record ThreadsTokenHealthUiModel
{
    /// <summary>
    /// Gets the UTC expiration timestamp for the 60-day long-lived token, if tracked.
    /// </summary>
    public DateTimeOffset? TokenExpiresAtUtc { get; init; }

    /// <summary>
    /// Gets the UTC expiration timestamp for the 90-day private-profile permission grant, if tracked.
    /// </summary>
    public DateTimeOffset? PermissionGrantExpiresAtUtc { get; init; }

    /// <summary>
    /// Gets a value indicating whether the connected profile is private.
    /// </summary>
    public bool? IsPrivateProfile { get; init; }

    /// <summary>
    /// Gets a value indicating whether proactive 60-day token refresh is due.
    /// </summary>
    public bool? NeedsTokenRefresh { get; init; }

    /// <summary>
    /// Gets a value indicating whether manual 90-day private-profile re-authorization is due.
    /// </summary>
    public bool? NeedsManualPrivateProfileReauth { get; init; }

    /// <summary>
    /// Gets remaining whole days until the 60-day token expires, clamped at zero when past due.
    /// </summary>
    public int? DaysUntilTokenExpiry { get; init; }

    /// <summary>
    /// Gets remaining whole days until the 90-day private-profile grant expires, clamped at zero when past due.
    /// </summary>
    public int? DaysUntilPrivateReauth { get; init; }
}

/// <summary>
/// Aggregated view model for the Tips, Memberships, Commerce &amp; Wishlist management page.
/// </summary>
public sealed record TipsOverviewModel
{
    /// <summary>
    /// Gets the active workspace identifier.
    /// </summary>
    public Guid? WorkspaceId { get; init; }

    /// <summary>
    /// Gets status cards for all 8 tips, memberships, commerce, and wishlist providers.
    /// </summary>
    public IReadOnlyList<IntegrationProviderStatusModel>? Providers { get; init; }

    /// <summary>
    /// Gets workspace aggregator deduplication settings for Streamlabs and StreamElements.
    /// </summary>
    public AggregatorDeduplicationConfig? Deduplication { get; init; }

    /// <summary>
    /// Gets a value indicating whether local or LAN HTTPS reverse-proxy/tunnel guidance should be shown.
    /// </summary>
    public bool? RequiresHttpsGuidance { get; init; }

    /// <summary>
    /// Gets the host authority displayed in webhook guidance.
    /// </summary>
    public string? BaseHostDisplay { get; init; }

    /// <summary>
    /// Gets the latest recorded tip entry, if any.
    /// </summary>
    public TipLedgerEntry? LastTip { get; init; }

    /// <summary>
    /// Gets the latest recorded merch order entry, if any.
    /// </summary>
    public MerchOrderLedgerEntry? LastMerch { get; init; }

    /// <summary>
    /// Gets the latest recorded wishlist gift entry, if any.
    /// </summary>
    public WishlistGiftLedgerEntry? LastWishlist { get; init; }

    /// <summary>
    /// Gets active Streamlabs shared Socket.IO connection diagnostics for the workspace.
    /// </summary>
    public IReadOnlyList<StreamlabsSocketConnectionDiagnostics>? StreamlabsSockets { get; init; }
}

/// <summary>
/// Aggregated view model for the Charity Campaigns management page.
/// </summary>
public sealed record CharityOverviewModel
{
    /// <summary>
    /// Gets the active workspace identifier.
    /// </summary>
    public Guid? WorkspaceId { get; init; }

    /// <summary>
    /// Gets status cards for Tiltify, DonorDrive, JustGiving, and Streamlabs Charity.
    /// </summary>
    public IReadOnlyList<IntegrationProviderStatusModel>? Providers { get; init; }

    /// <summary>
    /// Gets persisted charity provider configuration.
    /// </summary>
    public CharityProviderSettings? Settings { get; init; }

    /// <summary>
    /// Gets live charity diagnostics for DonorDrive, JustGiving, and Streamlabs Charity.
    /// </summary>
    public CharityWorkspaceDiagnostics? Diagnostics { get; init; }

    /// <summary>
    /// Gets the curated DonorDrive tenant presets.
    /// </summary>
    public IReadOnlyList<DonorDriveTenantPreset>? DonorDrivePresets { get; init; }

    /// <summary>
    /// Gets a value indicating whether local or LAN HTTPS reverse-proxy/tunnel guidance should be shown for Tiltify webhooks.
    /// </summary>
    public bool? RequiresHttpsGuidance { get; init; }

    /// <summary>
    /// Gets the latest recorded charity donation entry, if any.
    /// </summary>
    public CharityDonationLedgerEntry? LastDonation { get; init; }

    /// <summary>
    /// Gets the latest recorded charity campaign totals, if any.
    /// </summary>
    public CharityCampaignTotalsLedgerEntry? CampaignTotals { get; init; }
}

/// <summary>
/// Aggregated view model for the Social Media management page.
/// </summary>
public sealed record SocialOverviewModel
{
    /// <summary>
    /// Gets the active workspace identifier.
    /// </summary>
    public Guid? WorkspaceId { get; init; }

    /// <summary>
    /// Gets status cards for Mastodon, Bluesky, and Threads.
    /// </summary>
    public IReadOnlyList<IntegrationProviderStatusModel>? Providers { get; init; }

    /// <summary>
    /// Gets persisted social media polling, auto-post, and repost reward configuration.
    /// </summary>
    public SocialWorkspaceConfig? Config { get; init; }

    /// <summary>
    /// Gets non-secret provider metadata including Bluesky auth mode and Threads token timestamps.
    /// </summary>
    public SocialProviderMetadata? Metadata { get; init; }

    /// <summary>
    /// Gets evaluated Threads 60-day token expiry and 90-day private-profile re-authorization health.
    /// </summary>
    public ThreadsTokenHealthUiModel? ThreadsHealth { get; init; }

    /// <summary>
    /// Gets Discord content feed channel routing configuration for social platforms.
    /// </summary>
    public DiscordSocialRoutingConfig? DiscordRouting { get; init; }

    /// <summary>
    /// Gets registered viewer social handles eligible for repost rewards.
    /// </summary>
    public IReadOnlyList<SocialRegisteredHandle>? RegisteredHandles { get; init; }

    /// <summary>
    /// Gets the latest recorded social post, if any.
    /// </summary>
    public SocialLedgerEntry? LastPost { get; init; }

    /// <summary>
    /// Gets the latest recorded social mention, if any.
    /// </summary>
    public SocialLedgerEntry? LastMention { get; init; }

    /// <summary>
    /// Gets the latest recorded social repost, if any.
    /// </summary>
    public SocialLedgerEntry? LastRepost { get; init; }
}

/// <summary>
/// Compact diagnostics snapshot consumed by the dashboard diagnostics widget.
/// </summary>
public sealed record IntegrationsDiagnosticsSnapshot
{
    /// <summary>
    /// Gets the active workspace identifier.
    /// </summary>
    public Guid? WorkspaceId { get; init; }

    /// <summary>
    /// Gets the approximate count of queued inbound webhooks awaiting dispatch.
    /// </summary>
    public int? QueuedWebhooks { get; init; }

    /// <summary>
    /// Gets the formatted latest tip summary or fallback label.
    /// </summary>
    public string? LastTipSummary { get; init; }

    /// <summary>
    /// Gets the formatted latest charity donation summary or fallback label.
    /// </summary>
    public string? LastCharitySummary { get; init; }

    /// <summary>
    /// Gets the Streamlabs realtime socket status label.
    /// </summary>
    public string? StreamlabsSocketState { get; init; }

    /// <summary>
    /// Gets a value indicating whether the active Streamlabs <c>EIO=3</c> socket is shared between Tips and Charity.
    /// </summary>
    public bool? StreamlabsSocketShared { get; init; }

    /// <summary>
    /// Gets the StreamElements realtime socket status label.
    /// </summary>
    public string? StreamElementsSocketState { get; init; }

    /// <summary>
    /// Gets the TipeeeStream realtime socket status label.
    /// </summary>
    public string? TipeeeStreamSocketState { get; init; }

    /// <summary>
    /// Gets Streamlabs Charity polling-versus-socket-only diagnostics.
    /// </summary>
    public StreamlabsCharityDiagnostics? StreamlabsCharity { get; init; }

    /// <summary>
    /// Gets DonorDrive minimum poll interval and <c>304</c> cache hit diagnostics.
    /// </summary>
    public DonorDriveDiagnostics? DonorDrive { get; init; }

    /// <summary>
    /// Gets the JustGiving daily quota snapshot and <c>00:00 UTC</c> countdown.
    /// </summary>
    public JustGivingQuotaSnapshot? JustGiving { get; init; }

    /// <summary>
    /// Gets Threads 60-day token expiry and 90-day private-profile re-authorization health.
    /// </summary>
    public ThreadsTokenHealthUiModel? ThreadsHealth { get; init; }
}

/// <summary>
/// Input parameters for dispatching a synthetic test event through <see cref="IPlatformEventCoordinator"/>.
/// </summary>
public sealed record SyntheticTestEventRequest
{
    /// <summary>
    /// Gets the event kind (<c>tip</c>, <c>membership</c>, <c>charity</c>, <c>merch</c>, <c>wishlist</c>, or <c>social_mention</c>).
    /// </summary>
    public string? EventKind { get; init; }

    /// <summary>
    /// Gets the synthetic supporter or actor display name.
    /// </summary>
    public string? ActorName { get; init; }

    /// <summary>
    /// Gets the optional numeric monetary amount for financial events.
    /// </summary>
    public decimal? Amount { get; init; }

    /// <summary>
    /// Gets the optional ISO-4217 currency code.
    /// </summary>
    public string? CurrencyCode { get; init; }

    /// <summary>
    /// Gets the optional supporter message tested through moderation screening.
    /// </summary>
    public string? MessageText { get; init; }

    /// <summary>
    /// Gets the optional merch or wishlist item name.
    /// </summary>
    public string? ItemName { get; init; }

    /// <summary>
    /// Gets a value indicating whether a synthetic wishlist gift should be masked as a surprise gift.
    /// </summary>
    public bool? IsSurpriseGift { get; init; }

    /// <summary>
    /// Gets an optional canonical provider identifier override.
    /// </summary>
    public string? ProviderId { get; init; }

    /// <summary>
    /// Gets a value indicating whether to also attempt an isolated test drop into an overlay physics cup.
    /// </summary>
    public bool? TriggerOverlayCup { get; init; }

    /// <summary>
    /// Gets the target overlay physics cup slug or identifier when <see cref="TriggerOverlayCup"/> is <see langword="true"/>.
    /// </summary>
    public string? OverlayCupSlug { get; init; }
}

/// <summary>
/// Result returned after executing a synthetic test event through the coordinator and optional overlay cup helper.
/// </summary>
public sealed record SyntheticTestEventResult
{
    /// <summary>
    /// Gets a value indicating whether the event coordinator accepted the synthetic event.
    /// </summary>
    public bool? Accepted { get; init; }

    /// <summary>
    /// Gets a value indicating whether the synthetic event was held by moderation screening.
    /// </summary>
    public bool? WasHeldForModeration { get; init; }

    /// <summary>
    /// Gets a value indicating whether the synthetic event was dropped before processing.
    /// </summary>
    public bool? WasDropped { get; init; }

    /// <summary>
    /// Gets a value indicating whether the actor permission check blocked execution.
    /// </summary>
    public bool? WasBlockedByPermission { get; init; }

    /// <summary>
    /// Gets the normalized event kind dispatched.
    /// </summary>
    public string? EventKind { get; init; }

    /// <summary>
    /// Gets the canonical provider identifier attached to the synthetic event.
    /// </summary>
    public string? ProviderId { get; init; }

    /// <summary>
    /// Gets an optional coordinator diagnostic reason.
    /// </summary>
    public string? Reason { get; init; }

    /// <summary>
    /// Gets a value indicating whether an isolated test overlay cup drop was accepted.
    /// </summary>
    public bool? OverlayCupDropped { get; init; }

    /// <summary>
    /// Gets an optional diagnostic note for the overlay cup drop.
    /// </summary>
    public string? OverlayCupNote { get; init; }
}

/// <summary>
/// Coordinates per-workspace management UI state, protected credential writes, diagnostics,
/// Discord content feed routing, and operator-only synthetic test events for all 15 external integration providers.
/// </summary>
public interface IIntegrationsManagementService
{
    /// <summary>
    /// Loads the Tips, Memberships, Commerce &amp; Wishlist management overview for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The active workspace identifier.</param>
    /// <param name="baseUri">Optional current panel base URI used to construct webhook URLs and HTTPS guidance.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The non-sensitive <see cref="TipsOverviewModel"/>.</returns>
    ValueTask<TipsOverviewModel> GetTipsOverviewAsync(
        Guid workspaceId,
        Uri? baseUri = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Loads the Charity Campaigns management overview for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The active workspace identifier.</param>
    /// <param name="baseUri">Optional current panel base URI used to construct webhook URLs and HTTPS guidance.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The non-sensitive <see cref="CharityOverviewModel"/>.</returns>
    ValueTask<CharityOverviewModel> GetCharityOverviewAsync(
        Guid workspaceId,
        Uri? baseUri = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Loads the Social Media management overview for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The active workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The non-sensitive <see cref="SocialOverviewModel"/>.</returns>
    ValueTask<SocialOverviewModel> GetSocialOverviewAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Loads the compact diagnostics snapshot for the dashboard widget.
    /// </summary>
    /// <param name="workspaceId">The active workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The <see cref="IntegrationsDiagnosticsSnapshot"/>.</returns>
    ValueTask<IntegrationsDiagnosticsSnapshot> GetDiagnosticsSnapshotAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Persists enable/disable state for a single modular integration provider via <see cref="IPluginStateStore"/> with KV fallback.
    /// </summary>
    /// <param name="workspaceId">The active workspace identifier.</param>
    /// <param name="providerId">The canonical lowercase provider identifier.</param>
    /// <param name="isEnabled">Whether the provider should be enabled.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous save operation.</returns>
    ValueTask SaveProviderEnabledAsync(
        Guid workspaceId,
        string providerId,
        bool isEnabled,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Writes or clears a provider credential secret using <see cref="IDataProtectionProvider"/> when available
    /// and registering the value with <see cref="ISecretRedactor"/> without ever returning plaintext to callers.
    /// </summary>
    /// <param name="workspaceId">The active workspace identifier.</param>
    /// <param name="providerId">The canonical lowercase provider identifier.</param>
    /// <param name="secretValue">The new secret value, or blank/mask placeholder to leave unchanged.</param>
    /// <param name="clearExisting">When <see langword="true"/>, removes any stored secret for the provider.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if a secret change was written or cleared; otherwise <see langword="false"/>.</returns>
    ValueTask<bool> SaveProviderSecretAsync(
        Guid workspaceId,
        string providerId,
        string? secretValue,
        bool clearExisting = false,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Persists aggregator deduplication toggles for Streamlabs and StreamElements.
    /// </summary>
    /// <param name="workspaceId">The active workspace identifier.</param>
    /// <param name="config">The deduplication configuration to persist.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous save operation.</returns>
    ValueTask SaveAggregatorDeduplicationAsync(
        Guid workspaceId,
        AggregatorDeduplicationConfig config,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Validates and persists charity provider settings, validating custom DonorDrive HTTPS tenant hosts
    /// and clamping DonorDrive poll intervals to at least 15 seconds.
    /// </summary>
    /// <param name="workspaceId">The active workspace identifier.</param>
    /// <param name="settings">The charity settings to save.</param>
    /// <param name="donorDriveTenantUrlInput">Optional raw DonorDrive tenant URL string requiring validation.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The normalized saved <see cref="CharityProviderSettings"/>.</returns>
    [SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "Raw operator-entered URL strings must be validated before URI construction.")]
    ValueTask<CharityProviderSettings> SaveCharitySettingsAsync(
        Guid workspaceId,
        CharityProviderSettings settings,
        string? donorDriveTenantUrlInput = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Persists social workspace configuration, non-secret provider metadata, and Discord content feed channel routing
    /// while preserving unrelated keys in <c>discord_settings/content_feed/config</c>.
    /// </summary>
    /// <param name="workspaceId">The active workspace identifier.</param>
    /// <param name="config">The social workspace configuration to save.</param>
    /// <param name="metadata">Non-secret social provider metadata to save.</param>
    /// <param name="discordRouting">Discord content feed routing overrides for social platforms.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The normalized saved <see cref="SocialWorkspaceConfig"/>.</returns>
    ValueTask<SocialWorkspaceConfig> SaveSocialSettingsAsync(
        Guid workspaceId,
        SocialWorkspaceConfig config,
        SocialProviderMetadata metadata,
        DiscordSocialRoutingConfig discordRouting,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Evaluates dry-run auto-post previews across Mastodon, Bluesky, and Threads with exact grapheme, character, and UTF-8 byte counts.
    /// </summary>
    /// <param name="workspaceId">The active workspace identifier.</param>
    /// <param name="postTemplate">The template string to preview.</param>
    /// <param name="title">Optional sample stream title.</param>
    /// <param name="game">Optional sample game or category name.</param>
    /// <param name="uptime">Optional sample uptime duration.</param>
    /// <param name="streamUrl">Optional sample stream URI.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of per-platform preview outcomes.</returns>
    ValueTask<IReadOnlyList<SocialAutoPostPreviewItem>> PreviewSocialAutoPostAsync(
        Guid workspaceId,
        string? postTemplate,
        string? title,
        string? game,
        TimeSpan? uptime,
        Uri? streamUrl,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Dispatches an isolated synthetic test event (<c>Metadata["isTest"] = "true"</c>) through <see cref="IPlatformEventCoordinator"/>
    /// and optionally triggers a safe <see cref="IIntegrationOverlayCupHelper"/> test token drop.
    /// </summary>
    /// <param name="workspaceId">The active workspace identifier.</param>
    /// <param name="request">The synthetic test event request.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The coordinator and optional overlay cup drop outcome.</returns>
    ValueTask<SyntheticTestEventResult> SendSyntheticTestEventAsync(
        Guid workspaceId,
        SyntheticTestEventRequest request,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Static UI helpers for formatting gauges, countdowns, webhook URLs, and localized labels.
/// </summary>
public static class IntegrationsUiHelpers
{
    /// <summary>
    /// Computes a clamped percentage value in the range <c>0..100</c>.
    /// </summary>
    /// <param name="used">The consumed count.</param>
    /// <param name="limit">The maximum allowed count.</param>
    /// <returns>The clamped utilization percentage.</returns>
    public static double ComputePercent(int used, int limit) =>
        limit <= 0
            ? 0d
            : Math.Clamp((double)used / limit * 100d, 0d, 100d);

    /// <summary>
    /// Formats a percentage value as an invariant SVG progress-bar width string between <c>0</c> and <c>100</c>.
    /// </summary>
    /// <param name="percent">The percentage value to format.</param>
    /// <returns>An invariant numeric string suitable for an SVG <c>width</c> attribute.</returns>
    public static string FormatSvgBarWidth(double percent) =>
        Math.Clamp(percent, 0d, 100d).ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>
    /// Formats a duration countdown into a compact <c>HHh MMm SSs</c> string.
    /// </summary>
    /// <param name="remaining">The remaining duration.</param>
    /// <returns>The formatted countdown string.</returns>
    public static string FormatCountdown(TimeSpan remaining)
    {
        TimeSpan clamped = remaining < TimeSpan.Zero ? TimeSpan.Zero : remaining;
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{(int)clamped.TotalHours:00}h {clamped.Minutes:00}m {clamped.Seconds:00}s");
    }

    /// <summary>
    /// Determines whether <paramref name="baseUri"/> targets HTTP, loopback, <c>localhost</c>, or a private LAN host
    /// requiring HTTPS reverse-proxy or tunnel guidance for external webhooks.
    /// </summary>
    /// <param name="baseUri">The panel base URI to evaluate.</param>
    /// <returns><see langword="true"/> when HTTPS tunnel or reverse-proxy guidance should be displayed; otherwise <see langword="false"/>.</returns>
    public static bool IsLocalOrLanHost(Uri? baseUri)
    {
        if (baseUri is null || !baseUri.IsAbsoluteUri)
        {
            return true;
        }

        if (!string.Equals(baseUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (baseUri.IsLoopback)
        {
            return true;
        }

        string host = baseUri.IdnHost;
        if (string.IsNullOrWhiteSpace(host)
            || string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".lan", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".home.arpa", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (IPAddress.TryParse(host, out IPAddress? ipAddress))
        {
            if (IPAddress.IsLoopback(ipAddress))
            {
                return true;
            }

            if (ipAddress.AddressFamily == AddressFamily.InterNetwork)
            {
                byte[] bytes = ipAddress.GetAddressBytes();
                return bytes[0] == 10
                    || (bytes[0] == 172 && bytes[1] is >= 16 and <= 31)
                    || (bytes[0] == 192 && bytes[1] == 168)
                    || (bytes[0] == 169 && bytes[1] == 254);
            }

            if (ipAddress.AddressFamily == AddressFamily.InterNetworkV6)
            {
                if (ipAddress.IsIPv6LinkLocal || ipAddress.IsIPv6SiteLocal)
                {
                    return true;
                }

                byte[] bytes = ipAddress.GetAddressBytes();
                return (bytes[0] & 0xFE) == 0xFC;
            }
        }

        return false;
    }

    /// <summary>
    /// Constructs a workspace-scoped inbound integration webhook URL.
    /// </summary>
    /// <param name="baseUri">Optional panel base URI.</param>
    /// <param name="workspaceId">The active workspace identifier.</param>
    /// <param name="providerId">The canonical lowercase provider identifier.</param>
    /// <returns>The absolute webhook URL when <paramref name="baseUri"/> is supplied, or a root-relative path otherwise.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Webhook route provider segments are canonicalized to lowercase invariant.")]
    public static string BuildWebhookUrl(Uri? baseUri, Guid workspaceId, string providerId)
    {
        string normalizedProvider = string.IsNullOrWhiteSpace(providerId)
            ? string.Empty
            : providerId.Trim().ToLowerInvariant();
        string path = $"/webhooks/integrations/{workspaceId:D}/{normalizedProvider}";
        if (baseUri is null || !baseUri.IsAbsoluteUri)
        {
            return path;
        }

        string basePrefix = baseUri.GetLeftPart(UriPartial.Authority).TrimEnd('/');
        return $"{basePrefix}{path}";
    }

    /// <summary>
    /// Resolves a localized UI string from the <c>"integrations"</c> module with a safe fallback when missing.
    /// </summary>
    /// <param name="localizer">Optional localizer instance.</param>
    /// <param name="workspaceId">Optional active workspace identifier.</param>
    /// <param name="key">The dotted localization key.</param>
    /// <param name="fallback">Fallback text when localization is unavailable or unresolved.</param>
    /// <returns>The resolved display string.</returns>
    public static async ValueTask<string> ResolveUiStringAsync(
        IStreamActionsLocalizer? localizer,
        Guid? workspaceId,
        string key,
        string fallback)
    {
        if (localizer is null)
        {
            return fallback;
        }

        string resolved = await localizer.GetUiStringAsync(workspaceId, "integrations", key).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(resolved)
            || string.Equals(resolved, key, StringComparison.Ordinal)
            || string.Equals(resolved, $"integrations.{key}", StringComparison.Ordinal)
            ? fallback
            : resolved;
    }

    /// <summary>
    /// Maps a canonical lowercase provider identifier to its human-readable display name.
    /// </summary>
    /// <param name="providerId">The canonical provider identifier.</param>
    /// <returns>The display name string.</returns>
    public static string GetProviderDisplayName(string? providerId) =>
        providerId?.Trim().ToUpperInvariant() switch
        {
            "STREAMLABS" => "Streamlabs",
            "STREAMELEMENTS" => "StreamElements",
            "TIPEEESTREAM" => "TipeeeStream",
            "KOFI" => "Ko-fi",
            "PATREON" => "Patreon",
            "BUYMEACOFFEE" => "Buy Me a Coffee",
            "FOURTHWALL" => "Fourthwall",
            "THRONE" => "Throne",
            "TILTIFY" => "Tiltify",
            "DONORDRIVE" => "DonorDrive",
            "JUSTGIVING" => "JustGiving",
            "STREAMLABS_CHARITY" => "Streamlabs Charity",
            "MASTODON" => "Mastodon",
            "BLUESKY" => "Bluesky",
            "THREADS" => "Threads",
            _ => providerId?.Trim() ?? string.Empty,
        };
}

/// <summary>
/// Default implementation of <see cref="IIntegrationsManagementService"/> resolving optional host services lazily
/// so startup validation succeeds cleanly with or without database, web, or event coordinator services registered.
/// </summary>
public sealed partial class IntegrationsManagementService : IIntegrationsManagementService
{
    /// <summary>
    /// Describes static UI metadata for a single external integration provider.
    /// </summary>
    /// <param name="ProviderId">The canonical lowercase provider identifier.</param>
    /// <param name="DisplayName">The human-readable display name.</param>
    /// <param name="Area">The integration functional area.</param>
    /// <param name="SupportsSecret">Whether a credential secret input is exposed.</param>
    /// <param name="SecretVariable">The variable name under <see cref="IntegrationsManagementKeys.SecretsTableName"/>.</param>
    /// <param name="SecretLabel">The UI label for the secret input.</param>
    /// <param name="SupportsWebhook">Whether a workspace webhook URL is exposed.</param>
    /// <param name="IsWebhookOnly">Whether the provider requires a publicly reachable HTTPS webhook endpoint.</param>
    /// <param name="SetupNote">Optional concise setup note displayed on the provider card.</param>
    private sealed record ProviderCatalogEntry(
        string ProviderId,
        string DisplayName,
        IntegrationArea Area,
        bool SupportsSecret,
        string SecretVariable,
        string SecretLabel,
        bool SupportsWebhook,
        bool IsWebhookOnly,
        string? SetupNote = null);

    /// <summary>
    /// Shared web-default JSON serializer options.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Catalog of all 15 external integration providers with their secret storage keys and setup metadata.
    /// </summary>
    private static readonly ProviderCatalogEntry[] _catalog =
    [
        new(IntegrationProviderIds.Streamlabs, "Streamlabs", IntegrationArea.Tips, true, "socket_token", "Socket API Token", false, false, "Uses Engine.IO v3 WebSocket and shares one connection with Streamlabs Charity when tokens match."),
        new(IntegrationProviderIds.StreamElements, "StreamElements", IntegrationArea.Tips, true, "jwt_token", "JWT Token", false, false, "Connects over the StreamElements Astro realtime socket for tips, merch, and charity campaign events."),
        new(IntegrationProviderIds.TipeeeStream, "TipeeeStream", IntegrationArea.Tips, true, "api_key", "API Key", false, false, "Connects over the TipeeeStream Socket.IO v2 realtime feed."),
        new(IntegrationProviderIds.KoFi, "Ko-fi", IntegrationArea.Tips, true, IntegrationWebhookHandlerHelpers.VerificationTokenVariable, "Verification Token", true, true, "Requires a publicly reachable HTTPS webhook URL and matches the Ko-fi verification token in constant time."),
        new(IntegrationProviderIds.Patreon, "Patreon", IntegrationArea.Tips, true, IntegrationWebhookHandlerHelpers.WebhookSecretVariable, "Webhook Signing Secret", true, false, "Verifies X-Patreon-Signature (HMAC-MD5) over the raw request body."),
        new(IntegrationProviderIds.BuyMeACoffee, "Buy Me a Coffee", IntegrationArea.Tips, true, IntegrationWebhookHandlerHelpers.WebhookSecretVariable, "Webhook Signing Secret", true, true, "Requires a publicly reachable HTTPS webhook URL and verifies X-Signature-Sha256."),
        new(IntegrationProviderIds.Fourthwall, "Fourthwall", IntegrationArea.Tips, true, IntegrationWebhookHandlerHelpers.WebhookSecretVariable, "Dashboard Signing Secret", true, true, "Copy the signing secret directly from the Fourthwall dashboard webhook settings after creating the subscription."),
        new(IntegrationProviderIds.Throne, "Throne", IntegrationArea.Tips, true, IntegrationWebhookHandlerHelpers.PublicKeyVariable, "Ed25519 Public Key (optional override)", true, true, "Validates timestamped Ed25519 signatures (±5 min replay window). Surprise gifts conceal item names and thumbnails."),
        new(IntegrationProviderIds.Tiltify, "Tiltify", IntegrationArea.Charity, true, IntegrationWebhookHandlerHelpers.WebhookSecretVariable, "Webhook Signing Secret", true, true, "Supports hybrid signed webhook delivery alongside periodic campaign, reward, milestone, and fact polling."),
        new(IntegrationProviderIds.DonorDrive, "DonorDrive", IntegrationArea.Charity, false, string.Empty, string.Empty, false, false, "Public HTTPS polling using curated presets or a validated custom HTTPS tenant host (minimum 15s interval with ETag/304 caching)."),
        new(IntegrationProviderIds.JustGiving, "JustGiving", IntegrationArea.Charity, true, "subscription_key", "Bb-Api-Subscription-Key", false, false, "Uses Blackbaud SKY API OAuth2 PKCE (S256) and enforces per-tier UTC daily quota caps resetting at 00:00 UTC."),
        new(IntegrationProviderIds.StreamlabsCharity, "Streamlabs Charity", IntegrationArea.Charity, true, "milestone_widget_token", "Milestone Widget Token (optional / best-effort)", false, false, "Reuses the shared Streamlabs EIO=3 socket automatically. Team/campaign slug and milestone widget polling are optional and best-effort."),
        new(IntegrationProviderIds.Mastodon, "Mastodon", IntegrationArea.Social, true, "access_token", "Access Token", false, false, "Supports custom federated HTTPS instances and honors instance max_characters limits."),
        new(IntegrationProviderIds.Bluesky, "Bluesky", IntegrationArea.Social, true, "access_token", "OAuth Token or App Password", false, false, "Supports OAuth 2.1 or App Password mode against your chosen ATProto PDS (300 graphemes / 3,000 UTF-8 bytes)."),
        new(IntegrationProviderIds.Threads, "Threads", IntegrationArea.Social, true, "access_token", "Long-Lived Access Token", false, false, "Tracks 60-day token expiry and 90-day private-profile manual re-authorization. Repost rewards are unsupported by the upstream API."),
    ];

    /// <summary>
    /// Lookup map of provider catalog metadata keyed case-insensitively by provider identifier.
    /// </summary>
    private static readonly Dictionary<string, ProviderCatalogEntry> _catalogById =
        _catalog.ToDictionary(static entry => entry.ProviderId, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Storage variable name persisting serialized <see cref="CharityProviderSettings"/>.
    /// </summary>
    private const string _charitySettingsVariable = "charity_config";

    /// <summary>
    /// Storage variable name persisting serialized <see cref="SocialProviderMetadata"/>.
    /// </summary>
    private const string _socialMetadataVariable = "social_metadata";

    /// <summary>
    /// Workspace-scoped Tier-B key-value store.
    /// </summary>
    private readonly IWorkspaceKeyValueStore _keyValueStore;

    /// <summary>
    /// Root service provider used to lazily resolve optional host and integration services.
    /// </summary>
    private readonly IServiceProvider _serviceProvider;

    /// <summary>
    /// Clock used for Threads expiry countdowns and synthetic event timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger instance for redacted management diagnostics.
    /// </summary>
    private readonly ILogger<IntegrationsManagementService> _logger;

    /// <summary>
    /// Optional platform sharding settings provider supplying public webhook callback base URLs.
    /// </summary>
    private readonly IPlatformShardingSettingsProvider? _shardingSettingsProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="IntegrationsManagementService"/> class.
    /// </summary>
    /// <param name="keyValueStore">Workspace-scoped Tier-B key-value store.</param>
    /// <param name="serviceProvider">Service provider used to lazily resolve optional services.</param>
    /// <param name="timeProvider">Optional clock instance; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger instance.</param>
    /// <param name="shardingSettingsProvider">Optional platform sharding settings provider supplying <see cref="PlatformShardingSettings.PublicWebhookBaseUrl"/>.</param>
    [ActivatorUtilitiesConstructor]
    public IntegrationsManagementService(
        IWorkspaceKeyValueStore keyValueStore,
        IServiceProvider serviceProvider,
        TimeProvider? timeProvider = null,
        ILogger<IntegrationsManagementService>? logger = null,
        IPlatformShardingSettingsProvider? shardingSettingsProvider = null)
    {
        ArgumentNullException.ThrowIfNull(keyValueStore);
        ArgumentNullException.ThrowIfNull(serviceProvider);

        this._keyValueStore = keyValueStore;
        this._serviceProvider = serviceProvider;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<IntegrationsManagementService>.Instance;
        this._shardingSettingsProvider = shardingSettingsProvider;
    }

    /// <inheritdoc/>
    public async ValueTask<TipsOverviewModel> GetTipsOverviewAsync(
        Guid workspaceId,
        Uri? baseUri = null,
        CancellationToken cancellationToken = default)
    {
        EnsureValidWorkspaceId(workspaceId);

        IWorkspaceAggregatorDeduplicationService? dedupService = this._serviceProvider.GetService<IWorkspaceAggregatorDeduplicationService>();
        IWorkspaceIntegrationLedgerService? ledgerService = this._serviceProvider.GetService<IWorkspaceIntegrationLedgerService>();
        SharedStreamlabsSocketManager? socketManager = this._serviceProvider.GetService<SharedStreamlabsSocketManager>();

        IReadOnlyList<StreamlabsSocketConnectionDiagnostics> sockets = socketManager is not null
            ? await socketManager.GetDiagnosticsAsync(workspaceId, cancellationToken).ConfigureAwait(false)
            : [];
        StreamlabsSocketConnectionDiagnostics? primarySocket = sockets.Count > 0 ? sockets[0] : null;

        string? publicWebhookBasePrefix = await this.ResolvePublicWebhookBasePrefixAsync(cancellationToken).ConfigureAwait(false);
        List<IntegrationProviderStatusModel> providers = [];
        foreach (ProviderCatalogEntry entry in _catalog.Where(static c => c.Area == IntegrationArea.Tips))
        {
            string? socketState = entry.ProviderId switch
            {
                IntegrationProviderIds.Streamlabs => FormatStreamlabsSocketState(primarySocket),
                IntegrationProviderIds.StreamElements => "Idle",
                IntegrationProviderIds.TipeeeStream => "Idle",
                _ => null,
            };

            providers.Add(await this.BuildProviderStatusAsync(workspaceId, entry, baseUri, isConfiguredOverride: null, socketState, cancellationToken, publicWebhookBasePrefix).ConfigureAwait(false));
        }

        AggregatorDeduplicationConfig dedup = dedupService is not null
            ? await dedupService.GetConfigAsync(workspaceId, cancellationToken).ConfigureAwait(false)
            : new();

        TipLedgerEntry? lastTip = ledgerService is not null
            ? await ledgerService.GetLastTipAsync(workspaceId, cancellationToken).ConfigureAwait(false)
            : null;
        MerchOrderLedgerEntry? lastMerch = ledgerService is not null
            ? await ledgerService.GetLastMerchOrderAsync(workspaceId, cancellationToken).ConfigureAwait(false)
            : null;
        WishlistGiftLedgerEntry? lastWishlist = ledgerService is not null
            ? await ledgerService.GetLastWishlistGiftAsync(workspaceId, cancellationToken).ConfigureAwait(false)
            : null;

        bool requiresHttps = IntegrationsUiHelpers.IsLocalOrLanHost(baseUri);
        string? hostDisplay = baseUri is { IsAbsoluteUri: true }
            ? baseUri.GetLeftPart(UriPartial.Authority)
            : null;

        return new TipsOverviewModel
        {
            WorkspaceId = workspaceId,
            Providers = providers,
            Deduplication = dedup,
            RequiresHttpsGuidance = requiresHttps,
            BaseHostDisplay = hostDisplay,
            LastTip = lastTip,
            LastMerch = lastMerch,
            LastWishlist = lastWishlist,
            StreamlabsSockets = sockets,
        };
    }

    /// <inheritdoc/>
    public async ValueTask<CharityOverviewModel> GetCharityOverviewAsync(
        Guid workspaceId,
        Uri? baseUri = null,
        CancellationToken cancellationToken = default)
    {
        EnsureValidWorkspaceId(workspaceId);

        ICharityIntegrationService? charityService = this._serviceProvider.GetService<ICharityIntegrationService>();
        IWorkspaceIntegrationLedgerService? ledgerService = this._serviceProvider.GetService<IWorkspaceIntegrationLedgerService>();

        CharityProviderSettings settings = await this.LoadCharitySettingsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        CharityWorkspaceDiagnostics diagnostics = charityService is not null
            ? await charityService.GetDiagnosticsAsync(workspaceId, cancellationToken).ConfigureAwait(false)
            : this.CreateFallbackCharityDiagnostics(workspaceId, settings);

        if (settings.DonorDriveTenantBaseUri is null && diagnostics.DonorDrive.TenantBaseUri is not null)
        {
            settings = settings with { DonorDriveTenantBaseUri = diagnostics.DonorDrive.TenantBaseUri };
        }

        string? publicWebhookBasePrefix = await this.ResolvePublicWebhookBasePrefixAsync(cancellationToken).ConfigureAwait(false);
        List<IntegrationProviderStatusModel> providers = [];
        foreach (ProviderCatalogEntry entry in _catalog.Where(static c => c.Area == IntegrationArea.Charity))
        {
            bool? configuredOverride = entry.ProviderId switch
            {
                IntegrationProviderIds.DonorDrive => settings.DonorDriveTenantBaseUri is not null || diagnostics.DonorDrive.IsConfigured,
                IntegrationProviderIds.StreamlabsCharity => diagnostics.StreamlabsCharity.IsConfigured
                    || diagnostics.StreamlabsCharity.IsSharedSocketConnected
                    || !string.IsNullOrWhiteSpace(settings.StreamlabsCharityTeamSlug)
                    || !string.IsNullOrWhiteSpace(settings.StreamlabsCharityCampaignSlug),
                _ => null,
            };

            string? socketState = entry.ProviderId == IntegrationProviderIds.StreamlabsCharity
                ? (diagnostics.StreamlabsCharity.FallbackToSocketOnly
                    ? "Socket-only fallback"
                    : diagnostics.StreamlabsCharity.IsSharedSocketConnected
                        ? (diagnostics.StreamlabsCharity.IsSharedWithTips ? "Shared EIO=3 (Tips + Charity)" : "Connected")
                        : "Idle")
                : null;

            providers.Add(await this.BuildProviderStatusAsync(workspaceId, entry, baseUri, configuredOverride, socketState, cancellationToken, publicWebhookBasePrefix).ConfigureAwait(false));
        }

        CharityDonationLedgerEntry? lastDonation = ledgerService is not null
            ? await ledgerService.GetLastCharityDonationAsync(workspaceId, cancellationToken).ConfigureAwait(false)
            : null;
        CharityCampaignTotalsLedgerEntry? campaignTotals = ledgerService is not null
            ? await ledgerService.GetCharityTotalsAsync(workspaceId, cancellationToken).ConfigureAwait(false)
            : null;

        return new CharityOverviewModel
        {
            WorkspaceId = workspaceId,
            Providers = providers,
            Settings = settings,
            Diagnostics = diagnostics,
            DonorDrivePresets = DonorDriveTenantPresets.All,
            RequiresHttpsGuidance = IntegrationsUiHelpers.IsLocalOrLanHost(baseUri),
            LastDonation = lastDonation,
            CampaignTotals = campaignTotals,
        };
    }

    /// <inheritdoc/>
    public async ValueTask<SocialOverviewModel> GetSocialOverviewAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        EnsureValidWorkspaceId(workspaceId);

        ISocialWorkspaceConfigStore? configStore = this._serviceProvider.GetService<ISocialWorkspaceConfigStore>();
        ISocialRepostRewardService? repostService = this._serviceProvider.GetService<ISocialRepostRewardService>();
        IWorkspaceIntegrationLedgerService? ledgerService = this._serviceProvider.GetService<IWorkspaceIntegrationLedgerService>();

        SocialWorkspaceConfig config = configStore is not null
            ? await configStore.GetConfigAsync(workspaceId, cancellationToken).ConfigureAwait(false)
            : SocialWorkspaceConfig.CreateDefault();
        SocialProviderMetadata metadata = await this.LoadSocialMetadataAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        DiscordSocialRoutingConfig discordRouting = await this.LoadDiscordSocialRoutingAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<SocialRegisteredHandle> handles = repostService is not null
            ? await repostService.ListRegisteredHandlesAsync(workspaceId, platformId: null, cancellationToken).ConfigureAwait(false)
            : [];

        List<IntegrationProviderStatusModel> providers = [];
        foreach (ProviderCatalogEntry entry in _catalog.Where(static c => c.Area == IntegrationArea.Social))
        {
            providers.Add(await this.BuildProviderStatusAsync(workspaceId, entry, baseUri: null, isConfiguredOverride: null, socketState: null, cancellationToken).ConfigureAwait(false));
        }

        SocialLedgerEntry? lastPost = ledgerService is not null
            ? await ledgerService.GetLatestSocialByActivityAsync(workspaceId, "post", cancellationToken).ConfigureAwait(false)
            : null;
        SocialLedgerEntry? lastMention = ledgerService is not null
            ? await ledgerService.GetLatestSocialByActivityAsync(workspaceId, "mention", cancellationToken).ConfigureAwait(false)
            : null;
        SocialLedgerEntry? lastRepost = ledgerService is not null
            ? await ledgerService.GetLatestSocialByActivityAsync(workspaceId, "repost", cancellationToken).ConfigureAwait(false)
            : null;

        return new SocialOverviewModel
        {
            WorkspaceId = workspaceId,
            Providers = providers,
            Config = config,
            Metadata = metadata,
            ThreadsHealth = this.EvaluateThreadsHealth(metadata),
            DiscordRouting = discordRouting,
            RegisteredHandles = handles,
            LastPost = lastPost,
            LastMention = lastMention,
            LastRepost = lastRepost,
        };
    }

    /// <inheritdoc/>
    public async ValueTask<IntegrationsDiagnosticsSnapshot> GetDiagnosticsSnapshotAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        EnsureValidWorkspaceId(workspaceId);

        IWorkspaceIntegrationLedgerService? ledgerService = this._serviceProvider.GetService<IWorkspaceIntegrationLedgerService>();
        IIntegrationWebhookDispatcher? webhookDispatcher = this._serviceProvider.GetService<IIntegrationWebhookDispatcher>();
        ICharityIntegrationService? charityService = this._serviceProvider.GetService<ICharityIntegrationService>();
        SharedStreamlabsSocketManager? socketManager = this._serviceProvider.GetService<SharedStreamlabsSocketManager>();

        string tipSummary = "None recorded yet";
        string charitySummary = "None recorded yet";
        if (ledgerService is not null)
        {
            (CultureInfo culture, TimeZoneInfo _) = await ledgerService.GetFormattingOptionsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            TipLedgerEntry? tip = await ledgerService.GetLastTipAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            if (tip is not null)
            {
                string amount = CurrencyAmountHelper.FormatAmount(tip.Amount ?? 0m, tip.Currency, culture);
                string donor = string.IsNullOrWhiteSpace(tip.DonorName) ? "Anonymous" : tip.DonorName.Trim();
                tipSummary = $"{donor} ({amount})";
            }

            CharityDonationLedgerEntry? donation = await ledgerService.GetLastCharityDonationAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            if (donation is not null)
            {
                string amount = CurrencyAmountHelper.FormatAmount(donation.Amount ?? 0m, donation.Currency, culture);
                string donor = string.IsNullOrWhiteSpace(donation.DonorName) ? "Anonymous" : donation.DonorName.Trim();
                charitySummary = $"{donor} ({amount})";
            }
        }

        IReadOnlyList<StreamlabsSocketConnectionDiagnostics> sockets = socketManager is not null
            ? await socketManager.GetDiagnosticsAsync(workspaceId, cancellationToken).ConfigureAwait(false)
            : [];
        StreamlabsSocketConnectionDiagnostics? primarySocket = sockets.Count > 0 ? sockets[0] : null;

        CharityProviderSettings charitySettings = await this.LoadCharitySettingsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        CharityWorkspaceDiagnostics charityDiagnostics = charityService is not null
            ? await charityService.GetDiagnosticsAsync(workspaceId, cancellationToken).ConfigureAwait(false)
            : this.CreateFallbackCharityDiagnostics(workspaceId, charitySettings);

        SocialProviderMetadata socialMetadata = await this.LoadSocialMetadataAsync(workspaceId, cancellationToken).ConfigureAwait(false);

        return new IntegrationsDiagnosticsSnapshot
        {
            WorkspaceId = workspaceId,
            QueuedWebhooks = webhookDispatcher?.QueuedCount ?? 0,
            LastTipSummary = tipSummary,
            LastCharitySummary = charitySummary,
            StreamlabsSocketState = FormatStreamlabsSocketState(primarySocket),
            StreamlabsSocketShared = primarySocket?.IsSharedWithCharity == true || charityDiagnostics.StreamlabsCharity.IsSharedWithTips,
            StreamElementsSocketState = "Idle",
            TipeeeStreamSocketState = "Idle",
            StreamlabsCharity = charityDiagnostics.StreamlabsCharity,
            DonorDrive = charityDiagnostics.DonorDrive,
            JustGiving = charityDiagnostics.JustGiving,
            ThreadsHealth = this.EvaluateThreadsHealth(socialMetadata),
        };
    }

    /// <inheritdoc/>
    public async ValueTask SaveProviderEnabledAsync(
        Guid workspaceId,
        string providerId,
        bool isEnabled,
        CancellationToken cancellationToken = default)
    {
        EnsureValidWorkspaceId(workspaceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);

        string normalizedProvider = NormalizeProviderId(providerId);
        IPluginStateStore? pluginStateStore = this._serviceProvider.GetService<IPluginStateStore>();
        if (pluginStateStore is not null)
        {
            await pluginStateStore
                .SetEnabledAsync(workspaceId, $"{IntegrationsManagementKeys.PluginIdPrefix}{normalizedProvider}", isEnabled, cancellationToken)
                .ConfigureAwait(false);
        }

        await this._keyValueStore
            .SetAsync(
                workspaceId,
                IntegrationsManagementKeys.SettingsTableName,
                IntegrationsManagementKeys.ProvidersSectionName,
                $"enabled:{normalizedProvider}",
                isEnabled ? "true" : "false",
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask<bool> SaveProviderSecretAsync(
        Guid workspaceId,
        string providerId,
        string? secretValue,
        bool clearExisting = false,
        CancellationToken cancellationToken = default)
    {
        EnsureValidWorkspaceId(workspaceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);

        string normalizedProvider = NormalizeProviderId(providerId);
        if (!_catalogById.TryGetValue(normalizedProvider, out ProviderCatalogEntry? entry) || !entry.SupportsSecret)
        {
            return false;
        }

        if (clearExisting)
        {
            _ = await this._keyValueStore
                .DeleteAsync(
                    workspaceId,
                    IntegrationsManagementKeys.SecretsTableName,
                    entry.ProviderId,
                    entry.SecretVariable,
                    cancellationToken)
                .ConfigureAwait(false);
            return true;
        }

        if (string.IsNullOrWhiteSpace(secretValue)
            || string.Equals(secretValue.Trim(), IntegrationsManagementKeys.SecretMaskPlaceholder, StringComparison.Ordinal))
        {
            return false;
        }

        string trimmed = secretValue.Trim();
        ISecretRedactor? redactor = this._serviceProvider.GetService<ISecretRedactor>();
        redactor?.RegisterSecret(trimmed);

        IDataProtectionProvider? dataProtectionProvider = this._serviceProvider.GetService<IDataProtectionProvider>();
        string storedValue = dataProtectionProvider is not null
            ? $"{IntegrationsManagementKeys.ProtectedSecretPrefix}{dataProtectionProvider.CreateProtector(IntegrationsManagementKeys.DataProtectionPurpose).Protect(trimmed)}"
            : trimmed;

        await this._keyValueStore
            .SetAsync(
                workspaceId,
                IntegrationsManagementKeys.SecretsTableName,
                entry.ProviderId,
                entry.SecretVariable,
                storedValue,
                cancellationToken)
            .ConfigureAwait(false);

        string safeNote = redactor?.Redact($"Updated credential secret for provider {entry.ProviderId}.") ?? $"Updated credential secret for provider {entry.ProviderId}.";
        LogSecretUpdated(this._logger, workspaceId, entry.ProviderId, dataProtectionProvider is not null, safeNote);
        return true;
    }

    /// <inheritdoc/>
    public async ValueTask SaveAggregatorDeduplicationAsync(
        Guid workspaceId,
        AggregatorDeduplicationConfig config,
        CancellationToken cancellationToken = default)
    {
        EnsureValidWorkspaceId(workspaceId);
        ArgumentNullException.ThrowIfNull(config);

        IWorkspaceAggregatorDeduplicationService? dedupService = this._serviceProvider.GetService<IWorkspaceAggregatorDeduplicationService>();
        if (dedupService is not null)
        {
            await dedupService.SetConfigAsync(workspaceId, config, cancellationToken).ConfigureAwait(false);
            return;
        }

        string json = JsonSerializer.Serialize(config, _jsonOptions);
        await this._keyValueStore
            .SetAsync(
                workspaceId,
                WorkspaceAggregatorDeduplicationService.TableName,
                WorkspaceAggregatorDeduplicationService.SectionName,
                WorkspaceAggregatorDeduplicationService.VariableName,
                json,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc/>
    [SuppressMessage("Usage", "CA2234:Pass system uri objects instead of strings", Justification = "Validates raw operator-supplied URL strings that may be syntactically invalid URIs.")]
    public async ValueTask<CharityProviderSettings> SaveCharitySettingsAsync(
        Guid workspaceId,
        CharityProviderSettings settings,
        string? donorDriveTenantUrlInput = null,
        CancellationToken cancellationToken = default)
    {
        EnsureValidWorkspaceId(workspaceId);
        ArgumentNullException.ThrowIfNull(settings);

        Uri? validatedTenantUri = settings.DonorDriveTenantBaseUri;
        if (!string.IsNullOrWhiteSpace(donorDriveTenantUrlInput))
        {
            ICharityIntegrationService? charityService = this._serviceProvider.GetService<ICharityIntegrationService>();
            if (charityService is not null)
            {
                validatedTenantUri = await charityService
                    .ValidateAndSaveDonorDriveTenantAsync(workspaceId, donorDriveTenantUrlInput, cancellationToken)
                    .ConfigureAwait(false);
            }
            else if (DonorDriveTenantPresets.ValidateTenantHost(donorDriveTenantUrlInput, out Uri? normalizedUri, out string? error) && normalizedUri is not null)
            {
                validatedTenantUri = normalizedUri;
                await this._keyValueStore
                    .SetAsync(
                        workspaceId,
                        CharityIntegrationService.ConfigTableName,
                        IntegrationProviderIds.DonorDrive,
                        CharityIntegrationService.DonorDriveTenantUrlVariable,
                        normalizedUri.ToString(),
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                throw new ArgumentException(error ?? "Invalid DonorDrive tenant HTTPS URL.", nameof(donorDriveTenantUrlInput));
            }
        }
        else if (!string.IsNullOrWhiteSpace(settings.DonorDrivePresetId))
        {
            DonorDriveTenantPreset? preset = DonorDriveTenantPresets.FindById(settings.DonorDrivePresetId);
            if (preset is not null)
            {
                validatedTenantUri = preset.BaseUri;
                ICharityIntegrationService? charityService = this._serviceProvider.GetService<ICharityIntegrationService>();
                if (charityService is not null)
                {
                    validatedTenantUri = await charityService
                        .ValidateAndSaveDonorDriveTenantAsync(workspaceId, preset.BaseUri.ToString(), cancellationToken)
                        .ConfigureAwait(false);
                }
                else
                {
                    await this._keyValueStore
                        .SetAsync(
                            workspaceId,
                            CharityIntegrationService.ConfigTableName,
                            IntegrationProviderIds.DonorDrive,
                            CharityIntegrationService.DonorDriveTenantUrlVariable,
                            preset.BaseUri.ToString(),
                            cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }

        CharityProviderSettings normalized = settings with
        {
            TiltifyCampaignId = TrimToNull(settings.TiltifyCampaignId),
            TiltifyFactId = TrimToNull(settings.TiltifyFactId),
            DonorDrivePresetId = TrimToNull(settings.DonorDrivePresetId),
            DonorDriveTenantBaseUri = validatedTenantUri,
            DonorDrivePollIntervalSeconds = Math.Max(15, settings.DonorDrivePollIntervalSeconds ?? 15),
            JustGivingPageShortName = TrimToNull(settings.JustGivingPageShortName),
            JustGivingTier = settings.JustGivingTier ?? JustGivingApiTiers.Free,
            StreamlabsCharityTeamSlug = TrimToNull(settings.StreamlabsCharityTeamSlug),
            StreamlabsCharityCampaignSlug = TrimToNull(settings.StreamlabsCharityCampaignSlug),
            StreamlabsCharityPreferPolling = settings.StreamlabsCharityPreferPolling ?? false,
        };

        string json = JsonSerializer.Serialize(normalized, _jsonOptions);
        await this._keyValueStore
            .SetAsync(
                workspaceId,
                IntegrationsManagementKeys.SettingsTableName,
                IntegrationsManagementKeys.ProvidersSectionName,
                _charitySettingsVariable,
                json,
                cancellationToken)
            .ConfigureAwait(false);

        return normalized;
    }

    /// <inheritdoc/>
    public async ValueTask<SocialWorkspaceConfig> SaveSocialSettingsAsync(
        Guid workspaceId,
        SocialWorkspaceConfig config,
        SocialProviderMetadata metadata,
        DiscordSocialRoutingConfig discordRouting,
        CancellationToken cancellationToken = default)
    {
        EnsureValidWorkspaceId(workspaceId);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(discordRouting);

        SocialWorkspaceConfig normalized = config.Normalize();
        ISocialWorkspaceConfigStore? configStore = this._serviceProvider.GetService<ISocialWorkspaceConfigStore>();
        if (configStore is not null)
        {
            normalized = await configStore.SaveConfigAsync(workspaceId, normalized, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await this._keyValueStore
                .SetAsync(
                    workspaceId,
                    SocialWorkspaceDefaults.SettingsTableName,
                    SocialWorkspaceDefaults.SocialSectionName,
                    SocialWorkspaceDefaults.ConfigVariableName,
                    JsonSerializer.Serialize(normalized, _jsonOptions),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        SocialProviderMetadata normalizedMetadata = metadata with
        {
            BlueskyAuthMode = string.Equals(metadata.BlueskyAuthMode, "app_password", StringComparison.OrdinalIgnoreCase)
                ? "app_password"
                : "oauth",
            ThreadsIsPrivateProfile = metadata.ThreadsIsPrivateProfile ?? false,
        };
        await this._keyValueStore
            .SetAsync(
                workspaceId,
                IntegrationsManagementKeys.SettingsTableName,
                IntegrationsManagementKeys.ProvidersSectionName,
                _socialMetadataVariable,
                JsonSerializer.Serialize(normalizedMetadata, _jsonOptions),
                cancellationToken)
            .ConfigureAwait(false);

        await this.SaveDiscordSocialRoutingAsync(workspaceId, discordRouting, cancellationToken).ConfigureAwait(false);
        return normalized;
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<SocialAutoPostPreviewItem>> PreviewSocialAutoPostAsync(
        Guid workspaceId,
        string? postTemplate,
        string? title,
        string? game,
        TimeSpan? uptime,
        Uri? streamUrl,
        CancellationToken cancellationToken = default)
    {
        ISocialAutoPostService? autoPostService = this._serviceProvider.GetService<ISocialAutoPostService>();
        if (autoPostService is not null)
        {
            return await autoPostService
                .PreviewAutoPostAsync(workspaceId, postTemplate, title, game, uptime, streamUrl, cancellationToken)
                .ConfigureAwait(false);
        }

        string template = string.IsNullOrWhiteSpace(postTemplate)
            ? SocialWorkspaceDefaults.DefaultGoLiveTemplate
            : postTemplate;
        string rendered = template
            .Replace("{title}", title?.Trim() ?? string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("{game}", game?.Trim() ?? string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("{uptime}", uptime.HasValue ? $"{(int)uptime.Value.TotalHours}h {uptime.Value.Minutes:00}m" : "0m", StringComparison.OrdinalIgnoreCase)
            .Replace("{stream_url}", streamUrl?.ToString() ?? string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("{nl}", "\n", StringComparison.OrdinalIgnoreCase)
            .Trim();

        SocialWorkspaceConfig defaults = SocialWorkspaceConfig.CreateDefault();
        return
        [
            SocialPostTextFormatter.Evaluate(IntegrationProviderIds.Mastodon, "Mastodon", rendered, defaults.GetPlatform(IntegrationProviderIds.Mastodon)),
            SocialPostTextFormatter.Evaluate(IntegrationProviderIds.Bluesky, "Bluesky", rendered, defaults.GetPlatform(IntegrationProviderIds.Bluesky)),
            SocialPostTextFormatter.Evaluate(IntegrationProviderIds.Threads, "Threads", rendered, defaults.GetPlatform(IntegrationProviderIds.Threads)),
        ];
    }

    /// <inheritdoc/>
    public async ValueTask<SyntheticTestEventResult> SendSyntheticTestEventAsync(
        Guid workspaceId,
        SyntheticTestEventRequest request,
        CancellationToken cancellationToken = default)
    {
        EnsureValidWorkspaceId(workspaceId);
        ArgumentNullException.ThrowIfNull(request);

        string kind = NormalizeSyntheticKind(request.EventKind);
        string providerId = !string.IsNullOrWhiteSpace(request.ProviderId)
            ? NormalizeProviderId(request.ProviderId)
            : GetDefaultSyntheticProvider(kind);
        string actorName = string.IsNullOrWhiteSpace(request.ActorName) ? "Test Supporter" : request.ActorName.Trim();
        string currency = CurrencyAmountHelper.NormalizeCurrencyCode(request.CurrencyCode);
        DateTimeOffset now = this._timeProvider.GetUtcNow().ToUniversalTime();
        bool isSurpriseGift = string.Equals(kind, "wishlist", StringComparison.Ordinal) && request.IsSurpriseGift == true;

        IntegrationArea area = kind switch
        {
            "charity" => IntegrationArea.Charity,
            "social_mention" => IntegrationArea.Social,
            _ => IntegrationArea.Tips,
        };

        Dictionary<string, string> metadata = new(StringComparer.OrdinalIgnoreCase)
        {
            ["isTest"] = "true",
            [IntegrationMetadataKeys.ProviderId] = providerId,
            ["provider"] = providerId,
            [IntegrationMetadataKeys.Area] = area.ToString(),
            [IntegrationMetadataKeys.DonorName] = actorName,
            [IntegrationMetadataKeys.ExternalEventId] = $"synthetic-{Guid.NewGuid():N}",
            [IntegrationMetadataKeys.TimestampUtc] = now.ToString("O", CultureInfo.InvariantCulture),
        };

        if (request.Amount.HasValue)
        {
            string formatted = request.Amount.Value.ToString(CultureInfo.InvariantCulture);
            metadata[IntegrationMetadataKeys.Amount] = formatted;
            metadata["amount"] = formatted;
            metadata[IntegrationMetadataKeys.CurrencyCode] = currency;
            metadata["currency"] = currency;
        }

        if (!string.IsNullOrWhiteSpace(request.MessageText))
        {
            metadata[IntegrationMetadataKeys.Message] = request.MessageText.Trim();
        }

        if (isSurpriseGift)
        {
            metadata[IntegrationMetadataKeys.ItemName] = WorkspaceIntegrationLedgerService.SurpriseGiftMask;
            metadata["is_surprise_gift"] = "true";
        }
        else if (!string.IsNullOrWhiteSpace(request.ItemName))
        {
            metadata[IntegrationMetadataKeys.ItemName] = request.ItemName.Trim();
        }

        NormalizedPlatformEvent syntheticEvent = new(
            WorkspaceId: workspaceId,
            PlatformId: providerId,
            PlatformOrigin: PlatformEventOrigin.Primary,
            ChannelId: providerId,
            ChannelLogin: providerId,
            MessageId: $"synthetic:{kind}:{Guid.NewGuid():N}",
            EventType: kind,
            ActorDisplayName: actorName,
            ViewerMessageText: string.IsNullOrWhiteSpace(request.MessageText) ? null : request.MessageText.Trim(),
            OccurredAtUtc: now,
            Metadata: metadata);

        IPlatformEventCoordinator? coordinator = this._serviceProvider.GetService<IPlatformEventCoordinator>();
        if (coordinator is null)
        {
            return new SyntheticTestEventResult
            {
                Accepted = false,
                WasHeldForModeration = false,
                WasDropped = true,
                WasBlockedByPermission = false,
                EventKind = kind,
                ProviderId = providerId,
                Reason = "Event coordinator is not available.",
                OverlayCupDropped = false,
            };
        }

        PlatformEventProcessingResult outcome = await coordinator
            .ProcessEventAsync(syntheticEvent, cancellationToken)
            .ConfigureAwait(false);

        bool cupDropped = false;
        string? cupNote = null;
        if (request.TriggerOverlayCup == true && !string.IsNullOrWhiteSpace(request.OverlayCupSlug))
        {
            IIntegrationOverlayCupHelper? cupHelper = this._serviceProvider.GetService<IIntegrationOverlayCupHelper>();
            if (cupHelper is not null)
            {
                CupDropResult cupResult = await cupHelper
                    .DropSafeTokensAsync(
                        new CupDropRequest(
                            workspaceId,
                            request.OverlayCupSlug.Trim(),
                            [new CupTokenVisual(ProviderIconKey: $"integration.{providerId}", Label: actorName)],
                            ActorDisplayName: actorName,
                            Amount: request.Amount,
                            SourcePlatform: providerId,
                            IsTest: true),
                        cancellationToken)
                    .ConfigureAwait(false);
                cupDropped = cupResult.Accepted;
                cupNote = cupResult.Accepted ? "Dropped isolated test cup token." : cupResult.RejectionReason;
            }
            else
            {
                cupNote = "Overlay cup helper is unavailable.";
            }
        }

        return new SyntheticTestEventResult
        {
            Accepted = outcome.Accepted,
            WasHeldForModeration = outcome.WasHeldForModeration,
            WasDropped = outcome.WasDropped,
            WasBlockedByPermission = outcome.WasBlockedByPermission,
            EventKind = kind,
            ProviderId = providerId,
            Reason = outcome.Reason,
            OverlayCupDropped = cupDropped,
            OverlayCupNote = cupNote,
        };
    }

    /// <summary>
    /// Builds a non-sensitive <see cref="IntegrationProviderStatusModel"/> for a catalog entry without ever exposing raw secrets.
    /// </summary>
    /// <param name="workspaceId">The active workspace identifier.</param>
    /// <param name="entry">Static catalog metadata for the provider.</param>
    /// <param name="baseUri">Optional panel base URI for webhook construction.</param>
    /// <param name="isConfiguredOverride">Optional override for providers configured via non-secret settings.</param>
    /// <param name="socketState">Optional realtime socket state label.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <param name="publicWebhookBasePrefix">Optional normalized public webhook base URL prefix overriding <paramref name="baseUri"/>.</param>
    /// <returns>The non-sensitive provider status model.</returns>
    private async ValueTask<IntegrationProviderStatusModel> BuildProviderStatusAsync(
        Guid workspaceId,
        ProviderCatalogEntry entry,
        Uri? baseUri,
        bool? isConfiguredOverride,
        string? socketState,
        CancellationToken cancellationToken,
        string? publicWebhookBasePrefix = null)
    {
        bool isEnabled = await this.GetProviderEnabledAsync(workspaceId, entry.ProviderId, cancellationToken).ConfigureAwait(false);
        bool hasSecret = false;
        if (entry.SupportsSecret)
        {
            string? stored = await this._keyValueStore
                .GetStringAsync(
                    workspaceId,
                    IntegrationsManagementKeys.SecretsTableName,
                    entry.ProviderId,
                    entry.SecretVariable,
                    defaultValue: null,
                    cancellationToken)
                .ConfigureAwait(false);
            hasSecret = !string.IsNullOrWhiteSpace(stored);
        }

        bool isConfigured = isConfiguredOverride ?? hasSecret;
        string? webhookUrl = null;
        if (entry.SupportsWebhook)
        {
            webhookUrl = publicWebhookBasePrefix is not null
                ? $"{publicWebhookBasePrefix}{IntegrationsUiHelpers.BuildWebhookUrl(baseUri: null, workspaceId, entry.ProviderId)}"
                : IntegrationsUiHelpers.BuildWebhookUrl(baseUri, workspaceId, entry.ProviderId);
        }

        return new IntegrationProviderStatusModel
        {
            ProviderId = entry.ProviderId,
            DisplayName = entry.DisplayName,
            Area = entry.Area,
            IsEnabled = isEnabled,
            IsConfigured = isConfigured,
            HasSecretConfigured = hasSecret,
            MaskedSecretPlaceholder = hasSecret ? IntegrationsManagementKeys.SecretMaskPlaceholder : null,
            SupportsSecret = entry.SupportsSecret,
            SecretLabel = entry.SecretLabel,
            SupportsWebhook = entry.SupportsWebhook,
            IsWebhookOnly = entry.IsWebhookOnly,
            WebhookUrl = webhookUrl,
            SetupNote = entry.SetupNote,
            SocketState = socketState,
        };
    }

    /// <summary>
    /// Resolves the normalized public webhook base URL prefix from <see cref="IPlatformShardingSettingsProvider"/>, when configured.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The trimmed absolute HTTP or HTTPS base URL prefix without a trailing slash, or <see langword="null"/> when unset or invalid.</returns>
    private async ValueTask<string?> ResolvePublicWebhookBasePrefixAsync(CancellationToken cancellationToken)
    {
        IPlatformShardingSettingsProvider? settingsProvider = this._shardingSettingsProvider
            ?? this._serviceProvider.GetService<IPlatformShardingSettingsProvider>();
        if (settingsProvider is null)
        {
            return null;
        }

        PlatformShardingSettings settings = await settingsProvider
            .GetSettingsAsync(cancellationToken)
            .ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(settings.PublicWebhookBaseUrl)
            ? null
            : !Uri.TryCreate(settings.PublicWebhookBaseUrl.Trim(), UriKind.Absolute, out Uri? configuredUri)
            || (!string.Equals(configuredUri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(configuredUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            ? null
            : configuredUri.GetLeftPart(UriPartial.Path).TrimEnd('/');
    }

    /// <summary>
    /// Resolves provider enablement from <see cref="IPluginStateStore"/> with KV fallback.
    /// </summary>
    /// <param name="workspaceId">The active workspace identifier.</param>
    /// <param name="providerId">The canonical lowercase provider identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> when enabled; otherwise <see langword="false"/>.</returns>
    private async ValueTask<bool> GetProviderEnabledAsync(
        Guid workspaceId,
        string providerId,
        CancellationToken cancellationToken)
    {
        IPluginStateStore? pluginStateStore = this._serviceProvider.GetService<IPluginStateStore>();
        if (pluginStateStore is not null)
        {
            PluginWorkspaceState? state = await pluginStateStore
                .GetStateAsync(workspaceId, $"{IntegrationsManagementKeys.PluginIdPrefix}{providerId}", cancellationToken)
                .ConfigureAwait(false);
            if (state is not null)
            {
                return state.IsEnabled;
            }
        }

        return await this._keyValueStore
            .GetBoolAsync(
                workspaceId,
                IntegrationsManagementKeys.SettingsTableName,
                IntegrationsManagementKeys.ProvidersSectionName,
                $"enabled:{providerId}",
                defaultValue: false,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Loads persisted non-secret charity provider settings from Tier-B KV storage.
    /// </summary>
    /// <param name="workspaceId">The active workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The loaded settings or default values.</returns>
    private async ValueTask<CharityProviderSettings> LoadCharitySettingsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        string? rawJson = await this._keyValueStore
            .GetStringAsync(
                workspaceId,
                IntegrationsManagementKeys.SettingsTableName,
                IntegrationsManagementKeys.ProvidersSectionName,
                _charitySettingsVariable,
                defaultValue: null,
                cancellationToken)
            .ConfigureAwait(false);

        CharityProviderSettings settings = new()
        {
            DonorDrivePollIntervalSeconds = 15,
            JustGivingTier = JustGivingApiTiers.Free,
            StreamlabsCharityPreferPolling = false,
        };

        if (!string.IsNullOrWhiteSpace(rawJson))
        {
            try
            {
                settings = JsonSerializer.Deserialize<CharityProviderSettings>(rawJson, _jsonOptions) ?? settings;
            }
            catch (JsonException)
            {
                settings = new()
                {
                    DonorDrivePollIntervalSeconds = 15,
                    JustGivingTier = JustGivingApiTiers.Free,
                    StreamlabsCharityPreferPolling = false,
                };
            }
        }

        if (settings.DonorDriveTenantBaseUri is null)
        {
            string? tenantRaw = await this._keyValueStore
                .GetStringAsync(
                    workspaceId,
                    CharityIntegrationService.ConfigTableName,
                    IntegrationProviderIds.DonorDrive,
                    CharityIntegrationService.DonorDriveTenantUrlVariable,
                    defaultValue: null,
                    cancellationToken)
                .ConfigureAwait(false);
            if (Uri.TryCreate(tenantRaw, UriKind.Absolute, out Uri? parsedTenant))
            {
                settings = settings with { DonorDriveTenantBaseUri = parsedTenant };
            }
        }

        return settings;
    }

    /// <summary>
    /// Builds fallback charity diagnostics when <see cref="ICharityIntegrationService"/> is not registered in DI.
    /// </summary>
    /// <param name="workspaceId">The active workspace identifier.</param>
    /// <param name="settings">Loaded charity settings.</param>
    /// <returns>A safe default <see cref="CharityWorkspaceDiagnostics"/> record.</returns>
    private CharityWorkspaceDiagnostics CreateFallbackCharityDiagnostics(Guid workspaceId, CharityProviderSettings settings)
    {
        DateTimeOffset now = this._timeProvider.GetUtcNow().ToUniversalTime();
        DateTimeOffset nextReset = new(now.Year, now.Month, now.Day, 0, 0, 0, TimeSpan.Zero);
        nextReset = nextReset.AddDays(1);
        JustGivingApiTiers tier = settings.JustGivingTier ?? JustGivingApiTiers.Free;
        int dailyLimit = tier switch
        {
            JustGivingApiTiers.Standard => 25_000,
            JustGivingApiTiers.Partner => 500_000,
            JustGivingApiTiers.Free => 1_000,
            _ => 1_000,
        };

        return new CharityWorkspaceDiagnostics(
            workspaceId,
            new DonorDriveDiagnostics(
                settings.DonorDriveTenantBaseUri is not null,
                settings.DonorDriveTenantBaseUri,
                TimeSpan.FromSeconds(Math.Max(15, settings.DonorDrivePollIntervalSeconds ?? 15)),
                TotalPolls: 0,
                NotModified304Hits: 0,
                LastETag: null,
                LastPollUtc: null),
            new JustGivingQuotaSnapshot(
                tier,
                dailyLimit,
                DailyUsed: 0,
                DailyRemaining: dailyLimit,
                nextReset,
                nextReset - now,
                CallsInLastSecond: 0,
                MaxCallsPerSecond: 10,
                RetryAfterUntilUtc: null,
                IsQuotaExhaustedHalted: false,
                HaltReason: null),
            new StreamlabsCharityDiagnostics(
                !string.IsNullOrWhiteSpace(settings.StreamlabsCharityTeamSlug)
                    || !string.IsNullOrWhiteSpace(settings.StreamlabsCharityCampaignSlug),
                IsSharedSocketConnected: false,
                IsSharedWithTips: false,
                IsEndpointUnavailable: false,
                FallbackToSocketOnly: false,
                TimeSpan.FromSeconds(30),
                DeduplicatedDonationsCount: 0,
                LastPollUtc: null,
                LastError: null));
    }

    /// <summary>
    /// Loads non-secret social provider metadata from Tier-B KV storage.
    /// </summary>
    /// <param name="workspaceId">The active workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The loaded metadata record.</returns>
    private async ValueTask<SocialProviderMetadata> LoadSocialMetadataAsync(
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        string? rawJson = await this._keyValueStore
            .GetStringAsync(
                workspaceId,
                IntegrationsManagementKeys.SettingsTableName,
                IntegrationsManagementKeys.ProvidersSectionName,
                _socialMetadataVariable,
                defaultValue: null,
                cancellationToken)
            .ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(rawJson))
        {
            return new()
            {
                BlueskyAuthMode = "oauth",
                ThreadsIsPrivateProfile = false,
            };
        }

        try
        {
            SocialProviderMetadata? parsed = JsonSerializer.Deserialize<SocialProviderMetadata>(rawJson, _jsonOptions);
            return parsed ?? new()
            {
                BlueskyAuthMode = "oauth",
                ThreadsIsPrivateProfile = false,
            };
        }
        catch (JsonException)
        {
            return new()
            {
                BlueskyAuthMode = "oauth",
                ThreadsIsPrivateProfile = false,
            };
        }
    }

    /// <summary>
    /// Evaluates Threads 60-day token expiry and 90-day private-profile manual re-authorization indicators.
    /// </summary>
    /// <param name="metadata">Stored social provider metadata.</param>
    /// <returns>The computed <see cref="ThreadsTokenHealthUiModel"/>.</returns>
    private ThreadsTokenHealthUiModel EvaluateThreadsHealth(SocialProviderMetadata metadata)
    {
        DateTimeOffset now = this._timeProvider.GetUtcNow().ToUniversalTime();
        bool isPrivate = metadata.ThreadsIsPrivateProfile == true;
        bool needsRefresh = metadata.ThreadsTokenExpiresAtUtc.HasValue
            && metadata.ThreadsTokenExpiresAtUtc.Value <= now + ThreadsClient.DefaultTokenRefreshLeadTime;
        bool needsReauth = isPrivate
            && metadata.ThreadsPermissionGrantExpiresAtUtc.HasValue
            && metadata.ThreadsPermissionGrantExpiresAtUtc.Value <= now + ThreadsClient.DefaultPrivateReauthLeadTime;

        int? tokenDays = metadata.ThreadsTokenExpiresAtUtc.HasValue
            ? Math.Max(0, (int)Math.Ceiling((metadata.ThreadsTokenExpiresAtUtc.Value - now).TotalDays))
            : null;
        int? reauthDays = isPrivate && metadata.ThreadsPermissionGrantExpiresAtUtc.HasValue
            ? Math.Max(0, (int)Math.Ceiling((metadata.ThreadsPermissionGrantExpiresAtUtc.Value - now).TotalDays))
            : null;

        return new ThreadsTokenHealthUiModel
        {
            TokenExpiresAtUtc = metadata.ThreadsTokenExpiresAtUtc,
            PermissionGrantExpiresAtUtc = metadata.ThreadsPermissionGrantExpiresAtUtc,
            IsPrivateProfile = isPrivate,
            NeedsTokenRefresh = needsRefresh,
            NeedsManualPrivateProfileReauth = needsReauth,
            DaysUntilTokenExpiry = tokenDays,
            DaysUntilPrivateReauth = reauthDays,
        };
    }

    /// <summary>
    /// Reads social platform routing fields from <c>discord_settings/content_feed/config</c>.
    /// </summary>
    /// <param name="workspaceId">The active workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The extracted <see cref="DiscordSocialRoutingConfig"/>.</returns>
    private async ValueTask<DiscordSocialRoutingConfig> LoadDiscordSocialRoutingAsync(
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        string? rawJson = await this._keyValueStore
            .GetStringAsync(
                workspaceId,
                IntegrationsManagementKeys.DiscordSettingsTableName,
                IntegrationsManagementKeys.DiscordContentFeedSectionName,
                IntegrationsManagementKeys.DiscordContentFeedConfigVariable,
                defaultValue: null,
                cancellationToken)
            .ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(rawJson))
        {
            return new() { Enabled = false };
        }

        try
        {
            if (JsonNode.Parse(rawJson) is not JsonObject root)
            {
                return new() { Enabled = false };
            }

            JsonObject? platformChannels = root["platformChannelIds"] as JsonObject;
            JsonObject? activityChannels = root["platformActivityChannelIds"] as JsonObject;

            return new DiscordSocialRoutingConfig
            {
                Enabled = root["enabled"]?.GetValue<bool>() ?? false,
                MastodonChannelId = ReadJsonString(platformChannels, IntegrationProviderIds.Mastodon),
                BlueskyChannelId = ReadJsonString(platformChannels, IntegrationProviderIds.Bluesky),
                ThreadsChannelId = ReadJsonString(platformChannels, IntegrationProviderIds.Threads),
                MastodonPostsChannelId = ReadNestedJsonString(activityChannels, IntegrationProviderIds.Mastodon, "posts"),
                MastodonMentionsChannelId = ReadNestedJsonString(activityChannels, IntegrationProviderIds.Mastodon, "mentions"),
                MastodonRepostsChannelId = ReadNestedJsonString(activityChannels, IntegrationProviderIds.Mastodon, "reposts"),
                BlueskyPostsChannelId = ReadNestedJsonString(activityChannels, IntegrationProviderIds.Bluesky, "posts"),
                BlueskyMentionsChannelId = ReadNestedJsonString(activityChannels, IntegrationProviderIds.Bluesky, "mentions"),
                BlueskyRepostsChannelId = ReadNestedJsonString(activityChannels, IntegrationProviderIds.Bluesky, "reposts"),
                ThreadsPostsChannelId = ReadNestedJsonString(activityChannels, IntegrationProviderIds.Threads, "posts"),
                ThreadsMentionsChannelId = ReadNestedJsonString(activityChannels, IntegrationProviderIds.Threads, "mentions"),
            };
        }
        catch (JsonException)
        {
            return new() { Enabled = false };
        }
    }

    /// <summary>
    /// Merges social Discord content feed channel mappings into <c>discord_settings/content_feed/config</c>
    /// while preserving all unrelated keys (such as Twitch clips, YouTube videos, and polling limits).
    /// </summary>
    /// <param name="workspaceId">The active workspace identifier.</param>
    /// <param name="routing">Social Discord routing configuration.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous write.</returns>
    private async ValueTask SaveDiscordSocialRoutingAsync(
        Guid workspaceId,
        DiscordSocialRoutingConfig routing,
        CancellationToken cancellationToken)
    {
        string? existingJson = await this._keyValueStore
            .GetStringAsync(
                workspaceId,
                IntegrationsManagementKeys.DiscordSettingsTableName,
                IntegrationsManagementKeys.DiscordContentFeedSectionName,
                IntegrationsManagementKeys.DiscordContentFeedConfigVariable,
                defaultValue: null,
                cancellationToken)
            .ConfigureAwait(false);

        JsonObject root;
        if (!string.IsNullOrWhiteSpace(existingJson))
        {
            try
            {
                root = JsonNode.Parse(existingJson) as JsonObject ?? [];
            }
            catch (JsonException)
            {
                root = [];
            }
        }
        else
        {
            root = [];
        }

        root["enabled"] = routing.Enabled == true;
        if (!root.ContainsKey("maxItemsPerPoll"))
        {
            root["maxItemsPerPoll"] = 5;
        }

        JsonObject platformChannels = root["platformChannelIds"] as JsonObject ?? [];
        SetOrRemoveJsonString(platformChannels, IntegrationProviderIds.Mastodon, routing.MastodonChannelId);
        SetOrRemoveJsonString(platformChannels, IntegrationProviderIds.Bluesky, routing.BlueskyChannelId);
        SetOrRemoveJsonString(platformChannels, IntegrationProviderIds.Threads, routing.ThreadsChannelId);
        root["platformChannelIds"] = platformChannels;

        JsonObject activityChannels = root["platformActivityChannelIds"] as JsonObject ?? [];
        UpdatePlatformActivityMap(
            activityChannels,
            IntegrationProviderIds.Mastodon,
            [
                ("posts", routing.MastodonPostsChannelId),
                ("mentions", routing.MastodonMentionsChannelId),
                ("reposts", routing.MastodonRepostsChannelId),
            ]);
        UpdatePlatformActivityMap(
            activityChannels,
            IntegrationProviderIds.Bluesky,
            [
                ("posts", routing.BlueskyPostsChannelId),
                ("mentions", routing.BlueskyMentionsChannelId),
                ("reposts", routing.BlueskyRepostsChannelId),
            ]);
        UpdatePlatformActivityMap(
            activityChannels,
            IntegrationProviderIds.Threads,
            [
                ("posts", routing.ThreadsPostsChannelId),
                ("mentions", routing.ThreadsMentionsChannelId),
            ]);
        root["platformActivityChannelIds"] = activityChannels;

        await this._keyValueStore
            .SetAsync(
                workspaceId,
                IntegrationsManagementKeys.DiscordSettingsTableName,
                IntegrationsManagementKeys.DiscordContentFeedSectionName,
                IntegrationsManagementKeys.DiscordContentFeedConfigVariable,
                root.ToJsonString(_jsonOptions),
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Updates per-activity Discord channel overrides for a single social platform without disturbing unrelated keys.
    /// </summary>
    /// <param name="activityChannels">Parent <c>platformActivityChannelIds</c> JSON object.</param>
    /// <param name="platformId">Canonical lowercase platform identifier.</param>
    /// <param name="entries">Activity key and channel ID pairs.</param>
    private static void UpdatePlatformActivityMap(
        JsonObject activityChannels,
        string platformId,
        ReadOnlySpan<(string Key, string? Value)> entries)
    {
        JsonObject map = activityChannels[platformId] as JsonObject ?? [];
        foreach ((string key, string? value) in entries)
        {
            SetOrRemoveJsonString(map, key, value);
        }

        if (map.Count > 0)
        {
            activityChannels[platformId] = map;
        }
        else
        {
            _ = activityChannels.Remove(platformId);
        }
    }

    /// <summary>
    /// Writes a trimmed string property to a <see cref="JsonObject"/> or removes the key when blank.
    /// </summary>
    /// <param name="target">The target JSON object.</param>
    /// <param name="key">The property name.</param>
    /// <param name="value">The candidate string value.</param>
    private static void SetOrRemoveJsonString(JsonObject target, string key, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            _ = target.Remove(key);
        }
        else
        {
            target[key] = value.Trim();
        }
    }

    /// <summary>
    /// Reads a string value from a nullable <see cref="JsonObject"/>.
    /// </summary>
    /// <param name="source">The source JSON object.</param>
    /// <param name="key">The property key.</param>
    /// <returns>The string value or <see langword="null"/>.</returns>
    private static string? ReadJsonString(JsonObject? source, string key) =>
        source is not null && source.TryGetPropertyValue(key, out JsonNode? node) && node is JsonValue value && value.TryGetValue(out string? text)
            ? TrimToNull(text)
            : null;

    /// <summary>
    /// Reads a nested string value from a two-level <see cref="JsonObject"/>.
    /// </summary>
    /// <param name="source">The outer JSON object.</param>
    /// <param name="outerKey">The outer key (platform ID).</param>
    /// <param name="innerKey">The inner key (activity type).</param>
    /// <returns>The string value or <see langword="null"/>.</returns>
    private static string? ReadNestedJsonString(JsonObject? source, string outerKey, string innerKey) =>
        source?[outerKey] is JsonObject inner ? ReadJsonString(inner, innerKey) : null;

    /// <summary>
    /// Formats a human-readable connection state label for a Streamlabs shared Socket.IO connection.
    /// </summary>
    /// <param name="socket">Optional socket diagnostic snapshot.</param>
    /// <returns>The socket status label.</returns>
    private static string FormatStreamlabsSocketState(StreamlabsSocketConnectionDiagnostics? socket) =>
        socket is not { IsConnected: true }
            ? "Idle"
            : socket.IsSharedWithCharity
                ? "Shared EIO=3 (Tips + Charity)"
                : "Connected";

    /// <summary>
    /// Canonicalizes a provider identifier to lowercase invariant form.
    /// </summary>
    /// <param name="providerId">The raw provider identifier.</param>
    /// <returns>The lowercase canonical provider identifier.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Integration provider identifiers are canonicalized to lowercase invariant.")]
    private static string NormalizeProviderId(string providerId) =>
        providerId.Trim().ToLowerInvariant();

    /// <summary>
    /// Normalizes a synthetic event kind selector into one of the six supported canonical kinds.
    /// </summary>
    /// <param name="rawKind">The raw event kind string.</param>
    /// <returns>The canonical event kind.</returns>
    private static string NormalizeSyntheticKind(string? rawKind) =>
        rawKind?.Trim().ToUpperInvariant() switch
        {
            "MEMBERSHIP" => "membership",
            "CHARITY" => "charity",
            "MERCH" => "merch",
            "WISHLIST" => "wishlist",
            "SOCIAL_MENTION" => "social_mention",
            _ => "tip",
        };

    /// <summary>
    /// Returns the default provider identifier associated with a synthetic test event kind.
    /// </summary>
    /// <param name="kind">The normalized synthetic event kind.</param>
    /// <returns>The canonical lowercase provider identifier.</returns>
    private static string GetDefaultSyntheticProvider(string kind) =>
        kind switch
        {
            "membership" => IntegrationProviderIds.Patreon,
            "charity" => IntegrationProviderIds.Tiltify,
            "merch" => IntegrationProviderIds.Fourthwall,
            "wishlist" => IntegrationProviderIds.Throne,
            "social_mention" => IntegrationProviderIds.Bluesky,
            _ => IntegrationProviderIds.Streamlabs,
        };

    /// <summary>
    /// Validates that <paramref name="workspaceId"/> is non-empty.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier to validate.</param>
    private static void EnsureValidWorkspaceId(Guid workspaceId)
    {
        if (workspaceId == Guid.Empty)
        {
            throw new ArgumentException("Workspace ID must not be empty.", nameof(workspaceId));
        }
    }

    /// <summary>
    /// Trims <paramref name="value"/> and maps blank values to <see langword="null"/>.
    /// </summary>
    /// <param name="value">The raw input string.</param>
    /// <returns>The trimmed string, or <see langword="null"/>.</returns>
    private static string? TrimToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>
    /// Logs a redacted diagnostic notice when a provider secret is updated.
    /// </summary>
    /// <param name="logger">The target logger.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="providerId">The canonical lowercase provider identifier.</param>
    /// <param name="isDataProtected">Whether <see cref="IDataProtectionProvider"/> protected the payload.</param>
    /// <param name="redactedMessage">The already-redacted message text.</param>
    [LoggerMessage(
        EventId = 20,
        Level = LogLevel.Information,
        Message = "Credential secret updated for workspace {WorkspaceId}, provider {ProviderId} (protected={IsDataProtected}): {RedactedMessage}")]
    private static partial void LogSecretUpdated(
        ILogger logger,
        Guid workspaceId,
        string providerId,
        bool isDataProtected,
        string redactedMessage);
}
