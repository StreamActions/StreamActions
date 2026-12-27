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

namespace StreamActions.Discord.Components;

/// <summary>
/// Identifies the Discord message component type discriminator.
/// </summary>
public enum DiscordComponentTypes
{
    /// <summary>
    /// A container for other components.
    /// </summary>
    ActionRow = 1,

    /// <summary>
    /// A clickable button component.
    /// </summary>
    Button = 2,

    /// <summary>
    /// A select menu for picking from defined text options.
    /// </summary>
    StringSelect = 3,

    /// <summary>
    /// A text input component for modals.
    /// </summary>
    TextInput = 4,

    /// <summary>
    /// A select menu for users.
    /// </summary>
    UserSelect = 5,

    /// <summary>
    /// A select menu for roles.
    /// </summary>
    RoleSelect = 6,

    /// <summary>
    /// A select menu for users and roles.
    /// </summary>
    MentionableSelect = 7,

    /// <summary>
    /// A select menu for channels.
    /// </summary>
    ChannelSelect = 8
}
