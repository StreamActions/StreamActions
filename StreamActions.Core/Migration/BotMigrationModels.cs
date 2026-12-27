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

using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace StreamActions.Core.Migration;

/// <summary>
/// Identifies the input format supplied to a bot migration importer.
/// </summary>
public enum BotMigrationInputFormat
{
    /// <summary>
    /// Automatically detects the format from file name, connection string, or stream header bytes.
    /// </summary>
    Auto = 0,

    /// <summary>
    /// A SQLite database file (<c>.db</c>, <c>.sqlite</c>, or <c>.sqlite3</c>).
    /// </summary>
    SqliteFile = 1,

    /// <summary>
    /// An H2 SQL dump file (<c>.h2.sql.gz</c>, <c>.h2.sql</c>, or H2-formatted <c>.sql</c>).
    /// </summary>
    H2SqlDump = 2,

    /// <summary>
    /// A MySQL or MariaDB SQL dump file (<c>.sql</c> or <c>.sql.gz</c>).
    /// </summary>
    MySqlDump = 3,

    /// <summary>
    /// A PostgreSQL SQL dump file (<c>.sql</c> or <c>.sql.gz</c>).
    /// </summary>
    PostgreSqlDump = 4,

    /// <summary>
    /// A live MySQL or MariaDB database accessed via connection string.
    /// </summary>
    LiveMySql = 5,

    /// <summary>
    /// A live PostgreSQL database accessed via connection string.
    /// </summary>
    LivePostgreSql = 6,

    /// <summary>
    /// A CSV export file such as <c>exportpoints</c> or <c>createcmdlist</c>.
    /// </summary>
    CsvExport = 7,

    /// <summary>
    /// A JSON export file.
    /// </summary>
    JsonFile = 8,

    /// <summary>
    /// An XML export file.
    /// </summary>
    XmlFile = 9,

    /// <summary>
    /// A ZIP archive export bundle.
    /// </summary>
    ZipArchive = 10,

    /// <summary>
    /// A Streamer.bot Base64-encoded GZip JSON export string prefixed with <c>SBAE</c>.
    /// </summary>
    StreamerBotExportString = 11,

    /// <summary>
    /// A Streamlabs Chatbot <c>.acomg</c> JSON export file.
    /// </summary>
    StreamlabsAcomg = 12,

    /// <summary>
    /// A Mix It Up <c>.miu</c> JSON backup file.
    /// </summary>
    MixItUpBackup = 13,
}

/// <summary>
/// Identifies a live relational database engine supported by <see cref="ILiveDatabaseDatastoreReader"/>.
/// </summary>
public enum LiveDatabaseKind
{
    /// <summary>
    /// SQLite database file opened read-only.
    /// </summary>
    Sqlite = 0,

    /// <summary>
    /// MySQL or MariaDB server connection.
    /// </summary>
    MySql = 1,

    /// <summary>
    /// PostgreSQL server connection.
    /// </summary>
    PostgreSql = 2,
}

/// <summary>
/// Defines how conflicts with existing workspace records are resolved during migration commit.
/// </summary>
public enum BotMigrationConflictResolution
{
    /// <summary>
    /// Preserves existing workspace records and skips conflicting imported items.
    /// </summary>
    SkipExisting = 0,

    /// <summary>
    /// Overwrites existing workspace records with the imported values.
    /// </summary>
    OverwriteExisting = 1,
}

/// <summary>
/// Identifies the category of a diagnostic emitted during bot migration preview or commit.
/// </summary>
public enum BotMigrationDiagnosticCode
{
    /// <summary>
    /// A privileged platform slash command was detected in a plain command template and requires explicit permission mapping or Action Block promotion.
    /// </summary>
    PrivilegedSlashCommand = 0,

    /// <summary>
    /// A sensitive authentication, panel user, or session table was intentionally skipped.
    /// </summary>
    SkippedSensitiveTable = 1,

    /// <summary>
    /// An imported secret lacked valid allowed host patterns and was skipped until the operator supplies them.
    /// </summary>
    SecretHostAllowlistPending = 2,

    /// <summary>
    /// A stored command token was imported as a secret even though no inline token placeholder was found in the command template.
    /// </summary>
    SecretAttachedWithoutPlaceholder = 3,

    /// <summary>
    /// A diagnostic forwarded from <see cref="LegacyTagMigrationConverter"/>.
    /// </summary>
    LegacyTagNotice = 4,

    /// <summary>
    /// A source row could not be parsed completely and was skipped or partially imported.
    /// </summary>
    MalformedRow = 5,

    /// <summary>
    /// An imported item or construct has no direct runtime equivalent and was skipped.
    /// </summary>
    UnsupportedItem = 6,

    /// <summary>
    /// An item conflicted with an existing workspace record and was skipped per conflict resolution policy.
    /// </summary>
    ConflictSkipped = 7,

    /// <summary>
    /// An item conflicted with an existing workspace record and overwrote it per conflict resolution policy.
    /// </summary>
    ConflictOverwritten = 8,

    /// <summary>
    /// A required persistence store was not registered in the current host container, so the category was skipped.
    /// </summary>
    StoreUnavailable = 9,

    /// <summary>
    /// An imported item failed validation during preview or commit.
    /// </summary>
    ValidationError = 10,

    /// <summary>
    /// A Streamer.bot action contains an Execute C# Code sub-action that cannot be automatically executed and requires broadcaster review.
    /// </summary>
    StreamerBotCSharpReview = 11,
}

/// <summary>
/// Represents a structured diagnostic message emitted during migration preview or commit.
/// </summary>
/// <param name="Severity">The diagnostic severity.</param>
/// <param name="Code">The categorized diagnostic code.</param>
/// <param name="Message">The human-readable diagnostic message.</param>
/// <param name="SourceKey">Optional plan item key or table name related to the diagnostic.</param>
/// <param name="SourceFragment">Optional source text snippet related to the diagnostic.</param>
public sealed record BotMigrationDiagnostic(
    MigrationDiagnosticSeverity Severity,
    BotMigrationDiagnosticCode Code,
    string Message,
    string? SourceKey = null,
    string? SourceFragment = null);

/// <summary>
/// Represents a secondary uploaded file accompanying a migration request (such as <c>./addons/*.txt</c>).
/// </summary>
/// <param name="FileName">The file name (for example, <c>facts.txt</c>).</param>
/// <param name="Content">A readable stream containing the file content.</param>
/// <param name="RelativePath">Optional relative path supplied by the upload (for example, <c>./addons/facts.txt</c>).</param>
public sealed record BotMigrationFileInput(
    string FileName,
    Stream Content,
    string? RelativePath = null);

/// <summary>
/// Represents a single streamed row read from a SQL dump or live relational database table.
/// </summary>
/// <param name="TableName">The unquoted, schema-stripped table name.</param>
/// <param name="Values">Case-insensitive column-to-value map for the row.</param>
public sealed record ImportedTableRow(
    string TableName,
    IReadOnlyDictionary<string, string?> Values);

/// <summary>
/// Represents an input request to <see cref="IBotMigrationService.PreviewAsync"/> and <see cref="IBotMigrationImporter.PreviewAsync"/>.
/// </summary>
/// <param name="Source">The source bot ecosystem.</param>
/// <param name="InputFormat">The input format, or <see cref="BotMigrationInputFormat.Auto"/> to detect automatically.</param>
/// <param name="PrimaryStream">Optional readable stream for uploaded file imports.</param>
/// <param name="PrimaryFilePath">Optional file path on disk for local file imports.</param>
/// <param name="PrimaryFileName">Optional logical file name used for format detection.</param>
/// <param name="ConnectionString">Optional connection string for live MySQL, MariaDB, or PostgreSQL imports.</param>
/// <param name="DefaultPlatformId">The default target platform identifier for imported commands and viewers.</param>
/// <param name="AdditionalFiles">Optional secondary files such as <c>./addons/*.txt</c> virtual files.</param>
/// <param name="MaxDecompressedBytes">Maximum allowed decompressed byte count for compressed inputs (defaults to 64 MiB).</param>
/// <param name="RawTextPayload">Optional raw text payload supplied directly (such as a Streamer.bot <c>SBAE...</c> export string or pasted JSON).</param>
public sealed record BotMigrationRequest(
    LegacyBotSource Source,
    BotMigrationInputFormat InputFormat = BotMigrationInputFormat.Auto,
    Stream? PrimaryStream = null,
    string? PrimaryFilePath = null,
    string? PrimaryFileName = null,
    string? ConnectionString = null,
    string DefaultPlatformId = "twitch",
    IReadOnlyList<BotMigrationFileInput>? AdditionalFiles = null,
    long MaxDecompressedBytes = 64L * 1024L * 1024L,
    string? RawTextPayload = null)
{
    /// <summary>
    /// Default decompressed byte cap for compressed dump imports (64 MiB).
    /// </summary>
    public const long DefaultMaxDecompressedBytes = 64L * 1024L * 1024L;
}

/// <summary>
/// Represents a planned custom command import item.
/// </summary>
/// <param name="ItemKey">Stable unique key used for per-item exclusions.</param>
/// <param name="Trigger">Normalized lowercase command trigger without leading <c>!</c>.</param>
/// <param name="ResponseTemplate">Converted StreamActions <c>{tag}</c> response template.</param>
/// <param name="Aliases">Normalized command alias triggers.</param>
/// <param name="GlobalCooldownSeconds">Global cooldown duration in seconds.</param>
/// <param name="UserCooldownSeconds">Per-user cooldown duration in seconds.</param>
/// <param name="CostPoints">Loyalty points cost per invocation.</param>
/// <param name="RewardPoints">Loyalty points rewarded per invocation.</param>
/// <param name="RequiredDesignations">Platform designations allowed to execute this command.</param>
/// <param name="IsEnabled">Whether the command starts enabled.</param>
/// <param name="LockModeratorEdits">Whether moderator edits should be locked.</param>
/// <param name="StreamStatusRequirement">Online/offline stream status requirement.</param>
/// <param name="AllowedUsers">Optional explicit allowed users extracted from legacy guard tags.</param>
/// <param name="AllowedGames">Optional game/category restrictions extracted from legacy guard tags.</param>
/// <param name="MinRequiredArgs">Optional minimum argument count extracted from legacy guard tags.</param>
/// <param name="DeliveryMode">Response delivery mode.</param>
/// <param name="TargetScope">Outbound routing scope.</param>
/// <param name="PlatformChannelOverride">Optional target platform channel override.</param>
/// <param name="AllowedPlatforms">Optional platform restriction list.</param>
/// <param name="BoundCounterName">Optional bound counter name.</param>
/// <param name="BoundCounterScopeMode">Optional explicit scope mode for the bound counter.</param>
/// <param name="CounterUsageBehavior">Behavior applied to the bound counter on invocation.</param>
/// <param name="PromoteToActionBlock">Whether this command should be promoted to an Action Block task and profile on commit.</param>
/// <param name="RequiredActionPermissionKey">Optional privileged action permission key required by the promoted Action Block.</param>
/// <param name="BroadcasterOnly">Whether the action is restricted strictly to the broadcaster.</param>
/// <param name="PromotedActionBlocks">Action Block steps created when promoting this command.</param>
/// <param name="Diagnostics">Per-command diagnostics generated during preview.</param>
/// <param name="Metadata">Optional extra key-value metadata preserved on the command.</param>
/// <param name="OriginalTemplate">Optional original pre-conversion template text for side-by-side diff previews.</param>
public sealed record ImportedCommandPlan(
    string ItemKey,
    string Trigger,
    string ResponseTemplate,
    IReadOnlyList<string> Aliases,
    int GlobalCooldownSeconds = 0,
    int UserCooldownSeconds = 0,
    long CostPoints = 0,
    long RewardPoints = 0,
    PlatformUserDesignations RequiredDesignations = PlatformUserDesignations.Everyone,
    bool IsEnabled = true,
    bool LockModeratorEdits = false,
    StreamStatusRequirement StreamStatusRequirement = StreamStatusRequirement.Both,
    IReadOnlyList<string>? AllowedUsers = null,
    IReadOnlyList<string>? AllowedGames = null,
    int? MinRequiredArgs = null,
    CommandDeliveryMode DeliveryMode = CommandDeliveryMode.Chat,
    OutboundTargetScope TargetScope = OutboundTargetScope.OriginPlatform,
    string? PlatformChannelOverride = null,
    IReadOnlyList<string>? AllowedPlatforms = null,
    string? BoundCounterName = null,
    CounterScopeMode? BoundCounterScopeMode = null,
    CounterUsageBehavior CounterUsageBehavior = CounterUsageBehavior.None,
    bool PromoteToActionBlock = false,
    string? RequiredActionPermissionKey = null,
    bool BroadcasterOnly = false,
    IReadOnlyList<ActionBlock>? PromotedActionBlocks = null,
    IReadOnlyList<BotMigrationDiagnostic>? Diagnostics = null,
    IReadOnlyDictionary<string, string>? Metadata = null,
    string? OriginalTemplate = null);

/// <summary>
/// Represents a planned scheduled timer import item.
/// </summary>
/// <param name="ItemKey">Stable unique key used for per-item exclusions.</param>
/// <param name="PoolName">Target timer pool name.</param>
/// <param name="MessageTemplate">Converted timer message template.</param>
/// <param name="IntervalSeconds">Timer interval in seconds.</param>
/// <param name="MinChatLinesThreshold">Minimum chat lines required between firings.</param>
/// <param name="IsEnabled">Whether scheduled timer dispatch starts enabled.</param>
/// <param name="SelectionMode">Timer pool selection mode.</param>
/// <param name="StreamStatusRequirement">Online/offline requirement for timer firing.</param>
/// <param name="GameRestriction">Optional game or category restriction.</param>
/// <param name="CommandTrigger">Optional manual chat command trigger bound to this timer.</param>
/// <param name="OriginalTemplate">Optional original pre-conversion template text for side-by-side diff previews.</param>
public sealed record ImportedTimerPlan(
    string ItemKey,
    string PoolName,
    string MessageTemplate,
    int IntervalSeconds = 600,
    int MinChatLinesThreshold = 25,
    bool IsEnabled = true,
    TimerSelectionMode SelectionMode = TimerSelectionMode.Sequential,
    StreamStatusRequirement StreamStatusRequirement = StreamStatusRequirement.Both,
    string? GameRestriction = null,
    string? CommandTrigger = null,
    string? OriginalTemplate = null);

/// <summary>
/// Represents a planned workspace counter import item.
/// </summary>
/// <param name="ItemKey">Stable unique key used for per-item exclusions.</param>
/// <param name="CounterName">Normalized counter name.</param>
/// <param name="Value">Initial counter value.</param>
/// <param name="ScopeMode">Counter scope mode.</param>
/// <param name="GameCategory">Game or category key for <see cref="CounterScopeMode.PerGame"/> counters.</param>
public sealed record ImportedCounterPlan(
    string ItemKey,
    string CounterName,
    long Value,
    CounterScopeMode ScopeMode = CounterScopeMode.Global,
    string GameCategory = "");

/// <summary>
/// Represents a planned quote import item.
/// </summary>
/// <param name="ItemKey">Stable unique key used for per-item exclusions.</param>
/// <param name="Text">Quote text.</param>
/// <param name="AuthorDisplayName">Author or submitter display name.</param>
/// <param name="GameCategory">Optional game or category associated with the quote.</param>
/// <param name="CreatedAtUtc">Optional UTC creation timestamp.</param>
/// <param name="OriginalQuoteNumber">Optional original quote number from the source bot.</param>
public sealed record ImportedQuotePlan(
    string ItemKey,
    string Text,
    string AuthorDisplayName,
    string? GameCategory = null,
    DateTimeOffset? CreatedAtUtc = null,
    int? OriginalQuoteNumber = null);

/// <summary>
/// Represents a planned encrypted workspace secret import item with redacted string formatting.
/// </summary>
/// <param name="ItemKey">Stable unique key used for per-item exclusions.</param>
/// <param name="SecretName">Normalized lowercase secret name matching <c>^[a-z0-9_.-]{1,128}$</c>.</param>
/// <param name="PlaintextValue">Plaintext secret value to encrypt on commit; redacted in <see cref="ToString"/>.</param>
/// <param name="AllowedHostPatterns">Authorized outbound host patterns extracted from command templates.</param>
/// <param name="SourceCommandTrigger">Optional originating command trigger.</param>
/// <param name="ExpiresAtUtc">Optional UTC expiration timestamp.</param>
public sealed record ImportedSecretPlan(
    string ItemKey,
    string SecretName,
    string PlaintextValue,
    IReadOnlyList<string> AllowedHostPatterns,
    string? SourceCommandTrigger = null,
    DateTimeOffset? ExpiresAtUtc = null)
{
    /// <summary>
    /// Formats record members while redacting <see cref="PlaintextValue"/> so secrets never appear in logs or diagnostics.
    /// </summary>
    /// <param name="builder">The destination string builder.</param>
    /// <returns><see langword="true"/> to indicate members were appended.</returns>
    [SuppressMessage("CodeQuality", "IDE0051:Remove unused private members", Justification = "Invoked by the compiler-synthesized record ToString() method to redact PlaintextValue.")]
    private bool PrintMembers(StringBuilder builder)
    {
        _ = builder.Append("ItemKey = ").Append(this.ItemKey)
            .Append(", SecretName = ").Append(this.SecretName)
            .Append(", PlaintextValue = [REDACTED]")
            .Append(", AllowedHostPatterns = [").Append(string.Join(", ", this.AllowedHostPatterns)).Append(']')
            .Append(", SourceCommandTrigger = ").Append(this.SourceCommandTrigger)
            .Append(", ExpiresAtUtc = ").Append(this.ExpiresAtUtc);
        return true;
    }
}

/// <summary>
/// Represents a planned viewer loyalty profile import item.
/// </summary>
/// <param name="ItemKey">Stable unique key used for per-item exclusions.</param>
/// <param name="PlatformId">Normalized platform identifier.</param>
/// <param name="PlatformUserId">Platform-specific user identifier (falls back to normalized login when unavailable).</param>
/// <param name="Login">Normalized lowercase login handle.</param>
/// <param name="DisplayName">Display name.</param>
/// <param name="Points">Optional loyalty points balance.</param>
/// <param name="WatchTimeSeconds">Optional accumulated watch time in seconds.</param>
/// <param name="Xp">Optional chat XP total.</param>
/// <param name="HasEverFollowed">Whether the viewer has ever followed the channel.</param>
public sealed record ImportedViewerProfilePlan(
    string ItemKey,
    string PlatformId,
    string PlatformUserId,
    string Login,
    string DisplayName,
    long? Points = null,
    long? WatchTimeSeconds = null,
    long? Xp = null,
    bool HasEverFollowed = false);

/// <summary>
/// Represents a planned loyalty rank tier import item.
/// </summary>
/// <param name="ItemKey">Stable unique key used for per-item exclusions.</param>
/// <param name="MinLevel">Minimum XP level required for this rank tier.</param>
/// <param name="Title">Display rank title.</param>
/// <param name="RequiredWatchTimeSeconds">Optional watch-time threshold from the source bot.</param>
/// <param name="GrantedGroupId">Optional custom permission group identifier granted on reaching this tier.</param>
public sealed record ImportedRankTierPlan(
    string ItemKey,
    int MinLevel,
    string Title,
    long? RequiredWatchTimeSeconds = null,
    Guid? GrantedGroupId = null);

/// <summary>
/// Represents a planned workspace key-value store import item.
/// </summary>
/// <param name="ItemKey">Stable unique key used for per-item exclusions.</param>
/// <param name="TableName">Logical table name.</param>
/// <param name="Section">Logical section name.</param>
/// <param name="Variable">Variable key name.</param>
/// <param name="Value">Serialized string value.</param>
public sealed record ImportedKeyValuePlan(
    string ItemKey,
    string TableName,
    string Section,
    string Variable,
    string Value);

/// <summary>
/// Represents a planned Action Block task and profile pair import item.
/// </summary>
/// <param name="ItemKey">Stable unique key used for per-item exclusions.</param>
/// <param name="ProfileName">Workspace-unique profile display name.</param>
/// <param name="TaskName">Workspace-unique task display name.</param>
/// <param name="Trigger">Primary trigger definition for the profile.</param>
/// <param name="Blocks">Ordered Action Block steps for the task.</param>
/// <param name="IsEnabled">Whether the profile and task start enabled.</param>
/// <param name="RequiredPermissionKey">Optional permission key granted to eligible built-in groups.</param>
/// <param name="BroadcasterOnly">Whether the required permission is restricted strictly to the broadcaster group.</param>
/// <param name="Predicates">Optional multi-predicate guard conditions attached to the profile.</param>
/// <param name="RequiresBroadcasterReview">Whether this Action Block requires manual broadcaster review before enabling.</param>
/// <param name="ReviewNotes">Optional notes explaining why broadcaster review is required.</param>
public sealed record ImportedActionBlockPlan(
    string ItemKey,
    string ProfileName,
    string TaskName,
    ProfileTriggerDefinition Trigger,
    IReadOnlyList<ActionBlock> Blocks,
    bool IsEnabled = true,
    string? RequiredPermissionKey = null,
    bool BroadcasterOnly = false,
    ActionBlockConditionGroup? Predicates = null,
    bool RequiresBroadcasterReview = false,
    string? ReviewNotes = null);

/// <summary>
/// Represents the preview output generated by an <see cref="IBotMigrationImporter"/> before committing changes.
/// </summary>
/// <param name="Source">The source bot ecosystem.</param>
/// <param name="SourceLabel">Human-readable description of the imported source format.</param>
/// <param name="Commands">Planned custom command imports.</param>
/// <param name="Timers">Planned scheduled timer imports.</param>
/// <param name="Counters">Planned counter imports.</param>
/// <param name="Quotes">Planned quote imports.</param>
/// <param name="Secrets">Planned secret vault imports.</param>
/// <param name="Viewers">Planned viewer loyalty profile imports.</param>
/// <param name="Ranks">Planned loyalty rank tier imports.</param>
/// <param name="KeyValues">Planned workspace key-value store imports.</param>
/// <param name="ActionBlocks">Planned standalone Action Block task and profile imports.</param>
/// <param name="Diagnostics">Aggregated preview diagnostics.</param>
/// <param name="SkippedTables">Source table names intentionally skipped during preview.</param>
public sealed record BotMigrationPlan(
    LegacyBotSource Source,
    string SourceLabel,
    IReadOnlyList<ImportedCommandPlan> Commands,
    IReadOnlyList<ImportedTimerPlan> Timers,
    IReadOnlyList<ImportedCounterPlan> Counters,
    IReadOnlyList<ImportedQuotePlan> Quotes,
    IReadOnlyList<ImportedSecretPlan> Secrets,
    IReadOnlyList<ImportedViewerProfilePlan> Viewers,
    IReadOnlyList<ImportedRankTierPlan> Ranks,
    IReadOnlyList<ImportedKeyValuePlan> KeyValues,
    IReadOnlyList<ImportedActionBlockPlan> ActionBlocks,
    IReadOnlyList<BotMigrationDiagnostic> Diagnostics,
    IReadOnlyList<string> SkippedTables);

/// <summary>
/// Configures conflict handling, category selection, per-item exclusions, and secret host overrides for <see cref="IBotMigrationService.CommitAsync"/>.
/// </summary>
/// <param name="ConflictResolution">How conflicts with existing workspace records are resolved.</param>
/// <param name="ImportCommands">Whether to commit planned commands.</param>
/// <param name="ImportTimers">Whether to commit planned timers.</param>
/// <param name="ImportCounters">Whether to commit planned counters.</param>
/// <param name="ImportQuotes">Whether to commit planned quotes.</param>
/// <param name="ImportSecrets">Whether to commit planned secrets.</param>
/// <param name="ImportViewers">Whether to commit planned viewer profiles.</param>
/// <param name="ImportRanks">Whether to commit planned loyalty rank tiers.</param>
/// <param name="ImportKeyValues">Whether to commit planned workspace key-value entries.</param>
/// <param name="ImportActionBlocks">Whether to commit planned standalone Action Block tasks and profiles.</param>
/// <param name="ExcludedItemKeys">Optional set of plan item keys to exclude from commit.</param>
/// <param name="SecretHostPatternOverrides">Optional map from secret name (or item key) to operator-specified allowed host patterns.</param>
/// <param name="PromotePrivilegedCommandsToActionBlocks">Whether commands flagged with <see cref="ImportedCommandPlan.PromoteToActionBlock"/> create Action Block tasks and profiles.</param>
/// <param name="CommandPromotionOverrides">Optional per-command promotion overrides keyed by <see cref="ImportedCommandPlan.ItemKey"/>.</param>
public sealed record BotMigrationCommitOptions(
    BotMigrationConflictResolution ConflictResolution = BotMigrationConflictResolution.SkipExisting,
    bool ImportCommands = true,
    bool ImportTimers = true,
    bool ImportCounters = true,
    bool ImportQuotes = true,
    bool ImportSecrets = true,
    bool ImportViewers = true,
    bool ImportRanks = true,
    bool ImportKeyValues = true,
    bool ImportActionBlocks = true,
    IReadOnlySet<string>? ExcludedItemKeys = null,
    IReadOnlyDictionary<string, IReadOnlyList<string>>? SecretHostPatternOverrides = null,
    bool PromotePrivilegedCommandsToActionBlocks = true,
    IReadOnlyDictionary<string, bool>? CommandPromotionOverrides = null);

/// <summary>
/// Summarizes the counts and diagnostics produced by <see cref="IBotMigrationService.CommitAsync"/>.
/// </summary>
/// <param name="CommandsImported">Number of commands created or updated.</param>
/// <param name="CommandsSkipped">Number of commands skipped.</param>
/// <param name="TimersImported">Number of timers created or updated.</param>
/// <param name="TimersSkipped">Number of timers skipped.</param>
/// <param name="CountersImported">Number of counters created or updated.</param>
/// <param name="CountersSkipped">Number of counters skipped.</param>
/// <param name="QuotesImported">Number of quotes created or updated.</param>
/// <param name="QuotesSkipped">Number of quotes skipped.</param>
/// <param name="SecretsImported">Number of secrets created or updated.</param>
/// <param name="SecretsSkipped">Number of secrets skipped.</param>
/// <param name="ViewersImported">Number of viewer profiles created or updated.</param>
/// <param name="ViewersSkipped">Number of viewer profiles skipped.</param>
/// <param name="RanksImported">Number of rank tiers created or updated.</param>
/// <param name="RanksSkipped">Number of rank tiers skipped.</param>
/// <param name="KeyValuesImported">Number of key-value entries created or updated.</param>
/// <param name="KeyValuesSkipped">Number of key-value entries skipped.</param>
/// <param name="ActionBlocksImported">Number of Action Block task/profile pairs created or updated.</param>
/// <param name="ActionBlocksSkipped">Number of Action Block task/profile pairs skipped.</param>
/// <param name="Diagnostics">Diagnostics emitted during commit.</param>
public sealed record BotMigrationCommitResult(
    int CommandsImported,
    int CommandsSkipped,
    int TimersImported,
    int TimersSkipped,
    int CountersImported,
    int CountersSkipped,
    int QuotesImported,
    int QuotesSkipped,
    int SecretsImported,
    int SecretsSkipped,
    int ViewersImported,
    int ViewersSkipped,
    int RanksImported,
    int RanksSkipped,
    int KeyValuesImported,
    int KeyValuesSkipped,
    int ActionBlocksImported,
    int ActionBlocksSkipped,
    IReadOnlyList<BotMigrationDiagnostic> Diagnostics);
