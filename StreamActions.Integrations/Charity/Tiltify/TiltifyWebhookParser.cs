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

using StreamActions.Common.Attributes;
using StreamActions.Integrations.Common;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;

namespace StreamActions.Integrations.Charity.Tiltify;

/// <summary>
/// Verifies timestamped Base64 HMAC-SHA256 signatures and parses Tiltify API v5 webhook deliveries,
/// enforcing a ±5 minute replay window on ISO-8601 <c>X-Tiltify-Timestamp</c> and tolerating
/// Tiltify's upstream misspelled <c>X-Tiltify-Verision</c> header.
/// </summary>
[DocParser("Tiltify API v5 Webhook Verification", 294, "https://developers.tiltify.com/docs/webhooks/receiving-webhooks/verifying", "tiltify/TiltifyParser")]
[DocParser("Tiltify API v5 Webhook Events", 294, "https://developers.tiltify.com/docs/webhooks/subscriptions/types-of-events", "tiltify/TiltifyParser")]
public static class TiltifyWebhookParser
{
    /// <summary>
    /// HTTP header carrying the Base64 HMAC-SHA256 signature computed over <c>"{timestamp}.{rawBody}"</c>.
    /// </summary>
    public const string SignatureHeader = "X-Tiltify-Signature";

    /// <summary>
    /// HTTP header carrying the ISO-8601 webhook signing timestamp.
    /// </summary>
    public const string TimestampHeader = "X-Tiltify-Timestamp";

    /// <summary>
    /// Standard HTTP header carrying the Tiltify webhook payload version.
    /// </summary>
    public const string VersionHeader = "X-Tiltify-Version";

    /// <summary>
    /// Misspelled HTTP header sent by Tiltify's upstream webhook dispatcher.
    /// </summary>
    public const string MisspelledVersionHeader = "X-Tiltify-Verision";

    /// <summary>
    /// Supported direct donation updated event identifier.
    /// </summary>
    public const string DirectDonationUpdatedEvent = "public:direct:donation_updated";

    /// <summary>
    /// Supported direct fact updated event identifier.
    /// </summary>
    public const string DirectFactUpdatedEvent = "public:direct:fact_updated";

    /// <summary>
    /// Supported indirect donation updated event identifier.
    /// </summary>
    public const string IndirectDonationUpdatedEvent = "public:indirect:donation_updated";

    /// <summary>
    /// Supported indirect fact updated event identifier.
    /// </summary>
    public const string IndirectFactUpdatedEvent = "public:indirect:fact_updated";

    /// <summary>
    /// Gets the set of supported Tiltify API v5 webhook event types.
    /// </summary>
    public static IReadOnlySet<string> SupportedEventTypes { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        DirectDonationUpdatedEvent,
        DirectFactUpdatedEvent,
        IndirectDonationUpdatedEvent,
        IndirectFactUpdatedEvent
    };

    /// <summary>
    /// Resolves the Tiltify webhook version header, gracefully accepting both <see cref="VersionHeader"/>
    /// and the upstream misspelled <see cref="MisspelledVersionHeader"/> without failing if absent.
    /// </summary>
    /// <param name="headers">The HTTP request headers dictionary.</param>
    /// <param name="usedMisspelledHeader">Set to <see langword="true"/> when the value came from <see cref="MisspelledVersionHeader"/>.</param>
    /// <returns>The resolved version string, or <see langword="null"/> if neither header is present.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="headers"/> is <see langword="null"/>.</exception>
    [SuppressMessage("Design", "CA1021:Avoid out parameters", Justification = "Mirrors Try-style header resolution by returning the header value and reporting whether the upstream misspelled header was matched.")]
    public static string? ResolveVersionHeader(
        IReadOnlyDictionary<string, string?> headers,
        out bool usedMisspelledHeader)
    {
        ArgumentNullException.ThrowIfNull(headers);

        string? canonical = FindHeader(headers, VersionHeader);
        if (!string.IsNullOrWhiteSpace(canonical))
        {
            usedMisspelledHeader = false;
            return canonical;
        }

        string? misspelled = FindHeader(headers, MisspelledVersionHeader);
        usedMisspelledHeader = !string.IsNullOrWhiteSpace(misspelled);
        return misspelled;
    }

    /// <summary>
    /// Verifies the timestamped Base64 HMAC-SHA256 signature, validates the ISO-8601 replay window,
    /// and parses a Tiltify API v5 webhook JSON payload.
    /// </summary>
    /// <param name="rawBody">The raw UTF-8 webhook request body bytes.</param>
    /// <param name="secret">The configured Tiltify webhook signing secret.</param>
    /// <param name="signatureHeader">The value of <c>X-Tiltify-Signature</c>.</param>
    /// <param name="timestampHeader">The ISO-8601 value of <c>X-Tiltify-Timestamp</c>.</param>
    /// <param name="timeProvider">The clock used to enforce the replay window.</param>
    /// <param name="versionHeader">Optional version value from <c>X-Tiltify-Version</c> or <c>X-Tiltify-Verision</c>.</param>
    /// <param name="usedMisspelledVersionHeader">Whether <paramref name="versionHeader"/> came from <c>X-Tiltify-Verision</c>.</param>
    /// <param name="maxSkew">Optional replay window override; defaults to <see cref="WebhookSignatureVerifier.DefaultReplayWindow"/> (±5 minutes).</param>
    /// <returns>A <see cref="TiltifyWebhookParseResult"/> describing acceptance or rejection.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="timeProvider"/> is <see langword="null"/>.</exception>
    public static TiltifyWebhookParseResult ParseAndVerify(
        ReadOnlySpan<byte> rawBody,
        string? secret,
        string? signatureHeader,
        string? timestampHeader,
        TimeProvider timeProvider,
        string? versionHeader = null,
        bool usedMisspelledVersionHeader = false,
        TimeSpan? maxSkew = null)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (!WebhookSignatureVerifier.VerifyTimestampedHmacSha256Base64(rawBody, secret, timestampHeader, signatureHeader))
        {
            return new()
            {
                Status = TiltifyWebhookParseResult.TiltifyWebhookParseStatuses.InvalidSignature,
                ErrorMessage = "Tiltify HMAC-SHA256 Base64 signature did not match."
            };
        }

        if (!TryParseIso8601Timestamp(timestampHeader, out DateTimeOffset signedTimestamp)
            || !WebhookSignatureVerifier.ValidateReplayTimestamp(signedTimestamp, timeProvider, maxSkew))
        {
            return new()
            {
                Status = TiltifyWebhookParseResult.TiltifyWebhookParseStatuses.ExpiredTimestamp,
                ErrorMessage = "Tiltify webhook timestamp is invalid or outside the allowed ±5 minute replay window."
            };
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(rawBody.ToArray());
        }
        catch (JsonException)
        {
            return new()
            {
                Status = TiltifyWebhookParseResult.TiltifyWebhookParseStatuses.MalformedPayload,
                ErrorMessage = "Tiltify webhook body is not valid JSON."
            };
        }

        using (document)
        {
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return new()
                {
                    Status = TiltifyWebhookParseResult.TiltifyWebhookParseStatuses.MalformedPayload,
                    ErrorMessage = "Tiltify webhook payload must be a JSON object."
                };
            }

            if (!TiltifyJsonParser.TryGetProperty(root, ["meta"], out JsonElement meta) || meta.ValueKind != JsonValueKind.Object)
            {
                return new()
                {
                    Status = TiltifyWebhookParseResult.TiltifyWebhookParseStatuses.MalformedPayload,
                    ErrorMessage = "Tiltify webhook payload is missing the meta object."
                };
            }

            string? eventType = TiltifyJsonParser.ReadString(meta, "event_type");
            if (string.IsNullOrWhiteSpace(eventType) || !SupportedEventTypes.Contains(eventType.Trim()))
            {
                return new()
                {
                    Status = TiltifyWebhookParseResult.TiltifyWebhookParseStatuses.MalformedPayload,
                    ErrorMessage = $"Unsupported or missing Tiltify webhook event type '{eventType}'."
                };
            }

            if (!TiltifyJsonParser.TryGetProperty(root, ["data"], out JsonElement data) || data.ValueKind != JsonValueKind.Object)
            {
                return new()
                {
                    Status = TiltifyWebhookParseResult.TiltifyWebhookParseStatuses.MalformedPayload,
                    ErrorMessage = "Tiltify webhook payload is missing the data object."
                };
            }

            string normalizedTiltifyEvent = NormalizeEventType(eventType);
            bool isDonationEvent = normalizedTiltifyEvent.EndsWith("donation_updated", StringComparison.Ordinal);
            string normalizedEventType = MapNormalizedEventType(normalizedTiltifyEvent);

            TiltifyDonation? donation = isDonationEvent ? TiltifyJsonParser.ParseDonation(data) : null;
            TiltifyCampaignFacts? facts = isDonationEvent ? null : TiltifyJsonParser.ParseCampaignFacts(data);
            DateTimeOffset? generatedAtUtc = TiltifyJsonParser.ReadTimestampUtc(meta, "generated_at")
                ?? donation?.CompletedAtUtc
                ?? donation?.CreatedAtUtc
                ?? facts?.UpdatedAtUtc
                ?? signedTimestamp;

            return new()
            {
                Status = TiltifyWebhookParseResult.TiltifyWebhookParseStatuses.Success,
                Event = new()
                {
                    MetaId = TiltifyJsonParser.ReadString(meta, "id"),
                    EventType = normalizedTiltifyEvent,
                    NormalizedEventType = normalizedEventType,
                    Attempt = TiltifyJsonParser.ReadInt32(meta, "attempt"),
                    Version = string.IsNullOrWhiteSpace(versionHeader) ? null : versionHeader.Trim(),
                    UsedMisspelledVersionHeader = usedMisspelledVersionHeader,
                    EventCreatedAtUtc = generatedAtUtc,
                    DataId = TiltifyJsonParser.ReadString(data, "id"),
                    CampaignId = donation?.CampaignId ?? TiltifyJsonParser.ReadString(data, "campaign_id") ?? facts?.Id,
                    CauseId = donation?.CauseId ?? facts?.CauseId,
                    Donation = donation,
                    Facts = facts
                }
            };
        }
    }

    /// <summary>
    /// Maps a Tiltify API v5 webhook event type to its normalized StreamActions event type.
    /// </summary>
    /// <param name="eventType">The Tiltify <c>meta.event_type</c> value.</param>
    /// <returns><c>"core.stream.charity_donation"</c> or <c>"core.stream.charity_milestone"</c>.</returns>
    public static string MapNormalizedEventType(string eventType) =>
        !string.IsNullOrWhiteSpace(eventType)
        && eventType.Trim().EndsWith("donation_updated", StringComparison.OrdinalIgnoreCase)
            ? "core.stream.charity_donation"
            : "core.stream.charity_milestone";

    /// <summary>
    /// Parses an ISO-8601 timestamp string strictly (rejecting bare integer strings).
    /// </summary>
    /// <param name="rawTimestamp">The raw <c>X-Tiltify-Timestamp</c> header value.</param>
    /// <param name="timestamp">When this method returns <see langword="true"/>, contains the parsed UTC timestamp.</param>
    /// <returns><see langword="true"/> when parsing succeeded; otherwise <see langword="false"/>.</returns>
    private static bool TryParseIso8601Timestamp(string? rawTimestamp, out DateTimeOffset timestamp)
    {
        if (string.IsNullOrWhiteSpace(rawTimestamp)
            || long.TryParse(rawTimestamp.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _))
        {
            timestamp = default;
            return false;
        }

        return DateTimeOffset.TryParse(
            rawTimestamp.Trim(),
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out timestamp);
    }

    /// <summary>
    /// Normalizes a Tiltify wire event type to lowercase invariant form.
    /// </summary>
    /// <param name="eventType">The raw event type string.</param>
    /// <returns>The normalized lowercase wire event type.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Tiltify v5 webhook event types are canonicalized as lowercase wire identifiers.")]
    private static string NormalizeEventType(string eventType) => eventType.Trim().ToLowerInvariant();

    /// <summary>
    /// Looks up a header value case-insensitively regardless of dictionary comparer.
    /// </summary>
    /// <param name="headers">The request header dictionary.</param>
    /// <param name="headerName">The target header name.</param>
    /// <returns>The non-whitespace header value, or <see langword="null"/> when absent.</returns>
    private static string? FindHeader(IReadOnlyDictionary<string, string?> headers, string headerName)
    {
        if (headers.TryGetValue(headerName, out string? exact) && !string.IsNullOrWhiteSpace(exact))
        {
            return exact;
        }

        foreach (KeyValuePair<string, string?> pair in headers)
        {
            if (string.Equals(pair.Key, headerName, StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(pair.Value))
            {
                return pair.Value;
            }
        }

        return null;
    }
}
