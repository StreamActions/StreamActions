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
/// Converts <see cref="YouTubeScope"/> to and from a JSON string value.
/// </summary>
public sealed class YouTubeScopeJsonConverter : JsonConverter<YouTubeScope>
{
    #region Public Methods

    /// <inheritdoc/>
    public override YouTubeScope? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType is JsonTokenType.Null)
        {
            return null;
        }

        string? value = reader.GetString();
        return string.IsNullOrWhiteSpace(value)
            ? null
            : YouTubeScope.Scopes.GetValueOrDefault(value) ?? YouTubeScope.CreateUnknown(value);
    }

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, YouTubeScope value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value?.Name);
    }

    #endregion Public Methods
}
