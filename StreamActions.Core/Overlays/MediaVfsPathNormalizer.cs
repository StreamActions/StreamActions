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

using System.Buffers;

namespace StreamActions.Core.Overlays;

/// <summary>
/// Result of validating and normalizing a workspace media VFS path.
/// </summary>
/// <param name="IsValid">Whether the VFS path is valid.</param>
/// <param name="NormalizedPath">The normalized relative path when valid; otherwise empty.</param>
/// <param name="ErrorReason">The validation failure message when invalid.</param>
public sealed record MediaVfsPathValidationResult(
    bool IsValid,
    string NormalizedPath,
    string? ErrorReason = null);

/// <summary>
/// Normalizes and validates virtual file system paths for workspace media assets.
/// </summary>
public static class MediaVfsPathNormalizer
{
    /// <summary>
    /// Maximum permitted length of a normalized VFS path.
    /// </summary>
    public const int MaxPathLength = 256;

    /// <summary>
    /// Characters disallowed inside VFS path segments.
    /// </summary>
    private static readonly SearchValues<char> _invalidSegmentChars = SearchValues.Create(":*?\"<>|");

    /// <summary>
    /// Normalizes a workspace media VFS path or throws an <see cref="ArgumentException"/> when invalid.
    /// </summary>
    /// <param name="path">The candidate VFS path.</param>
    /// <returns>The normalized relative VFS path using forward slashes and no leading slash.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="path"/> fails VFS path validation.</exception>
    public static string NormalizeVfsPath(string? path)
    {
        MediaVfsPathValidationResult result = ValidateAndNormalize(path);
        return !result.IsValid ? throw new ArgumentException(result.ErrorReason, nameof(path)) : result.NormalizedPath;
    }

    /// <summary>
    /// Validates and normalizes a workspace media VFS path.
    /// </summary>
    /// <param name="path">The candidate VFS path.</param>
    /// <returns>A <see cref="MediaVfsPathValidationResult"/> indicating validity and the normalized path.</returns>
    public static MediaVfsPathValidationResult ValidateAndNormalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return new MediaVfsPathValidationResult(false, string.Empty, "Media VFS path cannot be empty.");
        }

        string candidate = path.Trim();
        foreach (char ch in candidate)
        {
            if (ch == '\0' || char.IsControl(ch))
            {
                return new MediaVfsPathValidationResult(false, string.Empty, "Media VFS path contains null or control characters.");
            }
        }

        if (candidate.StartsWith("\\\\", StringComparison.Ordinal))
        {
            return new MediaVfsPathValidationResult(false, string.Empty, "Media VFS path cannot be a UNC path.");
        }

        if (HasWindowsDrivePrefix(candidate))
        {
            return new MediaVfsPathValidationResult(false, string.Empty, "Media VFS path cannot include a Windows drive prefix.");
        }

        string slashed = candidate.Replace('\\', '/').TrimStart('/');
        if (HasWindowsDrivePrefix(slashed))
        {
            return new MediaVfsPathValidationResult(false, string.Empty, "Media VFS path cannot include a Windows drive prefix.");
        }

        if (slashed.Length == 0)
        {
            return new MediaVfsPathValidationResult(false, string.Empty, "Media VFS path cannot be empty.");
        }

        if (slashed.Length > MaxPathLength)
        {
            return new MediaVfsPathValidationResult(false, string.Empty, $"Media VFS path cannot exceed {MaxPathLength} characters.");
        }

        string[] segments = slashed.Split('/');
        foreach (string segment in segments)
        {
            if (string.IsNullOrEmpty(segment))
            {
                return new MediaVfsPathValidationResult(false, string.Empty, "Media VFS path cannot contain empty path segments.");
            }

            if (string.Equals(segment, ".", StringComparison.Ordinal)
                || string.Equals(segment, "..", StringComparison.Ordinal))
            {
                return new MediaVfsPathValidationResult(false, string.Empty, "Media VFS path cannot contain relative traversal segments.");
            }

            if (segment.AsSpan().ContainsAny(_invalidSegmentChars))
            {
                return new MediaVfsPathValidationResult(false, string.Empty, "Media VFS path contains unsupported characters.");
            }
        }

        return new MediaVfsPathValidationResult(true, string.Join('/', segments));
    }

    /// <summary>
    /// Checks whether a candidate string begins with a Windows drive prefix such as <c>C:</c>.
    /// </summary>
    /// <param name="value">The path string to inspect.</param>
    /// <returns><see langword="true"/> if a drive prefix is present; otherwise <see langword="false"/>.</returns>
    private static bool HasWindowsDrivePrefix(string value)
        => value.Length >= 2 && char.IsAsciiLetter(value[0]) && value[1] == ':';
}
