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

using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Security;
using StreamActions.Core.Workspaces;
using StreamActions.Web.Components.Layout;
using StreamActions.Web.Security;
using System.Security.Claims;
using Xunit;

namespace StreamActions.Web.Tests;

/// <summary>
/// bUnit and store tests verifying the Root-only Windows DPAPI root key backup warning banner
/// dismissal rules (per session or 24 hours whichever comes first, automatic reset on backup or root key change).
/// </summary>
public sealed class DpapiBackupBannerTests
{
    #region DpapiRootKeyBackupBanner

    /// <summary>
    /// Verifies that the DPAPI root key backup warning banner renders only for Root in DPAPI mode,
    /// hides on dismissal for the current session, reappears immediately on a new login (<c>sid</c>),
    /// reappears after 24 hours in the same session, clears permanently when backed up,
    /// and reappears immediately when the root key fingerprint changes.
    /// </summary>
    [Fact]
    [Trait("Member", "MainLayout")]
    public async Task DpapiRootKeyBackupBanner_EnforcesRootOnlyDpapiDismissal24HourExpiryBackupAndRotationReset()
    {
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 14, 8, 0, 0, TimeSpan.Zero));
        InMemoryDpapiBackupBannerDismissalStore dismissalStore = new(fakeTime);
        StubInstanceSettingsService settingsService = new();

        string activeFingerprint = new('a', 64);
        CryptoPostureOptions postureOptions = new()
        {
            KeyRingProtectionMode = DataProtectionKeyProtectionMode.Aes256GcmRootKey,
            RootKeyFingerprintProvider = () => activeFingerprint,
        };
        CryptoPostureService postureService = new(new StubPqcCapabilities(), postureOptions);

        PanelUser rootUser = new()
        {
            Id = Guid.NewGuid(),
            DisplayName = "RootOperator",
            IsRoot = true,
            IsGlobalAdmin = true,
        };
        PanelUser globalAdmin = new()
        {
            Id = Guid.NewGuid(),
            DisplayName = "GlobalAdminOperator",
            IsRoot = false,
            IsGlobalAdmin = true,
        };

        Guid session1 = Guid.NewGuid();
        Guid session2 = Guid.NewGuid();

        // 1. Portable mode (Aes256GcmRootKey): banner stays hidden even for Root.
        using (BunitContext portableCtx = CreateLayoutContext(
            AuthClaims.BuildClaimsPrincipal(rootUser, sessionId: session1),
            settingsService,
            postureService,
            dismissalStore))
        {
            IRenderedComponent<MainLayout> layout = portableCtx.Render<MainLayout>();
            layout.WaitForAssertion(() =>
                _ = layout.FindAll("[data-dpapi-rootkey-backup-banner='true']").Should().BeEmpty());
        }

        // Switch to Windows DPAPI mode.
        postureOptions.KeyRingProtectionMode = DataProtectionKeyProtectionMode.WindowsDpapi;

        // 2. Non-Root GlobalAdmin: banner stays hidden even in DPAPI mode.
        using (BunitContext adminCtx = CreateLayoutContext(
            AuthClaims.BuildClaimsPrincipal(globalAdmin, sessionId: session1),
            settingsService,
            postureService,
            dismissalStore))
        {
            IRenderedComponent<MainLayout> layout = adminCtx.Render<MainLayout>();
            layout.WaitForAssertion(() =>
                _ = layout.FindAll("[data-dpapi-rootkey-backup-banner='true']").Should().BeEmpty());
        }

        // 3. Root in DPAPI mode with no backup: banner renders, links to /admin/settings#crypto-posture, and dismisses for session1.
        using (BunitContext rootCtx1 = CreateLayoutContext(
            AuthClaims.BuildClaimsPrincipal(rootUser, sessionId: session1),
            settingsService,
            postureService,
            dismissalStore))
        {
            IRenderedComponent<MainLayout> layout = rootCtx1.Render<MainLayout>();
            layout.WaitForAssertion(() =>
            {
                _ = layout.Find("[data-dpapi-rootkey-backup-banner='true']").GetAttribute("role").Should().Be("alert");
                _ = layout.Find("[data-dpapi-rootkey-backup-action='true']").GetAttribute("href").Should().Be("/admin/settings#crypto-posture");
            });

            await layout.ClickElementAsync("[data-dpapi-rootkey-backup-dismiss='true']");
            layout.WaitForAssertion(() =>
                _ = layout.FindAll("[data-dpapi-rootkey-backup-banner='true']").Should().BeEmpty());

            // 4. Advancing 23h59m keeps dismissal active in session1; advancing past 24h makes banner reappear!
            fakeTime.Advance(TimeSpan.FromHours(23) + TimeSpan.FromMinutes(59));
            layout.Render();
            _ = layout.FindAll("[data-dpapi-rootkey-backup-banner='true']").Should().BeEmpty();

            fakeTime.Advance(TimeSpan.FromMinutes(1));
            layout.Render();
            _ = layout.Find("[data-dpapi-rootkey-backup-banner='true']").Should().NotBeNull();

            // Dismiss again in session1.
            await layout.ClickElementAsync("[data-dpapi-rootkey-backup-dismiss='true']");
            _ = layout.FindAll("[data-dpapi-rootkey-backup-banner='true']").Should().BeEmpty();
        }

        // 5. Next login (new sid = session2): banner reappears immediately without waiting 24h!
        using BunitContext rootCtx2 = CreateLayoutContext(
            AuthClaims.BuildClaimsPrincipal(rootUser, sessionId: session2),
            settingsService,
            postureService,
            dismissalStore);
        IRenderedComponent<MainLayout> layout2 = rootCtx2.Render<MainLayout>();
        layout2.WaitForAssertion(() =>
            _ = layout2.Find("[data-dpapi-rootkey-backup-banner='true']").Should().NotBeNull());

        // Dismiss in session2, then rotate root key fingerprint while still in session2 -> banner reappears immediately!
        await layout2.ClickElementAsync("[data-dpapi-rootkey-backup-dismiss='true']");
        _ = layout2.FindAll("[data-dpapi-rootkey-backup-banner='true']").Should().BeEmpty();

        activeFingerprint = new string('b', 64);
        layout2.Render();
        _ = layout2.Find("[data-dpapi-rootkey-backup-banner='true']").Should().NotBeNull();

        // 6. Completing backup updates InstanceSettings.DpapiRootKeyBackupFingerprint and fires SettingsChanged -> clears banner across logins & 24h.
        InstanceSettings backedUpSettings = await settingsService.GetAsync(Xunit.TestContext.Current.CancellationToken);
        backedUpSettings.DpapiRootKeyBackupFingerprint = activeFingerprint;
        await settingsService.UpdateAsync(backedUpSettings, Xunit.TestContext.Current.CancellationToken);

        layout2.WaitForAssertion(() =>
            _ = layout2.FindAll("[data-dpapi-rootkey-backup-banner='true']").Should().BeEmpty());

        fakeTime.Advance(TimeSpan.FromHours(48));
        layout2.Render();
        _ = layout2.FindAll("[data-dpapi-rootkey-backup-banner='true']").Should().BeEmpty();

        // 7. Subsequent root key rotation clears DpapiRootKeyBackupFingerprint (and changes fingerprint) -> banner immediately returns!
        activeFingerprint = new string('c', 64);
        InstanceSettings rotatedSettings = await settingsService.GetAsync(Xunit.TestContext.Current.CancellationToken);
        rotatedSettings.DpapiRootKeyBackupFingerprint = null;
        await settingsService.UpdateAsync(rotatedSettings, Xunit.TestContext.Current.CancellationToken);

        layout2.WaitForAssertion(() =>
            _ = layout2.Find("[data-dpapi-rootkey-backup-banner='true']").Should().NotBeNull());
    }

    #endregion

    private static BunitContext CreateLayoutContext(
        ClaimsPrincipal principal,
        IInstanceSettingsService settingsService,
        ICryptoPostureService cryptoPostureService,
        IDpapiBackupBannerDismissalStore dismissalStore)
    {
        BunitContext context = new();
        _ = context.AddAuthorization().SetAuthorized(principal.Identity?.Name ?? "RootOperator")
            .SetPolicies(AuthClaims.RootOrGlobalAdminPolicy, AuthClaims.PanelAuthenticatedPolicy);
        _ = context.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(principal));
        _ = context.Services.AddSingleton(settingsService);
        _ = context.Services.AddSingleton<IWorkspaceSessionContext>(new StubWorkspaceSessionContext());
        _ = context.Services.AddSingleton(cryptoPostureService);
        _ = context.Services.AddSingleton(dismissalStore);
        return context;
    }

    private sealed class StubPqcCapabilities : IPqcRuntimeCapabilities
    {
        public bool MlKemSupported => true;

        public bool MlDsaSupported => true;

        public bool CompositeMlDsaSupported => false;

        public bool SlhDsaSupported => false;
    }

    private sealed class StubAuthStateProvider(ClaimsPrincipal principal) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(principal));
    }

    private sealed class StubInstanceSettingsService : IInstanceSettingsService
    {
        public InstanceSettings Current { get; } = new();

        public event EventHandler<InstanceSettingsChangedEventArgs>? SettingsChanged;

        public ValueTask<InstanceSettings> GetAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Current);

        public ValueTask UpdateAsync(InstanceSettings settings, CancellationToken cancellationToken = default)
        {
            this.Current.DpapiRootKeyBackupFingerprint = settings.DpapiRootKeyBackupFingerprint;
            this.SettingsChanged?.Invoke(this, new InstanceSettingsChangedEventArgs(this.Current));
            return ValueTask.CompletedTask;
        }
    }

    private sealed class StubWorkspaceSessionContext : IWorkspaceSessionContext
    {
        public event EventHandler? WorkspaceChanged
        {
            add { }
            remove { }
        }

        public Guid? ActiveWorkspaceId => null;

        public AccessibleWorkspace? ActiveWorkspace => null;

        public IReadOnlyList<AccessibleWorkspace> AccessibleWorkspaces => [];

        public ValueTask InitializeAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask RefreshAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask<bool> SelectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }
}
