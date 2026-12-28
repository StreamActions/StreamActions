# AGENTS.md
This file contains instructions for Generative AI Agents

## Where instructions live
- This file only describes the solution topology. Detailed rules live in `.agents/rules/`, and multi-step workflows live in `.agents/skills/`
- Antigravity loads these automatically. Other agents must read them manually:
	- Always: `.agents/rules/00-global-discipline.md` and `.agents/rules/05-sandbox-execution.md`
	- When creating or editing `.cs`, `.razor`, `.csproj`, `.sln`, `.slnx`, `Directory.Build.props`, `Directory.Packages.props`, or `.editorconfig`: `.agents/rules/10-csharp-dotnet.md`, then follow `.agents/skills/dotnet-build-verify/SKILL.md` to verify
	- When creating or editing `.py`, `pyproject.toml`, or `uv.lock`: `.agents/rules/20-python-uv.md`
- Folder-level `AGENTS.md` files contain domain-specific invariants. How to resolve them is defined in `.agents/rules/00-global-discipline.md`

## Solution topology
- Visual Studio 2026 solution: `StreamActions.sln`. The Python utilities are Visual Studio Python projects (`.pyproj`)
- Centralized configuration lives at the repository root. Never duplicate these settings in individual projects:
	- `.editorconfig`: code style and analyzer severities
	- `Directory.Build.props`: `AnalysisLevel` and `AnalysisLevelStyle` (`latest-all`), `EnforceCodeStyleInBuild`, `GenerateDocumentationFile`, `AccelerateBuildsInVisualStudio`
	- `Directory.Packages.props`: Central Package Management (`ManagePackageVersionsCentrally`). Every NuGet version is declared here
	- `StreamActions.sln.licenseheader`: license header templates per file extension

## C# projects
| Project | Role |
| :-- | :-- |
| `StreamActions.Common` | Shared utilities (`Util.BuildUri`, JSON converters, `NameValueCollection` extensions, exceptions, `DocParserAttribute`) |
| `StreamActions.Abstractions` | Pure plugin/platform/store/sharding SDK contracts across 12 functional-area subnamespaces (`Plugins`, `Events`, `Platforms`, `Messaging`, `Commands`, `Templates`, `Actions`, `Permissions`, `Storage`, `Localization`, `Security`, `Overlays`) with `EnablePackageValidation` and `PublicApiAnalyzers` (zero EF Core, ASP.NET Core, or `StreamActions.Core` dependencies) |
| `StreamActions.Web.Abstractions` | Flat pure web/UI plugin contracts (`IPlatformUiModule`, `UiNavCategory`, `UiNavItem`, `UiDashboardWidgetDescriptor`, `IWorkspaceSearchProvider`, `IPluginEndpointMapper`, `IPanelWorkspaceContext`) referencing only `StreamActions.Abstractions` |
| `StreamActions.Twitch` | Pure Twitch Helix API, EventSub, and OAuth client library |
| `StreamActions.YouTube` | Pure YouTube Live Streaming, Data API v3, OAuth, and gRPC `LiveChatMessages.StreamList` client library |
| `StreamActions.Discord` | Pure Discord v10 REST, Interactions, OAuth2, Webhook, and sharded Gateway WebSocket client library |
| `StreamActions.Integrations` | Pure external integrations client library for tips, memberships, commerce, wishlists, charity, and social media (Streamlabs, StreamElements, Ko-fi, TipeeeStream, Patreon, Buy Me a Coffee, Fourthwall, Throne, Tiltify, DonorDrive, JustGiving, Streamlabs Charity, Mastodon, Bluesky, and Threads) |
| `StreamActions.Core` | Domain entities (`Entities/<Area>`), host/panel-internal stores, permissions/auth/localization/AST/Action Block engines, `BootstrapOptions`, `SecretRedactor`, bounded `InMemoryEventBus`, and `PluginManager` organized by functional area (zero DB/ASP.NET Core dependencies) |
| `StreamActions.Database` | EF Core 10 persistence (`StreamActionsDbContext`, `IDbContextFactory`, mirrored `Configurations/<Area>/`, SQLite/PostgreSQL/MySQL/MariaDB/SQL Server providers, Data Protection encryption, `HybridCache`, `IWorkspaceKeyValueStore`, hot backups, `.sabackup` archives) |
| `StreamActions.Scripting` | Sandboxed ClearScript V8 per-script isolate runtime, `$` root namespace bridge, and workspace VFS script execution |
| `StreamActions.Web` | ASP.NET Core & Blazor Server 10 shell, strongly-typed SignalR hubs, `/_content/<PluginAssembly>/` read-only static asset mounting, `IPluginEndpointMapper` routing, and `/healthz` / `/readyz` health endpoints |
| `StreamActions.Twitch.UI` | First-party Twitch plugin RCL implementing `IPluginStartup`, `IPlugin`, `IPlatformUiModule`, OAuth provider, `{tag}` handlers, Action Block handlers, and responsive Blazor pages for EventSub, Channel Points, Redemptions, Predictions, Polls, and the dashboard status widget on `StreamActions.Abstractions` and `StreamActions.Web.Abstractions` |
| `StreamActions.YouTube.UI` | First-party YouTube Live plugin RCL implementing `IPluginStartup`, `IPlugin`, `IPlatformUiModule`, OAuth provider, `{tag}` handlers, Action Block handlers, gRPC live chat transport, VOD chapter markers, quota budget accounting, and responsive Blazor pages on `StreamActions.Abstractions` and `StreamActions.Web.Abstractions` |
| `StreamActions.Discord.UI` | First-party dual-mode Discord plugin RCL implementing `IPluginStartup`, `IPlugin`, `IPlatformUiModule`, OAuth2/guild-picker onboarding, `DiscordOutboundChatInterceptor`, slash command sync, role panels, moderation/AutoMod/audit log, bounded message cache, role sync, live announcements, content feed poster, filtered chat relay, and responsive Blazor pages on `StreamActions.Abstractions` and `StreamActions.Web.Abstractions` |
| `StreamActions.Integrations.UI` | First-party external integrations plugin RCL implementing `IPluginStartup`, modular per-provider `IPlugin` toggles, `IPlatformUiModule`, bounded constant-time `IPluginEndpointMapper` webhook ingress, `WorkspaceTipProvider` (`ITipProvider`), charity/merch/wishlist/social `{tag}` handlers, shared social posting/polling/repost-reward services, social Action Block handlers, and responsive Blazor pages and diagnostics widget on `StreamActions.Abstractions` and `StreamActions.Web.Abstractions` |
| `StreamActions.Daemon` | Host composition root (`Program.cs`), unified `IPluginStartup` discovery, startup-loaded isolated `PluginLoadContext` external plugins, distributed `Source`/`Sink`/`Web`/`Hub` modes, `PluginLifecycleHostedService`, `IPluginDbContextConfigurator` migrations, pre-DB Sentry bootstrap, Windows Service / `systemd`, 3-phase graceful shutdown, CLI & local IPC, `Dockerfile`, and RID publish profiles |
| `StreamActions.PluginCli` | Cross-platform `dotnet tool` (`streamactions-plugin keygen\|pack\|sign\|verify\|repo-index`) sharing `.saplugin` manifest, archive validation, and PQC-first (`CompositeMLDsa`/`ML-DSA` + `ECDSA`/`RSA-PSS` fallback) signing/verification with `StreamActions.Core` |
| `StreamActions.Common.Tests`, `StreamActions.Twitch.Tests`, `StreamActions.YouTube.Tests`, `StreamActions.Discord.Tests`, `StreamActions.Integrations.Tests`, `StreamActions.Core.Tests`, `StreamActions.Database.Tests`, `StreamActions.Scripting.Tests`, `StreamActions.Twitch.UI.Tests`, `StreamActions.YouTube.UI.Tests`, `StreamActions.Discord.UI.Tests`, `StreamActions.Integrations.UI.Tests`, `StreamActions.Web.Tests`, `StreamActions.Daemon.Tests`, `StreamActions.PluginCli.Tests`, `StreamActions.Web.E2E.Tests` | xUnit v3 + FluentAssertions test projects (with Playwright across Chromium, Firefox, and WebKit via `PLAYWRIGHT_BROWSER` + Deque AxeCore WCAG 2.2 AA in `StreamActions.Web.E2E.Tests`) |

- The project name is the root namespace and the project folder name. Sub-folders map to sub-namespaces
- Projects may contain `Usings.cs` (project-wide `global using` directives) and `GlobalSuppressions.cs` (assembly-level `SuppressMessage` attributes)
- All projects target `net10.0` and must stay forward-compatible with .NET 11 and later
- Each test project is named `<Project>.Tests` and is granted `InternalsVisibleTo` by the project under test

## Python tooling (uv)
- Each Python folder is an independent `uv` project with its own `pyproject.toml` and `uv.lock` (Python >= 3.13)
- `/DocParser`: Platform documentation parsers (`BaseParser.py` is 100% website-agnostic; platform parsers live in `DocParser/parsers/<platform>/`, e.g., `DocParser/parsers/twitch/`, `DocParser/parsers/youtube/`, and `DocParser/parsers/discord/`). `DocParserFinder.py` discovers `[DocParser(...)]` attributes in `.cs` files, and `.github/workflows/update-issues.yml` runs the matching parser in `DocParser/parsers/` to keep tracking issues up to date
- `/TldRegexUpdater`: generates the TLD portion of the chat link-detection regex from the IANA TLD list
- `/DependencyUpdater`: per-ecosystem dependency updater modules (`.NET`, `Python/uv`, `Docker`, `GitHub Actions`) used by `.github/workflows/update-dependencies.yml`

## CI
- `.github/workflows/ci.yml`: `push` on `main`, `pull_request`, and `workflow_dispatch` running `dotnet test` on .NET 10 with timezone (`UTC` in `test`, plus `America/New_York`, `Europe/London`, `Asia/Tokyo` in `altconditiontest`) and path-gated alternate-OS (`Windows`, `macOS` on .NET/build/CI changes) matrices, plus `ui-e2e` on `Ubuntu` and `Windows` × (`chromium`, `firefox`, `webkit`) with `macos-latest` UI E2E via `workflow_dispatch` only
- `.github/workflows/codeql-analysis.yml`: CodeQL
- `.github/workflows/update-dependencies.yml`: scheduled and `workflow_dispatch` dependency updater across `.NET`, `Python/uv`, `Docker`, and `GitHub Actions` (Dependabot handles security updates only)
- `.github/workflows/update-issues.yml`: scheduled DocParser diff and issue updater (uses `uv`)