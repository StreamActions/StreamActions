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

namespace StreamActions.Core.Entities.Configuration;

/// <summary>
/// Represents an operator-approved exact private-network HTTP endpoint allowlist rule for outbound requests.
/// </summary>
public sealed class ExternalHttpAllowlistEntry
{
    /// <summary>
    /// Gets or sets the unique allowlist entry identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the human-readable operator label describing the target endpoint.
    /// </summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the exact allowed URI scheme (<c>http</c> or <c>https</c>).
    /// </summary>
    public string Scheme { get; set; } = Uri.UriSchemeHttp;

    /// <summary>
    /// Gets or sets the exact normalized <c>host:port</c> authority (including explicit default ports 80 or 443).
    /// </summary>
    public string Authority { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the exact canonical URI path starting with <c>/</c>.
    /// </summary>
    public string AbsolutePath { get; set; } = "/";

    /// <summary>
    /// Gets or sets the serialized JSON array of workspace identifiers authorized to reach this endpoint.
    /// </summary>
    public string AuthorizedWorkspaceIdsJson { get; set; } = "[]";

    /// <summary>
    /// Gets or sets a value indicating whether <c>$secret.*</c> token injection is permitted when calling this endpoint.
    /// </summary>
    public bool AllowSecrets { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this allowlist rule is active.
    /// </summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the UTC timestamp when this allowlist entry was created.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when this allowlist entry was last updated.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
