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

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Security;
using StreamActions.Web.Overlays;

namespace StreamActions.Web.Hubs;

/// <summary>
/// Anonymous SignalR hub (<c>/hubs/overlay</c>) serving live standalone browser-source overlay renderers.
/// Authentication is performed explicitly via <see cref="JoinOverlayAsync"/> using either a scoped <c>overlay:view</c>
/// verifier token or a short-lived <c>StreamActions.OverlaySession</c> cookie, never requiring a panel login cookie.
/// </summary>
[AllowAnonymous]
public sealed class OverlayHub : Hub<IOverlayClient>
{
    /// <summary>
    /// <see cref="HubCallerContext.Items"/> key storing the authenticated overlay identifier for the connection.
    /// </summary>
    private const string _authenticatedOverlayIdKey = "StreamActions.OverlayHub.OverlayId";

    /// <summary>
    /// <see cref="HubCallerContext.Items"/> key storing the authenticated workspace identifier for the connection.
    /// </summary>
    private const string _authenticatedWorkspaceIdKey = "StreamActions.OverlayHub.WorkspaceId";

    /// <summary>
    /// Service provider for resolving overlay, workspace, verifier token, and live data services.
    /// </summary>
    private readonly IServiceProvider _serviceProvider;

    /// <summary>
    /// Live renderer presence and visibility tracker.
    /// </summary>
    private readonly IOverlayPresenceTracker _presenceTracker;

    /// <summary>
    /// Overlay session cookie validator.
    /// </summary>
    private readonly OverlaySessionCookieService _sessionCookieService;

    /// <summary>
    /// Initializes a new instance of the <see cref="OverlayHub"/> class.
    /// </summary>
    /// <param name="serviceProvider">The application service provider.</param>
    /// <param name="presenceTracker">The live overlay presence tracker.</param>
    /// <param name="sessionCookieService">The overlay session cookie validator.</param>
    public OverlayHub(
        IServiceProvider serviceProvider,
        IOverlayPresenceTracker presenceTracker,
        OverlaySessionCookieService sessionCookieService)
    {
        ArgumentNullException.ThrowIfNull(serviceProvider);
        ArgumentNullException.ThrowIfNull(presenceTracker);
        ArgumentNullException.ThrowIfNull(sessionCookieService);

        this._serviceProvider = serviceProvider;
        this._presenceTracker = presenceTracker;
        this._sessionCookieService = sessionCookieService;
    }

    /// <summary>
    /// Gets the SignalR group name scoped to a single overlay.
    /// </summary>
    /// <param name="overlayId">The overlay identifier.</param>
    /// <returns>The SignalR group name.</returns>
    public static string OverlayGroupName(Guid overlayId) => $"overlay:{overlayId:N}";

    /// <summary>
    /// Gets the SignalR group name scoped to all overlays within a workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <returns>The SignalR group name.</returns>
    public static string WorkspaceGroupName(Guid workspaceId) => $"overlay-ws:{workspaceId:N}";

    /// <summary>
    /// Authenticates the caller via <paramref name="verifierToken"/> or <c>StreamActions.OverlaySession</c> cookie,
    /// joins the overlay and workspace SignalR groups, registers presence telemetry, and returns the initial <see cref="OverlaySnapshotDto"/>.
    /// </summary>
    /// <param name="overlayId">The target overlay identifier.</param>
    /// <param name="verifierToken">Optional raw <c>overlay:view</c> verifier token from the renderer fragment.</param>
    /// <param name="isEditorPreview">Whether the caller is a sandboxed panel editor preview (excluded from live visible counts).</param>
    /// <returns>The initial <see cref="OverlaySnapshotDto"/> for rendering.</returns>
    /// <exception cref="HubException">Thrown when <paramref name="overlayId"/> is invalid, not found, or fails authentication.</exception>
    public async Task<OverlaySnapshotDto> JoinOverlayAsync(
        Guid overlayId,
        string? verifierToken = null,
        bool isEditorPreview = false)
    {
        if (overlayId == Guid.Empty)
        {
            throw new HubException("Invalid overlay identifier.");
        }

        CancellationToken ct = this.Context.ConnectionAborted;
        (WorkspaceOverlay Overlay, Workspace? Workspace)? resolved = await OverlayResolverHelper
            .ResolveOverlayByIdAsync(this._serviceProvider, overlayId, ct)
            .ConfigureAwait(false) ?? throw new HubException("Overlay was not found.");
        (WorkspaceOverlay overlay, Workspace? workspace) = resolved.Value;
        await this.AuthorizeConnectionAsync(overlay, verifierToken, ct).ConfigureAwait(false);

        this.Context.Items[_authenticatedOverlayIdKey] = overlay.Id;
        this.Context.Items[_authenticatedWorkspaceIdKey] = overlay.WorkspaceId;

        await this.Groups
            .AddToGroupAsync(this.Context.ConnectionId, OverlayGroupName(overlay.Id), ct)
            .ConfigureAwait(false);
        await this.Groups
            .AddToGroupAsync(this.Context.ConnectionId, WorkspaceGroupName(overlay.WorkspaceId), ct)
            .ConfigureAwait(false);

        await this._presenceTracker
            .RegisterConnectionAsync(
                this.Context.ConnectionId,
                overlay.WorkspaceId,
                overlay.Id,
                isVisible: true,
                isProgramActive: true,
                isEditorPreview: isEditorPreview,
                cancellationToken: ct)
            .ConfigureAwait(false);

        return await OverlayResolverHelper
            .BuildSnapshotAsync(this._serviceProvider, overlay, workspace, ct)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Returns the latest <see cref="OverlaySnapshotDto"/> for an authenticated overlay connection.
    /// </summary>
    /// <param name="overlayId">The overlay identifier.</param>
    /// <returns>The current <see cref="OverlaySnapshotDto"/>.</returns>
    /// <exception cref="HubException">Thrown when the caller is not authorized for <paramref name="overlayId"/> or the overlay no longer exists.</exception>
    public async Task<OverlaySnapshotDto> GetOverlaySnapshotAsync(Guid overlayId)
    {
        if (overlayId == Guid.Empty)
        {
            throw new HubException("Invalid overlay identifier.");
        }

        CancellationToken ct = this.Context.ConnectionAborted;
        (WorkspaceOverlay Overlay, Workspace? Workspace)? resolved = await OverlayResolverHelper
            .ResolveOverlayByIdAsync(this._serviceProvider, overlayId, ct)
            .ConfigureAwait(false) ?? throw new HubException("Overlay was not found.");
        (WorkspaceOverlay overlay, Workspace? workspace) = resolved.Value;
        this.EnsureConnectionAuthorizedForOverlay(overlay);

        return await OverlayResolverHelper
            .BuildSnapshotAsync(this._serviceProvider, overlay, workspace, ct)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Reports renderer visibility and OBS program-active status for the current connection.
    /// </summary>
    /// <param name="overlayId">The overlay identifier.</param>
    /// <param name="isVisible">Whether the browser source or document is visible.</param>
    /// <param name="isProgramActive">Whether the OBS source is active on program output.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous telemetry update.</returns>
    /// <exception cref="HubException">Thrown when the caller is not joined to <paramref name="overlayId"/>.</exception>
    public async Task ReportVisibilityAsync(Guid overlayId, bool isVisible, bool isProgramActive)
    {
        if (!this.IsJoinedOverlay(overlayId))
        {
            throw new HubException("Connection is not authenticated for the specified overlay.");
        }

        await this._presenceTracker
            .UpdateVisibilityAsync(
                this.Context.ConnectionId,
                overlayId,
                isVisible,
                isProgramActive,
                this.Context.ConnectionAborted)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Acknowledges completion of an active queued announcement item from the live renderer.
    /// </summary>
    /// <param name="overlayId">The overlay identifier.</param>
    /// <param name="itemId">The completed announcement queue item identifier.</param>
    /// <returns><see langword="true"/> if an active item transitioned to completed; otherwise <see langword="false"/>.</returns>
    /// <exception cref="HubException">Thrown when the caller is not joined to <paramref name="overlayId"/>.</exception>
    public async Task<bool> AcknowledgeAlertCompletedAsync(Guid overlayId, Guid itemId)
    {
        if (!this.IsJoinedOverlay(overlayId)
            || !this.Context.Items.TryGetValue(_authenticatedWorkspaceIdKey, out object? wsObj)
            || wsObj is not Guid workspaceId)
        {
            throw new HubException("Connection is not authenticated for the specified overlay.");
        }

        if (itemId == Guid.Empty)
        {
            return false;
        }

        IAnnouncementQueueService? queueService = this._serviceProvider.GetService<IAnnouncementQueueService>();
        return queueService is not null
            && await queueService
                .AcknowledgePlaybackCompletedAsync(workspaceId, itemId, this.Context.ConnectionAborted)
                .ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        await this._presenceTracker
            .UnregisterConnectionAsync(this.Context.ConnectionId, CancellationToken.None)
            .ConfigureAwait(false);

        await base.OnDisconnectedAsync(exception).ConfigureAwait(false);
    }

    /// <summary>
    /// Validates caller authorization via explicit <paramref name="verifierToken"/> or <c>StreamActions.OverlaySession</c> cookie.
    /// </summary>
    /// <param name="overlay">The target overlay entity.</param>
    /// <param name="verifierToken">Optional raw verifier token.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="Task"/> completing when authorized.</returns>
    /// <exception cref="HubException">Thrown when authentication fails.</exception>
    private async Task AuthorizeConnectionAsync(
        WorkspaceOverlay overlay,
        string? verifierToken,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(verifierToken))
        {
            IVerifierTokenService? tokenService = this._serviceProvider.GetService<IVerifierTokenService>() ?? throw new HubException("Verifier token service is unavailable.");
            VerifierTokenValidationResult validation = await tokenService
                .ValidateTokenAsync(
                    overlay.WorkspaceId,
                    verifierToken,
                    VerifierTokenScopes.OverlayView,
                    overlay.Id,
                    cancellationToken)
                .ConfigureAwait(false);

            if (!validation.IsValid)
            {
                throw new HubException(validation.ErrorMessage ?? "Invalid or unauthorized overlay verifier token.");
            }

            return;
        }

        HttpContext? httpContext = this.Context.GetHttpContext();
        if (httpContext is not null)
        {
            OverlaySessionCookiePayload? sessionPayload = this._sessionCookieService
                .ReadFromRequest(httpContext.Request, overlay.Id);
            if (sessionPayload is not null && sessionPayload.WorkspaceId == overlay.WorkspaceId)
            {
                return;
            }
        }

        throw new HubException("Valid verifier token or overlay session cookie is required.");
    }

    /// <summary>
    /// Ensures the connection is already joined to <paramref name="overlay"/> or presents a valid session cookie for it.
    /// </summary>
    /// <param name="overlay">The target overlay entity.</param>
    /// <exception cref="HubException">Thrown when unauthorized.</exception>
    private void EnsureConnectionAuthorizedForOverlay(WorkspaceOverlay overlay)
    {
        if (this.IsJoinedOverlay(overlay.Id))
        {
            return;
        }

        HttpContext? httpContext = this.Context.GetHttpContext();
        if (httpContext is not null)
        {
            OverlaySessionCookiePayload? sessionPayload = this._sessionCookieService
                .ReadFromRequest(httpContext.Request, overlay.Id);
            if (sessionPayload is not null && sessionPayload.WorkspaceId == overlay.WorkspaceId)
            {
                this.Context.Items[_authenticatedOverlayIdKey] = overlay.Id;
                this.Context.Items[_authenticatedWorkspaceIdKey] = overlay.WorkspaceId;
                return;
            }
        }

        throw new HubException("Connection is not authenticated for the specified overlay.");
    }

    /// <summary>
    /// Checks whether this connection was previously authenticated for <paramref name="overlayId"/>.
    /// </summary>
    /// <param name="overlayId">The overlay identifier.</param>
    /// <returns><see langword="true"/> if authenticated for <paramref name="overlayId"/>; otherwise <see langword="false"/>.</returns>
    private bool IsJoinedOverlay(Guid overlayId) =>
        overlayId != Guid.Empty
        && this.Context.Items.TryGetValue(_authenticatedOverlayIdKey, out object? idObj)
        && idObj is Guid joinedOverlayId
        && joinedOverlayId == overlayId;
}
