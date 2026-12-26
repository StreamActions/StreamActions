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
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;

namespace StreamActions.Core.Overlays;

/// <summary>
/// S3- and MinIO-compatible <see cref="IMediaBlobStore"/> implementation using <see cref="HttpClient"/> and zero-dependency AWS Signature V4 signing.
/// </summary>
public sealed class S3MediaBlobStore : IMediaBlobStore, IDisposable
{
    /// <summary>
    /// Lowercase hexadecimal SHA-256 digest of an empty payload.
    /// </summary>
    private const string _emptyPayloadSha256Hex = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";

    /// <summary>
    /// AWS service name used in SigV4 credential scopes for S3 object operations.
    /// </summary>
    private const string _awsService = "s3";

    /// <summary>
    /// AWS SigV4 signature algorithm identifier.
    /// </summary>
    private const string _sigV4Algorithm = "AWS4-HMAC-SHA256";

    /// <summary>
    /// Configured S3 endpoint URI.
    /// </summary>
    private readonly Uri _endpointUri;

    /// <summary>
    /// Target S3 bucket name.
    /// </summary>
    private readonly string _bucket;

    /// <summary>
    /// Configured AWS signing region.
    /// </summary>
    private readonly string _region;

    /// <summary>
    /// S3 access key identifier.
    /// </summary>
    private readonly string _accessKeyId;

    /// <summary>
    /// S3 secret access key.
    /// </summary>
    private readonly string _secretAccessKey;

    /// <summary>
    /// Normalized optional key prefix segments (without leading or trailing slashes).
    /// </summary>
    private readonly string[] _keyPrefixSegments;

    /// <summary>
    /// Indicates whether path-style S3 URLs are used instead of virtual-host-style URLs.
    /// </summary>
    private readonly bool _forcePathStyle;

    /// <summary>
    /// HTTP client used to issue signed S3 requests.
    /// </summary>
    private readonly HttpClient _httpClient;

    /// <summary>
    /// Indicates whether this instance owns <see cref="_httpClient"/> and should dispose it.
    /// </summary>
    private readonly bool _ownsHttpClient;

    /// <summary>
    /// Time provider used for deterministic SigV4 request timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Disposal state flag (<c>0</c> when active, <c>1</c> when disposed).
    /// </summary>
    private int _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="S3MediaBlobStore"/> class.
    /// </summary>
    /// <param name="bootstrapOptions">Host bootstrap options containing <see cref="MediaStorageBootstrapOptions"/>.</param>
    /// <param name="httpClient">Optional <see cref="HttpClient"/> instance; when <see langword="null"/>, an internal client is created and owned.</param>
    /// <param name="timeProvider">Optional time provider (defaults to <see cref="TimeProvider.System"/>).</param>
    /// <exception cref="ArgumentException">Thrown when required S3 configuration settings are missing or invalid.</exception>
    public S3MediaBlobStore(
        IOptions<BootstrapOptions> bootstrapOptions,
        HttpClient? httpClient = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(bootstrapOptions);

        MediaStorageBootstrapOptions mediaOptions = bootstrapOptions.Value.MediaStorage;
        if (string.IsNullOrWhiteSpace(mediaOptions.Endpoint)
            || !Uri.TryCreate(mediaOptions.Endpoint.Trim(), UriKind.Absolute, out Uri? parsedEndpoint)
            || (parsedEndpoint.Scheme != Uri.UriSchemeHttp && parsedEndpoint.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException("Bootstrap:MediaStorage:Endpoint must be a valid absolute HTTP or HTTPS URI.", nameof(bootstrapOptions));
        }

        if (string.IsNullOrWhiteSpace(mediaOptions.Bucket))
        {
            throw new ArgumentException("Bootstrap:MediaStorage:Bucket is required for S3 media storage.", nameof(bootstrapOptions));
        }

        if (string.IsNullOrWhiteSpace(mediaOptions.AccessKeyId))
        {
            throw new ArgumentException("Bootstrap:MediaStorage:AccessKeyId is required for S3 media storage.", nameof(bootstrapOptions));
        }

        if (string.IsNullOrWhiteSpace(mediaOptions.SecretAccessKey))
        {
            throw new ArgumentException("Bootstrap:MediaStorage:SecretAccessKey is required for S3 media storage.", nameof(bootstrapOptions));
        }

        this._endpointUri = parsedEndpoint;
        this._bucket = mediaOptions.Bucket.Trim();
        this._region = string.IsNullOrWhiteSpace(mediaOptions.Region)
            ? "us-east-1"
            : mediaOptions.Region.Trim();
        this._accessKeyId = mediaOptions.AccessKeyId.Trim();
        this._secretAccessKey = mediaOptions.SecretAccessKey;
        this._forcePathStyle = mediaOptions.ForcePathStyle;
        this._keyPrefixSegments = string.IsNullOrWhiteSpace(mediaOptions.KeyPrefix)
            ? []
            : mediaOptions.KeyPrefix.Trim().Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (httpClient is null)
        {
            this._httpClient = new HttpClient();
            this._ownsHttpClient = true;
        }
        else
        {
            this._httpClient = httpClient;
            this._ownsHttpClient = false;
        }

        this._timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async ValueTask WriteIfMissingAsync(
        Guid workspaceId,
        string sha256,
        Stream content,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);
        ArgumentNullException.ThrowIfNull(content);

        Uri objectUri = this.BuildObjectUri(workspaceId, sha256);

        using HttpRequestMessage headRequest = this.CreateSignedRequest(HttpMethod.Head, objectUri, payload: null);
        using HttpResponseMessage headResponse = await this._httpClient
            .SendAsync(headRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        if (headResponse.IsSuccessStatusCode)
        {
            return;
        }

        if (headResponse.StatusCode != HttpStatusCode.NotFound)
        {
            _ = headResponse.EnsureSuccessStatusCode();
        }

        byte[] payloadBytes = await ReadStreamBytesAsync(content, cancellationToken).ConfigureAwait(false);
        using HttpRequestMessage putRequest = this.CreateSignedRequest(HttpMethod.Put, objectUri, payloadBytes);
        using HttpResponseMessage putResponse = await this._httpClient
            .SendAsync(putRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        if (putResponse.StatusCode is HttpStatusCode.OK
            or HttpStatusCode.NoContent
            or HttpStatusCode.Conflict
            or HttpStatusCode.PreconditionFailed)
        {
            return;
        }

        _ = putResponse.EnsureSuccessStatusCode();
    }

    /// <inheritdoc />
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "Ownership of the HttpResponseMessage transfers to the returned HttpResponseStreamWrapper.")]
    public async ValueTask<Stream?> OpenReadAsync(
        Guid workspaceId,
        string sha256,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);

        Uri objectUri = this.BuildObjectUri(workspaceId, sha256);
        using HttpRequestMessage getRequest = this.CreateSignedRequest(HttpMethod.Get, objectUri, payload: null);
        HttpResponseMessage response = await this._httpClient
            .SendAsync(getRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            response.Dispose();
            return null;
        }

        if (!response.IsSuccessStatusCode)
        {
            try
            {
                _ = response.EnsureSuccessStatusCode();
            }
            finally
            {
                response.Dispose();
            }
        }

        Stream responseStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        return new HttpResponseStreamWrapper(response, responseStream);
    }

    /// <inheritdoc />
    public async ValueTask<bool> ExistsAsync(
        Guid workspaceId,
        string sha256,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);

        Uri objectUri = this.BuildObjectUri(workspaceId, sha256);
        using HttpRequestMessage headRequest = this.CreateSignedRequest(HttpMethod.Head, objectUri, payload: null);
        using HttpResponseMessage response = await this._httpClient
            .SendAsync(headRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        if (response.IsSuccessStatusCode)
        {
            return true;
        }

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }

        _ = response.EnsureSuccessStatusCode();
        return false;
    }

    /// <inheritdoc />
    public async ValueTask<bool> DeleteIfUnusedAsync(
        Guid workspaceId,
        string sha256,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);

        Uri objectUri = this.BuildObjectUri(workspaceId, sha256);
        using HttpRequestMessage deleteRequest = this.CreateSignedRequest(HttpMethod.Delete, objectUri, payload: null);
        using HttpResponseMessage response = await this._httpClient
            .SendAsync(deleteRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        if (response.StatusCode is HttpStatusCode.OK or HttpStatusCode.NoContent)
        {
            return true;
        }

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }

        _ = response.EnsureSuccessStatusCode();
        return false;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        if (this._ownsHttpClient)
        {
            this._httpClient.Dispose();
        }
    }

    /// <summary>
    /// Validates the workspace identifier and SHA-256 digest and constructs the target S3 object URI.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="sha256">The 64-character lowercase hexadecimal SHA-256 digest.</param>
    /// <returns>The resolved absolute S3 object URI.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="workspaceId"/> is empty or <paramref name="sha256"/> is invalid.</exception>
    internal Uri BuildObjectUri(Guid workspaceId, string sha256)
    {
        if (workspaceId == Guid.Empty)
        {
            throw new ArgumentException("Workspace identifier cannot be empty.", nameof(workspaceId));
        }

        if (!IsValidLowercaseSha256Hex(sha256))
        {
            throw new ArgumentException("SHA-256 digest must be exactly 64 lowercase hexadecimal characters.", nameof(sha256));
        }

        List<string> pathSegments = [];
        string basePath = this._endpointUri.AbsolutePath.Trim('/');
        if (!string.IsNullOrEmpty(basePath))
        {
            pathSegments.AddRange(basePath.Split('/', StringSplitOptions.RemoveEmptyEntries));
        }

        if (this._forcePathStyle)
        {
            pathSegments.Add(Uri.EscapeDataString(this._bucket));
        }

        foreach (string prefixSegment in this._keyPrefixSegments)
        {
            pathSegments.Add(Uri.EscapeDataString(prefixSegment));
        }

        pathSegments.Add(workspaceId.ToString("N"));
        pathSegments.Add(sha256);

        string targetHost = this._forcePathStyle
            ? this._endpointUri.Host
            : $"{this._bucket}.{this._endpointUri.Host}";

        UriBuilder builder = new(this._endpointUri)
        {
            Host = targetHost,
            Path = "/" + string.Join('/', pathSegments),
            Query = string.Empty,
            Fragment = string.Empty,
        };

        return builder.Uri;
    }

    /// <summary>
    /// Creates an <see cref="HttpRequestMessage"/> signed with AWS Signature Version 4 headers.
    /// </summary>
    /// <param name="method">The HTTP method.</param>
    /// <param name="requestUri">The target object URI.</param>
    /// <param name="payload">Optional binary payload for <c>PUT</c> uploads.</param>
    /// <returns>A signed <see cref="HttpRequestMessage"/>.</returns>
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The returned HttpRequestMessage owns its ByteArrayContent and is disposed by the caller.")]
    private HttpRequestMessage CreateSignedRequest(HttpMethod method, Uri requestUri, byte[]? payload)
    {
        DateTimeOffset timestamp = this._timeProvider.GetUtcNow().ToUniversalTime();
        string amzDate = timestamp.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        string dateStamp = timestamp.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

        string payloadHashHex = payload is null
            ? _emptyPayloadSha256Hex
            : Convert.ToHexStringLower(SHA256.HashData(payload));

        string hostHeader = requestUri.Authority;
        string canonicalUri = requestUri.AbsolutePath;
        string canonicalHeaders =
            $"host:{hostHeader}\n" +
            $"x-amz-content-sha256:{payloadHashHex}\n" +
            $"x-amz-date:{amzDate}\n";
        const string signedHeaders = "host;x-amz-content-sha256;x-amz-date";

        string canonicalRequest =
            $"{method.Method}\n" +
            $"{canonicalUri}\n" +
            "\n" +
            $"{canonicalHeaders}\n" +
            $"{signedHeaders}\n" +
            $"{payloadHashHex}";

        string canonicalRequestHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalRequest)));
        string credentialScope = $"{dateStamp}/{this._region}/{_awsService}/aws4_request";
        string stringToSign =
            $"{_sigV4Algorithm}\n" +
            $"{amzDate}\n" +
            $"{credentialScope}\n" +
            $"{canonicalRequestHash}";

        byte[] signingKey = DeriveSigningKey(this._secretAccessKey, dateStamp, this._region);
        string signature = Convert.ToHexStringLower(HMACSHA256.HashData(signingKey, Encoding.UTF8.GetBytes(stringToSign)));
        string authorizationHeader =
            $"{_sigV4Algorithm} Credential={this._accessKeyId}/{credentialScope}, SignedHeaders={signedHeaders}, Signature={signature}";

        HttpRequestMessage request = new(method, requestUri);
        request.Headers.Host = hostHeader;
        _ = request.Headers.TryAddWithoutValidation("x-amz-date", amzDate);
        _ = request.Headers.TryAddWithoutValidation("x-amz-content-sha256", payloadHashHex);
        _ = request.Headers.TryAddWithoutValidation("Authorization", authorizationHeader);

        if (payload is not null)
        {
            ByteArrayContent byteContent = new(payload);
            byteContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            request.Content = byteContent;
        }

        return request;
    }

    /// <summary>
    /// Derives the AWS Signature Version 4 HMAC-SHA256 signing key for the target date and region.
    /// </summary>
    /// <param name="secretAccessKey">The S3 secret access key.</param>
    /// <param name="dateStamp">The UTC date stamp in <c>yyyyMMdd</c> format.</param>
    /// <param name="region">The target AWS region.</param>
    /// <returns>The derived 32-byte signing key.</returns>
    private static byte[] DeriveSigningKey(string secretAccessKey, string dateStamp, string region)
    {
        byte[] kSecret = Encoding.UTF8.GetBytes("AWS4" + secretAccessKey);
        byte[] kDate = HMACSHA256.HashData(kSecret, Encoding.UTF8.GetBytes(dateStamp));
        byte[] kRegion = HMACSHA256.HashData(kDate, Encoding.UTF8.GetBytes(region));
        byte[] kService = HMACSHA256.HashData(kRegion, Encoding.UTF8.GetBytes(_awsService));
        return HMACSHA256.HashData(kService, Encoding.UTF8.GetBytes("aws4_request"));
    }

    /// <summary>
    /// Reads all bytes from <paramref name="content"/> into a contiguous buffer for payload SHA-256 signing.
    /// </summary>
    /// <param name="content">The source stream.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The buffered payload bytes.</returns>
    private static async ValueTask<byte[]> ReadStreamBytesAsync(Stream content, CancellationToken cancellationToken)
    {
        if (content is MemoryStream memoryStream && memoryStream.TryGetBuffer(out ArraySegment<byte> segment))
        {
            int offset = (int)memoryStream.Position;
            int remaining = segment.Count - offset;
            byte[] copy = new byte[remaining];
            Buffer.BlockCopy(segment.Array!, segment.Offset + offset, copy, 0, remaining);
            memoryStream.Position = memoryStream.Length;
            return copy;
        }

        using MemoryStream buffer = new();
        await content.CopyToAsync(buffer, 64 * 1024, cancellationToken).ConfigureAwait(false);
        return buffer.ToArray();
    }

    /// <summary>
    /// Validates that <paramref name="sha256"/> consists of exactly 64 lowercase ASCII hexadecimal digits.
    /// </summary>
    /// <param name="sha256">The candidate digest string.</param>
    /// <returns><see langword="true"/> when valid; otherwise, <see langword="false"/>.</returns>
    private static bool IsValidLowercaseSha256Hex(string? sha256)
    {
        if (string.IsNullOrEmpty(sha256) || sha256.Length != 64)
        {
            return false;
        }

        foreach (char ch in sha256)
        {
            if (ch is not ((>= '0' and <= '9') or (>= 'a' and <= 'f')))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Stream wrapper that ties the lifetime of an <see cref="HttpResponseMessage"/> to its content stream.
    /// </summary>
    /// <param name="response">The owning HTTP response message.</param>
    /// <param name="innerStream">The underlying response content stream.</param>
    private sealed class HttpResponseStreamWrapper(HttpResponseMessage response, Stream innerStream) : Stream
    {
        /// <summary>
        /// Owning HTTP response message disposed when this stream closes.
        /// </summary>
        private readonly HttpResponseMessage _response = response;

        /// <summary>
        /// Underlying readable response content stream.
        /// </summary>
        private readonly Stream _innerStream = innerStream;

        /// <summary>
        /// Disposal state flag (<c>0</c> when active, <c>1</c> when disposed).
        /// </summary>
        private int _disposed;

        /// <inheritdoc />
        public override bool CanRead => this._innerStream.CanRead;

        /// <inheritdoc />
        public override bool CanSeek => this._innerStream.CanSeek;

        /// <inheritdoc />
        public override bool CanWrite => this._innerStream.CanWrite;

        /// <inheritdoc />
        public override long Length => this._innerStream.Length;

        /// <inheritdoc />
        public override long Position
        {
            get => this._innerStream.Position;
            set => this._innerStream.Position = value;
        }

        /// <inheritdoc />
        public override void Flush() => this._innerStream.Flush();

        /// <inheritdoc />
        public override Task FlushAsync(CancellationToken cancellationToken) =>
            this._innerStream.FlushAsync(cancellationToken);

        /// <inheritdoc />
        public override int Read(byte[] buffer, int offset, int count) =>
            this._innerStream.Read(buffer, offset, count);

        /// <inheritdoc />
        public override int Read(Span<byte> buffer) =>
            this._innerStream.Read(buffer);

        /// <inheritdoc />
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            this._innerStream.ReadAsync(buffer, offset, count, cancellationToken);

        /// <inheritdoc />
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            this._innerStream.ReadAsync(buffer, cancellationToken);

        /// <inheritdoc />
        public override long Seek(long offset, SeekOrigin origin) =>
            this._innerStream.Seek(offset, origin);

        /// <inheritdoc />
        public override void SetLength(long value) =>
            this._innerStream.SetLength(value);

        /// <inheritdoc />
        public override void Write(byte[] buffer, int offset, int count) =>
            this._innerStream.Write(buffer, offset, count);

        /// <inheritdoc />
        public override async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref this._disposed, 1) == 0)
            {
                await this._innerStream.DisposeAsync().ConfigureAwait(false);
                this._response.Dispose();
            }

            await base.DisposeAsync().ConfigureAwait(false);
        }

        /// <inheritdoc />
        protected override void Dispose(bool disposing)
        {
            if (disposing && Interlocked.Exchange(ref this._disposed, 1) == 0)
            {
                this._innerStream.Dispose();
                this._response.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
