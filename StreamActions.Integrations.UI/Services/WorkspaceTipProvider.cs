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

using StreamActions.Abstractions.Commands;
using StreamActions.Integrations.Common;
using System.Globalization;

namespace StreamActions.Integrations.UI.Services;

/// <summary>
/// Concrete <see cref="ITipProvider"/> backed by <see cref="IWorkspaceIntegrationLedgerService"/> so <c>{last_tip}</c>
/// resolves uniformly across all active tipping providers using workspace culture formatting.
/// </summary>
public sealed class WorkspaceTipProvider : ITipProvider
{
    #region Private Fields

    /// <summary>
    /// Workspace integration ledger service providing the latest recorded tip and formatting preferences.
    /// </summary>
    private readonly IWorkspaceIntegrationLedgerService _ledgerService;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="WorkspaceTipProvider"/> class.
    /// </summary>
    /// <param name="ledgerService">The workspace integration ledger service.</param>
    /// <exception cref="ArgumentNullException"><paramref name="ledgerService"/> is <see langword="null"/>.</exception>
    public WorkspaceTipProvider(IWorkspaceIntegrationLedgerService ledgerService)
    {
        ArgumentNullException.ThrowIfNull(ledgerService);
        this._ledgerService = ledgerService;
    }

    #endregion Public Constructors

    #region Public Methods

    /// <inheritdoc/>
    public async ValueTask<string?> GetLastTipSummaryAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            return null;
        }

        TipLedgerEntry? tip = await this._ledgerService.GetLastTipAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (tip is null)
        {
            return null;
        }

        (CultureInfo culture, TimeZoneInfo _) = await this._ledgerService.GetFormattingOptionsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        string donor = string.IsNullOrWhiteSpace(tip.DonorName) ? "Anonymous" : tip.DonorName.Trim();
        string formattedAmount = tip.Amount.HasValue
            ? CurrencyAmountHelper.FormatAmount(tip.Amount.Value, tip.Currency, culture)
            : !string.IsNullOrWhiteSpace(tip.FormattedAmount)
                ? tip.FormattedAmount.Trim()
                : CurrencyAmountHelper.FormatAmount(0m, tip.Currency, culture);

        string message = SocialTextSanitizer.SanitizeForChat(tip.Message);
        return string.IsNullOrWhiteSpace(message)
            ? $"{donor} tipped {formattedAmount}"
            : $"{donor} tipped {formattedAmount} — {message}";
    }

    #endregion Public Methods
}
