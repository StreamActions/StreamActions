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

using Microsoft.AspNetCore.SignalR;
using StreamActions.Core.Overlays;
using StreamActions.Web.Overlays;

namespace StreamActions.Web.Hubs;

/// <summary>
/// Dispatches live workspace alerts, text banners, and soundboard hooks over <see cref="OverlayHub"/>
/// via <see cref="IHubContext{OverlayHub, IOverlayClient}"/>.
/// </summary>
public sealed class OverlayAlertDispatcher : IOverlayAlertDispatcher
{
    /// <summary>
    /// SignalR hub context targeting connected overlay renderers.
    /// </summary>
    private readonly IHubContext<OverlayHub, IOverlayClient> _hubContext;

    /// <summary>
    /// CSS sanitizer used to clean optional inline alert CSS overrides.
    /// </summary>
    private readonly OverlayCssSanitizer _cssSanitizer;

    /// <summary>
    /// Initializes a new instance of the <see cref="OverlayAlertDispatcher"/> class.
    /// </summary>
    /// <param name="hubContext">The SignalR hub context for <see cref="OverlayHub"/>.</param>
    /// <param name="cssSanitizer">Optional CSS sanitizer; defaults to a new <see cref="OverlayCssSanitizer"/>.</param>
    public OverlayAlertDispatcher(
        IHubContext<OverlayHub, IOverlayClient> hubContext,
        OverlayCssSanitizer? cssSanitizer = null)
    {
        ArgumentNullException.ThrowIfNull(hubContext);

        this._hubContext = hubContext;
        this._cssSanitizer = cssSanitizer ?? new OverlayCssSanitizer();
    }

    /// <inheritdoc/>
    public async ValueTask DispatchAlertAsync(
        Guid workspaceId,
        string file,
        double durationSeconds = 5d,
        double volume = 1d,
        string? css = null,
        string? message = null,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            throw new ArgumentException("Workspace identifier cannot be empty.", nameof(workspaceId));
        }

        cancellationToken.ThrowIfCancellationRequested();

        string? sanitizedCss = string.IsNullOrWhiteSpace(css)
            ? null
            : this._cssSanitizer.SanitizeCanvasCss(css, allowExternalFonts: false).SanitizedCss;

        OverlayAlertDispatchDto payload = new(
            AlertId: Guid.CreateVersion7(),
            WorkspaceId: workspaceId,
            File: file,
            DurationSeconds: Math.Max(0.1d, durationSeconds),
            Volume: Math.Clamp(volume, 0d, 1d),
            Css: string.IsNullOrWhiteSpace(sanitizedCss) ? null : sanitizedCss,
            Message: message,
            IsTest: false);

        await this._hubContext.Clients
            .Group(OverlayHub.WorkspaceGroupName(workspaceId))
            .OnOverlayAlertAsync(payload)
            .ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask DispatchAlertTextAsync(
        Guid workspaceId,
        string message,
        double durationSeconds = 5d,
        string? css = null,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            throw new ArgumentException("Workspace identifier cannot be empty.", nameof(workspaceId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        cancellationToken.ThrowIfCancellationRequested();

        string? sanitizedCss = string.IsNullOrWhiteSpace(css)
            ? null
            : this._cssSanitizer.SanitizeCanvasCss(css, allowExternalFonts: false).SanitizedCss;

        OverlayAlertTextDispatchDto payload = new(
            AlertId: Guid.CreateVersion7(),
            WorkspaceId: workspaceId,
            Message: message,
            DurationSeconds: Math.Max(0.1d, durationSeconds),
            Css: string.IsNullOrWhiteSpace(sanitizedCss) ? null : sanitizedCss,
            IsTest: false);

        await this._hubContext.Clients
            .Group(OverlayHub.WorkspaceGroupName(workspaceId))
            .OnOverlayAlertTextAsync(payload)
            .ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask DispatchSoundAsync(
        Guid workspaceId,
        string hook,
        double volume = 1d,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            throw new ArgumentException("Workspace identifier cannot be empty.", nameof(workspaceId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(hook);
        cancellationToken.ThrowIfCancellationRequested();

        OverlaySoundDispatchDto payload = new(
            SoundId: Guid.CreateVersion7(),
            WorkspaceId: workspaceId,
            Hook: hook,
            Volume: Math.Clamp(volume, 0d, 1d),
            IsTest: false);

        await this._hubContext.Clients
            .Group(OverlayHub.WorkspaceGroupName(workspaceId))
            .OnOverlaySoundAsync(payload)
            .ConfigureAwait(false);
    }
}
