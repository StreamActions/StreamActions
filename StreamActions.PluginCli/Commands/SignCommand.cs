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
using StreamActions.Core.Security;
using System.IO.Compression;
using System.Text.Json;

namespace StreamActions.PluginCli.Commands;

/// <summary>
/// Implements the <c>sign</c> subcommand to co-sign <c>.saplugin</c> packages into detached <c>schemaVersion: 2</c> envelopes.
/// </summary>
internal static class SignCommand
{
    /// <summary>
    /// Shared JSON serializer options for reading <c>plugin.json</c> API versions prior to validation.
    /// </summary>
    private static readonly JsonSerializerOptions _manifestJsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        AllowTrailingCommas = false,
    };

    /// <summary>
    /// Executes the <c>sign</c> subcommand.
    /// </summary>
    /// <param name="args">Subcommand arguments.</param>
    /// <param name="stdout">Standard output writer.</param>
    /// <param name="stderr">Standard error writer.</param>
    /// <param name="capabilities">Runtime PQC capability probe.</param>
    /// <param name="timeProvider">Time provider used for <c>signedAtUtc</c>.</param>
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
        string? packagePath = null;
        string? outputPath = null;
        string? keyDir = null;
        string? catalogUrl = null;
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
                case "--package":
                    {
                        if (!PluginCliApplication.TryConsumeOptionValue(args, ref i, "--package", inlineValue, out string value, out string error))
                        {
                            await stderr.WriteLineAsync($"Error: {error}").ConfigureAwait(false);
                            return 1;
                        }

                        packagePath = value.Trim();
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

                case "--catalog-url":
                    {
                        if (!PluginCliApplication.TryConsumeOptionValue(args, ref i, "--catalog-url", inlineValue, out string value, out string error))
                        {
                            await stderr.WriteLineAsync($"Error: {error}").ConfigureAwait(false);
                            return 1;
                        }

                        catalogUrl = value.Trim();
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
                        await stderr.WriteLineAsync($"Error: Unknown option '{optionName}' for 'sign'.").ConfigureAwait(false);
                        return 1;
                    }
            }
        }

        if (string.IsNullOrWhiteSpace(packagePath))
        {
            await stderr.WriteLineAsync("Error: Required option --package <file.saplugin> was not specified.").ConfigureAwait(false);
            return 1;
        }

        string resolvedPackagePath = Path.GetFullPath(packagePath);
        if (!File.Exists(resolvedPackagePath))
        {
            await stderr.WriteLineAsync($"Error: Plugin package not found: '{resolvedPackagePath}'.").ConfigureAwait(false);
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

        PluginArchiveValidator validator = new(signatureService);
        PluginArchiveVerificationResult packageInfo = await ValidateArchiveForSigningAsync(
            resolvedPackagePath,
            validator,
            cancellationToken).ConfigureAwait(false);

        if (!packageInfo.IsValid || packageInfo.Manifest is null || packageInfo.Sha256 is null)
        {
            await stderr.WriteLineAsync($"Error: Cannot sign invalid plugin package '{resolvedPackagePath}': {packageInfo.FailureReason ?? "Validation failed."}").ConfigureAwait(false);
            return 1;
        }

        PluginSignatureEnvelope envelope = signatureService.CreateSignedEnvelope(
            packageInfo.Manifest.Id,
            packageInfo.Manifest.Version,
            packageInfo.Sha256,
            credentials,
            catalogUrl: catalogUrl,
            signedAtUtc: timeProvider.GetUtcNow());

        string resolvedOutputPath = string.IsNullOrWhiteSpace(outputPath)
            ? $"{resolvedPackagePath}.sig"
            : Path.GetFullPath(outputPath);

        string? outputParent = Path.GetDirectoryName(resolvedOutputPath);
        if (!string.IsNullOrEmpty(outputParent))
        {
            _ = Directory.CreateDirectory(outputParent);
        }

        byte[] envelopeBytes = JsonSerializer.SerializeToUtf8Bytes(envelope, PluginStagingLayout.JsonOptions);
        await File.WriteAllBytesAsync(resolvedOutputPath, envelopeBytes, cancellationToken).ConfigureAwait(false);

        await stdout.WriteLineAsync($"Signed {envelope.PluginId} {envelope.Version} (schemaVersion {envelope.SchemaVersion}):").ConfigureAwait(false);
        await stdout.WriteLineAsync($"  output: {resolvedOutputPath}").ConfigureAwait(false);
        await stdout.WriteLineAsync($"  sha256: {envelope.Sha256}").ConfigureAwait(false);
        foreach (PluginSignatureEntry entry in envelope.Signatures)
        {
            await stdout.WriteLineAsync($"  signature: {entry.Algorithm} keyId={entry.KeyId}").ConfigureAwait(false);
        }

        return 0;
    }

    /// <summary>
    /// Validates a <c>.saplugin</c> archive file structurally and computes its SHA-256 digest and manifest metadata.
    /// </summary>
    /// <param name="packagePath">The full path to the <c>.saplugin</c> archive.</param>
    /// <param name="validator">The <see cref="PluginArchiveValidator"/> instance.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The <see cref="PluginArchiveVerificationResult"/>.</returns>
    internal static async Task<PluginArchiveVerificationResult> ValidateArchiveForSigningAsync(
        string packagePath,
        PluginArchiveValidator validator,
        CancellationToken cancellationToken)
    {
        FileStream stream = new(packagePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        await using (stream.ConfigureAwait(false))
        {
            Version declaredApiVersion = await TryReadDeclaredApiVersionAsync(stream, cancellationToken).ConfigureAwait(false)
                ?? PluginArchiveValidator.DefaultHostApiVersion;

            stream.Position = 0;
            return await validator.ValidateAndVerifyPackageAsync(
                stream,
                signatureEnvelope: null,
                trustedKeys: null,
                securityOptions: new SecurityBootstrapOptions { AllowUnsignedLocalPlugins = true },
                hostApiVersion: declaredApiVersion,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Reads the declared <c>pluginApiVersion</c> from <c>plugin.json</c> inside an archive stream when readable,
    /// allowing signing and indexing of plugins targeting any valid API major version.
    /// </summary>
    /// <param name="archiveStream">A seekable archive stream.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The parsed <see cref="Version"/> if valid; otherwise, <see langword="null"/>.</returns>
    private static async Task<Version?> TryReadDeclaredApiVersionAsync(
        Stream archiveStream,
        CancellationToken cancellationToken)
    {
        try
        {
            using ZipArchive archive = new(archiveStream, ZipArchiveMode.Read, leaveOpen: true);
            ZipArchiveEntry? manifestEntry = archive.GetEntry(PluginArchiveValidator.PluginManifestFileName);
            if (manifestEntry is null || manifestEntry.Length > PluginArchiveValidator.MaxManifestBytes)
            {
                return null;
            }

            Stream manifestStream = await manifestEntry.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using (manifestStream.ConfigureAwait(false))
            {
                PluginPackageManifest? manifest = await JsonSerializer.DeserializeAsync<PluginPackageManifest>(
                    manifestStream,
                    _manifestJsonOptions,
                    cancellationToken).ConfigureAwait(false);

                return manifest is not null && PluginArchiveValidator.TryParseSemVer(manifest.PluginApiVersion, out Version? parsed)
                    ? parsed
                    : null;
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException or IOException)
        {
            return null;
        }
    }

    /// <summary>
    /// Writes command-specific usage help for <c>sign</c>.
    /// </summary>
    /// <param name="output">The output writer.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous write operation.</returns>
    private static Task WriteHelpAsync(TextWriter output) =>
        output.WriteLineAsync(
            """
            Usage: streamactions-plugin sign --package <file.saplugin> [options]

            Options:
              --package <file.saplugin>     Plugin archive to sign
              --key <key.pem>               PKCS#8 private key PEM (repeatable)
              --fallback-key <key2.pem>     Classical fallback private key PEM (repeatable)
              --key-dir <dir>               Directory to auto-discover <name>.pqc.key and <name>.key
              --name <prefix>               Key prefix for --key-dir (default: publisher)
              --output <file.saplugin.sig>  Output signature path (default: <package>.sig)
              --catalog-url <url>           Optional catalog URL bound into canonical signature payload
              --strict-pqc                  Require host-supported PQC/hybrid signature; fail on fallback
            """);
}
