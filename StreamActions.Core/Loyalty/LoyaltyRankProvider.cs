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
using StreamActions.Core.Entities.Features;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Loyalty;

/// <summary>
/// Production <see cref="ILoyaltyRankProvider"/> resolving viewer rank titles from effective chat XP,
/// workspace XP curve settings, and configured rank tiers.
/// </summary>
public sealed class LoyaltyRankProvider : ILoyaltyRankProvider
{
    /// <summary>
    /// Viewer profile service providing effective chat XP and rank resolution.
    /// </summary>
    private readonly IViewerProfileService _viewerProfileService;

    /// <summary>
    /// Optional loyalty settings store.
    /// </summary>
    private readonly ILoyaltySettingsStore? _settingsStore;

    /// <summary>
    /// Optional viewer profile store used for login-handle fallback lookups.
    /// </summary>
    private readonly IViewerProfileStore? _profileStore;

    /// <summary>
    /// Initializes a new instance of the <see cref="LoyaltyRankProvider"/> class.
    /// </summary>
    /// <param name="viewerProfileService">The viewer profile service.</param>
    /// <param name="settingsStore">Optional loyalty settings store.</param>
    /// <param name="profileStore">Optional viewer profile store for login-handle lookups.</param>
    [ActivatorUtilitiesConstructor]
    public LoyaltyRankProvider(
        IViewerProfileService viewerProfileService,
        ILoyaltySettingsStore? settingsStore = null,
        IViewerProfileStore? profileStore = null)
    {
        ArgumentNullException.ThrowIfNull(viewerProfileService);

        this._viewerProfileService = viewerProfileService;
        this._settingsStore = settingsStore;
        this._profileStore = profileStore;
    }

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform, user, and login identifiers to lowercase invariant.")]
    public async ValueTask<string?> GetRankTitleAsync(
        Guid workspaceId,
        string platformId,
        string platformUserIdOrLogin,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(platformId) || string.IsNullOrWhiteSpace(platformUserIdOrLogin))
        {
            return null;
        }

        string normalizedPlatformId = platformId.Trim().ToLowerInvariant();
        string lookupKey = platformUserIdOrLogin.Trim().ToLowerInvariant();

        ViewerLoyaltyProfile? profile = await this._viewerProfileService
            .GetEffectiveProfileAsync(workspaceId, normalizedPlatformId, lookupKey, cancellationToken)
            .ConfigureAwait(false);

        if (profile is null && this._profileStore is not null)
        {
            ViewerLoyaltyProfile? byLogin = await this._profileStore
                .GetProfileByLoginAsync(workspaceId, normalizedPlatformId, lookupKey, cancellationToken)
                .ConfigureAwait(false);

            if (byLogin is not null)
            {
                profile = await this._viewerProfileService
                    .GetEffectiveProfileAsync(workspaceId, normalizedPlatformId, byLogin.PlatformUserId, cancellationToken)
                    .ConfigureAwait(false)
                    ?? byLogin;
            }
        }

        if (profile is null)
        {
            return null;
        }

        WorkspaceLoyaltySettings settings = this._settingsStore is null
            ? new WorkspaceLoyaltySettings { WorkspaceId = workspaceId }
            : await this._settingsStore.GetOrDefaultAsync(workspaceId, cancellationToken).ConfigureAwait(false);

        if (!settings.IsLoyaltyEnabled)
        {
            return null;
        }

        int level = this._viewerProfileService.CalculateLevel(
            profile.ChatXp,
            settings.XpBaseRequirement,
            settings.XpGrowthFactor);

        return this._viewerProfileService.GetRankTitleForLevel(level, settings.RankTiersJson);
    }
}
