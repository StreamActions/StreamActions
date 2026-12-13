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

using StreamActions.Core.Entities.Configuration;
using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace StreamActions.Core.Http;

/// <summary>
/// Provides strict exact-match validation and canonical normalization for <see cref="ExternalHttpAllowlistEntry"/> rules
/// and runtime target URIs.
/// </summary>
public static partial class ExternalHttpAllowlistValidator
{
    /// <summary>
    /// Characters forbidden anywhere inside an allowlist authority string.
    /// </summary>
    private static readonly SearchValues<char> _forbiddenAuthorityChars = SearchValues.Create("@*?\\/#^$+(){}|;,<>'\"`%");

    /// <summary>
    /// Characters forbidden anywhere inside an allowlist absolute path string.
    /// </summary>
    private static readonly SearchValues<char> _forbiddenPathChars = SearchValues.Create("?#\\*^$+()[]{}|<>'\"`");

    /// <summary>
    /// Characters terminating the authority segment of a raw URI.
    /// </summary>
    private static readonly char[] _authorityTerminators = ['/', '\\', '?', '#'];

    /// <summary>
    /// Validates and normalizes an <see cref="ExternalHttpAllowlistEntry"/>, returning a canonical copy ready for persistence.
    /// </summary>
    /// <param name="entry">The entry to validate.</param>
    /// <returns>A normalized copy of <paramref name="entry"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="entry"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">One or more fields contain invalid syntax, wildcards, regex metacharacters, or traversal sequences.</exception>
    public static ExternalHttpAllowlistEntry ValidateAndNormalize(ExternalHttpAllowlistEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentException.ThrowIfNullOrWhiteSpace(entry.Label);

        string normalizedScheme = NormalizeAndValidateScheme(entry.Scheme);
        string normalizedAuthority = NormalizeAndValidateAuthority(normalizedScheme, entry.Authority);
        string normalizedPath = NormalizeAndValidateAbsolutePath(entry.AbsolutePath);
        string normalizedWorkspacesJson = NormalizeAndValidateWorkspaceIdsJson(entry.AuthorizedWorkspaceIdsJson);

        return new ExternalHttpAllowlistEntry
        {
            Id = entry.Id,
            Label = entry.Label.Trim(),
            Scheme = normalizedScheme,
            Authority = normalizedAuthority,
            AbsolutePath = normalizedPath,
            AuthorizedWorkspaceIdsJson = normalizedWorkspacesJson,
            AllowSecrets = entry.AllowSecrets,
            IsEnabled = entry.IsEnabled,
            CreatedAtUtc = entry.CreatedAtUtc,
            UpdatedAtUtc = entry.UpdatedAtUtc,
        };
    }

    /// <summary>
    /// Validates and normalizes the URI scheme to lowercase <c>http</c> or <c>https</c>.
    /// </summary>
    /// <param name="scheme">The scheme string.</param>
    /// <returns>The normalized scheme (<c>http</c> or <c>https</c>).</returns>
    /// <exception cref="ArgumentException"><paramref name="scheme"/> is not <c>http</c> or <c>https</c>.</exception>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "URI schemes are canonicalized to lowercase ASCII.")]
    public static string NormalizeAndValidateScheme(string scheme)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scheme);

        string normalized = scheme.Trim().ToLowerInvariant();
        return !string.Equals(normalized, Uri.UriSchemeHttp, StringComparison.Ordinal)
            && !string.Equals(normalized, Uri.UriSchemeHttps, StringComparison.Ordinal)
            ? throw new ArgumentException("Allowlist scheme must be 'http' or 'https'.", nameof(scheme))
            : normalized;
    }

    /// <summary>
    /// Validates an allowlist authority and normalizes it to exact <c>host:port</c> form (including explicit default ports 80/443).
    /// </summary>
    /// <param name="scheme">The validated scheme (<c>http</c> or <c>https</c>).</param>
    /// <param name="authority">The raw authority (<c>host</c> or <c>host:port</c>).</param>
    /// <returns>The canonical <c>host:port</c> authority string.</returns>
    /// <exception cref="ArgumentException"><paramref name="authority"/> contains userinfo, wildcards, regex metacharacters, whitespace, or an invalid host/port.</exception>
    public static string NormalizeAndValidateAuthority(string scheme, string authority)
    {
        string normalizedScheme = NormalizeAndValidateScheme(scheme);
        ArgumentException.ThrowIfNullOrWhiteSpace(authority);

        string trimmed = authority.Trim();
        foreach (char ch in trimmed)
        {
            if (char.IsWhiteSpace(ch) || char.IsControl(ch))
            {
                throw new ArgumentException("Allowlist authority must not contain whitespace or control characters.", nameof(authority));
            }
        }

        if (trimmed.AsSpan().IndexOfAny(_forbiddenAuthorityChars) >= 0)
        {
            throw new ArgumentException("Allowlist authority must not contain userinfo, wildcards, regex metacharacters, or path/query delimiters.", nameof(authority));
        }

        int defaultPort = string.Equals(normalizedScheme, Uri.UriSchemeHttps, StringComparison.Ordinal) ? 443 : 80;

        if (trimmed.StartsWith('['))
        {
            int closeBracket = trimmed.IndexOf(']', StringComparison.Ordinal);
            if (closeBracket <= 1)
            {
                throw new ArgumentException("Allowlist IPv6 authority is missing a closing ']'.", nameof(authority));
            }

            string ipv6Literal = trimmed[1..closeBracket];
            if (ipv6Literal.Contains('[', StringComparison.Ordinal)
                || !IPAddress.TryParse(ipv6Literal, out IPAddress? ipv6Address)
                || (ipv6Address.AddressFamily != AddressFamily.InterNetworkV6)
                || (ipv6Address.ScopeId != 0))
            {
                throw new ArgumentException("Allowlist IPv6 authority contains an invalid IPv6 literal.", nameof(authority));
            }

            string remainder = trimmed[(closeBracket + 1)..];
            int port = ParseOptionalPort(remainder, defaultPort, nameof(authority));
            return $"[{ipv6Address}]:{port}";
        }

        if (trimmed.Contains('[', StringComparison.Ordinal) || trimmed.Contains(']', StringComparison.Ordinal))
        {
            throw new ArgumentException("Allowlist authority contains unbalanced brackets.", nameof(authority));
        }

        int firstColon = trimmed.IndexOf(':', StringComparison.Ordinal);
        string hostPart;
        int resolvedPort;

        if (firstColon >= 0)
        {
            if (trimmed.IndexOf(':', firstColon + 1) >= 0)
            {
                throw new ArgumentException("IPv6 literals in allowlist authority must be enclosed in square brackets.", nameof(authority));
            }

            hostPart = trimmed[..firstColon];
            resolvedPort = ParseOptionalPort(trimmed[firstColon..], defaultPort, nameof(authority));
        }
        else
        {
            hostPart = trimmed;
            resolvedPort = defaultPort;
        }

        if (string.IsNullOrEmpty(hostPart) || hostPart.StartsWith('.') || hostPart.EndsWith('.'))
        {
            throw new ArgumentException("Allowlist authority host must not be empty or contain leading/trailing dots.", nameof(authority));
        }

        if (IPAddress.TryParse(hostPart, out IPAddress? ipv4Address))
        {
            return (ipv4Address.AddressFamily != AddressFamily.InterNetwork) || (hostPart.Split('.').Length != 4)
                ? throw new ArgumentException("Allowlist IPv4 authority must use canonical dotted-quad notation.", nameof(authority))
                : $"{ipv4Address}:{resolvedPort}";
        }

        if (!HostPatternMatcher.TryNormalizeHost(hostPart, out string normalizedHost))
        {
            throw new ArgumentException("Allowlist authority host is not a valid hostname.", nameof(authority));
        }

        string[] labels = normalizedHost.Split('.');
        foreach (string label in labels)
        {
            if (!DnsLabelRegex().IsMatch(label))
            {
                throw new ArgumentException($"Allowlist authority host contains an invalid DNS label '{label}'.", nameof(authority));
            }
        }

        return !Uri.TryCreate($"{normalizedScheme}://{normalizedHost}:{resolvedPort}/", UriKind.Absolute, out Uri? parsed)
            || !string.IsNullOrEmpty(parsed.UserInfo)
            ? throw new ArgumentException("Allowlist authority could not be parsed as a valid URI authority.", nameof(authority))
            : $"{normalizedHost}:{resolvedPort}";
    }

    /// <summary>
    /// Validates and canonicalizes an allowlist <c>AbsolutePath</c> starting with <c>/</c>.
    /// </summary>
    /// <param name="absolutePath">The raw absolute path.</param>
    /// <returns>The validated canonical absolute path.</returns>
    /// <exception cref="ArgumentException"><paramref name="absolutePath"/> lacks a leading <c>/</c>, or contains wildcards, regex metacharacters, query/fragment delimiters, backslashes, or dot-segment traversal.</exception>
    public static string NormalizeAndValidateAbsolutePath(string absolutePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(absolutePath);

        string trimmed = absolutePath.Trim();
        if (!trimmed.StartsWith('/'))
        {
            throw new ArgumentException("Allowlist AbsolutePath must start with '/'.", nameof(absolutePath));
        }

        foreach (char ch in trimmed)
        {
            if (char.IsWhiteSpace(ch) || char.IsControl(ch))
            {
                throw new ArgumentException("Allowlist AbsolutePath must not contain whitespace or control characters.", nameof(absolutePath));
            }
        }

        return trimmed.AsSpan().IndexOfAny(_forbiddenPathChars) >= 0
            ? throw new ArgumentException("Allowlist AbsolutePath must not contain query, fragment, backslash, wildcard, or regex metacharacters.", nameof(absolutePath))
            : ContainsUnsafePathContent(trimmed)
            ? throw new ArgumentException("Allowlist AbsolutePath must not contain dot-segment traversal or percent-encoded separators.", nameof(absolutePath))
            : (trimmed.Length > 1) && trimmed.Contains("//", StringComparison.Ordinal)
            ? throw new ArgumentException("Allowlist AbsolutePath must not contain empty interior path segments ('//').", nameof(absolutePath))
            : !Uri.TryCreate($"http://example.com{trimmed}", UriKind.Absolute, out Uri? parsed)
            || !string.Equals(parsed.AbsolutePath, trimmed, StringComparison.Ordinal)
            ? throw new ArgumentException("Allowlist AbsolutePath must already be in canonical URI path form.", nameof(absolutePath))
            : parsed.AbsolutePath;
    }

    /// <summary>
    /// Validates and normalizes a JSON array of authorized workspace <see cref="Guid"/> values.
    /// </summary>
    /// <param name="authorizedWorkspaceIdsJson">The raw JSON array string.</param>
    /// <returns>A canonical serialized JSON array of distinct non-empty <see cref="Guid"/> values.</returns>
    /// <exception cref="ArgumentException"><paramref name="authorizedWorkspaceIdsJson"/> is not a valid JSON array of non-empty <see cref="Guid"/> values.</exception>
    public static string NormalizeAndValidateWorkspaceIdsJson(string? authorizedWorkspaceIdsJson)
    {
        if (string.IsNullOrWhiteSpace(authorizedWorkspaceIdsJson))
        {
            return "[]";
        }

        Guid[]? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<Guid[]>(authorizedWorkspaceIdsJson);
        }
        catch (JsonException ex)
        {
            throw new ArgumentException("AuthorizedWorkspaceIdsJson must be a valid JSON array of GUIDs.", nameof(authorizedWorkspaceIdsJson), ex);
        }

        if (parsed is null)
        {
            return "[]";
        }

        List<Guid> normalized = [];
        HashSet<Guid> seen = [];
        foreach (Guid id in parsed)
        {
            if (id == Guid.Empty)
            {
                throw new ArgumentException("AuthorizedWorkspaceIdsJson must not contain an empty GUID.", nameof(authorizedWorkspaceIdsJson));
            }

            if (seen.Add(id))
            {
                normalized.Add(id);
            }
        }

        return JsonSerializer.Serialize(normalized);
    }

    /// <summary>
    /// Parses authorized workspace identifiers from a serialized JSON array.
    /// </summary>
    /// <param name="authorizedWorkspaceIdsJson">The serialized JSON array of workspace identifiers.</param>
    /// <returns>The set of distinct non-empty authorized workspace identifiers.</returns>
    public static IReadOnlySet<Guid> ParseWorkspaceIds(string? authorizedWorkspaceIdsJson)
    {
        if (string.IsNullOrWhiteSpace(authorizedWorkspaceIdsJson))
        {
            return new HashSet<Guid>();
        }

        try
        {
            Guid[]? parsed = JsonSerializer.Deserialize<Guid[]>(authorizedWorkspaceIdsJson);
            if (parsed is null || (parsed.Length == 0))
            {
                return new HashSet<Guid>();
            }

            HashSet<Guid> set = [];
            foreach (Guid id in parsed)
            {
                if (id != Guid.Empty)
                {
                    _ = set.Add(id);
                }
            }

            return set;
        }
        catch (JsonException)
        {
            return new HashSet<Guid>();
        }
    }

    /// <summary>
    /// Inspects a raw target URI string's path segment prior to <see cref="Uri"/> canonicalization for raw or percent-encoded
    /// path-traversal sequences (<c>..</c>, <c>%2e</c>, <c>%2f</c>, <c>%5c</c>, <c>\</c>, or <c>.</c> segments).
    /// </summary>
    /// <param name="rawTargetUri">The raw target URI string.</param>
    /// <returns><see langword="true"/> if unsafe path traversal or separator encoding was detected; otherwise, <see langword="false"/>.</returns>
    [SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "Raw URI string inspection is required before System.Uri normalizes dot and encoded path segments.")]
    public static bool HasUnsafePathTraversal(string? rawTargetUri)
    {
        if (string.IsNullOrWhiteSpace(rawTargetUri))
        {
            return true;
        }

        string trimmed = rawTargetUri.Trim();
        int schemeSeparatorIndex = trimmed.IndexOf("://", StringComparison.Ordinal);
        if (schemeSeparatorIndex < 0)
        {
            // Support relative redirect Location strings as raw paths.
            if (trimmed.StartsWith('/') || trimmed.StartsWith('.'))
            {
                int relStop = trimmed.IndexOfAny(['?', '#']);
                string relPath = relStop >= 0 ? trimmed[..relStop] : trimmed;
                return ContainsUnsafePathContent(relPath);
            }

            return true;
        }

        string afterScheme = trimmed[(schemeSeparatorIndex + 3)..];
        int terminatorIndex = afterScheme.IndexOfAny(_authorityTerminators);
        if (terminatorIndex < 0)
        {
            return false;
        }

        if (afterScheme[terminatorIndex] == '\\')
        {
            return true;
        }

        if (afterScheme[terminatorIndex] != '/')
        {
            return false;
        }

        string pathAndBeyond = afterScheme[terminatorIndex..];
        int queryOrFragmentIndex = pathAndBeyond.IndexOfAny(['?', '#']);
        string rawPath = queryOrFragmentIndex >= 0 ? pathAndBeyond[..queryOrFragmentIndex] : pathAndBeyond;

        return ContainsUnsafePathContent(rawPath);
    }

    /// <summary>
    /// Computes the canonical <c>host:port</c> authority string for a parsed <see cref="Uri"/>.
    /// </summary>
    /// <param name="targetUri">The parsed target URI.</param>
    /// <returns>The normalized <c>host:port</c> string, or <see langword="null"/> if the host cannot be normalized.</returns>
    public static string? NormalizeTargetAuthority(Uri targetUri)
    {
        ArgumentNullException.ThrowIfNull(targetUri);

        return !HostPatternMatcher.TryNormalizeHost(targetUri.IdnHost, out string normalizedHost)
            ? null
            : IPAddress.TryParse(normalizedHost, out IPAddress? ip) && (ip.AddressFamily == AddressFamily.InterNetworkV6)
            ? $"[{ip}]:{targetUri.Port}"
            : $"{normalizedHost}:{targetUri.Port}";
    }

    /// <summary>
    /// Evaluates whether a persisted <see cref="ExternalHttpAllowlistEntry"/> strictly matches a runtime request.
    /// </summary>
    /// <param name="entry">The allowlist entry.</param>
    /// <param name="workspaceId">The requesting workspace identifier.</param>
    /// <param name="targetUri">The parsed target URI.</param>
    /// <param name="rawTargetUri">The unnormalized raw target URI string.</param>
    /// <returns><see langword="true"/> if the entry is enabled, authorizes <paramref name="workspaceId"/>, has no path traversal in <paramref name="rawTargetUri"/>, and matches scheme, authority, and path exactly; otherwise, <see langword="false"/>.</returns>
    [SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "Raw URI string inspection is required before System.Uri normalizes dot and encoded path segments.")]
    public static bool IsExactMatch(
        ExternalHttpAllowlistEntry entry,
        Guid workspaceId,
        Uri targetUri,
        string rawTargetUri)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(targetUri);

        if (!entry.IsEnabled
            || (workspaceId == Guid.Empty)
            || !string.IsNullOrEmpty(targetUri.UserInfo)
            || HasUnsafePathTraversal(rawTargetUri))
        {
            return false;
        }

        string? targetAuthority = NormalizeTargetAuthority(targetUri);
        if (targetAuthority is null)
        {
            return false;
        }

        if (!string.Equals(entry.Scheme, targetUri.Scheme, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(entry.Authority, targetAuthority, StringComparison.Ordinal)
            || !string.Equals(entry.AbsolutePath, targetUri.AbsolutePath, StringComparison.Ordinal))
        {
            return false;
        }

        IReadOnlySet<Guid> authorizedWorkspaces = ParseWorkspaceIds(entry.AuthorizedWorkspaceIdsJson);
        return authorizedWorkspaces.Contains(workspaceId);
    }

    /// <summary>
    /// Parses an optional <c>:port</c> suffix, returning <paramref name="defaultPort"/> when empty.
    /// </summary>
    /// <param name="portSuffix">The suffix starting with <c>:</c> or empty string.</param>
    /// <param name="defaultPort">The default port for the entry scheme.</param>
    /// <param name="paramName">The parameter name for exception reporting.</param>
    /// <returns>The validated TCP port number in <c>1..65535</c>.</returns>
    private static int ParseOptionalPort(string portSuffix, int defaultPort, string paramName)
    {
        if (string.IsNullOrEmpty(portSuffix))
        {
            return defaultPort;
        }

        if (!portSuffix.StartsWith(':') || (portSuffix.Length == 1))
        {
            throw new ArgumentException("Allowlist authority port specification is malformed.", paramName);
        }

        string portDigits = portSuffix[1..];
        foreach (char ch in portDigits)
        {
            if (ch is < '0' or > '9')
            {
                throw new ArgumentException("Allowlist authority port must contain digits only.", paramName);
            }
        }

        return !int.TryParse(portDigits, NumberStyles.None, CultureInfo.InvariantCulture, out int port)
            || (port is < 1 or > 65535)
            ? throw new ArgumentException("Allowlist authority port must be between 1 and 65535.", paramName)
            : port;
    }

    /// <summary>
    /// Checks a raw path string for dot segments, backslashes, or percent-encoded dot/separator sequences.
    /// </summary>
    /// <param name="rawPath">The raw path portion prior to query or fragment.</param>
    /// <returns><see langword="true"/> if unsafe path traversal or separator sequences are found; otherwise, <see langword="false"/>.</returns>
    private static bool ContainsUnsafePathContent(string rawPath)
    {
        if (rawPath.Contains('\\', StringComparison.Ordinal)
            || rawPath.Contains("..", StringComparison.Ordinal)
            || rawPath.Contains("%2e", StringComparison.OrdinalIgnoreCase)
            || rawPath.Contains("%2f", StringComparison.OrdinalIgnoreCase)
            || rawPath.Contains("%5c", StringComparison.OrdinalIgnoreCase)
            || rawPath.Contains('\0', StringComparison.Ordinal))
        {
            return true;
        }

        string[] segments = rawPath.Split('/');
        foreach (string segment in segments)
        {
            if (segment is "." or "..")
            {
                return true;
            }

            string unescaped = Uri.UnescapeDataString(segment);
            if ((unescaped is "." or "..")
                || unescaped.Contains('/', StringComparison.Ordinal)
                || unescaped.Contains('\\', StringComparison.Ordinal)
                || unescaped.Contains('\0', StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Matches a valid RFC 1123 lowercase ASCII DNS label.
    /// </summary>
    /// <returns>The compiled DNS label regular expression.</returns>
    [GeneratedRegex("^[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?$", RegexOptions.CultureInvariant)]
    private static partial Regex DnsLabelRegex();
}
