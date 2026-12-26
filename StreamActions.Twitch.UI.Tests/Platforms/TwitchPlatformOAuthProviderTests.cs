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

using FluentAssertions;
using StreamActions.Twitch.UI.Platforms;
using Xunit;

namespace StreamActions.Twitch.UI.Tests.Platforms;

/// <summary>
/// Unit tests for <see cref="TwitchPlatformOAuthProvider"/> default scope metadata.
/// </summary>
public sealed class TwitchPlatformOAuthProviderTests
{
    #region DefaultBroadcasterScopes

    /// <summary>
    /// Verifies that <see cref="TwitchPlatformOAuthProvider.DefaultBroadcasterScopes"/> includes the EventSub chat
    /// and suspicious-user scopes alongside the core broadcaster scopes.
    /// </summary>
    [Fact]
    [Trait("Member", "DefaultBroadcasterScopes")]
    public void DefaultBroadcasterScopesIncludesChatAndSuspiciousUserEventSubScopes()
    {
        TwitchPlatformOAuthProvider provider = new();

        _ = provider.DefaultBroadcasterScopes.Should().Contain(
        [
            "openid",
            "user:read:email",
            "channel:bot",
            "chat:read",
            "chat:edit",
            "user:read:chat",
            "moderator:manage:banned_users",
            "moderator:manage:chat_messages",
            "moderator:read:suspicious_users",
        ]);
    }

    #endregion DefaultBroadcasterScopes
}
