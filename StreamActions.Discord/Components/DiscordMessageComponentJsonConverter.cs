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

using System.Text.Json;
using System.Text.Json.Serialization;

namespace StreamActions.Discord.Components;

/// <summary>
/// Serializes and deserializes <see cref="DiscordMessageComponent"/> hierarchies using Discord's integer <c>type</c> discriminator.
/// </summary>
public sealed class DiscordMessageComponentJsonConverter : JsonConverter<DiscordMessageComponent>
{
    #region Public Methods

    /// <summary>
    /// Reads a polymorphic <see cref="DiscordMessageComponent"/> from JSON.
    /// </summary>
    /// <param name="reader">The UTF-8 JSON reader.</param>
    /// <param name="typeToConvert">The target type.</param>
    /// <param name="options">The serializer options.</param>
    /// <returns>The deserialized component, or <see langword="null"/> if JSON <see langword="null"/>.</returns>
    /// <exception cref="JsonException">The JSON payload is malformed or missing a numeric <c>type</c> field.</exception>
    public override DiscordMessageComponent? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return null;
        }

        using JsonDocument document = JsonDocument.ParseValue(ref reader);
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("Discord message component must be a JSON object.");
        }

        if (!root.TryGetProperty("type", out JsonElement typeElement) || !typeElement.TryGetInt32(out int rawType))
        {
            throw new JsonException("Discord message component must contain a numeric 'type' discriminator.");
        }

        DiscordComponentTypes componentType = (DiscordComponentTypes)rawType;
        string rawJson = root.GetRawText();

        return componentType switch
        {
            DiscordComponentTypes.ActionRow => JsonSerializer.Deserialize<DiscordActionRowComponent>(rawJson, options),
            DiscordComponentTypes.Button => JsonSerializer.Deserialize<DiscordButtonComponent>(rawJson, options),
            DiscordComponentTypes.StringSelect => JsonSerializer.Deserialize<DiscordStringSelectComponent>(rawJson, options),
            _ => new DiscordUnknownComponent
            {
                RawType = componentType,
                RawJson = root.Clone()
            }
        };
    }

    /// <summary>
    /// Writes a concrete <see cref="DiscordMessageComponent"/> as JSON.
    /// </summary>
    /// <param name="writer">The UTF-8 JSON writer.</param>
    /// <param name="value">The component instance to serialize.</param>
    /// <param name="options">The serializer options.</param>
    public override void Write(Utf8JsonWriter writer, DiscordMessageComponent value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);

        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }

        switch (value)
        {
            case DiscordActionRowComponent actionRow:
                JsonSerializer.Serialize(writer, actionRow, options);
                break;
            case DiscordButtonComponent button:
                JsonSerializer.Serialize(writer, button, options);
                break;
            case DiscordStringSelectComponent stringSelect:
                JsonSerializer.Serialize(writer, stringSelect, options);
                break;
            case DiscordUnknownComponent unknown when unknown.RawJson.HasValue:
                unknown.RawJson.Value.WriteTo(writer);
                break;
            default:
                JsonSerializer.Serialize(writer, value, value.GetType(), options);
                break;
        }
    }

    #endregion Public Methods
}
