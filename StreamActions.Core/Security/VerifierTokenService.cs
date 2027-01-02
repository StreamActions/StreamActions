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

using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Workspaces;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace StreamActions.Core.Security;

/// <summary>
/// Default implementation of <see cref="IVerifierTokenService"/> providing 256-bit CSPRNG token issuance,
/// SHA-256 hashing, <see cref="CryptographicOperations.FixedTimeEquals"/> verification, and effective expiry policy enforcement.
/// </summary>
public sealed class VerifierTokenService : IVerifierTokenService
{
    /// <summary>
    /// Minimum required number of random entropy bytes per generated verifier token (256 bits).
    /// </summary>
    public const int TokenEntropyByteCount = 32;

    /// <summary>
    /// Minimum allowed positive value for <see cref="InstanceSettings.MaxVerifierTokenLifetimeDays"/> and <see cref="Workspace.MaxVerifierTokenLifetimeDays"/>.
    /// </summary>
    public const int MinMaxLifetimeDays = 1;

    /// <summary>
    /// Maximum allowed value for <see cref="InstanceSettings.MaxVerifierTokenLifetimeDays"/> and <see cref="Workspace.MaxVerifierTokenLifetimeDays"/>.
    /// </summary>
    public const int MaxAllowedLifetimeDays = 3650;

    /// <summary>
    /// Canonical prefix prepended to generated raw workspace verifier tokens.
    /// </summary>
    private const string _rawTokenPrefix = "sa_vt_";

    /// <summary>
    /// Canonical prefix prepended to generated raw root-scoped personal access tokens.
    /// </summary>
    private const string _rawRootTokenPrefix = "sa_rt_";

    /// <summary>
    /// Maximum length of a human-readable verifier token name.
    /// </summary>
    private const int _maxNameLength = 128;

    /// <summary>
    /// JSON serializer options used for reading and writing scope arrays.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// The verifier token persistence store.
    /// </summary>
    private readonly IVerifierTokenStore _tokenStore;

    /// <summary>
    /// The workspace store used to load workspace policy flags.
    /// </summary>
    private readonly IWorkspaceStore _workspaceStore;

    /// <summary>
    /// The instance settings service used to load root policy flags.
    /// </summary>
    private readonly IInstanceSettingsService _instanceSettingsService;

    /// <summary>
    /// The time provider used for creation, usage, and expiration checks.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="VerifierTokenService"/> class.
    /// </summary>
    /// <param name="tokenStore">The verifier token persistence store.</param>
    /// <param name="workspaceStore">The workspace persistence store.</param>
    /// <param name="instanceSettingsService">The instance settings service.</param>
    /// <param name="timeProvider">The time provider.</param>
    public VerifierTokenService(
        IVerifierTokenStore tokenStore,
        IWorkspaceStore workspaceStore,
        IInstanceSettingsService instanceSettingsService,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(tokenStore);
        ArgumentNullException.ThrowIfNull(workspaceStore);
        ArgumentNullException.ThrowIfNull(instanceSettingsService);
        ArgumentNullException.ThrowIfNull(timeProvider);

        this._tokenStore = tokenStore;
        this._workspaceStore = workspaceStore;
        this._instanceSettingsService = instanceSettingsService;
        this._timeProvider = timeProvider;
    }

    /// <summary>
    /// Computes the effective verifier token expiration policy from instance and workspace settings.
    /// </summary>
    /// <param name="instanceSettings">The root instance settings.</param>
    /// <param name="workspace">The workspace settings.</param>
    /// <returns>The effective policy where root enforcement acts as a floor/cap.</returns>
    public static EffectiveVerifierTokenPolicy ComputeEffectivePolicy(
        InstanceSettings instanceSettings,
        Workspace workspace)
    {
        ArgumentNullException.ThrowIfNull(instanceSettings);
        ArgumentNullException.ThrowIfNull(workspace);

        bool effectiveRequireExpiry = instanceSettings.RequireVerifierTokenExpiry
            || workspace.RequireVerifierTokenExpiry;

        int? rootMax = instanceSettings.MaxVerifierTokenLifetimeDays is > 0
            ? instanceSettings.MaxVerifierTokenLifetimeDays
            : null;
        int? workspaceMax = workspace.MaxVerifierTokenLifetimeDays is > 0
            ? workspace.MaxVerifierTokenLifetimeDays
            : null;

        int? effectiveMax = (rootMax, workspaceMax) switch
        {
            (int r, int w) => Math.Min(r, w),
            (int r, null) => r,
            (null, int w) => w,
            _ => null,
        };

        return new EffectiveVerifierTokenPolicy(
            EffectiveRequireExpiry: effectiveRequireExpiry,
            EffectiveMaxLifetimeDays: effectiveMax,
            RootRequireExpiry: instanceSettings.RequireVerifierTokenExpiry,
            WorkspaceRequireExpiry: workspace.RequireVerifierTokenExpiry,
            RootMaxLifetimeDays: rootMax,
            WorkspaceMaxLifetimeDays: workspaceMax);
    }

    /// <inheritdoc/>
    public async ValueTask<VerifierTokenCreationResult> CreateTokenAsync(
        CreateVerifierTokenRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.WorkspaceId == Guid.Empty)
        {
            throw new ArgumentException("Workspace identifier must not be empty.", nameof(request));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(request.Name);
        string normalizedName = request.Name.Trim();
        if (normalizedName.Length > _maxNameLength)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                normalizedName.Length,
                $"Verifier token name must be {_maxNameLength} characters or fewer.");
        }

        if (request.OverlayId.HasValue && request.OverlayId.Value == Guid.Empty)
        {
            throw new ArgumentException("Overlay identifier must not be an empty GUID.", nameof(request));
        }

        List<string> normalizedScopes = NormalizeAndValidateScopes(request.Scopes);

        EffectiveVerifierTokenPolicy policy = await this.GetEffectivePolicyAsync(request.WorkspaceId, cancellationToken)
            .ConfigureAwait(false);
        DateTimeOffset now = this._timeProvider.GetUtcNow();
        ValidateExpiryAgainstPolicy(request.ExpiresAtUtc, now, policy);

        string rawToken = GenerateRawToken();
        string tokenHashHex = ComputeSha256Hex(rawToken);

        WorkspaceVerifierToken entity = new()
        {
            Id = Guid.CreateVersion7(),
            ScopeLevel = VerifierTokenOwnerScope.Workspace,
            WorkspaceId = request.WorkspaceId,
            Name = normalizedName,
            TokenHashSha256 = tokenHashHex,
            ScopesJson = JsonSerializer.Serialize(normalizedScopes, _jsonOptions),
            OverlayId = request.OverlayId,
            ExpiresAtUtc = request.ExpiresAtUtc,
            CreatedAtUtc = now,
            LastUsedAtUtc = null,
        };

        WorkspaceVerifierToken persisted = await this._tokenStore.CreateAsync(entity, cancellationToken)
            .ConfigureAwait(false);

        return new VerifierTokenCreationResult(ToSummary(persisted, now), rawToken);
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<VerifierTokenSummary>> ListTokensAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            return [];
        }

        IReadOnlyList<WorkspaceVerifierToken> tokens = await this._tokenStore
            .ListByWorkspaceAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);
        DateTimeOffset now = this._timeProvider.GetUtcNow();

        return [.. tokens.Select(t => ToSummary(t, now))];
    }

    /// <inheritdoc/>
    public async ValueTask<bool> RevokeTokenAsync(
        Guid workspaceId,
        Guid tokenId,
        CancellationToken cancellationToken = default) => workspaceId != Guid.Empty && tokenId != Guid.Empty && await this._tokenStore.RevokeAsync(workspaceId, tokenId, cancellationToken)
            .ConfigureAwait(false);

    /// <inheritdoc/>
    public async ValueTask<VerifierTokenCreationResult> RotateTokenAsync(
        RotateVerifierTokenRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.WorkspaceId == Guid.Empty)
        {
            throw new ArgumentException("Workspace identifier must not be empty.", nameof(request));
        }

        if (request.TokenId == Guid.Empty)
        {
            throw new ArgumentException("Token identifier must not be empty.", nameof(request));
        }

        WorkspaceVerifierToken existing = await this._tokenStore
            .GetByIdAsync(request.WorkspaceId, request.TokenId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"Verifier token '{request.TokenId}' was not found in workspace '{request.WorkspaceId}'.");

        EffectiveVerifierTokenPolicy policy = await this.GetEffectivePolicyAsync(request.WorkspaceId, cancellationToken)
            .ConfigureAwait(false);
        DateTimeOffset now = this._timeProvider.GetUtcNow();

        DateTimeOffset? targetExpiresAtUtc = request.ClearExpiry
            ? null
            : request.ExpiresAtUtc ?? existing.ExpiresAtUtc;
        ValidateExpiryAgainstPolicy(targetExpiresAtUtc, now, policy);

        string newRawToken = GenerateRawToken();
        string newHashHex = ComputeSha256Hex(newRawToken);

        WorkspaceVerifierToken updated = await this._tokenStore
            .RotateAsync(request.WorkspaceId, request.TokenId, newHashHex, targetExpiresAtUtc, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"Verifier token '{request.TokenId}' was not found in workspace '{request.WorkspaceId}'.");

        return new VerifierTokenCreationResult(ToSummary(updated, now), newRawToken);
    }

    /// <inheritdoc/>
    public async ValueTask<VerifierTokenValidationResult> ValidateTokenAsync(
        Guid workspaceId,
        string? rawToken,
        string requiredScope,
        Guid? requestedOverlayId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requiredScope);

        if (workspaceId == Guid.Empty || string.IsNullOrWhiteSpace(rawToken))
        {
            return new VerifierTokenValidationResult(
                VerifierTokenValidationStatus.MissingOrInvalid,
                ErrorMessage: "Verifier token is missing or invalid.");
        }

        string trimmedToken = rawToken.Trim();
        byte[] candidateHashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(trimmedToken));
        string candidateHashHex = Convert.ToHexStringLower(candidateHashBytes);

        WorkspaceVerifierToken? token = await this._tokenStore
            .GetByHashAsync(candidateHashHex, cancellationToken)
            .ConfigureAwait(false);
        if (token is null)
        {
            return new VerifierTokenValidationResult(
                VerifierTokenValidationStatus.MissingOrInvalid,
                ErrorMessage: "Verifier token is invalid.");
        }

        byte[]? storedHashBytes = TryDecodeSha256Hex(token.TokenHashSha256);
        if (storedHashBytes is null || !CryptographicOperations.FixedTimeEquals(candidateHashBytes, storedHashBytes))
        {
            return new VerifierTokenValidationResult(
                VerifierTokenValidationStatus.MissingOrInvalid,
                ErrorMessage: "Verifier token is invalid.");
        }

        if (token.ScopeLevel != VerifierTokenOwnerScope.Workspace || token.WorkspaceId != workspaceId)
        {
            return new VerifierTokenValidationResult(
                VerifierTokenValidationStatus.MissingOrInvalid,
                ErrorMessage: "Verifier token is invalid.");
        }

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        if (token.ExpiresAtUtc.HasValue && token.ExpiresAtUtc.Value <= now)
        {
            return new VerifierTokenValidationResult(
                VerifierTokenValidationStatus.Expired,
                ErrorMessage: "Verifier token has expired.");
        }

        IReadOnlyList<string> scopes = ParseScopes(token.ScopesJson);
        if (!scopes.Contains(requiredScope, StringComparer.Ordinal))
        {
            return new VerifierTokenValidationResult(
                VerifierTokenValidationStatus.InsufficientScope,
                ErrorMessage: $"Verifier token lacks required scope '{requiredScope}'.");
        }

        if (token.OverlayId.HasValue
            && (string.Equals(requiredScope, VerifierTokenScopes.OverlayView, StringComparison.Ordinal) || requestedOverlayId.HasValue)
            && requestedOverlayId != token.OverlayId)
        {
            return new VerifierTokenValidationResult(
                VerifierTokenValidationStatus.OverlayMismatch,
                ErrorMessage: "Verifier token is bound to a different overlay.");
        }

        await this._tokenStore.TouchLastUsedAsync(token.Id, now, cancellationToken).ConfigureAwait(false);
        VerifierTokenSummary summary = ToSummary(token, now) with { LastUsedAtUtc = now };

        return new VerifierTokenValidationResult(
            VerifierTokenValidationStatus.Valid,
            Token: summary);
    }

    /// <inheritdoc/>
    public async ValueTask<EffectiveVerifierTokenPolicy> GetEffectivePolicyAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            throw new ArgumentException("Workspace identifier must not be empty.", nameof(workspaceId));
        }

        InstanceSettings instanceSettings = await this._instanceSettingsService
            .GetAsync(cancellationToken)
            .ConfigureAwait(false);
        Workspace workspace = await this._workspaceStore
            .GetByIdAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"Workspace '{workspaceId}' was not found.");

        return ComputeEffectivePolicy(instanceSettings, workspace);
    }

    /// <inheritdoc/>
    public async ValueTask<RootVerifierTokenCreationResult> CreateRootTokenAsync(
        CreateRootVerifierTokenRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Name);

        string normalizedName = request.Name.Trim();
        if (normalizedName.Length > _maxNameLength)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                normalizedName.Length,
                $"Verifier token name must be {_maxNameLength} characters or fewer.");
        }

        if (request.CreatedByUserId.HasValue && request.CreatedByUserId.Value == Guid.Empty)
        {
            throw new ArgumentException("Creator user identifier must not be an empty GUID.", nameof(request));
        }

        List<string> normalizedScopes = NormalizeAndValidateScopes(request.Scopes, allowRootScopesOnly: true);

        InstanceSettings instanceSettings = await this._instanceSettingsService
            .GetAsync(cancellationToken)
            .ConfigureAwait(false);
        EffectiveVerifierTokenPolicy policy = ComputeRootPolicy(instanceSettings);
        DateTimeOffset now = this._timeProvider.GetUtcNow();
        ValidateExpiryAgainstPolicy(request.ExpiresAtUtc, now, policy);

        string rawToken = GenerateRawToken(_rawRootTokenPrefix);
        string tokenHashHex = ComputeSha256Hex(rawToken);

        WorkspaceVerifierToken entity = new()
        {
            Id = Guid.CreateVersion7(),
            ScopeLevel = VerifierTokenOwnerScope.Root,
            WorkspaceId = null,
            CreatedByUserId = request.CreatedByUserId,
            Name = normalizedName,
            TokenHashSha256 = tokenHashHex,
            ScopesJson = JsonSerializer.Serialize(normalizedScopes, _jsonOptions),
            OverlayId = null,
            ExpiresAtUtc = request.ExpiresAtUtc,
            CreatedAtUtc = now,
            LastUsedAtUtc = null,
        };

        WorkspaceVerifierToken persisted = await this._tokenStore.CreateAsync(entity, cancellationToken)
            .ConfigureAwait(false);

        return new RootVerifierTokenCreationResult(ToRootSummary(persisted, now), rawToken);
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<RootVerifierTokenSummary>> ListRootTokensAsync(
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<WorkspaceVerifierToken> tokens = await this._tokenStore
            .ListRootTokensAsync(cancellationToken)
            .ConfigureAwait(false);
        DateTimeOffset now = this._timeProvider.GetUtcNow();

        return [.. tokens.Select(t => ToRootSummary(t, now))];
    }

    /// <inheritdoc/>
    public async ValueTask<bool> RevokeRootTokenAsync(
        Guid tokenId,
        CancellationToken cancellationToken = default) =>
        tokenId != Guid.Empty && await this._tokenStore.RevokeRootAsync(tokenId, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc/>
    public async ValueTask<RootVerifierTokenCreationResult> RotateRootTokenAsync(
        RotateRootVerifierTokenRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.TokenId == Guid.Empty)
        {
            throw new ArgumentException("Token identifier must not be empty.", nameof(request));
        }

        WorkspaceVerifierToken existing = await this._tokenStore
            .GetRootByIdAsync(request.TokenId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"Root verifier token '{request.TokenId}' was not found.");

        InstanceSettings instanceSettings = await this._instanceSettingsService
            .GetAsync(cancellationToken)
            .ConfigureAwait(false);
        EffectiveVerifierTokenPolicy policy = ComputeRootPolicy(instanceSettings);
        DateTimeOffset now = this._timeProvider.GetUtcNow();

        DateTimeOffset? targetExpiresAtUtc = request.ClearExpiry
            ? null
            : request.ExpiresAtUtc ?? existing.ExpiresAtUtc;
        ValidateExpiryAgainstPolicy(targetExpiresAtUtc, now, policy);

        string newRawToken = GenerateRawToken(_rawRootTokenPrefix);
        string newHashHex = ComputeSha256Hex(newRawToken);

        WorkspaceVerifierToken updated = await this._tokenStore
            .RotateRootAsync(request.TokenId, newHashHex, targetExpiresAtUtc, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"Root verifier token '{request.TokenId}' was not found.");

        return new RootVerifierTokenCreationResult(ToRootSummary(updated, now), newRawToken);
    }

    /// <inheritdoc/>
    public async ValueTask<RootVerifierTokenValidationResult> ValidateRootTokenAsync(
        string? rawToken,
        string requiredScope,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requiredScope);

        if (string.IsNullOrWhiteSpace(rawToken))
        {
            return new RootVerifierTokenValidationResult(
                VerifierTokenValidationStatus.MissingOrInvalid,
                ErrorMessage: "Root verifier token is missing or invalid.");
        }

        string trimmedToken = rawToken.Trim();
        byte[] candidateHashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(trimmedToken));
        string candidateHashHex = Convert.ToHexStringLower(candidateHashBytes);

        WorkspaceVerifierToken? token = await this._tokenStore
            .GetByHashAsync(candidateHashHex, cancellationToken)
            .ConfigureAwait(false);
        if (token is null)
        {
            return new RootVerifierTokenValidationResult(
                VerifierTokenValidationStatus.MissingOrInvalid,
                ErrorMessage: "Root verifier token is invalid.");
        }

        byte[]? storedHashBytes = TryDecodeSha256Hex(token.TokenHashSha256);
        if (storedHashBytes is null || !CryptographicOperations.FixedTimeEquals(candidateHashBytes, storedHashBytes))
        {
            return new RootVerifierTokenValidationResult(
                VerifierTokenValidationStatus.MissingOrInvalid,
                ErrorMessage: "Root verifier token is invalid.");
        }

        if (token.ScopeLevel != VerifierTokenOwnerScope.Root || token.WorkspaceId is not null)
        {
            return new RootVerifierTokenValidationResult(
                VerifierTokenValidationStatus.MissingOrInvalid,
                ErrorMessage: "Root verifier token is invalid.");
        }

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        if (token.ExpiresAtUtc.HasValue && token.ExpiresAtUtc.Value <= now)
        {
            return new RootVerifierTokenValidationResult(
                VerifierTokenValidationStatus.Expired,
                ErrorMessage: "Root verifier token has expired.");
        }

        IReadOnlyList<string> scopes = ParseScopes(token.ScopesJson);
        if (!VerifierTokenScopes.IsValidRootScope(requiredScope) || !scopes.Contains(requiredScope, StringComparer.Ordinal))
        {
            return new RootVerifierTokenValidationResult(
                VerifierTokenValidationStatus.InsufficientScope,
                ErrorMessage: $"Root verifier token lacks required scope '{requiredScope}'.");
        }

        await this._tokenStore.TouchLastUsedAsync(token.Id, now, cancellationToken).ConfigureAwait(false);
        RootVerifierTokenSummary summary = ToRootSummary(token, now) with { LastUsedAtUtc = now };

        return new RootVerifierTokenValidationResult(
            VerifierTokenValidationStatus.Valid,
            Token: summary);
    }

    /// <summary>
    /// Computes the expiration policy applied to root-scoped personal access tokens from instance settings.
    /// </summary>
    /// <param name="instanceSettings">The root instance settings.</param>
    /// <returns>An <see cref="EffectiveVerifierTokenPolicy"/> containing the instance-level requirements.</returns>
    private static EffectiveVerifierTokenPolicy ComputeRootPolicy(InstanceSettings instanceSettings)
    {
        int? rootMax = instanceSettings.MaxVerifierTokenLifetimeDays is > 0
            ? instanceSettings.MaxVerifierTokenLifetimeDays
            : null;

        return new EffectiveVerifierTokenPolicy(
            EffectiveRequireExpiry: instanceSettings.RequireVerifierTokenExpiry,
            EffectiveMaxLifetimeDays: rootMax,
            RootRequireExpiry: instanceSettings.RequireVerifierTokenExpiry,
            WorkspaceRequireExpiry: false,
            RootMaxLifetimeDays: rootMax,
            WorkspaceMaxLifetimeDays: null);
    }

    /// <summary>
    /// Generates a new URL-safe verifier token with 256 bits of CSPRNG entropy.
    /// </summary>
    /// <param name="prefix">The prefix identifying the token domain.</param>
    /// <returns>The raw verifier token string.</returns>
    private static string GenerateRawToken(string prefix = _rawTokenPrefix)
    {
        byte[] entropy = RandomNumberGenerator.GetBytes(TokenEntropyByteCount);
        return string.Concat(prefix, Base64Url.EncodeToString(entropy));
    }

    /// <summary>
    /// Computes the lowercase hex-encoded SHA-256 hash of <paramref name="rawToken"/>.
    /// </summary>
    /// <param name="rawToken">The raw verifier token string.</param>
    /// <returns>A 64-character lowercase hex digest.</returns>
    private static string ComputeSha256Hex(string rawToken) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken)));

    /// <summary>
    /// Attempts to decode a 64-character SHA-256 hex digest into its 32-byte binary form.
    /// </summary>
    /// <param name="hex">The hex string to decode.</param>
    /// <returns>A 32-byte array when valid; otherwise, <see langword="null"/>.</returns>
    private static byte[]? TryDecodeSha256Hex(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex) || hex.Length != 64)
        {
            return null;
        }

        try
        {
            return Convert.FromHexString(hex);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// Validates and deduplicates the requested verifier token scopes.
    /// </summary>
    /// <param name="scopes">The candidate scope collection.</param>
    /// <param name="allowRootScopesOnly">
    /// When <see langword="true"/>, requires every scope to pass <see cref="VerifierTokenScopes.IsValidRootScope"/>;
    /// otherwise requires every scope to pass <see cref="VerifierTokenScopes.IsValid"/>.
    /// </param>
    /// <returns>A deduplicated list of valid scopes.</returns>
    private static List<string> NormalizeAndValidateScopes(
        IReadOnlyCollection<string> scopes,
        bool allowRootScopesOnly = false)
    {
        ArgumentNullException.ThrowIfNull(scopes);
        List<string> normalized = [];
        HashSet<string> seen = new(StringComparer.Ordinal);

        foreach (string rawScope in scopes)
        {
            if (string.IsNullOrWhiteSpace(rawScope))
            {
                throw new ArgumentException("Verifier token scopes must not contain empty values.", nameof(scopes));
            }

            string scope = rawScope.Trim();
            bool valid = allowRootScopesOnly
                ? VerifierTokenScopes.IsValidRootScope(scope)
                : VerifierTokenScopes.IsValid(scope);
            if (!valid)
            {
                throw new ArgumentException(
                    allowRootScopesOnly
                        ? $"Unknown or non-root verifier token scope '{scope}'."
                        : $"Unknown verifier token scope '{scope}'.",
                    nameof(scopes));
            }

            if (seen.Add(scope))
            {
                normalized.Add(scope);
            }
        }

        return normalized.Count == 0
            ? throw new ArgumentException("At least one verifier token scope must be selected.", nameof(scopes))
            : normalized;
    }

    /// <summary>
    /// Validates a requested expiration timestamp against the effective instance and workspace policy.
    /// </summary>
    /// <param name="expiresAtUtc">The requested expiration timestamp.</param>
    /// <param name="now">The current UTC time.</param>
    /// <param name="policy">The effective expiration policy.</param>
    private static void ValidateExpiryAgainstPolicy(
        DateTimeOffset? expiresAtUtc,
        DateTimeOffset now,
        EffectiveVerifierTokenPolicy policy)
    {
        if (policy.EffectiveRequireExpiry && !expiresAtUtc.HasValue)
        {
            throw new InvalidOperationException("Verifier token expiration is required by the effective instance or workspace policy.");
        }

        if (expiresAtUtc.HasValue)
        {
            if (expiresAtUtc.Value <= now)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(expiresAtUtc),
                    expiresAtUtc.Value,
                    "Verifier token expiration timestamp must be in the future.");
            }

            if (policy.EffectiveMaxLifetimeDays.HasValue)
            {
                DateTimeOffset maxAllowedExpiresAtUtc = now.AddDays(policy.EffectiveMaxLifetimeDays.Value);
                if (expiresAtUtc.Value > maxAllowedExpiresAtUtc)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(expiresAtUtc),
                        expiresAtUtc.Value,
                        $"Verifier token lifetime cannot exceed {policy.EffectiveMaxLifetimeDays.Value} days.");
                }
            }
        }
    }

    /// <summary>
    /// Deserializes the JSON scope array stored on a <see cref="WorkspaceVerifierToken"/>.
    /// </summary>
    /// <param name="scopesJson">The serialized JSON scope array.</param>
    /// <returns>The parsed list of scope strings.</returns>
    private static IReadOnlyList<string> ParseScopes(string? scopesJson)
    {
        if (string.IsNullOrWhiteSpace(scopesJson))
        {
            return [];
        }

        try
        {
            string[]? parsed = JsonSerializer.Deserialize<string[]>(scopesJson, _jsonOptions);
            return parsed is null ? [] : [.. parsed.Where(static s => !string.IsNullOrWhiteSpace(s))];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>
    /// Maps a workspace-scoped <see cref="WorkspaceVerifierToken"/> entity to a non-secret <see cref="VerifierTokenSummary"/>.
    /// </summary>
    /// <param name="entity">The persisted workspace token entity.</param>
    /// <param name="now">The current UTC timestamp.</param>
    /// <returns>A non-secret <see cref="VerifierTokenSummary"/>.</returns>
    private static VerifierTokenSummary ToSummary(WorkspaceVerifierToken entity, DateTimeOffset now) =>
        new(
            Id: entity.Id,
            WorkspaceId: entity.WorkspaceId ?? throw new InvalidOperationException($"Workspace verifier token '{entity.Id}' is missing a WorkspaceId."),
            Name: entity.Name,
            Scopes: ParseScopes(entity.ScopesJson),
            OverlayId: entity.OverlayId,
            ExpiresAtUtc: entity.ExpiresAtUtc,
            CreatedAtUtc: entity.CreatedAtUtc,
            LastUsedAtUtc: entity.LastUsedAtUtc,
            IsExpired: entity.ExpiresAtUtc.HasValue && entity.ExpiresAtUtc.Value <= now);

    /// <summary>
    /// Maps a root-scoped <see cref="WorkspaceVerifierToken"/> entity to a non-secret <see cref="RootVerifierTokenSummary"/>.
    /// </summary>
    /// <param name="entity">The persisted root token entity.</param>
    /// <param name="now">The current UTC timestamp.</param>
    /// <returns>A non-secret <see cref="RootVerifierTokenSummary"/>.</returns>
    private static RootVerifierTokenSummary ToRootSummary(WorkspaceVerifierToken entity, DateTimeOffset now) =>
        new(
            Id: entity.Id,
            Name: entity.Name,
            Scopes: ParseScopes(entity.ScopesJson),
            CreatedByUserId: entity.CreatedByUserId,
            ExpiresAtUtc: entity.ExpiresAtUtc,
            CreatedAtUtc: entity.CreatedAtUtc,
            LastUsedAtUtc: entity.LastUsedAtUtc,
            IsExpired: entity.ExpiresAtUtc.HasValue && entity.ExpiresAtUtc.Value <= now);
}
