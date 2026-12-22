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

namespace StreamActions.Abstractions.Overlays;

/// <summary>
/// Describes a chat or overlay emote resolved from a platform or third-party emote provider.
/// </summary>
/// <param name="EmoteId">The provider-specific emote identifier.</param>
/// <param name="Code">The chat text code that triggers this emote.</param>
/// <param name="PlatformId">The platform or provider identifier.</param>
/// <param name="ImageUrl">The CDN image URI for rendering the emote.</param>
/// <param name="IsAnimated">A value indicating whether the emote is animated.</param>
/// <param name="SetId">Optional emote set identifier.</param>
/// <param name="IsGlobal">A value indicating whether the emote is a global catalog emote rather than channel-specific.</param>
/// <param name="StaticImageUrl">Optional static (non-animated) CDN image URI used when animated emotes are disabled.</param>
public sealed record EmoteDescriptor(
    string EmoteId,
    string Code,
    string PlatformId,
    Uri ImageUrl,
    bool IsAnimated = false,
    string? SetId = null,
    bool IsGlobal = false,
    Uri? StaticImageUrl = null);

/// <summary>
/// Resolves available channel and global emotes for overlay rendering and chat presentation.
/// </summary>
public interface IEmoteProvider
{
    /// <summary>
    /// Gets the platform or provider identifier handled by this emote provider.
    /// </summary>
    string PlatformId { get; }

    /// <summary>
    /// Retrieves active channel emotes for the specified workspace and channel.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="channelId">The target platform channel identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of <see cref="EmoteDescriptor"/> records.</returns>
    ValueTask<IReadOnlyList<EmoteDescriptor>> GetChannelEmotesAsync(
        Guid workspaceId,
        string channelId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves global emotes contributed by this provider.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of global <see cref="EmoteDescriptor"/> records.</returns>
    ValueTask<IReadOnlyList<EmoteDescriptor>> GetGlobalEmotesAsync(
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<IReadOnlyList<EmoteDescriptor>>([]);
}

