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
using StreamActions.Core.Actions;
using StreamActions.Core.Commands;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Migration;
using StreamActions.Core.Migration.Importers;
using StreamActions.Core.Permissions;
using StreamActions.Core.Quotes;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Xunit;

namespace StreamActions.Core.Tests.Migration;

/// <summary>
/// Comprehensive coverage tests for <see cref="BotMigrationService"/>, <see cref="PhantomBotDatastoreImporter"/>,
/// <see cref="ThirdPartyImporterSupport"/>, and all six third-party bot importers.
/// </summary>
public sealed class MigrationImportersCoverageTests
{
    /// <summary>Shared legacy tag converter instance.</summary>
    private static readonly LegacyTagMigrationConverter _tagConverter = new();

    /// <summary>Shared slash command analyzer instance.</summary>
    private static readonly SlashCommandMigrationAnalyzer _slashAnalyzer = new();

    #region BotMigrationService

    /// <summary>
    /// Verifies <see cref="BotMigrationService.PreviewAsync"/> rejects null requests and unregistered sources.
    /// </summary>
    [Fact]
    [Trait("Member", "BotMigrationService.PreviewAsync")]
    public async Task BotMigrationServicePreviewAsyncWhenNullOrUnregisteredThrowsExpectedException()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        BotMigrationService service = new([]);

        Func<Task> nullAct = async () => _ = await service.PreviewAsync(null!, ct).ConfigureAwait(false);
        _ = await nullAct.Should().ThrowAsync<ArgumentNullException>().WithParameterName("request");

        Func<Task> missingAct = async () => _ = await service.PreviewAsync(new BotMigrationRequest(LegacyBotSource.Nightbot), ct).ConfigureAwait(false);
        _ = await missingAct.Should().ThrowAsync<NotSupportedException>();
    }

    /// <summary>
    /// Verifies <see cref="BotMigrationService.CommitAsync"/> skips all categories and records
    /// <see cref="BotMigrationDiagnosticCode.StoreUnavailable"/> when no persistence stores are registered.
    /// </summary>
    [Fact]
    [Trait("Member", "BotMigrationService.CommitAsync")]
    public async Task BotMigrationServiceCommitAsyncWhenAllStoresNullSkipsAllAndReportsDiagnostics()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        BotMigrationService service = new([]);
        BotMigrationPlan plan = BuildComprehensivePlan();

        BotMigrationCommitResult result = await service.CommitAsync(
            Guid.CreateVersion7(),
            plan,
            new BotMigrationCommitOptions(),
            ct);

        _ = result.CommandsSkipped.Should().Be(plan.Commands.Count);
        _ = result.ActionBlocksSkipped.Should().Be(plan.ActionBlocks.Count);
        _ = result.TimersSkipped.Should().Be(plan.Timers.Count);
        _ = result.CountersSkipped.Should().Be(plan.Counters.Count);
        _ = result.QuotesSkipped.Should().Be(plan.Quotes.Count);
        _ = result.SecretsSkipped.Should().Be(plan.Secrets.Count);
        _ = result.ViewersSkipped.Should().Be(plan.Viewers.Count);
        _ = result.RanksSkipped.Should().Be(plan.Ranks.Count);
        _ = result.KeyValuesSkipped.Should().Be(plan.KeyValues.Count);
        _ = result.Diagnostics.Should().HaveCount(9)
            .And.OnlyContain(static d => d.Code == BotMigrationDiagnosticCode.StoreUnavailable);
    }

    /// <summary>
    /// Verifies <see cref="BotMigrationService.CommitAsync"/> covers metadata mapping, empty triggers,
    /// promotion overrides with fallback blocks, conflict skip/overwrite across every store, secret overrides
    /// by item key/original name/lowercase name, invalid host filtering, rank JSON error handling, and action grants.
    /// </summary>
    [Fact]
    [Trait("Member", "BotMigrationService.CommitAsync")]
    public async Task BotMigrationServiceCommitAsyncWhenConflictsAndOverridesExistHandlesEveryCategoryBranch()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        CoverageMigrationStores stores = new();
        BotMigrationService service = stores.CreateService();

        stores.LoyaltySettings = new WorkspaceLoyaltySettings
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            RankTiersJson = "{not-valid-json",
        };

        BotMigrationPlan plan = BuildComprehensivePlan();
        BotMigrationCommitOptions firstOptions = new(
            ConflictResolution: BotMigrationConflictResolution.SkipExisting,
            CommandPromotionOverrides: new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase)
            {
                ["command:fallbackpromo"] = true,
            },
            SecretHostPatternOverrides: new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
            {
                ["secret:by_key"] = ["key.example.com"],
                ["By_Orig"] = ["orig.example.com", "http://bad host", "orig.example.com"],
                ["by_empty"] = ["invalid host only"],
            });

        BotMigrationCommitResult first = await service.CommitAsync(workspaceId, plan, firstOptions, ct);

        _ = first.CommandsImported.Should().Be(3);
        _ = first.CommandsSkipped.Should().Be(1);
        _ = first.ActionBlocksImported.Should().Be(4);
        _ = first.TimersImported.Should().Be(2);
        _ = first.CountersImported.Should().Be(1);
        _ = first.QuotesImported.Should().Be(1);
        _ = first.SecretsImported.Should().Be(2);
        _ = first.SecretsSkipped.Should().Be(1);
        _ = first.ViewersImported.Should().Be(1);
        _ = first.RanksImported.Should().Be(1);
        _ = first.KeyValuesImported.Should().Be(1);

        CustomCommand metaCmd = stores.Commands.Single(static c => c.Trigger == "meta");
        _ = metaCmd.Metadata.Should().NotBeNull();
        _ = metaCmd.Metadata.ExtraSettings.Should().ContainKeys(
            "custom_k",
            "migration.lock_moderator_edits",
            "migration.allowed_users",
            "migration.allowed_games",
            "migration.min_required_args");

        _ = stores.Secrets.Should().ContainKeys("key_name", "by_orig");
        _ = stores.Secrets["by_orig"].Hosts.Should().Equal("orig.example.com");

        stores.Commands.Add(new CustomCommand
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Trigger = "fallbackpromo",
            RoutineJson = CommandRoutine.FromPlainText("old").ToJson(),
            IsEnabled = true,
        });

        BotMigrationCommitResult skipSecond = await service.CommitAsync(workspaceId, plan, firstOptions, ct);
        _ = skipSecond.CommandsSkipped.Should().Be(4);
        _ = skipSecond.ActionBlocksSkipped.Should().Be(4);
        _ = skipSecond.TimersSkipped.Should().Be(2);
        _ = skipSecond.CountersSkipped.Should().Be(1);
        _ = skipSecond.QuotesSkipped.Should().Be(1);
        _ = skipSecond.SecretsSkipped.Should().Be(3);
        _ = skipSecond.ViewersSkipped.Should().Be(1);
        _ = skipSecond.RanksSkipped.Should().Be(1);
        _ = skipSecond.KeyValuesSkipped.Should().Be(1);

        stores.LoyaltySettings.RankTiersJson = string.Empty;
        BotMigrationCommitOptions overwriteOptions = new(
            ConflictResolution: BotMigrationConflictResolution.OverwriteExisting,
            CommandPromotionOverrides: new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase)
            {
                ["command:fallbackpromo"] = true,
            },
            SecretHostPatternOverrides: firstOptions.SecretHostPatternOverrides);

        BotMigrationCommitResult overwrite = await service.CommitAsync(workspaceId, plan, overwriteOptions, ct);
        _ = overwrite.CommandsImported.Should().Be(3);
        _ = overwrite.ActionBlocksImported.Should().Be(4);
        _ = overwrite.TimersImported.Should().Be(2);
        _ = overwrite.CountersImported.Should().Be(1);
        _ = overwrite.QuotesImported.Should().Be(1);
        _ = overwrite.SecretsImported.Should().Be(2);
        _ = overwrite.ViewersImported.Should().Be(1);
        _ = overwrite.RanksImported.Should().Be(1);
        _ = overwrite.KeyValuesImported.Should().Be(1);
        _ = overwrite.Diagnostics.Should().Contain(static d => d.Code == BotMigrationDiagnosticCode.ConflictOverwritten);
        _ = stores.Commands.Single(static c => c.Trigger == "fallbackpromo").IsEnabled.Should().BeFalse();

        BotMigrationCommitOptions excludeAll = new(
            ExcludedItemKeys: new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "command:meta",
                "command:fallbackpromo",
                "command:blank",
                "command:promo_bc",
                "ab:mod",
                "ab:bc",
                "timer:1",
                "timer:2",
                "counter:1",
                "quote:1",
                "secret:by_key",
                "secret:by_orig",
                "secret:by_empty",
                "viewer:1",
                "rank:1",
                "kv:1",
            });
        BotMigrationCommitResult excluded = await service.CommitAsync(workspaceId, plan, excludeAll, ct);
        _ = excluded.CommandsSkipped.Should().Be(4);
        _ = excluded.ActionBlocksSkipped.Should().Be(2);
        _ = excluded.TimersSkipped.Should().Be(2);
        _ = excluded.CountersSkipped.Should().Be(1);
        _ = excluded.QuotesSkipped.Should().Be(1);
        _ = excluded.SecretsSkipped.Should().Be(3);
        _ = excluded.ViewersSkipped.Should().Be(1);
        _ = excluded.RanksSkipped.Should().Be(1);
        _ = excluded.KeyValuesSkipped.Should().Be(1);
    }

    #endregion BotMigrationService

    #region PhantomBotDatastoreImporter

    /// <summary>
    /// Verifies <see cref="PhantomBotDatastoreImporter.PreviewAsync"/> handles unsupported formats,
    /// missing live database readers, missing connection strings, missing file paths, and live/SQLite inputs.
    /// </summary>
    [Fact]
    [Trait("Member", "PhantomBotDatastoreImporter.PreviewAsync")]
    public async Task PhantomBotDatastoreImporterPreviewAsyncWhenInputsInvalidOrLiveBehavesAsExpected()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        PhantomBotDatastoreImporter noDbImporter = new(_tagConverter, _slashAnalyzer);

        Func<Task> unsupportedAct = async () => _ = await noDbImporter.PreviewAsync(
            new BotMigrationRequest(LegacyBotSource.PhantomBot, InputFormat: BotMigrationInputFormat.XmlFile),
            ct).ConfigureAwait(false);
        _ = await unsupportedAct.Should().ThrowAsync<NotSupportedException>();

        Func<Task> sqliteNoReaderAct = async () => _ = await noDbImporter.PreviewAsync(
            new BotMigrationRequest(LegacyBotSource.PhantomBot, PrimaryFileName: "phantombot.db"),
            ct).ConfigureAwait(false);
        _ = await sqliteNoReaderAct.Should().ThrowAsync<InvalidOperationException>();

        Func<Task> liveNoReaderAct = async () => _ = await noDbImporter.PreviewAsync(
            new BotMigrationRequest(LegacyBotSource.PhantomBot, ConnectionString: "postgres://localhost/db"),
            ct).ConfigureAwait(false);
        _ = await liveNoReaderAct.Should().ThrowAsync<InvalidOperationException>();

        Func<Task> missingH2Act = async () => _ = await noDbImporter.PreviewAsync(
            new BotMigrationRequest(LegacyBotSource.PhantomBot, InputFormat: BotMigrationInputFormat.H2SqlDump),
            ct).ConfigureAwait(false);
        _ = await missingH2Act.Should().ThrowAsync<ArgumentException>();

        Func<Task> missingSqlAct = async () => _ = await noDbImporter.PreviewAsync(
            new BotMigrationRequest(LegacyBotSource.PhantomBot, InputFormat: BotMigrationInputFormat.MySqlDump),
            ct).ConfigureAwait(false);
        _ = await missingSqlAct.Should().ThrowAsync<ArgumentException>();

        Func<Task> missingCsvAct = async () => _ = await noDbImporter.PreviewAsync(
            new BotMigrationRequest(LegacyBotSource.PhantomBot, InputFormat: BotMigrationInputFormat.CsvExport),
            ct).ConfigureAwait(false);
        _ = await missingCsvAct.Should().ThrowAsync<ArgumentException>();

        FakeLiveDatabaseReader fakeDb = new(
        [
            new("phantombot_command", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = "hello", ["value"] = "hi" }),
            new("phantombot_permcom", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = "hello", ["value"] = "0" }),
            new("phantombot_permcom", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = "g1", ["value"] = "1" }),
            new("phantombot_permcom", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = "g2", ["value"] = "2" }),
            new("phantombot_permcom", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = "g3", ["value"] = "3" }),
            new("phantombot_permcom", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = "g4", ["value"] = "4" }),
            new("phantombot_permcom", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = "g5", ["value"] = "5" }),
            new("phantombot_permcom", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = "g6", ["value"] = "6" }),
            new("phantombot_permcom", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = "g9", ["value"] = "9" }),
            new("phantombot_commandtoken", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = "!!!", ["value"] = "tok1" }),
            new("phantombot_commandtoken", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = new string('a', 140), ["value"] = "tok2" }),
            new("phantombot_commandtoken", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = "hello", ["value"] = "tok3" }),
            new("phantombot_command", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = "tokapi", ["value"] = "(customapi https://api.example.com:8443/v1?k=(token)) (customapi https://{bad}/x)" }),
            new("phantombot_commandtoken", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = "tokapi", ["value"] = "tok4" }),
            new("phantombot_aliases", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = "hello", ["value"] = "hello" }),
            new("phantombot_aliases", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = "h1", ["value"] = "hello" }),
            new("phantombot_aliases", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = "h2", ["value"] = "hello" }),
            new("phantombot_cooldown", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = " ", ["value"] = "10" }),
            new("phantombot_cooldown", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = "hello", ["value"] = "notjson" }),
            new("phantombot_cooldown", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = "hello", ["value"] = "[1,2]" }),
            new("phantombot_cooldown", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = "hello", ["value"] = "{\"globalSec\":\"15\",\"userSec\":5,\"seconds\":20,\"global\":false}" }),
            new("phantombot_cooldown", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = "badcd", ["value"] = "{broken" }),
            new("phantombot_quotes", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = "1", ["value"] = "   " }),
            new("phantombot_quotes", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = "2", ["value"] = "plain quote" }),
            new("phantombot_quotes", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = "3", ["value"] = "[broken" }),
            new("phantombot_quotes", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = "4", ["value"] = "[\"bob\",\"sec\",1700000000]" }),
            new("phantombot_quotes", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = "x", ["value"] = "[\"\",\"no game\",1700000000000,\"\"]" }),
            new("phantombot_ranksMapping", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = " ", ["value"] = "x" }),
            new("phantombot_ranksMapping", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = "Veteran", ["value"] = "10" }),
            new("phantombot_ranks", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = "5", ["value"] = "Bronze" }),
            new("phantombot_ranks", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = "label", ["value"] = "val" }),
            new("phantombot_notices", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = " ", ["value"] = "x" }),
            new("phantombot_notices", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = "timer", ["value"] = "12" }),
            new("phantombot_notices", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = "n1", ["value"] = "   " }),
            new("phantombot_notices", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = "n2", ["value"] = "/ban spammer" }),
            new("phantombot_noticeSettings", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = "reqmessages", ["value"] = "7" }),
            new("phantombot_noticeSettings", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = "enabled", ["value"] = "false" }),
            new("phantombot_points", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = "alice", ["value"] = "50" }),
            new("phantombot_time", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = "Alice", ["value"] = "120" }),
            new("phantombot_", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = "x", ["value"] = "y" }),
            new("phantombot_custom", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["value"] = "z" }),
            new("phantombot2_misc", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["id"] = "r1", ["col"] = "v" }),
            new("my_oauth_keys", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["variable"] = "secret", ["value"] = "hidden" }),
        ]);

        PhantomBotDatastoreImporter dbImporter = new(_tagConverter, _slashAnalyzer, fakeDb);

        Func<Task> emptyConnAct = async () => _ = await dbImporter.PreviewAsync(
            new BotMigrationRequest(LegacyBotSource.PhantomBot, InputFormat: BotMigrationInputFormat.LiveMySql),
            ct).ConfigureAwait(false);
        _ = await emptyConnAct.Should().ThrowAsync<ArgumentException>();

        Func<Task> sqliteMissingSourceAct = async () => _ = await dbImporter.PreviewAsync(
            new BotMigrationRequest(LegacyBotSource.PhantomBot, InputFormat: BotMigrationInputFormat.SqliteFile),
            ct).ConfigureAwait(false);
        _ = await sqliteMissingSourceAct.Should().ThrowAsync<ArgumentException>();

        BotMigrationPlan liveMySqlPlan = await dbImporter.PreviewAsync(
            new BotMigrationRequest(LegacyBotSource.PhantomBot, ConnectionString: "Server=localhost;Database=pb;"),
            ct);
        _ = liveMySqlPlan.Secrets.Should().Contain(static s => s.SecretName == "command_token");
        _ = liveMySqlPlan.Secrets.Should().Contain(static s => s.SecretName == "tokapi_token" && s.AllowedHostPatterns.Contains("api.example.com"));
        _ = liveMySqlPlan.Diagnostics.Should().Contain(static d => d.Code == BotMigrationDiagnosticCode.SecretAttachedWithoutPlaceholder);
        _ = liveMySqlPlan.Diagnostics.Should().Contain(static d => d.Code == BotMigrationDiagnosticCode.SecretHostAllowlistPending);
        _ = liveMySqlPlan.Diagnostics.Should().Contain(static d => d.Code == BotMigrationDiagnosticCode.MalformedRow);
        _ = liveMySqlPlan.SkippedTables.Should().Contain("my_oauth_keys");
        _ = liveMySqlPlan.Ranks.Should().Contain(static r => r.Title == "Veteran");
        _ = liveMySqlPlan.Ranks.Should().Contain(static r => r.Title == "Bronze");
        _ = liveMySqlPlan.Viewers.Should().ContainSingle().Which.DisplayName.Should().Be("Alice");
        _ = liveMySqlPlan.KeyValues.Should().Contain(static kv => kv.TableName == "ranks");
        _ = liveMySqlPlan.KeyValues.Should().Contain(static kv => kv.TableName == "phantombot2_misc");

        BotMigrationPlan livePgPlan = await dbImporter.PreviewAsync(
            new BotMigrationRequest(LegacyBotSource.PhantomBot, ConnectionString: "Host=localhost;Database=pb;"),
            ct);
        _ = livePgPlan.SourceLabel.Should().Contain("LivePostgreSql");

        using MemoryStream sqliteMagic = new([.. Encoding.ASCII.GetBytes("SQLite format 3\0"), 0, 1, 2]);
        BotMigrationPlan sqliteStreamPlan = await dbImporter.PreviewAsync(
            new BotMigrationRequest(LegacyBotSource.PhantomBot, PrimaryStream: sqliteMagic),
            ct);
        _ = sqliteStreamPlan.SourceLabel.Should().Contain("SqliteFile");

        string tempDir = Path.Combine(Path.GetTempPath(), $"sa_pb_{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(tempDir);
        try
        {
            string sqlitePath = Path.Combine(tempDir, "bot.sqlite");
            await File.WriteAllBytesAsync(sqlitePath, [1, 2, 3], ct);
            _ = (await dbImporter.PreviewAsync(new BotMigrationRequest(LegacyBotSource.PhantomBot, PrimaryFilePath: sqlitePath), ct))
                .SourceLabel.Should().Contain("SqliteFile");

            string h2Path = Path.Combine(tempDir, "dump.h2.sql");
            await File.WriteAllTextAsync(h2Path, "CREATE CACHED TABLE phantombot_command (variable VARCHAR, value VARCHAR);\nINSERT INTO phantombot_command VALUES ('a', 'b');\n", ct);
            using MemoryStream nonTxt = new(Encoding.UTF8.GetBytes("skip"));
            using MemoryStream validTxt = new(Encoding.UTF8.GetBytes("fact1\n\nfact2"));
            BotMigrationPlan h2FilePlan = await dbImporter.PreviewAsync(
                new BotMigrationRequest(
                    LegacyBotSource.PhantomBot,
                    PrimaryFilePath: h2Path,
                    AdditionalFiles:
                    [
                        new BotMigrationFileInput("readme.md", nonTxt, "docs/readme.md"),
                        new BotMigrationFileInput("facts.txt", validTxt, @"addons\facts.txt"),
                        new BotMigrationFileInput(".txt", nonTxt, ""),
                    ]),
                ct);
            _ = h2FilePlan.Commands.Should().ContainSingle().Which.Trigger.Should().Be("a");
            _ = h2FilePlan.KeyValues.Should().Contain(static kv => kv.Variable == "facts.txt");

            string sqlPath = Path.Combine(tempDir, "mysql.sql");
            await File.WriteAllTextAsync(sqlPath, "INSERT INTO `phantombot_command` (`variable`, `value`) VALUES ('m', 'v');\n", ct);
            _ = (await dbImporter.PreviewAsync(new BotMigrationRequest(LegacyBotSource.PhantomBot, PrimaryFilePath: sqlPath), ct))
                .Commands.Should().ContainSingle().Which.Trigger.Should().Be("m");

            string missingSqlPath = Path.Combine(tempDir, "missing.sql");
            string csvPath = Path.Combine(tempDir, "cmds.csv");
            await File.WriteAllTextAsync(csvPath, "Command,Response,Cooldown,Permission,Price,Aliases\n!hi,hello,30,2,10,\"!hey,hi,!yo\"\n", ct);
            BotMigrationPlan csvPlan = await dbImporter.PreviewAsync(new BotMigrationRequest(LegacyBotSource.PhantomBot, PrimaryFilePath: csvPath), ct);
            _ = csvPlan.Commands.Should().ContainSingle().Which.Aliases.Should().Equal("hey", "yo");

            using MemoryStream gzPg = new(CompressGzip("COPY pg_t (a) FROM stdin;\n1\n\\.\n"));
            _ = (await dbImporter.PreviewAsync(new BotMigrationRequest(LegacyBotSource.PhantomBot, PrimaryStream: gzPg), ct))
                .SourceLabel.Should().Contain("PostgreSqlDump");

            using MemoryStream pgText = new(Encoding.UTF8.GetBytes("SET search_path = public;\nCREATE TABLE t (a INT);\n"));
            _ = (await dbImporter.PreviewAsync(new BotMigrationRequest(LegacyBotSource.PhantomBot, PrimaryStream: pgText), ct))
                .SourceLabel.Should().Contain("PostgreSqlDump");

            using MemoryStream pgCreate = new(Encoding.UTF8.GetBytes("CREATE TABLE t (a INT);\n"));
            _ = (await dbImporter.PreviewAsync(new BotMigrationRequest(LegacyBotSource.PhantomBot, PrimaryStream: pgCreate), ct))
                .SourceLabel.Should().Contain("PostgreSqlDump");

            using MemoryStream csvText = new(Encoding.UTF8.GetBytes("Username,Points,Seconds\nalice,10,60\n"));
            _ = (await dbImporter.PreviewAsync(new BotMigrationRequest(LegacyBotSource.PhantomBot, PrimaryStream: csvText), ct))
                .Viewers.Should().ContainSingle();

            using MemoryStream unknownExt = new(CompressGzip("INSERT INTO phantombot_command (variable, value) VALUES ('u', 'v');\n"));
            _ = (await dbImporter.PreviewAsync(new BotMigrationRequest(LegacyBotSource.PhantomBot, PrimaryFileName: "dump.sql.gz", PrimaryStream: unknownExt), ct))
                .Should().NotBeNull();

            Func<Task> missingDiskSql = async () => _ = await dbImporter.PreviewAsync(
                new BotMigrationRequest(LegacyBotSource.PhantomBot, PrimaryFilePath: missingSqlPath),
                ct).ConfigureAwait(false);
            _ = await missingDiskSql.Should().ThrowAsync<FileNotFoundException>();
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    #endregion PhantomBotDatastoreImporter

    #region ThirdPartyImporterSupport

    /// <summary>
    /// Verifies <see cref="ThirdPartyImporterSupport"/> helpers across all edge cases including bounded text reading,
    /// secret normalization, host validation, operator/permission mapping, JSON accessors, quotes, and counters.
    /// </summary>
    [Fact]
    [Trait("Member", "ThirdPartyImporterSupport")]
    public async Task ThirdPartyImporterSupportHelpersWhenGivenEdgeValuesReturnExpectedResults()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;

        _ = ThirdPartyImporterSupport.NormalizePlatformId("  ").Should().Be("twitch");
        _ = ThirdPartyImporterSupport.NormalizeTrigger(" ").Should().BeEmpty();
        _ = ThirdPartyImporterSupport.NormalizeSecretName("!!!").Should().Be("api_token");
        _ = ThirdPartyImporterSupport.NormalizeSecretName(new string('A', 150)).Should().HaveLength(128);
        _ = ThirdPartyImporterSupport.StripBom(string.Empty).Should().BeEmpty();
        _ = ThirdPartyImporterSupport.StripBom("\uFEFFabc").Should().Be("abc");
        _ = ThirdPartyImporterSupport.NormalizeSecretReferencesInTemplate("$secret.MY_KEY").Should().Be("$secret.my_key");
        _ = ThirdPartyImporterSupport.NormalizeAliases([" ", "main", "dup", "DUP"], "main").Should().Equal("dup");

        List<string> hosts = ThirdPartyImporterSupport.CollectValidatedHosts(
            [" ", "api.example.com", "api.example.com", "invalid host"],
            "https://sub.example.com:8443/v1 https://{dynamic}/x");
        _ = hosts.Should().Equal("api.example.com", "sub.example.com");

        _ = ThirdPartyImporterSupport.BuildSlashActionBlocks(new SlashCommandAnalysisResult(false, false, false)).Should().BeEmpty();
        _ = ThirdPartyImporterSupport.BuildSlashActionBlocks(
            new SlashCommandAnalysisResult(true, false, true, ScopedSendMessageBlock: new SendMessageActionBlock("x")))
            .Should().ContainSingle().Which.Should().BeOfType<SendMessageActionBlock>();

        _ = ThirdPartyImporterSupport.MapPermissionString("SUBSCRIBER_OR_VIP").Should().Be(PlatformUserDesignations.Subscriber | PlatformUserDesignations.Vip);
        _ = ThirdPartyImporterSupport.MapPermissionString("FOLLOWER").Should().Be(PlatformUserDesignations.Follower);
        _ = ThirdPartyImporterSupport.MapPermissionString("unknown").Should().Be(PlatformUserDesignations.Everyone);

        string[] operators = [string.Empty, "==", "!=", ">", ">=", "<", "<=", "CONTAINS", "NOTCONTAINS", "IN", "NOTIN", "REGEX", "NOTREGEX", "UNKNOWN"];
        foreach (string op in operators)
        {
            _ = ThirdPartyImporterSupport.MapComparisonOperator(op).Should().BeDefined();
        }

        using JsonDocument doc = JsonDocument.Parse("""
        {
          "boolTrue": true,
          "boolStr": "true",
          "boolInt": 1,
          "dbl": 2.6,
          "strInt": "42",
          "strLong": "99",
          "strDbl": "3.5",
          "tsMs": 1700000000000,
          "tsIso": "2025-01-02T03:04:05Z",
          "listArr": ["a", " ", 12],
          "listStr": "x, y; z",
          "listEmpty": "   ",
          "quoteEmpty": { "text": "   " },
          "quoteNoAuthor": { "text": "hi", "author": "   " },
          "countersArr": [123, { "name": " " }, { "name": "Wins", "value": 3 }],
          "countersObj": { " ": 1, "obj": { "name": "Deaths", "count": "5" }, "str": "7", "bad": "nope" }
        }
        """);
        JsonElement root = doc.RootElement;
        using JsonDocument arrDoc = JsonDocument.Parse("[]");
        _ = ThirdPartyImporterSupport.TryGetProperty(arrDoc.RootElement, "a", out _).Should().BeFalse();
        _ = ThirdPartyImporterSupport.GetString(root, "boolTrue").Should().Be("true");
        _ = ThirdPartyImporterSupport.GetInt32(root, "dbl").Should().Be(3);
        _ = ThirdPartyImporterSupport.GetInt32(root, "strInt").Should().Be(42);
        _ = ThirdPartyImporterSupport.GetInt64(root, "dbl").Should().Be(3L);
        _ = ThirdPartyImporterSupport.GetInt64(root, "strLong").Should().Be(99L);
        _ = ThirdPartyImporterSupport.GetDouble(root, "strDbl").Should().Be(3.5);
        _ = ThirdPartyImporterSupport.GetBoolean(root, "boolStr").Should().BeTrue();
        _ = ThirdPartyImporterSupport.GetBoolean(root, "boolInt").Should().BeTrue();
        _ = ThirdPartyImporterSupport.GetTimestamp(root, "tsMs")!.Value.ToUnixTimeMilliseconds().Should().Be(1700000000000L);
        _ = ThirdPartyImporterSupport.GetTimestamp(root, "tsIso")!.Value.Year.Should().Be(2025);
        _ = ThirdPartyImporterSupport.GetStringList(root, "listArr").Should().Equal("a");
        _ = ThirdPartyImporterSupport.GetStringList(root, "listStr").Should().Equal("x", "y", "z");
        _ = ThirdPartyImporterSupport.GetStringList(root, "listEmpty").Should().BeEmpty();
        _ = ThirdPartyImporterSupport.ParseQuoteObject(root.GetProperty("listArr"), 0, "p").Should().BeNull();
        _ = ThirdPartyImporterSupport.ParseQuoteObject(root.GetProperty("quoteEmpty"), 0, "p").Should().BeNull();
        _ = ThirdPartyImporterSupport.ParseQuoteObject(root.GetProperty("quoteNoAuthor"), 2, "p")!.AuthorDisplayName.Should().Be("Unknown");

        List<ImportedCounterPlan> counters = [];
        ThirdPartyImporterSupport.ParseCountersElement(root.GetProperty("countersArr"), "p", counters);
        ThirdPartyImporterSupport.ParseCountersElement(root.GetProperty("countersObj"), "p", counters);
        _ = counters.Should().HaveCount(4);

        _ = ThirdPartyImporterSupport.ParseDelayMilliseconds(root, ["missing"], ["missing"], defaultMs: 777).Should().Be(777);

        Func<Task> overLimitAct = async () => _ = await ThirdPartyImporterSupport.ReadRawTextAsync(
            new BotMigrationRequest(LegacyBotSource.Nightbot, RawTextPayload: "123456", MaxDecompressedBytes: 3),
            ct).ConfigureAwait(false);
        _ = await overLimitAct.Should().ThrowAsync<InvalidDataException>();

        Func<Task> missingInputAct = async () => _ = await ThirdPartyImporterSupport.ReadRawTextAsync(
            new BotMigrationRequest(LegacyBotSource.Nightbot, MaxDecompressedBytes: 0),
            ct).ConfigureAwait(false);
        _ = await missingInputAct.Should().ThrowAsync<ArgumentException>();

        string tempFile = Path.Combine(Path.GetTempPath(), $"sa_txt_{Guid.NewGuid():N}.txt");
        try
        {
            await File.WriteAllTextAsync(tempFile, "\uFEFFhello", ct);
            string fromFile = await ThirdPartyImporterSupport.ReadRawTextAsync(
                new BotMigrationRequest(LegacyBotSource.Nightbot, PrimaryFilePath: tempFile),
                ct);
            _ = fromFile.Should().Be("hello");
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }

        List<BotMigrationDiagnostic> diags = [];
        List<ImportedSecretPlan> secretPlans = [];
        HashSet<string> emitted = new(StringComparer.OrdinalIgnoreCase);
        _ = ThirdPartyImporterSupport.ConvertTemplateAndAnalyzeSlash(
            "sec",
            "(customapi https://api.example.com/a?k=(token)) (customapi https://api.example.com/b?k=(token))",
            LegacyBotSource.PhantomBot,
            "twitch",
            "command:sec",
            _tagConverter,
            _slashAnalyzer,
            diags,
            secretPlans,
            emitted);
        _ = secretPlans.Should().ContainSingle();
    }

    #endregion ThirdPartyImporterSupport

    #region ThirdPartyImporters

    /// <summary>
    /// Verifies <see cref="NightbotImporter.PreviewAsync"/> handles bare command arrays, bare timer arrays,
    /// invalid root JSON values, empty entries, broadcaster-only slash commands, and <c>intervalSeconds</c>.
    /// </summary>
    [Fact]
    [Trait("Member", "NightbotImporter.PreviewAsync")]
    public async Task NightbotImporterPreviewAsyncWhenGivenEdgeShapesHandlesAllBranches()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        NightbotImporter importer = new(_tagConverter, _slashAnalyzer);

        _ = (await importer.PreviewAsync(new(LegacyBotSource.Nightbot, RawTextPayload: "123"), ct))
            .Diagnostics.Should().ContainSingle(static d => d.Code == BotMigrationDiagnosticCode.MalformedRow);

        const string bareCommands = """[123, {"name": ""}, {"name": "raidit", "message": "/raid bob", "count": 0}, {"name": "cnt", "message": "$(count)"}]""";
        BotMigrationPlan cmdPlan = await importer.PreviewAsync(new(LegacyBotSource.Nightbot, RawTextPayload: bareCommands), ct);
        _ = cmdPlan.Commands.Should().HaveCount(2);
        _ = cmdPlan.Commands[0].RequiredDesignations.Should().Be(PlatformUserDesignations.Broadcaster);
        _ = cmdPlan.Counters.Should().ContainSingle().Which.CounterName.Should().Be("cnt");

        const string bareTimers = """[{"interval": 1, "intervalSeconds": 45, "chatLines": 3, "message": "Join!"}, 123, {"message": " "}]""";
        BotMigrationPlan timerPlan = await importer.PreviewAsync(new(LegacyBotSource.Nightbot, RawTextPayload: bareTimers), ct);
        _ = timerPlan.Timers.Should().ContainSingle().Which.IntervalSeconds.Should().Be(45);
    }

    /// <summary>
    /// Verifies <see cref="StreamElementsImporter.PreviewAsync"/> handles bare command arrays, bare timer arrays,
    /// invalid roots, string <c>accessLevel</c> values, offline-only timers, and malformed entries.
    /// </summary>
    [Fact]
    [Trait("Member", "StreamElementsImporter.PreviewAsync")]
    public async Task StreamElementsImporterPreviewAsyncWhenGivenEdgeShapesHandlesAllBranches()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        StreamElementsImporter importer = new(_tagConverter, _slashAnalyzer);

        _ = (await importer.PreviewAsync(new(LegacyBotSource.StreamElements, RawTextPayload: "123"), ct))
            .Diagnostics.Should().ContainSingle(static d => d.Code == BotMigrationDiagnosticCode.MalformedRow);

        const string bareCommands = """[1, {"command": ""}, {"command": "a", "reply": "/raid bob", "accessLevel": "1000"}, {"command": "b", "reply": "hi", "accessLevel": "moderator"}, {"command": "c", "reply": "hi", "accessLevel": "500"}, {"command": "d", "reply": "hi", "accessLevel": "400"}, {"command": "e", "reply": "hi", "accessLevel": "300"}, {"command": "f", "reply": "hi", "accessLevel": "250"}, {"command": "g", "reply": "hi", "accessLevel": "100"}]""";
        BotMigrationPlan cmdPlan = await importer.PreviewAsync(new(LegacyBotSource.StreamElements, RawTextPayload: bareCommands), ct);
        _ = cmdPlan.Commands.Should().HaveCount(7);

        const string bareTimers = """[{"online": {"enabled": false}, "offline": {"enabled": true, "interval": 5}, "intervalSeconds": 60, "message": "Offline note"}, 1, {"message": ""}]""";
        BotMigrationPlan timerPlan = await importer.PreviewAsync(new(LegacyBotSource.StreamElements, RawTextPayload: bareTimers), ct);
        _ = timerPlan.Timers.Should().ContainSingle().Which.StreamStatusRequirement.Should().Be(StreamStatusRequirement.OfflineOnly);

        const string badPoints = """{"points": "notarray"}""";
        _ = (await importer.PreviewAsync(new(LegacyBotSource.StreamElements, RawTextPayload: badPoints), ct)).Viewers.Should().BeEmpty();

        const string mixedPoints = """{"points": [1, {"username": " "}, {"username": "alice", "points": 10}]}""";
        _ = (await importer.PreviewAsync(new(LegacyBotSource.StreamElements, RawTextPayload: mixedPoints), ct)).Viewers.Should().ContainSingle();
    }

    /// <summary>
    /// Verifies <see cref="StreamlabsChatbotImporter.PreviewAsync"/> handles invalid roots, dictionary commands,
    /// numeric permissions, timer interval units, cooldown minutes, object viewers, and invalid rank entries.
    /// </summary>
    [Fact]
    [Trait("Member", "StreamlabsChatbotImporter.PreviewAsync")]
    public async Task StreamlabsChatbotImporterPreviewAsyncWhenGivenEdgeShapesHandlesAllBranches()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        StreamlabsChatbotImporter importer = new(_tagConverter, _slashAnalyzer);

        _ = (await importer.PreviewAsync(new(LegacyBotSource.Streamlabs, RawTextPayload: "123"), ct))
            .Diagnostics.Should().ContainSingle(static d => d.Code == BotMigrationDiagnosticCode.MalformedRow);

        const string bundle = """
        {
          "data": {
            "commands": {
              " ": {"response": "skip"},
              "raidit": {"response": "/raid bob", "permission": 1, "userCooldownMinutes": 2},
              "p2": {"response": "hi", "permission": 2},
              "p3": {"response": "hi", "permission": 3},
              "p4": {"response": "hi", "permission": 4},
              "p5": {"response": "hi", "permission": 5},
              "p6": {"response": "hi", "permission": 6},
              "p9": {"response": "hi", "permission": 9}
            },
            "timers": [
              1,
              {"response": " "},
              {"intervalSeconds": 30, "response": "s"},
              {"intervalMinutes": 2, "response": "m"},
              {"response": "def"},
              {"interval": 25, "intervalUnit": "sec", "response": "u"}
            ],
            "currency": {
              "alice": {"points": 100},
              "bob": 250,
              "empty": {"points": 0}
            },
            "viewers": [1, {"username": " "}],
            "ranks": [1, {"title": " "}, {"title": "Pro", "hours": 5}]
          }
        }
        """;
        BotMigrationPlan plan = await importer.PreviewAsync(new(LegacyBotSource.Streamlabs, RawTextPayload: bundle), ct);
        _ = plan.Commands.Should().HaveCount(7);
        _ = plan.Commands.Single(static c => c.Trigger == "raidit").UserCooldownSeconds.Should().Be(120);
        _ = plan.Timers.Should().HaveCount(4);
        _ = plan.Viewers.Should().HaveCount(3);
        _ = plan.Ranks.Should().ContainSingle().Which.Title.Should().Be("Pro");
    }

    /// <summary>
    /// Verifies <see cref="FirebotImporter.PreviewAsync"/> handles bare command arrays, invalid roots,
    /// dictionary sections, inline commands, conditional <c>or</c>/<c>else</c>, HTTP content type,
    /// sound volume/duration, counter game category, unsupported effects, and multi-outcome state tracking.
    /// </summary>
    [Fact]
    [Trait("Member", "FirebotImporter.PreviewAsync")]
    public async Task FirebotImporterPreviewAsyncWhenGivenEdgeShapesHandlesAllBranches()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FirebotImporter importer = new(_tagConverter, _slashAnalyzer);

        _ = (await importer.PreviewAsync(new(LegacyBotSource.Firebot, RawTextPayload: "123"), ct))
            .Diagnostics.Should().ContainSingle(static d => d.Code == BotMigrationDiagnosticCode.MalformedRow);

        _ = (await importer.PreviewAsync(new(LegacyBotSource.Firebot, RawTextPayload: """[{"trigger": "inline", "response": "hi"}]"""), ct))
            .Commands.Should().ContainSingle();

        const string bundle = """
        {
          "customCommands": {
            "customCommands": {
              "nested": {"response": "(onlineonly) (requireargs 1) hi"}
            }
          },
          "commands": {
            " ": {"response": "skip"},
            "combo": {
              "restrictionData": {
                "restrictions": [
                  {"type": "other"},
                  {"type": "firebot:permissions", "roleIds": []},
                  {"type": "firebot:permissions", "roleIds": ["moderator"]}
                ]
              },
              "effects": [
                123,
                {"type": "firebot:chat", "message": "(onlineonly) (requireargs 1) first"},
                {"type": "firebot:chat", "message": "(requireargs 3) second"},
                {"type": "firebot:http-request", "url": "https://api.example.com", "body": "{}", "contentType": "application/json"},
                {"type": "firebot:play-sound", "filepath": "a.wav", "durationSeconds": 2.5, "volume": 0.8},
                {"type": "firebot:update-counter", "counterName": "deaths", "delta": 2, "gameCategory": "Chess"},
                {"type": "firebot:unknown-effect"},
                {
                  "type": "firebot:conditional-effects",
                  "conditions": [1, {"left": "a", "right": "b", "operator": "==", "combinator": "or"}],
                  "thenEffects": [{"type": "firebot:chat", "message": "t"}],
                  "elseEffects": [{"type": "firebot:chat", "message": "e"}]
                }
              ]
            }
          },
          "timers": {
            "t1": {"effects": [{"type": "firebot:delay", "delay": 1}]},
            "t2": {"message": "Timer msg"}
          },
          "quotes": {
            "q1": {"text": "Quoted!"}
          },
          "viewers": {
            "alice": {"currency": {"coins": 77}},
            "empty": {"username": " "}
          },
          "ranks": {
            "bad": 123,
            "blank": {"title": " "},
            "r1": {"title": "Hero", "hours": 3}
          }
        }
        """;
        BotMigrationPlan plan = await importer.PreviewAsync(new(LegacyBotSource.Firebot, RawTextPayload: bundle), ct);
        _ = plan.Commands.Should().HaveCount(2);
        _ = plan.Commands.Single(static c => c.Trigger == "combo").MinRequiredArgs.Should().BeNull();
        _ = plan.Timers.Should().ContainSingle();
        _ = plan.Quotes.Should().ContainSingle();
        _ = plan.Viewers.Should().ContainSingle().Which.Points.Should().Be(77);
        _ = plan.Ranks.Should().ContainSingle().Which.Title.Should().Be("Hero");
    }

    /// <summary>
    /// Verifies <see cref="MixItUpImporter.PreviewAsync"/> handles bare command arrays, invalid roots,
    /// inline responses, conditional fallback fields and <c>elseActions</c>, timers with <c>ChatAction</c>,
    /// object viewers, and unsupported actions.
    /// </summary>
    [Fact]
    [Trait("Member", "MixItUpImporter.PreviewAsync")]
    public async Task MixItUpImporterPreviewAsyncWhenGivenEdgeShapesHandlesAllBranches()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        MixItUpImporter importer = new(_tagConverter, _slashAnalyzer);

        _ = (await importer.PreviewAsync(new(LegacyBotSource.MixItUp, RawTextPayload: "123"), ct))
            .Diagnostics.Should().ContainSingle(static d => d.Code == BotMigrationDiagnosticCode.MalformedRow);

        _ = (await importer.PreviewAsync(new(LegacyBotSource.MixItUp, RawTextPayload: """[1, {"triggers": []}, {"triggers": [" "]}, {"triggers": ["inline"], "response": "hi"}]"""), ct))
            .Commands.Should().ContainSingle();

        const string bundle = """
        {
          "commands": [
            {
              "triggers": ["full"],
              "actions": [
                1,
                {"$type": "ChatAction", "message": "(onlineonly) hello"},
                {"$type": "WebRequestAction", "url": "https://api.example.com", "body": "{}", "contentType": "application/json"},
                {"$type": "SoundAction", "filePath": "s.mp3", "durationSeconds": 1.5},
                {"$type": "UnknownAction"},
                {
                  "$type": "ConditionalAction",
                  "value1": "$arg1",
                  "value2": "yes",
                  "operator": "==",
                  "thenActions": [{"$type": "ChatAction", "message": "ok"}],
                  "elseActions": [{"$type": "ChatAction", "message": "no"}]
                },
                {
                  "$type": "ConditionalAction",
                  "clauses": [1, {"value1": "a", "value2": "b"}]
                }
              ]
            }
          ],
          "timers": [
            1,
            {"actions": [{"$type": "ChatAction", "chatMessage": "from action"}], "intervalMinutes": 2},
            {"actions": [{"$type": "WaitAction"}]}
          ],
          "viewers": {
            " ": 1,
            "alice": 99
          },
          "ranks": [1, {"title": " "}, {"title": "Ace", "hours": 4}]
        }
        """;
        BotMigrationPlan plan = await importer.PreviewAsync(new(LegacyBotSource.MixItUp, RawTextPayload: bundle), ct);
        _ = plan.Commands.Should().ContainSingle().Which.StreamStatusRequirement.Should().Be(StreamStatusRequirement.Both);
        _ = plan.Timers.Should().ContainSingle().Which.IntervalSeconds.Should().Be(120);
        _ = plan.Viewers.Should().ContainSingle().Which.Points.Should().Be(99);
        _ = plan.Ranks.Should().ContainSingle().Which.Title.Should().Be("Ace");

        BotMigrationPlan emptyCurrPlan = await importer.PreviewAsync(new(LegacyBotSource.MixItUp, RawTextPayload: """{"currency": [1, {"username": " "}]}"""), ct);
        _ = emptyCurrPlan.Viewers.Should().BeEmpty();
    }

    /// <summary>
    /// Verifies <see cref="StreamerBotImporter.PreviewAsync"/> handles non-object roots, invalid <c>SBAE</c> Base64,
    /// linked broadcaster-only actions, inline privileged slash commands, <c>elseSubActions</c>,
    /// HTTP content types, sound metadata, unsupported sub-actions, and explicit sub-action platforms.
    /// </summary>
    [Fact]
    [Trait("Member", "StreamerBotImporter.PreviewAsync")]
    public async Task StreamerBotImporterPreviewAsyncWhenGivenEdgeShapesHandlesAllBranches()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        StreamerBotImporter importer = new(_tagConverter, _slashAnalyzer);

        _ = (await importer.PreviewAsync(new(LegacyBotSource.StreamerBot, RawTextPayload: "123"), ct))
            .Diagnostics.Should().ContainSingle(static d => d.Code == BotMigrationDiagnosticCode.MalformedRow);

        Func<Task> badSbaeAct = async () => _ = await importer.PreviewAsync(
            new(LegacyBotSource.StreamerBot, RawTextPayload: "SBAE%%%invalid%%%"),
            ct).ConfigureAwait(false);
        _ = await badSbaeAct.Should().ThrowAsync<InvalidDataException>();

        const string bundle = """
        {
          "data": {
            "actions": [
              1,
              {
                "id": "act-1",
                "name": "Raid",
                "subActions": [
                  1,
                  {"type": "SendMessage", "platform": "twitch", "message": "/raid bob"},
                  {"type": "FetchUrl", "url": "https://api.example.com", "body": "{}", "contentType": "application/json"},
                  {"type": "PlaySound", "soundFile": "a.wav", "volume": 0.5, "durationSeconds": 2},
                  {"type": "UnknownSubAction"},
                  {
                    "type": "LogicIf",
                    "variableName": "a",
                    "value": "b",
                    "elseSubActions": [{"type": "SendMessage", "message": "else msg"}]
                  }
                ]
              }
            ],
            "commands": [
              1,
              {"commands": []},
              {"commands": [" "]},
              {"commands": ["linkedraid"], "actionId": "act-1"},
              {"commands": ["inlineraid"], "message": "/raid carol"}
            ],
            "timers": [1, {"message": " "}, {"name": "t1", "message": "hi"}]
          }
        }
        """;
        BotMigrationPlan plan = await importer.PreviewAsync(new(LegacyBotSource.StreamerBot, RawTextPayload: bundle), ct);
        _ = plan.Commands.Should().HaveCount(2);
        _ = plan.Commands.Should().OnlyContain(static c => c.RequiredDesignations == PlatformUserDesignations.Broadcaster);
        _ = plan.Timers.Should().ContainSingle();
    }

    #endregion ThirdPartyImporters

    #region Private Helpers

    /// <summary>
    /// Builds a migration plan exercising every category, metadata field, override key, and promotion branch.
    /// </summary>
    /// <returns>The constructed <see cref="BotMigrationPlan"/>.</returns>
    private static BotMigrationPlan BuildComprehensivePlan() => new(
        Source: LegacyBotSource.PhantomBot,
        SourceLabel: "Coverage",
        Commands:
        [
            new ImportedCommandPlan(
                ItemKey: "command:meta",
                Trigger: "meta",
                ResponseTemplate: "hello",
                Aliases: ["m"],
                RequiredDesignations: PlatformUserDesignations.Moderator,
                LockModeratorEdits: true,
                AllowedUsers: ["alice"],
                AllowedGames: ["Chess"],
                MinRequiredArgs: 2,
                Metadata: new Dictionary<string, string>(StringComparer.Ordinal) { ["custom_k"] = "v" }),
            new ImportedCommandPlan(
                ItemKey: "command:fallbackpromo",
                Trigger: "fallbackpromo",
                ResponseTemplate: "promoted",
                Aliases: []),
            new ImportedCommandPlan(
                ItemKey: "command:blank",
                Trigger: "   ",
                ResponseTemplate: "skip",
                Aliases: []),
            new ImportedCommandPlan(
                ItemKey: "command:promo_bc",
                Trigger: "promo_bc",
                ResponseTemplate: "/raid bob",
                Aliases: [],
                PromoteToActionBlock: true,
                RequiredActionPermissionKey: "action.twitch.raids.start",
                BroadcasterOnly: true,
                PromotedActionBlocks: [new PlatformActionBlock("twitch.api.raids.start", new Dictionary<string, string>())]),
        ],
        Timers:
        [
            new ImportedTimerPlan("timer:1", "Pool", "msg1", 60, CommandTrigger: "trig1"),
            new ImportedTimerPlan("timer:2", "Pool", "msg2", 60, CommandTrigger: "   "),
        ],
        Counters: [new ImportedCounterPlan("counter:1", "deaths", 5, CounterScopeMode.Global)],
        Quotes: [new ImportedQuotePlan("quote:1", "Ship it", "Alice", "Coding", CreatedAtUtc: null)],
        Secrets:
        [
            new ImportedSecretPlan("secret:by_key", "key_name", "v1", []),
            new ImportedSecretPlan("secret:other", "By_Orig", "v2", []),
            new ImportedSecretPlan("secret:by_empty", "by_empty", "v3", []),
        ],
        Viewers:
        [
            new ImportedViewerProfilePlan("viewer:1", "twitch", " ", "Alice", "Alice", Points: 100, WatchTimeSeconds: 600, Xp: 50),
        ],
        Ranks: [new ImportedRankTierPlan("rank:1", 10, "Regular")],
        KeyValues: [new ImportedKeyValuePlan("kv:1", "tbl", "sec", "var", "val")],
        ActionBlocks:
        [
            new ImportedActionBlockPlan(
                "ab:mod",
                "Mod Profile",
                "Mod Task",
                new ProfileTriggerDefinition { TriggerId = BuiltInTriggerIds.ExternalTriggerInvoked },
                [new SendMessageActionBlock("mod")],
                RequiredPermissionKey: "action.mod",
                BroadcasterOnly: false),
            new ImportedActionBlockPlan(
                "ab:bc",
                "BC Profile",
                "BC Task",
                new ProfileTriggerDefinition { TriggerId = BuiltInTriggerIds.ExternalTriggerInvoked },
                [new SendMessageActionBlock("bc")],
                RequiredPermissionKey: "action.bc",
                BroadcasterOnly: true),
        ],
        Diagnostics: [],
        SkippedTables: []);

    /// <summary>
    /// Compresses UTF-8 text into GZip bytes.
    /// </summary>
    /// <param name="text">Input text.</param>
    /// <returns>GZip-compressed bytes.</returns>
    private static byte[] CompressGzip(string text)
    {
        using MemoryStream ms = new();
        using (GZipStream gz = new(ms, CompressionLevel.Fastest, leaveOpen: true))
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            gz.Write(bytes, 0, bytes.Length);
        }

        return ms.ToArray();
    }

    /// <summary>
    /// Fake live database datastore reader yielding a fixed sequence of rows.
    /// </summary>
    /// <param name="rows">Predefined rows to emit.</param>
    private sealed class FakeLiveDatabaseReader(IReadOnlyList<ImportedTableRow> rows) : ILiveDatabaseDatastoreReader
    {
        /// <inheritdoc/>
        public IAsyncEnumerable<ImportedTableRow> ReadTablesAsync(
            LiveDatabaseKind kind,
            string connectionString,
            IReadOnlyList<string>? tableFilter = null,
            CancellationToken cancellationToken = default) => this.StreamRowsAsync(cancellationToken);

        /// <inheritdoc/>
        public IAsyncEnumerable<ImportedTableRow> ReadSqliteStreamAsync(
            Stream sqliteStream,
            IReadOnlyList<string>? tableFilter = null,
            CancellationToken cancellationToken = default) => this.StreamRowsAsync(cancellationToken);

        /// <inheritdoc/>
        public IAsyncEnumerable<ImportedTableRow> ReadSqliteFileAsync(
            string filePath,
            IReadOnlyList<string>? tableFilter = null,
            CancellationToken cancellationToken = default) => this.StreamRowsAsync(cancellationToken);

        /// <summary>
        /// Streams the predefined rows asynchronously.
        /// </summary>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>Async row stream.</returns>
        private async IAsyncEnumerable<ImportedTableRow> StreamRowsAsync([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.Yield();
            foreach (ImportedTableRow row in rows)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return row;
            }
        }
    }

    /// <summary>
    /// Minimal in-memory implementation of all migration target stores for coverage tests.
    /// </summary>
    private sealed class CoverageMigrationStores :
        ICommandRepository,
        IPermissionStore,
        ITimerRepository,
        ICounterStore,
        IQuoteStore,
        ISecretVault,
        IViewerProfileStore,
        ILoyaltySettingsStore,
        IWorkspaceKeyValueStore,
        IActionBlockStore
    {
        /// <summary>Stored custom commands.</summary>
        public List<CustomCommand> Commands { get; } = [];

        /// <summary>Stored permission groups.</summary>
        public List<PermissionGroup> Groups { get; } = [];

        /// <summary>Stored permission grants.</summary>
        public List<PermissionGrant> Grants { get; } = [];

        /// <summary>Stored timers.</summary>
        public List<WorkspaceTimer> Timers { get; } = [];

        /// <summary>Stored counters.</summary>
        public Dictionary<(string, CounterScopeMode, string), WorkspaceCounterInfo> Counters { get; } = [];

        /// <summary>Stored quotes.</summary>
        public List<WorkspaceQuote> Quotes { get; } = [];

        /// <summary>Stored secrets keyed by secret name.</summary>
        public Dictionary<string, (string Value, List<string> Hosts)> Secrets { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Stored viewer profiles keyed by lowercase login.</summary>
        public Dictionary<string, ViewerLoyaltyProfile> Viewers { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Stored loyalty settings.</summary>
        public WorkspaceLoyaltySettings? LoyaltySettings { get; set; }

        /// <summary>Stored key-value entries.</summary>
        public Dictionary<(string, string, string), string> KeyValues { get; } = [];

        /// <summary>Stored Action Block tasks.</summary>
        public List<WorkspaceActionBlockTask> Tasks { get; } = [];

        /// <summary>Stored Action Block profiles.</summary>
        public List<WorkspaceActionBlockProfile> Profiles { get; } = [];

        /// <summary>Creates a <see cref="BotMigrationService"/> wired to this fake store set.</summary>
        /// <returns>Configured <see cref="BotMigrationService"/>.</returns>
        public BotMigrationService CreateService() => new([], this, this, this, this, this, this, this, this, this, this);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<CustomCommand>> GetCommandsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<CustomCommand>>(this.Commands);

        /// <inheritdoc/>
        public ValueTask<CustomCommand?> GetByTriggerAsync(Guid workspaceId, string trigger, CancellationToken cancellationToken = default) => ValueTask.FromResult(this.Commands.FirstOrDefault(c => string.Equals(c.Trigger, trigger, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc/>
        public ValueTask UpsertAsync(CustomCommand command, CancellationToken cancellationToken = default)
        {
            _ = this.Commands.RemoveAll(c => c.Id == command.Id);
            this.Commands.Add(command);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        ValueTask ICommandRepository.DeleteAsync(Guid workspaceId, Guid commandId, CancellationToken cancellationToken) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask SeedBuiltInWorkspaceGroupsAsync(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            if (this.Groups.Count == 0)
            {
                string[] designations = ["broadcaster", "moderator", "vip", "subscriber", "regular", "follower", "everyone"];
                foreach (string designation in designations)
                {
                    this.Groups.Add(new PermissionGroup { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, Name = designation, MappedPlatformDesignation = designation });
                }
            }

            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGroup>> GetGroupsAsync(Guid? workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionGroup>>(this.Groups);

        /// <inheritdoc/>
        public ValueTask SetGrantAsync(Guid groupId, string permissionKey, PermissionState state, CancellationToken cancellationToken = default)
        {
            _ = this.Grants.RemoveAll(g => g.GroupId == groupId && string.Equals(g.PermissionKey, permissionKey, StringComparison.OrdinalIgnoreCase));
            this.Grants.Add(new PermissionGrant { Id = Guid.CreateVersion7(), GroupId = groupId, PermissionKey = permissionKey, State = state });
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGrant>> GetGrantsAsync(Guid groupId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PermissionState> EvaluatePermissionAsync(Guid workspaceId, IReadOnlyCollection<Guid> groupIds, string permissionKey, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<Workspace?> GetWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGroup>> GetGlobalGroupsForWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask AssignWorkspaceToGlobalGroupAsync(Guid workspaceId, Guid globalGroupId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask RemoveWorkspaceFromGlobalGroupAsync(Guid workspaceId, Guid globalGroupId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Guid>> GetUserGroupIdsAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<UserPermissionOverride>> GetUserOverridesAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatformRoleRoster?> GetPlatformRoleRosterAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PermissionGroup> UpsertGroupAsync(PermissionGroup group, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask DeleteGroupAsync(Guid groupId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask SetGrantsBatchAsync(Guid groupId, IReadOnlyDictionary<string, PermissionState> grants, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PermissionGroup> SeedDefaultGlobalGroupAsync(IReadOnlyCollection<string>? enabledDangerousFeatureKeys = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGroupMember>> GetGroupMembersAsync(Guid groupId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask AddGroupMemberAsync(PermissionGroupMember member, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask RemoveGroupMemberAsync(Guid groupId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask SetUserOverrideAsync(UserPermissionOverride userOverride, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask UpsertRoleRosterAsync(WorkspacePlatformRoleRoster entry, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceTimer>> GetTimersAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspaceTimer>>(this.Timers);

        /// <inheritdoc/>
        public ValueTask<WorkspaceTimer?> GetByIdAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspaceTimer?> GetByCommandTriggerAsync(Guid workspaceId, string trigger, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspaceTimer> UpsertAsync(WorkspaceTimer timer, CancellationToken cancellationToken = default)
        {
            _ = this.Timers.RemoveAll(t => t.Id == timer.Id);
            this.Timers.Add(timer);
            return ValueTask.FromResult(timer);
        }

        /// <inheritdoc/>
        ValueTask ITimerRepository.DeleteAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspaceCounterInfo?> GetAsync(Guid workspaceId, string counterName, CounterScopeMode scopeMode = CounterScopeMode.Global, string gameCategory = "", CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Counters.TryGetValue((counterName, scopeMode, gameCategory), out WorkspaceCounterInfo? c) ? c : null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceCounterInfo>> GetAllAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspaceCounterInfo> AdjustAsync(Guid workspaceId, string counterName, long delta, CounterScopeMode scopeMode = CounterScopeMode.Global, string gameCategory = "", CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspaceCounterInfo> SetAsync(Guid workspaceId, string counterName, long value, CounterScopeMode scopeMode = CounterScopeMode.Global, string gameCategory = "", CancellationToken cancellationToken = default)
        {
            WorkspaceCounterInfo info = new(Guid.CreateVersion7(), workspaceId, counterName, scopeMode, gameCategory, value, DateTimeOffset.UtcNow);
            this.Counters[(counterName, scopeMode, gameCategory)] = info;
            return ValueTask.FromResult(info);
        }

        /// <inheritdoc/>
        public ValueTask<bool> DeleteAsync(Guid workspaceId, string counterName, CounterScopeMode scopeMode = CounterScopeMode.Global, string gameCategory = "", CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspaceQuote> AddQuoteAsync(Guid workspaceId, string text, string authorDisplayName, string? gameCategory, DateTimeOffset createdAtUtc, CancellationToken cancellationToken = default)
        {
            WorkspaceQuote quote = new()
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                QuoteNumber = this.Quotes.Count + 1,
                Text = text,
                AuthorDisplayName = authorDisplayName,
                GameCategory = gameCategory,
                CreatedAtUtc = createdAtUtc,
            };
            this.Quotes.Add(quote);
            return ValueTask.FromResult(quote);
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceQuote>> ListAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspaceQuote>>(this.Quotes);

        /// <inheritdoc/>
        public ValueTask<WorkspaceQuote?> GetByNumberAsync(Guid workspaceId, int quoteNumber, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceQuote>> SearchAsync(Guid workspaceId, string query, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspaceQuote?> EditQuoteAsync(Guid workspaceId, int quoteNumber, string newText, CancellationToken cancellationToken = default)
        {
            WorkspaceQuote? found = this.Quotes.FirstOrDefault(q => q.QuoteNumber == quoteNumber);
            found?.Text = newText;

            return ValueTask.FromResult(found);
        }

        /// <inheritdoc/>
        public ValueTask<bool> DeleteQuoteAsync(Guid workspaceId, int quoteNumber, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<string?> GetSecretValueAsync(Guid workspaceId, string secretName, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask SetSecretAsync(Guid workspaceId, string secretName, string plaintextValue, IReadOnlyCollection<string> allowedHostPatterns, DateTimeOffset? expiresAtUtc = null, CancellationToken cancellationToken = default)
        {
            this.Secrets[secretName] = (plaintextValue, [.. allowedHostPatterns]);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<bool> DeleteSecretAsync(Guid workspaceId, string secretName, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceSecretMetadata>> GetSecretsMetadataAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceSecretMetadata>>([.. this.Secrets.Select(s => new WorkspaceSecretMetadata(Guid.Empty, workspaceId, s.Key, s.Value.Hosts, CredentialStatus.Active, null, false, DateTimeOffset.UtcNow, true))]);

        /// <inheritdoc/>
        public ValueTask UpdateSecretPolicyAsync(Guid workspaceId, string secretName, IReadOnlyCollection<string> allowedHostPatterns, DateTimeOffset? expiresAtUtc = null, string? newPlaintextValue = null, bool broadcasterConfirmed = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<SecretResolutionResult> ResolveForHostAsync(Guid workspaceId, string secretName, Uri targetUri, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileByLoginAsync(Guid workspaceId, string platformId, string login, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Viewers.TryGetValue(login, out ViewerLoyaltyProfile? p) ? p : null);

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> GetOrCreateProfileAsync(Guid workspaceId, string platformId, string platformUserId, string login, string displayName, CancellationToken cancellationToken = default)
        {
            if (!this.Viewers.TryGetValue(login, out ViewerLoyaltyProfile? p))
            {
                p = new ViewerLoyaltyProfile(Guid.CreateVersion7(), workspaceId, platformId, platformUserId, login, displayName, 0, 0, 0, DateTimeOffset.UtcNow);
                this.Viewers[login] = p;
            }

            return ValueTask.FromResult(p);
        }

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> SetPointsAsync(Guid workspaceId, string platformId, string platformUserId, long points, CancellationToken cancellationToken = default)
        {
            ViewerLoyaltyProfile p = this.Viewers[platformUserId] with { Points = points };
            this.Viewers[platformUserId] = p;
            return ValueTask.FromResult(p);
        }

        /// <inheritdoc/>
        public ValueTask AddWatchTimeAndXpAsync(Guid workspaceId, string platformId, string platformUserId, long watchTimeSecondsDelta, long chatXpDelta, CancellationToken cancellationToken = default)
        {
            ViewerLoyaltyProfile p = this.Viewers[platformUserId];
            this.Viewers[platformUserId] = p with { WatchTimeSeconds = p.WatchTimeSeconds + watchTimeSecondsDelta, ChatXp = p.ChatXp + chatXpDelta };
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<ViewerLoyaltyProfile>> GetTopByPointsAsync(Guid workspaceId, int count = 10, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> AdjustPointsAsync(Guid workspaceId, string platformId, string platformUserId, long delta, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<bool> TrySpendPointsAsync(Guid workspaceId, string platformId, string platformUserId, long cost, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask FlushIdentityUpdatesAsync(IReadOnlyList<ViewerIdentityFlushItem> items, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask FlushTelemetryDeltasAsync(IReadOnlyList<ViewerTelemetryFlushItem> items, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<FollowRecordResult> RecordFollowAsync(Guid workspaceId, string platformId, string platformUserId, string? login, string? displayName, DateTimeOffset followedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<bool> HasEverFollowedAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PointTransferResult> TryTransferPointsAsync(Guid workspaceId, string platformId, string fromPlatformUserId, string toPlatformUserId, long amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PointTransferResult> TryTransferPointsAsync(Guid workspaceId, string fromPlatformId, string fromPlatformUserId, string toPlatformId, string toPlatformUserId, long amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<Guid?> ResolveProfileIdAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerIdentity>> GetIdentitiesAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerProfile?> GetCanonicalProfileAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerIdentityLinkResult> ConnectIdentityAsync(Guid workspaceId, Guid targetProfileId, string platformId, string platformUserId, string? login, string? displayName, DateTimeOffset linkedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerIdentityUnlinkResult> DisconnectIdentityAsync(Guid workspaceId, Guid viewerProfileId, string platformId, string platformUserId, DateTimeOffset unlinkedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<InactivityDecayResult> ApplyInactivityDecayAsync(Guid workspaceId, DateTimeOffset inactiveBeforeUtc, LoyaltyDecayMode mode, decimal decayValue, long floorPoints, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerProfileMergeResult> MergeProfilesAsync(Guid workspaceId, string sourcePlatformId, string sourcePlatformUserId, string targetPlatformId, string targetPlatformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerDataErasureResult> DeleteViewerDataAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltySettings?> GetAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(this.LoyaltySettings);

        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltySettings> GetOrDefaultAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.LoyaltySettings ?? new WorkspaceLoyaltySettings { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId });

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Guid>> GetAllEnabledWorkspaceIdsAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltySettings> UpsertAsync(WorkspaceLoyaltySettings settings, CancellationToken cancellationToken = default)
        {
            this.LoyaltySettings = settings;
            return ValueTask.FromResult(settings);
        }

        /// <inheritdoc/>
        public ValueTask<string?> GetStringAsync(Guid workspaceId, string table, string section, string variable, string? defaultValue = null, CancellationToken ct = default) =>
            ValueTask.FromResult(this.KeyValues.TryGetValue((table, section, variable), out string? val) ? val : defaultValue);

        /// <inheritdoc/>
        public ValueTask SetAsync<T>(Guid workspaceId, string table, string section, string variable, T value, CancellationToken ct = default)
        {
            this.KeyValues[(table, section, variable)] = value?.ToString() ?? string.Empty;
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<bool> GetBoolAsync(Guid workspaceId, string table, string section, string variable, bool defaultValue = false, CancellationToken ct = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<int> GetIntAsync(Guid workspaceId, string table, string section, string variable, int defaultValue = 0, CancellationToken ct = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<long> GetLongAsync(Guid workspaceId, string table, string section, string variable, long defaultValue = 0, CancellationToken ct = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<float> GetFloatAsync(Guid workspaceId, string table, string section, string variable, float defaultValue = 0, CancellationToken ct = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<double> GetDoubleAsync(Guid workspaceId, string table, string section, string variable, double defaultValue = 0, CancellationToken ct = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<long> IncrementLongAsync(Guid workspaceId, string table, string section, string variable, long delta = 1, CancellationToken ct = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<bool> DeleteAsync(Guid workspaceId, string table, string section, string variable, CancellationToken ct = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<string>> GetKeysAsync(Guid workspaceId, string table, string section, CancellationToken ct = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceActionBlockTask>> GetTasksAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockTask>>(this.Tasks);

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockTask?> GetTaskByIdAsync(Guid workspaceId, Guid taskId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockTask?> GetTaskByNameAsync(Guid workspaceId, string name, CancellationToken cancellationToken = default) => ValueTask.FromResult(this.Tasks.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockTask> UpsertTaskAsync(WorkspaceActionBlockTask task, CancellationToken cancellationToken = default)
        {
            _ = this.Tasks.RemoveAll(t => t.Id == task.Id);
            this.Tasks.Add(task);
            return ValueTask.FromResult(task);
        }

        /// <inheritdoc/>
        public ValueTask<bool> DeleteTaskAsync(Guid workspaceId, Guid taskId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceActionBlockProfile>> GetProfilesAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockProfile>>(this.Profiles);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceActionBlockProfile>> GetAllProfilesAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockProfile>>(this.Profiles);

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockProfile?> GetProfileByIdAsync(Guid workspaceId, Guid profileId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockProfile?> GetProfileByNameAsync(Guid workspaceId, string name, CancellationToken cancellationToken = default) => ValueTask.FromResult(this.Profiles.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockProfile> UpsertProfileAsync(WorkspaceActionBlockProfile profile, CancellationToken cancellationToken = default)
        {
            _ = this.Profiles.RemoveAll(p => p.Id == profile.Id);
            this.Profiles.Add(profile);
            return ValueTask.FromResult(profile);
        }

        /// <inheritdoc/>
        public ValueTask<bool> SetProfileEnabledAsync(Guid workspaceId, Guid profileId, bool isEnabled, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<bool> DeleteProfileAsync(Guid workspaceId, Guid profileId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    #endregion Private Helpers
}
