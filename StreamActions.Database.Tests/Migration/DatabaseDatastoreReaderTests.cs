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
using Microsoft.Data.Sqlite;
using StreamActions.Core.Migration;
using StreamActions.Core.Migration.Importers;
using StreamActions.Database.Migration;
using Xunit;

namespace StreamActions.Database.Tests.Migration;

/// <summary>
/// Integration tests for <see cref="DatabaseDatastoreReader"/> against real SQLite database files and streams,
/// plus end-to-end <see cref="PhantomBotDatastoreImporter"/> execution and table identifier safety validation.
/// </summary>
public sealed class DatabaseDatastoreReaderTests
{
    #region ReadSqlite

    /// <summary>
    /// Verifies that <see cref="DatabaseDatastoreReader"/> streams <c>phantombot_*</c> and <c>phantombot2_*</c> rows
    /// from a real SQLite file while ignoring unrelated tables and cleaning up stream temp files.
    /// </summary>
    [Fact]
    [Trait("Member", "ReadSqlite")]
    public async Task ReadSqliteStreamAsync_WhenRealSqliteDatabaseProvided_StreamsValidatedTablesAndImportsEndToEnd()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempDbPath = Path.Combine(Path.GetTempPath(), $"sa_pb_fixture_{Guid.NewGuid():N}.db");
        try
        {
            await CreateFixtureDatabaseAsync(tempDbPath, ct);

            DatabaseDatastoreReader reader = new();
            List<ImportedTableRow> fileRows = [];
            await foreach (ImportedTableRow row in reader.ReadSqliteFileAsync(tempDbPath, cancellationToken: ct))
            {
                fileRows.Add(row);
            }

            _ = fileRows.Should().NotContain(static r => string.Equals(r.TableName, "unrelated_table", StringComparison.OrdinalIgnoreCase));
            _ = fileRows.Should().Contain(static r => r.TableName == "phantombot_command" && r.Values["variable"] == "hello");
            _ = fileRows.Should().Contain(static r => r.TableName == "phantombot2_PanelUser");

            byte[] dbBytes = await File.ReadAllBytesAsync(tempDbPath, ct);
            using MemoryStream dbStream = new(dbBytes);
            PhantomBotDatastoreImporter importer = new(new LegacyTagMigrationConverter(), new SlashCommandMigrationAnalyzer(), reader);
            BotMigrationPlan plan = await importer.PreviewAsync(
                new BotMigrationRequest(
                    LegacyBotSource.PhantomBot,
                    BotMigrationInputFormat.Auto,
                    PrimaryStream: dbStream,
                    PrimaryFileName: "phantombot.db"),
                ct);

            _ = plan.Commands.Should().ContainSingle(static c => c.Trigger == "hello" && c.ResponseTemplate == "Hi {sender}!");
            _ = plan.Secrets.Should().ContainSingle().Which.SecretName.Should().Be("api_token");
            _ = plan.Secrets[0].AllowedHostPatterns.Should().Equal("api.example.org");
            _ = plan.Counters.Should().ContainSingle().Which.Value.Should().Be(9);
            _ = plan.Viewers.Should().ContainSingle().Which.Login.Should().Be("viewerone");
            _ = plan.SkippedTables.Should().ContainSingle(static t => string.Equals(t, "phantombot2_PanelUser", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            if (File.Exists(tempDbPath))
            {
                File.Delete(tempDbPath);
            }
        }
    }

    #endregion ReadSqlite

    #region Validation

    /// <summary>
    /// Verifies that invalid or injection-attempt table names are rejected before any query executes.
    /// </summary>
    /// <param name="invalidTableName">Invalid table identifier.</param>
    [Theory]
    [Trait("Member", "Validation")]
    [InlineData("users")]
    [InlineData("phantombot_cmd; DROP TABLE phantombot_points;--")]
    [InlineData("phantombot_cmd\"")]
    [InlineData("phantombot3_unknown")]
    [InlineData("")]
    public void ReadSqliteFileAsync_WhenInvalidTableFilterProvided_ThrowsArgumentException(string invalidTableName)
    {
        DatabaseDatastoreReader reader = new();
        Action act = () => _ = reader.ReadSqliteFileAsync("nonexistent.db", [invalidTableName]);
        _ = act.Should().Throw<ArgumentException>().WithParameterName("tableFilter");
    }

    /// <summary>
    /// Verifies that valid <c>phantombot_*</c> and <c>phantombot2_*</c> identifiers pass validation.
    /// </summary>
    /// <param name="validTableName">Valid table identifier.</param>
    [Theory]
    [Trait("Member", "Validation")]
    [InlineData("phantombot_command")]
    [InlineData("phantombot_deathctr")]
    [InlineData("phantombot2_PanelUser")]
    [InlineData("phantombot2_Custom_01")]
    public void IsValidTableName_WhenValidPhantomBotTableProvided_ReturnsTrue(string validTableName) =>
        DatabaseDatastoreReader.IsValidTableName(validTableName).Should().BeTrue();

    /// <summary>
    /// Verifies that connection failures never leak connection string credentials in exception messages.
    /// </summary>
    [Fact]
    [Trait("Member", "Validation")]
    public async Task ReadTablesAsync_WhenConnectionFails_DoesNotLeakConnectionStringSecret()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DatabaseDatastoreReader reader = new();
        const string fakePassword = "ULTRA_SECRET_DB_PASSWORD_XYZ";
        string badConn = $"Host=127.0.0.1;Port=1;Database=none;Username=test;Password={fakePassword};Timeout=1;";

        Func<Task> act = async () =>
        {
            await foreach (ImportedTableRow _ in reader.ReadTablesAsync(LiveDatabaseKind.PostgreSql, badConn, cancellationToken: ct).ConfigureAwait(false))
            {
            }
        };

        _ = (await act.Should().ThrowAsync<InvalidOperationException>())
            .Which.Message.Should().NotContain(fakePassword);
    }

    #endregion Validation

    #region Private Helpers

    /// <summary>
    /// Populates a temporary SQLite database file with representative PhantomBot v1, v2, and unrelated tables.
    /// </summary>
    /// <param name="path">Destination SQLite file path.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    private static async Task CreateFixtureDatabaseAsync(string path, CancellationToken cancellationToken)
    {
        SqliteConnectionStringBuilder csb = new()
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        };

        SqliteConnection connection = new(csb.ToString());
        await using (connection.ConfigureAwait(false))
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

            SqliteCommand cmd = connection.CreateCommand();
            await using (cmd.ConfigureAwait(false))
            {
                cmd.CommandText = """
                    CREATE TABLE phantombot_command (section TEXT, variable TEXT, value TEXT);
                    INSERT INTO phantombot_command VALUES ('default', 'hello', 'Hi (sender)!');
                    INSERT INTO phantombot_command VALUES ('default', 'api', '(customapi https://api.example.org/info?key=(token))');
                    CREATE TABLE phantombot_commandtoken (section TEXT, variable TEXT, value TEXT);
                    INSERT INTO phantombot_commandtoken VALUES ('default', 'api', 'tok_live_fixture');
                    CREATE TABLE phantombot_deathctr (section TEXT, variable TEXT, value TEXT);
                    INSERT INTO phantombot_deathctr VALUES ('default', 'Hollow Knight', '9');
                    CREATE TABLE phantombot_points (section TEXT, variable TEXT, value TEXT);
                    INSERT INTO phantombot_points VALUES ('default', 'ViewerOne', '320');
                    CREATE TABLE phantombot2_PanelUser (id TEXT, username TEXT, password TEXT);
                    INSERT INTO phantombot2_PanelUser VALUES ('1', 'admin', 'secret_hash');
                    CREATE TABLE unrelated_table (id INTEGER, secret TEXT);
                    INSERT INTO unrelated_table VALUES (1, 'ignore-me');
                    """;
                _ = await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
        }
    }

    #endregion Private Helpers
}
