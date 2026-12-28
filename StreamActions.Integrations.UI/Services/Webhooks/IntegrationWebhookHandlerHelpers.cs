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

namespace StreamActions.Integrations.UI.Services.Webhooks;

/// <summary>
/// Shared constants and helper methods for inbound integration webhook handlers.
/// </summary>
internal static class IntegrationWebhookHandlerHelpers
{
    /// <summary>
    /// Key-value table storing per-workspace integration webhook secrets and verification tokens.
    /// </summary>
    public const string SecretsTableName = "integrations_secrets";

    /// <summary>
    /// Key-value variable storing HMAC webhook signing secrets.
    /// </summary>
    public const string WebhookSecretVariable = "webhook_secret";

    /// <summary>
    /// Key-value variable storing static webhook verification tokens (such as Ko-fi).
    /// </summary>
    public const string VerificationTokenVariable = "verification_token";

    /// <summary>
    /// Key-value variable storing optional public key overrides (such as Throne Ed25519 keys).
    /// </summary>
    public const string PublicKeyVariable = "public_key";

    /// <summary>
    /// Key-value table storing secondary webhook deduplication records.
    /// </summary>
    public const string DedupTableName = "integrations_webhook_dedup";

    /// <summary>
    /// Looks up a header value case-insensitively regardless of the dictionary's comparer.
    /// </summary>
    /// <param name="headers">The HTTP request headers dictionary.</param>
    /// <param name="headerName">The header name to find.</param>
    /// <returns>The header value if non-empty; otherwise <see langword="null"/>.</returns>
    internal static string? GetHeaderValue(IReadOnlyDictionary<string, string?> headers, string headerName)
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

    /// <summary>
    /// Normalizes a supporter, donor, or buyer display name, falling back to <c>"Anonymous"</c>.
    /// </summary>
    /// <param name="rawName">The raw display name from the provider payload.</param>
    /// <param name="isAnonymous">Whether the supporter explicitly opted to remain anonymous.</param>
    /// <returns>The trimmed display name, or <c>"Anonymous"</c>.</returns>
    internal static string ResolveDisplayName(string? rawName, bool isAnonymous) =>
        isAnonymous || string.IsNullOrWhiteSpace(rawName)
            ? "Anonymous"
            : rawName.Trim();

    /// <summary>
    /// Builds a deterministic message identifier suitable for downstream idempotent replay deduplication.
    /// </summary>
    /// <param name="providerId">The canonical lowercase provider identifier.</param>
    /// <param name="eventType">The normalized or provider event label.</param>
    /// <param name="externalId">Optional provider event identifier.</param>
    /// <returns>The formatted message identifier string.</returns>
    internal static string BuildMessageId(string providerId, string eventType, string? externalId) =>
        !string.IsNullOrWhiteSpace(externalId)
            ? $"{providerId}:{eventType}:{externalId.Trim()}"
            : $"{providerId}:{eventType}:{Guid.NewGuid():N}";

    /// <summary>
    /// Creates a standardized mutable case-insensitive metadata dictionary for normalized tip, membership, commerce, and wishlist events.
    /// </summary>
    /// <param name="providerId">The canonical lowercase provider identifier.</param>
    /// <param name="externalEventId">Optional external event or transaction identifier.</param>
    /// <param name="donorName">Resolved supporter display name.</param>
    /// <param name="amount">Optional decimal monetary amount.</param>
    /// <param name="amountMinorUnits">Optional integer minor-unit monetary amount.</param>
    /// <param name="currencyCode">Normalized ISO-4217 currency code.</param>
    /// <param name="message">Optional supporter message.</param>
    /// <param name="itemName">Optional item or gift name.</param>
    /// <param name="tierName">Optional membership tier name.</param>
    /// <param name="isAnonymous">Whether the supporter is anonymous.</param>
    /// <param name="isTest">Whether the event represents a test-mode delivery.</param>
    /// <param name="occurredAtUtc">The UTC timestamp associated with the event.</param>
    /// <returns>The populated metadata dictionary.</returns>
    internal static Dictionary<string, string> CreateBaseMetadata(
        string providerId,
        string? externalEventId,
        string donorName,
        decimal? amount,
        long? amountMinorUnits,
        string currencyCode,
        string? message,
        string? itemName,
        string? tierName,
        bool isAnonymous,
        bool isTest,
        DateTimeOffset occurredAtUtc)
    {
        string normalizedCurrency = CurrencyAmountHelper.NormalizeCurrencyCode(currencyCode);
        Dictionary<string, string> metadata = new(StringComparer.OrdinalIgnoreCase)
        {
            [IntegrationMetadataKeys.ProviderId] = providerId,
            [IntegrationMetadataKeys.Area] = IntegrationArea.Tips.ToString(),
            [IntegrationMetadataKeys.CurrencyCode] = normalizedCurrency,
            [IntegrationMetadataKeys.DonorName] = donorName,
            [IntegrationMetadataKeys.IsAnonymous] = isAnonymous ? "true" : "false",
            ["isTest"] = isTest ? "true" : "false",
            [IntegrationMetadataKeys.TimestampUtc] = occurredAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)
        };

        if (!string.IsNullOrWhiteSpace(externalEventId))
        {
            metadata[IntegrationMetadataKeys.ExternalEventId] = externalEventId.Trim();
        }

        if (amount.HasValue)
        {
            metadata[IntegrationMetadataKeys.Amount] = amount.Value.ToString(CultureInfo.InvariantCulture);
        }

        if (amountMinorUnits.HasValue)
        {
            metadata[IntegrationMetadataKeys.AmountMinorUnits] = amountMinorUnits.Value.ToString(CultureInfo.InvariantCulture);
        }

        if (!string.IsNullOrWhiteSpace(message))
        {
            metadata[IntegrationMetadataKeys.Message] = message.Trim();
        }

        if (!string.IsNullOrWhiteSpace(itemName))
        {
            metadata[IntegrationMetadataKeys.ItemName] = itemName.Trim();
        }

        if (!string.IsNullOrWhiteSpace(tierName))
        {
            metadata[IntegrationMetadataKeys.TierName] = tierName.Trim();
        }

        return metadata;
    }
}
