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
using System.Text.Json;

namespace StreamActions.Integrations.Tips.Kofi;

/// <summary>
/// Parses and verifies inbound Ko-fi <c>application/x-www-form-urlencoded</c> webhook payloads.
/// </summary>
[DocParser("Ko-fi Webhooks", 289, "https://help.ko-fi.com/hc/en-us/articles/360004162298-Does-Ko-fi-have-an-API-or-webhook", "kofi/KofiParser")]
public static class KofiWebhookParser
{
    /// <summary>
    /// Form field name carrying the URL-encoded JSON webhook payload.
    /// </summary>
    public const string DataFormFieldName = "data";

    /// <summary>
    /// Extracts the URL-decoded <c>data</c> JSON string from an <c>application/x-www-form-urlencoded</c> body.
    /// </summary>
    /// <param name="formBody">The raw form-encoded request body text.</param>
    /// <param name="dataJson">When this method returns <see langword="true"/>, contains the decoded JSON payload string.</param>
    /// <returns><see langword="true"/> if a non-empty <c>data</c> field was found and decoded; otherwise <see langword="false"/>.</returns>
    public static bool TryExtractDataJson(string? formBody, out string? dataJson)
    {
        dataJson = null;
        if (string.IsNullOrWhiteSpace(formBody))
        {
            return false;
        }

        string? caseInsensitiveMatch = null;
        string[] pairs = formBody.Split('&', StringSplitOptions.RemoveEmptyEntries);
        foreach (string pair in pairs)
        {
            int separatorIndex = pair.IndexOf('=', StringComparison.Ordinal);
            if (separatorIndex <= 0)
            {
                continue;
            }

            string rawKey = pair[..separatorIndex];
            string rawValue = pair[(separatorIndex + 1)..];
            if (!TryDecodeFormComponent(rawKey, out string? key) || !TryDecodeFormComponent(rawValue, out string? value))
            {
                continue;
            }

            if (string.Equals(key, DataFormFieldName, StringComparison.Ordinal))
            {
                if (string.IsNullOrWhiteSpace(value))
                {
                    return false;
                }

                dataJson = value;
                return true;
            }

            if (caseInsensitiveMatch is null
                && string.Equals(key, DataFormFieldName, StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(value))
            {
                caseInsensitiveMatch = value;
            }
        }

        if (!string.IsNullOrWhiteSpace(caseInsensitiveMatch))
        {
            dataJson = caseInsensitiveMatch;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Parses a form-encoded Ko-fi webhook body, validates the JSON payload, and verifies <c>verification_token</c> in constant time.
    /// </summary>
    /// <param name="formBody">The raw <c>application/x-www-form-urlencoded</c> request body.</param>
    /// <param name="expectedVerificationToken">The configured workspace verification token.</param>
    /// <returns>A <see cref="KofiWebhookParseResult"/> describing acceptance or rejection.</returns>
    public static KofiWebhookParseResult ParseAndVerify(string? formBody, string? expectedVerificationToken)
    {
        if (!TryExtractDataJson(formBody, out string? dataJson) || string.IsNullOrWhiteSpace(dataJson))
        {
            return new()
            {
                Status = KofiWebhookParseResult.KofiWebhookParseStatuses.MalformedPayload,
                ErrorMessage = "Missing or invalid 'data' form parameter."
            };
        }

        KofiWebhookPayload? payload;
        try
        {
            using JsonDocument document = JsonDocument.Parse(dataJson);
            payload = KofiWebhookPayload.FromJsonElement(document.RootElement);
        }
        catch (JsonException)
        {
            return new()
            {
                Status = KofiWebhookParseResult.KofiWebhookParseStatuses.MalformedPayload,
                ErrorMessage = "The decoded Ko-fi 'data' field is not valid JSON."
            };
        }

        return payload is null
            ? new()
            {
                Status = KofiWebhookParseResult.KofiWebhookParseStatuses.MalformedPayload,
                ErrorMessage = "The decoded Ko-fi 'data' payload must be a JSON object."
            }
            : !WebhookSignatureVerifier.VerifyStaticToken(expectedVerificationToken, payload.VerificationToken)
            ? new()
            {
                Status = KofiWebhookParseResult.KofiWebhookParseStatuses.InvalidToken,
                ErrorMessage = "Ko-fi verification token did not match."
            }
            : new()
            {
                Status = KofiWebhookParseResult.KofiWebhookParseStatuses.Success,
                Payload = payload,
                CompositeDedupKey = BuildCompositeDedupKey(payload)
            };
    }

    /// <summary>
    /// Builds a composite deduplication key from <see cref="KofiWebhookPayload.MessageId"/> and
    /// <see cref="KofiWebhookPayload.KofiTransactionId"/>.
    /// </summary>
    /// <param name="payload">The parsed Ko-fi webhook payload.</param>
    /// <returns>The composite deduplication key, or <see langword="null"/> when neither identifier is present.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="payload"/> is <see langword="null"/>.</exception>
    public static string? BuildCompositeDedupKey(KofiWebhookPayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        return payload.BuildCompositeDedupKey();
    }

    /// <summary>
    /// Decodes a single <c>application/x-www-form-urlencoded</c> key or value component safely.
    /// </summary>
    /// <param name="rawComponent">The raw percent-encoded component where <c>'+'</c> represents space.</param>
    /// <param name="decoded">When this method returns <see langword="true"/>, contains the decoded text.</param>
    /// <returns><see langword="true"/> if decoding succeeded; otherwise <see langword="false"/>.</returns>
    private static bool TryDecodeFormComponent(string rawComponent, out string? decoded)
    {
        try
        {
            string normalized = rawComponent.Replace('+', ' ');
            decoded = Uri.UnescapeDataString(normalized);
            return true;
        }
        catch (UriFormatException)
        {
            decoded = null;
            return false;
        }
    }
}
