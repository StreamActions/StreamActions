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
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Auth;
using StreamActions.Core.Caching;
using StreamActions.Core.Configuration;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Events;
using StreamActions.Core.Plugins;
using StreamActions.Core.Workspaces;
using StreamActions.Database.Services;
using Xunit;

namespace StreamActions.Database.Tests;

public sealed class InstanceSettingsServiceTests
{
    #region UpdateAsync
    [Fact]
    [Trait("Member", "UpdateAsync")]
    public async Task GetAsync_And_UpdateAsync_CachesAndRaisesSettingsChanged()
    {
        using TestSqliteContextFactory factory = new();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero));
        using InstanceSettingsService service = new(factory, timeProvider);
        CancellationToken ct = TestContext.Current.CancellationToken;

        InstanceSettings? eventSettings = null;
        service.SettingsChanged += (_, args) => eventSettings = args.Settings;

        InstanceSettings initial = await service.GetAsync(ct);
        _ = initial.BackupIntervalHours.Should().Be(24);
        _ = initial.MaxBackupFiles.Should().Be(7);
        _ = initial.InstanceName.Should().Be("StreamActions");
        _ = initial.TotpIssuerName.Should().Be("StreamActions");
        _ = initial.StepUpSudoPolicy.Should().Be(StepUpSudoPolicy.Required);
        _ = initial.MaxGlobalClearScriptRamBytes.Should().BeNull();
        _ = initial.MaxGlobalClearScriptRamPercent.Should().Be(25);
        _ = initial.ClearScriptMemoryPressureHighWatermarkPercent.Should().Be(85);

        initial.MaxBackupFiles = 14;
        initial.SentryEnabled = true;
        initial.InstanceName = "  Custom Bot Panel  ";
        initial.TotpIssuerName = "  Custom TOTP  ";
        initial.MaxGlobalClearScriptRamBytes = 256L * 1024L * 1024L;
        initial.MaxGlobalClearScriptRamPercent = 40;
        initial.ClearScriptMemoryPressureHighWatermarkPercent = 80;
        initial.DpapiRootKeyBackupFingerprint = "  abcdef0123456789  ";
        AuthPolicyParser.SetPlatformOAuthAppPolicy(initial, "twitch", InstanceOAuthAppPolicy.InstanceLoginWithStreamerApiOAuth);
        await service.UpdateAsync(initial, ct);

        _ = eventSettings.Should().NotBeNull();
        _ = eventSettings!.MaxBackupFiles.Should().Be(14);
        _ = eventSettings.SentryEnabled.Should().BeTrue();
        _ = eventSettings.InstanceName.Should().Be("Custom Bot Panel");
        _ = eventSettings.TotpIssuerName.Should().Be("Custom TOTP");
        _ = eventSettings.MaxGlobalClearScriptRamBytes.Should().Be(256L * 1024L * 1024L);
        _ = eventSettings.MaxGlobalClearScriptRamPercent.Should().Be(40);
        _ = eventSettings.ClearScriptMemoryPressureHighWatermarkPercent.Should().Be(80);
        _ = eventSettings.DpapiRootKeyBackupFingerprint.Should().Be("abcdef0123456789");
        _ = AuthPolicyParser.ResolveOAuthAppPolicy(eventSettings, "twitch").Should().Be(InstanceOAuthAppPolicy.InstanceLoginWithStreamerApiOAuth);

        InstanceSettings cached = await service.GetAsync(ct);
        _ = cached.MaxBackupFiles.Should().Be(14);
        _ = cached.InstanceName.Should().Be("Custom Bot Panel");
        _ = cached.MaxGlobalClearScriptRamBytes.Should().Be(256L * 1024L * 1024L);
        _ = cached.DpapiRootKeyBackupFingerprint.Should().Be("abcdef0123456789");

        cached.InstanceName = "   ";
        cached.TotpIssuerName = string.Empty;
        cached.MaxGlobalClearScriptRamBytes = -10;
        cached.MaxGlobalClearScriptRamPercent = 99;
        cached.ClearScriptMemoryPressureHighWatermarkPercent = 10;
        cached.DpapiRootKeyBackupFingerprint = "   ";
        await service.UpdateAsync(cached, ct);

        InstanceSettings afterBlank = await service.GetAsync(ct);
        _ = afterBlank.InstanceName.Should().Be("StreamActions");
        _ = afterBlank.TotpIssuerName.Should().Be("StreamActions");
        _ = afterBlank.MaxGlobalClearScriptRamBytes.Should().BeNull();
        _ = afterBlank.MaxGlobalClearScriptRamPercent.Should().Be(90);
        _ = afterBlank.ClearScriptMemoryPressureHighWatermarkPercent.Should().Be(50);
        _ = afterBlank.DpapiRootKeyBackupFingerprint.Should().BeNull();
    }

    [Fact]
    [Trait("Member", "UpdateAsync")]
    public async Task UpdateAsync_WhenBroadcastPropertiesChange_PublishesInstanceBroadcastUpdatedEventAndPersistsUiFields()
    {
        using TestSqliteContextFactory factory = new();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero));
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        using InstanceSettingsService service = new(factory, timeProvider, eventBus);
        CancellationToken ct = TestContext.Current.CancellationToken;

        List<InstanceBroadcastUpdatedEvent> broadcastEvents = [];
        TaskCompletionSource firstBroadcastReceived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource secondBroadcastReceived = new(TaskCreationOptions.RunContinuationsAsynchronously);

        using IDisposable sub = eventBus.Subscribe<InstanceBroadcastUpdatedEvent>((evt, cancellationToken) =>
        {
            broadcastEvents.Add(evt);
            if (broadcastEvents.Count == 1)
            {
                _ = firstBroadcastReceived.TrySetResult();
            }
            else if (broadcastEvents.Count == 2)
            {
                _ = secondBroadcastReceived.TrySetResult();
            }

            return ValueTask.CompletedTask;
        });

        InstanceSettings settings = await service.GetAsync(ct);
        _ = settings.DefaultTheme.Should().Be(UiThemeMode.SystemDefault);
        _ = settings.DefaultUiCulture.Should().Be("en-US");
        _ = settings.BroadcastMessage.Should().BeNull();
        _ = settings.BroadcastSeverity.Should().Be(InstanceBroadcastSeverity.Info);
        _ = settings.BroadcastExpiresAtUtc.Should().BeNull();
        _ = settings.DismissedUnsignedPluginFingerprint.Should().BeNull();

        DateTimeOffset expiresAt = timeProvider.GetUtcNow().AddHours(2);
        settings.DefaultTheme = UiThemeMode.Dark;
        settings.DefaultUiCulture = "fr-CA";
        settings.DismissedUnsignedPluginFingerprint = "abc123fingerprint";
        settings.BroadcastMessage = "Planned maintenance at 02:00 UTC";
        settings.BroadcastSeverity = InstanceBroadcastSeverity.Warning;
        settings.BroadcastExpiresAtUtc = expiresAt;

        await service.UpdateAsync(settings, ct);
        await firstBroadcastReceived.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

        _ = broadcastEvents.Should().ContainSingle();
        _ = broadcastEvents[0].Message.Should().Be("Planned maintenance at 02:00 UTC");
        _ = broadcastEvents[0].Severity.Should().Be(InstanceBroadcastSeverity.Warning);
        _ = broadcastEvents[0].ExpiresAtUtc.Should().Be(expiresAt);

        // Updating non-broadcast settings must not publish a duplicate broadcast event.
        settings.DefaultTheme = UiThemeMode.Light;
        await service.UpdateAsync(settings, ct);

        // Clearing the broadcast must publish a second update event.
        settings.BroadcastMessage = null;
        settings.BroadcastSeverity = InstanceBroadcastSeverity.Critical;
        await service.UpdateAsync(settings, ct);
        await secondBroadcastReceived.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

        _ = broadcastEvents.Should().HaveCount(2);
        _ = broadcastEvents[1].Message.Should().BeNull();
        _ = broadcastEvents[1].Severity.Should().Be(InstanceBroadcastSeverity.Critical);

        using InstanceSettingsService reloaded = new(factory, timeProvider);
        InstanceSettings persisted = await reloaded.GetAsync(ct);
        _ = persisted.DefaultTheme.Should().Be(UiThemeMode.Light);
        _ = persisted.DefaultUiCulture.Should().Be("fr-CA");
        _ = persisted.DismissedUnsignedPluginFingerprint.Should().Be("abc123fingerprint");
        _ = persisted.BroadcastMessage.Should().BeNull();
    }

    [Fact]
    [Trait("Member", "UpdateAsync")]
    public async Task UpdateAsync_And_RemoteCacheTagInvalidatedEvent_CoordinatesInstanceSettingsAcrossNodes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 25, 4, 55, 0, TimeSpan.Zero));
        ServiceCollection sc = new();
        _ = sc.AddHybridCache();
        await using ServiceProvider sp = sc.BuildServiceProvider();
        HybridCache cache = sp.GetRequiredService<HybridCache>();

        using InMemoryEventBus bus = new(NullLogger<InMemoryEventBus>.Instance);
        DefaultNodeTopology nodeA = new(new NodeBootstrapOptions { InstanceId = "node-a", Mode = NodeMode.Web });
        DefaultNodeTopology nodeB = new(new NodeBootstrapOptions { InstanceId = "node-b", Mode = NodeMode.Sink });
        ClusterCacheInvalidator invalidatorA = new(cache, bus, nodeA, timeProvider);

        using InstanceSettingsService serviceA = new(factory, timeProvider, bus, invalidatorA, nodeA);
        using InstanceSettingsService serviceB = new(factory, timeProvider, bus, nodeTopology: nodeB);

        // Warm cache on node B.
        InstanceSettings initialB = await serviceB.GetAsync(ct);
        _ = initialB.InstanceName.Should().Be("StreamActions");

        TaskCompletionSource remoteInvalidationObserved = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable sub = bus.Subscribe<CacheTagInvalidatedEvent>((evt, cancellationToken) =>
        {
            if (evt.Tag == InstanceSettingsService.CacheTag && evt.OriginInstanceId == "node-a")
            {
                _ = remoteInvalidationObserved.TrySetResult();
            }

            return ValueTask.CompletedTask;
        });

        // Update via node A.
        InstanceSettings updatedA = await serviceA.GetAsync(ct);
        updatedA.InstanceName = "ClusterPanel";
        await serviceA.UpdateAsync(updatedA, ct);
        await remoteInvalidationObserved.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

        // Node B must reload the updated settings from DB after its cached snapshot was cleared.
        InstanceSettings reloadedB = await serviceB.GetAsync(ct);
        DateTime deadline = DateTime.UtcNow.AddSeconds(5);
        while (reloadedB.InstanceName != "ClusterPanel" && DateTime.UtcNow < deadline)
        {
            await Task.Delay(25, ct);
            reloadedB = await serviceB.GetAsync(ct);
        }

        _ = reloadedB.InstanceName.Should().Be("ClusterPanel");
    }

    [Fact]
    [Trait("Member", "UpdateAsync")]
    public async Task UpdateAsync_NormalizesWebhookAndShardingSettingsAndRaisesSettingsChangedOnRemoteInvalidation()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        ServiceCollection sc = new();
        _ = sc.AddHybridCache();
        await using ServiceProvider sp = sc.BuildServiceProvider();
        HybridCache cache = sp.GetRequiredService<HybridCache>();

        using InMemoryEventBus bus = new(NullLogger<InMemoryEventBus>.Instance);
        DefaultNodeTopology nodeA = new(new NodeBootstrapOptions { InstanceId = "node-a", Mode = NodeMode.Web });
        DefaultNodeTopology nodeB = new(new NodeBootstrapOptions { InstanceId = "node-b", Mode = NodeMode.Source });
        ClusterCacheInvalidator invalidatorA = new(cache, bus, nodeA, timeProvider);

        using InstanceSettingsService serviceA = new(factory, timeProvider, bus, invalidatorA, nodeA);
        using InstanceSettingsService serviceB = new(factory, timeProvider, bus, nodeTopology: nodeB);

        InstanceSettings defaults = await serviceB.GetAsync(ct);
        _ = defaults.PublicWebhookBaseUrl.Should().BeNull();
        _ = defaults.PlatformShardingWorkspaceThreshold.Should().Be(2);
        _ = defaults.TwitchEventSubTransportMode.Should().Be("Auto");

        TaskCompletionSource<InstanceSettings> firstRemoteChanged = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<InstanceSettings> secondRemoteChanged = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int remoteChangedCount = 0;
        EventHandler<InstanceSettingsChangedEventArgs> onRemoteSettingsChanged = (_, args) => _ = Interlocked.Increment(ref remoteChangedCount) == 1
                ? firstRemoteChanged.TrySetResult(args.Settings)
                : secondRemoteChanged.TrySetResult(args.Settings);
        serviceB.SettingsChanged += onRemoteSettingsChanged;
        try
        {
            InstanceSettings updated = await serviceA.GetAsync(ct);
            updated.PublicWebhookBaseUrl = "  https://hooks.example.com///  ";
            updated.PlatformShardingWorkspaceThreshold = 2500;
            updated.TwitchEventSubTransportMode = "conduitwebhook";
            await serviceA.UpdateAsync(updated, ct);

            InstanceSettings remoteReloaded = await firstRemoteChanged.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            _ = remoteReloaded.PublicWebhookBaseUrl.Should().Be("https://hooks.example.com");
            _ = remoteReloaded.PlatformShardingWorkspaceThreshold.Should().Be(1000);
            _ = remoteReloaded.TwitchEventSubTransportMode.Should().Be("ConduitWebhook");

            updated.PublicWebhookBaseUrl = "  ///  ";
            updated.PlatformShardingWorkspaceThreshold = 0;
            updated.TwitchEventSubTransportMode = "InvalidMode";
            await serviceA.UpdateAsync(updated, ct);

            InstanceSettings remoteFallback = await secondRemoteChanged.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            _ = remoteFallback.PublicWebhookBaseUrl.Should().BeNull();
            _ = remoteFallback.PlatformShardingWorkspaceThreshold.Should().Be(2);
            _ = remoteFallback.TwitchEventSubTransportMode.Should().Be("Auto");

            using InstanceSettingsService fresh = new(factory, timeProvider);
            InstanceSettings persisted = await fresh.GetAsync(ct);
            _ = persisted.PublicWebhookBaseUrl.Should().BeNull();
            _ = persisted.PlatformShardingWorkspaceThreshold.Should().Be(2);
            _ = persisted.TwitchEventSubTransportMode.Should().Be("Auto");
        }
        finally
        {
            serviceB.SettingsChanged -= onRemoteSettingsChanged;
        }
    }

    [Fact]
    [Trait("Member", "UpdateAsync")]
    public async Task UpdateAsync_ClampsBackupRetentionAndAccountLockoutSettings()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        using InstanceSettingsService service = new(factory, timeProvider);

        InstanceSettings defaults = await service.GetAsync(ct);
        _ = defaults.MaxConcurrentGlobalBackups.Should().Be(2);
        _ = defaults.MaxQueuedGlobalBackups.Should().Be(16);
        _ = defaults.MaxGlobalBackupStorageBytes.Should().Be(InstanceSettings.DefaultMaxGlobalBackupStorageBytes);
        _ = defaults.WorkspaceBackupJobTimeoutMinutes.Should().Be(15);
        _ = defaults.MaxDatabaseBackupStorageBytes.Should().Be(InstanceSettings.DefaultMaxDatabaseBackupStorageBytes);
        _ = defaults.AuditLogRetentionDays.Should().Be(90);
        _ = defaults.AccountLockoutThreshold.Should().Be(5);
        _ = defaults.AccountLockoutBaseSeconds.Should().Be(60);
        _ = defaults.AccountLockoutMaxSeconds.Should().Be(3600);
        _ = defaults.AccountLockoutFailureWindowMinutes.Should().Be(1440);

        defaults.MaxBackupFiles = 0;
        defaults.MaxConcurrentGlobalBackups = 99;
        defaults.MaxQueuedGlobalBackups = 500;
        defaults.MaxGlobalBackupStorageBytes = 1024;
        defaults.WorkspaceBackupJobTimeoutMinutes = 0;
        defaults.MaxDatabaseBackupStorageBytes = 512;
        defaults.AuditLogRetentionDays = 2;
        defaults.AccountLockoutThreshold = 1;
        defaults.AccountLockoutBaseSeconds = 1800;
        defaults.AccountLockoutMaxSeconds = 120;
        defaults.AccountLockoutFailureWindowMinutes = 5;
        await service.UpdateAsync(defaults, ct);

        using InstanceSettingsService reloadedService = new(factory, timeProvider);
        InstanceSettings clamped = await reloadedService.GetAsync(ct);
        _ = clamped.MaxBackupFiles.Should().Be(1);
        _ = clamped.MaxConcurrentGlobalBackups.Should().Be(16);
        _ = clamped.MaxQueuedGlobalBackups.Should().Be(128);
        _ = clamped.MaxGlobalBackupStorageBytes.Should().Be(InstanceSettings.MinMaxGlobalBackupStorageBytes);
        _ = clamped.WorkspaceBackupJobTimeoutMinutes.Should().Be(1);
        _ = clamped.MaxDatabaseBackupStorageBytes.Should().Be(InstanceSettings.MinMaxDatabaseBackupStorageBytes);
        _ = clamped.AuditLogRetentionDays.Should().Be(7);
        _ = clamped.AccountLockoutThreshold.Should().Be(3);
        _ = clamped.AccountLockoutBaseSeconds.Should().Be(1800);
        _ = clamped.AccountLockoutMaxSeconds.Should().Be(1800);
        _ = clamped.AccountLockoutFailureWindowMinutes.Should().Be(15);
    }

    /// <summary>
    /// Verifies default values, persistence round-trip, and interval clamping for application update check settings.
    /// </summary>
    [Fact]
    [Trait("Member", "UpdateAsync")]
    public async Task UpdateAsync_PersistsAndClampsAppUpdateScanSettings()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        using InstanceSettingsService service = new(factory, timeProvider);

        InstanceSettings defaults = await service.GetAsync(ct);
        _ = defaults.AppUpdateAutoScanEnabled.Should().BeTrue();
        _ = defaults.AppUpdateScanIntervalMinutes.Should().Be(InstanceSettings.DefaultAppUpdateScanIntervalMinutes);

        defaults.AppUpdateAutoScanEnabled = false;
        defaults.AppUpdateScanIntervalMinutes = 5;
        await service.UpdateAsync(defaults, ct);

        using InstanceSettingsService reloadedLow = new(factory, timeProvider);
        InstanceSettings clampedLow = await reloadedLow.GetAsync(ct);
        _ = clampedLow.AppUpdateAutoScanEnabled.Should().BeFalse();
        _ = clampedLow.AppUpdateScanIntervalMinutes.Should().Be(InstanceSettings.MinAppUpdateScanIntervalMinutes);

        clampedLow.AppUpdateScanIntervalMinutes = 50_000;
        await reloadedLow.UpdateAsync(clampedLow, ct);

        using InstanceSettingsService reloadedHigh = new(factory, timeProvider);
        InstanceSettings clampedHigh = await reloadedHigh.GetAsync(ct);
        _ = clampedHigh.AppUpdateScanIntervalMinutes.Should().Be(InstanceSettings.MaxAppUpdateScanIntervalMinutes);

        clampedHigh.AppUpdateScanIntervalMinutes = 0;
        await reloadedHigh.UpdateAsync(clampedHigh, ct);

        using InstanceSettingsService reloadedReset = new(factory, timeProvider);
        InstanceSettings resetDefault = await reloadedReset.GetAsync(ct);
        _ = resetDefault.AppUpdateScanIntervalMinutes.Should().Be(InstanceSettings.DefaultAppUpdateScanIntervalMinutes);
    }
    #endregion
}
