# StreamActions

[![CI](https://github.com/StreamActions/StreamActions/actions/workflows/ci.yml/badge.svg)](https://github.com/StreamActions/StreamActions/actions/workflows/ci.yml)
[![CodeQL](https://github.com/StreamActions/StreamActions/actions/workflows/codeql-analysis.yml/badge.svg)](https://github.com/StreamActions/StreamActions/actions/workflows/codeql-analysis.yml)
[![GHCR](https://img.shields.io/badge/GHCR-ghcr.io%2Fstreamactions%2Fstreamactions-blue)](https://github.com/StreamActions/StreamActions/pkgs/container/streamactions)
[![NuGet Packages](https://img.shields.io/badge/NuGet-GitHub%20Packages-blue?logo=github)](https://github.com/orgs/StreamActions/packages?ecosystem=nuget)
[![License: AGPL-3.0-or-later](https://img.shields.io/badge/License-AGPL--3.0--or--later-blue.svg)](LICENSE)

StreamActions is a cross-platform, self-hosted stream automation and chat bot suite built on **.NET 10** and **Blazor Server 10**. It unifies live chat, events, moderation, overlays, and community automation across **Twitch**, **YouTube Live**, **Discord**, and external tip, membership, commerce, wishlist, charity, and social media integrations.

- **Documentation:** [streamactions.github.io](https://streamactions.github.io)
- **Community Discord:** [discord.gg/awAuH8W](https://discord.gg/awAuH8W)
- **Contributing:** [CONTRIBUTING.md](CONTRIBUTING.md)
- **Security Policy:** [SECURITY.md](SECURITY.md)

## Architecture Highlights

- **Multi-Platform Core:** First-party plugin libraries and Razor Class Libraries (RCLs) for Twitch (Helix, EventSub, and OAuth), YouTube Live (Live Streaming, Data API v3, OAuth, and gRPC live chat), Discord (REST v10, Interactions, OAuth2, Webhooks, and sharded Gateway), and external integrations (Streamlabs, StreamElements, Ko-fi, TipeeeStream, Patreon, Buy Me a Coffee, Fourthwall, Throne, Tiltify, DonorDrive, JustGiving, Streamlabs Charity, Mastodon, Bluesky, and Threads).
- **Three-Tier Customization:**
  1. **`{tag}` AST Templates:** Deterministic template parsing and evaluation for responses, commands, and overlays.
  2. **Action Blocks:** Structured, composable automation pipelines without writing code.
  3. **Sandboxed ClearScript V8:** Per-script V8 isolates with memory governance, reflection restrictions, and host-level disable controls for custom JavaScript automations.
- **Responsive Web Panel & Stream Overlays Studio:** ASP.NET Core and Blazor Server 10 shell with strongly typed SignalR hubs, read-only plugin static asset mounting under `/_content/<PluginAssembly>/`, pluggable `IPluginEndpointMapper` routes, `/healthz` and `/readyz` health endpoints, and Playwright plus AxeCore WCAG 2.2 AA end-to-end verification.
- **Signed Plugin SDK & Distributed Sharding:** Pure `StreamActions.Abstractions` and `StreamActions.Web.Abstractions` contracts with API compatibility validation (`PublicApiAnalyzers`), `.saplugin` packages signed post-quantum-first (`CompositeMLDsa` / `ML-DSA` with `ECDSA` / `RSA-PSS` fallback), startup-loaded isolated `PluginLoadContext` hosting, and distributed `Source`, `Sink`, `Web`, and `Hub` node modes.
- **Flexible Persistence:** EF Core 10 (`StreamActions.Database`) supporting SQLite, PostgreSQL, MySQL 8.4, MariaDB 11.8, and SQL Server with Data Protection encryption, `HybridCache`, hot backups, and `.sabackup` archives.

## Quick Start

### Docker

Run the published container image from GitHub Container Registry (`ghcr.io/streamactions/streamactions`) with persistent volumes for configuration, data, and logs:

```bash
docker run -d \
  --name streamactions \
  -p 8080:8080 \
  -v streamactions-config:/etc/streamactions \
  -v streamactions-data:/var/lib/streamactions \
  -v streamactions-logs:/var/log/streamactions \
  ghcr.io/streamactions/streamactions:latest
```

To build locally from source using `StreamActions.Daemon/Dockerfile` (which targets the chiseled `mcr.microsoft.com/dotnet/aspnet:10.0-resolute-chiseled-extra` runtime image with the built-in `--healthcheck` probe):

```bash
docker build -f StreamActions.Daemon/Dockerfile -t streamactions:local .
```

The container exposes port `8080`, configures Linux FHS directories under `/etc/streamactions`, `/var/lib/streamactions`, and `/var/log/streamactions`, and provides a `/healthz` health check endpoint.

### CLI & Running from Source

Prerequisites: **.NET 10.0 SDK**, **Git**, and (optionally) **Python 3.13+ with `uv`** and **Node.js LTS** for repository utility scripts and tests.

```bash
dotnet restore StreamActions.sln
dotnet tool restore
dotnet run --project StreamActions.Daemon -- \
  --config-dir=./config \
  --data-dir=./data \
  --log-dir=./logs \
  --plugins-dir=./data/plugins \
  --backup-dir=./data/backups
```

Common `StreamActions.Daemon` flags include:

- `--no-web` — run headless without starting the Blazor web panel.
- `--mode=<mode>` — select node mode for single-node or distributed deployments (`Source`, `Sink`, `Web`, or `Hub`).
- `--disable-external-plugins[=true|false]` — host-level switch disabling external plugin loading.
- `--allow-unsigned-local-plugins[=true|false]` — allow unsigned local plugins when external plugins are enabled.
- `--plugin-signature-policy=<policy>` — set `.saplugin` verification policy (`PreferPqcWithFallback` or `RequirePqc`).
- `exec <command>` — send a command to a running daemon over local IPC.

For plugin authors, `StreamActions.PluginCli` provides the `streamactions-plugin` tool (`keygen`, `pack`, `sign`, `verify`, and `repo-index`):

```bash
dotnet run --project StreamActions.PluginCli -- verify --help
```

## Solution Topology

| Project | Role |
| :-- | :-- |
| `StreamActions.Common` | Shared utilities (`Util.BuildUri`, JSON converters, `NameValueCollection` extensions, exceptions, and `DocParserAttribute`). |
| `StreamActions.Abstractions` | Pure plugin, platform, store, and sharding SDK contracts across 12 subnamespaces with package validation and `PublicApiAnalyzers`. |
| `StreamActions.Web.Abstractions` | Flat pure web/UI plugin contracts referencing only `StreamActions.Abstractions`. |
| `StreamActions.Twitch` | Pure Twitch Helix API, EventSub, and OAuth client library. |
| `StreamActions.YouTube` | Pure YouTube Live Streaming, Data API v3, OAuth, and gRPC live chat client library. |
| `StreamActions.Discord` | Pure Discord v10 REST, Interactions, OAuth2, Webhook, and sharded Gateway WebSocket client library. |
| `StreamActions.Integrations` | Pure external integrations client library for tips, memberships, commerce, wishlists, charity, and social media. |
| `StreamActions.Core` | Domain entities, internal stores, permissions/auth/localization/AST/Action Block engines, `BootstrapOptions`, `SecretRedactor`, bounded `InMemoryEventBus`, and `PluginManager`. |
| `StreamActions.Database` | EF Core 10 persistence (`StreamActionsDbContext`), multi-provider support, Data Protection encryption, `HybridCache`, hot backups, and `.sabackup` archives. |
| `StreamActions.Scripting` | Sandboxed ClearScript V8 per-script isolate runtime, `$` root namespace bridge, and workspace VFS script execution. |
| `StreamActions.Web` | ASP.NET Core and Blazor Server 10 shell, strongly typed SignalR hubs, `/_content/<PluginAssembly>/` asset mounting, `IPluginEndpointMapper` routing, and health endpoints. |
| `StreamActions.Twitch.UI` | First-party Twitch plugin RCL implementing EventSub, Channel Points, Redemptions, Predictions, Polls, `{tag}` handlers, Action Blocks, and dashboard widgets. |
| `StreamActions.YouTube.UI` | First-party YouTube Live plugin RCL implementing gRPC live chat transport, VOD chapter markers, quota budget accounting, `{tag}` handlers, Action Blocks, and Blazor pages. |
| `StreamActions.Discord.UI` | First-party dual-mode Discord plugin RCL implementing OAuth2/guild picker, outbound chat interception, slash command sync, role panels, moderation/AutoMod, live announcements, and chat relay. |
| `StreamActions.Integrations.UI` | First-party external integrations plugin RCL implementing modular provider toggles, bounded constant-time webhook ingress, tip/charity/merch/wishlist/social handlers, and diagnostics widgets. |
| `StreamActions.Daemon` | Host composition root, plugin discovery and isolated loading, distributed node modes, migrations, Windows Service/`systemd` support, graceful shutdown, CLI/IPC, `Dockerfile`, and publish profiles. |
| `StreamActions.PluginCli` | Cross-platform `dotnet tool` (`streamactions-plugin`) sharing `.saplugin` manifest, archive validation, and PQC-first signing/verification with `StreamActions.Core`. |
| `*.Tests` | xUnit v3 + FluentAssertions test suites, plus Playwright + Deque AxeCore WCAG 2.2 AA E2E tests in `StreamActions.Web.E2E.Tests`. |

## Use of Generative AI

StreamActions uses Generative AI coding platforms and models during development — including, but not limited to, **Google Antigravity**, **GitHub Copilot**, **Gemini**, and **Claude**, as well as **Jules** (previously used during earlier development prior to its shutdown).

### Engineered, Not "Vibecoded"

StreamActions operates under an explicit **No Vibecoding / No AI Slop** policy:

- **Human Accountability ("You Publish It, You Own It"):** Every AI-assisted change must be understood, hand-reviewed, audited, and edited by a human contributor or maintainer before it is submitted or merged.
- **Zero Tolerance for Low-Quality Output:** Narrator comments, hallucinated APIs, dead abstractions, swallowed exceptions, and unjustified warning suppressions are rejected.
- **Repository Governance:** All AI tools and contributors must follow `AGENTS.md`, `.agents/rules/`, and `.agents/skills/`.
- **Identical Verification Gates:** AI-assisted contributions pass the exact same `dotnet format`, `dotnet build`, analyzer, unit test, integration test, accessibility, and code review gates as hand-written code.

## License

StreamActions is free software licensed under the **GNU Affero General Public License v3.0 or later (AGPL-3.0-or-later)** with the **StreamActions Plugin Linking Exception** (an additional permission under GNU AGPLv3 Section 7). Independent external plugins (such as `.saplugin` packages) that interface solely through the public APIs of `StreamActions.Abstractions`, `StreamActions.Web.Abstractions`, and `StreamActions.Common` may be licensed under any terms of the plugin author's choice without triggering AGPLv3 copyleft or Section 13 obligations. User-authored scripts, templates, commands, and Action Block configurations (including ClearScript V8 JavaScript scripts) are user inputs processed by the runtime and are not derivative works of StreamActions. Modifications to StreamActions itself remain under `AGPL-3.0-or-later`. See [LICENSE](LICENSE) for the full text, or visit [https://www.gnu.org/licenses/](https://www.gnu.org/licenses/).

Copyright © 2019-2027 StreamActions Team ([streamactions.github.io](https://streamactions.github.io)).
