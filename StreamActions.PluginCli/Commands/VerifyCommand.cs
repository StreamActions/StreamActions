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
using System.Security.Cryptography;
using System.Text.Json;

namespace StreamActions.PluginCli.Commands;

/// <summary>
/// Implements the <c>verify</c> subcommand for offline archive, manifest, API compatibility, and signature verification.
/// </summary>
internal static class VerifyCommand
{
    /// <summary>
    /// Executes the <c>verify</c> subcommand.
    /// </summary>
    /// <param name="args">Subcommand arguments.</param>
    /// <param name="stdout">Standard output writer.</param>
    /// <param name="stderr">Standard error writer.</param>
    /// <param name="capabilities">Runtime PQC capability probe.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>Exit code (<c>0</c> on valid package and signature, non-zero on failure).</returns>
    public static async Task<int> ExecuteAsync(
        string[] args,
        TextWriter stdout,
        TextWriter stderr,
        IPqcRuntimeCapabilities capabilities,
        CancellationToken cancellationToken)
    {
        string? packagePath = null;
        string? signaturePath = null;
        string? trustedKeysDir = null;
        string? trustedKeysJson = null;
        PluginSignaturePolicy policy = PluginSignaturePolicy.PreferPqcWithFallback;
        Version hostApiVersion = PluginHostEnvironment.DefaultHostApiVersion;
        List<string> trustedKeyPaths = [];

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

                case "--signature":
                    {
                        if (!PluginCliApplication.TryConsumeOptionValue(args, ref i, "--signature", inlineValue, out string value, out string error))
                        {
                            await stderr.WriteLineAsync($"Error: {error}").ConfigureAwait(false);
                            return 1;
                        }

                        signaturePath = value.Trim();
                        break;
                    }

                case "--trusted-key":
                    {
                        if (!PluginCliApplication.TryConsumeOptionValue(args, ref i, "--trusted-key", inlineValue, out string value, out string error))
                        {
                            await stderr.WriteLineAsync($"Error: {error}").ConfigureAwait(false);
                            return 1;
                        }

                        trustedKeyPaths.Add(value.Trim());
                        break;
                    }

                case "--trusted-keys-dir":
                    {
                        if (!PluginCliApplication.TryConsumeOptionValue(args, ref i, "--trusted-keys-dir", inlineValue, out string value, out string error))
                        {
                            await stderr.WriteLineAsync($"Error: {error}").ConfigureAwait(false);
                            return 1;
                        }

                        trustedKeysDir = value.Trim();
                        break;
                    }

                case "--trusted-keys-json":
                    {
                        if (!PluginCliApplication.TryConsumeOptionValue(args, ref i, "--trusted-keys-json", inlineValue, out string value, out string error))
                        {
                            await stderr.WriteLineAsync($"Error: {error}").ConfigureAwait(false);
                            return 1;
                        }

                        trustedKeysJson = value.Trim();
                        break;
                    }

                case "--policy":
                    {
                        if (!PluginCliApplication.TryConsumeOptionValue(args, ref i, "--policy", inlineValue, out string value, out string error))
                        {
                            await stderr.WriteLineAsync($"Error: {error}").ConfigureAwait(false);
                            return 1;
                        }

                        if (!Enum.TryParse(value.Trim(), ignoreCase: true, out PluginSignaturePolicy parsedPolicy)
                            || !Enum.IsDefined(parsedPolicy))
                        {
                            await stderr.WriteLineAsync($"Error: Invalid --policy '{value}'. Expected PreferPqcWithFallback or RequirePqc.").ConfigureAwait(false);
                            return 1;
                        }

                        policy = parsedPolicy;
                        break;
                    }

                case "--host-api-version":
                    {
                        if (!PluginCliApplication.TryConsumeOptionValue(args, ref i, "--host-api-version", inlineValue, out string value, out string error))
                        {
                            await stderr.WriteLineAsync($"Error: {error}").ConfigureAwait(false);
                            return 1;
                        }

                        if (!PluginArchiveValidator.TryParseSemVer(value.Trim(), out Version? parsedVersion) || parsedVersion is null)
                        {
                            await stderr.WriteLineAsync($"Error: Invalid --host-api-version '{value}'. Expected SemVer (for example, 1.0.0).").ConfigureAwait(false);
                            return 1;
                        }

                        hostApiVersion = parsedVersion;
                        break;
                    }

                default:
                    {
                        await stderr.WriteLineAsync($"Error: Unknown option '{optionName}' for 'verify'.").ConfigureAwait(false);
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

        string resolvedSignaturePath = string.IsNullOrWhiteSpace(signaturePath)
            ? $"{resolvedPackagePath}.sig"
            : Path.GetFullPath(signaturePath);
        if (!File.Exists(resolvedSignaturePath))
        {
            await stderr.WriteLineAsync($"Error: Detached signature envelope not found: '{resolvedSignaturePath}'.").ConfigureAwait(false);
            return 1;
        }

        PluginSignatureEnvelope? envelope;
        try
        {
            byte[] sigBytes = await File.ReadAllBytesAsync(resolvedSignaturePath, cancellationToken).ConfigureAwait(false);
            envelope = JsonSerializer.Deserialize<PluginSignatureEnvelope>(sigBytes, PluginStagingLayout.JsonOptions);
        }
        catch (JsonException ex)
        {
            await stderr.WriteLineAsync($"Error: Invalid signature envelope JSON '{resolvedSignaturePath}': {ex.Message}").ConfigureAwait(false);
            return 1;
        }

        if (envelope is null)
        {
            await stderr.WriteLineAsync($"Error: Signature envelope '{resolvedSignaturePath}' deserialized to null.").ConfigureAwait(false);
            return 1;
        }

        (bool keysLoaded, List<PluginTrustedKey> trustedKeys) = await LoadTrustedKeysAsync(
            trustedKeyPaths,
            trustedKeysDir,
            trustedKeysJson,
            policy,
            stderr,
            cancellationToken).ConfigureAwait(false);

        if (!keysLoaded)
        {
            return 1;
        }

        PluginSignatureService signatureService = new(capabilities);
        PluginArchiveValidator validator = new(signatureService);

        PluginArchiveVerificationResult result;
        FileStream packageStream = new(resolvedPackagePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        await using (packageStream.ConfigureAwait(false))
        {
            result = await validator.ValidateAndVerifyPackageAsync(
                packageStream,
                envelope,
                trustedKeys,
                new SecurityBootstrapOptions
                {
                    AllowUnsignedLocalPlugins = false,
                    PluginSignaturePolicy = policy,
                },
                hostApiVersion,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        if (!result.IsValid)
        {
            await stderr.WriteLineAsync($"Verification FAILED for '{resolvedPackagePath}':").ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(result.Sha256))
            {
                await stderr.WriteLineAsync($"  sha256:  {result.Sha256}").ConfigureAwait(false);
            }

            await stderr.WriteLineAsync($"  reason:  {result.FailureReason ?? "Unknown verification failure."}").ConfigureAwait(false);
            return 1;
        }

        await stdout.WriteLineAsync($"Verification PASSED for '{resolvedPackagePath}':").ConfigureAwait(false);
        await stdout.WriteLineAsync($"  plugin:    {result.Manifest!.Id} {result.Manifest.Version} (api {result.Manifest.PluginApiVersion})").ConfigureAwait(false);
        await stdout.WriteLineAsync($"  sha256:    {result.Sha256}").ConfigureAwait(false);
        await stdout.WriteLineAsync($"  keyId:     {result.SignatureResult?.VerifiedKeyId}").ConfigureAwait(false);
        await stdout.WriteLineAsync($"  algorithm: {result.SignatureResult?.VerifiedAlgorithm}").ConfigureAwait(false);
        await stdout.WriteLineAsync($"  fallback:  {result.SignatureResult?.UsedClassicalFallback ?? false}").ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(result.WarningMessage))
        {
            await stdout.WriteLineAsync($"  warning:   {result.WarningMessage}").ConfigureAwait(false);
        }

        return 0;
    }

    /// <summary>
    /// Loads trusted publisher public keys from PEM files and/or JSON trusted key mirror documents.
    /// </summary>
    /// <param name="trustedKeyPaths">Explicit <c>--trusted-key</c> file paths.</param>
    /// <param name="trustedKeysDir">Optional <c>--trusted-keys-dir</c> directory.</param>
    /// <param name="trustedKeysJson">Optional <c>--trusted-keys-json</c> file path.</param>
    /// <param name="policy">Active signature verification policy.</param>
    /// <param name="stderr">Error/warning writer.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>Success flag and loaded trusted keys.</returns>
    private static async Task<(bool Succeeded, List<PluginTrustedKey> Keys)> LoadTrustedKeysAsync(
        IReadOnlyList<string> trustedKeyPaths,
        string? trustedKeysDir,
        string? trustedKeysJson,
        PluginSignaturePolicy policy,
        TextWriter stderr,
        CancellationToken cancellationToken)
    {
        List<string> pemPaths = [];
        List<string> jsonPaths = [];
        HashSet<string> seenFiles = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

        foreach (string path in trustedKeyPaths)
        {
            string fullPath = Path.GetFullPath(path);
            if (!File.Exists(fullPath))
            {
                await stderr.WriteLineAsync($"Error: Trusted key file not found: '{fullPath}'.").ConfigureAwait(false);
                return (false, []);
            }

            if (!seenFiles.Add(fullPath))
            {
                continue;
            }

            if (fullPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                jsonPaths.Add(fullPath);
            }
            else
            {
                pemPaths.Add(fullPath);
            }
        }

        if (!string.IsNullOrWhiteSpace(trustedKeysJson))
        {
            string fullJsonPath = Path.GetFullPath(trustedKeysJson);
            if (!File.Exists(fullJsonPath))
            {
                await stderr.WriteLineAsync($"Error: Trusted keys JSON file not found: '{fullJsonPath}'.").ConfigureAwait(false);
                return (false, []);
            }

            if (seenFiles.Add(fullJsonPath))
            {
                jsonPaths.Add(fullJsonPath);
            }
        }

        if (!string.IsNullOrWhiteSpace(trustedKeysDir))
        {
            string fullDir = Path.GetFullPath(trustedKeysDir);
            if (!Directory.Exists(fullDir))
            {
                await stderr.WriteLineAsync($"Error: Trusted keys directory not found: '{fullDir}'.").ConfigureAwait(false);
                return (false, []);
            }

            List<string> dirFiles = [.. Directory.EnumerateFiles(fullDir, "*", SearchOption.TopDirectoryOnly)];
            dirFiles.Sort(StringComparer.Ordinal);
            foreach (string dirFile in dirFiles)
            {
                if (!seenFiles.Add(dirFile))
                {
                    continue;
                }

                if (dirFile.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                {
                    jsonPaths.Add(dirFile);
                }
                else if (dirFile.EndsWith(".pub", StringComparison.OrdinalIgnoreCase)
                    || dirFile.EndsWith(".pem", StringComparison.OrdinalIgnoreCase))
                {
                    pemPaths.Add(dirFile);
                }
            }
        }

        List<PluginTrustedKey> loadedKeys = [];

        foreach (string jsonPath in jsonPaths)
        {
            if (!await TryLoadKeysFromJsonAsync(jsonPath, loadedKeys, stderr, cancellationToken).ConfigureAwait(false))
            {
                return (false, []);
            }
        }

        foreach (string pemPath in pemPaths)
        {
            string pemText = await File.ReadAllTextAsync(pemPath, cancellationToken).ConfigureAwait(false);
            try
            {
                PluginSigningKeyMetadata metadata = PluginSignatureService.InspectPublicKeyPem(pemText);
                string publisherId = Path.GetFileNameWithoutExtension(pemPath);
                loadedKeys.Add(new PluginTrustedKey(
                    metadata.KeyId,
                    string.IsNullOrWhiteSpace(publisherId) ? "cli-trusted-key" : publisherId,
                    metadata.Algorithm,
                    metadata.PublicKeyPem));
            }
            catch (PlatformNotSupportedException ex)
            {
                if (policy == PluginSignaturePolicy.RequirePqc)
                {
                    await stderr.WriteLineAsync($"Error: Trusted public key '{pemPath}' uses a post-quantum algorithm unsupported on this host under RequirePqc: {ex.Message}").ConfigureAwait(false);
                    return (false, []);
                }

                await stderr.WriteLineAsync($"Warning: Skipping unsupported post-quantum public key '{pemPath}': {ex.Message}").ConfigureAwait(false);
            }
            catch (CryptographicException ex)
            {
                await stderr.WriteLineAsync($"Error: Invalid trusted public key PEM '{pemPath}': {ex.Message}").ConfigureAwait(false);
                return (false, []);
            }
        }

        return (true, loadedKeys);
    }

    /// <summary>
    /// Deserializes public trusted keys from a <see cref="TrustedKeyMirrorDocument"/> or JSON array file.
    /// </summary>
    /// <param name="jsonPath">The JSON file path.</param>
    /// <param name="destination">The destination key list.</param>
    /// <param name="stderr">Error output writer.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> on valid JSON; otherwise, <see langword="false"/>.</returns>
    private static async Task<bool> TryLoadKeysFromJsonAsync(
        string jsonPath,
        List<PluginTrustedKey> destination,
        TextWriter stderr,
        CancellationToken cancellationToken)
    {
        try
        {
            byte[] jsonBytes = await File.ReadAllBytesAsync(jsonPath, cancellationToken).ConfigureAwait(false);
            using JsonDocument doc = JsonDocument.Parse(jsonBytes);

            IReadOnlyList<PluginTrustedKey>? parsedKeys = null;
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                parsedKeys = JsonSerializer.Deserialize<List<PluginTrustedKey>>(jsonBytes, PluginStagingLayout.JsonOptions);
            }
            else if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                TrustedKeyMirrorDocument? mirrorDoc = JsonSerializer.Deserialize<TrustedKeyMirrorDocument>(jsonBytes, PluginStagingLayout.JsonOptions);
                parsedKeys = mirrorDoc?.Keys;
            }

            if (parsedKeys is null)
            {
                await stderr.WriteLineAsync($"Error: Trusted keys JSON file '{jsonPath}' does not contain a valid key list or mirror document.").ConfigureAwait(false);
                return false;
            }

            foreach (PluginTrustedKey key in parsedKeys)
            {
                if (key is null || string.IsNullOrWhiteSpace(key.KeyId) || string.IsNullOrWhiteSpace(key.PublicKeyPem))
                {
                    continue;
                }

                if (key.PublicKeyPem.Contains("PRIVATE KEY", StringComparison.OrdinalIgnoreCase))
                {
                    await stderr.WriteLineAsync($"Error: Trusted key '{key.KeyId}' in '{jsonPath}' contains private key material, which is forbidden.").ConfigureAwait(false);
                    return false;
                }

                destination.Add(key);
            }

            return true;
        }
        catch (JsonException ex)
        {
            await stderr.WriteLineAsync($"Error: Invalid trusted keys JSON file '{jsonPath}': {ex.Message}").ConfigureAwait(false);
            return false;
        }
    }

    /// <summary>
    /// Writes command-specific usage help for <c>verify</c>.
    /// </summary>
    /// <param name="output">The output writer.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous write operation.</returns>
    private static Task WriteHelpAsync(TextWriter output) =>
        output.WriteLineAsync(
            """
            Usage: streamactions-plugin verify --package <file.saplugin> [options]

            Options:
              --package <file.saplugin>     Plugin archive to verify
              --signature <file.sig>        Detached signature file (default: <package>.sig)
              --trusted-key <pub.pem>       Trusted SPKI public key PEM or JSON mirror (repeatable)
              --trusted-keys-dir <dir>      Directory of trusted .pub/.pem/.json files
              --trusted-keys-json <file>    Trusted key mirror JSON file (plugin-trusted-keys.json)
              --policy <mode>               PreferPqcWithFallback (default) or RequirePqc
              --host-api-version <semver>   Target host API SemVer (default: 1.0.0)
            """);
}
