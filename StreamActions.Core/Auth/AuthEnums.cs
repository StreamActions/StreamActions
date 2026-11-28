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

namespace StreamActions.Core.Auth;

/// <summary>
/// Identifies the multi-factor authentication method for a panel user.
/// </summary>
public enum MfaMethod
{
    /// <summary>
    /// WebAuthn passkey / hardware security key.
    /// </summary>
    Passkey = 0,

    /// <summary>
    /// Time-based one-time password (TOTP) authenticator.
    /// </summary>
    Totp = 1,
}

/// <summary>
/// Defines the instance-wide policy governing platform OAuth application credentials.
/// </summary>
public enum InstanceOAuthAppPolicy
{
    /// <summary>
    /// All workspaces must use the instance-wide OAuth application credentials.
    /// </summary>
    InstanceOnly = 0,

    /// <summary>
    /// Workspaces use the instance-wide OAuth application by default, with an optional per-workspace override when permitted.
    /// </summary>
    InstanceWithOptionalOverride = 1,

    /// <summary>
    /// Panel sign-in, linking, and step-up flows use the instance-wide OAuth application, while workspace broadcaster and bot API OAuth flows require streamer-supplied OAuth application credentials.
    /// </summary>
    InstanceLoginWithStreamerApiOAuth = 2,

    /// <summary>
    /// Workspaces must supply their own OAuth application credentials and never fall back to instance credentials.
    /// </summary>
    RequireStreamerOAuthApp = 3,
}

/// <summary>
/// Defines the instance-wide policy governing bot chat account credentials.
/// </summary>
public enum InstanceBotAccountPolicy
{
    /// <summary>
    /// All workspaces use the instance default bot account.
    /// </summary>
    DefaultOnly = 0,

    /// <summary>
    /// Workspaces use the instance default bot account unless permitted to connect a custom bot account.
    /// </summary>
    DefaultWithOptionalOverride = 1,

    /// <summary>
    /// Workspaces must connect their own bot account and cannot use an instance default bot account.
    /// </summary>
    RequireStreamerBotAccount = 2,
}

/// <summary>
/// Defines whether external OpenID Connect providers may be used to sign into the web panel.
/// </summary>
public enum ExternalOidcLoginMode
{
    /// <summary>
    /// External OIDC login is allowed alongside platform OAuth login.
    /// </summary>
    Allowed = 0,

    /// <summary>
    /// External OIDC login is disabled.
    /// </summary>
    Disabled = 1,

    /// <summary>
    /// External OIDC login is required for panel authentication.
    /// </summary>
    Required = 2,
}

/// <summary>
/// Defines the availability policy for a multi-factor authentication method.
/// </summary>
public enum MfaMethodAvailability
{
    /// <summary>
    /// The MFA method is allowed for enrollment and verification.
    /// </summary>
    Allowed = 0,

    /// <summary>
    /// The MFA method is disabled and may not be enrolled or used for verification.
    /// </summary>
    Disabled = 1,

    /// <summary>
    /// The MFA method is required by policy.
    /// </summary>
    Required = 2,
}

/// <summary>
/// Defines which panel user roles are required to have MFA enrolled before accessing the web panel.
/// </summary>
public enum PanelLoginMfaRequirement
{
    /// <summary>
    /// MFA enrollment is optional at login unless the user already has MFA enrolled.
    /// </summary>
    Optional = 0,

    /// <summary>
    /// MFA is required for the instance root operator, global administrators, and workspace owners (streamers).
    /// </summary>
    RequiredForRootAndStreamers = 1,

    /// <summary>
    /// MFA is required for root, global administrators, workspace owners, and moderators.
    /// </summary>
    RequiredForModerators = 2,

    /// <summary>
    /// MFA is required for all panel users.
    /// </summary>
    RequiredForAll = 3,
}

/// <summary>
/// Defines whether sensitive actions require recent MFA verification ("Sudo Mode" step-up elevation).
/// </summary>
public enum StepUpSudoPolicy
{
    /// <summary>
    /// Step-up MFA elevation is optional for sensitive actions.
    /// </summary>
    Optional = 0,

    /// <summary>
    /// Step-up MFA verification within the elevation window is required before performing sensitive actions.
    /// </summary>
    Required = 1,
}

/// <summary>
/// Defines the authentication readiness status of an accessible workspace for the current user session.
/// </summary>
public enum WorkspaceSessionAuthStatus
{
    /// <summary>
    /// The workspace meets all authentication requirements and is ready for active use.
    /// </summary>
    Ready = 0,

    /// <summary>
    /// The workspace requires signing in via an external OpenID Connect provider before activation.
    /// </summary>
    RequiresOidcReauth = 1,

    /// <summary>
    /// The workspace requires multi-factor authentication verification before activation.
    /// </summary>
    RequiresMfaChallenge = 2,
}
