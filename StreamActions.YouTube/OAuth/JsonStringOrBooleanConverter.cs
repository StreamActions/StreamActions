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

namespace StreamActions.YouTube.OAuth;

/// <summary>
/// Converts either a JSON boolean or a string-encoded boolean (<c>"true"</c>/<c>"false"</c>, as returned by Google's <c>tokeninfo</c> endpoint) into a nullable <see cref="bool"/>.
/// </summary>
internal sealed class JsonStringOrBooleanConverter : JsonConverter<bool?>
{
    #region Public Properties

    /// <inheritdoc/>
    public override bool HandleNull => true;

    #endregion Public Properties

    #region Public Methods

    /// <inheritdoc/>
    public override bool? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType is JsonTokenType.Null)
        {
            return null;
        }

        if (reader.TokenType is JsonTokenType.True)
        {
            return true;
        }

        if (reader.TokenType is JsonTokenType.False)
        {
            return false;
        }

        if (reader.TokenType is JsonTokenType.String)
        {
            string? value = reader.GetString();
            return string.IsNullOrWhiteSpace(value)
                ? null
                : bool.TryParse(value, out bool parsed) ? parsed : throw new JsonException($"Unable to convert \"{value}\" to {typeof(bool)}.");
        }

        throw new JsonException($"Unexpected token {reader.TokenType} when parsing nullable boolean.");
    }

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, bool? value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);

        if (value.HasValue)
        {
            writer.WriteBooleanValue(value.Value);
        }
        else
        {
            writer.WriteNullValue();
        }
    }

    #endregion Public Methods
}
