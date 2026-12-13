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

using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace StreamActions.Web.Portal;

/// <summary>
/// Represents the DataProtection-encrypted payload stored inside the isolated <c>StreamActions.Viewer</c> session cookie.
/// </summary>
/// <param name="WorkspaceId">The workspace identifier that scopes this viewer session.</param>
/// <param name="ViewerProfileId">The canonical <see cref="WorkspaceViewerProfile"/> identifier.</param>
/// <param name="PlatformId">The normalized lowercase platform identifier used for authentication.</param>
/// <param name="PlatformUserId">The immutable platform-specific user identifier.</param>
/// <param name="Login">The viewer's platform login handle.</param>
/// <param name="DisplayName">The viewer's display name.</param>
/// <param name="Designations">The viewer's platform designations.</param>
/// <param name="IssuedAtUtc">The UTC timestamp when this session was issued.</param>
/// <param name="ExpiresAtUtc">The UTC timestamp when this session expires.</param>
public sealed record ViewerSessionCookiePayload(
    Guid WorkspaceId,
    Guid ViewerProfileId,
    string PlatformId,
    string PlatformUserId,
    string Login,
    string DisplayName,
    PlatformUserDesignations Designations,
    DateTimeOffset IssuedAtUtc,
    DateTimeOffset ExpiresAtUtc);

/// <summary>
/// Represents the access decision for a Public Viewer Portal page request.
/// </summary>
public enum PortalAccessStatus
{
    /// <summary>
    /// The visitor may view the page in read-only mode without interactive mutations.
    /// </summary>
    AllowedReadOnly = 0,

    /// <summary>
    /// The signed-in viewer may view and perform permitted interactive actions on the page.
    /// </summary>
    AllowedInteractive = 1,

    /// <summary>
    /// Anonymous access is disabled, and the visitor must sign in as a viewer to access the page.
    /// </summary>
    RequireViewerLogin = 2,

    /// <summary>
    /// Access is denied by global feature flags, workspace configuration, or workspace permissions.
    /// </summary>
    Forbidden = 3,

    /// <summary>
    /// No workspace exists for the requested slug.
    /// </summary>
    NotFound = 4,
}

/// <summary>
/// Describes an enabled navigation link rendered in the Public Viewer Portal shell.
/// </summary>
/// <param name="Key">The logical portal page key (for example, <c>polls</c>).</param>
/// <param name="Title">The default display label for the page.</param>
/// <param name="Href">The relative route URL for the page.</param>
/// <param name="ViewPermissionKey">The <see cref="BuiltInPermissionKeys"/> view permission key.</param>
/// <param name="InteractivePermissionKey">The optional <see cref="BuiltInPermissionKeys"/> interactive permission key.</param>
/// <param name="LocalizationKey">The optional localization resource key for the navigation label.</param>
public sealed record PortalPageLink(
    string Key,
    string Title,
    [property: SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "Relative Blazor route href.")]
    [property: SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "Relative Blazor route href.")]
    string Href,
    string ViewPermissionKey,
    string? InteractivePermissionKey = null,
    string? LocalizationKey = null);

/// <summary>
/// Represents a configured OAuth platform available for viewer login or identity linking on a workspace portal.
/// </summary>
/// <param name="PlatformId">The normalized lowercase platform identifier.</param>
/// <param name="DisplayName">The human-readable platform name.</param>
public sealed record PortalOAuthPlatformOption(
    string PlatformId,
    string DisplayName);

/// <summary>
/// Represents the resolved access, viewer identity, navigation, and configuration context for a Public Viewer Portal page.
/// </summary>
/// <param name="Workspace">The resolved workspace entity, or <see langword="null"/> when not found.</param>
/// <param name="Viewer">The active workspace-scoped viewer session, or <see langword="null"/> if anonymous.</param>
/// <param name="LinkedIdentities">The viewer's linked platform identities within <paramref name="Workspace"/>.</param>
/// <param name="AccessStatus">The resolved portal access decision.</param>
/// <param name="CanInteract"><see langword="true"/> when the viewer is allowed to perform the requested interactive action.</param>
/// <param name="AllowAnonymous">Whether anonymous visitors may browse enabled public portal pages in this workspace.</param>
/// <param name="AllowViewerLogin">Whether viewer OAuth sign-in is enabled for this workspace.</param>
/// <param name="AllowViewerActions">Whether interactive viewer actions are enabled globally for this workspace.</param>
/// <param name="EnabledPages">The public portal pages permitted for the current visitor.</param>
/// <param name="AvailableOAuthPlatforms">The OAuth platforms configured for viewer login and linking.</param>
/// <param name="DenialReason">Optional human-readable explanation when access or interaction is denied.</param>
/// <param name="WorkspaceTimeZone">The resolved timezone configured for the workspace.</param>
public sealed record PortalPageContext(
    Workspace? Workspace,
    ViewerSessionCookiePayload? Viewer,
    IReadOnlyList<WorkspaceViewerIdentity> LinkedIdentities,
    PortalAccessStatus AccessStatus,
    bool CanInteract,
    bool AllowAnonymous,
    bool AllowViewerLogin,
    bool AllowViewerActions,
    IReadOnlyList<PortalPageLink> EnabledPages,
    IReadOnlyList<PortalOAuthPlatformOption> AvailableOAuthPlatforms,
    string? DenialReason,
    TimeZoneInfo WorkspaceTimeZone);

/// <summary>
/// Represents the result of evaluating simulcast platform eligibility rules for a viewer's linked identities.
/// </summary>
/// <param name="IsEligible"><see langword="true"/> if the viewer holds a linked identity on an allowed platform (or no restriction applies); otherwise, <see langword="false"/>.</param>
/// <param name="HasPlatformRestriction"><see langword="true"/> when the engagement item restricts participation to specific platforms.</param>
/// <param name="AllowedPlatformIds">The normalized list of allowed platform identifiers.</param>
/// <param name="BadgeText">Optional formatted platform restriction badge label (for example, <c>Twitch Only</c>).</param>
/// <param name="MissingPlatformPrompt">Optional prompt instructing the viewer to link an eligible platform on their profile page.</param>
public sealed record SimulcastPlatformEligibility(
    bool IsEligible,
    bool HasPlatformRestriction,
    IReadOnlyList<string> AllowedPlatformIds,
    string? BadgeText,
    string? MissingPlatformPrompt);

/// <summary>
/// Represents the outcome of a viewer portal sliding-window rate-limit check.
/// </summary>
/// <param name="IsAllowed"><see langword="true"/> if the request is within both viewer and IP limits; otherwise, <see langword="false"/>.</param>
/// <param name="RetryAfter">The remaining cooldown duration before the next request is permitted when <paramref name="IsAllowed"/> is <see langword="false"/>.</param>
public sealed record ViewerPortalRateLimitResult(
    bool IsAllowed,
    TimeSpan? RetryAfter = null);

/// <summary>
/// Provides shared formatting helpers for platform names in Public Viewer Portal badges and buttons.
/// </summary>
internal static class PortalPlatformFormatting
{
    /// <summary>
    /// Formats a normalized platform identifier into a human-readable display name.
    /// </summary>
    /// <param name="platformId">The raw platform identifier.</param>
    /// <returns>The formatted platform display name.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Known platform switch keys are matched in lowercase invariant.")]
    public static string FormatDisplayName(string? platformId)
    {
        if (string.IsNullOrWhiteSpace(platformId))
        {
            return string.Empty;
        }

        string trimmed = platformId.Trim();
        return trimmed.ToLowerInvariant() switch
        {
            "twitch" => "Twitch",
            "kick" => "Kick",
            "youtube" => "YouTube",
            "discord" => "Discord",
            "trovo" => "Trovo",
            "facebook" => "Facebook",
            "tiktok" => "TikTok",
            _ => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(trimmed.ToLowerInvariant()),
        };
    }
}
