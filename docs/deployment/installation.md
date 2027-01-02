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

# Installation

Deploy StreamActions as a single-node Docker container, a multi-container database-backed stack, a distributed `Source`/`Sink`/`Web`/`Hub` cluster, or a native OS service on Linux, Windows, or macOS.

## Docker Compose Templates

Ready-to-copy templates live under [`examples/`](examples/docker-compose.sqlite.yml):

| Topology | Compose Template | Database Provider (`Bootstrap__Database__Provider`) |
| --- | --- | --- |
| Single-container (home lab / small community) | [`docker-compose.sqlite.yml`](examples/docker-compose.sqlite.yml) | `Sqlite` |
| Multi-container (recommended production) | [`docker-compose.postgres.yml`](examples/docker-compose.postgres.yml) | `Postgres` (PostgreSQL 17) |
| Distributed cluster (`Source`, `Sink`, `Web`, `Hub`) | [`docker-compose.distributed.yml`](examples/docker-compose.distributed.yml) | `Postgres` (PostgreSQL 17) |

### Supported External Database Engines

For multi-container deployments, substitute your preferred engine and matching `Bootstrap__Database__Provider` value:

- **PostgreSQL 17:** `Postgres`
- **MySQL 8.4:** `MySql`
- **MariaDB 11.8:** `MariaDb`
- **SQL Server 2022:** `SqlServer`

### Chiseled Container Image and `--healthcheck`

For minimal attack surface without a shell or `curl` inside the runtime container, production images can target:

```dockerfile
FROM mcr.microsoft.com/dotnet/aspnet:10.0-resolute-chiseled-extra
```

Because chiseled images omit `curl` and `sh`, configure Docker and orchestrator probes using the built-in CLI probe instead of shelling out:

```yaml
healthcheck:
  test: ["CMD", "dotnet", "StreamActions.Daemon.dll", "--healthcheck"]
  interval: 30s
  timeout: 5s
  start_period: 20s
  retries: 3
```

Standard HTTP endpoints `/healthz` (liveness) and `/readyz` (readiness) remain available for Kubernetes HTTP probes and reverse proxies.

## Distributed `Source`/`Sink`/`Web`/`Hub` Mode

Split StreamActions across roles when scaling high-volume chat ingestion, webhook processing, overlays, or multi-node failover:

- **`Hub` (`--mode=Hub --no-web --host-cluster-hub`):** Hosts the internal SignalR cluster backplane (`/hubs/cluster-bus`).
- **`Source` (`--mode=Source --no-web --sharding-mode=dynamic`):** Owns platform connections, chat ingestion, and external webhook ingress (`/webhooks/*`).
- **`Sink` (`--mode=Sink --no-web --sharding-mode=dynamic`):** Executes background actions, outbound dispatches, and shard-leased workers.
- **`Web` (`--mode=Web --host-web`):** Serves the Blazor Server control panel and Browser Source overlay hub.

In your reverse proxy, add only **one extra routing rule** beyond standard single-node proxying:

- Forward **`/webhooks/*` -> `Source`** (see [Reverse Proxy and TLS](reverse-proxy-and-tls.md)).

## Rolling Upgrades and Kubernetes Migrations (`--migrate-only`)

In single-node SQLite deployments, automatic startup migrations are convenient. For Kubernetes, Helm, or rolling multi-replica upgrades, disable automatic startup migrations on runtime pods and execute schema changes once in an init container or Job:

1. Set **`Database:AutoMigrate=false`** (environment variable `Database__AutoMigrate=false`) on all `Web`, `Source`, `Sink`, and `Hub` workloads.
2. Run a one-shot migration Job or init container with **`--migrate-only`** before starting updated replicas:

   ```bash
   dotnet StreamActions.Daemon.dll --migrate-only --config-dir=/etc/streamactions --data-dir=/var/lib/streamactions --log-dir=/var/log/streamactions
   ```

The process applies pending EF Core migrations safely and exits `0` on success (or non-zero on failure so the rollout stops cleanly).

## Linux `systemd` (FHS Paths)

Follow standard Filesystem Hierarchy Standard paths for native Linux hosts:

- **Configuration and root key:** `/etc/streamactions` (`--config-dir=/etc/streamactions`)
- **Database, plugins, and backups:** `/var/lib/streamactions` (`--data-dir=/var/lib/streamactions`, `--plugins-dir=/var/lib/streamactions/plugins`, `--backup-dir=/var/lib/streamactions/backups`)
- **Logs:** `/var/log/streamactions` (`--log-dir=/var/log/streamactions`)

Create a dedicated non-login `streamactions` service account, restrict `/etc/streamactions/root.key` to `0600`, and install a unit file under `/etc/systemd/system/streamactions.service`:

```ini
[Unit]
Description=StreamActions Automation Daemon
After=network-online.target
Wants=network-online.target

[Service]
Type=notify
User=streamactions
Group=streamactions
WorkingDirectory=/opt/streamactions
ExecStart=/opt/streamactions/StreamActions.Daemon \
  --config-dir=/etc/streamactions \
  --data-dir=/var/lib/streamactions \
  --log-dir=/var/log/streamactions \
  --plugins-dir=/var/lib/streamactions/plugins \
  --backup-dir=/var/lib/streamactions/backups
Restart=on-failure
RestartSec=5
NoNewPrivileges=true
ProtectSystem=strict
ReadWritePaths=/etc/streamactions /var/lib/streamactions /var/log/streamactions

[Install]
WantedBy=multi-user.target
```

Enable and start the service:

```bash
sudo systemctl daemon-reload
sudo systemctl enable --now streamactions
```

## Windows Service

Register `StreamActions.Daemon.exe` with `sc.exe` from an elevated PowerShell prompt using dedicated configuration/data folders (for example, `C:\ProgramData\StreamActions`):

```powershell
sc.exe create StreamActions binPath= "\"C:\Program Files\StreamActions\StreamActions.Daemon.exe\" --config-dir=\"C:\ProgramData\StreamActions\config\" --data-dir=\"C:\ProgramData\StreamActions\data\" --log-dir=\"C:\ProgramData\StreamActions\logs\"" start= auto
sc.exe start StreamActions
```

## macOS `launchd`

Create `/Library/LaunchDaemons/io.streamactions.daemon.plist` pointing to the installed binary and FHS/Application Support paths, ensure the binary is executable, and load it with:

```bash
sudo launchctl bootstrap system /Library/LaunchDaemons/io.streamactions.daemon.plist
```

## Binary Verification and Unsigned v1.0 Binaries

Always verify downloaded release archives before execution:

1. **SHA-256 checksums:** Compare your download against `SHA256SUMS.txt`:

   ```bash
   sha256sum -c SHA256SUMS.txt --ignore-missing
   ```

   On Windows PowerShell:

   ```powershell
   Get-FileHash .\StreamActions-win-x64.zip -Algorithm SHA256
   ```

2. **SLSA provenance and SBOM attestations:** Verify build provenance and software bill of materials with the GitHub CLI:

   ```bash
   gh attestation verify ./StreamActions-linux-x64.tar.gz --repo StreamActions/StreamActions
   ```

3. **Unsigned v1.0 OS warnings:**
   - **macOS Gatekeeper:** After verifying checksums and attestations, clear the quarantine attribute only on the verified bundle:

     ```bash
     xattr -dr com.apple.quarantine ./StreamActions
     ```

   - **Windows SmartScreen:** After verifying the SHA-256 hash and attestation, click **More info** -> **Run anyway** (or unblock the archive in File Properties before extracting).
