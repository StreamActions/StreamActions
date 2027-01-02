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

using StreamActions.Core.Http;
using StreamActions.Core.Migration.Readers;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace StreamActions.Core.Migration.Importers;

/// <summary>
/// Imports PhantomBot datastores from SQLite (<c>.db</c>), H2 SQL dumps (<c>.h2.sql.gz</c>/<c>.sql</c>),
/// MySQL/MariaDB dumps or live servers, PostgreSQL dumps or live servers, CSV exports, and optional <c>./addons/*.txt</c> virtual files.
/// </summary>
/// <param name="tagConverter">The 4-stage legacy tag converter.</param>
/// <param name="slashCommandAnalyzer">The safe and privileged slash command analyzer.</param>
/// <param name="liveDatabaseReader">Optional live database reader (provided by <c>StreamActions.Database</c>).</param>
public sealed partial class PhantomBotDatastoreImporter(
    LegacyTagMigrationConverter tagConverter,
    SlashCommandMigrationAnalyzer slashCommandAnalyzer,
    ILiveDatabaseDatastoreReader? liveDatabaseReader = null) : IBotMigrationImporter
{
    /// <summary>
    /// Prefix used by classic PhantomBot key-value tables.
    /// </summary>
    private const string _classicPrefix = "phantombot_";

    /// <summary>
    /// Prefix used by PhantomBot v2 relational tables.
    /// </summary>
    private const string _v2Prefix = "phantombot2_";

    /// <summary>
    /// Known classic PhantomBot tables that have dedicated migration mappings.
    /// </summary>
    private static readonly HashSet<string> _sensitiveExactTables = new(StringComparer.OrdinalIgnoreCase)
    {
        "phantombot2_paneluser",
        "phantombot2_paneluserpermissions",
        "phantombot_paneluser",
        "phantombot_panelsettings",
    };

    /// <summary>
    /// Substrings identifying sensitive authentication or session tables that must be skipped.
    /// </summary>
    private static readonly string[] _sensitiveTableKeywords =
    [
        "paneluser",
        "oauth",
        "password",
        "credential",
        "session",
    ];

    /// <inheritdoc/>
    public LegacyBotSource Source => LegacyBotSource.PhantomBot;

    /// <summary>
    /// Matches <c>$secret.&lt;name&gt;</c> placeholders inside converted command templates.
    /// </summary>
    /// <returns>The compiled regular expression.</returns>
    [GeneratedRegex(@"\$secret\.(?<name>[A-Za-z0-9_.-]+)", RegexOptions.CultureInvariant)]
    private static partial Regex SecretReferenceRegex();

    /// <summary>
    /// Matches HTTP or HTTPS URLs inside converted command templates for host allowlist extraction.
    /// </summary>
    /// <returns>The compiled regular expression.</returns>
    [GeneratedRegex(@"https?://(?<host>[^/\s""'{}<>?]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UrlHostRegex();

    /// <summary>
    /// Matches characters disallowed in normalized lowercase secret names.
    /// </summary>
    /// <returns>The compiled regular expression.</returns>
    [GeneratedRegex(@"[^a-z0-9_.-]+", RegexOptions.CultureInvariant)]
    private static partial Regex InvalidSecretCharsRegex();

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform identifiers are canonically lowercase.")]
    public async ValueTask<BotMigrationPlan> PreviewAsync(
        BotMigrationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        BotMigrationInputFormat resolvedFormat = await DetectFormatAsync(request, cancellationToken).ConfigureAwait(false);
        string platformId = string.IsNullOrWhiteSpace(request.DefaultPlatformId)
            ? "twitch"
            : request.DefaultPlatformId.Trim().ToLowerInvariant();

        ImportAccumulator accumulator = new(platformId);

        switch (resolvedFormat)
        {
            case BotMigrationInputFormat.CsvExport:
                await ReadCsvInputAsync(request, accumulator, cancellationToken).ConfigureAwait(false);
                break;

            case BotMigrationInputFormat.SqliteFile:
                await this.ReadSqliteInputAsync(request, accumulator, cancellationToken).ConfigureAwait(false);
                break;

            case BotMigrationInputFormat.LiveMySql:
                await this.ReadLiveDatabaseInputAsync(request, LiveDatabaseKind.MySql, accumulator, cancellationToken).ConfigureAwait(false);
                break;

            case BotMigrationInputFormat.LivePostgreSql:
                await this.ReadLiveDatabaseInputAsync(request, LiveDatabaseKind.PostgreSql, accumulator, cancellationToken).ConfigureAwait(false);
                break;

            case BotMigrationInputFormat.H2SqlDump:
                await ReadH2DumpInputAsync(request, accumulator, cancellationToken).ConfigureAwait(false);
                break;

            case BotMigrationInputFormat.MySqlDump:
                await ReadSqlDumpInputAsync(request, SqlDumpDialect.MySql, accumulator, cancellationToken).ConfigureAwait(false);
                break;

            case BotMigrationInputFormat.PostgreSqlDump:
                await ReadSqlDumpInputAsync(request, SqlDumpDialect.PostgreSql, accumulator, cancellationToken).ConfigureAwait(false);
                break;

            case BotMigrationInputFormat.Auto:
            case BotMigrationInputFormat.JsonFile:
            case BotMigrationInputFormat.XmlFile:
            case BotMigrationInputFormat.ZipArchive:
            case BotMigrationInputFormat.StreamerBotExportString:
            case BotMigrationInputFormat.StreamlabsAcomg:
            case BotMigrationInputFormat.MixItUpBackup:
            default:
                throw new NotSupportedException($"Unsupported PhantomBot input format '{resolvedFormat}'.");
        }

        if (request.AdditionalFiles is { Count: > 0 })
        {
            await ReadAdditionalTextFilesAsync(request.AdditionalFiles, request.MaxDecompressedBytes, accumulator, cancellationToken).ConfigureAwait(false);
        }

        return accumulator.BuildPlan(tagConverter, slashCommandAnalyzer, resolvedFormat);
    }

    /// <summary>
    /// Detects the concrete PhantomBot input format from explicit options, connection string, file extension, or header bytes.
    /// </summary>
    /// <param name="request">The migration request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The resolved <see cref="BotMigrationInputFormat"/>.</returns>
    private static async ValueTask<BotMigrationInputFormat> DetectFormatAsync(
        BotMigrationRequest request,
        CancellationToken cancellationToken)
    {
        if (request.InputFormat != BotMigrationInputFormat.Auto)
        {
            return request.InputFormat;
        }

        if (!string.IsNullOrWhiteSpace(request.ConnectionString))
        {
            string conn = request.ConnectionString.Trim();
            return conn.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase)
                || conn.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase)
                || conn.Contains("Host=", StringComparison.OrdinalIgnoreCase)
                ? BotMigrationInputFormat.LivePostgreSql
                : BotMigrationInputFormat.LiveMySql;
        }

        string fileName = (request.PrimaryFileName ?? request.PrimaryFilePath ?? string.Empty).Trim();
        if (fileName.EndsWith(".h2.sql.gz", StringComparison.OrdinalIgnoreCase)
            || fileName.EndsWith(".h2.sql", StringComparison.OrdinalIgnoreCase))
        {
            return BotMigrationInputFormat.H2SqlDump;
        }

        if (fileName.EndsWith(".db", StringComparison.OrdinalIgnoreCase)
            || fileName.EndsWith(".sqlite", StringComparison.OrdinalIgnoreCase)
            || fileName.EndsWith(".sqlite3", StringComparison.OrdinalIgnoreCase))
        {
            return BotMigrationInputFormat.SqliteFile;
        }

        if (fileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
        {
            return BotMigrationInputFormat.CsvExport;
        }

        if (request.PrimaryStream is not null && request.PrimaryStream.CanSeek)
        {
            long originalPos = request.PrimaryStream.Position;
            byte[] header = new byte[4096];
            int read = await request.PrimaryStream.ReadAsync(header, cancellationToken).ConfigureAwait(false);
            request.PrimaryStream.Position = originalPos;

            if (read >= 16 && Encoding.ASCII.GetString(header, 0, 16) == "SQLite format 3\0")
            {
                return BotMigrationInputFormat.SqliteFile;
            }

            if (read >= 2 && header[0] == 0x1F && header[1] == 0x8B)
            {
                return await SniffGzipSqlFormatAsync(request.PrimaryStream, request.MaxDecompressedBytes, cancellationToken).ConfigureAwait(false);
            }

            string snippet = Encoding.UTF8.GetString(header, 0, read);
            return SniffTextFormat(snippet);
        }

        if (fileName.EndsWith(".sql.gz", StringComparison.OrdinalIgnoreCase))
        {
            return BotMigrationInputFormat.H2SqlDump;
        }

        if (fileName.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
        {
            if (!string.IsNullOrWhiteSpace(request.PrimaryFilePath) && File.Exists(request.PrimaryFilePath))
            {
                FileStream fs = new(request.PrimaryFilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                await using (fs.ConfigureAwait(false))
                {
                    byte[] buffer = new byte[4096];
                    int read = await fs.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                    string snippet = Encoding.UTF8.GetString(buffer, 0, read);
                    return SniffTextFormat(snippet);
                }
            }

            return BotMigrationInputFormat.MySqlDump;
        }

        return BotMigrationInputFormat.H2SqlDump;
    }

    /// <summary>
    /// Sniffs the leading decompressed bytes of a GZip-compressed SQL dump to distinguish H2, MySQL, and PostgreSQL dumps.
    /// </summary>
    /// <param name="stream">Seekable stream positioned at byte 0.</param>
    /// <param name="maxDecompressedBytes">Maximum allowed decompressed bytes.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Detected SQL dump format.</returns>
    private static async ValueTask<BotMigrationInputFormat> SniffGzipSqlFormatAsync(
        Stream stream,
        long maxDecompressedBytes,
        CancellationToken cancellationToken)
    {
        long originalPos = stream.Position;
        try
        {
            GZipStream gz = new(stream, CompressionMode.Decompress, leaveOpen: true);
            await using (gz.ConfigureAwait(false))
            {
                BoundedDecompressionStream bounded = new(gz, Math.Min(maxDecompressedBytes, 64 * 1024), leaveOpen: true);
                await using (bounded.ConfigureAwait(false))
                {
                    byte[] buffer = new byte[4096];
                    int read = await bounded.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                    string snippet = Encoding.UTF8.GetString(buffer, 0, read);
                    return SniffTextFormat(snippet);
                }
            }
        }
        finally
        {
            stream.Position = originalPos;
        }
    }

    /// <summary>
    /// Classifies a text snippet as H2 SQL, PostgreSQL, MySQL, or CSV.
    /// </summary>
    /// <param name="snippet">Leading text snippet.</param>
    /// <returns>The detected <see cref="BotMigrationInputFormat"/>.</returns>
    private static BotMigrationInputFormat SniffTextFormat(string snippet) =>
        snippet.Contains("CREATE CACHED TABLE", StringComparison.OrdinalIgnoreCase)
            || snippet.Contains("CREATE MEMORY TABLE", StringComparison.OrdinalIgnoreCase)
            || snippet.Contains("STRINGDECODE(", StringComparison.OrdinalIgnoreCase)
            || snippet.Contains("CREATE USER IF NOT EXISTS", StringComparison.OrdinalIgnoreCase)
            ? BotMigrationInputFormat.H2SqlDump
            : snippet.Contains("COPY ", StringComparison.OrdinalIgnoreCase)
            && snippet.Contains("FROM stdin;", StringComparison.OrdinalIgnoreCase)
            ? BotMigrationInputFormat.PostgreSqlDump
            : snippet.Contains("PostgreSQL database dump", StringComparison.OrdinalIgnoreCase)
            || snippet.Contains("SET search_path", StringComparison.OrdinalIgnoreCase)
            ? BotMigrationInputFormat.PostgreSqlDump
            : snippet.Contains("INSERT INTO", StringComparison.OrdinalIgnoreCase)
                || snippet.Contains("CREATE TABLE", StringComparison.OrdinalIgnoreCase)
                ? snippet.Contains('`', StringComparison.Ordinal)
                    ? BotMigrationInputFormat.MySqlDump
                    : BotMigrationInputFormat.PostgreSqlDump
                : BotMigrationInputFormat.CsvExport;

    /// <summary>
    /// Reads rows from an H2 SQL dump stream or file path.
    /// </summary>
    /// <param name="request">The migration request.</param>
    /// <param name="accumulator">Target state accumulator.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    private static async ValueTask ReadH2DumpInputAsync(
        BotMigrationRequest request,
        ImportAccumulator accumulator,
        CancellationToken cancellationToken)
    {
        bool? isGzip = request.PrimaryFileName?.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) == true
            || request.PrimaryFilePath?.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) == true
            ? true
            : null;

        if (request.PrimaryStream is not null)
        {
            await foreach (ImportedTableRow row in H2SqlDumpReader.ReadRowsAsync(request.PrimaryStream, isGzip, request.MaxDecompressedBytes, cancellationToken).ConfigureAwait(false))
            {
                accumulator.IngestRow(row);
            }

            return;
        }

        if (string.IsNullOrWhiteSpace(request.PrimaryFilePath))
        {
            throw new ArgumentException("Either PrimaryStream or PrimaryFilePath must be supplied for H2 SQL dump import.", nameof(request));
        }

        FileStream fileStream = new(request.PrimaryFilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        await using (fileStream.ConfigureAwait(false))
        {
            await foreach (ImportedTableRow row in H2SqlDumpReader.ReadRowsAsync(fileStream, isGzip, request.MaxDecompressedBytes, cancellationToken).ConfigureAwait(false))
            {
                accumulator.IngestRow(row);
            }
        }
    }

    /// <summary>
    /// Reads rows from a MySQL/MariaDB or PostgreSQL SQL dump stream or file path.
    /// </summary>
    /// <param name="request">The migration request.</param>
    /// <param name="dialect">Target SQL dialect.</param>
    /// <param name="accumulator">Target state accumulator.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    private static async ValueTask ReadSqlDumpInputAsync(
        BotMigrationRequest request,
        SqlDumpDialect dialect,
        ImportAccumulator accumulator,
        CancellationToken cancellationToken)
    {
        bool? isGzip = request.PrimaryFileName?.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) == true
            || request.PrimaryFilePath?.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) == true
            ? true
            : null;

        if (request.PrimaryStream is not null)
        {
            await foreach (ImportedTableRow row in SqlDumpReader.ReadRowsAsync(request.PrimaryStream, dialect, isGzip, request.MaxDecompressedBytes, cancellationToken).ConfigureAwait(false))
            {
                accumulator.IngestRow(row);
            }

            return;
        }

        if (string.IsNullOrWhiteSpace(request.PrimaryFilePath))
        {
            throw new ArgumentException("Either PrimaryStream or PrimaryFilePath must be supplied for SQL dump import.", nameof(request));
        }

        FileStream fileStream = new(request.PrimaryFilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        await using (fileStream.ConfigureAwait(false))
        {
            await foreach (ImportedTableRow row in SqlDumpReader.ReadRowsAsync(fileStream, dialect, isGzip, request.MaxDecompressedBytes, cancellationToken).ConfigureAwait(false))
            {
                accumulator.IngestRow(row);
            }
        }
    }

    /// <summary>
    /// Reads rows from a SQLite database file or stream via <see cref="ILiveDatabaseDatastoreReader"/>.
    /// </summary>
    /// <param name="request">The migration request.</param>
    /// <param name="accumulator">Target state accumulator.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    private async ValueTask ReadSqliteInputAsync(
        BotMigrationRequest request,
        ImportAccumulator accumulator,
        CancellationToken cancellationToken)
    {
        if (liveDatabaseReader is null)
        {
            throw new InvalidOperationException("SQLite datastore imports require ILiveDatabaseDatastoreReader to be registered.");
        }

        IAsyncEnumerable<ImportedTableRow> rows = request.PrimaryStream is not null
            ? liveDatabaseReader.ReadSqliteStreamAsync(request.PrimaryStream, cancellationToken: cancellationToken)
            : !string.IsNullOrWhiteSpace(request.PrimaryFilePath)
                ? liveDatabaseReader.ReadSqliteFileAsync(request.PrimaryFilePath, cancellationToken: cancellationToken)
                : throw new ArgumentException("Either PrimaryStream or PrimaryFilePath must be supplied for SQLite import.", nameof(request));
        await foreach (ImportedTableRow row in rows.ConfigureAwait(false))
        {
            accumulator.IngestRow(row);
        }
    }

    /// <summary>
    /// Reads rows from a live MySQL/MariaDB or PostgreSQL server via <see cref="ILiveDatabaseDatastoreReader"/>.
    /// </summary>
    /// <param name="request">The migration request.</param>
    /// <param name="kind">Database engine kind.</param>
    /// <param name="accumulator">Target state accumulator.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    private async ValueTask ReadLiveDatabaseInputAsync(
        BotMigrationRequest request,
        LiveDatabaseKind kind,
        ImportAccumulator accumulator,
        CancellationToken cancellationToken)
    {
        if (liveDatabaseReader is null)
        {
            throw new InvalidOperationException("Live database imports require ILiveDatabaseDatastoreReader to be registered.");
        }

        if (string.IsNullOrWhiteSpace(request.ConnectionString))
        {
            throw new ArgumentException("ConnectionString must be supplied for live database imports.", nameof(request));
        }

        await foreach (ImportedTableRow row in liveDatabaseReader.ReadTablesAsync(kind, request.ConnectionString, cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            accumulator.IngestRow(row);
        }
    }

    /// <summary>
    /// Reads PhantomBot <c>exportpoints</c> or <c>createcmdlist</c> CSV export rows.
    /// </summary>
    /// <param name="request">The migration request.</param>
    /// <param name="accumulator">Target state accumulator.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    private static async ValueTask ReadCsvInputAsync(
        BotMigrationRequest request,
        ImportAccumulator accumulator,
        CancellationToken cancellationToken)
    {
        if (request.PrimaryStream is not null)
        {
            await foreach (IReadOnlyDictionary<string, string?> csvRow in PhantomBotCsvReader.ReadRowsAsync(request.PrimaryStream, cancellationToken).ConfigureAwait(false))
            {
                accumulator.IngestCsvRow(csvRow);
            }

            return;
        }

        if (string.IsNullOrWhiteSpace(request.PrimaryFilePath))
        {
            throw new ArgumentException("Either PrimaryStream or PrimaryFilePath must be supplied for CSV import.", nameof(request));
        }

        FileStream fileStream = new(request.PrimaryFilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        await using (fileStream.ConfigureAwait(false))
        {
            await foreach (IReadOnlyDictionary<string, string?> csvRow in PhantomBotCsvReader.ReadRowsAsync(fileStream, cancellationToken).ConfigureAwait(false))
            {
                accumulator.IngestCsvRow(csvRow);
            }
        }
    }

    /// <summary>
    /// Reads uploaded <c>./addons/*.txt</c> virtual files into <c>files</c> workspace key-value entries
    /// compatible with both <c>{kv_get "files" "default" "&lt;name&gt;"}</c> and <c>{kv_rand "files" "&lt;name&gt;"}</c>.
    /// </summary>
    /// <param name="additionalFiles">Uploaded secondary files.</param>
    /// <param name="maxBytes">Per-file byte limit.</param>
    /// <param name="accumulator">Target state accumulator.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    private static async ValueTask ReadAdditionalTextFilesAsync(
        IReadOnlyList<BotMigrationFileInput> additionalFiles,
        long maxBytes,
        ImportAccumulator accumulator,
        CancellationToken cancellationToken)
    {
        foreach (BotMigrationFileInput file in additionalFiles)
        {
            string rawPath = file.RelativePath ?? file.FileName;
            if (!rawPath.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string normalizedName = Path.GetFileName(rawPath.Replace('\\', '/'));
            if (string.IsNullOrWhiteSpace(normalizedName))
            {
                continue;
            }

            BoundedDecompressionStream bounded = new(file.Content, maxBytes, leaveOpen: true);
            await using (bounded.ConfigureAwait(false))
            {
                using StreamReader reader = new(bounded, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 8192, leaveOpen: true);
                string fullText = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);

                accumulator.AddVirtualFile(normalizedName, fullText);
            }
        }
    }

    /// <summary>
    /// Normalizes a command trigger to trimmed lowercase without a leading <c>!</c>.
    /// </summary>
    /// <param name="raw">Raw trigger string.</param>
    /// <returns>Normalized trigger string.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Command triggers are canonically lowercase.")]
    private static string NormalizeTrigger(string? raw) =>
        string.IsNullOrWhiteSpace(raw)
            ? string.Empty
            : raw.Trim().TrimStart('!').ToLowerInvariant();

    /// <summary>
    /// Builds a valid lowercase secret name matching <c>^[a-z0-9_.-]{1,128}$</c> for a PhantomBot command token.
    /// </summary>
    /// <param name="commandTrigger">The command trigger name.</param>
    /// <returns>The normalized lowercase secret name ending in <c>_token</c>.</returns>
    private static string BuildSecretName(string commandTrigger)
    {
        string normalized = NormalizeTrigger(commandTrigger);
        string sanitized = InvalidSecretCharsRegex().Replace(normalized, "_").Trim('_', '.', '-');
        if (string.IsNullOrWhiteSpace(sanitized))
        {
            sanitized = "command";
        }

        const string suffix = "_token";
        if (sanitized.Length + suffix.Length > 128)
        {
            sanitized = sanitized[..(128 - suffix.Length)].TrimEnd('_', '.', '-');
        }

        return string.Concat(sanitized, suffix);
    }

    /// <summary>
    /// Maps a PhantomBot numeric permission group (<c>0..7</c>) to StreamActions <see cref="PlatformUserDesignations"/>.
    /// </summary>
    /// <param name="groupId">PhantomBot permission group identifier.</param>
    /// <returns>Corresponding <see cref="PlatformUserDesignations"/> value.</returns>
    private static PlatformUserDesignations MapPhantomBotGroup(int groupId) => groupId switch
    {
        0 => PlatformUserDesignations.Broadcaster,
        1 => PlatformUserDesignations.Broadcaster | PlatformUserDesignations.Moderator,
        2 => PlatformUserDesignations.Moderator,
        3 => PlatformUserDesignations.Subscriber,
        4 => PlatformUserDesignations.Regular,
        5 => PlatformUserDesignations.Vip,
        6 => PlatformUserDesignations.Regular,
        _ => PlatformUserDesignations.Everyone,
    };

    /// <summary>
    /// Returns <see langword="true"/> if <paramref name="tableName"/> represents a sensitive auth or panel table that must be skipped.
    /// </summary>
    /// <param name="tableName">Unquoted table name.</param>
    /// <returns><see langword="true"/> when sensitive; otherwise, <see langword="false"/>.</returns>
    private static bool IsSensitiveTable(string tableName)
    {
        if (string.Equals(tableName, "phantombot_commandtoken", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (_sensitiveExactTables.Contains(tableName))
        {
            return true;
        }

        foreach (string keyword in _sensitiveTableKeywords)
        {
            if (tableName.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Extracts validated hostnames from HTTP/HTTPS URLs appearing in <paramref name="template"/>.
    /// </summary>
    /// <param name="template">Converted template text.</param>
    /// <returns>Deduplicated normalized host patterns.</returns>
    private static List<string> ExtractValidatedHosts(string template)
    {
        List<string> hosts = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(template))
        {
            return hosts;
        }

        foreach (Match match in UrlHostRegex().Matches(template))
        {
            string rawHost = match.Groups["host"].Value.Trim();
            int portIndex = rawHost.IndexOf(':', StringComparison.Ordinal);
            if (portIndex > 0)
            {
                rawHost = rawHost[..portIndex];
            }

            try
            {
                string validated = HostPatternMatcher.NormalizeAndValidatePattern(rawHost);
                if (seen.Add(validated))
                {
                    hosts.Add(validated);
                }
            }
            catch (ArgumentException)
            {
                // Skip non-literal/templated host tokens that cannot be validated statically.
            }
        }

        return hosts;
    }

    /// <summary>
    /// Rewrites any <c>$secret.&lt;NAME&gt;</c> placeholder inside <paramref name="template"/> to lowercase
    /// matching <c>^[a-z0-9_.-]{1,128}$</c>.
    /// </summary>
    /// <param name="template">Converted command template.</param>
    /// <param name="commandSecretName">Optional canonical lowercase secret name for this command's token.</param>
    /// <returns>The template with normalized lowercase secret references.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Secret names must be lowercase matching ^[a-z0-9_.-]{1,128}$.")]
    private static string NormalizeSecretReferencesInTemplate(string template, string? commandSecretName) =>
        string.IsNullOrEmpty(template) || !template.Contains("$secret.", StringComparison.Ordinal)
            ? template
            : SecretReferenceRegex().Replace(template, match =>
            {
                string rawName = match.Groups["name"].Value;
                string lower = rawName.ToLowerInvariant();
                return commandSecretName is not null && lower.EndsWith("_token", StringComparison.Ordinal)
                    ? string.Concat("$secret.", commandSecretName)
                    : string.Concat("$secret.", lower);
            });

    /// <summary>
    /// Mutable per-preview accumulator aggregating PhantomBot table rows before building the immutable <see cref="BotMigrationPlan"/>.
    /// </summary>
    /// <param name="platformId">Default normalized platform identifier.</param>
    private sealed class ImportAccumulator(string platformId)
    {
        /// <summary>Raw command templates keyed by normalized trigger.</summary>
        private readonly Dictionary<string, string> _commands = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Aliases mapped to their target primary trigger.</summary>
        private readonly Dictionary<string, string> _aliases = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Parsed cooldown values keyed by normalized trigger.</summary>
        private readonly Dictionary<string, (int GlobalSeconds, int UserSeconds)> _cooldowns = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Command permission designations keyed by normalized trigger.</summary>
        private readonly Dictionary<string, PlatformUserDesignations> _permissions = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Command point costs keyed by normalized trigger.</summary>
        private readonly Dictionary<string, long> _prices = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Command point rewards keyed by normalized trigger.</summary>
        private readonly Dictionary<string, long> _payouts = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Plaintext command tokens keyed by normalized trigger.</summary>
        private readonly Dictionary<string, string> _commandTokens = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Per-game death counters keyed by category name.</summary>
        private readonly Dictionary<string, long> _deathCounters = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Viewer loyalty balances merged by lowercase login.</summary>
        private readonly Dictionary<string, ViewerBuilder> _viewers = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Parsed quotes keyed by order/number.</summary>
        private readonly List<ImportedQuotePlan> _quotes = [];

        /// <summary>Parsed loyalty rank tiers keyed by minimum level.</summary>
        private readonly Dictionary<int, ImportedRankTierPlan> _ranks = [];

        /// <summary>Raw notice messages in discovery order.</summary>
        private readonly List<(string Key, string Message)> _notices = [];

        /// <summary>Notice interval in seconds (default 600).</summary>
        private int _noticeIntervalSeconds = 600;

        /// <summary>Notice minimum chat line threshold (default 25).</summary>
        private int _noticeMinChatLines = 25;

        /// <summary>Whether notices are enabled by default.</summary>
        private bool _noticesEnabled = true;

        /// <summary>Custom table and virtual file KV entries.</summary>
        private readonly List<ImportedKeyValuePlan> _keyValues = [];

        /// <summary>Preview diagnostics accumulated across rows.</summary>
        private readonly List<BotMigrationDiagnostic> _diagnostics = [];

        /// <summary>Sensitive tables recorded as skipped.</summary>
        private readonly HashSet<string> _skippedTables = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Running row counter for generating deterministic fallback keys.</summary>
        private int _rowCounter;

        /// <summary>
        /// Mutable accumulator entry for viewer points and watch time.
        /// </summary>
        /// <param name="Login">Normalized lowercase login.</param>
        private sealed class ViewerBuilder(string Login)
        {
            /// <summary>Gets the normalized lowercase login.</summary>
            public string Login { get; } = Login;

            /// <summary>Gets or sets the best observed display name.</summary>
            public string DisplayName { get; set; } = Login;

            /// <summary>Gets or sets imported loyalty points.</summary>
            public long? Points { get; set; }

            /// <summary>Gets or sets imported watch time in seconds.</summary>
            public long? WatchTimeSeconds { get; set; }
        }

        /// <summary>
        /// Routes a single database or SQL dump row into the matching PhantomBot entity bucket.
        /// </summary>
        /// <param name="row">The streamed table row.</param>
        [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Table name routing normalizes to canonical lowercase.")]
        public void IngestRow(ImportedTableRow row)
        {
            this._rowCounter++;
            string tableName = row.TableName.Trim();
            if (IsSensitiveTable(tableName))
            {
                if (this._skippedTables.Add(tableName))
                {
                    this._diagnostics.Add(new BotMigrationDiagnostic(
                        MigrationDiagnosticSeverity.Info,
                        BotMigrationDiagnosticCode.SkippedSensitiveTable,
                        $"Skipped sensitive table '{tableName}' during PhantomBot migration.",
                        SourceKey: tableName));
                }

                return;
            }

            string lowerTable = tableName.ToLowerInvariant();
            string? section = GetValue(row.Values, "section");
            string? variable = GetValue(row.Values, "variable");
            string? value = GetValue(row.Values, "value");

            switch (lowerTable)
            {
                case "phantombot_command":
                    if (!string.IsNullOrWhiteSpace(variable) && value is not null)
                    {
                        this._commands[NormalizeTrigger(variable)] = value;
                    }

                    break;

                case "phantombot_aliases":
                    if (!string.IsNullOrWhiteSpace(variable) && !string.IsNullOrWhiteSpace(value))
                    {
                        this._aliases[NormalizeTrigger(variable)] = NormalizeTrigger(value);
                    }

                    break;

                case "phantombot_cooldown":
                    this.IngestCooldown(variable, value);
                    break;

                case "phantombot_permcom":
                    if (!string.IsNullOrWhiteSpace(variable)
                        && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int permGroup))
                    {
                        this._permissions[NormalizeTrigger(variable)] = MapPhantomBotGroup(permGroup);
                    }

                    break;

                case "phantombot_pricecom":
                    if (!string.IsNullOrWhiteSpace(variable)
                        && long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long cost))
                    {
                        this._prices[NormalizeTrigger(variable)] = Math.Max(0L, cost);
                    }

                    break;

                case "phantombot_paycom":
                    if (!string.IsNullOrWhiteSpace(variable)
                        && long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long reward))
                    {
                        this._payouts[NormalizeTrigger(variable)] = Math.Max(0L, reward);
                    }

                    break;

                case "phantombot_commandtoken":
                    if (!string.IsNullOrWhiteSpace(variable) && !string.IsNullOrWhiteSpace(value))
                    {
                        this._commandTokens[NormalizeTrigger(variable)] = value;
                    }

                    break;

                case "phantombot_deathctr":
                    if (!string.IsNullOrWhiteSpace(variable)
                        && long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long deaths))
                    {
                        this._deathCounters[variable.Trim()] = Math.Max(0L, deaths);
                    }

                    break;

                case "phantombot_points":
                    if (!string.IsNullOrWhiteSpace(variable)
                        && long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long points))
                    {
                        ViewerBuilder viewer = this.GetOrAddViewer(variable);
                        viewer.Points = Math.Max(0L, points);
                    }

                    break;

                case "phantombot_time":
                    if (!string.IsNullOrWhiteSpace(variable)
                        && long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long seconds))
                    {
                        ViewerBuilder viewer = this.GetOrAddViewer(variable);
                        viewer.WatchTimeSeconds = Math.Max(0L, seconds);
                    }

                    break;

                case "phantombot_quotes":
                    this.IngestQuote(variable, value);
                    break;

                case "phantombot_ranksmapping":
                    this.IngestRankMapping(variable, value);
                    break;

                case "phantombot_ranks":
                    if (!this.TryIngestNumericRank(variable, value) && !string.IsNullOrWhiteSpace(variable) && value is not null)
                    {
                        this.AddKeyValue("ranks", section ?? "default", variable, value);
                    }

                    break;

                case "phantombot_notices":
                    this.IngestNotice(variable, value);
                    break;

                case "phantombot_noticesettings":
                    this.IngestNoticeSetting(variable, value);
                    break;

                default:
                    this.IngestUnknownTableRow(tableName, lowerTable, section, variable, value, row.Values);
                    break;
            }
        }

        /// <summary>
        /// Routes a single CSV export row from <c>exportpoints</c> or <c>createcmdlist</c>.
        /// </summary>
        /// <param name="csvRow">Header-keyed CSV row dictionary.</param>
        public void IngestCsvRow(IReadOnlyDictionary<string, string?> csvRow)
        {
            this._rowCounter++;

            string? username = GetValue(csvRow, "Username") ?? GetValue(csvRow, "User");
            string? pointsText = GetValue(csvRow, "Points");
            string? secondsText = GetValue(csvRow, "Seconds") ?? GetValue(csvRow, "Time");
            if (!string.IsNullOrWhiteSpace(username) && (pointsText is not null || secondsText is not null))
            {
                ViewerBuilder viewer = this.GetOrAddViewer(username);
                if (long.TryParse(pointsText, NumberStyles.Integer, CultureInfo.InvariantCulture, out long points))
                {
                    viewer.Points = Math.Max(0L, points);
                }

                if (long.TryParse(secondsText, NumberStyles.Integer, CultureInfo.InvariantCulture, out long seconds))
                {
                    viewer.WatchTimeSeconds = Math.Max(0L, seconds);
                }

                return;
            }

            string? cmd = GetValue(csvRow, "Command") ?? GetValue(csvRow, "Trigger");
            string? response = GetValue(csvRow, "Response") ?? GetValue(csvRow, "Message");
            if (!string.IsNullOrWhiteSpace(cmd) && response is not null)
            {
                string trigger = NormalizeTrigger(cmd);
                this._commands[trigger] = response;

                string? cooldown = GetValue(csvRow, "Cooldown");
                if (!string.IsNullOrWhiteSpace(cooldown))
                {
                    this.IngestCooldown(trigger, cooldown);
                }

                string? permission = GetValue(csvRow, "Permission") ?? GetValue(csvRow, "Userlevel");
                if (int.TryParse(permission, NumberStyles.Integer, CultureInfo.InvariantCulture, out int permId))
                {
                    this._permissions[trigger] = MapPhantomBotGroup(permId);
                }

                string? price = GetValue(csvRow, "Price") ?? GetValue(csvRow, "Cost");
                if (long.TryParse(price, NumberStyles.Integer, CultureInfo.InvariantCulture, out long cost))
                {
                    this._prices[trigger] = Math.Max(0L, cost);
                }

                string? aliasesRaw = GetValue(csvRow, "Aliases");
                if (!string.IsNullOrWhiteSpace(aliasesRaw))
                {
                    foreach (string rawAlias in aliasesRaw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        string alias = NormalizeTrigger(rawAlias);
                        if (!string.IsNullOrEmpty(alias) && !string.Equals(alias, trigger, StringComparison.OrdinalIgnoreCase))
                        {
                            this._aliases[alias] = trigger;
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Adds an uploaded <c>./addons/*.txt</c> virtual file into the <c>files</c> KV namespace.
        /// </summary>
        /// <param name="fileName">Normalized file name (for example, <c>facts.txt</c>).</param>
        /// <param name="content">Full UTF-8 text content.</param>
        public void AddVirtualFile(string fileName, string content)
        {
            this.AddKeyValue("files", "default", fileName, content);

            string[] lines = content.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
            int lineIndex = 0;
            foreach (string line in lines)
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                this.AddKeyValue("files", fileName, string.Create(CultureInfo.InvariantCulture, $"line_{lineIndex}"), line.Trim());
                lineIndex++;
            }
        }

        /// <summary>
        /// Finalizes all accumulated PhantomBot entities into an immutable <see cref="BotMigrationPlan"/>.
        /// </summary>
        /// <param name="converter">Tag migration converter.</param>
        /// <param name="analyzer">Slash command analyzer.</param>
        /// <param name="format">Resolved input format for the source label.</param>
        /// <returns>The completed <see cref="BotMigrationPlan"/>.</returns>
        public BotMigrationPlan BuildPlan(
            LegacyTagMigrationConverter converter,
            SlashCommandMigrationAnalyzer analyzer,
            BotMigrationInputFormat format)
        {
            Dictionary<string, List<string>> aliasesByPrimary = new(StringComparer.OrdinalIgnoreCase);
            foreach ((string alias, string primary) in this._aliases)
            {
                if (string.Equals(alias, primary, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!aliasesByPrimary.TryGetValue(primary, out List<string>? list))
                {
                    list = [];
                    aliasesByPrimary[primary] = list;
                }

                if (!list.Contains(alias, StringComparer.OrdinalIgnoreCase))
                {
                    list.Add(alias);
                }
            }

            List<ImportedCommandPlan> commandPlans = new(this._commands.Count);
            List<ImportedSecretPlan> secretPlans = [];
            HashSet<string> emittedSecrets = new(StringComparer.OrdinalIgnoreCase);

            foreach ((string trigger, string rawTemplate) in this._commands.OrderBy(static p => p.Key, StringComparer.OrdinalIgnoreCase))
            {
                string itemKey = $"command:{trigger}";
                LegacyCommandMigrationResult tagResult = converter.Convert(new LegacyCommandMigrationRequest(
                    trigger,
                    rawTemplate,
                    LegacyBotSource.PhantomBot,
                    platformId));

                string? commandSecretName = this._commandTokens.TryGetValue(trigger, out string? plaintextToken)
                    ? BuildSecretName(trigger)
                    : null;

                string convertedTemplate = NormalizeSecretReferencesInTemplate(tagResult.ConvertedTemplate, commandSecretName);

                List<BotMigrationDiagnostic> cmdDiagnostics = [];
                foreach (MigrationDiagnostic diag in tagResult.Diagnostics)
                {
                    BotMigrationDiagnostic mappedDiag = new(
                        diag.Severity,
                        BotMigrationDiagnosticCode.LegacyTagNotice,
                        diag.Message,
                        SourceKey: itemKey,
                        SourceFragment: diag.SourceFragment);
                    cmdDiagnostics.Add(mappedDiag);
                    this._diagnostics.Add(mappedDiag);
                }

                if (commandSecretName is not null && plaintextToken is not null && emittedSecrets.Add(commandSecretName))
                {
                    List<string> hostPatterns = [];
                    HashSet<string> seenHosts = new(StringComparer.Ordinal);
                    foreach (DiscoveredSecretReference secretRef in tagResult.DiscoveredSecrets)
                    {
                        foreach (string host in secretRef.AllowedHostPatterns)
                        {
                            try
                            {
                                string normalizedHost = HostPatternMatcher.NormalizeAndValidatePattern(host);
                                if (seenHosts.Add(normalizedHost))
                                {
                                    hostPatterns.Add(normalizedHost);
                                }
                            }
                            catch (ArgumentException)
                            {
                                // Skip invalid host patterns.
                            }
                        }
                    }

                    foreach (string host in ExtractValidatedHosts(convertedTemplate))
                    {
                        if (seenHosts.Add(host))
                        {
                            hostPatterns.Add(host);
                        }
                    }

                    if (!convertedTemplate.Contains($"$secret.{commandSecretName}", StringComparison.OrdinalIgnoreCase))
                    {
                        BotMigrationDiagnostic attachedDiag = new(
                            MigrationDiagnosticSeverity.Info,
                            BotMigrationDiagnosticCode.SecretAttachedWithoutPlaceholder,
                            $"Imported command token for '!{trigger}' as '$secret.{commandSecretName}' without an inline token placeholder in the command template.",
                            SourceKey: $"secret:{commandSecretName}");
                        cmdDiagnostics.Add(attachedDiag);
                        this._diagnostics.Add(attachedDiag);
                    }

                    if (hostPatterns.Count == 0)
                    {
                        BotMigrationDiagnostic pendingDiag = new(
                            MigrationDiagnosticSeverity.Warning,
                            BotMigrationDiagnosticCode.SecretHostAllowlistPending,
                            $"Secret '$secret.{commandSecretName}' has no discovered allowed host patterns. Specify host patterns before committing.",
                            SourceKey: $"secret:{commandSecretName}");
                        cmdDiagnostics.Add(pendingDiag);
                        this._diagnostics.Add(pendingDiag);
                    }

                    secretPlans.Add(new ImportedSecretPlan(
                        ItemKey: $"secret:{commandSecretName}",
                        SecretName: commandSecretName,
                        PlaintextValue: plaintextToken,
                        AllowedHostPatterns: hostPatterns.AsReadOnly(),
                        SourceCommandTrigger: trigger));
                }

                SlashCommandAnalysisResult slashResult = analyzer.Analyze(convertedTemplate, platformId, itemKey);
                bool promoteToActionBlock = slashResult.IsPrivileged;
                PlatformUserDesignations requiredDesignations = this._permissions.TryGetValue(trigger, out PlatformUserDesignations mappedPerm)
                    ? mappedPerm
                    : PlatformUserDesignations.Everyone;

                if (slashResult.IsPrivileged && slashResult.Diagnostic is not null)
                {
                    cmdDiagnostics.Add(slashResult.Diagnostic);
                    this._diagnostics.Add(slashResult.Diagnostic);

                    if (slashResult.BroadcasterOnly)
                    {
                        requiredDesignations = PlatformUserDesignations.Broadcaster;
                    }
                }

                IReadOnlyList<ActionBlock>? promotedBlocks = slashResult.IsPrivileged && slashResult.PlatformActionBlock is not null
                    ? [slashResult.PlatformActionBlock]
                    : null;

                (int globalCooldown, int userCooldown) = this._cooldowns.TryGetValue(trigger, out (int GlobalSeconds, int UserSeconds) cd)
                    ? cd
                    : (0, 0);

                long cost = this._prices.GetValueOrDefault(trigger, 0L);
                long reward = this._payouts.GetValueOrDefault(trigger, 0L);
                IReadOnlyList<string> aliases = aliasesByPrimary.TryGetValue(trigger, out List<string>? foundAliases)
                    ? foundAliases.AsReadOnly()
                    : [];

                commandPlans.Add(new ImportedCommandPlan(
                    ItemKey: itemKey,
                    Trigger: trigger,
                    ResponseTemplate: convertedTemplate,
                    Aliases: aliases,
                    GlobalCooldownSeconds: globalCooldown,
                    UserCooldownSeconds: userCooldown,
                    CostPoints: cost,
                    RewardPoints: reward,
                    RequiredDesignations: requiredDesignations,
                    IsEnabled: true,
                    LockModeratorEdits: tagResult.LockModeratorEdits,
                    StreamStatusRequirement: tagResult.StreamStatusRequirement,
                    AllowedUsers: tagResult.AllowedUsers.Count > 0 ? tagResult.AllowedUsers : null,
                    AllowedGames: tagResult.AllowedGames.Count > 0 ? tagResult.AllowedGames : null,
                    MinRequiredArgs: tagResult.MinRequiredArgs,
                    PromoteToActionBlock: promoteToActionBlock,
                    RequiredActionPermissionKey: slashResult.RequiredPermissionKey,
                    BroadcasterOnly: slashResult.BroadcasterOnly,
                    PromotedActionBlocks: promotedBlocks,
                    Diagnostics: cmdDiagnostics.Count > 0 ? cmdDiagnostics.AsReadOnly() : null,
                    OriginalTemplate: rawTemplate));
            }

            // Include orphan command tokens that have no matching phantombot_command row.
            foreach ((string trigger, string token) in this._commandTokens.OrderBy(static p => p.Key, StringComparer.OrdinalIgnoreCase))
            {
                string secretName = BuildSecretName(trigger);
                if (!emittedSecrets.Add(secretName))
                {
                    continue;
                }

                this._diagnostics.Add(new BotMigrationDiagnostic(
                    MigrationDiagnosticSeverity.Warning,
                    BotMigrationDiagnosticCode.SecretHostAllowlistPending,
                    $"Secret '$secret.{secretName}' was imported without a matching command template; specify allowed host patterns before committing.",
                    SourceKey: $"secret:{secretName}"));

                secretPlans.Add(new ImportedSecretPlan(
                    ItemKey: $"secret:{secretName}",
                    SecretName: secretName,
                    PlaintextValue: token,
                    AllowedHostPatterns: [],
                    SourceCommandTrigger: trigger));
            }

            List<ImportedTimerPlan> timerPlans = new(this._notices.Count);
            for (int i = 0; i < this._notices.Count; i++)
            {
                (string key, string rawMessage) = this._notices[i];
                string itemKey = $"timer:phantombot:{key}";
                LegacyCommandMigrationResult converted = converter.Convert(new LegacyCommandMigrationRequest(
                    $"notice_{i}",
                    rawMessage,
                    LegacyBotSource.PhantomBot,
                    platformId));

                SlashCommandAnalysisResult slashResult = analyzer.Analyze(converted.ConvertedTemplate, platformId, itemKey);
                if (slashResult.IsPrivileged && slashResult.Diagnostic is not null)
                {
                    this._diagnostics.Add(slashResult.Diagnostic);
                }

                timerPlans.Add(new ImportedTimerPlan(
                    ItemKey: itemKey,
                    PoolName: "PhantomBot Notices",
                    MessageTemplate: converted.ConvertedTemplate,
                    IntervalSeconds: Math.Max(10, this._noticeIntervalSeconds),
                    MinChatLinesThreshold: Math.Max(0, this._noticeMinChatLines),
                    IsEnabled: this._noticesEnabled,
                    OriginalTemplate: rawMessage));
            }

            List<ImportedCounterPlan> counterPlans =
            [
                .. this._deathCounters
                    .OrderBy(static p => p.Key, StringComparer.OrdinalIgnoreCase)
                    .Select(static p => new ImportedCounterPlan(
                        ItemKey: $"counter:deaths:PerGame:{p.Key}",
                        CounterName: "deaths",
                        Value: p.Value,
                        ScopeMode: CounterScopeMode.PerGame,
                        GameCategory: p.Key)),
            ];

            List<ImportedViewerProfilePlan> viewerPlans =
            [
                .. this._viewers.Values
                    .OrderBy(static v => v.Login, StringComparer.Ordinal)
                    .Select(v => new ImportedViewerProfilePlan(
                        ItemKey: $"viewer:{platformId}:{v.Login}",
                        PlatformId: platformId,
                        PlatformUserId: v.Login,
                        Login: v.Login,
                        DisplayName: v.DisplayName,
                        Points: v.Points,
                        WatchTimeSeconds: v.WatchTimeSeconds)),
            ];

            List<ImportedRankTierPlan> rankPlans = [.. this._ranks.Values.OrderBy(static r => r.MinLevel)];

            return new BotMigrationPlan(
                Source: LegacyBotSource.PhantomBot,
                SourceLabel: $"PhantomBot ({format})",
                Commands: commandPlans.AsReadOnly(),
                Timers: timerPlans.AsReadOnly(),
                Counters: counterPlans.AsReadOnly(),
                Quotes: this._quotes.AsReadOnly(),
                Secrets: secretPlans.AsReadOnly(),
                Viewers: viewerPlans.AsReadOnly(),
                Ranks: rankPlans.AsReadOnly(),
                KeyValues: this._keyValues.AsReadOnly(),
                ActionBlocks: [],
                Diagnostics: this._diagnostics.AsReadOnly(),
                SkippedTables: [.. this._skippedTables.OrderBy(static s => s, StringComparer.OrdinalIgnoreCase)]);
        }

        /// <summary>
        /// Parses a PhantomBot cooldown row (numeric seconds or JSON object).
        /// </summary>
        /// <param name="variable">Command trigger name.</param>
        /// <param name="value">Raw cooldown value.</param>
        private void IngestCooldown(string? variable, string? value)
        {
            if (string.IsNullOrWhiteSpace(variable) || string.IsNullOrWhiteSpace(value))
            {
                return;
            }

            string trigger = NormalizeTrigger(variable);
            string trimmed = value.Trim();

            if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out int numericSeconds))
            {
                this._cooldowns[trigger] = (Math.Max(0, numericSeconds), 0);
                return;
            }

            if (!trimmed.StartsWith('{'))
            {
                return;
            }

            try
            {
                using JsonDocument doc = JsonDocument.Parse(trimmed);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    return;
                }

                int globalSec = 0;
                int userSec = 0;

                if (TryGetIntProperty(doc.RootElement, "globalSec", out int explicitGlobal))
                {
                    globalSec = Math.Max(0, explicitGlobal);
                }

                if (TryGetIntProperty(doc.RootElement, "userSec", out int explicitUser))
                {
                    userSec = Math.Max(0, explicitUser);
                }

                if (TryGetIntProperty(doc.RootElement, "seconds", out int seconds))
                {
                    bool isGlobal = true;
                    if (TryGetBoolProperty(doc.RootElement, "isGlobal", out bool parsedIsGlobal))
                    {
                        isGlobal = parsedIsGlobal;
                    }
                    else if (TryGetBoolProperty(doc.RootElement, "global", out bool parsedGlobal))
                    {
                        isGlobal = parsedGlobal;
                    }

                    if (isGlobal)
                    {
                        globalSec = Math.Max(0, seconds);
                    }
                    else
                    {
                        userSec = Math.Max(0, seconds);
                    }
                }

                this._cooldowns[trigger] = (globalSec, userSec);
            }
            catch (JsonException)
            {
                this._diagnostics.Add(new BotMigrationDiagnostic(
                    MigrationDiagnosticSeverity.Warning,
                    BotMigrationDiagnosticCode.MalformedRow,
                    $"Could not parse PhantomBot cooldown JSON for command '!{trigger}'.",
                    SourceKey: $"command:{trigger}",
                    SourceFragment: trimmed));
            }
        }

        /// <summary>
        /// Parses a PhantomBot quote row (JSON array <c>["author","text",timestampMs,"game"]</c> or plain text).
        /// </summary>
        /// <param name="variable">Quote identifier or number.</param>
        /// <param name="value">Raw quote payload.</param>
        private void IngestQuote(string? variable, string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return;
            }

            int? quoteNumber = int.TryParse(variable, NumberStyles.Integer, CultureInfo.InvariantCulture, out int num)
                ? num
                : null;
            string itemKey = $"quote:{variable ?? string.Create(CultureInfo.InvariantCulture, $"{this._rowCounter}")}";
            string trimmed = value.Trim();

            if (trimmed.StartsWith('['))
            {
                try
                {
                    using JsonDocument doc = JsonDocument.Parse(trimmed);
                    if (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() >= 2)
                    {
                        string author = doc.RootElement[0].ValueKind == JsonValueKind.String
                            ? doc.RootElement[0].GetString() ?? "Unknown"
                            : doc.RootElement[0].ToString();
                        string text = doc.RootElement[1].ValueKind == JsonValueKind.String
                            ? doc.RootElement[1].GetString() ?? string.Empty
                            : doc.RootElement[1].ToString();
                        DateTimeOffset? createdAt = null;
                        if (doc.RootElement.GetArrayLength() >= 3
                            && doc.RootElement[2].TryGetInt64(out long timestamp))
                        {
                            createdAt = timestamp > 10_000_000_000L
                                ? DateTimeOffset.FromUnixTimeMilliseconds(timestamp)
                                : DateTimeOffset.FromUnixTimeSeconds(timestamp);
                        }

                        string? game = doc.RootElement.GetArrayLength() >= 4
                            && doc.RootElement[3].ValueKind == JsonValueKind.String
                            ? doc.RootElement[3].GetString()
                            : null;

                        if (!string.IsNullOrWhiteSpace(text))
                        {
                            this._quotes.Add(new ImportedQuotePlan(
                                itemKey,
                                text,
                                string.IsNullOrWhiteSpace(author) ? "Unknown" : author,
                                string.IsNullOrWhiteSpace(game) ? null : game,
                                createdAt,
                                quoteNumber));
                        }

                        return;
                    }
                }
                catch (JsonException)
                {
                    // Fall through to plain-text quote fallback.
                }
            }

            this._quotes.Add(new ImportedQuotePlan(itemKey, trimmed, "Unknown", OriginalQuoteNumber: quoteNumber));
        }

        /// <summary>
        /// Parses a <c>phantombot_ranksMapping</c> row mapping hours watched to a rank title.
        /// </summary>
        /// <param name="variable">Hours threshold or rank title.</param>
        /// <param name="value">Rank title or hours threshold.</param>
        private void IngestRankMapping(string? variable, string? value)
        {
            if (string.IsNullOrWhiteSpace(variable) || string.IsNullOrWhiteSpace(value))
            {
                return;
            }

            if (int.TryParse(variable, NumberStyles.Integer, CultureInfo.InvariantCulture, out int hours))
            {
                int level = Math.Max(0, hours);
                this._ranks[level] = new ImportedRankTierPlan(
                    $"rank:{level}:{value.Trim()}",
                    level,
                    value.Trim(),
                    level * 3600L);
            }
            else if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int altHours))
            {
                int level = Math.Max(0, altHours);
                this._ranks[level] = new ImportedRankTierPlan(
                    $"rank:{level}:{variable.Trim()}",
                    level,
                    variable.Trim(),
                    level * 3600L);
            }
        }

        /// <summary>
        /// Attempts to parse a <c>phantombot_ranks</c> row as a numeric rank tier mapping.
        /// </summary>
        /// <param name="variable">Key field.</param>
        /// <param name="value">Value field.</param>
        /// <returns><see langword="true"/> if parsed as a numeric rank mapping; otherwise, <see langword="false"/>.</returns>
        private bool TryIngestNumericRank(string? variable, string? value)
        {
            if (!string.IsNullOrWhiteSpace(variable)
                && !string.IsNullOrWhiteSpace(value)
                && int.TryParse(variable, NumberStyles.Integer, CultureInfo.InvariantCulture, out int hours))
            {
                int level = Math.Max(0, hours);
                this._ranks[level] = new ImportedRankTierPlan(
                    $"rank:{level}:{value.Trim()}",
                    level,
                    value.Trim(),
                    level * 3600L);
                return true;
            }

            return false;
        }

        /// <summary>
        /// Parses a <c>phantombot_notices</c> row as either a timer setting or a notice message.
        /// </summary>
        /// <param name="variable">Notice key name.</param>
        /// <param name="value">Notice message or setting value.</param>
        private void IngestNotice(string? variable, string? value)
        {
            if (string.IsNullOrWhiteSpace(variable) || value is null)
            {
                return;
            }

            if (this.TryApplyNoticeSetting(variable, value))
            {
                return;
            }

            if (!string.IsNullOrWhiteSpace(value))
            {
                this._notices.Add((variable.Trim(), value));
            }
        }

        /// <summary>
        /// Applies a <c>phantombot_noticeSettings</c> configuration row.
        /// </summary>
        /// <param name="variable">Setting name.</param>
        /// <param name="value">Setting value.</param>
        private void IngestNoticeSetting(string? variable, string? value)
        {
            if (!string.IsNullOrWhiteSpace(variable) && value is not null)
            {
                _ = this.TryApplyNoticeSetting(variable, value);
            }
        }

        /// <summary>
        /// Attempts to interpret <paramref name="variable"/> as a PhantomBot notice setting.
        /// </summary>
        /// <param name="variable">Setting key.</param>
        /// <param name="value">Setting value.</param>
        /// <returns><see langword="true"/> if handled as a setting; otherwise, <see langword="false"/>.</returns>
        private bool TryApplyNoticeSetting(string variable, string value)
        {
            if (string.Equals(variable, "timer", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int minutes))
            {
                this._noticeIntervalSeconds = Math.Max(10, minutes * 60);
                return true;
            }

            if (string.Equals(variable, "reqmessages", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int reqMessages))
            {
                this._noticeMinChatLines = Math.Max(0, reqMessages);
                return true;
            }

            if (string.Equals(variable, "enabled", StringComparison.OrdinalIgnoreCase)
                && bool.TryParse(value, out bool enabled))
            {
                this._noticesEnabled = enabled;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Preserves rows from unknown <c>phantombot_*</c> or unrecognized <c>phantombot2_*</c> tables in key-value plans.
        /// </summary>
        /// <param name="tableName">Original unquoted table name.</param>
        /// <param name="lowerTable">Lowercase table name.</param>
        /// <param name="section">Optional <c>section</c> column value.</param>
        /// <param name="variable">Optional <c>variable</c> column value.</param>
        /// <param name="value">Optional <c>value</c> column value.</param>
        /// <param name="allColumns">All row columns for relational <c>phantombot2_*</c> fallback serialization.</param>
        private void IngestUnknownTableRow(
            string tableName,
            string lowerTable,
            string? section,
            string? variable,
            string? value,
            IReadOnlyDictionary<string, string?> allColumns)
        {
            if (lowerTable.StartsWith(_classicPrefix, StringComparison.Ordinal))
            {
                string customTable = lowerTable[_classicPrefix.Length..];
                if (string.IsNullOrWhiteSpace(customTable))
                {
                    return;
                }

                string kvKey = variable ?? string.Create(CultureInfo.InvariantCulture, $"row_{this._rowCounter}");
                this.AddKeyValue(customTable, section ?? "default", kvKey, value ?? string.Empty);
                return;
            }

            if (lowerTable.StartsWith(_v2Prefix, StringComparison.Ordinal))
            {
                string kvKey = variable
                    ?? GetValue(allColumns, "id")
                    ?? GetValue(allColumns, "name")
                    ?? string.Create(CultureInfo.InvariantCulture, $"row_{this._rowCounter}");
                string kvValue = value ?? JsonSerializer.Serialize(allColumns);
                this.AddKeyValue(tableName, section ?? "default", kvKey, kvValue);
            }
        }

        /// <summary>
        /// Appends a single <see cref="ImportedKeyValuePlan"/> item.
        /// </summary>
        /// <param name="table">Logical table name.</param>
        /// <param name="section">Logical section name.</param>
        /// <param name="variable">Variable key.</param>
        /// <param name="value">Serialized value.</param>
        private void AddKeyValue(string table, string section, string variable, string value) =>
            this._keyValues.Add(new ImportedKeyValuePlan(
                ItemKey: $"kv:{table}:{section}:{variable}",
                TableName: table,
                Section: section,
                Variable: variable,
                Value: value));

        /// <summary>
        /// Returns or creates a viewer accumulator keyed by lowercase login.
        /// </summary>
        /// <param name="rawUsername">Raw username from the source table.</param>
        /// <returns>The viewer builder instance.</returns>
        [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Viewer login handles are canonically lowercase.")]
        private ViewerBuilder GetOrAddViewer(string rawUsername)
        {
            string trimmed = rawUsername.Trim();
            string login = trimmed.ToLowerInvariant();
            if (!this._viewers.TryGetValue(login, out ViewerBuilder? builder))
            {
                builder = new ViewerBuilder(login)
                {
                    DisplayName = trimmed,
                };
                this._viewers[login] = builder;
            }
            else if (string.Equals(builder.DisplayName, login, StringComparison.Ordinal) && !string.Equals(trimmed, login, StringComparison.Ordinal))
            {
                builder.DisplayName = trimmed;
            }

            return builder;
        }

        /// <summary>
        /// Reads a column value case-insensitively from a row dictionary.
        /// </summary>
        /// <param name="values">Row dictionary.</param>
        /// <param name="key">Column name.</param>
        /// <returns>Column value, or <see langword="null"/> if absent.</returns>
        private static string? GetValue(IReadOnlyDictionary<string, string?> values, string key) =>
            values.TryGetValue(key, out string? value) ? value : null;

        /// <summary>
        /// Attempts to read an integer property from a JSON object.
        /// </summary>
        /// <param name="obj">JSON object element.</param>
        /// <param name="propertyName">Property name.</param>
        /// <param name="result">Parsed integer value.</param>
        /// <returns><see langword="true"/> if found and parsed; otherwise, <see langword="false"/>.</returns>
        private static bool TryGetIntProperty(JsonElement obj, string propertyName, out int result)
        {
            foreach (JsonProperty prop in obj.EnumerateObject())
            {
                if (string.Equals(prop.Name, propertyName, StringComparison.OrdinalIgnoreCase))
                {
                    if (prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetInt32(out result))
                    {
                        return true;
                    }

                    if (prop.Value.ValueKind == JsonValueKind.String
                        && int.TryParse(prop.Value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out result))
                    {
                        return true;
                    }
                }
            }

            result = 0;
            return false;
        }

        /// <summary>
        /// Attempts to read a boolean property from a JSON object.
        /// </summary>
        /// <param name="obj">JSON object element.</param>
        /// <param name="propertyName">Property name.</param>
        /// <param name="result">Parsed boolean value.</param>
        /// <returns><see langword="true"/> if found and parsed; otherwise, <see langword="false"/>.</returns>
        private static bool TryGetBoolProperty(JsonElement obj, string propertyName, out bool result)
        {
            foreach (JsonProperty prop in obj.EnumerateObject())
            {
                if (string.Equals(prop.Name, propertyName, StringComparison.OrdinalIgnoreCase))
                {
                    if (prop.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    {
                        result = prop.Value.GetBoolean();
                        return true;
                    }

                    if (prop.Value.ValueKind == JsonValueKind.String
                        && bool.TryParse(prop.Value.GetString(), out result))
                    {
                        return true;
                    }
                }
            }

            result = false;
            return false;
        }
    }
}
