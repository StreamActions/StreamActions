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

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace StreamActions.Database.Services;

/// <summary>
/// Idempotent, deterministic data migration helper that extracts legacy <c>platform_id</c> / <c>platform_user_id</c>
/// columns from pre-split <c>workspace_viewer_profiles</c> rows into <c>workspace_viewer_identities</c>.
/// </summary>
public static class ViewerIdentityDataMigrationHelper
{
    /// <summary>
    /// Fixed namespace UUID used to derive deterministic <see cref="Guid"/> identifiers for migrated viewer identities.
    /// </summary>
    private static readonly Guid _migrationNamespaceId = new("7c2b7e6d-4a8e-4c1f-9a22-5d8f0c3a9101");

    /// <summary>
    /// Migrates any legacy <c>workspace_viewer_profiles</c> rows containing <c>platform_id</c> and <c>platform_user_id</c>
    /// columns into <c>workspace_viewer_identities</c> deterministically and idempotently.
    /// </summary>
    /// <param name="dbContext">The database context connected to the target database.</param>
    /// <param name="timeProvider">Optional time provider used only if a legacy row lacks a valid timestamp.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The number of newly inserted <c>workspace_viewer_identities</c> rows.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform, user, and login identifiers to lowercase invariant.")]
    public static async ValueTask<int> MigrateLegacyViewerProfilesAsync(
        StreamActionsDbContext dbContext,
        TimeProvider? timeProvider = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dbContext);

        TimeProvider effectiveTime = timeProvider ?? TimeProvider.System;
        DbConnection connection = dbContext.Database.GetDbConnection();
        bool openedHere = connection.State != ConnectionState.Open;
        if (openedHere)
        {
            await dbContext.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        }

        try
        {
            DbTransaction? currentTransaction = dbContext.Database.CurrentTransaction?.GetDbTransaction();
            bool isSqlite = dbContext.Database.IsSqlite();

            if (!await HasLegacyColumnsAsync(connection, currentTransaction, isSqlite, cancellationToken).ConfigureAwait(false))
            {
                return 0;
            }

            if (!await TableExistsAsync(connection, currentTransaction, isSqlite, "workspace_viewer_identities", cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException("The 'workspace_viewer_identities' table must exist before migrating legacy viewer profile identities.");
            }

            HashSet<(Guid WorkspaceId, string PlatformId, string PlatformUserId)> existingKeys = [];
            HashSet<Guid> profilesWithPrimary = [];
            await LoadExistingIdentitiesAsync(connection, currentTransaction, existingKeys, profilesWithPrimary, cancellationToken).ConfigureAwait(false);

            List<LegacyProfileRow> legacyRows = await ReadLegacyProfileRowsAsync(connection, currentTransaction, cancellationToken).ConfigureAwait(false);
            if (legacyRows.Count == 0)
            {
                return 0;
            }

            int insertedCount = 0;
            DateTimeOffset fallbackNow = effectiveTime.GetUtcNow();

            foreach (LegacyProfileRow row in legacyRows)
            {
                if (string.IsNullOrWhiteSpace(row.PlatformId) || string.IsNullOrWhiteSpace(row.PlatformUserId))
                {
                    continue;
                }

                string normalizedPlatform = row.PlatformId.Trim().ToLowerInvariant();
                string normalizedUserId = row.PlatformUserId.Trim().ToLowerInvariant();
                string normalizedLogin = (row.LastKnownLogin ?? string.Empty).Trim().ToLowerInvariant();
                string displayName = (row.LastKnownDisplayName ?? string.Empty).Trim();

                (Guid WorkspaceId, string PlatformId, string PlatformUserId) key = (row.WorkspaceId, normalizedPlatform, normalizedUserId);
                if (!existingKeys.Add(key))
                {
                    continue;
                }

                bool isPrimary = profilesWithPrimary.Add(row.ProfileId);
                Guid identityId = CreateDeterministicIdentityGuid(row.WorkspaceId, row.ProfileId, normalizedPlatform, normalizedUserId);
                DateTimeOffset linkedAtUtc = row.UpdatedAtUtc == default ? fallbackNow : row.UpdatedAtUtc;

                await InsertIdentityAsync(
                    connection,
                    currentTransaction,
                    isSqlite,
                    identityId,
                    row.WorkspaceId,
                    row.ProfileId,
                    normalizedPlatform,
                    normalizedUserId,
                    normalizedLogin,
                    displayName,
                    isPrimary,
                    linkedAtUtc,
                    cancellationToken).ConfigureAwait(false);

                insertedCount++;
            }

            return insertedCount;
        }
        finally
        {
            if (openedHere)
            {
                await dbContext.Database.CloseConnectionAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Checks whether the <c>workspace_viewer_profiles</c> table exists and still contains both <c>platform_id</c> and <c>platform_user_id</c>.
    /// </summary>
    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Both metadata query variants are compile-time constants with zero user input.")]
    private static async ValueTask<bool> HasLegacyColumnsAsync(
        DbConnection connection,
        DbTransaction? transaction,
        bool isSqlite,
        CancellationToken cancellationToken)
    {
        if (!await TableExistsAsync(connection, transaction, isSqlite, "workspace_viewer_profiles", cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        bool hasPlatformId = false;
        bool hasPlatformUserId = false;

        DbCommand command = connection.CreateCommand();
        await using (command.ConfigureAwait(false))
        {
            command.Transaction = transaction;
            command.CommandText = isSqlite
                ? "PRAGMA table_info('workspace_viewer_profiles');"
                : """
                  SELECT column_name
                  FROM information_schema.columns
                  WHERE LOWER(table_name) = 'workspace_viewer_profiles';
                  """;

            DbDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                int nameOrdinal = isSqlite ? reader.GetOrdinal("name") : 0;
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    string columnName = reader.GetString(nameOrdinal);
                    if (string.Equals(columnName, "platform_id", StringComparison.OrdinalIgnoreCase))
                    {
                        hasPlatformId = true;
                    }
                    else if (string.Equals(columnName, "platform_user_id", StringComparison.OrdinalIgnoreCase))
                    {
                        hasPlatformUserId = true;
                    }
                }
            }
        }

        return hasPlatformId && hasPlatformUserId;
    }

    /// <summary>
    /// Checks whether the specified snake_case table exists in the connected database.
    /// </summary>
    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Table name is an internal constant validated via bound parameter.")]
    private static async ValueTask<bool> TableExistsAsync(
        DbConnection connection,
        DbTransaction? transaction,
        bool isSqlite,
        string tableName,
        CancellationToken cancellationToken)
    {
        DbCommand command = connection.CreateCommand();
        await using (command.ConfigureAwait(false))
        {
            command.Transaction = transaction;
            command.CommandText = isSqlite
                ? "SELECT 1 FROM sqlite_master WHERE type = 'table' AND LOWER(name) = @tableName LIMIT 1;"
                : """
                  SELECT 1
                  FROM information_schema.tables
                  WHERE LOWER(table_name) = @tableName;
                  """;

            AddParameter(command, "@tableName", tableName);
            object? result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            return result is not null && result != DBNull.Value;
        }
    }

    /// <summary>
    /// Loads already-migrated identity keys and profiles that already own a primary identity.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform and user identifiers to lowercase invariant.")]
    private static async ValueTask LoadExistingIdentitiesAsync(
        DbConnection connection,
        DbTransaction? transaction,
        HashSet<(Guid WorkspaceId, string PlatformId, string PlatformUserId)> existingKeys,
        HashSet<Guid> profilesWithPrimary,
        CancellationToken cancellationToken)
    {
        DbCommand command = connection.CreateCommand();
        await using (command.ConfigureAwait(false))
        {
            command.Transaction = transaction;
            command.CommandText = """
                SELECT workspace_id, viewer_profile_id, platform_id, platform_user_id, is_primary
                FROM workspace_viewer_identities;
                """;

            DbDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    Guid workspaceId = ReadGuid(reader.GetValue(0));
                    Guid viewerProfileId = ReadGuid(reader.GetValue(1));
                    string platformId = reader.GetString(2).Trim().ToLowerInvariant();
                    string platformUserId = reader.GetString(3).Trim().ToLowerInvariant();
                    bool isPrimary = Convert.ToBoolean(reader.GetValue(4), CultureInfo.InvariantCulture);

                    _ = existingKeys.Add((workspaceId, platformId, platformUserId));
                    if (isPrimary)
                    {
                        _ = profilesWithPrimary.Add(viewerProfileId);
                    }
                }
            }
        }
    }

    /// <summary>
    /// Reads legacy viewer profile rows in deterministic order.
    /// </summary>
    private static async ValueTask<List<LegacyProfileRow>> ReadLegacyProfileRowsAsync(
        DbConnection connection,
        DbTransaction? transaction,
        CancellationToken cancellationToken)
    {
        List<LegacyProfileRow> rows = [];
        DbCommand command = connection.CreateCommand();
        await using (command.ConfigureAwait(false))
        {
            command.Transaction = transaction;
            command.CommandText = """
                SELECT id, workspace_id, platform_id, platform_user_id, last_known_login, last_known_display_name, updated_at_utc
                FROM workspace_viewer_profiles
                ORDER BY workspace_id, platform_id, platform_user_id, id;
                """;

            DbDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    Guid profileId = ReadGuid(reader.GetValue(0));
                    Guid workspaceId = ReadGuid(reader.GetValue(1));
                    string? platformId = await reader.IsDBNullAsync(2, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(2);
                    string? platformUserId = await reader.IsDBNullAsync(3, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(3);
                    string? login = await reader.IsDBNullAsync(4, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(4);
                    string? displayName = await reader.IsDBNullAsync(5, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(5);
                    DateTimeOffset updatedAtUtc = await reader.IsDBNullAsync(6, cancellationToken).ConfigureAwait(false) ? default : ReadDateTimeOffset(reader.GetValue(6));

                    rows.Add(new LegacyProfileRow(profileId, workspaceId, platformId, platformUserId, login, displayName, updatedAtUtc));
                }
            }
        }

        return rows;
    }

    /// <summary>
    /// Inserts one migrated <c>workspace_viewer_identities</c> row using bound parameters.
    /// </summary>
    private static async ValueTask InsertIdentityAsync(
        DbConnection connection,
        DbTransaction? transaction,
        bool isSqlite,
        Guid id,
        Guid workspaceId,
        Guid viewerProfileId,
        string platformId,
        string platformUserId,
        string normalizedLogin,
        string displayName,
        bool isPrimary,
        DateTimeOffset linkedAtUtc,
        CancellationToken cancellationToken)
    {
        DbCommand command = connection.CreateCommand();
        await using (command.ConfigureAwait(false))
        {
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO workspace_viewer_identities (
                    id,
                    workspace_id,
                    viewer_profile_id,
                    platform_id,
                    platform_user_id,
                    normalized_login,
                    display_name,
                    is_primary,
                    linked_at_utc,
                    last_unlinked_at_utc
                )
                VALUES (
                    @id,
                    @workspaceId,
                    @viewerProfileId,
                    @platformId,
                    @platformUserId,
                    @normalizedLogin,
                    @displayName,
                    @isPrimary,
                    @linkedAtUtc,
                    NULL
                );
                """;

            AddParameter(command, "@id", isSqlite ? id.ToString() : id);
            AddParameter(command, "@workspaceId", isSqlite ? workspaceId.ToString() : workspaceId);
            AddParameter(command, "@viewerProfileId", isSqlite ? viewerProfileId.ToString() : viewerProfileId);
            AddParameter(command, "@platformId", platformId);
            AddParameter(command, "@platformUserId", platformUserId);
            AddParameter(command, "@normalizedLogin", normalizedLogin);
            AddParameter(command, "@displayName", displayName);
            AddParameter(command, "@isPrimary", isPrimary ? 1 : 0);
            AddParameter(command, "@linkedAtUtc", isSqlite ? linkedAtUtc.ToString("O", CultureInfo.InvariantCulture) : linkedAtUtc);

            _ = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Derives a deterministic RFC 4122 name-based <see cref="Guid"/> for a migrated identity row.
    /// </summary>
    private static Guid CreateDeterministicIdentityGuid(
        Guid workspaceId,
        Guid profileId,
        string platformId,
        string platformUserId)
    {
        string composite = $"{workspaceId:N}:{profileId:N}:{platformId}:{platformUserId}";
        byte[] namespaceBytes = _migrationNamespaceId.ToByteArray();
        byte[] nameBytes = Encoding.UTF8.GetBytes(composite);
        byte[] buffer = new byte[namespaceBytes.Length + nameBytes.Length];
        namespaceBytes.CopyTo(buffer, 0);
        nameBytes.CopyTo(buffer, namespaceBytes.Length);

        byte[] hash = SHA256.HashData(buffer);
        byte[] guidBytes = new byte[16];
        Array.Copy(hash, guidBytes, 16);

        // Set version 5 / RFC 4122 variant bits for deterministic UUID generation.
        guidBytes[6] = (byte)((guidBytes[6] & 0x0F) | 0x50);
        guidBytes[8] = (byte)((guidBytes[8] & 0x3F) | 0x80);
        return new Guid(guidBytes);
    }

    /// <summary>
    /// Adds a named parameter to a <see cref="DbCommand"/>.
    /// </summary>
    private static void AddParameter(DbCommand command, string name, object value)
    {
        DbParameter parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        _ = command.Parameters.Add(parameter);
    }

    /// <summary>
    /// Parses a <see cref="Guid"/> value returned from ADO.NET across SQLite and server providers.
    /// </summary>
    private static Guid ReadGuid(object value) => value switch
    {
        Guid guid => guid,
        byte[] bytes when bytes.Length == 16 => new Guid(bytes),
        string text => Guid.Parse(text),
        _ => throw new InvalidCastException($"Cannot convert '{value.GetType().FullName}' to Guid."),
    };

    /// <summary>
    /// Parses a <see cref="DateTimeOffset"/> value returned from ADO.NET across SQLite and server providers.
    /// </summary>
    private static DateTimeOffset ReadDateTimeOffset(object value) => value switch
    {
        DateTimeOffset dto => dto,
        DateTime dt => new DateTimeOffset(DateTime.SpecifyKind(dt, DateTimeKind.Utc)),
        string text when DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset parsed) => parsed,
        _ => default,
    };

    /// <summary>
    /// Represents a legacy row read from <c>workspace_viewer_profiles</c>.
    /// </summary>
    /// <param name="ProfileId">The profile identifier.</param>
    /// <param name="WorkspaceId">The workspace identifier.</param>
    /// <param name="PlatformId">The legacy platform identifier.</param>
    /// <param name="PlatformUserId">The legacy platform user identifier.</param>
    /// <param name="LastKnownLogin">The legacy login handle.</param>
    /// <param name="LastKnownDisplayName">The legacy display name.</param>
    /// <param name="UpdatedAtUtc">The legacy update timestamp.</param>
    private sealed record LegacyProfileRow(
        Guid ProfileId,
        Guid WorkspaceId,
        string? PlatformId,
        string? PlatformUserId,
        string? LastKnownLogin,
        string? LastKnownDisplayName,
        DateTimeOffset UpdatedAtUtc);
}
