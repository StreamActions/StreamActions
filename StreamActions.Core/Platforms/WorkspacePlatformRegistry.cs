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

using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Workspaces;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Platforms;

/// <summary>
/// Default <see cref="IWorkspacePlatformRegistry"/> backed by <see cref="IWorkspaceStore"/>.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="WorkspacePlatformRegistry"/> class.
/// </remarks>
/// <param name="workspaceStore">Optional workspace persistence store.</param>
public sealed class WorkspacePlatformRegistry(IWorkspaceStore? workspaceStore = null) : IWorkspacePlatformRegistry
{
    /// <summary>
    /// Shared empty extra-settings dictionary returned when no settings are configured.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> _emptyExtraSettings =
        new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

    /// <summary>
    /// Optional workspace persistence store.
    /// </summary>
    private readonly IWorkspaceStore? _workspaceStore = workspaceStore;

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform identifiers to lowercase invariant.")]
    public async ValueTask<IReadOnlyList<WorkspacePlatformAttachment>> GetAttachmentsForPlatformAsync(
        string platformId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);

        if (this._workspaceStore is null)
        {
            return [];
        }

        string normalizedPlatformId = platformId.Trim().ToLowerInvariant();
        IReadOnlyList<Workspace> workspaces = await this._workspaceStore.GetAllAsync(cancellationToken).ConfigureAwait(false);
        List<WorkspacePlatformAttachment> results = [];

        foreach (Workspace workspace in workspaces)
        {
            WorkspacePlatform? platform = await this._workspaceStore
                .GetPlatformAsync(workspace.Id, normalizedPlatformId, cancellationToken)
                .ConfigureAwait(false);
            if (platform is not null)
            {
                results.Add(MapAttachment(platform));
            }
        }

        return results;
    }

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform identifiers to lowercase invariant.")]
    public async ValueTask<WorkspacePlatformAttachment?> FindWorkspaceByChannelAsync(
        string platformId,
        string platformChannelId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(platformChannelId);

        if (this._workspaceStore is null)
        {
            return null;
        }

        string normalizedPlatformId = platformId.Trim().ToLowerInvariant();
        string trimmedChannelId = platformChannelId.Trim();
        IReadOnlyList<Workspace> workspaces = await this._workspaceStore.GetAllAsync(cancellationToken).ConfigureAwait(false);

        foreach (Workspace workspace in workspaces)
        {
            WorkspacePlatform? platform = await this._workspaceStore
                .GetPlatformAsync(workspace.Id, normalizedPlatformId, cancellationToken)
                .ConfigureAwait(false);
            if (platform is not null
                && string.Equals(platform.PlatformChannelId?.Trim(), trimmedChannelId, StringComparison.OrdinalIgnoreCase))
            {
                return MapAttachment(platform);
            }
        }

        return null;
    }

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform identifiers to lowercase invariant.")]
    public async ValueTask UpsertPlatformAttachmentAsync(
        Guid workspaceId,
        string platformId,
        PlatformRole role,
        string platformChannelId,
        IReadOnlyDictionary<string, string>? extraSettings = null,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            throw new ArgumentException("Workspace identifier must not be empty.", nameof(workspaceId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(platformChannelId);

        if (this._workspaceStore is null)
        {
            return;
        }

        string normalizedPlatformId = platformId.Trim().ToLowerInvariant();
        string trimmedChannelId = platformChannelId.Trim();

        WorkspacePlatform? existing = await this._workspaceStore
            .GetPlatformAsync(workspaceId, normalizedPlatformId, cancellationToken)
            .ConfigureAwait(false);

        Dictionary<string, string> mergedSettings = existing?.Metadata.ExtraSettings is { Count: > 0 } existingSettings
            ? new Dictionary<string, string>(existingSettings, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (extraSettings is not null)
        {
            foreach (KeyValuePair<string, string> kvp in extraSettings)
            {
                if (!string.IsNullOrWhiteSpace(kvp.Key))
                {
                    mergedSettings[kvp.Key.Trim()] = kvp.Value ?? string.Empty;
                }
            }
        }

        WorkspacePlatform entity = new()
        {
            Id = existing?.Id ?? Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            PlatformId = normalizedPlatformId,
            Role = role,
            PlatformChannelId = trimmedChannelId,
            CustomClientId = existing?.CustomClientId,
            EncryptedCustomClientSecret = existing?.EncryptedCustomClientSecret,
            CustomRedirectUri = existing?.CustomRedirectUri,
            Metadata = new PlatformMetadata
            {
                AutoJoinChat = existing?.Metadata.AutoJoinChat ?? false,
                UseBroadcasterAsBot = existing?.Metadata.UseBroadcasterAsBot ?? false,
                BotUsername = existing?.Metadata.BotUsername,
                ExtraSettings = mergedSettings,
            },
        };

        _ = await this._workspaceStore
            .UpsertPlatformAsync(entity, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Projects a <see cref="WorkspacePlatform"/> entity into an immutable <see cref="WorkspacePlatformAttachment"/>.
    /// </summary>
    /// <param name="platform">The persisted workspace platform attachment.</param>
    /// <returns>The projected <see cref="WorkspacePlatformAttachment"/>.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform identifiers to lowercase invariant.")]
    private static WorkspacePlatformAttachment MapAttachment(WorkspacePlatform platform)
    {
        IReadOnlyDictionary<string, string> extraSettings = platform.Metadata.ExtraSettings is { Count: > 0 } settings
            ? new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(settings, StringComparer.OrdinalIgnoreCase))
            : _emptyExtraSettings;

        return new WorkspacePlatformAttachment(
            platform.WorkspaceId,
            platform.PlatformId.Trim().ToLowerInvariant(),
            platform.Role,
            platform.PlatformChannelId ?? string.Empty,
            extraSettings);
    }
}
