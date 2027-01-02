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

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using StreamActions.Core.Auth;
using StreamActions.Core.Configuration;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Security;
using StreamActions.Core.Workspaces;
using StreamActions.Daemon.Security;
using StreamActions.Database;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace StreamActions.Daemon.Services;

/// <summary>
/// Executes administrative daemon commands invoked via the interactive console or local IPC <c>exec</c> client.
/// </summary>
internal sealed class DaemonCommandProcessor
{
    /// <summary>
    /// Available command usage summary returned on empty input, <c>help</c>, or unknown verbs.
    /// </summary>
    private const string _availableCommandsSummary =
        "Available commands: status, bootstrap-token, backup, lift-lockout <username>, unlock-user <username>, backup-root-key <output-path> [passphrase], restore-root-key <input-path> [passphrase], rotate-root-key";

    /// <summary>
    /// Environment variable inspected when a passphrase argument is omitted from root key commands.
    /// </summary>
    public const string RootKeyPassphraseEnvVar = "STREAMACTIONS_ROOTKEY_PASSPHRASE";

    /// <summary>
    /// Database context factory for querying and updating panel users.
    /// </summary>
    private readonly IDbContextFactory<StreamActionsDbContext> _contextFactory;

    /// <summary>
    /// Plugin manager used to report loaded plugin counts.
    /// </summary>
    private readonly IPluginManager _pluginManager;

    /// <summary>
    /// Service managing single-use console bootstrap tokens.
    /// </summary>
    private readonly IBootstrapTokenService _bootstrapTokenService;

    /// <summary>
    /// Service responsible for triggering database backups.
    /// </summary>
    private readonly IDatabaseBackupService _backupService;

    /// <summary>
    /// Host bootstrap options.
    /// </summary>
    private readonly IOptions<BootstrapOptions> _bootstrapOptions;

    /// <summary>
    /// Optional service handling <c>.sarootkey</c> backup, restore, and rotation operations.
    /// </summary>
    private readonly IRootKeyManagementService? _rootKeyManagementService;

    /// <summary>
    /// Initializes a new instance of the <see cref="DaemonCommandProcessor"/> class.
    /// </summary>
    /// <param name="contextFactory">The database context factory.</param>
    /// <param name="pluginManager">The plugin manager.</param>
    /// <param name="bootstrapTokenService">The console bootstrap token service.</param>
    /// <param name="backupService">The database backup service.</param>
    /// <param name="bootstrapOptions">The host bootstrap options.</param>
    /// <param name="rootKeyManagementService">Optional Data Protection root key management service.</param>
    public DaemonCommandProcessor(
        IDbContextFactory<StreamActionsDbContext> contextFactory,
        IPluginManager pluginManager,
        IBootstrapTokenService bootstrapTokenService,
        IDatabaseBackupService backupService,
        IOptions<BootstrapOptions> bootstrapOptions,
        IRootKeyManagementService? rootKeyManagementService = null)
    {
        ArgumentNullException.ThrowIfNull(contextFactory);
        ArgumentNullException.ThrowIfNull(pluginManager);
        ArgumentNullException.ThrowIfNull(bootstrapTokenService);
        ArgumentNullException.ThrowIfNull(backupService);
        ArgumentNullException.ThrowIfNull(bootstrapOptions);

        this._contextFactory = contextFactory;
        this._pluginManager = pluginManager;
        this._bootstrapTokenService = bootstrapTokenService;
        this._backupService = backupService;
        this._bootstrapOptions = bootstrapOptions;
        this._rootKeyManagementService = rootKeyManagementService;
    }

    /// <summary>
    /// Executes a single administrative command line and returns the human-readable response.
    /// </summary>
    /// <param name="commandLine">The raw command line (for example <c>status</c>, <c>bootstrap-token</c>, <c>backup</c>, <c>lift-lockout &lt;username&gt;</c>, <c>unlock-user &lt;username&gt;</c>, <c>backup-root-key</c>, <c>restore-root-key</c>, or <c>rotate-root-key</c>).</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The command output text.</returns>
    public async ValueTask<string> ExecuteCommandAsync(
        string commandLine,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(commandLine))
        {
            return _availableCommandsSummary;
        }

        string[] parts = commandLine.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string verb = parts[0].ToUpperInvariant();
        string? argument = parts.Length > 1 ? parts[1] : null;

        return verb switch
        {
            "STATUS" => await this.GetStatusAsync(cancellationToken).ConfigureAwait(false),
            "BOOTSTRAP-TOKEN" => this.IssueBootstrapToken(),
            "BACKUP" => await this.TriggerBackupAsync(cancellationToken).ConfigureAwait(false),
            "LIFT-LOCKOUT" => await this.LiftLockoutAsync(argument, cancellationToken).ConfigureAwait(false),
            "UNLOCK-USER" => await this.UnlockUserAsync(argument, cancellationToken).ConfigureAwait(false),
            "BACKUP-ROOT-KEY" => await this.BackupRootKeyAsync(argument, cancellationToken).ConfigureAwait(false),
            "RESTORE-ROOT-KEY" => await this.RestoreRootKeyAsync(argument, cancellationToken).ConfigureAwait(false),
            "ROTATE-ROOT-KEY" => await this.RotateRootKeyAsync(argument, cancellationToken).ConfigureAwait(false),
            "HELP" => _availableCommandsSummary,
            _ => $"Unknown command '{parts[0]}'. {_availableCommandsSummary}",
        };
    }

    /// <summary>
    /// Tokenizes command arguments supporting both unquoted whitespace-delimited tokens and quoted tokens
    /// (with doubled-quote <c>""</c> escaping inside double quotes so Windows/UNC backslashes remain literal).
    /// </summary>
    /// <param name="input">The raw command or argument string.</param>
    /// <returns>The parsed argument tokens.</returns>
    internal static IReadOnlyList<string> TokenizeArguments(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return [];
        }

        List<string> tokens = [];
        StringBuilder current = new();
        int index = 0;

        while (index < input.Length)
        {
            while (index < input.Length && char.IsWhiteSpace(input[index]))
            {
                index++;
            }

            if (index >= input.Length)
            {
                break;
            }

            _ = current.Clear();
            char first = input[index];
            if (first is '"' or '\'')
            {
                char quote = first;
                index++;
                while (index < input.Length)
                {
                    char ch = input[index];
                    if (ch == quote)
                    {
                        if (quote == '"' && index + 1 < input.Length && input[index + 1] == '"')
                        {
                            _ = current.Append('"');
                            index += 2;
                            continue;
                        }

                        index++;
                        break;
                    }

                    _ = current.Append(ch);
                    index++;
                }

                tokens.Add(current.ToString());
            }
            else
            {
                while (index < input.Length && !char.IsWhiteSpace(input[index]))
                {
                    _ = current.Append(input[index]);
                    index++;
                }

                tokens.Add(current.ToString());
            }
        }

        return tokens;
    }

    /// <summary>
    /// Formats a token for safe inclusion in a command string parsed by <see cref="TokenizeArguments"/>.
    /// </summary>
    /// <param name="token">The raw argument token.</param>
    /// <returns>The double-quoted token with internal double quotes escaped as <c>""</c>.</returns>
    internal static string QuoteArgument(string token) =>
        $"\"{token.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";

    /// <summary>
    /// Builds a formatted status summary for the running daemon, database connectivity, and loaded plugins.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The formatted status summary string.</returns>
    private async ValueTask<string> GetStatusAsync(CancellationToken cancellationToken)
    {
        BootstrapOptions options = this._bootstrapOptions.Value;
        bool dbConnected;
        StreamActionsDbContext dbContext = await this._contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            dbConnected = await dbContext.Database.CanConnectAsync(cancellationToken).ConfigureAwait(false);
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $"Status: Running | Mode: {options.Node.Mode} | Shard: {options.Node.ShardId}/{options.Node.TotalShards} | Database: {options.Database.Provider} ({(dbConnected ? "Connected" : "Disconnected")}) | Plugins: {this._pluginManager.Plugins.Count}");
    }

    /// <summary>
    /// Issues or retrieves the active console bootstrap token and formats it for display.
    /// </summary>
    /// <returns>A message containing the active bootstrap token or the remaining cooldown duration.</returns>
    private string IssueBootstrapToken()
    {
        BootstrapTokenRequestResult result = this._bootstrapTokenService.RequestOrReuseActiveToken();
        if (!result.Succeeded || (result.Token is null))
        {
            int remainingSeconds = Math.Max(1, (int)Math.Ceiling((result.CooldownRemaining ?? TimeSpan.Zero).TotalSeconds));
            return string.Create(
                CultureInfo.InvariantCulture,
                $"Bootstrap token generation is in cooldown after repeated failed attempts. Try again in {remainingSeconds} second(s).");
        }

        return $"Bootstrap token (valid for 5 minutes): {result.Token}";
    }

    /// <summary>
    /// Triggers an on-demand database backup and returns the resulting archive path.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A message containing the created backup path.</returns>
    private async ValueTask<string> TriggerBackupAsync(CancellationToken cancellationToken)
    {
        string backupPath = await this._backupService.TriggerBackupAsync(cancellationToken).ConfigureAwait(false);
        return $"Backup created: {backupPath}";
    }

    /// <summary>
    /// Clears persisted account lockout counters and lockout expiration for the specified panel user without wiping MFA credentials.
    /// </summary>
    /// <param name="username">The display name or provider username of the user whose lockout should be lifted.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A human-readable result message.</returns>
    private async ValueTask<string> LiftLockoutAsync(string? username, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(username))
        {
            return "Usage: lift-lockout <username>";
        }

        string normalized = username.Trim();
        StreamActionsDbContext dbContext = await this._contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            PanelUser? user = await FindPanelUserAsync(dbContext, normalized, cancellationToken).ConfigureAwait(false);
            if (user is null)
            {
                return $"User '{normalized}' not found.";
            }

            _ = await dbContext.PanelUsers
                .Where(u => u.Id == user.Id)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(static u => u.FailedAuthAttemptCount, 0)
                        .SetProperty(static u => u.LastFailedAuthAtUtc, (DateTimeOffset?)null)
                        .SetProperty(static u => u.LockedOutUntilUtc, (DateTimeOffset?)null),
                    cancellationToken)
                .ConfigureAwait(false);

            return $"Lifted account lockout for user '{user.DisplayName}' (MFA credentials preserved).";
        }
    }

    /// <summary>
    /// Removes all MFA credentials and clears any active account lockout for the specified panel user to restore account access.
    /// </summary>
    /// <param name="username">The display name or provider username of the user to unlock.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A human-readable result message.</returns>
    private async ValueTask<string> UnlockUserAsync(string? username, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(username))
        {
            return "Usage: unlock-user <username>";
        }

        string normalized = username.Trim();
        StreamActionsDbContext dbContext = await this._contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            PanelUser? user = await FindPanelUserAsync(dbContext, normalized, cancellationToken).ConfigureAwait(false);
            if (user is null)
            {
                return $"User '{normalized}' not found.";
            }

            List<PanelUserMfaCredential> credentials = await dbContext.PanelUserMfaCredentials
                .Where(c => c.PanelUserId == user.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            if (credentials.Count > 0)
            {
                dbContext.PanelUserMfaCredentials.RemoveRange(credentials);
                _ = await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }

            _ = await dbContext.PanelUsers
                .Where(u => u.Id == user.Id)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(static u => u.FailedAuthAttemptCount, 0)
                        .SetProperty(static u => u.LastFailedAuthAtUtc, (DateTimeOffset?)null)
                        .SetProperty(static u => u.LockedOutUntilUtc, (DateTimeOffset?)null),
                    cancellationToken)
                .ConfigureAwait(false);

            return $"Unlocked user '{user.DisplayName}' (cleared {credentials.Count} MFA credential(s) and lifted account lockout).";
        }
    }

    /// <summary>
    /// Resolves a <see cref="PanelUser"/> case-insensitively by display name or linked provider username.
    /// </summary>
    /// <param name="dbContext">The active database context.</param>
    /// <param name="normalized">The trimmed username lookup string.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="PanelUser"/>, or <see langword="null"/> if not found.</returns>
    private static async ValueTask<PanelUser?> FindPanelUserAsync(
        StreamActionsDbContext dbContext,
        string normalized,
        CancellationToken cancellationToken)
    {
        List<PanelUser> users = await dbContext.PanelUsers.ToListAsync(cancellationToken).ConfigureAwait(false);
        PanelUser? user = users.FirstOrDefault(u => string.Equals(u.DisplayName, normalized, StringComparison.OrdinalIgnoreCase));
        if (user is not null)
        {
            return user;
        }

        List<UserLoginIdentity> identities = await dbContext.UserLoginIdentities.ToListAsync(cancellationToken).ConfigureAwait(false);
        UserLoginIdentity? identity = identities.FirstOrDefault(i => string.Equals(i.ProviderUsername, normalized, StringComparison.OrdinalIgnoreCase));
        return identity is not null
            ? users.FirstOrDefault(u => u.Id == identity.PanelUserId)
            : null;
    }

    /// <summary>
    /// Exports the Windows DPAPI-protected Data Protection root key into a passphrase-encrypted <c>.sarootkey</c> file
    /// with owner-only file permissions.
    /// </summary>
    /// <param name="argument">The raw argument string containing output path and optional passphrase.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A human-readable backup result message.</returns>
    private async ValueTask<string> BackupRootKeyAsync(string? argument, CancellationToken cancellationToken)
    {
        if (this._rootKeyManagementService is null)
        {
            return "Root key management service is unavailable.";
        }

        IReadOnlyList<string> args = TokenizeArguments(argument);
        if (args.Count is < 1 or > 2)
        {
            return "Usage: backup-root-key <output-path> [passphrase]";
        }

        string outputPath = args[0];
        string? passphrase = args.Count == 2
            ? args[1]
            : Environment.GetEnvironmentVariable(RootKeyPassphraseEnvVar);

        if (string.IsNullOrWhiteSpace(outputPath) || string.IsNullOrWhiteSpace(passphrase))
        {
            return $"Usage: backup-root-key <output-path> [passphrase] (or set {RootKeyPassphraseEnvVar}).";
        }

        try
        {
            RootKeyBackupResult result = await this._rootKeyManagementService
                .BackupRootKeyAsync(passphrase, cancellationToken)
                .ConfigureAwait(false);

            string resolvedPath = Path.GetFullPath(outputPath.Trim());
            await DataProtectionRootKeyStore
                .WriteRestrictedBytesAsync(resolvedPath, result.BundleBytes, overwrite: true, cancellationToken)
                .ConfigureAwait(false);

            return string.Create(
                CultureInfo.InvariantCulture,
                $"Backed up DPAPI Data Protection root key (fingerprint {FormatShortFingerprint(result.RootKeyFingerprint)}) to '{resolvedPath}'.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return $"Root key backup failed: {ex.Message}";
        }
    }

    /// <summary>
    /// Decrypts a passphrase-protected <c>.sarootkey</c> backup file and installs the restored Data Protection root key.
    /// </summary>
    /// <param name="argument">The raw argument string containing input path and optional passphrase.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A human-readable restore result message.</returns>
    private async ValueTask<string> RestoreRootKeyAsync(string? argument, CancellationToken cancellationToken)
    {
        if (this._rootKeyManagementService is null)
        {
            return "Root key management service is unavailable.";
        }

        IReadOnlyList<string> args = TokenizeArguments(argument);
        if (args.Count is < 1 or > 2)
        {
            return "Usage: restore-root-key <input-path> [passphrase]";
        }

        string inputPath = args[0];
        string? passphrase = args.Count == 2
            ? args[1]
            : Environment.GetEnvironmentVariable(RootKeyPassphraseEnvVar);

        if (string.IsNullOrWhiteSpace(inputPath) || string.IsNullOrWhiteSpace(passphrase))
        {
            return $"Usage: restore-root-key <input-path> [passphrase] (or set {RootKeyPassphraseEnvVar}).";
        }

        string resolvedPath = Path.GetFullPath(inputPath.Trim());
        if (!File.Exists(resolvedPath))
        {
            return $"Root key backup file '{resolvedPath}' was not found.";
        }

        FileInfo fileInfo = new(resolvedPath);
        if (fileInfo.Length <= 0)
        {
            return $"Root key backup file '{resolvedPath}' is empty.";
        }

        if (fileInfo.Length > RootKeyManagementService.MaxBundleSizeBytes)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"Root key backup file '{resolvedPath}' exceeds maximum allowed size of {RootKeyManagementService.MaxBundleSizeBytes} bytes.");
        }

        byte[] bundleBytes = await ReadBoundedFileBytesAsync(resolvedPath, RootKeyManagementService.MaxBundleSizeBytes, cancellationToken)
            .ConfigureAwait(false);

        try
        {
            RootKeyRestoreResult result = await this._rootKeyManagementService
                .RestoreRootKeyAsync(bundleBytes, passphrase, cancellationToken)
                .ConfigureAwait(false);

            string restartSuffix = result.RequiresRestart
                ? " Restart the daemon so active Data Protection key-ring caches load the restored root key."
                : string.Empty;

            return string.Create(
                CultureInfo.InvariantCulture,
                $"Restored Data Protection root key (fingerprint {FormatShortFingerprint(result.RootKeyFingerprint)}).{restartSuffix}");
        }
        catch (Exception ex) when (ex is ArgumentException or CryptographicException or InvalidDataException or InvalidOperationException)
        {
            return $"Root key restore failed: {ex.Message}";
        }
    }

    /// <summary>
    /// Generates a fresh Data Protection root key and atomically re-encrypts persisted key-ring XML files with zero downtime.
    /// </summary>
    /// <param name="argument">Optional trailing arguments (must be empty).</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A human-readable rotation result message.</returns>
    private async ValueTask<string> RotateRootKeyAsync(string? argument, CancellationToken cancellationToken)
    {
        if (this._rootKeyManagementService is null)
        {
            return "Root key management service is unavailable.";
        }

        if (!string.IsNullOrWhiteSpace(argument))
        {
            return "Usage: rotate-root-key";
        }

        try
        {
            RootKeyRotationResult result = await this._rootKeyManagementService
                .RotateRootKeyAsync(cancellationToken)
                .ConfigureAwait(false);

            return string.Create(
                CultureInfo.InvariantCulture,
                $"Rotated Data Protection root key ({FormatShortFingerprint(result.PreviousFingerprint)} -> {FormatShortFingerprint(result.NewFingerprint)}), re-encrypted {result.ReEncryptedKeyCount} key(s).");
        }
        catch (InvalidOperationException ex)
        {
            return $"Root key rotation failed: {ex.Message}";
        }
    }

    /// <summary>
    /// Formats a 64-character SHA-256 fingerprint to a compact 12-character prefix for console output.
    /// </summary>
    /// <param name="fingerprint">The full hexadecimal fingerprint string.</param>
    /// <returns>The shortened fingerprint string.</returns>
    private static string FormatShortFingerprint(string fingerprint) =>
        fingerprint.Length > 12 ? fingerprint[..12] : fingerprint;

    /// <summary>
    /// Reads up to <paramref name="maxBytes"/> from <paramref name="filePath"/> while rejecting oversized files.
    /// </summary>
    /// <param name="filePath">The file path to read.</param>
    /// <param name="maxBytes">The maximum permitted byte length.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The file bytes.</returns>
    private static async Task<byte[]> ReadBoundedFileBytesAsync(
        string filePath,
        int maxBytes,
        CancellationToken cancellationToken)
    {
        FileStream stream = new(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        await using (stream.ConfigureAwait(false))
        {
            using MemoryStream buffer = new();
            byte[] chunk = new byte[16 * 1024];
            long totalRead = 0;

            while (true)
            {
                int bytesRead = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false);
                if (bytesRead == 0)
                {
                    break;
                }

                totalRead += bytesRead;
                if (totalRead > maxBytes)
                {
                    throw new InvalidDataException($"Recovery key bundle exceeded the {maxBytes} byte limit.");
                }

                await buffer.WriteAsync(chunk.AsMemory(0, bytesRead), cancellationToken).ConfigureAwait(false);
            }

            return buffer.ToArray();
        }
    }
}
