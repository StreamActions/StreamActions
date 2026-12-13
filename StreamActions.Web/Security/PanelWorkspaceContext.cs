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

using Microsoft.AspNetCore.Components.Authorization;
using StreamActions.Core.Auth;
using StreamActions.Core.Workspaces;
using System.Security.Claims;

namespace StreamActions.Web.Security;

/// <summary>
/// Scoped <see cref="IPanelWorkspaceContext"/> implementation backed by <see cref="IWorkspaceSessionContext"/>,
/// <see cref="AuthenticationStateProvider"/>, <see cref="IPanelUserStore"/>, and <see cref="IPermissionService"/>.
/// </summary>
public sealed class PanelWorkspaceContext : IPanelWorkspaceContext, IDisposable
{
    /// <summary>
    /// The underlying workspace session context.
    /// </summary>
    private readonly IWorkspaceSessionContext _workspaceSession;

    /// <summary>
    /// The Blazor authentication state provider.
    /// </summary>
    private readonly AuthenticationStateProvider _authenticationStateProvider;

    /// <summary>
    /// Optional panel user store for resolving linked login identities.
    /// </summary>
    private readonly IPanelUserStore? _panelUserStore;

    /// <summary>
    /// Optional permission evaluation service.
    /// </summary>
    private readonly IPermissionService? _permissionService;

    /// <summary>
    /// Indicates whether this instance has been disposed.
    /// </summary>
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="PanelWorkspaceContext"/> class.
    /// </summary>
    /// <param name="workspaceSession">The workspace session context.</param>
    /// <param name="authenticationStateProvider">The Blazor authentication state provider.</param>
    /// <param name="panelUserStore">Optional panel user store.</param>
    /// <param name="permissionService">Optional permission service.</param>
    public PanelWorkspaceContext(
        IWorkspaceSessionContext workspaceSession,
        AuthenticationStateProvider authenticationStateProvider,
        IPanelUserStore? panelUserStore = null,
        IPermissionService? permissionService = null)
    {
        ArgumentNullException.ThrowIfNull(workspaceSession);
        ArgumentNullException.ThrowIfNull(authenticationStateProvider);

        this._workspaceSession = workspaceSession;
        this._authenticationStateProvider = authenticationStateProvider;
        this._panelUserStore = panelUserStore;
        this._permissionService = permissionService;

        this._workspaceSession.WorkspaceChanged += this.OnSessionWorkspaceChanged;
    }

    /// <inheritdoc />
    public Guid? ActiveWorkspaceId => this._workspaceSession.ActiveWorkspaceId;

    /// <inheritdoc />
    public string? ActiveWorkspaceName => this._workspaceSession.ActiveWorkspace?.Workspace.Name;

    /// <inheritdoc />
    public string? ActiveWorkspaceSlug => this._workspaceSession.ActiveWorkspace?.Workspace.Slug;

    /// <inheritdoc />
    public string? PrimaryPlatformId => this._workspaceSession.ActiveWorkspace?.Workspace.PrimaryPlatformId;

    /// <inheritdoc />
    public event EventHandler? WorkspaceChanged;

    /// <inheritdoc />
    public ValueTask InitializeAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);
        return this._workspaceSession.InitializeAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async ValueTask<bool> IsPermissionAllowedAsync(string permissionKey, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        AuthenticationState authState = await this._authenticationStateProvider
            .GetAuthenticationStateAsync()
            .ConfigureAwait(false);
        ClaimsPrincipal principal = authState.User;

        if (principal.Identity?.IsAuthenticated != true
            || AuthClaims.HasTrueClaim(principal, AuthClaims.MfaPendingClaimType))
        {
            return false;
        }

        Guid? workspaceId = this._workspaceSession.ActiveWorkspaceId;
        if (!workspaceId.HasValue || workspaceId.Value == Guid.Empty)
        {
            return false;
        }

        IReadOnlyList<PlatformUserIdentity> actors = await PanelActorResolver
            .ResolveActorsAsync(principal, this._workspaceSession.ActiveWorkspace, this._panelUserStore, cancellationToken)
            .ConfigureAwait(false);

        return await PanelActorResolver
            .IsAnyActorAllowedAsync(this._permissionService, workspaceId.Value, actors, permissionKey, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (this._disposed)
        {
            return;
        }

        this._disposed = true;
        this._workspaceSession.WorkspaceChanged -= this.OnSessionWorkspaceChanged;
    }

    /// <summary>
    /// Relays workspace change notifications from <see cref="_workspaceSession"/>.
    /// </summary>
    /// <param name="sender">The underlying session context.</param>
    /// <param name="args">The event arguments.</param>
    private void OnSessionWorkspaceChanged(object? sender, EventArgs args) =>
        this.WorkspaceChanged?.Invoke(this, args);
}
