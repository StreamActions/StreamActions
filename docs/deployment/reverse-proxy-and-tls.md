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

# Reverse Proxy and TLS

Always terminate public internet traffic behind HTTPS with TLS 1.3 and WebSocket upgrades enabled so Blazor Server circuits and SignalR hubs (`OverlayHub` and workspace hubs) stay connected reliably.

In distributed `Source`/`Sink`/`Web`/`Hub` deployments, add **one extra routing rule**: forward `/webhooks/*` to your `Source` node so platform and integration webhook deliveries land directly on the ingress role.

## Caddy

Caddy enables HTTPS, HTTP/2, HTTP/3, and WebSocket upgrades automatically.

### Single-Node Deployment

```caddyfile
streamactions.example.com {
    reverse_proxy 127.0.0.1:8080
}
```

### Distributed Deployment (with `/webhooks/* -> Source`)

```caddyfile
streamactions.example.com {
    handle /webhooks/* {
        reverse_proxy source-node:8080
    }
    handle {
        reverse_proxy web-node:8080
    }
}
```

## Nginx

Ensure `Connection` and `Upgrade` headers pass through for Blazor Server and SignalR WebSockets, and disable proxy buffering on live streams.

```nginx
map $http_upgrade $connection_upgrade {
    default upgrade;
    ''      close;
}

server {
    listen 443 ssl;
    http2 on;
    server_name streamactions.example.com;

    ssl_protocols TLSv1.3;
    ssl_certificate /etc/ssl/certs/streamactions.fullchain.pem;
    ssl_certificate_key /etc/ssl/private/streamactions.key;

    # Distributed mode only: route webhooks directly to Source.
    location /webhooks/ {
        proxy_pass http://source-node:8080;
        proxy_http_version 1.1;
        proxy_set_header Host $host;
        proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto $scheme;
        proxy_set_header X-Forwarded-Host $host;
    }

    location / {
        proxy_pass http://127.0.0.1:8080; # Replace with http://web-node:8080 in distributed mode
        proxy_http_version 1.1;
        proxy_set_header Upgrade $http_upgrade;
        proxy_set_header Connection $connection_upgrade;
        proxy_set_header Host $host;
        proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto $scheme;
        proxy_set_header X-Forwarded-Host $host;
        proxy_read_timeout 3600s;
        proxy_buffering off;
    }
}
```

## Traefik

Attach these Docker labels to your `web` (or single-node) and `source` services so Traefik routes `/webhooks/*` to `Source` and handles SignalR WebSocket upgrades automatically:

```yaml
# On single-node or Web service
labels:
  - "traefik.enable=true"
  - "traefik.http.routers.sa-web.rule=Host(`streamactions.example.com`)"
  - "traefik.http.routers.sa-web.entrypoints=websecure"
  - "traefik.http.routers.sa-web.tls.certresolver=letsencrypt"
  - "traefik.http.services.sa-web.loadbalancer.server.port=8080"

# On Source service (distributed mode only)
labels:
  - "traefik.enable=true"
  - "traefik.http.routers.sa-webhooks.rule=Host(`streamactions.example.com`) && PathPrefix(`/webhooks/`)"
  - "traefik.http.routers.sa-webhooks.priority=100"
  - "traefik.http.routers.sa-webhooks.entrypoints=websecure"
  - "traefik.http.routers.sa-webhooks.tls.certresolver=letsencrypt"
  - "traefik.http.services.sa-webhooks.loadbalancer.server.port=8080"
```

## Cloudflare Tunnels

In your `cloudflared` ingress configuration (`config.yml`), match `/webhooks/*` before the catch-all web rule when running in distributed mode (omit the `/webhooks/*` rule for single-node deployments):

```yaml
tunnel: <tunnel-uuid>
credentials-file: /etc/cloudflared/<tunnel-uuid>.json

ingress:
  - hostname: streamactions.example.com
    path: /webhooks/.*
    service: http://source-node:8080
  - hostname: streamactions.example.com
    service: http://127.0.0.1:8080
  - service: http_status:404
```

Cloudflare Tunnels support WebSockets for Blazor Server and SignalR out of the box.

## Hybrid Post-Quantum TLS 1.3 (`X25519MLKEM768`)

Modern TLS 1.3 stacks protect recorded traffic against harvest-now, decrypt-later threats by negotiating the hybrid post-quantum key-exchange group **`X25519MLKEM768`**.

- **Reverse proxies:** Use current OpenSSL 3.5+, Go 1.24+, or BoringSSL builds for Caddy, Nginx, or Traefik and confirm `X25519MLKEM768` is enabled in your TLS groups configuration.
- **Nginx example (OpenSSL 3.5+):**

  ```nginx
  ssl_ecdh_curve X25519MLKEM768:X25519:prime256v1:secp384r1;
  ```

### Kestrel Direct TLS (`SslProtocols.None`)

If you terminate TLS directly in Kestrel instead of behind a reverse proxy, leave `SslProtocols` at **`SslProtocols.None`** so .NET delegates protocol and hybrid key-exchange selection to the operating system TLS stack (OpenSSL 3.5+ or Schannel) rather than pinning legacy cipher suites or older TLS versions.

### Windows 11 24H2+ and Windows Server 2025

On Windows 11 24H2+ and Windows Server 2025 hosts with ML-KEM support, enable `X25519MLKEM768` in Schannel from an elevated PowerShell session:

```powershell
Enable-TlsEccCurve -Name "X25519MLKEM768"
Get-TlsEccCurve
```

Reboot or restart TLS-terminating services if required by your OS update level, then verify negotiated key exchange with `openssl s_client -connect streamactions.example.com:443 -groups X25519MLKEM768`.
