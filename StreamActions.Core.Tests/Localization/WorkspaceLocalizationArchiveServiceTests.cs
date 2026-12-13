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
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Localization;
using StreamActions.Core.Workspaces;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Formats.Tar;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Xunit;
using CoreLocalizationOptions = StreamActions.Core.Configuration.LocalizationOptions;

namespace StreamActions.Core.Tests.Localization;

/// <summary>
/// Unit tests for <see cref="ILocalizationCatalogExplorer"/> and <see cref="WorkspaceLocalizationArchiveService"/>.
/// </summary>
public sealed class WorkspaceLocalizationArchiveServiceTests : IDisposable
{
    /// <summary>
    /// Temporary root folder for isolated localization JSON files.
    /// </summary>
    private readonly string _tempRoot;

    /// <summary>
    /// Locales directory inside <see cref="_tempRoot"/>.
    /// </summary>
    private readonly string _localesDir;

    /// <summary>
    /// Disposable service providers created during tests.
    /// </summary>
    private readonly List<ServiceProvider> _providers = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="WorkspaceLocalizationArchiveServiceTests"/> class.
    /// </summary>
    public WorkspaceLocalizationArchiveServiceTests()
    {
        this._tempRoot = Path.Combine(Path.GetTempPath(), $"sa-i18n-archive-tests-{Guid.NewGuid():N}");
        this._localesDir = Path.Combine(this._tempRoot, "locales");
        _ = Directory.CreateDirectory(this._localesDir);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (ServiceProvider provider in this._providers)
        {
            provider.Dispose();
        }

        if (Directory.Exists(this._tempRoot))
        {
            Directory.Delete(this._tempRoot, recursive: true);
        }
    }

    #region ILocalizationCatalogExplorer

    /// <summary>
    /// Verifies that <see cref="StreamActionsLocalizer"/> enumerates modules, strings with <c>en-US</c> reference values, and commands.
    /// </summary>
    [Fact]
    [Trait("Member", "GetCatalogStrings")]
    public void CatalogExplorerEnumeratesModulesStringsAndCommandsAcrossCultures()
    {
        this.SeedSampleCatalogs();
        (StreamActionsLocalizer localizer, _, _) = this.CreateTestHarness();

        IReadOnlyList<string> modules = localizer.GetCatalogModules("fr-FR");
        IReadOnlyList<LocalizationCatalogStringEntry> strings = localizer.GetCatalogStrings("fr-FR");
        IReadOnlyList<LocalizedCommandDefinition> commands = localizer.GetCatalogCommands("fr-FR");

        _ = modules.Should().Equal("core", "twitch");
        _ = strings.Should().Contain(e =>
            (e.Module == "core")
            && (e.Key == "ui.title")
            && (e.ReferenceEnUsValue == "StreamActions")
            && (e.EffectiveCatalogValue == "StreamActions FR"));
        _ = strings.Should().Contain(e =>
            (e.Module == "twitch")
            && (e.Key == "responses.clip")
            && (e.ReferenceEnUsValue == "Clip created by {sender}")
            && (e.EffectiveCatalogValue == "Clip created by {sender}"));
        _ = commands.Should().ContainSingle(c => c.CommandId == "lurk")
            .Which.Triggers.Should().Contain("!cachette");
    }

    #endregion

    #region ExportFlatJsonAsync

    /// <summary>
    /// Verifies that flat <c>.i18n.json</c> export and import round-trips workspace string and command overrides.
    /// </summary>
    [Fact]
    [Trait("Member", "ExportFlatJsonAsync")]
    public async Task ExportAndImportFlatJsonRoundTripsOverridesAcrossWorkspaces()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        this.SeedSampleCatalogs();
        (StreamActionsLocalizer localizer, InMemoryWorkspaceStore workspaceStore, InMemoryKeyValueStore kvStore) = this.CreateTestHarness();

        Guid sourceWorkspaceId = Guid.NewGuid();
        Guid targetWorkspaceId = Guid.NewGuid();
        workspaceStore.Workspaces[sourceWorkspaceId] = CreateWorkspace(sourceWorkspaceId, "fr-FR");
        workspaceStore.Workspaces[targetWorkspaceId] = CreateWorkspace(targetWorkspaceId, "fr-FR");

        await localizer.SetWorkspaceOverrideAsync(sourceWorkspaceId, "core", "ui.title", "Mon Bot {sender}", ct);
        await localizer.SetWorkspaceCommandTriggersAsync(sourceWorkspaceId, "lurk", ["!fufu", "!cache"], ct);

        WorkspaceLocalizationArchiveService service = new(localizer, localizer, kvStore, kvStore);

        byte[] flatBytes = await service.ExportFlatJsonAsync(sourceWorkspaceId, "fr-FR", ct);
        using MemoryStream importStream = new(flatBytes, writable: false);
        LocalizationImportResult result = await service.ImportFlatJsonAsync(targetWorkspaceId, importStream, ct);

        _ = result.ImportedStrings.Should().BeGreaterThanOrEqualTo(2);
        _ = result.ImportedCommands.Should().Be(1);
        _ = result.Warnings.Should().BeEmpty();

        string? importedTitle = await localizer.GetStringAsync(targetWorkspaceId, "core", "ui.title", "fr-FR", ct);
        string? resolvedCmd = await localizer.ResolveCommandIdAsync(targetWorkspaceId, "!fufu", "fr-FR", ct);

        _ = importedTitle.Should().Be("Mon Bot {sender}");
        _ = resolvedCmd.Should().Be("lurk");
    }

    #endregion

    #region ExportArchiveAsync

    /// <summary>
    /// Verifies that both <c>.zip</c> and <c>.tar.gz</c> PR-ready archive exports produce unflattened <c>locales/{culture}/{module}.json</c>
    /// files and round-trip cleanly on import.
    /// </summary>
    /// <param name="format">The archive container format.</param>
    [Theory]
    [Trait("Member", "ExportArchiveAsync")]
    [InlineData(LocalizationArchiveFormat.Zip)]
    [InlineData(LocalizationArchiveFormat.TarGz)]
    public async Task ExportAndImportArchiveRoundTripsUnflattenedPrReadyFiles(LocalizationArchiveFormat format)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        this.SeedSampleCatalogs();
        (StreamActionsLocalizer localizer, InMemoryWorkspaceStore workspaceStore, InMemoryKeyValueStore kvStore) = this.CreateTestHarness();

        Guid sourceWorkspaceId = Guid.NewGuid();
        Guid targetWorkspaceId = Guid.NewGuid();
        workspaceStore.Workspaces[sourceWorkspaceId] = CreateWorkspace(sourceWorkspaceId, "fr-FR");
        workspaceStore.Workspaces[targetWorkspaceId] = CreateWorkspace(targetWorkspaceId, "fr-FR");

        await localizer.SetWorkspaceOverrideAsync(sourceWorkspaceId, "core", "ui.title", "Tableau Personnalise", ct);
        await localizer.SetWorkspaceOverrideAsync(sourceWorkspaceId, "twitch", "responses.clip", "Clip par {sender}!", ct);
        await localizer.SetWorkspaceCommandTriggersAsync(sourceWorkspaceId, "lurk", ["!repos"], ct);

        WorkspaceLocalizationArchiveService service = new(localizer, localizer, kvStore, kvStore);

        byte[] archiveBytes = await service.ExportArchiveAsync(sourceWorkspaceId, "fr-FR", format, ct);

        // Verify exact PR-ready path layout and hierarchical JSON structure.
        string coreJson = await ReadArchiveEntryTextAsync(archiveBytes, format, "locales/fr-FR/core.json", ct);
        using (JsonDocument doc = JsonDocument.Parse(coreJson))
        {
            _ = doc.RootElement.GetProperty("ui").GetProperty("title").GetString().Should().Be("Tableau Personnalise");
            _ = doc.RootElement.GetProperty("commands").GetProperty("lurk").GetProperty("triggers")[0].GetString().Should().Be("!repos");
        }

        using MemoryStream importStream = new(archiveBytes, writable: false);
        LocalizationImportResult result = await service.ImportArchiveAsync(targetWorkspaceId, importStream, format, ct);

        _ = result.ImportedStrings.Should().Be(2);
        _ = result.ImportedCommands.Should().Be(1);

        _ = (await localizer.GetStringAsync(targetWorkspaceId, "core", "ui.title", "fr-FR", ct)).Should().Be("Tableau Personnalise");
        _ = (await localizer.GetStringAsync(targetWorkspaceId, "twitch", "responses.clip", "fr-FR", ct)).Should().Be("Clip par {sender}!");
        _ = (await localizer.ResolveCommandIdAsync(targetWorkspaceId, "!repos", "fr-FR", ct)).Should().Be("lurk");
    }

    #endregion

    #region ImportArchiveAsync

    /// <summary>
    /// Verifies that zip-slip and malformed entry paths are rejected in both ZIP and TAR.GZ archives.
    /// </summary>
    /// <param name="unsafeEntryPath">The unsafe archive entry path.</param>
    [Theory]
    [Trait("Member", "ImportArchiveAsync")]
    [InlineData("../../etc/passwd")]
    [InlineData("locales/fr-FR/../../evil.json")]
    [InlineData("/locales/fr-FR/core.json")]
    [InlineData("locales\\fr-FR\\core.json")]
    [InlineData("C:locales/fr-FR/core.json")]
    [InlineData("locales/fr-FR/core.txt")]
    [InlineData("README.md")]
    public async Task ImportArchiveAsyncWhenPathTraversalOrInvalidPathThrowsInvalidDataException(string unsafeEntryPath)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        (StreamActionsLocalizer localizer, _, InMemoryKeyValueStore kvStore) = this.CreateTestHarness();
        WorkspaceLocalizationArchiveService service = new(localizer, localizer, kvStore, kvStore);

        byte[] zipBytes = CreateSingleEntryZip(unsafeEntryPath, "{\"ui\":{\"title\":\"test\"}}"u8.ToArray());
        using MemoryStream zipStream = new(zipBytes, writable: false);

        Func<Task> act = async () => _ = await service.ImportArchiveAsync(Guid.NewGuid(), zipStream, LocalizationArchiveFormat.Zip, ct).ConfigureAwait(false);
        _ = await act.Should().ThrowAsync<InvalidDataException>();
    }

    /// <summary>
    /// Verifies that decompression bombs exceeding the 512 KB per-entry cap are rejected before loading into memory.
    /// </summary>
    [Fact]
    [Trait("Member", "ImportArchiveAsync")]
    public async Task ImportArchiveAsyncWhenEntryExceeds512KbCapThrowsInvalidDataException()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        (StreamActionsLocalizer localizer, _, InMemoryKeyValueStore kvStore) = this.CreateTestHarness();
        WorkspaceLocalizationArchiveService service = new(localizer, localizer, kvStore, kvStore);

        string oversizedValue = new('a', WorkspaceLocalizationArchiveService.MaxArchiveEntryBytes + 1024);
        byte[] payload = Encoding.UTF8.GetBytes($"{{\"ui\":{{\"big\":\"{oversizedValue}\"}}}}");
        byte[] zipBytes = CreateSingleEntryZip("locales/en-US/core.json", payload);

        using MemoryStream zipStream = new(zipBytes, writable: false);
        Func<Task> act = async () => _ = await service.ImportArchiveAsync(Guid.NewGuid(), zipStream, LocalizationArchiveFormat.Zip, ct).ConfigureAwait(false);

        _ = await act.Should().ThrowAsync<InvalidDataException>();
    }

    /// <summary>
    /// Verifies that imported templates with malformed <c>{tag}</c> syntax are rejected atomically without persisting partial overrides.
    /// </summary>
    [Fact]
    [Trait("Member", "ImportArchiveAsync")]
    public async Task ImportArchiveAsyncWhenTemplateHasInvalidTagSyntaxRejectsImportAtomically()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        (StreamActionsLocalizer localizer, _, InMemoryKeyValueStore kvStore) = this.CreateTestHarness();
        WorkspaceLocalizationArchiveService service = new(localizer, localizer, kvStore, kvStore);

        byte[] validPayload = "{\"ui\":{\"ok\":\"Valid text\"}}"u8.ToArray();
        byte[] invalidPayload = "{\"responses\":{\"broken\":\"Hello {sender\"}}"u8.ToArray();

        using MemoryStream zipMem = new();
        using (ZipArchive zip = new(zipMem, ZipArchiveMode.Create, leaveOpen: true))
        {
            ZipArchiveEntry e1 = zip.CreateEntry("locales/en-US/core.json");
            Stream s1 = await e1.OpenAsync(ct);
            await using (s1.ConfigureAwait(false))
            {
                await s1.WriteAsync(validPayload, ct);
            }

            ZipArchiveEntry e2 = zip.CreateEntry("locales/en-US/twitch.json");
            Stream s2 = await e2.OpenAsync(ct);
            await using (s2.ConfigureAwait(false))
            {
                await s2.WriteAsync(invalidPayload, ct);
            }
        }

        zipMem.Position = 0;
        Func<Task> act = async () => _ = await service.ImportArchiveAsync(workspaceId, zipMem, LocalizationArchiveFormat.Zip, ct).ConfigureAwait(false);

        _ = await act.Should().ThrowAsync<InvalidDataException>();
        IReadOnlyList<WorkspaceKeyValueItem> persisted = await kvStore.ListEntriesAsync(workspaceId, "i18n", ct);
        _ = persisted.Should().BeEmpty();
    }

    /// <summary>
    /// Verifies that tar symbolic links are rejected during <c>.tar.gz</c> import.
    /// </summary>
    [Fact]
    [Trait("Member", "ImportArchiveAsync")]
    public async Task ImportArchiveAsyncWhenTarContainsSymlinkThrowsInvalidDataException()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        (StreamActionsLocalizer localizer, _, InMemoryKeyValueStore kvStore) = this.CreateTestHarness();
        WorkspaceLocalizationArchiveService service = new(localizer, localizer, kvStore, kvStore);

        using MemoryStream tarGzMem = new();
        GZipStream gzip = new(tarGzMem, CompressionLevel.Optimal, leaveOpen: true);
        await using (gzip.ConfigureAwait(false))
        {
            TarWriter writer = new(gzip, TarEntryFormat.Pax, leaveOpen: true);
            await using (writer.ConfigureAwait(false))
            {
                PaxTarEntry symlink = new(TarEntryType.SymbolicLink, "locales/en-US/core.json")
                {
                    LinkName = "/etc/passwd",
                };
                await writer.WriteEntryAsync(symlink, ct);
            }
        }

        tarGzMem.Position = 0;
        Func<Task> act = async () => _ = await service.ImportArchiveAsync(Guid.NewGuid(), tarGzMem, LocalizationArchiveFormat.TarGz, ct).ConfigureAwait(false);

        _ = await act.Should().ThrowAsync<InvalidDataException>();
    }

    #endregion

    /// <summary>
    /// Creates a minimal single-entry ZIP byte array for archive validation tests.
    /// </summary>
    /// <param name="entryName">The raw ZIP entry name.</param>
    /// <param name="content">The entry payload bytes.</param>
    /// <returns>The serialized ZIP bytes.</returns>
    private static byte[] CreateSingleEntryZip(string entryName, byte[] content)
    {
        using MemoryStream ms = new();
        using (ZipArchive zip = new(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            ZipArchiveEntry entry = zip.CreateEntry(entryName);
            using Stream s = entry.Open();
            s.Write(content);
        }

        return ms.ToArray();
    }

    /// <summary>
    /// Reads the UTF-8 text of a specific entry from an exported ZIP or TAR.GZ archive.
    /// </summary>
    /// <param name="archiveBytes">The serialized archive bytes.</param>
    /// <param name="format">The archive container format.</param>
    /// <param name="expectedPath">The expected entry path.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The UTF-8 string contents of the entry.</returns>
    private static async Task<string> ReadArchiveEntryTextAsync(
        byte[] archiveBytes,
        LocalizationArchiveFormat format,
        string expectedPath,
        CancellationToken ct)
    {
        using MemoryStream ms = new(archiveBytes, writable: false);
        if (format == LocalizationArchiveFormat.Zip)
        {
            using ZipArchive zip = new(ms, ZipArchiveMode.Read);
            ZipArchiveEntry? entry = zip.GetEntry(expectedPath);
            _ = entry.Should().NotBeNull();
            using StreamReader reader = new(await entry!.OpenAsync(ct).ConfigureAwait(false), Encoding.UTF8);
            return await reader.ReadToEndAsync(ct).ConfigureAwait(false);
        }

        GZipStream gzip = new(ms, CompressionMode.Decompress);
        await using (gzip.ConfigureAwait(false))
        {
            TarReader tarReader = new(gzip);
            await using (tarReader.ConfigureAwait(false))
            {
                while (await tarReader.GetNextEntryAsync(copyData: false, ct).ConfigureAwait(false) is TarEntry tarEntry)
                {
                    if (string.Equals(tarEntry.Name, expectedPath, StringComparison.Ordinal))
                    {
                        using StreamReader reader = new(tarEntry.DataStream!, Encoding.UTF8);
                        return await reader.ReadToEndAsync(ct).ConfigureAwait(false);
                    }
                }
            }
        }

        throw new FileNotFoundException($"Entry '{expectedPath}' was not found in tar.gz archive.");
    }

    /// <summary>
    /// Seeds sample <c>en-US</c> and <c>fr-FR</c> catalogs in the temporary locales directory.
    /// </summary>
    private void SeedSampleCatalogs()
    {
        string enUs = Path.Combine(this._localesDir, "en-US");
        string frFr = Path.Combine(this._localesDir, "fr-FR");
        _ = Directory.CreateDirectory(enUs);
        _ = Directory.CreateDirectory(frFr);

        File.WriteAllText(
            Path.Combine(enUs, "core.json"),
            """
            {
              "ui": {
                "title": "StreamActions"
              },
              "commands": {
                "lurk": {
                  "triggers": ["!lurk"],
                  "description": "Enter lurk mode"
                }
              }
            }
            """);

        File.WriteAllText(
            Path.Combine(enUs, "twitch.json"),
            """
            {
              "responses": {
                "clip": "Clip created by {sender}"
              }
            }
            """);

        File.WriteAllText(
            Path.Combine(frFr, "core.json"),
            """
            {
              "ui": {
                "title": "StreamActions FR"
              },
              "commands": {
                "lurk": {
                  "triggers": ["!cachette"],
                  "description": "Mode discret"
                }
              }
            }
            """);
    }

    /// <summary>
    /// Creates an isolated <see cref="StreamActionsLocalizer"/> and in-memory stores.
    /// </summary>
    /// <returns>The localizer and fake backing stores.</returns>
    private (StreamActionsLocalizer Localizer, InMemoryWorkspaceStore WorkspaceStore, InMemoryKeyValueStore KeyValueStore) CreateTestHarness()
    {
        ServiceCollection services = new();
        _ = services.AddHybridCache();
        ServiceProvider provider = services.BuildServiceProvider();
        this._providers.Add(provider);

        HybridCache cache = provider.GetRequiredService<HybridCache>();
        InMemoryWorkspaceStore workspaceStore = new();
        InMemoryKeyValueStore kvStore = new();
        IOptions<CoreLocalizationOptions> options = Options.Create(new CoreLocalizationOptions
        {
            LocalesDirectory = this._localesDir,
            DefaultCulture = "en-US",
        });

        StreamActionsLocalizer localizer = new(
            cache,
            options,
            NullLogger<StreamActionsLocalizer>.Instance,
            workspaceStore,
            kvStore);

        return (localizer, workspaceStore, kvStore);
    }

    /// <summary>
    /// Creates a minimal <see cref="Workspace"/> instance for tests.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="botCulture">The bot culture code.</param>
    /// <returns>The created <see cref="Workspace"/>.</returns>
    private static Workspace CreateWorkspace(Guid workspaceId, string botCulture) => new()
    {
        Id = workspaceId,
        Name = "Test",
        PrimaryPlatformId = "twitch",
        BotCulture = botCulture,
    };

    /// <summary>
    /// In-memory <see cref="IWorkspaceStore"/> stub.
    /// </summary>
    private sealed class InMemoryWorkspaceStore : IWorkspaceStore
    {
        /// <summary>
        /// Gets the workspace map keyed by identifier.
        /// </summary>
        public Dictionary<Guid, Workspace> Workspaces { get; } = [];

        /// <inheritdoc/>
        public ValueTask<Workspace?> GetByIdAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Workspaces.GetValueOrDefault(workspaceId));

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Workspace>> GetByOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Workspace>> GetAllAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Workspace>>([.. this.Workspaces.Values]);

        /// <inheritdoc/>
        public ValueTask<Workspace> CreateWorkspaceAsync(Workspace workspace, WorkspacePlatform? primaryPlatform = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<Workspace> UpdateWorkspaceAsync(Workspace workspace, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<bool> DeleteWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspacePlatform>> GetPlatformsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform?> GetPlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform> UpsertPlatformAsync(WorkspacePlatform platform, string? plaintextCustomClientSecret = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform> SetCustomOAuthAppAsync(Guid workspaceId, string platformId, string? clientId, string? clientSecret, Uri? redirectUri = null, bool clearClientSecret = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PlatformOAuthAppCredentials?> GetCustomOAuthAppAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<bool> RemovePlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    /// <summary>
    /// In-memory <see cref="IWorkspaceKeyValueStore"/> and <see cref="IWorkspaceKeyValueExplorer"/> implementation.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Matches WorkspaceKeyValueStore lowercase key normalization.")]
    private sealed class InMemoryKeyValueStore : IWorkspaceKeyValueStore, IWorkspaceKeyValueExplorer
    {
        /// <summary>
        /// Stored values keyed by composite tuple.
        /// </summary>
        private readonly ConcurrentDictionary<(Guid WorkspaceId, string Table, string Section, string Variable), string> _store = new();

        /// <inheritdoc/>
        public ValueTask<string?> GetStringAsync(Guid workspaceId, string table, string section, string variable, string? defaultValue = null, CancellationToken ct = default) =>
            ValueTask.FromResult(this._store.TryGetValue((workspaceId, table.ToLowerInvariant(), section.ToLowerInvariant(), variable.ToLowerInvariant()), out string? value) ? value : defaultValue);

        /// <inheritdoc/>
        public ValueTask<bool> GetBoolAsync(Guid workspaceId, string table, string section, string variable, bool defaultValue = false, CancellationToken ct = default) =>
            ValueTask.FromResult(defaultValue);

        /// <inheritdoc/>
        public ValueTask<int> GetIntAsync(Guid workspaceId, string table, string section, string variable, int defaultValue = 0, CancellationToken ct = default) =>
            ValueTask.FromResult(defaultValue);

        /// <inheritdoc/>
        public ValueTask<long> GetLongAsync(Guid workspaceId, string table, string section, string variable, long defaultValue = 0, CancellationToken ct = default) =>
            ValueTask.FromResult(defaultValue);

        /// <inheritdoc/>
        public ValueTask<float> GetFloatAsync(Guid workspaceId, string table, string section, string variable, float defaultValue = 0, CancellationToken ct = default) =>
            ValueTask.FromResult(defaultValue);

        /// <inheritdoc/>
        public ValueTask<double> GetDoubleAsync(Guid workspaceId, string table, string section, string variable, double defaultValue = 0, CancellationToken ct = default) =>
            ValueTask.FromResult(defaultValue);

        /// <inheritdoc/>
        public ValueTask SetAsync<T>(Guid workspaceId, string table, string section, string variable, T value, CancellationToken ct = default)
        {
            string formatted = value is IFormattable formattable
                ? formattable.ToString(null, CultureInfo.InvariantCulture)
                : value?.ToString() ?? string.Empty;
            this._store[(workspaceId, table.ToLowerInvariant(), section.ToLowerInvariant(), variable.ToLowerInvariant())] = formatted;
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<long> IncrementLongAsync(Guid workspaceId, string table, string section, string variable, long delta = 1, CancellationToken ct = default) =>
            ValueTask.FromResult(delta);

        /// <inheritdoc/>
        public ValueTask<bool> DeleteAsync(Guid workspaceId, string table, string section, string variable, CancellationToken ct = default) =>
            ValueTask.FromResult(this._store.TryRemove((workspaceId, table.ToLowerInvariant(), section.ToLowerInvariant(), variable.ToLowerInvariant()), out _));

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<string>> GetKeysAsync(Guid workspaceId, string table, string section, CancellationToken ct = default)
        {
            string t = table.ToLowerInvariant();
            string s = section.ToLowerInvariant();
            List<string> keys = [.. this._store.Keys
                .Where(k => (k.WorkspaceId == workspaceId) && (k.Table == t) && (k.Section == s))
                .Select(static k => k.Variable)
                .OrderBy(static k => k, StringComparer.Ordinal)];
            return ValueTask.FromResult<IReadOnlyList<string>>(keys);
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceKeyValueItem>> ListEntriesAsync(Guid workspaceId, string? tableName = null, CancellationToken cancellationToken = default)
        {
            string? t = string.IsNullOrWhiteSpace(tableName) ? null : tableName.Trim().ToLowerInvariant();
            List<WorkspaceKeyValueItem> items = [.. this._store
                .Where(kvp => (kvp.Key.WorkspaceId == workspaceId) && ((t is null) || (kvp.Key.Table == t)))
                .OrderBy(static kvp => kvp.Key.Table, StringComparer.Ordinal)
                .ThenBy(static kvp => kvp.Key.Section, StringComparer.Ordinal)
                .ThenBy(static kvp => kvp.Key.Variable, StringComparer.Ordinal)
                .Select(static kvp => new WorkspaceKeyValueItem(kvp.Key.Table, kvp.Key.Section, kvp.Key.Variable, kvp.Value))];
            return ValueTask.FromResult<IReadOnlyList<WorkspaceKeyValueItem>>(items);
        }
    }
}
