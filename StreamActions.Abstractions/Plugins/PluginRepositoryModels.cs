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

using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Abstractions.Plugins;

/// <summary>
/// Represents a configured remote plugin repository feed source.
/// </summary>
/// <param name="Id">The unique repository source identifier.</param>
/// <param name="Name">The human-readable display name of the repository.</param>
/// <param name="IndexUrl">The HTTPS URL of the repository's JSON catalog index.</param>
/// <param name="IsEnabled">Whether this repository is included in catalog queries and update scans.</param>
/// <param name="IsBuiltIn">Whether this repository is a default host-registered repository.</param>
/// <param name="ETag">The last observed HTTP <c>ETag</c> for conditional index fetches.</param>
/// <param name="LastFetchedAtUtc">The optional UTC timestamp of the most recent successful fetch.</param>
[SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "Repository IndexUrl is persisted and serialized as a nullable-safe string prior to SafeExternalHttpClient validation.")]
[SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "Repository IndexUrl is persisted and serialized as a nullable-safe string prior to SafeExternalHttpClient validation.")]
public sealed record PluginRepositorySource(
    string Id,
    string Name,
    string IndexUrl,
    bool IsEnabled = true,
    bool IsBuiltIn = false,
    string? ETag = null,
    DateTimeOffset? LastFetchedAtUtc = null);

/// <summary>
/// Represents a single publishable version entry for a plugin in a repository catalog index.
/// </summary>
/// <param name="Version">The semantic version string of this release.</param>
/// <param name="PluginApiVersion">The targeted StreamActions plugin SDK semantic version.</param>
/// <param name="DownloadUrl">The URL of the <c>.saplugin</c> archive.</param>
/// <param name="SignatureUrl">The optional URL of the detached <c>.sig.json</c> signature envelope.</param>
/// <param name="Sha256">The optional expected lowercase SHA-256 hex digest of the archive.</param>
/// <param name="MinHostVersion">The optional minimum host semantic version required by this release.</param>
/// <param name="PublishedAtUtc">The optional UTC publication timestamp.</param>
/// <param name="ReleaseNotesUrl">The optional URL of release notes for this version.</param>
/// <param name="PackageSizeBytes">The optional expected archive size in bytes.</param>
[SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "Repository feed URLs are serialized as strings and validated by SafeExternalHttpClient.")]
[SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "Repository feed URLs are serialized as strings and validated by SafeExternalHttpClient.")]
public sealed record PluginRepositoryVersionEntry(
    string Version,
    string PluginApiVersion,
    string DownloadUrl,
    string? SignatureUrl = null,
    string? Sha256 = null,
    string? MinHostVersion = null,
    DateTimeOffset? PublishedAtUtc = null,
    string? ReleaseNotesUrl = null,
    long? PackageSizeBytes = null);

/// <summary>
/// Represents a plugin catalog entry in a <see cref="PluginRepositoryIndex"/>.
/// </summary>
/// <param name="Id">The unique lowercase plugin slug identifier.</param>
/// <param name="Name">The human-readable plugin display name.</param>
/// <param name="Description">An optional plugin description.</param>
/// <param name="Author">The optional author or publisher name.</param>
/// <param name="HomepageUrl">The optional project homepage URL.</param>
/// <param name="RepositoryUrl">The optional source code repository URL.</param>
/// <param name="License">The optional SPDX license identifier.</param>
/// <param name="Versions">The available release versions for this plugin.</param>
[SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "Catalog URLs are serialized as strings.")]
[SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "Catalog URLs are serialized as strings.")]
public sealed record PluginRepositoryPackageEntry(
    string Id,
    string Name,
    string? Description = null,
    string? Author = null,
    string? HomepageUrl = null,
    string? RepositoryUrl = null,
    string? License = null,
    IReadOnlyList<PluginRepositoryVersionEntry>? Versions = null);

/// <summary>
/// Represents a remote plugin repository catalog index document.
/// </summary>
/// <param name="SchemaVersion">The catalog schema version.</param>
/// <param name="RepositoryId">The unique repository identifier.</param>
/// <param name="Name">The human-readable repository name.</param>
/// <param name="GeneratedAtUtc">The UTC timestamp when the index was generated.</param>
/// <param name="Packages">The plugin packages published in this repository.</param>
public sealed record PluginRepositoryIndex(
    int SchemaVersion,
    string RepositoryId,
    string Name,
    DateTimeOffset GeneratedAtUtc,
    IReadOnlyList<PluginRepositoryPackageEntry> Packages);

/// <summary>
/// Categorizes pending restart-applied operations staged for a plugin package.
/// </summary>
public enum StagedPluginOperation
{
    /// <summary>
    /// No pending staged operation.
    /// </summary>
    None = 0,

    /// <summary>
    /// A new plugin package is staged for installation on next host startup.
    /// </summary>
    Install = 1,

    /// <summary>
    /// A newer version of an existing plugin is staged to replace the current package on next host startup.
    /// </summary>
    Update = 2,

    /// <summary>
    /// An installed external plugin is staged for removal on next host startup.
    /// </summary>
    Uninstall = 3,
}

/// <summary>
/// Describes an installed or staged StreamActions plugin and its current lifecycle status.
/// </summary>
/// <param name="Id">The unique plugin identifier.</param>
/// <param name="Name">The human-readable plugin display name.</param>
/// <param name="Version">The currently installed version string (or staged version if pending initial install).</param>
/// <param name="PluginApiVersion">The targeted plugin SDK version string.</param>
/// <param name="IsBuiltIn">Whether the plugin is a built-in first-party plugin.</param>
/// <param name="IsEnabled">Whether the plugin is currently enabled.</param>
/// <param name="IsUnsigned">Whether the plugin package is unsigned.</param>
/// <param name="PublisherKeyId">The optional trusted publisher key identifier.</param>
/// <param name="Description">An optional plugin description.</param>
/// <param name="Author">The optional plugin author or publisher.</param>
/// <param name="PendingOperation">Any staged operation awaiting host restart.</param>
/// <param name="PendingVersion">The target version for a staged install or update, if applicable.</param>
/// <param name="InstallPath">The optional filesystem directory where the plugin is installed.</param>
/// <param name="IsLoaded">Whether the plugin is currently loaded into the running host.</param>
/// <param name="UsedClassicalFallback">Whether signature verification fell back to a classical signature algorithm.</param>
/// <param name="VerifiedAlgorithm">The cryptographic signature algorithm that verified the plugin package, if signed.</param>
/// <param name="Sha256">The lowercase hexadecimal SHA-256 digest of the plugin package or entry assembly, if available.</param>
/// <param name="LoadError">The diagnostic error message if the plugin failed verification or loading at startup.</param>
public sealed record InstalledPluginInfo(
    string Id,
    string Name,
    string Version,
    string PluginApiVersion,
    bool IsBuiltIn,
    bool IsEnabled,
    bool IsUnsigned,
    string? PublisherKeyId = null,
    string? Description = null,
    string? Author = null,
    StagedPluginOperation PendingOperation = StagedPluginOperation.None,
    string? PendingVersion = null,
    string? InstallPath = null,
    bool IsLoaded = false,
    bool UsedClassicalFallback = false,
    string? VerifiedAlgorithm = null,
    string? Sha256 = null,
    string? LoadError = null);
