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

using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Workspaces;

namespace StreamActions.Core.Cluster;

/// <summary>
/// Adapts <see cref="IInstanceSettingsService"/> to <see cref="IPlatformShardingSettingsProvider"/> so plugins can read platform sharding settings and react to updates without referencing host internals.
/// </summary>
public sealed class InstanceSettingsPlatformShardingSettingsProvider : IPlatformShardingSettingsProvider, IDisposable
{
    /// <summary>
    /// Default workspace count threshold when <see cref="IInstanceSettingsService"/> is unavailable or returns a non-positive value.
    /// </summary>
    private const int _defaultWorkspaceThreshold = 2;

    /// <summary>
    /// Default Twitch EventSub transport selection mode when <see cref="IInstanceSettingsService"/> is unavailable or blank.
    /// </summary>
    private const string _defaultTwitchEventSubTransportMode = "Auto";

    /// <summary>
    /// Optional instance settings service supplying persisted sharding settings and reload notifications.
    /// </summary>
    private readonly IInstanceSettingsService? _instanceSettingsService;

    /// <summary>
    /// Disposal guard flag (<c>0</c> = active, <c>1</c> = disposed).
    /// </summary>
    private int _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="InstanceSettingsPlatformShardingSettingsProvider"/> class.
    /// </summary>
    /// <param name="instanceSettingsService">Optional instance settings service backing this provider.</param>
    public InstanceSettingsPlatformShardingSettingsProvider(
        IInstanceSettingsService? instanceSettingsService = null)
    {
        this._instanceSettingsService = instanceSettingsService;
        this._instanceSettingsService?.SettingsChanged += this.OnSettingsChanged;
    }

    /// <inheritdoc/>
    public event EventHandler? SettingsChanged;

    /// <inheritdoc/>
    public async ValueTask<PlatformShardingSettings> GetSettingsAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (this._instanceSettingsService is null)
        {
            return new PlatformShardingSettings(
                null,
                _defaultWorkspaceThreshold,
                _defaultTwitchEventSubTransportMode);
        }

        InstanceSettings settings = await this._instanceSettingsService
            .GetAsync(cancellationToken)
            .ConfigureAwait(false);

        string? trimmedWebhookUrl = settings.PublicWebhookBaseUrl?.Trim().TrimEnd('/');
        string? publicWebhookBaseUrl = string.IsNullOrWhiteSpace(trimmedWebhookUrl)
            ? null
            : trimmedWebhookUrl;

        int workspaceThreshold = settings.PlatformShardingWorkspaceThreshold <= 0
            ? _defaultWorkspaceThreshold
            : Math.Clamp(settings.PlatformShardingWorkspaceThreshold, 1, 1000);

        string transportMode = string.IsNullOrWhiteSpace(settings.TwitchEventSubTransportMode)
            ? _defaultTwitchEventSubTransportMode
            : settings.TwitchEventSubTransportMode.Trim();

        return new PlatformShardingSettings(
            publicWebhookBaseUrl,
            workspaceThreshold,
            transportMode);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) == 0 && this._instanceSettingsService is not null)
        {
            this._instanceSettingsService.SettingsChanged -= this.OnSettingsChanged;
        }
    }

    /// <summary>
    /// Forwards <see cref="IInstanceSettingsService.SettingsChanged"/> notifications to <see cref="SettingsChanged"/> subscribers.
    /// </summary>
    /// <param name="sender">The event source.</param>
    /// <param name="e">The settings changed event arguments.</param>
    private void OnSettingsChanged(object? sender, InstanceSettingsChangedEventArgs e) =>
        this.SettingsChanged?.Invoke(this, EventArgs.Empty);
}
