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

# Security Policy

## Supported Versions

Security fixes are backported only to the latest supported release line. Prior to the first `1.0` stable release, security fixes land directly on `main`.

| Version | Supported |
| :-- | :-- |
| `1.x` (latest published release) | :white_check_mark: |
| Pre-`1.0` `main` branch (development) | :white_check_mark: |
| Older releases and tags | :x: |

## Reporting a Vulnerability

Please report suspected security vulnerabilities exclusively through **GitHub Private Vulnerability Reporting** (GitHub Security Advisories):

- [Submit a private security advisory](https://github.com/StreamActions/StreamActions/security/advisories/new)

Please do **not** open a public GitHub issue, pull request, or Discord message for undisclosed vulnerabilities.

When submitting an advisory, include:

- A clear description of the vulnerability and its potential impact.
- Affected version or commit SHA, deployment mode, and relevant configuration flags.
- Minimal reproduction steps, proof-of-concept inputs, or logs (with secrets redacted).
- Any suggested remediation, if you have one (optional).

## Coordinated Disclosure

- We aim to acknowledge new advisories promptly, triage severity, reproduce the issue, and prepare a fix.
- Please keep exploit details private until a patched release is available and operators have had reasonable time to upgrade.
- If you would like credit in the published advisory or release notes, mention your preferred attribution in your private report.

## Security Scope and Trust Boundaries

When evaluating findings, keep StreamActions' intended host-level trust boundaries in mind:

- **Host-Only Immutable Configuration Switches:** Host administrators control security ceiling settings that workspaces and panel users cannot override at runtime, including:
  - `--disable-external-plugins` (`Bootstrap:Security:DisableExternalPlugins` / `STREAMACTIONS_DISABLE_EXTERNAL_PLUGINS`) — disables loading all external plugins unconditionally.
  - `--allow-unsigned-local-plugins` (`Bootstrap:Security:AllowUnsignedLocalPlugins` / `STREAMACTIONS_ALLOW_UNSIGNED_LOCAL_PLUGINS`) — opts in to unsigned local plugins (ignored when external plugins are disabled).
  - `--plugin-signature-policy` (`Bootstrap:Security:PluginSignaturePolicy` / `STREAMACTIONS_PLUGIN_SIGNATURE_POLICY`) — enforces `PreferPqcWithFallback` or `RequirePqc` verification.
  - `Bootstrap:Security:DisableClearScript` — host-level disable switch that blocks ClearScript V8 JavaScript execution.
- **External `.saplugin` Signature Verification:** External plugin archives and repository indexes are verified post-quantum-first (`CompositeMLDsa` / `ML-DSA`) with classical (`ECDSA` / `RSA-PSS`) fallback according to `Security:PluginSignaturePolicy`, and loaded inside isolated `PluginLoadContext` instances at startup. Loading unsigned local plugins or running unverified third-party plugins after explicitly enabling `--allow-unsigned-local-plugins` is an operator opt-in; bypassing signature verification or escaping archive validation without that opt-in is in scope.
- **ClearScript V8 Sandbox:** Workspace JavaScript runs inside per-script `Microsoft.ClearScript.V8` isolates governed by workspace memory ceilings (`MaxClearScriptTotalRamBytes` and `MaxClearScriptBurstRamBytes`), reflection blocking (for example, denying `GetType()`), and restricted host proxies (`$` and `context`). Escaping the V8 isolate, accessing unauthorized host APIs or files, bypassing tenant isolation, or exceeding enforced memory/execution limits are in scope.
- **Outbound HTTP and SSRF Protection:** Untrusted external requests (including webhooks, feeds, scripts, and plugin-initiated fetches) must route through `ISafeExternalHttpClient`, which enforces scheme, host, and private/link-local address protections. Any bypass of `ISafeExternalHttpClient` validation or secret redaction is in scope.
- **Multi-Workspace Tenant Isolation:** A user, script, overlay, or token scoped to one workspace must never read, modify, or trigger actions inside another workspace.
- **CI/CD and Supply Chain:** Workflow script injection, untrusted archive extraction, and secret exposure in `.github/workflows/` are in scope.
