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

namespace StreamActions.Core.Loyalty;

/// <summary>
/// Production <see cref="ILoyaltySettingsProvider"/> resolving singular and plural currency names from <see cref="ILoyaltySettingsStore"/>.
/// </summary>
/// <param name="settingsStore">Optional loyalty settings store.</param>
[method: ActivatorUtilitiesConstructor]
public sealed class LoyaltySettingsProvider(ILoyaltySettingsStore? settingsStore = null) : ILoyaltySettingsProvider
{
    /// <summary>
    /// Optional loyalty settings store.
    /// </summary>
    private readonly ILoyaltySettingsStore? _settingsStore = settingsStore;

    /// <inheritdoc/>
    public async ValueTask<(string Singular, string Plural)> GetCurrencyNameAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        WorkspaceLoyaltySettings settings = this._settingsStore is null
            ? new WorkspaceLoyaltySettings { WorkspaceId = workspaceId }
            : await this._settingsStore.GetOrDefaultAsync(workspaceId, cancellationToken).ConfigureAwait(false);

        string singular = string.IsNullOrWhiteSpace(settings.CurrencySingularName)
            ? "point"
            : settings.CurrencySingularName.Trim();

        string plural = string.IsNullOrWhiteSpace(settings.CurrencyPluralName)
            ? "points"
            : settings.CurrencyPluralName.Trim();

        return (singular, plural);
    }
}
