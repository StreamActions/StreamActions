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

using System.Text;

namespace StreamActions.Abstractions.Security;

/// <summary>
/// Executes SSRF-hardened outbound HTTP requests with workspace secret injection, bounded response reads, and secret redaction.
/// </summary>
public interface ISafeExternalHttpClient
{
    /// <summary>
    /// Sends an outbound HTTP request after validating scheme, DNS/IP targets, secret host allowlists, redirects, size limits, and timeouts.
    /// </summary>
    /// <param name="request">The outbound HTTP request parameters.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The scrubbed <see cref="SafeExternalHttpResponse"/>.</returns>
    ValueTask<SafeExternalHttpResponse> SendAsync(
        SafeExternalHttpRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends an outbound HTTP request and streams bounded binary response bytes up to <paramref name="maxResponseBytes"/>.
    /// </summary>
    /// <param name="request">The outbound HTTP request parameters.</param>
    /// <param name="maxResponseBytes">The maximum number of payload bytes permitted.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The bounded <see cref="SafeExternalHttpBytesResponse"/>.</returns>
    async ValueTask<SafeExternalHttpBytesResponse> SendBytesAsync(
        SafeExternalHttpRequest request,
        long maxResponseBytes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxResponseBytes, 0L);

        SafeExternalHttpResponse response = await this.SendAsync(request, cancellationToken).ConfigureAwait(false);
        bool isNotModified = response.StatusCode == 304;
        byte[] content = isNotModified ? [] : Encoding.UTF8.GetBytes(response.Body);
        if (content.LongLength > maxResponseBytes)
        {
            throw new SafeExternalHttpException(
                SafeExternalHttpFailureReason.ResponseTooLarge,
                $"Response payload exceeded the maximum allowed limit of {maxResponseBytes} bytes.");
        }

        string? etag = response.Headers.TryGetValue("ETag", out IReadOnlyList<string>? etagValues) && etagValues.Count > 0
            ? etagValues[0]
            : null;
        string? contentType = response.Headers.TryGetValue("Content-Type", out IReadOnlyList<string>? contentTypeValues) && contentTypeValues.Count > 0
            ? contentTypeValues[0]
            : null;
        string? errorMessage = response.IsSuccessStatusCode || isNotModified
            ? null
            : $"HTTP {response.StatusCode}";

        return new SafeExternalHttpBytesResponse(
            response.StatusCode,
            content,
            isNotModified,
            etag,
            contentType,
            response.Headers,
            errorMessage);
    }
}

