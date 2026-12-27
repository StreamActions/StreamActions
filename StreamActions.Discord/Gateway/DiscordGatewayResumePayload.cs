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

using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json.Serialization;

namespace StreamActions.Discord.Gateway;

/// <summary>
/// Represents the <c>RESUME</c> (opcode 6) payload sent to replay missed events after a disconnect.
/// </summary>
public sealed record DiscordGatewayResumePayload
{
    #region Public Properties

    /// <summary>
    /// Gets the last sequence number received before disconnecting.
    /// </summary>
    [JsonPropertyName("seq")]
    public long? Sequence { get; init; }

    /// <summary>
    /// Gets the Gateway session ID obtained from <c>READY</c>.
    /// </summary>
    [JsonPropertyName("session_id")]
    public string? SessionId { get; init; }

    /// <summary>
    /// Gets the bot authentication token.
    /// </summary>
    [JsonPropertyName("token")]
    public string? Token { get; init; }

    #endregion Public Properties

    #region Private Methods

    /// <summary>
    /// Formats record members into <paramref name="builder"/>, redacting the bot token.
    /// </summary>
    /// <param name="builder">The <see cref="StringBuilder"/> to append to.</param>
    /// <returns><see langword="true"/>.</returns>
    [SuppressMessage("CodeQuality", "IDE0051:Remove unused private members", Justification = "Called by compiler-generated record ToString().")]
    private bool PrintMembers(StringBuilder builder)
    {
        _ = builder.Append(nameof(this.SessionId)).Append(" = ").Append(this.SessionId);
        _ = builder.Append(", ").Append(nameof(this.Sequence)).Append(" = ").Append(this.Sequence);
        _ = builder.Append(", ").Append(nameof(this.Token)).Append(" = ").Append(string.IsNullOrEmpty(this.Token) ? "[EMPTY]" : "[REDACTED]");
        return true;
    }

    #endregion Private Methods
}
