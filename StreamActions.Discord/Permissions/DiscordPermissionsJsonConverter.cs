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

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StreamActions.Discord.Permissions;

/// <summary>
/// Converts <see cref="DiscordPermissions"/> values to and from Discord's decimal string or integer JSON representation.
/// </summary>
public sealed class DiscordPermissionsJsonConverter : JsonConverter<DiscordPermissions>
{
    #region Public Methods

    /// <summary>
    /// Reads a <see cref="DiscordPermissions"/> value from JSON.
    /// </summary>
    /// <param name="reader">The UTF-8 JSON reader.</param>
    /// <param name="typeToConvert">The target type.</param>
    /// <param name="options">The serializer options.</param>
    /// <returns>The parsed <see cref="DiscordPermissions"/> bitmask.</returns>
    /// <exception cref="JsonException">The JSON token is not a valid permission string or unsigned integer.</exception>
    public override DiscordPermissions Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            string? raw = reader.GetString();
            if (string.IsNullOrWhiteSpace(raw))
            {
                return DiscordPermissions.None;
            }

            if (ulong.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out ulong parsed))
            {
                return (DiscordPermissions)parsed;
            }

            throw new JsonException($"Invalid Discord permissions string '{raw}'.");
        }

        if (reader.TokenType == JsonTokenType.Number && reader.TryGetUInt64(out ulong numeric))
        {
            return (DiscordPermissions)numeric;
        }

        throw new JsonException($"Unexpected token '{reader.TokenType}' when reading DiscordPermissions.");
    }

    /// <summary>
    /// Writes a <see cref="DiscordPermissions"/> value as a decimal string in JSON.
    /// </summary>
    /// <param name="writer">The UTF-8 JSON writer.</param>
    /// <param name="value">The permission flags to serialize.</param>
    /// <param name="options">The serializer options.</param>
    public override void Write(Utf8JsonWriter writer, DiscordPermissions value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(((ulong)value).ToString(CultureInfo.InvariantCulture));
    }

    #endregion Public Methods
}
