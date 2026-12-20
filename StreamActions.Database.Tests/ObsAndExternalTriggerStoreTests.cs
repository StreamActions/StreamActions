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
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Security;
using StreamActions.Core.Triggers;
using StreamActions.Database.Security;
using StreamActions.Database.Services;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Database.Tests;

/// <summary>
/// SQLite persistence and Data Protection encryption tests for <see cref="ObsConnectionStore"/> and <see cref="ExternalTriggerStore"/>.
/// </summary>
public sealed class ObsAndExternalTriggerStoreTests
{
    #region ObsConnectionStore

    [Fact]
    [Trait("Member", "ObsConnectionStore")]
    public async Task ObsConnectionStore_EncryptsPasswordInSqliteTableAndRoundTripsCleanly()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);

        IDataProtectionProvider dpProvider = new EphemeralDataProtectionProvider(NullLoggerFactory.Instance);
        SecretProtectionService secretProtection = new(dpProvider, NullLogger<SecretProtectionService>.Instance);
        SecretRedactor redactor = new();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 20, 14, 0, 0, TimeSpan.Zero));
        ObsConnectionStore store = new(factory, secretProtection, redactor, fakeTime);

        const string plaintextPassword = "obs-ws-top-secret-password-9988";
        WorkspaceObsConnection saved = await store.UpsertAsync(
            new WorkspaceObsConnection
            {
                WorkspaceId = workspaceId,
                Host = "127.0.0.1",
                Port = 4455,
                UseTls = false,
                IsEnabled = true,
                AutoReconnect = true,
            },
            plaintextPassword,
            cancellationToken: ct);

        _ = saved.EncryptedPassword.Should().NotBeNullOrWhiteSpace();
        _ = saved.EncryptedPassword.Should().NotContain(plaintextPassword);

        // Inspect raw SQLite column directly to verify plaintext password is never stored on disk/table.
        StreamActionsDbContext db = factory.CreateDbContext();
        await using (db.ConfigureAwait(false))
        {
            await db.Database.OpenConnectionAsync(ct);
            System.Data.Common.DbCommand cmd = db.Database.GetDbConnection().CreateCommand();
            await using (cmd.ConfigureAwait(false))
            {
                cmd.CommandText = "SELECT encrypted_password FROM workspace_obs_connections LIMIT 1";
                object? rawValue = await cmd.ExecuteScalarAsync(ct);
                string? rawEncrypted = rawValue?.ToString();
                _ = rawEncrypted.Should().NotBeNullOrWhiteSpace();
                _ = rawEncrypted.Should().NotContain(plaintextPassword);
            }
        }

        // Round-trip decryption and secret redactor registration.
        string? decrypted = await store.GetDecryptedPasswordAsync(workspaceId, ct);
        _ = decrypted.Should().Be(plaintextPassword);
        _ = redactor.Redact($"Password is {plaintextPassword}").Should().NotContain(plaintextPassword);

        // Updating host/port without supplying a new password preserves the existing encrypted password.
        WorkspaceObsConnection updated = await store.UpsertAsync(
            new WorkspaceObsConnection
            {
                WorkspaceId = workspaceId,
                Host = "obs.local",
                Port = 4456,
                UseTls = true,
                IsEnabled = true,
                AutoReconnect = false,
            },
            plaintextPassword: null,
            clearPassword: false,
            cancellationToken: ct);

        _ = updated.Host.Should().Be("obs.local");
        _ = updated.Port.Should().Be(4456);
        _ = updated.UseTls.Should().BeTrue();
        _ = updated.AutoReconnect.Should().BeFalse();
        _ = (await store.GetDecryptedPasswordAsync(workspaceId, ct)).Should().Be(plaintextPassword);
        _ = (await store.GetAllEnabledAsync(ct)).Should().ContainSingle(c => c.WorkspaceId == workspaceId);

        // Clearing password removes ciphertext.
        _ = await store.UpsertAsync(updated, clearPassword: true, cancellationToken: ct);
        _ = (await store.GetDecryptedPasswordAsync(workspaceId, ct)).Should().BeNull();

        // Deleting removes record.
        _ = (await store.DeleteByWorkspaceAsync(workspaceId, ct)).Should().BeTrue();
        _ = (await store.GetByWorkspaceAsync(workspaceId, ct)).Should().BeNull();
    }

    #endregion

    #region ExternalTriggerStore

    [Fact]
    [Trait("Member", "ExternalTriggerStore")]
    public async Task ExternalTriggerStore_CrudAndUniqueSlugPerWorkspace_WorksCorrectly()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);

        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 20, 14, 30, 0, TimeSpan.Zero));
        ExternalTriggerStore store = new(factory, fakeTime);

        WorkspaceExternalTrigger created = await store.UpsertAsync(new WorkspaceExternalTrigger
        {
            WorkspaceId = workspaceId,
            Name = "Pause Alerts",
            TriggerSlug = "Pause-Alerts",
            ActionType = ExternalTriggerActionType.AlertQueue,
            ConfigJson = "{\"action\":\"pause\",\"duration\":\"5m\"}",
            IsEnabled = true,
        }, ct);

        _ = created.TriggerSlug.Should().Be("pause-alerts");
        _ = (await store.GetBySlugAsync(workspaceId, "PAUSE-ALERTS", ct)).Should().NotBeNull();
        _ = (await store.GetByIdAsync(workspaceId, created.Id, ct)).Should().NotBeNull();
        _ = (await store.ListByWorkspaceAsync(workspaceId, ct)).Should().ContainSingle(t => t.Id == created.Id);

        // Upserting same slug updates existing record rather than duplicating.
        WorkspaceExternalTrigger updated = await store.UpsertAsync(new WorkspaceExternalTrigger
        {
            WorkspaceId = workspaceId,
            Name = "Pause Alerts Updated",
            TriggerSlug = "pause-alerts",
            ActionType = ExternalTriggerActionType.AlertQueue,
            ConfigJson = "{\"action\":\"resume\"}",
            IsEnabled = false,
        }, ct);

        _ = updated.Id.Should().Be(created.Id);
        _ = updated.IsEnabled.Should().BeFalse();
        _ = (await store.ListByWorkspaceAsync(workspaceId, ct)).Should().ContainSingle();

        _ = (await store.DeleteAsync(workspaceId, created.Id, ct)).Should().BeTrue();
        _ = (await store.ListByWorkspaceAsync(workspaceId, ct)).Should().BeEmpty();
    }

    #endregion
}
