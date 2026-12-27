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

using System.Text.Json;
using System.Text.Json.Serialization;

namespace StreamActions.Discord.Permissions;

/// <summary>
/// Converts nullable <see cref="DiscordPermissions"/> values to and from Discord's decimal string or integer JSON representation.
/// </summary>
public sealed class DiscordNullablePermissionsJsonConverter : JsonConverter<DiscordPermissions?>
{
    #region Private Fields

    /// <summary>
    /// Inner non-nullable converter instance.
    /// </summary>
    private static readonly DiscordPermissionsJsonConverter _inner = new();

    #endregion Private Fields

    #region Public Methods

    /// <summary>
    /// Reads a nullable <see cref="DiscordPermissions"/> value from JSON.
    /// </summary>
    /// <param name="reader">The UTF-8 JSON reader.</param>
    /// <param name="typeToConvert">The target type.</param>
    /// <param name="options">The serializer options.</param>
    /// <returns>The parsed <see cref="DiscordPermissions"/> value, or <see langword="null"/>.</returns>
    public override DiscordPermissions? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return null;
        }

        return _inner.Read(ref reader, typeof(DiscordPermissions), options);
    }

    /// <summary>
    /// Writes a nullable <see cref="DiscordPermissions"/> value as a decimal string or JSON <see langword="null"/>.
    /// </summary>
    /// <param name="writer">The UTF-8 JSON writer.</param>
    /// <param name="value">The nullable permission flags to serialize.</param>
    /// <param name="options">The serializer options.</param>
    public override void Write(Utf8JsonWriter writer, DiscordPermissions? value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        if (!value.HasValue)
        {
            writer.WriteNullValue();
            return;
        }

        _inner.Write(writer, value.Value, options);
    }

    #endregion Public Methods
}
