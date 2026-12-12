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
using Microsoft.AspNetCore.Components.Server;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using StreamActions.Core.Auth;
using StreamActions.Core.Entities.Auth;
using System.Security.Claims;

namespace StreamActions.Web.Security;

/// <summary>
/// Server authentication state provider that periodically revalidates active panel sessions and user accounts
/// and supports immediate forced revalidation when session or permission revocation events occur.
/// </summary>
internal sealed class RevalidatingPanelAuthenticationStateProvider : RevalidatingServerAuthenticationStateProvider
{
    /// <summary>
    /// Scope factory used to resolve scoped session and user stores during background revalidation.
    /// </summary>
    private readonly IServiceScopeFactory _scopeFactory;

    /// <summary>
    /// Initializes a new instance of the <see cref="RevalidatingPanelAuthenticationStateProvider"/> class.
    /// </summary>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <param name="scopeFactory">The DI scope factory.</param>
    public RevalidatingPanelAuthenticationStateProvider(
        ILoggerFactory loggerFactory,
        IServiceScopeFactory scopeFactory)
        : base(loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        this._scopeFactory = scopeFactory;
    }

    /// <inheritdoc />
    protected override TimeSpan RevalidationInterval => TimeSpan.FromMinutes(1);

    /// <summary>
    /// Immediately revalidates the current authentication state and updates Blazor circuit subscribers if revoked or invalidated.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous revalidation operation.</returns>
    internal async Task ForceRevalidateAsync(CancellationToken cancellationToken = default)
    {
        AuthenticationState currentState = await this.GetAuthenticationStateAsync().ConfigureAwait(false);
        bool isValid = await this.ValidateAuthenticationStateAsync(currentState, cancellationToken).ConfigureAwait(false);

        if (!isValid)
        {
            ClaimsPrincipal anonymous = new(new ClaimsIdentity());
            this.SetAuthenticationState(Task.FromResult(new AuthenticationState(anonymous)));
            return;
        }

        this.NotifyAuthenticationStateChanged(Task.FromResult(currentState));
    }

    /// <inheritdoc />
    protected override async Task<bool> ValidateAuthenticationStateAsync(
        AuthenticationState authenticationState,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(authenticationState);

        ClaimsPrincipal principal = authenticationState.User;
        if (principal.Identity?.IsAuthenticated != true)
        {
            return false;
        }

        Guid? sessionId = AuthClaims.GetSessionId(principal);
        Guid? panelUserId = AuthClaims.GetPanelUserId(principal);

        IServiceScope scope = this._scopeFactory.CreateScope();
        try
        {
            if (sessionId.HasValue)
            {
                IPanelSessionService? sessionService = scope.ServiceProvider.GetService<IPanelSessionService>();
                if (sessionService is not null)
                {
                    bool valid = await sessionService
                        .IsSessionValidAsync(sessionId.Value, panelUserId, cancellationToken)
                        .ConfigureAwait(false);
                    if (!valid)
                    {
                        return false;
                    }
                }
            }

            if (panelUserId.HasValue)
            {
                IPanelUserStore? userStore = scope.ServiceProvider.GetService<IPanelUserStore>();
                if (userStore is not null)
                {
                    PanelUser? user = await userStore
                        .GetByIdAsync(panelUserId.Value, cancellationToken)
                        .ConfigureAwait(false);
                    if (user is null)
                    {
                        return false;
                    }
                }
            }

            return true;
        }
        finally
        {
            if (scope is IAsyncDisposable asyncDisposable)
            {
                await asyncDisposable.DisposeAsync().ConfigureAwait(false);
            }
            else
            {
                scope.Dispose();
            }
        }
    }
}
