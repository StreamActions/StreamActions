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
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Abstractions.Events;
using StreamActions.Abstractions.Messaging;
using StreamActions.Abstractions.Platforms;
using StreamActions.YouTube.Api.LiveChatMessages;
using StreamActions.YouTube.Api.LiveChatMessages.Objects;
using System.Globalization;

namespace StreamActions.YouTube.UI.Services;

/// <summary>
/// Normalizes inbound YouTube Live Chat messages and monetization/membership events into StreamActions
/// <see cref="IChatMessage"/> and <see cref="NormalizedPlatformEvent"/> dispatches.
/// </summary>
public sealed partial class YouTubeLiveChatEventNormalizer
{
    #region Private Constants

    /// <summary>
    /// Canonical lowercase platform identifier for YouTube.
    /// </summary>
    private const string _youtubePlatformId = "youtube";

    /// <summary>
    /// Micros denominator used by YouTube Super Chat and Super Sticker monetary fields.
    /// </summary>
    private const decimal _microsPerUnit = 1_000_000m;

    #endregion Private Constants

    #region Private Fields

    /// <summary>
    /// Optional root service provider used to resolve <see cref="IInboundChatMessageIngress"/> and
    /// <see cref="IPlatformEventCoordinator"/> lazily, breaking singleton DI cycles through <see cref="IChatPlatform"/>.
    /// </summary>
    private readonly IServiceProvider? _serviceProvider;

    /// <summary>
    /// Optional inbound chat message ingress routing text chat messages into core moderation and command pipelines.
    /// </summary>
    private readonly IInboundChatMessageIngress? _chatIngress;

    /// <summary>
    /// Optional platform event coordinator routing Super Chat, Super Sticker, and membership events.
    /// </summary>
    private readonly IPlatformEventCoordinator? _eventCoordinator;

    /// <summary>
    /// Time provider used when a message lacks an explicit <c>publishedAt</c> timestamp.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger for normalization diagnostics.
    /// </summary>
    private readonly ILogger<YouTubeLiveChatEventNormalizer> _logger;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="YouTubeLiveChatEventNormalizer"/> class for dependency injection.
    /// </summary>
    /// <param name="serviceProvider">The root service provider used for lazy resolution of ingress and event coordinator singletons.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger instance.</param>
    [ActivatorUtilitiesConstructor]
    public YouTubeLiveChatEventNormalizer(
        IServiceProvider serviceProvider,
        TimeProvider? timeProvider = null,
        ILogger<YouTubeLiveChatEventNormalizer>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(serviceProvider);

        this._serviceProvider = serviceProvider;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<YouTubeLiveChatEventNormalizer>.Instance;
    }

    #endregion Public Constructors

    #region Internal Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="YouTubeLiveChatEventNormalizer"/> class with explicit test dependencies.
    /// </summary>
    /// <param name="chatIngress">Optional inbound chat message ingress.</param>
    /// <param name="eventCoordinator">Optional unified platform event coordinator.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger instance.</param>
    internal YouTubeLiveChatEventNormalizer(
        IInboundChatMessageIngress? chatIngress = null,
        IPlatformEventCoordinator? eventCoordinator = null,
        TimeProvider? timeProvider = null,
        ILogger<YouTubeLiveChatEventNormalizer>? logger = null)
    {
        this._chatIngress = chatIngress;
        this._eventCoordinator = eventCoordinator;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<YouTubeLiveChatEventNormalizer>.Instance;
    }

    #endregion Internal Constructors

    #region Public Methods

    /// <summary>
    /// Normalizes and dispatches a single <see cref="LiveChatMessage"/> received from YouTube gRPC streaming or REST fallback.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="channelId">The workspace's YouTube channel identifier.</param>
    /// <param name="channelHandle">The workspace's YouTube channel handle or title.</param>
    /// <param name="message">The YouTube <see cref="LiveChatMessage"/> item.</param>
    /// <param name="platformOrigin">The workspace role of the YouTube source.</param>
    /// <param name="currentGame">Optional active game/category label.</param>
    /// <param name="currentTitle">Optional active stream title.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous dispatch operation.</returns>
    public async ValueTask ProcessMessageAsync(
        Guid workspaceId,
        string channelId,
        string channelHandle,
        LiveChatMessage message,
        PlatformEventOrigin platformOrigin = PlatformEventOrigin.Primary,
        string? currentGame = null,
        string? currentTitle = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (workspaceId == Guid.Empty || message.Snippet?.Type is not { } messageType)
        {
            return;
        }

        string messageId = !string.IsNullOrWhiteSpace(message.Id)
            ? message.Id.Trim()
            : Guid.NewGuid().ToString("N");
        string effectiveChannelId = !string.IsNullOrWhiteSpace(channelId)
            ? channelId.Trim()
            : message.Snippet.LiveChatId?.Trim() ?? "youtube-live";
        string effectiveChannelHandle = string.IsNullOrWhiteSpace(channelHandle)
            ? effectiveChannelId
            : channelHandle.Trim();
        DateTimeOffset occurredAt = this.ResolveTimestamp(message.Snippet.PublishedAt);

        switch (messageType)
        {
            case LiveChatMessageTypes.TextMessageEvent:
                await this.DispatchTextMessageAsync(
                    workspaceId,
                    effectiveChannelId,
                    effectiveChannelHandle,
                    messageId,
                    message,
                    occurredAt,
                    currentGame,
                    currentTitle,
                    cancellationToken).ConfigureAwait(false);
                break;

            case LiveChatMessageTypes.SuperChatEvent:
                await this.DispatchSuperChatAsync(
                    workspaceId,
                    platformOrigin,
                    effectiveChannelId,
                    effectiveChannelHandle,
                    messageId,
                    message,
                    occurredAt,
                    cancellationToken).ConfigureAwait(false);
                break;

            case LiveChatMessageTypes.SuperStickerEvent:
                await this.DispatchSuperStickerAsync(
                    workspaceId,
                    platformOrigin,
                    effectiveChannelId,
                    effectiveChannelHandle,
                    messageId,
                    message,
                    occurredAt,
                    cancellationToken).ConfigureAwait(false);
                break;

            case LiveChatMessageTypes.NewSponsorEvent:
                await this.DispatchNewSponsorAsync(
                    workspaceId,
                    platformOrigin,
                    effectiveChannelId,
                    effectiveChannelHandle,
                    messageId,
                    message,
                    occurredAt,
                    cancellationToken).ConfigureAwait(false);
                break;

            case LiveChatMessageTypes.MemberMilestoneChatEvent:
                await this.DispatchMemberMilestoneAsync(
                    workspaceId,
                    platformOrigin,
                    effectiveChannelId,
                    effectiveChannelHandle,
                    messageId,
                    message,
                    occurredAt,
                    cancellationToken).ConfigureAwait(false);
                break;

            case LiveChatMessageTypes.MembershipGiftingEvent:
                await this.DispatchMembershipGiftingAsync(
                    workspaceId,
                    platformOrigin,
                    effectiveChannelId,
                    effectiveChannelHandle,
                    messageId,
                    message,
                    occurredAt,
                    cancellationToken).ConfigureAwait(false);
                break;

            case LiveChatMessageTypes.GiftMembershipReceivedEvent:
                await this.DispatchGiftMembershipReceivedAsync(
                    workspaceId,
                    platformOrigin,
                    effectiveChannelId,
                    effectiveChannelHandle,
                    messageId,
                    message,
                    occurredAt,
                    cancellationToken).ConfigureAwait(false);
                break;
            case LiveChatMessageTypes.Unknown:
                break;
            case LiveChatMessageTypes.Tombstone:
                break;
            case LiveChatMessageTypes.FanFundingEvent:
                break;
            case LiveChatMessageTypes.ChatEndedEvent:
                break;
            case LiveChatMessageTypes.SponsorOnlyModeStartedEvent:
                break;
            case LiveChatMessageTypes.SponsorOnlyModeEndedEvent:
                break;
            case LiveChatMessageTypes.UserBannedEvent:
                break;
            case LiveChatMessageTypes.PollEvent:
                break;
            case LiveChatMessageTypes.GiftEvent:
                break;
            default:
                LogIgnoredMessageType(this._logger, workspaceId, messageType);
                break;
        }
    }

    /// <summary>
    /// Maps a YouTube channel membership level name to StreamActions' normalized subscription tier string (<c>"1000"</c>, <c>"2000"</c>, or <c>"3000"</c>).
    /// </summary>
    /// <param name="memberLevelName">The channel-defined membership level name.</param>
    /// <returns>The normalized tier string.</returns>
    public static string MapMembershipTier(string? memberLevelName)
    {
        if (string.IsNullOrWhiteSpace(memberLevelName))
        {
            return "1000";
        }

        string trimmed = memberLevelName.Trim();
        return trimmed.Contains("3000", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("tier 3", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("level 3", StringComparison.OrdinalIgnoreCase)
            ? "3000"
            : trimmed.Contains("2000", StringComparison.OrdinalIgnoreCase)
                || trimmed.Contains("tier 2", StringComparison.OrdinalIgnoreCase)
                || trimmed.Contains("level 2", StringComparison.OrdinalIgnoreCase)
                ? "2000"
                : "1000";
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Maps <see cref="LiveChatMessageAuthorDetails"/> flags to <see cref="PlatformUserDesignations"/>.
    /// </summary>
    /// <param name="author">The live chat message author details.</param>
    /// <returns>The mapped <see cref="PlatformUserDesignations"/>.</returns>
    internal static PlatformUserDesignations MapAuthorDesignations(LiveChatMessageAuthorDetails? author)
    {
        if (author is null)
        {
            return PlatformUserDesignations.None;
        }

        PlatformUserDesignations designations = PlatformUserDesignations.None;
        if (author.IsChatOwner == true)
        {
            designations |= PlatformUserDesignations.Broadcaster;
        }

        if (author.IsChatModerator == true)
        {
            designations |= PlatformUserDesignations.Moderator;
        }

        if (author.IsChatSponsor == true)
        {
            designations |= PlatformUserDesignations.Subscriber;
        }

        if (author.IsVerified == true)
        {
            designations |= PlatformUserDesignations.Vip;
        }

        return designations;
    }

    /// <summary>
    /// Resolves the active <see cref="IInboundChatMessageIngress"/> from the explicit instance or lazy service provider.
    /// </summary>
    /// <returns>The resolved <see cref="IInboundChatMessageIngress"/>, or <see langword="null"/> if unavailable.</returns>
    private IInboundChatMessageIngress? ResolveChatIngress() =>
        this._chatIngress ?? this._serviceProvider?.GetService<IInboundChatMessageIngress>();

    /// <summary>
    /// Resolves the active <see cref="IPlatformEventCoordinator"/> from the explicit instance or lazy service provider.
    /// </summary>
    /// <returns>The resolved <see cref="IPlatformEventCoordinator"/>, or <see langword="null"/> if unavailable.</returns>
    private IPlatformEventCoordinator? ResolveEventCoordinator() =>
        this._eventCoordinator ?? this._serviceProvider?.GetService<IPlatformEventCoordinator>();

    /// <summary>
    /// Normalizes a <see cref="LiveChatMessageTypes.TextMessageEvent"/> into a <see cref="ChatMessage"/> and sends it to <see cref="IInboundChatMessageIngress"/>.
    /// </summary>
    private async ValueTask DispatchTextMessageAsync(
        Guid workspaceId,
        string channelId,
        string channelHandle,
        string messageId,
        LiveChatMessage message,
        DateTimeOffset occurredAt,
        string? currentGame,
        string? currentTitle,
        CancellationToken cancellationToken)
    {
        IInboundChatMessageIngress? chatIngress = this.ResolveChatIngress();
        if (chatIngress is null)
        {
            return;
        }

        string text = message.Snippet?.TextMessageDetails?.MessageText
            ?? message.Snippet?.DisplayMessage
            ?? string.Empty;
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        LiveChatMessageAuthorDetails? author = message.AuthorDetails;
        string authorChannelId = author?.ChannelId?.Trim()
            ?? message.Snippet?.AuthorChannelId?.Trim()
            ?? "unknown";
        string displayName = !string.IsNullOrWhiteSpace(author?.DisplayName)
            ? author.DisplayName.Trim()
            : authorChannelId;
        string username = ResolveUsername(author, authorChannelId, displayName);
        PlatformUserDesignations designations = MapAuthorDesignations(author);

        Dictionary<string, string> metadata = new(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(message.Snippet?.LiveChatId))
        {
            metadata["liveChatId"] = message.Snippet.LiveChatId.Trim();
        }

        ChatUser sender = new(_youtubePlatformId, authorChannelId, username, displayName, designations);
        ChatChannel channel = new(workspaceId, _youtubePlatformId, channelId, channelHandle);
        ChatMessage chatMessage = new(
            workspaceId,
            _youtubePlatformId,
            messageId,
            sender,
            channel,
            text,
            occurredAt,
            ReplyToMessageId: null,
            IsAction: false,
            Metadata: metadata);

        await chatIngress
            .ProcessInboundMessageAsync(chatMessage, currentGame, currentTitle, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Normalizes a <see cref="LiveChatMessageTypes.SuperChatEvent"/> into a <c>"tip"</c> <see cref="NormalizedPlatformEvent"/>.
    /// </summary>
    private async ValueTask DispatchSuperChatAsync(
        Guid workspaceId,
        PlatformEventOrigin platformOrigin,
        string channelId,
        string channelHandle,
        string messageId,
        LiveChatMessage message,
        DateTimeOffset occurredAt,
        CancellationToken cancellationToken)
    {
        IPlatformEventCoordinator? eventCoordinator = this.ResolveEventCoordinator();
        if (eventCoordinator is null || message.Snippet?.SuperChatDetails is not { } details)
        {
            return;
        }

        (string actorId, string actorLogin, string actorDisplayName) = ExtractActor(message);
        decimal amount = (details.AmountMicros ?? 0UL) / _microsPerUnit;
        string currency = !string.IsNullOrWhiteSpace(details.Currency) ? details.Currency.Trim() : "USD";

        Dictionary<string, string> metadata = new(StringComparer.OrdinalIgnoreCase)
        {
            ["amount"] = amount.ToString(CultureInfo.InvariantCulture),
            ["currency"] = currency,
            ["tipKind"] = "super_chat",
        };

        if (details.Tier.HasValue)
        {
            metadata["tier"] = details.Tier.Value.ToString(CultureInfo.InvariantCulture);
        }

        if (!string.IsNullOrWhiteSpace(details.AmountDisplayString))
        {
            metadata["amountDisplayString"] = details.AmountDisplayString.Trim();
        }

        NormalizedPlatformEvent evt = new(
            workspaceId,
            _youtubePlatformId,
            platformOrigin,
            channelId,
            channelHandle,
            messageId,
            "tip",
            ActorUserId: actorId,
            ActorLogin: actorLogin,
            ActorDisplayName: actorDisplayName,
            ViewerMessageText: details.UserComment,
            OccurredAtUtc: occurredAt,
            Metadata: metadata);

        _ = await eventCoordinator.ProcessEventAsync(evt, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Normalizes a <see cref="LiveChatMessageTypes.SuperStickerEvent"/> into a <c>"tip"</c> <see cref="NormalizedPlatformEvent"/>.
    /// </summary>
    private async ValueTask DispatchSuperStickerAsync(
        Guid workspaceId,
        PlatformEventOrigin platformOrigin,
        string channelId,
        string channelHandle,
        string messageId,
        LiveChatMessage message,
        DateTimeOffset occurredAt,
        CancellationToken cancellationToken)
    {
        IPlatformEventCoordinator? eventCoordinator = this.ResolveEventCoordinator();
        if (eventCoordinator is null || message.Snippet?.SuperStickerDetails is not { } details)
        {
            return;
        }

        (string actorId, string actorLogin, string actorDisplayName) = ExtractActor(message);
        decimal amount = (details.AmountMicros ?? 0UL) / _microsPerUnit;
        string currency = !string.IsNullOrWhiteSpace(details.Currency) ? details.Currency.Trim() : "USD";

        Dictionary<string, string> metadata = new(StringComparer.OrdinalIgnoreCase)
        {
            ["amount"] = amount.ToString(CultureInfo.InvariantCulture),
            ["currency"] = currency,
            ["tipKind"] = "super_sticker",
        };

        if (details.Tier.HasValue)
        {
            metadata["tier"] = details.Tier.Value.ToString(CultureInfo.InvariantCulture);
        }

        if (!string.IsNullOrWhiteSpace(details.AmountDisplayString))
        {
            metadata["amountDisplayString"] = details.AmountDisplayString.Trim();
        }

        if (!string.IsNullOrWhiteSpace(details.SuperStickerMetadata?.StickerId))
        {
            metadata["stickerId"] = details.SuperStickerMetadata.StickerId.Trim();
        }

        NormalizedPlatformEvent evt = new(
            workspaceId,
            _youtubePlatformId,
            platformOrigin,
            channelId,
            channelHandle,
            messageId,
            "tip",
            ActorUserId: actorId,
            ActorLogin: actorLogin,
            ActorDisplayName: actorDisplayName,
            ViewerMessageText: details.SuperStickerMetadata?.AltText,
            OccurredAtUtc: occurredAt,
            Metadata: metadata);

        _ = await eventCoordinator.ProcessEventAsync(evt, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Normalizes a <see cref="LiveChatMessageTypes.NewSponsorEvent"/> into a <c>"subscribe"</c> <see cref="NormalizedPlatformEvent"/>.
    /// </summary>
    private async ValueTask DispatchNewSponsorAsync(
        Guid workspaceId,
        PlatformEventOrigin platformOrigin,
        string channelId,
        string channelHandle,
        string messageId,
        LiveChatMessage message,
        DateTimeOffset occurredAt,
        CancellationToken cancellationToken)
    {
        IPlatformEventCoordinator? eventCoordinator = this.ResolveEventCoordinator();
        if (eventCoordinator is null)
        {
            return;
        }

        LiveChatNewSponsorDetails? details = message.Snippet?.NewSponsorDetails;
        (string actorId, string actorLogin, string actorDisplayName) = ExtractActor(message);
        string? levelName = details?.MemberLevelName?.Trim();

        Dictionary<string, string> metadata = new(StringComparer.OrdinalIgnoreCase)
        {
            ["tier"] = MapMembershipTier(levelName),
            ["isUpgrade"] = (details?.IsUpgrade == true) ? "true" : "false",
        };

        if (!string.IsNullOrWhiteSpace(levelName))
        {
            metadata["memberLevelName"] = levelName;
        }

        NormalizedPlatformEvent evt = new(
            workspaceId,
            _youtubePlatformId,
            platformOrigin,
            channelId,
            channelHandle,
            messageId,
            "subscribe",
            ActorUserId: actorId,
            ActorLogin: actorLogin,
            ActorDisplayName: actorDisplayName,
            OccurredAtUtc: occurredAt,
            Metadata: metadata);

        _ = await eventCoordinator.ProcessEventAsync(evt, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Normalizes a <see cref="LiveChatMessageTypes.MemberMilestoneChatEvent"/> into a <c>"resub"</c> <see cref="NormalizedPlatformEvent"/>.
    /// </summary>
    private async ValueTask DispatchMemberMilestoneAsync(
        Guid workspaceId,
        PlatformEventOrigin platformOrigin,
        string channelId,
        string channelHandle,
        string messageId,
        LiveChatMessage message,
        DateTimeOffset occurredAt,
        CancellationToken cancellationToken)
    {
        IPlatformEventCoordinator? eventCoordinator = this.ResolveEventCoordinator();
        if (eventCoordinator is null)
        {
            return;
        }

        LiveChatMemberMilestoneChatDetails? details = message.Snippet?.MemberMilestoneChatDetails;
        (string actorId, string actorLogin, string actorDisplayName) = ExtractActor(message);
        string? levelName = details?.MemberLevelName?.Trim();
        uint cumulativeMonths = details?.MemberMonth ?? 1U;

        Dictionary<string, string> metadata = new(StringComparer.OrdinalIgnoreCase)
        {
            ["tier"] = MapMembershipTier(levelName),
            ["cumulativeMonths"] = cumulativeMonths.ToString(CultureInfo.InvariantCulture),
        };

        if (!string.IsNullOrWhiteSpace(levelName))
        {
            metadata["memberLevelName"] = levelName;
        }

        NormalizedPlatformEvent evt = new(
            workspaceId,
            _youtubePlatformId,
            platformOrigin,
            channelId,
            channelHandle,
            messageId,
            "resub",
            ActorUserId: actorId,
            ActorLogin: actorLogin,
            ActorDisplayName: actorDisplayName,
            ViewerMessageText: details?.UserComment,
            OccurredAtUtc: occurredAt,
            Metadata: metadata);

        _ = await eventCoordinator.ProcessEventAsync(evt, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Normalizes a <see cref="LiveChatMessageTypes.MembershipGiftingEvent"/> into a <c>"gift_sub"</c> <see cref="NormalizedPlatformEvent"/>.
    /// </summary>
    private async ValueTask DispatchMembershipGiftingAsync(
        Guid workspaceId,
        PlatformEventOrigin platformOrigin,
        string channelId,
        string channelHandle,
        string messageId,
        LiveChatMessage message,
        DateTimeOffset occurredAt,
        CancellationToken cancellationToken)
    {
        IPlatformEventCoordinator? eventCoordinator = this.ResolveEventCoordinator();
        if (eventCoordinator is null)
        {
            return;
        }

        LiveChatMembershipGiftingDetails? details = message.Snippet?.MembershipGiftingDetails;
        (string actorId, string actorLogin, string actorDisplayName) = ExtractActor(message);
        int total = Math.Max(1, details?.GiftMembershipsCount ?? 1);
        string totalText = total.ToString(CultureInfo.InvariantCulture);
        string? levelName = details?.GiftMembershipsLevelName?.Trim();

        Dictionary<string, string> metadata = new(StringComparer.OrdinalIgnoreCase)
        {
            ["total"] = totalText,
            ["gift_count"] = totalText,
            ["tier"] = MapMembershipTier(levelName),
        };

        if (!string.IsNullOrWhiteSpace(levelName))
        {
            metadata["memberLevelName"] = levelName;
        }

        NormalizedPlatformEvent evt = new(
            workspaceId,
            _youtubePlatformId,
            platformOrigin,
            channelId,
            channelHandle,
            messageId,
            "gift_sub",
            ActorUserId: actorId,
            ActorLogin: actorLogin,
            ActorDisplayName: actorDisplayName,
            OccurredAtUtc: occurredAt,
            Metadata: metadata);

        _ = await eventCoordinator.ProcessEventAsync(evt, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Normalizes a <see cref="LiveChatMessageTypes.GiftMembershipReceivedEvent"/> into a recipient-attributed <c>"gift_sub"</c> <see cref="NormalizedPlatformEvent"/>.
    /// </summary>
    private async ValueTask DispatchGiftMembershipReceivedAsync(
        Guid workspaceId,
        PlatformEventOrigin platformOrigin,
        string channelId,
        string channelHandle,
        string messageId,
        LiveChatMessage message,
        DateTimeOffset occurredAt,
        CancellationToken cancellationToken)
    {
        IPlatformEventCoordinator? eventCoordinator = this.ResolveEventCoordinator();
        if (eventCoordinator is null)
        {
            return;
        }

        LiveChatGiftMembershipReceivedDetails? details = message.Snippet?.GiftMembershipReceivedDetails;
        (string recipientId, string recipientLogin, string recipientDisplayName) = ExtractActor(message);
        string gifterChannelId = !string.IsNullOrWhiteSpace(details?.GifterChannelId)
            ? details.GifterChannelId.Trim()
            : recipientId;
        string? levelName = details?.MemberLevelName?.Trim();

        Dictionary<string, string> metadata = new(StringComparer.OrdinalIgnoreCase)
        {
            ["isRecipient"] = "true",
            ["total"] = "1",
            ["gift_count"] = "1",
            ["gifterChannelId"] = gifterChannelId,
            ["tier"] = MapMembershipTier(levelName),
        };

        if (!string.IsNullOrWhiteSpace(levelName))
        {
            metadata["memberLevelName"] = levelName;
        }

        if (!string.IsNullOrWhiteSpace(details?.AssociatedMembershipGiftingMessageId))
        {
            metadata["associatedMembershipGiftingMessageId"] = details.AssociatedMembershipGiftingMessageId.Trim();
        }

        NormalizedPlatformEvent evt = new(
            workspaceId,
            _youtubePlatformId,
            platformOrigin,
            channelId,
            channelHandle,
            messageId,
            "gift_sub",
            ActorUserId: gifterChannelId,
            ActorLogin: gifterChannelId,
            ActorDisplayName: gifterChannelId,
            TargetUserId: recipientId,
            TargetLogin: recipientLogin,
            TargetDisplayName: recipientDisplayName,
            OccurredAtUtc: occurredAt,
            Metadata: metadata);

        _ = await eventCoordinator.ProcessEventAsync(evt, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Extracts actor identifier, login, and display name from a YouTube <see cref="LiveChatMessage"/>.
    /// </summary>
    /// <param name="message">The live chat message.</param>
    /// <returns>The actor ID, login, and display name tuple.</returns>
    private static (string ActorId, string ActorLogin, string ActorDisplayName) ExtractActor(LiveChatMessage message)
    {
        LiveChatMessageAuthorDetails? author = message.AuthorDetails;
        string actorId = author?.ChannelId?.Trim()
            ?? message.Snippet?.AuthorChannelId?.Trim()
            ?? "unknown";
        string displayName = !string.IsNullOrWhiteSpace(author?.DisplayName)
            ? author.DisplayName.Trim()
            : actorId;
        string login = ResolveUsername(author, actorId, displayName);
        return (actorId, login, displayName);
    }

    /// <summary>
    /// Derives a clean handle/username from channel URL, display name, or channel ID.
    /// </summary>
    /// <param name="author">Author details.</param>
    /// <param name="channelId">Author channel ID.</param>
    /// <param name="displayName">Author display name.</param>
    /// <returns>A normalized username string.</returns>
    private static string ResolveUsername(LiveChatMessageAuthorDetails? author, string channelId, string displayName)
    {
        if (author?.ChannelUrl is not null)
        {
            string segment = author.ChannelUrl.AbsolutePath.Trim('/').Split('/').LastOrDefault() ?? string.Empty;
            if (segment.StartsWith('@'))
            {
                return segment;
            }
        }

        return !string.IsNullOrWhiteSpace(displayName) ? displayName : channelId;
    }

    /// <summary>
    /// Converts a nullable UTC <see cref="DateTime"/> to a UTC <see cref="DateTimeOffset"/>, falling back to <see cref="_timeProvider"/>.
    /// </summary>
    /// <param name="publishedAt">Optional published timestamp.</param>
    /// <returns>The resolved UTC <see cref="DateTimeOffset"/>.</returns>
    private DateTimeOffset ResolveTimestamp(DateTime? publishedAt) =>
        publishedAt.HasValue
            ? publishedAt.Value.Kind == DateTimeKind.Local
                ? new DateTimeOffset(publishedAt.Value.ToUniversalTime(), TimeSpan.Zero)
                : new DateTimeOffset(DateTime.SpecifyKind(publishedAt.Value, DateTimeKind.Utc), TimeSpan.Zero)
            : this._timeProvider.GetUtcNow();

    /// <summary>
    /// Logs ignored YouTube live chat system message types at trace level.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="messageType">The ignored message type.</param>
    [LoggerMessage(Level = LogLevel.Trace, Message = "Ignored YouTube live chat event type {MessageType} for workspace {WorkspaceId}.")]
    private static partial void LogIgnoredMessageType(ILogger logger, Guid workspaceId, LiveChatMessageTypes messageType);

    #endregion Private Methods
}
