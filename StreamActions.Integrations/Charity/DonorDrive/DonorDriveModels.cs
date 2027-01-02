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

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace StreamActions.Integrations.Charity.DonorDrive;

/// <summary>
/// Represents a curated DonorDrive tenant preset (for example, Extra Life or Stack Up).
/// </summary>
/// <param name="Id">The canonical lowercase preset identifier.</param>
/// <param name="DisplayName">The human-readable charity program name.</param>
/// <param name="BaseUri">The HTTPS base URI of the DonorDrive tenant.</param>
public sealed record DonorDriveTenantPreset(string Id, string DisplayName, Uri BaseUri);

/// <summary>
/// Provides curated DonorDrive tenant presets and strict HTTPS custom tenant host validation.
/// </summary>
public static class DonorDriveTenantPresets
{
    /// <summary>
    /// Gets the curated preset for Extra Life.
    /// </summary>
    public static DonorDriveTenantPreset ExtraLife { get; } = new(
        "extra-life",
        "Extra Life",
        new("https://www.extra-life.org/"));

    /// <summary>
    /// Gets the curated preset for Stack Up.
    /// </summary>
    public static DonorDriveTenantPreset StackUp { get; } = new(
        "stack-up",
        "Stack Up",
        new("https://stackup.donordrive.com/"));

    /// <summary>
    /// Gets the curated preset for Children's Miracle Network Hospitals.
    /// </summary>
    public static DonorDriveTenantPreset ChildrensMiracleNetworkHospitals { get; } = new(
        "cmn-hospitals",
        "Children's Miracle Network Hospitals",
        new("https://www.helpmakemiracles.org/"));

    /// <summary>
    /// Gets the curated preset for Miracle Network Dance Marathon.
    /// </summary>
    public static DonorDriveTenantPreset MiracleNetworkDanceMarathon { get; } = new(
        "dance-marathon",
        "Miracle Network Dance Marathon",
        new("https://events.dancemarathon.com/"));

    /// <summary>
    /// Gets the curated preset for CureSearch.
    /// </summary>
    public static DonorDriveTenantPreset CureSearch { get; } = new(
        "curesearch",
        "CureSearch",
        new("https://give.curesearch.org/"));

    /// <summary>
    /// Gets the curated preset for AFSP (American Foundation for Suicide Prevention).
    /// </summary>
    public static DonorDriveTenantPreset Afsp { get; } = new(
        "afsp",
        "AFSP",
        new("https://supporting.afsp.org/"));

    /// <summary>
    /// Gets all curated DonorDrive tenant presets.
    /// </summary>
    public static IReadOnlyList<DonorDriveTenantPreset> All { get; } =
    [
        ExtraLife,
        StackUp,
        ChildrensMiracleNetworkHospitals,
        MiracleNetworkDanceMarathon,
        CureSearch,
        Afsp
    ];

    /// <summary>
    /// Attempts to resolve a curated preset by identifier (case-insensitive).
    /// </summary>
    /// <param name="presetId">The preset identifier to look up.</param>
    /// <returns>The matching <see cref="DonorDriveTenantPreset"/>, or <see langword="null"/> when not found.</returns>
    public static DonorDriveTenantPreset? FindById(string? presetId)
    {
        if (string.IsNullOrWhiteSpace(presetId))
        {
            return null;
        }

        string trimmed = presetId.Trim();
        return All.FirstOrDefault(p => string.Equals(p.Id, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Validates a custom DonorDrive tenant URL string, permitting only absolute HTTPS URIs with valid non-local hosts.
    /// </summary>
    /// <param name="rawUrl">The raw tenant URL string.</param>
    /// <param name="normalizedBaseUri">When valid, contains the normalized HTTPS base URI ending in <c>'/'</c>.</param>
    /// <param name="errorMessage">When invalid, contains a descriptive validation error message.</param>
    /// <returns><see langword="true"/> when valid; otherwise <see langword="false"/>.</returns>
    [SuppressMessage("Design", "CA1021:Avoid out parameters", Justification = "Validation helper returns normalized URI and diagnostic error message alongside boolean outcome.")]
    public static bool ValidateTenantHost(
        string? rawUrl,
        out Uri? normalizedBaseUri,
        out string? errorMessage)
    {
        normalizedBaseUri = null;
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            errorMessage = "DonorDrive tenant URL is required.";
            return false;
        }

        if (!Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out Uri? candidate))
        {
            errorMessage = "DonorDrive tenant URL must be a valid absolute HTTPS URI.";
            return false;
        }

        return ValidateTenantHost(candidate, out normalizedBaseUri, out errorMessage);
    }

    /// <summary>
    /// Validates a custom DonorDrive tenant <see cref="Uri"/>, permitting only HTTPS URIs with valid non-local public hosts.
    /// </summary>
    /// <param name="candidate">The candidate tenant URI.</param>
    /// <param name="normalizedBaseUri">When valid, contains the normalized HTTPS base URI ending in <c>'/'</c>.</param>
    /// <param name="errorMessage">When invalid, contains a descriptive validation error message.</param>
    /// <returns><see langword="true"/> when valid; otherwise <see langword="false"/>.</returns>
    [SuppressMessage("Design", "CA1021:Avoid out parameters", Justification = "Validation helper returns normalized URI and diagnostic error message alongside boolean outcome.")]
    public static bool ValidateTenantHost(
        Uri? candidate,
        out Uri? normalizedBaseUri,
        out string? errorMessage)
    {
        normalizedBaseUri = null;
        errorMessage = null;

        if (candidate is null || !candidate.IsAbsoluteUri)
        {
            errorMessage = "DonorDrive tenant URL must be an absolute HTTPS URI.";
            return false;
        }

        if (!string.Equals(candidate.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            errorMessage = "DonorDrive tenant URL must use HTTPS.";
            return false;
        }

        if (!string.IsNullOrEmpty(candidate.UserInfo))
        {
            errorMessage = "DonorDrive tenant URL must not contain userinfo credentials.";
            return false;
        }

        string host = candidate.DnsSafeHost.Trim().TrimEnd('.');
        if (string.IsNullOrWhiteSpace(host))
        {
            errorMessage = "DonorDrive tenant URL must include a valid host name.";
            return false;
        }

        if (IsDisallowedHost(host))
        {
            errorMessage = "DonorDrive tenant host must be a public, non-local domain name.";
            return false;
        }

        UriBuilder builder = new(Uri.UriSchemeHttps, host, candidate.IsDefaultPort ? -1 : candidate.Port, "/");
        normalizedBaseUri = builder.Uri;
        return true;
    }

    /// <summary>
    /// Determines whether a host name is localhost, single-label, internal, or a non-global IP literal.
    /// </summary>
    /// <param name="host">The trimmed host string.</param>
    /// <returns><see langword="true"/> when the host is disallowed; otherwise <see langword="false"/>.</returns>
    private static bool IsDisallowedHost(string host) =>
        string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
        || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
        || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
        || host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase)
        || host.EndsWith(".home.arpa", StringComparison.OrdinalIgnoreCase)
        || (IPAddress.TryParse(host, out IPAddress? ip) ? !IsGlobalUnicastIp(ip) : !host.Contains('.', StringComparison.Ordinal));

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="address"/> is a routable non-loopback, non-private, non-link-local IP address.
    /// </summary>
    /// <param name="address">The parsed IP address literal.</param>
    /// <returns><see langword="true"/> when global; otherwise <see langword="false"/>.</returns>
    private static bool IsGlobalUnicastIp(IPAddress address)
    {
        if (IPAddress.IsLoopback(address)
            || address.Equals(IPAddress.Any)
            || address.Equals(IPAddress.None)
            || address.Equals(IPAddress.IPv6Any)
            || address.Equals(IPAddress.IPv6None))
        {
            return false;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            return IsGlobalUnicastIp(address.MapToIPv4());
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            byte[] bytes = address.GetAddressBytes();
            return !(bytes[0] == 0
                || bytes[0] == 10
                || (bytes[0] == 100 && bytes[1] is >= 64 and <= 127)
                || bytes[0] == 127
                || (bytes[0] == 169 && bytes[1] == 254)
                || (bytes[0] == 172 && bytes[1] is >= 16 and <= 31)
                || (bytes[0] == 192 && bytes[1] == 168)
                || bytes[0] >= 224);
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            byte[] bytes = address.GetAddressBytes();
            bool isUniqueLocal = (bytes[0] & 0xFE) == 0xFC;
            bool isLinkLocal = address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6Multicast;
            return !isUniqueLocal && !isLinkLocal;
        }

        return false;
    }
}

/// <summary>
/// Represents the outcome of a conditional DonorDrive Public API poll request.
/// </summary>
/// <typeparam name="T">The response payload type.</typeparam>
/// <param name="IsNotModified">Whether the remote endpoint returned <c>304 Not Modified</c>.</param>
/// <param name="ETag">The ETag returned by the server (or echoed from the conditional request on <c>304</c>).</param>
/// <param name="Data">The deserialized response payload, or <see langword="default"/> when <paramref name="IsNotModified"/> is <see langword="true"/>.</param>
public sealed record DonorDrivePollResult<T>(bool IsNotModified, string? ETag, T? Data);

/// <summary>
/// Represents a DonorDrive participant summary from <c>GET /api/participants/{id}</c>.
/// </summary>
public sealed record DonorDriveParticipant
{
    /// <summary>
    /// Gets the numeric participant identifier.
    /// </summary>
    public long? ParticipantId { get; init; }

    /// <summary>
    /// Gets the participant display name.
    /// </summary>
    public string? DisplayName { get; init; }

    /// <summary>
    /// Gets the participant's fundraising goal amount.
    /// </summary>
    public decimal? FundraisingGoal { get; init; }

    /// <summary>
    /// Gets the sum of confirmed donations credited to the participant.
    /// </summary>
    public decimal? SumDonations { get; init; }

    /// <summary>
    /// Gets the sum of pledges credited to the participant.
    /// </summary>
    public decimal? SumPledges { get; init; }

    /// <summary>
    /// Gets the total number of donations received.
    /// </summary>
    public int? NumDonations { get; init; }

    /// <summary>
    /// Gets the event identifier associated with the participant.
    /// </summary>
    public long? EventId { get; init; }

    /// <summary>
    /// Gets the event name associated with the participant.
    /// </summary>
    public string? EventName { get; init; }

    /// <summary>
    /// Gets the team identifier, when the participant belongs to a team.
    /// </summary>
    public long? TeamId { get; init; }

    /// <summary>
    /// Gets the team name, when the participant belongs to a team.
    /// </summary>
    public string? TeamName { get; init; }

    /// <summary>
    /// Gets the participant avatar image URI.
    /// </summary>
    public Uri? AvatarImageUrl { get; init; }

    /// <summary>
    /// Gets the UTC timestamp when the participant record was created.
    /// </summary>
    public DateTimeOffset? CreatedDateUtc { get; init; }
}

/// <summary>
/// Represents a DonorDrive donation record.
/// </summary>
public sealed record DonorDriveDonation
{
    /// <summary>
    /// Gets the unique donation identifier.
    /// </summary>
    public string? DonationId { get; init; }

    /// <summary>
    /// Gets the credited participant identifier, if present.
    /// </summary>
    public long? ParticipantId { get; init; }

    /// <summary>
    /// Gets the credited team identifier, if present.
    /// </summary>
    public long? TeamId { get; init; }

    /// <summary>
    /// Gets the credited event identifier, if present.
    /// </summary>
    public long? EventId { get; init; }

    /// <summary>
    /// Gets the donor display name.
    /// </summary>
    public string? DisplayName { get; init; }

    /// <summary>
    /// Gets the donation amount.
    /// </summary>
    public decimal? Amount { get; init; }

    /// <summary>
    /// Gets the optional message submitted with the donation.
    /// </summary>
    public string? Message { get; init; }

    /// <summary>
    /// Gets the donor identifier, if exposed.
    /// </summary>
    public string? DonorId { get; init; }

    /// <summary>
    /// Gets the selected incentive identifier, if any.
    /// </summary>
    public string? IncentiveId { get; init; }

    /// <summary>
    /// Gets a value indicating whether the donation represents a registration fee.
    /// </summary>
    public bool? IsRegFee { get; init; }

    /// <summary>
    /// Gets the UTC timestamp when the donation was created.
    /// </summary>
    public DateTimeOffset? CreatedDateUtc { get; init; }
}

/// <summary>
/// Represents a DonorDrive participant incentive.
/// </summary>
public sealed record DonorDriveIncentive
{
    /// <summary>
    /// Gets the unique incentive identifier.
    /// </summary>
    public string? IncentiveId { get; init; }

    /// <summary>
    /// Gets the incentive description.
    /// </summary>
    public string? Description { get; init; }

    /// <summary>
    /// Gets the minimum donation amount required to claim the incentive.
    /// </summary>
    public decimal? Amount { get; init; }

    /// <summary>
    /// Gets the total available quantity, if capped.
    /// </summary>
    public int? Quantity { get; init; }

    /// <summary>
    /// Gets the quantity already claimed.
    /// </summary>
    public int? QuantityClaimed { get; init; }

    /// <summary>
    /// Gets the UTC expiration timestamp, if configured.
    /// </summary>
    public DateTimeOffset? EndDateUtc { get; init; }
}

/// <summary>
/// Represents a DonorDrive participant milestone.
/// </summary>
public sealed record DonorDriveMilestone
{
    /// <summary>
    /// Gets the unique milestone identifier.
    /// </summary>
    public string? MilestoneId { get; init; }

    /// <summary>
    /// Gets the milestone description.
    /// </summary>
    public string? Description { get; init; }

    /// <summary>
    /// Gets the fundraising target amount for the milestone.
    /// </summary>
    public decimal? FundraisingGoal { get; init; }

    /// <summary>
    /// Gets a value indicating whether the milestone has been reached.
    /// </summary>
    public bool? IsComplete { get; init; }

    /// <summary>
    /// Gets the UTC end timestamp, if configured.
    /// </summary>
    public DateTimeOffset? EndDateUtc { get; init; }
}

/// <summary>
/// Represents a DonorDrive top donor summary.
/// </summary>
public sealed record DonorDriveDonor
{
    /// <summary>
    /// Gets the donor identifier.
    /// </summary>
    public string? DonorId { get; init; }

    /// <summary>
    /// Gets the donor display name.
    /// </summary>
    public string? DisplayName { get; init; }

    /// <summary>
    /// Gets the total amount donated by this donor.
    /// </summary>
    public decimal? SumDonations { get; init; }

    /// <summary>
    /// Gets the number of donations made by this donor.
    /// </summary>
    public int? NumDonations { get; init; }

    /// <summary>
    /// Gets the donor avatar image URI.
    /// </summary>
    public Uri? AvatarImageUrl { get; init; }

    /// <summary>
    /// Gets the UTC timestamp of the donor's most recent donation.
    /// </summary>
    public DateTimeOffset? LastDonationDateUtc { get; init; }
}

/// <summary>
/// Provides defensive JSON extraction helpers for DonorDrive Public API payloads.
/// </summary>
internal static class DonorDriveJsonParser
{
    /// <summary>
    /// Attempts to locate the first matching property name case-insensitively.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Ordered candidate property names.</param>
    /// <param name="value">When found, contains the property value.</param>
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
    /// Parses a <see cref="DonorDriveParticipant"/> from raw JSON.
    /// </summary>
    /// <param name="json">The raw JSON response body.</param>
    /// <returns>The parsed participant record.</returns>
    internal static DonorDriveParticipant ParseParticipant(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement element = document.RootElement;
        return new()
        {
            ParticipantId = ReadInt64(element, "participantID"),
            DisplayName = ReadString(element, "displayName"),
            FundraisingGoal = ReadDecimal(element, "fundraisingGoal"),
            SumDonations = ReadDecimal(element, "sumDonations"),
            SumPledges = ReadDecimal(element, "sumPledges"),
            NumDonations = ReadInt32(element, "numDonations"),
            EventId = ReadInt64(element, "eventID"),
            EventName = ReadString(element, "eventName"),
            TeamId = ReadInt64(element, "teamID"),
            TeamName = ReadString(element, "teamName"),
            AvatarImageUrl = ReadUri(element, "avatarImageURL"),
            CreatedDateUtc = ReadTimestampUtc(element, "createdDateUTC")
        };
    }

    /// <summary>
    /// Parses a list of <see cref="DonorDriveDonation"/> records from raw JSON.
    /// </summary>
    /// <param name="json">The raw JSON array body.</param>
    /// <returns>The parsed donation list.</returns>
    internal static IReadOnlyList<DonorDriveDonation> ParseDonations(string json) => ParseArray(json, static element => new DonorDriveDonation
    {
        DonationId = ReadString(element, "donationID"),
        ParticipantId = ReadInt64(element, "participantID"),
        TeamId = ReadInt64(element, "teamID"),
        EventId = ReadInt64(element, "eventID"),
        DisplayName = ReadString(element, "displayName"),
        Amount = ReadDecimal(element, "amount"),
        Message = ReadString(element, "message"),
        DonorId = ReadString(element, "donorID"),
        IncentiveId = ReadString(element, "incentiveID"),
        IsRegFee = ReadBoolean(element, "isRegFee"),
        CreatedDateUtc = ReadTimestampUtc(element, "createdDateUTC")
    });

    /// <summary>
    /// Parses a list of <see cref="DonorDriveIncentive"/> records from raw JSON.
    /// </summary>
    /// <param name="json">The raw JSON array body.</param>
    /// <returns>The parsed incentive list.</returns>
    internal static IReadOnlyList<DonorDriveIncentive> ParseIncentives(string json) => ParseArray(json, static element => new DonorDriveIncentive
    {
        IncentiveId = ReadString(element, "incentiveID"),
        Description = ReadString(element, "description"),
        Amount = ReadDecimal(element, "amount"),
        Quantity = ReadInt32(element, "quantity"),
        QuantityClaimed = ReadInt32(element, "quantityClaimed"),
        EndDateUtc = ReadTimestampUtc(element, "endDateUTC")
    });

    /// <summary>
    /// Parses a list of <see cref="DonorDriveMilestone"/> records from raw JSON.
    /// </summary>
    /// <param name="json">The raw JSON array body.</param>
    /// <returns>The parsed milestone list.</returns>
    internal static IReadOnlyList<DonorDriveMilestone> ParseMilestones(string json) => ParseArray(json, static element => new DonorDriveMilestone
    {
        MilestoneId = ReadString(element, "milestoneID"),
        Description = ReadString(element, "description"),
        FundraisingGoal = ReadDecimal(element, "fundraisingGoal"),
        IsComplete = ReadBoolean(element, "isComplete"),
        EndDateUtc = ReadTimestampUtc(element, "endDateUTC")
    });

    /// <summary>
    /// Parses a list of <see cref="DonorDriveDonor"/> records from raw JSON.
    /// </summary>
    /// <param name="json">The raw JSON array body.</param>
    /// <returns>The parsed donor list.</returns>
    internal static IReadOnlyList<DonorDriveDonor> ParseDonors(string json) => ParseArray(json, static element => new DonorDriveDonor
    {
        DonorId = ReadString(element, "donorID"),
        DisplayName = ReadString(element, "displayName"),
        SumDonations = ReadDecimal(element, "sumDonations"),
        NumDonations = ReadInt32(element, "numDonations"),
        AvatarImageUrl = ReadUri(element, "avatarImageURL"),
        LastDonationDateUtc = ReadTimestampUtc(element, "lastDonationDateUTC")
    });

    /// <summary>
    /// Parses a root JSON array using <paramref name="factory"/>.
    /// </summary>
    /// <typeparam name="T">The output record type.</typeparam>
    /// <param name="json">The raw JSON body.</param>
    /// <param name="factory">Delegate mapping each object element.</param>
    /// <returns>The parsed read-only list.</returns>
    private static List<T> ParseArray<T>(string json, Func<JsonElement, T> factory)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        List<T> results = [];
        foreach (JsonElement item in document.RootElement.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object)
            {
                results.Add(factory(item));
            }
        }

        return results;
    }

    /// <summary>
    /// Reads a string property value.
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
    /// Reads a 64-bit integer property value.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Candidate property names.</param>
    /// <returns>The parsed value or <see langword="null"/>.</returns>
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
    /// Reads a 32-bit integer property value.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Candidate property names.</param>
    /// <returns>The parsed value or <see langword="null"/>.</returns>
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
    /// Reads a decimal property value.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Candidate property names.</param>
    /// <returns>The parsed value or <see langword="null"/>.</returns>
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
    /// <returns>The parsed value or <see langword="null"/>.</returns>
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
    /// Reads an absolute HTTP/HTTPS <see cref="Uri"/> property value.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Candidate property names.</param>
    /// <returns>The parsed URI or <see langword="null"/>.</returns>
    private static Uri? ReadUri(JsonElement element, params string[] propertyNames)
    {
        string? raw = ReadString(element, propertyNames);
        return string.IsNullOrWhiteSpace(raw)
            ? null
            : Uri.TryCreate(raw.Trim(), UriKind.Absolute, out Uri? uri)
            && (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                || string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
            ? uri
            : null;
    }

    /// <summary>
    /// Reads a UTC <see cref="DateTimeOffset"/> timestamp property value.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Candidate property names.</param>
    /// <returns>The parsed UTC timestamp or <see langword="null"/>.</returns>
    private static DateTimeOffset? ReadTimestampUtc(JsonElement element, params string[] propertyNames)
    {
        string? raw = ReadString(element, propertyNames);
        return string.IsNullOrWhiteSpace(raw)
            ? null
            : DateTimeOffset.TryParse(
            raw.Trim(),
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out DateTimeOffset parsed)
            ? parsed
            : null;
    }
}
