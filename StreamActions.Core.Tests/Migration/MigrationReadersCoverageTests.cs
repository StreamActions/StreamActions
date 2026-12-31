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
using StreamActions.Core.Migration.Readers;
using System.Diagnostics.CodeAnalysis;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using Xunit;

namespace StreamActions.Core.Tests.Migration;

/// <summary>
/// Comprehensive coverage tests for <see cref="BoundedDecompressionStream"/>, <see cref="PhantomBotCsvReader"/>,
/// <see cref="SqlDumpReader"/>, <see cref="H2SqlDumpReader"/>, <see cref="SlashCommandMigrationAnalyzer"/>,
/// and <see cref="LegacyTagMigrationConverter"/>.
/// </summary>
public sealed class MigrationReadersCoverageTests
{
    #region BoundedDecompressionStream

    /// <summary>
    /// Verifies <see cref="BoundedDecompressionStream"/> constructor validation for null streams,
    /// non-readable streams, and non-positive byte limits.
    /// </summary>
    [Fact]
    [Trait("Member", "BoundedDecompressionStream")]
    public void BoundedDecompressionStreamConstructorWhenArgumentsInvalidThrowsExpectedException()
    {
        Action nullAct = () => _ = new BoundedDecompressionStream(null!);
        _ = nullAct.Should().Throw<ArgumentNullException>().WithParameterName("innerStream");

        using NonReadableStream nonReadable = new();
        Action nonReadableAct = () => _ = new BoundedDecompressionStream(nonReadable);
        _ = nonReadableAct.Should().Throw<ArgumentException>().WithParameterName("innerStream");

        using MemoryStream inner = new([1, 2, 3]);
        Action zeroLimitAct = () => _ = new BoundedDecompressionStream(inner, 0);
        _ = zeroLimitAct.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("maxDecompressedBytes");
    }

    /// <summary>
    /// Verifies synchronous reads, capability properties, unsupported stream members, size cap enforcement,
    /// and synchronous disposal semantics for <see cref="BoundedDecompressionStream"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "BoundedDecompressionStream")]
    public void BoundedDecompressionStreamSyncMembersWhenExercisedRespectLimitsAndDisposal()
    {
        byte[] payload = Encoding.UTF8.GetBytes("abcdef");

        using MemoryStream innerKeepOpen = new(payload);
        using (BoundedDecompressionStream bounded = new(innerKeepOpen, maxDecompressedBytes: 5, leaveOpen: true))
        {
            _ = bounded.CanRead.Should().BeTrue();
            _ = bounded.CanSeek.Should().BeFalse();
            _ = bounded.CanWrite.Should().BeFalse();
            _ = bounded.MaxDecompressedBytes.Should().Be(5);
            _ = bounded.Position.Should().Be(0);
            bounded.Flush();

            Action getLength = () => _ = bounded.Length;
            Action setPosition = () => bounded.Position = 0;
            Action seek = () => _ = bounded.Seek(0, SeekOrigin.Begin);
            Action setLength = () => bounded.SetLength(1);
            Action write = () => bounded.Write([1], 0, 1);
            Action nullRead = () => _ = bounded.Read(null!, 0, 0);

            _ = getLength.Should().Throw<NotSupportedException>();
            _ = setPosition.Should().Throw<NotSupportedException>();
            _ = seek.Should().Throw<NotSupportedException>();
            _ = setLength.Should().Throw<NotSupportedException>();
            _ = write.Should().Throw<NotSupportedException>();
            _ = nullRead.Should().Throw<ArgumentNullException>().WithParameterName("buffer");

            byte[] buf = new byte[4];
            _ = bounded.Read(buf, 0, 1).Should().Be(1);
            _ = bounded.Read(buf.AsSpan(0, 1)).Should().Be(1);
            _ = bounded.TotalBytesRead.Should().Be(2);
            _ = bounded.Position.Should().Be(2);

            Action exceedRead = () => _ = bounded.Read(buf, 0, 4);
            _ = exceedRead.Should().Throw<InvalidDataException>();
        }

        _ = innerKeepOpen.CanRead.Should().BeTrue();

        MemoryStream ownedSync = new([1, 2, 3]);
        BoundedDecompressionStream syncDispose = new(ownedSync, maxDecompressedBytes: 10, leaveOpen: false);
        syncDispose.Dispose();
        syncDispose.Dispose();
        _ = syncDispose.CanRead.Should().BeFalse();
        _ = ownedSync.CanRead.Should().BeFalse();
    }

    /// <summary>
    /// Verifies asynchronous reads, null buffer validation, empty EOF reads, and asynchronous disposal
    /// semantics for <see cref="BoundedDecompressionStream"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "BoundedDecompressionStream")]
    [SuppressMessage("Performance", "CA1835:Prefer the 'Memory'-based overloads for 'ReadAsync' and 'WriteAsync'", Justification = "Explicitly verifies the byte[] ReadAsync overload on BoundedDecompressionStream.")]
    public async Task BoundedDecompressionStreamAsyncMembersWhenExercisedRespectLimitsAndDisposal()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        byte[] payload = Encoding.UTF8.GetBytes("abcdef");

        using MemoryStream innerKeepOpen = new(payload);
        BoundedDecompressionStream bounded = new(innerKeepOpen, maxDecompressedBytes: 5, leaveOpen: true);
        await using (bounded.ConfigureAwait(false))
        {
            Func<Task> nullReadAsync = () => bounded.ReadAsync(null!, 0, 0, ct);
            _ = await nullReadAsync.Should().ThrowAsync<ArgumentNullException>().WithParameterName("buffer");

            byte[] buf = new byte[2];
            _ = (await bounded.ReadAsync(buf, 0, 1, ct)).Should().Be(1);
            _ = (await bounded.ReadAsync(buf.AsMemory(0, 1), ct)).Should().Be(1);
            _ = bounded.TotalBytesRead.Should().Be(2);
            _ = bounded.Position.Should().Be(2);
        }

        MemoryStream ownedAsync = new([1, 2, 3]);
        BoundedDecompressionStream asyncDispose = new(ownedAsync, maxDecompressedBytes: 10, leaveOpen: false);
        await asyncDispose.DisposeAsync();
        await asyncDispose.DisposeAsync();
        _ = asyncDispose.CanRead.Should().BeFalse();
        _ = ownedAsync.CanRead.Should().BeFalse();

        using MemoryStream emptyInner = new([]);
        BoundedDecompressionStream emptyBounded = new(emptyInner, maxDecompressedBytes: 4, leaveOpen: true);
        await using (emptyBounded.ConfigureAwait(false))
        {
            _ = (await emptyBounded.ReadAsync(new byte[2].AsMemory(), ct)).Should().Be(0);
        }
    }

    #endregion BoundedDecompressionStream

    #region PhantomBotCsvReader

    /// <summary>
    /// Verifies <see cref="PhantomBotCsvReader.ReadRowsAsync(Stream, CancellationToken)"/> and
    /// <see cref="PhantomBotCsvReader.ReadRowsAsync(TextReader, CancellationToken)"/> handle empty input,
    /// BOM headers, blank headers, blank lines, missing values, quoted doubled quotes, embedded newlines,
    /// and CR/CRLF/LF line endings.
    /// </summary>
    [Fact]
    [Trait("Member", "PhantomBotCsvReader.ReadRowsAsync")]
    public async Task PhantomBotCsvReaderReadRowsAsyncWhenGivenEdgeCasesParsesExpectedRows()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;

        Func<Task> nullStreamAct = async () =>
        {
            await foreach (IReadOnlyDictionary<string, string?> _ in PhantomBotCsvReader.ReadRowsAsync((Stream)null!, ct).ConfigureAwait(false))
            {
            }
        };
        _ = await nullStreamAct.Should().ThrowAsync<ArgumentNullException>().WithParameterName("stream");

        Func<Task> nullReaderAct = async () =>
        {
            await foreach (IReadOnlyDictionary<string, string?> _ in PhantomBotCsvReader.ReadRowsAsync((TextReader)null!, ct).ConfigureAwait(false))
            {
            }
        };
        _ = await nullReaderAct.Should().ThrowAsync<ArgumentNullException>().WithParameterName("reader");

        using StringReader emptyReader = new(string.Empty);
        List<IReadOnlyDictionary<string, string?>> emptyRows = await CollectAsync(PhantomBotCsvReader.ReadRowsAsync(emptyReader, ct));
        _ = emptyRows.Should().BeEmpty();

        const string csv = "\uFEFFUsername, ,Notes\r\n"
            + "   \r\n"
            + "\"alice\",\"line1\n\"\"quoted\"\"\"\r\n"
            + "bob,short\n"
            + "carol,\"endsAtQuote\"";
        using StringReader edgeReader = new(csv);
        List<IReadOnlyDictionary<string, string?>> rows = await CollectAsync(PhantomBotCsvReader.ReadRowsAsync(edgeReader, ct));

        _ = rows.Should().HaveCount(3);
        _ = rows[0]["Username"].Should().Be("alice");
        _ = rows[0]["col1"].Should().Be("line1\n\"quoted\"");
        _ = rows[0]["Notes"].Should().BeNull();
        _ = rows[1]["Username"].Should().Be("bob");
        _ = rows[1]["col1"].Should().Be("short");
        _ = rows[2]["col1"].Should().Be("endsAtQuote");

        using MemoryStream utf8Stream = new(Encoding.UTF8.GetBytes("Name,Value\nalpha,1\n"));
        List<IReadOnlyDictionary<string, string?>> streamRows = await CollectAsync(PhantomBotCsvReader.ReadRowsAsync(utf8Stream, ct));
        _ = streamRows.Should().ContainSingle().Which["Name"].Should().Be("alpha");
    }

    #endregion PhantomBotCsvReader

    #region SqlDumpReader

    /// <summary>
    /// Verifies <see cref="SqlDumpReader.ReadRowsAsync(Stream, SqlDumpDialect, bool?, long, CancellationToken)"/>
    /// handles non-seekable streams (both plain and GZip), short streams, invalid arguments, and all
    /// <c>PrefixStream</c> overrides.
    /// </summary>
    [Fact]
    [Trait("Member", "SqlDumpReader.ReadRowsAsync")]
    public async Task SqlDumpReaderReadRowsAsyncWhenGivenNonSeekableAndEdgeStreamsHandlesPrefixReplay()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;

        Func<Task> nullStreamAct = async () =>
        {
            await foreach (ImportedTableRow _ in SqlDumpReader.ReadRowsAsync((Stream)null!, cancellationToken: ct).ConfigureAwait(false))
            {
            }
        };
        _ = await nullStreamAct.Should().ThrowAsync<ArgumentNullException>().WithParameterName("stream");

        Func<Task> zeroLimitAct = async () =>
        {
            using MemoryStream ms = new([]);
            await foreach (ImportedTableRow _ in SqlDumpReader.ReadRowsAsync(ms, maxDecompressedBytes: 0, cancellationToken: ct).ConfigureAwait(false))
            {
            }
        };
        _ = await zeroLimitAct.Should().ThrowAsync<ArgumentOutOfRangeException>().WithParameterName("maxDecompressedBytes");

        Func<Task> nullReaderAct = async () =>
        {
            await foreach (ImportedTableRow _ in SqlDumpReader.ReadRowsAsync((TextReader)null!, cancellationToken: ct).ConfigureAwait(false))
            {
            }
        };
        _ = await nullReaderAct.Should().ThrowAsync<ArgumentNullException>().WithParameterName("reader");

        using NonSeekableReadStream tinyStream = new([0x41]);
        List<ImportedTableRow> tinyRows = await CollectAsync(SqlDumpReader.ReadRowsAsync(tinyStream, SqlDumpDialect.Auto, isGzip: null, cancellationToken: ct));
        _ = tinyRows.Should().BeEmpty();

        const string sql = "INSERT INTO `phantombot_command` (`section`, `variable`, `value`) VALUES ('', 'hi', 'hello');";
        using NonSeekableReadStream plainNonSeekable = new(Encoding.UTF8.GetBytes(sql));
        List<ImportedTableRow> plainRows = await CollectAsync(SqlDumpReader.ReadRowsAsync(plainNonSeekable, SqlDumpDialect.Auto, isGzip: null, cancellationToken: ct));
        _ = plainRows.Should().ContainSingle().Which.Values["value"].Should().Be("hello");

        byte[] gzipped = CompressGzip(sql);
        using NonSeekableReadStream gzipNonSeekable = new(gzipped);
        List<ImportedTableRow> gzipRows = await CollectAsync(SqlDumpReader.ReadRowsAsync(gzipNonSeekable, SqlDumpDialect.Auto, isGzip: null, cancellationToken: ct));
        _ = gzipRows.Should().ContainSingle().Which.Values["variable"].Should().Be("hi");

        ExercisePrivatePrefixStream(typeof(SqlDumpReader));
    }

    /// <summary>
    /// Verifies <see cref="SqlDumpReader.ReadRowsAsync(TextReader, SqlDumpDialect, CancellationToken)"/> parses
    /// MySQL and PostgreSQL syntax variants including comments, buffer refills past 4,096 chars, DDL constraints,
    /// <c>INSERT</c> modifiers, <c>COPY</c> escape sequences, hex/Unicode escapes, and malformed trailing statements.
    /// </summary>
    [Fact]
    [Trait("Member", "SqlDumpReader.ReadRowsAsync")]
    public async Task SqlDumpReaderReadRowsAsyncWhenGivenMySqlAndPostgreSqlEdgeSyntaxParsesAllRows()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string longPaddingComment = "-- " + new string('x', 4300) + "\n";

        string mysqlDump =
            longPaddingComment
            + "; @\n"
            + "# hash comment\n"
            + "/* block comment */ /*!40101 SET NAMES utf8mb4 */;\n"
            + "LOCK TABLES `phantombot_command` WRITE;\n"
            + "CREATE ;\n"
            + "CREATE INDEX idx_test ON t (a);\n"
            + "CREATE VIEW v_test AS SELECT 1;\n"
            + "CREATE SEQUENCE seq_test;\n"
            + "CREATE SCHEMA sch_test;\n"
            + "CREATE DATABASE db_test;\n"
            + "CREATE TABLE phantombot_no_parens;\n"
            + "CREATE TABLE IF NOT EXISTS `db`.`phantombot_command` (\n"
            + "  `section` VARCHAR(100) DEFAULT 'a\\'b''c',\n"
            + "  \"variable\" VARCHAR(100),\n"
            + "  `value` TEXT,\n"
            + "  `broken,\n"
            + "  PRIMARY KEY (`section`),\n"
            + "  UNIQUE KEY uk (variable),\n"
            + "  KEY k (variable),\n"
            + "  INDEX i (variable),\n"
            + "  FULLTEXT f (value),\n"
            + "  SPATIAL s (value),\n"
            + "  FOREIGN KEY (variable) REFERENCES other(id),\n"
            + "  CONSTRAINT chk CHECK (1=1),\n"
            + "  CHECK (1=1),\n"
            + ");\n"
            + "INSERT LOW_PRIORITY IGNORE DELAYED HIGH_PRIORITY INTO `phantombot_command` VALUES\n"
            + "  ('', 'esc', 'line\\nret\\rtab\\bbs\\bff\\fnull\\0eof\\Zsq\\'dq\\\"bs\\\\u\\u0041badu\\u12zzx\\x42badx\\xZZq\\q'),\n"
            + "  ('', 'nullrow', NULL);\n"
            + "INSERT DELAYED;\n"
            + "INSERT INTO ;\n"
            + "INSERT INTO phantombot_command SELECT 1;\n"
            + "INSERT INTO phantombot_command VALUES ;\n"
            + "INSERT INTO `phantombot_command` (`a``b`, `c`) VALUES ('ok', 'val'), ;\n"
            + "SELECT 'it\\'s ''fine''';\n"
            + "INSERT INTO `unclosed";

        using StringReader mysqlReader = new(mysqlDump);
        List<ImportedTableRow> mysqlRows = await CollectAsync(SqlDumpReader.ReadRowsAsync(mysqlReader, SqlDumpDialect.Auto, ct));

        _ = mysqlRows.Should().Contain(r => r.Values.GetValueOrDefault("variable") == "esc"
            && r.Values["value"]!.Contains('A', StringComparison.Ordinal)
            && r.Values["value"]!.Contains('B', StringComparison.Ordinal));
        _ = mysqlRows.Should().Contain(r => r.Values.GetValueOrDefault("variable") == "nullrow" && r.Values["value"] == null);
        _ = mysqlRows.Should().Contain(r => r.Values.GetValueOrDefault("a`b") == "ok");

        const string pgDump =
            "CREATE TABLE \"public\".\"pg_items\" (k TEXT, v TEXT);\n"
            + "COPY ;\n"
            + "COPY pg_items (k, v) TO '/tmp/x';\n"
            + "COPY pg_items (k, v) FROM stdin;\r\n"
            + "\r\n"
            + "esc\t\\b\\f\\n\\r\\t\\v\\\\\\x41\\xZZ\\101\\a\\\r\n"
            + "nullk\t\\N\n"
            + "\\.\n"
            + "COPY pg_items (k, v) FROM stdin;\n"
            + "lfrow\tplain\n"
            + "\\.\n"
            + "INSERT INTO pg_items (k, v) VALUES (E'a\\nb', 'c''d');\n"
            + "INSERT INTO pg_items (k, v) VALUES ('unclosed";

        using StringReader pgReader = new(pgDump);
        List<ImportedTableRow> pgRows = await CollectAsync(SqlDumpReader.ReadRowsAsync(pgReader, SqlDumpDialect.PostgreSql, ct));

        _ = pgRows.Should().Contain(r => r.Values["k"] == "esc"
            && r.Values["v"] == "\b\f\n\r\t\v\\A\\xZZAa\\");
        _ = pgRows.Should().Contain(r => r.Values["k"] == "nullk" && r.Values["v"] == null);
        _ = pgRows.Should().Contain(r => r.Values["k"] == "lfrow" && r.Values["v"] == "plain");
        _ = pgRows.Should().Contain(r => r.Values["k"] == "a\nb" && r.Values["v"] == "c'd");
    }

    /// <summary>
    /// Verifies <see cref="SqlDumpReader.ReadRowsAsync(TextReader, SqlDumpDialect, CancellationToken)"/>
    /// handles truncated quoted identifiers, unclosed column lists, unclosed value tuples, and trailing unclosed DDL/strings.
    /// </summary>
    [Fact]
    [Trait("Member", "SqlDumpReader.ReadRowsAsync")]
    public async Task SqlDumpReaderReadRowsAsyncWhenGivenTruncatedInputsTerminatesGracefully()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string[] truncatedSamples =
        [
            "CREATE TABLE t (a INT",
            "INSERT INTO t (a, b",
            "INSERT INTO t VALUES (1, 2",
            "INSERT INTO t VALUES ('abc",
            "INSERT INTO \"t",
            "INSERT INTO t VALUES ('a' 'b')",
            "INSERT INTO t VALUES (, 1)",
            "SELECT 'unterminated",
            "INSERT INTO t (a) VALUES ('ok') -- eof",
            "INSERT INTO t VALUES ('\\u0",
            "INSERT INTO t VALUES ('a\\",
            "COPY t FROM stdin;\nhello\tworld",
        ];

        foreach (string sample in truncatedSamples)
        {
            using StringReader reader = new(sample);
            SqlDumpDialect dialect = sample.Contains('\\', StringComparison.Ordinal) ? SqlDumpDialect.MySql : SqlDumpDialect.Auto;
            Func<Task> act = async () => _ = await CollectAsync(SqlDumpReader.ReadRowsAsync(reader, dialect, ct)).ConfigureAwait(false);
            _ = await act.Should().NotThrowAsync();
        }
    }

    #endregion SqlDumpReader

    #region H2SqlDumpReader

    /// <summary>
    /// Verifies <see cref="H2SqlDumpReader.DecodeStringDecode"/> handles plain text, Java escapes,
    /// Unicode escapes, invalid Unicode escapes, octal escapes, unknown escapes, and trailing backslashes.
    /// </summary>
    [Theory]
    [Trait("Member", "H2SqlDumpReader.DecodeStringDecode")]
    [InlineData("", "")]
    [InlineData("plain", "plain")]
    [InlineData(@"\n\r\t\b\f\'""\\\u0041\uZZ\101\77\q\", "\n\r\t\b\f'\"\\A\\uZZA?q\\")]
    [InlineData(@"\u12", @"\u12")]
    public void H2SqlDumpReaderDecodeStringDecodeWhenGivenEscapesDecodesCorrectly(string input, string expected)
    {
        string decoded = H2SqlDumpReader.DecodeStringDecode(input);
        _ = decoded.Should().Be(expected);
    }

    /// <summary>
    /// Verifies <see cref="H2SqlDumpReader.ReadRowsAsync(Stream, bool?, long, CancellationToken)"/>
    /// handles non-seekable plain and GZip streams, short streams, argument validation, and all
    /// <c>PrefixStream</c> overrides.
    /// </summary>
    [Fact]
    [Trait("Member", "H2SqlDumpReader.ReadRowsAsync")]
    public async Task H2SqlDumpReaderReadRowsAsyncWhenGivenNonSeekableAndEdgeStreamsHandlesPrefixReplay()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;

        Func<Task> nullStreamAct = async () =>
        {
            await foreach (ImportedTableRow _ in H2SqlDumpReader.ReadRowsAsync((Stream)null!, cancellationToken: ct).ConfigureAwait(false))
            {
            }
        };
        _ = await nullStreamAct.Should().ThrowAsync<ArgumentNullException>().WithParameterName("stream");

        Func<Task> zeroLimitAct = async () =>
        {
            using MemoryStream ms = new([]);
            await foreach (ImportedTableRow _ in H2SqlDumpReader.ReadRowsAsync(ms, maxDecompressedBytes: 0, cancellationToken: ct).ConfigureAwait(false))
            {
            }
        };
        _ = await zeroLimitAct.Should().ThrowAsync<ArgumentOutOfRangeException>().WithParameterName("maxDecompressedBytes");

        Func<Task> nullReaderAct = async () =>
        {
            TextReader nullReader = null!;
            await foreach (ImportedTableRow _ in H2SqlDumpReader.ReadRowsAsync(nullReader, ct).ConfigureAwait(false))
            {
            }
        };
        _ = await nullReaderAct.Should().ThrowAsync<ArgumentNullException>().WithParameterName("reader");

        using NonSeekableReadStream shortStream = new([0x41]);
        List<ImportedTableRow> shortRows = await CollectAsync(H2SqlDumpReader.ReadRowsAsync(shortStream, isGzip: null, cancellationToken: ct));
        _ = shortRows.Should().BeEmpty();

        const string h2Sql = "INSERT INTO \"PUBLIC\".\"phantombot_command\" (\"section\", \"variable\", \"value\") VALUES ('', 'hi', STRINGDECODE('a\\nb'));";
        using NonSeekableReadStream plainNonSeekable = new(Encoding.UTF8.GetBytes(h2Sql));
        List<ImportedTableRow> plainRows = await CollectAsync(H2SqlDumpReader.ReadRowsAsync(plainNonSeekable, isGzip: null, cancellationToken: ct));
        _ = plainRows.Should().ContainSingle().Which.Values["value"].Should().Be("a\nb");

        using NonSeekableReadStream gzipNonSeekable = new(CompressGzip(h2Sql));
        List<ImportedTableRow> gzipRows = await CollectAsync(H2SqlDumpReader.ReadRowsAsync(gzipNonSeekable, isGzip: null, cancellationToken: ct));
        _ = gzipRows.Should().ContainSingle().Which.Values["variable"].Should().Be("hi");

        ExercisePrivatePrefixStream(typeof(H2SqlDumpReader));
    }

    /// <summary>
    /// Verifies <see cref="H2SqlDumpReader.ReadRowsAsync(TextReader, CancellationToken)"/> covers
    /// comments, buffer compaction past 4,096 chars, DDL variants and constraints, <c>INSERT</c> column lists,
    /// <c>NULL</c>, <c>STRINGDECODE</c>, <c>CAST(...)</c>, doubled quotes, and truncated statements.
    /// </summary>
    [Fact]
    [Trait("Member", "H2SqlDumpReader.ReadRowsAsync")]
    public async Task H2SqlDumpReaderReadRowsAsyncWhenGivenComplexAndTruncatedSyntaxParsesAllRows()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string longPaddingComment = "-- " + new string('y', 4300) + "\n";

        string h2Dump =
            longPaddingComment
            + "; @\n"
            + "/* block comment */\n"
            + "SELECT 1 - 2 / 3;\n"
            + "CREATE ;\n"
            + "CREATE INDEX idx_a ON t(a);\n"
            + "CREATE VIEW v_a AS SELECT 1;\n"
            + "CREATE USER IF NOT EXISTS sa;\n"
            + "CREATE SEQUENCE s_a;\n"
            + "CREATE ALIAS al_a;\n"
            + "CREATE TABLE no_parens;\n"
            + "CREATE CACHED TABLE IF NOT EXISTS \"PUBLIC\".\"t_data\" (\n"
            + "  \"col\"\"name\" VARCHAR(100) DEFAULT 'it''s',\n"
            + "  \"val\" VARCHAR(100),\n"
            + "  \"\",\n"
            + "  PRIMARY KEY (\"col\"\"name\"),\n"
            + "  UNIQUE (\"val\"),\n"
            + "  FOREIGN KEY (\"val\") REFERENCES other(\"id\"),\n"
            + "  CONSTRAINT c1 CHECK (1=1),\n"
            + "  CHECK (1=1),\n"
            + ");\n"
            + "INSERT BAD;\n"
            + "INSERT INTO ;\n"
            + "INSERT INTO t_data SELECT 1;\n"
            + "INSERT INTO t_data VALUES ;\n"
            + "INSERT INTO \"t_data\" (\"col\"\"name\", \"val\") VALUES\n"
            + "  ('k1', NULL),\n"
            + "  ('k2', STRINGDECODE('hi\\u0021')),\n"
            + "  ('k3', CAST(('a''b') AS VARCHAR(10))),\n"
            + "  ('k4', 12345);\n"
            + "INSERT INTO t_data VALUES (, 'ok');\n"
            + "SELECT 'escaped ''quote''';";

        using StringReader reader = new(h2Dump);
        List<ImportedTableRow> rows = await CollectAsync(H2SqlDumpReader.ReadRowsAsync(reader, ct));

        _ = rows.Should().Contain(r => r.Values.GetValueOrDefault("col\"name") == "k1" && r.Values["val"] == null);
        _ = rows.Should().Contain(r => r.Values.GetValueOrDefault("col\"name") == "k2" && r.Values["val"] == "hi!");
        _ = rows.Should().Contain(r => r.Values.GetValueOrDefault("col\"name") == "k3" && r.Values["val"] == "CAST(('a''b') AS VARCHAR(10))");
        _ = rows.Should().Contain(r => r.Values.GetValueOrDefault("col\"name") == "k4" && r.Values["val"] == "12345");

        string[] truncatedSamples =
        [
            "CREATE TABLE t (a INT",
            "INSERT INTO t (a, b",
            "INSERT INTO t VALUES (1, 2",
            "INSERT INTO t VALUES ('unclosed",
            "INSERT INTO \"t",
            "INSERT INTO t VALUES (CAST(1",
            "SELECT 'unterminated",
            "INSERT INTO t VALUES (STRINGDECODE)",
            "INSERT INTO t VALUES ('a' 'b')",
        ];

        foreach (string sample in truncatedSamples)
        {
            using StringReader truncReader = new(sample);
            Func<Task> act = async () => _ = await CollectAsync(H2SqlDumpReader.ReadRowsAsync(truncReader, ct)).ConfigureAwait(false);
            _ = await act.Should().NotThrowAsync();
        }
    }

    #endregion H2SqlDumpReader

    #region SlashCommandMigrationAnalyzer

    /// <summary>
    /// Verifies <see cref="SlashCommandMigrationAnalyzer.Analyze"/> covers empty templates, unknown platforms,
    /// unknown commands, default-parameter privileged commands, non-numeric timeout durations, and Discord role modes.
    /// </summary>
    [Fact]
    [Trait("Member", "SlashCommandMigrationAnalyzer.Analyze")]
    public void SlashCommandMigrationAnalyzerAnalyzeWhenGivenEdgeCommandsReturnsExpectedResults()
    {
        SlashCommandMigrationAnalyzer analyzer = new();

        _ = analyzer.Analyze(null).IsSlashCommand.Should().BeFalse();
        _ = analyzer.Analyze("   ").IsSlashCommand.Should().BeFalse();
        _ = analyzer.Analyze("plain text").IsSlashCommand.Should().BeFalse();
        _ = analyzer.Analyze("/ban alice", platformId: null).IsPrivileged.Should().BeTrue();
        _ = analyzer.Analyze("/ban alice", platformId: "unknown").IsPrivileged.Should().BeFalse();
        _ = analyzer.Analyze("/unknowncmd foo", platformId: "twitch").IsPrivileged.Should().BeFalse();

        SlashCommandAnalysisResult timeoutDefaultReason = analyzer.Analyze("/timeout @alice spam link", "twitch");
        _ = timeoutDefaultReason.PlatformActionBlock!.Parameters["target_login"].Should().Be("alice");
        _ = timeoutDefaultReason.PlatformActionBlock.Parameters["duration_seconds"].Should().Be("600");
        _ = timeoutDefaultReason.PlatformActionBlock.Parameters["reason"].Should().Be("spam link");

        SlashCommandAnalysisResult timeoutTemplate = analyzer.Analyze("/timeout {user_login} {arg1} reason", "twitch");
        _ = timeoutTemplate.PlatformActionBlock!.Parameters["target_login"].Should().Be("{user_login}");
        _ = timeoutTemplate.PlatformActionBlock.Parameters["duration_seconds"].Should().Be("{arg1}");

        SlashCommandAnalysisResult timeoutNoArgs = analyzer.Analyze("/timeout", "twitch");
        _ = timeoutNoArgs.PlatformActionBlock!.Parameters["duration_seconds"].Should().Be("600");

        _ = analyzer.Analyze("/slow", "twitch").PlatformActionBlock!.Parameters.Should().ContainKey("slow_mode");
        _ = analyzer.Analyze("/followers", "twitch").PlatformActionBlock!.Parameters.Should().ContainKey("follower_mode");
        _ = analyzer.Analyze("/marker", "twitch").PlatformActionBlock!.Parameters.Should().BeEmpty();
        _ = analyzer.Analyze("/commercial", "twitch").PlatformActionBlock!.Parameters["length_seconds"].Should().Be("30");
        _ = analyzer.Analyze("/purge", "discord").PlatformActionBlock!.Parameters["amount"].Should().Be("10");
        _ = analyzer.Analyze("/slowmode", "discord").PlatformActionBlock!.Parameters["seconds"].Should().Be("0");

        SlashCommandAnalysisResult banNoArgs = analyzer.Analyze("/ban", "twitch");
        _ = banNoArgs.PlatformActionBlock!.Parameters.Should().BeEmpty();

        SlashCommandAnalysisResult roleAdd = analyzer.Analyze("/role add @bob 123", "discord");
        _ = roleAdd.ActionId.Should().Be("discord.add_role");
        _ = roleAdd.PlatformActionBlock!.Parameters["target_user"].Should().Be("bob");
        _ = roleAdd.PlatformActionBlock.Parameters["role_id"].Should().Be("123");

        SlashCommandAnalysisResult roleRemove = analyzer.Analyze("/role remove @bob 123", "discord");
        _ = roleRemove.ActionId.Should().Be("discord.remove_role");

        SlashCommandAnalysisResult roleImplicit = analyzer.Analyze("/role @bob", "discord");
        _ = roleImplicit.PlatformActionBlock!.Parameters["target_user"].Should().Be("bob");

        SlashCommandAnalysisResult roleEmpty = analyzer.Analyze("/role remove", "discord");
        _ = roleEmpty.PlatformActionBlock!.Parameters.Should().BeEmpty();
    }

    #endregion SlashCommandMigrationAnalyzer

    #region LegacyTagMigrationConverter

    /// <summary>
    /// Verifies <see cref="LegacyTagMigrationConverter.Convert"/> covers remaining transpiler branches across
    /// PhantomBot, Nightbot, StreamElements, Streamlabs, Firebot, Streamer.bot, and Mix It Up syntaxes,
    /// including arithmetic parser expressions, eval operands, custom API path splitting, and host extraction.
    /// </summary>
    [Fact]
    [Trait("Member", "LegacyTagMigrationConverter.Convert")]
    public void LegacyTagMigrationConverterConvertWhenGivenEdgeTemplatesCoversAllTranspilerPaths()
    {
        LegacyTagMigrationConverter converter = new();

        LegacyCommandMigrationResult pbFallbackEmpty = converter.Convert(new("cmd", "(1=)", LegacyBotSource.PhantomBot));
        _ = pbFallbackEmpty.ConvertedTemplate.Should().NotBeNull();

        LegacyCommandMigrationResult pbFallbackNested = converter.Convert(new("cmd", "(1=(sender))", LegacyBotSource.PhantomBot));
        _ = pbFallbackNested.ConvertedTemplate.Should().Contain("{sender}");

        LegacyCommandMigrationResult pbFallbackWord = converter.Convert(new("cmd", "(1=fallback)", LegacyBotSource.PhantomBot));
        _ = pbFallbackWord.ConvertedTemplate.Should().Contain("fallback");

        LegacyCommandMigrationResult pbFallbackSpaced = converter.Convert(new("cmd", "(1=hello world)", LegacyBotSource.PhantomBot));
        _ = pbFallbackSpaced.ConvertedTemplate.Should().Contain("hello world");

        LegacyCommandMigrationResult pbEmptyMath = converter.Convert(new("cmd", "(math )", LegacyBotSource.PhantomBot));
        _ = pbEmptyMath.ConvertedTemplate.Should().NotBeNull();

        LegacyCommandMigrationResult pbEmptyArgs = converter.Convert(new("cmd", "(readfilerand) (random) (choice) (count)", LegacyBotSource.PhantomBot));
        _ = pbEmptyArgs.ConvertedTemplate.Should().NotBeNull();

        LegacyCommandMigrationResult pbCommaPair = converter.Convert(new("cmd", "(replace foo, bar, baz)", LegacyBotSource.PhantomBot));
        _ = pbCommaPair.ConvertedTemplate.Should().NotBeNull();

        LegacyCommandMigrationResult pbUserOnlyDup = converter.Convert(new("cmd", "(useronly alice) (useronly alice) (gameonly Chess) (gameonly Chess) (readfile facts.txt) (readfile facts.txt)", LegacyBotSource.PhantomBot));
        _ = pbUserOnlyDup.AllowedUsers.Should().ContainSingle().Which.Should().Be("alice");
        _ = pbUserOnlyDup.AllowedGames.Should().ContainSingle().Which.Should().Be("Chess");
        _ = pbUserOnlyDup.ReferencedVirtualFiles.Should().ContainSingle().Which.Should().Be("facts.txt");

        LegacyCommandMigrationResult pbSecretHosts = converter.Convert(new("!!!", "(customapi https://user@api.example.com:8443/v1?k=(token)) (customapi https://[::1]:8080/x?k=(token)) (customapi https://[::1/x?k=(token))", LegacyBotSource.PhantomBot));
        _ = pbSecretHosts.DiscoveredSecrets.Should().NotBeEmpty();

        LegacyCommandMigrationResult pbEmptyTrigger = converter.Convert(new("   ", "(customapi https://api.example.com/v1?k=(token))", LegacyBotSource.PhantomBot));
        _ = pbEmptyTrigger.DiscoveredSecrets.Should().ContainSingle().Which.SecretName.Should().Be("COMMAND_TOKEN");

        LegacyCommandMigrationResult nbTwitchEmpty = converter.Convert(new("cmd", "$(twitch)", LegacyBotSource.Nightbot));
        _ = nbTwitchEmpty.ConvertedTemplate.Should().BeEmpty();

        LegacyCommandMigrationResult nbTwitchSingle = converter.Convert(new("cmd", "$(twitch \"{{game}}\")", LegacyBotSource.Nightbot));
        _ = nbTwitchSingle.ConvertedTemplate.Should().Be("{game}");

        LegacyCommandMigrationResult nbTwitchCustom = converter.Convert(new("cmd", "$(twitch bob \"{{title}} {{viewers}}\")", LegacyBotSource.Nightbot));
        _ = nbTwitchCustom.ConvertedTemplate.Should().Contain("bob");

        LegacyCommandMigrationResult nbEvalDecode = converter.Convert(new("cmd", "$(eval decodeURIComponent('$(1)') || 42)", LegacyBotSource.Nightbot));
        _ = nbEvalDecode.ConvertedTemplate.Should().Contain("{or");

        LegacyCommandMigrationResult nbEvalArray = converter.Convert(new("cmd", "$(eval const a = [\"one\\ntwo\", , 3]; a[Math.floor(Math.random() * a.length)])", LegacyBotSource.Nightbot));
        _ = nbEvalArray.ConvertedTemplate.Should().Contain("{random_choice");

        LegacyCommandMigrationResult nbEvalBadArray = converter.Convert(new("cmd", "$(eval [badIdent][Math.floor(Math.random() * 1)])", LegacyBotSource.Nightbot));
        _ = nbEvalBadArray.RequiresActionBlockUpgrade.Should().BeTrue();

        LegacyCommandMigrationResult nbEvalMath = converter.Convert(new("cmd", "$(eval -(1 + 2) + +3.5 * (4 % 2) + 2 ^ 3 + Math.abs(-1) + Math.ceil(1.2) + Math.floor(1.8) + Math.round(1.5) + Math.round(1.56, 1) + Math.min(1, 2) + Math.max(1, 2) + Math.pow(2, 3) + Number('5') + parseInt('$(1)', 10);)", LegacyBotSource.Nightbot));
        _ = nbEvalMath.ConvertedTemplate.Should().Contain("{math");

        LegacyCommandMigrationResult nbEvalBadCases = converter.Convert(new("cmd", "$(eval -)", LegacyBotSource.Nightbot));
        _ = nbEvalBadCases.RequiresActionBlockUpgrade.Should().BeTrue();

        string[] invalidEvals =
        [
            "$(eval 1 + )",
            "$(eval 1 * )",
            "$(eval 2 ^ )",
            "$(eval (1 + ))",
            "$(eval 'unclosed')",
            "$(eval 'not a tag here')",
            "$(eval $ + 1)",
            "$(eval $! + 1)",
            "$(eval $bad + 1)",
            "$(eval Math.foo(1))",
            "$(eval Math.abs())",
            "$(eval Math.abs(1 + ))",
            "$(eval foo)",
            "$(eval 1.2.3)",
            "$(eval -foo)",
            "$(eval 1 + 2; bad)",
        ];
        foreach (string expr in invalidEvals)
        {
            LegacyCommandMigrationResult invalid = converter.Convert(new("cmd", expr, LegacyBotSource.Nightbot));
            _ = invalid.RequiresActionBlockUpgrade.Should().BeTrue("expression '{0}' should promote to ClearScript", expr);
        }

        LegacyCommandMigrationResult seApi = converter.Convert(new("cmd", "${customapi.https://api.example.com/data user.name} ${customapi.https://api.example.com/data.json} ${customapi.https://api.example.com/data.json.user.name} ${customapi.https://api.example.com} ${customapi.not_a_url} ${customapi.https://api.example.com/x } ${user} ${touser 'bob'} ${touser}", LegacyBotSource.StreamElements));
        _ = seApi.ConvertedTemplate.Should().Contain("{api");

        LegacyCommandMigrationResult seMath = converter.Convert(new("cmd", "${1 + 2} ${user.name}", LegacyBotSource.StreamElements));
        _ = seMath.ConvertedTemplate.Should().NotBeNull();

        LegacyCommandMigrationResult slBackslash = converter.Convert(new("cmd", "$readapi(https://api.example.com/a\\b)", LegacyBotSource.Streamlabs));
        _ = slBackslash.ConvertedTemplate.Should().Contain("{api");

        LegacyCommandMigrationResult fbAndOthers = converter.Convert(new("cmd", "$user $arg[1]", LegacyBotSource.Firebot));
        _ = fbAndOthers.ConvertedTemplate.Should().NotBeNull();

        LegacyCommandMigrationResult sb = converter.Convert(new("cmd", "%user% %rawInput%", LegacyBotSource.StreamerBot));
        _ = sb.ConvertedTemplate.Should().NotBeNull();

        LegacyCommandMigrationResult miu = converter.Convert(new("cmd", "$username %user%", LegacyBotSource.MixItUp));
        _ = miu.ConvertedTemplate.Should().NotBeNull();

        LegacyCommandMigrationResult evalReplace = converter.Convert(new("cmd", "$(eval decodeURIComponent('$(1)').replace('a\\tb', 'c\\rd'))", LegacyBotSource.Nightbot));
        _ = evalReplace.ConvertedTemplate.Should().Contain("{replace");
    }

    #endregion LegacyTagMigrationConverter

    #region Private Helpers

    /// <summary>
    /// Collects all items yielded by an asynchronous enumerable sequence.
    /// </summary>
    /// <typeparam name="T">Element type.</typeparam>
    /// <param name="source">Source async stream.</param>
    /// <returns>Materialized list of elements.</returns>
    private static async Task<List<T>> CollectAsync<T>(IAsyncEnumerable<T> source)
    {
        List<T> items = [];
        await foreach (T item in source.ConfigureAwait(false))
        {
            items.Add(item);
        }

        return items;
    }

    /// <summary>
    /// Compresses UTF-8 SQL text into GZip bytes.
    /// </summary>
    /// <param name="text">Plain SQL text.</param>
    /// <returns>GZip-compressed byte array.</returns>
    private static byte[] CompressGzip(string text)
    {
        using MemoryStream output = new();
        using (GZipStream gz = new(output, CompressionLevel.Fastest, leaveOpen: true))
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            gz.Write(bytes, 0, bytes.Length);
        }

        return output.ToArray();
    }

    /// <summary>
    /// Exercises all <see cref="Stream"/> members on the private nested <c>PrefixStream</c> type of a SQL dump reader.
    /// </summary>
    /// <param name="readerType">Either <see cref="SqlDumpReader"/> or <see cref="H2SqlDumpReader"/>.</param>
    private static void ExercisePrivatePrefixStream(Type readerType)
    {
        Type prefixType = readerType.GetNestedType("PrefixStream", BindingFlags.NonPublic)!;
        using MemoryStream inner = new([3, 4]);
        using Stream prefixStream = (Stream)Activator.CreateInstance(prefixType, new byte[] { 1, 2 }, inner)!;

        _ = prefixStream.CanRead.Should().BeTrue();
        _ = prefixStream.CanSeek.Should().BeFalse();
        _ = prefixStream.CanWrite.Should().BeFalse();
        prefixStream.Flush();

        Action getLength = () => _ = prefixStream.Length;
        Action getPosition = () => _ = prefixStream.Position;
        Action setPosition = () => prefixStream.Position = 0;
        Action seek = () => _ = prefixStream.Seek(0, SeekOrigin.Begin);
        Action setLength = () => prefixStream.SetLength(1);
        Action write = () => prefixStream.Write([1], 0, 1);
        Action nullRead = () => _ = prefixStream.Read(null!, 0, 0);

        _ = getLength.Should().Throw<NotSupportedException>();
        _ = getPosition.Should().Throw<NotSupportedException>();
        _ = setPosition.Should().Throw<NotSupportedException>();
        _ = seek.Should().Throw<NotSupportedException>();
        _ = setLength.Should().Throw<NotSupportedException>();
        _ = write.Should().Throw<NotSupportedException>();
        _ = nullRead.Should().Throw<ArgumentNullException>();

        byte[] buffer = new byte[4];
        _ = prefixStream.Read(buffer, 0, 2).Should().Be(2);
        _ = buffer.AsSpan(0, 2).ToArray().Should().Equal(1, 2);
        _ = prefixStream.Read(buffer, 0, 2).Should().Be(2);
        _ = buffer.AsSpan(0, 2).ToArray().Should().Equal(3, 4);
    }

    /// <summary>
    /// Minimal non-readable stream used to verify <see cref="BoundedDecompressionStream"/> constructor validation.
    /// </summary>
    private sealed class NonReadableStream : Stream
    {
        /// <inheritdoc/>
        public override bool CanRead => false;

        /// <inheritdoc/>
        public override bool CanSeek => false;

        /// <inheritdoc/>
        public override bool CanWrite => false;

        /// <inheritdoc/>
        public override long Length => throw new NotSupportedException();

        /// <inheritdoc/>
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        /// <inheritdoc/>
        public override void Flush()
        {
        }

        /// <inheritdoc/>
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        /// <inheritdoc/>
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        /// <inheritdoc/>
        public override void SetLength(long value) => throw new NotSupportedException();

        /// <inheritdoc/>
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>
    /// Non-seekable readable stream used to exercise header-prefix replay in SQL dump readers.
    /// </summary>
    /// <param name="data">Backing byte buffer.</param>
    private sealed class NonSeekableReadStream(byte[] data) : Stream
    {
        /// <summary>Current read offset into the backing data array.</summary>
        private int _offset;

        /// <inheritdoc/>
        public override bool CanRead => true;

        /// <inheritdoc/>
        public override bool CanSeek => false;

        /// <inheritdoc/>
        public override bool CanWrite => false;

        /// <inheritdoc/>
        public override long Length => throw new NotSupportedException();

        /// <inheritdoc/>
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        /// <inheritdoc/>
        public override void Flush()
        {
        }

        /// <inheritdoc/>
        public override int Read(byte[] buffer, int offset, int count)
        {
            ArgumentNullException.ThrowIfNull(buffer);
            int remaining = data.Length - this._offset;
            if (remaining <= 0)
            {
                return 0;
            }

            int toCopy = Math.Min(count, remaining);
            Array.Copy(data, this._offset, buffer, offset, toCopy);
            this._offset += toCopy;
            return toCopy;
        }

        /// <inheritdoc/>
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            int remaining = data.Length - this._offset;
            if (remaining <= 0)
            {
                return ValueTask.FromResult(0);
            }

            int toCopy = Math.Min(buffer.Length, remaining);
            data.AsMemory(this._offset, toCopy).CopyTo(buffer);
            this._offset += toCopy;
            return ValueTask.FromResult(toCopy);
        }

        /// <inheritdoc/>
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        /// <inheritdoc/>
        public override void SetLength(long value) => throw new NotSupportedException();

        /// <inheritdoc/>
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    #endregion Private Helpers
}
