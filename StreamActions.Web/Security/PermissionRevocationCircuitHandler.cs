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
using Microsoft.AspNetCore.Components.Server.Circuits;
using StreamActions.Core.Auth;
using StreamActions.Core.Workspaces;
using System.Security.Claims;

namespace StreamActions.Web.Security;

/// <summary>
/// Blazor Server <see cref="CircuitHandler"/> that subscribes to permission invalidation and session revocation events
/// and triggers live circuit revalidation when the active user's permissions or session change.
/// </summary>
internal sealed class PermissionRevocationCircuitHandler : CircuitHandler, IDisposable
{
    /// <summary>
    /// Optional in-process event bus publishing permission and session revocation events.
    /// </summary>
    private readonly IEventBus? _eventBus;

    /// <summary>
    /// Authentication state provider for the current Blazor circuit.
    /// </summary>
    private readonly AuthenticationStateProvider _authenticationStateProvider;

    /// <summary>
    /// Optional workspace session context for the current Blazor circuit.
    /// </summary>
    private readonly IWorkspaceSessionContext? _workspaceSessionContext;

    /// <summary>
    /// Subscription handle for <see cref="PermissionsInvalidatedEvent"/> notifications.
    /// </summary>
    private IDisposable? _permissionsSubscription;

    /// <summary>
    /// Subscription handle for <see cref="UserSessionsRevokedEvent"/> notifications.
    /// </summary>
    private IDisposable? _sessionSubscription;

    /// <summary>
    /// Initializes a new instance of the <see cref="PermissionRevocationCircuitHandler"/> class.
    /// </summary>
    /// <param name="authenticationStateProvider">The authentication state provider.</param>
    /// <param name="eventBus">Optional in-process event bus.</param>
    /// <param name="workspaceSessionContext">Optional workspace session context.</param>
    public PermissionRevocationCircuitHandler(
        AuthenticationStateProvider authenticationStateProvider,
        IEventBus? eventBus = null,
        IWorkspaceSessionContext? workspaceSessionContext = null)
    {
        ArgumentNullException.ThrowIfNull(authenticationStateProvider);
        this._authenticationStateProvider = authenticationStateProvider;
        this._eventBus = eventBus;
        this._workspaceSessionContext = workspaceSessionContext;
    }

    /// <inheritdoc />
    public override Task OnCircuitOpenedAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        if (this._eventBus is not null)
        {
            this._permissionsSubscription ??= this._eventBus.Subscribe<PermissionsInvalidatedEvent>(
                this.HandlePermissionsInvalidatedAsync);
            this._sessionSubscription ??= this._eventBus.Subscribe<UserSessionsRevokedEvent>(
                this.HandleUserSessionsRevokedAsync);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public override Task OnCircuitClosedAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        this.Dispose();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        this._permissionsSubscription?.Dispose();
        this._permissionsSubscription = null;
        this._sessionSubscription?.Dispose();
        this._sessionSubscription = null;
    }

    /// <summary>
    /// Handles <see cref="PermissionsInvalidatedEvent"/> notifications by refreshing workspace access and revalidating circuit state.
    /// </summary>
    /// <param name="evt">The permission invalidation event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous handling operation.</returns>
    private async ValueTask HandlePermissionsInvalidatedAsync(
        PermissionsInvalidatedEvent evt,
        CancellationToken cancellationToken)
    {
        if (this._workspaceSessionContext is not null
            && (!evt.WorkspaceId.HasValue || evt.WorkspaceId.Value == this._workspaceSessionContext.ActiveWorkspaceId))
        {
            await this._workspaceSessionContext.RefreshAsync(cancellationToken).ConfigureAwait(false);
        }

        if (this._authenticationStateProvider is RevalidatingPanelAuthenticationStateProvider revalidatingProvider)
        {
            await revalidatingProvider.ForceRevalidateAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Handles <see cref="UserSessionsRevokedEvent"/> notifications by forcing revalidation when the circuit's user session was revoked.
    /// </summary>
    /// <param name="evt">The session revocation event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous handling operation.</returns>
    private async ValueTask HandleUserSessionsRevokedAsync(
        UserSessionsRevokedEvent evt,
        CancellationToken cancellationToken)
    {
        AuthenticationState authState = await this._authenticationStateProvider
            .GetAuthenticationStateAsync()
            .ConfigureAwait(false);
        ClaimsPrincipal user = authState.User;

        if (AuthClaims.GetPanelUserId(user) != evt.PanelUserId)
        {
            return;
        }

        if (evt.ExcludedSessionId.HasValue && AuthClaims.GetSessionId(user) == evt.ExcludedSessionId.Value)
        {
            return;
        }

        if (this._authenticationStateProvider is RevalidatingPanelAuthenticationStateProvider revalidatingProvider)
        {
            await revalidatingProvider.ForceRevalidateAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}
