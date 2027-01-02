<!--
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
-->

# Plugin SDK and Signing

First-party and external StreamActions plugins compile exclusively against `StreamActions.Abstractions` and `StreamActions.Web.Abstractions` (zero dependency on EF Core, `StreamActions.Core`, or `StreamActions.Daemon`). External `.saplugin` packages load at startup inside isolated `PluginLoadContext` containers.

> **Note:** StreamActions NuGet packages (`StreamActions.Abstractions`, `StreamActions.Web.Abstractions`, `StreamActions.PluginCli`, and platform SDKs) are currently published to GitHub Packages (`https://nuget.pkg.github.com/StreamActions/index.json`) and are browsable at [GitHub Packages](https://github.com/orgs/StreamActions/packages?ecosystem=nuget).

## Core SDK Contracts

### `StreamActions.Abstractions`

| Contract | Purpose |
| --- | --- |
| `IPluginStartup` | Composition-time entrypoint discovered at host startup to register DI services, options, endpoints, and hosted services. |
| `IPlugin` | Runtime plugin metadata, toggleable lifecycle hooks, and workspace activation contract. |
| `IPluginContext` | Scoped execution context exposing logging, events, workspace services, and storage abstractions. |
| `IPluginHostEnvironment` | Read-only environment paths, node role, version, and host capability metadata. |
| `IPluginDbContextConfigurator` | Registers plugin EF Core entity configurations and migrations cleanly without coupling to host DbContext internals. |
| `INodeTopology` | Exposes active distributed cluster role (`Source`, `Sink`, `Web`, `Hub`) and peer topology. |
| `IWorkspaceShardRouter` | Determines whether the current node owns a workspace shard under static or dynamic leasing. |
| `ICommandTagHandler` | Contributes custom `{tag}` AST handlers documented automatically in `tags-catalog.md`. |
| `IPlatformActionHandler` | Contributes Action Block handlers documented automatically in `action-blocks.md`. |
| `IChatPlatform` | Connects a livestream or chat platform into StreamActions' normalized event bus and outbound dispatcher. |

### `StreamActions.Web.Abstractions`

| Contract | Purpose |
| --- | --- |
| `IPlatformUiModule` | Declares navigation categories (`UiNavCategory`), nav items (`UiNavItem`), dashboard widgets (`UiDashboardWidgetDescriptor`), and Blazor UI pages. |
| `/_content/<PluginAssembly>/` | Read-only static web asset mounting path served automatically for plugin Razor Class Libraries (RCLs). |
| `IPluginEndpointMapper` | Maps authenticated workspace or plugin HTTP endpoints into the ASP.NET Core router. |
| `IPluginWebhookEndpointMapper` | Maps bounded, constant-time verified external webhook ingress routes automatically under `/webhooks/{pluginId}` (which also matches the single `/webhooks/* -> Source` reverse-proxy rule in distributed mode). |

### Documentation Parsers (`/DocParser/parsers/<platform>/`)

When integrating an external platform API, annotate API client types with `[DocParser(...)]` and add a matching platform parser under `/DocParser/parsers/<platform>/`. Keep `BaseParser.py` 100% website-agnostic so automated doc-diff tracking covers your platform alongside Twitch, YouTube, and Discord.

## Local Development with Unsigned Plugins

During active local development, pass the explicit opt-in flag when running the daemon:

```bash
StreamActions.Daemon --allow-unsigned-local-plugins
```

Never enable `--allow-unsigned-local-plugins` in production.

## Packaging and Signing with `streamactions-plugin`

Install or run `StreamActions.PluginCli` (`streamactions-plugin`) to build deterministic `.saplugin` archives with dual post-quantum and classical co-signing (`schemaVersion: 2`).

Supported algorithms:

- **Composite hybrid PQC:** `Composite-ML-DSA-65-ES384`, `Composite-ML-DSA-87-ES384`
- **Pure PQC:** `ML-DSA-65`, `ML-DSA-87`
- **Classical fallback:** `ES384`, `ES256`, `PS384`, `PS256`

### End-to-End Publisher Workflow

1. **Generate signing keys** (PQC-first plus classical fallback):

   ```bash
   streamactions-plugin keygen --out-dir ./keys --name publisher
   ```

2. **Pack the plugin directory** into a deterministic `.saplugin` archive:

   ```bash
   streamactions-plugin pack --input ./publish/MyPlugin --output ./dist/my-plugin-1.0.0.saplugin
   ```

3. **Sign the archive** to emit a detached `schemaVersion: 2` `.saplugin.sig` multi-signature envelope:

   ```bash
   streamactions-plugin sign \
     --archive ./dist/my-plugin-1.0.0.saplugin \
     --key-dir ./keys \
     --name publisher
   ```

   Pass `--strict-pqc` in CI when you want signing to fail rather than fall back if the build host lacks OS PQC support.

4. **Verify offline** before publishing:

   ```bash
   streamactions-plugin verify \
     --archive ./dist/my-plugin-1.0.0.saplugin \
     --sig ./dist/my-plugin-1.0.0.saplugin.sig \
     --trusted-keys ./keys
   ```

5. **Build and co-sign a repository index** (`index.json` + `index.json.sig`):

   ```bash
   streamactions-plugin repo-index \
     --dir ./dist \
     --base-url https://plugins.example.com/releases/ \
     --key-dir ./keys \
     --name publisher
   ```

Run `streamactions-plugin <command> --help` for the exact flag list of your installed version.

## Anti-Downgrade Policy (`Security:PluginSignaturePolicy`)

Configure host verification strictness with `Bootstrap:Security:PluginSignaturePolicy` (or `--plugin-signature-policy`):

- **`RequirePqc`:** Accepts only verified PQC or composite hybrid signatures (`Composite-ML-DSA-*` or `ML-DSA-*`). Rejects classical-only envelopes.
- **`PreferPqcWithFallback`:** Prefers PQC/composite verification when supported by the host runtime and falls back to verified classical signatures (`ES384`, `ES256`, `PS384`, `PS256`) otherwise.

Because `schemaVersion: 2` envelopes carry both PQC and classical signatures side by side, an attacker cannot strip the PQC signature to downgrade a host running `RequirePqc`.

## Hosting a Signed Plugin Repository on GitHub Pages and Releases

1. Attach each `.saplugin` archive and its matching `.saplugin.sig` file as immutable assets on a **GitHub Release**.
2. Run `streamactions-plugin repo-index` pointing `--base-url` at your GitHub Releases download base URL.
3. Commit `index.json`, `index.json.sig`, and public verification keys to your **GitHub Pages** branch (or publish via a GitHub Actions workflow).
4. Give operators your repository index URL and pinned public key fingerprint so they can verify updates automatically.

## Plugin Licensing

StreamActions is licensed under `AGPL-3.0-or-later` with the **StreamActions Plugin Linking Exception** under GNU AGPLv3 Section 7. Independent external plugins (such as `.saplugin` packages) that interface with StreamActions solely through the public APIs of `StreamActions.Abstractions`, `StreamActions.Web.Abstractions`, and `StreamActions.Common` may be created, distributed, and run under any license of the plugin author's choice, without extending AGPLv3 copyleft or Section 13 network obligations to the plugin. Modifications to StreamActions itself (including `StreamActions.Abstractions`, `StreamActions.Web.Abstractions`, and `StreamActions.Common`) remain under `AGPL-3.0-or-later`. See [LICENSE](https://github.com/StreamActions/StreamActions/blob/main/LICENSE) for the exact exception text.
