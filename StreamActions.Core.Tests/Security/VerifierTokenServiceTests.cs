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

using FluentAssertions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Security;
using StreamActions.Core.Workspaces;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Core.Tests.Security;

/// <summary>
/// Unit tests for <see cref="VerifierTokenScopes"/> and <see cref="VerifierTokenService"/>.
/// </summary>
public sealed class VerifierTokenServiceTests
{
    #region VerifierTokenScopes

    /// <summary>
    /// Verifies that <see cref="VerifierTokenScopes.All"/> exposes all built-in scopes and <see cref="VerifierTokenScopes.IsValid"/> validates them accurately.
    /// </summary>
    [Theory]
    [InlineData(VerifierTokenScopes.OverlayView, true)]
    [InlineData(VerifierTokenScopes.ApiCommandsRead, true)]
    [InlineData(VerifierTokenScopes.ApiQueuesWrite, true)]
    [InlineData(VerifierTokenScopes.ApiTimersTrigger, true)]
    [InlineData(VerifierTokenScopes.ApiOverlaysCupDrop, true)]
    [InlineData(VerifierTokenScopes.ApiTriggersInvoke, true)]
    [InlineData("OVERLAY:VIEW", false)]
    [InlineData("overlay:edit", false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData(null, false)]
    [Trait("Member", "VerifierTokenScopes")]
    public void VerifierTokenScopesIsValidMatchesCanonicalScopesOnly(string? scope, bool expectedValid)
    {
        _ = VerifierTokenScopes.All.Should().HaveCount(6);
        _ = VerifierTokenScopes.All.Should().Contain([
            "overlay:view",
            "api:commands:read",
            "api:queues:write",
            "api:timers:trigger",
            "api:overlays:cup:drop",
            "api:triggers:invoke",
        ]);

        _ = VerifierTokenScopes.IsValid(scope).Should().Be(expectedValid);
    }

    #endregion

    #region CreateTokenAsync

    /// <summary>
    /// Verifies that <see cref="VerifierTokenService.CreateTokenAsync"/> generates 256-bit CSPRNG URL-safe tokens,
    /// stores only a lowercase 64-char SHA-256 hash, and produces unique secrets across repeated creations.
    /// </summary>
    [Fact]
    [Trait("Member", "CreateTokenAsync")]
    public async Task CreateTokenAsyncGeneratesUnique256BitTokensAndStoresLowercaseSha256Hash()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        TestHarness harness = new();
        HashSet<string> rawTokens = new(StringComparer.Ordinal);
        HashSet<string> storedHashes = new(StringComparer.Ordinal);

        for (int i = 0; i < 100; i++)
        {
            VerifierTokenCreationResult result = await harness.Service.CreateTokenAsync(
                new CreateVerifierTokenRequest(
                    harness.Workspace.Id,
                    $"Token-{i}",
                    [VerifierTokenScopes.ApiCommandsRead]),
                ct);

            _ = result.RawToken.Should().StartWith("sa_vt_");
            string encodedPart = result.RawToken["sa_vt_".Length..];
            byte[] decodedBytes = Base64Url.DecodeFromChars(encodedPart);
            _ = decodedBytes.Should().HaveCount(32);

            _ = rawTokens.Add(result.RawToken).Should().BeTrue();

            WorkspaceVerifierToken persisted = (await harness.Store.GetByIdAsync(harness.Workspace.Id, result.Token.Id, ct))!;
            _ = persisted.Should().NotBeNull();
            _ = persisted.TokenHashSha256.Should().HaveLength(64);
            _ = persisted.TokenHashSha256.Should().MatchRegex("^[0-9a-f]{64}$");
            string expectedHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(result.RawToken)));
            _ = persisted.TokenHashSha256.Should().Be(expectedHash);
            _ = persisted.TokenHashSha256.Should().NotBe(result.RawToken);
            _ = storedHashes.Add(persisted.TokenHashSha256).Should().BeTrue();
        }
    }

    /// <summary>
    /// Verifies that <see cref="VerifierTokenService.CreateTokenAsync"/> enforces scope, name, and overlay validation.
    /// </summary>
    [Fact]
    [Trait("Member", "CreateTokenAsync")]
    public async Task CreateTokenAsyncWithInvalidInputsThrowsArgumentException()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        TestHarness harness = new();

        Func<Task> emptyScopes = async () => _ = await harness.Service.CreateTokenAsync(
            new CreateVerifierTokenRequest(harness.Workspace.Id, "Bad", []),
            ct).ConfigureAwait(false);
        _ = await emptyScopes.Should().ThrowAsync<ArgumentException>();

        Func<Task> unknownScope = async () => _ = await harness.Service.CreateTokenAsync(
            new CreateVerifierTokenRequest(harness.Workspace.Id, "Bad", ["api:invalid:scope"]),
            ct).ConfigureAwait(false);
        _ = await unknownScope.Should().ThrowAsync<ArgumentException>();

        Func<Task> emptyOverlayId = async () => _ = await harness.Service.CreateTokenAsync(
            new CreateVerifierTokenRequest(harness.Workspace.Id, "Bad", [VerifierTokenScopes.OverlayView], OverlayId: Guid.Empty),
            ct).ConfigureAwait(false);
        _ = await emptyOverlayId.Should().ThrowAsync<ArgumentException>();
    }

    #endregion

    #region GetEffectivePolicyAsync

    /// <summary>
    /// Verifies that root and workspace expiry policies combine using strictest-wins semantics
    /// (OR for <c>RequireVerifierTokenExpiry</c>, minimum positive value for <c>MaxVerifierTokenLifetimeDays</c>).
    /// </summary>
    [Theory]
    [InlineData(false, null, false, null, false, null)]
    [InlineData(true, null, false, null, true, null)]
    [InlineData(false, null, true, null, true, null)]
    [InlineData(true, 90, false, 30, true, 30)]
    [InlineData(false, 30, true, 90, true, 30)]
    [InlineData(false, null, false, 45, false, 45)]
    [InlineData(false, 60, false, null, false, 60)]
    [Trait("Member", "GetEffectivePolicyAsync")]
    public async Task GetEffectivePolicyAsyncCombinesRootAndWorkspacePoliciesWithStrictestWins(
        bool rootRequire,
        int? rootMax,
        bool workspaceRequire,
        int? workspaceMax,
        bool expectedRequire,
        int? expectedMax)
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        TestHarness harness = new();
        harness.InstanceSettings.RequireVerifierTokenExpiry = rootRequire;
        harness.InstanceSettings.MaxVerifierTokenLifetimeDays = rootMax;
        harness.Workspace.RequireVerifierTokenExpiry = workspaceRequire;
        harness.Workspace.MaxVerifierTokenLifetimeDays = workspaceMax;

        EffectiveVerifierTokenPolicy policy = await harness.Service.GetEffectivePolicyAsync(harness.Workspace.Id, ct);

        _ = policy.EffectiveRequireExpiry.Should().Be(expectedRequire);
        _ = policy.EffectiveMaxLifetimeDays.Should().Be(expectedMax);
        _ = policy.RootRequireExpiry.Should().Be(rootRequire);
        _ = policy.WorkspaceRequireExpiry.Should().Be(workspaceRequire);
        _ = policy.RootMaxLifetimeDays.Should().Be(rootMax);
        _ = policy.WorkspaceMaxLifetimeDays.Should().Be(workspaceMax);
    }

    /// <summary>
    /// Verifies that <see cref="VerifierTokenService.CreateTokenAsync"/> and <see cref="VerifierTokenService.RotateTokenAsync"/>
    /// reject non-expiring tokens when required, past expiration dates, and lifetimes exceeding the effective cap.
    /// </summary>
    [Fact]
    [Trait("Member", "GetEffectivePolicyAsync")]
    public async Task CreateAndRotateEnforceEffectiveRootAndWorkspaceExpiryPolicy()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        TestHarness harness = new();
        harness.InstanceSettings.RequireVerifierTokenExpiry = true;
        harness.InstanceSettings.MaxVerifierTokenLifetimeDays = 90;
        harness.Workspace.RequireVerifierTokenExpiry = false;
        harness.Workspace.MaxVerifierTokenLifetimeDays = 30;

        DateTimeOffset now = harness.TimeProvider.GetUtcNow();

        Func<Task> nonExpiring = async () => _ = await harness.Service.CreateTokenAsync(
            new CreateVerifierTokenRequest(harness.Workspace.Id, "NoExpiry", [VerifierTokenScopes.ApiCommandsRead], ExpiresAtUtc: null),
            ct).ConfigureAwait(false);
        _ = await nonExpiring.Should().ThrowAsync<InvalidOperationException>();

        Func<Task> pastExpiry = async () => _ = await harness.Service.CreateTokenAsync(
            new CreateVerifierTokenRequest(harness.Workspace.Id, "Past", [VerifierTokenScopes.ApiCommandsRead], ExpiresAtUtc: now),
            ct).ConfigureAwait(false);
        _ = await pastExpiry.Should().ThrowAsync<ArgumentOutOfRangeException>();

        Func<Task> overCap = async () => _ = await harness.Service.CreateTokenAsync(
            new CreateVerifierTokenRequest(harness.Workspace.Id, "OverCap", [VerifierTokenScopes.ApiCommandsRead], ExpiresAtUtc: now.AddDays(31)),
            ct).ConfigureAwait(false);
        _ = await overCap.Should().ThrowAsync<ArgumentOutOfRangeException>();

        VerifierTokenCreationResult valid = await harness.Service.CreateTokenAsync(
            new CreateVerifierTokenRequest(harness.Workspace.Id, "Valid", [VerifierTokenScopes.ApiCommandsRead], ExpiresAtUtc: now.AddDays(30)),
            ct);
        _ = valid.Token.ExpiresAtUtc.Should().Be(now.AddDays(30));

        // Rotating with ClearExpiry: true fails because effective RequireVerifierTokenExpiry is true.
        Func<Task> clearOnRotate = async () => _ = await harness.Service.RotateTokenAsync(
            new RotateVerifierTokenRequest(harness.Workspace.Id, valid.Token.Id, ClearExpiry: true),
            ct).ConfigureAwait(false);
        _ = await clearOnRotate.Should().ThrowAsync<InvalidOperationException>();

        // Rotating past the 30-day workspace cap fails even though root cap is 90 days.
        Func<Task> overCapOnRotate = async () => _ = await harness.Service.RotateTokenAsync(
            new RotateVerifierTokenRequest(harness.Workspace.Id, valid.Token.Id, ExpiresAtUtc: now.AddDays(45)),
            ct).ConfigureAwait(false);
        _ = await overCapOnRotate.Should().ThrowAsync<ArgumentOutOfRangeException>();
    }

    #endregion

    #region ValidateTokenAsync

    /// <summary>
    /// Verifies <see cref="VerifierTokenService.ValidateTokenAsync"/> across valid, missing/invalid, wrong-workspace,
    /// revoked, expired boundary (<see cref="FakeTimeProvider"/>), scope mismatch, and overlay binding scenarios.
    /// </summary>
    [Fact]
    [Trait("Member", "ValidateTokenAsync")]
    public async Task ValidateTokenAsyncEnforcesIsolationExpiryScopeAndOverlayBinding()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        TestHarness harness = new();
        Guid overlayA = Guid.NewGuid();
        Guid overlayB = Guid.NewGuid();
        DateTimeOffset t0 = harness.TimeProvider.GetUtcNow();

        VerifierTokenCreationResult boundOverlayToken = await harness.Service.CreateTokenAsync(
            new CreateVerifierTokenRequest(
                harness.Workspace.Id,
                "Overlay A",
                [VerifierTokenScopes.OverlayView],
                OverlayId: overlayA,
                ExpiresAtUtc: t0.AddHours(1)),
            ct);

        VerifierTokenCreationResult unboundOverlayToken = await harness.Service.CreateTokenAsync(
            new CreateVerifierTokenRequest(
                harness.Workspace.Id,
                "Any Overlay",
                [VerifierTokenScopes.OverlayView],
                OverlayId: null,
                ExpiresAtUtc: null),
            ct);

        // Missing / empty / unknown token -> MissingOrInvalid.
        _ = (await harness.Service.ValidateTokenAsync(harness.Workspace.Id, null, VerifierTokenScopes.OverlayView, overlayA, ct))
            .Status.Should().Be(VerifierTokenValidationStatus.MissingOrInvalid);
        _ = (await harness.Service.ValidateTokenAsync(harness.Workspace.Id, "   ", VerifierTokenScopes.OverlayView, overlayA, ct))
            .Status.Should().Be(VerifierTokenValidationStatus.MissingOrInvalid);
        _ = (await harness.Service.ValidateTokenAsync(harness.Workspace.Id, "sa_vt_nonexistent", VerifierTokenScopes.OverlayView, overlayA, ct))
            .Status.Should().Be(VerifierTokenValidationStatus.MissingOrInvalid);

        // Cross-workspace isolation -> MissingOrInvalid.
        Guid otherWorkspaceId = Guid.NewGuid();
        _ = (await harness.Service.ValidateTokenAsync(otherWorkspaceId, boundOverlayToken.RawToken, VerifierTokenScopes.OverlayView, overlayA, ct))
            .Status.Should().Be(VerifierTokenValidationStatus.MissingOrInvalid);

        // Scope mismatch -> InsufficientScope.
        _ = (await harness.Service.ValidateTokenAsync(harness.Workspace.Id, boundOverlayToken.RawToken, VerifierTokenScopes.ApiQueuesWrite, null, ct))
            .Status.Should().Be(VerifierTokenValidationStatus.InsufficientScope);

        // OverlayId binding: null or wrong overlayId -> OverlayMismatch; matching overlayId -> Valid.
        _ = (await harness.Service.ValidateTokenAsync(harness.Workspace.Id, boundOverlayToken.RawToken, VerifierTokenScopes.OverlayView, null, ct))
            .Status.Should().Be(VerifierTokenValidationStatus.OverlayMismatch);
        _ = (await harness.Service.ValidateTokenAsync(harness.Workspace.Id, boundOverlayToken.RawToken, VerifierTokenScopes.OverlayView, overlayB, ct))
            .Status.Should().Be(VerifierTokenValidationStatus.OverlayMismatch);

        VerifierTokenValidationResult validBound = await harness.Service.ValidateTokenAsync(
            harness.Workspace.Id,
            boundOverlayToken.RawToken,
            VerifierTokenScopes.OverlayView,
            overlayA,
            ct);
        _ = validBound.IsValid.Should().BeTrue();
        _ = validBound.Status.Should().Be(VerifierTokenValidationStatus.Valid);
        _ = validBound.Token!.LastUsedAtUtc.Should().Be(t0);

        // Unbound overlay token works for both null and explicit overlay IDs.
        _ = (await harness.Service.ValidateTokenAsync(harness.Workspace.Id, unboundOverlayToken.RawToken, VerifierTokenScopes.OverlayView, null, ct))
            .IsValid.Should().BeTrue();
        _ = (await harness.Service.ValidateTokenAsync(harness.Workspace.Id, unboundOverlayToken.RawToken, VerifierTokenScopes.OverlayView, overlayB, ct))
            .IsValid.Should().BeTrue();

        // Advance FakeTimeProvider to 1 tick before expiry -> still Valid.
        harness.TimeProvider.SetUtcNow(t0.AddHours(1).AddTicks(-1));
        _ = (await harness.Service.ValidateTokenAsync(harness.Workspace.Id, boundOverlayToken.RawToken, VerifierTokenScopes.OverlayView, overlayA, ct))
            .IsValid.Should().BeTrue();

        // Advance FakeTimeProvider to exact expiry boundary -> Expired.
        harness.TimeProvider.SetUtcNow(t0.AddHours(1));
        _ = (await harness.Service.ValidateTokenAsync(harness.Workspace.Id, boundOverlayToken.RawToken, VerifierTokenScopes.OverlayView, overlayA, ct))
            .Status.Should().Be(VerifierTokenValidationStatus.Expired);

        // Revoking removes token -> MissingOrInvalid.
        _ = (await harness.Service.RevokeTokenAsync(harness.Workspace.Id, unboundOverlayToken.Token.Id, ct)).Should().BeTrue();
        _ = (await harness.Service.ValidateTokenAsync(harness.Workspace.Id, unboundOverlayToken.RawToken, VerifierTokenScopes.OverlayView, null, ct))
            .Status.Should().Be(VerifierTokenValidationStatus.MissingOrInvalid);
    }

    /// <summary>
    /// Verifies that <see cref="VerifierTokenService.ValidateTokenAsync"/> checks candidate hash bytes with
    /// <see cref="CryptographicOperations.FixedTimeEquals"/> rather than trusting an arbitrary store match.
    /// </summary>
    [Fact]
    [Trait("Member", "ValidateTokenAsync")]
    public async Task ValidateTokenAsyncWhenStoreReturnsMismatchedHashRecordRejectsViaFixedTimeEquals()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        WorkspaceVerifierToken mismatchedRecord = new()
        {
            Id = Guid.NewGuid(),
            WorkspaceId = workspaceId,
            Name = "Tampered",
            TokenHashSha256 = new string('0', 64),
            ScopesJson = "[\"api:commands:read\"]",
            CreatedAtUtc = DateTimeOffset.UtcNow,
        };

        FixedReturnVerifierTokenStore fixedStore = new(mismatchedRecord);
        StubWorkspaceStore workspaceStore = new(new Workspace { Id = workspaceId, Name = "Test", PrimaryPlatformId = "twitch" });
        StubInstanceSettingsService settingsService = new(new InstanceSettings());
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero));
        VerifierTokenService service = new(fixedStore, workspaceStore, settingsService, fakeTime);

        VerifierTokenValidationResult result = await service.ValidateTokenAsync(
            workspaceId,
            "sa_vt_some_presented_token",
            VerifierTokenScopes.ApiCommandsRead,
            cancellationToken: ct);

        _ = result.IsValid.Should().BeFalse();
        _ = result.Status.Should().Be(VerifierTokenValidationStatus.MissingOrInvalid);
    }

    #endregion

    #region RotateTokenAsync

    /// <summary>
    /// Verifies that <see cref="VerifierTokenService.RotateTokenAsync"/> issues a fresh secret,
    /// immediately invalidates the old secret, and clears <c>LastUsedAtUtc</c>.
    /// </summary>
    [Fact]
    [Trait("Member", "RotateTokenAsync")]
    public async Task RotateTokenAsyncInvalidatesOldSecretIssuesFreshTokenAndResetsLastUsed()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        TestHarness harness = new();
        DateTimeOffset t0 = harness.TimeProvider.GetUtcNow();

        VerifierTokenCreationResult created = await harness.Service.CreateTokenAsync(
            new CreateVerifierTokenRequest(
                harness.Workspace.Id,
                "Trigger Bot",
                [VerifierTokenScopes.ApiTriggersInvoke],
                ExpiresAtUtc: t0.AddDays(10)),
            ct);

        _ = (await harness.Service.ValidateTokenAsync(harness.Workspace.Id, created.RawToken, VerifierTokenScopes.ApiTriggersInvoke, cancellationToken: ct))
            .IsValid.Should().BeTrue();

        harness.TimeProvider.Advance(TimeSpan.FromDays(1));
        VerifierTokenCreationResult rotated = await harness.Service.RotateTokenAsync(
            new RotateVerifierTokenRequest(harness.Workspace.Id, created.Token.Id),
            ct);

        _ = rotated.RawToken.Should().NotBe(created.RawToken);
        _ = rotated.Token.Id.Should().Be(created.Token.Id);
        _ = rotated.Token.LastUsedAtUtc.Should().BeNull();
        _ = rotated.Token.ExpiresAtUtc.Should().Be(t0.AddDays(10));

        _ = (await harness.Service.ValidateTokenAsync(harness.Workspace.Id, created.RawToken, VerifierTokenScopes.ApiTriggersInvoke, cancellationToken: ct))
            .Status.Should().Be(VerifierTokenValidationStatus.MissingOrInvalid);

        VerifierTokenValidationResult newValidation = await harness.Service.ValidateTokenAsync(
            harness.Workspace.Id,
            rotated.RawToken,
            VerifierTokenScopes.ApiTriggersInvoke,
            cancellationToken: ct);
        _ = newValidation.IsValid.Should().BeTrue();
        _ = newValidation.Token!.LastUsedAtUtc.Should().Be(t0.AddDays(1));
    }

    #endregion

    #region RootTokens

    /// <summary>
    /// Verifies that root-only scopes remain excluded from <see cref="VerifierTokenScopes.All"/>
    /// and are validated exclusively by <see cref="VerifierTokenScopes.IsValidRootScope"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "IsValidRootScope")]
    public void VerifierTokenScopesKeepsRootScopesStrictlySeparateFromWorkspaceScopes()
    {
        _ = VerifierTokenScopes.RootScopes.Should().BeEquivalentTo([
            VerifierTokenScopes.RootWorkspacesRead,
            VerifierTokenScopes.RootBackupsRead,
            VerifierTokenScopes.RootBackupsWrite,
        ]);

        foreach (string rootScope in VerifierTokenScopes.RootScopes)
        {
            _ = VerifierTokenScopes.All.Should().NotContain(rootScope);
            _ = VerifierTokenScopes.IsValid(rootScope).Should().BeFalse();
            _ = VerifierTokenScopes.IsValidRootScope(rootScope).Should().BeTrue();
        }

        foreach (string workspaceScope in VerifierTokenScopes.All)
        {
            _ = VerifierTokenScopes.RootScopes.Should().NotContain(workspaceScope);
            _ = VerifierTokenScopes.IsValidRootScope(workspaceScope).Should().BeFalse();
        }

        _ = VerifierTokenScopes.IsValidRootScope(null).Should().BeFalse();
        _ = VerifierTokenScopes.IsValidRootScope(" ").Should().BeFalse();
    }

    /// <summary>
    /// Verifies root PAT issuance (<c>sa_rt_</c> prefix), strict domain isolation against workspace validation,
    /// rejection of cross-domain scopes, expiry policy enforcement, rotation, and revocation.
    /// </summary>
    [Fact]
    [Trait("Member", "ValidateRootTokenAsync")]
    public async Task RootTokensEnforceDomainIsolationScopesPolicyRotationAndRevocation()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        TestHarness harness = new();
        harness.InstanceSettings.RequireVerifierTokenExpiry = true;
        harness.InstanceSettings.MaxVerifierTokenLifetimeDays = 30;
        DateTimeOffset t0 = harness.TimeProvider.GetUtcNow();
        Guid creatorId = Guid.NewGuid();

        // Workspace token creation must reject root scopes.
        Func<Task> workspaceWithRootScope = async () => _ = await harness.Service.CreateTokenAsync(
            new CreateVerifierTokenRequest(
                harness.Workspace.Id,
                "BadWorkspace",
                [VerifierTokenScopes.RootBackupsRead],
                ExpiresAtUtc: t0.AddDays(10)),
            ct).ConfigureAwait(false);
        _ = await workspaceWithRootScope.Should().ThrowAsync<ArgumentException>();

        // Root token creation must reject workspace scopes.
        Func<Task> rootWithWorkspaceScope = async () => _ = await harness.Service.CreateRootTokenAsync(
            new CreateRootVerifierTokenRequest(
                "BadRoot",
                [VerifierTokenScopes.ApiCommandsRead],
                ExpiresAtUtc: t0.AddDays(10)),
            ct).ConfigureAwait(false);
        _ = await rootWithWorkspaceScope.Should().ThrowAsync<ArgumentException>();

        // Root token creation must enforce instance expiry policy.
        Func<Task> missingExpiry = async () => _ = await harness.Service.CreateRootTokenAsync(
            new CreateRootVerifierTokenRequest(
                "NoExpiry",
                [VerifierTokenScopes.RootBackupsRead]),
            ct).ConfigureAwait(false);
        _ = await missingExpiry.Should().ThrowAsync<InvalidOperationException>();

        Func<Task> exceedingLifetime = async () => _ = await harness.Service.CreateRootTokenAsync(
            new CreateRootVerifierTokenRequest(
                "TooLong",
                [VerifierTokenScopes.RootBackupsRead],
                ExpiresAtUtc: t0.AddDays(31)),
            ct).ConfigureAwait(false);
        _ = await exceedingLifetime.Should().ThrowAsync<ArgumentOutOfRangeException>();

        RootVerifierTokenCreationResult rootCreated = await harness.Service.CreateRootTokenAsync(
            new CreateRootVerifierTokenRequest(
                "Backup Runner",
                [VerifierTokenScopes.RootBackupsRead, VerifierTokenScopes.RootBackupsRead],
                CreatedByUserId: creatorId,
                ExpiresAtUtc: t0.AddDays(14)),
            ct);
        _ = rootCreated.RawToken.Should().StartWith("sa_rt_");
        _ = rootCreated.Token.Scopes.Should().Equal([VerifierTokenScopes.RootBackupsRead]);
        _ = rootCreated.Token.CreatedByUserId.Should().Be(creatorId);

        VerifierTokenCreationResult workspaceCreated = await harness.Service.CreateTokenAsync(
            new CreateVerifierTokenRequest(
                harness.Workspace.Id,
                "Overlay",
                [VerifierTokenScopes.OverlayView],
                ExpiresAtUtc: t0.AddDays(14)),
            ct);
        _ = workspaceCreated.RawToken.Should().StartWith("sa_vt_");

        // Workspace validator must reject root tokens; root validator must reject workspace tokens.
        _ = (await harness.Service.ValidateTokenAsync(
            harness.Workspace.Id,
            rootCreated.RawToken,
            VerifierTokenScopes.OverlayView,
            cancellationToken: ct)).Status.Should().Be(VerifierTokenValidationStatus.MissingOrInvalid);

        _ = (await harness.Service.ValidateRootTokenAsync(
            workspaceCreated.RawToken,
            VerifierTokenScopes.RootBackupsRead,
            ct)).Status.Should().Be(VerifierTokenValidationStatus.MissingOrInvalid);

        // Valid root token passes with matching root scope and fails with missing or non-root scope.
        RootVerifierTokenValidationResult validRoot = await harness.Service.ValidateRootTokenAsync(
            rootCreated.RawToken,
            VerifierTokenScopes.RootBackupsRead,
            ct);
        _ = validRoot.IsValid.Should().BeTrue();
        _ = validRoot.Token!.Id.Should().Be(rootCreated.Token.Id);

        _ = (await harness.Service.ValidateRootTokenAsync(
            rootCreated.RawToken,
            VerifierTokenScopes.RootBackupsWrite,
            ct)).Status.Should().Be(VerifierTokenValidationStatus.InsufficientScope);

        _ = (await harness.Service.ValidateRootTokenAsync(
            rootCreated.RawToken,
            VerifierTokenScopes.OverlayView,
            ct)).Status.Should().Be(VerifierTokenValidationStatus.InsufficientScope);

        // Listing must isolate domains.
        _ = (await harness.Service.ListTokensAsync(harness.Workspace.Id, ct))
            .Should().ContainSingle(t => t.Id == workspaceCreated.Token.Id);
        _ = (await harness.Service.ListRootTokensAsync(ct))
            .Should().ContainSingle(t => t.Id == rootCreated.Token.Id);

        // Rotate invalidates old root token and issues a new sa_rt_ token.
        RootVerifierTokenCreationResult rotated = await harness.Service.RotateRootTokenAsync(
            new RotateRootVerifierTokenRequest(rootCreated.Token.Id, ExpiresAtUtc: t0.AddDays(20)),
            ct);
        _ = rotated.RawToken.Should().StartWith("sa_rt_").And.NotBe(rootCreated.RawToken);
        _ = (await harness.Service.ValidateRootTokenAsync(
            rootCreated.RawToken,
            VerifierTokenScopes.RootBackupsRead,
            ct)).Status.Should().Be(VerifierTokenValidationStatus.MissingOrInvalid);
        _ = (await harness.Service.ValidateRootTokenAsync(
            rotated.RawToken,
            VerifierTokenScopes.RootBackupsRead,
            ct)).IsValid.Should().BeTrue();

        // Advance past expiry -> Expired.
        harness.TimeProvider.Advance(TimeSpan.FromDays(21));
        _ = (await harness.Service.ValidateRootTokenAsync(
            rotated.RawToken,
            VerifierTokenScopes.RootBackupsRead,
            ct)).Status.Should().Be(VerifierTokenValidationStatus.Expired);

        // Revoke removes root token without touching workspace token.
        _ = (await harness.Service.RevokeRootTokenAsync(rootCreated.Token.Id, ct)).Should().BeTrue();
        _ = (await harness.Service.ListRootTokensAsync(ct)).Should().BeEmpty();
        _ = (await harness.Service.ListTokensAsync(harness.Workspace.Id, ct)).Should().ContainSingle();
    }

    #endregion

    /// <summary>
    /// Self-contained test harness for <see cref="VerifierTokenService"/> unit tests.
    /// </summary>
    private sealed class TestHarness
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="TestHarness"/> class.
        /// </summary>
        public TestHarness()
        {
            this.Workspace = new Workspace
            {
                Id = Guid.NewGuid(),
                OwnerUserId = Guid.NewGuid(),
                Name = "Test Workspace",
                PrimaryPlatformId = "twitch",
            };
            this.InstanceSettings = new InstanceSettings();
            this.Store = new InMemoryVerifierTokenStore();
            this.TimeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 5, 1, 12, 0, 0, TimeSpan.Zero));
            this.Service = new VerifierTokenService(
                this.Store,
                new StubWorkspaceStore(this.Workspace),
                new StubInstanceSettingsService(this.InstanceSettings),
                this.TimeProvider);
        }

        /// <summary>
        /// Gets the stub workspace entity.
        /// </summary>
        public Workspace Workspace { get; }

        /// <summary>
        /// Gets the stub instance settings entity.
        /// </summary>
        public InstanceSettings InstanceSettings { get; }

        /// <summary>
        /// Gets the in-memory verifier token store.
        /// </summary>
        public InMemoryVerifierTokenStore Store { get; }

        /// <summary>
        /// Gets the controllable fake time provider.
        /// </summary>
        public FakeTimeProvider TimeProvider { get; }

        /// <summary>
        /// Gets the <see cref="VerifierTokenService"/> under test.
        /// </summary>
        public VerifierTokenService Service { get; }
    }

    /// <summary>
    /// In-memory <see cref="IVerifierTokenStore"/> implementation for unit tests.
    /// </summary>
    private sealed class InMemoryVerifierTokenStore : IVerifierTokenStore
    {
        /// <summary>
        /// Stored tokens keyed by identifier.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceVerifierToken> _tokens = [];

        /// <inheritdoc/>
        public ValueTask<WorkspaceVerifierToken> CreateAsync(WorkspaceVerifierToken token, CancellationToken cancellationToken = default)
        {
            WorkspaceVerifierToken copy = Clone(token);
            this._tokens[copy.Id] = copy;
            return ValueTask.FromResult(Clone(copy));
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceVerifierToken?> GetByIdAsync(Guid workspaceId, Guid tokenId, CancellationToken cancellationToken = default)
        {
            WorkspaceVerifierToken? found = this._tokens.TryGetValue(tokenId, out WorkspaceVerifierToken? t)
                && t.ScopeLevel == VerifierTokenOwnerScope.Workspace
                && t.WorkspaceId == workspaceId
                ? Clone(t)
                : null;
            return ValueTask.FromResult(found);
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceVerifierToken?> GetByHashAsync(string tokenHashSha256, CancellationToken cancellationToken = default)
        {
            WorkspaceVerifierToken? found = this._tokens.Values
                .FirstOrDefault(t => string.Equals(t.TokenHashSha256, tokenHashSha256, StringComparison.Ordinal));
            return ValueTask.FromResult(found is null ? null : Clone(found));
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceVerifierToken>> ListByWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            IReadOnlyList<WorkspaceVerifierToken> list = [.. this._tokens.Values
                .Where(t => t.ScopeLevel == VerifierTokenOwnerScope.Workspace && t.WorkspaceId == workspaceId)
                .OrderByDescending(static t => t.CreatedAtUtc)
                .Select(Clone)];
            return ValueTask.FromResult(list);
        }

        /// <inheritdoc/>
        public ValueTask TouchLastUsedAsync(Guid tokenId, DateTimeOffset lastUsedAtUtc, CancellationToken cancellationToken = default)
        {
            if (this._tokens.TryGetValue(tokenId, out WorkspaceVerifierToken? token))
            {
                token.LastUsedAtUtc = lastUsedAtUtc;
            }

            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<bool> RevokeAsync(Guid workspaceId, Guid tokenId, CancellationToken cancellationToken = default)
        {
            if (this._tokens.TryGetValue(tokenId, out WorkspaceVerifierToken? token)
                && token.ScopeLevel == VerifierTokenOwnerScope.Workspace
                && token.WorkspaceId == workspaceId)
            {
                _ = this._tokens.Remove(tokenId);
                return ValueTask.FromResult(true);
            }

            return ValueTask.FromResult(false);
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceVerifierToken?> RotateAsync(
            Guid workspaceId,
            Guid tokenId,
            string newTokenHashSha256,
            DateTimeOffset? newExpiresAtUtc,
            CancellationToken cancellationToken = default)
        {
            if (!this._tokens.TryGetValue(tokenId, out WorkspaceVerifierToken? token)
                || token.ScopeLevel != VerifierTokenOwnerScope.Workspace
                || token.WorkspaceId != workspaceId)
            {
                return ValueTask.FromResult<WorkspaceVerifierToken?>(null);
            }

            token.TokenHashSha256 = newTokenHashSha256;
            token.ExpiresAtUtc = newExpiresAtUtc;
            token.LastUsedAtUtc = null;
            return ValueTask.FromResult<WorkspaceVerifierToken?>(Clone(token));
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceVerifierToken?> GetRootByIdAsync(Guid tokenId, CancellationToken cancellationToken = default)
        {
            WorkspaceVerifierToken? found = this._tokens.TryGetValue(tokenId, out WorkspaceVerifierToken? t)
                && t.ScopeLevel == VerifierTokenOwnerScope.Root
                && t.WorkspaceId is null
                ? Clone(t)
                : null;
            return ValueTask.FromResult(found);
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceVerifierToken>> ListRootTokensAsync(CancellationToken cancellationToken = default)
        {
            IReadOnlyList<WorkspaceVerifierToken> list = [.. this._tokens.Values
                .Where(static t => t.ScopeLevel == VerifierTokenOwnerScope.Root && t.WorkspaceId is null)
                .OrderByDescending(static t => t.CreatedAtUtc)
                .Select(Clone)];
            return ValueTask.FromResult(list);
        }

        /// <inheritdoc/>
        public ValueTask<bool> RevokeRootAsync(Guid tokenId, CancellationToken cancellationToken = default)
        {
            if (this._tokens.TryGetValue(tokenId, out WorkspaceVerifierToken? token)
                && token.ScopeLevel == VerifierTokenOwnerScope.Root
                && token.WorkspaceId is null)
            {
                _ = this._tokens.Remove(tokenId);
                return ValueTask.FromResult(true);
            }

            return ValueTask.FromResult(false);
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceVerifierToken?> RotateRootAsync(
            Guid tokenId,
            string newTokenHashSha256,
            DateTimeOffset? newExpiresAtUtc,
            CancellationToken cancellationToken = default)
        {
            if (!this._tokens.TryGetValue(tokenId, out WorkspaceVerifierToken? token)
                || token.ScopeLevel != VerifierTokenOwnerScope.Root
                || token.WorkspaceId is not null)
            {
                return ValueTask.FromResult<WorkspaceVerifierToken?>(null);
            }

            token.TokenHashSha256 = newTokenHashSha256;
            token.ExpiresAtUtc = newExpiresAtUtc;
            token.LastUsedAtUtc = null;
            return ValueTask.FromResult<WorkspaceVerifierToken?>(Clone(token));
        }

        /// <summary>
        /// Clones a <see cref="WorkspaceVerifierToken"/> to prevent accidental shared-reference mutation.
        /// </summary>
        /// <param name="source">The source token entity.</param>
        /// <returns>A detached clone.</returns>
        private static WorkspaceVerifierToken Clone(WorkspaceVerifierToken source) => new()
        {
            Id = source.Id,
            ScopeLevel = source.ScopeLevel,
            WorkspaceId = source.WorkspaceId,
            CreatedByUserId = source.CreatedByUserId,
            Name = source.Name,
            TokenHashSha256 = source.TokenHashSha256,
            ScopesJson = source.ScopesJson,
            OverlayId = source.OverlayId,
            ExpiresAtUtc = source.ExpiresAtUtc,
            CreatedAtUtc = source.CreatedAtUtc,
            LastUsedAtUtc = source.LastUsedAtUtc,
        };
    }

    /// <summary>
    /// Stub store always returning a fixed token entity to test fixed-time hash verification.
    /// </summary>
    /// <param name="fixedToken">The token entity returned for every hash lookup.</param>
    private sealed class FixedReturnVerifierTokenStore(WorkspaceVerifierToken fixedToken) : IVerifierTokenStore
    {
        /// <inheritdoc/>
        public ValueTask<WorkspaceVerifierToken> CreateAsync(WorkspaceVerifierToken token, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspaceVerifierToken?> GetByIdAsync(Guid workspaceId, Guid tokenId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceVerifierToken?>(null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceVerifierToken?> GetByHashAsync(string tokenHashSha256, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceVerifierToken?>(fixedToken);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceVerifierToken>> ListByWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceVerifierToken>>([]);

        /// <inheritdoc/>
        public ValueTask TouchLastUsedAsync(Guid tokenId, DateTimeOffset lastUsedAtUtc, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<bool> RevokeAsync(Guid workspaceId, Guid tokenId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<WorkspaceVerifierToken?> RotateAsync(Guid workspaceId, Guid tokenId, string newTokenHashSha256, DateTimeOffset? newExpiresAtUtc, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceVerifierToken?>(null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceVerifierToken?> GetRootByIdAsync(Guid tokenId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceVerifierToken?>(null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceVerifierToken>> ListRootTokensAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceVerifierToken>>([]);

        /// <inheritdoc/>
        public ValueTask<bool> RevokeRootAsync(Guid tokenId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<WorkspaceVerifierToken?> RotateRootAsync(Guid tokenId, string newTokenHashSha256, DateTimeOffset? newExpiresAtUtc, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceVerifierToken?>(null);
    }

    /// <summary>
    /// Stub <see cref="IWorkspaceStore"/> returning a single workspace instance.
    /// </summary>
    /// <param name="workspace">The workspace to return.</param>
    private sealed class StubWorkspaceStore(Workspace workspace) : IWorkspaceStore
    {
        /// <inheritdoc/>
        public ValueTask<Workspace?> GetByIdAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(workspaceId == workspace.Id ? workspace : null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Workspace>> GetByOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Workspace>> GetAllAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<Workspace>>([workspace]);

        /// <inheritdoc/>
        public ValueTask<Workspace> CreateWorkspaceAsync(Workspace workspaceToCreate, WorkspacePlatform? primaryPlatform = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<Workspace> UpdateWorkspaceAsync(Workspace workspaceToUpdate, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<bool> DeleteWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspacePlatform>> GetPlatformsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform?> GetPlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform> UpsertPlatformAsync(WorkspacePlatform platform, string? plaintextCustomClientSecret = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform> SetCustomOAuthAppAsync(Guid workspaceId, string platformId, string? clientId, string? clientSecret, Uri? redirectUri = null, bool clearClientSecret = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PlatformOAuthAppCredentials?> GetCustomOAuthAppAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<bool> RemovePlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    /// <summary>
    /// Stub <see cref="IInstanceSettingsService"/> returning a single mutable settings object.
    /// </summary>
    /// <param name="settings">The instance settings object.</param>
    private sealed class StubInstanceSettingsService(InstanceSettings settings) : IInstanceSettingsService
    {
        /// <inheritdoc/>
        public event EventHandler<InstanceSettingsChangedEventArgs>? SettingsChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc/>
        public ValueTask<InstanceSettings> GetAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(settings);

        /// <inheritdoc/>
        public ValueTask UpdateAsync(InstanceSettings updated, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }
}
