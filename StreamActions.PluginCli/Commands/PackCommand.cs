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

using StreamActions.Core.Configuration;
using StreamActions.Core.Plugins;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace StreamActions.PluginCli.Commands;

/// <summary>
/// Implements the <c>pack</c> subcommand to validate plugin manifests/assemblies and build deterministic <c>.saplugin</c> archives.
/// </summary>
internal static class PackCommand
{
    /// <summary>
    /// Fixed UTC timestamp stamped onto every ZIP entry for byte-identical reproducible builds.
    /// </summary>
    private static readonly DateTimeOffset _deterministicEntryTimestamp = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// Shared JSON serializer options matching <see cref="PluginArchiveValidator"/> manifest parsing rules.
    /// </summary>
    private static readonly JsonSerializerOptions _manifestJsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        AllowTrailingCommas = false,
    };

    /// <summary>
    /// Executes the <c>pack</c> subcommand.
    /// </summary>
    /// <param name="args">Subcommand arguments.</param>
    /// <param name="stdout">Standard output writer.</param>
    /// <param name="stderr">Standard error writer.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>Exit code (<c>0</c> on success, non-zero on error).</returns>
    public static async Task<int> ExecuteAsync(
        string[] args,
        TextWriter stdout,
        TextWriter stderr,
        CancellationToken cancellationToken)
    {
        string? inputDir = null;
        string? outputPath = null;

        for (int i = 0; i < args.Length; i++)
        {
            string token = args[i];
            if (PluginCliApplication.IsHelpFlag(token))
            {
                await WriteHelpAsync(stdout).ConfigureAwait(false);
                return 0;
            }

            (string optionName, string? inlineValue) = PluginCliApplication.SplitOptionToken(token);
            switch (optionName)
            {
                case "--input":
                    {
                        if (!PluginCliApplication.TryConsumeOptionValue(args, ref i, "--input", inlineValue, out string value, out string error))
                        {
                            await stderr.WriteLineAsync($"Error: {error}").ConfigureAwait(false);
                            return 1;
                        }

                        inputDir = value.Trim();
                        break;
                    }

                case "--output":
                    {
                        if (!PluginCliApplication.TryConsumeOptionValue(args, ref i, "--output", inlineValue, out string value, out string error))
                        {
                            await stderr.WriteLineAsync($"Error: {error}").ConfigureAwait(false);
                            return 1;
                        }

                        outputPath = value.Trim();
                        break;
                    }

                default:
                    {
                        await stderr.WriteLineAsync($"Error: Unknown option '{optionName}' for 'pack'.").ConfigureAwait(false);
                        return 1;
                    }
            }
        }

        if (string.IsNullOrWhiteSpace(inputDir))
        {
            await stderr.WriteLineAsync("Error: Required option --input <dir> was not specified.").ConfigureAwait(false);
            return 1;
        }

        string resolvedInputDir = Path.GetFullPath(inputDir);
        if (!Directory.Exists(resolvedInputDir))
        {
            await stderr.WriteLineAsync($"Error: Input directory not found: '{resolvedInputDir}'.").ConfigureAwait(false);
            return 1;
        }

        string manifestPath = Path.Combine(resolvedInputDir, PluginArchiveValidator.PluginManifestFileName);
        if (!File.Exists(manifestPath))
        {
            await stderr.WriteLineAsync($"Error: Required manifest '{PluginArchiveValidator.PluginManifestFileName}' was not found in '{resolvedInputDir}'.").ConfigureAwait(false);
            return 1;
        }

        PluginPackageManifest? manifest;
        try
        {
            byte[] manifestBytes = await File.ReadAllBytesAsync(manifestPath, cancellationToken).ConfigureAwait(false);
            manifest = JsonSerializer.Deserialize<PluginPackageManifest>(manifestBytes, _manifestJsonOptions);
        }
        catch (JsonException ex)
        {
            await stderr.WriteLineAsync($"Error: Invalid plugin.json manifest: {ex.Message}").ConfigureAwait(false);
            return 1;
        }

        if (manifest is null)
        {
            await stderr.WriteLineAsync("Error: Manifest plugin.json deserialized to null.").ConfigureAwait(false);
            return 1;
        }

        if (!PluginArchiveValidator.IsValidPluginId(manifest.Id))
        {
            await stderr.WriteLineAsync($"Error: Manifest id '{manifest.Id}' must match ^[a-z0-9][a-z0-9._-]{{1,63}}$.").ConfigureAwait(false);
            return 1;
        }

        if (string.IsNullOrWhiteSpace(manifest.Name))
        {
            await stderr.WriteLineAsync("Error: Manifest name must not be empty.").ConfigureAwait(false);
            return 1;
        }

        if (!PluginArchiveValidator.TryParseSemVer(manifest.Version, out _))
        {
            await stderr.WriteLineAsync($"Error: Manifest version '{manifest.Version}' is not a valid SemVer version.").ConfigureAwait(false);
            return 1;
        }

        if (!PluginArchiveValidator.TryParseSemVer(manifest.PluginApiVersion, out Version? parsedApiVersion)
            || parsedApiVersion is null)
        {
            await stderr.WriteLineAsync($"Error: Manifest pluginApiVersion '{manifest.PluginApiVersion}' is not a valid SemVer version.").ConfigureAwait(false);
            return 1;
        }

        List<(string EntryName, string SourcePath)> archiveEntries =
        [
            (PluginArchiveValidator.PluginManifestFileName, manifestPath),
        ];

        string binDir = Path.Combine(resolvedInputDir, "bin");
        if (!Directory.Exists(binDir))
        {
            await stderr.WriteLineAsync($"Error: Required 'bin' directory was not found in '{resolvedInputDir}'.").ConfigureAwait(false);
            return 1;
        }

        if (!await CollectDirectoryEntriesAsync(resolvedInputDir, binDir, "bin", archiveEntries, stderr).ConfigureAwait(false))
        {
            return 1;
        }

        string wwwrootDir = Path.Combine(resolvedInputDir, "wwwroot");
        if (Directory.Exists(wwwrootDir) && !await CollectDirectoryEntriesAsync(resolvedInputDir, wwwrootDir, "wwwroot", archiveEntries, stderr).ConfigureAwait(false))
        {
            return 1;
        }

        string localesDir = Path.Combine(resolvedInputDir, "locales");
        if (Directory.Exists(localesDir) && !await CollectDirectoryEntriesAsync(resolvedInputDir, localesDir, "locales", archiveEntries, stderr).ConfigureAwait(false))
        {
            return 1;
        }

        archiveEntries.Sort(static (left, right) => StringComparer.Ordinal.Compare(left.EntryName, right.EntryName));

        using MemoryStream archiveMemory = new();
        using (ZipArchive zip = new(archiveMemory, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string entryName, string sourcePath) in archiveEntries)
            {
                cancellationToken.ThrowIfCancellationRequested();

                ZipArchiveEntry entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
                entry.LastWriteTime = _deterministicEntryTimestamp;
                entry.ExternalAttributes = 0;

                Stream entryStream = await entry.OpenAsync(cancellationToken).ConfigureAwait(false);
                await using (entryStream.ConfigureAwait(false))
                {
                    FileStream sourceStream = new(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
                    await using (sourceStream.ConfigureAwait(false))
                    {
                        await sourceStream.CopyToAsync(entryStream, cancellationToken).ConfigureAwait(false);
                    }
                }
            }
        }

        archiveMemory.Position = 0;
        PluginArchiveValidator validator = new();
        PluginArchiveVerificationResult validation = await validator.ValidateAndVerifyPackageAsync(
            archiveMemory,
            signatureEnvelope: null,
            trustedKeys: null,
            securityOptions: new SecurityBootstrapOptions { AllowUnsignedLocalPlugins = true },
            hostApiVersion: parsedApiVersion,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        if (!validation.IsValid || validation.Sha256 is null)
        {
            await stderr.WriteLineAsync($"Error: Package validation failed: {validation.FailureReason ?? "Unknown validation failure."}").ConfigureAwait(false);
            return 1;
        }

        string resolvedOutputPath = string.IsNullOrWhiteSpace(outputPath)
            ? Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), $"{manifest.Id.Trim()}-{manifest.Version.Trim()}{PluginStagingLayout.PackageFileExtension}"))
            : Path.GetFullPath(outputPath);

        string? outputParent = Path.GetDirectoryName(resolvedOutputPath);
        if (!string.IsNullOrEmpty(outputParent))
        {
            _ = Directory.CreateDirectory(outputParent);
        }

        byte[] archiveBytes = archiveMemory.ToArray();
        await File.WriteAllBytesAsync(resolvedOutputPath, archiveBytes, cancellationToken).ConfigureAwait(false);

        string sha256Hex = Convert.ToHexStringLower(SHA256.HashData(archiveBytes));
        await stdout.WriteLineAsync($"Packed {manifest.Id} {manifest.Version}:").ConfigureAwait(false);
        await stdout.WriteLineAsync($"  output: {resolvedOutputPath}").ConfigureAwait(false);
        await stdout.WriteLineAsync($"  sha256: {sha256Hex}").ConfigureAwait(false);
        await stdout.WriteLineAsync($"  size:   {archiveBytes.Length} bytes ({archiveEntries.Count} entries)").ConfigureAwait(false);
        return 0;
    }

    /// <summary>
    /// Recursively collects normalized forward-slash archive entries from <paramref name="subDirectory"/> while blocking
    /// host-shared assemblies and symlinks.
    /// </summary>
    /// <param name="packageRoot">The plugin package root directory.</param>
    /// <param name="subDirectory">The subdirectory to scan (<c>bin</c>, <c>wwwroot</c>, or <c>locales</c>).</param>
    /// <param name="folderName">The top-level archive folder name.</param>
    /// <param name="entries">The destination entry list.</param>
    /// <param name="stderr">Error output writer.</param>
    /// <returns><see langword="true"/> if all entries are allowed; <see langword="false"/> if a blocked file or symlink was found.</returns>
    private static async Task<bool> CollectDirectoryEntriesAsync(
        string packageRoot,
        string subDirectory,
        string folderName,
        List<(string EntryName, string SourcePath)> entries,
        TextWriter stderr)
    {
        if (new DirectoryInfo(subDirectory).Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            await stderr.WriteLineAsync($"Error: Directory '{folderName}' is a symbolic link or reparse point, which is forbidden.").ConfigureAwait(false);
            return false;
        }

        List<string> files = [.. Directory.EnumerateFiles(subDirectory, "*", SearchOption.AllDirectories)];
        files.Sort(StringComparer.Ordinal);

        foreach (string filePath in files)
        {
            FileAttributes attributes = File.GetAttributes(filePath);
            if (attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                await stderr.WriteLineAsync($"Error: File '{filePath}' is a symbolic link or reparse point, which is forbidden.").ConfigureAwait(false);
                return false;
            }

            string relativePath = Path.GetRelativePath(packageRoot, filePath).Replace('\\', '/');
            string fileName = Path.GetFileName(filePath);
            if (PluginArchiveValidator.IsBlockedHostAssembly(fileName))
            {
                await stderr.WriteLineAsync($"Error: Blocked host-shared assembly '{fileName}' found at '{relativePath}'. Remove host-shared assemblies from the plugin package.").ConfigureAwait(false);
                return false;
            }

            entries.Add((relativePath, filePath));
        }

        return true;
    }

    /// <summary>
    /// Writes command-specific usage help for <c>pack</c>.
    /// </summary>
    /// <param name="output">The output writer.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous write operation.</returns>
    private static Task WriteHelpAsync(TextWriter output) =>
        output.WriteLineAsync(
            """
            Usage: streamactions-plugin pack --input <dir> [--output <path.saplugin>]

            Options:
              --input <dir>             Plugin staging directory containing plugin.json and bin/
              --output <path.saplugin>  Output archive path (default: <pluginId>-<version>.saplugin)
            """);
}
