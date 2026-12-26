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

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.StaticFiles;

namespace StreamActions.Web.Endpoints;

/// <summary>
/// Maps read-only <c>/_content/&lt;PluginAssembly&gt;/</c> static asset endpoints for external plugins with path-traversal protection.
/// </summary>
public static class PluginStaticAssetsEndpointExtensions
{
    /// <summary>
    /// Shared MIME content-type provider for plugin static files.
    /// </summary>
    private static readonly FileExtensionContentTypeProvider _contentTypeProvider = new();

    /// <summary>
    /// Shared invalid filename characters array used when validating relative asset path segments.
    /// </summary>
    private static readonly char[] _invalidFileNameChars = Path.GetInvalidFileNameChars();

    /// <summary>
    /// Maps read-only (<c>GET</c> and <c>HEAD</c>) static asset serving under <c>/_content/{pluginAssembly}/{**assetPath}</c>
    /// backed by <c>{pluginsDirectory}/{pluginAssembly}/wwwroot/</c>.
    /// </summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <param name="pluginsDirectory">The host plugins root directory.</param>
    /// <returns>The updated <see cref="IEndpointRouteBuilder"/>.</returns>
    public static IEndpointRouteBuilder MapPluginStaticAssets(
        this IEndpointRouteBuilder endpoints,
        string pluginsDirectory)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginsDirectory);

        return MapPluginStaticAssets(endpoints, pluginsDirectory, pluginAssetRoots: null);
    }

    /// <summary>
    /// Maps read-only (<c>GET</c> and <c>HEAD</c>) static asset serving under <c>/_content/{pluginAssembly}/{**assetPath}</c>
    /// using an explicit allowlist of plugin assembly names to <c>wwwroot</c> directory paths.
    /// </summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <param name="pluginAssetRoots">A mapping from plugin assembly name to its <c>wwwroot</c> directory.</param>
    /// <returns>The updated <see cref="IEndpointRouteBuilder"/>.</returns>
    public static IEndpointRouteBuilder MapPluginStaticAssets(
        this IEndpointRouteBuilder endpoints,
        IReadOnlyDictionary<string, string> pluginAssetRoots)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(pluginAssetRoots);

        return MapPluginStaticAssets(endpoints, pluginsDirectory: null, pluginAssetRoots);
    }

    /// <summary>
    /// Maps read-only (<c>GET</c> and <c>HEAD</c>) static asset serving under <c>/_content/{pluginAssembly}/{**assetPath}</c>,
    /// resolving explicit assembly-name <c>wwwroot</c> mappings first and falling back to <paramref name="pluginsDirectory"/>.
    /// </summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <param name="pluginsDirectory">The optional host plugins root directory.</param>
    /// <param name="pluginAssetRoots">Optional mapping from plugin assembly name to its <c>wwwroot</c> directory.</param>
    /// <returns>The updated <see cref="IEndpointRouteBuilder"/>.</returns>
    public static IEndpointRouteBuilder MapPluginStaticAssets(
        this IEndpointRouteBuilder endpoints,
        string? pluginsDirectory,
        IReadOnlyDictionary<string, string>? pluginAssetRoots)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        string? canonicalPluginsRoot = string.IsNullOrWhiteSpace(pluginsDirectory)
            ? null
            : Path.GetFullPath(pluginsDirectory.Trim())
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        Dictionary<string, string> normalizedRoots = new(StringComparer.OrdinalIgnoreCase);
        if (pluginAssetRoots is not null)
        {
            foreach (KeyValuePair<string, string> entry in pluginAssetRoots)
            {
                if (!string.IsNullOrWhiteSpace(entry.Key) && !string.IsNullOrWhiteSpace(entry.Value))
                {
                    normalizedRoots[entry.Key.Trim()] = Path.GetFullPath(entry.Value.Trim())
                        .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                }
            }
        }

        return MapCore(endpoints, pluginAssembly => normalizedRoots.TryGetValue(pluginAssembly, out string? explicitRoot) && Directory.Exists(explicitRoot)
                ? explicitRoot
                : canonicalPluginsRoot is not null
                ? ResolveFromPluginsDirectory(canonicalPluginsRoot, pluginAssembly)
                : null);
    }

    /// <summary>
    /// Resolves a plugin's <c>wwwroot</c> directory safely beneath <paramref name="canonicalPluginsRoot"/>.
    /// </summary>
    /// <param name="canonicalPluginsRoot">The canonical host plugins root directory.</param>
    /// <param name="pluginAssembly">The validated plugin assembly route segment.</param>
    /// <returns>The canonical <c>wwwroot</c> path if safe and present; otherwise, <see langword="null"/>.</returns>
    private static string? ResolveFromPluginsDirectory(string canonicalPluginsRoot, string pluginAssembly)
    {
        if (!Directory.Exists(canonicalPluginsRoot))
        {
            return null;
        }

        string pluginDir = Path.GetFullPath(Path.Combine(canonicalPluginsRoot, pluginAssembly));
        if (!IsPathWithinRoot(pluginDir, canonicalPluginsRoot, GetPathComparison()))
        {
            return null;
        }

        string wwwroot = Path.GetFullPath(Path.Combine(pluginDir, "wwwroot"));
        if (!IsPathWithinRoot(wwwroot, canonicalPluginsRoot, GetPathComparison()) || !Directory.Exists(wwwroot))
        {
            return null;
        }

        DirectoryInfo pluginDirInfo = new(pluginDir);
        if (!IsDirectoryLinkSafe(pluginDirInfo, canonicalPluginsRoot))
        {
            return null;
        }

        DirectoryInfo wwwrootInfo = new(wwwroot);
        return !IsDirectoryLinkSafe(wwwrootInfo, canonicalPluginsRoot) ? null : wwwroot;
    }

    /// <summary>
    /// Registers the <c>/_content/{pluginAssembly}/{**assetPath}</c> endpoint and enforces read-only and path-safety checks.
    /// </summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <param name="resolveWwwroot">Delegate resolving a validated plugin assembly name to its canonical <c>wwwroot</c> directory, or <see langword="null"/> if absent.</param>
    /// <returns>The updated <see cref="IEndpointRouteBuilder"/>.</returns>
    private static IEndpointRouteBuilder MapCore(
        IEndpointRouteBuilder endpoints,
        Func<string, string?> resolveWwwroot)
    {
        _ = endpoints.Map("/_content/{pluginAssembly}/{**assetPath}", async (HttpContext context, string? pluginAssembly, string? assetPath) =>
        {
            string? rawTarget = context.Features.Get<IHttpRequestFeature>()?.RawTarget;
            string? rawPath = StripQueryAndFragment(rawTarget);
            if (ContainsTraversalOrUnsafeEncoding(rawPath)
                || ContainsTraversalOrUnsafeEncoding(context.Request.Path.Value))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            if (!IsValidPluginAssembly(pluginAssembly)
                || string.IsNullOrWhiteSpace(assetPath)
                || ContainsTraversalOrUnsafeEncoding(assetPath))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method))
            {
                context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
                context.Response.Headers.Allow = "GET, HEAD";
                return;
            }

            string? wwwroot = resolveWwwroot(pluginAssembly!);
            if (string.IsNullOrWhiteSpace(wwwroot))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            string canonicalRoot = Path.GetFullPath(wwwroot)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            string trimmedAssetPath = assetPath.TrimStart('/');
            if (string.IsNullOrWhiteSpace(trimmedAssetPath))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            string[] segments = trimmedAssetPath.Split('/');
            foreach (string segment in segments)
            {
                if (string.IsNullOrWhiteSpace(segment)
                    || string.Equals(segment, ".", StringComparison.Ordinal)
                    || string.Equals(segment, "..", StringComparison.Ordinal)
                    || segment.IndexOfAny(_invalidFileNameChars) >= 0)
                {
                    context.Response.StatusCode = StatusCodes.Status400BadRequest;
                    return;
                }
            }

            StringComparison pathComparison = GetPathComparison();
            string candidatePath = Path.GetFullPath(Path.Combine([canonicalRoot, .. segments]));
            if (!IsPathWithinRoot(candidatePath, canonicalRoot, pathComparison))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            string currentPath = canonicalRoot;
            for (int i = 0; i < segments.Length; i++)
            {
                currentPath = Path.Combine(currentPath, segments[i]);
                bool isLast = i == segments.Length - 1;
                FileSystemInfo entry = isLast ? new FileInfo(currentPath) : new DirectoryInfo(currentPath);
                if (!entry.Exists)
                {
                    context.Response.StatusCode = StatusCodes.Status404NotFound;
                    return;
                }

                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0 || entry.LinkTarget is not null)
                {
                    FileSystemInfo? resolvedTarget = entry.ResolveLinkTarget(returnFinalTarget: true);
                    if (resolvedTarget is null)
                    {
                        context.Response.StatusCode = StatusCodes.Status400BadRequest;
                        return;
                    }

                    string resolvedFullPath = Path.GetFullPath(resolvedTarget.FullName)
                        .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (!IsPathWithinRoot(resolvedFullPath, canonicalRoot, pathComparison))
                    {
                        context.Response.StatusCode = StatusCodes.Status400BadRequest;
                        return;
                    }
                }
            }

            FileInfo fileInfo = new(candidatePath);
            if (!fileInfo.Exists)
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            string contentType = _contentTypeProvider.TryGetContentType(candidatePath, out string? resolvedContentType)
                ? resolvedContentType
                : "application/octet-stream";

            context.Response.StatusCode = StatusCodes.Status200OK;
            context.Response.ContentType = contentType;
            context.Response.Headers.XContentTypeOptions = "nosniff";
            context.Response.ContentLength = fileInfo.Length;

            if (HttpMethods.IsHead(context.Request.Method))
            {
                return;
            }

            await context.Response.SendFileAsync(candidatePath, context.RequestAborted).ConfigureAwait(false);
        });

        return endpoints;
    }

    /// <summary>
    /// Removes query string and fragment components from a raw request target.
    /// </summary>
    /// <param name="rawTarget">The raw request target string.</param>
    /// <returns>The path portion before any query string or fragment.</returns>
    private static string? StripQueryAndFragment(string? rawTarget)
    {
        if (string.IsNullOrEmpty(rawTarget))
        {
            return rawTarget;
        }

        int cutIndex = rawTarget.IndexOfAny(['?', '#']);
        return cutIndex >= 0 ? rawTarget[..cutIndex] : rawTarget;
    }

    /// <summary>
    /// Checks whether <paramref name="value"/> contains traversal segments, encoded separators, backslashes, or null bytes.
    /// </summary>
    /// <param name="value">The raw or decoded path string to inspect.</param>
    /// <returns><see langword="true"/> if unsafe sequences are detected; otherwise <see langword="false"/>.</returns>
    private static bool ContainsTraversalOrUnsafeEncoding(string? value) => !string.IsNullOrEmpty(value) && (value.Contains("..", StringComparison.Ordinal)
            || value.Contains("%2e%2e", StringComparison.OrdinalIgnoreCase)
            || value.Contains("%2f", StringComparison.OrdinalIgnoreCase)
            || value.Contains("%5c", StringComparison.OrdinalIgnoreCase)
            || value.Contains('\\', StringComparison.Ordinal)
            || value.Contains('\0', StringComparison.Ordinal)
            || value.Contains("%00", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Validates that <paramref name="pluginAssembly"/> contains only safe assembly-name characters.
    /// </summary>
    /// <param name="pluginAssembly">The candidate plugin assembly route segment.</param>
    /// <returns><see langword="true"/> when valid; otherwise <see langword="false"/>.</returns>
    private static bool IsValidPluginAssembly(string? pluginAssembly)
    {
        if (string.IsNullOrWhiteSpace(pluginAssembly) || pluginAssembly.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }

        foreach (char c in pluginAssembly)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('.' or '-' or '_'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Verifies that a directory is not a symlink or reparse point escaping <paramref name="boundaryRoot"/>.
    /// </summary>
    /// <param name="directory">The directory to verify.</param>
    /// <param name="boundaryRoot">The canonical boundary root directory.</param>
    /// <returns><see langword="true"/> if safe; otherwise <see langword="false"/>.</returns>
    private static bool IsDirectoryLinkSafe(DirectoryInfo directory, string boundaryRoot)
    {
        if ((directory.Attributes & FileAttributes.ReparsePoint) == 0 && directory.LinkTarget is null)
        {
            return true;
        }

        FileSystemInfo? target = directory.ResolveLinkTarget(returnFinalTarget: true);
        if (target is null)
        {
            return false;
        }

        string resolvedFullPath = Path.GetFullPath(target.FullName)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return IsPathWithinRoot(resolvedFullPath, boundaryRoot, GetPathComparison());
    }

    /// <summary>
    /// Checks whether <paramref name="candidatePath"/> resides strictly inside <paramref name="canonicalRoot"/>.
    /// </summary>
    /// <param name="candidatePath">The canonical candidate path.</param>
    /// <param name="canonicalRoot">The canonical root directory path without trailing separator.</param>
    /// <param name="comparison">The platform-appropriate path string comparison.</param>
    /// <returns><see langword="true"/> if inside the root boundary; otherwise <see langword="false"/>.</returns>
    private static bool IsPathWithinRoot(string candidatePath, string canonicalRoot, StringComparison comparison) =>
        candidatePath.StartsWith(canonicalRoot + Path.DirectorySeparatorChar, comparison);

    /// <summary>
    /// Returns the filesystem-appropriate path comparison for the host operating system.
    /// </summary>
    /// <returns><see cref="StringComparison.OrdinalIgnoreCase"/> on Windows; otherwise <see cref="StringComparison.Ordinal"/>.</returns>
    private static StringComparison GetPathComparison() =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
}
