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

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace StreamActions.Integrations.Charity.JustGiving;

/// <summary>
/// Identifies Blackbaud SKY API subscription tiers and their daily JustGiving API call caps.
/// </summary>
public enum JustGivingApiTiers
{
    /// <summary>
    /// Free tier capped at 1,000 calls per UTC day.
    /// </summary>
    Free = 0,

    /// <summary>
    /// Standard tier capped at 25,000 calls per UTC day.
    /// </summary>
    Standard = 1,

    /// <summary>
    /// Partner tier capped at 500,000 calls per UTC day.
    /// </summary>
    Partner = 2
}

/// <summary>
/// Represents a diagnostic snapshot of the JustGiving Blackbaud SKY API quota governor state.
/// </summary>
/// <param name="Tier">The active Blackbaud SKY API subscription tier.</param>
/// <param name="DailyLimit">The maximum allowed requests per UTC day for <paramref name="Tier"/>.</param>
/// <param name="DailyUsed">The number of requests consumed since the current <c>00:00 UTC</c> reset.</param>
/// <param name="DailyRemaining">The remaining daily call budget before reaching <paramref name="DailyLimit"/>.</param>
/// <param name="NextDailyResetUtc">The upcoming <c>00:00 UTC</c> quota reset timestamp.</param>
/// <param name="TimeUntilDailyReset">The countdown duration until <paramref name="NextDailyResetUtc"/>.</param>
/// <param name="CallsInLastSecond">The number of calls recorded inside the rolling 1-second burst window.</param>
/// <param name="MaxCallsPerSecond">The maximum allowed requests per second (<c>10</c>).</param>
/// <param name="RetryAfterUntilUtc">The UTC timestamp until which requests are deferred following a <c>429</c> response.</param>
/// <param name="IsQuotaExhaustedHalted">Whether non-essential polling is halted following a <c>403 Forbidden</c> quota error.</param>
/// <param name="HaltReason">Optional non-sensitive explanation when polling is halted or throttled.</param>
public sealed record JustGivingQuotaSnapshot(
    JustGivingApiTiers Tier,
    int DailyLimit,
    int DailyUsed,
    int DailyRemaining,
    DateTimeOffset NextDailyResetUtc,
    TimeSpan TimeUntilDailyReset,
    int CallsInLastSecond,
    int MaxCallsPerSecond,
    DateTimeOffset? RetryAfterUntilUtc,
    bool IsQuotaExhaustedHalted,
    string? HaltReason);

/// <summary>
/// Represents a PKCE <c>S256</c> verifier and challenge pair for JustGiving Blackbaud SKY API OAuth2 authorization.
/// </summary>
/// <param name="CodeVerifier">The Base64URL-encoded code verifier retained by the client for token exchange.</param>
/// <param name="CodeChallenge">The Base64URL-encoded SHA-256 hash sent as <c>code_challenge</c>.</param>
/// <param name="CodeChallengeMethod">The PKCE transformation method (<c>"S256"</c>).</param>
public sealed record JustGivingPkceChallenge(
    string CodeVerifier,
    string CodeChallenge,
    string CodeChallengeMethod);

/// <summary>
/// Represents parameters used to build a JustGiving Blackbaud SKY API OAuth2 authorization URI.
/// </summary>
public sealed record JustGivingOAuthAuthorizeRequest
{
    /// <summary>
    /// Gets the Blackbaud SKY API application client identifier.
    /// </summary>
    public string? ClientId { get; init; }

    /// <summary>
    /// Gets the registered redirect URI.
    /// </summary>
    public Uri? RedirectUri { get; init; }

    /// <summary>
    /// Gets an optional opaque CSRF state token.
    /// </summary>
    public string? State { get; init; }

    /// <summary>
    /// Gets an optional space-delimited scope string.
    /// </summary>
    public string? Scope { get; init; }

    /// <summary>
    /// Gets the optional PKCE <c>S256</c> code challenge.
    /// </summary>
    public string? CodeChallenge { get; init; }

    /// <summary>
    /// Gets the PKCE challenge method (defaults to <c>"S256"</c> when <see cref="CodeChallenge"/> is provided).
    /// </summary>
    public string? CodeChallengeMethod { get; init; }
}

/// <summary>
/// Represents parameters sent to the Blackbaud SKY API OAuth2 token endpoint (<c>POST https://oauth2.sky.blackbaud.com/token</c>).
/// </summary>
public sealed record JustGivingOAuthTokenRequest
{
    /// <summary>
    /// Gets the OAuth2 grant type (<c>"authorization_code"</c> or <c>"refresh_token"</c>).
    /// </summary>
    [JsonPropertyName("grant_type")]
    public string? GrantType { get; init; }

    /// <summary>
    /// Gets the Blackbaud application client identifier.
    /// </summary>
    [JsonPropertyName("client_id")]
    public string? ClientId { get; init; }

    /// <summary>
    /// Gets the Blackbaud application client secret.
    /// </summary>
    [JsonPropertyName("client_secret")]
    public string? ClientSecret { get; init; }

    /// <summary>
    /// Gets the authorization code when exchanging a code.
    /// </summary>
    [JsonPropertyName("code")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Code { get; init; }

    /// <summary>
    /// Gets the PKCE code verifier matching the authorization challenge.
    /// </summary>
    [JsonPropertyName("code_verifier")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CodeVerifier { get; init; }

    /// <summary>
    /// Gets the refresh token when refreshing an access token.
    /// </summary>
    [JsonPropertyName("refresh_token")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RefreshToken { get; init; }

    /// <summary>
    /// Gets the redirect URI associated with the authorization code.
    /// </summary>
    [JsonPropertyName("redirect_uri")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Uri? RedirectUri { get; init; }
}

/// <summary>
/// Represents the JSON response returned by the Blackbaud SKY API OAuth2 token endpoint.
/// </summary>
public sealed record JustGivingOAuthTokenResponse
{
    /// <summary>
    /// Gets the issued bearer access token.
    /// </summary>
    [JsonPropertyName("access_token")]
    public string? AccessToken { get; init; }

    /// <summary>
    /// Gets the issued refresh token.
    /// </summary>
    [JsonPropertyName("refresh_token")]
    public string? RefreshToken { get; init; }

    /// <summary>
    /// Gets the token type (typically <c>"bearer"</c>).
    /// </summary>
    [JsonPropertyName("token_type")]
    public string? TokenType { get; init; }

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
    /// Gets the granted OAuth2 scope string.
    /// </summary>
    [JsonPropertyName("scope")]
    public string? Scope { get; init; }

    /// <summary>
    /// Gets the Blackbaud environment identifier associated with the authorization.
    /// </summary>
    [JsonPropertyName("environment_id")]
    public string? EnvironmentId { get; init; }

    /// <summary>
    /// Gets the Blackbaud environment display name.
    /// </summary>
    [JsonPropertyName("environment_name")]
    public string? EnvironmentName { get; init; }
}

/// <summary>
/// Represents a JustGiving fundraising milestone.
/// </summary>
public sealed record JustGivingMilestone
{
    /// <summary>
    /// Gets the milestone identifier.
    /// </summary>
    public string? Id { get; init; }

    /// <summary>
    /// Gets the milestone title or description.
    /// </summary>
    public string? Name { get; init; }

    /// <summary>
    /// Gets the target amount for the milestone.
    /// </summary>
    public decimal? TargetAmount { get; init; }

    /// <summary>
    /// Gets a value indicating whether the milestone target has been achieved.
    /// </summary>
    public bool? IsAchieved { get; init; }
}

/// <summary>
/// Represents a JustGiving fundraising page summary and totals from the Blackbaud SKY API.
/// </summary>
public sealed record JustGivingFundraisingPage
{
    /// <summary>
    /// Gets the numeric page identifier.
    /// </summary>
    public long? PageId { get; init; }

    /// <summary>
    /// Gets the URL short name of the fundraising page.
    /// </summary>
    public string? PageShortName { get; init; }

    /// <summary>
    /// Gets the display title of the fundraising page.
    /// </summary>
    public string? Title { get; init; }

    /// <summary>
    /// Gets the ISO-4217 currency code for monetary totals.
    /// </summary>
    public string? CurrencyCode { get; init; }

    /// <summary>
    /// Gets the fundraising target amount.
    /// </summary>
    public decimal? FundraisingTarget { get; init; }

    /// <summary>
    /// Gets the offline total raised.
    /// </summary>
    public decimal? TotalRaisedOffline { get; init; }

    /// <summary>
    /// Gets the online total raised.
    /// </summary>
    public decimal? TotalRaisedOnline { get; init; }

    /// <summary>
    /// Gets the percentage of the fundraising target reached.
    /// </summary>
    public decimal? TotalRaisedPercentageOfFundraisingTarget { get; init; }

    /// <summary>
    /// Gets the combined grand total raised excluding Gift Aid.
    /// </summary>
    public decimal? GrandTotalRaisedExcludingGiftAid { get; init; }

    /// <summary>
    /// Gets the estimated Gift Aid tax reclaim total.
    /// </summary>
    public decimal? TotalEstimatedGiftAid { get; init; }

    /// <summary>
    /// Gets the UTC fundraising event date.
    /// </summary>
    public DateTimeOffset? EventDateUtc { get; init; }

    /// <summary>
    /// Gets the associated charity identifier.
    /// </summary>
    public long? CharityId { get; init; }

    /// <summary>
    /// Gets any milestones returned with the page payload.
    /// </summary>
    public IReadOnlyList<JustGivingMilestone>? Milestones { get; init; }
}

/// <summary>
/// Represents a JustGiving donation retrieved via the Blackbaud SKY API.
/// </summary>
public sealed record JustGivingDonation
{
    /// <summary>
    /// Gets the unique donation identifier.
    /// </summary>
    public string? Id { get; init; }

    /// <summary>
    /// Gets the fundraising page short name.
    /// </summary>
    public string? PageShortName { get; init; }

    /// <summary>
    /// Gets the donor display name.
    /// </summary>
    public string? DonorDisplayName { get; init; }

    /// <summary>
    /// Gets the optional message submitted with the donation.
    /// </summary>
    public string? Message { get; init; }

    /// <summary>
    /// Gets the donation amount in the page currency.
    /// </summary>
    public decimal? Amount { get; init; }

    /// <summary>
    /// Gets the ISO-4217 currency code for <see cref="Amount"/>.
    /// </summary>
    public string? CurrencyCode { get; init; }

    /// <summary>
    /// Gets the estimated Gift Aid tax reclaim amount, if present.
    /// </summary>
    public decimal? EstimatedTaxReclaim { get; init; }

    /// <summary>
    /// Gets the donor's local currency amount, if present.
    /// </summary>
    public decimal? DonorLocalAmount { get; init; }

    /// <summary>
    /// Gets the donor's local ISO-4217 currency code, if present.
    /// </summary>
    public string? DonorLocalCurrencyCode { get; init; }

    /// <summary>
    /// Gets the UTC donation timestamp parsed from either ISO-8601 or legacy ASP.NET AJAX <c>/Date(...)/</c> syntax.
    /// </summary>
    public DateTimeOffset? DonationDateUtc { get; init; }

    /// <summary>
    /// Gets the donation settlement status string.
    /// </summary>
    public string? Status { get; init; }
}

/// <summary>
/// Provides defensive JSON and timestamp parsing helpers for JustGiving Blackbaud SKY API payloads,
/// including legacy ASP.NET AJAX <c>/Date(epochMs+0000)/</c> strings.
/// </summary>
internal static partial class JustGivingJsonParser
{
    /// <summary>
    /// Compiled regex matching legacy ASP.NET AJAX date tokens such as <c>/Date(1700000000000+0000)/</c>.
    /// </summary>
    /// <returns>The compiled <see cref="Regex"/> instance.</returns>
    [GeneratedRegex(@"^/Date\((?<ms>-?\d+)(?:[+-]\d{4})?\)/$", RegexOptions.CultureInvariant)]
    private static partial Regex AspNetAjaxDateRegex();

    /// <summary>
    /// Parses a JustGiving timestamp formatted as either ISO-8601 or legacy ASP.NET AJAX <c>/Date(epochMs+0000)/</c>.
    /// </summary>
    /// <param name="raw">The raw timestamp string.</param>
    /// <returns>The parsed UTC <see cref="DateTimeOffset"/>, or <see langword="null"/> when invalid.</returns>
    internal static DateTimeOffset? ParseTimestampUtc(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        string trimmed = raw.Trim();
        Match match = AspNetAjaxDateRegex().Match(trimmed);
        if (match.Success && long.TryParse(match.Groups["ms"].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long epochMs))
        {
            try
            {
                return DateTimeOffset.FromUnixTimeMilliseconds(epochMs);
            }
            catch (ArgumentOutOfRangeException)
            {
                return null;
            }
        }

        return DateTimeOffset.TryParse(
            trimmed,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out DateTimeOffset parsed)
            ? parsed
            : null;
    }

    /// <summary>
    /// Parses a <see cref="JustGivingFundraisingPage"/> from raw JSON.
    /// </summary>
    /// <param name="json">The raw JSON response body.</param>
    /// <returns>The parsed fundraising page summary.</returns>
    internal static JustGivingFundraisingPage ParseFundraisingPage(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        decimal? target = ReadDecimal(root, "fundraisingTarget");
        decimal? grandTotal = ReadDecimal(root, "grandTotalRaisedExcludingGiftAid");
        decimal? raisedOnline = ReadDecimal(root, "totalRaisedOnline");
        decimal? raisedOffline = ReadDecimal(root, "totalRaisedOffline");
        decimal? currentTotal = grandTotal ?? ((raisedOnline ?? 0m) + (raisedOffline ?? 0m));

        List<JustGivingMilestone> milestones = [];
        if (TryGetProperty(root, ["milestones"], out JsonElement milestonesElement) && milestonesElement.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in milestonesElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                decimal? milestoneTarget = ReadDecimal(item, "targetAmount", "amount");
                bool? isAchieved = ReadBoolean(item, "isAchieved", "achieved")
                    ?? (milestoneTarget.HasValue && currentTotal.HasValue ? currentTotal.Value >= milestoneTarget.Value : null);
                milestones.Add(new()
                {
                    Id = ReadString(item, "id", "milestoneId"),
                    Name = ReadString(item, "name", "title", "description"),
                    TargetAmount = milestoneTarget,
                    IsAchieved = isAchieved
                });
            }
        }

        return new()
        {
            PageId = ReadInt64(root, "pageId"),
            PageShortName = ReadString(root, "pageShortName"),
            Title = ReadString(root, "title"),
            CurrencyCode = ReadString(root, "currencyCode"),
            FundraisingTarget = target,
            TotalRaisedOffline = raisedOffline,
            TotalRaisedOnline = raisedOnline,
            TotalRaisedPercentageOfFundraisingTarget = ReadDecimal(root, "totalRaisedPercentageOfFundraisingTarget"),
            GrandTotalRaisedExcludingGiftAid = grandTotal,
            TotalEstimatedGiftAid = ReadDecimal(root, "totalEstimatedGiftAid"),
            EventDateUtc = ParseTimestampUtc(ReadString(root, "eventDate")),
            CharityId = ReadInt64(root, "charityId"),
            Milestones = milestones
        };
    }

    /// <summary>
    /// Parses a list of <see cref="JustGivingDonation"/> records from raw JSON.
    /// </summary>
    /// <param name="json">The raw JSON response body.</param>
    /// <param name="pageShortName">Optional page short name assigned when omitted per item.</param>
    /// <returns>The parsed donation list.</returns>
    internal static IReadOnlyList<JustGivingDonation> ParseDonations(string json, string? pageShortName = null)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        JsonElement array = root;
        if (root.ValueKind == JsonValueKind.Object && TryGetProperty(root, ["donations", "value"], out JsonElement nested))
        {
            array = nested;
        }

        if (array.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        List<JustGivingDonation> results = [];
        foreach (JsonElement item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            results.Add(new()
            {
                Id = ReadString(item, "id", "donationId"),
                PageShortName = ReadString(item, "pageShortName") ?? pageShortName,
                DonorDisplayName = ReadString(item, "donorDisplayName"),
                Message = ReadString(item, "message"),
                Amount = ReadDecimal(item, "amount"),
                CurrencyCode = ReadString(item, "currencyCode"),
                EstimatedTaxReclaim = ReadDecimal(item, "estimatedTaxReclaim"),
                DonorLocalAmount = ReadDecimal(item, "donorLocalAmount"),
                DonorLocalCurrencyCode = ReadString(item, "donorLocalCurrencyCode"),
                DonationDateUtc = ParseTimestampUtc(ReadString(item, "donationDate")),
                Status = ReadString(item, "status")
            });
        }

        return results;
    }

    /// <summary>
    /// Attempts to locate the first matching JSON property case-insensitively.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Candidate property names.</param>
    /// <param name="value">When found, contains the matching property value.</param>
    /// <returns><see langword="true"/> when found; otherwise <see langword="false"/>.</returns>
    private static bool TryGetProperty(JsonElement element, ReadOnlySpan<string> propertyNames, out JsonElement value)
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
    /// Reads a string property value.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Candidate property names.</param>
    /// <returns>The extracted string value or <see langword="null"/>.</returns>
    private static string? ReadString(JsonElement element, params string[] propertyNames) =>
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
    /// Reads a 64-bit integer property value.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Candidate property names.</param>
    /// <returns>The parsed integer value or <see langword="null"/>.</returns>
    private static long? ReadInt64(JsonElement element, params string[] propertyNames) =>
        !TryGetProperty(element, propertyNames, out JsonElement value) || value.ValueKind == JsonValueKind.Null
            ? null
            : value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long numeric)
            ? numeric
            : value.ValueKind == JsonValueKind.String
            && long.TryParse(value.GetString()?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed)
            ? parsed
            : null;

    /// <summary>
    /// Reads a decimal property value.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Candidate property names.</param>
    /// <returns>The parsed decimal value or <see langword="null"/>.</returns>
    private static decimal? ReadDecimal(JsonElement element, params string[] propertyNames) =>
        !TryGetProperty(element, propertyNames, out JsonElement value) || value.ValueKind == JsonValueKind.Null
            ? null
            : value.ValueKind == JsonValueKind.Number
            ? value.TryGetDecimal(out decimal numeric)
                ? numeric
                : value.TryGetDouble(out double doubleVal)
                ? Convert.ToDecimal(doubleVal, CultureInfo.InvariantCulture)
                : null
            : value.ValueKind == JsonValueKind.String
            && decimal.TryParse(value.GetString()?.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out decimal parsed)
            ? parsed
            : null;

    /// <summary>
    /// Reads a boolean property value.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Candidate property names.</param>
    /// <returns>The parsed boolean value or <see langword="null"/>.</returns>
    private static bool? ReadBoolean(JsonElement element, params string[] propertyNames) => !TryGetProperty(element, propertyNames, out JsonElement value) || value.ValueKind == JsonValueKind.Null
            ? null
            : value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.String when bool.TryParse(value.GetString()?.Trim(), out bool parsed) => parsed,
                JsonValueKind.Undefined or JsonValueKind.Object or JsonValueKind.Array or JsonValueKind.Number or JsonValueKind.Null or JsonValueKind.String => null,
                _ => null
            };
}
