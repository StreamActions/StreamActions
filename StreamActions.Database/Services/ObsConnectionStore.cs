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
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Obs;
using StreamActions.Database.Security;

namespace StreamActions.Database.Services;

/// <summary>
/// Entity Framework Core and Data Protection implementation of <see cref="IObsConnectionStore"/>.
/// </summary>
public sealed class ObsConnectionStore : IObsConnectionStore
{
    /// <summary>
    /// The database context factory.
    /// </summary>
    private readonly IDbContextFactory<StreamActionsDbContext> _dbContextFactory;

    /// <summary>
    /// The Data Protection service used to encrypt and decrypt OBS WebSocket passwords.
    /// </summary>
    private readonly SecretProtectionService _secretProtection;

    /// <summary>
    /// The secret redactor used to register plaintext passwords upon write or read.
    /// </summary>
    private readonly ISecretRedactor _secretRedactor;

    /// <summary>
    /// The time provider used for creation and update timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="ObsConnectionStore"/> class.
    /// </summary>
    /// <param name="dbContextFactory">The database context factory.</param>
    /// <param name="secretProtection">The secret protection service.</param>
    /// <param name="secretRedactor">The secret redactor.</param>
    /// <param name="timeProvider">The time provider.</param>
    public ObsConnectionStore(
        IDbContextFactory<StreamActionsDbContext> dbContextFactory,
        SecretProtectionService secretProtection,
        ISecretRedactor secretRedactor,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(secretProtection);
        ArgumentNullException.ThrowIfNull(secretRedactor);
        ArgumentNullException.ThrowIfNull(timeProvider);

        this._dbContextFactory = dbContextFactory;
        this._secretProtection = secretProtection;
        this._secretRedactor = secretRedactor;
        this._timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceObsConnection?> GetByWorkspaceAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.WorkspaceObsConnections
                .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<WorkspaceObsConnection>> GetAllEnabledAsync(
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.WorkspaceObsConnections
                .Where(static x => x.IsEnabled)
                .OrderBy(static x => x.WorkspaceId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<string?> GetDecryptedPasswordAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            string? encrypted = await db.WorkspaceObsConnections
                .Where(x => x.WorkspaceId == workspaceId)
                .Select(static x => x.EncryptedPassword)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

            if (string.IsNullOrEmpty(encrypted))
            {
                return null;
            }

            (bool success, string? plaintext, _) = this._secretProtection.TryUnprotectWorkspaceObsPassword(workspaceId, encrypted);
            if (!success || plaintext is null)
            {
                return null;
            }

            this._secretRedactor.RegisterSecret(plaintext);
            return plaintext;
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceObsConnection> UpsertAsync(
        WorkspaceObsConnection connection,
        string? plaintextPassword = null,
        bool clearPassword = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(connection.Host);

        if (connection.Port is <= 0 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(connection), connection.Port, "OBS WebSocket port must be between 1 and 65535.");
        }

        string trimmedHost = connection.Host.Trim();
        DateTimeOffset now = this._timeProvider.GetUtcNow();

        string? protectedPassword = null;
        if (!clearPassword && !string.IsNullOrEmpty(plaintextPassword))
        {
            protectedPassword = this._secretProtection.ProtectWorkspaceObsPassword(connection.WorkspaceId, plaintextPassword);
            this._secretRedactor.RegisterSecret(plaintextPassword);
        }

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceObsConnection? existing = await db.WorkspaceObsConnections
                .AsTracking()
                .FirstOrDefaultAsync(x => x.WorkspaceId == connection.WorkspaceId, cancellationToken)
                .ConfigureAwait(false);

            if (existing is not null)
            {
                existing.Host = trimmedHost;
                existing.Port = connection.Port;
                existing.UseTls = connection.UseTls;
                existing.IsEnabled = connection.IsEnabled;
                existing.AutoReconnect = connection.AutoReconnect;
                existing.UpdatedAtUtc = now;

                if (clearPassword)
                {
                    existing.EncryptedPassword = null;
                }
                else if (protectedPassword is not null)
                {
                    existing.EncryptedPassword = protectedPassword;
                }

                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return existing;
            }

            WorkspaceObsConnection created = new()
            {
                Id = connection.Id == Guid.Empty ? Guid.CreateVersion7() : connection.Id,
                WorkspaceId = connection.WorkspaceId,
                Host = trimmedHost,
                Port = connection.Port,
                UseTls = connection.UseTls,
                EncryptedPassword = protectedPassword,
                IsEnabled = connection.IsEnabled,
                AutoReconnect = connection.AutoReconnect,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
            };

            _ = db.WorkspaceObsConnections.Add(created);
            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return created;
        }
    }

    /// <inheritdoc/>
    public async ValueTask<bool> DeleteByWorkspaceAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            int deleted = await db.WorkspaceObsConnections
                .Where(x => x.WorkspaceId == workspaceId)
                .ExecuteDeleteAsync(cancellationToken)
                .ConfigureAwait(false);
            return deleted > 0;
        }
    }
}
