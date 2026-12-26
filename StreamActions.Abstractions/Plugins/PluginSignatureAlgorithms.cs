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

namespace StreamActions.Abstractions.Plugins;

/// <summary>
/// Canonical algorithm identifiers and classification helpers for StreamActions plugin package signing.
/// </summary>
public static class PluginSignatureAlgorithms
{
    /// <summary>
    /// Composite hybrid ML-DSA-65 + ECDSA P-384 signature algorithm.
    /// </summary>
    public const string CompositeMlDsa65Es384 = "Composite-ML-DSA-65-ES384";

    /// <summary>
    /// Composite hybrid ML-DSA-87 + ECDSA P-384 signature algorithm.
    /// </summary>
    public const string CompositeMlDsa87Es384 = "Composite-ML-DSA-87-ES384";

    /// <summary>
    /// Pure post-quantum ML-DSA-65 (FIPS 204) signature algorithm.
    /// </summary>
    public const string MlDsa65 = "ML-DSA-65";

    /// <summary>
    /// Pure post-quantum ML-DSA-87 (FIPS 204) signature algorithm.
    /// </summary>
    public const string MlDsa87 = "ML-DSA-87";

    /// <summary>
    /// Classical ECDSA using NIST P-384 and SHA-384.
    /// </summary>
    public const string Es384 = "ES384";

    /// <summary>
    /// Classical ECDSA using NIST P-256 and SHA-256.
    /// </summary>
    public const string Es256 = "ES256";

    /// <summary>
    /// Classical RSA-PSS (3072-bit) using SHA-384.
    /// </summary>
    public const string Ps384 = "PS384";

    /// <summary>
    /// Classical RSA-PSS (2048-bit) using SHA-256.
    /// </summary>
    public const string Ps256 = "PS256";

    /// <summary>
    /// Determines whether <paramref name="algorithm"/> identifies a post-quantum or composite hybrid signature algorithm.
    /// </summary>
    /// <param name="algorithm">The algorithm identifier string.</param>
    /// <returns><see langword="true"/> for ML-DSA and Composite ML-DSA algorithms; otherwise, <see langword="false"/>.</returns>
    public static bool IsPqcOrHybrid(string? algorithm) =>
        algorithm is CompositeMlDsa65Es384
            or CompositeMlDsa87Es384
            or MlDsa65
            or MlDsa87;

    /// <summary>
    /// Determines whether <paramref name="algorithm"/> identifies a classical signature algorithm.
    /// </summary>
    /// <param name="algorithm">The algorithm identifier string.</param>
    /// <returns><see langword="true"/> for supported classical ECDSA and RSA-PSS algorithms; otherwise, <see langword="false"/>.</returns>
    public static bool IsClassical(string? algorithm) =>
        algorithm is Es384
            or Es256
            or Ps384
            or Ps256;

    /// <summary>
    /// Determines whether <paramref name="algorithm"/> is a recognized plugin signing algorithm.
    /// </summary>
    /// <param name="algorithm">The algorithm identifier string.</param>
    /// <returns><see langword="true"/> if supported; otherwise, <see langword="false"/>.</returns>
    public static bool IsSupportedAlgorithmName(string? algorithm) =>
        IsPqcOrHybrid(algorithm) || IsClassical(algorithm);
}
