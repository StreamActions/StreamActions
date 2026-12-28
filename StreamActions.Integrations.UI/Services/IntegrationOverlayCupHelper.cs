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

using StreamActions.Abstractions.Overlays;
using System.Text.RegularExpressions;

namespace StreamActions.Integrations.UI.Services;

/// <summary>
/// Validates integration overlay physics cup token visuals before forwarding drops to <see cref="IOverlayCupService"/>.
/// </summary>
public interface IIntegrationOverlayCupHelper
{
    /// <summary>
    /// Drops tokens into an overlay physics cup after verifying every visual references only a local Media VFS asset
    /// or a curated symbolic provider icon key and never an external URL or unsafe URI scheme.
    /// </summary>
    /// <param name="request">The cup drop request to validate and forward.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The resulting <see cref="CupDropResult"/>.</returns>
    ValueTask<CupDropResult> DropSafeTokensAsync(
        CupDropRequest request,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Default <see cref="IIntegrationOverlayCupHelper"/> enforcing local Media VFS assets or safe symbolic icon keys
/// before invoking <see cref="IOverlayCupService.DropTokensAsync"/>.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="IntegrationOverlayCupHelper"/> class.
/// </remarks>
/// <param name="cupService">Optional overlay cup service.</param>
public sealed partial class IntegrationOverlayCupHelper(IOverlayCupService? cupService = null) : IIntegrationOverlayCupHelper
{
    #region Private Fields

    /// <summary>
    /// Optional overlay cup service receiving validated token drops.
    /// </summary>
    private readonly IOverlayCupService? _cupService = cupService;

    #endregion Private Fields
    #region Public Constructors

    #endregion Public Constructors

    #region Public Methods

    /// <inheritdoc/>
    public ValueTask<CupDropResult> DropSafeTokensAsync(
        CupDropRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.Tokens is null || request.Tokens.Count == 0)
        {
            return ValueTask.FromResult(Reject(request, "At least one cup token visual is required."));
        }

        foreach (CupTokenVisual token in request.Tokens)
        {
            if (token is null)
            {
                return ValueTask.FromResult(Reject(request, "Cup token visual cannot be null."));
            }

            bool hasLocalAsset = token.MediaAssetId.HasValue && token.MediaAssetId.Value != Guid.Empty;
            bool hasIconKey = !string.IsNullOrWhiteSpace(token.ProviderIconKey);

            if (hasIconKey)
            {
                string trimmedKey = token.ProviderIconKey!.Trim();
                if (IsUnsafeExternalUrl(trimmedKey) || !SafeIconKeyRegex().IsMatch(trimmedKey))
                {
                    return ValueTask.FromResult(Reject(
                        request,
                        $"Rejected unsafe or external provider icon key '{trimmedKey}'. Use a local Media VFS asset ID or curated symbolic icon key."));
                }
            }

            if (!hasLocalAsset && !hasIconKey)
            {
                return ValueTask.FromResult(Reject(
                    request,
                    "Every cup token visual must specify a non-empty MediaAssetId or a valid ProviderIconKey."));
            }
        }

        return this._cupService is null
            ? ValueTask.FromResult(Reject(request, "Overlay cup service is not available."))
            : this._cupService.DropTokensAsync(request, cancellationToken);
    }

    /// <summary>
    /// Determines whether <paramref name="candidate"/> resembles an external URL or disallowed URI scheme.
    /// </summary>
    /// <param name="candidate">The candidate icon key string to inspect.</param>
    /// <returns><see langword="true"/> when the value contains an unsafe scheme or URL pattern; otherwise <see langword="false"/>.</returns>
    public static bool IsUnsafeExternalUrl(string? candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return false;
        }

        string trimmed = candidate.Trim();
        return trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("//", StringComparison.Ordinal)
            || trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("vbscript:", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("blob:", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("://", StringComparison.Ordinal);
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Constructs a rejected <see cref="CupDropResult"/> without forwarding to <see cref="IOverlayCupService"/>.
    /// </summary>
    /// <param name="request">The original cup drop request.</param>
    /// <param name="reason">The diagnostic rejection reason.</param>
    /// <returns>A rejected <see cref="CupDropResult"/>.</returns>
    private static CupDropResult Reject(CupDropRequest request, string reason) =>
        new(
            Accepted: false,
            CupId: Guid.Empty,
            CupSlug: request.CupSlugOrId ?? string.Empty,
            DroppedCount: 0,
            ActiveBodyCount: 0,
            IsTest: request.IsTest,
            RejectionReason: reason);

    /// <summary>
    /// Matches curated symbolic provider icon keys containing only alphanumeric characters, dots, underscores, colons, and hyphens.
    /// </summary>
    /// <returns>A compiled regular expression validating symbolic icon keys.</returns>
    [GeneratedRegex(@"^[a-zA-Z0-9][a-zA-Z0-9._:-]{0,127}$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeIconKeyRegex();

    #endregion Private Methods
}
