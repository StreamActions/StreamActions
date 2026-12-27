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

using StreamActions.Discord.Exceptions;

namespace StreamActions.Discord.Gateway;

/// <summary>
/// Enforces Discord Gateway intent policy constraints, rejecting <see cref="DiscordGatewayIntents.GuildPresences"/> and requiring explicit opt-in for <see cref="DiscordGatewayIntents.MessageContent"/>.
/// </summary>
public static class DiscordGatewayIntentValidator
{
    #region Public Methods

    /// <summary>
    /// Validates the requested <see cref="DiscordGatewayIntents"/> bitmask against SDK policy.
    /// </summary>
    /// <param name="intents">The requested Gateway intents.</param>
    /// <param name="allowMessageContentIntent">Whether the caller explicitly opted in to <see cref="DiscordGatewayIntents.MessageContent"/>.</param>
    /// <returns>The validated <see cref="DiscordGatewayIntents"/> value.</returns>
    /// <exception cref="DiscordGatewayException">
    /// <paramref name="intents"/> includes disallowed <see cref="DiscordGatewayIntents.GuildPresences"/>, or includes <see cref="DiscordGatewayIntents.MessageContent"/> without <paramref name="allowMessageContentIntent"/> set to <see langword="true"/>.
    /// </exception>
    public static DiscordGatewayIntents Validate(DiscordGatewayIntents intents, bool allowMessageContentIntent = false)
    {
        if ((intents & DiscordGatewayIntents.GuildPresences) != 0)
        {
            throw new DiscordGatewayException(
                (int)DiscordGatewayCloseCodes.DisallowedIntents,
                "The GuildPresences (1 << 8) Gateway intent is rejected by policy.");
        }

        if ((intents & DiscordGatewayIntents.MessageContent) != 0 && !allowMessageContentIntent)
        {
            throw new DiscordGatewayException(
                (int)DiscordGatewayCloseCodes.DisallowedIntents,
                "The MessageContent (1 << 15) Gateway intent is opt-in and requires AllowMessageContentIntent = true.");
        }

        return intents;
    }

    #endregion Public Methods
}
