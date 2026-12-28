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

namespace StreamActions.Integrations.Charity.Tiltify;

/// <summary>
/// Represents a Tiltify v5 monetary object containing a string or numeric value and an ISO-4217 currency code.
/// </summary>
public sealed record TiltifyMoney
{
    /// <summary>
    /// Gets the decimal monetary value parsed from a JSON number or numeric string.
    /// </summary>
    [JsonPropertyName("value")]
    public decimal? Value { get; init; }

    /// <summary>
    /// Gets the normalized ISO-4217 currency code.
    /// </summary>
    [JsonPropertyName("currency")]
    public string? Currency { get; init; }

    /// <summary>
    /// Parses a <see cref="TiltifyMoney"/> instance defensively from a JSON element.
    /// </summary>
    /// <param name="element">The JSON object containing <c>value</c> and <c>currency</c>.</param>
    /// <returns>The parsed <see cref="TiltifyMoney"/>, or <see langword="null"/> when absent or invalid.</returns>
    internal static TiltifyMoney? FromJsonElement(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        decimal? value = TiltifyJsonParser.ReadDecimal(element, "value", "amount");
        string? currency = TiltifyJsonParser.ReadString(element, "currency", "currency_code");
        return value.HasValue || !string.IsNullOrWhiteSpace(currency)
            ? new()
            {
                Value = value,
                Currency = CurrencyAmountHelper.NormalizeCurrencyCode(currency)
            }
            : null;
    }
}

/// <summary>
/// Represents parameters used to build a Tiltify v5 OAuth2 authorization URL.
/// </summary>
public sealed record TiltifyOAuthAuthorizeRequest
{
    /// <summary>
    /// Gets the Tiltify OAuth2 client identifier.
    /// </summary>
    public string? ClientId { get; init; }

    /// <summary>
    /// Gets the registered OAuth2 redirect URI.
    /// </summary>
    public Uri? RedirectUri { get; init; }

    /// <summary>
    /// Gets the requested OAuth2 scopes.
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
/// Represents parameters sent to Tiltify's OAuth2 token endpoint (<c>POST /oauth/token</c>).
/// </summary>
public sealed record TiltifyOAuthTokenRequest
{
    /// <summary>
    /// Gets the OAuth2 grant type (<c>"authorization_code"</c>, <c>"client_credentials"</c>, or <c>"refresh_token"</c>).
    /// </summary>
    [JsonPropertyName("grant_type")]
    public string? GrantType { get; init; }

    /// <summary>
    /// Gets the Tiltify OAuth2 client identifier.
    /// </summary>
    [JsonPropertyName("client_id")]
    public string? ClientId { get; init; }

    /// <summary>
    /// Gets the Tiltify OAuth2 client secret.
    /// </summary>
    [JsonPropertyName("client_secret")]
    public string? ClientSecret { get; init; }

    /// <summary>
    /// Gets the authorization code for an <c>authorization_code</c> grant.
    /// </summary>
    [JsonPropertyName("code")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Code { get; init; }

    /// <summary>
    /// Gets the refresh token for a <c>refresh_token</c> grant.
    /// </summary>
    [JsonPropertyName("refresh_token")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RefreshToken { get; init; }

    /// <summary>
    /// Gets the redirect URI associated with an <c>authorization_code</c> grant.
    /// </summary>
    [JsonPropertyName("redirect_uri")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Uri? RedirectUri { get; init; }

    /// <summary>
    /// Gets an optional space-delimited scope string for a <c>client_credentials</c> grant.
    /// </summary>
    [JsonPropertyName("scope")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Scope { get; init; }
}

/// <summary>
/// Represents the JSON response returned by Tiltify's OAuth2 token endpoint.
/// </summary>
public sealed record TiltifyOAuthTokenResponse
{
    /// <summary>
    /// Gets the issued bearer access token.
    /// </summary>
    [JsonPropertyName("access_token")]
    public string? AccessToken { get; init; }

    /// <summary>
    /// Gets the issued refresh token, when returned by the grant type.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Client credentials grants typically omit <see cref="RefreshToken"/>.
    /// </para>
    /// </remarks>
    [JsonPropertyName("refresh_token")]
    public string? RefreshToken { get; init; }

    /// <summary>
    /// Gets the issued token type (typically <c>"bearer"</c>).
    /// </summary>
    [JsonPropertyName("token_type")]
    public string? TokenType { get; init; }

    /// <summary>
    /// Gets the space-delimited scopes granted to the token.
    /// </summary>
    [JsonPropertyName("scope")]
    public string? Scope { get; init; }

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
    /// Gets the UTC timestamp when the token was issued.
    /// </summary>
    [JsonPropertyName("created_at")]
    public DateTimeOffset? CreatedAtUtc { get; init; }
}

/// <summary>
/// Represents Tiltify v5 fundraising fact totals returned by <c>GET /api/public/facts/{fact_id}</c> or <c>fact_updated</c> webhooks.
/// </summary>
public sealed record TiltifyCampaignFacts
{
    /// <summary>
    /// Gets the unique fact or fundraising event identifier.
    /// </summary>
    public string? Id { get; init; }

    /// <summary>
    /// Gets the fundraising campaign or event name.
    /// </summary>
    public string? Name { get; init; }

    /// <summary>
    /// Gets the URL slug associated with the fact.
    /// </summary>
    public string? Slug { get; init; }

    /// <summary>
    /// Gets the associated cause identifier, if present.
    /// </summary>
    public string? CauseId { get; init; }

    /// <summary>
    /// Gets the direct amount raised for the campaign or fact.
    /// </summary>
    public TiltifyMoney? AmountRaised { get; init; }

    /// <summary>
    /// Gets the fundraising goal amount.
    /// </summary>
    public TiltifyMoney? Goal { get; init; }

    /// <summary>
    /// Gets the supporting amount raised by child campaigns, if present.
    /// </summary>
    public TiltifyMoney? SupportingAmountRaised { get; init; }

    /// <summary>
    /// Gets the combined direct and supporting amount raised, if present.
    /// </summary>
    public TiltifyMoney? TotalAmountRaised { get; init; }

    /// <summary>
    /// Gets the UTC timestamp when the fact was last updated.
    /// </summary>
    public DateTimeOffset? UpdatedAtUtc { get; init; }
}

/// <summary>
/// Represents a single selectable option within a Tiltify v5 campaign poll.
/// </summary>
public sealed record TiltifyPollOption
{
    /// <summary>
    /// Gets the unique poll option identifier.
    /// </summary>
    public string? Id { get; init; }

    /// <summary>
    /// Gets the display label of the poll option.
    /// </summary>
    public string? Name { get; init; }

    /// <summary>
    /// Gets the total amount raised toward this poll option.
    /// </summary>
    public TiltifyMoney? AmountRaised { get; init; }

    /// <summary>
    /// Gets the total number of donations assigned to this option.
    /// </summary>
    public int? Quantity { get; init; }
}

/// <summary>
/// Represents a Tiltify v5 campaign poll.
/// </summary>
public sealed record TiltifyPoll
{
    /// <summary>
    /// Gets the unique poll identifier.
    /// </summary>
    public string? Id { get; init; }

    /// <summary>
    /// Gets the poll title.
    /// </summary>
    public string? Name { get; init; }

    /// <summary>
    /// Gets a value indicating whether the poll is currently active.
    /// </summary>
    public bool? Active { get; init; }

    /// <summary>
    /// Gets the cumulative amount raised across all options in this poll.
    /// </summary>
    public TiltifyMoney? AmountRaised { get; init; }

    /// <summary>
    /// Gets the options configured for this poll.
    /// </summary>
    public IReadOnlyList<TiltifyPollOption>? Options { get; init; }

    /// <summary>
    /// Gets the UTC timestamp when the poll was last updated.
    /// </summary>
    public DateTimeOffset? UpdatedAtUtc { get; init; }
}

/// <summary>
/// Represents a Tiltify v5 campaign donation reward or incentive.
/// </summary>
public sealed record TiltifyReward
{
    /// <summary>
    /// Gets the unique reward identifier.
    /// </summary>
    public string? Id { get; init; }

    /// <summary>
    /// Gets the reward title.
    /// </summary>
    public string? Name { get; init; }

    /// <summary>
    /// Gets the reward description text.
    /// </summary>
    public string? Description { get; init; }

    /// <summary>
    /// Gets the minimum donation amount required to claim the reward.
    /// </summary>
    public TiltifyMoney? Amount { get; init; }

    /// <summary>
    /// Gets the configured total reward quantity, if limited.
    /// </summary>
    public int? Quantity { get; init; }

    /// <summary>
    /// Gets the remaining available quantity, if limited.
    /// </summary>
    public int? QuantityRemaining { get; init; }

    /// <summary>
    /// Gets a value indicating whether the reward is currently active.
    /// </summary>
    public bool? Active { get; init; }

    /// <summary>
    /// Gets the UTC timestamp when the reward was last updated.
    /// </summary>
    public DateTimeOffset? UpdatedAtUtc { get; init; }
}

/// <summary>
/// Represents a Tiltify v5 campaign milestone.
/// </summary>
public sealed record TiltifyMilestone
{
    /// <summary>
    /// Gets the unique milestone identifier.
    /// </summary>
    public string? Id { get; init; }

    /// <summary>
    /// Gets the milestone title.
    /// </summary>
    public string? Name { get; init; }

    /// <summary>
    /// Gets the target monetary amount required to reach the milestone.
    /// </summary>
    public TiltifyMoney? Amount { get; init; }

    /// <summary>
    /// Gets a value indicating whether the milestone is currently active.
    /// </summary>
    public bool? Active { get; init; }

    /// <summary>
    /// Gets the UTC timestamp when the milestone was last updated.
    /// </summary>
    public DateTimeOffset? UpdatedAtUtc { get; init; }
}

/// <summary>
/// Represents a Tiltify v5 donation record returned by REST endpoints or <c>donation_updated</c> webhooks.
/// </summary>
public sealed record TiltifyDonation
{
    /// <summary>
    /// Gets the unique donation identifier.
    /// </summary>
    public string? Id { get; init; }

    /// <summary>
    /// Gets the identifier of the campaign receiving the donation.
    /// </summary>
    public string? CampaignId { get; init; }

    /// <summary>
    /// Gets the identifier of the cause receiving the donation.
    /// </summary>
    public string? CauseId { get; init; }

    /// <summary>
    /// Gets the donor display name, if provided.
    /// </summary>
    public string? DonorName { get; init; }

    /// <summary>
    /// Gets the optional comment submitted by the donor.
    /// </summary>
    public string? DonorComment { get; init; }

    /// <summary>
    /// Gets the donation amount and currency.
    /// </summary>
    public TiltifyMoney? Amount { get; init; }

    /// <summary>
    /// Gets a value indicating whether the donor requested anonymity.
    /// </summary>
    public bool? IsAnonymous { get; init; }

    /// <summary>
    /// Gets the identifier of the claimed reward, if applicable.
    /// </summary>
    public string? RewardId { get; init; }

    /// <summary>
    /// Gets the identifier of the selected poll, if applicable.
    /// </summary>
    public string? PollId { get; init; }

    /// <summary>
    /// Gets the identifier of the selected poll option, if applicable.
    /// </summary>
    public string? PollOptionId { get; init; }

    /// <summary>
    /// Gets the UTC timestamp when the donation completed.
    /// </summary>
    public DateTimeOffset? CompletedAtUtc { get; init; }

    /// <summary>
    /// Gets the UTC timestamp when the donation was created.
    /// </summary>
    public DateTimeOffset? CreatedAtUtc { get; init; }
}

/// <summary>
/// Represents a verified and parsed Tiltify v5 webhook delivery.
/// </summary>
public sealed record TiltifyWebhookEvent
{
    /// <summary>
    /// Gets the webhook delivery metadata identifier (<c>meta.id</c>).
    /// </summary>
    public string? MetaId { get; init; }

    /// <summary>
    /// Gets the raw Tiltify event type (<c>meta.event_type</c>).
    /// </summary>
    public string? EventType { get; init; }

    /// <summary>
    /// Gets the normalized StreamActions event type (<c>core.stream.charity_donation</c> or <c>core.stream.charity_milestone</c>).
    /// </summary>
    public string? NormalizedEventType { get; init; }

    /// <summary>
    /// Gets the webhook delivery attempt number (<c>meta.attempt</c>).
    /// </summary>
    public int? Attempt { get; init; }

    /// <summary>
    /// Gets the API version value extracted from <c>X-Tiltify-Version</c> or <c>X-Tiltify-Verision</c>.
    /// </summary>
    public string? Version { get; init; }

    /// <summary>
    /// Gets a value indicating whether the version value came from Tiltify's misspelled <c>X-Tiltify-Verision</c> header.
    /// </summary>
    public bool? UsedMisspelledVersionHeader { get; init; }

    /// <summary>
    /// Gets the UTC timestamp when the webhook event was generated or signed.
    /// </summary>
    public DateTimeOffset? EventCreatedAtUtc { get; init; }

    /// <summary>
    /// Gets the primary entity identifier from the webhook <c>data</c> object.
    /// </summary>
    public string? DataId { get; init; }

    /// <summary>
    /// Gets the campaign identifier associated with the event, when present.
    /// </summary>
    public string? CampaignId { get; init; }

    /// <summary>
    /// Gets the cause identifier associated with the event, when present.
    /// </summary>
    public string? CauseId { get; init; }

    /// <summary>
    /// Gets the parsed donation payload when <see cref="EventType"/> is a <c>donation_updated</c> event.
    /// </summary>
    public TiltifyDonation? Donation { get; init; }

    /// <summary>
    /// Gets the parsed campaign facts payload when <see cref="EventType"/> is a <c>fact_updated</c> event.
    /// </summary>
    public TiltifyCampaignFacts? Facts { get; init; }
}

/// <summary>
/// Represents the outcome of verifying and parsing a Tiltify v5 webhook delivery.
/// </summary>
public sealed record TiltifyWebhookParseResult
{
    /// <summary>
    /// Gets the categorized parse and verification status.
    /// </summary>
    public TiltifyWebhookParseStatuses? Status { get; init; }

    /// <summary>
    /// Gets a value indicating whether signature, timestamp replay window, and payload parsing succeeded.
    /// </summary>
    [JsonIgnore]
    public bool IsValid => this.Status == TiltifyWebhookParseStatuses.Success;

    /// <summary>
    /// Gets a non-sensitive diagnostic message when validation failed.
    /// </summary>
    public string? ErrorMessage { get; init; }

    /// <summary>
    /// Gets the parsed event when <see cref="IsValid"/> is <see langword="true"/>.
    /// </summary>
    public TiltifyWebhookEvent? Event { get; init; }

    /// <summary>
    /// Categorizes Tiltify webhook verification and parsing outcomes.
    /// </summary>
    public enum TiltifyWebhookParseStatuses
    {
        /// <summary>
        /// The webhook signature, timestamp, and payload were valid.
        /// </summary>
        Success = 0,

        /// <summary>
        /// The HMAC-SHA256 Base64 signature did not match or was missing.
        /// </summary>
        InvalidSignature = 1,

        /// <summary>
        /// The ISO-8601 <c>X-Tiltify-Timestamp</c> header was invalid or outside the allowed replay window.
        /// </summary>
        ExpiredTimestamp = 2,

        /// <summary>
        /// The JSON body was invalid or used an unsupported event type.
        /// </summary>
        MalformedPayload = 3
    }
}

/// <summary>
/// Provides defensive JSON extraction helpers for Tiltify v5 REST and webhook payloads.
/// </summary>
internal static class TiltifyJsonParser
{
    /// <summary>
    /// Attempts to locate the first matching JSON property using exact and case-insensitive lookup.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Ordered candidate property names.</param>
    /// <param name="value">When this method returns <see langword="true"/>, contains the located JSON value.</param>
    /// <returns><see langword="true"/> when found; otherwise <see langword="false"/>.</returns>
    internal static bool TryGetProperty(JsonElement element, ReadOnlySpan<string> propertyNames, out JsonElement value)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            value = default;
            return false;
        }

        foreach (string name in propertyNames)
        {
            if (element.TryGetProperty(name, out value) && value.ValueKind != JsonValueKind.Undefined)
            {
                return true;
            }
        }

        foreach (string name in propertyNames)
        {
            foreach (JsonProperty property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    /// <summary>
    /// Reads a string value from the first matching property.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Ordered candidate property names.</param>
    /// <returns>The extracted string value, or <see langword="null"/> when absent.</returns>
    internal static string? ReadString(JsonElement element, params string[] propertyNames) =>
        !TryGetProperty(element, propertyNames, out JsonElement value) || value.ValueKind == JsonValueKind.Null
            ? null
            : value.ValueKind switch
            {
                JsonValueKind.String => value.GetString(),
                JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => value.GetRawText(),
                JsonValueKind.Undefined or JsonValueKind.Object or JsonValueKind.Array or JsonValueKind.Null => null,
                _ => null
            };

    /// <summary>
    /// Reads a decimal value from a JSON number or numeric string.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Ordered candidate property names.</param>
    /// <returns>The parsed decimal value, or <see langword="null"/> when absent or invalid.</returns>
    internal static decimal? ReadDecimal(JsonElement element, params string[] propertyNames)
    {
        if (!TryGetProperty(element, propertyNames, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Number)
        {
            return value.TryGetDecimal(out decimal numeric)
                ? numeric
                : value.TryGetDouble(out double doubleVal)
                ? Convert.ToDecimal(doubleVal, CultureInfo.InvariantCulture)
                : null;
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            string? raw = value.GetString();
            return !string.IsNullOrWhiteSpace(raw)
                && decimal.TryParse(raw.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out decimal parsed)
                ? parsed
                : null;
        }

        return null;
    }

    /// <summary>
    /// Reads an integer value from a JSON number or numeric string.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Ordered candidate property names.</param>
    /// <returns>The parsed integer value, or <see langword="null"/> when absent or invalid.</returns>
    internal static int? ReadInt32(JsonElement element, params string[] propertyNames)
    {
        if (!TryGetProperty(element, propertyNames, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int numeric))
        {
            return numeric;
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            string? raw = value.GetString();
            return !string.IsNullOrWhiteSpace(raw)
                && int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
                ? parsed
                : null;
        }

        return null;
    }

    /// <summary>
    /// Reads a boolean value from a JSON boolean or string token.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Ordered candidate property names.</param>
    /// <returns>The parsed boolean, or <see langword="null"/> when absent or invalid.</returns>
    internal static bool? ReadBoolean(JsonElement element, params string[] propertyNames) => !TryGetProperty(element, propertyNames, out JsonElement value) || value.ValueKind == JsonValueKind.Null
            ? null
            : value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.String when bool.TryParse(value.GetString()?.Trim(), out bool parsed) => parsed,
                JsonValueKind.Undefined or JsonValueKind.Object or JsonValueKind.Array or JsonValueKind.Number or JsonValueKind.Null or JsonValueKind.String => null,
                _ => null
            };

    /// <summary>
    /// Reads a UTC <see cref="DateTimeOffset"/> from an ISO-8601 string or Unix epoch seconds.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Ordered candidate property names.</param>
    /// <returns>The parsed UTC timestamp, or <see langword="null"/> when absent or invalid.</returns>
    internal static DateTimeOffset? ReadTimestampUtc(JsonElement element, params string[] propertyNames)
    {
        if (!TryGetProperty(element, propertyNames, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long unixSeconds))
        {
            try
            {
                return DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
            }
            catch (ArgumentOutOfRangeException)
            {
                return null;
            }
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            string? raw = value.GetString();
            if (!string.IsNullOrWhiteSpace(raw)
                && DateTimeOffset.TryParse(
                    raw.Trim(),
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out DateTimeOffset parsed))
            {
                return parsed;
            }
        }

        return null;
    }

    /// <summary>
    /// Reads a nested <see cref="TiltifyMoney"/> object from the specified property names.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Ordered candidate property names.</param>
    /// <returns>The parsed <see cref="TiltifyMoney"/>, or <see langword="null"/> when absent or invalid.</returns>
    internal static TiltifyMoney? ReadMoney(JsonElement element, params string[] propertyNames) =>
        TryGetProperty(element, propertyNames, out JsonElement moneyElement)
            ? TiltifyMoney.FromJsonElement(moneyElement)
            : null;

    /// <summary>
    /// Unwraps the top-level <c>data</c> element from a Tiltify v5 API response document.
    /// </summary>
    /// <param name="root">The parsed root JSON element.</param>
    /// <returns>The <c>data</c> property element when present; otherwise <paramref name="root"/>.</returns>
    internal static JsonElement UnwrapData(JsonElement root) =>
        TryGetProperty(root, ["data"], out JsonElement dataElement) ? dataElement : root;

    /// <summary>
    /// Parses a <see cref="TiltifyCampaignFacts"/> record from a JSON object element.
    /// </summary>
    /// <param name="element">The JSON object representing campaign facts.</param>
    /// <returns>The parsed <see cref="TiltifyCampaignFacts"/>.</returns>
    internal static TiltifyCampaignFacts ParseCampaignFacts(JsonElement element) => new()
    {
        Id = ReadString(element, "id"),
        Name = ReadString(element, "name"),
        Slug = ReadString(element, "slug"),
        CauseId = ReadString(element, "cause_id"),
        AmountRaised = ReadMoney(element, "amount_raised"),
        Goal = ReadMoney(element, "goal"),
        SupportingAmountRaised = ReadMoney(element, "supporting_amount_raised"),
        TotalAmountRaised = ReadMoney(element, "total_amount_raised"),
        UpdatedAtUtc = ReadTimestampUtc(element, "updated_at", "generated_at")
    };

    /// <summary>
    /// Parses a <see cref="TiltifyDonation"/> record from a JSON object element.
    /// </summary>
    /// <param name="element">The JSON object representing a donation.</param>
    /// <returns>The parsed <see cref="TiltifyDonation"/>.</returns>
    internal static TiltifyDonation ParseDonation(JsonElement element) => new()
    {
        Id = ReadString(element, "id"),
        CampaignId = ReadString(element, "campaign_id"),
        CauseId = ReadString(element, "cause_id"),
        DonorName = ReadString(element, "donor_name"),
        DonorComment = ReadString(element, "donor_comment"),
        Amount = ReadMoney(element, "amount"),
        IsAnonymous = ReadBoolean(element, "anonymous", "is_anonymous"),
        RewardId = ReadString(element, "reward_id"),
        PollId = ReadString(element, "poll_id"),
        PollOptionId = ReadString(element, "poll_option_id"),
        CompletedAtUtc = ReadTimestampUtc(element, "completed_at"),
        CreatedAtUtc = ReadTimestampUtc(element, "created_at")
    };

    /// <summary>
    /// Parses a <see cref="TiltifyPoll"/> record from a JSON object element.
    /// </summary>
    /// <param name="element">The JSON object representing a poll.</param>
    /// <returns>The parsed <see cref="TiltifyPoll"/>.</returns>
    internal static TiltifyPoll ParsePoll(JsonElement element)
    {
        List<TiltifyPollOption> options = [];
        if (TryGetProperty(element, ["options"], out JsonElement optionsElement) && optionsElement.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement option in optionsElement.EnumerateArray())
            {
                if (option.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                options.Add(new()
                {
                    Id = ReadString(option, "id"),
                    Name = ReadString(option, "name"),
                    AmountRaised = ReadMoney(option, "amount_raised"),
                    Quantity = ReadInt32(option, "quantity")
                });
            }
        }

        return new()
        {
            Id = ReadString(element, "id"),
            Name = ReadString(element, "name"),
            Active = ReadBoolean(element, "active"),
            AmountRaised = ReadMoney(element, "amount_raised"),
            Options = options,
            UpdatedAtUtc = ReadTimestampUtc(element, "updated_at")
        };
    }

    /// <summary>
    /// Parses a <see cref="TiltifyReward"/> record from a JSON object element.
    /// </summary>
    /// <param name="element">The JSON object representing a reward.</param>
    /// <returns>The parsed <see cref="TiltifyReward"/>.</returns>
    internal static TiltifyReward ParseReward(JsonElement element) => new()
    {
        Id = ReadString(element, "id"),
        Name = ReadString(element, "name"),
        Description = ReadString(element, "description"),
        Amount = ReadMoney(element, "amount"),
        Quantity = ReadInt32(element, "quantity"),
        QuantityRemaining = ReadInt32(element, "quantity_remaining"),
        Active = ReadBoolean(element, "active"),
        UpdatedAtUtc = ReadTimestampUtc(element, "updated_at")
    };

    /// <summary>
    /// Parses a <see cref="TiltifyMilestone"/> record from a JSON object element.
    /// </summary>
    /// <param name="element">The JSON object representing a milestone.</param>
    /// <returns>The parsed <see cref="TiltifyMilestone"/>.</returns>
    internal static TiltifyMilestone ParseMilestone(JsonElement element) => new()
    {
        Id = ReadString(element, "id"),
        Name = ReadString(element, "name"),
        Amount = ReadMoney(element, "amount"),
        Active = ReadBoolean(element, "active"),
        UpdatedAtUtc = ReadTimestampUtc(element, "updated_at")
    };

    /// <summary>
    /// Parses campaign facts from a raw JSON response body.
    /// </summary>
    /// <param name="json">The raw JSON body returned by <c>GET /api/public/facts/{fact_id}</c>.</param>
    /// <returns>The parsed <see cref="TiltifyCampaignFacts"/>.</returns>
    internal static TiltifyCampaignFacts ParseCampaignFactsResponse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return ParseCampaignFacts(UnwrapData(document.RootElement));
    }

    /// <summary>
    /// Parses a list of polls from a raw JSON response body.
    /// </summary>
    /// <param name="json">The raw JSON body returned by <c>GET /api/public/campaigns/{id}/polls</c>.</param>
    /// <returns>The parsed poll list.</returns>
    internal static IReadOnlyList<TiltifyPoll> ParsePollsResponse(string json) => ParseArrayResponse(json, ParsePoll);

    /// <summary>
    /// Parses a list of rewards from a raw JSON response body.
    /// </summary>
    /// <param name="json">The raw JSON body returned by <c>GET /api/public/campaigns/{id}/rewards</c>.</param>
    /// <returns>The parsed reward list.</returns>
    internal static IReadOnlyList<TiltifyReward> ParseRewardsResponse(string json) => ParseArrayResponse(json, ParseReward);

    /// <summary>
    /// Parses a list of milestones from a raw JSON response body.
    /// </summary>
    /// <param name="json">The raw JSON body returned by <c>GET /api/public/campaigns/{id}/milestones</c>.</param>
    /// <returns>The parsed milestone list.</returns>
    internal static IReadOnlyList<TiltifyMilestone> ParseMilestonesResponse(string json) => ParseArrayResponse(json, ParseMilestone);

    /// <summary>
    /// Parses a list of donations from a raw JSON response body.
    /// </summary>
    /// <param name="json">The raw JSON body returned by <c>GET /api/public/campaigns/{id}/donations</c>.</param>
    /// <returns>The parsed donation list.</returns>
    internal static IReadOnlyList<TiltifyDonation> ParseDonationsResponse(string json) => ParseArrayResponse(json, ParseDonation);

    /// <summary>
    /// Parses a JSON array wrapped in a Tiltify <c>data</c> envelope (or a bare root array).
    /// </summary>
    /// <typeparam name="T">The parsed item type.</typeparam>
    /// <param name="json">The raw JSON payload.</param>
    /// <param name="factory">Delegate converting each object element to <typeparamref name="T"/>.</param>
    /// <returns>The parsed read-only list of items.</returns>
    private static List<T> ParseArrayResponse<T>(string json, Func<JsonElement, T> factory)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement data = UnwrapData(document.RootElement);
        if (data.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        List<T> results = [];
        foreach (JsonElement item in data.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object)
            {
                results.Add(factory(item));
            }
        }

        return results;
    }
}
