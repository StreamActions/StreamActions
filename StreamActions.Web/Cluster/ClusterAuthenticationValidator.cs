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

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using StreamActions.Core.Configuration;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace StreamActions.Web.Cluster;

/// <summary>
/// Validates incoming HTTP and WebSocket upgrade requests to the cluster SignalR backplane hub
/// using either a minimum 256-bit shared secret or a trusted client X.509 certificate SHA-256 thumbprint.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="ClusterAuthenticationValidator"/> class.
/// </remarks>
/// <param name="bootstrapOptions">Optional host bootstrap options.</param>
/// <param name="configuration">Optional configuration root.</param>
public sealed class ClusterAuthenticationValidator(
    IOptions<BootstrapOptions>? bootstrapOptions = null,
    IConfiguration? configuration = null)
{
    /// <summary>
    /// Custom HTTP request header carrying the cluster shared secret.
    /// </summary>
    public const string ClusterSecretHeaderName = "X-StreamActions-Cluster-Secret";

    /// <summary>
    /// Minimum required length in UTF-8 bytes (256 bits) for <see cref="NodeBootstrapOptions.ClusterSharedSecret"/>.
    /// </summary>
    public const int MinimumSecretBytes = 32;

    /// <summary>
    /// Prefix used for bearer authorization headers carrying the cluster shared secret.
    /// </summary>
    private const string _bearerPrefix = "Bearer ";

    /// <summary>
    /// Optional host bootstrap options wrapper.
    /// </summary>
    private readonly IOptions<BootstrapOptions>? _bootstrapOptions = bootstrapOptions;

    /// <summary>
    /// Optional configuration root used as fallback when <see cref="BootstrapOptions"/> is unbound in minimal hosts.
    /// </summary>
    private readonly IConfiguration? _configuration = configuration;

    /// <summary>
    /// Determines whether <paramref name="secret"/> meets the minimum 256-bit (32 UTF-8 bytes) entropy requirement.
    /// </summary>
    /// <param name="secret">The raw shared secret string.</param>
    /// <returns><see langword="true"/> if non-empty and at least 32 UTF-8 bytes after trimming; otherwise, <see langword="false"/>.</returns>
    public static bool HasValidSecretEntropy(string? secret)
    {
        if (string.IsNullOrWhiteSpace(secret))
        {
            return false;
        }

        string trimmed = secret.Trim();
        return Encoding.UTF8.GetByteCount(trimmed) >= MinimumSecretBytes;
    }

    /// <summary>
    /// Validates an incoming HTTP or WebSocket upgrade request against configured cluster shared secret or trusted client certificates.
    /// Fails closed whenever credentials are missing, invalid, or configured with insufficient entropy.
    /// </summary>
    /// <param name="httpContext">The incoming HTTP context.</param>
    /// <returns>A <see cref="ClusterAuthenticationResult"/> indicating whether the request is authorized.</returns>
    public ClusterAuthenticationResult Validate(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        string? configuredThumbprints = this.ResolveConfiguredThumbprints();
        List<string> trustedThumbprints = ParseTrustedThumbprints(configuredThumbprints);

        X509Certificate2? clientCertificate = httpContext.Connection.ClientCertificate;
        if (clientCertificate is not null && trustedThumbprints.Count > 0)
        {
            string actualThumbprint = NormalizeThumbprint(clientCertificate.GetCertHashString(HashAlgorithmName.SHA256));
            if (IsThumbprintMatchConstantTime(actualThumbprint, trustedThumbprints))
            {
                return ClusterAuthenticationResult.Success();
            }
        }

        string? configuredSecret = this.ResolveConfiguredSecret();
        if (!string.IsNullOrWhiteSpace(configuredSecret) && !HasValidSecretEntropy(configuredSecret))
        {
            return ClusterAuthenticationResult.Failure(
                StatusCodes.Status403Forbidden,
                "Configured cluster shared secret does not meet the minimum 256-bit entropy requirement.");
        }

        string? presentedSecret = ExtractPresentedSecret(httpContext.Request.Headers);
        return string.IsNullOrWhiteSpace(presentedSecret)
            ? ClusterAuthenticationResult.Failure(
                StatusCodes.Status401Unauthorized,
                "Missing cluster authentication secret or trusted client certificate.")
            : !HasValidSecretEntropy(configuredSecret)
            ? ClusterAuthenticationResult.Failure(
                StatusCodes.Status401Unauthorized,
                "Cluster authentication is not configured with a valid shared secret or trusted certificate.")
            : AreSecretsEqualConstantTime(configuredSecret!.Trim(), presentedSecret)
            ? ClusterAuthenticationResult.Success()
            : ClusterAuthenticationResult.Failure(
                StatusCodes.Status401Unauthorized,
                "Invalid cluster shared secret.");
    }

    /// <summary>
    /// Resolves the configured cluster shared secret from <see cref="BootstrapOptions"/> or configuration keys.
    /// </summary>
    /// <returns>The configured shared secret, or <see langword="null"/>.</returns>
    private string? ResolveConfiguredSecret()
    {
        string? fromOptions = this._bootstrapOptions?.Value.Node.ClusterSharedSecret;
        return !string.IsNullOrWhiteSpace(fromOptions)
            ? fromOptions
            : this._configuration?["Bootstrap:Node:ClusterSharedSecret"]
            ?? this._configuration?["Node:ClusterSharedSecret"];
    }

    /// <summary>
    /// Resolves configured comma- or semicolon-delimited SHA-256 client certificate thumbprints.
    /// </summary>
    /// <returns>The raw thumbprint list string, or <see langword="null"/>.</returns>
    private string? ResolveConfiguredThumbprints()
    {
        string? fromOptions = this._bootstrapOptions?.Value.Node.TrustedClusterCertThumbprints;
        return !string.IsNullOrWhiteSpace(fromOptions)
            ? fromOptions
            : this._configuration?["Bootstrap:Node:TrustedClusterCertThumbprints"]
            ?? this._configuration?["Node:TrustedClusterCertThumbprints"];
    }

    /// <summary>
    /// Extracts a presented cluster shared secret from <see cref="ClusterSecretHeaderName"/> or <c>Authorization: Bearer</c>.
    /// </summary>
    /// <param name="headers">The HTTP request headers.</param>
    /// <returns>The trimmed secret value, or <see langword="null"/> when absent.</returns>
    private static string? ExtractPresentedSecret(IHeaderDictionary headers)
    {
        if (headers.TryGetValue(ClusterSecretHeaderName, out StringValues headerValues))
        {
            foreach (string? value in headerValues)
            {
                if (!string.IsNullOrWhiteSpace(value))
                {
                    return value.Trim();
                }
            }
        }

        if (headers.TryGetValue("Authorization", out StringValues authValues))
        {
            foreach (string? value in authValues)
            {
                if (!string.IsNullOrWhiteSpace(value)
                    && value.Trim().StartsWith(_bearerPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    string token = value.Trim()[_bearerPrefix.Length..].Trim();
                    if (!string.IsNullOrWhiteSpace(token))
                    {
                        return token;
                    }
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Parses and normalizes comma- or semicolon-separated SHA-256 certificate thumbprints.
    /// </summary>
    /// <param name="rawThumbprints">The raw configuration string.</param>
    /// <returns>A list of normalized uppercase hex thumbprints.</returns>
    private static List<string> ParseTrustedThumbprints(string? rawThumbprints)
    {
        if (string.IsNullOrWhiteSpace(rawThumbprints))
        {
            return [];
        }

        string[] parts = rawThumbprints.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        List<string> results = new(parts.Length);
        foreach (string part in parts)
        {
            string normalized = NormalizeThumbprint(part);
            if (!string.IsNullOrEmpty(normalized))
            {
                results.Add(normalized);
            }
        }

        return results;
    }

    /// <summary>
    /// Normalizes a SHA-256 certificate thumbprint by stripping colons and whitespace and converting to uppercase invariant hex.
    /// </summary>
    /// <param name="thumbprint">The raw thumbprint string.</param>
    /// <returns>The normalized thumbprint string.</returns>
    private static string NormalizeThumbprint(string thumbprint) =>
        thumbprint.Replace(":", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .Trim()
            .ToUpperInvariant();

    /// <summary>
    /// Compares <paramref name="actualThumbprint"/> against all <paramref name="trustedThumbprints"/> in constant time using SHA-256 hashes.
    /// </summary>
    /// <param name="actualThumbprint">The presented certificate's normalized SHA-256 thumbprint.</param>
    /// <param name="trustedThumbprints">The configured normalized SHA-256 thumbprints.</param>
    /// <returns><see langword="true"/> if any entry matches; otherwise, <see langword="false"/>.</returns>
    private static bool IsThumbprintMatchConstantTime(string actualThumbprint, List<string> trustedThumbprints)
    {
        Span<byte> actualDigest = stackalloc byte[32];
        Span<byte> expectedDigest = stackalloc byte[32];
        _ = SHA256.HashData(Encoding.UTF8.GetBytes(actualThumbprint), actualDigest);

        bool matched = false;
        foreach (string trusted in trustedThumbprints)
        {
            _ = SHA256.HashData(Encoding.UTF8.GetBytes(trusted), expectedDigest);
            matched |= CryptographicOperations.FixedTimeEquals(expectedDigest, actualDigest);
        }

        return matched;
    }

    /// <summary>
    /// Compares two secrets in constant time using SHA-256 digests to avoid leaking secret length.
    /// </summary>
    /// <param name="expectedSecret">The configured shared secret.</param>
    /// <param name="presentedSecret">The caller-supplied shared secret.</param>
    /// <returns><see langword="true"/> if equal; otherwise, <see langword="false"/>.</returns>
    private static bool AreSecretsEqualConstantTime(string expectedSecret, string presentedSecret)
    {
        Span<byte> expectedHash = stackalloc byte[32];
        Span<byte> presentedHash = stackalloc byte[32];
        _ = SHA256.HashData(Encoding.UTF8.GetBytes(expectedSecret), expectedHash);
        _ = SHA256.HashData(Encoding.UTF8.GetBytes(presentedSecret), presentedHash);
        return CryptographicOperations.FixedTimeEquals(expectedHash, presentedHash);
    }
}
