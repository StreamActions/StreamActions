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
using StreamActions.Core.Migration;
using StreamActions.Core.Migration.Importers;
using StreamActions.Core.Migration.Readers;
using System.IO.Compression;
using System.Text;
using Xunit;

namespace StreamActions.Core.Tests.Migration;

/// <summary>
/// Unit tests for <see cref="BoundedDecompressionStream"/>, <see cref="H2SqlDumpReader"/>,
/// <see cref="SqlDumpReader"/>, <see cref="PhantomBotCsvReader"/>, and <see cref="PhantomBotDatastoreImporter"/>.
/// </summary>
public sealed class PhantomBotDatastoreImporterTests
{
    #region BoundedDecompressionStream

    /// <summary>
    /// Verifies that reading within the configured limit succeeds and reading past the cap throws <see cref="InvalidDataException"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "BoundedDecompressionStream")]
    public async Task ReadAsyncWhenStreamExceedsCapThrowsInvalidDataException()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        byte[] payload = new byte[128];
        Array.Fill(payload, (byte)'A');

        using MemoryStream rawOk = new(payload);
        BoundedDecompressionStream okStream = new(rawOk, maxDecompressedBytes: 128, leaveOpen: true);
        await using (okStream.ConfigureAwait(false))
        {
            byte[] buf = new byte[256];
            int total = await okStream.ReadAsync(buf, ct);
            _ = total.Should().Be(128);
            _ = okStream.TotalBytesRead.Should().Be(128);
        }

        using MemoryStream rawTooBig = new(payload);
        BoundedDecompressionStream cappedStream = new(rawTooBig, maxDecompressedBytes: 64, leaveOpen: true);
        await using (cappedStream.ConfigureAwait(false))
        {
            Func<Task> act = async () =>
            {
                byte[] buf = new byte[128];
                _ = await cappedStream.ReadAsync(buf, ct).ConfigureAwait(false);
            };

            _ = await act.Should().ThrowAsync<InvalidDataException>();
        }
    }

    #endregion BoundedDecompressionStream

    #region H2SqlDumpReader

    /// <summary>
    /// Verifies H2 <c>.h2.sql.gz</c> parsing including <c>CREATE CACHED TABLE</c>, SQL quote escapes, and <c>STRINGDECODE</c> escapes.
    /// </summary>
    [Fact]
    [Trait("Member", "H2SqlDumpReader")]
    public async Task ReadRowsAsyncWhenGzipH2DumpContainsStringDecodeDecodesAllEscapes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        const string sql = """
            CREATE CACHED TABLE PUBLIC.PHANTOMBOT_COMMAND(
                SECTION VARCHAR(255) NOT NULL,
                VARIABLE VARCHAR(255) NOT NULL,
                VALUE VARCHAR(8192),
                PRIMARY KEY(SECTION, VARIABLE)
            );
            INSERT INTO PUBLIC.PHANTOMBOT_COMMAND VALUES
                ('default', 'greet', STRINGDECODE('Line1\nLine2\r\t''quoted'' \"double\" \\slash \u2603 \101')),
                ('default', 'plain', 'It''s fine');
            """;

        using MemoryStream compressed = CompressGzip(sql);
        List<ImportedTableRow> rows = [];
        await foreach (ImportedTableRow row in H2SqlDumpReader.ReadRowsAsync(compressed, cancellationToken: ct))
        {
            rows.Add(row);
        }

        _ = rows.Should().HaveCount(2);
        _ = rows[0].TableName.Should().Be("PHANTOMBOT_COMMAND");
        _ = rows[0].Values["value"].Should().Be("Line1\nLine2\r\t'quoted' \"double\" \\slash \u2603 A");
        _ = rows[1].Values["value"].Should().Be("It's fine");
    }

    /// <summary>
    /// Verifies that an H2 GZip dump exceeding <c>maxDecompressedBytes</c> fails with <see cref="InvalidDataException"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "H2SqlDumpReader")]
    public async Task ReadRowsAsyncWhenGzipH2DumpExceedsByteCapThrowsInvalidDataException()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string bigSql = $"CREATE MEMORY TABLE phantombot_command(section VARCHAR, variable VARCHAR, value VARCHAR);\nINSERT INTO phantombot_command VALUES ('default', 'big', '{new string('x', 2048)}');";
        using MemoryStream compressed = CompressGzip(bigSql);

        Func<Task> act = async () =>
        {
            await foreach (ImportedTableRow _ in H2SqlDumpReader.ReadRowsAsync(compressed, isGzip: true, maxDecompressedBytes: 256, cancellationToken: ct).ConfigureAwait(false))
            {
            }
        };

        _ = await act.Should().ThrowAsync<InvalidDataException>();
    }

    #endregion H2SqlDumpReader

    #region SqlDumpReader

    /// <summary>
    /// Verifies MySQL/MariaDB JOOQ dump parsing with backticks, escaped quotes, newlines, tabs, backslashes, and <c>NULL</c>.
    /// </summary>
    [Fact]
    [Trait("Member", "SqlDumpReader")]
    public async Task ReadRowsAsyncWhenMySqlJooqDumpProvidedParsesEscapesAndNulls()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        const string mysqlDump = """
            # MySQL dump
            CREATE TABLE `phantombot_command` (
              `section` varchar(255) NOT NULL,
              `variable` varchar(255) NOT NULL,
              `value` text
            ) ENGINE=InnoDB;
            INSERT INTO `phantombot_command` (`section`, `variable`, `value`) VALUES
              ('default', 'escaped', 'it\'s \"cool\"\n\t\\path'),
              ('default', 'emptyval', NULL);
            """;

        using StringReader reader = new(mysqlDump);
        List<ImportedTableRow> rows = [];
        await foreach (ImportedTableRow row in SqlDumpReader.ReadRowsAsync(reader, SqlDumpDialect.Auto, ct))
        {
            rows.Add(row);
        }

        _ = rows.Should().HaveCount(2);
        _ = rows[0].Values["value"].Should().Be("it's \"cool\"\n\t\\path");
        _ = rows[1].Values["value"].Should().BeNull();
    }

    /// <summary>
    /// Verifies PostgreSQL dump parsing across double-quoted identifiers, <c>''</c>, <c>E'...'</c>, <c>INSERT INTO</c>, and <c>COPY ... FROM stdin;</c>.
    /// </summary>
    [Fact]
    [Trait("Member", "SqlDumpReader")]
    public async Task ReadRowsAsyncWhenPostgreSqlDumpWithInsertAndCopyProvidedParsesAllRows()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        const string pgDump = """
            SET search_path = public;
            CREATE TABLE "public"."phantombot_command" (
                "section" text,
                "variable" text,
                "value" text
            );
            INSERT INTO "public"."phantombot_command" ("section", "variable", "value") VALUES
                ('default', 'q', 'It''s great'),
                ('default', 'esc', E'hello\nworld\t\\!');
            COPY "public"."phantombot_points" ("section", "variable", "value") FROM stdin;
            default	Alice	1250
            default	NullUser	\N
            \.
            """;

        using StringReader reader = new(pgDump);
        List<ImportedTableRow> rows = [];
        await foreach (ImportedTableRow row in SqlDumpReader.ReadRowsAsync(reader, SqlDumpDialect.Auto, ct))
        {
            rows.Add(row);
        }

        _ = rows.Should().HaveCount(4);
        _ = rows[0].Values["value"].Should().Be("It's great");
        _ = rows[1].Values["value"].Should().Be("hello\nworld\t\\!");
        _ = rows[2].TableName.Should().Be("phantombot_points");
        _ = rows[2].Values["variable"].Should().Be("Alice");
        _ = rows[2].Values["value"].Should().Be("1250");
        _ = rows[3].Values["value"].Should().BeNull();
    }

    #endregion SqlDumpReader

    #region PhantomBotCsvReader

    /// <summary>
    /// Verifies RFC-4180 CSV parsing for quoted commas, doubled quotes, and embedded newlines.
    /// </summary>
    [Fact]
    [Trait("Member", "PhantomBotCsvReader")]
    public async Task ReadRowsAsyncWhenRfc4180CsvProvidedHandlesQuotesCommasAndNewlines()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        const string csv = "Command,Response,Cooldown\r\n\"hi\",\"Hello, \"\"friend\"\"!\nWelcome\",15\r\n";

        using StringReader reader = new(csv);
        List<IReadOnlyDictionary<string, string?>> rows = [];
        await foreach (IReadOnlyDictionary<string, string?> row in PhantomBotCsvReader.ReadRowsAsync(reader, ct))
        {
            rows.Add(row);
        }

        _ = rows.Should().ContainSingle();
        _ = rows[0]["Command"].Should().Be("hi");
        _ = rows[0]["Response"].Should().Be("Hello, \"friend\"!\nWelcome");
        _ = rows[0]["Cooldown"].Should().Be("15");
    }

    #endregion PhantomBotCsvReader

    #region PreviewAsync

    /// <summary>
    /// Verifies end-to-end PhantomBot H2 dump import covering commands, aliases, cooldowns, permcom, prices/payouts,
    /// commandtoken redaction and secret host allowlists, deathctr, points/time, quotes, ranks, notices, custom KV table,
    /// sensitive table skip, privileged slash command promotion, safe <c>/me</c>, and <c>./addons/*.txt</c> virtual files.
    /// </summary>
    [Fact]
    [Trait("Member", "PreviewAsync")]
    public async Task PreviewAsyncWhenFullH2DumpAndAddonFileProvidedMapsAllEntitiesSafely()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        const string h2Sql = """
            CREATE CACHED TABLE PUBLIC.PHANTOMBOT_COMMAND(SECTION VARCHAR, VARIABLE VARCHAR, VALUE VARCHAR);
            CREATE CACHED TABLE PUBLIC.PHANTOMBOT_ALIASES(SECTION VARCHAR, VARIABLE VARCHAR, VALUE VARCHAR);
            CREATE CACHED TABLE PUBLIC.PHANTOMBOT_COOLDOWN(SECTION VARCHAR, VARIABLE VARCHAR, VALUE VARCHAR);
            CREATE CACHED TABLE PUBLIC.PHANTOMBOT_PERMCOM(SECTION VARCHAR, VARIABLE VARCHAR, VALUE VARCHAR);
            CREATE CACHED TABLE PUBLIC.PHANTOMBOT_PRICECOM(SECTION VARCHAR, VARIABLE VARCHAR, VALUE VARCHAR);
            CREATE CACHED TABLE PUBLIC.PHANTOMBOT_PAYCOM(SECTION VARCHAR, VARIABLE VARCHAR, VALUE VARCHAR);
            CREATE CACHED TABLE PUBLIC.PHANTOMBOT_COMMANDTOKEN(SECTION VARCHAR, VARIABLE VARCHAR, VALUE VARCHAR);
            CREATE CACHED TABLE PUBLIC.PHANTOMBOT_DEATHCTR(SECTION VARCHAR, VARIABLE VARCHAR, VALUE VARCHAR);
            CREATE CACHED TABLE PUBLIC.PHANTOMBOT_POINTS(SECTION VARCHAR, VARIABLE VARCHAR, VALUE VARCHAR);
            CREATE CACHED TABLE PUBLIC.PHANTOMBOT_TIME(SECTION VARCHAR, VARIABLE VARCHAR, VALUE VARCHAR);
            CREATE CACHED TABLE PUBLIC.PHANTOMBOT_QUOTES(SECTION VARCHAR, VARIABLE VARCHAR, VALUE VARCHAR);
            CREATE CACHED TABLE PUBLIC.PHANTOMBOT_RANKSMAPPING(SECTION VARCHAR, VARIABLE VARCHAR, VALUE VARCHAR);
            CREATE CACHED TABLE PUBLIC.PHANTOMBOT_NOTICESETTINGS(SECTION VARCHAR, VARIABLE VARCHAR, VALUE VARCHAR);
            CREATE CACHED TABLE PUBLIC.PHANTOMBOT_NOTICES(SECTION VARCHAR, VARIABLE VARCHAR, VALUE VARCHAR);
            CREATE CACHED TABLE PUBLIC.PHANTOMBOT_CUSTOMNOTES(SECTION VARCHAR, VARIABLE VARCHAR, VALUE VARCHAR);
            CREATE CACHED TABLE PUBLIC.phantombot2_PanelUser(ID VARCHAR, USERNAME VARCHAR, PASSWORD VARCHAR);
            CREATE CACHED TABLE PUBLIC.phantombot2_CustomMeta(ID VARCHAR, DATA VARCHAR);

            INSERT INTO PUBLIC.PHANTOMBOT_COMMAND VALUES ('default', 'weather', '(customapi https://api.weather.example/v1?key=(token)&q=(1))');
            INSERT INTO PUBLIC.PHANTOMBOT_COMMAND VALUES ('default', 'hug', '/me hugs (1=random)!');
            INSERT INTO PUBLIC.PHANTOMBOT_COMMAND VALUES ('default', 'raidnow', '/raid (1)');
            INSERT INTO PUBLIC.PHANTOMBOT_ALIASES VALUES ('default', 'wx', 'weather');
            INSERT INTO PUBLIC.PHANTOMBOT_COOLDOWN VALUES ('default', 'weather', '{"command":"weather","seconds":45,"isGlobal":true}');
            INSERT INTO PUBLIC.PHANTOMBOT_COOLDOWN VALUES ('default', 'hug', '10');
            INSERT INTO PUBLIC.PHANTOMBOT_PERMCOM VALUES ('default', 'weather', '2');
            INSERT INTO PUBLIC.PHANTOMBOT_PERMCOM VALUES ('default', 'raidnow', '7');
            INSERT INTO PUBLIC.PHANTOMBOT_PRICECOM VALUES ('default', 'weather', '25');
            INSERT INTO PUBLIC.PHANTOMBOT_PAYCOM VALUES ('default', 'hug', '5');
            INSERT INTO PUBLIC.PHANTOMBOT_COMMANDTOKEN VALUES ('default', 'weather', 'super-secret-api-key-123');
            INSERT INTO PUBLIC.PHANTOMBOT_DEATHCTR VALUES ('default', 'Elden Ring', '42');
            INSERT INTO PUBLIC.PHANTOMBOT_POINTS VALUES ('default', 'Alice', '500');
            INSERT INTO PUBLIC.PHANTOMBOT_TIME VALUES ('default', 'alice', '3600');
            INSERT INTO PUBLIC.PHANTOMBOT_QUOTES VALUES ('default', '1', '["Bob","Nice try!",1700000000000,"Portal 2"]');
            INSERT INTO PUBLIC.PHANTOMBOT_RANKSMAPPING VALUES ('default', '10', 'Regular');
            INSERT INTO PUBLIC.PHANTOMBOT_NOTICESETTINGS VALUES ('default', 'timer', '15');
            INSERT INTO PUBLIC.PHANTOMBOT_NOTICESETTINGS VALUES ('default', 'reqmessages', '10');
            INSERT INTO PUBLIC.PHANTOMBOT_NOTICESETTINGS VALUES ('default', 'enabled', 'true');
            INSERT INTO PUBLIC.PHANTOMBOT_NOTICES VALUES ('default', 'message_0', '/me reminds everyone to hydrate!');
            INSERT INTO PUBLIC.PHANTOMBOT_CUSTOMNOTES VALUES ('notes', 'welcome', 'hello world');
            INSERT INTO PUBLIC.phantombot2_PanelUser VALUES ('1', 'admin', 'hash');
            INSERT INTO PUBLIC.phantombot2_CustomMeta VALUES ('meta1', 'payload');
            """;

        using MemoryStream gzDump = CompressGzip(h2Sql);
        using MemoryStream addonStream = new(Encoding.UTF8.GetBytes("Fact one\nFact two\n"));

        PhantomBotDatastoreImporter importer = new(new LegacyTagMigrationConverter(), new SlashCommandMigrationAnalyzer());
        BotMigrationRequest request = new(
            LegacyBotSource.PhantomBot,
            BotMigrationInputFormat.Auto,
            PrimaryStream: gzDump,
            PrimaryFileName: "phantombot.h2.sql.gz",
            DefaultPlatformId: "twitch",
            AdditionalFiles: [new BotMigrationFileInput("facts.txt", addonStream, "./addons/facts.txt")]);

        BotMigrationPlan plan = await importer.PreviewAsync(request, ct);

        ImportedCommandPlan weather = plan.Commands.Should().ContainSingle(static c => c.Trigger == "weather").Subject;
        _ = weather.Aliases.Should().Equal("wx");
        _ = weather.GlobalCooldownSeconds.Should().Be(45);
        _ = weather.RequiredDesignations.Should().Be(PlatformUserDesignations.Moderator);
        _ = weather.CostPoints.Should().Be(25);
        _ = weather.ResponseTemplate.Should().Contain("$secret.weather_token");
        _ = weather.ResponseTemplate.Should().StartWith("{api ");

        ImportedSecretPlan secret = plan.Secrets.Should().ContainSingle().Subject;
        _ = secret.SecretName.Should().Be("weather_token");
        _ = secret.SecretName.Should().MatchRegex("^[a-z0-9_.-]{1,128}$");
        _ = secret.AllowedHostPatterns.Should().Equal("api.weather.example");
        _ = secret.ToString().Should().NotContain("super-secret-api-key-123").And.Contain("[REDACTED]");

        ImportedCommandPlan hug = plan.Commands.Should().ContainSingle(static c => c.Trigger == "hug").Subject;
        _ = hug.GlobalCooldownSeconds.Should().Be(10);
        _ = hug.RewardPoints.Should().Be(5);
        _ = hug.PromoteToActionBlock.Should().BeFalse();
        _ = (hug.Diagnostics ?? []).Should().NotContain(static d => d.Code == BotMigrationDiagnosticCode.PrivilegedSlashCommand);

        ImportedCommandPlan raid = plan.Commands.Should().ContainSingle(static c => c.Trigger == "raidnow").Subject;
        _ = raid.PromoteToActionBlock.Should().BeTrue();
        _ = raid.BroadcasterOnly.Should().BeTrue();
        _ = raid.RequiredDesignations.Should().Be(PlatformUserDesignations.Broadcaster);
        _ = raid.RequiredActionPermissionKey.Should().Be("action.twitch.raids.start");
        _ = raid.PromotedActionBlocks.Should().ContainSingle().Which.Should().BeOfType<PlatformActionBlock>()
            .Which.ActionId.Should().Be("twitch.api.raids.start");
        _ = plan.Diagnostics.Should().Contain(static d => d.Code == BotMigrationDiagnosticCode.PrivilegedSlashCommand);

        _ = plan.Counters.Should().ContainSingle().Which.Should().BeEquivalentTo(new
        {
            CounterName = "deaths",
            Value = 42L,
            ScopeMode = CounterScopeMode.PerGame,
            GameCategory = "Elden Ring",
        });

        ImportedViewerProfilePlan alice = plan.Viewers.Should().ContainSingle().Subject;
        _ = alice.Login.Should().Be("alice");
        _ = alice.Points.Should().Be(500);
        _ = alice.WatchTimeSeconds.Should().Be(3600);

        ImportedQuotePlan quote = plan.Quotes.Should().ContainSingle().Subject;
        _ = quote.AuthorDisplayName.Should().Be("Bob");
        _ = quote.Text.Should().Be("Nice try!");
        _ = quote.GameCategory.Should().Be("Portal 2");

        _ = plan.Ranks.Should().ContainSingle().Which.Title.Should().Be("Regular");

        ImportedTimerPlan notice = plan.Timers.Should().ContainSingle().Subject;
        _ = notice.IntervalSeconds.Should().Be(900);
        _ = notice.MinChatLinesThreshold.Should().Be(10);
        _ = notice.IsEnabled.Should().BeTrue();
        _ = notice.MessageTemplate.Should().Be("/me reminds everyone to hydrate!");

        _ = plan.SkippedTables.Should().ContainSingle(static t => string.Equals(t, "phantombot2_PanelUser", StringComparison.OrdinalIgnoreCase));
        _ = plan.Diagnostics.Should().Contain(static d => d.Code == BotMigrationDiagnosticCode.SkippedSensitiveTable);

        _ = plan.KeyValues.Should().Contain(static kv => kv.TableName == "customnotes" && kv.Section == "notes" && kv.Variable == "welcome" && kv.Value == "hello world");
        _ = plan.KeyValues.Should().Contain(static kv => kv.TableName == "phantombot2_CustomMeta" && kv.Variable == "meta1");
        _ = plan.KeyValues.Should().Contain(static kv => kv.TableName == "files" && kv.Section == "default" && kv.Variable == "facts.txt");
        _ = plan.KeyValues.Should().Contain(static kv => kv.TableName == "files" && kv.Section == "facts.txt" && kv.Variable == "line_0" && kv.Value == "Fact one");
    }

    /// <summary>
    /// Verifies PhantomBot <c>exportpoints</c> CSV import merges username, watch seconds, and points with lowercase logins.
    /// </summary>
    [Fact]
    [Trait("Member", "PreviewAsync")]
    public async Task PreviewAsyncWhenExportPointsCsvProvidedImportsLowercaseViewerBalances()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        const string csv = "Username,Seconds,Points\nMixedCaseUser,7200,950\n";
        using MemoryStream stream = new(Encoding.UTF8.GetBytes(csv));

        PhantomBotDatastoreImporter importer = new(new LegacyTagMigrationConverter(), new SlashCommandMigrationAnalyzer());
        BotMigrationPlan plan = await importer.PreviewAsync(
            new BotMigrationRequest(LegacyBotSource.PhantomBot, BotMigrationInputFormat.CsvExport, PrimaryStream: stream, PrimaryFileName: "exportpoints.csv"),
            ct);

        ImportedViewerProfilePlan viewer = plan.Viewers.Should().ContainSingle().Subject;
        _ = viewer.Login.Should().Be("mixedcaseuser");
        _ = viewer.DisplayName.Should().Be("MixedCaseUser");
        _ = viewer.WatchTimeSeconds.Should().Be(7200);
        _ = viewer.Points.Should().Be(950);
    }

    #endregion PreviewAsync

    #region Private Helpers

    /// <summary>
    /// Compresses UTF-8 SQL text into an in-memory GZip stream positioned at byte 0.
    /// </summary>
    /// <param name="text">UTF-8 SQL text to compress.</param>
    /// <returns>Readable seekable <see cref="MemoryStream"/> containing GZip bytes.</returns>
    private static MemoryStream CompressGzip(string text)
    {
        MemoryStream output = new();
        using (GZipStream gz = new(output, CompressionLevel.Fastest, leaveOpen: true))
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            gz.Write(bytes, 0, bytes.Length);
        }

        output.Position = 0;
        return output;
    }

    #endregion Private Helpers
}
