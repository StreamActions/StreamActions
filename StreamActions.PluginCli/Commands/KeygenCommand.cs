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

namespace StreamActions.PluginCli.Commands;

/// <summary>
/// Implements the <c>keygen</c> subcommand for generating PQC-first and classical fallback signing key pairs.
/// </summary>
internal static class KeygenCommand
{
    /// <summary>
    /// Default key generation specification pairing ML-DSA-65 with an ECDSA P-384 fallback key pair.
    /// </summary>
    private const string _defaultAlgorithmSpec = "ML-DSA-65+fallback-ES384";

    /// <summary>
    /// Executes the <c>keygen</c> subcommand.
    /// </summary>
    /// <param name="args">Subcommand arguments.</param>
    /// <param name="stdout">Standard output writer.</param>
    /// <param name="stderr">Standard error writer.</param>
    /// <param name="capabilities">Runtime PQC capability probe.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>Exit code (<c>0</c> on success, non-zero on error).</returns>
    public static async Task<int> ExecuteAsync(
        string[] args,
        TextWriter stdout,
        TextWriter stderr,
        IPqcRuntimeCapabilities capabilities,
        CancellationToken cancellationToken)
    {
        string algorithmSpec = _defaultAlgorithmSpec;
        string outputDir = ".";
        string namePrefix = PluginCliApplication._defaultKeyName;
        bool strictPqc = false;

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
                case "--alg":
                    {
                        if (!PluginCliApplication.TryConsumeOptionValue(args, ref i, "--alg", inlineValue, out string value, out string error))
                        {
                            await stderr.WriteLineAsync($"Error: {error}").ConfigureAwait(false);
                            return 1;
                        }

                        algorithmSpec = value.Trim();
                        break;
                    }

                case "--out":
                    {
                        if (!PluginCliApplication.TryConsumeOptionValue(args, ref i, "--out", inlineValue, out string value, out string error))
                        {
                            await stderr.WriteLineAsync($"Error: {error}").ConfigureAwait(false);
                            return 1;
                        }

                        outputDir = value.Trim();
                        break;
                    }

                case "--name":
                    {
                        if (!PluginCliApplication.TryConsumeOptionValue(args, ref i, "--name", inlineValue, out string value, out string error))
                        {
                            await stderr.WriteLineAsync($"Error: {error}").ConfigureAwait(false);
                            return 1;
                        }

                        namePrefix = value.Trim();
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
                        await stderr.WriteLineAsync($"Error: Unknown option '{optionName}' for 'keygen'.").ConfigureAwait(false);
                        return 1;
                    }
            }
        }

        if (!PluginCliApplication.IsValidSafeFilePrefix(namePrefix))
        {
            await stderr.WriteLineAsync($"Error: Invalid --name '{namePrefix}'. Use a plain file prefix without path separators.").ConfigureAwait(false);
            return 1;
        }

        if (!TryNormalizeAlgorithmSpec(algorithmSpec, out string canonicalSpec, out bool isHybridDual))
        {
            await stderr.WriteLineAsync($"Error: Unsupported --alg '{algorithmSpec}'. Supported values: {_defaultAlgorithmSpec}, Composite-ML-DSA-65-ES384, Composite-ML-DSA-87-ES384, ML-DSA-65, ML-DSA-87, ES384, ES256, PS384, PS256.").ConfigureAwait(false);
            return 1;
        }

        PluginSignatureService signatureService = new(capabilities);
        string resolvedOutDir = Path.GetFullPath(outputDir);
        List<(PluginSigningKeyPair KeyPair, string KeyPath, string PubPath)> generated = [];

        if (isHybridDual)
        {
            if (signatureService.IsAlgorithmSupportedOnHost(PluginSignatureAlgorithms.MlDsa65))
            {
                try
                {
                    PluginSigningKeyPair pqcKey = signatureService.GenerateKeyPair(PluginSignatureAlgorithms.MlDsa65);
                    PluginSigningKeyPair fallbackKey = signatureService.GenerateKeyPair(PluginSignatureAlgorithms.Es384);

                    generated.Add((pqcKey, Path.Combine(resolvedOutDir, $"{namePrefix}.pqc.key"), Path.Combine(resolvedOutDir, $"{namePrefix}.pqc.pub")));
                    generated.Add((fallbackKey, Path.Combine(resolvedOutDir, $"{namePrefix}.key"), Path.Combine(resolvedOutDir, $"{namePrefix}.pub")));
                }
                catch (PlatformNotSupportedException ex)
                {
                    if (strictPqc)
                    {
                        await stderr.WriteLineAsync($"Error: Post-quantum key generation failed under --strict-pqc: {ex.Message}").ConfigureAwait(false);
                        return 1;
                    }

                    await stderr.WriteLineAsync($"Warning: Native ML-DSA-65 is unavailable on this host ({ex.Message}); falling back to generating ES384 key pair.").ConfigureAwait(false);
                    PluginSigningKeyPair fallbackKey = signatureService.GenerateKeyPair(PluginSignatureAlgorithms.Es384);
                    generated.Add((fallbackKey, Path.Combine(resolvedOutDir, $"{namePrefix}.key"), Path.Combine(resolvedOutDir, $"{namePrefix}.pub")));
                }
            }
            else
            {
                if (strictPqc)
                {
                    await stderr.WriteLineAsync("Error: ML-DSA-65 is not supported on this host runtime and --strict-pqc is enabled. No keys were written.").ConfigureAwait(false);
                    return 1;
                }

                await stderr.WriteLineAsync("Warning: Host runtime does not support ML-DSA-65; falling back to generating ES384 key pair.").ConfigureAwait(false);
                PluginSigningKeyPair fallbackKey = signatureService.GenerateKeyPair(PluginSignatureAlgorithms.Es384);
                generated.Add((fallbackKey, Path.Combine(resolvedOutDir, $"{namePrefix}.key"), Path.Combine(resolvedOutDir, $"{namePrefix}.pub")));
            }
        }
        else if (PluginSignatureAlgorithms.IsPqcOrHybrid(canonicalSpec))
        {
            if (signatureService.IsAlgorithmSupportedOnHost(canonicalSpec))
            {
                try
                {
                    PluginSigningKeyPair pqcKey = signatureService.GenerateKeyPair(canonicalSpec);
                    generated.Add((pqcKey, Path.Combine(resolvedOutDir, $"{namePrefix}.pqc.key"), Path.Combine(resolvedOutDir, $"{namePrefix}.pqc.pub")));
                }
                catch (PlatformNotSupportedException ex)
                {
                    if (strictPqc)
                    {
                        await stderr.WriteLineAsync($"Error: Post-quantum algorithm '{canonicalSpec}' is unsupported on this host and --strict-pqc is enabled ({ex.Message}). No keys were written.").ConfigureAwait(false);
                        return 1;
                    }

                    await stderr.WriteLineAsync($"Warning: Host runtime does not support '{canonicalSpec}' ({ex.Message}); falling back to generating ES384 key pair.").ConfigureAwait(false);
                    PluginSigningKeyPair fallbackKey = signatureService.GenerateKeyPair(PluginSignatureAlgorithms.Es384);
                    generated.Add((fallbackKey, Path.Combine(resolvedOutDir, $"{namePrefix}.key"), Path.Combine(resolvedOutDir, $"{namePrefix}.pub")));
                }
            }
            else
            {
                if (strictPqc)
                {
                    await stderr.WriteLineAsync($"Error: Algorithm '{canonicalSpec}' is not supported on this host runtime and --strict-pqc is enabled. No keys were written.").ConfigureAwait(false);
                    return 1;
                }

                await stderr.WriteLineAsync($"Warning: Host runtime does not support '{canonicalSpec}'; falling back to generating ES384 key pair.").ConfigureAwait(false);
                PluginSigningKeyPair fallbackKey = signatureService.GenerateKeyPair(PluginSignatureAlgorithms.Es384);
                generated.Add((fallbackKey, Path.Combine(resolvedOutDir, $"{namePrefix}.key"), Path.Combine(resolvedOutDir, $"{namePrefix}.pub")));
            }
        }
        else
        {
            if (strictPqc)
            {
                await stderr.WriteLineAsync($"Error: Algorithm '{canonicalSpec}' is classical and violates --strict-pqc. No keys were written.").ConfigureAwait(false);
                return 1;
            }

            PluginSigningKeyPair classicalKey = signatureService.GenerateKeyPair(canonicalSpec);
            generated.Add((classicalKey, Path.Combine(resolvedOutDir, $"{namePrefix}.key"), Path.Combine(resolvedOutDir, $"{namePrefix}.pub")));
        }

        _ = Directory.CreateDirectory(resolvedOutDir);

        foreach ((PluginSigningKeyPair keyPair, string keyPath, string pubPath) in generated)
        {
            await File.WriteAllTextAsync(keyPath, keyPair.PrivateKeyPem, cancellationToken).ConfigureAwait(false);
            RestrictPrivateKeyPermissions(keyPath);
            await File.WriteAllTextAsync(pubPath, keyPair.PublicKeyPem, cancellationToken).ConfigureAwait(false);

            await stdout.WriteLineAsync($"Generated {keyPair.Algorithm} key pair:").ConfigureAwait(false);
            await stdout.WriteLineAsync($"  keyId:   {keyPair.KeyId}").ConfigureAwait(false);
            await stdout.WriteLineAsync($"  private: {keyPath}").ConfigureAwait(false);
            await stdout.WriteLineAsync($"  public:  {pubPath}").ConfigureAwait(false);
        }

        return 0;
    }

    /// <summary>
    /// Normalizes a user-supplied <c>--alg</c> specification to its canonical form.
    /// </summary>
    /// <param name="rawSpec">The raw CLI <c>--alg</c> string.</param>
    /// <param name="canonicalSpec">Receives the canonical specification or algorithm name.</param>
    /// <param name="isHybridDual">Receives <see langword="true"/> for <c>ML-DSA-65+fallback-ES384</c>.</param>
    /// <returns><see langword="true"/> if recognized; otherwise, <see langword="false"/>.</returns>
    private static bool TryNormalizeAlgorithmSpec(
        string rawSpec,
        out string canonicalSpec,
        out bool isHybridDual)
    {
        if (string.Equals(rawSpec, _defaultAlgorithmSpec, StringComparison.OrdinalIgnoreCase))
        {
            canonicalSpec = _defaultAlgorithmSpec;
            isHybridDual = true;
            return true;
        }

        isHybridDual = false;
        canonicalSpec = rawSpec.ToUpperInvariant() switch
        {
            "COMPOSITE-ML-DSA-65-ES384" => PluginSignatureAlgorithms.CompositeMlDsa65Es384,
            "COMPOSITE-ML-DSA-87-ES384" => PluginSignatureAlgorithms.CompositeMlDsa87Es384,
            "ML-DSA-65" => PluginSignatureAlgorithms.MlDsa65,
            "ML-DSA-87" => PluginSignatureAlgorithms.MlDsa87,
            "ES384" => PluginSignatureAlgorithms.Es384,
            "ES256" => PluginSignatureAlgorithms.Es256,
            "PS384" => PluginSignatureAlgorithms.Ps384,
            "PS256" => PluginSignatureAlgorithms.Ps256,
            _ => string.Empty,
        };

        return !string.IsNullOrEmpty(canonicalSpec);
    }

    /// <summary>
    /// Restricts private key file permissions to owner read/write (<c>0600</c>) on Unix platforms.
    /// </summary>
    /// <param name="privateKeyPath">The written private key file path.</param>
    private static void RestrictPrivateKeyPermissions(string privateKeyPath)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(privateKeyPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    /// <summary>
    /// Writes command-specific usage help for <c>keygen</c>.
    /// </summary>
    /// <param name="output">The output writer.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous write operation.</returns>
    private static Task WriteHelpAsync(TextWriter output) =>
        output.WriteLineAsync(
            $"""
            Usage: streamactions-plugin keygen [options]

            Options:
              --alg <spec>    Algorithm spec (default: {_defaultAlgorithmSpec})
                              Supported: ML-DSA-65+fallback-ES384, Composite-ML-DSA-65-ES384,
                              Composite-ML-DSA-87-ES384, ML-DSA-65, ML-DSA-87, ES384, ES256, PS384, PS256
              --strict-pqc    Fail without writing files if host lacks requested PQC/hybrid support
              --out <dir>     Output directory (default: current directory)
              --name <prefix> Output key filename prefix (default: publisher)
            """);
}
