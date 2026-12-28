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

namespace StreamActions.Integrations.Charity.StreamlabsCharity;

/// <summary>
/// Represents the outcome of a best-effort Streamlabs Charity polling request.
/// </summary>
/// <typeparam name="T">The parsed payload type.</typeparam>
/// <param name="Data">The parsed response data when successful; otherwise <see langword="default"/>.</param>
/// <param name="StatusCode">The HTTP status code returned by the endpoint (<c>0</c> when throttled locally).</param>
/// <param name="IsSuccess">Whether the request succeeded with a 2xx status code.</param>
/// <param name="IsEndpointUnavailable">Whether the endpoint returned <c>404</c>, <c>410</c>, or <c>5xx</c>.</param>
/// <param name="FallbackToSocketOnly">Whether callers should degrade gracefully to the shared Streamlabs Socket.IO stream only.</param>
/// <param name="IsThrottled">Whether the call was skipped because the conservative 30-second interval had not elapsed.</param>
/// <param name="ErrorMessage">Optional non-sensitive diagnostic detail.</param>
public sealed record StreamlabsCharityPollResult<T>(
    T? Data,
    int StatusCode,
    bool IsSuccess,
    bool IsEndpointUnavailable,
    bool FallbackToSocketOnly,
    bool IsThrottled = false,
    string? ErrorMessage = null);

/// <summary>
/// Represents a Streamlabs Charity campaign summary from <c>/api/v1/teams/@{teamSlug}/{campaignSlug}</c>.
/// </summary>
public sealed record StreamlabsCharityCampaign
{
    /// <summary>
    /// Gets the campaign identifier.
    /// </summary>
    public string? Id { get; init; }

    /// <summary>
    /// Gets the owning team identifier.
    /// </summary>
    public string? TeamId { get; init; }

    /// <summary>
    /// Gets the team URL slug.
    /// </summary>
    public string? TeamSlug { get; init; }

    /// <summary>
    /// Gets the campaign URL slug.
    /// </summary>
    public string? CampaignSlug { get; init; }

    /// <summary>
    /// Gets the campaign title.
    /// </summary>
    public string? Title { get; init; }

    /// <summary>
    /// Gets the ISO-4217 currency code.
    /// </summary>
    public string? CurrencyCode { get; init; }

    /// <summary>
    /// Gets the total amount raised so far.
    /// </summary>
    public decimal? AmountRaised { get; init; }

    /// <summary>
    /// Gets the fundraising goal amount.
    /// </summary>
    public decimal? GoalAmount { get; init; }

    /// <summary>
    /// Gets the benefiting charity display name.
    /// </summary>
    public string? CharityName { get; init; }

    /// <summary>
    /// Gets the total donation count.
    /// </summary>
    public int? DonationsCount { get; init; }
}

/// <summary>
/// Represents a Streamlabs Charity team member from <c>/api/v1/teams/{teamId}/members</c>.
/// </summary>
public sealed record StreamlabsCharityMember
{
    /// <summary>
    /// Gets the member identifier.
    /// </summary>
    public string? Id { get; init; }

    /// <summary>
    /// Gets the member display name.
    /// </summary>
    public string? DisplayName { get; init; }

    /// <summary>
    /// Gets the member URL slug.
    /// </summary>
    public string? Slug { get; init; }

    /// <summary>
    /// Gets the total amount raised by this member.
    /// </summary>
    public decimal? AmountRaised { get; init; }

    /// <summary>
    /// Gets the member's fundraising goal.
    /// </summary>
    public decimal? GoalAmount { get; init; }

    /// <summary>
    /// Gets the member avatar image URI, if present.
    /// </summary>
    public Uri? AvatarUrl { get; init; }
}

/// <summary>
/// Represents a Streamlabs Charity leaderboard entry from <c>/api/v1/teams/{teamId}/leaderboards</c>.
/// </summary>
public sealed record StreamlabsCharityLeaderboardEntry
{
    /// <summary>
    /// Gets the leaderboard rank position.
    /// </summary>
    public int? Rank { get; init; }

    /// <summary>
    /// Gets the donor or member display name.
    /// </summary>
    public string? DisplayName { get; init; }

    /// <summary>
    /// Gets the total contribution amount.
    /// </summary>
    public decimal? Amount { get; init; }

    /// <summary>
    /// Gets the ISO-4217 currency code.
    /// </summary>
    public string? CurrencyCode { get; init; }
}

/// <summary>
/// Represents a Streamlabs Charity donation returned by <c>/api/v1/teams/{teamId}/donations</c>.
/// </summary>
public sealed record StreamlabsCharityPolledDonation
{
    /// <summary>
    /// Gets the Streamlabs Charity donation identifier (<c>charity_donation_id</c>).
    /// </summary>
    public string? CharityDonationId { get; init; }

    /// <summary>
    /// Gets the fallback donation record identifier (<c>id</c>).
    /// </summary>
    public string? DonationId { get; init; }

    /// <summary>
    /// Gets the donor display name.
    /// </summary>
    public string? From { get; init; }

    /// <summary>
    /// Gets the numeric donation amount.
    /// </summary>
    public decimal? Amount { get; init; }

    /// <summary>
    /// Gets the ISO-4217 currency code.
    /// </summary>
    public string? CurrencyCode { get; init; }

    /// <summary>
    /// Gets the optional supporter comment message.
    /// </summary>
    public string? Message { get; init; }

    /// <summary>
    /// Gets the UTC timestamp when the donation was created.
    /// </summary>
    public DateTimeOffset? CreatedAtUtc { get; init; }
}

/// <summary>
/// Represents a Streamlabs Charity milestone returned by <c>/api/v1/widgets/milestones/{token}</c>.
/// </summary>
public sealed record StreamlabsCharityMilestone
{
    /// <summary>
    /// Gets the milestone identifier.
    /// </summary>
    public string? Id { get; init; }

    /// <summary>
    /// Gets the milestone display title.
    /// </summary>
    public string? Title { get; init; }

    /// <summary>
    /// Gets the milestone target amount.
    /// </summary>
    public decimal? Amount { get; init; }

    /// <summary>
    /// Gets a value indicating whether the milestone has been reached.
    /// </summary>
    public bool? IsReached { get; init; }
}

/// <summary>
/// Provides defensive JSON extraction helpers for best-effort Streamlabs Charity web endpoints.
/// </summary>
internal static class StreamlabsCharityJsonParser
{
    /// <summary>
    /// Parses a <see cref="StreamlabsCharityCampaign"/> from raw JSON.
    /// </summary>
    /// <param name="json">The raw JSON response body.</param>
    /// <returns>The parsed campaign record.</returns>
    internal static StreamlabsCharityCampaign ParseCampaign(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = UnwrapObject(document.RootElement);
        string? charityName = ReadString(root, "charity_name", "charityName");
        if (string.IsNullOrWhiteSpace(charityName) && TryGetProperty(root, ["charity"], out JsonElement charityObj) && charityObj.ValueKind == JsonValueKind.Object)
        {
            charityName = ReadString(charityObj, "name", "display_name");
        }

        return new()
        {
            Id = ReadString(root, "id", "campaign_id"),
            TeamId = ReadString(root, "team_id", "teamId"),
            TeamSlug = ReadString(root, "team_slug", "teamSlug"),
            CampaignSlug = ReadString(root, "slug", "campaign_slug", "campaignSlug"),
            Title = ReadString(root, "title", "name"),
            CurrencyCode = ReadString(root, "currency", "currency_code"),
            AmountRaised = ReadDecimal(root, "amount_raised", "raised", "total_raised"),
            GoalAmount = ReadDecimal(root, "goal_amount", "goal"),
            CharityName = charityName,
            DonationsCount = ReadInt32(root, "donations_count", "donation_count")
        };
    }

    /// <summary>
    /// Parses a list of <see cref="StreamlabsCharityMember"/> items from raw JSON.
    /// </summary>
    /// <param name="json">The raw JSON response body.</param>
    /// <returns>The parsed team member list.</returns>
    internal static IReadOnlyList<StreamlabsCharityMember> ParseMembers(string json) =>
        ParseArray(json, ["data", "members"], static item => new StreamlabsCharityMember
        {
            Id = ReadString(item, "id", "member_id"),
            DisplayName = ReadString(item, "display_name", "name"),
            Slug = ReadString(item, "slug"),
            AmountRaised = ReadDecimal(item, "amount_raised", "raised"),
            GoalAmount = ReadDecimal(item, "goal_amount", "goal"),
            AvatarUrl = ReadUri(item, "avatar_url", "avatar")
        });

    /// <summary>
    /// Parses a list of <see cref="StreamlabsCharityLeaderboardEntry"/> items from raw JSON.
    /// </summary>
    /// <param name="json">The raw JSON response body.</param>
    /// <returns>The parsed leaderboard list.</returns>
    internal static IReadOnlyList<StreamlabsCharityLeaderboardEntry> ParseLeaderboards(string json) =>
        ParseArray(json, ["data", "leaderboards", "donors"], static item => new StreamlabsCharityLeaderboardEntry
        {
            Rank = ReadInt32(item, "rank", "position"),
            DisplayName = ReadString(item, "display_name", "name", "from"),
            Amount = ReadDecimal(item, "amount", "total"),
            CurrencyCode = ReadString(item, "currency", "currency_code")
        });

    /// <summary>
    /// Parses a list of <see cref="StreamlabsCharityPolledDonation"/> items from raw JSON.
    /// </summary>
    /// <param name="json">The raw JSON response body.</param>
    /// <returns>The parsed donation list.</returns>
    internal static IReadOnlyList<StreamlabsCharityPolledDonation> ParseDonations(string json) =>
        ParseArray(json, ["data", "donations"], static item => new StreamlabsCharityPolledDonation
        {
            CharityDonationId = ReadString(item, "charity_donation_id", "charityDonationId"),
            DonationId = ReadString(item, "id", "donation_id"),
            From = ReadString(item, "from", "name", "display_name"),
            Amount = ReadDecimal(item, "amount"),
            CurrencyCode = ReadString(item, "currency", "currency_code"),
            Message = ReadString(item, "message", "comment"),
            CreatedAtUtc = ReadTimestampUtc(item, "created_at", "createdAt")
        });

    /// <summary>
    /// Parses a list of <see cref="StreamlabsCharityMilestone"/> items from raw JSON.
    /// </summary>
    /// <param name="json">The raw JSON response body.</param>
    /// <returns>The parsed milestone list.</returns>
    internal static IReadOnlyList<StreamlabsCharityMilestone> ParseMilestones(string json) =>
        ParseArray(json, ["data", "milestones"], static item => new StreamlabsCharityMilestone
        {
            Id = ReadString(item, "id", "milestone_id"),
            Title = ReadString(item, "title", "name"),
            Amount = ReadDecimal(item, "amount", "target_amount"),
            IsReached = ReadBoolean(item, "is_reached", "reached", "completed")
        });

    /// <summary>
    /// Unwraps a nested <c>data</c> object when present.
    /// </summary>
    /// <param name="root">The parsed root JSON element.</param>
    /// <returns>The object element to read fields from.</returns>
    private static JsonElement UnwrapObject(JsonElement root) =>
        root.ValueKind == JsonValueKind.Object
        && TryGetProperty(root, ["data"], out JsonElement data)
        && data.ValueKind == JsonValueKind.Object
            ? data
            : root;

    /// <summary>
    /// Parses an array from the root element or from one of the supplied wrapper property names.
    /// </summary>
    /// <typeparam name="T">The parsed item type.</typeparam>
    /// <param name="json">The raw JSON body.</param>
    /// <param name="wrapperNames">Candidate wrapper property names.</param>
    /// <param name="factory">Delegate mapping each object element.</param>
    /// <returns>The parsed read-only list.</returns>
    private static List<T> ParseArray<T>(
        string json,
        ReadOnlySpan<string> wrapperNames,
        Func<JsonElement, T> factory)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement target = document.RootElement;
        if (target.ValueKind == JsonValueKind.Object && TryGetProperty(target, wrapperNames, out JsonElement nested))
        {
            target = nested;
        }

        if (target.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        List<T> results = [];
        foreach (JsonElement item in target.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object)
            {
                results.Add(factory(item));
            }
        }

        return results;
    }

    /// <summary>
    /// Attempts to locate the first matching JSON property case-insensitively.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Candidate property names.</param>
    /// <param name="value">When found, contains the property value.</param>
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
    /// Reads a string value.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Candidate property names.</param>
    /// <returns>The string value or <see langword="null"/>.</returns>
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
    /// Reads a decimal value.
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
    /// Reads an integer value.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Candidate property names.</param>
    /// <returns>The parsed integer value or <see langword="null"/>.</returns>
    private static int? ReadInt32(JsonElement element, params string[] propertyNames) =>
        !TryGetProperty(element, propertyNames, out JsonElement value) || value.ValueKind == JsonValueKind.Null
            ? null
            : value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int numeric)
            ? numeric
            : value.ValueKind == JsonValueKind.String
            && int.TryParse(value.GetString()?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
            ? parsed
            : null;

    /// <summary>
    /// Reads a boolean value.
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

    /// <summary>
    /// Reads an absolute HTTP/HTTPS <see cref="Uri"/> value.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Candidate property names.</param>
    /// <returns>The parsed URI or <see langword="null"/>.</returns>
    private static Uri? ReadUri(JsonElement element, params string[] propertyNames)
    {
        string? raw = ReadString(element, propertyNames);
        return !string.IsNullOrWhiteSpace(raw)
            && Uri.TryCreate(raw.Trim(), UriKind.Absolute, out Uri? uri)
            && (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                || string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
            ? uri
            : null;
    }

    /// <summary>
    /// Reads a UTC <see cref="DateTimeOffset"/> timestamp.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Candidate property names.</param>
    /// <returns>The parsed timestamp or <see langword="null"/>.</returns>
    private static DateTimeOffset? ReadTimestampUtc(JsonElement element, params string[] propertyNames)
    {
        string? raw = ReadString(element, propertyNames);
        return !string.IsNullOrWhiteSpace(raw)
            && DateTimeOffset.TryParse(
                raw.Trim(),
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out DateTimeOffset parsed)
            ? parsed
            : null;
    }
}
