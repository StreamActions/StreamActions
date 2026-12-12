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

namespace StreamActions.Web.Search;

/// <summary>
/// Built-in <see cref="IWorkspaceSearchProvider"/> indexing workspace and instance configuration sections.
/// </summary>
internal sealed class SettingsSearchProvider : IWorkspaceSearchProvider
{
    /// <summary>
    /// Descriptor tuple for searchable settings sections.
    /// </summary>
    /// <param name="Title">The section title.</param>
    /// <param name="Subtitle">Descriptive keywords or summary.</param>
    /// <param name="Route">Target route path.</param>
    /// <param name="Keywords">Additional searchable keywords.</param>
    /// <param name="RequiredPermission">Optional permission key required to access this setting.</param>
    /// <param name="IsRootScope">Whether this entry belongs to root administration scope.</param>
    private sealed record SettingDescriptor(
        string Title,
        string Subtitle,
        string Route,
        string Keywords,
        string? RequiredPermission,
        bool IsRootScope);

    /// <summary>
    /// Static catalog of searchable panel and instance settings sections.
    /// </summary>
    private static readonly IReadOnlyList<SettingDescriptor> _settingsCatalog =
    [
        new("Connected Platforms & OAuth", "Broadcaster, bot account, and custom OAuth app credentials", "/workspace/platforms", "platform twitch oauth bot broadcaster scopes", BuiltInPermissionKeys.UiPanelAccess, false),
        new("Workspace Permissions & Groups", "Two-tier permission groups, grants, and user audit", "/permissions", "permissions roles groups grants audit", BuiltInPermissionKeys.UiPermissionsManage, false),
        new("Moderation Filters & Shields", "Automated link, caps, spam filters, and raid burst shield", "/moderation", "moderation filters caps links spam raid burst shield", BuiltInPermissionKeys.UiModerationManage, false),
        new("Song Request Queue Settings", "YouTube video playback limits, duration, and blocklist", "/songs", "songs music youtube requests blocklist", BuiltInPermissionKeys.UiSettingsManage, false),
        new("Security & Multi-Factor Authentication", "WebAuthn passkeys, TOTP authenticator, and active sessions", "/account/mfa", "mfa totp passkey webauthn security sessions", null, false),
        new("Global Authentication & OIDC Policy", "Instance-wide login MFA, OIDC providers, and force logout", "/admin/auth", "admin auth oidc sso mfa policy sessions", null, true),
        new("Global Feature Plans & Permissions", "Tier 1 global permission groups and workspace feature caps", "/admin/global-permissions", "global permissions plans tier1 features", null, true),
    ];

    /// <inheritdoc />
    public string ProviderId => "settings";

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<WorkspaceSearchResultItem>> SearchAsync(
        WorkspaceSearchQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (string.IsNullOrWhiteSpace(query.QueryText))
        {
            return ValueTask.FromResult<IReadOnlyList<WorkspaceSearchResultItem>>([]);
        }

        string needle = query.QueryText.Trim();
        List<WorkspaceSearchResultItem> matches = [];

        foreach (SettingDescriptor item in _settingsCatalog)
        {
            if (item.IsRootScope && !query.IncludeRootScope)
            {
                continue;
            }

            if (!item.Title.Contains(needle, StringComparison.OrdinalIgnoreCase)
                && !item.Subtitle.Contains(needle, StringComparison.OrdinalIgnoreCase)
                && !item.Keywords.Contains(needle, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            double score = item.Title.Contains(needle, StringComparison.OrdinalIgnoreCase) ? 5.0d : 2.5d;
            string category = item.IsRootScope ? "Root Admin" : "Settings";

            matches.Add(new WorkspaceSearchResultItem(
                ProviderId: this.ProviderId,
                Title: item.Title,
                Subtitle: item.Subtitle,
                Route: item.Route,
                Icon: "sliders",
                Category: category,
                RelevanceScore: score,
                BreadcrumbSegments: [category, item.Title],
                RequiredPermission: item.RequiredPermission,
                IsRootScope: item.IsRootScope));
        }

        return ValueTask.FromResult<IReadOnlyList<WorkspaceSearchResultItem>>(
            [.. matches.OrderByDescending(static r => r.RelevanceScore).Take(query.MaxResults)]);
    }
}
