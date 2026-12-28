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

namespace StreamActions.Integrations.Common;

/// <summary>
/// Categorizes external integration providers by functional area.
/// </summary>
public enum IntegrationArea
{
    /// <summary>
    /// Tipping, membership, commerce, and gifting providers.
    /// </summary>
    Tips = 0,

    /// <summary>
    /// Charity fundraising providers.
    /// </summary>
    Charity = 1,

    /// <summary>
    /// Social media platforms supporting polling and publishing.
    /// </summary>
    Social = 2
}

/// <summary>
/// Defines canonical provider identifiers and normalized event metadata keys for external integrations.
/// </summary>
public static class IntegrationProviderIds
{
    /// <summary>
    /// Provider identifier for Streamlabs tipping and alerts.
    /// </summary>
    public const string Streamlabs = "streamlabs";

    /// <summary>
    /// Provider identifier for StreamElements tipping and alerts.
    /// </summary>
    public const string StreamElements = "streamelements";

    /// <summary>
    /// Provider identifier for Ko-fi.
    /// </summary>
    public const string KoFi = "kofi";

    /// <summary>
    /// Provider identifier for TipeeeStream.
    /// </summary>
    public const string TipeeeStream = "tipeeestream";

    /// <summary>
    /// Provider identifier for Patreon.
    /// </summary>
    public const string Patreon = "patreon";

    /// <summary>
    /// Provider identifier for Buy Me a Coffee.
    /// </summary>
    public const string BuyMeACoffee = "buymeacoffee";

    /// <summary>
    /// Provider identifier for Fourthwall.
    /// </summary>
    public const string Fourthwall = "fourthwall";

    /// <summary>
    /// Provider identifier for Throne.
    /// </summary>
    public const string Throne = "throne";

    /// <summary>
    /// Provider identifier for Tiltify.
    /// </summary>
    public const string Tiltify = "tiltify";

    /// <summary>
    /// Provider identifier for DonorDrive.
    /// </summary>
    public const string DonorDrive = "donordrive";

    /// <summary>
    /// Provider identifier for JustGiving.
    /// </summary>
    public const string JustGiving = "justgiving";

    /// <summary>
    /// Provider identifier for Streamlabs Charity.
    /// </summary>
    public const string StreamlabsCharity = "streamlabs_charity";

    /// <summary>
    /// Provider identifier for Mastodon.
    /// </summary>
    public const string Mastodon = "mastodon";

    /// <summary>
    /// Provider identifier for Bluesky.
    /// </summary>
    public const string Bluesky = "bluesky";

    /// <summary>
    /// Provider identifier for Threads.
    /// </summary>
    public const string Threads = "threads";

    /// <summary>
    /// Gets the complete ordered list of all 15 canonical integration provider identifiers.
    /// </summary>
    public static IReadOnlyList<string> All { get; } =
    [
        Streamlabs,
        StreamElements,
        KoFi,
        TipeeeStream,
        Patreon,
        BuyMeACoffee,
        Fourthwall,
        Throne,
        Tiltify,
        DonorDrive,
        JustGiving,
        StreamlabsCharity,
        Mastodon,
        Bluesky,
        Threads
    ];
}

/// <summary>
/// Defines standardized metadata keys attached to normalized integration events.
/// </summary>
public static class IntegrationMetadataKeys
{
    /// <summary>
    /// The canonical provider identifier.
    /// </summary>
    public const string ProviderId = "integration.provider_id";

    /// <summary>
    /// The <see cref="IntegrationArea"/> name associated with the event.
    /// </summary>
    public const string Area = "integration.area";

    /// <summary>
    /// The external event or transaction identifier supplied by the provider.
    /// </summary>
    public const string ExternalEventId = "integration.external_event_id";

    /// <summary>
    /// The fundraising campaign identifier for charity events.
    /// </summary>
    public const string CampaignId = "integration.campaign_id";

    /// <summary>
    /// The normalized ISO-4217 currency code.
    /// </summary>
    public const string CurrencyCode = "integration.currency_code";

    /// <summary>
    /// The decimal monetary amount.
    /// </summary>
    public const string Amount = "integration.amount";

    /// <summary>
    /// The integer monetary amount in minor currency units.
    /// </summary>
    public const string AmountMinorUnits = "integration.amount_minor_units";

    /// <summary>
    /// The display name of the supporter, donor, or buyer.
    /// </summary>
    public const string DonorName = "integration.donor_name";

    /// <summary>
    /// The supporter message text attached to the event.
    /// </summary>
    public const string Message = "integration.message";

    /// <summary>
    /// Indicates whether the supporter opted to remain anonymous.
    /// </summary>
    public const string IsAnonymous = "integration.is_anonymous";

    /// <summary>
    /// The purchased product, gift, or reward item name.
    /// </summary>
    public const string ItemName = "integration.item_name";

    /// <summary>
    /// The membership tier name for subscription or patronage events.
    /// </summary>
    public const string TierName = "integration.tier_name";

    /// <summary>
    /// The social item classification name.
    /// </summary>
    public const string SocialItemType = "integration.social_item_type";

    /// <summary>
    /// The canonical web URL of a social item.
    /// </summary>
    public const string SocialItemUrl = "integration.social_item_url";

    /// <summary>
    /// The UTC timestamp associated with the external event.
    /// </summary>
    public const string TimestampUtc = "integration.timestamp_utc";
}
