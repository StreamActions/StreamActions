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

using StreamActions.Core.Plugins;
using StreamActions.Core.Security;
using System.Security.Cryptography;
using System.Text.Json;

namespace StreamActions.PluginCli.Commands;

/// <summary>
/// Implements the <c>repo-index</c> subcommand to scan <c>.saplugin</c> releases, build <c>index.json</c>,
/// and co-sign <c>index.json.sig</c>.
/// </summary>
internal static class RepoIndexCommand
{
    /// <summary>
    /// Current schema version written to generated <see cref="PluginRepositoryIndex"/> documents.
    /// </summary>
    private const int _repositoryIndexSchemaVersion = 1;

    /// <summary>
    /// Executes the <c>repo-index</c> subcommand.
    /// </summary>
    /// <param name="args">Subcommand arguments.</param>
    /// <param name="stdout">Standard output writer.</param>
    /// <param name="stderr">Standard error writer.</param>
    /// <param name="capabilities">Runtime PQC capability probe.</param>
    /// <param name="timeProvider">Time provider used for <c>generatedAtUtc</c> and <c>signedAtUtc</c>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>Exit code (<c>0</c> on success, non-zero on error).</returns>
    public static async Task<int> ExecuteAsync(
        string[] args,
        TextWriter stdout,
        TextWriter stderr,
        IPqcRuntimeCapabilities capabilities,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        string? releasesDir = null;
        string? baseUrl = null;
        string? repoId = null;
        string? repoName = null;
        string? keyDir = null;
        string? outputPath = null;
        string keyNamePrefix = PluginCliApplication._defaultKeyName;
        bool strictPqc = false;
        List<string> explicitKeys = [];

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
                case "--dir":
                    {
                        if (!PluginCliApplication.TryConsumeOptionValue(args, ref i, "--dir", inlineValue, out string value, out string error))
                        {
                            await stderr.WriteLineAsync($"Error: {error}").ConfigureAwait(false);
                            return 1;
                        }

                        releasesDir = value.Trim();
                        break;
                    }

                case "--base-url":
                    {
                        if (!PluginCliApplication.TryConsumeOptionValue(args, ref i, "--base-url", inlineValue, out string value, out string error))
                        {
                            await stderr.WriteLineAsync($"Error: {error}").ConfigureAwait(false);
                            return 1;
                        }

                        baseUrl = value.Trim();
                        break;
                    }

                case "--repo-id":
                    {
                        if (!PluginCliApplication.TryConsumeOptionValue(args, ref i, "--repo-id", inlineValue, out string value, out string error))
                        {
                            await stderr.WriteLineAsync($"Error: {error}").ConfigureAwait(false);
                            return 1;
                        }

                        repoId = value.Trim();
                        break;
                    }

                case "--repo-name":
                    {
                        if (!PluginCliApplication.TryConsumeOptionValue(args, ref i, "--repo-name", inlineValue, out string value, out string error))
                        {
                            await stderr.WriteLineAsync($"Error: {error}").ConfigureAwait(false);
                            return 1;
                        }

                        repoName = value.Trim();
                        break;
                    }

                case "--key":
                case "--fallback-key":
                    {
                        if (!PluginCliApplication.TryConsumeOptionValue(args, ref i, optionName, inlineValue, out string value, out string error))
                        {
                            await stderr.WriteLineAsync($"Error: {error}").ConfigureAwait(false);
                            return 1;
                        }

                        explicitKeys.Add(value.Trim());
                        break;
                    }

                case "--key-dir":
                    {
                        if (!PluginCliApplication.TryConsumeOptionValue(args, ref i, "--key-dir", inlineValue, out string value, out string error))
                        {
                            await stderr.WriteLineAsync($"Error: {error}").ConfigureAwait(false);
                            return 1;
                        }

                        keyDir = value.Trim();
                        break;
                    }

                case "--name":
                    {
                        if (!PluginCliApplication.TryConsumeOptionValue(args, ref i, "--name", inlineValue, out string value, out string error))
                        {
                            await stderr.WriteLineAsync($"Error: {error}").ConfigureAwait(false);
                            return 1;
                        }

                        keyNamePrefix = value.Trim();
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

                case "--strict-pqc":
                    {
                        if (inlineValue is not null)
                        {
                            await stderr.WriteLineAsync("Error: Option '--strict-pqc' does not take a value.").ConfigureAwait(false);
                            return 1;
                        }

                        strictPqc = true;
                        break;
                    }

                default:
                    {
                        await stderr.WriteLineAsync($"Error: Unknown option '{optionName}' for 'repo-index'.").ConfigureAwait(false);
                        return 1;
                    }
            }
        }

        if (string.IsNullOrWhiteSpace(releasesDir))
        {
            await stderr.WriteLineAsync("Error: Required option --dir <releases-dir> was not specified.").ConfigureAwait(false);
            return 1;
        }

        if (string.IsNullOrWhiteSpace(baseUrl)
            || !Uri.TryCreate(baseUrl, UriKind.Absolute, out Uri? parsedBaseUri)
            || ((parsedBaseUri.Scheme != Uri.UriSchemeHttps) && (parsedBaseUri.Scheme != Uri.UriSchemeHttp)))
        {
            await stderr.WriteLineAsync("Error: Required option --base-url must be an absolute HTTP or HTTPS URL.").ConfigureAwait(false);
            return 1;
        }

        if (string.IsNullOrWhiteSpace(repoId))
        {
            await stderr.WriteLineAsync("Error: Required option --repo-id <id> was not specified.").ConfigureAwait(false);
            return 1;
        }

        string resolvedDir = Path.GetFullPath(releasesDir);
        if (!Directory.Exists(resolvedDir))
        {
            await stderr.WriteLineAsync($"Error: Releases directory not found: '{resolvedDir}'.").ConfigureAwait(false);
            return 1;
        }

        PluginSignatureService signatureService = new(capabilities);
        (bool keysOk, IReadOnlyList<PluginSigningCredential> credentials) = await PluginCliApplication.ResolveSigningCredentialsAsync(
            explicitKeys,
            keyDir,
            keyNamePrefix,
            strictPqc,
            signatureService,
            stderr,
            cancellationToken).ConfigureAwait(false);

        if (!keysOk)
        {
            return 1;
        }

        List<string> packageFiles = [.. Directory.EnumerateFiles(resolvedDir, $"*{PluginStagingLayout.PackageFileExtension}", SearchOption.TopDirectoryOnly)];
        packageFiles.Sort(StringComparer.Ordinal);

        string normalizedBaseUrl = baseUrl.TrimEnd('/');
        DateTimeOffset nowUtc = timeProvider.GetUtcNow();
        PluginArchiveValidator validator = new(signatureService);
        Dictionary<string, List<(PluginPackageManifest Manifest, PluginRepositoryVersionEntry VersionEntry)>> groupedPackages = new(StringComparer.Ordinal);

        foreach (string packageFile in packageFiles)
        {
            PluginArchiveVerificationResult result = await SignCommand.ValidateArchiveForSigningAsync(
                packageFile,
                validator,
                cancellationToken).ConfigureAwait(false);

            if (!result.IsValid || result.Manifest is null || result.Sha256 is null)
            {
                await stderr.WriteLineAsync($"Error: Package '{packageFile}' failed validation: {result.FailureReason ?? "Invalid package."}").ConfigureAwait(false);
                return 1;
            }

            string fileName = Path.GetFileName(packageFile);
            string downloadUrl = $"{normalizedBaseUrl}/{Uri.EscapeDataString(fileName)}";
            string? signatureUrl = File.Exists($"{packageFile}.sig") ? $"{downloadUrl}.sig" : null;
            long packageSizeBytes = new FileInfo(packageFile).Length;

            PluginRepositoryVersionEntry versionEntry = new(
                Version: result.Manifest.Version,
                PluginApiVersion: result.Manifest.PluginApiVersion,
                DownloadUrl: downloadUrl,
                SignatureUrl: signatureUrl,
                Sha256: result.Sha256,
                MinHostVersion: result.Manifest.MinHostVersion,
                PublishedAtUtc: nowUtc,
                PackageSizeBytes: packageSizeBytes);

            if (!groupedPackages.TryGetValue(result.Manifest.Id, out List<(PluginPackageManifest Manifest, PluginRepositoryVersionEntry VersionEntry)>? versions))
            {
                versions = [];
                groupedPackages[result.Manifest.Id] = versions;
            }

            versions.Add((result.Manifest, versionEntry));
        }

        List<PluginRepositoryPackageEntry> packageEntries = new(groupedPackages.Count);
        foreach (string pluginId in groupedPackages.Keys.OrderBy(static id => id, StringComparer.Ordinal))
        {
            List<(PluginPackageManifest Manifest, PluginRepositoryVersionEntry VersionEntry)> items = groupedPackages[pluginId];
            items.Sort(static (left, right) =>
            {
                int cmp = PluginArchiveValidator.CompareSemVer(right.VersionEntry.Version, left.VersionEntry.Version);
                return cmp != 0
                    ? cmp
                    : StringComparer.Ordinal.Compare(left.VersionEntry.Version, right.VersionEntry.Version);
            });

            PluginPackageManifest latestManifest = items[0].Manifest;
            List<PluginRepositoryVersionEntry> versionEntries = [.. items.Select(static item => item.VersionEntry)];

            packageEntries.Add(new PluginRepositoryPackageEntry(
                Id: latestManifest.Id,
                Name: latestManifest.Name,
                Description: latestManifest.Description,
                Author: latestManifest.Author,
                HomepageUrl: latestManifest.HomepageUrl,
                RepositoryUrl: latestManifest.RepositoryUrl,
                License: latestManifest.License,
                Versions: versionEntries));
        }

        string effectiveRepoName = string.IsNullOrWhiteSpace(repoName) ? repoId : repoName;
        PluginRepositoryIndex index = new(
            SchemaVersion: _repositoryIndexSchemaVersion,
            RepositoryId: repoId,
            Name: effectiveRepoName,
            GeneratedAtUtc: nowUtc,
            Packages: packageEntries);

        string resolvedOutputPath = string.IsNullOrWhiteSpace(outputPath)
            ? Path.Combine(resolvedDir, "index.json")
            : Path.GetFullPath(outputPath);

        string? outputParent = Path.GetDirectoryName(resolvedOutputPath);
        if (!string.IsNullOrEmpty(outputParent))
        {
            _ = Directory.CreateDirectory(outputParent);
        }

        byte[] indexBytes = JsonSerializer.SerializeToUtf8Bytes(index, PluginStagingLayout.JsonOptions);
        await File.WriteAllBytesAsync(resolvedOutputPath, indexBytes, cancellationToken).ConfigureAwait(false);

        string indexSha256 = Convert.ToHexStringLower(SHA256.HashData(indexBytes));
        string catalogUrl = $"{normalizedBaseUrl}/{Uri.EscapeDataString(Path.GetFileName(resolvedOutputPath))}";
        PluginSignatureEnvelope indexSignature = signatureService.CreateSignedEnvelope(
            repoId,
            "1.0.0",
            indexSha256,
            credentials,
            catalogUrl: catalogUrl,
            signedAtUtc: nowUtc);

        string resolvedSigPath = $"{resolvedOutputPath}.sig";
        byte[] indexSigBytes = JsonSerializer.SerializeToUtf8Bytes(indexSignature, PluginStagingLayout.JsonOptions);
        await File.WriteAllBytesAsync(resolvedSigPath, indexSigBytes, cancellationToken).ConfigureAwait(false);

        await stdout.WriteLineAsync($"Generated repository index '{repoId}' ({packageEntries.Count} plugins):").ConfigureAwait(false);
        await stdout.WriteLineAsync($"  index:     {resolvedOutputPath}").ConfigureAwait(false);
        await stdout.WriteLineAsync($"  signature: {resolvedSigPath}").ConfigureAwait(false);
        await stdout.WriteLineAsync($"  sha256:    {indexSha256}").ConfigureAwait(false);
        foreach (PluginSignatureEntry entry in indexSignature.Signatures)
        {
            await stdout.WriteLineAsync($"  signed by: {entry.Algorithm} keyId={entry.KeyId}").ConfigureAwait(false);
        }

        return 0;
    }

    /// <summary>
    /// Writes command-specific usage help for <c>repo-index</c>.
    /// </summary>
    /// <param name="output">The output writer.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous write operation.</returns>
    private static Task WriteHelpAsync(TextWriter output) =>
        output.WriteLineAsync(
            """
            Usage: streamactions-plugin repo-index --dir <releases-dir> --base-url <url> --repo-id <id> [options]

            Options:
              --dir <releases-dir>       Directory containing .saplugin release packages
              --base-url <https://...>   Base URL where release artifacts are hosted
              --repo-id <id>             Unique repository identifier
              --repo-name <name>         Human-readable repository name (default: --repo-id)
              --key <key.pem>            PKCS#8 private key PEM (repeatable)
              --fallback-key <key2.pem>  Classical fallback private key PEM (repeatable)
              --key-dir <dir>            Directory to auto-discover <name>.pqc.key and <name>.key
              --name <prefix>            Key prefix for --key-dir (default: publisher)
              --output <index.json>      Output index file path (default: <dir>/index.json)
              --strict-pqc               Require host-supported PQC/hybrid signature; fail on fallback
            """);
}
