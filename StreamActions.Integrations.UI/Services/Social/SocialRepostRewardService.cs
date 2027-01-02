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

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Abstractions.Commands;
using StreamActions.Abstractions.Messaging;
using StreamActions.Abstractions.Storage;
using StreamActions.Integrations.Common;
using StreamActions.Integrations.Social;
using System.Globalization;
using System.Text.Json;

namespace StreamActions.Integrations.UI.Services.Social;

/// <summary>
/// Manages verified viewer social handle registrations and awards uncapped, per-poll deduplicated loyalty points
/// for social reposts subject to persisted per-viewer cooldowns.
/// </summary>
public interface ISocialRepostRewardService
{
    /// <summary>
    /// Verifies and registers a viewer's social handle by resolving its immutable platform account identifier.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The canonical social platform identifier.</param>
    /// <param name="viewerUserId">The viewer's immutable streaming platform user identifier.</param>
    /// <param name="viewerDisplayName">The viewer's display name.</param>
    /// <param name="handle">The viewer's social handle to resolve and claim.</param>
    /// <param name="viewerPlatformId">Optional streaming platform identifier associated with <paramref name="viewerUserId"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="SocialHandleRegistrationResult"/> describing success or rejection.</returns>
    ValueTask<SocialHandleRegistrationResult> RegisterViewerHandleAsync(
        Guid workspaceId,
        string platformId,
        string viewerUserId,
        string viewerDisplayName,
        string handle,
        string? viewerPlatformId = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes a viewer's registered social handle for <paramref name="platformId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The canonical social platform identifier.</param>
    /// <param name="viewerUserId">The viewer's immutable streaming platform user identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if an existing registration was removed; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> UnregisterViewerHandleAsync(
        Guid workspaceId,
        string platformId,
        string viewerUserId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists registered viewer handles for <paramref name="workspaceId"/>, optionally filtered to one platform.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">Optional canonical social platform filter.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of <see cref="SocialRegisteredHandle"/> records.</returns>
    ValueTask<IReadOnlyList<SocialRegisteredHandle>> ListRegisteredHandlesAsync(
        Guid workspaceId,
        string? platformId = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Processes an uncapped batch of repost items, deduplicating by immutable author identifier within the poll
    /// and awarding loyalty points to registered viewers outside their persisted cooldown window.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The canonical social platform identifier.</param>
    /// <param name="repostItems">All new repost items discovered during the poll.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="SocialRepostRewardOutcome"/> summarizing awards and skips.</returns>
    ValueTask<SocialRepostRewardOutcome> ProcessRepostsAsync(
        Guid workspaceId,
        string platformId,
        IReadOnlyList<SocialItem> repostItems,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Default implementation of <see cref="ISocialRepostRewardService"/> persisting handle mappings and cooldowns
/// in Tier-B <see cref="IWorkspaceKeyValueStore"/> and lazily resolving host loyalty and chat services.
/// </summary>
public sealed partial class SocialRepostRewardService : ISocialRepostRewardService, IDisposable
{
    /// <summary>
    /// Shared web-default JSON serializer options.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Tier-B workspace key-value store persisting registrations and cooldowns.
    /// </summary>
    private readonly IWorkspaceKeyValueStore _keyValueStore;

    /// <summary>
    /// Workspace social configuration store.
    /// </summary>
    private readonly ISocialWorkspaceConfigStore _configStore;

    /// <summary>
    /// Workspace social platform resolver.
    /// </summary>
    private readonly ISocialWorkspacePlatformResolver _platformResolver;

    /// <summary>
    /// Optional root service provider used to lazily resolve host loyalty and chat services.
    /// </summary>
    private readonly IServiceProvider? _serviceProvider;

    /// <summary>
    /// Optional explicit loyalty store override for unit tests.
    /// </summary>
    private readonly IViewerLoyaltyStore? _loyaltyStoreOverride;

    /// <summary>
    /// Optional explicit outbound chat dispatcher override for unit tests.
    /// </summary>
    private readonly IOutboundChatDispatcher? _chatDispatcherOverride;

    /// <summary>
    /// Clock used for registration timestamps and cooldown windows.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger instance for diagnostic messages.
    /// </summary>
    private readonly ILogger<SocialRepostRewardService> _logger;

    /// <summary>
    /// Async gate preventing concurrent registration updates or double-awarded cooldown races.
    /// </summary>
    private readonly SemaphoreSlim _stateGate = new(1, 1);

    /// <summary>
    /// Initializes a new instance of the <see cref="SocialRepostRewardService"/> class for dependency injection.
    /// </summary>
    /// <param name="keyValueStore">Workspace key-value store.</param>
    /// <param name="configStore">Workspace social configuration store.</param>
    /// <param name="platformResolver">Workspace social platform resolver.</param>
    /// <param name="serviceProvider">Root service provider for lazy optional host-service resolution.</param>
    /// <param name="timeProvider">Optional clock instance; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger instance.</param>
    [ActivatorUtilitiesConstructor]
    public SocialRepostRewardService(
        IWorkspaceKeyValueStore keyValueStore,
        ISocialWorkspaceConfigStore configStore,
        ISocialWorkspacePlatformResolver platformResolver,
        IServiceProvider serviceProvider,
        TimeProvider? timeProvider = null,
        ILogger<SocialRepostRewardService>? logger = null)
        : this(
            keyValueStore,
            configStore,
            platformResolver,
            serviceProvider,
            loyaltyStoreOverride: null,
            chatDispatcherOverride: null,
            timeProvider,
            logger) => ArgumentNullException.ThrowIfNull(serviceProvider);

    /// <summary>
    /// Initializes a new instance of the <see cref="SocialRepostRewardService"/> class with explicit dependencies for testing.
    /// </summary>
    /// <param name="keyValueStore">Workspace key-value store.</param>
    /// <param name="configStore">Workspace social configuration store.</param>
    /// <param name="platformResolver">Workspace social platform resolver.</param>
    /// <param name="loyaltyStore">Optional explicit viewer loyalty store.</param>
    /// <param name="chatDispatcher">Optional explicit outbound chat dispatcher.</param>
    /// <param name="timeProvider">Optional clock instance.</param>
    /// <param name="logger">Optional logger instance.</param>
    internal SocialRepostRewardService(
        IWorkspaceKeyValueStore keyValueStore,
        ISocialWorkspaceConfigStore configStore,
        ISocialWorkspacePlatformResolver platformResolver,
        IViewerLoyaltyStore? loyaltyStore = null,
        IOutboundChatDispatcher? chatDispatcher = null,
        TimeProvider? timeProvider = null,
        ILogger<SocialRepostRewardService>? logger = null)
        : this(
            keyValueStore,
            configStore,
            platformResolver,
            serviceProvider: null,
            loyaltyStore,
            chatDispatcher,
            timeProvider,
            logger)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SocialRepostRewardService"/> class.
    /// </summary>
    /// <param name="keyValueStore">Workspace key-value store.</param>
    /// <param name="configStore">Workspace social configuration store.</param>
    /// <param name="platformResolver">Workspace social platform resolver.</param>
    /// <param name="serviceProvider">Optional root service provider.</param>
    /// <param name="loyaltyStoreOverride">Optional explicit loyalty store.</param>
    /// <param name="chatDispatcherOverride">Optional explicit chat dispatcher.</param>
    /// <param name="timeProvider">Optional clock instance.</param>
    /// <param name="logger">Optional logger instance.</param>
    private SocialRepostRewardService(
        IWorkspaceKeyValueStore keyValueStore,
        ISocialWorkspaceConfigStore configStore,
        ISocialWorkspacePlatformResolver platformResolver,
        IServiceProvider? serviceProvider,
        IViewerLoyaltyStore? loyaltyStoreOverride,
        IOutboundChatDispatcher? chatDispatcherOverride,
        TimeProvider? timeProvider,
        ILogger<SocialRepostRewardService>? logger)
    {
        ArgumentNullException.ThrowIfNull(keyValueStore);
        ArgumentNullException.ThrowIfNull(configStore);
        ArgumentNullException.ThrowIfNull(platformResolver);

        this._keyValueStore = keyValueStore;
        this._configStore = configStore;
        this._platformResolver = platformResolver;
        this._serviceProvider = serviceProvider;
        this._loyaltyStoreOverride = loyaltyStoreOverride;
        this._chatDispatcherOverride = chatDispatcherOverride;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<SocialRepostRewardService>.Instance;
    }

    /// <inheritdoc/>
    public async ValueTask<SocialHandleRegistrationResult> RegisterViewerHandleAsync(
        Guid workspaceId,
        string platformId,
        string viewerUserId,
        string viewerDisplayName,
        string handle,
        string? viewerPlatformId = null,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            return new SocialHandleRegistrationResult(false, ErrorMessage: "Workspace ID must not be empty.");
        }

        string normalizedPlatform = SocialPlatformSettings.NormalizePlatformId(platformId);
        if (string.IsNullOrWhiteSpace(viewerUserId))
        {
            return new SocialHandleRegistrationResult(false, ErrorMessage: "Viewer user ID is required.");
        }

        string cleanHandle = handle?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(cleanHandle))
        {
            return new SocialHandleRegistrationResult(false, ErrorMessage: "A social handle is required.");
        }

        ISocialPlatform? platform = await this._platformResolver
            .ResolvePlatformAsync(workspaceId, normalizedPlatform, cancellationToken)
            .ConfigureAwait(false);
        if (platform is null || !platform.IsConfigured)
        {
            return new SocialHandleRegistrationResult(false, ErrorMessage: $"{SocialPostTextFormatter.GetDisplayName(normalizedPlatform)} is not configured for this workspace.");
        }

        if (!platform.SupportsRepostRewards)
        {
            return new SocialHandleRegistrationResult(false, ErrorMessage: $"{platform.DisplayName} does not support repost rewards.");
        }

        string lookupHandle = string.Equals(normalizedPlatform, IntegrationProviderIds.Bluesky, StringComparison.Ordinal)
            ? cleanHandle.TrimStart('@')
            : cleanHandle;
        string? resolvedAccountId = await platform
            .ResolveAccountIdAsync(lookupHandle, cancellationToken)
            .ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(resolvedAccountId))
        {
            return new SocialHandleRegistrationResult(false, ErrorMessage: $"Could not resolve {platform.DisplayName} account '{cleanHandle}'.");
        }

        string normalizedAccountId = resolvedAccountId.Trim();
        string normalizedViewerUserId = viewerUserId.Trim();

        await this._stateGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            List<SocialRegisteredHandle> entries = await this.LoadHandlesAsync(workspaceId, normalizedPlatform, cancellationToken).ConfigureAwait(false);
            SocialRegisteredHandle? existingClaim = entries.Find(
                entry => string.Equals(entry.AccountId, normalizedAccountId, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(entry.ViewerUserId, normalizedViewerUserId, StringComparison.Ordinal));
            if (existingClaim is not null)
            {
                return new SocialHandleRegistrationResult(false, ErrorMessage: $"That {platform.DisplayName} account is already registered to another viewer.");
            }

            SocialWorkspaceConfig config = await this._configStore.GetConfigAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            string resolvedViewerPlatform = string.IsNullOrWhiteSpace(viewerPlatformId)
                ? config.DefaultChatPlatformId ?? "twitch"
                : SocialPlatformSettings.NormalizePlatformId(viewerPlatformId);

            _ = entries.RemoveAll(entry => string.Equals(entry.ViewerUserId, normalizedViewerUserId, StringComparison.Ordinal));

            SocialRegisteredHandle registration = new()
            {
                PlatformId = normalizedPlatform,
                ViewerUserId = normalizedViewerUserId,
                ViewerPlatformId = resolvedViewerPlatform,
                ViewerDisplayName = string.IsNullOrWhiteSpace(viewerDisplayName) ? normalizedViewerUserId : viewerDisplayName.Trim(),
                AccountId = normalizedAccountId,
                Handle = cleanHandle,
                RegisteredAtUtc = this._timeProvider.GetUtcNow().ToUniversalTime(),
            };

            entries.Add(registration);
            await this.SaveHandlesAsync(workspaceId, normalizedPlatform, entries, cancellationToken).ConfigureAwait(false);
            return new SocialHandleRegistrationResult(true, registration);
        }
        finally
        {
            _ = this._stateGate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<bool> UnregisterViewerHandleAsync(
        Guid workspaceId,
        string platformId,
        string viewerUserId,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty || string.IsNullOrWhiteSpace(viewerUserId))
        {
            return false;
        }

        string normalizedPlatform = SocialPlatformSettings.NormalizePlatformId(platformId);
        string normalizedViewerUserId = viewerUserId.Trim();

        await this._stateGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            List<SocialRegisteredHandle> entries = await this.LoadHandlesAsync(workspaceId, normalizedPlatform, cancellationToken).ConfigureAwait(false);
            int removed = entries.RemoveAll(entry => string.Equals(entry.ViewerUserId, normalizedViewerUserId, StringComparison.Ordinal));
            if (removed == 0)
            {
                return false;
            }

            await this.SaveHandlesAsync(workspaceId, normalizedPlatform, entries, cancellationToken).ConfigureAwait(false);
            return true;
        }
        finally
        {
            _ = this._stateGate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<SocialRegisteredHandle>> ListRegisteredHandlesAsync(
        Guid workspaceId,
        string? platformId = null,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            return [];
        }

        if (!string.IsNullOrWhiteSpace(platformId))
        {
            return await this.LoadHandlesAsync(workspaceId, SocialPlatformSettings.NormalizePlatformId(platformId), cancellationToken).ConfigureAwait(false);
        }

        List<SocialRegisteredHandle> combined = [];
        foreach (string candidate in SocialWorkspaceDefaults.SupportedPlatformIds)
        {
            List<SocialRegisteredHandle> platformEntries = await this.LoadHandlesAsync(workspaceId, candidate, cancellationToken).ConfigureAwait(false);
            combined.AddRange(platformEntries);
        }

        return combined;
    }

    /// <inheritdoc/>
    public async ValueTask<SocialRepostRewardOutcome> ProcessRepostsAsync(
        Guid workspaceId,
        string platformId,
        IReadOnlyList<SocialItem> repostItems,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(repostItems);
        if (workspaceId == Guid.Empty || repostItems.Count == 0)
        {
            return new SocialRepostRewardOutcome(0, 0, 0, 0, 0);
        }

        string normalizedPlatform = SocialPlatformSettings.NormalizePlatformId(platformId);
        if (string.Equals(normalizedPlatform, IntegrationProviderIds.Threads, StringComparison.Ordinal))
        {
            return new SocialRepostRewardOutcome(0, 0, 0, 0, repostItems.Count);
        }

        ISocialPlatform? platform = await this._platformResolver
            .ResolvePlatformAsync(workspaceId, normalizedPlatform, cancellationToken)
            .ConfigureAwait(false);
        if (platform is not null && !platform.SupportsRepostRewards)
        {
            return new SocialRepostRewardOutcome(0, 0, 0, 0, repostItems.Count);
        }

        SocialWorkspaceConfig config = await this._configStore.GetConfigAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        SocialRepostRewardSettings rewardSettings = (config.RepostRewards ?? new SocialRepostRewardSettings()).Normalize();
        long pointsAmount = rewardSettings.GetEffectivePointsAmount();
        if (rewardSettings.Enabled != true || pointsAmount <= 0)
        {
            return new SocialRepostRewardOutcome(0, 0, 0, 0, 0);
        }

        IViewerLoyaltyStore? loyaltyStore = this.ResolveLoyaltyStore();
        if (loyaltyStore is null)
        {
            LogMissingLoyaltyStore(this._logger, workspaceId, normalizedPlatform);
            return new SocialRepostRewardOutcome(0, 0, 0, 0, 0);
        }

        TimeSpan cooldown = rewardSettings.GetEffectiveCooldown();
        DateTimeOffset now = this._timeProvider.GetUtcNow().ToUniversalTime();
        int awarded = 0;
        int skippedCooldown = 0;
        int skippedUnregistered = 0;
        int skippedDuplicateAuthor = 0;
        List<SocialRegisteredHandle> rewardedHandles = [];

        await this._stateGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            List<SocialRegisteredHandle> registrations = await this.LoadHandlesAsync(workspaceId, normalizedPlatform, cancellationToken).ConfigureAwait(false);
            Dictionary<string, SocialRegisteredHandle> byAccountId = new(StringComparer.OrdinalIgnoreCase);
            foreach (SocialRegisteredHandle registration in registrations)
            {
                if (!string.IsNullOrWhiteSpace(registration.AccountId))
                {
                    byAccountId[registration.AccountId] = registration;
                }
            }

            Dictionary<string, DateTimeOffset> cooldowns = await this.LoadCooldownsAsync(workspaceId, normalizedPlatform, cancellationToken).ConfigureAwait(false);
            HashSet<string> seenAuthorsThisPoll = new(StringComparer.OrdinalIgnoreCase);
            bool cooldownsModified = false;

            foreach (SocialItem item in repostItems)
            {
                if (string.IsNullOrWhiteSpace(item.AuthorId))
                {
                    skippedUnregistered++;
                    continue;
                }

                string authorId = item.AuthorId.Trim();
                if (!seenAuthorsThisPoll.Add(authorId))
                {
                    skippedDuplicateAuthor++;
                    continue;
                }

                if (!byAccountId.TryGetValue(authorId, out SocialRegisteredHandle? registration)
                    || string.IsNullOrWhiteSpace(registration.ViewerUserId))
                {
                    skippedUnregistered++;
                    continue;
                }

                if (cooldown > TimeSpan.Zero
                    && cooldowns.TryGetValue(registration.ViewerUserId, out DateTimeOffset lastAwarded)
                    && (now - lastAwarded) < cooldown)
                {
                    skippedCooldown++;
                    continue;
                }

                string viewerPlatformId = string.IsNullOrWhiteSpace(registration.ViewerPlatformId)
                    ? config.DefaultChatPlatformId ?? "twitch"
                    : registration.ViewerPlatformId;

                _ = await loyaltyStore
                    .AdjustPointsAsync(workspaceId, viewerPlatformId, registration.ViewerUserId, pointsAmount, cancellationToken)
                    .ConfigureAwait(false);

                cooldowns[registration.ViewerUserId] = now;
                cooldownsModified = true;
                awarded++;
                rewardedHandles.Add(registration);
            }

            if (cooldownsModified)
            {
                await this.SaveCooldownsAsync(workspaceId, normalizedPlatform, cooldowns, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _ = this._stateGate.Release();
        }

        if (rewardSettings.AnnounceInChat == true && rewardedHandles.Count > 0)
        {
            IOutboundChatDispatcher? dispatcher = this.ResolveChatDispatcher();
            if (dispatcher is not null)
            {
                string platformDisplay = SocialPostTextFormatter.GetDisplayName(normalizedPlatform);
                string template = rewardSettings.AnnouncementTemplate ?? SocialWorkspaceDefaults.DefaultRepostRewardAnnouncementTemplate;
                string chatPlatform = config.DefaultChatPlatformId ?? "twitch";
                string channelId = config.DefaultChatChannelId ?? string.Empty;
                OutboundTargetScope scope = string.IsNullOrWhiteSpace(channelId)
                    ? OutboundTargetScope.AllActiveStreamPlatforms
                    : OutboundTargetScope.SpecificPlatform;

                foreach (SocialRegisteredHandle handle in rewardedHandles)
                {
                    string userLabel = handle.ViewerDisplayName ?? handle.ViewerUserId ?? "viewer";
                    string rendered = template
                        .Replace("{user}", userLabel, StringComparison.OrdinalIgnoreCase)
                        .Replace("{points}", pointsAmount.ToString(CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase)
                        .Replace("{platform}", platformDisplay, StringComparison.OrdinalIgnoreCase);
                    string sanitized = SocialTextSanitizer.SanitizeForChat(rendered);
                    if (!string.IsNullOrWhiteSpace(sanitized))
                    {
                        await dispatcher.EnqueueAsync(
                            new OutboundChatMessage(
                                workspaceId,
                                chatPlatform,
                                channelId,
                                sanitized,
                                OutboundChatPriority.EventAnnouncement,
                                scope,
                                Source: OutboundChatMessageSource.EventAnnouncement),
                            cancellationToken).ConfigureAwait(false);
                    }
                }
            }
        }

        return new SocialRepostRewardOutcome(awarded, skippedCooldown, skippedUnregistered, skippedDuplicateAuthor, 0);
    }

    /// <inheritdoc/>
    public void Dispose() => this._stateGate.Dispose();

    /// <summary>
    /// Resolves <see cref="IViewerLoyaltyStore"/> from the test override or lazily from <see cref="IServiceProvider"/>.
    /// </summary>
    /// <returns>The resolved loyalty store, or <see langword="null"/> when unavailable.</returns>
    private IViewerLoyaltyStore? ResolveLoyaltyStore() =>
        this._loyaltyStoreOverride ?? this._serviceProvider?.GetService<IViewerLoyaltyStore>();

    /// <summary>
    /// Resolves <see cref="IOutboundChatDispatcher"/> from the test override or lazily from <see cref="IServiceProvider"/>.
    /// </summary>
    /// <returns>The resolved outbound chat dispatcher, or <see langword="null"/> when unavailable.</returns>
    private IOutboundChatDispatcher? ResolveChatDispatcher() =>
        this._chatDispatcherOverride ?? this._serviceProvider?.GetService<IOutboundChatDispatcher>();

    /// <summary>
    /// Loads persisted viewer registrations for a workspace and social platform.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The normalized platform identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The mutable list of registered handles.</returns>
    private async ValueTask<List<SocialRegisteredHandle>> LoadHandlesAsync(
        Guid workspaceId,
        string platformId,
        CancellationToken cancellationToken)
    {
        string? raw = await this._keyValueStore
            .GetStringAsync(
                workspaceId,
                SocialWorkspaceDefaults.SettingsTableName,
                SocialWorkspaceDefaults.RepostHandlesSectionName,
                platformId,
                null,
                cancellationToken)
            .ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<SocialRegisteredHandle>>(raw, _jsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>
    /// Persists viewer registrations for a workspace and social platform.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The normalized platform identifier.</param>
    /// <param name="handles">The handle records to store.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the write operation.</returns>
    private ValueTask SaveHandlesAsync(
        Guid workspaceId,
        string platformId,
        List<SocialRegisteredHandle> handles,
        CancellationToken cancellationToken) =>
        this._keyValueStore.SetAsync(
            workspaceId,
            SocialWorkspaceDefaults.SettingsTableName,
            SocialWorkspaceDefaults.RepostHandlesSectionName,
            platformId,
            JsonSerializer.Serialize(handles, _jsonOptions),
            cancellationToken);

    /// <summary>
    /// Loads persisted per-viewer repost reward cooldown timestamps for a workspace and platform.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The normalized platform identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A dictionary mapping viewer user IDs to their last award timestamp in UTC.</returns>
    private async ValueTask<Dictionary<string, DateTimeOffset>> LoadCooldownsAsync(
        Guid workspaceId,
        string platformId,
        CancellationToken cancellationToken)
    {
        string? raw = await this._keyValueStore
            .GetStringAsync(
                workspaceId,
                SocialWorkspaceDefaults.SettingsTableName,
                SocialWorkspaceDefaults.RepostCooldownsSectionName,
                platformId,
                null,
                cancellationToken)
            .ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(raw))
        {
            return new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        }

        try
        {
            Dictionary<string, DateTimeOffset>? parsed = JsonSerializer.Deserialize<Dictionary<string, DateTimeOffset>>(raw, _jsonOptions);
            return parsed is null
                ? new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal)
                : new Dictionary<string, DateTimeOffset>(parsed, StringComparer.Ordinal);
        }
        catch (JsonException)
        {
            return new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        }
    }

    /// <summary>
    /// Persists per-viewer repost reward cooldown timestamps for a workspace and platform.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The normalized platform identifier.</param>
    /// <param name="cooldowns">The cooldown map to store.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the write operation.</returns>
    private ValueTask SaveCooldownsAsync(
        Guid workspaceId,
        string platformId,
        Dictionary<string, DateTimeOffset> cooldowns,
        CancellationToken cancellationToken) =>
        this._keyValueStore.SetAsync(
            workspaceId,
            SocialWorkspaceDefaults.SettingsTableName,
            SocialWorkspaceDefaults.RepostCooldownsSectionName,
            platformId,
            JsonSerializer.Serialize(cooldowns, _jsonOptions),
            cancellationToken);

    /// <summary>
    /// Logs a warning when repost rewards are enabled but no <see cref="IViewerLoyaltyStore"/> is registered.
    /// </summary>
    /// <param name="logger">The target logger.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The social platform identifier.</param>
    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Warning,
        Message = "No IViewerLoyaltyStore is registered; skipping repost rewards for workspace {WorkspaceId} ({PlatformId}).")]
    private static partial void LogMissingLoyaltyStore(ILogger logger, Guid workspaceId, string platformId);
}
