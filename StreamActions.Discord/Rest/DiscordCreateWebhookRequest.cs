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

using System.Text.Json.Serialization;

namespace StreamActions.Discord.Rest;

/// <summary>
/// Request payload for creating a channel webhook (<c>POST /channels/{channel_id}/webhooks</c>).
/// </summary>
public sealed record DiscordCreateWebhookRequest
{
    #region Public Properties

    /// <summary>
    /// Gets the optional base64-encoded avatar image data URI for the webhook.
    /// </summary>
    [JsonPropertyName("avatar")]
    public string? Avatar { get; init; }

    /// <summary>
    /// Gets the webhook display name (1 to 80 characters).
    /// </summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    #endregion Public Properties
}
