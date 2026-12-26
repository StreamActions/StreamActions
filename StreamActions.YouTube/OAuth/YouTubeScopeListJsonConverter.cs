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
/// Converts either a Google space-delimited scope string or a JSON string array into a list of <see cref="YouTubeScope"/> instances.
/// </summary>
public sealed class YouTubeScopeListJsonConverter : JsonConverter<IReadOnlyList<YouTubeScope>>
{
    #region Public Methods

    /// <inheritdoc/>
    public override IReadOnlyList<YouTubeScope>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType is JsonTokenType.Null)
        {
            return null;
        }

        if (reader.TokenType is JsonTokenType.String)
        {
            string? raw = reader.GetString();
            if (string.IsNullOrWhiteSpace(raw))
            {
                return [];
            }

            string[] parts = raw.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            List<YouTubeScope> result = new(parts.Length);
            foreach (string part in parts)
            {
                result.Add(YouTubeScope.Scopes.GetValueOrDefault(part) ?? YouTubeScope.CreateUnknown(part));
            }

            return result;
        }

        if (reader.TokenType is JsonTokenType.StartArray)
        {
            List<YouTubeScope> result = [];
            while (reader.Read())
            {
                if (reader.TokenType is JsonTokenType.EndArray)
                {
                    return result;
                }

                if (reader.TokenType is JsonTokenType.String)
                {
                    string? item = reader.GetString();
                    if (!string.IsNullOrWhiteSpace(item))
                    {
                        result.Add(YouTubeScope.Scopes.GetValueOrDefault(item) ?? YouTubeScope.CreateUnknown(item));
                    }
                }
                else if (reader.TokenType is not JsonTokenType.Null)
                {
                    throw new JsonException($"Unexpected token {reader.TokenType} while reading {nameof(YouTubeScope)} array.");
                }
            }

            throw new JsonException($"Unexpected end of JSON while reading {nameof(YouTubeScope)} array.");
        }

        throw new JsonException($"Unexpected token {reader.TokenType} while reading {nameof(YouTubeScope)} list.");
    }

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, IReadOnlyList<YouTubeScope> value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);

        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }

        writer.WriteStringValue(string.Join(' ', value.Select(static s => s.Name).Where(static n => !string.IsNullOrWhiteSpace(n))));
    }

    #endregion Public Methods
}
