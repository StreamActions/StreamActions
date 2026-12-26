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

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StreamActions.Core.Configuration;
using StreamActions.Core.Http;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text.Json;

namespace StreamActions.Core.Plugins;

/// <summary>
/// Manages remote plugin repositories, trusted publisher signing keys, catalog queries,
/// and verified staging of external <c>.saplugin</c> installations, updates, and removals.
/// </summary>
public sealed partial class PluginRepositoryManager : IPluginRepositoryManager
{
    /// <summary>
    /// Maximum permitted size of a remote repository catalog index JSON document (10 MiB).
    /// </summary>
    private const long _maxIndexBytes = 10L * 1024L * 1024L;

    /// <summary>
    /// Maximum permitted size of a detached <c>.saplugin.sig</c> or <c>index.json.sig</c> envelope (1 MiB).
    /// </summary>
    private const long _maxSignatureBytes = 1024L * 1024L;

    /// <summary>
    /// Rejection message returned when host security policy disables external plugins.
    /// </summary>
    private const string _externalPluginsDisabledMessage =
        "External plugins are disabled by host security policy (Bootstrap:Security:DisableExternalPlugins).";

    /// <summary>
    /// Backing store for configured plugin repositories and trusted publisher keys.
    /// </summary>
    private readonly IPluginRepositoryStore _repositoryStore;

    /// <summary>
    /// SSRF-hardened external HTTP client used for repository catalog and package downloads.
    /// </summary>
    private readonly ISafeExternalHttpClient _httpClient;

    /// <summary>
    /// Cryptographic signature service used to verify index and package envelopes.
    /// </summary>
    private readonly PluginSignatureService _signatureService;

    /// <summary>
    /// Archive validator used for structural, manifest, API compatibility, and signature checks.
    /// </summary>
    private readonly PluginArchiveValidator _archiveValidator;

    /// <summary>
    /// Host bootstrap options providing directory paths and immutable security ceilings.
    /// </summary>
    private readonly IOptions<BootstrapOptions> _bootstrapOptions;

    /// <summary>
    /// Pre-database public-only trusted key mirror kept synchronized with key mutations.
    /// </summary>
    private readonly PluginTrustedKeyMirror _trustedKeyMirror;

    /// <summary>
    /// Logger for repository and staging diagnostics.
    /// </summary>
    private readonly ILogger<PluginRepositoryManager> _logger;

    /// <summary>
    /// Optional runtime plugin manager exposing loaded plugins and trust decisions.
    /// </summary>
    private readonly IPluginManager? _pluginManager;

    /// <summary>
    /// Optional startup external plugin runtime registry providing digests, signature metadata, and load errors.
    /// </summary>
    private readonly IExternalPluginRuntimeRegistry? _runtimeRegistry;

    /// <summary>
    /// Time provider used for staging timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Effective host plugin SDK API version used for compatibility checks.
    /// </summary>
    private readonly Version _hostApiVersion;

    /// <summary>
    /// Effective running host semantic version used for <c>minHostVersion</c> checks.
    /// </summary>
    private readonly Version _hostVersion;

    /// <summary>
    /// Test-only flag permitting plain HTTP repository/package URLs against ephemeral local mock servers.
    /// </summary>
    private readonly bool _allowInsecureHttpForTests;

    /// <summary>
    /// Tracks whether any staged operation was performed during this process lifetime.
    /// </summary>
    private volatile bool _hasPendingRestart;

    /// <summary>
    /// Initializes a new instance of the <see cref="PluginRepositoryManager"/> class for dependency injection.
    /// </summary>
    /// <param name="repositoryStore">The repository and trusted key persistence store.</param>
    /// <param name="httpClient">The SSRF-hardened external HTTP client.</param>
    /// <param name="signatureService">The plugin signature verification service.</param>
    /// <param name="archiveValidator">The plugin archive validator.</param>
    /// <param name="bootstrapOptions">The host bootstrap options.</param>
    /// <param name="trustedKeyMirror">The public-only trusted key mirror.</param>
    /// <param name="logger">The logger instance.</param>
    /// <param name="pluginManager">Optional loaded plugin manager.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="runtimeRegistry">Optional startup external plugin runtime registry.</param>
    [ActivatorUtilitiesConstructor]
    public PluginRepositoryManager(
        IPluginRepositoryStore repositoryStore,
        ISafeExternalHttpClient httpClient,
        PluginSignatureService signatureService,
        PluginArchiveValidator archiveValidator,
        IOptions<BootstrapOptions> bootstrapOptions,
        PluginTrustedKeyMirror trustedKeyMirror,
        ILogger<PluginRepositoryManager> logger,
        IPluginManager? pluginManager = null,
        TimeProvider? timeProvider = null,
        IExternalPluginRuntimeRegistry? runtimeRegistry = null)
        : this(
            repositoryStore,
            httpClient,
            signatureService,
            archiveValidator,
            bootstrapOptions,
            trustedKeyMirror,
            logger,
            pluginManager,
            timeProvider,
            hostApiVersion: null,
            hostVersion: null,
            allowInsecureHttpForTests: false,
            runtimeRegistry: runtimeRegistry)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PluginRepositoryManager"/> class with explicit test overrides.
    /// </summary>
    /// <param name="repositoryStore">The repository and trusted key persistence store.</param>
    /// <param name="httpClient">The SSRF-hardened external HTTP client.</param>
    /// <param name="signatureService">The plugin signature verification service.</param>
    /// <param name="archiveValidator">The plugin archive validator.</param>
    /// <param name="bootstrapOptions">The host bootstrap options.</param>
    /// <param name="trustedKeyMirror">The public-only trusted key mirror.</param>
    /// <param name="logger">The logger instance.</param>
    /// <param name="pluginManager">Optional loaded plugin manager.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="hostApiVersion">Optional host plugin SDK API version override.</param>
    /// <param name="hostVersion">Optional host version override.</param>
    /// <param name="allowInsecureHttpForTests">Test seam allowing plain <c>http://</c> repository URLs.</param>
    /// <param name="runtimeRegistry">Optional startup external plugin runtime registry.</param>
    internal PluginRepositoryManager(
        IPluginRepositoryStore repositoryStore,
        ISafeExternalHttpClient httpClient,
        PluginSignatureService signatureService,
        PluginArchiveValidator archiveValidator,
        IOptions<BootstrapOptions> bootstrapOptions,
        PluginTrustedKeyMirror trustedKeyMirror,
        ILogger<PluginRepositoryManager> logger,
        IPluginManager? pluginManager = null,
        TimeProvider? timeProvider = null,
        Version? hostApiVersion = null,
        Version? hostVersion = null,
        bool allowInsecureHttpForTests = false,
        IExternalPluginRuntimeRegistry? runtimeRegistry = null)
    {
        ArgumentNullException.ThrowIfNull(repositoryStore);
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(signatureService);
        ArgumentNullException.ThrowIfNull(archiveValidator);
        ArgumentNullException.ThrowIfNull(bootstrapOptions);
        ArgumentNullException.ThrowIfNull(trustedKeyMirror);
        ArgumentNullException.ThrowIfNull(logger);

        this._repositoryStore = repositoryStore;
        this._httpClient = httpClient;
        this._signatureService = signatureService;
        this._archiveValidator = archiveValidator;
        this._bootstrapOptions = bootstrapOptions;
        this._trustedKeyMirror = trustedKeyMirror;
        this._logger = logger;
        this._pluginManager = pluginManager;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._hostApiVersion = hostApiVersion ?? PluginHostEnvironment.DefaultHostApiVersion;
        this._hostVersion = hostVersion ?? PluginHostEnvironment.DefaultHostApiVersion;
        this._allowInsecureHttpForTests = allowInsecureHttpForTests;
        this._runtimeRegistry = runtimeRegistry;
    }

    /// <inheritdoc/>
    public bool HasPendingRestart => this._hasPendingRestart || this.HasStagedEntriesOnDisk();

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<PluginRepositorySource>> GetRepositoriesAsync(CancellationToken cancellationToken = default) =>
        this._repositoryStore.GetRepositoriesAsync(cancellationToken);

    /// <inheritdoc/>
    public ValueTask AddOrUpdateRepositoryAsync(PluginRepositorySource repository, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentException.ThrowIfNullOrWhiteSpace(repository.Id);
        ArgumentException.ThrowIfNullOrWhiteSpace(repository.Name);
        ArgumentException.ThrowIfNullOrWhiteSpace(repository.IndexUrl);

        return !this.IsAllowedFeedUrl(repository.IndexUrl, out string? urlError)
            ? throw new ArgumentException(urlError, nameof(repository))
            : this._repositoryStore.AddOrUpdateRepositoryAsync(repository, cancellationToken);
    }

    /// <inheritdoc/>
    public ValueTask<bool> RemoveRepositoryAsync(string repositoryId, CancellationToken cancellationToken = default) =>
        this._repositoryStore.RemoveRepositoryAsync(repositoryId, cancellationToken);

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<PluginTrustedKey>> GetTrustedKeysAsync(CancellationToken cancellationToken = default) =>
        this._repositoryStore.GetTrustedKeysAsync(cancellationToken);

    /// <inheritdoc/>
    public async ValueTask AddOrUpdateTrustedKeyAsync(PluginTrustedKey key, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(key);

        if (key.PublicKeyPem.Contains("PRIVATE KEY", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Trusted key entries must contain only public SPKI PEM keys, never private keys.", nameof(key));
        }

        await this._repositoryStore.AddOrUpdateTrustedKeyAsync(key, cancellationToken).ConfigureAwait(false);
        await this.SyncTrustedKeyMirrorAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask<bool> RevokeTrustedKeyAsync(string keyId, CancellationToken cancellationToken = default)
    {
        bool revoked = await this._repositoryStore.RevokeTrustedKeyAsync(keyId, cancellationToken).ConfigureAwait(false);
        if (revoked)
        {
            await this.SyncTrustedKeyMirrorAsync(cancellationToken).ConfigureAwait(false);
        }

        return revoked;
    }

    /// <inheritdoc/>
    public async ValueTask<bool> RemoveTrustedKeyAsync(string keyId, CancellationToken cancellationToken = default)
    {
        bool removed = await this._repositoryStore.RemoveTrustedKeyAsync(keyId, cancellationToken).ConfigureAwait(false);
        if (removed)
        {
            await this.SyncTrustedKeyMirrorAsync(cancellationToken).ConfigureAwait(false);
        }

        return removed;
    }

    /// <inheritdoc/>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "One failing repository feed must not block catalog queries for healthy feeds.")]
    public async ValueTask<IReadOnlyList<PluginRepositoryIndex>> FetchCatalogAsync(CancellationToken cancellationToken = default)
    {
        BootstrapOptions bootstrap = this._bootstrapOptions.Value;
        if (bootstrap.Security.DisableExternalPlugins)
        {
            return [];
        }

        IReadOnlyList<PluginRepositorySource> repositories = await this._repositoryStore
            .GetRepositoriesAsync(cancellationToken)
            .ConfigureAwait(false);
        IReadOnlyList<PluginTrustedKey> trustedKeys = await this._repositoryStore
            .GetTrustedKeysAsync(cancellationToken)
            .ConfigureAwait(false);

        List<PluginRepositoryIndex> indexes = [];
        foreach (PluginRepositorySource repository in repositories)
        {
            if (!repository.IsEnabled)
            {
                continue;
            }

            try
            {
                (bool success, PluginRepositoryIndex? index, string? _, string? error) = await this
                    .FetchVerifiedIndexAsync(repository, trustedKeys, bootstrap.Security.PluginSignaturePolicy, cancellationToken)
                    .ConfigureAwait(false);

                if (success && index is not null)
                {
                    indexes.Add(index);
                }
                else if (!string.IsNullOrWhiteSpace(error))
                {
                    LogRepositoryFetchFailed(this._logger, repository.Id, error);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                LogRepositoryFetchFailed(this._logger, repository.Id, ex.Message);
            }
        }

        return indexes;
    }

    /// <inheritdoc/>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Repository downloads and archive verification return structured PluginArchiveVerificationResult failures.")]
    public async ValueTask<PluginArchiveVerificationResult> StageInstallFromRepositoryAsync(
        string repositoryId,
        string pluginId,
        string? version = null,
        CancellationToken cancellationToken = default)
    {
        BootstrapOptions bootstrap = this._bootstrapOptions.Value;
        if (bootstrap.Security.DisableExternalPlugins)
        {
            return FailedResult(_externalPluginsDisabledMessage);
        }

        if (string.IsNullOrWhiteSpace(repositoryId))
        {
            return FailedResult("Repository identifier must not be empty.");
        }

        if (!PluginArchiveValidator.IsValidPluginId(pluginId))
        {
            return FailedResult($"Plugin identifier '{pluginId}' is not a valid lowercase plugin slug.");
        }

        string normalizedPluginId = pluginId.Trim();
        IReadOnlyList<PluginRepositorySource> repositories = await this._repositoryStore
            .GetRepositoriesAsync(cancellationToken)
            .ConfigureAwait(false);
        PluginRepositorySource? repository = repositories.FirstOrDefault(
            r => string.Equals(r.Id, repositoryId.Trim(), StringComparison.OrdinalIgnoreCase));

        if (repository is null)
        {
            return FailedResult($"Plugin repository '{repositoryId}' was not found.");
        }

        if (!repository.IsEnabled)
        {
            return FailedResult($"Plugin repository '{repository.Id}' is disabled.");
        }

        IReadOnlyList<PluginTrustedKey> trustedKeys = await this._repositoryStore
            .GetTrustedKeysAsync(cancellationToken)
            .ConfigureAwait(false);

        (bool indexSuccess, PluginRepositoryIndex? index, string? _, string? indexError) = await this
            .FetchVerifiedIndexAsync(repository, trustedKeys, bootstrap.Security.PluginSignaturePolicy, cancellationToken)
            .ConfigureAwait(false);

        if (!indexSuccess || index is null)
        {
            return FailedResult(indexError ?? $"Failed to fetch verified index for repository '{repository.Id}'.");
        }

        PluginRepositoryPackageEntry? package = index.Packages.FirstOrDefault(
            p => string.Equals(p.Id, normalizedPluginId, StringComparison.OrdinalIgnoreCase));
        if (package is null)
        {
            return FailedResult($"Plugin '{normalizedPluginId}' was not found in repository '{repository.Id}'.");
        }

        if (!this.TrySelectCompatibleVersion(package, version, out PluginRepositoryVersionEntry? selectedVersion, out string? versionError)
            || selectedVersion is null)
        {
            return FailedResult(versionError ?? $"No compatible version found for plugin '{normalizedPluginId}'.");
        }

        if (!this.IsAllowedFeedUrl(selectedVersion.DownloadUrl, out string? downloadUrlError))
        {
            return FailedResult(downloadUrlError ?? "Plugin package download URL is invalid.");
        }

        string signatureUrl = string.IsNullOrWhiteSpace(selectedVersion.SignatureUrl)
            ? BuildDefaultSignatureUrl(selectedVersion.DownloadUrl)
            : selectedVersion.SignatureUrl.Trim();
        if (!this.IsAllowedFeedUrl(signatureUrl, out string? sigUrlError))
        {
            return FailedResult(sigUrlError ?? "Plugin package signature URL is invalid.");
        }

        SafeExternalHttpBytesResponse sigResponse;
        SafeExternalHttpBytesResponse archiveResponse;
        try
        {
            sigResponse = await this._httpClient.SendBytesAsync(
                new SafeExternalHttpRequest(signatureUrl),
                _maxSignatureBytes,
                cancellationToken).ConfigureAwait(false);
            if (!sigResponse.IsSuccessStatusCode)
            {
                return FailedResult($"Failed to download plugin signature envelope (HTTP {sigResponse.StatusCode}).");
            }

            archiveResponse = await this._httpClient.SendBytesAsync(
                new SafeExternalHttpRequest(selectedVersion.DownloadUrl, Timeout: SafeExternalHttpClient.MaxBinaryTimeout),
                bootstrap.Security.MaxPluginArchiveBytes,
                cancellationToken).ConfigureAwait(false);
            if (!archiveResponse.IsSuccessStatusCode)
            {
                return FailedResult($"Failed to download plugin package archive (HTTP {archiveResponse.StatusCode}).");
            }
        }
        catch (SafeExternalHttpException ex)
        {
            return FailedResult($"Failed to download plugin package from repository '{repository.Id}': {ex.Message}");
        }

        PluginSignatureEnvelope? envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<PluginSignatureEnvelope>(sigResponse.Content, PluginStagingLayout.JsonOptions);
        }
        catch (JsonException ex)
        {
            return FailedResult($"Plugin signature envelope is invalid JSON: {ex.Message}");
        }

        if (envelope is null)
        {
            return FailedResult("Plugin signature envelope deserialized to null.");
        }

        if (!string.IsNullOrWhiteSpace(selectedVersion.Sha256))
        {
            string actualSha256 = Convert.ToHexStringLower(SHA256.HashData(archiveResponse.Content));
            if (!string.Equals(actualSha256, selectedVersion.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return FailedResult("Downloaded plugin archive SHA-256 digest does not match the signed repository catalog entry.");
            }
        }

        using MemoryStream archiveStream = new(archiveResponse.Content, writable: false);
        PluginArchiveVerificationResult verificationResult = await this._archiveValidator.ValidateAndVerifyPackageAsync(
            archiveStream,
            envelope,
            trustedKeys,
            bootstrap.Security,
            this._hostApiVersion,
            bootstrap.Security.MaxPluginArchiveBytes,
            cancellationToken).ConfigureAwait(false);

        if (!verificationResult.IsValid || verificationResult.Manifest is null)
        {
            return verificationResult;
        }

        if (!string.Equals(verificationResult.Manifest.Id, normalizedPluginId, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(verificationResult.Manifest.Version, selectedVersion.Version.Trim(), StringComparison.Ordinal))
        {
            return FailedResult("Downloaded plugin archive manifest id or version does not match the requested repository package.");
        }

        archiveStream.Position = 0;
        return await this.ExtractAndStageVerifiedArchiveAsync(
            archiveStream,
            verificationResult,
            envelope,
            repository.Id,
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask<PluginArchiveVerificationResult> StageManualUploadAsync(
        Stream archiveStream,
        PluginSignatureEnvelope? signatureEnvelope = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(archiveStream);

        BootstrapOptions bootstrap = this._bootstrapOptions.Value;
        if (bootstrap.Security.DisableExternalPlugins)
        {
            return FailedResult(_externalPluginsDisabledMessage);
        }

        long maxBytes = bootstrap.Security.MaxPluginArchiveBytes;
        (bool bufferedOk, MemoryStream? bufferedStream, string? bufferError) = await BufferStreamAsync(archiveStream, maxBytes, cancellationToken)
            .ConfigureAwait(false);
        if (!bufferedOk || bufferedStream is null)
        {
            return FailedResult(bufferError ?? "Failed to buffer uploaded plugin archive.");
        }

        await using (bufferedStream.ConfigureAwait(false))
        {
            IReadOnlyList<PluginTrustedKey> trustedKeys = await this._repositoryStore
                .GetTrustedKeysAsync(cancellationToken)
                .ConfigureAwait(false);

            PluginArchiveVerificationResult verificationResult = await this._archiveValidator.ValidateAndVerifyPackageAsync(
                bufferedStream,
                signatureEnvelope,
                trustedKeys,
                bootstrap.Security,
                this._hostApiVersion,
                maxBytes,
                cancellationToken).ConfigureAwait(false);

            if (!verificationResult.IsValid || verificationResult.Manifest is null)
            {
                return verificationResult;
            }

            bufferedStream.Position = 0;
            return await this.ExtractAndStageVerifiedArchiveAsync(
                bufferedStream,
                verificationResult,
                signatureEnvelope,
                repositoryId: null,
                cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<bool> StageUninstallAsync(string pluginId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        BootstrapOptions bootstrap = this._bootstrapOptions.Value;
        if (bootstrap.Security.DisableExternalPlugins)
        {
            LogUninstallRejected(this._logger, pluginId ?? string.Empty, _externalPluginsDisabledMessage);
            return false;
        }

        if (!PluginArchiveValidator.IsValidPluginId(pluginId))
        {
            return false;
        }

        string normalizedPluginId = pluginId.Trim();
        if (this.IsBuiltInPlugin(normalizedPluginId))
        {
            LogUninstallRejected(this._logger, normalizedPluginId, "Built-in first-party plugins cannot be uninstalled.");
            return false;
        }

        string pluginsDir = bootstrap.Paths.PluginsDir;
        string installedDir = PluginStagingLayout.GetInstalledPluginDirectory(pluginsDir, normalizedPluginId);
        string stagedDir = PluginStagingLayout.GetStagedPluginDirectory(pluginsDir, normalizedPluginId);
        bool existsAsLoadedExternal = this._pluginManager?.GetPlugin(normalizedPluginId) is not null;

        if (!existsAsLoadedExternal && !Directory.Exists(installedDir) && !Directory.Exists(stagedDir))
        {
            return false;
        }

        string uninstallDir = PluginStagingLayout.GetUninstallDirectory(pluginsDir);
        _ = Directory.CreateDirectory(uninstallDir);

        string markerPath = PluginStagingLayout.GetUninstallMarkerPath(pluginsDir, normalizedPluginId);
        StagedUninstallMarker marker = new(normalizedPluginId, this._timeProvider.GetUtcNow());
        byte[] markerBytes = JsonSerializer.SerializeToUtf8Bytes(marker, PluginStagingLayout.JsonOptions);
        await File.WriteAllBytesAsync(markerPath, markerBytes, cancellationToken).ConfigureAwait(false);

        this._hasPendingRestart = true;
        return true;
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<InstalledPluginInfo>> GetInstalledPluginsAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        BootstrapOptions bootstrap = this._bootstrapOptions.Value;
        string pluginsDir = bootstrap.Paths.PluginsDir;
        Dictionary<string, InstalledPluginInfo> entries = new(StringComparer.OrdinalIgnoreCase);

        if (this._pluginManager is not null)
        {
            IReadOnlyDictionary<string, PluginTrustDecision>? trustMetadata =
                (this._pluginManager as PluginManager)?.TrustMetadata;

            foreach (IPlugin plugin in this._pluginManager.Plugins)
            {
                bool isBuiltIn = IsFirstPartyPlugin(plugin);
                bool isUnsigned = trustMetadata is not null && trustMetadata.TryGetValue(plugin.Id, out PluginTrustDecision? decision)
                    ? decision.IsUnsigned
                    : !isBuiltIn;
                string? installPath = null;
                string? publisherKeyId = null;
                string? description = null;
                string? author = null;
                string apiVersion = this._hostApiVersion.ToString(3);

                if (!isBuiltIn)
                {
                    string candidateDir = PluginStagingLayout.GetInstalledPluginDirectory(pluginsDir, plugin.Id);
                    if (Directory.Exists(candidateDir))
                    {
                        installPath = candidateDir;
                        PluginPackageManifest? diskManifest = await TryReadManifestAsync(candidateDir, cancellationToken).ConfigureAwait(false);
                        if (diskManifest is not null)
                        {
                            apiVersion = diskManifest.PluginApiVersion;
                            description = diskManifest.Description;
                            author = diskManifest.Author;
                            publisherKeyId = diskManifest.PublisherKeyId;
                        }

                        PluginSignatureEnvelope? diskSig = await TryReadSignatureEnvelopeAsync(candidateDir, cancellationToken).ConfigureAwait(false);
                        if (diskSig is not null)
                        {
                            isUnsigned = false;
                            publisherKeyId ??= GetPrimarySignatureKeyId(diskSig);
                        }
                    }
                }

                LoadedExternalPluginRecord? runtimeRecord = null;
                _ = this._runtimeRegistry?.TryGetRecord(plugin.Id, out runtimeRecord);

                if (runtimeRecord is not null)
                {
                    isUnsigned = runtimeRecord.IsUnsigned;
                    publisherKeyId ??= runtimeRecord.VerifiedKeyId;
                    installPath ??= runtimeRecord.PluginDirectory;
                }

                entries[plugin.Id] = new InstalledPluginInfo(
                    Id: plugin.Id,
                    Name: plugin.Name,
                    Version: plugin.Version.ToString(),
                    PluginApiVersion: apiVersion,
                    IsBuiltIn: isBuiltIn,
                    IsEnabled: runtimeRecord?.IsLoaded ?? true,
                    IsUnsigned: isUnsigned,
                    PublisherKeyId: publisherKeyId,
                    Description: description,
                    Author: author,
                    InstallPath: installPath,
                    IsLoaded: runtimeRecord?.IsLoaded ?? true,
                    UsedClassicalFallback: runtimeRecord?.UsedClassicalFallback ?? false,
                    VerifiedAlgorithm: runtimeRecord?.VerifiedAlgorithm,
                    Sha256: runtimeRecord?.Sha256,
                    LoadError: runtimeRecord?.LoadError);
            }
        }

        if (!bootstrap.Security.DisableExternalPlugins && Directory.Exists(pluginsDir))
        {
            foreach (string directory in Directory.EnumerateDirectories(pluginsDir))
            {
                cancellationToken.ThrowIfCancellationRequested();

                string dirName = Path.GetFileName(directory);
                if (string.Equals(dirName, PluginStagingLayout.StagingDirectoryName, StringComparison.OrdinalIgnoreCase)
                    || dirName.StartsWith('.'))
                {
                    continue;
                }

                PluginPackageManifest? manifest = await TryReadManifestAsync(directory, cancellationToken).ConfigureAwait(false);
                if (manifest is null || !PluginArchiveValidator.IsValidPluginId(manifest.Id))
                {
                    continue;
                }

                PluginSignatureEnvelope? envelope = await TryReadSignatureEnvelopeAsync(directory, cancellationToken).ConfigureAwait(false);
                StagedPluginMetadata? diskMeta = await TryReadStagedMetadataAsync(directory, cancellationToken).ConfigureAwait(false);
                LoadedExternalPluginRecord? runtimeRecord = null;
                _ = this._runtimeRegistry?.TryGetRecord(manifest.Id, out runtimeRecord);

                bool isUnsigned = runtimeRecord?.IsUnsigned ?? (envelope is null);
                bool hasLoadError = !string.IsNullOrWhiteSpace(runtimeRecord?.LoadError);

                if (isUnsigned && !bootstrap.Security.EffectiveAllowUnsignedLocalPlugins && !hasLoadError)
                {
                    continue;
                }

                bool isLoaded = runtimeRecord?.IsLoaded ?? false;
                bool usedClassicalFallback = runtimeRecord?.UsedClassicalFallback ?? diskMeta?.UsedClassicalFallback ?? false;
                string? verifiedAlgorithm = runtimeRecord?.VerifiedAlgorithm;
                string? sha256 = runtimeRecord?.Sha256 ?? diskMeta?.Sha256;
                string? loadError = runtimeRecord?.LoadError;
                string? keyId = runtimeRecord?.VerifiedKeyId ?? GetPrimarySignatureKeyId(envelope) ?? manifest.PublisherKeyId;

                entries[manifest.Id] = entries.TryGetValue(manifest.Id, out InstalledPluginInfo? existing)
                    ? (existing with
                    {
                        IsUnsigned = isUnsigned,
                        IsEnabled = existing.IsLoaded || isLoaded,
                        PublisherKeyId = existing.PublisherKeyId ?? keyId,
                        Description = existing.Description ?? manifest.Description,
                        Author = existing.Author ?? manifest.Author,
                        InstallPath = existing.InstallPath ?? directory,
                        IsLoaded = existing.IsLoaded || isLoaded,
                        UsedClassicalFallback = existing.UsedClassicalFallback || usedClassicalFallback,
                        VerifiedAlgorithm = existing.VerifiedAlgorithm ?? verifiedAlgorithm,
                        Sha256 = existing.Sha256 ?? sha256,
                        LoadError = existing.LoadError ?? loadError,
                    })
                    : new InstalledPluginInfo(
                        Id: manifest.Id,
                        Name: manifest.Name,
                        Version: manifest.Version,
                        PluginApiVersion: manifest.PluginApiVersion,
                        IsBuiltIn: false,
                        IsEnabled: isLoaded,
                        IsUnsigned: isUnsigned,
                        PublisherKeyId: keyId,
                        Description: manifest.Description,
                        Author: manifest.Author,
                        InstallPath: directory,
                        IsLoaded: isLoaded,
                        UsedClassicalFallback: usedClassicalFallback,
                        VerifiedAlgorithm: verifiedAlgorithm,
                        Sha256: sha256,
                        LoadError: loadError);
            }
        }

        if (this._runtimeRegistry is not null)
        {
            foreach (LoadedExternalPluginRecord runtimeRecord in this._runtimeRegistry.Records)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (entries.ContainsKey(runtimeRecord.PluginId))
                {
                    continue;
                }

                entries[runtimeRecord.PluginId] = new InstalledPluginInfo(
                    Id: runtimeRecord.PluginId,
                    Name: runtimeRecord.Name,
                    Version: runtimeRecord.Version,
                    PluginApiVersion: this._hostApiVersion.ToString(3),
                    IsBuiltIn: false,
                    IsEnabled: runtimeRecord.IsLoaded,
                    IsUnsigned: runtimeRecord.IsUnsigned,
                    PublisherKeyId: runtimeRecord.VerifiedKeyId,
                    InstallPath: runtimeRecord.PluginDirectory,
                    IsLoaded: runtimeRecord.IsLoaded,
                    UsedClassicalFallback: runtimeRecord.UsedClassicalFallback,
                    VerifiedAlgorithm: runtimeRecord.VerifiedAlgorithm,
                    Sha256: runtimeRecord.Sha256,
                    LoadError: runtimeRecord.LoadError);
            }
        }

        string stagingRoot = PluginStagingLayout.GetStagingRootDirectory(pluginsDir);
        if (Directory.Exists(stagingRoot))
        {
            foreach (string stagedDir in Directory.EnumerateDirectories(stagingRoot))
            {
                cancellationToken.ThrowIfCancellationRequested();

                string dirName = Path.GetFileName(stagedDir);
                if (string.Equals(dirName, PluginStagingLayout.UninstallDirectoryName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                StagedPluginMetadata? stagedMeta = await TryReadStagedMetadataAsync(stagedDir, cancellationToken).ConfigureAwait(false);
                PluginPackageManifest? manifest = await TryReadManifestAsync(stagedDir, cancellationToken).ConfigureAwait(false);
                if (stagedMeta is null && manifest is null)
                {
                    continue;
                }

                string id = stagedMeta?.PluginId ?? manifest!.Id;
                string version = stagedMeta?.Version ?? manifest!.Version;
                string apiVersion = stagedMeta?.PluginApiVersion ?? manifest?.PluginApiVersion ?? this._hostApiVersion.ToString(3);
                bool isUnsigned = stagedMeta?.IsUnsigned ?? !File.Exists(Path.Combine(stagedDir, PluginStagingLayout.SignatureEnvelopeFileName));
                string? keyId = stagedMeta?.VerifiedKeyId ?? manifest?.PublisherKeyId;

                entries[id] = entries.TryGetValue(id, out InstalledPluginInfo? existing)
                    ? (existing with
                    {
                        PendingOperation = StagedPluginOperation.Update,
                        PendingVersion = version,
                    })
                    : new InstalledPluginInfo(
                        Id: id,
                        Name: manifest?.Name ?? id,
                        Version: version,
                        PluginApiVersion: apiVersion,
                        IsBuiltIn: false,
                        IsEnabled: false,
                        IsUnsigned: isUnsigned,
                        PublisherKeyId: keyId,
                        Description: manifest?.Description,
                        Author: manifest?.Author,
                        PendingOperation: StagedPluginOperation.Install,
                        PendingVersion: version,
                        InstallPath: stagedDir);
            }

            string uninstallDir = PluginStagingLayout.GetUninstallDirectory(pluginsDir);
            if (Directory.Exists(uninstallDir))
            {
                foreach (string markerFile in Directory.EnumerateFiles(uninstallDir, $"*{PluginStagingLayout.UninstallMarkerExtension}"))
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    string pluginId = Path.GetFileNameWithoutExtension(markerFile);
                    if (entries.TryGetValue(pluginId, out InstalledPluginInfo? existing))
                    {
                        entries[pluginId] = existing with
                        {
                            PendingOperation = StagedPluginOperation.Uninstall,
                        };
                    }
                }
            }
        }

        return [.. entries.Values.OrderBy(static p => p.Id, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// Synchronizes the public-only <see cref="PluginTrustedKeyMirror"/> with the current store state.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous synchronization operation.</returns>
    internal async ValueTask SyncTrustedKeyMirrorAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<PluginTrustedKey> keys = await this._repositoryStore
            .GetTrustedKeysAsync(cancellationToken)
            .ConfigureAwait(false);

        await this._trustedKeyMirror.SyncAsync(keys, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Fetches and cryptographically verifies a remote repository catalog index and its detached <c>.sig</c> envelope.
    /// </summary>
    /// <param name="repository">The repository source descriptor.</param>
    /// <param name="trustedKeys">The active trusted publisher keys.</param>
    /// <param name="policy">The host signature verification policy.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <param name="ifNoneMatch">Optional HTTP <c>If-None-Match</c> ETag header value for conditional fetches.</param>
    /// <returns>A tuple indicating success, parsed index, response ETag, and optional diagnostic error.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Fetch failures must update repository LastError state cleanly.")]
    internal async ValueTask<(bool Success, PluginRepositoryIndex? Index, string? ETag, string? Error)> FetchVerifiedIndexAsync(
        PluginRepositorySource repository,
        IReadOnlyCollection<PluginTrustedKey> trustedKeys,
        PluginSignaturePolicy policy,
        CancellationToken cancellationToken,
        string? ifNoneMatch = null)
    {
        if (!this.IsAllowedFeedUrl(repository.IndexUrl, out string? urlError))
        {
            await this._repositoryStore
                .UpdateRepositoryFetchStateAsync(repository.Id, eTag: null, fetchedAtUtc: null, urlError, cancellationToken)
                .ConfigureAwait(false);
            return (false, null, null, urlError);
        }

        string indexUrl = repository.IndexUrl.Trim();
        string sigUrl = BuildDefaultSignatureUrl(indexUrl);

        SafeExternalHttpBytesResponse indexResponse;
        try
        {
            indexResponse = await this._httpClient.SendBytesAsync(
                new SafeExternalHttpRequest(indexUrl, IfNoneMatch: ifNoneMatch),
                _maxIndexBytes,
                cancellationToken).ConfigureAwait(false);
        }
        catch (SafeExternalHttpException ex)
        {
            string msg = $"Failed to fetch repository index: {ex.Message}";
            await this._repositoryStore
                .UpdateRepositoryFetchStateAsync(repository.Id, eTag: null, fetchedAtUtc: null, msg, cancellationToken)
                .ConfigureAwait(false);
            return (false, null, null, msg);
        }

        if (indexResponse.IsNotModified)
        {
            await this._repositoryStore
                .UpdateRepositoryFetchStateAsync(repository.Id, indexResponse.ETag ?? ifNoneMatch, this._timeProvider.GetUtcNow(), lastError: null, cancellationToken)
                .ConfigureAwait(false);
            return (true, null, indexResponse.ETag ?? ifNoneMatch, null);
        }

        if (!indexResponse.IsSuccessStatusCode)
        {
            string msg = $"Repository index returned HTTP {indexResponse.StatusCode}.";
            await this._repositoryStore
                .UpdateRepositoryFetchStateAsync(repository.Id, eTag: null, fetchedAtUtc: null, msg, cancellationToken)
                .ConfigureAwait(false);
            return (false, null, null, msg);
        }

        SafeExternalHttpBytesResponse sigResponse;
        try
        {
            sigResponse = await this._httpClient.SendBytesAsync(
                new SafeExternalHttpRequest(sigUrl),
                _maxSignatureBytes,
                cancellationToken).ConfigureAwait(false);
        }
        catch (SafeExternalHttpException ex)
        {
            string msg = $"Failed to fetch repository index signature: {ex.Message}";
            await this._repositoryStore
                .UpdateRepositoryFetchStateAsync(repository.Id, eTag: null, fetchedAtUtc: null, msg, cancellationToken)
                .ConfigureAwait(false);
            return (false, null, null, msg);
        }

        if (!sigResponse.IsSuccessStatusCode)
        {
            string msg = $"Repository index signature returned HTTP {sigResponse.StatusCode}.";
            await this._repositoryStore
                .UpdateRepositoryFetchStateAsync(repository.Id, eTag: null, fetchedAtUtc: null, msg, cancellationToken)
                .ConfigureAwait(false);
            return (false, null, null, msg);
        }

        PluginSignatureEnvelope? envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<PluginSignatureEnvelope>(sigResponse.Content, PluginStagingLayout.JsonOptions);
        }
        catch (JsonException ex)
        {
            string msg = $"Repository index signature is invalid JSON: {ex.Message}";
            await this._repositoryStore
                .UpdateRepositoryFetchStateAsync(repository.Id, eTag: null, fetchedAtUtc: null, msg, cancellationToken)
                .ConfigureAwait(false);
            return (false, null, null, msg);
        }

        if (envelope is null)
        {
            const string msg = "Repository index signature envelope deserialized to null.";
            await this._repositoryStore
                .UpdateRepositoryFetchStateAsync(repository.Id, eTag: null, fetchedAtUtc: null, msg, cancellationToken)
                .ConfigureAwait(false);
            return (false, null, null, msg);
        }

        string indexSha256 = Convert.ToHexStringLower(SHA256.HashData(indexResponse.Content));
        PluginSignatureVerificationResult sigResult = this._signatureService.VerifyEnvelope(
            indexSha256,
            envelope,
            trustedKeys,
            policy);

        if (!sigResult.IsValid)
        {
            string msg = sigResult.FailureReason ?? "Repository index signature verification failed.";
            await this._repositoryStore
                .UpdateRepositoryFetchStateAsync(repository.Id, eTag: null, fetchedAtUtc: null, msg, cancellationToken)
                .ConfigureAwait(false);
            return (false, null, null, msg);
        }

        PluginRepositoryIndex? index;
        try
        {
            index = JsonSerializer.Deserialize<PluginRepositoryIndex>(indexResponse.Content, PluginStagingLayout.JsonOptions);
        }
        catch (JsonException ex)
        {
            string msg = $"Repository index is invalid JSON: {ex.Message}";
            await this._repositoryStore
                .UpdateRepositoryFetchStateAsync(repository.Id, eTag: null, fetchedAtUtc: null, msg, cancellationToken)
                .ConfigureAwait(false);
            return (false, null, null, msg);
        }

        if (index is null || index.Packages is null)
        {
            const string msg = "Repository index document is empty or missing packages.";
            await this._repositoryStore
                .UpdateRepositoryFetchStateAsync(repository.Id, eTag: null, fetchedAtUtc: null, msg, cancellationToken)
                .ConfigureAwait(false);
            return (false, null, null, msg);
        }

        await this._repositoryStore
            .UpdateRepositoryFetchStateAsync(repository.Id, indexResponse.ETag, this._timeProvider.GetUtcNow(), lastError: null, cancellationToken)
            .ConfigureAwait(false);

        return (true, index, indexResponse.ETag, null);
    }

    /// <summary>
    /// Extracts a verified archive into <c>{PluginsDir}/.staging/&lt;pluginId&gt;/</c> and writes signature and staging metadata.
    /// </summary>
    /// <param name="archiveStream">The seekable verified archive stream positioned at 0.</param>
    /// <param name="verificationResult">The successful archive verification result.</param>
    /// <param name="signatureEnvelope">The optional detached signature envelope.</param>
    /// <param name="repositoryId">The optional source repository identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The final <see cref="PluginArchiveVerificationResult"/>.</returns>
    private async ValueTask<PluginArchiveVerificationResult> ExtractAndStageVerifiedArchiveAsync(
        Stream archiveStream,
        PluginArchiveVerificationResult verificationResult,
        PluginSignatureEnvelope? signatureEnvelope,
        string? repositoryId,
        CancellationToken cancellationToken)
    {
        PluginPackageManifest manifest = verificationResult.Manifest!;
        string pluginsDir = this._bootstrapOptions.Value.Paths.PluginsDir;
        string stagingDir = PluginStagingLayout.GetStagedPluginDirectory(pluginsDir, manifest.Id);
        string installedDir = PluginStagingLayout.GetInstalledPluginDirectory(pluginsDir, manifest.Id);

        if (Directory.Exists(stagingDir))
        {
            Directory.Delete(stagingDir, recursive: true);
        }

        _ = Directory.CreateDirectory(stagingDir);

        PluginArchiveVerificationResult extractionResult = await PluginArchiveValidator.ExtractSafelyAsync(
            archiveStream,
            stagingDir,
            this._bootstrapOptions.Value.Security.MaxPluginArchiveBytes,
            cancellationToken).ConfigureAwait(false);

        if (!extractionResult.IsValid)
        {
            if (Directory.Exists(stagingDir))
            {
                Directory.Delete(stagingDir, recursive: true);
            }

            return extractionResult;
        }

        if (signatureEnvelope is not null)
        {
            string sigPath = Path.Combine(stagingDir, PluginStagingLayout.SignatureEnvelopeFileName);
            byte[] sigBytes = JsonSerializer.SerializeToUtf8Bytes(signatureEnvelope, PluginStagingLayout.JsonOptions);
            await File.WriteAllBytesAsync(sigPath, sigBytes, cancellationToken).ConfigureAwait(false);
        }

        StagedPluginOperation operation = (Directory.Exists(installedDir) || this._pluginManager?.GetPlugin(manifest.Id) is not null)
            ? StagedPluginOperation.Update
            : StagedPluginOperation.Install;

        StagedPluginMetadata stagedMeta = new(
            PluginId: manifest.Id,
            Version: manifest.Version,
            PluginApiVersion: manifest.PluginApiVersion,
            Sha256: verificationResult.Sha256 ?? extractionResult.Sha256 ?? string.Empty,
            IsUnsigned: verificationResult.IsUnsigned,
            Operation: operation,
            StagedAtUtc: this._timeProvider.GetUtcNow(),
            RepositoryId: repositoryId,
            VerifiedKeyId: verificationResult.SignatureResult?.VerifiedKeyId,
            UsedClassicalFallback: verificationResult.SignatureResult?.UsedClassicalFallback ?? false);

        string metaPath = Path.Combine(stagingDir, PluginStagingLayout.StagedMetadataFileName);
        byte[] metaBytes = JsonSerializer.SerializeToUtf8Bytes(stagedMeta, PluginStagingLayout.JsonOptions);
        await File.WriteAllBytesAsync(metaPath, metaBytes, cancellationToken).ConfigureAwait(false);

        string uninstallMarkerPath = PluginStagingLayout.GetUninstallMarkerPath(pluginsDir, manifest.Id);
        if (File.Exists(uninstallMarkerPath))
        {
            File.Delete(uninstallMarkerPath);
        }

        this._hasPendingRestart = true;
        return verificationResult;
    }

    /// <summary>
    /// Selects either the explicitly requested compatible version or the highest compatible SemVer version from <paramref name="package"/>.
    /// </summary>
    /// <param name="package">The repository package entry.</param>
    /// <param name="requestedVersion">The optional requested version string.</param>
    /// <param name="selectedVersion">Receives the matching version entry when found.</param>
    /// <param name="failureReason">Receives a diagnostic failure reason when no compatible version matches.</param>
    /// <returns><see langword="true"/> if a compatible version was selected; otherwise, <see langword="false"/>.</returns>
    private bool TrySelectCompatibleVersion(
        PluginRepositoryPackageEntry package,
        string? requestedVersion,
        out PluginRepositoryVersionEntry? selectedVersion,
        out string? failureReason)
    {
        selectedVersion = null;
        failureReason = null;

        if (package.Versions is null || package.Versions.Count == 0)
        {
            failureReason = $"Plugin '{package.Id}' has no published versions.";
            return false;
        }

        string hostVersionString = this._hostVersion.ToString(3);
        if (!string.IsNullOrWhiteSpace(requestedVersion))
        {
            string trimmedRequested = requestedVersion.Trim();
            PluginRepositoryVersionEntry? exact = package.Versions.FirstOrDefault(
                v => string.Equals(v.Version?.Trim(), trimmedRequested, StringComparison.Ordinal));
            if (exact is null)
            {
                failureReason = $"Plugin '{package.Id}' version '{trimmedRequested}' was not found in repository.";
                return false;
            }

            if (!IsVersionCompatible(exact, this._hostApiVersion, hostVersionString, out string? compatError))
            {
                failureReason = compatError;
                return false;
            }

            selectedVersion = exact;
            return true;
        }

        PluginRepositoryVersionEntry? best = null;
        foreach (PluginRepositoryVersionEntry candidate in package.Versions)
        {
            if (!IsVersionCompatible(candidate, this._hostApiVersion, hostVersionString, out _))
            {
                continue;
            }

            if (best is null || PluginArchiveValidator.CompareSemVer(candidate.Version, best.Version) > 0)
            {
                best = candidate;
            }
        }

        if (best is null)
        {
            failureReason = $"Plugin '{package.Id}' has no versions compatible with host plugin API version {this._hostApiVersion}.";
            return false;
        }

        selectedVersion = best;
        return true;
    }

    /// <summary>
    /// Validates whether a repository version entry has valid SemVer metadata and satisfies host API and minimum host version constraints.
    /// </summary>
    /// <param name="entry">The version entry to check.</param>
    /// <param name="hostApiVersion">The host plugin SDK API version.</param>
    /// <param name="hostVersionString">The host semantic version string.</param>
    /// <param name="failureReason">Receives the diagnostic reason when incompatible.</param>
    /// <returns><see langword="true"/> if compatible; otherwise, <see langword="false"/>.</returns>
    internal static bool IsVersionCompatible(
        PluginRepositoryVersionEntry entry,
        Version hostApiVersion,
        string hostVersionString,
        out string? failureReason)
    {
        if (entry is null || !PluginArchiveValidator.TryParseSemVer(entry.Version, out _))
        {
            failureReason = "Package version entry is missing a valid SemVer version.";
            return false;
        }

        if (!PluginArchiveValidator.TryParseSemVer(entry.PluginApiVersion, out Version? apiVersion) || apiVersion is null)
        {
            failureReason = $"Package version '{entry.Version}' has an invalid pluginApiVersion '{entry.PluginApiVersion}'.";
            return false;
        }

        if (!PluginArchiveValidator.IsApiVersionCompatible(apiVersion, hostApiVersion))
        {
            failureReason = $"Package version '{entry.Version}' targets pluginApiVersion {apiVersion}, which is incompatible with host API version {hostApiVersion}.";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(entry.MinHostVersion))
        {
            if (!PluginArchiveValidator.TryParseSemVer(entry.MinHostVersion, out _))
            {
                failureReason = $"Package version '{entry.Version}' has an invalid minHostVersion '{entry.MinHostVersion}'.";
                return false;
            }

            if (PluginArchiveValidator.CompareSemVer(entry.MinHostVersion.Trim(), hostVersionString) > 0)
            {
                failureReason = $"Package version '{entry.Version}' requires minimum host version {entry.MinHostVersion}.";
                return false;
            }
        }

        failureReason = null;
        return true;
    }

    /// <summary>
    /// Validates that <paramref name="url"/> uses <c>https://</c> (or <c>http://</c> only when test-allowlisted).
    /// </summary>
    /// <param name="url">The candidate repository or download URL.</param>
    /// <param name="failureReason">Receives the rejection message when invalid.</param>
    /// <returns><see langword="true"/> if allowed; otherwise, <see langword="false"/>.</returns>
    internal bool IsAllowedFeedUrl(string? url, out string? failureReason)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri? parsed))
        {
            failureReason = "Plugin repository URL must be a valid absolute HTTPS URI.";
            return false;
        }

        if (string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            failureReason = null;
            return true;
        }

        if (this._allowInsecureHttpForTests && string.Equals(parsed.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
        {
            failureReason = null;
            return true;
        }

        failureReason = $"Plugin repository URL '{url}' must use HTTPS.";
        return false;
    }

    /// <summary>
    /// Appends <c>.sig</c> to a catalog index or archive URL while preserving any query string.
    /// </summary>
    /// <param name="baseUrl">The base URL.</param>
    /// <returns>The derived signature URL.</returns>
    internal static string BuildDefaultSignatureUrl(string baseUrl)
    {
        string trimmed = baseUrl.Trim();
        int queryIndex = trimmed.IndexOf('?', StringComparison.Ordinal);
        return queryIndex < 0
            ? $"{trimmed}.sig"
            : $"{trimmed[..queryIndex]}.sig{trimmed[queryIndex..]}";
    }

    /// <summary>
    /// Buffers an arbitrary readable stream into a bounded seekable <see cref="MemoryStream"/>.
    /// </summary>
    /// <param name="source">The source stream.</param>
    /// <param name="maxBytes">The maximum permitted byte count.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>Success flag, buffered seekable stream, and optional error message.</returns>
    private static async ValueTask<(bool Succeeded, MemoryStream? Stream, string? FailureReason)> BufferStreamAsync(
        Stream source,
        long maxBytes,
        CancellationToken cancellationToken)
    {
        if (source.CanSeek && source.Length > maxBytes)
        {
            return (false, null, $"Plugin archive size {source.Length} bytes exceeds the maximum allowed limit of {maxBytes} bytes.");
        }

        MemoryStream buffer = new();
        try
        {
            byte[] chunk = new byte[81920];
            long total = 0;
            while (true)
            {
                int read = await source.ReadAsync(chunk, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                total += read;
                if (total > maxBytes)
                {
                    await buffer.DisposeAsync().ConfigureAwait(false);
                    return (false, null, $"Plugin archive exceeded the maximum allowed limit of {maxBytes} bytes.");
                }

                await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            }

            if (total == 0)
            {
                await buffer.DisposeAsync().ConfigureAwait(false);
                return (false, null, "Plugin archive stream is empty.");
            }

            buffer.Position = 0;
            return (true, buffer, null);
        }
        catch
        {
            await buffer.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Determines whether <paramref name="pluginId"/> corresponds to a built-in first-party plugin.
    /// </summary>
    /// <param name="pluginId">The plugin identifier.</param>
    /// <returns><see langword="true"/> if built-in first-party; otherwise, <see langword="false"/>.</returns>
    private bool IsBuiltInPlugin(string pluginId)
    {
        IPlugin? loaded = this._pluginManager?.GetPlugin(pluginId);
        return loaded is not null && IsFirstPartyPlugin(loaded);
    }

    /// <summary>
    /// Determines whether a loaded <see cref="IPlugin"/> is declared in a built-in StreamActions assembly.
    /// </summary>
    /// <param name="plugin">The loaded plugin instance.</param>
    /// <returns><see langword="true"/> if first-party; otherwise, <see langword="false"/>.</returns>
    private static bool IsFirstPartyPlugin(IPlugin plugin)
    {
        string? assemblyName = plugin.GetType().Assembly.GetName().Name;
        return assemblyName is not null && assemblyName.StartsWith("StreamActions.", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Checks whether the <c>{PluginsDir}/.staging</c> directory currently contains any staged plugin folders or uninstall markers.
    /// </summary>
    /// <returns><see langword="true"/> if staged operations exist on disk; otherwise, <see langword="false"/>.</returns>
    private bool HasStagedEntriesOnDisk()
    {
        string stagingRoot = PluginStagingLayout.GetStagingRootDirectory(this._bootstrapOptions.Value.Paths.PluginsDir);
        if (!Directory.Exists(stagingRoot))
        {
            return false;
        }

        foreach (string dir in Directory.EnumerateDirectories(stagingRoot))
        {
            string name = Path.GetFileName(dir);
            if (!string.Equals(name, PluginStagingLayout.UninstallDirectoryName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        string uninstallDir = PluginStagingLayout.GetUninstallDirectory(this._bootstrapOptions.Value.Paths.PluginsDir);
        return Directory.Exists(uninstallDir)
            && Directory.EnumerateFiles(uninstallDir, $"*{PluginStagingLayout.UninstallMarkerExtension}").Any();
    }

    /// <summary>
    /// Attempts to read and parse <c>plugin.json</c> from a plugin directory.
    /// </summary>
    /// <param name="directory">The plugin directory.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The parsed <see cref="PluginPackageManifest"/>, or <see langword="null"/> if missing or invalid.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Corrupted local plugin manifests must not crash installed plugin enumeration.")]
    private static async ValueTask<PluginPackageManifest?> TryReadManifestAsync(string directory, CancellationToken cancellationToken)
    {
        string path = Path.Combine(directory, PluginArchiveValidator.PluginManifestFileName);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            byte[] bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
            return JsonSerializer.Deserialize<PluginPackageManifest>(bytes, PluginStagingLayout.JsonOptions);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Attempts to read and parse <c>.saplugin.sig</c> from a plugin directory.
    /// </summary>
    /// <param name="directory">The plugin directory.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The parsed <see cref="PluginSignatureEnvelope"/>, or <see langword="null"/> if missing or invalid.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Corrupted local signature files must be treated as unsigned/unverified rather than crashing enumeration.")]
    private static async ValueTask<PluginSignatureEnvelope?> TryReadSignatureEnvelopeAsync(string directory, CancellationToken cancellationToken)
    {
        string path = Path.Combine(directory, PluginStagingLayout.SignatureEnvelopeFileName);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            byte[] bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
            return JsonSerializer.Deserialize<PluginSignatureEnvelope>(bytes, PluginStagingLayout.JsonOptions);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Attempts to read and parse <c>staged-meta.json</c> from a staged plugin directory.
    /// </summary>
    /// <param name="directory">The staged plugin directory.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The parsed <see cref="StagedPluginMetadata"/>, or <see langword="null"/> if missing or invalid.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Malformed staged metadata files must not crash installed plugin enumeration.")]
    private static async ValueTask<StagedPluginMetadata?> TryReadStagedMetadataAsync(string directory, CancellationToken cancellationToken)
    {
        string path = Path.Combine(directory, PluginStagingLayout.StagedMetadataFileName);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            byte[] bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
            return JsonSerializer.Deserialize<StagedPluginMetadata>(bytes, PluginStagingLayout.JsonOptions);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Extracts the first signature key identifier from a <see cref="PluginSignatureEnvelope"/> without LINQ allocation.
    /// </summary>
    /// <param name="envelope">The signature envelope, or <see langword="null"/>.</param>
    /// <returns>The first signature entry key identifier, or <see langword="null"/>.</returns>
    private static string? GetPrimarySignatureKeyId(PluginSignatureEnvelope? envelope) =>
        envelope is { Signatures.Count: > 0 } ? envelope.Signatures[0]?.KeyId : null;

    /// <summary>
    /// Creates a failed <see cref="PluginArchiveVerificationResult"/> with the supplied diagnostic reason.
    /// </summary>
    /// <param name="reason">The diagnostic failure message.</param>
    /// <returns>A failed <see cref="PluginArchiveVerificationResult"/>.</returns>
    private static PluginArchiveVerificationResult FailedResult(string reason) =>
        new(IsValid: false, FailureReason: reason);

    /// <summary>
    /// Logs a failed repository index fetch during catalog aggregation.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="repositoryId">The repository identifier.</param>
    /// <param name="reason">The failure reason.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to fetch plugin repository '{RepositoryId}': {Reason}")]
    private static partial void LogRepositoryFetchFailed(ILogger logger, string repositoryId, string reason);

    /// <summary>
    /// Logs a rejected plugin uninstall staging request.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="pluginId">The target plugin identifier.</param>
    /// <param name="reason">The rejection reason.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Rejected plugin uninstall request for '{PluginId}': {Reason}")]
    private static partial void LogUninstallRejected(ILogger logger, string pluginId, string reason);
}
