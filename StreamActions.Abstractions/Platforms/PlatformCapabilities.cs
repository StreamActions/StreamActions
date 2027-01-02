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

namespace StreamActions.Abstractions.Platforms;

/// <summary>
/// Flags describing the capabilities supported by a chat or streaming platform integration.
/// </summary>
[Flags]
public enum PlatformCapabilities
{
    /// <summary>
    /// No capabilities declared.
    /// </summary>
    None = 0,

    /// <summary>
    /// Platform can serve as a primary workspace anchor.
    /// </summary>
    PrimaryWorkspace = 1 << 0,

    /// <summary>
    /// Platform can be attached as a workspace add-on.
    /// </summary>
    WorkspaceAddon = 1 << 1,

    /// <summary>
    /// Platform supports real-time chat messaging.
    /// </summary>
    Chat = 1 << 2,

    /// <summary>
    /// Platform supports loyalty points or channel redemptions.
    /// </summary>
    Loyalty = 1 << 3,

    /// <summary>
    /// Platform supports webhook or EventSub-style event subscriptions.
    /// </summary>
    EventSub = 1 << 4,

    /// <summary>
    /// Platform supports native slash commands.
    /// </summary>
    SlashCommands = 1 << 5,

    /// <summary>
    /// Platform supports channel moderation actions.
    /// </summary>
    Moderation = 1 << 6,

    /// <summary>
    /// Platform supports live broadcasting and stream online or offline lifecycle states.
    /// </summary>
    Streaming = 1 << 7,

    /// <summary>
    /// Platform supports opt-in platform-managed sharding coordinated across source nodes.
    /// </summary>
    PlatformManagedSharding = 1 << 8,

    /// <summary>
    /// Platform supports dynamic scaling of platform-managed shard counts at runtime.
    /// </summary>
    DynamicPlatformShardScaling = 1 << 9,

    /// <summary>
    /// Platform supports inbound webhook event delivery as a shard transport.
    /// </summary>
    WebhookTransport = 1 << 10,
}

