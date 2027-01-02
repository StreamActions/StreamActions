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
using StreamActions.Daemon.Cli;
using StreamActions.Daemon.Docs;
using System.Text.Json.Nodes;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Daemon.Tests;

/// <summary>
/// Unit and integration tests covering <see cref="DocsGenerator"/> and <see cref="DaemonCliParser"/>
/// offline documentation generation and drift verification flags.
/// </summary>
public sealed class DocsGeneratorTests
{
    /// <summary>
    /// Expected set of generated files produced by <see cref="DocsGenerator.RunAsync"/>.
    /// </summary>
    private static readonly string[] _expectedOutputFiles =
    [
        "tags-catalog.json",
        "tags-catalog.md",
        "action-blocks.json",
        "action-blocks.md",
        "permissions-catalog.json",
        "permissions-catalog.md",
        "cli-and-bot-commands.md",
        "clearscript-api.md",
        "streamactions.d.ts",
        "openapi.json",
        "openapi.md",
    ];

    /// <summary>
    /// Expected JSON catalog files synchronized to the Web embedded resources folder.
    /// </summary>
    private static readonly string[] _expectedSyncedFiles =
    [
        "tags-catalog.json",
        "action-blocks.json",
        "permissions-catalog.json",
    ];

    #region Parse

    /// <summary>
    /// Verifies that <see cref="DaemonCliParser.Parse"/> parses <c>--generate-docs</c> (bare, space-separated,
    /// and equals-delimited) alongside <c>--verify-no-changes</c>.
    /// </summary>
    /// <param name="args">Command-line arguments to parse.</param>
    /// <param name="expectedOutputDir">Expected parsed output directory override.</param>
    /// <param name="expectedVerify">Expected <see cref="DaemonCliOptions.VerifyNoChanges"/> value.</param>
    [Theory]
    [Trait("Member", "Parse")]
    [InlineData(new[] { "--generate-docs" }, null, false)]
    [InlineData(new[] { "--generate-docs", "--verify-no-changes" }, null, true)]
    [InlineData(new[] { "--generate-docs", "custom/out" }, "custom/out", false)]
    [InlineData(new[] { "--generate-docs=custom/out", "--verify-no-changes" }, "custom/out", true)]
    public void Parse_WhenGenerateDocsFlagsProvided_SetsExpectedOptions(
        string[] args,
        string? expectedOutputDir,
        bool expectedVerify)
    {
        DaemonCliOptions parsed = DaemonCliParser.Parse(args);

        _ = parsed.GenerateDocs.Should().BeTrue();
        _ = parsed.GenerateDocsOutputDir.Should().Be(expectedOutputDir);
        _ = parsed.VerifyNoChanges.Should().Be(expectedVerify);
        _ = parsed.RemainingArgs.Should().BeEmpty();
    }

    #endregion Parse

    #region RunAsync

    /// <summary>
    /// Verifies that <see cref="DocsGenerator.RunAsync"/> writes all 11 deterministic files and synced JSON catalogs
    /// offline with LF line endings, valid JSON schemas, and non-empty TypeScript/Markdown content.
    /// </summary>
    [Fact]
    [Trait("Member", "RunAsync")]
    public async Task RunAsync_WhenGeneratingTwice_ProducesIdenticalDeterministicArtifactsAndValidSchemas()
    {
        CancellationToken cancellationToken = XunitTestContext.Current.CancellationToken;
        string rootDir = CreateTempDirectory();
        try
        {
            string run1Dir = Path.Combine(rootDir, "run1");
            string run1WebDir = Path.Combine(rootDir, "web1");
            string run2Dir = Path.Combine(rootDir, "run2");
            string run2WebDir = Path.Combine(rootDir, "web2");

            using StringWriter out1 = new();
            using StringWriter err1 = new();
            int exit1 = await DocsGenerator.RunAsync(run1Dir, verifyNoChanges: false, out1, err1, run1WebDir, cancellationToken);

            using StringWriter out2 = new();
            using StringWriter err2 = new();
            int exit2 = await DocsGenerator.RunAsync(run2Dir, verifyNoChanges: false, out2, err2, run2WebDir, cancellationToken);

            _ = exit1.Should().Be(0);
            _ = exit2.Should().Be(0);
            _ = err1.ToString().Should().BeEmpty();
            _ = err2.ToString().Should().BeEmpty();

            foreach (string fileName in _expectedOutputFiles)
            {
                string path1 = Path.Combine(run1Dir, fileName);
                string path2 = Path.Combine(run2Dir, fileName);
                _ = File.Exists(path1).Should().BeTrue($"expected {fileName} to be generated");
                _ = File.Exists(path2).Should().BeTrue($"expected {fileName} to be generated on second run");

                string content1 = await File.ReadAllTextAsync(path1, cancellationToken);
                string content2 = await File.ReadAllTextAsync(path2, cancellationToken);
                _ = content1.Should().Be(content2, $"{fileName} must be byte-for-byte deterministic across runs");
                _ = content1.Should().NotBeNullOrWhiteSpace();
                _ = content1.Should().NotContain("\r\n", $"{fileName} must use LF line endings");
                _ = content1.Should().EndWith("\n", $"{fileName} must end with a trailing newline");
            }

            foreach (string syncedFile in _expectedSyncedFiles)
            {
                string primaryPath = Path.Combine(run1Dir, syncedFile);
                string syncedPath = Path.Combine(run1WebDir, syncedFile);
                _ = File.Exists(syncedPath).Should().BeTrue($"expected synced {syncedFile}");
                string primary = await File.ReadAllTextAsync(primaryPath, cancellationToken);
                string synced = await File.ReadAllTextAsync(syncedPath, cancellationToken);
                _ = synced.Should().Be(primary);
            }

            JsonNode? tagsJson = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(run1Dir, "tags-catalog.json"), cancellationToken));
            _ = tagsJson.Should().NotBeNull();
            JsonArray tagsArray = tagsJson!["tags"]!.AsArray();
            _ = tagsArray.Should().NotBeEmpty();

            string[] requiredComparisonTags = ["gte", "lte", "==", "!=", ">", "<", ">=", "<="];
            List<string> tagNames = [];
            foreach (JsonNode? tagNode in tagsArray)
            {
                _ = tagNode.Should().NotBeNull();
                string tagName = tagNode!["tagName"]!.GetValue<string>();
                tagNames.Add(tagName);
                JsonArray? examplesArray = tagNode["examples"]?.AsArray();
                _ = examplesArray.Should().NotBeNull($"tag '{tagName}' must include an examples array");
                List<string> examples = [.. examplesArray!.Select(static node => node?.GetValue<string>() ?? string.Empty)];
                _ = examples.Should().NotBeEmpty($"tag '{tagName}' must include at least one example");
                _ = examples.Should().OnlyContain(static ex => !string.IsNullOrWhiteSpace(ex), $"tag '{tagName}' examples must be non-whitespace");
                _ = examples.Should().Contain(
                    ex => ex.Contains($"{{{tagName}", StringComparison.OrdinalIgnoreCase),
                    $"tag '{tagName}' must include at least one example demonstrating '{{{tagName}'");
            }

            _ = tagNames.Should().Contain(requiredComparisonTags);

            string tagsMarkdown = await File.ReadAllTextAsync(Path.Combine(run1Dir, "tags-catalog.md"), cancellationToken);
            _ = tagsMarkdown.Should().ContainAll(
                "[tags-catalog.json](tags-catalog.json)",
                "| Platform | Tag | Handler | Description | Examples |");
            foreach (string comparisonTag in requiredComparisonTags)
            {
                _ = tagsMarkdown.Should().Contain($"`{{{comparisonTag}}}`");
            }

            string actionBlocksMarkdown = await File.ReadAllTextAsync(Path.Combine(run1Dir, "action-blocks.md"), cancellationToken);
            _ = actionBlocksMarkdown.Should().Contain("[action-blocks.json](action-blocks.json)");

            string permissionsMarkdown = await File.ReadAllTextAsync(Path.Combine(run1Dir, "permissions-catalog.md"), cancellationToken);
            _ = permissionsMarkdown.Should().Contain("[permissions-catalog.json](permissions-catalog.json)");

            JsonNode? actionBlocksJson = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(run1Dir, "action-blocks.json"), cancellationToken));
            _ = actionBlocksJson.Should().NotBeNull();
            _ = actionBlocksJson!["actions"]!.AsArray().Should().NotBeEmpty();
            _ = actionBlocksJson["triggers"]!.AsArray().Should().NotBeEmpty();

            JsonNode? permissionsJson = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(run1Dir, "permissions-catalog.json"), cancellationToken));
            _ = permissionsJson.Should().NotBeNull();
            _ = permissionsJson!["permissions"]!.AsArray().Should().NotBeEmpty();

            JsonNode? openApiJson = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(run1Dir, "openapi.json"), cancellationToken));
            _ = openApiJson.Should().NotBeNull();
            _ = openApiJson!["openapi"]!.GetValue<string>().Should().StartWith("3.1");
            List<string> openApiPaths = [.. openApiJson["paths"]!.AsObject().Select(static kv => kv.Key)];
            _ = openApiPaths.Should().NotBeEmpty();

            string openApiMarkdown = await File.ReadAllTextAsync(Path.Combine(run1Dir, "openapi.md"), cancellationToken);
            _ = openApiMarkdown.Should().ContainAll(
                "# HTTP and Webhook API Reference (OpenAPI 3.1)",
                "[openapi.json](openapi.json)",
                "| Method | Path | Tag | Summary / Operation ID | Parameters | Request Body | Responses |",
                openApiPaths[0]);

            string dts = await File.ReadAllTextAsync(Path.Combine(run1Dir, "streamactions.d.ts"), cancellationToken);
            _ = dts.Should().ContainAll("ScopedDollarProxy", "ScriptContextObject", "ScopedKeyValueScriptApi", "YouTubeNamespaceProxy", "declare namespace twitch");

            string clearScriptMarkdown = await File.ReadAllTextAsync(Path.Combine(run1Dir, "clearscript-api.md"), cancellationToken);
            _ = clearScriptMarkdown.Should().ContainAll(
                "# ClearScript JavaScript API Reference",
                "[streamactions.d.ts](streamactions.d.ts)",
                "```ts",
                "`context.kv`",
                "`importScript(path)`",
                "`twitch`",
                "`StreamActionsYouTubeApi`",
                "`StreamActionsDiscordApi`",
                "`StreamActionsIntegrationsApi`");

            string cliDoc = await File.ReadAllTextAsync(Path.Combine(run1Dir, "cli-and-bot-commands.md"), cancellationToken);
            _ = cliDoc.Should().ContainAll("--generate-docs", "--verify-no-changes", "backup-root-key", "Built-In Chat Commands");
        }
        finally
        {
            TryDeleteDirectory(rootDir);
        }
    }

    /// <summary>
    /// Verifies that <see cref="DocsGenerator.RunAsync"/> with <c>verifyNoChanges: true</c> returns <c>0</c>
    /// when files match and returns <c>1</c> reporting exact drifted paths without overwriting when modified.
    /// </summary>
    [Fact]
    [Trait("Member", "RunAsync")]
    public async Task RunAsync_WhenVerifyNoChangesEnabled_ReturnsZeroWhenCleanAndOneOnDrift()
    {
        CancellationToken cancellationToken = XunitTestContext.Current.CancellationToken;
        string rootDir = CreateTempDirectory();
        try
        {
            string outDir = Path.Combine(rootDir, "generated");
            string webDir = Path.Combine(rootDir, "web-docs");

            using StringWriter genOut = new();
            using StringWriter genErr = new();
            int genExit = await DocsGenerator.RunAsync(outDir, verifyNoChanges: false, genOut, genErr, webDir, cancellationToken);
            _ = genExit.Should().Be(0);

            using StringWriter cleanOut = new();
            using StringWriter cleanErr = new();
            int cleanExit = await DocsGenerator.RunAsync(outDir, verifyNoChanges: true, cleanOut, cleanErr, webDir, cancellationToken);
            _ = cleanExit.Should().Be(0);
            _ = cleanErr.ToString().Should().BeEmpty();

            string driftedFile = Path.Combine(outDir, "tags-catalog.json");
            const string driftedContent = "{ \"drifted\": true }\n";
            await File.WriteAllTextAsync(driftedFile, driftedContent, cancellationToken);

            string missingSyncedFile = Path.Combine(webDir, "permissions-catalog.json");
            File.Delete(missingSyncedFile);

            using StringWriter driftOut = new();
            using StringWriter driftErr = new();
            int driftExit = await DocsGenerator.RunAsync(outDir, verifyNoChanges: true, driftOut, driftErr, webDir, cancellationToken);

            _ = driftExit.Should().Be(1);
            _ = driftErr.ToString().Should().Contain("DRIFTED:").And.Contain("tags-catalog.json").And.Contain("MISSING:").And.Contain("permissions-catalog.json");
            _ = (await File.ReadAllTextAsync(driftedFile, cancellationToken)).Should().Be(driftedContent, "verify mode must not overwrite drifted files");
            _ = File.Exists(missingSyncedFile).Should().BeFalse("verify mode must not recreate missing files");
        }
        finally
        {
            TryDeleteDirectory(rootDir);
        }
    }

    #endregion RunAsync

    /// <summary>
    /// Creates an isolated temporary directory for test output artifacts.
    /// </summary>
    /// <returns>The created directory path.</returns>
    private static string CreateTempDirectory()
    {
        string path = Path.Combine(Path.GetTempPath(), $"sa-docs-test-{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>
    /// Removes a temporary directory tree on a best-effort basis during test cleanup.
    /// </summary>
    /// <param name="path">The directory path to delete.</param>
    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
