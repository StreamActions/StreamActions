/*
 * This file is part of StreamActions.
 * Copyright © 2019-2027 StreamActions Team (streamactions.github.io)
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
using StreamActions.Core.Storage;

namespace StreamActions.Core.Overlays;

/// <summary>
/// S3- and MinIO-compatible <see cref="IMediaBlobStore"/> implementation using <see cref="S3SigV4ClientHelper"/> and zero-dependency AWS Signature V4 signing.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="S3MediaBlobStore"/> class.
/// </remarks>
/// <param name="bootstrapOptions">Host bootstrap options containing <see cref="MediaStorageBootstrapOptions"/>.</param>
/// <param name="httpClient">Optional <see cref="HttpClient"/> instance; when <see langword="null"/>, an internal client is created and owned.</param>
/// <param name="timeProvider">Optional time provider (defaults to <see cref="TimeProvider.System"/>).</param>
/// <exception cref="ArgumentException">Thrown when required S3 configuration settings are missing or invalid.</exception>
public sealed class S3MediaBlobStore(
    IOptions<BootstrapOptions> bootstrapOptions,
    HttpClient? httpClient = null,
    TimeProvider? timeProvider = null) : IMediaBlobStore, IDisposable
{
    /// <summary>
    /// Shared S3 Signature V4 HTTP client helper.
    /// </summary>
    private readonly S3SigV4ClientHelper _helper = new(bootstrapOptions, httpClient, timeProvider);

    /// <inheritdoc />
    public ValueTask WriteIfMissingAsync(
        Guid workspaceId,
        string sha256,
        Stream content,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        Uri objectUri = this.BuildObjectUri(workspaceId, sha256);
        return this._helper.PutBytesIfMissingAsync(objectUri, content, cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask<Stream?> OpenReadAsync(
        Guid workspaceId,
        string sha256,
        CancellationToken cancellationToken = default)
    {
        Uri objectUri = this.BuildObjectUri(workspaceId, sha256);
        return this._helper.OpenReadAsync(objectUri, cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask<bool> ExistsAsync(
        Guid workspaceId,
        string sha256,
        CancellationToken cancellationToken = default)
    {
        Uri objectUri = this.BuildObjectUri(workspaceId, sha256);
        return this._helper.HeadExistsAsync(objectUri, cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask<bool> DeleteIfUnusedAsync(
        Guid workspaceId,
        string sha256,
        CancellationToken cancellationToken = default)
    {
        Uri objectUri = this.BuildObjectUri(workspaceId, sha256);
        return this._helper.DeleteAsync(objectUri, cancellationToken);
    }

    /// <inheritdoc />
    public void Dispose() => this._helper.Dispose();

    /// <summary>
    /// Validates the workspace identifier and SHA-256 digest and constructs the target S3 object URI.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="sha256">The 64-character lowercase hexadecimal SHA-256 digest.</param>
    /// <returns>The resolved absolute S3 object URI.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="workspaceId"/> is empty or <paramref name="sha256"/> is invalid.</exception>
    internal Uri BuildObjectUri(Guid workspaceId, string sha256) =>
        workspaceId == Guid.Empty
            ? throw new ArgumentException("Workspace identifier cannot be empty.", nameof(workspaceId))
            : !S3SigV4ClientHelper.IsValidLowercaseSha256Hex(sha256)
            ? throw new ArgumentException("SHA-256 digest must be exactly 64 lowercase hexadecimal characters.", nameof(sha256))
            : this._helper.BuildObjectUri([workspaceId.ToString("N"), sha256]);
}
