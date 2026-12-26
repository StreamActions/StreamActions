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
using StreamActions.PluginCli.Commands;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Security.Cryptography;

namespace StreamActions.PluginCli;

/// <summary>
/// Testable entrypoint and command dispatcher for the <c>streamactions-plugin</c> CLI tool.
/// </summary>
[SuppressMessage("Design", "CA1515:Consider making public types internal", Justification = "Exposed as the testable CLI application entrypoint for Program and external test callers.")]
public static class PluginCliApplication
{
    /// <summary>
    /// Default key file prefix used by <c>keygen</c>, <c>sign</c>, and <c>repo-index</c>.
    /// </summary>
    internal const string _defaultKeyName = "publisher";

    /// <summary>
    /// Executes the plugin CLI with the provided arguments and I/O writers.
    /// </summary>
    /// <param name="args">Command-line arguments.</param>
    /// <param name="stdout">Standard output writer.</param>
    /// <param name="stderr">Standard error writer.</param>
    /// <param name="pqcCapabilities">Optional PQC runtime capability probe (defaults to <see cref="RuntimePqcCapabilities"/>).</param>
    /// <param name="timeProvider">Optional time provider (defaults to <see cref="TimeProvider.System"/>).</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>Exit code (<c>0</c> on success, non-zero on error).</returns>
    public static async Task<int> RunAsync(
        string[] args,
        TextWriter stdout,
        TextWriter stderr,
        IPqcRuntimeCapabilities? pqcCapabilities = null,
        TimeProvider? timeProvider = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);
        cancellationToken.ThrowIfCancellationRequested();

        if (args.Length == 0)
        {
            await WriteUsageAsync(stderr).ConfigureAwait(false);
            return 1;
        }

        string command = args[0].Trim();
        if (IsHelpFlag(command))
        {
            await WriteUsageAsync(stdout).ConfigureAwait(false);
            return 0;
        }

        if (string.Equals(command, "--version", StringComparison.Ordinal)
            || string.Equals(command, "-v", StringComparison.Ordinal))
        {
            await WriteVersionAsync(stdout).ConfigureAwait(false);
            return 0;
        }

        IPqcRuntimeCapabilities effectiveCapabilities = pqcCapabilities ?? new RuntimePqcCapabilities();
        TimeProvider effectiveTimeProvider = timeProvider ?? TimeProvider.System;
        string[] subArgs = args[1..];

        return command.ToUpperInvariant() switch
        {
            "KEYGEN" => await KeygenCommand.ExecuteAsync(subArgs, stdout, stderr, effectiveCapabilities, cancellationToken).ConfigureAwait(false),
            "PACK" => await PackCommand.ExecuteAsync(subArgs, stdout, stderr, cancellationToken).ConfigureAwait(false),
            "SIGN" => await SignCommand.ExecuteAsync(subArgs, stdout, stderr, effectiveCapabilities, effectiveTimeProvider, cancellationToken).ConfigureAwait(false),
            "VERIFY" => await VerifyCommand.ExecuteAsync(subArgs, stdout, stderr, effectiveCapabilities, cancellationToken).ConfigureAwait(false),
            "REPO-INDEX" => await RepoIndexCommand.ExecuteAsync(subArgs, stdout, stderr, effectiveCapabilities, effectiveTimeProvider, cancellationToken).ConfigureAwait(false),
            _ => await WriteUnknownCommandAsync(command, stderr).ConfigureAwait(false),
        };
    }

    /// <summary>
    /// Determines whether <paramref name="arg"/> is a help option (<c>--help</c> or <c>-h</c>).
    /// </summary>
    /// <param name="arg">The argument token.</param>
    /// <returns><see langword="true"/> if the token requests help; otherwise, <see langword="false"/>.</returns>
    internal static bool IsHelpFlag(string arg) =>
        string.Equals(arg, "--help", StringComparison.Ordinal)
        || string.Equals(arg, "-h", StringComparison.Ordinal);

    /// <summary>
    /// Attempts to consume an option value either from <c>--flag=value</c> or the next argument in <paramref name="args"/>.
    /// </summary>
    /// <param name="args">The subcommand argument array.</param>
    /// <param name="index">The current index in <paramref name="args"/>; advanced if a separate value argument is consumed.</param>
    /// <param name="optionName">The canonical option name for diagnostics.</param>
    /// <param name="inlineValue">Any inline value parsed after <c>=</c>.</param>
    /// <param name="value">Receives the resolved option value.</param>
    /// <param name="error">Receives an error message if the value is missing or empty.</param>
    /// <returns><see langword="true"/> if a non-empty value was resolved; otherwise, <see langword="false"/>.</returns>
    internal static bool TryConsumeOptionValue(
        string[] args,
        ref int index,
        string optionName,
        string? inlineValue,
        out string value,
        out string error)
    {
        if (inlineValue is not null)
        {
            if (string.IsNullOrWhiteSpace(inlineValue))
            {
                value = string.Empty;
                error = $"Option '{optionName}' requires a non-empty value.";
                return false;
            }

            value = inlineValue;
            error = string.Empty;
            return true;
        }

        if ((index + 1) >= args.Length)
        {
            value = string.Empty;
            error = $"Option '{optionName}' requires a value.";
            return false;
        }

        index++;
        string nextValue = args[index];
        if (string.IsNullOrWhiteSpace(nextValue))
        {
            value = string.Empty;
            error = $"Option '{optionName}' requires a non-empty value.";
            return false;
        }

        value = nextValue;
        error = string.Empty;
        return true;
    }

    /// <summary>
    /// Splits a <c>--flag=value</c> token into its option name and optional inline value.
    /// </summary>
    /// <param name="token">The raw argument token.</param>
    /// <returns>The option name and optional inline value.</returns>
    internal static (string OptionName, string? InlineValue) SplitOptionToken(string token)
    {
        int equalsIndex = token.IndexOf('=', StringComparison.Ordinal);
        return equalsIndex < 0
            ? (token, null)
            : (token[..equalsIndex], token[(equalsIndex + 1)..]);
    }

    /// <summary>
    /// Validates that a key prefix name contains no path separators or traversal segments.
    /// </summary>
    /// <param name="name">The candidate file name prefix.</param>
    /// <returns><see langword="true"/> if safe; otherwise, <see langword="false"/>.</returns>
    internal static bool IsValidSafeFilePrefix(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        string trimmed = name.Trim();
        return !string.Equals(trimmed, ".", StringComparison.Ordinal)
            && !string.Equals(trimmed, "..", StringComparison.Ordinal)
            && !trimmed.Contains('/', StringComparison.Ordinal)
            && !trimmed.Contains('\\', StringComparison.Ordinal)
            && !trimmed.Contains(':', StringComparison.Ordinal);
    }

    /// <summary>
    /// Resolves and validates signing credentials from explicit key paths and/or a key directory while enforcing
    /// host PQC capabilities and <c>--strict-pqc</c> policies.
    /// </summary>
    /// <param name="explicitKeyPaths">Explicitly specified primary/fallback key file paths.</param>
    /// <param name="keyDirectory">Optional directory containing <c>{name}.pqc.key</c> and/or <c>{name}.key</c>.</param>
    /// <param name="keyNamePrefix">The key file prefix inside <paramref name="keyDirectory"/>.</param>
    /// <param name="strictPqc">Whether post-quantum signing is strictly required without classical fallback.</param>
    /// <param name="signatureService">The signature service bound to host PQC capabilities.</param>
    /// <param name="stderr">Error/warning writer.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>Success flag and resolved signing credentials ordered with PQC/hybrid keys first.</returns>
    internal static async Task<(bool Succeeded, IReadOnlyList<PluginSigningCredential> Credentials)> ResolveSigningCredentialsAsync(
        IReadOnlyList<string> explicitKeyPaths,
        string? keyDirectory,
        string keyNamePrefix,
        bool strictPqc,
        PluginSignatureService signatureService,
        TextWriter stderr,
        CancellationToken cancellationToken)
    {
        List<string> candidatePaths = [];
        HashSet<string> seenPaths = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

        foreach (string explicitPath in explicitKeyPaths)
        {
            string fullPath = Path.GetFullPath(explicitPath);
            if (!File.Exists(fullPath))
            {
                await stderr.WriteLineAsync($"Error: Signing key file not found: '{fullPath}'.").ConfigureAwait(false);
                return (false, []);
            }

            if (seenPaths.Add(fullPath))
            {
                candidatePaths.Add(fullPath);
            }
        }

        if (!string.IsNullOrWhiteSpace(keyDirectory))
        {
            if (!IsValidSafeFilePrefix(keyNamePrefix))
            {
                await stderr.WriteLineAsync($"Error: Invalid key prefix '{keyNamePrefix}'.").ConfigureAwait(false);
                return (false, []);
            }

            string fullKeyDir = Path.GetFullPath(keyDirectory);
            if (!Directory.Exists(fullKeyDir))
            {
                await stderr.WriteLineAsync($"Error: Key directory not found: '{fullKeyDir}'.").ConfigureAwait(false);
                return (false, []);
            }

            string trimmedName = keyNamePrefix.Trim();
            string pqcPath = Path.Combine(fullKeyDir, $"{trimmedName}.pqc.key");
            string classicalPath = Path.Combine(fullKeyDir, $"{trimmedName}.key");

            if (File.Exists(pqcPath) && seenPaths.Add(pqcPath))
            {
                candidatePaths.Add(pqcPath);
            }

            if (File.Exists(classicalPath) && seenPaths.Add(classicalPath))
            {
                candidatePaths.Add(classicalPath);
            }
        }

        if (candidatePaths.Count == 0)
        {
            await stderr.WriteLineAsync("Error: No signing keys provided or discovered. Specify --key, --fallback-key, or --key-dir.").ConfigureAwait(false);
            return (false, []);
        }

        List<PluginSigningCredential> pqcCredentials = [];
        List<PluginSigningCredential> classicalCredentials = [];
        HashSet<string> seenKeyIds = new(StringComparer.Ordinal);

        foreach (string keyPath in candidatePaths)
        {
            string privateKeyPem = await File.ReadAllTextAsync(keyPath, cancellationToken).ConfigureAwait(false);
            PluginSigningKeyMetadata metadata;
            try
            {
                metadata = PluginSignatureService.InspectPrivateKeyPem(privateKeyPem);
            }
            catch (PlatformNotSupportedException ex)
            {
                if (strictPqc)
                {
                    await stderr.WriteLineAsync($"Error: Post-quantum signing key '{keyPath}' is unsupported on this host and --strict-pqc is enabled: {ex.Message}").ConfigureAwait(false);
                    return (false, []);
                }

                await stderr.WriteLineAsync($"Warning: Skipping unsupported post-quantum key '{keyPath}': {ex.Message}").ConfigureAwait(false);
                continue;
            }
            catch (CryptographicException ex)
            {
                await stderr.WriteLineAsync($"Error: Invalid signing key '{keyPath}': {ex.Message}").ConfigureAwait(false);
                return (false, []);
            }

            if (PluginSignatureAlgorithms.IsPqcOrHybrid(metadata.Algorithm)
                && !signatureService.IsAlgorithmSupportedOnHost(metadata.Algorithm))
            {
                if (strictPqc)
                {
                    await stderr.WriteLineAsync($"Error: Signing key '{keyPath}' uses '{metadata.Algorithm}', which is unsupported on this host and --strict-pqc is enabled.").ConfigureAwait(false);
                    return (false, []);
                }

                await stderr.WriteLineAsync($"Warning: Skipping '{metadata.Algorithm}' key '{keyPath}' because this host runtime does not support it; falling back to classical keys if available.").ConfigureAwait(false);
                continue;
            }

            string dedupeKey = $"{metadata.KeyId}:{metadata.Algorithm}";
            if (!seenKeyIds.Add(dedupeKey))
            {
                continue;
            }

            PluginSigningCredential credential = new(metadata.KeyId, metadata.Algorithm, privateKeyPem);
            if (PluginSignatureAlgorithms.IsPqcOrHybrid(metadata.Algorithm))
            {
                pqcCredentials.Add(credential);
            }
            else
            {
                classicalCredentials.Add(credential);
            }
        }

        List<PluginSigningCredential> orderedCredentials = [.. pqcCredentials, .. classicalCredentials];
        if (orderedCredentials.Count == 0)
        {
            await stderr.WriteLineAsync("Error: No usable signing keys remain for the current host runtime.").ConfigureAwait(false);
            return (false, []);
        }

        if (strictPqc && pqcCredentials.Count == 0)
        {
            await stderr.WriteLineAsync("Error: --strict-pqc requires at least one host-supported post-quantum or composite hybrid signing key.").ConfigureAwait(false);
            return (false, []);
        }

        return (true, orderedCredentials);
    }

    /// <summary>
    /// Writes an unknown-command error and usage instructions to <paramref name="stderr"/>.
    /// </summary>
    /// <param name="command">The unrecognized subcommand token.</param>
    /// <param name="stderr">The error output writer.</param>
    /// <returns>Exit code <c>1</c>.</returns>
    private static async Task<int> WriteUnknownCommandAsync(string command, TextWriter stderr)
    {
        await stderr.WriteLineAsync($"Error: Unknown command '{command}'.").ConfigureAwait(false);
        await WriteUsageAsync(stderr).ConfigureAwait(false);
        return 1;
    }

    /// <summary>
    /// Writes the CLI tool version string to <paramref name="output"/>.
    /// </summary>
    /// <param name="output">The target output writer.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous write operation.</returns>
    private static Task WriteVersionAsync(TextWriter output)
    {
        Assembly assembly = typeof(PluginCliApplication).Assembly;
        AssemblyInformationalVersionAttribute? infoAttr = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
        string version = infoAttr?.InformationalVersion
            ?? assembly.GetName().Version?.ToString()
            ?? "1.0.0";
        return output.WriteLineAsync($"streamactions-plugin {version}");
    }

    /// <summary>
    /// Writes top-level CLI usage documentation to <paramref name="output"/>.
    /// </summary>
    /// <param name="output">The target output writer.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous write operation.</returns>
    private static Task WriteUsageAsync(TextWriter output) =>
        output.WriteLineAsync(
            """
            StreamActions Plugin Packaging & Signing CLI (streamactions-plugin)

            Usage:
              streamactions-plugin <command> [options]
              streamactions-plugin --help | -h | --version

            Commands:
              keygen      Generate PQC-first and/or classical plugin signing key pairs
              pack        Validate manifest & assemblies and create a deterministic .saplugin archive
              sign        Create a detached schemaVersion 2 .saplugin.sig multi-signature envelope
              verify      Verify a .saplugin archive, manifest, API compatibility, and signature offline
              repo-index  Build and co-sign a plugin repository index.json and index.json.sig

            Run 'streamactions-plugin <command> --help' for command-specific options.
            """);
}
