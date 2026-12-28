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

using StreamActions.Integrations.Common;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StreamActions.Integrations.Tips.Patreon;

/// <summary>
/// Defines canonical OAuth2 scopes used by the Patreon API v2 client.
/// </summary>
public static class PatreonScopes
{
    /// <summary>
    /// Grants read access to the authenticated user's basic identity profile.
    /// </summary>
    public const string Identity = "identity";

    /// <summary>
    /// Grants read access to the creator's campaign metadata.
    /// </summary>
    public const string Campaigns = "campaigns";

    /// <summary>
    /// Grants read access to campaign member records and entitlements.
    /// </summary>
    public const string CampaignsMembers = "campaigns.members";

    /// <summary>
    /// Grants permission to create and manage campaign webhooks.
    /// </summary>
    public const string WebhooksWrite = "w:campaigns.webhook";

    /// <summary>
    /// Gets the default ordered list of Patreon OAuth2 scopes.
    /// </summary>
    public static IReadOnlyList<string> Default { get; } =
    [
        Identity,
        Campaigns,
        CampaignsMembers,
        WebhooksWrite
    ];
}

/// <summary>
/// Represents parameters used to construct a Patreon OAuth2 authorization URL.
/// </summary>
public sealed record PatreonOAuthAuthorizeRequest
{
    /// <summary>
    /// Gets the Patreon OAuth2 client identifier.
    /// </summary>
    public string? ClientId { get; init; }

    /// <summary>
    /// Gets the redirect URI registered for the Patreon OAuth2 application.
    /// </summary>
    public Uri? RedirectUri { get; init; }

    /// <summary>
    /// Gets the requested OAuth2 scopes. Defaults to <see cref="PatreonScopes.Default"/> when empty.
    /// </summary>
    public IReadOnlyList<string>? Scopes { get; init; }

    /// <summary>
    /// Gets an optional opaque CSRF state token.
    /// </summary>
    public string? State { get; init; }

    /// <summary>
    /// Gets the optional OAuth2 response type (defaults to <c>"code"</c>).
    /// </summary>
    public string? ResponseType { get; init; }
}

/// <summary>
/// Represents parameters sent to the Patreon OAuth2 token endpoint.
/// </summary>
public sealed record PatreonOAuthTokenRequest
{
    /// <summary>
    /// Gets the OAuth2 grant type (<c>"authorization_code"</c> or <c>"refresh_token"</c>).
    /// </summary>
    [JsonPropertyName("grant_type")]
    public string? GrantType { get; init; }

    /// <summary>
    /// Gets the Patreon OAuth2 client identifier.
    /// </summary>
    [JsonPropertyName("client_id")]
    public string? ClientId { get; init; }

    /// <summary>
    /// Gets the Patreon OAuth2 client secret.
    /// </summary>
    [JsonPropertyName("client_secret")]
    public string? ClientSecret { get; init; }

    /// <summary>
    /// Gets the redirect URI associated with the authorization code exchange.
    /// </summary>
    [JsonPropertyName("redirect_uri")]
    public Uri? RedirectUri { get; init; }

    /// <summary>
    /// Gets the authorization code when exchanging a code for tokens.
    /// </summary>
    [JsonPropertyName("code")]
    public string? Code { get; init; }

    /// <summary>
    /// Gets the refresh token when refreshing an expired access token.
    /// </summary>
    [JsonPropertyName("refresh_token")]
    public string? RefreshToken { get; init; }
}

/// <summary>
/// Represents the JSON response returned by the Patreon OAuth2 token endpoint.
/// </summary>
public sealed record PatreonOAuthTokenResponse
{
    /// <summary>
    /// Gets the bearer access token.
    /// </summary>
    [JsonPropertyName("access_token")]
    public string? AccessToken { get; init; }

    /// <summary>
    /// Gets the refresh token used to obtain a new access token.
    /// </summary>
    [JsonPropertyName("refresh_token")]
    public string? RefreshToken { get; init; }

    /// <summary>
    /// Gets the access token lifetime in seconds.
    /// </summary>
    [JsonPropertyName("expires_in")]
    public long? ExpiresInSeconds { get; init; }

    /// <summary>
    /// Gets the access token lifetime parsed as a <see cref="TimeSpan"/>.
    /// </summary>
    [JsonIgnore]
    public TimeSpan? ExpiresIn => this.ExpiresInSeconds.HasValue
        ? TimeSpan.FromSeconds(this.ExpiresInSeconds.Value)
        : null;

    /// <summary>
    /// Gets the space-delimited scope string granted by Patreon.
    /// </summary>
    [JsonPropertyName("scope")]
    public string? Scope { get; init; }

    /// <summary>
    /// Gets the issued token type (typically <c>"Bearer"</c>).
    /// </summary>
    [JsonPropertyName("token_type")]
    public string? TokenType { get; init; }
}

/// <summary>
/// Represents parameters required to register a Patreon v2 campaign webhook.
/// </summary>
public sealed record PatreonWebhookRegistrationRequest
{
    /// <summary>
    /// Gets the target Patreon campaign identifier.
    /// </summary>
    public string? CampaignId { get; init; }

    /// <summary>
    /// Gets the webhook trigger event names (for example, <c>members:create</c>).
    /// </summary>
    public IReadOnlyList<string>? Triggers { get; init; }

    /// <summary>
    /// Gets the HTTPS destination URI that receives webhook deliveries.
    /// </summary>
    public Uri? Uri { get; init; }
}

/// <summary>
/// Represents a registered Patreon v2 webhook resource returned by <c>POST /api/oauth2/v2/webhooks</c>.
/// </summary>
public sealed record PatreonWebhookRecord
{
    /// <summary>
    /// Gets the webhook resource identifier.
    /// </summary>
    public string? Id { get; init; }

    /// <summary>
    /// Gets the registered destination URI.
    /// </summary>
    public Uri? Uri { get; init; }

    /// <summary>
    /// Gets the configured webhook trigger names.
    /// </summary>
    public IReadOnlyList<string>? Triggers { get; init; }

    /// <summary>
    /// Gets the HMAC-MD5 signing secret assigned by Patreon when returned by the endpoint.
    /// </summary>
    public string? Secret { get; init; }

    /// <summary>
    /// Gets a value indicating whether delivery is currently paused.
    /// </summary>
    public bool? Paused { get; init; }

    /// <summary>
    /// Gets the UTC timestamp of the last delivery attempt.
    /// </summary>
    public DateTimeOffset? LastAttemptedAtUtc { get; init; }

    /// <summary>
    /// Gets the count of consecutive failed deliveries.
    /// </summary>
    public int? NumConsecutiveTimesFailed { get; init; }
}

/// <summary>
/// Represents a Patreon creator campaign retrieved from API v2.
/// </summary>
public sealed record PatreonCampaign
{
    /// <summary>
    /// Gets the campaign identifier.
    /// </summary>
    public string? Id { get; init; }

    /// <summary>
    /// Gets the creator-defined campaign creation name.
    /// </summary>
    public string? CreationName { get; init; }

    /// <summary>
    /// Gets the campaign summary description.
    /// </summary>
    public string? Summary { get; init; }

    /// <summary>
    /// Gets the campaign vanity slug.
    /// </summary>
    public string? Vanity { get; init; }

    /// <summary>
    /// Gets the public URL for the campaign.
    /// </summary>
    public Uri? Url { get; init; }

    /// <summary>
    /// Gets the current patron count.
    /// </summary>
    public int? PatronCount { get; init; }
}

/// <summary>
/// Represents a Patreon membership tier resolved from JSON:API <c>included</c> resources.
/// </summary>
public sealed record PatreonTier
{
    /// <summary>
    /// Gets the tier resource identifier.
    /// </summary>
    public string? Id { get; init; }

    /// <summary>
    /// Gets the display title of the tier.
    /// </summary>
    public string? Title { get; init; }

    /// <summary>
    /// Gets the tier price in minor currency units (cents).
    /// </summary>
    public long? AmountCents { get; init; }

    /// <summary>
    /// Gets the ISO-4217 currency code associated with the tier.
    /// </summary>
    public string? CurrencyCode { get; init; }

    /// <summary>
    /// Gets the optional tier description.
    /// </summary>
    public string? Description { get; init; }
}

/// <summary>
/// Represents a resolved Patreon campaign member extracted from REST or webhook JSON:API documents.
/// </summary>
public sealed record PatreonMember
{
    /// <summary>
    /// Gets the member resource identifier.
    /// </summary>
    public string? Id { get; init; }

    /// <summary>
    /// Gets the patron's full display name resolved from the member or included user resource.
    /// </summary>
    public string? FullName { get; init; }

    /// <summary>
    /// Gets the patron status string (for example, <c>active_patron</c>, <c>declined_patron</c>, or <c>former_patron</c>).
    /// </summary>
    public string? PatronStatus { get; init; }

    /// <summary>
    /// Gets the lifetime support total in minor currency units (cents).
    /// </summary>
    public long? LifetimeSupportCents { get; init; }

    /// <summary>
    /// Gets the currently entitled pledge amount in minor currency units (cents).
    /// </summary>
    public long? CurrentlyEntitledAmountCents { get; init; }

    /// <summary>
    /// Gets the amount the patron will pay next cycle in minor currency units (cents).
    /// </summary>
    public long? WillPayAmountCents { get; init; }

    /// <summary>
    /// Gets the resolved pledge amount in minor currency units (cents).
    /// </summary>
    public long? PledgeAmountCents { get; init; }

    /// <summary>
    /// Gets the normalized ISO-4217 currency code.
    /// </summary>
    public string? CurrencyCode { get; init; }

    /// <summary>
    /// Gets the resolved decimal pledge amount converted from <see cref="PledgeAmountCents"/>.
    /// </summary>
    public decimal? PledgeAmount { get; init; }

    /// <summary>
    /// Gets the resolved decimal lifetime support amount converted from <see cref="LifetimeSupportCents"/>.
    /// </summary>
    public decimal? LifetimeSupportAmount { get; init; }

    /// <summary>
    /// Gets the last charge status string.
    /// </summary>
    public string? LastChargeStatus { get; init; }

    /// <summary>
    /// Gets the UTC timestamp of the last charge.
    /// </summary>
    public DateTimeOffset? LastChargeDateUtc { get; init; }

    /// <summary>
    /// Gets the UTC timestamp when the patron relationship began.
    /// </summary>
    public DateTimeOffset? PledgeRelationshipStartUtc { get; init; }

    /// <summary>
    /// Gets the resolved entitled membership tiers joined from the JSON:API <c>included</c> array.
    /// </summary>
    public IReadOnlyList<PatreonTier>? EntitledTiers { get; init; }

    /// <summary>
    /// Gets the parent campaign identifier resolved from relationships.
    /// </summary>
    public string? CampaignId { get; init; }

    /// <summary>
    /// Gets the patron user identifier resolved from relationships.
    /// </summary>
    public string? UserId { get; init; }
}

/// <summary>
/// Represents a single page of Patreon campaign members returned by API v2.
/// </summary>
public sealed record PatreonMembersPage
{
    /// <summary>
    /// Gets the parsed member records on this page.
    /// </summary>
    public IReadOnlyList<PatreonMember>? Members { get; init; }

    /// <summary>
    /// Gets the opaque next-page cursor extracted from <c>meta.pagination.cursors.next</c>.
    /// </summary>
    public string? NextCursor { get; init; }

    /// <summary>
    /// Gets the total member count reported by <c>meta.pagination.total</c>.
    /// </summary>
    public int? Total { get; init; }
}

/// <summary>
/// Represents a parsed Patreon webhook event document.
/// </summary>
public sealed record PatreonWebhookPayload
{
    /// <summary>
    /// Gets the value of the <c>X-Patreon-Event</c> header.
    /// </summary>
    public string? EventType { get; init; }

    /// <summary>
    /// Gets the resolved member record for <c>members:*</c> events.
    /// </summary>
    public PatreonMember? Member { get; init; }

    /// <summary>
    /// Gets the campaign identifier associated with the webhook event.
    /// </summary>
    public string? CampaignId { get; init; }

    /// <summary>
    /// Gets the post identifier for <c>posts:publish</c> events.
    /// </summary>
    public string? PostId { get; init; }

    /// <summary>
    /// Gets the post title for <c>posts:publish</c> events.
    /// </summary>
    public string? PostTitle { get; init; }

    /// <summary>
    /// Gets the canonical post URL for <c>posts:publish</c> events.
    /// </summary>
    public Uri? PostUrl { get; init; }

    /// <summary>
    /// Gets the number of resources present in the JSON:API <c>included</c> array.
    /// </summary>
    public int? IncludedCount { get; init; }
}

/// <summary>
/// Represents the verification and parsing outcome of a Patreon webhook request.
/// </summary>
public sealed record PatreonWebhookParseResult
{
    /// <summary>
    /// Gets the outcome classification.
    /// </summary>
    public PatreonWebhookParseStatuses? Status { get; init; }

    /// <summary>
    /// Gets the parsed webhook payload when <see cref="Status"/> is <see cref="PatreonWebhookParseStatuses.Success"/>.
    /// </summary>
    public PatreonWebhookPayload? Payload { get; init; }

    /// <summary>
    /// Gets the diagnostic error description when verification or parsing failed.
    /// </summary>
    public string? ErrorMessage { get; init; }

    /// <summary>
    /// Gets a value indicating whether signature verification and parsing succeeded.
    /// </summary>
    [JsonIgnore]
    public bool IsValid => this.Status == PatreonWebhookParseStatuses.Success && this.Payload is not null;

    /// <summary>
    /// Enumerates possible Patreon webhook parsing outcomes.
    /// </summary>
    public enum PatreonWebhookParseStatuses
    {
        /// <summary>
        /// The HMAC-MD5 signature matched and the JSON:API document parsed successfully.
        /// </summary>
        Success = 0,

        /// <summary>
        /// The <c>X-Patreon-Signature</c> header was missing or did not match.
        /// </summary>
        InvalidSignature = 1,

        /// <summary>
        /// The event header or JSON:API payload was missing, unsupported, or malformed.
        /// </summary>
        MalformedPayload = 2
    }
}

/// <summary>
/// Resolves JSON:API resources and relationships from Patreon REST and webhook documents.
/// </summary>
internal static class PatreonJsonApiResolver
{
    /// <summary>
    /// Builds a lookup table of <c>included</c> resources keyed by <c>"{type}:{id}"</c>.
    /// </summary>
    /// <param name="root">The root JSON:API document object.</param>
    /// <param name="includedCount">Receives the total number of valid included objects.</param>
    /// <returns>A case-insensitive dictionary mapping composite keys to resource elements.</returns>
    internal static Dictionary<string, JsonElement> BuildIncludedIndex(JsonElement root, out int includedCount)
    {
        Dictionary<string, JsonElement> index = new(StringComparer.OrdinalIgnoreCase);
        includedCount = 0;

        if (!TryGetProperty(root, "included", out JsonElement included) || included.ValueKind != JsonValueKind.Array)
        {
            return index;
        }

        foreach (JsonElement item in included.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            string? type = ReadString(item, "type");
            string? id = ReadString(item, "id");
            if (!string.IsNullOrWhiteSpace(type) && !string.IsNullOrWhiteSpace(id))
            {
                index[$"{type.Trim()}:{id.Trim()}"] = item;
                includedCount++;
            }
        }

        return index;
    }

    /// <summary>
    /// Resolves a Patreon member resource and joins its user, campaign, and entitled tier relationships.
    /// </summary>
    /// <param name="memberElement">The JSON:API member resource object.</param>
    /// <param name="includedIndex">The index of <c>included</c> JSON:API resources.</param>
    /// <returns>The resolved <see cref="PatreonMember"/>, or <see langword="null"/> when <paramref name="memberElement"/> is not an object.</returns>
    internal static PatreonMember? ResolveMember(JsonElement memberElement, IReadOnlyDictionary<string, JsonElement> includedIndex)
    {
        if (memberElement.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        string? id = ReadString(memberElement, "id");
        JsonElement attributes = TryGetProperty(memberElement, "attributes", out JsonElement attrEl) && attrEl.ValueKind == JsonValueKind.Object
            ? attrEl
            : default;
        JsonElement relationships = TryGetProperty(memberElement, "relationships", out JsonElement relEl) && relEl.ValueKind == JsonValueKind.Object
            ? relEl
            : default;

        string? userId = ReadSingleRelationshipId(relationships, "user", out JsonElement userResource, includedIndex);
        string? campaignId = ReadSingleRelationshipId(relationships, "campaign", out JsonElement _, includedIndex);

        List<PatreonTier> tiers = ResolveTiers(relationships, includedIndex);

        string? currencyCode = null;
        if (attributes.ValueKind == JsonValueKind.Object)
        {
            currencyCode = ReadString(attributes, "currency_code") ?? ReadString(attributes, "currency");
        }

        if (string.IsNullOrWhiteSpace(currencyCode))
        {
            currencyCode = tiers.FirstOrDefault(static t => !string.IsNullOrWhiteSpace(t.CurrencyCode))?.CurrencyCode;
        }

        string normalizedCurrency = CurrencyAmountHelper.NormalizeCurrencyCode(currencyCode);

        string? fullName = attributes.ValueKind == JsonValueKind.Object ? ReadString(attributes, "full_name") : null;
        if (string.IsNullOrWhiteSpace(fullName)
            && userResource.ValueKind == JsonValueKind.Object
            && TryGetProperty(userResource, "attributes", out JsonElement userAttrs)
            && userAttrs.ValueKind == JsonValueKind.Object)
        {
            fullName = ReadString(userAttrs, "full_name") ?? ReadString(userAttrs, "vanity");
        }

        long? lifetimeCents = attributes.ValueKind == JsonValueKind.Object ? ReadInt64(attributes, "lifetime_support_cents") : null;
        long? entitledCents = attributes.ValueKind == JsonValueKind.Object ? ReadInt64(attributes, "currently_entitled_amount_cents") : null;
        long? willPayCents = attributes.ValueKind == JsonValueKind.Object ? ReadInt64(attributes, "will_pay_amount_cents") : null;
        long? explicitPledgeCents = attributes.ValueKind == JsonValueKind.Object ? ReadInt64(attributes, "pledge_amount_cents") : null;

        long? pledgeCents = entitledCents ?? explicitPledgeCents ?? willPayCents ?? tiers.FirstOrDefault()?.AmountCents;

        return new()
        {
            Id = id,
            FullName = fullName,
            PatronStatus = attributes.ValueKind == JsonValueKind.Object ? ReadString(attributes, "patron_status") : null,
            LifetimeSupportCents = lifetimeCents,
            CurrentlyEntitledAmountCents = entitledCents,
            WillPayAmountCents = willPayCents,
            PledgeAmountCents = pledgeCents,
            CurrencyCode = normalizedCurrency,
            PledgeAmount = pledgeCents.HasValue ? CurrencyAmountHelper.FromMinorUnits(pledgeCents.Value, normalizedCurrency) : null,
            LifetimeSupportAmount = lifetimeCents.HasValue ? CurrencyAmountHelper.FromMinorUnits(lifetimeCents.Value, normalizedCurrency) : null,
            LastChargeStatus = attributes.ValueKind == JsonValueKind.Object ? ReadString(attributes, "last_charge_status") : null,
            LastChargeDateUtc = attributes.ValueKind == JsonValueKind.Object ? ReadTimestampUtc(attributes, "last_charge_date") : null,
            PledgeRelationshipStartUtc = attributes.ValueKind == JsonValueKind.Object ? ReadTimestampUtc(attributes, "pledge_relationship_start") : null,
            EntitledTiers = tiers,
            CampaignId = campaignId,
            UserId = userId
        };
    }

    /// <summary>
    /// Resolves a Patreon campaign record from a JSON:API resource object.
    /// </summary>
    /// <param name="campaignElement">The JSON:API campaign object.</param>
    /// <returns>The parsed <see cref="PatreonCampaign"/>, or <see langword="null"/> when invalid.</returns>
    internal static PatreonCampaign? ResolveCampaign(JsonElement campaignElement)
    {
        if (campaignElement.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        JsonElement attributes = TryGetProperty(campaignElement, "attributes", out JsonElement attrEl) && attrEl.ValueKind == JsonValueKind.Object
            ? attrEl
            : default;

        return new()
        {
            Id = ReadString(campaignElement, "id"),
            CreationName = attributes.ValueKind == JsonValueKind.Object ? ReadString(attributes, "creation_name") : null,
            Summary = attributes.ValueKind == JsonValueKind.Object ? ReadString(attributes, "summary") : null,
            Vanity = attributes.ValueKind == JsonValueKind.Object ? ReadString(attributes, "vanity") : null,
            Url = attributes.ValueKind == JsonValueKind.Object ? ReadUri(attributes, "url") : null,
            PatronCount = attributes.ValueKind == JsonValueKind.Object ? ReadInt32(attributes, "patron_count") : null
        };
    }

    /// <summary>
    /// Resolves a Patreon webhook registration record from a JSON:API resource object.
    /// </summary>
    /// <param name="webhookElement">The JSON:API webhook object.</param>
    /// <returns>The parsed <see cref="PatreonWebhookRecord"/>, or <see langword="null"/> when invalid.</returns>
    internal static PatreonWebhookRecord? ResolveWebhook(JsonElement webhookElement)
    {
        if (webhookElement.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        JsonElement attributes = TryGetProperty(webhookElement, "attributes", out JsonElement attrEl) && attrEl.ValueKind == JsonValueKind.Object
            ? attrEl
            : default;

        List<string>? triggers = null;
        if (attributes.ValueKind == JsonValueKind.Object
            && TryGetProperty(attributes, "triggers", out JsonElement triggersEl)
            && triggersEl.ValueKind == JsonValueKind.Array)
        {
            triggers = [];
            foreach (JsonElement trigger in triggersEl.EnumerateArray())
            {
                if (trigger.ValueKind == JsonValueKind.String)
                {
                    string? text = trigger.GetString();
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        triggers.Add(text);
                    }
                }
            }
        }

        return new()
        {
            Id = ReadString(webhookElement, "id"),
            Uri = attributes.ValueKind == JsonValueKind.Object ? ReadUri(attributes, "uri") : null,
            Triggers = triggers,
            Secret = attributes.ValueKind == JsonValueKind.Object ? ReadString(attributes, "secret") : null,
            Paused = attributes.ValueKind == JsonValueKind.Object ? ReadBoolean(attributes, "paused") : null,
            LastAttemptedAtUtc = attributes.ValueKind == JsonValueKind.Object ? ReadTimestampUtc(attributes, "last_attempted_at") : null,
            NumConsecutiveTimesFailed = attributes.ValueKind == JsonValueKind.Object ? ReadInt32(attributes, "num_consecutive_times_failed") : null
        };
    }

    /// <summary>
    /// Resolves entitled membership tiers from a member's <c>relationships.currently_entitled_tiers</c> array.
    /// </summary>
    /// <param name="relationships">The member's JSON:API relationships object.</param>
    /// <param name="includedIndex">The index of <c>included</c> resources.</param>
    /// <returns>The resolved list of <see cref="PatreonTier"/> entries.</returns>
    private static List<PatreonTier> ResolveTiers(
        JsonElement relationships,
        IReadOnlyDictionary<string, JsonElement> includedIndex)
    {
        List<PatreonTier> tiers = [];
        if (relationships.ValueKind != JsonValueKind.Object
            || !TryGetProperty(relationships, "currently_entitled_tiers", out JsonElement tierRel)
            || tierRel.ValueKind != JsonValueKind.Object
            || !TryGetProperty(tierRel, "data", out JsonElement tierData)
            || tierData.ValueKind != JsonValueKind.Array)
        {
            return tiers;
        }

        foreach (JsonElement tierRef in tierData.EnumerateArray())
        {
            if (tierRef.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            string? refType = ReadString(tierRef, "type") ?? "tier";
            string? refId = ReadString(tierRef, "id");
            if (string.IsNullOrWhiteSpace(refId))
            {
                continue;
            }

            string key = $"{refType.Trim()}:{refId.Trim()}";
            if (includedIndex.TryGetValue(key, out JsonElement tierResource)
                && TryGetProperty(tierResource, "attributes", out JsonElement tierAttrs)
                && tierAttrs.ValueKind == JsonValueKind.Object)
            {
                tiers.Add(new()
                {
                    Id = refId.Trim(),
                    Title = ReadString(tierAttrs, "title"),
                    AmountCents = ReadInt64(tierAttrs, "amount_cents"),
                    CurrencyCode = ReadString(tierAttrs, "currency_code") ?? ReadString(tierAttrs, "currency"),
                    Description = ReadString(tierAttrs, "description")
                });
            }
            else
            {
                tiers.Add(new() { Id = refId.Trim() });
            }
        }

        return tiers;
    }

    /// <summary>
    /// Resolves a single JSON:API relationship identifier and looks up the matching included resource if present.
    /// </summary>
    /// <param name="relationships">The parent relationships object.</param>
    /// <param name="relationshipName">The relationship key name.</param>
    /// <param name="includedResource">When found, receives the matching included JSON element.</param>
    /// <param name="includedIndex">The index of <c>included</c> resources.</param>
    /// <returns>The relationship target identifier, or <see langword="null"/> when absent.</returns>
    internal static string? ReadSingleRelationshipId(
        JsonElement relationships,
        string relationshipName,
        out JsonElement includedResource,
        IReadOnlyDictionary<string, JsonElement> includedIndex)
    {
        includedResource = default;
        if (relationships.ValueKind != JsonValueKind.Object
            || !TryGetProperty(relationships, relationshipName, out JsonElement relObject)
            || relObject.ValueKind != JsonValueKind.Object
            || !TryGetProperty(relObject, "data", out JsonElement relData)
            || relData.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        string? type = ReadString(relData, "type");
        string? id = ReadString(relData, "id");
        if (!string.IsNullOrWhiteSpace(type) && !string.IsNullOrWhiteSpace(id))
        {
            _ = includedIndex.TryGetValue($"{type.Trim()}:{id.Trim()}", out includedResource);
        }

        return string.IsNullOrWhiteSpace(id) ? null : id.Trim();
    }

    /// <summary>
    /// Attempts to read a JSON property by exact or case-insensitive name.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyName">The target property name.</param>
    /// <param name="value">When this method returns <see langword="true"/>, contains the matching property value.</param>
    /// <returns><see langword="true"/> if found; otherwise <see langword="false"/>.</returns>
    internal static bool TryGetProperty(JsonElement element, string propertyName, out JsonElement value)
    {
        if (element.TryGetProperty(propertyName, out value) && value.ValueKind != JsonValueKind.Undefined)
        {
            return true;
        }

        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, propertyName, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    /// <summary>
    /// Reads a string property value, converting primitives to invariant text.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyName">The target property name.</param>
    /// <returns>The extracted string value, or <see langword="null"/> when absent or null.</returns>
    internal static string? ReadString(JsonElement element, string propertyName) =>
        !TryGetProperty(element, propertyName, out JsonElement value) || value.ValueKind == JsonValueKind.Null
            ? null
            : value.ValueKind switch
            {
                JsonValueKind.String => value.GetString(),
                JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => value.GetRawText(),
                JsonValueKind.Undefined => throw new NotImplementedException(),
                JsonValueKind.Object => throw new NotImplementedException(),
                JsonValueKind.Array => throw new NotImplementedException(),
                JsonValueKind.Null => throw new NotImplementedException(),
                _ => null
            };

    /// <summary>
    /// Reads a 64-bit integer property from a JSON number or integer string.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyName">The target property name.</param>
    /// <returns>The parsed 64-bit integer, or <see langword="null"/> when absent or invalid.</returns>
    internal static long? ReadInt64(JsonElement element, string propertyName) =>
        !TryGetProperty(element, propertyName, out JsonElement value) || value.ValueKind == JsonValueKind.Null
            ? null
            : value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long longValue)
            ? longValue
            : value.ValueKind == JsonValueKind.String
            && long.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed)
            ? parsed
            : null;

    /// <summary>
    /// Reads a 32-bit integer property from a JSON number or integer string.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyName">The target property name.</param>
    /// <returns>The parsed 32-bit integer, or <see langword="null"/> when absent or invalid.</returns>
    internal static int? ReadInt32(JsonElement element, string propertyName) =>
        !TryGetProperty(element, propertyName, out JsonElement value) || value.ValueKind == JsonValueKind.Null
            ? null
            : value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int intValue)
            ? intValue
            : value.ValueKind == JsonValueKind.String
            && int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
            ? parsed
            : null;

    /// <summary>
    /// Reads a boolean property value.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyName">The target property name.</param>
    /// <returns>The parsed boolean, or <see langword="null"/> when absent or invalid.</returns>
    internal static bool? ReadBoolean(JsonElement element, string propertyName) =>
        !TryGetProperty(element, propertyName, out JsonElement value) || value.ValueKind == JsonValueKind.Null
            ? null
            : value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.String when bool.TryParse(value.GetString(), out bool parsed) => parsed,
                global::System.Text.Json.JsonValueKind.Undefined => throw new global::System.NotImplementedException(),
                global::System.Text.Json.JsonValueKind.Object => throw new global::System.NotImplementedException(),
                global::System.Text.Json.JsonValueKind.Array => throw new global::System.NotImplementedException(),
                global::System.Text.Json.JsonValueKind.Number => throw new global::System.NotImplementedException(),
                global::System.Text.Json.JsonValueKind.Null => throw new global::System.NotImplementedException(),
                _ => null
            };

    /// <summary>
    /// Reads a UTC timestamp from an ISO-8601 string.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyName">The target property name.</param>
    /// <returns>The parsed UTC timestamp, or <see langword="null"/> when absent or invalid.</returns>
    internal static DateTimeOffset? ReadTimestampUtc(JsonElement element, string propertyName)
    {
        string? raw = ReadString(element, propertyName);
        return !string.IsNullOrWhiteSpace(raw)
            && DateTimeOffset.TryParse(
                raw.Trim(),
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out DateTimeOffset parsed)
            ? parsed
            : null;
    }

    /// <summary>
    /// Reads an absolute HTTP or HTTPS <see cref="Uri"/> from a JSON string property.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyName">The target property name.</param>
    /// <returns>The parsed HTTP(S) URI, or <see langword="null"/> when absent, invalid, or non-HTTP(S).</returns>
    internal static Uri? ReadUri(JsonElement element, string propertyName)
    {
        string? raw = ReadString(element, propertyName);
        return !string.IsNullOrWhiteSpace(raw)
            && Uri.TryCreate(raw.Trim(), UriKind.Absolute, out Uri? uri)
            && (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                || string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
            ? uri
            : null;
    }
}
