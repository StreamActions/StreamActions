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

namespace StreamActions.Core.Localization;

/// <summary>
/// Supported archive container formats for PR-ready <c>locales/{culture}/{module}.json</c> localization bundles.
/// </summary>
public enum LocalizationArchiveFormat
{
    /// <summary>
    /// Standard <c>.zip</c> archive.
    /// </summary>
    Zip = 0,

    /// <summary>
    /// GZip-compressed <c>.tar.gz</c> / <c>.tgz</c> POSIX archive.
    /// </summary>
    TarGz = 1,
}

/// <summary>
/// Summarizes the outcome of importing localization overrides into a workspace.
/// </summary>
/// <param name="ImportedStrings">The number of localized string overrides persisted.</param>
/// <param name="ImportedCommands">The number of localized command trigger overrides persisted.</param>
/// <param name="Warnings">Non-fatal diagnostic warnings encountered during import.</param>
public sealed record LocalizationImportResult(
    int ImportedStrings,
    int ImportedCommands,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Exports and imports workspace localization overrides as flat <c>.i18n.json</c> bundles or structured
/// PR-ready <c>.zip</c> / <c>.tar.gz</c> archives.
/// </summary>
public interface IWorkspaceLocalizationArchiveService
{
    /// <summary>
    /// Exports workspace localization strings and command triggers for <paramref name="culture"/> as a flat <c>.i18n.json</c> payload.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="culture">The target BCP-47 culture code.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The UTF-8 JSON bytes of the flat <c>.i18n.json</c> export.</returns>
    ValueTask<byte[]> ExportFlatJsonAsync(
        Guid workspaceId,
        string culture,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Imports workspace localization overrides from a flat <c>.i18n.json</c> stream after validating template AST syntax.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="source">The readable UTF-8 JSON stream.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="LocalizationImportResult"/> summarizing imported overrides and warnings.</returns>
    ValueTask<LocalizationImportResult> ImportFlatJsonAsync(
        Guid workspaceId,
        Stream source,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Exports a PR-ready localization archive containing unflattened <c>locales/{culture}/{module}.json</c> files.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="culture">The target BCP-47 culture code.</param>
    /// <param name="format">The archive container format (<see cref="LocalizationArchiveFormat.Zip"/> or <see cref="LocalizationArchiveFormat.TarGz"/>).</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The serialized archive bytes.</returns>
    ValueTask<byte[]> ExportArchiveAsync(
        Guid workspaceId,
        string culture,
        LocalizationArchiveFormat format,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Imports a structured <c>.zip</c> or <c>.tar.gz</c> archive of <c>locales/{culture}/{module}.json</c> files
    /// into workspace localization overrides with strict path-traversal, decompression-cap, and template AST validation.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="source">The readable archive stream.</param>
    /// <param name="format">The archive container format.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="LocalizationImportResult"/> summarizing imported overrides and warnings.</returns>
    ValueTask<LocalizationImportResult> ImportArchiveAsync(
        Guid workspaceId,
        Stream source,
        LocalizationArchiveFormat format,
        CancellationToken cancellationToken = default);
}
