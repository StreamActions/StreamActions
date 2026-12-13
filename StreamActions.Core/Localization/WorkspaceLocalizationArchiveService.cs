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

using StreamActions.Core.Templates;
using StreamActions.Core.Workspaces;
using System.Formats.Tar;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace StreamActions.Core.Localization;

/// <summary>
/// Exports and imports workspace localization overrides as flat <c>.i18n.json</c> files and PR-ready
/// <c>.zip</c> / <c>.tar.gz</c> archives with strict path-traversal, bounded-decompression, and template AST guards.
/// </summary>
public sealed partial class WorkspaceLocalizationArchiveService : IWorkspaceLocalizationArchiveService
{
    /// <summary>
    /// Maximum allowed uncompressed size per individual archive entry (512 KiB).
    /// </summary>
    public const int MaxArchiveEntryBytes = 512 * 1024;

    /// <summary>
    /// Maximum allowed total uncompressed bytes across an entire archive or flat JSON import (4 MiB).
    /// </summary>
    public const int MaxArchiveTotalBytes = 4 * 1024 * 1024;

    /// <summary>
    /// Logical table name in <see cref="IWorkspaceKeyValueStore"/> storing workspace localization overrides.
    /// </summary>
    private const string _i18nTableName = StreamActionsLocalizer._i18nTableName;

    /// <summary>
    /// Section name in <see cref="IWorkspaceKeyValueStore"/> storing command trigger overrides.
    /// </summary>
    private const string _commandsSectionName = StreamActionsLocalizer._commandsOverrideSection;

    /// <summary>
    /// Indented JSON writer options for human-editable exports and PR-ready locale files.
    /// </summary>
    private static readonly JsonSerializerOptions _prettyJsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    /// <summary>
    /// The localization service used for command trigger persistence and cache invalidation.
    /// </summary>
    private readonly IStreamActionsLocalizer _localizer;

    /// <summary>
    /// The catalog explorer providing base modules, strings, and commands across host and plugin assemblies.
    /// </summary>
    private readonly ILocalizationCatalogExplorer _catalogExplorer;

    /// <summary>
    /// The workspace key-value store backing <c>i18n</c> overrides.
    /// </summary>
    private readonly IWorkspaceKeyValueStore _keyValueStore;

    /// <summary>
    /// Optional workspace key-value explorer used to enumerate existing overrides during export.
    /// </summary>
    private readonly IWorkspaceKeyValueExplorer? _keyValueExplorer;

    /// <summary>
    /// Initializes a new instance of the <see cref="WorkspaceLocalizationArchiveService"/> class.
    /// </summary>
    /// <param name="localizer">The StreamActions localizer service.</param>
    /// <param name="catalogExplorer">The localization catalog explorer.</param>
    /// <param name="keyValueStore">The workspace key-value store.</param>
    /// <param name="keyValueExplorer">Optional workspace key-value explorer for listing persisted overrides.</param>
    public WorkspaceLocalizationArchiveService(
        IStreamActionsLocalizer localizer,
        ILocalizationCatalogExplorer catalogExplorer,
        IWorkspaceKeyValueStore keyValueStore,
        IWorkspaceKeyValueExplorer? keyValueExplorer = null)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(catalogExplorer);
        ArgumentNullException.ThrowIfNull(keyValueStore);

        this._localizer = localizer;
        this._catalogExplorer = catalogExplorer;
        this._keyValueStore = keyValueStore;
        this._keyValueExplorer = keyValueExplorer;
    }

    /// <inheritdoc/>
    public async ValueTask<byte[]> ExportFlatJsonAsync(
        Guid workspaceId,
        string culture,
        CancellationToken cancellationToken = default)
    {
        ValidateWorkspaceId(workspaceId);
        string normalizedCulture = ValidateCultureName(culture);

        WorkspaceI18nSnapshot snapshot = await this.BuildEffectiveWorkspaceSnapshotAsync(
            workspaceId,
            normalizedCulture,
            cancellationToken).ConfigureAwait(false);

        SortedDictionary<string, string> flatStrings = new(StringComparer.OrdinalIgnoreCase);
        foreach ((string module, SortedDictionary<string, string> moduleStrings) in snapshot.StringsByModule)
        {
            foreach ((string key, string value) in moduleStrings)
            {
                flatStrings[$"{module}:{key}"] = value;
            }
        }

        SortedDictionary<string, IReadOnlyList<string>> flatCommands = new(StringComparer.OrdinalIgnoreCase);
        foreach ((string commandId, EffectiveCommandEntry command) in snapshot.CommandsById)
        {
            flatCommands[commandId] = command.Triggers;
        }

        FlatLocalizationDocument payload = new(1, normalizedCulture, flatStrings, flatCommands);
        return JsonSerializer.SerializeToUtf8Bytes(payload, _prettyJsonOptions);
    }

    /// <inheritdoc/>
    public async ValueTask<LocalizationImportResult> ImportFlatJsonAsync(
        Guid workspaceId,
        Stream source,
        CancellationToken cancellationToken = default)
    {
        ValidateWorkspaceId(workspaceId);
        ArgumentNullException.ThrowIfNull(source);

        long totalBytes = 0;
        byte[] rawBytes = await ReadBoundedStreamAsync(
            source,
            MaxArchiveTotalBytes,
            MaxArchiveTotalBytes,
            totalBytes,
            "flat .i18n.json",
            cancellationToken).ConfigureAwait(false);

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(rawBytes);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Invalid JSON in .i18n.json localization import.", ex);
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidDataException("Root of .i18n.json localization import must be a JSON object.");
            }

            List<(string Module, string Key, string Value)> pendingStrings = [];
            List<(string CommandId, IReadOnlyList<string> Triggers)> pendingCommands = [];
            List<string> warnings = [];

            if (document.RootElement.TryGetProperty("strings", out JsonElement stringsElement))
            {
                if (stringsElement.ValueKind != JsonValueKind.Object)
                {
                    throw new InvalidDataException("The 'strings' property in .i18n.json must be a JSON object.");
                }

                foreach (JsonProperty entry in stringsElement.EnumerateObject())
                {
                    int colonIndex = entry.Name.IndexOf(':', StringComparison.Ordinal);
                    if ((colonIndex <= 0) || (colonIndex >= entry.Name.Length - 1))
                    {
                        warnings.Add($"Skipped invalid localization key '{entry.Name}' (expected 'module:key').");
                        continue;
                    }

                    string module = entry.Name[..colonIndex].Trim();
                    string key = entry.Name[(colonIndex + 1)..].Trim();
                    if (!IsValidModuleSegment(module) || string.IsNullOrWhiteSpace(key))
                    {
                        warnings.Add($"Skipped invalid module or key in '{entry.Name}'.");
                        continue;
                    }

                    if (entry.Value.ValueKind != JsonValueKind.String)
                    {
                        warnings.Add($"Skipped non-string localization value for '{entry.Name}'.");
                        continue;
                    }

                    string value = entry.Value.GetString() ?? string.Empty;
                    ValidateTemplateSyntax(module, key, value);
                    pendingStrings.Add((module, key, value));
                }
            }

            if (document.RootElement.TryGetProperty("commands", out JsonElement commandsElement))
            {
                if (commandsElement.ValueKind != JsonValueKind.Object)
                {
                    throw new InvalidDataException("The 'commands' property in .i18n.json must be a JSON object.");
                }

                foreach (JsonProperty commandProp in commandsElement.EnumerateObject())
                {
                    string commandId = commandProp.Name.Trim();
                    if (string.IsNullOrWhiteSpace(commandId))
                    {
                        continue;
                    }

                    List<string>? triggers = ExtractCommandTriggers(commandProp.Value);
                    if (triggers is null)
                    {
                        warnings.Add($"Skipped malformed command triggers for '{commandId}'.");
                        continue;
                    }

                    pendingCommands.Add((commandId, triggers));
                }
            }

            return await this.ApplyValidatedImportAsync(
                workspaceId,
                pendingStrings,
                pendingCommands,
                warnings,
                cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<byte[]> ExportArchiveAsync(
        Guid workspaceId,
        string culture,
        LocalizationArchiveFormat format,
        CancellationToken cancellationToken = default)
    {
        ValidateWorkspaceId(workspaceId);
        string normalizedCulture = ValidateCultureName(culture);

        WorkspaceI18nSnapshot snapshot = await this.BuildEffectiveWorkspaceSnapshotAsync(
            workspaceId,
            normalizedCulture,
            cancellationToken).ConfigureAwait(false);

        List<(string EntryPath, byte[] JsonBytes)> entries = [];
        foreach (string module in snapshot.OrderedModules)
        {
            SortedDictionary<string, string> moduleStrings = snapshot.StringsByModule.TryGetValue(module, out SortedDictionary<string, string>? foundStrings)
                ? foundStrings
                : new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            List<EffectiveCommandEntry> moduleCommands = [.. snapshot.CommandsById.Values
                .Where(c => string.Equals(c.Module, module, StringComparison.OrdinalIgnoreCase))
                .OrderBy(static c => c.CommandId, StringComparer.OrdinalIgnoreCase)];

            JsonObject rootObject = UnflattenModuleJson(moduleStrings, moduleCommands);
            byte[] jsonBytes = JsonSerializer.SerializeToUtf8Bytes(rootObject, _prettyJsonOptions);
            entries.Add(($"locales/{normalizedCulture}/{module}.json", jsonBytes));
        }

        using MemoryStream outputStream = new();
        switch (format)
        {
            case LocalizationArchiveFormat.Zip:
                using (ZipArchive zip = new(outputStream, ZipArchiveMode.Create, leaveOpen: true))
                {
                    foreach ((string entryPath, byte[] jsonBytes) in entries)
                    {
                        ZipArchiveEntry zipEntry = zip.CreateEntry(entryPath, CompressionLevel.Optimal);
                        Stream entryStream = await zipEntry.OpenAsync(cancellationToken).ConfigureAwait(false);
                        await using (entryStream.ConfigureAwait(false))
                        {
                            await entryStream.WriteAsync(jsonBytes, cancellationToken).ConfigureAwait(false);
                        }
                    }
                }

                break;

            case LocalizationArchiveFormat.TarGz:
                GZipStream gzipStream = new(outputStream, CompressionLevel.Optimal, leaveOpen: true);
                await using (gzipStream.ConfigureAwait(false))
                {
                    TarWriter tarWriter = new(gzipStream, TarEntryFormat.Pax, leaveOpen: true);
                    await using (tarWriter.ConfigureAwait(false))
                    {
                        foreach ((string entryPath, byte[] jsonBytes) in entries)
                        {
                            using MemoryStream dataStream = new(jsonBytes, writable: false);
                            PaxTarEntry tarEntry = new(TarEntryType.RegularFile, entryPath)
                            {
                                DataStream = dataStream,
                            };

                            await tarWriter.WriteEntryAsync(tarEntry, cancellationToken).ConfigureAwait(false);
                        }
                    }
                }

                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(format), format, "Unsupported localization archive format.");
        }

        return outputStream.ToArray();
    }

    /// <inheritdoc/>
    public async ValueTask<LocalizationImportResult> ImportArchiveAsync(
        Guid workspaceId,
        Stream source,
        LocalizationArchiveFormat format,
        CancellationToken cancellationToken = default)
    {
        ValidateWorkspaceId(workspaceId);
        ArgumentNullException.ThrowIfNull(source);

        List<(string Culture, string Module, byte[] Payload)> parsedEntries = format switch
        {
            LocalizationArchiveFormat.Zip => await ReadZipEntriesAsync(source, cancellationToken).ConfigureAwait(false),
            LocalizationArchiveFormat.TarGz => await ReadTarGzEntriesAsync(source, cancellationToken).ConfigureAwait(false),
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Unsupported localization archive format."),
        };

        List<(string Module, string Key, string Value)> pendingStrings = [];
        List<(string CommandId, IReadOnlyList<string> Triggers)> pendingCommands = [];
        List<string> warnings = [];

        foreach ((_, string module, byte[] payload) in parsedEntries)
        {
            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(payload);
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException($"Invalid JSON inside localization module '{module}.json'.", ex);
            }

            using (document)
            {
                if (document.RootElement.ValueKind != JsonValueKind.Object)
                {
                    throw new InvalidDataException($"Localization module '{module}.json' root must be a JSON object.");
                }

                Dictionary<string, string> flattened = new(StringComparer.OrdinalIgnoreCase);
                FlattenJsonObject(document.RootElement, string.Empty, flattened, isRoot: true);

                foreach ((string key, string value) in flattened)
                {
                    ValidateTemplateSyntax(module, key, value);
                    pendingStrings.Add((module, key, value));
                }

                if (document.RootElement.TryGetProperty(_commandsSectionName, out JsonElement commandsElement))
                {
                    if (commandsElement.ValueKind != JsonValueKind.Object)
                    {
                        warnings.Add($"Ignored non-object 'commands' section in '{module}.json'.");
                    }
                    else
                    {
                        foreach (JsonProperty commandProp in commandsElement.EnumerateObject())
                        {
                            string commandId = commandProp.Name.Trim();
                            if (string.IsNullOrWhiteSpace(commandId))
                            {
                                continue;
                            }

                            List<string>? triggers = ExtractCommandTriggers(commandProp.Value);
                            if (triggers is null)
                            {
                                warnings.Add($"Ignored malformed triggers for command '{commandId}' in '{module}.json'.");
                                continue;
                            }

                            pendingCommands.Add((commandId, triggers));
                        }
                    }
                }
            }
        }

        return await this.ApplyValidatedImportAsync(
            workspaceId,
            pendingStrings,
            pendingCommands,
            warnings,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads and validates all entries from a <c>.zip</c> localization archive within per-entry and total decompression caps.
    /// </summary>
    /// <param name="source">The readable zip stream.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The validated entry payloads.</returns>
    private static async ValueTask<List<(string Culture, string Module, byte[] Payload)>> ReadZipEntriesAsync(
        Stream source,
        CancellationToken cancellationToken)
    {
        List<(string Culture, string Module, byte[] Payload)> entries = [];
        long totalBytesRead = 0;

        ZipArchive archive;
        try
        {
            archive = new ZipArchive(source, ZipArchiveMode.Read, leaveOpen: true);
        }
        catch (InvalidDataException)
        {
            throw;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            throw new InvalidDataException("Invalid or unreadable ZIP localization archive.", ex);
        }

        using (archive)
        {
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();

                uint unixFileType = ((uint)entry.ExternalAttributes >> 16) & 0xF000u;
                if (unixFileType == 0xA000u)
                {
                    throw new InvalidDataException($"Symbolic link entry '{entry.FullName}' is not permitted in localization archives.");
                }

                if (entry.FullName.EndsWith('/') && (entry.Length == 0))
                {
                    ValidateDirectoryEntryPath(entry.FullName);
                    continue;
                }

                (string culture, string module) = ValidateAndParseArchiveEntryPath(entry.FullName);
                Stream entryStream = await entry.OpenAsync(cancellationToken).ConfigureAwait(false);
                await using (entryStream.ConfigureAwait(false))
                {
                    byte[] payload = await ReadBoundedStreamAsync(
                        entryStream,
                        MaxArchiveEntryBytes,
                        MaxArchiveTotalBytes,
                        totalBytesRead,
                        entry.FullName,
                        cancellationToken).ConfigureAwait(false);
                    totalBytesRead += payload.Length;
                    entries.Add((culture, module, payload));
                }
            }
        }

        return entries;
    }

    /// <summary>
    /// Reads and validates all entries from a <c>.tar.gz</c> / <c>.tgz</c> localization archive within per-entry and total decompression caps.
    /// </summary>
    /// <param name="source">The readable GZip tar stream.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The validated entry payloads.</returns>
    private static async ValueTask<List<(string Culture, string Module, byte[] Payload)>> ReadTarGzEntriesAsync(
        Stream source,
        CancellationToken cancellationToken)
    {
        List<(string Culture, string Module, byte[] Payload)> entries = [];
        long totalBytesRead = 0;

        GZipStream gzipStream = new(source, CompressionMode.Decompress, leaveOpen: true);
        await using (gzipStream.ConfigureAwait(false))
        {
            TarReader reader = new(gzipStream, leaveOpen: false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.GetNextEntryAsync(copyData: false, cancellationToken).ConfigureAwait(false) is TarEntry entry)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (entry.EntryType == TarEntryType.Directory)
                    {
                        ValidateDirectoryEntryPath(entry.Name);
                        continue;
                    }

                    if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile))
                    {
                        throw new InvalidDataException($"Unsupported tar entry type '{entry.EntryType}' for '{entry.Name}'; symbolic and hard links are forbidden.");
                    }

                    (string culture, string module) = ValidateAndParseArchiveEntryPath(entry.Name);
                    if (entry.DataStream is null)
                    {
                        entries.Add((culture, module, []));
                        continue;
                    }

                    byte[] payload = await ReadBoundedStreamAsync(
                        entry.DataStream,
                        MaxArchiveEntryBytes,
                        MaxArchiveTotalBytes,
                        totalBytesRead,
                        entry.Name,
                        cancellationToken).ConfigureAwait(false);
                    totalBytesRead += payload.Length;
                    entries.Add((culture, module, payload));
                }
            }
        }

        return entries;
    }

    /// <summary>
    /// Reads a stream into memory while enforcing per-entry and cumulative total byte ceilings.
    /// </summary>
    /// <param name="stream">The stream to read.</param>
    /// <param name="maxEntryBytes">Maximum bytes allowed for this single entry.</param>
    /// <param name="maxTotalBytes">Maximum cumulative bytes allowed across the archive.</param>
    /// <param name="bytesReadSoFar">Cumulative bytes already read from preceding entries.</param>
    /// <param name="entryName">Entry label for error diagnostics.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The buffered entry bytes.</returns>
    private static async ValueTask<byte[]> ReadBoundedStreamAsync(
        Stream stream,
        int maxEntryBytes,
        int maxTotalBytes,
        long bytesReadSoFar,
        string entryName,
        CancellationToken cancellationToken)
    {
        using MemoryStream bufferStream = new();
        byte[] chunk = new byte[16 * 1024];
        long entryBytes = 0;

        while (true)
        {
            int read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            entryBytes += read;
            if (entryBytes > maxEntryBytes)
            {
                throw new InvalidDataException($"Localization entry '{entryName}' exceeds the maximum allowed size of {maxEntryBytes} bytes.");
            }

            if ((bytesReadSoFar + entryBytes) > maxTotalBytes)
            {
                throw new InvalidDataException($"Localization import exceeds the maximum allowed total uncompressed size of {maxTotalBytes} bytes.");
            }

            await bufferStream.WriteAsync(chunk.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        return bufferStream.ToArray();
    }

    /// <summary>
    /// Validates a directory entry path inside an archive against traversal, drive letters, backslashes, and leading slashes.
    /// </summary>
    /// <param name="entryPath">The archive directory entry path.</param>
    private static void ValidateDirectoryEntryPath(string entryPath)
    {
        if (string.IsNullOrWhiteSpace(entryPath)
            || entryPath.StartsWith('/')
            || entryPath.Contains('\\', StringComparison.Ordinal)
            || entryPath.Contains('\0', StringComparison.Ordinal)
            || entryPath.Contains(':', StringComparison.Ordinal)
            || entryPath.Contains("..", StringComparison.Ordinal))
        {
            throw new InvalidDataException($"Unsafe directory path '{entryPath}' in localization archive.");
        }

        string trimmed = entryPath.TrimEnd('/');
        string[] segments = trimmed.Split('/');
        if ((segments.Length is < 1 or > 2) || !string.Equals(segments[0], "locales", StringComparison.Ordinal))
        {
            throw new InvalidDataException($"Unexpected directory '{entryPath}' in localization archive; only 'locales/{{culture}}/' is permitted.");
        }

        if ((segments.Length == 2) && !CultureCodeRegex().IsMatch(segments[1]))
        {
            throw new InvalidDataException($"Invalid culture directory '{segments[1]}' in localization archive.");
        }
    }

    /// <summary>
    /// Strictly validates an archive file entry path against <c>locales/{culture}/{module}.json</c>.
    /// </summary>
    /// <param name="entryPath">The raw archive entry path.</param>
    /// <returns>The validated <c>(Culture, Module)</c> pair.</returns>
    private static (string Culture, string Module) ValidateAndParseArchiveEntryPath(string entryPath)
    {
        if (string.IsNullOrWhiteSpace(entryPath)
            || entryPath.StartsWith('/')
            || entryPath.Contains('\\', StringComparison.Ordinal)
            || entryPath.Contains('\0', StringComparison.Ordinal)
            || entryPath.Contains(':', StringComparison.Ordinal)
            || entryPath.Contains("..", StringComparison.Ordinal))
        {
            throw new InvalidDataException($"Unsafe entry path '{entryPath}' in localization archive.");
        }

        string[] parts = entryPath.Split('/');
        if ((parts.Length != 3) || !string.Equals(parts[0], "locales", StringComparison.Ordinal))
        {
            throw new InvalidDataException($"Invalid entry path '{entryPath}'; expected 'locales/{{culture}}/{{module}}.json'.");
        }

        string culture = parts[1];
        if (!CultureCodeRegex().IsMatch(culture))
        {
            throw new InvalidDataException($"Invalid culture segment '{culture}' in entry '{entryPath}'.");
        }

        string fileName = parts[2];
        if (!fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || (fileName.Length <= ".json".Length))
        {
            throw new InvalidDataException($"Invalid catalog file name '{fileName}' in entry '{entryPath}'.");
        }

        string module = fileName[..^".json".Length];
        return !IsValidModuleSegment(module)
            ? throw new InvalidDataException($"Invalid module name '{module}' in entry '{entryPath}'.")
            : ((string Culture, string Module))(culture, module);
    }

    /// <summary>
    /// Validates a localization string template using <see cref="TemplateParser.Parse"/> and rejects syntax errors.
    /// </summary>
    /// <param name="module">The owning module name.</param>
    /// <param name="key">The dotted localization key.</param>
    /// <param name="value">The localized template value.</param>
    private static void ValidateTemplateSyntax(string module, string key, string value)
    {
        TemplateParseResult parseResult = TemplateParser.Parse(value);
        if (parseResult.HasErrors)
        {
            string message = parseResult.Diagnostics.Count > 0
                ? parseResult.Diagnostics[0].Message
                : "Malformed template syntax.";
            throw new InvalidDataException($"Invalid template syntax in '{module}:{key}': {message}");
        }
    }

    /// <summary>
    /// Validates that <paramref name="workspaceId"/> is non-empty.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    private static void ValidateWorkspaceId(Guid workspaceId)
    {
        if (workspaceId == Guid.Empty)
        {
            throw new ArgumentException("WorkspaceId must not be empty.", nameof(workspaceId));
        }
    }

    /// <summary>
    /// Validates and trims a BCP-47 culture code.
    /// </summary>
    /// <param name="culture">The culture code.</param>
    /// <returns>The trimmed validated culture code.</returns>
    private static string ValidateCultureName(string culture)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(culture);

        string trimmed = culture.Trim();
        return !CultureCodeRegex().IsMatch(trimmed)
            ? throw new ArgumentException($"Invalid BCP-47 culture code '{culture}'.", nameof(culture))
            : trimmed;
    }

    /// <summary>
    /// Checks whether a module segment matches safe identifier syntax without traversal sequences.
    /// </summary>
    /// <param name="module">The candidate module name.</param>
    /// <returns><see langword="true"/> if valid; otherwise, <see langword="false"/>.</returns>
    private static bool IsValidModuleSegment(string module) =>
        !string.IsNullOrWhiteSpace(module)
        && module is not "." and not ".."
        && !module.Contains("..", StringComparison.Ordinal)
        && ModuleNameRegex().IsMatch(module);

    /// <summary>
    /// Flattens a JSON object into dotted key-value string entries while skipping the top-level <c>commands</c> block.
    /// </summary>
    /// <param name="element">The JSON element to flatten.</param>
    /// <param name="prefix">The current dotted key prefix.</param>
    /// <param name="target">The destination dictionary.</param>
    /// <param name="isRoot">Whether <paramref name="element"/> is the catalog root object.</param>
    private static void FlattenJsonObject(
        JsonElement element,
        string prefix,
        Dictionary<string, string> target,
        bool isRoot)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (isRoot && string.Equals(property.Name, _commandsSectionName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string nextKey = string.IsNullOrEmpty(prefix)
                ? property.Name
                : $"{prefix}.{property.Name}";

            if (property.Value.ValueKind == JsonValueKind.Object)
            {
                FlattenJsonObject(property.Value, nextKey, target, isRoot: false);
            }
            else if (property.Value.ValueKind == JsonValueKind.String)
            {
                target[nextKey] = property.Value.GetString() ?? string.Empty;
            }
        }
    }

    /// <summary>
    /// Unflattens dotted localization keys and module commands into a hierarchical JSON object suitable for <c>locales/{culture}/{module}.json</c>.
    /// </summary>
    /// <param name="moduleStrings">The module's dotted key-value strings.</param>
    /// <param name="moduleCommands">The module's localized command definitions.</param>
    /// <returns>The constructed hierarchical <see cref="JsonObject"/>.</returns>
    private static JsonObject UnflattenModuleJson(
        SortedDictionary<string, string> moduleStrings,
        IReadOnlyList<EffectiveCommandEntry> moduleCommands)
    {
        JsonObject root = [];

        foreach ((string dottedKey, string value) in moduleStrings)
        {
            string[] segments = dottedKey.Split('.', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length == 0)
            {
                continue;
            }

            JsonObject current = root;
            for (int i = 0; i < segments.Length - 1; i++)
            {
                string segment = segments[i];
                if (current[segment] is JsonObject existingObject)
                {
                    current = existingObject;
                }
                else
                {
                    JsonObject child = [];
                    current[segment] = child;
                    current = child;
                }
            }

            current[segments[^1]] = JsonValue.Create(value);
        }

        if (moduleCommands.Count > 0)
        {
            JsonObject commandsNode = [];
            foreach (EffectiveCommandEntry command in moduleCommands)
            {
                JsonArray triggersArray = [];
                foreach (string trigger in command.Triggers)
                {
                    triggersArray.Add(JsonValue.Create(trigger));
                }

                JsonObject commandNode = new()
                {
                    ["triggers"] = triggersArray,
                };

                if (!string.IsNullOrWhiteSpace(command.Description))
                {
                    commandNode["description"] = JsonValue.Create(command.Description);
                }

                commandsNode[command.CommandId] = commandNode;
            }

            root[_commandsSectionName] = commandsNode;
        }

        return root;
    }

    /// <summary>
    /// Extracts a deduplicated list of trigger strings from either a JSON array or a <c>{ "triggers": [...] }</c> command object.
    /// </summary>
    /// <param name="element">The JSON element representing the command entry.</param>
    /// <returns>A deduplicated list of trigger strings, or <see langword="null"/> if malformed.</returns>
    private static List<string>? ExtractCommandTriggers(JsonElement element)
    {
        JsonElement arrayElement;
        if (element.ValueKind == JsonValueKind.Array)
        {
            arrayElement = element;
        }
        else if ((element.ValueKind == JsonValueKind.Object)
            && element.TryGetProperty("triggers", out JsonElement nestedTriggers)
            && (nestedTriggers.ValueKind == JsonValueKind.Array))
        {
            arrayElement = nestedTriggers;
        }
        else
        {
            return null;
        }

        List<string> triggers = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

        foreach (JsonElement item in arrayElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                continue;
            }

            string? raw = item.GetString();
            if (!string.IsNullOrWhiteSpace(raw))
            {
                string trimmed = raw.Trim();
                if (seen.Add(trimmed))
                {
                    triggers.Add(trimmed);
                }
            }
        }

        return triggers;
    }

    /// <summary>
    /// Builds the merged effective workspace snapshot across catalog defaults and persisted <c>i18n</c> overrides.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="culture">The normalized target culture code.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The merged <see cref="WorkspaceI18nSnapshot"/>.</returns>
    private async ValueTask<WorkspaceI18nSnapshot> BuildEffectiveWorkspaceSnapshotAsync(
        Guid workspaceId,
        string culture,
        CancellationToken cancellationToken)
    {
        List<string> orderedModules = [.. this._catalogExplorer.GetCatalogModules(culture)];
        HashSet<string> moduleSet = new(orderedModules, StringComparer.OrdinalIgnoreCase);
        Dictionary<string, SortedDictionary<string, string>> stringsByModule = new(StringComparer.OrdinalIgnoreCase);

        foreach (LocalizationCatalogStringEntry entry in this._catalogExplorer.GetCatalogStrings(culture))
        {
            if (!stringsByModule.TryGetValue(entry.Module, out SortedDictionary<string, string>? moduleMap))
            {
                moduleMap = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                stringsByModule[entry.Module] = moduleMap;
            }

            moduleMap[entry.Key] = entry.EffectiveCatalogValue;
        }

        Dictionary<string, EffectiveCommandEntry> commandsById = new(StringComparer.OrdinalIgnoreCase);
        foreach (LocalizedCommandDefinition catalogCommand in this._catalogExplorer.GetCatalogCommands(culture))
        {
            string owningModule = string.IsNullOrWhiteSpace(catalogCommand.Module) ? "core" : catalogCommand.Module;
            commandsById[catalogCommand.CommandId] = new(
                catalogCommand.CommandId,
                owningModule,
                catalogCommand.Description,
                catalogCommand.Triggers);
        }

        if (this._keyValueExplorer is not null)
        {
            IReadOnlyList<WorkspaceKeyValueItem> overrides = await this._keyValueExplorer
                .ListEntriesAsync(workspaceId, _i18nTableName, cancellationToken)
                .ConfigureAwait(false);

            foreach (WorkspaceKeyValueItem item in overrides)
            {
                if (string.Equals(item.Section, _commandsSectionName, StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        string[]? parsedTriggers = JsonSerializer.Deserialize<string[]>(item.Value);
                        if (parsedTriggers is not null)
                        {
                            commandsById[item.Variable] = commandsById.TryGetValue(item.Variable, out EffectiveCommandEntry? existingCmd)
                                ? (existingCmd with { Triggers = parsedTriggers })
                                : new(item.Variable, "core", null, parsedTriggers);
                        }
                    }
                    catch (JsonException)
                    {
                        // Ignore malformed override JSON during export.
                    }

                    continue;
                }

                if (IsValidModuleSegment(item.Section))
                {
                    if (moduleSet.Add(item.Section))
                    {
                        orderedModules.Add(item.Section);
                    }

                    if (!stringsByModule.TryGetValue(item.Section, out SortedDictionary<string, string>? moduleMap))
                    {
                        moduleMap = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        stringsByModule[item.Section] = moduleMap;
                    }

                    moduleMap[item.Variable] = item.Value;
                }
            }
        }

        return new(orderedModules, stringsByModule, commandsById);
    }

    /// <summary>
    /// Persists validated string and command trigger overrides and invalidates the workspace localization cache.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="pendingStrings">The validated string overrides to write.</param>
    /// <param name="pendingCommands">The validated command trigger overrides to write.</param>
    /// <param name="warnings">Non-fatal import warnings.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The summary <see cref="LocalizationImportResult"/>.</returns>
    private async ValueTask<LocalizationImportResult> ApplyValidatedImportAsync(
        Guid workspaceId,
        List<(string Module, string Key, string Value)> pendingStrings,
        List<(string CommandId, IReadOnlyList<string> Triggers)> pendingCommands,
        List<string> warnings,
        CancellationToken cancellationToken)
    {
        foreach ((string module, string key, string value) in pendingStrings)
        {
            await this._keyValueStore
                .SetAsync(workspaceId, _i18nTableName, module, key, value, cancellationToken)
                .ConfigureAwait(false);
        }

        foreach ((string commandId, IReadOnlyList<string> triggers) in pendingCommands)
        {
            await this._localizer
                .SetWorkspaceCommandTriggersAsync(workspaceId, commandId, triggers, cancellationToken)
                .ConfigureAwait(false);
        }

        await this._localizer.InvalidateWorkspaceCacheAsync(workspaceId, cancellationToken).ConfigureAwait(false);

        return new LocalizationImportResult(pendingStrings.Count, pendingCommands.Count, warnings);
    }

    /// <summary>
    /// Matches valid BCP-47 culture tags (for example <c>en-US</c>, <c>fr</c>, <c>es-419</c>, <c>zh-Hans</c>).
    /// </summary>
    /// <returns>The compiled culture tag regular expression.</returns>
    [GeneratedRegex("^[A-Za-z]{2,3}(?:-[A-Za-z0-9]{2,8}){0,3}$", RegexOptions.CultureInvariant)]
    private static partial Regex CultureCodeRegex();

    /// <summary>
    /// Matches safe localization catalog module names.
    /// </summary>
    /// <returns>The compiled module name regular expression.</returns>
    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex ModuleNameRegex();

    /// <summary>
    /// Flat JSON serialization container for <c>.i18n.json</c> workspace exports.
    /// </summary>
    /// <param name="FormatVersion">The flat export schema version.</param>
    /// <param name="Culture">The target BCP-47 culture code.</param>
    /// <param name="Strings">Qualified <c>module:key</c> string values.</param>
    /// <param name="Commands">Localized command trigger arrays keyed by command identifier.</param>
    private sealed record FlatLocalizationDocument(
        int FormatVersion,
        string Culture,
        SortedDictionary<string, string> Strings,
        SortedDictionary<string, IReadOnlyList<string>> Commands);

    /// <summary>
    /// Effective merged workspace localization data used for exporting flat or archive bundles.
    /// </summary>
    /// <param name="OrderedModules">Ordered list of discovered and overridden module names.</param>
    /// <param name="StringsByModule">Effective string maps keyed by module name.</param>
    /// <param name="CommandsById">Effective command entries keyed by command identifier.</param>
    private sealed record WorkspaceI18nSnapshot(
        IReadOnlyList<string> OrderedModules,
        Dictionary<string, SortedDictionary<string, string>> StringsByModule,
        Dictionary<string, EffectiveCommandEntry> CommandsById);

    /// <summary>
    /// Effective localized command entry combining module metadata and workspace trigger overrides.
    /// </summary>
    /// <param name="CommandId">The canonical command identifier.</param>
    /// <param name="Module">The owning catalog module name.</param>
    /// <param name="Description">The optional localized command description.</param>
    /// <param name="Triggers">The effective localized trigger list.</param>
    private sealed record EffectiveCommandEntry(
        string CommandId,
        string Module,
        string? Description,
        IReadOnlyList<string> Triggers);
}
