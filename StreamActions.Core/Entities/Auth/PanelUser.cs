/*
 * This file is part of StreamActions.
 * Copyright © 2019-2027 StreamActions Team (streamactions.github.io)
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

using StreamActions.Core.Entities.Configuration;

namespace StreamActions.Core.Entities.Auth;

/// <summary>
/// Represents a user account authorized to sign into the StreamActions web panel.
/// </summary>
public sealed class PanelUser
{
    /// <summary>
    /// Gets or sets the unique panel user identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the user's display name.
    /// </summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether this user is the instance root operator.
    /// </summary>
    public bool IsRoot { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this user has global administrator privileges.
    /// </summary>
    public bool IsGlobalAdmin { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether an instance administrator removed this user's MFA credentials and a notice banner is pending.
    /// </summary>
    public bool MfaResetByAdminNoticePending { get; set; }

    /// <summary>
    /// Gets or sets the user's preferred web panel UI theme mode, or <see langword="null"/> to inherit the instance default.
    /// </summary>
    public UiThemeMode? PreferredTheme { get; set; }

    /// <summary>
    /// Gets or sets the user's preferred BCP-47 UI culture code, or <see langword="null"/> to inherit the instance default.
    /// </summary>
    public string? PreferredCulture { get; set; }

    /// <summary>
    /// Gets or sets the application update release tag most recently dismissed by this administrator, or <see langword="null"/> if none.
    /// </summary>
    public string? DismissedAppUpdateVersion { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the user was created.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the number of consecutive failed authentication attempts recorded within the active failure window.
    /// </summary>
    public int FailedAuthAttemptCount { get; set; }

    /// <summary>
    /// Gets or sets the optional UTC timestamp of the most recent failed authentication attempt.
    /// </summary>
    public DateTimeOffset? LastFailedAuthAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the optional UTC timestamp until which authentication attempts for this account are locked out.
    /// </summary>
    public DateTimeOffset? LockedOutUntilUtc { get; set; }
}
