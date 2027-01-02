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

using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Primitives;
using Microsoft.OpenApi;
using StreamActions.Core;
using StreamActions.Core.Configuration;
using StreamActions.Core.Plugins;
using StreamActions.Core.Templates;
using StreamActions.Core.Templates.Handlers;
using StreamActions.Daemon.Services;
using StreamActions.Database;
using StreamActions.Discord.Rest;
using StreamActions.Discord.UI.Plugins;
using StreamActions.Integrations.Common;
using StreamActions.Integrations.UI.Plugins;
using StreamActions.Integrations.UI.Templates;
using StreamActions.Scripting.Proxies;
using StreamActions.Twitch.Api.Common;
using StreamActions.Twitch.UI.Plugins;
using StreamActions.Twitch.UI.Templates;
using StreamActions.Web;
using StreamActions.YouTube.Api.Common;
using StreamActions.YouTube.UI.Plugins;
using StreamActions.YouTube.UI.Templates;
using System.Diagnostics.CodeAnalysis;
using System.Dynamic;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Xml;
using System.Xml.Linq;

namespace StreamActions.Daemon.Docs;

/// <summary>
/// Generates deterministic offline reference documentation artifacts (Markdown, JSON, TypeScript declarations,
/// and OpenAPI 3.1 JSON) and verifies zero drift without initializing a database or binding network ports.
/// </summary>
internal static class DocsGenerator
{
    /// <summary>
    /// JSON serializer options enforcing deterministic indentation, camelCase naming, LF newlines, and unescaped characters.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        WriteIndented = true,
        NewLine = "\n",
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// Host proxy CLR types emitted as top-level TypeScript interfaces in <c>streamactions.d.ts</c> and <c>clearscript-api.md</c>.
    /// </summary>
    private static readonly Type[] _clearScriptHostProxyTypes =
    [
        typeof(DollarExportDescriptor),
        typeof(ScopedDollarProxy),
        typeof(ScriptFetchResponse),
        typeof(ScopedKeyValueScriptApi),
        typeof(ScriptContextObject),
        typeof(YouTubeNamespaceProxy),
    ];

    /// <summary>
    /// Shared TypeScript declaration block for the <c>DollarGlobal</c> interface and ambient global runtime bindings.
    /// </summary>
    private const string _clearScriptGlobalsDeclaration =
        """
        /** Global per-script `$` namespace proxy supporting event bindings and cross-isolate exports. */
        export interface DollarGlobal extends ScopedDollarProxy {
            bind(eventName: string, handler: (...args: unknown[]) => unknown): void;
            on(eventName: string, handler: (...args: unknown[]) => unknown): void;
            [exportName: string]: unknown;
        }

        /** Workspace-scoped `$` root namespace proxy. */
        declare const $: DollarGlobal;

        /** Workspace-scoped script execution context. */
        declare const context: ScriptContextObject;

        /** Workspace-scoped YouTube Live script host proxy. */
        declare const youtube: YouTubeNamespaceProxy;

        """;

    /// <summary>
    /// Names of JSON catalog files synchronized to <c>StreamActions.Web/Resources/Docs/</c>.
    /// </summary>
    private static readonly string[] _syncedWebCatalogFiles =
    [
        "tags-catalog.json",
        "action-blocks.json",
        "permissions-catalog.json",
    ];

    /// <summary>
    /// Complete table of CLI flags parsed by <c>DaemonCliParser</c>.
    /// </summary>
    private static readonly CliFlagDoc[] _daemonCliFlags =
    [
        new("--no-web", "Boolean flag", "Disables the Blazor UI and SignalR hubs while keeping health check probes active."),
        new("--healthcheck", "Boolean flag", "Runs a lightweight loopback HTTP `/healthz` probe and exits with `0` or `1`."),
        new("--auto-migrate[=true|false]", "Boolean", "Controls automatic application of pending core and plugin database migrations on startup (`Bootstrap:Database:AutoMigrate`)."),
        new("--migrate-only", "Boolean flag", "Applies pending core and plugin database migrations and exits with `0` without starting Kestrel or hosted services."),
        new("--generate-docs [outputDir]", "Optional path (`docs/reference/generated`)", "Generates all deterministic reference catalogs, `streamactions.d.ts`, and `openapi.json` offline before database or Kestrel startup."),
        new("--verify-no-changes", "Boolean flag", "Compares generated documentation byte-for-byte against files on disk and exits `1` on drift without overwriting."),
        new("--sentry-opt-in", "Boolean flag", "Enables upstream Sentry error reporting opt-in (`Bootstrap:Sentry:Enabled=true`)."),
        new("--disable-external-plugins[=true|false]", "Boolean", "Disables loading startup external `.saplugin` assemblies."),
        new("--allow-unsigned-local-plugins[=true|false]", "Boolean", "Allows loading unsigned local plugins when permitted by policy."),
        new("--plugin-signature-policy <value>", "`PreferPqcWithFallback` | `RequirePqc`", "Sets the cryptographic signature policy enforced for external plugins."),
        new("--mode <value>", "`all` | `source` | `sink` | `web` | `hub`", "Selects the daemon node role for single-node or distributed cluster deployments."),
        new("--host-cluster-hub[=true|false]", "Boolean", "Hosts the SignalR cluster event-bus hub on this node."),
        new("--host-web[=true|false]", "Boolean", "Enables hosting the web panel frontend on this node."),
        new("--backplane-url <url>", "URL", "Configures the remote SignalR cluster backplane hub URL."),
        new("--cluster-shared-secret <secret>", "String", "Sets the shared secret authenticating cluster event-bus traffic."),
        new("--trusted-cluster-certs <thumbprints>", "Comma-separated thumbprints", "Configures trusted peer certificate thumbprints for cluster mTLS."),
        new("--media-storage-provider <value>", "`local` | `s3`", "Selects the overlay media and backup blob storage provider."),
        new("--media-storage-endpoint <url>", "URL", "Sets the S3-compatible object storage endpoint URL."),
        new("--media-storage-bucket <name>", "String", "Sets the target S3-compatible bucket name."),
        new("--media-storage-region <region>", "String", "Sets the S3-compatible region identifier."),
        new("--media-storage-access-key-id <id>", "String", "Sets the S3-compatible access key identifier."),
        new("--media-storage-secret-access-key <secret>", "String", "Sets the S3-compatible secret access key."),
        new("--media-storage-key-prefix <prefix>", "String", "Sets an optional key prefix inside the object storage bucket."),
        new("--media-storage-force-path-style[=true|false]", "Boolean", "Enables path-style S3 addressing for compatible endpoints."),
        new("--shard-id <int>", "Integer", "Sets this node's zero-based shard identifier."),
        new("--total-shards <int>", "Integer", "Sets the total shard count for distributed partitioning."),
        new("--sharding-mode <value>", "`dynamic` | `static`", "Selects dynamic lease or static shard assignment."),
        new("--virtual-buckets <int>", "Integer", "Sets the consistent-hash virtual bucket count."),
        new("--lease-duration-seconds <int>", "Integer", "Sets cluster shard lease duration in seconds."),
        new("--lease-renew-seconds <int>", "Integer", "Sets cluster shard lease renewal interval in seconds."),
        new("--drain-timeout-seconds <int>", "Integer", "Sets graceful shutdown drain timeout in seconds."),
        new("--hub-peer-url <url>", "URL", "Sets this hub node's advertised peer URL."),
        new("--peer-hub-urls <urls>", "Comma-separated URLs", "Sets peer hub URLs for multi-hub mesh discovery."),
        new("--expose-metrics[=true|false]", "Boolean", "Controls exposure of the cluster Prometheus metrics endpoint."),
        new("--config-dir <path>", "Directory path", "Overrides the bootstrap configuration directory."),
        new("--data-dir <path>", "Directory path", "Overrides the persistent data directory."),
        new("--log-dir <path>", "Directory path", "Overrides the structured log directory."),
        new("--plugins-dir <path>", "Directory path", "Overrides the external plugins directory."),
        new("--backup-dir <path>", "Directory path", "Overrides the backup archive directory."),
        new("--bootstrap-log-level <level>", "`Trace`..`Critical`", "Overrides the minimum startup bootstrap log level."),
        new("exec <command...>", "Subcommand", "Sends an administrative command to the running daemon over local IPC."),
    ];

    /// <summary>
    /// Complete table of IPC commands handled by <see cref="DaemonCommandProcessor"/>.
    /// </summary>
    private static readonly IpcCommandDoc[] _ipcCommands =
    [
        new("backup", "Triggers an on-demand database backup and prints the resulting archive path."),
        new("backup-root-key <output-path> [passphrase]", "Exports the DPAPI Data Protection root key to a passphrase-encrypted `.sarootkey` file (reads `STREAMACTIONS_ROOTKEY_PASSPHRASE` when passphrase is omitted)."),
        new("bootstrap-token", "Issues or reuses the active 5-minute single-use console bootstrap token."),
        new("help", "Displays the summary of available local IPC commands."),
        new("lift-lockout <username>", "Clears persisted account lockout counters for the panel user while preserving MFA credentials."),
        new("restore-root-key <input-path> [passphrase]", "Restores a passphrase-protected `.sarootkey` backup into the host Data Protection key store (reads `STREAMACTIONS_ROOTKEY_PASSPHRASE` when passphrase is omitted)."),
        new("rotate-root-key", "Generates a new Data Protection root key and re-encrypts persisted key-ring XML entries without downtime."),
        new("status", "Reports daemon mode, shard assignment, database connectivity, and loaded plugin count."),
        new("unlock-user <username>", "Clears all MFA credentials and active lockout counters for the panel user to restore access."),
    ];

    /// <summary>
    /// Generates all offline documentation artifacts into <paramref name="outputDir"/> (and syncs embedded JSON
    /// catalogs to <c>StreamActions.Web/Resources/Docs/</c> when detected), or verifies zero drift when
    /// <paramref name="verifyNoChanges"/> is <see langword="true"/>.
    /// </summary>
    /// <param name="outputDir">The destination directory for the 11 generated reference files.</param>
    /// <param name="verifyNoChanges">When <see langword="true"/>, compares files on disk without writing and returns exit code <c>1</c> on drift.</param>
    /// <param name="stdout">Writer for status output messages.</param>
    /// <param name="stderr">Writer for drift or diagnostic error messages.</param>
    /// <param name="webResourcesDocsDir">Optional explicit override for the synced Web embedded docs directory.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><c>0</c> on success or clean verification; <c>1</c> when drift or missing files are detected.</returns>
    public static async Task<int> RunAsync(
        string outputDir,
        bool verifyNoChanges,
        TextWriter stdout,
        TextWriter stderr,
        string? webResourcesDocsDir = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDir);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);

        string resolvedOutputDir = ResolveOutputDir(outputDir);
        string? resolvedWebDocsDir = webResourcesDocsDir is not null
            ? Path.GetFullPath(webResourcesDocsDir)
            : ResolveWebResourcesDocsDir(resolvedOutputDir);

        Dictionary<string, string> artifacts = await BuildAllArtifactsAsync(cancellationToken).ConfigureAwait(false);
        Dictionary<string, string> targets = new(StringComparer.Ordinal);

        foreach (KeyValuePair<string, string> entry in artifacts.OrderBy(static kv => kv.Key, StringComparer.Ordinal))
        {
            targets[Path.Combine(resolvedOutputDir, entry.Key)] = NormalizeLf(entry.Value);
        }

        if (!string.IsNullOrWhiteSpace(resolvedWebDocsDir))
        {
            foreach (string fileName in _syncedWebCatalogFiles)
            {
                targets[Path.Combine(resolvedWebDocsDir, fileName)] = NormalizeLf(artifacts[fileName]);
            }
        }

        if (verifyNoChanges)
        {
            List<string> drifted = [];
            foreach (KeyValuePair<string, string> target in targets.OrderBy(static kv => kv.Key, StringComparer.Ordinal))
            {
                if (!File.Exists(target.Key))
                {
                    drifted.Add($"MISSING: {target.Key}");
                    continue;
                }

                byte[] expectedBytes = Encoding.UTF8.GetBytes(target.Value);
                byte[] actualBytes = await File.ReadAllBytesAsync(target.Key, cancellationToken).ConfigureAwait(false);
                if (!expectedBytes.AsSpan().SequenceEqual(actualBytes))
                {
                    drifted.Add($"DRIFTED: {target.Key}");
                }
            }

            if (drifted.Count > 0)
            {
                foreach (string line in drifted)
                {
                    await stderr.WriteLineAsync(line).ConfigureAwait(false);
                }

                await stderr.WriteLineAsync(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"Documentation verification failed with {drifted.Count} out-of-date or missing file(s). Run --generate-docs to regenerate.")).ConfigureAwait(false);
                return 1;
            }

            await stdout.WriteLineAsync(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Documentation verification passed ({targets.Count} file(s) up to date).")).ConfigureAwait(false);
            return 0;
        }

        foreach (KeyValuePair<string, string> target in targets.OrderBy(static kv => kv.Key, StringComparer.Ordinal))
        {
            string? directory = Path.GetDirectoryName(target.Key);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                _ = Directory.CreateDirectory(directory);
            }

            await File.WriteAllBytesAsync(target.Key, Encoding.UTF8.GetBytes(target.Value), cancellationToken).ConfigureAwait(false);
        }

        await stdout.WriteLineAsync(
            string.Create(
                CultureInfo.InvariantCulture,
                $"Generated {targets.Count} deterministic documentation file(s) in '{resolvedOutputDir}'{(string.IsNullOrWhiteSpace(resolvedWebDocsDir) ? string.Empty : $" (synced embedded catalogs to '{resolvedWebDocsDir}')")}.")).ConfigureAwait(false);
        return 0;
    }

    /// <summary>
    /// Builds all 11 deterministic reference documentation file contents entirely in memory.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A dictionary mapping relative file names to normalized LF UTF-8 contents.</returns>
    internal static async Task<Dictionary<string, string>> BuildAllArtifactsAsync(CancellationToken cancellationToken = default)
    {
        XmlDocCatalog xmlDocs = XmlDocCatalog.LoadFromBaseDirectory();

        Assembly[] pluginStartupAssemblies =
        [
            typeof(CorePluginStartup).Assembly,
            typeof(TwitchPluginStartup).Assembly,
            typeof(YouTubePluginStartup).Assembly,
            typeof(DiscordPluginStartup).Assembly,
            typeof(IntegrationsPluginStartup).Assembly,
        ];
        Assembly[] webPluginAssemblies =
        [
            typeof(TwitchPluginStartup).Assembly,
            typeof(YouTubePluginStartup).Assembly,
            typeof(DiscordPluginStartup).Assembly,
            typeof(IntegrationsPluginStartup).Assembly,
        ];

        string offlineRoot = Path.Combine(Path.GetTempPath(), "streamactions-offline-docs");
        Dictionary<string, string?> configValues = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Bootstrap:Paths:ConfigDir"] = Path.Combine(offlineRoot, "config"),
            ["Bootstrap:Paths:DataDir"] = Path.Combine(offlineRoot, "data"),
            ["Bootstrap:Paths:LogDir"] = Path.Combine(offlineRoot, "logs"),
            ["Bootstrap:Paths:PluginsDir"] = Path.Combine(offlineRoot, "plugins"),
            ["Bootstrap:Paths:BackupDir"] = Path.Combine(offlineRoot, "backups"),
            ["Bootstrap:Database:Provider"] = "Sqlite",
            ["Bootstrap:Database:ConnectionString"] = "Data Source=:memory:",
            ["Bootstrap:Security:DisableExternalPlugins"] = "true",
            ["Bootstrap:Node:ExposeMetrics"] = "true",
        };

        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(Program).Assembly.GetName().Name,
            EnvironmentName = Environments.Production,
        });
        _ = builder.Configuration.AddInMemoryCollection(configValues);
        _ = builder.Logging.ClearProviders();

        BootstrapOptions bootstrap = new();
        builder.Configuration.GetSection(BootstrapOptions.SectionName).Bind(bootstrap);

        MutableEndpointDataSource offlineEndpointDataSource = new();
        _ = builder.Services.AddStreamActionsCore(builder.Configuration);
        _ = builder.Services.AddStreamActionsDatabase(builder.Configuration);
        _ = builder.Services.AddStreamActionsWeb(webPluginAssemblies);
        _ = PluginStartupHost.DiscoverAndConfigure(
            builder.Services,
            pluginStartupAssemblies,
            bootstrap);
        _ = builder.Services.Replace(ServiceDescriptor.Singleton<EndpointDataSource>(offlineEndpointDataSource));
        _ = builder.Services.Replace(ServiceDescriptor.Singleton<ILoggerFactory>(NullLoggerFactory.Instance));

        WebApplication app = builder.Build();
        await using (app.ConfigureAwait(false))
        {
            IEventBus eventBus = app.Services.GetRequiredService<IEventBus>();
            OfflinePluginContext pluginContext = new(app.Services, eventBus, NullLoggerFactory.Instance);
            List<IPlugin> plugins = [.. app.Services.GetServices<IPlugin>().OrderBy(static p => p.Id, StringComparer.Ordinal)];
            foreach (IPlugin plugin in plugins)
            {
                await plugin.InitializeAsync(pluginContext, cancellationToken).ConfigureAwait(false);
            }

            _ = app.MapStreamActionsWeb();
            offlineEndpointDataSource.SetSources(((IEndpointRouteBuilder)app).DataSources);

            IReadOnlyList<TagDocEntry> tags = CollectTags(app.Services, xmlDocs);
            ActionBlocksDocCatalog actionBlocks = CollectActionBlocks(app.Services);
            IReadOnlyList<PermissionDocEntry> permissions = CollectPermissions(app.Services);
            IReadOnlyList<BuiltInCommandDocEntry> commands = CollectBuiltInCommands(app.Services, xmlDocs);
            string typeScriptDeclarations = BuildTypeScriptDeclarations(xmlDocs);
            string clearScriptApiMarkdown = BuildClearScriptApiMarkdown(xmlDocs);
            string openApiJson = await GenerateOpenApiJsonAsync(app.Services, cancellationToken).ConfigureAwait(false);
            string openApiMarkdown = BuildOpenApiMarkdown(openApiJson);

            return new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["tags-catalog.json"] = SerializeJson(new TagsCatalogEnvelope(1, tags)),
                ["tags-catalog.md"] = BuildTagsMarkdown(tags),
                ["action-blocks.json"] = SerializeJson(actionBlocks),
                ["action-blocks.md"] = BuildActionBlocksMarkdown(actionBlocks),
                ["permissions-catalog.json"] = SerializeJson(new PermissionsCatalogEnvelope(1, permissions)),
                ["permissions-catalog.md"] = BuildPermissionsMarkdown(permissions),
                ["cli-and-bot-commands.md"] = BuildCliAndCommandsMarkdown(commands),
                ["clearscript-api.md"] = clearScriptApiMarkdown,
                ["streamactions.d.ts"] = typeScriptDeclarations,
                ["openapi.json"] = openApiJson,
                ["openapi.md"] = openApiMarkdown,
            };
        }
    }

    /// <summary>
    /// Resolves <paramref name="outputDir"/> relative to the repository root when it is a relative path and the current directory sits inside the repository.
    /// </summary>
    /// <param name="outputDir">The requested output directory path.</param>
    /// <returns>The fully qualified output directory path.</returns>
    private static string ResolveOutputDir(string outputDir)
    {
        if (Path.IsPathRooted(outputDir))
        {
            return Path.GetFullPath(outputDir);
        }

        string? repositoryRoot = FindRepositoryRoot(Directory.GetCurrentDirectory());
        return repositoryRoot is not null
            ? Path.GetFullPath(Path.Combine(repositoryRoot, outputDir))
            : Path.GetFullPath(outputDir);
    }

    /// <summary>
    /// Walks upward from <paramref name="startDirectory"/> to locate the repository root containing <c>StreamActions.sln</c> and <c>StreamActions.Web</c>.
    /// </summary>
    /// <param name="startDirectory">The directory from which to begin searching.</param>
    /// <returns>The repository root full path when found; otherwise, <see langword="null"/>.</returns>
    private static string? FindRepositoryRoot(string startDirectory)
    {
        DirectoryInfo? current = new(startDirectory);
        while (current is not null)
        {
            string slnPath = Path.Combine(current.FullName, "StreamActions.sln");
            string webProjectDir = Path.Combine(current.FullName, "StreamActions.Web");
            if (File.Exists(slnPath) && Directory.Exists(webProjectDir))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        return null;
    }

    /// <summary>
    /// Detects <c>StreamActions.Web/Resources/Docs</c> by walking up from <paramref name="resolvedOutputDir"/>
    /// looking for the repository root containing <c>StreamActions.sln</c> and <c>StreamActions.Web</c>.
    /// </summary>
    /// <param name="resolvedOutputDir">The fully qualified docs output directory.</param>
    /// <returns>The synced embedded catalog directory path when inside the repository; otherwise, <see langword="null"/>.</returns>
    private static string? ResolveWebResourcesDocsDir(string resolvedOutputDir)
    {
        string? repositoryRoot = FindRepositoryRoot(resolvedOutputDir);
        return repositoryRoot is not null
            ? Path.Combine(repositoryRoot, "StreamActions.Web", "Resources", "Docs")
            : null;
    }

    /// <summary>
    /// Collects and deterministically sorts all universal and first-party platform template tag handlers.
    /// </summary>
    /// <param name="services">The offline DI service provider.</param>
    /// <param name="xmlDocs">Loaded sibling XMLDoc catalog.</param>
    /// <returns>The sorted tag documentation entries.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform identifiers are canonical lowercase strings.")]
    private static IReadOnlyList<TagDocEntry> CollectTags(IServiceProvider services, XmlDocCatalog xmlDocs)
    {
        List<ICommandTagHandler> allHandlers =
        [
            .. CoreTagRegistryFactory.CreateDefaultHandlers(),
            .. TwitchTagRegistryFactory.CreateDefaultHandlers(),
            .. YouTubeCommandTagHandlers.CreateDefaultHandlers(),
            .. IntegrationCommandTagHandlers.CreateDefaultHandlers(),
            .. services.GetServices<ICommandTagHandler>(),
        ];

        List<string> missingExamples = [];
        HashSet<string> missingExampleKeys = new(StringComparer.Ordinal);
        Dictionary<(string PlatformKey, string TagKey), TagDocEntry> unique = [];
        foreach (ICommandTagHandler handler in allHandlers)
        {
            if (handler is null || string.IsNullOrWhiteSpace(handler.TagName))
            {
                continue;
            }

            string tagName = handler.TagName.Trim();
            string? platformId = string.IsNullOrWhiteSpace(handler.PlatformId)
                ? null
                : handler.PlatformId.Trim().ToLowerInvariant();
            (string, string) compositeKey = ((platformId ?? string.Empty).ToLowerInvariant(), tagName.ToLowerInvariant());

            if (unique.ContainsKey(compositeKey))
            {
                continue;
            }

            Type handlerType = handler.GetType();
            string normalizedHandlerType = NormalizeTypeName(handlerType);
            IReadOnlyList<string> xmlExamples = xmlDocs.GetTypeExamples(handlerType);
            if (xmlExamples.Count == 0)
            {
                string missingEntry = $"{normalizedHandlerType} ({{{tagName}}})";
                if (missingExampleKeys.Add(missingEntry))
                {
                    missingExamples.Add(missingEntry);
                }

                continue;
            }

            IReadOnlyList<string> examples = ResolveTagExamples(handlerType, tagName, xmlExamples);
            string description = xmlDocs.GetTypeSummary(handlerType)
                ?? $"Evaluates the {{{tagName}}} template tag.";

            unique[compositeKey] = new TagDocEntry(
                tagName,
                platformId,
                $"{{{tagName}}}",
                normalizedHandlerType,
                description,
                examples);
        }

        if (missingExamples.Count > 0)
        {
            missingExamples.Sort(StringComparer.Ordinal);
            throw new InvalidOperationException(
                $"Missing XMLDoc <example> entries for registered ICommandTagHandler implementation(s): {string.Join(", ", missingExamples)}.");
        }

        return
        [
            .. unique.Values
                .OrderBy(static t => t.PlatformId ?? string.Empty, StringComparer.Ordinal)
                .ThenBy(static t => t.TagName, StringComparer.Ordinal),
        ];
    }

    /// <summary>
    /// Specializes emitted usage examples for parameterized multi-tag handler classes after confirming class-level XMLDoc examples exist.
    /// </summary>
    /// <param name="handlerType">The concrete handler CLR type.</param>
    /// <param name="tagName">The registered template tag name.</param>
    /// <param name="xmlExamples">The verified class-level XMLDoc usage examples.</param>
    /// <returns>The examples to emit for <paramref name="tagName"/>.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Template tag identifiers are matched in canonical lowercase.")]
    private static IReadOnlyList<string> ResolveTagExamples(
        Type handlerType,
        string tagName,
        IReadOnlyList<string> xmlExamples) =>
        handlerType == typeof(PositionalArgumentTagHandler)
            ?
            [
                $"{{{tagName}}}",
                $"{{or {{{tagName}}} \"default\"}}",
            ]
            : handlerType == typeof(ComparisonTagHandler)
                ? tagName.ToLowerInvariant() switch
                {
                    "contains" =>
                    [
                        "{contains {args} \"hello\"}",
                        "{if {args} contains \"hello\" \"Matched\" \"No match\"}",
                    ],
                    "eq" or "==" or "ne" or "!=" =>
                    [
                        $"{{{tagName} {{1}} \"vip\"}}",
                        $"{{if {{1}} {tagName} \"vip\" \"Allowed\" \"Denied\"}}",
                    ],
                    "gt" or ">" or "lt" or "<" or "gte" or ">=" or "lte" or "<=" =>
                    [
                        $"{{{tagName} {{points}} 100}}",
                        $"{{if {{points}} {tagName} 100 \"Eligible\" \"Not eligible\"}}",
                    ],
                    _ => xmlExamples,
                }
                : handlerType == typeof(RandomChoiceTagHandler)
                    ?
                    [
                        $"{{{tagName} \"heads\" \"tails\"}}",
                        $"{{{tagName} \"rock\" \"paper\" \"scissors\"}}",
                    ]
                    : xmlExamples;

    /// <summary>
    /// Collects and deterministically sorts all registered Action Block actions, triggers, and predicates.
    /// </summary>
    /// <param name="services">The offline DI service provider.</param>
    /// <returns>The sorted Action Blocks documentation catalog.</returns>
    private static ActionBlocksDocCatalog CollectActionBlocks(IServiceProvider services)
    {
        IActionBlockCatalog catalog = services.GetRequiredService<IActionBlockCatalog>();

        List<ActionDocEntry> actions =
        [
            .. catalog.GetAllActions()
                .OrderBy(static a => a.ActionId, StringComparer.Ordinal)
                .Select(static a => new ActionDocEntry(
                    a.ActionId,
                    a.PlatformId,
                    a.DisplayName,
                    [.. a.CategoryPath],
                    a.RequiredPermissionKey,
                    a.DefaultOutputVariableName,
                    [
                        .. a.Parameters.Select(static p => new ActionParameterDocEntry(
                            p.Key,
                            p.Label,
                            p.Kind.ToString(),
                            p.IsRequired,
                            p.DefaultValue,
                            p.AllowedValues is { Count: > 0 } ? [.. p.AllowedValues] : null)),
                    ])),
        ];

        List<TriggerDocEntry> triggers =
        [
            .. catalog.GetAllTriggers()
                .OrderBy(static t => t.TriggerId, StringComparer.Ordinal)
                .Select(static t => new TriggerDocEntry(
                    t.TriggerId,
                    t.PlatformId,
                    t.DisplayName,
                    t.Description,
                    [.. t.CategoryPath],
                    t.SupportsSchedule,
                    [
                        .. t.OutputParameters.Select(static o => new TriggerOutputDocEntry(
                            o.Name,
                            o.Label,
                            o.Kind.ToString())),
                    ])),
        ];

        List<PredicateDocEntry> predicates =
        [
            .. catalog.GetPredicates()
                .OrderBy(static p => p.Key, StringComparer.Ordinal)
                .Select(static p => new PredicateDocEntry(
                    p.Key,
                    p.Label,
                    [.. p.CategoryPath],
                    p.ValueKind.ToString(),
                    p.Description,
                    p.SupportsKeyArgument,
                    p.ArgumentPlaceholder,
                    p.AllowedValues is { Count: > 0 } ? [.. p.AllowedValues] : null)),
        ];

        return new ActionBlocksDocCatalog(1, actions, triggers, predicates);
    }

    /// <summary>
    /// Collects and deterministically sorts all registered permission descriptors.
    /// </summary>
    /// <param name="services">The offline DI service provider.</param>
    /// <returns>The sorted permission documentation entries.</returns>
    private static IReadOnlyList<PermissionDocEntry> CollectPermissions(IServiceProvider services)
    {
        IPermissionRegistry registry = services.GetRequiredService<IPermissionRegistry>();
        return
        [
            .. registry.GetAll()
                .OrderBy(static p => p.Category, StringComparer.Ordinal)
                .ThenBy(static p => p.Key, StringComparer.Ordinal)
                .Select(static p => new PermissionDocEntry(
                    p.Key,
                    p.Category,
                    p.DisplayName,
                    p.Description,
                    p.IsGloballyGated,
                    p.IsDangerousGlobalFeature,
                    FormatDesignations(p.DefaultAllowedDesignations),
                    p.DefaultState.ToString())),
        ];
    }

    /// <summary>
    /// Collects and deterministically sorts all registered built-in chat commands.
    /// </summary>
    /// <param name="services">The offline DI service provider.</param>
    /// <param name="xmlDocs">Loaded sibling XMLDoc catalog.</param>
    /// <returns>The sorted built-in command documentation entries.</returns>
    private static IReadOnlyList<BuiltInCommandDocEntry> CollectBuiltInCommands(
        IServiceProvider services,
        XmlDocCatalog xmlDocs)
    {
        IBuiltInCommandRegistry registry = services.GetRequiredService<IBuiltInCommandRegistry>();
        return
        [
            .. registry.GetAll()
                .OrderBy(static c => c.CommandId, StringComparer.Ordinal)
                .Select(c => new BuiltInCommandDocEntry(
                    c.CommandId,
                    c.DefaultSubCommandTrigger,
                    [.. c.SubCommandTriggers.OrderBy(static s => s, StringComparer.Ordinal)],
                    [.. c.OptionalTopLevelTriggers.OrderBy(static s => s, StringComparer.Ordinal)],
                    c.AllowCustomOverride,
                    c.RequiredPermissionKey,
                    c.GlobalCooldownSeconds,
                    c.UserCooldownSeconds,
                    !string.IsNullOrWhiteSpace(c.Description)
                        ? c.Description.Trim()
                        : xmlDocs.GetTypeSummary(c.Handler.GetType()) ?? string.Empty)),
        ];
    }

    /// <summary>
    /// Generates <c>openapi.json</c> offline using .NET 10 <see cref="IOpenApiDocumentProvider"/> with deterministic key sorting.
    /// </summary>
    /// <param name="services">The built web application service provider.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>Normalized indented OpenAPI 3.1 JSON.</returns>
    private static async Task<string> GenerateOpenApiJsonAsync(
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        IOpenApiDocumentProvider provider = services.GetRequiredKeyedService<IOpenApiDocumentProvider>("v1");
        OpenApiDocument document = await provider.GetOpenApiDocumentAsync(cancellationToken).ConfigureAwait(false);

        using StringWriter stringWriter = new(CultureInfo.InvariantCulture);
        OpenApiJsonWriter jsonWriter = new(stringWriter);
        document.SerializeAsV31(jsonWriter);
        await stringWriter.FlushAsync(cancellationToken).ConfigureAwait(false);

        JsonNode? parsed = JsonNode.Parse(stringWriter.ToString());
        if (parsed is JsonObject root)
        {
            if (root.ContainsKey("servers"))
            {
                _ = root.Remove("servers");
            }

            parsed = SortJsonNode(root);
        }

        return SerializeJson(parsed);
    }

    /// <summary>
    /// Recursively sorts JSON object keys ordinally to guarantee deterministic serialization.
    /// </summary>
    /// <param name="node">The JSON node to normalize.</param>
    /// <returns>A cloned <see cref="JsonNode"/> with sorted object properties.</returns>
    private static JsonNode? SortJsonNode(JsonNode? node)
    {
        if (node is JsonObject obj)
        {
            JsonObject sorted = [];
            foreach (KeyValuePair<string, JsonNode?> property in obj.OrderBy(static kv => kv.Key, StringComparer.Ordinal))
            {
                sorted[property.Key] = SortJsonNode(property.Value);
            }

            return sorted;
        }

        if (node is JsonArray array)
        {
            JsonArray sortedArray = [];
            foreach (JsonNode? item in array)
            {
                sortedArray.Add(SortJsonNode(item));
            }

            return sortedArray;
        }

        return node?.DeepClone();
    }

    /// <summary>
    /// Generates Markdown documentation for template tags.
    /// </summary>
    /// <param name="tags">The sorted tag documentation entries.</param>
    /// <returns>Normalized Markdown content.</returns>
    private static string BuildTagsMarkdown(IReadOnlyList<TagDocEntry> tags)
    {
        StringBuilder sb = new();
        AppendMarkdownLicenseHeader(sb);
        _ = sb.Append("# Template Tags Reference\n\n");
        _ = sb.Append("Generated deterministically from core and first-party `ICommandTagHandler` registrations. Download the machine-readable catalog at [tags-catalog.json](tags-catalog.json).\n\n");
        _ = sb.Append("| Platform | Tag | Handler | Description | Examples |\n");
        _ = sb.Append("| :-- | :-- | :-- | :-- | :-- |\n");

        foreach (TagDocEntry tag in tags)
        {
            string platform = string.IsNullOrWhiteSpace(tag.PlatformId) ? "universal" : tag.PlatformId;
            string examplesCell = string.Join(
                "<br/>",
                tag.Examples.Select(static example => FormatMarkdownInlineCode(EscapeMarkdownCell(example))));
            _ = sb.Append("| ")
                .Append(EscapeMarkdownCell(platform))
                .Append(" | `")
                .Append(EscapeMarkdownCell(tag.Syntax))
                .Append("` | `")
                .Append(EscapeMarkdownCell(ShortTypeName(tag.HandlerType)))
                .Append("` | ")
                .Append(EscapeMarkdownCell(tag.Description))
                .Append(" | ")
                .Append(examplesCell)
                .Append(" |\n");
        }

        return NormalizeLf(sb.ToString());
    }

    /// <summary>
    /// Generates Markdown documentation for Action Blocks actions, triggers, and predicates.
    /// </summary>
    /// <param name="catalog">The sorted Action Blocks catalog.</param>
    /// <returns>Normalized Markdown content.</returns>
    private static string BuildActionBlocksMarkdown(ActionBlocksDocCatalog catalog)
    {
        StringBuilder sb = new();
        AppendMarkdownLicenseHeader(sb);
        _ = sb.Append("# Action Blocks Reference\n\n");
        _ = sb.Append("Generated deterministically from `IActionBlockCatalog` registrations. Download the machine-readable catalog at [action-blocks.json](action-blocks.json).\n\n");

        _ = sb.Append("## Actions\n\n");
        _ = sb.Append("| Action ID | Platform | Category | Display Name | Permission | Output Variable | Parameters |\n");
        _ = sb.Append("| :-- | :-- | :-- | :-- | :-- | :-- | :-- |\n");
        foreach (ActionDocEntry action in catalog.Actions)
        {
            string category = string.Join(" / ", action.CategoryPath);
            string permission = string.IsNullOrWhiteSpace(action.RequiredPermissionKey) ? "-" : $"`{action.RequiredPermissionKey}`";
            string outputVar = string.IsNullOrWhiteSpace(action.DefaultOutputVariableName) ? "-" : $"`{action.DefaultOutputVariableName}`";
            string parameters = action.Parameters.Count == 0
                ? "-"
                : string.Join(", ", action.Parameters.Select(static p => $"`{p.Key}` ({p.Kind}{(p.IsRequired ? ", required" : string.Empty)})"));

            _ = sb.Append("| `")
                .Append(EscapeMarkdownCell(action.ActionId))
                .Append("` | ")
                .Append(EscapeMarkdownCell(action.PlatformId))
                .Append(" | ")
                .Append(EscapeMarkdownCell(category))
                .Append(" | ")
                .Append(EscapeMarkdownCell(action.DisplayName))
                .Append(" | ")
                .Append(EscapeMarkdownCell(permission))
                .Append(" | ")
                .Append(EscapeMarkdownCell(outputVar))
                .Append(" | ")
                .Append(EscapeMarkdownCell(parameters))
                .Append(" |\n");
        }

        _ = sb.Append("\n## Triggers\n\n");
        _ = sb.Append("| Trigger ID | Platform | Category | Display Name | Schedule | Outputs | Description |\n");
        _ = sb.Append("| :-- | :-- | :-- | :-- | :-- | :-- | :-- |\n");
        foreach (TriggerDocEntry trigger in catalog.Triggers)
        {
            string category = string.Join(" / ", trigger.CategoryPath);
            string outputs = trigger.OutputParameters.Count == 0
                ? "-"
                : string.Join(", ", trigger.OutputParameters.Select(static o => $"`{o.Name}`"));

            _ = sb.Append("| `")
                .Append(EscapeMarkdownCell(trigger.TriggerId))
                .Append("` | ")
                .Append(EscapeMarkdownCell(trigger.PlatformId))
                .Append(" | ")
                .Append(EscapeMarkdownCell(category))
                .Append(" | ")
                .Append(EscapeMarkdownCell(trigger.DisplayName))
                .Append(" | ")
                .Append(trigger.SupportsSchedule ? "Yes" : "No")
                .Append(" | ")
                .Append(EscapeMarkdownCell(outputs))
                .Append(" | ")
                .Append(EscapeMarkdownCell(trigger.Description))
                .Append(" |\n");
        }

        _ = sb.Append("\n## Predicates\n\n");
        _ = sb.Append("| Key | Category | Label | Value Kind | Key Argument | Description |\n");
        _ = sb.Append("| :-- | :-- | :-- | :-- | :-- | :-- |\n");
        foreach (PredicateDocEntry predicate in catalog.Predicates)
        {
            string category = string.Join(" / ", predicate.CategoryPath);
            _ = sb.Append("| `")
                .Append(EscapeMarkdownCell(predicate.Key))
                .Append("` | ")
                .Append(EscapeMarkdownCell(category))
                .Append(" | ")
                .Append(EscapeMarkdownCell(predicate.Label))
                .Append(" | ")
                .Append(EscapeMarkdownCell(predicate.ValueKind))
                .Append(" | ")
                .Append(predicate.SupportsKeyArgument ? "Yes" : "No")
                .Append(" | ")
                .Append(EscapeMarkdownCell(predicate.Description ?? "-"))
                .Append(" |\n");
        }

        return NormalizeLf(sb.ToString());
    }

    /// <summary>
    /// Generates Markdown documentation for permissions.
    /// </summary>
    /// <param name="permissions">The sorted permission entries.</param>
    /// <returns>Normalized Markdown content.</returns>
    private static string BuildPermissionsMarkdown(IReadOnlyList<PermissionDocEntry> permissions)
    {
        StringBuilder sb = new();
        AppendMarkdownLicenseHeader(sb);
        _ = sb.Append("# Permissions Catalog Reference\n\n");
        _ = sb.Append("Generated deterministically from `IPermissionRegistry` registrations across core and first-party plugins. Download the machine-readable catalog at [permissions-catalog.json](permissions-catalog.json).\n\n");
        _ = sb.Append("| Category | Key | Display Name | Globally Gated | Restricted | Default State | Default Designations | Description |\n");
        _ = sb.Append("| :-- | :-- | :-- | :-- | :-- | :-- | :-- | :-- |\n");

        foreach (PermissionDocEntry permission in permissions)
        {
            _ = sb.Append("| ")
                .Append(EscapeMarkdownCell(permission.Category))
                .Append(" | `")
                .Append(EscapeMarkdownCell(permission.Key))
                .Append("` | ")
                .Append(EscapeMarkdownCell(permission.DisplayName))
                .Append(" | ")
                .Append(permission.IsGloballyGated ? "Yes" : "No")
                .Append(" | ")
                .Append(permission.IsDangerousGlobalFeature ? "Yes" : "No")
                .Append(" | ")
                .Append(EscapeMarkdownCell(permission.DefaultState))
                .Append(" | ")
                .Append(EscapeMarkdownCell(permission.DefaultAllowedDesignations))
                .Append(" | ")
                .Append(EscapeMarkdownCell(permission.Description))
                .Append(" |\n");
        }

        return NormalizeLf(sb.ToString());
    }

    /// <summary>
    /// Generates Markdown documentation for built-in chat commands, daemon CLI flags, and IPC <c>exec</c> commands.
    /// </summary>
    /// <param name="commands">The sorted built-in chat commands.</param>
    /// <returns>Normalized Markdown content.</returns>
    private static string BuildCliAndCommandsMarkdown(IReadOnlyList<BuiltInCommandDocEntry> commands)
    {
        StringBuilder sb = new();
        AppendMarkdownLicenseHeader(sb);
        _ = sb.Append("# Daemon CLI, IPC Commands, and Built-In Bot Commands\n\n");
        _ = sb.Append("Generated deterministically from `IBuiltInCommandRegistry`, `DaemonCliParser`, and `DaemonCommandProcessor`.\n\n");

        _ = sb.Append("## Built-In Chat Commands\n\n");
        _ = sb.Append("| Command ID | Default `!bot` Sub-Command | Sub-Command Aliases | Optional Top-Level Triggers | Permission | Cooldowns (Global / User) | Description |\n");
        _ = sb.Append("| :-- | :-- | :-- | :-- | :-- | :-- | :-- |\n");
        foreach (BuiltInCommandDocEntry command in commands)
        {
            string subAliases = command.SubCommandTriggers.Count == 0 ? "-" : string.Join(", ", command.SubCommandTriggers.Select(static s => $"`{s}`"));
            string topLevel = command.OptionalTopLevelTriggers.Count == 0 ? "-" : string.Join(", ", command.OptionalTopLevelTriggers.Select(static s => $"`!{s}`"));
            string permission = string.IsNullOrWhiteSpace(command.RequiredPermissionKey) ? "-" : $"`{command.RequiredPermissionKey}`";
            string cooldowns = string.Create(CultureInfo.InvariantCulture, $"{command.GlobalCooldownSeconds}s / {command.UserCooldownSeconds}s");

            _ = sb.Append("| `")
                .Append(EscapeMarkdownCell(command.CommandId))
                .Append("` | `!bot ")
                .Append(EscapeMarkdownCell(command.DefaultSubCommandTrigger))
                .Append("` | ")
                .Append(EscapeMarkdownCell(subAliases))
                .Append(" | ")
                .Append(EscapeMarkdownCell(topLevel))
                .Append(" | ")
                .Append(EscapeMarkdownCell(permission))
                .Append(" | ")
                .Append(cooldowns)
                .Append(" | ")
                .Append(EscapeMarkdownCell(string.IsNullOrWhiteSpace(command.Description) ? "-" : command.Description))
                .Append(" |\n");
        }

        _ = sb.Append("\n## Daemon CLI Flags\n\n");
        _ = sb.Append("| Flag | Value | Description |\n");
        _ = sb.Append("| :-- | :-- | :-- |\n");
        foreach (CliFlagDoc flag in _daemonCliFlags.OrderBy(static f => f.Flag, StringComparer.Ordinal))
        {
            _ = sb.Append("| `")
                .Append(EscapeMarkdownCell(flag.Flag))
                .Append("` | ")
                .Append(EscapeMarkdownCell(flag.ValueShape))
                .Append(" | ")
                .Append(EscapeMarkdownCell(flag.Description))
                .Append(" |\n");
        }

        _ = sb.Append("\n## Daemon IPC `exec` Commands\n\n");
        _ = sb.Append("| Command | Description |\n");
        _ = sb.Append("| :-- | :-- |\n");
        foreach (IpcCommandDoc command in _ipcCommands.OrderBy(static c => c.Usage, StringComparer.Ordinal))
        {
            _ = sb.Append("| `")
                .Append(EscapeMarkdownCell(command.Usage))
                .Append("` | ")
                .Append(EscapeMarkdownCell(command.Description))
                .Append(" |\n");
        }

        return NormalizeLf(sb.ToString());
    }

    /// <summary>
    /// Generates deterministic TypeScript declarations reflecting ClearScript host proxies and platform API libraries.
    /// </summary>
    /// <param name="xmlDocs">Loaded sibling XMLDoc catalog.</param>
    /// <returns>Normalized TypeScript declaration file text.</returns>
    private static string BuildTypeScriptDeclarations(XmlDocCatalog xmlDocs)
    {
        StringBuilder sb = new();
        _ = sb.Append(
            """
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

            // Generated deterministically by StreamActions.Daemon --generate-docs.

            """);

        foreach (Type hostProxyType in _clearScriptHostProxyTypes)
        {
            AppendTypeInterface(sb, hostProxyType, xmlDocs);
        }

        _ = sb.Append(_clearScriptGlobalsDeclaration);

        foreach (TsNamespaceSectionDoc section in BuildClearScriptNamespaceSections())
        {
            EmitNamespaceNode(sb, section.Root, xmlDocs, depth: 0, isRoot: true, section.OmitFirstParameterType);
        }

        return NormalizeLf(sb.ToString());
    }

    /// <summary>
    /// Generates searchable Markdown reference documentation for the ClearScript JavaScript API
    /// mirroring the reflected host proxy interfaces and namespaces emitted in <c>streamactions.d.ts</c>.
    /// </summary>
    /// <param name="xmlDocs">Loaded sibling XMLDoc catalog.</param>
    /// <returns>Normalized Markdown content.</returns>
    private static string BuildClearScriptApiMarkdown(XmlDocCatalog xmlDocs)
    {
        StringBuilder sb = new();
        AppendMarkdownLicenseHeader(sb);
        _ = sb.Append("# ClearScript JavaScript API Reference\n\n");
        _ = sb.Append("Generated deterministically from ClearScript host proxy types and reflected platform API assemblies. Download the raw TypeScript declarations at [streamactions.d.ts](streamactions.d.ts) for editor autocomplete and type checking.\n\n");

        _ = sb.Append("## Global Runtime Objects\n\n");
        _ = sb.Append("| Global | Type | Description |\n");
        _ = sb.Append("| :-- | :-- | :-- |\n");
        _ = sb.Append("| `$` | `DollarGlobal` | Workspace-scoped root namespace proxy supporting event bindings (`$.bind`, `$.on`) and cross-isolate exports. |\n");
        _ = sb.Append("| `context` | `ScriptContextObject` | Execution context providing SSRF-safe `fetch()`, flow variables (`getVar`, `setVar`), logging (`log`), outbound chat (`sendChat`), and `context.kv`. |\n");
        _ = sb.Append("| `context.kv` | `ScopedKeyValueScriptApi` | Workspace-isolated persistent key-value store API (`getString`, `getInt`, `getLong`, `getFloat`, `getDouble`, `getBool`, `getKeys`, `set`, `delete`, `incrementLong`). |\n");
        _ = sb.Append("| `twitch` | `twitch` namespace | Session-bound dynamic proxy exposing `StreamActions.Twitch.Api.*` static methods with the leading `TwitchSession` parameter bound automatically (or `undefined` when unconfigured). |\n");
        _ = sb.Append("| `youtube` | `YouTubeNamespaceProxy` | Workspace-pinned YouTube Live script host proxy exposing `getLatestVideos(options?)` (or `undefined` when unconfigured). |\n");
        _ = sb.Append("| `require(path)` | `(path: string) => DollarGlobal \\| undefined` | Synchronously loads a script module from the workspace virtual filesystem (VFS) and returns its proxied `$` namespace. |\n");
        _ = sb.Append("| `importScript(path)` | `(path: string) => Promise<DollarGlobal \\| undefined>` | Asynchronously loads a script module from the workspace VFS and returns a `Promise` resolving to its proxied `$` namespace. |\n");

        _ = sb.Append("\n## Host Proxy Interfaces\n\n");
        _ = sb.Append("| Interface | Properties | Methods | Summary |\n");
        _ = sb.Append("| :-- | :-- | :-- | :-- |\n");

        const BindingFlags instanceFlags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        foreach (Type hostProxyType in _clearScriptHostProxyTypes)
        {
            int propertyCount = hostProxyType.GetProperties(instanceFlags)
                .Count(static p => p.GetMethod?.IsPublic == true && !p.IsSpecialName);
            int methodCount = hostProxyType.GetMethods(instanceFlags)
                .Count(static m => ShouldIncludeTypeScriptMethod(m));
            string summary = xmlDocs.GetTypeSummary(hostProxyType) ?? "-";

            _ = sb.Append("| `")
                .Append(EscapeMarkdownCell(SanitizeTsIdentifier(hostProxyType.Name)))
                .Append("` | ")
                .Append(propertyCount.ToString(CultureInfo.InvariantCulture))
                .Append(" | ")
                .Append(methodCount.ToString(CultureInfo.InvariantCulture))
                .Append(" | ")
                .Append(EscapeMarkdownCell(summary))
                .Append(" |\n");
        }

        _ = sb.Append("| `DollarGlobal` | 0 (plus index signature) | 2 (extends `ScopedDollarProxy`) | Global per-script `$` namespace proxy supporting event bindings and cross-isolate exports. |\n");

        foreach (Type hostProxyType in _clearScriptHostProxyTypes)
        {
            string tsName = SanitizeTsIdentifier(hostProxyType.Name);
            _ = sb.Append("\n### `").Append(tsName).Append("`\n\n");
            _ = sb.Append("```ts\n");
            AppendTypeInterface(sb, hostProxyType, xmlDocs);
            TrimTrailingBlankLines(sb);
            _ = sb.Append("\n```\n");
        }

        _ = sb.Append("\n### Global Bindings\n\n");
        _ = sb.Append("```ts\n");
        _ = sb.Append(_clearScriptGlobalsDeclaration);
        TrimTrailingBlankLines(sb);
        _ = sb.Append("\n```\n");

        foreach (TsNamespaceSectionDoc section in BuildClearScriptNamespaceSections())
        {
            _ = sb.Append("\n## `")
                .Append(section.Root.Name)
                .Append("` — ")
                .Append(section.Title)
                .Append("\n\n")
                .Append(section.Description)
                .Append("\n\n");

            List<TsNamespaceSubSectionDoc> subSections = [];
            CollectNamespaceSubSections(section.Root, section.Root.Name, xmlDocs, subSections);
            if (subSections.Count == 0)
            {
                _ = sb.Append("No reflected API members were found for this namespace.\n");
                continue;
            }

            _ = sb.Append("| Namespace | Reflected Types | Methods | Summary |\n");
            _ = sb.Append("| :-- | :-- | :-- | :-- |\n");
            foreach (TsNamespaceSubSectionDoc subSection in subSections)
            {
                string typeNames = string.Join(
                    ", ",
                    subSection.Types.Select(static t => $"`{SanitizeTsIdentifier(t.Type.Name)}`"));
                int methodCount = subSection.Types.Sum(static t => t.Methods.Count);

                _ = sb.Append("| `")
                    .Append(EscapeMarkdownCell(subSection.FullNamespace))
                    .Append("` | ")
                    .Append(EscapeMarkdownCell(typeNames))
                    .Append(" | ")
                    .Append(methodCount.ToString(CultureInfo.InvariantCulture))
                    .Append(" | ")
                    .Append(EscapeMarkdownCell(subSection.Summary))
                    .Append(" |\n");
            }

            foreach (TsNamespaceSubSectionDoc subSection in subSections)
            {
                _ = sb.Append("\n### `").Append(subSection.FullNamespace).Append("`\n\n");
                _ = sb.Append("```ts\n");
                _ = sb.Append("namespace ").Append(subSection.FullNamespace).Append(" {\n");
                foreach ((Type type, List<MethodInfo> methods) in subSection.Types)
                {
                    string? summary = xmlDocs.GetTypeSummary(type);
                    if (!string.IsNullOrWhiteSpace(summary))
                    {
                        _ = sb.Append("    /** ").Append(SanitizeJsDoc(summary)).Append(" */\n");
                    }

                    _ = sb.Append("    namespace ").Append(SanitizeTsIdentifier(type.Name)).Append(" {\n");
                    foreach (MethodInfo method in methods)
                    {
                        AppendMethodDeclaration(sb, method, xmlDocs, indent: "        ", section.OmitFirstParameterType, useFunctionKeyword: true);
                    }

                    _ = sb.Append("    }\n");
                }

                _ = sb.Append("}\n");
                _ = sb.Append("```\n");
            }
        }

        return NormalizeLf(sb.ToString());
    }

    /// <summary>
    /// Builds the ordered reflected namespace sections shared between <c>streamactions.d.ts</c> and <c>clearscript-api.md</c>.
    /// </summary>
    /// <returns>The ordered list of namespace sections.</returns>
    private static List<TsNamespaceSectionDoc> BuildClearScriptNamespaceSections() =>
    [
        new(
            Root: BuildNamespaceTreeNode(
                rootTsNamespace: "twitch",
                assembly: typeof(TwitchSession).Assembly,
                namespacePrefix: "StreamActions.Twitch.Api.",
                excludedNamespaces: new HashSet<string>(StringComparer.Ordinal) { "StreamActions.Twitch.Api.Common" },
                requiredFirstParameterType: typeof(TwitchSession)),
            OmitFirstParameterType: typeof(TwitchSession),
            Title: "Twitch Helix API",
            Description: "Reflected from `StreamActions.Twitch.Api.*` static methods taking `TwitchSession`. The leading `TwitchSession` parameter is omitted because the runtime `twitch` proxy binds the workspace session automatically."),
        new(
            Root: BuildNamespaceTreeNode(
                rootTsNamespace: "StreamActionsYouTubeApi",
                assembly: typeof(YouTubeSession).Assembly,
                namespacePrefix: "StreamActions.YouTube.Api.",
                excludedNamespaces: new HashSet<string>(StringComparer.Ordinal) { "StreamActions.YouTube.Api.Common" },
                requiredFirstParameterType: typeof(YouTubeSession)),
            OmitFirstParameterType: typeof(YouTubeSession),
            Title: "YouTube Live API",
            Description: "Reflected from `StreamActions.YouTube.Api.*` static methods taking `YouTubeSession` with the leading session parameter omitted. Inside sandboxed scripts, YouTube access is exposed through the `youtube` proxy."),
        new(
            Root: BuildClientSurfaceNamespaceNode(
                rootTsNamespace: "StreamActionsDiscordApi",
                assembly: typeof(DiscordRestClient).Assembly,
                namespacePrefix: "StreamActions.Discord."),
            OmitFirstParameterType: null,
            Title: "Discord API Surface",
            Description: "Reflected from public client types under `StreamActions.Discord.*` included in `streamactions.d.ts` for reference and tooling."),
        new(
            Root: BuildClientSurfaceNamespaceNode(
                rootTsNamespace: "StreamActionsIntegrationsApi",
                assembly: typeof(IntegrationProviderIds).Assembly,
                namespacePrefix: "StreamActions.Integrations."),
            OmitFirstParameterType: null,
            Title: "External Integrations API Surface",
            Description: "Reflected from public client types under `StreamActions.Integrations.*` included in `streamactions.d.ts` for reference and tooling."),
    ];

    /// <summary>
    /// Recursively collects sub-namespace declaration sections containing reflected types in deterministic ordinal order.
    /// </summary>
    /// <param name="node">Current namespace tree node.</param>
    /// <param name="currentPath">Dotted TypeScript namespace path for <paramref name="node"/>.</param>
    /// <param name="xmlDocs">Loaded XMLDoc catalog.</param>
    /// <param name="destination">Output list of collected sub-sections.</param>
    private static void CollectNamespaceSubSections(
        TsNamespaceNode node,
        string currentPath,
        XmlDocCatalog xmlDocs,
        List<TsNamespaceSubSectionDoc> destination)
    {
        if (node.Types.Count > 0)
        {
            List<(Type Type, List<MethodInfo> Methods)> orderedTypes =
            [
                .. node.Types.OrderBy(static t => t.Type.Name, StringComparer.Ordinal),
            ];
            string firstSummary = orderedTypes
                .Select(t => xmlDocs.GetTypeSummary(t.Type))
                .FirstOrDefault(static s => !string.IsNullOrWhiteSpace(s))
                ?? "-";

            destination.Add(new TsNamespaceSubSectionDoc(currentPath, orderedTypes, firstSummary));
        }

        foreach (TsNamespaceNode child in node.Children.Values.OrderBy(static c => c.Name, StringComparer.Ordinal))
        {
            CollectNamespaceSubSections(child, $"{currentPath}.{child.Name}", xmlDocs, destination);
        }
    }

    /// <summary>
    /// Generates searchable Markdown reference documentation parsed directly from the generated <c>openapi.json</c> document.
    /// </summary>
    /// <param name="openApiJson">The serialized deterministic OpenAPI 3.1 JSON string.</param>
    /// <returns>Normalized Markdown content.</returns>
    private static string BuildOpenApiMarkdown(string openApiJson)
    {
        JsonObject? root = JsonNode.Parse(openApiJson) as JsonObject
            ?? throw new InvalidOperationException("Generated openapi.json could not be parsed as a JSON object.");

        string openApiVersion = root["openapi"]?.GetValue<string>() ?? "3.1";
        JsonObject? info = root["info"] as JsonObject;
        string title = info?["title"]?.GetValue<string>() ?? "StreamActions API";
        string apiVersion = info?["version"]?.GetValue<string>() ?? "1.0.0";

        List<OpenApiOperationDoc> operations = [];
        int pathCount = 0;
        if (root["paths"] is JsonObject pathsObject)
        {
            foreach (KeyValuePair<string, JsonNode?> pathEntry in pathsObject.OrderBy(static kv => kv.Key, StringComparer.Ordinal))
            {
                pathCount++;
                if (pathEntry.Value is not JsonObject pathItem)
                {
                    continue;
                }

                foreach (KeyValuePair<string, JsonNode?> methodEntry in pathItem.OrderBy(static kv => kv.Key, StringComparer.Ordinal))
                {
                    if (methodEntry.Value is not JsonObject operationObject || !IsOpenApiHttpMethod(methodEntry.Key))
                    {
                        continue;
                    }

                    operations.Add(ParseOpenApiOperation(pathEntry.Key, methodEntry.Key, operationObject));
                }
            }
        }

        List<OpenApiSchemaDoc> schemas = [];
        if (root["components"] is JsonObject componentsObject && componentsObject["schemas"] is JsonObject schemasObject)
        {
            foreach (KeyValuePair<string, JsonNode?> schemaEntry in schemasObject.OrderBy(static kv => kv.Key, StringComparer.Ordinal))
            {
                if (schemaEntry.Value is not JsonObject schemaObject)
                {
                    continue;
                }

                schemas.Add(ParseOpenApiSchema(schemaEntry.Key, schemaObject));
            }
        }

        StringBuilder sb = new();
        AppendMarkdownLicenseHeader(sb);
        _ = sb.Append("# HTTP and Webhook API Reference (OpenAPI 3.1)\n\n");
        _ = sb.Append("Generated deterministically from offline ASP.NET Core OpenAPI 3.1 metadata. Download the raw OpenAPI 3.1 specification at [openapi.json](openapi.json).\n\n");

        _ = sb.Append("## Specification Overview\n\n");
        _ = sb.Append("| Field | Value |\n");
        _ = sb.Append("| :-- | :-- |\n");
        _ = sb.Append("| OpenAPI Version | `").Append(EscapeMarkdownCell(openApiVersion)).Append("` |\n");
        _ = sb.Append("| Title | ").Append(EscapeMarkdownCell(title)).Append(" |\n");
        _ = sb.Append("| API Version | `").Append(EscapeMarkdownCell(apiVersion)).Append("` |\n");
        _ = sb.Append("| Paths | ").Append(pathCount.ToString(CultureInfo.InvariantCulture)).Append(" |\n");
        _ = sb.Append("| Operations | ").Append(operations.Count.ToString(CultureInfo.InvariantCulture)).Append(" |\n");
        _ = sb.Append("| Component Schemas | ").Append(schemas.Count.ToString(CultureInfo.InvariantCulture)).Append(" |\n");

        _ = sb.Append("\n## Endpoint Summary\n\n");
        _ = sb.Append("| Method | Path | Tag | Summary / Operation ID | Parameters | Request Body | Responses |\n");
        _ = sb.Append("| :-- | :-- | :-- | :-- | :-- | :-- | :-- |\n");
        foreach (OpenApiOperationDoc op in operations)
        {
            string tagsCell = op.Tags.Count == 0 ? "-" : string.Join(", ", op.Tags.Select(static t => $"`{t}`"));
            string summaryCell = FormatOpenApiSummaryCell(op);
            string parametersCell = op.Parameters.Count == 0
                ? "-"
                : string.Join(", ", op.Parameters.Select(static p => $"`{p.Name}` ({p.Location}{(p.Required ? ", required" : string.Empty)})"));
            string requestBodyCell = op.RequestBody is null
                ? "-"
                : string.Join(", ", op.RequestBody.ContentTypes.Select(static c => $"`{c.MediaType}`"))
                    + (op.RequestBody.Required ? " (required)" : string.Empty);
            string responsesCell = op.Responses.Count == 0
                ? "-"
                : string.Join(", ", op.Responses.Select(static r => $"`{r.StatusCode}`"));

            _ = sb.Append("| `")
                .Append(EscapeMarkdownCell(op.Method))
                .Append("` | `")
                .Append(EscapeMarkdownCell(op.Path))
                .Append("` | ")
                .Append(EscapeMarkdownCell(tagsCell))
                .Append(" | ")
                .Append(EscapeMarkdownCell(summaryCell))
                .Append(" | ")
                .Append(EscapeMarkdownCell(parametersCell))
                .Append(" | ")
                .Append(EscapeMarkdownCell(requestBodyCell))
                .Append(" | ")
                .Append(EscapeMarkdownCell(responsesCell))
                .Append(" |\n");
        }

        _ = sb.Append("\n## Endpoints by Tag\n");
        foreach (IGrouping<string, OpenApiOperationDoc> tagGroup in operations
            .GroupBy(static op => op.Tags.Count > 0 ? op.Tags[0] : "Untagged", StringComparer.Ordinal)
            .OrderBy(static g => g.Key, StringComparer.Ordinal))
        {
            _ = sb.Append("\n### ").Append(EscapeMarkdownCell(tagGroup.Key)).Append('\n');
            foreach (OpenApiOperationDoc op in tagGroup)
            {
                _ = sb.Append("\n#### `").Append(op.Method).Append(' ').Append(op.Path).Append("`\n\n");
                if (!string.IsNullOrWhiteSpace(op.Summary))
                {
                    _ = sb.Append(op.Summary).Append("\n\n");
                }

                if (!string.IsNullOrWhiteSpace(op.OperationId))
                {
                    _ = sb.Append("**Operation ID:** `").Append(op.OperationId).Append("`\n\n");
                }

                if (op.Parameters.Count > 0)
                {
                    _ = sb.Append("**Parameters:**\n\n");
                    _ = sb.Append("| Name | In | Required | Type | Description |\n");
                    _ = sb.Append("| :-- | :-- | :-- | :-- | :-- |\n");
                    foreach (OpenApiParameterDoc parameter in op.Parameters)
                    {
                        _ = sb.Append("| `")
                            .Append(EscapeMarkdownCell(parameter.Name))
                            .Append("` | `")
                            .Append(EscapeMarkdownCell(parameter.Location))
                            .Append("` | ")
                            .Append(parameter.Required ? "Yes" : "No")
                            .Append(" | `")
                            .Append(EscapeMarkdownCell(parameter.SchemaType))
                            .Append("` | ")
                            .Append(EscapeMarkdownCell(string.IsNullOrWhiteSpace(parameter.Description) ? "-" : parameter.Description))
                            .Append(" |\n");
                    }

                    _ = sb.Append('\n');
                }

                if (op.RequestBody is not null)
                {
                    _ = sb.Append("**Request Body:** ")
                        .Append(op.RequestBody.Required ? "Required" : "Optional");
                    if (!string.IsNullOrWhiteSpace(op.RequestBody.Description))
                    {
                        _ = sb.Append(" — ").Append(op.RequestBody.Description);
                    }

                    _ = sb.Append("\n\n");
                    foreach (OpenApiContentTypeDoc content in op.RequestBody.ContentTypes)
                    {
                        _ = sb.Append("- `")
                            .Append(content.MediaType)
                            .Append("`: `")
                            .Append(content.SchemaType)
                            .Append("`\n");
                    }

                    _ = sb.Append('\n');
                }

                if (op.Responses.Count > 0)
                {
                    _ = sb.Append("**Responses:**\n\n");
                    foreach (OpenApiResponseDoc response in op.Responses)
                    {
                        _ = sb.Append("- `").Append(response.StatusCode).Append('`');
                        if (!string.IsNullOrWhiteSpace(response.Description))
                        {
                            _ = sb.Append(" — ").Append(response.Description);
                        }

                        if (response.ContentTypes.Count > 0)
                        {
                            _ = sb.Append(" (")
                                .Append(string.Join(", ", response.ContentTypes.Select(static c => $"`{c}`")))
                                .Append(')');
                        }

                        _ = sb.Append('\n');
                    }
                }
            }
        }

        if (schemas.Count > 0)
        {
            _ = sb.Append("\n## Component Schemas\n\n");
            _ = sb.Append("| Schema | Type | Description |\n");
            _ = sb.Append("| :-- | :-- | :-- |\n");
            foreach (OpenApiSchemaDoc schema in schemas)
            {
                _ = sb.Append("| `")
                    .Append(EscapeMarkdownCell(schema.Name))
                    .Append("` | `")
                    .Append(EscapeMarkdownCell(schema.Type))
                    .Append("` | ")
                    .Append(EscapeMarkdownCell(string.IsNullOrWhiteSpace(schema.Description) ? "-" : schema.Description))
                    .Append(" |\n");
            }
        }

        return NormalizeLf(sb.ToString());
    }

    /// <summary>
    /// Determines whether an OpenAPI path item property name represents a standard HTTP operation method.
    /// </summary>
    /// <param name="propertyName">The JSON property name from a path item object.</param>
    /// <returns><see langword="true"/> for supported HTTP verbs; otherwise, <see langword="false"/>.</returns>
    private static bool IsOpenApiHttpMethod(string propertyName) =>
        propertyName.ToUpperInvariant() is "DELETE" or "GET" or "HEAD" or "OPTIONS" or "PATCH" or "POST" or "PUT" or "TRACE";

    /// <summary>
    /// Parses a single OpenAPI operation object into a deterministic documentation record.
    /// </summary>
    /// <param name="path">The route template path.</param>
    /// <param name="method">The lowercase OpenAPI HTTP method key.</param>
    /// <param name="operation">The operation JSON object.</param>
    /// <returns>The parsed <see cref="OpenApiOperationDoc"/> record.</returns>
    private static OpenApiOperationDoc ParseOpenApiOperation(string path, string method, JsonObject operation)
    {
        List<string> tags = [];
        if (operation["tags"] is JsonArray tagsArray)
        {
            foreach (JsonNode? tagNode in tagsArray)
            {
                string? tag = tagNode?.GetValue<string>();
                if (!string.IsNullOrWhiteSpace(tag))
                {
                    tags.Add(tag);
                }
            }

            tags.Sort(StringComparer.Ordinal);
        }

        string? summary = operation["summary"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(summary))
        {
            summary = operation["description"]?.GetValue<string>();
        }

        string? operationId = operation["operationId"]?.GetValue<string>();

        List<OpenApiParameterDoc> parameters = [];
        if (operation["parameters"] is JsonArray parametersArray)
        {
            foreach (JsonNode? paramNode in parametersArray)
            {
                if (paramNode is not JsonObject paramObject)
                {
                    continue;
                }

                string name = paramObject["name"]?.GetValue<string>() ?? "param";
                string location = paramObject["in"]?.GetValue<string>() ?? "query";
                bool required = paramObject["required"]?.GetValue<bool>() == true;
                string schemaType = FormatOpenApiSchemaType(paramObject["schema"] as JsonObject);
                string? description = paramObject["description"]?.GetValue<string>();
                parameters.Add(new OpenApiParameterDoc(name, location, required, schemaType, description));
            }
        }

        OpenApiRequestBodyDoc? requestBody = null;
        if (operation["requestBody"] is JsonObject requestBodyObject)
        {
            bool required = requestBodyObject["required"]?.GetValue<bool>() == true;
            string? description = requestBodyObject["description"]?.GetValue<string>();
            List<OpenApiContentTypeDoc> contentTypes = [];
            if (requestBodyObject["content"] is JsonObject contentObject)
            {
                foreach (KeyValuePair<string, JsonNode?> contentEntry in contentObject.OrderBy(static kv => kv.Key, StringComparer.Ordinal))
                {
                    JsonObject? schemaObj = (contentEntry.Value as JsonObject)?["schema"] as JsonObject;
                    contentTypes.Add(new OpenApiContentTypeDoc(contentEntry.Key, FormatOpenApiSchemaType(schemaObj)));
                }
            }

            requestBody = new OpenApiRequestBodyDoc(required, description, contentTypes);
        }

        List<OpenApiResponseDoc> responses = [];
        if (operation["responses"] is JsonObject responsesObject)
        {
            foreach (KeyValuePair<string, JsonNode?> responseEntry in responsesObject.OrderBy(static kv => kv.Key, StringComparer.Ordinal))
            {
                string? description = null;
                List<string> contentTypes = [];
                if (responseEntry.Value is JsonObject responseObject)
                {
                    description = responseObject["description"]?.GetValue<string>();
                    if (responseObject["content"] is JsonObject responseContent)
                    {
                        contentTypes.AddRange(responseContent.Select(static kv => kv.Key).OrderBy(static k => k, StringComparer.Ordinal));
                    }
                }

                responses.Add(new OpenApiResponseDoc(responseEntry.Key, description, contentTypes));
            }
        }

        return new OpenApiOperationDoc(
            method.ToUpperInvariant(),
            path,
            tags,
            summary,
            operationId,
            parameters,
            requestBody,
            responses);
    }

    /// <summary>
    /// Parses a single OpenAPI component schema entry into a documentation record.
    /// </summary>
    /// <param name="name">The schema component name.</param>
    /// <param name="schema">The schema JSON object.</param>
    /// <returns>The parsed <see cref="OpenApiSchemaDoc"/> record.</returns>
    private static OpenApiSchemaDoc ParseOpenApiSchema(string name, JsonObject schema)
    {
        string type = FormatOpenApiSchemaType(schema);
        string? description = schema["description"]?.GetValue<string>();
        return new OpenApiSchemaDoc(name, type, description);
    }

    /// <summary>
    /// Formats an OpenAPI schema object into a concise human-readable type string.
    /// </summary>
    /// <param name="schema">Optional schema JSON object.</param>
    /// <returns>Formatted type description such as <c>string (uuid)</c> or a component schema name.</returns>
    private static string FormatOpenApiSchemaType(JsonObject? schema)
    {
        if (schema is null)
        {
            return "unknown";
        }

        string? reference = schema["$ref"]?.GetValue<string>();
        if (!string.IsNullOrWhiteSpace(reference))
        {
            int slash = reference.LastIndexOf('/');
            return slash >= 0 && slash + 1 < reference.Length ? reference[(slash + 1)..] : reference;
        }

        JsonNode? typeNode = schema["type"];
        if (typeNode is JsonArray typeArray)
        {
            List<string> types = [.. typeArray.Select(static n => n?.GetValue<string>() ?? string.Empty).Where(static s => !string.IsNullOrWhiteSpace(s))];
            return types.Count > 0 ? string.Join(" | ", types) : "unknown";
        }

        string? type = typeNode?.GetValue<string>();
        string? format = schema["format"]?.GetValue<string>();
        if (string.Equals(type, "array", StringComparison.Ordinal))
        {
            string itemType = FormatOpenApiSchemaType(schema["items"] as JsonObject);
            return $"array<{itemType}>";
        }

        return !string.IsNullOrWhiteSpace(type) ? !string.IsNullOrWhiteSpace(format) ? $"{type} ({format})" : type : "object";
    }

    /// <summary>
    /// Formats the summary and operation ID cell for the OpenAPI endpoint summary table.
    /// </summary>
    /// <param name="operation">The parsed operation record.</param>
    /// <returns>Formatted summary cell text or <c>-</c> when neither field is present.</returns>
    private static string FormatOpenApiSummaryCell(OpenApiOperationDoc operation)
    {
        bool hasSummary = !string.IsNullOrWhiteSpace(operation.Summary);
        bool hasOperationId = !string.IsNullOrWhiteSpace(operation.OperationId);
        return hasSummary && hasOperationId
            ? $"{operation.Summary} (`{operation.OperationId}`)"
            : hasSummary
                ? operation.Summary!
                : hasOperationId ? $"`{operation.OperationId}`" : "-";
    }

    /// <summary>
    /// Trims trailing newline characters from a <see cref="StringBuilder"/> to keep fenced Markdown blocks tight.
    /// </summary>
    /// <param name="sb">Buffer to trim.</param>
    private static void TrimTrailingBlankLines(StringBuilder sb)
    {
        while (sb.Length > 0 && sb[^1] is '\n' or '\r')
        {
            sb.Length--;
        }
    }

    /// <summary>
    /// Emits a TypeScript interface declaration for a host proxy CLR type.
    /// </summary>
    /// <param name="sb">Target buffer.</param>
    /// <param name="type">CLR type to reflect.</param>
    /// <param name="xmlDocs">Loaded XMLDoc catalog.</param>
    private static void AppendTypeInterface(
        StringBuilder sb,
        Type type,
        XmlDocCatalog xmlDocs)
    {
        string? summary = xmlDocs.GetTypeSummary(type);
        if (!string.IsNullOrWhiteSpace(summary))
        {
            _ = sb.Append("/** ").Append(SanitizeJsDoc(summary)).Append(" */\n");
        }

        _ = sb.Append("export interface ").Append(SanitizeTsIdentifier(type.Name)).Append(" {\n");

        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;

        foreach (PropertyInfo property in type.GetProperties(flags)
            .Where(static p => p.GetMethod?.IsPublic == true && !p.IsSpecialName)
            .OrderBy(static p => p.Name, StringComparer.Ordinal))
        {
            string? propDoc = xmlDocs.GetPropertySummary(property);
            if (!string.IsNullOrWhiteSpace(propDoc))
            {
                _ = sb.Append("    /** ").Append(SanitizeJsDoc(propDoc)).Append(" */\n");
            }

            _ = sb.Append("    readonly ")
                .Append(SanitizeTsIdentifier(property.Name))
                .Append(": ")
                .Append(MapClrTypeToTypeScript(property.PropertyType))
                .Append(";\n");
        }

        foreach (MethodInfo method in type.GetMethods(flags)
            .Where(static m => ShouldIncludeTypeScriptMethod(m))
            .OrderBy(static m => m.Name, StringComparer.Ordinal)
            .ThenBy(static m => m.GetParameters().Length)
            .ThenBy(static m => string.Join(',', m.GetParameters().Select(static p => p.ParameterType.FullName ?? p.ParameterType.Name)), StringComparer.Ordinal))
        {
            AppendMethodDeclaration(sb, method, xmlDocs, indent: "    ", omitFirstParameterType: null);
        }

        _ = sb.Append("}\n\n");
    }

    /// <summary>
    /// Builds a nested <see cref="TsNamespaceNode"/> tree mirroring static session-bound API methods.
    /// </summary>
    /// <param name="rootTsNamespace">Root TypeScript namespace identifier.</param>
    /// <param name="assembly">Assembly to inspect.</param>
    /// <param name="namespacePrefix">CLR namespace prefix to include.</param>
    /// <param name="excludedNamespaces">CLR namespaces excluded from reflection.</param>
    /// <param name="requiredFirstParameterType">Required first parameter type matching dynamic proxy discovery.</param>
    /// <returns>The populated namespace tree root node.</returns>
    private static TsNamespaceNode BuildNamespaceTreeNode(
        string rootTsNamespace,
        Assembly assembly,
        string namespacePrefix,
        HashSet<string> excludedNamespaces,
        Type requiredFirstParameterType)
    {
        TsNamespaceNode root = new(rootTsNamespace);
        foreach (Type type in assembly.GetExportedTypes().OrderBy(static t => t.FullName, StringComparer.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(type.Namespace)
                || !type.Namespace.StartsWith(namespacePrefix, StringComparison.Ordinal)
                || excludedNamespaces.Contains(type.Namespace))
            {
                continue;
            }

            List<MethodInfo> methods =
            [
                .. type.GetMethods(BindingFlags.Public | BindingFlags.Static)
                    .Where(m =>
                    {
                        ParameterInfo[] parameters = m.GetParameters();
                        return parameters.Length > 0 && parameters[0].ParameterType == requiredFirstParameterType && ShouldIncludeTypeScriptMethod(m);
                    })
                    .OrderBy(static m => m.Name, StringComparer.Ordinal)
                    .ThenBy(static m => m.GetParameters().Length)
                    .ThenBy(static m => string.Join(',', m.GetParameters().Select(static p => p.ParameterType.FullName ?? p.ParameterType.Name)), StringComparer.Ordinal),
            ];

            if (methods.Count == 0)
            {
                continue;
            }

            string relative = type.Namespace[namespacePrefix.Length..];
            TsNamespaceNode cursor = root;
            foreach (string segment in relative.Split('.', StringSplitOptions.RemoveEmptyEntries))
            {
                if (!cursor.Children.TryGetValue(segment, out TsNamespaceNode? child))
                {
                    child = new TsNamespaceNode(segment);
                    cursor.Children[segment] = child;
                }

                cursor = child;
            }

            cursor.Types.Add((type, methods));
        }

        return root;
    }

    /// <summary>
    /// Builds a deterministic <see cref="TsNamespaceNode"/> tree for public client types in Discord or Integrations assemblies.
    /// </summary>
    /// <param name="rootTsNamespace">Root TypeScript namespace identifier.</param>
    /// <param name="assembly">Assembly to inspect.</param>
    /// <param name="namespacePrefix">CLR namespace prefix to include.</param>
    /// <returns>The populated namespace tree root node.</returns>
    private static TsNamespaceNode BuildClientSurfaceNamespaceNode(
        string rootTsNamespace,
        Assembly assembly,
        string namespacePrefix)
    {
        TsNamespaceNode root = new(rootTsNamespace);
        foreach (Type type in assembly.GetExportedTypes().OrderBy(static t => t.FullName, StringComparer.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(type.Namespace)
                || !type.Namespace.StartsWith(namespacePrefix, StringComparison.Ordinal)
                || type.IsEnum
                || type.IsNested)
            {
                continue;
            }

            List<MethodInfo> methods =
            [
                .. type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                    .Where(m => m.DeclaringType == type && ShouldIncludeTypeScriptMethod(m))
                    .OrderBy(static m => m.Name, StringComparer.Ordinal)
                    .ThenBy(static m => m.GetParameters().Length)
                    .ThenBy(static m => string.Join(',', m.GetParameters().Select(static p => p.ParameterType.FullName ?? p.ParameterType.Name)), StringComparer.Ordinal),
            ];

            if (methods.Count == 0)
            {
                continue;
            }

            string relative = type.Namespace[namespacePrefix.Length..];
            TsNamespaceNode cursor = root;
            foreach (string segment in relative.Split('.', StringSplitOptions.RemoveEmptyEntries))
            {
                if (!cursor.Children.TryGetValue(segment, out TsNamespaceNode? child))
                {
                    child = new TsNamespaceNode(segment);
                    cursor.Children[segment] = child;
                }

                cursor = child;
            }

            cursor.Types.Add((type, methods));
        }

        return root;
    }

    /// <summary>
    /// Recursively writes a <see cref="TsNamespaceNode"/> and its nested namespaces and types.
    /// </summary>
    /// <param name="sb">Target buffer.</param>
    /// <param name="node">Current namespace node.</param>
    /// <param name="xmlDocs">Loaded XMLDoc catalog.</param>
    /// <param name="depth">Current indentation depth.</param>
    /// <param name="isRoot">Whether this node is the root <c>declare namespace</c>.</param>
    /// <param name="omitFirstParameterType">Optional injected session parameter type omitted from signatures.</param>
    private static void EmitNamespaceNode(
        StringBuilder sb,
        TsNamespaceNode node,
        XmlDocCatalog xmlDocs,
        int depth,
        bool isRoot,
        Type? omitFirstParameterType)
    {
        if (node.Children.Count == 0 && node.Types.Count == 0)
        {
            return;
        }

        string indent = new(' ', depth * 4);
        string innerIndent = new(' ', (depth + 1) * 4);
        string keyword = isRoot ? "declare namespace " : "namespace ";
        _ = sb.Append(indent).Append(keyword).Append(SanitizeTsIdentifier(node.Name)).Append(" {\n");

        foreach (TsNamespaceNode child in node.Children.Values.OrderBy(static c => c.Name, StringComparer.Ordinal))
        {
            EmitNamespaceNode(sb, child, xmlDocs, depth + 1, isRoot: false, omitFirstParameterType);
        }

        foreach ((Type type, List<MethodInfo> methods) in node.Types.OrderBy(static t => t.Type.Name, StringComparer.Ordinal))
        {
            string? summary = xmlDocs.GetTypeSummary(type);
            if (!string.IsNullOrWhiteSpace(summary))
            {
                _ = sb.Append(innerIndent).Append("/** ").Append(SanitizeJsDoc(summary)).Append(" */\n");
            }

            _ = sb.Append(innerIndent).Append("namespace ").Append(SanitizeTsIdentifier(type.Name)).Append(" {\n");
            string methodIndent = new(' ', (depth + 2) * 4);
            foreach (MethodInfo method in methods)
            {
                AppendMethodDeclaration(sb, method, xmlDocs, methodIndent, omitFirstParameterType, useFunctionKeyword: true);
            }

            _ = sb.Append(innerIndent).Append("}\n");
        }

        _ = sb.Append(indent).Append("}\n");
        if (isRoot)
        {
            _ = sb.Append('\n');
        }
    }

    /// <summary>
    /// Appends a single TypeScript method or function declaration with optional JSDoc comments.
    /// </summary>
    /// <param name="sb">Target buffer.</param>
    /// <param name="method">CLR method to emit.</param>
    /// <param name="xmlDocs">Loaded XMLDoc catalog.</param>
    /// <param name="indent">Leading whitespace prefix.</param>
    /// <param name="omitFirstParameterType">Optional injected session parameter type omitted from signatures.</param>
    /// <param name="useFunctionKeyword">Whether to prefix the declaration with <c>function </c>.</param>
    private static void AppendMethodDeclaration(
        StringBuilder sb,
        MethodInfo method,
        XmlDocCatalog xmlDocs,
        string indent,
        Type? omitFirstParameterType,
        bool useFunctionKeyword = false)
    {
        ParameterInfo[] rawParams = method.GetParameters();
        int startIndex = omitFirstParameterType is not null
            && rawParams.Length > 0
            && rawParams[0].ParameterType == omitFirstParameterType
                ? 1
                : 0;

        List<ParameterInfo> tsParams = [];
        for (int i = startIndex; i < rawParams.Length; i++)
        {
            if (rawParams[i].ParameterType == typeof(CancellationToken))
            {
                continue;
            }

            tsParams.Add(rawParams[i]);
        }

        XmlDocEntry? methodDoc = xmlDocs.GetMethodDoc(method);
        if (methodDoc is not null && (!string.IsNullOrWhiteSpace(methodDoc.Summary) || methodDoc.Parameters.Count > 0 || !string.IsNullOrWhiteSpace(methodDoc.Returns)))
        {
            _ = sb.Append(indent).Append("/**\n");
            if (!string.IsNullOrWhiteSpace(methodDoc.Summary))
            {
                _ = sb.Append(indent).Append(" * ").Append(SanitizeJsDoc(methodDoc.Summary)).Append('\n');
            }

            foreach (ParameterInfo parameter in tsParams)
            {
                if (parameter.Name is not null && methodDoc.Parameters.TryGetValue(parameter.Name, out string? paramSummary) && !string.IsNullOrWhiteSpace(paramSummary))
                {
                    _ = sb.Append(indent).Append(" * @param ").Append(SanitizeTsIdentifier(parameter.Name)).Append(' ').Append(SanitizeJsDoc(paramSummary)).Append('\n');
                }
            }

            if (!string.IsNullOrWhiteSpace(methodDoc.Returns))
            {
                _ = sb.Append(indent).Append(" * @returns ").Append(SanitizeJsDoc(methodDoc.Returns)).Append('\n');
            }

            _ = sb.Append(indent).Append(" */\n");
        }

        string formattedParams = string.Join(", ", tsParams.Select(static p =>
        {
            string name = SanitizeTsIdentifier(p.Name ?? "arg");
            bool isOptional = p.IsOptional || p.HasDefaultValue;
            return $"{name}{(isOptional ? "?" : string.Empty)}: {MapClrTypeToTypeScript(p.ParameterType)}";
        }));

        _ = sb.Append(indent)
            .Append(useFunctionKeyword ? "function " : string.Empty)
            .Append(SanitizeTsIdentifier(method.Name, escapeKeywords: useFunctionKeyword))
            .Append('(')
            .Append(formattedParams)
            .Append("): ")
            .Append(MapClrTypeToTypeScript(method.ReturnType))
            .Append(";\n");
    }

    /// <summary>
    /// Maps a CLR <see cref="Type"/> to a readable TypeScript type expression.
    /// </summary>
    /// <param name="type">CLR type to map.</param>
    /// <returns>The TypeScript type string.</returns>
    private static string MapClrTypeToTypeScript(Type type)
    {
        if (type.IsByRef && type.GetElementType() is Type refElementType)
        {
            return MapClrTypeToTypeScript(refElementType);
        }

        if (type.IsGenericParameter)
        {
            return "unknown";
        }

        if (type == typeof(void))
        {
            return "void";
        }

        if (type == typeof(Task) || type == typeof(ValueTask))
        {
            return "Promise<void>";
        }

        if (type.IsGenericType)
        {
            Type definition = type.GetGenericTypeDefinition();
            Type[] args = type.GetGenericArguments();

            if (definition == typeof(Task<>) || definition == typeof(ValueTask<>))
            {
                return $"Promise<{MapClrTypeToTypeScript(args[0])}>";
            }

            if (definition == typeof(Nullable<>))
            {
                return $"{MapClrTypeToTypeScript(args[0])} | null";
            }

            if (definition == typeof(Dictionary<,>)
                || definition == typeof(IDictionary<,>)
                || definition == typeof(IReadOnlyDictionary<,>))
            {
                return $"Record<{MapClrTypeToTypeScript(args[0])}, {MapClrTypeToTypeScript(args[1])}>";
            }

            if (definition == typeof(IEnumerable<>)
                || definition == typeof(ICollection<>)
                || definition == typeof(IList<>)
                || definition == typeof(IReadOnlyCollection<>)
                || definition == typeof(IReadOnlyList<>)
                || definition == typeof(List<>))
            {
                return $"{MapClrTypeToTypeScript(args[0])}[]";
            }
        }

        return type.IsArray && type.GetElementType() is Type elementType
            ? $"{MapClrTypeToTypeScript(elementType)}[]"
            : type == typeof(string) || type == typeof(char) || type == typeof(Guid) || type == typeof(Uri) || type == typeof(DateTime) || type == typeof(DateTimeOffset) || type == typeof(TimeSpan)
                ? "string"
                : type == typeof(bool)
                    ? "boolean"
                    : type == typeof(byte)
                        || type == typeof(sbyte)
                        || type == typeof(short)
                        || type == typeof(ushort)
                        || type == typeof(int)
                        || type == typeof(uint)
                        || type == typeof(long)
                        || type == typeof(ulong)
                        || type == typeof(float)
                        || type == typeof(double)
                        || type == typeof(decimal)
                        ? "number"
                        : type == typeof(object) ? "unknown" : type.IsEnum ? "string" : SanitizeTsIdentifier(type.Name);
    }

    /// <summary>
    /// Determines whether a reflected method should be emitted into <c>streamactions.d.ts</c>,
    /// excluding compiler-synthesized record boilerplate and <see cref="object"/> members.
    /// </summary>
    /// <param name="method">The candidate reflected method.</param>
    /// <returns><see langword="true"/> when the method should be emitted; otherwise, <see langword="false"/>.</returns>
    private static bool ShouldIncludeTypeScriptMethod(MethodInfo method) =>
        !method.IsSpecialName
        && method.DeclaringType != typeof(object)
        && method.DeclaringType != typeof(DynamicObject)
        && !method.Name.Contains('<', StringComparison.Ordinal)
        && !string.Equals(method.Name, "Deconstruct", StringComparison.Ordinal)
        && !string.Equals(method.Name, nameof(object.Equals), StringComparison.Ordinal)
        && !string.Equals(method.Name, nameof(object.GetHashCode), StringComparison.Ordinal)
        && !string.Equals(method.Name, nameof(object.ToString), StringComparison.Ordinal);

    /// <summary>
    /// Formats a <see cref="PlatformUserDesignations"/> flags value deterministically in ordinal order.
    /// </summary>
    /// <param name="designations">The designation flags value.</param>
    /// <returns>A comma-separated sorted list of flag names, or <c>None</c>.</returns>
    private static string FormatDesignations(PlatformUserDesignations designations)
    {
        if (designations == PlatformUserDesignations.None)
        {
            return nameof(PlatformUserDesignations.None);
        }

        List<string> active = [];
        foreach (PlatformUserDesignations flag in Enum.GetValues<PlatformUserDesignations>())
        {
            if (flag != PlatformUserDesignations.None && designations.HasFlag(flag))
            {
                active.Add(flag.ToString());
            }
        }

        active.Sort(StringComparer.Ordinal);
        return string.Join(", ", active);
    }

    /// <summary>
    /// Serializes a value to deterministic LF-normalized indented JSON ending with a single newline.
    /// </summary>
    /// <typeparam name="T">The value type to serialize.</typeparam>
    /// <param name="value">The value to serialize.</param>
    /// <returns>The normalized JSON string.</returns>
    private static string SerializeJson<T>(T value) =>
        NormalizeLf(JsonSerializer.Serialize(value, _jsonOptions) + "\n");

    /// <summary>
    /// Normalizes line endings to LF and ensures a single trailing newline.
    /// </summary>
    /// <param name="text">Input text.</param>
    /// <returns>Normalized LF text ending with <c>\n</c>.</returns>
    private static string NormalizeLf(string text)
    {
        string normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace("\r", "\n", StringComparison.Ordinal);
        return normalized.EndsWith('\n') ? normalized : normalized + "\n";
    }

    /// <summary>
    /// Appends the AGPL Markdown license header matching <c>StreamActions.sln.licenseheader</c>.
    /// </summary>
    /// <param name="sb">Target buffer.</param>
    private static void AppendMarkdownLicenseHeader(StringBuilder sb) =>
        _ = sb.Append(
            """
            <!--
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
            -->

            """);

    /// <summary>
    /// Wraps text in a CommonMark inline code span using a fence longer than any embedded backtick run.
    /// </summary>
    /// <param name="value">The text to wrap as inline code.</param>
    /// <returns>A safely fenced inline code span.</returns>
    private static string FormatMarkdownInlineCode(string value)
    {
        int maxRun = 0;
        int currentRun = 0;
        foreach (char character in value)
        {
            if (character == '`')
            {
                currentRun++;
                if (currentRun > maxRun)
                {
                    maxRun = currentRun;
                }
            }
            else
            {
                currentRun = 0;
            }
        }

        string fence = new('`', maxRun + 1);
        bool needsPadding = value.Length > 0 && (value[0] == '`' || value[^1] == '`' || value[0] == ' ' || value[^1] == ' ');
        return needsPadding ? $"{fence} {value} {fence}" : $"{fence}{value}{fence}";
    }

    /// <summary>
    /// Escapes pipes and newlines for safe inclusion in a Markdown table cell.
    /// </summary>
    /// <param name="value">Raw cell content.</param>
    /// <returns>Escaped single-line cell text.</returns>
    private static string EscapeMarkdownCell(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : value
                .Replace("\r\n", " ", StringComparison.Ordinal)
                .Replace("\n", " ", StringComparison.Ordinal)
                .Replace("\r", " ", StringComparison.Ordinal)
                .Replace("|", "\\|", StringComparison.Ordinal)
                .Trim();

    /// <summary>
    /// Normalizes a CLR type full name by replacing nested <c>+</c> separators with dots.
    /// </summary>
    /// <param name="type">CLR type.</param>
    /// <returns>Normalized full name.</returns>
    private static string NormalizeTypeName(Type type) =>
        (type.FullName ?? type.Name).Replace('+', '.');

    /// <summary>
    /// Extracts the simple trailing segment of a normalized type name.
    /// </summary>
    /// <param name="fullTypeName">Full normalized CLR type name.</param>
    /// <returns>Short type name.</returns>
    private static string ShortTypeName(string fullTypeName)
    {
        int dot = fullTypeName.LastIndexOf('.');
        return dot >= 0 && dot + 1 < fullTypeName.Length ? fullTypeName[(dot + 1)..] : fullTypeName;
    }

    /// <summary>
    /// Sanitizes JSDoc comment content so closing comment delimiters cannot break syntax.
    /// </summary>
    /// <param name="text">Raw XMLDoc text.</param>
    /// <returns>Sanitized JSDoc text.</returns>
    private static string SanitizeJsDoc(string text) =>
        text.Replace("*/", "* /", StringComparison.Ordinal)
            .Replace("\r\n", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal)
            .Replace("\r", " ", StringComparison.Ordinal)
            .Trim();

    /// <summary>
    /// Sanitizes a CLR identifier into a valid TypeScript identifier token.
    /// </summary>
    /// <param name="raw">Raw identifier name.</param>
    /// <param name="escapeKeywords">Whether standalone TypeScript reserved keywords should be prefixed with <c>_</c>.</param>
    /// <returns>Safe TypeScript identifier.</returns>
    private static string SanitizeTsIdentifier(string raw, bool escapeKeywords = false)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "Value";
        }

        int backtick = raw.IndexOf('`', StringComparison.Ordinal);
        string trimmed = backtick >= 0 ? raw[..backtick] : raw;
        return escapeKeywords
            && (string.Equals(trimmed, "function", StringComparison.Ordinal)
                || string.Equals(trimmed, "default", StringComparison.Ordinal)
                || string.Equals(trimmed, "delete", StringComparison.Ordinal)
                || string.Equals(trimmed, "in", StringComparison.Ordinal)
                || string.Equals(trimmed, "var", StringComparison.Ordinal)
                || string.Equals(trimmed, "new", StringComparison.Ordinal))
                ? $"_{trimmed}"
                : trimmed;
    }

    /// <summary>
    /// Mutable <see cref="EndpointDataSource"/> bridging <see cref="IEndpointRouteBuilder.DataSources"/>
    /// into API Explorer and OpenAPI document generation offline without starting Kestrel.
    /// </summary>
    private sealed class MutableEndpointDataSource : EndpointDataSource
    {
        /// <summary>
        /// Snapshot of mapped endpoint data sources.
        /// </summary>
        private IReadOnlyList<EndpointDataSource> _sources = [];

        /// <summary>
        /// Replaces the wrapped endpoint data sources.
        /// </summary>
        /// <param name="sources">The mapped endpoint data sources.</param>
        public void SetSources(IEnumerable<EndpointDataSource> sources) =>
            this._sources = [.. sources];

        /// <inheritdoc/>
        public override IReadOnlyList<Endpoint> Endpoints =>
            [.. this._sources.SelectMany(static source => source.Endpoints)];

        /// <inheritdoc/>
        public override IChangeToken GetChangeToken() => NullChangeToken.Singleton;
    }

    /// <summary>
    /// Lightweight offline <see cref="IPluginContext"/> used solely to invoke plugin registration hooks during docs generation.
    /// </summary>
    /// <param name="services">Offline DI service provider.</param>
    /// <param name="eventBus">In-memory event bus instance.</param>
    /// <param name="loggerFactory">Null logger factory.</param>
    private sealed class OfflinePluginContext(
        IServiceProvider services,
        IEventBus eventBus,
        ILoggerFactory loggerFactory) : IPluginContext
    {
        /// <inheritdoc/>
        public IServiceProvider Services { get; } = services;

        /// <inheritdoc/>
        public IEventBus EventBus { get; } = eventBus;

        /// <inheritdoc/>
        public ILoggerFactory LoggerFactory { get; } = loggerFactory;
    }

    /// <summary>
    /// Recursive node representing a TypeScript namespace segment.
    /// </summary>
    /// <param name="name">Namespace segment name.</param>
    private sealed class TsNamespaceNode(string name)
    {
        /// <summary>Gets the namespace segment identifier.</summary>
        public string Name { get; } = name;

        /// <summary>Gets child sub-namespaces keyed ordinally.</summary>
        public Dictionary<string, TsNamespaceNode> Children { get; } = new(StringComparer.Ordinal);

        /// <summary>Gets reflected types belonging directly to this namespace.</summary>
        public List<(Type Type, List<MethodInfo> Methods)> Types { get; } = [];
    }

    /// <summary>
    /// Describes a root reflected TypeScript namespace shared between <c>streamactions.d.ts</c> and <c>clearscript-api.md</c>.
    /// </summary>
    /// <param name="Root">Populated namespace tree root node.</param>
    /// <param name="OmitFirstParameterType">Optional injected session parameter type omitted from emitted signatures.</param>
    /// <param name="Title">Human-readable section heading title.</param>
    /// <param name="Description">Markdown summary describing the reflected namespace.</param>
    private sealed record TsNamespaceSectionDoc(
        TsNamespaceNode Root,
        Type? OmitFirstParameterType,
        string Title,
        string Description);

    /// <summary>
    /// Describes a flattened sub-namespace section emitted in <c>clearscript-api.md</c>.
    /// </summary>
    /// <param name="FullNamespace">Dotted TypeScript namespace path.</param>
    /// <param name="Types">Ordered reflected types and methods in the namespace.</param>
    /// <param name="Summary">Short summary text derived from the first documented type.</param>
    private sealed record TsNamespaceSubSectionDoc(
        string FullNamespace,
        List<(Type Type, List<MethodInfo> Methods)> Types,
        string Summary);

    /// <summary>
    /// Describes an HTTP operation parsed from <c>openapi.json</c>.
    /// </summary>
    /// <param name="Method">Uppercase HTTP method verb.</param>
    /// <param name="Path">Route template path.</param>
    /// <param name="Tags">Sorted OpenAPI tag names.</param>
    /// <param name="Summary">Optional summary or description text.</param>
    /// <param name="OperationId">Optional OpenAPI operation identifier.</param>
    /// <param name="Parameters">Ordered operation parameters.</param>
    /// <param name="RequestBody">Optional request body metadata.</param>
    /// <param name="Responses">Sorted response descriptors.</param>
    private sealed record OpenApiOperationDoc(
        string Method,
        string Path,
        List<string> Tags,
        string? Summary,
        string? OperationId,
        List<OpenApiParameterDoc> Parameters,
        OpenApiRequestBodyDoc? RequestBody,
        List<OpenApiResponseDoc> Responses);

    /// <summary>
    /// Describes a parameter on an OpenAPI operation.
    /// </summary>
    /// <param name="Name">Parameter name.</param>
    /// <param name="Location">Parameter location (<c>path</c>, <c>query</c>, <c>header</c>, or <c>cookie</c>).</param>
    /// <param name="Required">Whether the parameter is required.</param>
    /// <param name="SchemaType">Human-readable schema type description.</param>
    /// <param name="Description">Optional parameter description.</param>
    private sealed record OpenApiParameterDoc(
        string Name,
        string Location,
        bool Required,
        string SchemaType,
        string? Description);

    /// <summary>
    /// Describes a request body on an OpenAPI operation.
    /// </summary>
    /// <param name="Required">Whether a request body is required.</param>
    /// <param name="Description">Optional request body description.</param>
    /// <param name="ContentTypes">Sorted media types and their schema types.</param>
    private sealed record OpenApiRequestBodyDoc(
        bool Required,
        string? Description,
        List<OpenApiContentTypeDoc> ContentTypes);

    /// <summary>
    /// Describes a media type entry inside an OpenAPI request body.
    /// </summary>
    /// <param name="MediaType">MIME content type name.</param>
    /// <param name="SchemaType">Human-readable schema type description.</param>
    private sealed record OpenApiContentTypeDoc(string MediaType, string SchemaType);

    /// <summary>
    /// Describes a response entry on an OpenAPI operation.
    /// </summary>
    /// <param name="StatusCode">HTTP status code or <c>default</c>.</param>
    /// <param name="Description">Optional response description.</param>
    /// <param name="ContentTypes">Sorted media types returned by the response.</param>
    private sealed record OpenApiResponseDoc(
        string StatusCode,
        string? Description,
        List<string> ContentTypes);

    /// <summary>
    /// Describes a component schema entry parsed from <c>openapi.json</c>.
    /// </summary>
    /// <param name="Name">Schema component name.</param>
    /// <param name="Type">Human-readable schema type description.</param>
    /// <param name="Description">Optional schema description.</param>
    private sealed record OpenApiSchemaDoc(string Name, string Type, string? Description);

    /// <summary>
    /// Describes a parsed daemon CLI flag entry.
    /// </summary>
    /// <param name="Flag">Flag syntax.</param>
    /// <param name="ValueShape">Accepted value shape.</param>
    /// <param name="Description">Concise description.</param>
    private sealed record CliFlagDoc(string Flag, string ValueShape, string Description);

    /// <summary>
    /// Describes a daemon IPC command entry.
    /// </summary>
    /// <param name="Usage">Command usage syntax.</param>
    /// <param name="Description">Concise description.</param>
    private sealed record IpcCommandDoc(string Usage, string Description);

    /// <summary>
    /// JSON envelope for <c>tags-catalog.json</c>.
    /// </summary>
    /// <param name="SchemaVersion">Catalog schema version.</param>
    /// <param name="Tags">Sorted tag entries.</param>
    private sealed record TagsCatalogEnvelope(int SchemaVersion, IReadOnlyList<TagDocEntry> Tags);

    /// <summary>
    /// Documentation record for a template tag handler.
    /// </summary>
    /// <param name="TagName">Case-insensitive tag name.</param>
    /// <param name="PlatformId">Optional lowercase platform identifier.</param>
    /// <param name="Syntax">Copyable curly-brace syntax.</param>
    /// <param name="HandlerType">Full CLR handler type name.</param>
    /// <param name="Description">XMLDoc summary description.</param>
    /// <param name="Examples">Ordered usage examples extracted from XMLDoc <c>&lt;example&gt;</c> blocks.</param>
    private sealed record TagDocEntry(
        string TagName,
        string? PlatformId,
        string Syntax,
        string HandlerType,
        string Description,
        IReadOnlyList<string> Examples);

    /// <summary>
    /// JSON catalog for <c>action-blocks.json</c>.
    /// </summary>
    /// <param name="SchemaVersion">Catalog schema version.</param>
    /// <param name="Actions">Sorted action entries.</param>
    /// <param name="Triggers">Sorted trigger entries.</param>
    /// <param name="Predicates">Sorted predicate entries.</param>
    private sealed record ActionBlocksDocCatalog(
        int SchemaVersion,
        IReadOnlyList<ActionDocEntry> Actions,
        IReadOnlyList<TriggerDocEntry> Triggers,
        IReadOnlyList<PredicateDocEntry> Predicates);

    /// <summary>
    /// Documentation record for an Action Block action handler.
    /// </summary>
    /// <param name="ActionId">Unique action identifier.</param>
    /// <param name="PlatformId">Owning platform identifier.</param>
    /// <param name="DisplayName">Human-readable display name.</param>
    /// <param name="CategoryPath">Category path segments.</param>
    /// <param name="RequiredPermissionKey">Optional permission key.</param>
    /// <param name="DefaultOutputVariableName">Optional default output variable name.</param>
    /// <param name="Parameters">Ordered action parameter schemas.</param>
    private sealed record ActionDocEntry(
        string ActionId,
        string PlatformId,
        string DisplayName,
        IReadOnlyList<string> CategoryPath,
        string RequiredPermissionKey,
        string? DefaultOutputVariableName,
        IReadOnlyList<ActionParameterDocEntry> Parameters);

    /// <summary>
    /// Documentation record for an action parameter schema.
    /// </summary>
    /// <param name="Key">Parameter key.</param>
    /// <param name="Label">Display label.</param>
    /// <param name="Kind">Input kind name.</param>
    /// <param name="IsRequired">Whether the parameter is required.</param>
    /// <param name="DefaultValue">Optional default value.</param>
    /// <param name="AllowedValues">Optional allowed values.</param>
    private sealed record ActionParameterDocEntry(
        string Key,
        string Label,
        string Kind,
        bool IsRequired,
        string? DefaultValue,
        IReadOnlyList<string>? AllowedValues);

    /// <summary>
    /// Documentation record for an Action Block trigger descriptor.
    /// </summary>
    /// <param name="TriggerId">Unique trigger identifier.</param>
    /// <param name="PlatformId">Owning platform identifier.</param>
    /// <param name="DisplayName">Human-readable display name.</param>
    /// <param name="Description">Trigger description.</param>
    /// <param name="CategoryPath">Category path segments.</param>
    /// <param name="SupportsSchedule">Whether interval/cron scheduling is supported.</param>
    /// <param name="OutputParameters">Ordered emitted output parameters.</param>
    private sealed record TriggerDocEntry(
        string TriggerId,
        string PlatformId,
        string DisplayName,
        string Description,
        IReadOnlyList<string> CategoryPath,
        bool SupportsSchedule,
        IReadOnlyList<TriggerOutputDocEntry> OutputParameters);

    /// <summary>
    /// Documentation record for a trigger output parameter.
    /// </summary>
    /// <param name="Name">Variable name.</param>
    /// <param name="Label">Display label.</param>
    /// <param name="Kind">Input kind name.</param>
    private sealed record TriggerOutputDocEntry(string Name, string Label, string Kind);

    /// <summary>
    /// Documentation record for an Action Block predicate descriptor.
    /// </summary>
    /// <param name="Key">Unique dot-path key.</param>
    /// <param name="Label">Display label.</param>
    /// <param name="CategoryPath">Category path segments.</param>
    /// <param name="ValueKind">Value input kind name.</param>
    /// <param name="Description">Optional description.</param>
    /// <param name="SupportsKeyArgument">Whether a colon-delimited argument suffix is supported.</param>
    /// <param name="ArgumentPlaceholder">Optional argument placeholder text.</param>
    /// <param name="AllowedValues">Optional fixed allowed values.</param>
    private sealed record PredicateDocEntry(
        string Key,
        string Label,
        IReadOnlyList<string> CategoryPath,
        string ValueKind,
        string? Description,
        bool SupportsKeyArgument,
        string? ArgumentPlaceholder,
        IReadOnlyList<string>? AllowedValues);

    /// <summary>
    /// JSON envelope for <c>permissions-catalog.json</c>.
    /// </summary>
    /// <param name="SchemaVersion">Catalog schema version.</param>
    /// <param name="Permissions">Sorted permission entries.</param>
    private sealed record PermissionsCatalogEnvelope(int SchemaVersion, IReadOnlyList<PermissionDocEntry> Permissions);

    /// <summary>
    /// Documentation record for a permission descriptor.
    /// </summary>
    /// <param name="Key">Unique permission key.</param>
    /// <param name="Category">Category name.</param>
    /// <param name="DisplayName">Human-readable display name.</param>
    /// <param name="Description">Permission description.</param>
    /// <param name="IsGloballyGated">Whether gated at Tier 1.</param>
    /// <param name="IsDangerousGlobalFeature">Whether restricted global feature.</param>
    /// <param name="DefaultAllowedDesignations">Sorted default allowed designations.</param>
    /// <param name="DefaultState">Default evaluation state name.</param>
    private sealed record PermissionDocEntry(
        string Key,
        string Category,
        string DisplayName,
        string Description,
        bool IsGloballyGated,
        bool IsDangerousGlobalFeature,
        string DefaultAllowedDesignations,
        string DefaultState);

    /// <summary>
    /// Documentation record for a built-in chat command.
    /// </summary>
    /// <param name="CommandId">Canonical command identifier.</param>
    /// <param name="DefaultSubCommandTrigger">Default <c>!bot</c> sub-command trigger.</param>
    /// <param name="SubCommandTriggers">All sub-command triggers and aliases.</param>
    /// <param name="OptionalTopLevelTriggers">Optional top-level triggers.</param>
    /// <param name="AllowCustomOverride">Whether custom commands can override top-level invocations.</param>
    /// <param name="RequiredPermissionKey">Optional permission key.</param>
    /// <param name="GlobalCooldownSeconds">Effective global cooldown in seconds.</param>
    /// <param name="UserCooldownSeconds">Effective per-user cooldown in seconds.</param>
    /// <param name="Description">Command description.</param>
    private sealed record BuiltInCommandDocEntry(
        string CommandId,
        string DefaultSubCommandTrigger,
        IReadOnlyList<string> SubCommandTriggers,
        IReadOnlyList<string> OptionalTopLevelTriggers,
        bool AllowCustomOverride,
        string? RequiredPermissionKey,
        int GlobalCooldownSeconds,
        int UserCooldownSeconds,
        string Description);

    /// <summary>
    /// Parsed XMLDoc entry for a type, property, or method.
    /// </summary>
    /// <param name="Summary">Normalized summary text.</param>
    /// <param name="Returns">Normalized returns text.</param>
    /// <param name="Parameters">Normalized parameter descriptions keyed by parameter name.</param>
    /// <param name="Examples">Normalized usage examples extracted from <c>&lt;example&gt;</c> elements.</param>
    private sealed record XmlDocEntry(
        string? Summary,
        string? Returns,
        IReadOnlyDictionary<string, string> Parameters,
        IReadOnlyList<string> Examples);

    /// <summary>
    /// Loads XMLDoc summaries from sibling <c>StreamActions.*.xml</c> files in <see cref="AppContext.BaseDirectory"/>.
    /// </summary>
    private sealed class XmlDocCatalog
    {
        /// <summary>
        /// Parsed XMLDoc entries keyed by member doc ID.
        /// </summary>
        private readonly Dictionary<string, XmlDocEntry> _entries;

        /// <summary>
        /// Initializes a new instance of the <see cref="XmlDocCatalog"/> class.
        /// </summary>
        /// <param name="entries">Parsed XMLDoc entries.</param>
        private XmlDocCatalog(Dictionary<string, XmlDocEntry> entries) => this._entries = entries;

        /// <summary>
        /// Loads all sibling <c>StreamActions.*.xml</c> documentation files from <see cref="AppContext.BaseDirectory"/>.
        /// </summary>
        /// <returns>The populated <see cref="XmlDocCatalog"/>.</returns>
        public static XmlDocCatalog LoadFromBaseDirectory()
        {
            Dictionary<string, XmlDocEntry> entries = new(StringComparer.Ordinal);
            if (!Directory.Exists(AppContext.BaseDirectory))
            {
                return new XmlDocCatalog(entries);
            }

            string[] xmlFiles = Directory.GetFiles(AppContext.BaseDirectory, "StreamActions.*.xml");
            Array.Sort(xmlFiles, StringComparer.OrdinalIgnoreCase);

            foreach (string xmlFile in xmlFiles)
            {
                try
                {
                    XDocument document = XDocument.Load(xmlFile);
                    foreach (XElement member in document.Descendants("member"))
                    {
                        string? name = member.Attribute("name")?.Value;
                        if (string.IsNullOrWhiteSpace(name))
                        {
                            continue;
                        }

                        string? summary = NormalizeXmlElementText(member.Element("summary"));
                        string? returns = NormalizeXmlElementText(member.Element("returns"));
                        Dictionary<string, string> parameters = new(StringComparer.Ordinal);
                        foreach (XElement paramElement in member.Elements("param"))
                        {
                            string? paramName = paramElement.Attribute("name")?.Value;
                            string? paramText = NormalizeXmlElementText(paramElement);
                            if (!string.IsNullOrWhiteSpace(paramName) && !string.IsNullOrWhiteSpace(paramText))
                            {
                                parameters[paramName] = paramText;
                            }
                        }

                        IReadOnlyList<string> examples = ExtractExamples(member);

                        entries[name] = new XmlDocEntry(summary, returns, parameters, examples);
                    }
                }
                catch (XmlException)
                {
                }
                catch (IOException)
                {
                }
            }

            return new XmlDocCatalog(entries);
        }

        /// <summary>
        /// Gets the XMLDoc summary for a CLR type.
        /// </summary>
        /// <param name="type">Target type.</param>
        /// <returns>Normalized summary text or <see langword="null"/>.</returns>
        public string? GetTypeSummary(Type type) =>
            this._entries.TryGetValue($"T:{NormalizeTypeName(type)}", out XmlDocEntry? entry) ? entry.Summary : null;

        /// <summary>
        /// Gets the XMLDoc usage examples for a CLR type.
        /// </summary>
        /// <param name="type">Target type.</param>
        /// <returns>Ordered usage example lines, or an empty list when none are present.</returns>
        public IReadOnlyList<string> GetTypeExamples(Type type) =>
            this._entries.TryGetValue($"T:{NormalizeTypeName(type)}", out XmlDocEntry? entry) ? entry.Examples : [];

        /// <summary>
        /// Gets the XMLDoc summary for a CLR property.
        /// </summary>
        /// <param name="property">Target property.</param>
        /// <returns>Normalized summary text or <see langword="null"/>.</returns>
        public string? GetPropertySummary(PropertyInfo property)
        {
            if (property.DeclaringType is null)
            {
                return null;
            }

            string id = $"P:{NormalizeTypeName(property.DeclaringType)}.{property.Name}";
            return this._entries.TryGetValue(id, out XmlDocEntry? entry) ? entry.Summary : null;
        }

        /// <summary>
        /// Gets the XMLDoc entry for a CLR method.
        /// </summary>
        /// <param name="method">Target method.</param>
        /// <returns>The parsed <see cref="XmlDocEntry"/> or <see langword="null"/>.</returns>
        public XmlDocEntry? GetMethodDoc(MethodInfo method)
        {
            if (method.DeclaringType is null)
            {
                return null;
            }

            string prefix = $"M:{NormalizeTypeName(method.DeclaringType)}.{method.Name}";
            ParameterInfo[] parameters = method.GetParameters();
            if (parameters.Length == 0)
            {
                return this._entries.GetValueOrDefault(prefix);
            }

            string paramList = string.Join(',', parameters.Select(FormatXmlDocParameterType));
            string exactId = $"{prefix}({paramList})";
            if (this._entries.TryGetValue(exactId, out XmlDocEntry? exact))
            {
                return exact;
            }

            string? fallbackKey = this._entries.Keys
                .Where(k => k.StartsWith(prefix + "(", StringComparison.Ordinal))
                .OrderBy(static k => k, StringComparer.Ordinal)
                .FirstOrDefault();
            return fallbackKey is not null ? this._entries[fallbackKey] : null;
        }

        /// <summary>
        /// Formats a parameter type name matching C# XMLDoc member ID syntax.
        /// </summary>
        /// <param name="parameter">Target parameter.</param>
        /// <returns>Formatted parameter type string.</returns>
        private static string FormatXmlDocParameterType(ParameterInfo parameter)
        {
            Type type = parameter.ParameterType;
            return type.IsByRef && type.GetElementType() is Type refElement
                ? $"{FormatTypeForXmlDoc(refElement)}@"
                : FormatTypeForXmlDoc(type);
        }

        /// <summary>
        /// Recursively formats a CLR type for XMLDoc member ID lookup.
        /// </summary>
        /// <param name="type">CLR type.</param>
        /// <returns>XMLDoc-formatted type identifier.</returns>
        private static string FormatTypeForXmlDoc(Type type)
        {
            if (type.IsGenericType)
            {
                Type definition = type.GetGenericTypeDefinition();
                string baseName = (definition.FullName ?? definition.Name).Replace('+', '.');
                int backtick = baseName.IndexOf('`', StringComparison.Ordinal);
                if (backtick >= 0)
                {
                    baseName = baseName[..backtick];
                }

                string args = string.Join(',', type.GetGenericArguments().Select(FormatTypeForXmlDoc));
                return $"{baseName}{{{args}}}";
            }

            return type.IsArray && type.GetElementType() is Type elementType
                ? $"{FormatTypeForXmlDoc(elementType)}[]"
                : NormalizeTypeName(type);
        }

        /// <summary>
        /// Flattens an XMLDoc element into clean plain text while preserving inline code and <c>see</c> names.
        /// </summary>
        /// <param name="element">Source XML element.</param>
        /// <returns>Normalized text, or <see langword="null"/> if empty.</returns>
        private static string? NormalizeXmlElementText(XElement? element)
        {
            if (element is null)
            {
                return null;
            }

            StringBuilder sb = new();
            AppendNodeText(sb, element);
            string raw = NormalizeAsciiQuotes(sb.ToString())
                .Replace("\r\n", " ", StringComparison.Ordinal)
                .Replace('\n', ' ')
                .Replace('\r', ' ');

            string[] parts = raw.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return parts.Length == 0 ? null : string.Join(' ', parts);
        }

        /// <summary>
        /// Extracts deduplicated usage example lines from all <c>&lt;example&gt;</c> elements on a documentation member.
        /// </summary>
        /// <param name="member">The XMLDoc <c>&lt;member&gt;</c> element.</param>
        /// <returns>Ordered, deduplicated usage example strings.</returns>
        private static List<string> ExtractExamples(XElement member)
        {
            List<string> examples = [];
            HashSet<string> seen = new(StringComparer.Ordinal);
            foreach (XElement exampleElement in member.Elements("example"))
            {
                bool hasCodeElement = false;
                foreach (XElement codeElement in exampleElement.Descendants("code"))
                {
                    hasCodeElement = true;
                    AddNormalizedExampleLines(codeElement.Value, examples, seen);
                }

                if (hasCodeElement)
                {
                    continue;
                }

                int countBeforeInlineCode = examples.Count;
                foreach (XElement inlineCodeElement in exampleElement.Descendants("c"))
                {
                    AddNormalizedExampleLines(inlineCodeElement.Value, examples, seen);
                }

                if (examples.Count == countBeforeInlineCode)
                {
                    string? normalized = NormalizeXmlElementText(exampleElement);
                    if (!string.IsNullOrWhiteSpace(normalized) && seen.Add(normalized))
                    {
                        examples.Add(normalized);
                    }
                }
            }

            return examples;
        }

        /// <summary>
        /// Splits an XMLDoc code block into trimmed, non-empty, ASCII-normalized lines and appends unique entries.
        /// </summary>
        /// <param name="rawValue">Decoded text value from a <c>&lt;code&gt;</c> or <c>&lt;c&gt;</c> element.</param>
        /// <param name="destination">Ordered destination collection.</param>
        /// <param name="seen">Deduplication set preserving declaration order.</param>
        private static void AddNormalizedExampleLines(
            string rawValue,
            List<string> destination,
            HashSet<string> seen)
        {
            string normalized = NormalizeAsciiQuotes(rawValue)
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace('\r', '\n');
            foreach (string line in normalized.Split('\n'))
            {
                string trimmed = line.Trim();
                if (!string.IsNullOrWhiteSpace(trimmed) && seen.Add(trimmed))
                {
                    destination.Add(trimmed);
                }
            }
        }

        /// <summary>
        /// Replaces curly apostrophes and quotation marks with ASCII equivalents.
        /// </summary>
        /// <param name="value">Input text.</param>
        /// <returns>Text with ASCII apostrophes and double quotes.</returns>
        private static string NormalizeAsciiQuotes(string value) =>
            value.Replace('\u2018', '\'')
                .Replace('\u2019', '\'')
                .Replace('\u201C', '"')
                .Replace('\u201D', '"');

        /// <summary>
        /// Appends readable text from an XML node tree into <paramref name="sb"/>.
        /// </summary>
        /// <param name="sb">Destination buffer.</param>
        /// <param name="node">Current XML node.</param>
        private static void AppendNodeText(StringBuilder sb, XNode node)
        {
            if (node is XText text)
            {
                _ = sb.Append(text.Value);
                return;
            }

            if (node is not XElement element)
            {
                return;
            }

            string localName = element.Name.LocalName;
            if (string.Equals(localName, "see", StringComparison.OrdinalIgnoreCase))
            {
                string? langword = element.Attribute("langword")?.Value;
                if (!string.IsNullOrWhiteSpace(langword))
                {
                    _ = sb.Append(langword);
                    return;
                }

                string? cref = element.Attribute("cref")?.Value;
                if (!string.IsNullOrWhiteSpace(cref))
                {
                    int colon = cref.IndexOf(':', StringComparison.Ordinal);
                    string target = colon >= 0 ? cref[(colon + 1)..] : cref;
                    _ = sb.Append(ShortTypeName(target));
                    return;
                }
            }
            else if (string.Equals(localName, "paramref", StringComparison.OrdinalIgnoreCase)
                || string.Equals(localName, "typeparamref", StringComparison.OrdinalIgnoreCase))
            {
                string? name = element.Attribute("name")?.Value;
                if (!string.IsNullOrWhiteSpace(name))
                {
                    _ = sb.Append(name);
                    return;
                }
            }
            else if (string.Equals(localName, "c", StringComparison.OrdinalIgnoreCase))
            {
                _ = sb.Append('`').Append(element.Value).Append('`');
                return;
            }

            foreach (XNode child in element.Nodes())
            {
                AppendNodeText(sb, child);
            }
        }
    }
}
