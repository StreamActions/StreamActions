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
using System.Text.Json;

namespace StreamActions.Integrations.Tips.Throne;

/// <summary>
/// Verifies timestamped Ed25519 signatures and parses Throne wishlist webhook deliveries.
/// </summary>
[DocParser("Throne Webhooks", 293, "https://help.throne.com/en/articles/15935990-how-do-i-set-up-webhook-integration", "throne/ThroneParser")]
public static class ThroneWebhookParser
{
    /// <summary>
    /// Official Throne Ed25519 public key encoded as Base64 ASN.1 SubjectPublicKeyInfo (SPKI).
    /// </summary>
    public const string OfficialPublicKeySpkiBase64 = "MCowBQYDK2VwAyEAPXbUfxh7XL4SYUVcfhmYMIbxvtR9E9LDd8gPJ1PwSD8=";

    /// <summary>
    /// Official Throne 32-byte raw Ed25519 public key encoded as lowercase hexadecimal.
    /// </summary>
    public const string OfficialPublicKeyHex = "3d76d47f187b5cbe1261455c7e19983086f1bed47d13d2c377c80f2753f0483f";

    /// <summary>
    /// HTTP header carrying the 128-character hexadecimal Ed25519 signature.
    /// </summary>
    public const string SignatureHeader = "X-Signature-Ed25519";

    /// <summary>
    /// HTTP header carrying the timestamp signed together with the raw body (<c>"{timestamp}.{rawBody}"</c>).
    /// </summary>
    public const string TimestampHeader = "X-Signature-Timestamp";

    /// <summary>
    /// Placeholder item label applied whenever <c>is_surprise_gift</c> is <see langword="true"/>.
    /// </summary>
    public const string SurpriseGiftMask = "a surprise gift";

    /// <summary>
    /// PEM header marker for SubjectPublicKeyInfo blocks.
    /// </summary>
    private const string _pemHeader = "-----BEGIN PUBLIC KEY-----";

    /// <summary>
    /// PEM footer marker for SubjectPublicKeyInfo blocks.
    /// </summary>
    private const string _pemFooter = "-----END PUBLIC KEY-----";

    /// <summary>
    /// DER ASN.1 Ed25519 SubjectPublicKeyInfo prefix (<c>302a300506032b6570032100</c>).
    /// </summary>
    private static readonly byte[] _ed25519SpkiPrefix =
    [
        0x30, 0x2A, 0x30, 0x05, 0x06, 0x03, 0x2B, 0x65, 0x70, 0x03, 0x21, 0x00
    ];

    /// <summary>
    /// Gets the set of supported Throne webhook event types.
    /// </summary>
    public static IReadOnlySet<string> SupportedEvents { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "gift_purchased",
        "contribution_purchased",
        "gift_crowdfunded"
    };

    /// <summary>
    /// Parses a raw 64-character hex Ed25519 public key, SPKI Base64 string, or SPKI PEM block into a 64-character lowercase hex key.
    /// </summary>
    /// <param name="publicKeyInput">The raw hex, SPKI Base64, or SPKI PEM public key text.</param>
    /// <param name="rawPublicKeyHex">When this method returns <see langword="true"/>, contains the lowercase 64-character raw key hex.</param>
    /// <returns><see langword="true"/> when parsing succeeded; otherwise <see langword="false"/>.</returns>
    public static bool TryParsePublicKeyHex(string? publicKeyInput, [NotNullWhen(true)] out string? rawPublicKeyHex)
    {
        rawPublicKeyHex = null;
        if (string.IsNullOrWhiteSpace(publicKeyInput))
        {
            return false;
        }

        string trimmed = publicKeyInput.Trim();
        if (trimmed.Length == Ed25519SignatureVerifier.PublicKeyLength * 2 && IsAsciiHex(trimmed.AsSpan()))
        {
            rawPublicKeyHex = Convert.ToHexStringLower(Convert.FromHexString(trimmed));
            return true;
        }

        string base64Candidate = trimmed;
        if (trimmed.StartsWith(_pemHeader, StringComparison.Ordinal))
        {
            int footerIndex = trimmed.IndexOf(_pemFooter, _pemHeader.Length, StringComparison.Ordinal);
            if (footerIndex < 0)
            {
                return false;
            }

            string inner = trimmed[_pemHeader.Length..footerIndex];
            base64Candidate = string.Concat(inner.Where(static c => !char.IsWhiteSpace(c)));
        }

        byte[] spkiBytes;
        try
        {
            spkiBytes = Convert.FromBase64String(base64Candidate);
        }
        catch (FormatException)
        {
            return false;
        }

        if (spkiBytes.Length != _ed25519SpkiPrefix.Length + Ed25519SignatureVerifier.PublicKeyLength)
        {
            return false;
        }

        if (!spkiBytes.AsSpan(0, _ed25519SpkiPrefix.Length).SequenceEqual(_ed25519SpkiPrefix))
        {
            return false;
        }

        rawPublicKeyHex = Convert.ToHexStringLower(spkiBytes.AsSpan(_ed25519SpkiPrefix.Length));
        return true;
    }

    /// <summary>
    /// Enforces the replay timestamp window, verifies the timestamped Ed25519 signature, and parses a Throne webhook payload.
    /// </summary>
    /// <param name="rawBody">The raw UTF-8 webhook request body bytes.</param>
    /// <param name="signatureHex">The <c>X-Signature-Ed25519</c> header value (128-character hex).</param>
    /// <param name="timestampHeader">The <c>X-Signature-Timestamp</c> header value.</param>
    /// <param name="timeProvider">The clock used to enforce the replay tolerance window.</param>
    /// <param name="publicKeyOverride">Optional raw hex, SPKI Base64, or SPKI PEM public key override.</param>
    /// <param name="maxSkew">Optional replay skew window; defaults to <see cref="WebhookSignatureVerifier.DefaultReplayWindow"/> (±5 minutes).</param>
    /// <returns>A <see cref="ThroneWebhookParseResult"/> describing acceptance or rejection.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="timeProvider"/> is <see langword="null"/>.</exception>
    public static ThroneWebhookParseResult ParseAndVerify(
        ReadOnlySpan<byte> rawBody,
        string? signatureHex,
        string? timestampHeader,
        TimeProvider timeProvider,
        string? publicKeyOverride = null,
        TimeSpan? maxSkew = null)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        string publicKeyHex;
        if (!string.IsNullOrWhiteSpace(publicKeyOverride))
        {
            if (!TryParsePublicKeyHex(publicKeyOverride, out string? parsedOverride))
            {
                return new()
                {
                    Status = ThroneWebhookParseResult.ThroneWebhookParseStatuses.InvalidSignature,
                    ErrorMessage = "Configured Throne Ed25519 public key override is invalid."
                };
            }

            publicKeyHex = parsedOverride;
        }
        else
        {
            publicKeyHex = OfficialPublicKeyHex;
        }

        if (!WebhookSignatureVerifier.TryParseTimestamp(timestampHeader, out DateTimeOffset parsedTimestamp))
        {
            return new()
            {
                Status = ThroneWebhookParseResult.ThroneWebhookParseStatuses.InvalidSignature,
                ErrorMessage = "Missing or unparseable X-Signature-Timestamp header."
            };
        }

        if (!WebhookSignatureVerifier.ValidateReplayTimestamp(parsedTimestamp, timeProvider, maxSkew))
        {
            return new()
            {
                Status = ThroneWebhookParseResult.ThroneWebhookParseStatuses.ExpiredTimestamp,
                ErrorMessage = "Throne webhook timestamp fell outside the allowed replay window."
            };
        }

        if (!Ed25519SignatureVerifier.VerifyTimestampedHex(publicKeyHex, timestampHeader, rawBody, signatureHex))
        {
            return new()
            {
                Status = ThroneWebhookParseResult.ThroneWebhookParseStatuses.InvalidSignature,
                ErrorMessage = "Throne Ed25519 webhook signature verification failed."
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
                Status = ThroneWebhookParseResult.ThroneWebhookParseStatuses.MalformedPayload,
                ErrorMessage = "Throne webhook body is not valid JSON."
            };
        }

        using (document)
        {
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return new()
                {
                    Status = ThroneWebhookParseResult.ThroneWebhookParseStatuses.MalformedPayload,
                    ErrorMessage = "Throne webhook payload must be a JSON object."
                };
            }

            string? eventType = ThroneJsonParser.ReadString(root, "event", "type", "event_type");
            if (string.IsNullOrWhiteSpace(eventType) || !SupportedEvents.Contains(eventType.Trim()))
            {
                return new()
                {
                    Status = ThroneWebhookParseResult.ThroneWebhookParseStatuses.MalformedPayload,
                    ErrorMessage = $"Unsupported or missing Throne webhook event type '{eventType}'."
                };
            }

            string trimmedType = eventType.Trim();
            JsonElement data = ThroneJsonParser.TryGetProperty(root, ["data", "payload"], out JsonElement dataElement) && dataElement.ValueKind == JsonValueKind.Object
                ? dataElement
                : root;

            bool isSurpriseGift = (ThroneJsonParser.ReadBoolean(data, "is_surprise_gift", "isSurpriseGift")
                ?? ThroneJsonParser.ReadBoolean(root, "is_surprise_gift", "isSurpriseGift")) == true;
            bool? isAnonymous = ThroneJsonParser.ReadBoolean(data, "is_anonymous", "isAnonymous")
                ?? ThroneJsonParser.ReadBoolean(root, "is_anonymous", "isAnonymous");

            string currency = CurrencyAmountHelper.NormalizeCurrencyCode(
                ThroneJsonParser.ReadString(data, "currency", "currency_code")
                ?? ThroneJsonParser.ReadString(root, "currency", "currency_code"));
            long? minorUnits = ThroneJsonParser.ReadInt64(data, "price", "amount", "amount_cents")
                ?? ThroneJsonParser.ReadInt64(root, "price", "amount", "amount_cents");

            string? itemName = isSurpriseGift
                ? SurpriseGiftMask
                : ThroneJsonParser.ReadString(data, "item_name", "itemName", "title")
                    ?? ThroneJsonParser.ReadString(root, "item_name", "itemName");
            Uri? itemThumbnailUrl = isSurpriseGift
                ? null
                : ThroneJsonParser.ReadUri(data, "item_thumbnail_url", "itemThumbnailUrl", "thumbnail_url")
                    ?? ThroneJsonParser.ReadUri(root, "item_thumbnail_url", "itemThumbnailUrl");

            return new()
            {
                Status = ThroneWebhookParseResult.ThroneWebhookParseStatuses.Success,
                Event = new()
                {
                    EventId = ThroneJsonParser.ReadString(root, "event_id", "id")
                        ?? ThroneJsonParser.ReadString(data, "event_id", "id"),
                    EventType = trimmedType,
                    NormalizedEventType = MapNormalizedEventType(trimmedType),
                    BuyerName = ThroneJsonParser.ReadString(data, "buyer_name", "customer_name", "gifter_name", "sender_name", "from", "username")
                        ?? ThroneJsonParser.ReadString(root, "buyer_name", "from"),
                    Message = ThroneJsonParser.ReadString(data, "message", "gift_message", "note")
                        ?? ThroneJsonParser.ReadString(root, "message", "gift_message"),
                    ItemName = itemName,
                    ItemThumbnailUrl = itemThumbnailUrl,
                    IsSurpriseGift = isSurpriseGift,
                    IsAnonymous = isAnonymous,
                    AmountMinorUnits = minorUnits,
                    Amount = minorUnits.HasValue ? CurrencyAmountHelper.FromMinorUnits(minorUnits.Value, currency) : null,
                    Currency = currency,
                    CreatedAtUtc = ThroneJsonParser.ReadTimestampUtc(root, "created_at", "timestamp")
                        ?? ThroneJsonParser.ReadTimestampUtc(data, "created_at", "timestamp")
                        ?? parsedTimestamp
                }
            };
        }
    }

    /// <summary>
    /// Maps a Throne event name to its normalized platform event type.
    /// </summary>
    /// <param name="eventType">The raw Throne event name.</param>
    /// <returns><c>"core.stream.wishlist_contribution"</c> for contributions, or <c>"core.stream.wishlist_gift"</c> for gifts.</returns>
    public static string MapNormalizedEventType(string eventType) =>
        string.Equals(eventType?.Trim(), "contribution_purchased", StringComparison.OrdinalIgnoreCase)
            ? "core.stream.wishlist_contribution"
            : "core.stream.wishlist_gift";

    /// <summary>
    /// Checks whether every character in <paramref name="span"/> is an ASCII hexadecimal digit.
    /// </summary>
    /// <param name="span">The character span to inspect.</param>
    /// <returns><see langword="true"/> when all characters are hexadecimal digits; otherwise <see langword="false"/>.</returns>
    private static bool IsAsciiHex(ReadOnlySpan<char> span)
    {
        foreach (char character in span)
        {
            if (!char.IsAsciiHexDigit(character))
            {
                return false;
            }
        }

        return true;
    }
}
