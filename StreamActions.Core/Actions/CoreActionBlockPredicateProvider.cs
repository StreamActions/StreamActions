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

using Microsoft.Extensions.DependencyInjection;

namespace StreamActions.Core.Actions;

/// <summary>
/// Provides built-in platform-agnostic Action Block predicates for stream and actor state (<c>Stream.*</c> and <c>User.*</c>).
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="CoreActionBlockPredicateProvider"/> class.
/// </remarks>
/// <param name="streamStatusProvider">Optional stream status provider.</param>
public sealed class CoreActionBlockPredicateProvider(IStreamStatusProvider? streamStatusProvider = null) : IActionBlockPredicateProvider
{
    /// <summary>
    /// Static list of built-in core predicate descriptors.
    /// </summary>
    private static readonly IReadOnlyList<ActionBlockPredicateDescriptor> _descriptors =
    [
        new(
            "Stream.IsOnline",
            "Stream Is Online",
            ["Core", "Stream"],
            ActionInputKind.Boolean,
            "Whether the workspace stream is currently live on the active platform."),
        new(
            "Stream.Game",
            "Stream Game / Category",
            ["Core", "Stream"],
            ActionInputKind.TemplateString,
            "Current game or category configured for the workspace stream."),
        new(
            "User.Designation",
            "User Designation",
            ["Core", "User"],
            ActionInputKind.SelectList,
            "Platform role designations held by the triggering or executing actor.",
            AllowedValues: [.. Enum.GetNames<PlatformUserDesignations>()]),
        new(
            "User.Username",
            "User Username",
            ["Core", "User"],
            ActionInputKind.TemplateString,
            "Username of the triggering or executing actor."),
    ];

    /// <summary>
    /// Optional stream status provider supplied via constructor injection.
    /// </summary>
    private readonly IStreamStatusProvider? _streamStatusProvider = streamStatusProvider;

    /// <inheritdoc/>
    public IReadOnlyList<ActionBlockPredicateDescriptor> GetPredicates() => _descriptors;

    /// <inheritdoc/>
    public async ValueTask<ActionBlockPredicateResolution> TryResolveAsync(
        string key,
        ActionBlockPredicateContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (string.IsNullOrWhiteSpace(key))
        {
            return ActionBlockPredicateResolution.NotHandled;
        }

        string trimmed = key.Trim();

        if (string.Equals(trimmed, "Stream.IsOnline", StringComparison.OrdinalIgnoreCase))
        {
            string platformId = string.IsNullOrWhiteSpace(context.PlatformId) ? "core" : context.PlatformId.Trim();
            string cacheKey = $"core:stream_live:{context.WorkspaceId}:{platformId}";
            if (context.EvaluationCache.TryGetValue(cacheKey, out object? cached) && cached is string cachedBool)
            {
                return ActionBlockPredicateResolution.Found(cachedBool);
            }

            IStreamStatusProvider? statusProvider = this._streamStatusProvider
                ?? context.ServiceProvider?.GetService<IStreamStatusProvider>();
            bool isLive = statusProvider is not null
                && await statusProvider.IsStreamLiveAsync(context.WorkspaceId, platformId, cancellationToken).ConfigureAwait(false);
            string resolved = isLive ? "true" : "false";
            context.EvaluationCache[cacheKey] = resolved;
            return ActionBlockPredicateResolution.Found(resolved);
        }

        if (string.Equals(trimmed, "Stream.Game", StringComparison.OrdinalIgnoreCase))
        {
            string platformId = string.IsNullOrWhiteSpace(context.PlatformId) ? "core" : context.PlatformId.Trim();
            string cacheKey = $"core:stream_game:{context.WorkspaceId}:{platformId}";
            if (context.EvaluationCache.TryGetValue(cacheKey, out object? cached) && cached is string cachedGame)
            {
                return ActionBlockPredicateResolution.Found(cachedGame);
            }

            IStreamStatusProvider? statusProvider = this._streamStatusProvider
                ?? context.ServiceProvider?.GetService<IStreamStatusProvider>();
            string? game = statusProvider is not null
                ? await statusProvider.GetCurrentGameCategoryAsync(context.WorkspaceId, platformId, cancellationToken).ConfigureAwait(false)
                : null;
            string resolved = game ?? string.Empty;
            context.EvaluationCache[cacheKey] = resolved;
            return ActionBlockPredicateResolution.Found(resolved);
        }

        if (string.Equals(trimmed, "User.Designation", StringComparison.OrdinalIgnoreCase))
        {
            string designation = context.ActorIdentity?.Designations.ToString()
                ?? PlatformUserDesignations.None.ToString();
            return ActionBlockPredicateResolution.Found(designation);
        }

        return string.Equals(trimmed, "User.Username", StringComparison.OrdinalIgnoreCase)
            ? ActionBlockPredicateResolution.Found(context.ActorIdentity?.Username ?? string.Empty)
            : ActionBlockPredicateResolution.NotHandled;
    }
}
