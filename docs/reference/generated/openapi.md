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
# HTTP and Webhook API Reference (OpenAPI 3.1)

Generated deterministically from offline ASP.NET Core OpenAPI 3.1 metadata. Download the raw OpenAPI 3.1 specification at [openapi.json](openapi.json).

## Specification Overview

| Field | Value |
| :-- | :-- |
| OpenAPI Version | `3.1.1` |
| Title | StreamActions.Daemon \| v1 |
| API Version | `1.0.0` |
| Paths | 65 |
| Operations | 74 |
| Component Schemas | 1 |

## Endpoint Summary

| Method | Path | Tag | Summary / Operation ID | Parameters | Request Body | Responses |
| :-- | :-- | :-- | :-- | :-- | :-- | :-- |
| `POST` | `/account/sessions/revoke-others` | `AuthEndpoints` | - | - | - | `200` |
| `POST` | `/admin/backup/global/import` | `WorkspaceExportEndpoints` | - | - | - | `200` |
| `GET` | `/admin/backup/global/jobs` | `WorkspaceExportEndpoints` | - | - | - | `200` |
| `POST` | `/admin/backup/global/jobs` | `WorkspaceExportEndpoints` | - | - | - | `200` |
| `POST` | `/admin/plugins/restart` | `AdminPluginEndpoints` | - | - | - | `200` |
| `POST` | `/admin/plugins/scan` | `AdminPluginEndpoints` | - | - | - | `200` |
| `POST` | `/admin/rootkey/backup` | `AdminRootKeyEndpoints` | - | - | - | `200` |
| `POST` | `/api/v1/root/backups/global/jobs` | `RootBackupApiEndpoints` | - | - | - | `200` |
| `GET` | `/api/v1/root/backups/jobs` | `RootBackupApiEndpoints` | - | - | - | `200` |
| `DELETE` | `/api/v1/root/backups/jobs/{jobId}` | `RootBackupApiEndpoints` | - | `jobId` (path, required) | - | `200` |
| `GET` | `/api/v1/root/backups/jobs/{jobId}` | `RootBackupApiEndpoints` | - | `jobId` (path, required) | - | `200` |
| `GET` | `/api/v1/root/backups/jobs/{jobId}/download` | `RootBackupApiEndpoints` | - | `jobId` (path, required) | - | `200` |
| `GET` | `/api/v1/root/workspaces` | `RootBackupApiEndpoints` | - | - | - | `200` |
| `POST` | `/api/v1/root/workspaces/{workspaceId}/backups/jobs` | `RootBackupApiEndpoints` | - | `workspaceId` (path, required) | - | `200` |
| `POST` | `/api/v1/workspaces/{workspaceId}/overlays/cups/{cupSlugOrId}/drop` | `OverlayCupEndpoints` | - | `workspaceId` (path, required), `cupSlugOrId` (path, required) | - | `200` |
| `POST` | `/api/v1/workspaces/{workspaceId}/timers/{timerSlug}/trigger` | `ExternalTimerTriggerEndpoints` | - | `workspaceId` (path, required), `timerSlug` (path, required) | - | `200` |
| `POST` | `/api/v1/workspaces/{workspaceId}/triggers/{triggerSlug}` | `ExternalTriggerEndpoints` | - | `workspaceId` (path, required), `triggerSlug` (path, required) | - | `200` |
| `GET` | `/api/workspaces/{workspaceId}/overlays` | `OverlayEndpoints` | - | `workspaceId` (path, required) | - | `200` |
| `POST` | `/api/workspaces/{workspaceId}/overlays` | `OverlayEndpoints` | - | `workspaceId` (path, required) | - | `200` |
| `GET` | `/api/workspaces/{workspaceId}/overlays/cups` | `OverlayCupEndpoints` | - | `workspaceId` (path, required) | - | `200` |
| `POST` | `/api/workspaces/{workspaceId}/overlays/cups/{cupSlugOrId}/clear` | `OverlayCupEndpoints` | - | `workspaceId` (path, required), `cupSlugOrId` (path, required) | - | `200` |
| `POST` | `/api/workspaces/{workspaceId}/overlays/import` | `OverlayEndpoints` | - | `workspaceId` (path, required) | - | `200` |
| `DELETE` | `/api/workspaces/{workspaceId}/overlays/{overlayId}` | `OverlayEndpoints` | - | `workspaceId` (path, required), `overlayId` (path, required) | - | `200` |
| `GET` | `/api/workspaces/{workspaceId}/overlays/{overlayId}` | `OverlayEndpoints` | - | `workspaceId` (path, required), `overlayId` (path, required) | - | `200` |
| `PUT` | `/api/workspaces/{workspaceId}/overlays/{overlayId}` | `OverlayEndpoints` | - | `workspaceId` (path, required), `overlayId` (path, required) | - | `200` |
| `POST` | `/api/workspaces/{workspaceId}/overlays/{overlayId}/duplicate` | `OverlayEndpoints` | - | `workspaceId` (path, required), `overlayId` (path, required) | - | `200` |
| `GET` | `/api/workspaces/{workspaceId}/overlays/{overlayId}/export` | `OverlayEndpoints` | - | `workspaceId` (path, required), `overlayId` (path, required) | - | `200` |
| `POST` | `/api/workspaces/{workspaceId}/overlays/{overlayId}/test` | `OverlayEndpoints` | - | `workspaceId` (path, required), `overlayId` (path, required) | - | `200` |
| `GET` | `/api/workspaces/{workspaceId}/vfs/media` | `MediaVfsEndpoints` | - | `workspaceId` (path, required) | - | `200` |
| `POST` | `/api/workspaces/{workspaceId}/vfs/media` | `MediaVfsEndpoints` | - | `workspaceId` (path, required) | - | `200` |
| `DELETE` | `/api/workspaces/{workspaceId}/vfs/media/{assetId}` | `MediaVfsEndpoints` | - | `workspaceId` (path, required), `assetId` (path, required) | - | `200` |
| `GET` | `/api/workspaces/{workspaceId}/vfs/media/{assetId}/content` | `MediaVfsEndpoints` | - | `workspaceId` (path, required), `assetId` (path, required) | - | `200` |
| `POST` | `/auth/login-hint/clear` | `AuthEndpoints` | - | - | - | `200` |
| `POST` | `/auth/logout` | `AuthEndpoints` | - | - | - | `200` |
| `POST` | `/auth/mfa/delete` | `MfaEndpoints` | - | - | - | `200` |
| `POST` | `/auth/mfa/passkey/create-options` | `MfaEndpoints` | - | - | - | `200` |
| `POST` | `/auth/mfa/passkey/register` | `MfaEndpoints` | - | - | - | `200` |
| `POST` | `/auth/mfa/passkey/request-options` | `MfaEndpoints` | - | - | - | `200` |
| `POST` | `/auth/mfa/passkey/verify` | `MfaEndpoints` | - | - | - | `200` |
| `POST` | `/auth/mfa/recovery/verify` | `MfaEndpoints` | - | - | - | `200` |
| `POST` | `/auth/mfa/totp/enroll/begin` | `MfaEndpoints` | - | - | - | `200` |
| `POST` | `/auth/mfa/totp/enroll/confirm` | `MfaEndpoints` | - | - | - | `200` |
| `POST` | `/auth/mfa/totp/verify` | `MfaEndpoints` | - | - | - | `200` |
| `GET` | `/auth/oidc/{slug}/callback` | `AuthEndpoints` | - | `slug` (path, required) | - | `200` |
| `GET` | `/auth/oidc/{slug}/login` | `AuthEndpoints` | - | `slug` (path, required) | - | `200` |
| `POST` | `/auth/passkey/login` | `AuthEndpoints` | - | - | - | `200` |
| `POST` | `/auth/passkey/request-options` | `AuthEndpoints` | - | - | - | `200` |
| `POST` | `/auth/workspace/select` | `AuthEndpoints` | - | - | - | `200` |
| `GET` | `/auth/{platform}/callback` | `AuthEndpoints` | - | `platform` (path, required) | - | `200` |
| `GET` | `/auth/{platform}/login` | `AuthEndpoints` | - | `platform` (path, required) | - | `200` |
| `POST` | `/auth/{platform}/login` | `AuthEndpoints` | - | `platform` (path, required) | - | `200` |
| `POST` | `/c/{slug}/auth/logout` | `ViewerPortalAuthEndpoints` | - | `slug` (path, required) | - | `200` |
| `GET` | `/c/{slug}/auth/{platform}/callback` | `ViewerPortalAuthEndpoints` | - | `slug` (path, required), `platform` (path, required) | - | `200` |
| `GET` | `/c/{slug}/auth/{platform}/login` | `ViewerPortalAuthEndpoints` | - | `slug` (path, required), `platform` (path, required) | - | `200` |
| `GET` | `/culture/set` | `UiPreferenceEndpoints` | - | - | - | `200` |
| `POST` | `/culture/set` | `UiPreferenceEndpoints` | - | - | - | `200` |
| `GET` | `/metrics` | `ClusterMetricsEndpointExtensions` | - | - | - | `200` |
| `GET` | `/overlay/{overlayId}` | `OverlayEndpoints` | - | `overlayId` (path, required) | - | `200` |
| `GET` | `/overlay/{overlayId}/media/{assetId}` | `OverlayEndpoints` | - | `overlayId` (path, required), `assetId` (path, required) | - | `200` |
| `POST` | `/overlay/{overlayId}/session` | `OverlayEndpoints` | - | `overlayId` (path, required) | - | `200` |
| `GET` | `/overlay/{overlayId}/styles.css` | `OverlayEndpoints` | - | `overlayId` (path, required) | - | `200` |
| `POST` | `/setup/request-token` | `SetupEndpoints` | - | - | `application/json` (required) | `200` |
| `POST` | `/setup/verify` | `SetupEndpoints` | - | - | `application/json` (required) | `200` |
| `POST` | `/theme/set` | `UiPreferenceEndpoints` | - | - | - | `200` |
| `POST` | `/webhooks/integrations/{workspaceId}/{provider}` | `IntegrationWebhookEndpointMapper` | - | `workspaceId` (path, required), `provider` (path, required) | - | `200` |
| `POST` | `/webhooks/twitch/conduit/{conduitId}/{shardId}` | `TwitchEventSubWebhookEndpointMapper` | - | `conduitId` (path, required), `shardId` (path, required) | - | `200` |
| `POST` | `/webhooks/twitch/eventsub/{workspaceId}` | `TwitchEventSubWebhookEndpointMapper` | - | `workspaceId` (path, required) | - | `200` |
| `POST` | `/workspace/backup/import` | `WorkspaceExportEndpoints` | - | - | - | `200` |
| `GET` | `/workspace/backup/jobs` | `WorkspaceExportEndpoints` | - | - | - | `200` |
| `POST` | `/workspace/backup/jobs` | `WorkspaceExportEndpoints` | - | - | - | `200` |
| `DELETE` | `/workspace/backup/jobs/{jobId}` | `WorkspaceExportEndpoints` | - | `jobId` (path, required) | - | `200` |
| `GET` | `/workspace/backup/jobs/{jobId}/download` | `WorkspaceExportEndpoints` | - | `jobId` (path, required) | - | `200` |
| `GET` | `/workspace/datastore/files/{fileName}/download` | `WorkspaceExportEndpoints` | - | `fileName` (path, required) | - | `200` |
| `GET` | `/workspace/localization/export` | `WorkspaceExportEndpoints` | - | - | - | `200` |

## Endpoints by Tag

### AdminPluginEndpoints

#### `POST /admin/plugins/restart`

**Responses:**

- `200` — OK

#### `POST /admin/plugins/scan`

**Responses:**

- `200` — OK

### AdminRootKeyEndpoints

#### `POST /admin/rootkey/backup`

**Responses:**

- `200` — OK

### AuthEndpoints

#### `POST /account/sessions/revoke-others`

**Responses:**

- `200` — OK

#### `POST /auth/login-hint/clear`

**Responses:**

- `200` — OK

#### `POST /auth/logout`

**Responses:**

- `200` — OK

#### `GET /auth/oidc/{slug}/callback`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `slug` | `path` | Yes | `string` | - |

**Responses:**

- `200` — OK

#### `GET /auth/oidc/{slug}/login`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `slug` | `path` | Yes | `string` | - |

**Responses:**

- `200` — OK

#### `POST /auth/passkey/login`

**Responses:**

- `200` — OK

#### `POST /auth/passkey/request-options`

**Responses:**

- `200` — OK

#### `POST /auth/workspace/select`

**Responses:**

- `200` — OK

#### `GET /auth/{platform}/callback`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `platform` | `path` | Yes | `string` | - |

**Responses:**

- `200` — OK

#### `GET /auth/{platform}/login`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `platform` | `path` | Yes | `string` | - |

**Responses:**

- `200` — OK

#### `POST /auth/{platform}/login`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `platform` | `path` | Yes | `string` | - |

**Responses:**

- `200` — OK

### ClusterMetricsEndpointExtensions

#### `GET /metrics`

**Responses:**

- `200` — OK

### ExternalTimerTriggerEndpoints

#### `POST /api/v1/workspaces/{workspaceId}/timers/{timerSlug}/trigger`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `workspaceId` | `path` | Yes | `string (uuid)` | - |
| `timerSlug` | `path` | Yes | `string` | - |

**Responses:**

- `200` — OK

### ExternalTriggerEndpoints

#### `POST /api/v1/workspaces/{workspaceId}/triggers/{triggerSlug}`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `workspaceId` | `path` | Yes | `string (uuid)` | - |
| `triggerSlug` | `path` | Yes | `string` | - |

**Responses:**

- `200` — OK

### IntegrationWebhookEndpointMapper

#### `POST /webhooks/integrations/{workspaceId}/{provider}`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `workspaceId` | `path` | Yes | `string (uuid)` | - |
| `provider` | `path` | Yes | `string` | - |

**Responses:**

- `200` — OK

### MediaVfsEndpoints

#### `GET /api/workspaces/{workspaceId}/vfs/media`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `workspaceId` | `path` | Yes | `string (uuid)` | - |

**Responses:**

- `200` — OK

#### `POST /api/workspaces/{workspaceId}/vfs/media`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `workspaceId` | `path` | Yes | `string (uuid)` | - |

**Responses:**

- `200` — OK

#### `DELETE /api/workspaces/{workspaceId}/vfs/media/{assetId}`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `workspaceId` | `path` | Yes | `string (uuid)` | - |
| `assetId` | `path` | Yes | `string (uuid)` | - |

**Responses:**

- `200` — OK

#### `GET /api/workspaces/{workspaceId}/vfs/media/{assetId}/content`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `workspaceId` | `path` | Yes | `string (uuid)` | - |
| `assetId` | `path` | Yes | `string (uuid)` | - |

**Responses:**

- `200` — OK

### MfaEndpoints

#### `POST /auth/mfa/delete`

**Responses:**

- `200` — OK

#### `POST /auth/mfa/passkey/create-options`

**Responses:**

- `200` — OK

#### `POST /auth/mfa/passkey/register`

**Responses:**

- `200` — OK

#### `POST /auth/mfa/passkey/request-options`

**Responses:**

- `200` — OK

#### `POST /auth/mfa/passkey/verify`

**Responses:**

- `200` — OK

#### `POST /auth/mfa/recovery/verify`

**Responses:**

- `200` — OK

#### `POST /auth/mfa/totp/enroll/begin`

**Responses:**

- `200` — OK

#### `POST /auth/mfa/totp/enroll/confirm`

**Responses:**

- `200` — OK

#### `POST /auth/mfa/totp/verify`

**Responses:**

- `200` — OK

### OverlayCupEndpoints

#### `POST /api/v1/workspaces/{workspaceId}/overlays/cups/{cupSlugOrId}/drop`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `workspaceId` | `path` | Yes | `string (uuid)` | - |
| `cupSlugOrId` | `path` | Yes | `string` | - |

**Responses:**

- `200` — OK

#### `GET /api/workspaces/{workspaceId}/overlays/cups`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `workspaceId` | `path` | Yes | `string (uuid)` | - |

**Responses:**

- `200` — OK

#### `POST /api/workspaces/{workspaceId}/overlays/cups/{cupSlugOrId}/clear`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `workspaceId` | `path` | Yes | `string (uuid)` | - |
| `cupSlugOrId` | `path` | Yes | `string` | - |

**Responses:**

- `200` — OK

### OverlayEndpoints

#### `GET /api/workspaces/{workspaceId}/overlays`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `workspaceId` | `path` | Yes | `string (uuid)` | - |

**Responses:**

- `200` — OK

#### `POST /api/workspaces/{workspaceId}/overlays`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `workspaceId` | `path` | Yes | `string (uuid)` | - |

**Responses:**

- `200` — OK

#### `POST /api/workspaces/{workspaceId}/overlays/import`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `workspaceId` | `path` | Yes | `string (uuid)` | - |

**Responses:**

- `200` — OK

#### `DELETE /api/workspaces/{workspaceId}/overlays/{overlayId}`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `workspaceId` | `path` | Yes | `string (uuid)` | - |
| `overlayId` | `path` | Yes | `string (uuid)` | - |

**Responses:**

- `200` — OK

#### `GET /api/workspaces/{workspaceId}/overlays/{overlayId}`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `workspaceId` | `path` | Yes | `string (uuid)` | - |
| `overlayId` | `path` | Yes | `string (uuid)` | - |

**Responses:**

- `200` — OK

#### `PUT /api/workspaces/{workspaceId}/overlays/{overlayId}`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `workspaceId` | `path` | Yes | `string (uuid)` | - |
| `overlayId` | `path` | Yes | `string (uuid)` | - |

**Responses:**

- `200` — OK

#### `POST /api/workspaces/{workspaceId}/overlays/{overlayId}/duplicate`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `workspaceId` | `path` | Yes | `string (uuid)` | - |
| `overlayId` | `path` | Yes | `string (uuid)` | - |

**Responses:**

- `200` — OK

#### `GET /api/workspaces/{workspaceId}/overlays/{overlayId}/export`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `workspaceId` | `path` | Yes | `string (uuid)` | - |
| `overlayId` | `path` | Yes | `string (uuid)` | - |

**Responses:**

- `200` — OK

#### `POST /api/workspaces/{workspaceId}/overlays/{overlayId}/test`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `workspaceId` | `path` | Yes | `string (uuid)` | - |
| `overlayId` | `path` | Yes | `string (uuid)` | - |

**Responses:**

- `200` — OK

#### `GET /overlay/{overlayId}`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `overlayId` | `path` | Yes | `string (uuid)` | - |

**Responses:**

- `200` — OK

#### `GET /overlay/{overlayId}/media/{assetId}`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `overlayId` | `path` | Yes | `string (uuid)` | - |
| `assetId` | `path` | Yes | `string (uuid)` | - |

**Responses:**

- `200` — OK

#### `POST /overlay/{overlayId}/session`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `overlayId` | `path` | Yes | `string (uuid)` | - |

**Responses:**

- `200` — OK

#### `GET /overlay/{overlayId}/styles.css`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `overlayId` | `path` | Yes | `string (uuid)` | - |

**Responses:**

- `200` — OK

### RootBackupApiEndpoints

#### `POST /api/v1/root/backups/global/jobs`

**Responses:**

- `200` — OK

#### `GET /api/v1/root/backups/jobs`

**Responses:**

- `200` — OK

#### `DELETE /api/v1/root/backups/jobs/{jobId}`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `jobId` | `path` | Yes | `string (uuid)` | - |

**Responses:**

- `200` — OK

#### `GET /api/v1/root/backups/jobs/{jobId}`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `jobId` | `path` | Yes | `string (uuid)` | - |

**Responses:**

- `200` — OK

#### `GET /api/v1/root/backups/jobs/{jobId}/download`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `jobId` | `path` | Yes | `string (uuid)` | - |

**Responses:**

- `200` — OK

#### `GET /api/v1/root/workspaces`

**Responses:**

- `200` — OK

#### `POST /api/v1/root/workspaces/{workspaceId}/backups/jobs`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `workspaceId` | `path` | Yes | `string (uuid)` | - |

**Responses:**

- `200` — OK

### SetupEndpoints

#### `POST /setup/request-token`

**Request Body:** Required

- `application/json`: `IBootstrapTokenService`

**Responses:**

- `200` — OK

#### `POST /setup/verify`

**Request Body:** Required

- `application/json`: `IBootstrapTokenService`

**Responses:**

- `200` — OK

### TwitchEventSubWebhookEndpointMapper

#### `POST /webhooks/twitch/conduit/{conduitId}/{shardId}`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `conduitId` | `path` | Yes | `string` | - |
| `shardId` | `path` | Yes | `string` | - |

**Responses:**

- `200` — OK

#### `POST /webhooks/twitch/eventsub/{workspaceId}`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `workspaceId` | `path` | Yes | `string (uuid)` | - |

**Responses:**

- `200` — OK

### UiPreferenceEndpoints

#### `GET /culture/set`

**Responses:**

- `200` — OK

#### `POST /culture/set`

**Responses:**

- `200` — OK

#### `POST /theme/set`

**Responses:**

- `200` — OK

### ViewerPortalAuthEndpoints

#### `POST /c/{slug}/auth/logout`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `slug` | `path` | Yes | `string` | - |

**Responses:**

- `200` — OK

#### `GET /c/{slug}/auth/{platform}/callback`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `slug` | `path` | Yes | `string` | - |
| `platform` | `path` | Yes | `string` | - |

**Responses:**

- `200` — OK

#### `GET /c/{slug}/auth/{platform}/login`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `slug` | `path` | Yes | `string` | - |
| `platform` | `path` | Yes | `string` | - |

**Responses:**

- `200` — OK

### WorkspaceExportEndpoints

#### `POST /admin/backup/global/import`

**Responses:**

- `200` — OK

#### `GET /admin/backup/global/jobs`

**Responses:**

- `200` — OK

#### `POST /admin/backup/global/jobs`

**Responses:**

- `200` — OK

#### `POST /workspace/backup/import`

**Responses:**

- `200` — OK

#### `GET /workspace/backup/jobs`

**Responses:**

- `200` — OK

#### `POST /workspace/backup/jobs`

**Responses:**

- `200` — OK

#### `DELETE /workspace/backup/jobs/{jobId}`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `jobId` | `path` | Yes | `string (uuid)` | - |

**Responses:**

- `200` — OK

#### `GET /workspace/backup/jobs/{jobId}/download`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `jobId` | `path` | Yes | `string (uuid)` | - |

**Responses:**

- `200` — OK

#### `GET /workspace/datastore/files/{fileName}/download`

**Parameters:**

| Name | In | Required | Type | Description |
| :-- | :-- | :-- | :-- | :-- |
| `fileName` | `path` | Yes | `string` | - |

**Responses:**

- `200` — OK

#### `GET /workspace/localization/export`

**Responses:**

- `200` — OK

## Component Schemas

| Schema | Type | Description |
| :-- | :-- | :-- |
| `IBootstrapTokenService` | `object` | Manages single-instance console bootstrap tokens used to authorize initial panel setup. |
