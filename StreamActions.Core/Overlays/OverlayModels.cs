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

namespace StreamActions.Core.Overlays;

/// <summary>
/// Defines how an overlay canvas scales to fill browser-source viewports.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum OverlayScalingMode
{
    /// <summary>
    /// Scales the virtual canvas proportionally to fit the browser viewport while preserving aspect ratio.
    /// </summary>
    ProportionalFit = 0,

    /// <summary>
    /// Renders the canvas at native 1:1 pixel dimensions without scaling.
    /// </summary>
    Native1To1 = 1,
}

/// <summary>
/// Defines where alert or component text renders relative to its media element.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum OverlayTextPosition
{
    /// <summary>
    /// Renders text above the media element.
    /// </summary>
    Above = 0,

    /// <summary>
    /// Renders text below the media element.
    /// </summary>
    Below = 1,

    /// <summary>
    /// Renders text to the left of the media element.
    /// </summary>
    Left = 2,

    /// <summary>
    /// Renders text to the right of the media element.
    /// </summary>
    Right = 3,

    /// <summary>
    /// Overlays text directly on top of the media element.
    /// </summary>
    Overlay = 4,
}

/// <summary>
/// Defines horizontal text alignment within an overlay component.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum OverlayHorizontalAlign
{
    /// <summary>
    /// Aligns text to the left edge.
    /// </summary>
    Left = 0,

    /// <summary>
    /// Centers text horizontally.
    /// </summary>
    Center = 1,

    /// <summary>
    /// Aligns text to the right edge.
    /// </summary>
    Right = 2,
}

/// <summary>
/// Defines how image or video media fits inside an overlay component bounding box.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum OverlayMediaFitMode
{
    /// <summary>
    /// Scales media to fit completely within the box while preserving aspect ratio.
    /// </summary>
    Contain = 0,

    /// <summary>
    /// Scales media to cover the entire box while preserving aspect ratio, cropping overflow.
    /// </summary>
    Cover = 1,

    /// <summary>
    /// Stretches media to fill the exact box dimensions.
    /// </summary>
    Fill = 2,
}

/// <summary>
/// Defines how an <see cref="OverlayVariationRule"/> matches an incoming platform event.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum OverlayVariationConditionMode
{
    /// <summary>
    /// Matches when the event amount equals <see cref="OverlayVariationRule.ExactAmount"/>.
    /// </summary>
    Exact = 0,

    /// <summary>
    /// Matches when the event amount is at least <see cref="OverlayVariationRule.MinAmount"/>.
    /// </summary>
    Minimum = 1,

    /// <summary>
    /// Eligible for weighted/random selection among matching rules for the event type.
    /// </summary>
    Random = 2,

    /// <summary>
    /// Matches a specific subscription tier such as <c>1000</c>, <c>2000</c>, or <c>3000</c>.
    /// </summary>
    SubTier = 3,

    /// <summary>
    /// Matches when cumulative subscription months meet or exceed <see cref="OverlayVariationRule.MinSubMonths"/>.
    /// </summary>
    SubMonthsMinimum = 4,
}

/// <summary>
/// Root structured document stored in <c>WorkspaceOverlay.DefinitionJson</c>.
/// </summary>
public sealed record OverlayDefinitionDocument
{
    /// <summary>
    /// Gets the ordered layer groups organizing components in the overlay editor.
    /// </summary>
    public IReadOnlyList<OverlayLayerGroup> Layers { get; init; } = [];

    /// <summary>
    /// Gets the components placed on the overlay canvas.
    /// </summary>
    public IReadOnlyList<OverlayComponentDefinition> Components { get; init; } = [];

    /// <summary>
    /// Gets a value indicating whether the overlay uses the <c>1x1</c> audio-only preset.
    /// </summary>
    public bool AudioOnlyPreset { get; init; }
}

/// <summary>
/// Represents a logical layer folder/group in an overlay canvas.
/// </summary>
public sealed record OverlayLayerGroup
{
    /// <summary>
    /// Gets the unique layer group identifier.
    /// </summary>
    public Guid Id { get; init; }

    /// <summary>
    /// Gets the display name of the layer group.
    /// </summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>
    /// Gets the base stacking z-index for the layer group.
    /// </summary>
    public int ZIndex { get; init; }

    /// <summary>
    /// Gets a value indicating whether components in this layer group are visible.
    /// </summary>
    public bool IsVisible { get; init; } = true;

    /// <summary>
    /// Gets a value indicating whether components in this layer group are locked against accidental edits.
    /// </summary>
    public bool IsLocked { get; init; }

    /// <summary>
    /// Gets a value indicating whether the layer group is expanded in the editor tree.
    /// </summary>
    public bool IsExpanded { get; init; } = true;
}

/// <summary>
/// Represents a single placed component instance on an overlay canvas.
/// </summary>
public sealed record OverlayComponentDefinition
{
    /// <summary>
    /// Gets the unique component instance identifier used for <c>[data-component-id]</c> CSS scoping.
    /// </summary>
    public Guid Id { get; init; }

    /// <summary>
    /// Gets the catalog <c>ComponentId</c> (for example, <c>alert_box</c> or <c>chat_box</c>).
    /// </summary>
    public string ComponentType { get; init; } = string.Empty;

    /// <summary>
    /// Gets the user-assigned component display name.
    /// </summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>
    /// Gets the optional parent <see cref="OverlayLayerGroup.Id"/>.
    /// </summary>
    public Guid? LayerGroupId { get; init; }

    /// <summary>
    /// Gets the horizontal canvas coordinate in pixels.
    /// </summary>
    public double X { get; init; }

    /// <summary>
    /// Gets the vertical canvas coordinate in pixels.
    /// </summary>
    public double Y { get; init; }

    /// <summary>
    /// Gets the component width in pixels.
    /// </summary>
    public double Width { get; init; } = 400;

    /// <summary>
    /// Gets the component height in pixels.
    /// </summary>
    public double Height { get; init; } = 120;

    /// <summary>
    /// Gets the rotation angle in degrees.
    /// </summary>
    public double RotationDeg { get; init; }

    /// <summary>
    /// Gets the opacity multiplier (<c>0..1</c>).
    /// </summary>
    public double Opacity { get; init; } = 1.0;

    /// <summary>
    /// Gets the stacking z-index order.
    /// </summary>
    public int ZIndex { get; init; }

    /// <summary>
    /// Gets a value indicating whether the component is visible.
    /// </summary>
    public bool IsVisible { get; init; } = true;

    /// <summary>
    /// Gets a value indicating whether the component is locked in the editor.
    /// </summary>
    public bool IsLocked { get; init; }

    /// <summary>
    /// Gets the component-specific serialized JSON configuration object.
    /// </summary>
    public string ConfigJson { get; init; } = "{}";

    /// <summary>
    /// Gets the optional sanitized component-scoped CSS rules.
    /// </summary>
    public string? CustomCss { get; init; }

    /// <summary>
    /// Gets the optional paired-tag AST template string rendered by the component.
    /// </summary>
    public string? TextTemplate { get; init; }

    /// <summary>
    /// Gets the optional text layout, animation, and media playback settings.
    /// </summary>
    public OverlayTextLayout? TextLayout { get; init; }

    /// <summary>
    /// Gets the conditional variation rules evaluated for alert/event-driven components.
    /// </summary>
    public IReadOnlyList<OverlayVariationRule> Variations { get; init; } = [];
}

/// <summary>
/// Controls text placement, animations, and media playback for an overlay component.
/// </summary>
public sealed record OverlayTextLayout
{
    /// <summary>
    /// Gets the text placement relative to the component media.
    /// </summary>
    public OverlayTextPosition Position { get; init; } = OverlayTextPosition.Below;

    /// <summary>
    /// Gets the horizontal text offset in pixels.
    /// </summary>
    public double OffsetX { get; init; }

    /// <summary>
    /// Gets the vertical text offset in pixels.
    /// </summary>
    public double OffsetY { get; init; }

    /// <summary>
    /// Gets the horizontal text alignment.
    /// </summary>
    public OverlayHorizontalAlign HorizontalAlign { get; init; } = OverlayHorizontalAlign.Center;

    /// <summary>
    /// Gets the delay in milliseconds before revealing text after media playback begins.
    /// </summary>
    public int TextRevealDelayMs { get; init; }

    /// <summary>
    /// Gets the entry animation identifier.
    /// </summary>
    public string EntryAnimation { get; init; } = "fade";

    /// <summary>
    /// Gets the hold duration in milliseconds before the exit animation starts.
    /// </summary>
    public int HoldDurationMs { get; init; } = 5000;

    /// <summary>
    /// Gets the exit animation identifier.
    /// </summary>
    public string ExitAnimation { get; init; } = "fade";

    /// <summary>
    /// Gets the media/audio playback volume (<c>0..1</c>).
    /// </summary>
    public double Volume { get; init; } = 1.0;

    /// <summary>
    /// Gets a value indicating whether audio playback is muted.
    /// </summary>
    public bool IsMuted { get; init; }

    /// <summary>
    /// Gets a value indicating whether visual or audio media loops continuously.
    /// </summary>
    public bool Loop { get; init; }

    /// <summary>
    /// Gets the media object-fit mode within the component bounds.
    /// </summary>
    public OverlayMediaFitMode MediaFitMode { get; init; } = OverlayMediaFitMode.Contain;
}

/// <summary>
/// Defines a conditional media/audio/text variation rule for an alert-capable overlay component.
/// </summary>
public sealed record OverlayVariationRule
{
    /// <summary>
    /// Gets the unique variation rule identifier.
    /// </summary>
    public Guid Id { get; init; }

    /// <summary>
    /// Gets the human-readable rule name.
    /// </summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>
    /// Gets the normalized platform trigger event type (for example, <c>cheer</c>, <c>subscribe</c>, <c>raid</c>).
    /// </summary>
    public string TriggerEventType { get; init; } = string.Empty;

    /// <summary>
    /// Gets the condition evaluation mode.
    /// </summary>
    public OverlayVariationConditionMode ConditionMode { get; init; } = OverlayVariationConditionMode.Exact;

    /// <summary>
    /// Gets the minimum numeric threshold when <see cref="ConditionMode"/> is <see cref="OverlayVariationConditionMode.Minimum"/>.
    /// </summary>
    public decimal? MinAmount { get; init; }

    /// <summary>
    /// Gets the exact numeric match value when <see cref="ConditionMode"/> is <see cref="OverlayVariationConditionMode.Exact"/>.
    /// </summary>
    public decimal? ExactAmount { get; init; }

    /// <summary>
    /// Gets the subscription tier filter when <see cref="ConditionMode"/> is <see cref="OverlayVariationConditionMode.SubTier"/>.
    /// </summary>
    public string? SubscriptionTier { get; init; }

    /// <summary>
    /// Gets the minimum subscription tenure in months when <see cref="ConditionMode"/> is <see cref="OverlayVariationConditionMode.SubMonthsMinimum"/>.
    /// </summary>
    public int? MinSubMonths { get; init; }

    /// <summary>
    /// Gets the optional Media VFS visual asset identifier overriding the default component media.
    /// </summary>
    public Guid? MediaAssetId { get; init; }

    /// <summary>
    /// Gets the optional Media VFS audio asset identifier overriding the default component audio.
    /// </summary>
    public Guid? AudioAssetId { get; init; }

    /// <summary>
    /// Gets the optional template override rendered when this variation matches.
    /// </summary>
    public string? TextTemplate { get; init; }

    /// <summary>
    /// Gets the optional display duration override in milliseconds.
    /// </summary>
    public int? DurationMs { get; init; }

    /// <summary>
    /// Gets the optional audio volume override (<c>0..1</c>).
    /// </summary>
    public double? Volume { get; init; }
}

/// <summary>
/// Shared JSON serialization helpers for overlay documents and export payloads.
/// </summary>
public static class OverlayJson
{
    /// <summary>
    /// Gets the shared <see cref="JsonSerializerOptions"/> used for overlay definition and export JSON payloads.
    /// </summary>
    public static JsonSerializerOptions Default { get; } = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>
    /// Deserializes an <see cref="OverlayDefinitionDocument"/> from <paramref name="json"/>, returning an empty document when blank.
    /// </summary>
    /// <param name="json">The serialized definition JSON.</param>
    /// <returns>The parsed <see cref="OverlayDefinitionDocument"/>.</returns>
    public static OverlayDefinitionDocument DeserializeDefinition(string? json) => string.IsNullOrWhiteSpace(json)
            ? new OverlayDefinitionDocument()
            : JsonSerializer.Deserialize<OverlayDefinitionDocument>(json, Default) ?? new OverlayDefinitionDocument();

    /// <summary>
    /// Serializes an <see cref="OverlayDefinitionDocument"/> using <see cref="Default"/> options.
    /// </summary>
    /// <param name="document">The document to serialize.</param>
    /// <returns>The serialized JSON string.</returns>
    public static string SerializeDefinition(OverlayDefinitionDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return JsonSerializer.Serialize(document, Default);
    }
}
