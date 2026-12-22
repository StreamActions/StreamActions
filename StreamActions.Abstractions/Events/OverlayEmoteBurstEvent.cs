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

namespace StreamActions.Abstractions.Events;

/// <summary>
/// Represents an individual emote particle emitted inside an <see cref="OverlayEmoteBurstEvent"/>.
/// </summary>
/// <param name="EmoteId">The provider-specific emote identifier.</param>
/// <param name="Code">The emote chat code.</param>
/// <param name="PlatformId">The emote provider identifier (<c>twitch</c>, <c>ffz</c>, <c>bttv</c>, or <c>7tv</c>).</param>
/// <param name="ImageUrl">The selected CDN image URI.</param>
/// <param name="IsAnimated">Whether the selected image is animated.</param>
/// <param name="SizePx">The target rendered size in pixels.</param>
/// <param name="CssClass">Optional validated custom CSS class name.</param>
public sealed record OverlayEmoteBurstParticle(
    string EmoteId,
    string Code,
    string PlatformId,
    Uri ImageUrl,
    bool IsAnimated,
    int SizePx,
    string? CssClass = null);

/// <summary>
/// Event published on <see cref="IEventBus"/> to spawn Flying Emotes particles on connected overlay renderers.
/// </summary>
/// <param name="WorkspaceId">The target workspace identifier.</param>
/// <param name="OverlayId">Optional target overlay identifier.</param>
/// <param name="PlatformId">The originating chat platform identifier.</param>
/// <param name="ChannelId">The originating channel identifier.</param>
/// <param name="SenderDisplayName">Optional chat sender display name.</param>
/// <param name="Particles">The resolved emote particles to animate.</param>
/// <param name="MotionMode">Optional motion preset (<c>center-burst</c>, <c>edges</c>, <c>top</c>, <c>bottom</c>, <c>left</c>, or <c>right</c>).</param>
/// <param name="Force">Optional launch force multiplier.</param>
/// <param name="Gravity">Optional vertical gravity acceleration.</param>
/// <param name="Spin">Whether particles should rotate during flight.</param>
/// <param name="LifetimeMs">Optional particle lifetime in milliseconds.</param>
/// <param name="FadeMs">Optional exit fade duration in milliseconds.</param>
/// <param name="MaxSimultaneousOnScreen">Optional maximum simultaneous particles allowed on screen.</param>
/// <param name="IsTest">Whether this burst represents an isolated test dispatch.</param>
/// <param name="OccurredAtUtc">The UTC timestamp when the burst was emitted.</param>
public sealed record OverlayEmoteBurstEvent(
    Guid WorkspaceId,
    Guid? OverlayId,
    string PlatformId,
    string ChannelId,
    string? SenderDisplayName,
    IReadOnlyList<OverlayEmoteBurstParticle> Particles,
    string MotionMode = "center-burst",
    double Force = 1.0,
    double Gravity = 0.25,
    bool Spin = true,
    int LifetimeMs = 3500,
    int FadeMs = 500,
    int MaxSimultaneousOnScreen = 40,
    bool IsTest = false,
    DateTimeOffset OccurredAtUtc = default);
