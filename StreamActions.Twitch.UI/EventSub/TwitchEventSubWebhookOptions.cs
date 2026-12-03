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

namespace StreamActions.Twitch.UI.EventSub;

/// <summary>
/// Configuration options for Twitch EventSub webhook transport endpoint mapping and signature verification.
/// </summary>
public sealed class TwitchEventSubWebhookOptions
{
    /// <summary>
    /// Gets or sets a value indicating whether the Twitch EventSub webhook receiver endpoint should be mapped.
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// Gets or sets the fallback EventSub webhook HMAC-SHA256 signing secret (10 to 100 ASCII characters) when no workspace-specific secret is configured.
    /// </summary>
    public string? Secret { get; set; }

    /// <summary>
    /// Gets per-workspace EventSub webhook HMAC-SHA256 signing secret overrides keyed by workspace identifier.
    /// </summary>
    public IDictionary<Guid, string> WorkspaceSecrets { get; } = new Dictionary<Guid, string>();

    /// <summary>
    /// Gets or sets an optional public HTTPS callback base URI used when registering webhook subscriptions.
    /// </summary>
    public Uri? PublicCallbackBaseUri { get; set; }

    /// <summary>
    /// Gets a value indicating whether webhook transport is configured and the endpoint should be mapped.
    /// </summary>
    internal bool IsConfigured =>
        this.Enabled
        || !string.IsNullOrWhiteSpace(this.Secret)
        || this.WorkspaceSecrets.Count > 0;
}
