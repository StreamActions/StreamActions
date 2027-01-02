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

# Administration and Security

This guide covers StreamActions' authorization model, single sign-on, MFA, lockout recovery, automated backups, and the 3-layer Data Protection root key lifecycle.

## Two-Tier Permissions and Dangerous Global Feature Gates

StreamActions uses an SMF-style, two-tier authorization model combined with built-in designations:

- **Tier 1 — Global / Instance permissions:** Controlled by root administrators for server-wide settings, plugin installation, backup management, workspace provisioning, and cross-workspace audits.
- **Tier 2 — Workspace permissions:** Scoped per channel workspace across built-in designations (Owner, Administrator, Moderator, Editor, Viewer) and custom role groups for commands, Action Blocks, overlays, moderation, and secrets.
- **Dangerous global feature gates:** High-impact capabilities (such as external plugin loading, unsigned local plugin loading, outbound script `fetch()`, or unrestricted webhook targets) default to closed or restricted and must be enabled explicitly by a root administrator.

Browse every permission node in the generated [Permissions Catalog](../reference/generated/permissions-catalog.md).

## External OIDC Single Sign-On

Delegate operator and streamer login to an external OpenID Connect provider instead of managing separate passwords:

- **Keycloak**
- **Authentik**
- **Pocket ID**
- **Authelia**

Configure the OIDC issuer URL, client ID, client secret (stored in secrets or environment variables), callback URI (`/signin-oidc` or your configured route), and optional group-to-role claims. Keep at least one break-glass recovery path documented in case the identity provider goes offline.

## Passkeys, TOTP MFA, and 15-Minute Step-Up Sudo Mode

- **Passkeys (WebAuthn/FIDO2):** Preferred phishing-resistant primary or second factor.
- **TOTP authenticator apps:** Standards-compliant 6-digit backup or primary second factor.
- **15-minute Step-Up Sudo Mode:** Sensitive actions (managing API/verifier tokens, editing secrets, modifying OIDC/auth policy, installing plugins, or deleting backups) require recent re-authentication. Once verified, Step-Up Sudo Mode stays active for 15 minutes before prompting again.

## Passwordless Account Lockout and Console Recovery

Repeated failed sign-in or MFA attempts lock an account temporarily to deter brute-force attacks. Because administrators with passkey-only (passwordless) accounts cannot rely on email reset links in air-gapped or self-hosted deployments, clear lockouts directly from local daemon IPC:

```bash
StreamActions.Daemon exec lift-lockout <username>
# Alias:
StreamActions.Daemon exec unlock-user <username>
```

Local IPC access requires OS-level permission on the host running the daemon.

## Automated Backups and `.sabackup` Archives

- **SQLite online backups (`VACUUM INTO`):** StreamActions runs consistent online `VACUUM INTO` snapshots without stopping live chat traffic and prunes old snapshots using rolling retention rules.
- **`.sabackup` archives:** Trigger on-demand portable archives via the web panel or IPC (`StreamActions.Daemon exec backup`), and store encrypted copies off-host.
- **Restore testing:** Regularly restore a backup into a staging instance and verify database migrations, workspace secrets, and overlay media paths before relying on it for disaster recovery.

## 3-Layer Data Protection Root Key Lifecycle

Encrypted database secrets, OAuth tokens, and webhook signing keys depend on ASP.NET Core Data Protection keys protected by a 3-layer root key hierarchy:

1. **Layer 1 — Root Key (`Bootstrap:DataProtection:RootKeyPath` / `DataProtection:RootKeyPath`):**
   - Encrypts Data Protection key-ring XML entries using **`AES-256-GCM`** with keys derived via **`HKDF-SHA256`**.
   - On Linux/macOS, the key file is restricted to owner-only **`0600`** permissions. On Windows, restrictive owner-only ACLs apply.
   - **Windows DPAPI opt-in:** Windows hosts can protect the root key file with Windows DPAPI for local machine/account binding, reducing exposure if the file is copied carelessly.
2. **Layer 2 — Data Protection Key Ring:** Rotates automatically on schedule and wraps application secrets and session cookies.
3. **Layer 3 — Field-level encrypted values:** Individual OAuth credentials, bot tokens, and `$secret.NAME` entries stored in the database.

### Backing Up the Root Key (`.sarootkey`)

Always back up your root key separately from `.sabackup` archives so a stolen database backup alone cannot decrypt secrets:

```bash
StreamActions.Daemon exec backup-root-key /secure/path/streamactions.sarootkey
```

You will be prompted for a strong passphrase (or supply it via the root-key passphrase environment variable referenced by the daemon). Treat `.sarootkey` bundles with the same security as primary recovery codes.

### Cross-OS Restore (`restore-root-key`)

When migrating between hosts or operating systems (for example, Windows DPAPI to a Linux Docker container), import the passphrase-protected `.sarootkey` bundle (capped at 64 KiB for safety):

```bash
StreamActions.Daemon exec restore-root-key /secure/path/streamactions.sarootkey
```

### Rotating the Root Key (`rotate-root-key`)

Rotate the active root key periodically or after suspected exposure:

```bash
StreamActions.Daemon exec rotate-root-key
```

Back up the newly rotated `.sarootkey` bundle immediately after verifying healthy restarts and secret decryption.
