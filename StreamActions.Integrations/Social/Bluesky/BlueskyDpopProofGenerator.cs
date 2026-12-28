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
using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StreamActions.Integrations.Social.Bluesky;

/// <summary>
/// Generates RFC 9449 DPoP proof JWTs signed with <c>ES256</c> (NIST P-256) using built-in .NET cryptography
/// and tracks per-origin <c>DPoP-Nonce</c> values required by ATProto OAuth 2.1 servers.
/// </summary>
[DocParser("ATProto OAuth Specification", 298, "https://atproto.com/specs/oauth", "bluesky/BlueskyParser")]
[DocParser("Bluesky API Docs", 298, "https://docs.bsky.app/", "bluesky/BlueskyParser")]
public sealed class BlueskyDpopProofGenerator : IDisposable
{
    /// <summary>
    /// JSON serializer options omitting null fields in DPoP headers and payloads.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>
    /// ECDSA NIST P-256 signing key.
    /// </summary>
    private readonly ECDsa _ecdsa;

    /// <summary>
    /// Indicates whether <see cref="_ecdsa"/> should be disposed with this generator instance.
    /// </summary>
    private readonly bool _ownsKey;

    /// <summary>
    /// Clock used to compute the <c>iat</c> claim in generated DPoP proofs.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Cached server-issued <c>DPoP-Nonce</c> values keyed by URI authority origin.
    /// </summary>
    private readonly ConcurrentDictionary<string, string> _noncesByOrigin = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Cached public JWK object embedded in every generated DPoP header.
    /// </summary>
    private readonly DpopPublicJwk _publicJwk;

    /// <summary>
    /// Tracks whether this instance has been disposed.
    /// </summary>
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="BlueskyDpopProofGenerator"/> class
    /// with a freshly generated ephemeral NIST P-256 key pair.
    /// </summary>
    /// <param name="timeProvider">Optional clock provider; defaults to <see cref="TimeProvider.System"/>.</param>
    public BlueskyDpopProofGenerator(TimeProvider? timeProvider = null)
        : this(ECDsa.Create(ECCurve.NamedCurves.nistP256), ownsKey: true, timeProvider)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="BlueskyDpopProofGenerator"/> class using a caller-supplied NIST P-256 key.
    /// </summary>
    /// <param name="ecdsa">An <see cref="ECDsa"/> key pair on the NIST P-256 curve.</param>
    /// <param name="ownsKey">When <see langword="true"/>, disposes <paramref name="ecdsa"/> when this generator is disposed.</param>
    /// <param name="timeProvider">Optional clock provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="ecdsa"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="ecdsa"/> does not use a 256-bit NIST P-256 key.</exception>
    public BlueskyDpopProofGenerator(ECDsa ecdsa, bool ownsKey = false, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(ecdsa);

        if (ecdsa.KeySize != 256)
        {
            if (ownsKey)
            {
                ecdsa.Dispose();
            }

            throw new ArgumentException("DPoP ES256 requires a 256-bit NIST P-256 ECDSA key.", nameof(ecdsa));
        }

        ECParameters parameters = ecdsa.ExportParameters(includePrivateParameters: false);
        if (parameters.Q.X is null || parameters.Q.Y is null || parameters.Q.X.Length != 32 || parameters.Q.Y.Length != 32)
        {
            if (ownsKey)
            {
                ecdsa.Dispose();
            }

            throw new ArgumentException("DPoP ES256 key must export 32-byte P-256 public coordinates.", nameof(ecdsa));
        }

        this._ecdsa = ecdsa;
        this._ownsKey = ownsKey;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._publicJwk = new DpopPublicJwk(
            Crv: "P-256",
            Kty: "EC",
            X: Base64Url.EncodeToString(parameters.Q.X),
            Y: Base64Url.EncodeToString(parameters.Q.Y));
    }

    /// <summary>
    /// Computes the RFC 9449 <c>ath</c> claim (Base64URL-encoded SHA-256 hash of the ASCII access token).
    /// </summary>
    /// <param name="accessToken">The access token bound to the DPoP proof.</param>
    /// <returns>The Base64URL-encoded SHA-256 digest.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="accessToken"/> is blank.</exception>
    public static string ComputeAccessTokenHash(string accessToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        byte[] digest = SHA256.HashData(Encoding.ASCII.GetBytes(accessToken.Trim()));
        return Base64Url.EncodeToString(digest);
    }

    /// <summary>
    /// Exports the public JWK JSON representation corresponding to the signing key.
    /// </summary>
    /// <returns>A canonical RFC 7638-ordered JSON string describing the public P-256 JWK.</returns>
    public string ExportPublicJwkJson() => JsonSerializer.Serialize(this._publicJwk, _jsonOptions);

    /// <summary>
    /// Exports the public <see cref="ECParameters"/> for offline signature verification.
    /// </summary>
    /// <returns>The public curve parameters.</returns>
    public ECParameters ExportPublicParameters()
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);
        return this._ecdsa.ExportParameters(includePrivateParameters: false);
    }

    /// <summary>
    /// Computes the RFC 7638 SHA-256 JWK thumbprint for the signing key.
    /// </summary>
    /// <returns>The Base64URL-encoded thumbprint string.</returns>
    public string GetJwkThumbprint()
    {
        string canonical = $"{{\"crv\":\"P-256\",\"kty\":\"EC\",\"x\":\"{this._publicJwk.X}\",\"y\":\"{this._publicJwk.Y}\"}}";
        return Base64Url.EncodeToString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    /// <summary>
    /// Retrieves the most recently cached <c>DPoP-Nonce</c> for the origin of <paramref name="requestUri"/>.
    /// </summary>
    /// <param name="requestUri">The target request URI.</param>
    /// <returns>The cached nonce string, or <see langword="null"/> if none is cached.</returns>
    public string? GetNonce(Uri requestUri)
    {
        ArgumentNullException.ThrowIfNull(requestUri);
        return this._noncesByOrigin.TryGetValue(GetOriginKey(requestUri), out string? nonce) ? nonce : null;
    }

    /// <summary>
    /// Stores or replaces the cached <c>DPoP-Nonce</c> for the origin of <paramref name="requestUri"/>.
    /// </summary>
    /// <param name="requestUri">The target request URI whose origin issued the nonce.</param>
    /// <param name="nonce">The server-issued <c>DPoP-Nonce</c> header value.</param>
    public void UpdateNonce(Uri requestUri, string? nonce)
    {
        ArgumentNullException.ThrowIfNull(requestUri);
        if (string.IsNullOrWhiteSpace(nonce))
        {
            return;
        }

        this._noncesByOrigin[GetOriginKey(requestUri)] = nonce.Trim();
    }

    /// <summary>
    /// Creates a compact JWS DPoP proof (<c>typ: dpop+jwt</c>, <c>alg: ES256</c>) for an HTTP request.
    /// </summary>
    /// <param name="httpMethod">The HTTP verb (for example, <c>POST</c> or <c>GET</c>).</param>
    /// <param name="requestUri">The absolute target URI (query and fragment are stripped per RFC 9449).</param>
    /// <param name="nonce">Optional explicit server nonce; falls back to the cached nonce for the URI origin when omitted.</param>
    /// <param name="accessToken">Optional access token used to populate the <c>ath</c> claim on resource server calls.</param>
    /// <param name="issuedAt">Optional explicit issuance timestamp; defaults to the configured <see cref="TimeProvider"/>.</param>
    /// <param name="jti">Optional unique token identifier; defaults to a fresh random Base64URL string.</param>
    /// <returns>The compact serialized DPoP JWT.</returns>
    /// <exception cref="ObjectDisposedException">Thrown if this generator has been disposed.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="httpMethod"/> is blank or <paramref name="requestUri"/> is not absolute.</exception>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="requestUri"/> is <see langword="null"/>.</exception>
    public string CreateProof(
        string httpMethod,
        Uri requestUri,
        string? nonce = null,
        string? accessToken = null,
        DateTimeOffset? issuedAt = null,
        string? jti = null)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(httpMethod);
        ArgumentNullException.ThrowIfNull(requestUri);

        if (!requestUri.IsAbsoluteUri)
        {
            throw new ArgumentException("DPoP target URI must be absolute.", nameof(requestUri));
        }

        string effectiveNonce = string.IsNullOrWhiteSpace(nonce)
            ? this.GetNonce(requestUri) ?? string.Empty
            : nonce.Trim();

        DpopHeader header = new(
            Typ: "dpop+jwt",
            Alg: "ES256",
            Jwk: this._publicJwk);

        DpopPayload payload = new(
            Jti: string.IsNullOrWhiteSpace(jti) ? Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16)) : jti.Trim(),
            Htm: httpMethod.Trim().ToUpperInvariant(),
            Htu: requestUri.GetLeftPart(UriPartial.Path),
            Iat: (issuedAt ?? this._timeProvider.GetUtcNow()).ToUnixTimeSeconds(),
            Ath: string.IsNullOrWhiteSpace(accessToken) ? null : ComputeAccessTokenHash(accessToken),
            Nonce: string.IsNullOrEmpty(effectiveNonce) ? null : effectiveNonce);

        string encodedHeader = Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(header, _jsonOptions));
        string encodedPayload = Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(payload, _jsonOptions));
        string signingInput = $"{encodedHeader}.{encodedPayload}";

        byte[] signature = this._ecdsa.SignData(
            Encoding.ASCII.GetBytes(signingInput),
            HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

        string encodedSignature = Base64Url.EncodeToString(signature);
        return $"{signingInput}.{encodedSignature}";
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (this._disposed)
        {
            return;
        }

        this._disposed = true;
        if (this._ownsKey)
        {
            this._ecdsa.Dispose();
        }
    }

    /// <summary>
    /// Extracts the normalized scheme-and-authority origin key for nonce caching.
    /// </summary>
    /// <param name="uri">The URI whose origin is keyed.</param>
    /// <returns>The origin string.</returns>
    private static string GetOriginKey(Uri uri) => uri.GetLeftPart(UriPartial.Authority);

    /// <summary>
    /// Represents the public EC P-256 JSON Web Key embedded in the DPoP header.
    /// </summary>
    /// <param name="Crv">The elliptic curve name (<c>P-256</c>).</param>
    /// <param name="Kty">The key type (<c>EC</c>).</param>
    /// <param name="X">The Base64URL-encoded X coordinate.</param>
    /// <param name="Y">The Base64URL-encoded Y coordinate.</param>
    private sealed record DpopPublicJwk(
        [property: JsonPropertyName("crv")] string Crv,
        [property: JsonPropertyName("kty")] string Kty,
        [property: JsonPropertyName("x")] string X,
        [property: JsonPropertyName("y")] string Y);

    /// <summary>
    /// Represents the protected JWS header of a DPoP proof JWT.
    /// </summary>
    /// <param name="Typ">The token type (<c>dpop+jwt</c>).</param>
    /// <param name="Alg">The signing algorithm (<c>ES256</c>).</param>
    /// <param name="Jwk">The embedded public JWK.</param>
    private sealed record DpopHeader(
        [property: JsonPropertyName("typ")] string Typ,
        [property: JsonPropertyName("alg")] string Alg,
        [property: JsonPropertyName("jwk")] DpopPublicJwk Jwk);

    /// <summary>
    /// Represents the payload claims of a DPoP proof JWT.
    /// </summary>
    /// <param name="Jti">The unique token identifier.</param>
    /// <param name="Htm">The HTTP method.</param>
    /// <param name="Htu">The HTTP target URI without query or fragment.</param>
    /// <param name="Iat">The Unix timestamp in seconds when issued.</param>
    /// <param name="Ath">Optional SHA-256 hash of the bound access token.</param>
    /// <param name="Nonce">Optional server-provided DPoP nonce.</param>
    private sealed record DpopPayload(
        [property: JsonPropertyName("jti")] string Jti,
        [property: JsonPropertyName("htm")] string Htm,
        [property: JsonPropertyName("htu")] string Htu,
        [property: JsonPropertyName("iat")] long Iat,
        [property: JsonPropertyName("ath")] string? Ath,
        [property: JsonPropertyName("nonce")] string? Nonce);
}
