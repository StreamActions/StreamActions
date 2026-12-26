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

using Microsoft.Extensions.Options;
using StreamActions.Core.Configuration;
using System.Text.Json;

namespace StreamActions.Core.Plugins;

/// <summary>
/// Atomically mirrors public-only <see cref="PluginTrustedKey"/> entries to <c>{ConfigDir}/plugin-trusted-keys.json</c>
/// so pre-database startup plugin verification can evaluate signatures without requiring EF Core DI.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="PluginTrustedKeyMirror"/> class.
/// </remarks>
/// <param name="bootstrapOptions">Host bootstrap options providing <see cref="PathBootstrapOptions.ConfigDir"/>.</param>
/// <param name="timeProvider">Optional time provider for UTC mirror timestamps.</param>
public sealed class PluginTrustedKeyMirror(
    IOptions<BootstrapOptions> bootstrapOptions,
    TimeProvider? timeProvider = null) : IDisposable
{
    /// <summary>
    /// Current schema version written to the public trusted key mirror JSON file.
    /// </summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>
    /// Time provider used for mirror update timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <summary>
    /// Semaphore serializing atomic file writes to prevent concurrent rename races.
    /// </summary>
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    /// <summary>
    /// Gets the full path to the public-only trusted key mirror JSON file.
    /// </summary>
    public string MirrorFilePath { get => PluginStagingLayout.GetTrustedKeysMirrorPath(field); } = (bootstrapOptions ?? throw new ArgumentNullException(nameof(bootstrapOptions))).Value.Paths.ConfigDir;

    /// <summary>
    /// Atomically writes the supplied public keys to <see cref="MirrorFilePath"/>, strictly rejecting any private key material.
    /// </summary>
    /// <param name="keys">The trusted public keys to mirror.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous write operation.</returns>
    public async ValueTask SyncAsync(
        IReadOnlyCollection<PluginTrustedKey> keys,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(keys);
        cancellationToken.ThrowIfCancellationRequested();

        List<PluginTrustedKey> publicKeys = new(keys.Count);
        foreach (PluginTrustedKey key in keys)
        {
            if (key is null)
            {
                continue;
            }

            if (ContainsPrivateKeyPem(key.PublicKeyPem))
            {
                throw new InvalidOperationException($"Trusted key '{key.KeyId}' contains private key material and cannot be written to the public key mirror.");
            }

            // Explicit projection guarantees only public metadata is ever serialized.
            publicKeys.Add(new PluginTrustedKey(
                key.KeyId.Trim(),
                key.PublisherId.Trim(),
                key.Algorithm.Trim(),
                key.PublicKeyPem.Trim(),
                key.IsRevoked,
                key.AddedAtUtc,
                key.Notes));
        }

        publicKeys.Sort(static (left, right) => StringComparer.Ordinal.Compare(left.KeyId, right.KeyId));

        TrustedKeyMirrorDocument document = new(
            CurrentSchemaVersion,
            this._timeProvider.GetUtcNow(),
            publicKeys);

        await this._writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            string targetPath = this.MirrorFilePath;
            string? directory = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(directory))
            {
                _ = Directory.CreateDirectory(directory);
            }

            string tempPath = Path.Combine(
                directory ?? ".",
                $"{PluginStagingLayout.TrustedKeysMirrorFileName}.{Guid.NewGuid():N}.tmp");

            try
            {
                byte[] jsonBytes = JsonSerializer.SerializeToUtf8Bytes(document, PluginStagingLayout.JsonOptions);
                await File.WriteAllBytesAsync(tempPath, jsonBytes, cancellationToken).ConfigureAwait(false);
                File.Move(tempPath, targetPath, overwrite: true);
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    try
                    {
                        File.Delete(tempPath);
                    }
                    catch (IOException)
                    {
                        // Best-effort temp file cleanup.
                    }
                }
            }
        }
        finally
        {
            _ = this._writeLock.Release();
        }
    }

    /// <summary>
    /// Reads the mirrored public trusted keys from <see cref="MirrorFilePath"/>, returning an empty list if absent.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The mirrored <see cref="PluginTrustedKey"/> entries.</returns>
    public async ValueTask<IReadOnlyList<PluginTrustedKey>> ReadKeysAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string targetPath = this.MirrorFilePath;
        if (!File.Exists(targetPath))
        {
            return [];
        }

        byte[] bytes = await File.ReadAllBytesAsync(targetPath, cancellationToken).ConfigureAwait(false);
        TrustedKeyMirrorDocument? document = JsonSerializer.Deserialize<TrustedKeyMirrorDocument>(bytes, PluginStagingLayout.JsonOptions);
        return FilterValidPublicKeys(document?.Keys);
    }

    /// <summary>
    /// Synchronously reads the mirrored public trusted keys from <see cref="MirrorFilePath"/> for pre-database startup loaders.
    /// </summary>
    /// <returns>The mirrored <see cref="PluginTrustedKey"/> entries.</returns>
    public IReadOnlyList<PluginTrustedKey> ReadKeys()
    {
        string targetPath = this.MirrorFilePath;
        if (!File.Exists(targetPath))
        {
            return [];
        }

        byte[] bytes = File.ReadAllBytes(targetPath);
        TrustedKeyMirrorDocument? document = JsonSerializer.Deserialize<TrustedKeyMirrorDocument>(bytes, PluginStagingLayout.JsonOptions);
        return FilterValidPublicKeys(document?.Keys);
    }

    /// <inheritdoc/>
    public void Dispose() => this._writeLock.Dispose();

    /// <summary>
    /// Filters out null entries or any malformed entry containing private key markers.
    /// </summary>
    /// <param name="keys">The deserialized keys.</param>
    /// <returns>Valid public-only <see cref="PluginTrustedKey"/> entries.</returns>
    private static List<PluginTrustedKey> FilterValidPublicKeys(IReadOnlyList<PluginTrustedKey>? keys)
    {
        if (keys is null || keys.Count == 0)
        {
            return [];
        }

        List<PluginTrustedKey> filtered = new(keys.Count);
        foreach (PluginTrustedKey key in keys)
        {
            if (key is null || string.IsNullOrWhiteSpace(key.KeyId) || string.IsNullOrWhiteSpace(key.PublicKeyPem))
            {
                continue;
            }

            if (ContainsPrivateKeyPem(key.PublicKeyPem))
            {
                continue;
            }

            filtered.Add(key);
        }

        return filtered;
    }

    /// <summary>
    /// Detects whether a PEM string contains private key headers.
    /// </summary>
    /// <param name="pem">The PEM string to inspect.</param>
    /// <returns><see langword="true"/> if private key markers are present; otherwise, <see langword="false"/>.</returns>
    private static bool ContainsPrivateKeyPem(string? pem) =>
        !string.IsNullOrWhiteSpace(pem)
        && pem.Contains("PRIVATE KEY", StringComparison.OrdinalIgnoreCase);
}
