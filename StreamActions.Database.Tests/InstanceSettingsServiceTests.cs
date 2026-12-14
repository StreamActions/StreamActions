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

using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Auth;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Events;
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
    #endregion
}
